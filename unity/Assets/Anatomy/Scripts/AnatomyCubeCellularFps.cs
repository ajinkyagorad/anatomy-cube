using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR frame rate (owner, 0.2.54 headset test, 16 Nov: 20-30 FPS at the capillaries, the step into one fibre, the disc of
    /// fibres seen end-on, and the striations; "the rule is FPS never below 72").
    ///
    ///  1. The cost cuts, each behind its own switch so the self-test can measure with and without it:
    ///     - CellNoKill: draws that need no discard use the shader variant without one (CELL_NOKILL). On the headset's tiled GPU a
    ///       draw that may discard and writes depth is shaded BEFORE its depth test, so every layer of a fibre bundle or a
    ///       myofibril block was shaded (up to about 7 per box pixel at the disc of fibres, 4 among the myofibrils), and the
    ///       depth-first pass did not help. The view cube and the two cut
    ///       planes are hardware clip distances in both variants: the picture is the same pixel for pixel.
    ///     - CellFadeDepth (OFF by default: it changes how a fade looks, so it waits for the headset numbers): a solid level that
    ///       is still faint (fading in or out, alpha 0.6 or less) is blended with every one of its layers stacked. With the switch
    ///       on it is laid into depth just before it is drawn and drawn after everything else, so only its own nearest surface
    ///       shows - what the level will look like when it is fully in - at the same alpha. The self-test measures both.
    ///  2. The per-step frame-rate record: per narrated sentence, frames, mean and lowest FPS, GPU and CPU time where the runtime
    ///     gives them; the slowest step so far on the FPS line; a summary panel of the three slowest at the end or on STOP; one
    ///     CSV row per step in Application.persistentDataPath/cellular-fps.csv. Nothing is allocated per frame.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // ---- 1. the cost cuts --------------------------------------------------------------------------------------------------

        /// <summary>Draws that need no discard use the discard-free shader variant (the GPU depth-tests them before shading).</summary>
        public static bool CellNoKill = true;
        /// <summary>A faint solid level shows its nearest surface only (depth first, drawn last) instead of all its layers stacked.
        /// ON since the frame budget (17 Nov evening): a level fading in or out under 0.6 alpha was every layer of it blended at
        /// once - 50 to 60 layers deep through the fibre block as the thigh gives way to the fascicles (Krebs s3), the steps the
        /// owner measured at 14-38 FPS. Its nearest surface at the same alpha is what the level looks like once it is in.</summary>
        public static bool CellFadeDepth = true;
        /// <summary>The highest alpha at which a fading solid level is drawn depth-first and last (above it: blended with depth, as before).</summary>
        public const float CellFadeDepthBelow = 0.6f;

        /// <summary>
        /// A translucent surface the eye looks THROUGH crosses it twice - in, and out again - so every pixel of it was two blended
        /// layers of the same colour at alpha a. One layer at 1-(1-a)^2 is the same pixel: (1-a)^2 of what is behind shows either
        /// way, and the shader lights both faces alike (two-sided: the normal is turned to the eye). So where nothing can stand
        /// between the two faces, only one face of each crossing is drawn (the culled side of a closed surface), at that alpha:
        ///  - the membrane sheets (a box 3-4 nm thick across a 100-300 nm box, at 0.16) - the 18 Nov frame budget's lean-in fails
        ///    were these sheets, both faces, over a third of the eye;
        ///  - a protein's own closed surface (nothing is inside a protein), e.g. the pentose film's 444 haemoglobins thinned to 0.14.
        /// Only for closed (watertight) meshes, untextured, one colour; never additive or a bubble. What can differ: a few pixels
        /// where a sheet or a protein is cut open by the box wall (the open side has no second face), and the 3-4 nm band inside a
        /// sheet where a protein crosses it.
        /// OFF (m3, 18 Nov): the self-test rendered every step with it on and off - the sheets are seen at grazing angles, where the
        /// box's wall cuts one face away over a band of 10 % of the box (the eye sees one face there, not two, and the culled one
        /// was the one left): a mean difference of 2-12 of 255 and up to 10 % of the box's pixels off by more than 40, against
        /// the 1.5 / 1 % batch L2 is held to. A visible change: the frame budget measures it as an option for the owner only.
        /// </summary>
        public static bool CellOneFace;
        /// <summary>NOT ON in the app (it changes the look): the translucent context shell (the body's muscles at 0.22 round the
        /// kidney and the fat) drawn as its nearest surface only, depth first and last, like a fading level (CellFadeDepth). The
        /// self-test's frame budget turns it on only to measure what it would save and to picture what it would change.</summary>
        public static bool CellCtxNearest;
        /// <summary>A translucent context shell: Krebs' own (Context), or a data film's draw of the body's muscles as context.</summary>
        static bool CellIsShell(CellularFilm.Draw d) => d.Transparent && !d.Additive && (d.Context || d.Name != null && d.Name.IndexOf("context", StringComparison.OrdinalIgnoreCase) >= 0 && d.Name.IndexOf("body/", StringComparison.Ordinal) >= 0);
        /// <summary>Draws given one face this frame (CellDrawAll), for the self-test.</summary>
        public int CellOneFaceDraws { get; private set; }
        static readonly Dictionary<Mesh, bool> s_CellWatertight = new Dictionary<Mesh, bool>();

        bool CellOneFaceOk(CellularFilm.Draw d)
        {
            if (d.OneFace != 0) return d.OneFace > 0;
            d.OneFace = -1;
            if (d.Additive || d.Bubble || d.Tex != null || d.VertexColour || d.InstanceColours != null || d.HoleR > 0f || d.Mesh == null || d.Count < 1) return false;
            if (d.Cut || d.MitoClip || d.Unlit && d.Glow != null && d.Glow.Length > 0) return false;   // (cut open by a plane: its far side shows through the cut)
            bool protein = d.Prot != null || !string.IsNullOrEmpty(d.PickKey) && !d.PickKey.StartsWith("met:", StringComparison.Ordinal);
            var b = d.Mesh.bounds.extents; var L = d.Local != null && d.Local.Length > 0 ? d.Local[0] : Matrix4x4.identity;
            var e = new[] { b.x * L.GetColumn(0).magnitude, b.y * L.GetColumn(1).magnitude, b.z * L.GetColumn(2).magnitude }; Array.Sort(e);
            bool thin = e[1] > 0f && e[0] < 0.15f * e[1];
            if (!protein && !thin) return false;
            if (!CellWatertight(d.Mesh) || d.Thin != null && !CellWatertight(d.Thin)) return false;
            if (d.Perf != null) { foreach (var v in d.Perf.Lods) if (v.Mesh != null && !CellWatertight(v.Mesh)) return false; if (d.Perf.Base?.Mesh != null && !CellWatertight(d.Perf.Base.Mesh)) return false; }
            d.OneFace = 1; return true;
        }

        /// <summary>Every edge (positions welded) is used by exactly two triangles: a closed surface, crossed in and out.</summary>
        static bool CellWatertight(Mesh m)
        {
            if (m == null) return false;
            if (s_CellWatertight.TryGetValue(m, out bool ok)) return ok;
            ok = false;
            if (m.isReadable && m.vertexCount <= 200000)
            {
                var v = m.vertices; var size = m.bounds.size; float q = Mathf.Max(1e-6f, Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * 1e-5f);
                var weld = new Dictionary<(long, long, long), int>(); var id = new int[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    var key = ((long)Mathf.Round(v[i].x / q), (long)Mathf.Round(v[i].y / q), (long)Mathf.Round(v[i].z / q));
                    if (!weld.TryGetValue(key, out id[i])) weld[key] = id[i] = weld.Count;
                }
                var edges = new Dictionary<long, int>(); ok = true;
                for (int sm = 0; sm < m.subMeshCount && ok; sm++)
                {
                    var t = m.GetTriangles(sm);
                    for (int k = 0; k + 2 < t.Length; k += 3)
                        for (int j = 0; j < 3; j++)
                        {
                            int a = id[t[k + j]], c = id[t[k + (j + 1) % 3]]; if (a == c) continue;
                            long key = a < c ? (long)a << 32 | (uint)c : (long)c << 32 | (uint)a;
                            edges.TryGetValue(key, out int n); edges[key] = n + 1;
                        }
                }
                foreach (var n in edges.Values) if (n != 2) { ok = false; break; }
                ok &= edges.Count > 0;
            }
            s_CellWatertight[m] = ok; return ok;
        }

        Material m_CellFadeLate, m_CellFadeLateCull, m_CellPreLate, m_CellPreLateCull;
        Material[] m_CellFastMats = new Material[0], m_CellKillMats = new Material[0];

        /// <summary>After BuildCellMaterials: every film material gets the discard-free variant; its twin (a copy taken before the
        /// keyword) keeps the old one for what must still discard - the sphere region, the soft edge, the hole in the section.</summary>
        void CellBuildFastMaterials(Material src)
        {
            m_CellFadeLate = CellMaterial("Cellular faint level", src, true, false, false, (int)RenderQueue.Transparent + 30);
            m_CellFadeLateCull = new Material(m_CellFadeLate) { name = "Cellular faint level, closed" }; m_CellFadeLateCull.SetFloat("_Cull", (float)CullMode.Front);
            m_CellPreLate = new Material(m_CellPre) { name = "Cellular faint level, depth first", renderQueue = (int)RenderQueue.Transparent + 29 };
            m_CellPreLateCull = new Material(m_CellPreCull) { name = "Cellular faint level, depth first, closed", renderQueue = (int)RenderQueue.Transparent + 29 };
            var fast0 = new[] { m_CellOpaque, m_CellFadeZ, m_CellFade, m_CellAdd, m_CellOpaqueCull, m_CellFadeZCull, m_CellFadeCull, m_CellPre, m_CellPreCull,
                               m_CellFadeLate, m_CellFadeLateCull, m_CellPreLate, m_CellPreLateCull };
            var bundle = CellBundleMaterials();   // (the packed bundles' front-face and back-face twins: AnatomyCubeCellularBundle.cs)
            var fast = new Material[fast0.Length + bundle.Length]; fast0.CopyTo(fast, 0); bundle.CopyTo(fast, fast0.Length);
            var kill = new Material[fast.Length];
            for (int i = 0; i < fast.Length; i++)
            {
                kill[i] = new Material(fast[i]) { name = fast[i].name + " (discard)" };
                fast[i].EnableKeyword("CELL_NOKILL");
            }
            m_CellFastMats = fast; m_CellKillMats = kill;
            // The self-test's count: every material that shades a colour (the depth-first ones have no colour to count).
            var count = new List<Material>();
            for (int i = 0; i < fast.Length; i++)
                if (fast[i].GetFloat("_Pre") < 0.5f) { count.Add(fast[i]); count.Add(kill[i]); }
            if (m_CellAtomMat != null && m_CellAtomMat.HasProperty("_SrcBlend")) count.Add(m_CellAtomMat);   // the dot clouds and the atoms on demand
            m_CellCountMats = count.ToArray(); m_CellCountBlend = new Vector2[m_CellCountMats.Length];
        }

        /// <summary>The material to draw with: the discard-free one, or its twin that may discard.</summary>
        Material CellK(Material m, bool kill)
        {
            if (!kill) return m;
            for (int i = 0; i < m_CellFastMats.Length; i++) if (ReferenceEquals(m_CellFastMats[i], m)) return m_CellKillMats[i];
            return m;
        }

        /// <summary>Only these still need a discard: the sphere region and the soft edge (not planes), the hole of the cross-section
        /// (a circle), and the old way of drawing kept for the self-test's comparisons.</summary>
        bool CellNeedsKill(CellularFilm.Draw d, bool softNow) => !CellNoKill || CellLegacyDraw || CellSphere || softNow || d.HoleR > 0f;

        bool CellFadeSolid(CellularFilm.Draw d, bool blend, float levelAlpha) =>
            CellFadeDepth && !CellLegacyDraw && blend && !d.Transparent && !d.Additive && !d.Bubble && levelAlpha <= CellFadeDepthBelow;

        // ---- per-frame string and list work the film used to allocate --------------------------------------------------------

        readonly List<(string g, int pr)> m_CellRingList = new List<(string, int)>();
        static readonly Comparison<(string g, int pr)> s_CellByPriority = (a, b) => b.pr.CompareTo(a.pr);
        readonly List<(CellularFilm.Label label, Vector3 target)> m_CellCalloutItems = new List<(CellularFilm.Label, Vector3)>();
        static readonly Dictionary<string, string> s_CellSaid = new Dictionary<string, string>();

        /// <summary>CellularFilm.Say (the spoken form of a sentence), made once per sentence.</summary>
        static string CellSaid(string s)
        {
            if (!s_CellSaid.TryGetValue(s, out var t)) s_CellSaid[s] = t = CellularFilm.Say(s);
            return t;
        }

        // Krebs' cycle panel: what its numbers say now (the text is made again only when one changes)
        readonly int[] m_CellCycleShown = { -1, -1, -1, -1, -1, -1, -1, -1 }, m_CellFlowShown = { -1, -1, -1, -1, -1, -1, -1, -1 };
        int m_CellCycleEvents = -1, m_CellCycleTrackKey = -1;

        readonly Dictionary<CellularFilm.Picture, string> m_CellPicKeys = new Dictionary<CellularFilm.Picture, string>();
        /// <summary>A micrograph's cache key (film/key), made once per picture.</summary>
        string CellPicKey(CellularFilm.Picture pic)
        {
            if (!m_CellPicKeys.TryGetValue(pic, out var k)) m_CellPicKeys[pic] = k = m_CellFilmId + "/" + pic.Key;
            return k;
        }

        string m_CellSideKeyStr = "", m_CellSideKeyInfo, m_CellSideKeyLevel; int m_CellSideKeyPanel = -1;
        /// <summary>The side panel's content key ("i" + card, "a" + level, "f", "s" or ""), as one string while nothing changes.</summary>
        string CellSideKey(string levelName)
        {
            if (ReferenceEquals(m_CellSideKeyInfo, m_CellInfo) && m_CellSideKeyPanel == CellSidePanel && ReferenceEquals(m_CellSideKeyLevel, levelName)) return m_CellSideKeyStr;
            m_CellSideKeyInfo = m_CellInfo; m_CellSideKeyPanel = CellSidePanel; m_CellSideKeyLevel = levelName;
            m_CellSideKeyStr = m_CellInfo != null ? "i" + m_CellInfo : CellSidePanel == 1 ? "a" + levelName : CellSidePanel == 2 ? "f" : CellSidePanel == 3 ? "s" : "";
            return m_CellSideKeyStr;
        }

        // ---- 2. the per-step frame-rate record ----------------------------------------------------------------------------------

        /// <summary>A frame longer than this missed the 72 Hz display (13.9 ms) by a clear margin.</summary>
        const float CellLateFrame = 1f / 72f * 1.12f;

        struct CellFpsRow
        {
            public int Frames, Late, Stalls, GpuN, GpuFtN, CpuN, CpuRN, Draws, Tris, Blended, Shed, Inst, Verts, GuardOff, TrisAll, MetaN;
            public double Sec, Gpu, GpuFt, Cpu, CpuR, CpuW, MGpu, MCpu, MCGpu, MUtil, MCpuW; public float MDropped0, MDropped1;
            public float Worst, MinWin, GpuMax, CpuMax;
            public string Level;
            // 0.2.66: the frame guard per step (AnatomyFrameGuard.cs): viewport scale mean / lowest, foveation step and MSAA 2x
            // frames, the highest effort, the GPU time it acted on, and what the runtime read back (Meta FFR level, applied viewport)
            public double GRes, GGpu; public int GResN, GFovMax, GMsaa, GGpuN, GFfrMax; public float GResMin, GEffMax, GVpMin;
            // 0.2.67: the URP render scale and MSAA as applied (lowest), frames at the tissue level's proactive quality
            public float RsMin; public int MsaaMin, TissueQ;
        }

        CellFpsRow[] m_CellFps; string m_CellFpsFilm; bool m_CellFpsDone; DateTime m_CellFpsStarted;
        int m_CellFpsWinSeg = -1, m_CellFpsWinN; float m_CellFpsWinT;
        ulong m_CellFpsLastTiming;
        /// <summary>Goes up every half second while the film runs: the level line (and its FPS numbers) is made again at most then.</summary>
        int m_CellPerfTick; float m_CellPerfClock;
        int m_CellPerfEyeW, m_CellPerfEyeH, m_CellPerfMsaa = 1, m_CellPerfHz;
        /// <summary>Whether the 72 FPS guard is acting on this film (it needs the headset's own frame times).</summary>
        public bool CellGuardOn => m_GovernorActive || CellGuardArg || GuardFakeLoadMs > 0f;
        /// <summary>Twice a second: what the frame is drawn into (eye buffer, MSAA, display rate), for the FPS line and the CSV.</summary>
        void CellPerfFacts()
        {
            m_CellPerfEyeW = XRSettings.eyeTextureWidth; m_CellPerfEyeH = XRSettings.eyeTextureHeight;
            var urp = GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            m_CellPerfMsaa = urp != null ? Mathf.Max(1, urp.msaaSampleCount) : Mathf.Max(1, QualitySettings.antiAliasing);
            m_CellPerfHz = Mathf.RoundToInt(XRDevice.refreshRate);
        }
        /// <summary>The slowest step so far, for the FPS line ("" while nothing is known yet). Made at most twice a second.</summary>
        string CellFpsSlowestLine { get => m_CellFpsSlowSb.ToString(); set { m_CellFpsSlowSb.Clear(); m_CellFpsSlowSb.Append(value); } }
        /// <summary>The slowest step so far, as the level line shows it (built digit by digit: no string twice a second).</summary>
        readonly StringBuilder m_CellFpsSlowSb = new StringBuilder(160);
        public string CellFpsSummary { get; private set; }
        public string CellFpsCsvPath => Path.Combine(Application.persistentDataPath, "cellular-fps.csv");
        /// <summary>The running XR display (shared with the frame guard, AnatomyFrameGuard.cs).</summary>
        XRDisplaySubsystem m_CellXrDisplay => GuardDisplay();
        /// <summary>Where the GPU time came from: "xr" (the runtime's own app GPU time), "frame timing" (Unity's), or "none".</summary>
        public string CellGpuSource { get; private set; } = "none";

        /// <summary>A new run: the film started, or it plays again after its end.</summary>
        void CellFpsBegin()
        {
            if (m_Cell == null) return;
            m_CellFps = new CellFpsRow[m_Cell.Segs.Length]; m_CellFpsFilm = m_CellFilmId; m_CellFpsDone = false; m_CellFpsStarted = DateTime.UtcNow;
            m_CellFpsWinSeg = -1; CellFpsSlowestLine = ""; CellFpsSummary = null; CellGpuSource = "none";
            CellFpsHidePanel();
        }

        /// <summary>The runtime's own GPU time of the app's last frame (ms), or -1. On Quest through Unity OpenXR this is in
        /// MILLISECONDS: the AnatomyXR device run of 9 Oct 2026 read 1.905 at 72 fps (13.9 ms frames), which its USB bridge
        /// multiplied by 1000 and reported as "1905 ms". Values past 1000 are taken to be microseconds, below 0.05 seconds.</summary>
        float CellXrGpuMs()
        {
            var d = m_CellXrDisplay;
            if (d == null || !d.running) return -1f;
            if (d.TryGetAppGPUTimeLastFrame(out float v) && v > 0f && !float.IsInfinity(v)) return CellAsMs(v);
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, "GPUAppLastFrameTime", out v) && v > 0f && !float.IsInfinity(v)) return CellAsMs(v);
            return -1f;
        }
        static float CellAsMs(float v) => v > 1000f ? v / 1000f : v < 0.05f ? v * 1000f : v;

        // ---- Meta's own per-frame metrics (0.2.63) ----------------------------------------------------------------------------
        // The Quest runtime's XR_META_performance_metrics counters, which Unity's OpenXR plugin enables and publishes as display
        // stats (libUnityOpenXR ext_meta_performance_metrics: /perfmetrics_meta/app/gpu_frametime -> "perfmetrics.appgputime", ...).
        // These are the runtime's measurements of THIS app's GPU and CPU frame time, and of the compositor - not Unity's
        // FrameTimingManager, whose GPU time on Quest may be the frame interval and whose CPU time includes the wait for the GPU.
        // (The Meta XR Core SDK's OVRPlugin metrics are not available here: the Meta XR feature is off in this app and
        // libOVRPlugin.so is not in the APK.) Read every frame in every view (Govern, for the frame guard): native calls, no allocation; smoothed over
        // about ten frames for the FPS line.
        const string MetaAppGpu = "perfmetrics.appgputime", MetaAppCpu = "perfmetrics.appcputime", MetaCompGpu = "perfmetrics.compositorgputime",
            MetaCompCpu = "perfmetrics.compositorcputime", MetaGpuUtil = "perfmetrics.gpuutil", MetaCpuAvg = "perfmetrics.cpuutilavg", MetaCpuWorst = "perfmetrics.cpuutilworst",
            MetaDropped = "appstats.compositordroppedframes";
        /// <summary>Meta's metrics now (smoothed; -1 = not published): app GPU / CPU ms, compositor GPU / CPU ms, GPU busy %, CPU
        /// average / worst core %, the compositor's dropped-frame counter.</summary>
        public float MetaAppGpuMs = -1f, MetaAppCpuMs = -1f, MetaCompGpuMs = -1f, MetaCompCpuMs = -1f, MetaGpuUtilPct = -1f, MetaCpuAvgPct = -1f, MetaCpuWorstPct = -1f, MetaDroppedNow = -1f;
        /// <summary>Whether the runtime has published any of them yet (the FPS line says "n/a" until then).</summary>
        public bool MetaSeen { get; private set; }

        static void MetaEma(ref float now, float v) { if (v < 0f || float.IsNaN(v) || float.IsInfinity(v)) return; now = now < 0f ? v : now * 0.9f + v * 0.1f; }
        static float MetaPct(float v) => v >= 0f && v <= 1.0001f ? v * 100f : v;   // (a fraction or a percentage, as the runtime gives it)
        void CellMetaSample()
        {
            var d = m_CellXrDisplay; if (d == null || !d.running) { m_MetaAppGpuRaw = -1f; return; }
            bool any = false;
            m_MetaAppGpuRaw = -1f;
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaAppGpu, out float v) && v > 0f) { MetaEma(ref MetaAppGpuMs, v); m_MetaAppGpuRaw = v; any = true; }
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaAppCpu, out v) && v > 0f) { MetaEma(ref MetaAppCpuMs, v); any = true; }
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaCompGpu, out v) && v > 0f) MetaEma(ref MetaCompGpuMs, v);
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaCompCpu, out v) && v > 0f) MetaEma(ref MetaCompCpuMs, v);
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaGpuUtil, out v) && v >= 0f) MetaEma(ref MetaGpuUtilPct, MetaPct(v));
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaCpuAvg, out v) && v >= 0f) MetaEma(ref MetaCpuAvgPct, MetaPct(v));
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaCpuWorst, out v) && v >= 0f) MetaEma(ref MetaCpuWorstPct, MetaPct(v));
            if (UnityEngine.XR.Provider.XRStats.TryGetStat(d, MetaDropped, out v) && v >= 0f) MetaDroppedNow = v;
            if (any) MetaSeen = true;
        }

        /// <summary>The FPS line's Meta part, appended digit by digit (no string made).</summary>
        void CellAppendMetaLine(StringBuilder b)
        {
            b.Append("\nMETA runtime: ");
            if (!MetaSeen) { b.Append("app GPU / CPU n/a (the runtime gives none)"); return; }
            b.Append("app GPU ").AppendFixed1(MetaAppGpuMs).Append(" ms  app CPU ").AppendFixed1(MetaAppCpuMs).Append(" ms");
            if (MetaCompGpuMs > 0f) b.Append("   |   compositor GPU ").AppendFixed1(MetaCompGpuMs).Append(" CPU ").AppendFixed1(Mathf.Max(0f, MetaCompCpuMs)).Append(" ms");
            if (MetaGpuUtilPct >= 0f) b.Append("   |   GPU busy ").AppendNum(Mathf.RoundToInt(MetaGpuUtilPct)).Append('%');
            if (MetaCpuWorstPct >= 0f) b.Append("  CPU worst core ").AppendNum(Mathf.RoundToInt(MetaCpuWorstPct)).Append('%');
            if (MetaDroppedNow >= 0f) b.Append("   |   dropped ").AppendNum(Mathf.RoundToInt(MetaDroppedNow));
        }

        /// <summary>Each frame of the film (end of CellularFrame). Arithmetic only.</summary>
        void CellFpsTick(float dt)
        {
            m_CellPerfClock += dt;   // (the frame's own dt: real on the headset, the fixed step offline)
            if (m_CellPerfClock >= 0.5f) { m_CellPerfClock = 0f; m_CellPerfTick++; CellFpsUpdateLine(); CellPerfFacts(); }
            if (m_Cell == null || m_CellFps == null || m_CellFpsFilm != m_CellFilmId || OfflineDt > 0f || GpuProfRunning) return;   // (PROFILE GPU's frames are not the film's)
            if (m_CellFpsDone) { if (!CellPlaying) return; CellFpsBegin(); }   // played again after the end: a new run
            int s = m_CellSeg; if (s < 0 || s >= m_CellFps.Length) return;
            float rdt = Time.unscaledDeltaTime;
            ref var r = ref m_CellFps[s];
            if (rdt > 0.5f || rdt <= 0f) { r.Stalls++; return; }   // a load, the app paused, a system dialog: not a frame rate
            r.Frames++; r.Sec += rdt; float ms = rdt * 1000f; if (ms > r.Worst) r.Worst = ms; if (rdt > CellLateFrame) r.Late++;
            // the lowest FPS held over half a second (one late frame is not a frame rate; the owner reads a counter like this one)
            if (m_CellFpsWinSeg != s) { m_CellFpsWinSeg = s; m_CellFpsWinN = 0; m_CellFpsWinT = 0f; }
            m_CellFpsWinN++; m_CellFpsWinT += rdt;
            if (m_CellFpsWinT >= 0.5f) { float f = m_CellFpsWinN / m_CellFpsWinT; if (r.MinWin <= 0f || f < r.MinWin) r.MinWin = f; m_CellFpsWinN = 0; m_CellFpsWinT = 0f; }
            // GPU and CPU: the runtime's app GPU time first; Unity's frame timing (captured in Govern this frame) for both
            float gx = CellXrGpuMs();   // (Meta's metrics were read this frame by the frame guard in Govern, app-wide)
            if (MetaSeen)
            {
                r.MetaN++; r.MGpu += Mathf.Max(0f, MetaAppGpuMs); r.MCpu += Mathf.Max(0f, MetaAppCpuMs); r.MCGpu += Mathf.Max(0f, MetaCompGpuMs); r.MUtil += Mathf.Max(0f, MetaGpuUtilPct); r.MCpuW += Mathf.Max(0f, MetaCpuWorstPct);
                if (r.MetaN == 1) r.MDropped0 = MetaDroppedNow; r.MDropped1 = MetaDroppedNow;
            }
            var t = m_Timing[0];
            bool fresh = t.frameStartTimestamp == 0 || t.frameStartTimestamp != m_CellFpsLastTiming; m_CellFpsLastTiming = t.frameStartTimestamp;   // (a stale timing is not counted twice)
            if (gx > 0f) { r.Gpu += gx; r.GpuN++; if (gx > r.GpuMax) r.GpuMax = gx; CellGpuSource = "xr"; CellGpuEma(gx); }
            else if (fresh && t.gpuFrameTime > 0) CellGpuEma((float)t.gpuFrameTime);
            if (fresh && t.gpuFrameTime > 0)
            {
                r.GpuFt += t.gpuFrameTime; r.GpuFtN++;
                if (gx <= 0f) { r.Gpu += t.gpuFrameTime; r.GpuN++; if (t.gpuFrameTime > r.GpuMax) r.GpuMax = (float)t.gpuFrameTime; if (CellGpuSource == "none") CellGpuSource = "frame timing"; }
            }
            if (fresh && t.cpuMainThreadFrameTime > 0) { r.Cpu += t.cpuMainThreadFrameTime; r.CpuW += t.cpuMainThreadPresentWaitTime; r.CpuN++; if (t.cpuMainThreadFrameTime > r.CpuMax) r.CpuMax = (float)t.cpuMainThreadFrameTime; }
            if (CellInstances > r.Inst) r.Inst = CellInstances; if (CellVertices * 2 > r.Verts) r.Verts = CellVertices * 2; if (!CellGuardOn) r.GuardOff++;
            if (fresh && t.cpuRenderThreadFrameTime > 0) { r.CpuR += t.cpuRenderThreadFrameTime; r.CpuRN++; }
            if (CellDrawCalls > r.Draws) r.Draws = CellDrawCalls; if (CellTriangles > r.Tris) r.Tris = CellTriangles; if ((CellTriangles + CellPreTriangles) * 2 > r.TrisAll) r.TrisAll = (CellTriangles + CellPreTriangles) * 2;
            if (CellBlendedDraws > r.Blended) r.Blended = CellBlendedDraws; if (m_CellLod > r.Shed) r.Shed = m_CellLod;
            r.Level = m_Cell.InfoAt(m_CellSD).Name;
            { float rs = GuardRenderScaleNow > 0f ? GuardRenderScaleNow : QualityRenderScale; if (r.RsMin <= 0f || rs < r.RsMin) r.RsMin = rs; if (r.MsaaMin <= 0 || m_CellPerfMsaa < r.MsaaMin) r.MsaaMin = m_CellPerfMsaa; if (CellTissueQ) r.TissueQ++; }
            if (CellGuardOn)
            {
                float sc = m_Guard.Scale; r.GRes += sc; r.GResN++; if (r.GResMin <= 0f || sc < r.GResMin) r.GResMin = sc;
                if (m_Guard.FovStep > r.GFovMax) r.GFovMax = m_Guard.FovStep; if (m_Guard.MsaaLow) r.GMsaa++; if (m_Guard.Effort > r.GEffMax) r.GEffMax = m_Guard.Effort;
                if (m_Guard.GpuMs > 0f && !m_Guard.Blind) { r.GGpu += m_Guard.GpuMs; r.GGpuN++; }
                if (XrFrameLock.FoveationFbReadback > r.GFfrMax) r.GFfrMax = XrFrameLock.FoveationFbReadback;
                if (GuardViewportApplied > 0f && (r.GVpMin <= 0f || GuardViewportApplied < r.GVpMin)) r.GVpMin = GuardViewportApplied;
            }
        }

        /// <summary>The GPU time of the app's frames now (ms, smoothed over about ten frames), from the best source; -1 = unknown.</summary>
        public float CellGpuNow { get; private set; } = -1f;
        void CellGpuEma(float ms) => CellGpuNow = CellGpuNow < 0f ? ms : CellGpuNow * 0.9f + ms * 0.1f;

        static float CellRowMin(in CellFpsRow r) => r.MinWin > 0f ? r.MinWin : r.Sec > 0 ? (float)(r.Frames / r.Sec) : 0f;
        static float CellRowMean(in CellFpsRow r) => r.Sec > 0 ? (float)(r.Frames / r.Sec) : 0f;
        static float CellRowGpu(in CellFpsRow r) => r.GpuN > 0 ? (float)(r.Gpu / r.GpuN) : -1f;
        static float CellRowCpu(in CellFpsRow r) => r.CpuN > 0 ? (float)(r.Cpu / r.CpuN) : -1f;

        int CellFpsSlowest(int skip0, int skip1)
        {
            int best = -1; float bestF = float.MaxValue;
            for (int i = 0; i < m_CellFps.Length; i++)
            {
                if (i == skip0 || i == skip1 || m_CellFps[i].Sec < 0.5) continue;
                float f = CellRowMin(m_CellFps[i]); if (f < bestF) { bestF = f; best = i; }
            }
            return best;
        }

        int m_CellFpsLineSeg = -2, m_CellFpsLineFps = -1, m_CellFpsLineGpu = -1;
        /// <summary>Twice a second: the slowest step so far, made into text only when what it says changes.</summary>
        void CellFpsUpdateLine()
        {
            if (m_CellFps == null || m_Cell == null || m_CellFpsFilm != m_CellFilmId) { m_CellFpsSlowSb.Clear(); return; }
            int i = CellFpsSlowest(-1, -1);
            if (i < 0) { m_CellFpsSlowSb.Clear(); m_CellFpsLineSeg = -2; return; }
            ref var r = ref m_CellFps[i];
            int f = Mathf.RoundToInt(CellRowMin(r)), g = Mathf.RoundToInt(CellRowGpu(r) * 10f);
            if (i == m_CellFpsLineSeg && f == m_CellFpsLineFps && g == m_CellFpsLineGpu) return;
            m_CellFpsLineSeg = i; m_CellFpsLineFps = f; m_CellFpsLineGpu = g;
            float cpu = CellRowCpu(r);
            var b = m_CellFpsSlowSb; b.Clear();
            b.Append("\n<size=80%><color=").Append(f >= 71 ? "#8CF2A0" : "#FF8A8A").Append(">slowest so far: ").Append(m_Cell.Segs[i].Id).Append(' ').Append(r.Level).Append(' ').AppendNum(f)
             .Append(" fps (mean ").AppendNum(Mathf.RoundToInt(CellRowMean(r))).Append(')');
            if (g >= 0) b.Append(", GPU ").AppendFixed1(g / 10f).Append(" ms"); else b.Append(", GPU n/a");
            if (cpu > 0f) b.Append(", CPU ").AppendFixed1(cpu).Append(" ms");
            b.Append("</color></size>");
        }

        /// <summary>The end of a run (the film's end, or STOP): the three slowest steps on a panel, every step in the CSV.</summary>
        void CellFpsFinish(string why, bool force = false)
        {
            if (m_CellFps == null || m_Cell == null || m_CellFpsDone || m_CellFpsFilm != m_CellFilmId) return;
            m_CellFpsDone = true;
            double secs = 0; int frames = 0, held = 0, steps = 0;
            foreach (var r in m_CellFps) { if (r.Sec < 0.5) continue; steps++; secs += r.Sec; frames += r.Frames; if (CellRowMin(r) >= 71f) held++; }
            if (steps == 0) return;
            if (m_CellEyeOverride != null && !force) return;   // the self-test's own runs: it asks for the summary itself (9g)
            var sb = new StringBuilder();
            sb.Append("<b>FRAME RATE BY STEP</b>  -  ").Append(m_Cell.Title).Append("  <size=80%><alpha=#AA>(").Append(why).Append(")</size><alpha=#FF>\n");
            sb.Append($"{held} of {steps} steps held 72 fps; whole run {frames / Math.Max(secs, 1e-3):0} fps on average\n");
            sb.Append("<size=85%><alpha=#BB>slowest steps: lowest fps held for 0.5 s / mean, GPU and CPU time per frame</size><alpha=#FF>\n");
            int a = CellFpsSlowest(-1, -1), b = a >= 0 ? CellFpsSlowest(a, -1) : -1, c = b >= 0 ? CellFpsSlowest(a, b) : -1;
            foreach (int i in new[] { a, b, c })
            {
                if (i < 0) continue;
                var r = m_CellFps[i]; float f = CellRowMin(r), gpu = CellRowGpu(r), cpu = CellRowCpu(r);
                sb.Append($"<color={(f >= 71f ? "#8CF2A0" : "#FF8A8A")}><b>{m_Cell.Segs[i].Id}</b>  {r.Level}:  {f:0} / {CellRowMean(r):0} fps</color>")
                  .Append(r.MetaN > 0 ? $"   META app GPU {r.MGpu / r.MetaN:0.0} ms, app CPU {r.MCpu / r.MetaN:0.0} ms" : "")
                  .Append(gpu > 0f ? $"   GPU {gpu:0.0} ms (max {r.GpuMax:0.0})" : "   GPU n/a")
                  .Append(cpu > 0f ? $"   CPU {cpu:0.0} ms" : "")
                  .Append($"   {(r.Frames > 0 ? 100.0 * r.Late / r.Frames : 0):0}% late\n");
            }
            string path = CellFpsWriteCsv(why);
            sb.Append("<size=75%><alpha=#99>GPU time: ").Append(CellGpuSource).Append("   drawing: ").Append(CellRenderPath).Append(path != null ? "   saved to cellular-fps.csv" : "   (not saved)").Append("</size>");
            CellFpsSummary = sb.ToString();
            Debug.Log("[CellularFps] " + CellFpsSummary.Replace("\n", " | "));
            CellFpsShowPanel();
        }

        string CellFpsWriteCsv(string why)
        {
            try
            {
                string path = CellFpsCsvPath;
                const string head = "utc,app_version,device,film,run_started_utc,run_end,step_index,step,level,frames,seconds,mean_fps,min_fps_0_5s,worst_frame_ms,late_frames_pct,stalls,gpu_ms_mean,gpu_ms_max,gpu_source,gpu_frametiming_ms_mean,cpu_main_ms_mean,cpu_main_ms_max,cpu_render_ms_mean,draws_max,triangles_max,blended_draws_max,shed_max,eye_scale,render_path,no_kill,fade_depth,l2_draws,eye_width,eye_height,msaa,refresh_hz,guard_off_frames,cpu_present_wait_ms_mean,instances_max,vertices_both_eyes_max,triangles_with_depth_pass_both_eyes_max,meta_app_gpu_ms_mean,meta_app_cpu_ms_mean,meta_compositor_gpu_ms_mean,meta_gpu_busy_pct_mean,meta_cpu_worst_core_pct_mean,meta_dropped_frames,guard_res_pct_mean,guard_res_pct_min,guard_fov_step_max,guard_msaa2x_frames,guard_effort_max,guard_gpu_ms_mean,guard_gpu_source,ffr_level_readback_max,viewport_applied_pct_min,viewport_fallback,render_scale_min,eye_buffer_width,eye_buffer_height,msaa_min,tissue_quality_frames,viewport_verified";
                // (a file with the older columns is kept under another name, not mixed with these)
                if (File.Exists(path)) { string first; using (var rd = new StreamReader(path)) first = rd.ReadLine(); if (first != head) File.Move(path, path.Replace(".csv", "-until-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmss", CultureInfo.InvariantCulture) + ".csv")); }
                bool header = !File.Exists(path);
                var ci = CultureInfo.InvariantCulture; var sb = new StringBuilder();
                if (header) sb.Append(head).Append('\n');
                string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", ci), started = m_CellFpsStarted.ToString("yyyy-MM-ddTHH:mm:ssZ", ci);
                for (int i = 0; i < m_CellFps.Length; i++)
                {
                    var r = m_CellFps[i]; if (r.Frames == 0 && r.Stalls == 0) continue;
                    sb.Append(now).Append(',').Append(Application.version).Append(',').Append(Csv(SystemInfo.deviceModel)).Append(',').Append(m_CellFilmId).Append(',').Append(started).Append(',').Append(why)
                      .Append(',').Append(i).Append(',').Append(m_Cell.Segs[i].Id).Append(',').Append(Csv(r.Level))
                      .Append(',').Append(r.Frames).Append(',').Append(r.Sec.ToString("0.00", ci)).Append(',').Append(CellRowMean(r).ToString("0.0", ci)).Append(',').Append(CellRowMin(r).ToString("0.0", ci))
                      .Append(',').Append(r.Worst.ToString("0.0", ci)).Append(',').Append((r.Frames > 0 ? 100.0 * r.Late / r.Frames : 0).ToString("0.0", ci)).Append(',').Append(r.Stalls)
                      .Append(',').Append(r.GpuN > 0 ? (r.Gpu / r.GpuN).ToString("0.00", ci) : "").Append(',').Append(r.GpuN > 0 ? r.GpuMax.ToString("0.00", ci) : "").Append(',').Append(CellGpuSource)
                      .Append(',').Append(r.GpuFtN > 0 ? (r.GpuFt / r.GpuFtN).ToString("0.00", ci) : "")
                      .Append(',').Append(r.CpuN > 0 ? (r.Cpu / r.CpuN).ToString("0.00", ci) : "").Append(',').Append(r.CpuN > 0 ? r.CpuMax.ToString("0.00", ci) : "")
                      .Append(',').Append(r.CpuRN > 0 ? (r.CpuR / r.CpuRN).ToString("0.00", ci) : "")
                      .Append(',').Append(r.Draws).Append(',').Append(r.Tris).Append(',').Append(r.Blended).Append(',').Append(r.Shed)
                      .Append(',').Append(XRSettings.eyeTextureResolutionScale.ToString("0.00", ci)).Append(',').Append(CellRenderPath).Append(',').Append(CellNoKill ? 1 : 0).Append(',').Append(CellFadeDepth ? 1 : 0).Append(',').Append(CellL2 ? m_Cell.PerfDraws : 0)
                      .Append(',').Append(m_CellPerfEyeW).Append(',').Append(m_CellPerfEyeH).Append(',').Append(m_CellPerfMsaa).Append(',').Append(m_CellPerfHz).Append(',').Append(r.GuardOff)
                      .Append(',').Append(r.CpuN > 0 ? (r.CpuW / r.CpuN).ToString("0.00", ci) : "").Append(',').Append(r.Inst).Append(',').Append(r.Verts).Append(',').Append(r.TrisAll)
                      .Append(',').Append(r.MetaN > 0 ? (r.MGpu / r.MetaN).ToString("0.00", ci) : "").Append(',').Append(r.MetaN > 0 ? (r.MCpu / r.MetaN).ToString("0.00", ci) : "")
                      .Append(',').Append(r.MetaN > 0 ? (r.MCGpu / r.MetaN).ToString("0.00", ci) : "").Append(',').Append(r.MetaN > 0 ? (r.MUtil / r.MetaN).ToString("0", ci) : "")
                      .Append(',').Append(r.MetaN > 0 ? (r.MCpuW / r.MetaN).ToString("0", ci) : "").Append(',').Append(r.MetaN > 0 && r.MDropped0 >= 0f ? (r.MDropped1 - r.MDropped0).ToString("0", ci) : "")
                      .Append(',').Append(r.GResN > 0 ? (100.0 * r.GRes / r.GResN).ToString("0.0", ci) : "").Append(',').Append(r.GResN > 0 ? (100f * r.GResMin).ToString("0.0", ci) : "")
                      .Append(',').Append(r.GResN > 0 ? r.GFovMax.ToString(ci) : "").Append(',').Append(r.GResN > 0 ? r.GMsaa.ToString(ci) : "").Append(',').Append(r.GResN > 0 ? r.GEffMax.ToString("0.00", ci) : "")
                      .Append(',').Append(r.GGpuN > 0 ? (r.GGpu / r.GGpuN).ToString("0.00", ci) : "").Append(',').Append(r.GResN > 0 ? GuardSource : "")
                      .Append(',').Append(r.GResN > 0 && XrFrameLock.FoveationFbReadback >= 0 ? r.GFfrMax.ToString(ci) : "").Append(',').Append(r.GVpMin > 0f ? (100f * r.GVpMin).ToString("0.0", ci) : "")
                      .Append(',').Append(GuardViewportFallback ? 1 : 0)
                      .Append(',').Append(r.RsMin > 0f ? r.RsMin.ToString("0.00", ci) : "").Append(',').Append(GuardEyeW > 0 ? GuardEyeW : m_CellPerfEyeW).Append(',').Append(GuardEyeW > 0 ? GuardEyeH : m_CellPerfEyeH)
                      .Append(',').Append(r.MsaaMin > 0 ? r.MsaaMin.ToString(ci) : "").Append(',').Append(r.TissueQ).Append(',').Append(GuardViewportVerified ? 1 : 0).Append('\n');
                }
                File.AppendAllText(path, sb.ToString());
                return path;
            }
            catch (Exception e) { Debug.LogWarning("[CellularFps] CSV not written: " + e.Message); return null; }
            static string Csv(string s) => string.IsNullOrEmpty(s) ? "" : s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        // ---- the summary panel: where the box stands, facing the viewer, for half a minute -------------------------------------

        Transform m_CellFpsPanel; TextMeshPro m_CellFpsText; Coroutine m_CellFpsHide;
        public bool CellFpsPanelShown => m_CellFpsPanel != null && m_CellFpsPanel.gameObject.activeSelf;

        void CellFpsShowPanel()
        {
            if (!CellPerfShown || CellFpsSummary == null) return;
            if (m_CellFpsPanel == null)
            {
                m_CellFpsPanel = new GameObject("Cellular FPS summary").transform; m_CellFpsPanel.SetParent(transform, false);
                CellGlass(m_CellFpsPanel, "fps summary back", new Vector3(0, 0, 0.001f), new Vector2(0.56f, 0.2f));
                m_CellFpsText = CellText(m_CellFpsPanel, new Vector3(0, 0, -0.001f), 0.0105f, TextAlignmentOptions.Left, new Vector2(0.53f, 0.18f));
                m_CellFpsText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                m_CellFpsText.textWrappingMode = TextWrappingModes.Normal; m_CellFpsText.enableAutoSizing = true; m_CellFpsText.fontSizeMin = 7f; m_CellFpsText.fontSizeMax = 10.5f;
            }
            m_CellFpsText.text = CellFpsSummary;
            // in front of the box's top half, tilted toward the eyes (panels face the user)
            var head = CellHead; Vector3 at = m_CellBoxPos + m_CellBoxRot * new Vector3(0f, 0.12f, -CellHalf - 0.06f);
            Vector3 look = head != null ? at - head.position : m_CellBoxRot * Vector3.forward;
            m_CellFpsPanel.SetPositionAndRotation(at, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look.normalized : Vector3.forward, Vector3.up));
            m_CellFpsPanel.gameObject.SetActive(true);
            if (m_CellFpsHide != null) StopCoroutine(m_CellFpsHide);
            m_CellFpsHide = StartCoroutine(CellFpsHideLater(30f));
        }

        IEnumerator CellFpsHideLater(float seconds)
        {
            float until = Time.unscaledTime + seconds;
            while (Time.unscaledTime < until) yield return null;
            m_CellFpsHide = null; CellFpsHidePanel();
        }

        void CellFpsHidePanel()
        {
            if (m_CellFpsHide != null) { StopCoroutine(m_CellFpsHide); m_CellFpsHide = null; }
            if (m_CellFpsPanel != null && m_CellFpsPanel.gameObject.activeSelf) m_CellFpsPanel.gameObject.SetActive(false);
        }
    }
}
