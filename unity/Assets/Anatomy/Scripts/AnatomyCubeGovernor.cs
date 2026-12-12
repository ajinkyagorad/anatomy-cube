using System;

namespace Anatomy
{
    /// <summary>
    /// Holds the cube viewer at the display rate by trading quality for frame time.
    ///
    /// Frame rate is the hard constraint (a Quest app that cannot hold its refresh rate does
    /// not pass store review); everything else is negotiable. The governor watches frame
    /// times in half-second windows and walks one ladder in both directions:
    ///
    ///   down (a window misses):  1 X-ray ghost -> solid section    (overdraw is the costliest scheme)
    ///                            2 hide the translucent skin shell
    ///                            3 triangle budget x0.8 per step, down to <see cref="MinBudget"/>
    ///                            4 foveation high
    ///                            5 eye resolution 0.8
    ///   up   (sustained headroom): the same rungs in reverse, the budget by additive steps,
    ///                            never past 95% of the last budget that failed, for a while.
    ///
    /// Two rules keep it from oscillating (both found by the simulation):
    ///  - the budget only grows while it BINDS (the box is being held smaller than asked), so
    ///    every increase is tested at once instead of piling up unused while the user looks
    ///    at a sparse region, then failing all together on the next dense one;
    ///  - a rung that causes a miss within 3 s of being restored stays down for 30 s.
    ///
    /// That is AIMD (multiplicative decrease, additive increase): it backs off quickly when
    /// frames are lost and probes upward slowly, so it settles just under what the GPU can
    /// do for whatever the user is looking at instead of oscillating.
    ///
    /// Pure logic with no Unity calls, so the editor can drive it with a simulated GPU and
    /// check it converges (AnatomyCubeGovernorSimulation).
    /// </summary>
    public class AnatomyCubeGovernor
    {
        public float TargetHz = 72f;
        /// <summary>A window counts as missed when it averages below this, or drops frames.</summary>
        public float FloorFps = 71f;
        // 0.2.0 started at 800k and cut by x0.8 per half second; on a headset that was several
        // seconds deep in red before it caught up. Start lower, decide every quarter second,
        // and cut in proportion to how far over the frame budget the window was.
        public int MaxBudget = 800_000, MinBudget = 140_000, StartBudget = 300_000;
        public int BudgetStep = 30_000;
        public float Window = 0.25f;         // seconds per decision
        public float HeadroomHold = 2.5f;    // clean seconds before probing upward
        public float CeilingMemory = 30f;    // seconds a failed budget caps the probe
        public float BlindHeadroomHold = 6f; // probe interval when no GPU time is reported
        public float RungBlock = 30f;        // seconds a rung that failed on restore stays down
        /// <summary>Whether the last rungs (foveation high, resolution 80 %) may be used. Round 10 (owner: "it is not sharp any
        /// more ... menus are blurry ... do not let UI eat the render budget"): Anatomy Cube turns them off and holds the
        /// rate with detail alone.</summary>
        public bool SharpnessRungs = true;
        /// <summary>A probe never goes back above this fraction of the last budget that failed (while it is remembered).</summary>
        public float CeilingFactor = 0.95f;

        public enum Rung { None, Ghost, Skin, Budget, Foveation, Resolution }

        /// <summary>0.2.66: whether this ladder may step DOWN now. The app's frame guard (AnatomyFrameGuard) owns the GPU time and
        /// hands the ladder the shed stage only after its pixel levers (foveation) are in; stepping up is never held back.</summary>
        public bool AllowShed = true;
        /// <summary>Nothing left to give: the budget at its floor and the skin hidden (the guard may then go on to MSAA).</summary>
        public bool Exhausted => Budget <= MinBudget && !SkinAllowed;

        public int Budget { get; private set; }
        public bool GhostAllowed { get; private set; } = true;
        public bool SkinAllowed { get; private set; } = true;
        public bool HighFoveation { get; private set; }
        public bool LowResolution { get; private set; }
        /// <summary>True for the window after any miss: asset streaming should slow down.</summary>
        public bool UnderPressure { get; private set; }
        /// <summary>Human-readable reason for the last downgrade, for the user notice.</summary>
        public string LastChange { get; private set; } = "";
        public int Changes { get; private set; }
        public float SmoothedMs { get; private set; }

