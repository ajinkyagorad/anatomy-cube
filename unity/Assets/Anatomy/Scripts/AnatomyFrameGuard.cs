using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>
    /// The dynamic 72 FPS guard (0.2.66; owner, 28 Nov 2026, Quest 3, Krebs zooming into the vastus lateralis: "have a dynamic 72 FPS
    /// adjusting to optimize if the frame rate falls down"). The earlier guard's rungs (bubbles, translucent context, filler,
    /// callouts) did not cut the per-pixel GPU cost that the headset reported (app GPU 17-18 ms, 98 % busy, at 1680x1760, MSAA 4x).
    ///
    /// ONE controller owns the app's GPU time, everywhere in the app. It reads the runtime's own app GPU time (Meta
    /// XR_META_performance_metrics, then the XR display's app GPU time, then Unity's frame timing; with none of them, the frame
    /// times alone) and moves ONE effort value; the levers come in along it, least visible first, and go back in reverse order:
    ///
    ///   effort 0.0 - 0.7   foveation: light (the cube's 0.25) -> medium at 0.2 -> high at 0.5            (stepped, instant)
    ///   effort 0.7 - 2.7   resolution: viewport scale 1.0 -> 0.7, continuous, linear in pixels           (smooth, no reallocation)
    ///                      (left out where the view must stay sharp: the whole body, the body map, the anatomy viewer)
    ///   then 1 per rung    the caller's shed rungs: the film's 3 (bubbles, translucent context + filler, callouts), or the anatomy
    ///                      governor's ladder (X-ray, skin, triangle budget) as one stage
    ///   then 1             MSAA 4x -> 2x, the last resort (it reallocates the eye buffers)
    ///
    /// Up: integral on the relative error over the target (12.5 ms of the 13.9 ms frame): an 18 ms frame moves about 5 effort
    /// units a second, so foveation and most of the resolution range are in within 0.3-0.5 s. Down: only after 0.75 s below
    /// 11.2 ms, at most 0.6 units a second, and never past a stepped lever whose release is predicted (from the GPU time it
    /// saved when it came in) to put the frame back over the target; a lever that fails within 2.5 s of its release stays in
    /// for 20 s. Between 11.2 and 12.5 ms nothing moves: that band is wider than any single step, which is what keeps it from
    /// oscillating.
    ///
    /// Pure logic (no Unity calls): the editor drives it with a modelled GPU (AnatomyFrameGuardTest).
    /// </summary>
    public sealed class AnatomyFrameGuard
    {
        public float TargetMs = 12.3f, RecoverMs = 11.0f, FrameMs = 1000f / 72f;
        public float MinScale = 0.7f;
        public float BaseFoveation = 0.25f, MidFoveation = 0.5f, HighFoveation = 1f;
        public float RiseGain = 20f, FallRate = 0.6f, HeadroomHold = 0.75f, ReleaseBlock = 20f;
        /// <summary>Lever switches: the test turns one off to show its checks bite.</summary>
        public bool FoveationLever = true, ResolutionLever = true, MsaaLever = true;

        public const float FovWidth = 0.7f, ResWidth = 2f;
        const float FovMidAt = 0.25f, FovHighAt = 0.5f, Hyst = 0.15f;

        public float Effort { get; private set; }
        /// <summary>The viewport scale to apply now (smoothed), 1 = every pixel.</summary>
        public float Scale { get; private set; } = 1f;
        public float TargetScale { get; private set; } = 1f;
        /// <summary>0 light (the cube's own), 1 medium, 2 high.</summary>
        public int FovStep { get; private set; }
        public float Foveation => FovStep == 2 ? HighFoveation : FovStep == 1 ? MidFoveation : BaseFoveation;
        public int Shed { get; private set; }
        public bool MsaaLow { get; private set; }
        /// <summary>The GPU time the guard acts on (ms, smoothed over about 60 ms), or -1 while only frame times are known.</summary>
        public float GpuMs { get; private set; } = -1f;
        public int ShedRungs { get; private set; }
        public bool HoldFullRes { get; private set; }
        public bool ShedExhausted { get; private set; } = true;
        public bool Blind => m_NoGpuFor > 0.5f;
        /// <summary>Stepped lever changes (in and out) since the start: the oscillation measure.</summary>
        public int Changes { get; private set; }
        public string LastChange { get; private set; } = "";
        public bool FullQuality => FovStep == 0 && Shed == 0 && !MsaaLow && Scale >= 0.995f;

        bool m_KeepImageQuality;
        public float FovEnd => FoveationLever && !m_KeepImageQuality ? FovWidth : 0f;
        public float ResEnd => FovEnd + (ResolutionLever && !HoldFullRes ? ResWidth : 0f);
        public float ShedEnd => ResEnd + ShedRungs;
        public float MsaaEnd => ShedEnd + (MsaaLever && !m_KeepImageQuality ? 1f : 0f);

        // stepped levers: 0 fov medium, 1 fov high, 2..2+N-1 shed rungs, last MSAA
        const int MaxLevers = 12;
        readonly bool[] m_On = new bool[MaxLevers];
        readonly float[] m_Saved = new float[MaxLevers];       // measured GPU ratio before / after it came in
        readonly int[] m_OnChanges = new int[MaxLevers];
        readonly float[] m_OnEffort = new float[MaxLevers];
        readonly float[] m_OnAt = new float[MaxLevers], m_OnGpu = new float[MaxLevers], m_OffAt = new float[MaxLevers], m_BlockUntil = new float[MaxLevers];
        float m_Clock, m_HeadroomFor, m_NoGpuFor, m_BlindWin, m_BlindClean, m_BlindProbeAt = -100f, m_BlindBlockUntil;
        int m_BlindLate;
        float m_TrendClock, m_Trend0 = -1f, m_Trend1 = -1f;

        public AnatomyFrameGuard() { Reset(); }

        public void Reset()
        {
            Effort = 0f; Scale = TargetScale = 1f; FovStep = 0; Shed = 0; MsaaLow = false; GpuMs = -1f;
            Array.Clear(m_On, 0, MaxLevers); Array.Clear(m_Saved, 0, MaxLevers); Array.Clear(m_BlockUntil, 0, MaxLevers);
            for (int i = 0; i < MaxLevers; i++) { m_OffAt[i] = -100f; m_OnAt[i] = -100f; }
            m_HeadroomFor = 0f; m_NoGpuFor = 1f; m_BlindWin = m_BlindClean = 0f; m_BlindLate = 0; m_BlindProbeAt = -100f; m_BlindBlockUntil = 0f;
            m_TrendClock = 0f; m_Trend0 = m_Trend1 = -1f;
        }

        /// <summary>What the current view allows; call every frame before Tick. A change re-maps the effort so the levers that
        /// are in stay in (resolution let go where it must stay sharp; a deeper view keeps its shed rungs with the resolution at
        /// its floor, and the recovery gives back the shed rungs first).</summary>
        public void Configure(int shedRungs, bool holdFullRes, bool shedExhausted = true, bool keepImageQuality = false)
        {
            shedRungs = Math.Max(0, Math.Min(MaxLevers - 3, shedRungs));
            ShedExhausted = shedExhausted;
            if (shedRungs == ShedRungs && holdFullRes == HoldFullRes && keepImageQuality == m_KeepImageQuality) return;
            // the effort as (foveation, resolution, shed, msaa) under the old layout
            float u = Effort;
            float a = Math.Min(u, FovEnd); u -= a;
            float b = Math.Min(u, ResEnd - FovEnd); u -= b;
            float c = Math.Min(u, ShedRungs); u -= c;
            float d = Math.Min(u, MsaaEnd - ShedEnd);
            bool resWas = ResEnd > FovEnd;
            ShedRungs = shedRungs; HoldFullRes = holdFullRes;
            m_KeepImageQuality = keepImageQuality;
            if (keepImageQuality) { a = 0f; d = 0f; Scale = 1f; }
            bool resNow = ResEnd > FovEnd;
            if (!resNow) b = 0f;
            else if (!resWas && (c > 0f || d > 0f)) b = ResWidth;   // a deeper view: keep what is shed, resolution at its floor
            c = Math.Min(c, ShedRungs);
            if (d > 0f) { c = ShedRungs; b = resNow ? ResWidth : 0f; }
            if (c > 0f && resNow) b = ResWidth;
            Effort = Clamp(a + b + c + d, 0f, MsaaEnd);
            // the stepped levers follow the new layout at once (foveation keeps its own state; shed rungs and MSAA moved)
            for (int i = 2; i < MaxLevers; i++) m_On[i] = false;
            Evaluate(force: true);
        }

        float OnAt(int i) => i == 0 ? FovMidAt : i == 1 ? FovHighAt : i < 2 + ShedRungs ? ResEnd + (i - 2) + 0.3f : ShedEnd + 0.5f;
        bool Exists(int i) => i <= 1 ? FovEnd > 0f : i < 2 + ShedRungs ? true : i == 2 + ShedRungs && MsaaEnd > ShedEnd;
        float OffAt(int i) => OnAt(i) - Hyst;
        static float DefaultSaving(int i) => i == 0 ? 1.06f : i == 1 ? 1.09f : 1.06f;   // MSAA: same floor; measured when it comes in

        /// <param name="dt">real frame interval (s)</param>
        /// <param name="gpuMs">the app's GPU time of the last frame (ms), negative when no source gives it</param>
        /// <returns>True when a stepped lever changed (a notice may be shown).</returns>
        public bool Tick(float dt, float gpuMs)
        {
            if (dt <= 0f || dt > 0.5f) return false;   // pauses, loading hitches, app switches
            m_Clock += dt;
            int changesBefore = Changes;
            bool late = dt * 1000f > FrameMs * 1.5f;
            if (gpuMs > 0f && !float.IsNaN(gpuMs) && !float.IsInfinity(gpuMs))
            {
                m_NoGpuFor = 0f;
                float a = 1f - (float)Math.Exp(-dt / 0.06f);
                GpuMs = GpuMs < 0f ? gpuMs : GpuMs + (gpuMs - GpuMs) * a;
            }
            else m_NoGpuFor += dt;

            float u = Effort;
            if (!Blind && GpuMs > 0f)
            {
                MeasureSavings();
                float g = GpuMs;
                // the trend over the last half second (a zoom that keeps getting heavier): act on where it will be in 0.4 s
                m_TrendClock += dt;
                if (m_TrendClock >= 0.25f) { m_TrendClock = 0f; m_Trend0 = m_Trend1; m_Trend1 = g; }
                float slope = m_Trend0 > 0f ? (g - m_Trend0) / 0.5f : 0f;
                float ahead = slope > 0f ? g + slope * 0.4f : g;
                if (g <= TargetMs && ahead > TargetMs)
                {
                    m_HeadroomFor = 0f;
                    u += RiseGain * 0.5f * Math.Min(1f, (ahead - TargetMs) / TargetMs) * dt;
                }
                else if (g > TargetMs)
                {
                    m_HeadroomFor = 0f;
                    float e = Math.Min(1f, (g - TargetMs) / TargetMs);
                    u += RiseGain * e * dt;
                }
                else if (g < RecoverMs)
                {
                    m_HeadroomFor += dt;
                    if (m_HeadroomFor >= HeadroomHold)
                    {
                        float rate = Math.Min(FallRate, 0.25f + 2f * (RecoverMs - g) / RecoverMs);
                        u = Descend(u, u - rate * dt, g);
                    }
                }
                else m_HeadroomFor = 0f;
            }
            else
            {
                // Frame times only: a late frame pushes the effort up; a long clean stretch probes it back down a little, and a
                // probe that is followed by a late frame is taken back and not tried again for a while.
                m_BlindWin += dt; if (late) m_BlindLate++;
                if (m_BlindWin >= 0.25f)
                {
                    if (m_BlindLate > 0)
                    {
                        u += 0.5f; m_BlindClean = 0f;
                        if (m_Clock - m_BlindProbeAt < 2f) m_BlindBlockUntil = m_Clock + ReleaseBlock;
                    }
                    else
                    {
                        m_BlindClean += m_BlindWin;
                        if (m_BlindClean >= 3f && m_Clock >= m_BlindBlockUntil && u > 0f) { u = Math.Max(0f, u - 0.4f); m_BlindClean = 0f; m_BlindProbeAt = m_Clock; }
                    }
                    m_BlindWin = 0f; m_BlindLate = 0;
                }
            }
            // the shed stage may hand over to MSAA only once the caller says it has nothing more to give
            float ceiling = ShedExhausted || ShedRungs == 0 ? MsaaEnd : Math.Max(Math.Min(Effort, MsaaEnd), ShedEnd - 0.01f);
            Effort = Clamp(u, 0f, ceiling);
            Evaluate(force: false);

            // smooth resolution: quick down (0.3 of range in about 0.15 s), gentle up
            float up = 0.4f * dt, down = 2f * dt;
            Scale = TargetScale < Scale ? Math.Max(TargetScale, Scale - down) : Math.Min(TargetScale, Scale + up);
            return Changes != changesBefore;
        }

        /// <summary>Lower the effort toward want, but not past a lever in whose release is predicted to fail or is blocked.</summary>
        float Descend(float u, float want, float g)
        {
            want = Math.Max(0f, want);
            for (int i = MaxLevers - 1; i >= 0; i--)
            {
                if (!m_On[i] || !Exists(i)) continue;
                float off = OffAt(i);
                if (want >= off || u < off) continue;
                float saving = Math.Max(DefaultSaving(i), m_Saved[i]);
                bool ok = g * saving < TargetMs * 0.94f && m_Clock >= m_BlockUntil[i];
                if (!ok) return Math.Max(want, off + 0.001f);
            }
            // the resolution range: do not give back more pixels than the headroom pays for
            if (want < ResEnd && u > FovEnd && ResEnd > FovEnd)
            {
                float p0 = Pixels(u), p1 = Pixels(want);
                if (p0 > 0f && g * p1 / p0 > TargetMs * 0.96f) return u;
            }
            return want;
        }

        float Pixels(float u)
        {
            if (ResEnd <= FovEnd) return 1f;
            float t = Clamp((u - FovEnd) / ResWidth, 0f, 1f);
            return 1f - t * (1f - MinScale * MinScale);
        }

        void Evaluate(bool force)
        {
            TargetScale = (float)Math.Sqrt(Pixels(Effort));
            for (int i = 0; i < MaxLevers; i++)
            {
                if (!Exists(i)) { m_On[i] = false; continue; }
                bool was = m_On[i];
                bool now = was ? Effort >= OffAt(i) : Effort >= OnAt(i);
                if (now == was) continue;
                m_On[i] = now;
                if (force) continue;
                Changes++;
                if (now)
                {
                    m_OnAt[i] = m_Clock; m_OnGpu[i] = GpuMs; m_OnEffort[i] = Effort; m_OnChanges[i] = Changes;
                    // it was let go a moment ago and is needed again: that release failed, keep it in for a while
                    if (m_Clock - m_OffAt[i] < 2.5f) m_BlockUntil[i] = m_Clock + ReleaseBlock;
                }
                else m_OffAt[i] = m_Clock;
                LastChange = Name(i) + (now ? " in" : " out");
            }
            FovStep = m_On[1] ? 2 : m_On[0] ? 1 : 0;
            int s = 0; for (int k = 0; k < ShedRungs; k++) if (m_On[2 + k]) s = k + 1;
            Shed = s;
            MsaaLow = m_On[2 + ShedRungs] && MsaaLever;
        }

        void MeasureSavings()
        {
            // what a lever saved, half a second after it came in - only when nothing else moved meanwhile (another lever, or the
            // resolution), else the saving of all of them would be booked on this one and hold it in for ever
            for (int i = 0; i < MaxLevers; i++)
            {
                if (!m_On[i] || m_OnGpu[i] <= 0f || m_Clock - m_OnAt[i] < 0.5f || m_Clock - m_OnAt[i] > 0.6f) continue;
                if (GpuMs > 0f && Changes == m_OnChanges[i] && Math.Abs(Effort - m_OnEffort[i]) < 0.1f && Math.Abs(Scale - TargetScale) < 0.005f)
                    m_Saved[i] = Clamp(m_OnGpu[i] / GpuMs, 1f, i <= 1 ? 1.25f : 1.4f);
            }
        }

        /// <summary>A modelled GPU for tests: load (ms at full quality) x (10 % fixed + 90 % per pixel), the per-pixel part times the
        /// viewport scale squared, x0.93 / x0.86 for foveation medium / high, x0.94 per shed rung, x0.85 for MSAA 2x.</summary>
        public static float ModelMs(float load, AnatomyFrameGuard g)
        {
            float pix = g.Scale * g.Scale;
            float fov = g.FovStep == 2 ? 0.86f : g.FovStep == 1 ? 0.93f : 1f;
            float shed = (float)Math.Pow(0.94, g.Shed);
            float msaa = g.MsaaLow ? 0.85f : 1f;
            return load * (0.1f + 0.9f * pix * fov * shed * msaa);
        }

        string Name(int i) => i == 0 ? "foveation medium" : i == 1 ? "foveation high" : i < 2 + ShedRungs ? "shed " + (i - 1) : "MSAA 2x";

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>The guard's state in one short phrase for the FPS line ("guard: res 84 %, fov high, shed 1, MSAA 2x"),
        /// appended digit by digit (no string made).</summary>
        public void AppendPhrase(StringBuilder b, bool on = true)
        {
            if (!on) { b.Append("guard OFF"); return; }
            b.Append("guard: ");
            if (FullQuality) { b.Append("full quality"); if (Blind) b.Append(" (frame times only)"); return; }
            bool any = false;
            if (Scale < 0.995f) { b.Append("res ").AppendNum(Mathf.RoundToInt(Scale * 100f)).Append(" %"); any = true; }
            if (FovStep > 0) { if (any) b.Append(", "); b.Append(FovStep == 2 ? "fov high" : "fov medium"); any = true; }
            if (Shed > 0) { if (any) b.Append(", "); b.Append("shed ").AppendNum(Shed); any = true; }
            if (MsaaLow) { if (any) b.Append(", "); b.Append("MSAA 2x"); }
            if (Blind) b.Append(" (frame times only)");
        }
    }

    // ---- the guard in the app: what it reads, and what it moves --------------------------------------------------------------
    public partial class AnatomyCubeSection
    {
        readonly AnatomyFrameGuard m_Guard = new AnatomyFrameGuard();
        public AnatomyFrameGuard FrameGuard => m_Guard;
        /// <summary>Where the guard's GPU time comes from now: "meta", "xr", "frame timing", "frame times only".</summary>
        public string GuardSource { get; private set; } = "none";
        /// <summary>The viewport scale the XR display reports as applied (-1 = no XR display), for the FPS line and the CSV.</summary>
        public float GuardViewportApplied { get; private set; } = -1f;
        /// <summary>True once the display was seen not to apply the viewport scale: the guard uses URP's render scale instead.</summary>
        public bool GuardViewportFallback { get; private set; }
        static readonly System.Collections.Generic.List<XRDisplaySubsystem> s_GuardDisplays = new System.Collections.Generic.List<XRDisplaySubsystem>();
        XRDisplaySubsystem m_GuardDisplay; float m_GuardDisplayAt = -10f;
        float m_GuardSetScale = 1f, m_GuardSetFov = -1f, m_GuardRenderScaleAt; int m_GuardViewportMiss, m_GuardMsaaHome; bool m_GuardMsaaSet, m_GuardCamDyn;
        float m_MetaAppGpuRaw = -1f;

        /// <summary>The running XR display (looked up again every 2 s while there is none).</summary>
        XRDisplaySubsystem GuardDisplay()
        {
            if (m_GuardDisplay != null && m_GuardDisplay.running) return m_GuardDisplay;
            // (no headset - the editor, the batch checks - nothing to look up: the subsystem list allocates, and this runs every frame)
            if (!XRSettings.isDeviceActive || Time.unscaledTime - m_GuardDisplayAt < 2f) return null;
            m_GuardDisplayAt = Time.unscaledTime; m_GuardDisplay = null;
            s_GuardDisplays.Clear(); SubsystemManager.GetSubsystems(s_GuardDisplays);
            foreach (var d in s_GuardDisplays) if (d.running) { m_GuardDisplay = d; break; }
            return m_GuardDisplay;
        }

        /// <summary>The best GPU time of the app's last frame: Meta's metrics, the XR display's own, Unity's frame timing (unless it
        /// reads like the frame interval, which on Quest it may be), or -1.</summary>
        /// <summary>Self-test only: a modelled GPU (AnatomyFrameGuard.ModelMs at this load, ms) stands in for the runtime's, and
        /// the guard runs as on the headset (72 Hz frames). Negative = off.</summary>
        public static float GuardFakeLoadMs = -1f;
        float GuardGpu(float dt, float frameTimingGpu)
        {
            if (GuardFakeLoadMs > 0f) { GuardSource = "test model"; return AnatomyFrameGuard.ModelMs(GuardFakeLoadMs, m_Guard); }
            CellMetaSample();   // Meta's per-frame metrics, app-wide (also the FPS line's numbers)
            if (m_MetaAppGpuRaw > 0f) { GuardSource = "meta"; return m_MetaAppGpuRaw; }
            float x = CellXrGpuMs();
            if (x > 0f) { GuardSource = "xr"; return x; }
            if (frameTimingGpu > 0f && frameTimingGpu < dt * 1000f * 0.97f) { GuardSource = "frame timing"; return frameTimingGpu; }
            GuardSource = "frame times only"; return -1f;
        }

        /// <summary>Each frame from Govern, in every view: configure the guard for what is on screen, feed it, apply it.</summary>
        void GuardTick(float dt, float frameTimingGpu)
        {
            float gpu = GuardGpu(dt, frameTimingGpu);
            if (CellularActive)
            {
                bool sharp = KrebsSharpView;
                m_Guard.Configure(3, sharp || CellBoxRealSize >= 0.5, keepImageQuality: sharp);
            }
            else if (CellMapActive) m_Guard.Configure(0, true);
            else if (MechActive) m_Guard.Configure(0, false);
            else m_Guard.Configure(1, true, m_Governor.Exhausted);                              // the anatomy governor is the shed stage
            if (GuardFakeLoadMs > 0f) dt = 1f / 72f;   // (the editor's own frames say nothing about a headset)
            if (m_Guard.Tick(dt, gpu)) Debug.Log($"[FrameGuard] {m_Guard.LastChange}: GPU {m_Guard.GpuMs:0.0} ms ({GuardSource}), effort {m_Guard.Effort:0.00}, res {m_Guard.Scale * 100f:0} %, fov {m_Guard.FovStep}, shed {m_Guard.Shed}/{m_Guard.ShedRungs}, MSAA {(m_Guard.MsaaLow ? 2 : 4)}x");
            m_Governor.AllowShed = m_Guard.Shed >= 1 || m_Guard.ShedRungs == 0;
            GuardApply();
        }

        // ---- 0.2.67: proactive quality at the tissue level, and resolution through URP's render scale ------------------------
        // Owner, 1 Dec 2026 (0.2.66 on the headset, Krebs fascicles: ~50 FPS, app GPU 17-18 ms at 98 % busy, 1680x1760, MSAA 4x):
        // "You can make it lower resolution ... and still show the real number." The reactive guard alone did not hold 72 there,
        // and which of its links failed is not known (metric, viewport scale not honoured, too slow, too little). So at the tissue
        // level of a film made of fibre bundles the quality is set BEFORE anything is measured - foveation high, render scale
        // 0.8, MSAA 2x - and the guard goes on down from there (to 0.7) if the GPU is still over. Left again with the level.
        // Resolution goes through URP's render scale (the eye buffers are reallocated: only at a level change or a guard step, in
        // 0.05 steps, never per frame); the eye viewport scale is only a fine control on top, once the display was seen to apply it.

        /// <summary>Render scale of the tissue level (URP asset), before the guard measures anything.</summary>
        public const float TissueRenderScale = 0.8f;
        /// <summary>True while a film is at its tissue level (box under 0.5 m, a film of fibre bundles / fascicles): proactive quality
        /// (above) and the one-layer drawing of the tissue (AnatomyCubeCellular.cs CellDrawAll). -cellNoTissueQ: never.</summary>
        public bool CellTissueQ { get; private set; }
        static bool? s_TissueQOffArg; static bool TissueQOff => s_TissueQOffArg ??= HasArg("-cellNoTissueQ");
        CellularFilm m_TissueQFilm; bool m_TissueQBundles;
        /// <summary>What the app asks of the headset now (also in the editor, where nothing is applied): the URP render scale, the
        /// eye viewport scale (1 = none), MSAA samples, foveation (0-1).</summary>
        public float QualityRenderScale { get; private set; } = 1f;
        public float QualityViewport { get; private set; } = 1f;
        public int QualityMsaa { get; private set; } = 4;
        public float QualityFoveation { get; private set; } = 0.25f;
        /// <summary>The URP render scale as applied (-1 before the first read), and the eye buffer the XR display allocated (px).</summary>
        public float GuardRenderScaleNow { get; private set; } = -1f;
        public int GuardEyeW { get; private set; }
        public int GuardEyeH { get; private set; }
        /// <summary>True once the display reported the viewport scale it was asked for (only then is it used as the fine control).</summary>
        public bool GuardViewportVerified { get; private set; }
        int m_GuardRsHome = -1; float m_GuardRsHomeScale = 1f;

        // Only the two fascicle sentences have permission to lower image quality in Krebs.
        bool KrebsSharpView => CellularActive && m_CellFilmId == CellKrebs &&
            (m_Cell == null || m_CellSeg < 0 || m_CellSeg >= m_Cell.Segs.Length ||
             (m_Cell.Segs[m_CellSeg].Id != "s3" && m_Cell.Segs[m_CellSeg].Id != "s4"));

        /// <summary>Each Cellular frame, before the draws: is the film at its tissue level? Engaged with the level's alpha over 0.1
        /// and the box under 0.5 m; let go once the level is gone or the box is over 0.6 m (no flicker at either edge).</summary>
        void CellTissueQTick()
        {
            var f = m_Cell;
            // (the bundles are prepared one mesh per frame after the film opens: looked for again twice a second until found)
            if (f != m_TissueQFilm || !m_TissueQBundles && Time.frameCount % 30 == 0)
            {
                m_TissueQFilm = f; m_TissueQBundles = false;
                if (f != null) foreach (var d in f.Draws) if (d.Fade == f.TissueLevel && (d.Bundle || d.BundleOpen || d.FibBody || d.Retired)) { m_TissueQBundles = true; break; }
            }
            bool can = CellularActive && !KrebsSharpView && f != null && m_TissueQBundles && !TissueQOff && f.TissueLevel >= 0 && f.TissueLevel < f.Levels.Length;
            bool now = CellTissueQ;
            if (!can) now = false;
            else
            {
                var lv = f.Levels[f.TissueLevel]; double box = CellBoxRealSize;
                if (!now && lv.Vis && lv.Alpha > 0.1f && box < 0.5) now = true;
                else if (now && (!lv.Vis || box > 0.6)) now = false;
            }
            if (now == CellTissueQ) return;
            CellTissueQ = now;
            Debug.Log($"[FrameGuard] tissue level {(now ? "in" : "out")} ({m_CellFilmId}, box {CellularFilm.UnitStr(CellBoxRealSize)}): {(now ? $"foveation high, render scale {TissueRenderScale:0.00}, MSAA 2x, one layer per pixel" : "full quality again")}");
        }

        /// <summary>The guard's resolution (1 -> 0.7) on top of the tissue level's 0.8: 1 -> 0.8, 0.7 -> 0.7 (linear).</summary>
        float GuardEffectiveScale()
        {
            float s = m_Guard.Scale, lo = m_Guard.MinScale, base0 = CellTissueQ ? TissueRenderScale : 1f;
            return base0 >= 0.999f ? s : lo + (s - lo) * (base0 - lo) / (1f - lo);
        }

        void GuardApply()
        {
            if (AnatomyEdition.Desktop) return;
            // what is wanted (also in the editor: the self-test reads it)
            float fov = CellTissueQ ? Mathf.Max(m_Guard.Foveation, m_Guard.HighFoveation) : m_Guard.Foveation;
            float eff = GuardEffectiveScale();
            float step = Mathf.Clamp(Mathf.Ceil(eff * 20f - 0.25f) / 20f, m_Guard.MinScale, 1f);
            if (CellTissueQ) step = Mathf.Min(step, TissueRenderScale);
            bool vpUse = GuardViewportVerified || !GuardViewportFallback;
            float vp = vpUse ? Mathf.Clamp(eff / step, 0.5f, 1f) : 1f;
            if (vp > 0.995f) vp = 1f;
            QualityFoveation = fov; QualityRenderScale = step; QualityViewport = vp;
            var urp = GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (urp != null && m_GuardRsHome < 0) { m_GuardRsHome = urp.msaaSampleCount; m_GuardRsHomeScale = urp.renderScale; }
            int home = m_GuardRsHome > 0 ? m_GuardRsHome : 4;
            QualityMsaa = m_Guard.MsaaLow || CellTissueQ ? Mathf.Min(2, home) : home;
            if (fov != m_GuardSetFov) { m_GuardSetFov = fov; XrFrameLock.FoveationOverride = fov; XrFrameLock.PushFoveation(); }
            if (urp != null) GuardRenderScaleNow = urp.renderScale;
            var d = GuardDisplay();
            if (d == null) { GuardViewportApplied = -1f; return; }   // the editor without a headset: nothing to scale (and the URP asset is a file here)
            if (!m_GuardCamDyn) { var cam = Camera.main; if (cam != null) { cam.allowDynamicResolution = true; m_GuardCamDyn = true; } }
            if (urp != null && !Application.isEditor)
            {
                // render scale: down at once (at most every 0.5 s), up only after 2 s; a tissue level change goes at once
                float cur = urp.renderScale, target = Mathf.Min(step, m_GuardRsHomeScale);
                bool levelChange = CellTissueQ != m_GuardRsTissue; m_GuardRsTissue = CellTissueQ;
                float since = Time.unscaledTime - m_GuardRenderScaleAt;
                if (Mathf.Abs(target - cur) > 0.001f && (levelChange || KrebsSharpView || (target < cur ? since > 0.5f : since > 2f))) { urp.renderScale = target; m_GuardRenderScaleAt = Time.unscaledTime; }
                if (urp.msaaSampleCount != QualityMsaa) urp.msaaSampleCount = QualityMsaa;
                GuardRenderScaleNow = urp.renderScale;
            }
            // the eye viewport scale: the fine control between two render scale steps, only where the display applies it
            if (vpUse)
            {
                if (Mathf.Abs(vp - m_GuardSetScale) > 0.004f || (vp == 1f && m_GuardSetScale != 1f)) { m_GuardSetScale = vp; XRSettings.renderViewportScale = vp; d.scaleOfAllViewports = vp; m_GuardViewportMiss = 0; }
                GuardViewportApplied = d.appliedViewportScale;
                if (m_GuardSetScale < 0.99f)
                {
                    if (Mathf.Abs(GuardViewportApplied - m_GuardSetScale) <= 0.01f) { if (!GuardViewportVerified) Debug.Log($"[FrameGuard] the XR display applies the viewport scale ({GuardViewportApplied:0.00})"); GuardViewportVerified = true; m_GuardViewportMiss = 0; }
                    else if (!GuardViewportVerified && ++m_GuardViewportMiss > 90) GuardUseRenderScale();
                }
            }
            else GuardViewportApplied = d.appliedViewportScale;
            // the eye buffer as the display allocated it (render scale included), twice a second
            if (Time.unscaledTime - m_GuardEyeAt > 0.5f)
            {
                m_GuardEyeAt = Time.unscaledTime;
                try { if (d.GetRenderPassCount() > 0) { d.GetRenderPass(0, out var pass); GuardEyeW = pass.renderTargetDesc.width; GuardEyeH = pass.renderTargetDesc.height; } } catch { }
            }
        }
        bool m_GuardRsTissue; float m_GuardEyeAt = -10f;

        void GuardUseRenderScale()
        {
            GuardViewportFallback = true;
            XRSettings.renderViewportScale = 1f; var d = GuardDisplay(); if (d != null) d.scaleOfAllViewports = 1f; m_GuardSetScale = 1f;
            Debug.LogWarning($"[FrameGuard] the XR display does not apply the viewport scale (asked {m_Guard.Scale:0.00}, applied {GuardViewportApplied:0.00}): resolution through URP's render scale only");
        }

        /// <summary>The real numbers for the FPS line: eye buffer, render scale, applied viewport, MSAA, FFR read back, Meta app GPU,
        /// the guard's source (digit by digit, no string made).</summary>
        public void AppendQualityFacts(StringBuilder b, int eyeW, int eyeH, int msaa)
        {
            int w = GuardEyeW > 0 ? GuardEyeW : eyeW, h = GuardEyeH > 0 ? GuardEyeH : eyeH;
            if (w > 0) b.Append("eye ").AppendNum(w).Append('x').AppendNum(h); else b.Append("eye n/a");
            float rs = GuardRenderScaleNow > 0f ? GuardRenderScaleNow : QualityRenderScale;
            b.Append("  render ").AppendNum(Mathf.RoundToInt(rs * 100f)).Append(" %");
            if (GuardViewportApplied > 0f) b.Append("  viewport ").AppendNum(Mathf.RoundToInt(GuardViewportApplied * 100f)).Append(GuardViewportVerified ? " % applied" : GuardViewportFallback ? " % (ignored)" : " %");
            b.Append("  MSAA ").AppendNum(msaa).Append('x');
            b.Append("  FFR ");
            if (XrFrameLock.FoveationFbReadback >= 0) b.AppendNum(XrFrameLock.FoveationFbReadback); else b.Append("n/a");
            b.Append("  app GPU ");
            if (MetaSeen) b.AppendFixed1(MetaAppGpuMs).Append(" ms"); else b.Append("n/a");
            b.Append("  (guard: ").Append(GuardSource).Append(')');
            if (CellTissueQ) b.Append("  TISSUE Q");
        }

        /// <summary>For the editor test: apply a viewport scale the way the XR display does (a sub-rectangle of the eye texture,
        /// from the bottom left), on a camera without XR.</summary>
        public static void GuardEmulateViewport(Camera cam, float scale) => cam.rect = new Rect(0f, 0f, scale, scale);
    }
}