        float m_WinTime, m_WinMs;
        int m_WinFrames, m_WinDropped;
        float m_Clean, m_SinceFail = 1e9f, m_FailedBudget = float.MaxValue;
        float m_GpuMs = -1f;
        Rung m_LastRestored = Rung.None; float m_SinceRestore = 1e9f;
        readonly float[] m_BlockedUntil = new float[6];
        float m_Clock;

        public AnatomyCubeGovernor() { Budget = StartBudget; }

        public void Reset()
        {
            Budget = StartBudget; GhostAllowed = SkinAllowed = true; HighFoveation = LowResolution = false;
            m_WinTime = m_WinMs = 0f; m_WinFrames = m_WinDropped = 0; m_Clean = 0f;
            m_SinceFail = 1e9f; m_FailedBudget = float.MaxValue; UnderPressure = false;
            m_LastRestored = Rung.None; m_SinceRestore = 1e9f; Array.Clear(m_BlockedUntil, 0, m_BlockedUntil.Length);
        }

        /// <param name="dt">Frame delta in seconds. On a headset this is compositor-paced, so a
        /// missed frame shows up as a long delta even when the GPU time is not available.</param>
        /// <param name="gpuMs">GPU time from FrameTimingManager, or a negative value if unknown.</param>
        /// <param name="ghostWanted">Whether the user currently asks for the X-ray scheme.</param>
        /// <param name="budgetBinding">Whether the triangle budget is what limits the box right now.</param>
        /// <returns>True when a setting changed this frame.</returns>
        public bool Tick(float dt, float gpuMs, bool ghostWanted, bool budgetBinding)
        {
            if (dt <= 0f || dt > 0.5f) return false;   // pauses, loading hitches, app switches
            float frameBudget = 1f / TargetHz;
            m_WinTime += dt; m_WinMs += dt * 1000f; m_WinFrames++;
            // Half a refresh late is a dropped frame on a vsync-locked compositor.
            if (dt > frameBudget * 1.5f) m_WinDropped++;
            if (gpuMs >= 0f) m_GpuMs = m_GpuMs < 0f ? gpuMs : m_GpuMs * 0.8f + gpuMs * 0.2f;
            m_SinceFail += dt; m_SinceRestore += dt; m_Clock += dt;

            // A dropped frame right after a restore is that restore failing: undo it now
            // rather than at the end of the window, so a failed probe costs a frame or two.
            if (dt > frameBudget * 1.5f && m_LastRestored != Rung.None && m_SinceRestore < 1f)
            {
                RevertLastRestore();
                m_WinTime = m_WinMs = 0f; m_WinFrames = m_WinDropped = 0;
                m_Clean = 0f;
                return true;
            }
            if (m_WinTime < Window) return false;

            float avgMs = m_WinMs / m_WinFrames;
            SmoothedMs = SmoothedMs <= 0f ? avgMs : SmoothedMs * 0.7f + avgMs * 0.3f;
            // 0.2.3: the budget is the WHOLE frame's triangles (lens + context + spotlight), and
            // the owner's rule is never below 70: any dropped frame in a window, or a GPU that
            // is already at 92 % of the frame, counts as a miss before the user can see it.
            bool gpuTight = m_GpuMs > 0f && m_GpuMs > frameBudget * 1000f * 0.92f;
            bool missed = avgMs > 1000f / FloorFps || m_WinDropped >= 1 || gpuTight;
            float winTime = m_WinTime;
            m_WinTime = m_WinMs = 0f; m_WinFrames = m_WinDropped = 0;
            UnderPressure = missed;

            if (missed && !AllowShed)
            {
                // the frame guard is still bringing in its own levers: not this ladder's turn (a miss still blocks probing up)
                m_Clean = 0f;
                return false;
            }
            if (missed)
            {
                m_Clean = 0f;
                m_SinceFail = 0f;
                m_FailedBudget = Budget;
                // The last restore did this: put that rung back down and keep it there.
                if (m_LastRestored != Rung.None && m_SinceRestore < 3f)
                    m_BlockedUntil[(int)m_LastRestored] = m_Clock + RungBlock;
                m_LastRestored = Rung.None;
                return StepDown(ghostWanted, avgMs / (1000f / TargetHz));
            }

            m_Clean += winTime;
            // Probe upward only after sustained clean time, and only if the GPU (when it
            // reports at all) has real headroom: a vsync-locked delta cannot show headroom.
            bool headroom = m_GpuMs < 0f || m_GpuMs < frameBudget * 1000f * 0.75f;
            float hold = m_GpuMs < 0f ? BlindHeadroomHold : HeadroomHold;
            if (m_Clean >= hold && headroom)
            {
                m_Clean = 0f;
                return StepUp(budgetBinding);
            }
            return false;
        }

        /// <param name="over">Window average over the frame budget: 1.0 = exactly on time.</param>
        bool StepDown(bool ghostWanted, float over = 1.1f)
        {
            Changes++;
            // A badly overloaded window (a dense region, a demo just started) drops the
            // cosmetic rungs and cuts detail in the same step instead of one per window.
            bool severe = over > 1.3f;
            if (!severe)
            {
                if (ghostWanted && GhostAllowed) { GhostAllowed = false; LastChange = "X-ray off"; return true; }
                if (SkinAllowed) { SkinAllowed = false; LastChange = "skin hidden"; return true; }
            }
            if (Budget > MinBudget)
            {
                float factor = severe ? Math.Max(0.45f, Math.Min(0.8f, 0.85f / over)) : Math.Max(0.6f, Math.Min(0.85f, 0.92f / over));
                Budget = Math.Max(MinBudget, (int)(Budget * factor));
                LastChange = severe ? $"detail {Budget / 1000}k (fast)" : $"detail {Budget / 1000}k";
                if (severe) { GhostAllowed = false; SkinAllowed = false; }
                return true;
            }
            if (SharpnessRungs && !HighFoveation) { HighFoveation = true; LastChange = "foveation high"; return true; }
            if (SharpnessRungs && !LowResolution) { LowResolution = true; LastChange = "resolution 80%"; return true; }
            Changes--;
            LastChange = "at minimum";
            return false;
        }

        void RevertLastRestore()
        {
            var r = m_LastRestored;
            m_LastRestored = Rung.None;
            m_SinceFail = 0f;
            switch (r)
            {
                case Rung.Budget:
                    // The budget's ceiling memory blocks the same step from being retried.
                    m_FailedBudget = Budget;
                    Budget = Math.Max(MinBudget, Budget - BudgetStep);
                    return;
                case Rung.Skin: SkinAllowed = false; break;
                case Rung.Ghost: GhostAllowed = false; break;
                case Rung.Foveation: HighFoveation = true; break;
                case Rung.Resolution: LowResolution = true; break;
                default: return;
            }
            m_BlockedUntil[(int)r] = m_Clock + RungBlock;
        }

        bool Open(Rung r) => m_Clock >= m_BlockedUntil[(int)r];

        bool Restored(Rung r) { m_LastRestored = r; m_SinceRestore = 0f; return true; }

        bool StepUp(bool budgetBinding)
        {
            // Reverse order: restore what was taken last first.
            if (LowResolution && Open(Rung.Resolution)) { LowResolution = false; return Restored(Rung.Resolution); }
            if (HighFoveation && Open(Rung.Foveation)) { HighFoveation = false; return Restored(Rung.Foveation); }
            float ceiling = m_SinceFail < CeilingMemory ? m_FailedBudget * CeilingFactor : MaxBudget;
            if (budgetBinding && Budget < MaxBudget && Budget + BudgetStep <= ceiling)
            {
                Budget = Math.Min(MaxBudget, Budget + BudgetStep);
                return Restored(Rung.Budget);
            }
            // Cosmetic rungs come back when the budget is near where it started, or when it
            // is not what limits the view at all (a sparse region needs less than it has).
            if (Budget >= StartBudget * 0.9f || !budgetBinding)
            {
                if (!SkinAllowed && Open(Rung.Skin)) { SkinAllowed = true; return Restored(Rung.Skin); }
                if (!GhostAllowed && Open(Rung.Ghost)) { GhostAllowed = true; return Restored(Rung.Ghost); }
            }
            return false;
        }
    }
}
