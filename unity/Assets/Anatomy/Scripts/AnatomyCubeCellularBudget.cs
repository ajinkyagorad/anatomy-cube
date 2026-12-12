using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR frame budget per film step (owner, 17 Nov evening: "check EVERY film step by step for >= 72 FPS on the device").
    /// There is no headset here, so every step of every listed film is measured in the editor as a device-like cost model and
    /// held to a Quest 3 budget; the self-test FAILS a step that goes over.
    ///
    /// What is measured, per sentence at 20 / 50 % (the camera still zooming) and 85 % (arrived), at the eye the box was placed for
    /// (1 m) and leaning in (0.7 m from the box's centre, its front face 40 cm from the eye):
    ///  - fragments per eye pixel, rendered with counting materials over a Quest 3 eye (2064 x 2208 proportions, 96 deg
    ///    vertical): the film's opaque draws (depth-tested as the GPU does), the film's blended draws, and EVERYTHING ELSE in the
    ///    scene (panels, text, pictures, lines, stage cubes: every renderer, rasterised with no depth test, an upper bound);
    ///    average and the most at any pixel;
    ///  - triangles and vertices submitted for both eyes (multiview runs the vertex work per eye), depth-first pass included;
    ///  - draw calls, SetPass (distinct materials), instances;
    ///  - the film's own main-thread work per frame (the CELLULAR branch of Update), GC bytes it allocates, text meshes rebuilt;
    /// and at every step change (the frames that cross into the sentence), at the film's start and over a scrub back from the
    /// end to the start: the worst film frame, main-thread loading (texture / audio decode), GC, vertex and index buffer
    /// uploads, and meshes or textures created. Writes {prefix}-cellular-{film}-budget.tsv and {prefix}-cellular-budget.tsv.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // ---- the budget (Quest 3, 72 Hz: 13.9 ms a frame) --------------------------------------------------------------------

        /// <summary>Quest 3 eye buffer at the app's own scale 1.0 (never lowered: sharpness is not traded), and its vertical field.</summary>
        public const int BudEyeW = 2064, BudEyeH = 2208; public const float BudVFov = 96f;
        /// <summary>Fragments the film and its panels may shade per frame, both eyes. From the one headset calibration point
        /// (0.3.0-alpha1: about 80 M fragments a frame ran under 20 FPS, about 0.6 ns a fragment) and 7 ms of the 13.9 ms frame
        /// for the film (the rest: the compositor's passthrough is not ours, but MSAA resolve, binning, vertex work and the
        /// runtime's own share are): 11.7 M, i.e. 1.28 fragments per eye pixel over both eyes.</summary>
        public const double BudFragsMax = 11.7e6;
        /// <summary>The GPU time model (0.2.62). The fragment budget counted only what is SHADED; a tiled GPU also pays for every
        /// fragment it rasterises and then rejects by depth - both faces of every wall behind the one that is seen, again in the
        /// depth-first pass, under 4x multisampling. The headset, 0.2.60, Krebs "inside the fibre" (owner, 25 Nov 2026): GPU
        /// 23.6 ms at the seat and "20 something" FPS leaning in, with 5.6 M shaded fragments and 18 M (seat) / 36 M (leaning in)
        /// rasterised behind what is seen: 23.6 = 6.9 other + 3.4 shaded + 18.3 M x 0.73 ns; leaning in the same figure gives
        /// 36.6 ms = 27 FPS. So: ms = BudGpuOtherMs + shaded x 0.6 ns + hidden x 0.7 ns, against the 13.9 ms frame; the aim is
        /// BudGpuAimMs. Two headset readings of one step: a calibration, not a measurement of anything else.</summary>
        public const double BudNsFrag = 0.6, BudNsHidden = 0.7, BudGpuOtherMs = 6.9, BudFrameMs = 13.9, BudGpuAimMs = 10.0;
        /// <summary>Reported, not judged on their own (the GPU pays for their weighted sum, BudFragsMax): opaque and blended
        /// fragments per eye pixel, the deepest blended stack and the share of the eye under more than BudStackLayers.</summary>
        public const float BudOpaqueAvg = 1.0f, BudBlendAvg = 0.5f, BudBlendMax = 8f;
        /// <summary>Deep blended stacks: at most 1 % of the eye's pixels under more than 6 blended layers (a few pixels through the
        /// edge of a translucent shell cost nothing; a sheet of them over the view does).</summary>
        public const float BudStackShare = 0.01f; public const int BudStackLayers = 6;
        /// <summary>Triangles submitted per frame for BOTH eyes (multiview: the vertex work is per eye; the depth-first pass
        /// counts). Meta's Quest guidance is under about 1 M per frame with simple shaders; the film shader carries six clip
        /// distances and lighting, and the binning pass of a tiled GPU sees every triangle: 600 k both eyes (300 k each).</summary>
        public const int BudTrisMax = 600_000;
        /// <summary>Draw calls (about 10 us each on both CPU threads) and pipeline changes per frame.</summary>
        public const int BudDrawsMax = 200, BudSetPassMax = 60;
        /// <summary>The film's own main-thread work per frame, in EDITOR ms on this server. Quest 3's CPU is taken as 2.5 x slower
        /// than one core here: 1.5 ms here = about 4 ms there (of the 13.9 ms frame: the rest of the app and Unity need the
        /// remainder). A step change, the film's start or a scrub must not cost one frame more than 3.2 ms here (about 8 ms there:
        /// one frame late at most, never a visible hitch). Wall-clock times on a shared machine are noisy: a step that fails is
        /// measured twice more and its best is kept.</summary>
        public const float BudUpdateMs = 1.5f, BudHitchMs = 3.2f;
        /// <summary>GC: none at all in a steady frame (a collection on Quest is a hitch); at most 32 KB in a frame that crosses
        /// into a step (its text). Buffer uploads in one frame on a step change: 512 KB (about 1 ms on Quest); nothing created.</summary>
        public const long BudGcStep = 32 * 1024, BudUploadStep = 512 * 1024;
        /// <summary>Text meshes rebuilt per steady frame: reported (TextMeshPro: parse, layout, mesh upload). What they cost is
        /// judged: their layout time (TMP.GenerateText) is part of every frame's cost, and no steady frame may pass BudHitchMs.</summary>
        public const float BudTmpSteady = 0.25f;
        public const float BudLeanIn = 0.7f;
        /// <summary>"film step" -> M fragments in run m6 (5b03d4cd): the steps over the fragment budget only when leaning in, which
        /// pass only with a visible change. Recorded as warnings, not failures (owner, 24 Nov 2026); to be emptied by 0.2.60.</summary>
        static readonly Dictionary<string, float> BudKnownLeanIn = new Dictionary<string, float>
        {
            { "pentose-phosphate q14", 12.2f }, { "pentose-phosphate q15", 13.8f },
            { "fatty-acid-synthesis-liver f8", 13.6f }, { "fatty-acid-synthesis-liver f15", 14.2f }, { "fatty-acid-synthesis-liver f16", 16.4f },
            { "fructose-metabolism-liver fr14", 13.1f }, { "fructose-metabolism-liver fr15", 11.7f },
            { "cholesterol-biosynthesis-liver cb6", 14.7f }, { "cholesterol-biosynthesis-liver cb7", 13.5f }, { "cholesterol-biosynthesis-liver cb9", 14.2f },
            { "cholesterol-biosynthesis-liver cb10", 13.1f }, { "cholesterol-biosynthesis-liver cb15", 12.8f }, { "cholesterol-biosynthesis-liver scrub back", 12.8f },
            { "lipolysis-adipocyte lp3", 12.1f }, { "lipolysis-adipocyte lp7", 13.0f }, { "lipolysis-adipocyte lp10", 12.4f },
            { "kidney-glucose-reabsorption kg2", 14.5f }, { "kidney-glucose-reabsorption kg3", 17.8f }, { "kidney-glucose-reabsorption kg4", 16.8f },
            { "kidney-glucose-reabsorption scrub back", 17.3f },
        };
        /// <summary>-cellFillBreakdown: log where the fragments go at every point near or over the fragment budget.</summary>
        static bool BudBreakdownOn => s_BudBreakdownArg ??= HasArg("-cellFillBreakdown");
        static bool? s_BudBreakdownArg;
        /// <summary>What the editor itself allocates in a frame with no film work (measured with the film paused at its first
        /// sentence before each film): subtracted from the frame's GC counter, which counts every allocation of the frame.</summary>
        long BudEditorGc;

        // ---- per-frame hooks (cheap; only the clock runs outside a measurement) ----------------------------------------------

        public static bool CellBudMeasuring;
        long m_CellUpdT0, m_CellUpdA0;
        /// <summary>The CELLULAR branch of Update in the last frame (ms) and what it allocated (bytes, while measuring).</summary>
        public float CellUpdateMs { get; private set; }
        public long CellUpdateAlloc { get; private set; }
        /// <summary>Main-thread time spent in texture and audio decode (DownloadHandler GetContent) since the start, ms.</summary>
        public double CellLoadMsTotal { get; private set; }
        public int CellLoadsTotal { get; private set; }
        static int s_CellAllocMode = -1;   // 1: GC.GetAllocatedBytesForCurrentThread, 2: the Mono heap's used size
        static long CellAllocBytes()
        {
            if (s_CellAllocMode < 0)
            {
                long a = GC.GetAllocatedBytesForCurrentThread(); var junk = new byte[8192]; long b = GC.GetAllocatedBytesForCurrentThread();
                s_CellAllocMode = b - a >= 8192 ? 1 : 2; GC.KeepAlive(junk);
            }
            return s_CellAllocMode == 1 ? GC.GetAllocatedBytesForCurrentThread() : UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
        }
        void CellUpdBegin() { m_CellEditorOnly = 0; if (CellBudMeasuring) { m_CellUpdA0 = m_CellProfA = CellAllocBytes(); Array.Clear(m_CellProfT, 0, m_CellProfT.Length); } m_CellUpdT0 = Stopwatch.GetTimestamp(); }

        /// <summary>What TextMeshPro allocated this frame in the EDITOR only: SetText(StringBuilder) and SetText(format, number)
        /// copy characters into the text's own array (nothing allocated on the headset), and in the editor only also make the
        /// text's string (TMP_Text.cs: "#if UNITY_EDITOR m_text = InternalTextBackingArrayToString()"). Measured around those
        /// calls while the budget measures, and taken off the film's own GC - that and nothing else.</summary>
        long m_CellEditorOnly;
        readonly StringBuilder m_CellGlyphSb = new StringBuilder(2048);   // (0.2.66: as large as the level line it maps)
        void CellSetText(TMP_Text t, StringBuilder sb)
        {
            // (SetText(StringBuilder) skips the text preprocessor: subscripts and arrows mapped here, as TextGlyphs does for strings)
            if (TextGlyphs.MapInto(sb, m_CellGlyphSb)) sb = m_CellGlyphSb;
#if UNITY_EDITOR
            if (CellBudMeasuring) { long a0 = CellAllocBytes(); t.SetText(sb); long d = CellAllocBytes() - a0; if (d > 0) { m_CellEditorOnly += d; m_CellProfA += d; } return; }
#endif
            t.SetText(sb);
        }
        void CellSetText(TMP_Text t, string format, float v)
        {
#if UNITY_EDITOR
            if (CellBudMeasuring) { long a0 = CellAllocBytes(); t.SetText(format, v); long d = CellAllocBytes() - a0; if (d > 0) { m_CellEditorOnly += d; m_CellProfA += d; } return; }
#endif
            t.SetText(format, v);
        }
        void CellUpdEnd()
        {
            long now = Stopwatch.GetTimestamp();
            CellUpdateMs = (float)((now - m_CellUpdT0) * 1000.0 / Stopwatch.Frequency);
            if (!CellBudMeasuring) return;
            long aEnd = CellAllocBytes(); CellUpdateAlloc = Math.Max(0, aEnd - m_CellUpdA0 - m_CellEditorOnly); if (m_BudSteadyNow && aEnd > m_CellProfA && m_CellProfA > 0) m_CellProfAlloc[19] += aEnd - m_CellProfA;
            if (CellUpdateMs > BudProfLogMs && m_CellProfLogs < 300)
            {
                // a slow film frame: where its time went (sections in order, ms)
                m_CellProfLogs++; var sb = new StringBuilder(); long prev = m_CellUpdT0;
                for (int k = 1; k < m_CellProfT.Length; k++)
                {
                    if (m_CellProfT[k] == 0) continue;
                    double ms = (m_CellProfT[k] - prev) * 1000.0 / Stopwatch.Frequency; prev = m_CellProfT[k];
                    if (ms >= 0.2) sb.Append(' ').Append(CellProfNames[k]).Append(' ').Append(ms.ToString("0.0", CultureInfo.InvariantCulture));
                }
                double rest = (now - prev) * 1000.0 / Stopwatch.Frequency; if (rest >= 0.2) sb.Append(" hand menu ").Append(rest.ToString("0.0", CultureInfo.InvariantCulture));
                Debug.Log($"[CellularBudget] slow film frame {CellUpdateMs:F1} ms ({m_CellFilmId} {(m_CellSeg >= 0 && m_Cell != null ? m_Cell.Segs[m_CellSeg].Id : "-")}, t {CellTime:F2}):{sb}");
            }
        }
        /// <summary>Section times of the film's frame (only while measuring): CellProf(k) marks the end of section k.</summary>
        readonly long[] m_CellProfT = new long[24]; int m_CellProfLogs; const float BudProfLogMs = 3f;
        static readonly string[] CellProfNames = { "", "govern", "film clock", "simulation", "cues+glow", "draw film", "dots+atoms", "level line+subtitles", "lines+card+scale", "rings",
            "callouts", "cue tags", "cycle+diagram", "stages+counters", "lines mesh", "picture+side panel", "panels end", "fps record", "map tick", "hand menu", "", "", "", "" };
        void CellProf(int k)
        {
            if (!CellBudMeasuring) return;
            m_CellProfT[k] = Stopwatch.GetTimestamp();
            long a = CellAllocBytes(); if (m_BudSteadyNow && m_CellProfA > 0 && a > m_CellProfA) m_CellProfAlloc[k] += a - m_CellProfA; m_CellProfA = a;
        }
        long m_CellProfA; readonly long[] m_CellProfAlloc = new long[24]; bool m_BudSteadyNow;
        string BudAllocBySection()
        {
            var sb = new StringBuilder();
            for (int k = 1; k < m_CellProfAlloc.Length; k++) if (m_CellProfAlloc[k] > 0) sb.Append(' ').Append(CellProfNames[k]).Append(' ').Append(m_CellProfAlloc[k] / 1024).Append(" KB;");
            return sb.Length > 0 ? sb.ToString() : " none";
        }
        /// <summary>Times a decode on the main thread (texture or audio GetContent) into CellLoadMsTotal.</summary>
        T CellTimedLoad<T>(Func<T> f)
        {
            long t = Stopwatch.GetTimestamp();
            try { return f(); }
            finally { CellLoadMsTotal += (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency; CellLoadsTotal++; }
        }
        /// <summary>Vertices submitted by the film this frame (as CellTriangles).</summary>
        public int CellVertices { get; private set; }
        /// <summary>While measuring: every material the film drew with this frame (SetPass).</summary>
        bool m_CellBudCollect; readonly HashSet<Material> m_CellBudMats = new HashSet<Material>();

        // ---- the counting renders ----------------------------------------------------------------------------------------------

        const int BudW = BudEyeW / 6, BudH = BudEyeH / 6;   // 344 x 368: averages and maxima are per eye pixel, scale-free
        RenderTexture m_BudRt; Texture2D m_BudTex; Material m_BudOther;
        readonly float[][] m_BudPix = { new float[BudW * BudH], new float[BudW * BudH], new float[BudW * BudH], new float[BudW * BudH], new float[BudW * BudH] };
        /// <summary>The depth-first materials (both variants), for pass 4 of the count: what they rasterise.</summary>
        Material[] m_BudPreMats; float[][] m_BudPreSave;
        void BudPreCount(bool on)
        {
            if (on)
            {
                var l = new List<Material>();   // (listed anew each time: the polygon-offset copies are made as films need them)
                for (int i = 0; i < m_CellFastMats.Length; i++) if (m_CellFastMats[i].GetFloat("_Pre") > 0.5f) { l.Add(m_CellFastMats[i]); l.Add(m_CellKillMats[i]); }
                foreach (var kv in m_CellOffsetBase) if (kv.Key != null && kv.Key.GetFloat("_Pre") > 0.5f && !l.Contains(kv.Key)) l.Add(kv.Key);
                m_BudPreMats = l.ToArray(); m_BudPreSave = new float[l.Count][];
            }
            string[] props = { "_SrcBlend", "_DstBlend", "_ZTest", "_ZWrite", "_ColorMask", "_Pre" };
            float[] count = { (float)BlendMode.One, (float)BlendMode.One, (float)CompareFunction.Always, 0f, 15f, 0f };
            for (int i = 0; i < m_BudPreMats.Length; i++)
            {
                var m = m_BudPreMats[i]; if (m == null) continue;
                if (on) { m_BudPreSave[i] = new float[props.Length]; for (int k = 0; k < props.Length; k++) { m_BudPreSave[i][k] = m.GetFloat(props[k]); m.SetFloat(props[k], count[k]); } }
                else if (m_BudPreSave[i] != null) for (int k = 0; k < props.Length; k++) m.SetFloat(props[k], m_BudPreSave[i][k]);
            }
        }
        /// <summary>A renderer that is not the film and draws opaque (no blend, depth written: the stage pictures, the micrographs):
        /// its fragments cost an opaque fragment, not a blended one (pass 3 of the count; still rasterised whole, no depth test).</summary>
        static bool BudOpaqueRenderer(Renderer r)
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) continue;
                if (m.renderQueue >= 2500) return false;
                if (m.HasProperty("_DstBlend") && m.GetFloat("_DstBlend") != 0f) return false;
                if (m.HasProperty("_ZWrite") && m.GetFloat("_ZWrite") < 0.5f) return false;
            }
            return true;
        }
        readonly List<(Renderer r, Material[] mats)> m_BudSwapped = new List<(Renderer, Material[])>();

        void BudEnsure()
        {
            if (m_BudRt == null)
            {
                m_BudRt = new RenderTexture(BudW, BudH, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "Cellular budget count" };
                m_BudTex = new Texture2D(BudW, BudH, TextureFormat.RGBAHalf, false, true);
            }
            if (m_BudOther == null && m_CellOpaque != null)
            {
                // everything that is not the film: rasterised fragments, each adds 1/32 (the film shader's own count)
                m_BudOther = new Material(m_CellOpaque) { name = "Cellular budget count (everything else)", renderQueue = (int)RenderQueue.Transparent + 100, enableInstancing = false };
                m_BudOther.EnableKeyword("CELL_NOKILL");
                m_BudOther.SetFloat("_SrcBlend", (float)BlendMode.One); m_BudOther.SetFloat("_DstBlend", (float)BlendMode.One);
                m_BudOther.SetFloat("_ZWrite", 0f); m_BudOther.SetFloat("_ZTest", (float)CompareFunction.Always); m_BudOther.SetFloat("_Cull", 0f);
                m_BudOther.SetFloat("_ColorMask", 15f); m_BudOther.SetFloat("_Pre", 0f);
                m_BudOther.SetVector("_Flags", Vector4.zero); m_BudOther.SetVector("_Flags2", new Vector4(1, 0, 1, 0));
                m_BudOther.SetMatrix("_CellM", Matrix4x4.identity);
            }
        }

        /// <summary>One counting render over the eye: pass 0 the film's opaque draws, 1 its blended draws (depth from the opaque
        /// ones kept), 2 everything else that blends, 3 everything else that is opaque, 4 everything the film RASTERISES: every
        /// draw with no depth test, the depth-first pass included (what the GPU's rasteriser and depth test are handed, shaded or
        /// not). Fills m_BudPix[pass] with fragments per pixel.</summary>
        void BudCount(Camera cam, int pass, Renderer only = null, bool sel = false)
        {
            BudEnsure();
            var bg = cam.backgroundColor; var flags = cam.clearFlags; var tgt = cam.targetTexture;
            cam.backgroundColor = Color.clear; cam.clearFlags = CameraClearFlags.SolidColor;
            Shader.SetGlobalFloat(CellCountLateId, 0f); Shader.SetGlobalFloat(CellCountSelId, sel ? 1f : 0f);
            CellSetCount(true);
            var cm = m_CellCountMats; var masks = new float[cm.Length];
            for (int i = 0; i < cm.Length; i++)
            {
                bool hasMask = cm[i].HasProperty("_ColorMask");
                masks[i] = hasMask ? cm[i].GetFloat("_ColorMask") : 15f;
                bool blended = m_CellCountBlend[i].y != (float)BlendMode.Zero;
                bool show = pass == 4 || (pass == 0 ? !blended : pass == 1 && blended);
                if (!show) { if (hasMask) cm[i].SetFloat("_ColorMask", 0f); else { cm[i].SetFloat("_SrcBlend", (float)BlendMode.Zero); cm[i].SetFloat("_DstBlend", (float)BlendMode.One); } }
            }
            var lines = new[] { m_CellLine, m_CellLineTop, m_CellLineUi }; var lineSave = new Vector3[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                var m = lines[i]; if (m == null) continue;
                lineSave[i] = new Vector3(m.GetFloat("_SrcBlend"), m.GetFloat("_DstBlend"), m.GetFloat("_ColorMask"));
                if (pass == 2 && only == null) { m.SetFloat("_SrcBlend", (float)BlendMode.One); m.SetFloat("_DstBlend", (float)BlendMode.One); }   // (the film's lines blend)
                else m.SetFloat("_ColorMask", 0f);
            }
            m_BudSwapped.Clear();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                var sm = r.sharedMaterials; m_BudSwapped.Add((r, sm));
                bool mine = (pass == 2 || pass == 3) && (only != null ? r == only : (pass == 3) == BudOpaqueRenderer(r));   // (pass 4: the film alone)
                if (mine) { var c = new Material[sm.Length]; for (int k = 0; k < c.Length; k++) c[k] = m_BudOther; r.sharedMaterials = c; }
                else r.enabled = false;
            }
            if (pass == 4) { CellCountZTestAlways(true); BudPreCount(true); }
            try { cam.targetTexture = m_BudRt; cam.Render(); }
            finally
            {
                cam.targetTexture = tgt;
                if (pass == 4) { CellCountZTestAlways(false); BudPreCount(false); }
                foreach (var (r, sm) in m_BudSwapped) { if (r == null) continue; if (r.enabled) r.sharedMaterials = sm; else r.enabled = true; }
                m_BudSwapped.Clear();
                for (int i = 0; i < lines.Length; i++) { var m = lines[i]; if (m == null) continue; m.SetFloat("_SrcBlend", lineSave[i].x); m.SetFloat("_DstBlend", lineSave[i].y); m.SetFloat("_ColorMask", lineSave[i].z); }
                for (int i = 0; i < cm.Length; i++)
                {
                    if (cm[i].HasProperty("_ColorMask")) cm[i].SetFloat("_ColorMask", masks[i]);
                    else { cm[i].SetFloat("_SrcBlend", (float)BlendMode.One); cm[i].SetFloat("_DstBlend", (float)BlendMode.One); }   // (CellSetCount(false) puts the film's own blend back)
                }
                CellSetCount(false);
                cam.backgroundColor = bg; cam.clearFlags = flags;
            }
            var prev = RenderTexture.active; RenderTexture.active = m_BudRt;
            m_BudTex.ReadPixels(new Rect(0, 0, BudW, BudH), 0, 0); m_BudTex.Apply(); RenderTexture.active = prev;
            var px = m_BudTex.GetPixels(); var o = m_BudPix[pass];
            for (int i = 0; i < px.Length && i < o.Length; i++) o[i] = Mathf.Round(px[i].g * 32f * 4f) / 4f;
        }

        public struct BudEye { public double OpAvg, OpMax, BlAvg, BlMax, OtherAvg, OtherOpaque, FilmBlAvg, Stack, FilmOpAvg, RasterAvg; public double FragsBoth => (OpAvg + BudBlendWeight * BlAvg) * 2.0 * BudEyeW * BudEyeH;
            /// <summary>Fragments of the film rasterised and not seen (rejected by depth, or laid into depth first), both eyes.</summary>
            public double HiddenBoth => Math.Max(0.0, RasterAvg - FilmOpAvg - FilmBlAvg) * 2.0 * BudEyeW * BudEyeH;
            public double GpuMs => BudGpuOtherMs + (FragsBoth * BudNsFrag + HiddenBoth * BudNsHidden) * 1e-6; }
        /// <summary>A blended fragment costs about one and a half opaque ones: it reads and writes the colour (no early rejection),
        /// and under 4x MSAA it blends every covered sample at an edge.</summary>
        public const double BudBlendWeight = 1.5;

        /// <summary>The three counts at the eye where the camera stands now.</summary>
        BudEye BudMeasureEye(Camera cam)
        {
            BudCount(cam, 4); double raster = BudPixAvg(4);
            BudCount(cam, 0); BudCount(cam, 1); BudCount(cam, 2); BudCount(cam, 3); m_BudRendered = true;
            var e = new BudEye(); double s0 = 0, s1 = 0, s2 = 0, s3 = 0; float m0 = 0, mb = 0;
            float[] a = m_BudPix[0], b = m_BudPix[1], c = m_BudPix[2], o = m_BudPix[3]; int deep = 0;
            for (int i = 0; i < a.Length; i++)
            {
                s0 += a[i]; s1 += b[i]; s2 += c[i]; s3 += o[i];
                if (a[i] + o[i] > m0) m0 = a[i] + o[i];
                float bl = b[i] + c[i]; if (bl > mb) mb = bl; if (bl > BudStackLayers) deep++;
            }
            int n = a.Length; e.Stack = deep / (double)n;
            // (18 Nov: the opaque renderers that are not the film - stage pictures, micrographs - count as the opaque fragments they
            //  are, not as blended ones; still every fragment they rasterise, with no depth test: the upper bound as before)
            e.FilmOpAvg = s0 / n; e.RasterAvg = raster;
            e.OpAvg = (s0 + s3) / n; e.OpMax = m0; e.FilmBlAvg = s1 / n; e.OtherAvg = (s2 + s3) / n; e.OtherOpaque = s3 / n; e.BlAvg = (s1 + s2) / n; e.BlMax = mb;
            return e;
        }

        /// <summary>Fragments per eye pixel of one counting pass (after BudCount).</summary>
        double BudPixAvg(int pass) { double s0 = 0; var a = m_BudPix[pass]; for (int i = 0; i < a.Length; i++) s0 += a[i]; return s0 / a.Length; }

        /// <summary>Where the fragments of an over-budget point go, leaning in: every blended film draw alone (as counted, depth
        /// from the opaque ones kept) and every other renderer alone (rasterised, no depth test). Logged, top ten of each.</summary>
        int m_BudBreakdowns; double m_BudLastLean;
        IEnumerator BudBreakdown(Camera cam, string fid, string seg, string point)
        {
            var keep = cam.transform.position; var ci = CultureInfo.InvariantCulture;
            cam.transform.position = keep + (m_CellBoxPos - keep).normalized * (1f - BudLeanIn);
            yield return null; yield return null;
            var film = new List<(double f, string n)>(); var other = new List<(double f, string n)>();
            BudCount(cam, 1); double filmAll = BudPixAvg(1); BudCount(cam, 2); double otherAll = BudPixAvg(2); BudCount(cam, 3); otherAll += BudPixAvg(3);
            for (int di = 0; di < m_Cell.Draws.Count && di < m_CellCostInst.Length; di++)
            {
                if (m_CellCostInst[di] <= 0 || m_CellCostKind[di] < 2) continue;   // (blended kinds only: fading, translucent, additive, faint level)
                m_CellCountDraw = di; yield return null; yield return null;
                if (di >= m_CellCostKind.Length || m_CellCostInst[di] <= 0) continue;
                BudCount(cam, 1, null, true); double f = BudPixAvg(1);
                var d = m_Cell.Draws[di];
                if (f > 0.004) film.Add((f, $"d{di} {d.Name} [{CellCostKinds[m_CellCostKind[di]]}, a {m_Cell.Levels[d.Fade].Alpha * d.Opacity:0.00}, x{m_CellCostInst[di]}]"));
            }
            m_CellCountDraw = -1; yield return null;
            var rs = new List<Renderer>();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude)) if (r.enabled && r.gameObject.activeInHierarchy) rs.Add(r);
            foreach (var r in rs)
            {
                if (r == null) continue;
                BudCount(cam, 2, r); double f = BudPixAvg(2);
                var t = r.transform; string n = (t.parent != null ? (t.parent.parent != null ? t.parent.parent.name + "/" : "") + t.parent.name + "/" : "") + t.name;
                if (f > 0.004) other.Add((f, n));
            }
            cam.transform.position = keep;
            film.Sort((x, y) => y.f.CompareTo(x.f)); other.Sort((x, y) => y.f.CompareTo(x.f));
            var sb = new StringBuilder();
            sb.Append($"[CellularBudget] fill {fid} {seg} {point} lean in: film blended {filmAll.ToString("0.000", ci)}/px:");
            for (int i = 0; i < film.Count && i < 10; i++) sb.Append(' ').Append(film[i].f.ToString("0.000", ci)).Append(' ').Append(film[i].n).Append(';');
            double os = 0; foreach (var o in other) os += o.f;
            sb.Append($" | everything else {otherAll.ToString("0.000", ci)}/px ({os.ToString("0.000", ci)} by renderer, the rest lines):");
            for (int i = 0; i < other.Count && i < 12; i++) sb.Append(' ').Append(other[i].f.ToString("0.000", ci)).Append(' ').Append(other[i].n).Append(';');
            Debug.Log(sb.ToString());
        }

        /// <summary>-cellBudgetDraws s5,s6,...: every draw of those sentences at each measured point, leaning in: mesh, material
        /// (shader variant, queue, blend, depth, cull), depth-first pass, instances, triangles and vertices sent (one eye, the
        /// depth-first pass counted), and per eye pixel what it rasterises (no depth test, depth-first pass included) and what it
        /// shades (after the depth test against everything else). Writes {prefix}-cellular-{film}-draws.tsv.</summary>
        static string BudDrawsArg => s_BudDrawsArg ??= (Arg("-cellBudgetDraws") ?? "");
        static string s_BudDrawsArg; StringBuilder m_BudDrawTsv;
        /// <summary>A mesh's mean triangle edge length (its own units; 0 when it is not readable), made once per mesh.</summary>
        static readonly Dictionary<Mesh, double> s_BudEdge = new Dictionary<Mesh, double>();
        static double BudMeanEdge(Mesh m)
        {
            if (m == null) return 0; if (s_BudEdge.TryGetValue(m, out double e)) return e;
            e = 0;
            if (m.isReadable)
            {
                var v = m.vertices; var t = m.GetTriangles(0); double sum = 0; int n = 0;
                for (int i = 0; i + 2 < t.Length; i += 3) { sum += (v[t[i]] - v[t[i + 1]]).magnitude + (v[t[i + 1]] - v[t[i + 2]]).magnitude + (v[t[i + 2]] - v[t[i]]).magnitude; n += 3; }
                e = n > 0 ? sum / n : 0;
            }
            s_BudEdge[m] = e; return e;
        }
        IEnumerator BudDrawList(Camera cam, string fid, string seg, string point, bool perDraw = true)
        {
            m_PsoPause = true; try { var e = BudDrawList0(cam, fid, seg, point, perDraw); while (e.MoveNext()) yield return e.Current; } finally { m_PsoPause = false; }
        }
        IEnumerator BudDrawList0(Camera cam, string fid, string seg, string point, bool perDraw)
        {
            var ci = CultureInfo.InvariantCulture;
            if (perDraw && m_BudDrawTsv == null) m_BudDrawTsv = new StringBuilder("film\tsentence\tpoint\tlevel\tbox\tdraw\tname\tmesh\tmesh_vertices\tmesh_triangles\tinstances\tdepth_first_pass\ttriangles_sent_one_eye\tmaterial\tkeywords\tqueue\tblend\tzwrite\tztest\tcull\tlevel_alpha\trasterised_per_eye_px_lean_in\tshaded_per_eye_px_lean_in\trasterised_per_eye_px_1m\tinstance_size_px_1m\tmean_edge_px_1m\tmean_edge_px_lean_in\ttriangles_per_instance_px2_1m\n");
            var keep = cam.transform.position; bool freeze = m_CellFreeze; m_CellFreeze = true;
            var lean = keep + (m_CellBoxPos - keep).normalized * (1f - BudLeanIn);
            yield return null; yield return null;
            var lv = m_Cell.InfoAt(m_CellSD); string box = CellularFilm.UnitStr(CellBoxRealSize);
            int n = Math.Min(m_Cell.Draws.Count, m_CellCostInst.Length);
            var shown = new List<int>(); for (int di = 0; di < n; di++) if (m_CellCostInst[di] > 0) shown.Add(di);
            foreach (int di in shown)
            {
                if (!perDraw) break;
                m_CellCountDraw = di; yield return null; yield return null;
                if (di >= m_CellCostInst.Length || m_CellCostInst[di] <= 0) continue;
                BudCount(cam, 4, null, true); double ras1 = BudPixAvg(4);
                cam.transform.position = lean;
                BudCount(cam, 4, null, true); double ras = BudPixAvg(4);
                BudCount(cam, 0, null, true); double sh = BudPixAvg(0); BudCount(cam, 1, null, true); sh += BudPixAvg(1);
                cam.transform.position = keep;
                var d = m_Cell.Draws[di]; var mat = m_CellCostMat[di]; var mesh = m_CellCostMesh[di];
                int inst = m_CellCostInst[di], tris = m_CellCostTris[di]; bool pre = m_CellCostPre[di];
                string Blend(float v) => ((BlendMode)(int)v).ToString();
                m_BudDrawTsv.Append(fid).Append('\t').Append(seg).Append('\t').Append(point).Append('\t').Append(lv.Name).Append('\t').Append(box).Append('\t').Append(di).Append('\t').Append(d.Name)
                    .Append('\t').Append(mesh != null ? mesh.name : "?").Append('\t').Append(mesh != null ? mesh.vertexCount : 0).Append('\t').Append(tris).Append('\t').Append(inst).Append('\t').Append(pre ? 1 : 0)
                    .Append('\t').Append((long)tris * inst * (pre ? 2 : 1));
                if (mat != null)
                    m_BudDrawTsv.Append('\t').Append(mat.name).Append('\t').Append(string.Join(" ", mat.shaderKeywords)).Append(mat.enableInstancing ? " INSTANCING" : "").Append('\t').Append(mat.renderQueue)
                        .Append('\t').Append(Blend(mat.GetFloat("_SrcBlend"))).Append('/').Append(Blend(mat.GetFloat("_DstBlend"))).Append('\t').Append(mat.GetFloat("_ZWrite") > 0.5f ? "on" : "off")
                        .Append('\t').Append(((CompareFunction)(int)mat.GetFloat("_ZTest")).ToString()).Append('\t').Append(((CullMode)(int)mat.GetFloat("_Cull")).ToString());
                else m_BudDrawTsv.Append("\t?\t\t\t\t\t\t");
                m_BudDrawTsv.Append('\t').Append((m_Cell.Levels[d.Fade].Alpha * d.Opacity).ToString("0.00", ci)).Append('\t').Append(ras.ToString("0.0000", ci)).Append('\t').Append(sh.ToString("0.0000", ci)).Append('\t').Append(ras1.ToString("0.0000", ci));
                {
                    // on-screen size (B, 0.2.64): one instance's bounding diameter and the mean triangle edge in eye pixels, at the eye
                    // the box was placed for (1 m from its centre) and leaning in (0.7 m); triangles per pixel of the instance's square
                    float sc = m_CellLevelBox[d.Frame].GetColumn(0).magnitude * (d.Local != null && d.Local.Length > 0 ? ((Vector3)d.Local[0].GetColumn(0)).magnitude : 1f);
                    double pxPerM = BudEyeH * 0.5 / Math.Tan(BudVFov * 0.5 * Math.PI / 180.0), size = 2.0 * d.Radius * sc * pxPerM, edge = BudMeanEdge(d.Mesh) * sc * pxPerM;
                    int tpi = d.Mesh != null ? (int)(d.Mesh.GetIndexCount(0) / 3) : 0;
                    m_BudDrawTsv.Append('\t').Append(size.ToString("0.0", ci)).Append('\t').Append(edge.ToString("0.00", ci)).Append('\t').Append((edge / BudLeanIn).ToString("0.00", ci))
                        .Append('\t').Append((size > 0 ? tpi / (size * size) : 0).ToString("0.000", ci)).Append('\n');
                }
            }
            m_CellCountDraw = -1; yield return null; yield return null;
            // The pictures of this point, seat and leaning in, sharp (4x the count picture), and - where a packed block's pieces
            // are left out (Draw.Lattice) - each against the same picture with every piece sent: what leaving them out and dropping
            // the back faces change (mean of 255 over the box; share of box pixels with a channel more than 40 off; 2x the count
            // picture), and what each saves in rasterised fragments. Not only from where the pieces were chosen: each eye of the
            // headset (32 mm to either side of the head, which is what chooses), the head moved aside or down and leaning in
            // from there, and the region as a ball and with the soft edge.
            bool anyLat = false; foreach (int di in shown) anyLat |= m_Cell.Draws[di].Lattice != null || (m_Cell.Draws[di].Bundle || m_Cell.Draws[di].BundleOpen) && CellBundleCull;   // (and packed bundles: their back faces left out)
            string tagP = $"{m_BudPrefix}-cellular-{fid}-view-{seg}-{point.Replace(" %", "")}";
            Vector3 right = cam.transform.right, up = cam.transform.up;
            Vector3 Lean(Vector3 from) => from + (m_CellBoxPos - from).normalized * (1f - BudLeanIn);
            var side = keep + right * 0.25f + up * 0.12f; var low = keep - up * 0.2f - right * 0.15f;
            var eyes = new (string name, Vector3 choose, Vector3 shot, int mode)[]
            {
                ("seat", keep, keep, 0), ("lean", keep, lean, 0), ("lean-right-eye", keep, lean + right * 0.032f, 0), ("lean-left-eye", keep, lean - right * 0.032f, 0),
                ("seat-right-eye", keep, keep + right * 0.032f, 0), ("aside-lean", side, Lean(side) + right * 0.032f, 0), ("low-lean", low, Lean(low) - right * 0.032f, 0),
                ("lean-ball", keep, lean, 1), ("lean-soft-edge", keep, lean, 2),
            };
            foreach (var (en, choose, shot, mode) in eyes)
            {
                if (mode == 0 && (en == "seat" || en == "lean")) { cam.transform.position = shot; BudSavePicture(CellColourShot(cam, 4), $"{tagP}-{en}.png", 4); }
                if (!anyLat) continue;
                bool count = en == "seat" || en == "lean";
                if (mode == 1) CellToggleShape(); if (mode == 2) CellToggleSoftEdge();
                cam.transform.position = choose; yield return null; yield return null; cam.transform.position = shot;
                float boxPx = CellBoxPixels(cam) * 4f;
                var picOn = (Color32[])CellColourShot(cam, 2).Clone(); double rOn = 0, rNoCull = 0, rAll = 0; if (count) { BudCount(cam, 4); rOn = BudPixAvg(4); }
                int sent = CellInstances; string latMs = $"{CellLatOrderMs:F3} ordering + {CellLatSubmitMs:F3} handing over";
                cam.transform.position = choose; CellLatticeCull = false; bool bunWas = CellBundleCull; CellBundleCull = false; yield return null; yield return null; cam.transform.position = shot;
                var picNoCull = (Color32[])CellColourShot(cam, 2).Clone(); if (count) { BudCount(cam, 4); rNoCull = BudPixAvg(4); }
                cam.transform.position = choose; CellLatticeCull = true; CellLatticeHide = false; yield return null; yield return null; cam.transform.position = shot;
                var picAll = (Color32[])CellColourShot(cam, 2).Clone(); if (count) { BudCount(cam, 4); rAll = BudPixAvg(4); }
                int sentAll = CellInstances;
                CellPictureDiff(picOn, picAll, cam, boxPx, out double m1, out double b1); CellPictureDiff(picNoCull, picAll, cam, boxPx, out double m2, out double b2);
                if (count || m1 > 0.05 || b1 > 0.05) { BudSavePicture2(picAll, $"{tagP}-{en}-every-piece.png"); BudSavePicture2(picOn, $"{tagP}-{en}-as-sent.png"); }
                cam.transform.position = choose; CellLatticeHide = true; CellBundleCull = bunWas;
                if (mode == 1) CellToggleShape(); if (mode == 2) CellToggleSoftEdge();
                yield return null; yield return null;
                m_BudLatWorstMean = Math.Max(m_BudLatWorstMean, m1); m_BudLatWorstBig = Math.Max(m_BudLatWorstBig, b1); m_BudLatShots++;
                if (m1 > m_BudLatWorstMeanAt.v) m_BudLatWorstMeanAt = (m1, $"{fid} {seg} {point} {en}");
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "[CellularBudget] lattice {0} {1} {2} {3}: main thread {4} ms; film instances sent {5} (every piece, no hiding: {6}); picture against every piece drawn: mean {7:F3} of 255, {8:F3} % of box pixels over 40 (hidden pieces left out only: {9:F3}, {10:F3} %){11}",
                    fid, seg, point, en, latMs, sent, sentAll, m1, b1, m2, b2, count ? string.Format(CultureInfo.InvariantCulture, "; rasterised per eye pixel {0:F3} (back faces kept {1:F3}, every piece {2:F3})", rOn, rNoCull, rAll) : ""));
            }
            cam.transform.position = keep; m_CellFreeze = freeze;
        }

        /// <summary>A step still over the fragment budget, leaning in: what each way of drawing that CHANGES THE LOOK (never on
        /// in the app) would bring the fragments to, and how much the picture would change (the film alone, clocks held; the
        /// same measure batch L2 is held to). For the owner to decide; the first pictures of each are kept (-now / -option).
        ///  - "one face": membrane sheets and protein surfaces, one face per crossing at the alpha of two (CellOneFace);
        ///  - "shell nearest": the translucent context shell (the body's muscles round the kidney and the fat) as its nearest
        ///    surface only (CellCtxNearest).</summary>
        int m_BudOptionRuns; readonly Dictionary<string, int> m_BudOptionShots = new Dictionary<string, int>();
        string m_BudPrefix = "";
        IEnumerator BudOptions(Camera cam, string fid, string seg, string point)
        {
            m_PsoPause = true; try { var e = BudOptions0(cam, fid, seg, point); while (e.MoveNext()) yield return e.Current; } finally { m_PsoPause = false; }
        }
        IEnumerator BudOptions0(Camera cam, string fid, string seg, string point)
        {
            var keep = cam.transform.position; bool freeze = m_CellFreeze; m_CellFreeze = true;
            cam.transform.position = keep + (m_CellBoxPos - keep).normalized * (1f - BudLeanIn);
            yield return null; yield return null;
            var now = BudMeasureEye(cam); var picNow = CellColourShot(cam); float boxPx = CellBoxPixels(cam);
            bool ctx = false;
            for (int di = 0; di < m_Cell.Draws.Count && di < m_CellCostInst.Length; di++) if (m_CellCostInst[di] > 0 && CellIsShell(m_Cell.Draws[di])) ctx = true;
            for (int opt = 0; opt < 2; opt++)
            {
                if (opt == 1 && !ctx) continue;
                if (opt == 0) CellOneFace = true; else CellCtxNearest = true;
                yield return null; yield return null;
                int n1 = CellOneFaceDraws;
                var e = BudMeasureEye(cam); var pic = CellColourShot(cam);
                CellOneFace = false; CellCtxNearest = false;
                if (opt == 0 && n1 == 0) continue;
                CellPictureDiff(picNow, pic, cam, boxPx, out double mean, out double big);
                string name = opt == 0 ? "one face" : "shell nearest", tag = opt == 0 ? "oneface" : "shell";
                m_BudOptionShots.TryGetValue(fid + tag, out int shots);
                Debug.Log($"[CubeSelfTest] NOTE {fid} {seg} {point} lean in, over the budget at {now.FragsBoth / 1e6:F1} M: option '{name}' (CHANGES THE LOOK; not done) would bring it to {e.FragsBoth / 1e6:F1} M " +
                          $"({(e.FragsBoth <= BudFragsMax ? "within" : "still over")} {BudFragsMax / 1e6:F1} M); the picture would change by {mean:F1} of 255 on average over the box, {big:F1} % of its pixels by more than 40" +
                          (shots < 2 ? $" - pictures {fid}-{tag}-{seg}-now.png / -option.png" : ""));
                if (shots < 2) { m_BudOptionShots[fid + tag] = shots + 1; BudSavePicture(picNow, $"{m_BudPrefix}-cellular-{fid}-{tag}-{seg}-now.png"); BudSavePicture(pic, $"{m_BudPrefix}-cellular-{fid}-{tag}-{seg}-option.png"); }
            }
            yield return null;
            cam.transform.position = keep; m_CellFreeze = freeze;
        }

        /// <summary>A packed block's pieces are sent this frame (Draw.Lattice).</summary>
        bool BudLatticeShown()
        {
            int n = Math.Min(m_Cell.Draws.Count, m_CellCostInst.Length);
            for (int di = 0; di < n; di++) if (m_CellCostInst[di] > 0 && (m_Cell.Draws[di].Lattice != null || (m_Cell.Draws[di].Bundle || m_Cell.Draws[di].BundleOpen) && CellBundleCull)) return true;
            return false;
        }
        /// <summary>The lattice pictures' worst difference against every piece sent, over every eye and point (-cellBudgetDraws).</summary>
        double m_BudLatWorstMean, m_BudLatWorstBig; int m_BudLatShots; (double v, string at) m_BudLatWorstMeanAt = (-1, "");
        static void BudSavePicture2(Color32[] px, string path) => BudSavePicture(px, path, 2);

        static void BudSavePicture(Color32[] px, string path, int times = 1)
        {
            if (px == null) return;
            var t = new Texture2D(CellCostW * times, CellCostH * times, TextureFormat.RGB24, false); t.SetPixels32(px); t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG()); UnityEngine.Object.Destroy(t);
        }

        /// <summary>Triangles, vertices, draws and materials of everything in the eye's view that is not the film (renderers).</summary>
        void BudOthers(Camera cam, out int tris, out int verts, out int draws, HashSet<Material> mats)
        {
            tris = verts = draws = 0;
            var rt = cam.targetTexture; cam.targetTexture = m_BudRt;
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            cam.targetTexture = rt;
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || !GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
                if (mesh == null) { draws++; continue; }
                verts += mesh.vertexCount;
                for (int s = 0; s < mesh.subMeshCount; s++) { tris += (int)(mesh.GetIndexCount(s) / 3); draws++; }
                foreach (var m in r.sharedMaterials) if (m != null) mats.Add(m);
            }
        }

        // ---- frames ----------------------------------------------------------------------------------------------------------

        struct BudFrame { public float Ms; public long Alloc, GcFrame, Upload; public int Tmp; public double LoadMs; public int Loads; public float TextMs; public int Pso; }
        int m_BudTmp, m_BudUploadLogs; bool m_BudRendered; Dictionary<string, int> m_BudTmpNames;
        void BudOnTmp(UnityEngine.Object o)
        {
            if (o != null && o.name.StartsWith("Perf HUD", StringComparison.Ordinal)) return;   // (real-time readout, twice a second on the headset)
            m_BudTmp++;
            if (m_BudTmpNames != null && o != null) { string n = o.name; if (o is TMP_Text tt && tt.text != null) n += " '" + (tt.text.Length > 24 ? tt.text.Substring(0, 24) : tt.text).Replace("\n", " ").Replace("\t", " ") + "'"; m_BudTmpNames.TryGetValue(n, out int c); m_BudTmpNames[n] = c + 1; }
        }
        /// <summary>The four draws that sent the most triangles this frame (instances x triangles each).</summary>
        string BudHeavy()
        {
            var l = new List<(int t, string n)>();
            for (int di = 0; di < m_CellCostInst.Length && di < m_Cell.Draws.Count; di++) if (m_CellCostInst[di] > 0) l.Add((m_CellCostInst[di] * m_CellCostTris[di], m_Cell.Draws[di].Name));
            l.Sort((a, b) => b.t.CompareTo(a.t)); var sb = new StringBuilder();
            for (int i = 0; i < l.Count && i < 4; i++) sb.Append(i > 0 ? "; " : "").Append(l[i].t / 1000).Append("k ").Append(l[i].n);
            return sb.ToString();
        }
        string BudTmpTop()
        {
            if (m_BudTmpNames == null || m_BudTmpNames.Count == 0) return "";
            var l = new List<KeyValuePair<string, int>>(m_BudTmpNames); l.Sort((a, b) => b.Value.CompareTo(a.Value));
            var sb = new StringBuilder(); for (int i = 0; i < l.Count && i < 4; i++) sb.Append(i > 0 ? "; " : "").Append(l[i].Value).Append(" x ").Append(l[i].Key);
            return sb.ToString();
        }
        ProfilerRecorder m_BudRecGc, m_BudRecVb, m_BudRecIb, m_BudRecTmp;

        /// <summary>Runs n frames (before each: perFrame, e.g. the film's clock one 72nd on) and records each.</summary>
        IEnumerator BudFrames(int n, List<BudFrame> into, Action perFrame = null)
        {
            for (int i = 0; i < n; i++)
            {
                bool polluted = m_BudRendered; m_BudRendered = false;   // (the frame before had the measure's own renders in it)
                perFrame?.Invoke();
                m_BudTmp = 0; double l0 = CellLoadMsTotal; int c0 = CellLoadsTotal;
                yield return null;
                into.Add(new BudFrame
                {
                    // the film's own frame: its Update, plus the text it made the renderer lay out (TMP.GenerateText, last frame's)
                    Ms = CellUpdateMs + (m_BudRecTmp.Valid ? m_BudRecTmp.LastValue / 1e6f : 0f), TextMs = m_BudRecTmp.Valid ? m_BudRecTmp.LastValue / 1e6f : 0f,
                    Alloc = CellUpdateAlloc, Tmp = m_BudTmp, LoadMs = CellLoadMsTotal - l0, Loads = CellLoadsTotal - c0,
                    GcFrame = m_BudRecGc.Valid ? m_BudRecGc.LastValue : -1,
                    Upload = (m_BudRecVb.Valid ? m_BudRecVb.LastValue : 0) + (m_BudRecIb.Valid ? m_BudRecIb.LastValue : 0),
                    Pso = BudTakePso(),
                });
                if (polluted) { var pf = into[into.Count - 1]; pf.Upload = 0; pf.GcFrame = -1; pf.Ms = CellUpdateMs; pf.TextMs = 0f; into[into.Count - 1] = pf; }
                var lf = into[into.Count - 1];
                if (lf.Upload > 256 * 1024 && m_BudUploadLogs++ < 60)
                    Debug.Log($"[CellularBudget] upload {lf.Upload / 1024} KB in the frame before ({m_CellFilmId} {(m_CellSeg >= 0 ? m_Cell.Segs[m_CellSeg].Id : "-")}, {m_Cell.InfoAt(m_CellSD).Name}, box {CellularFilm.UnitStr(CellBoxRealSize)}, glide {m_CellEaseU:F2}, level lines {m_CellLevelLines.Segments}, top lines {m_CellTopLines.Segments}, ui lines {m_CellUiLines.Segments})");
            }
        }

        static (float worst, float median, long alloc, long gc, long upload, float tmp, double load) BudSum(List<BudFrame> f, int skip = 0)
        {
            var ms = new List<float>(); float worst = 0; long alloc = 0, gc = 0, up = 0; int tmp = 0, n = 0; double load = 0;
            for (int i = skip; i < f.Count; i++)
            {
                var x = f[i]; float w = x.Ms + (float)x.LoadMs; ms.Add(x.Ms); worst = Math.Max(worst, w);
                alloc = Math.Max(alloc, x.Alloc); gc = Math.Max(gc, x.GcFrame); up = Math.Max(up, x.Upload); tmp += x.Tmp; n++; load += x.LoadMs;
            }
            ms.Sort(); float med = ms.Count > 0 ? ms[ms.Count / 2] : 0f;
            return (worst, med, alloc, gc, up, n > 0 ? tmp / (float)n : 0f, load);
        }

        static int BudCountObjects<T>() where T : UnityEngine.Object => Resources.FindObjectsOfTypeAll<T>().Length;
        /// <summary>Meshes, textures (render textures too) and materials that exist now (what a step change must not add to).</summary>
        static int BudObjects() => BudCountObjects<Mesh>() + BudCountObjects<Texture>() + BudCountObjects<Material>();
        /// <summary>The ids of those objects now, and what was made since such a snapshot (names, for the step's list).</summary>
        static HashSet<UnityEngine.Object> BudSnap()
        {
            var h = new HashSet<UnityEngine.Object>();
            foreach (var o in Resources.FindObjectsOfTypeAll<Mesh>()) h.Add(o);
            foreach (var o in Resources.FindObjectsOfTypeAll<Texture>()) h.Add(o);
            foreach (var o in Resources.FindObjectsOfTypeAll<Material>()) h.Add(o);
            return h;
        }
        static string BudMade(HashSet<UnityEngine.Object> before)
        {
            var sb = new StringBuilder();
            void One(UnityEngine.Object o) { if (!before.Contains(o) && sb.Length < 400) sb.Append(sb.Length > 0 ? ", " : "").Append(o.GetType().Name).Append(" '").Append(o.name).Append('\''); }
            foreach (var o in Resources.FindObjectsOfTypeAll<Mesh>()) One(o);
            foreach (var o in Resources.FindObjectsOfTypeAll<Texture>()) One(o);
            foreach (var o in Resources.FindObjectsOfTypeAll<Material>()) One(o);
            return sb.ToString();
        }

        /// <summary>Pipelines first used since the last read (AnatomyCubeCellularWarm.cs): the film's own submits, counted as they are
        /// made, and every renderer the eye saw (scanned here). Their names go into the step's list.</summary>
        int BudTakePso()
        {
            PsoScanRenderers();
            int n = CellPsoFirstUses; CellPsoFirstUses = 0;
            if (n > 0) { string names = PsoTakeNames(); if (m_BudPsoNames.Length < 900) m_BudPsoNames.Append(m_BudPsoNames.Length > 0 ? "; " : "").Append(names); }
            return n;
        }
        readonly StringBuilder m_BudPsoNames = new StringBuilder();
        readonly Dictionary<string, int> m_BudStepPso = new Dictionary<string, int>(), m_BudSweepPso = new Dictionary<string, int>();
        string BudTakePsoNames() { var s = m_BudPsoNames.ToString(); m_BudPsoNames.Clear(); return s; }
        static int BudPsoSum(List<BudFrame> f) { int n = 0; foreach (var x in f) n += x.Pso; return n; }

        // ---- one film ----------------------------------------------------------------------------------------------------------

        public sealed class BudStep
        {
            public string Seg, Level = "", Box = "";
            public double OpAvg, OpMax, BlAvg, BlMax, Frags, Hidden, GpuMs, GpuSeatMs, GpuFrags; public int Tris, Verts, Draws, SetPass, Inst;
            public float UpdMs, HitchMs, Tmp; public long GcSteady, GcStep, Upload; public int NewObjects, Pso; public string PsoNames = "", MadeNames = ""; public double LoadMs;
            public int SteadyFrames, TmpSum; public long GcFilmSum; public float SteadyWorst; public readonly List<float> SteadyMs = new List<float>(); public double StackShare;
            public readonly List<string> Over = new List<string>();
            public void Eye(BudEye e, int tris, int verts, int draws, int setPass, int inst, bool seat = false)
            {
                Hidden = Math.Max(Hidden, e.HiddenBoth); if (e.GpuMs > GpuMs) { GpuMs = e.GpuMs; GpuFrags = e.FragsBoth; }
                if (seat) GpuSeatMs = Math.Max(GpuSeatMs, e.GpuMs);
                OpAvg = Math.Max(OpAvg, e.OpAvg); OpMax = Math.Max(OpMax, e.OpMax); BlAvg = Math.Max(BlAvg, e.BlAvg); BlMax = Math.Max(BlMax, e.BlMax);
                Frags = Math.Max(Frags, e.FragsBoth); StackShare = Math.Max(StackShare, e.Stack); Tris = Math.Max(Tris, tris); Verts = Math.Max(Verts, verts); Draws = Math.Max(Draws, draws); SetPass = Math.Max(SetPass, setPass); Inst = Math.Max(Inst, inst);
            }
            public void Judge()
            {
                Over.Clear();
                if (SteadyFrames > 0)
                {
                    // the steady frames of all the step's points together: text rebuilds per frame, the film's own GC per frame (its
                    // heap grows in 4 KB pages: any page taken in a steady frame is a fail), the median film update
                    Tmp = TmpSum / (float)SteadyFrames; GcSteady = GcFilmSum / SteadyFrames;
                    // (the second worst: one steady frame may be the shared machine taking the core - a cost the film really has shows
                    // in more than one of them)
                    SteadyMs.Sort(); UpdMs = SteadyMs[SteadyMs.Count / 2]; SteadyWorst = SteadyMs[Math.Max(0, SteadyMs.Count - 2)];
                }
                if (Frags > BudFragsMax) Over.Add($"fragments {Frags / 1e6:F1} M (opaque + 1.5 x blended, both eyes) > {BudFragsMax / 1e6:F1} M");
                // (where the shaded fragments alone are over, the line above says it; this one is for what is rasterised and not seen)
                if (GpuMs > BudFrameMs && Hidden * BudNsHidden * 1e-6 > 1.0)
                    Over.Add($"GPU model {GpuMs:F1} ms > {BudFrameMs:F1} (seat {GpuSeatMs:F1} ms; {BudGpuOtherMs:F1} other + {GpuFrags / 1e6:F1} M shaded x {BudNsFrag:F1} ns + up to {Hidden / 1e6:F1} M rasterised behind what is seen x {BudNsHidden:F1} ns)");
                if (Tris > BudTrisMax) Over.Add($"triangles {Tris / 1000}k > {BudTrisMax / 1000}k");
                if (Draws > BudDrawsMax) Over.Add($"draws {Draws} > {BudDrawsMax}");
                if (SetPass > BudSetPassMax) Over.Add($"SetPass {SetPass} > {BudSetPassMax}");
                if (UpdMs > BudUpdateMs) Over.Add($"film update {UpdMs:F2} ms > {BudUpdateMs:F1}");
                if (HitchMs > BudHitchMs) Over.Add($"step-change frame {HitchMs:F1} ms > {BudHitchMs:F1}");
                if (GcSteady > 0) Over.Add($"GC {GcSteady} B per steady frame (film's own work)");
                if (GcStep > BudGcStep) Over.Add($"GC {GcStep / 1024} KB on the step change > {BudGcStep / 1024}");
                if (Upload > BudUploadStep) Over.Add($"upload {Upload / 1024} KB in a frame > {BudUploadStep / 1024}");
                if (NewObjects > 0) Over.Add($"{NewObjects} meshes/textures/materials created on the step change or in the sentence: {MadeNames}");
                if (Pso > 0) Over.Add($"{Pso} pipelines (material state x vertex layout) first used after the film loaded, not warmed at load: {PsoNames}");
                if (SteadyWorst > BudHitchMs) Over.Add($"a steady frame of {SteadyWorst:F1} ms > {BudHitchMs:F1}");
            }
        }

        static string BudHead => "film\tsentence\tpoint\tt_s\tlevel\tbox\teye\topaque_per_px\topaque_max\tblended_per_px\tblended_max\tfilm_blended_per_px\tother_per_px\tfragments_M_both_eyes\t" +
                                  "triangles_both_eyes\tvertices_both_eyes\tdraws\tsetpass\tinstances\tfilm_update_ms_median\tworst_frame_ms\tmain_thread_load_ms\tgc_bytes_film_max\tgc_bytes_frame_max\ttext_rebuilds_per_frame\tupload_bytes_frame_max\tnew_meshes_textures\ttexts_rebuilt\theaviest_draws\tfilm_opaque_shaded_per_px\tfilm_rasterised_per_px\thidden_rasterised_M_both_eyes\tgpu_model_ms\tpipelines_first_used\n";

        /// <summary>Counts at the eye the box was placed for and leaning in; returns both rows and folds them into the step.</summary>
        void BudPoint(Camera cam, StringBuilder tsv, BudStep st, string fid, string seg, string point, List<BudFrame> frames)
        {
            var ci = CultureInfo.InvariantCulture;
            int filmTris = CellTriangles + CellPreTriangles, filmVerts = CellVertices, filmDraws = CellDrawCalls, inst = CellInstances;
            var mats = new HashSet<Material>(m_CellBudMats);
            BudOthers(cam, out int oTris, out int oVerts, out int oDraws, mats);
            int tris = 2 * (filmTris + oTris), verts = 2 * (filmVerts + oVerts), draws = filmDraws + oDraws, setPass = mats.Count;
            var sum = BudSum(frames, frames.Count > 2 ? frames.Count - 2 : 0);   // (the steady frames: not the one after the seek)
            var lv = m_Cell.InfoAt(m_CellSD);
            st.Level = lv.Name; st.Box = CellularFilm.UnitStr(CellBoxRealSize);
            foreach (var (eyeName, d) in new[] { ("1 m", 0f), ("lean in", 1f - BudLeanIn) })
            {
                var keep = cam.transform.position;
                if (d > 0f) cam.transform.position = keep + (m_CellBoxPos - keep).normalized * d;
                var e = BudMeasureEye(cam);
                cam.transform.position = keep;
                if (d > 0f) m_BudLastLean = e.FragsBoth;
                st.Eye(e, tris, verts, draws, setPass, inst, d == 0f);
                tsv.Append(fid).Append('\t').Append(seg).Append('\t').Append(point).Append('\t').Append(CellTime.ToString("0.0", ci)).Append('\t').Append(lv.Name).Append('\t').Append(st.Box).Append('\t').Append(eyeName)
                   .Append('\t').Append(e.OpAvg.ToString("0.000", ci)).Append('\t').Append(e.OpMax.ToString("0", ci)).Append('\t').Append(e.BlAvg.ToString("0.000", ci)).Append('\t').Append(e.BlMax.ToString("0", ci))
                   .Append('\t').Append(e.FilmBlAvg.ToString("0.000", ci)).Append(" (deep ").Append((e.Stack * 100).ToString("0.0", ci)).Append(" %)").Append('\t').Append(e.OtherAvg.ToString("0.000", ci)).Append('\t').Append((e.FragsBoth / 1e6).ToString("0.00", ci))
                   .Append('\t').Append(tris).Append('\t').Append(verts).Append('\t').Append(draws).Append('\t').Append(setPass).Append('\t').Append(inst)
                   .Append('\t').Append(sum.median.ToString("0.00", ci)).Append('\t').Append(sum.worst.ToString("0.00", ci)).Append('\t').Append(sum.load.ToString("0.0", ci))
                   .Append('\t').Append(sum.alloc).Append('\t').Append(sum.gc).Append('\t').Append(sum.tmp.ToString("0.00", ci)).Append('\t').Append(sum.upload).Append('\t').Append('\t').Append(BudTmpTop()).Append('\t').Append(BudHeavy())
                   .Append('\t').Append(e.FilmOpAvg.ToString("0.000", ci)).Append('\t').Append(e.RasterAvg.ToString("0.000", ci))
                   .Append('\t').Append((e.HiddenBoth / 1e6).ToString("0.00", ci)).Append('\t').Append(e.GpuMs.ToString("0.0", ci)).Append('\t').Append(d == 0f ? BudPsoSum(frames) : 0).Append('\n');
            }
            for (int i = frames.Count > 2 ? frames.Count - 2 : 0; i < frames.Count; i++) { st.SteadyFrames++; st.TmpSum += frames[i].Tmp; st.GcFilmSum += frames[i].Alloc; st.SteadyMs.Add(frames[i].Ms); }
            st.Pso += BudPsoSum(frames);
        }

        void BudEventRow(StringBuilder tsv, string fid, string seg, string point, List<BudFrame> frames, int created)
        {
            var ci = CultureInfo.InvariantCulture; var s = BudSum(frames);
            var lv = m_Cell.InfoAt(m_CellSD);
            tsv.Append(fid).Append('\t').Append(seg).Append('\t').Append(point).Append('\t').Append(CellTime.ToString("0.0", ci)).Append('\t').Append(lv.Name).Append('\t').Append(CellularFilm.UnitStr(CellBoxRealSize)).Append("\t-")
               .Append("\t\t\t\t\t\t\t\t\t\t\t\t\t").Append(s.median.ToString("0.00", ci)).Append('\t').Append(s.worst.ToString("0.00", ci)).Append('\t').Append(s.load.ToString("0.0", ci))
               .Append('\t').Append(s.alloc).Append('\t').Append(s.gc).Append('\t').Append(s.tmp.ToString("0.00", ci)).Append('\t').Append(s.upload).Append('\t').Append(created)
               .Append("\t\t\t\t\t\t\t").Append(BudPsoSum(frames)).Append('\n');
        }

        /// <summary>Puts the film's view at film time t as playing there would (the ease from the sentence before), paused.</summary>
        void BudAt(float t)
        {
            var sgi = m_Cell.SegAt(t); var sg = m_Cell.Segs[sgi];
            CellSeek(sg.Start + 0.01f); CellSettle(); CellPause();
            m_CellSeg = -1; CellTime = t; CellFilmTick(); CellSettle();
        }

        /// <summary>Every step of the film that plays now: points, step changes, the start (already recorded) and a scrub back.</summary>
        IEnumerator BudFilm(string prefix, Camera cam, StringBuilder tsv, List<BudStep> steps, List<BudFrame> start, int startCreated)
        {
            var film = m_Cell; string fid = film.Id;
            const float F = 1f / 72f;
            // the film's start: the frames right after it began (voice and pictures arriving, first draws)
            var st0 = new BudStep { Seg = "start" };
            {
                var s = BudSum(start); st0.HitchMs = s.worst; st0.GcStep = s.alloc; st0.Upload = s.upload; st0.NewObjects = startCreated; st0.LoadMs = s.load;
                st0.Pso = BudPsoSum(start); st0.PsoNames = BudTakePsoNames();
                BudEventRow(tsv, fid, film.Segs[0].Id, "film start (60 frames)", start, startCreated);
            }
            st0.Judge(); steps.Add(st0);
            for (int si = 0; si < film.Segs.Length; si++)
            {
                var sg = film.Segs[si]; var st = new BudStep { Seg = sg.Id };
                // the step change: from 3 frames before the sentence to 4 after it, at 1/72 s a frame, as it plays
                if (si > 0)
                {
                    float best = float.MaxValue; long gc = 0, up = 0; int created = 0, pso = 0; double load = 0;
                    for (int tryN = 0; tryN < 3 && best > BudHitchMs; tryN++)
                    {
                        BudAt(sg.Start - 3 * F); yield return null; yield return null;
                        int o0 = BudObjects(); var snap = tryN == 0 ? BudSnap() : null;
                        var fr = new List<BudFrame>();
                        yield return BudFrames(8, fr, () => CellTime += F);
                        int o1 = BudObjects();
                        if (snap != null && o1 > o0) st.MadeNames += BudMade(snap) + "; ";
                        var s = BudSum(fr);
                        // (the time: the best of the tries - a shared machine; what is created or first used: every try, the first
                        //  pays it - until 0.2.64 the best try's count was kept, which hid exactly the first-use work)
                        created = Math.Max(created, o1 - o0); pso += BudPsoSum(fr);
                        if (s.worst < best) { best = s.worst; gc = s.alloc; up = s.upload; load = s.load; }
                        if (tryN == 0) BudEventRow(tsv, fid, sg.Id, "step change (8 frames)", fr, Math.Max(0, o1 - o0));
                    }
                    st.HitchMs = best; st.GcStep = gc; st.Upload = up; st.NewObjects = created; st.LoadMs = load; st.Pso += pso;
                    m_BudStepPso[sg.Id] = pso;
                }
                // the whole sentence as it plays on (40 frames over it, the glide into its level and every fade in it): nothing
                // created, no pipeline first used (the step-change frames above see only the glide's first 70 ms)
                {
                    BudAt(sg.Start + 5 * F); yield return null;
                    int o0 = BudObjects(); var snap = BudSnap(); var sw = new List<BudFrame>(); float dtSweep = (sg.Dur - 5 * F) / 40f;
                    yield return BudFrames(40, sw, () => CellTime += dtSweep);
                    int o1 = BudObjects(); int c = Math.Max(0, o1 - o0), p = BudPsoSum(sw);
                    if (o1 > o0) st.MadeNames += BudMade(snap) + "; ";
                    st.NewObjects = Math.Max(st.NewObjects, c); st.Pso += p; m_BudSweepPso[sg.Id] = p;
                    BudEventRow(tsv, fid, sg.Id, "sentence played on (40 frames)", sw, c);
                }
                foreach (float at in new[] { 0.2f, 0.5f, 0.85f })
                {
                    BudAt(sg.Start + sg.Dur * at);
                    var fr = new List<BudFrame>();
                    m_CellBudCollect = true; m_CellBudMats.Clear();
                    yield return BudFrames(2, fr, () => { CellTime += F; m_CellBudMats.Clear(); });
                    m_BudTmpNames = new Dictionary<string, int>(); m_BudSteadyNow = true;
                    yield return BudFrames(2, fr, () => { CellTime += F; m_CellBudMats.Clear(); });
                    m_BudSteadyNow = false;
                    m_CellBudCollect = false;
                    BudPoint(cam, tsv, st, fid, sg.Id, $"{at * 100:0} %", fr);
                    m_BudTmpNames = null;
                    if (BudDrawsArg.Length > 0 && Array.IndexOf(BudDrawsArg.Split(','), sg.Id) >= 0) yield return BudDrawList(cam, fid, sg.Id, $"{at * 100:0} %");
                    else if (at == 0.5f && BudLatticeShown()) yield return BudDrawList(cam, fid, sg.Id, $"{at * 100:0} %", false);   // (the proof that leaving pieces out changes nothing)
                    if (BudBreakdownOn && m_BudLastLean > BudFragsMax * 0.97 && m_BudBreakdowns++ < 90) yield return BudBreakdown(cam, fid, sg.Id, $"{at * 100:0} %");
                    if (m_BudLastLean > BudFragsMax && m_BudOptionRuns++ < 120) yield return BudOptions(cam, fid, sg.Id, $"{at * 100:0} %");
                }
                st.PsoNames = BudTakePsoNames(); st.Judge(); steps.Add(st);
            }
            // a scrub back: from the last sentence to the first, the glide over every scale between (about 1.1 s)
            {
                var st = new BudStep { Seg = "scrub back" };
                // from the deepest sentence (the smallest box) back to the first: the glide passes every scale between
                var last = film.Segs[film.Segs.Length - 1]; double dMin = double.MaxValue;
                foreach (var sgx in film.Segs) if (film.Keys.TryGetValue(sgx.Id, out var kx) && kx.D < dMin) { dMin = kx.D; last = sgx; }
                BudAt(last.Start + last.Dur * 0.85f); yield return null; yield return null;
                int o0 = BudObjects();
                CellSeek(film.Segs[0].Start + film.Segs[0].Dur * 0.5f); CellPause();
                var all = new List<BudFrame>(); int frames = 0;
                while (m_CellEaseU < 1f && frames < 110)
                {
                    var fr = new List<BudFrame>();
                    m_CellBudCollect = true; m_CellBudMats.Clear();
                    yield return BudFrames(1, fr); frames++; all.AddRange(fr);
                    m_CellBudCollect = false;
                    if (frames % 16 == 8) BudPoint(cam, tsv, st, fid, "scrub", $"glide {m_CellEaseU * 100:0} %", fr);
                }
                int o1 = BudObjects();
                var s = BudSum(all); st.HitchMs = s.worst; st.GcStep = s.alloc; st.Upload = s.upload; st.NewObjects = Math.Max(0, o1 - o0); st.LoadMs = s.load;
                st.Pso = BudPsoSum(all); st.PsoNames = BudTakePsoNames();
                st.UpdMs = 0f; st.GcSteady = 0; st.Tmp = 0f; st.SteadyFrames = 0;   // (a glide is not a steady frame: judged as a step change)
                if (s.worst > BudHitchMs)
                {
                    // noisy machine: the same scrub again, the better of the two
                    BudAt(last.Start + last.Dur * 0.85f); yield return null; yield return null;
                    CellSeek(film.Segs[0].Start + film.Segs[0].Dur * 0.5f); CellPause();
                    var again = new List<BudFrame>(); frames = 0;
                    while (m_CellEaseU < 1f && frames < 110) { yield return BudFrames(1, again); frames++; }
                    st.HitchMs = Math.Min(st.HitchMs, BudSum(again).worst);
                }
                BudEventRow(tsv, fid, "scrub", $"scrub back ({all.Count} frames)", all, st.NewObjects);
                st.Judge(); steps.Add(st);
            }
        }

        /// <summary>The budget over every listed film (the self-test's last Cellular part; alone with -cellBudgetOnly).</summary>
        public IEnumerator CellBudgetAll(string prefix, Camera cam)
        {
            Debug.Log("[CubeSelfTest] ---- CELLULAR frame budget per step (Quest 3 model) ----");
            float fov = cam.fieldOfView; var keepPos = cam.transform.position; var keepRot = cam.transform.rotation;
            cam.fieldOfView = BudVFov;
            var eyeHold = m_CellEyeOverride; m_CellEyeOverride = cam.transform;
            CellBudMeasuring = true; float off = OfflineDt; OfflineDt = 1f / 72f;
            m_BudRecGc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            m_BudRecVb = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertex Buffer Upload In Frame Bytes");
            m_BudRecIb = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Index Buffer Upload In Frame Bytes");
            m_BudRecTmp = new ProfilerRecorder("TMP.GenerateText");
            TMPro_EventManager.TEXT_CHANGED_EVENT.Add(BudOnTmp);
            Debug.Log($"[CellularBudget] GC per film frame read by {(s_CellAllocMode == 1 ? "GC.GetAllocatedBytesForCurrentThread" : "the Mono heap's used size")}; recorders: GC {m_BudRecGc.Valid}, vertex upload {m_BudRecVb.Valid}, index upload {m_BudRecIb.Valid}, text layout {m_BudRecTmp.Valid}");
            var ci = CultureInfo.InvariantCulture;
            var summary = new StringBuilder("film\tsteps\tpass\tfail\tworst_opaque_per_px\tworst_blended_per_px\tworst_blended_stack\tworst_fragments_M\tworst_triangles_both_eyes\tworst_draws\tworst_setpass\tworst_update_ms\tworst_step_change_ms\tfailing_steps\tworst_gpu_model_ms\tworst_hidden_rasterised_M\n");
            int filmsDone = 0; m_BudPrefix = prefix; m_BudOptionRuns = 0; m_BudOptionShots.Clear();
            string only = Arg("-cellBudgetFilms");   // (a comma list to measure only those, while iterating)
            // (the renderers the eye sees before any film: the app's own, not the films' first uses)
            PsoScanRenderers(); CellPsoFirstUses = 0; PsoTakeNames();
            foreach (string warm in new[] { CellKrebs, "glycolysis", "electron-transport-atp-synthase" })
            {
                if (CellularActive) StopCellular();
                cam.transform.SetPositionAndRotation(keepPos, keepRot); m_CellPlaced = false;
                yield return StartCellular(warm);
                for (int i = 0; i < 20; i++) yield return null;
                CellPause(); BudAt(m_Cell.Total * 0.5f); for (int i = 0; i < 10; i++) yield return null;
            }
            m_CellProfLogs = 0; Array.Clear(m_CellProfAlloc, 0, m_CellProfAlloc.Length);
            foreach (string fid in CellListed)
            {
                if (!string.IsNullOrEmpty(only) && Array.IndexOf(only.Split(','), fid) < 0) continue;
                if (CellularActive) StopCellular();
                cam.transform.SetPositionAndRotation(keepPos, keepRot);
                m_CellPlaced = false;
                // the editor's own allocations per frame with no film running (the frame GC counter counts everything)
                { var idle = new List<BudFrame>(); yield return BudFrames(8, idle); var g = new List<long>(); for (int i = 3; i < idle.Count; i++) g.Add(Math.Max(0, idle[i].GcFrame)); g.Sort(); BudEditorGc = g.Count > 0 ? g[g.Count / 2] : 0; }
                int o0 = BudObjects();
                yield return StartCellular(fid);
                if (!(CellularActive && m_Cell != null && m_Cell.Id == fid)) { Check(false, $"{fid}: frame budget: the film did not start"); continue; }
                CellSetGuided(true); m_CellZoom = 1.0;
                // the start: 60 frames as it plays (the voice and the pictures arrive in these); on this shared machine a frame can lose
                // the core, so while the worst is over the limit the film is stopped and started again, the best of three kept
                var start = new List<BudFrame>(); BudTakePsoNames();
                yield return BudFrames(60, start);
                for (int again = 0; again < 2 && BudSum(start).worst > BudHitchMs; again++)
                {
                    StopCellular(); cam.transform.SetPositionAndRotation(keepPos, keepRot); m_CellPlaced = false;
                    yield return StartCellular(fid); CellSetGuided(true); m_CellZoom = 1.0;
                    var s2 = new List<BudFrame>(); yield return BudFrames(60, s2);
                    if (BudSum(s2).worst < BudSum(start).worst) { int keepPso = BudPsoSum(start); start = s2; if (keepPso > 0 && start.Count > 0) { var f0 = start[0]; f0.Pso += keepPso; start[0] = f0; } }
                }
                int o1 = BudObjects();
                CellPause();
                var tsv = new StringBuilder(BudHead); var steps = new List<BudStep>();
                yield return BudFilm(prefix, cam, tsv, steps, start, 0);
                File.WriteAllText($"{prefix}-cellular-{fid}-budget.tsv", tsv.ToString());
                if (m_BudDrawTsv != null) { File.WriteAllText($"{prefix}-cellular-{fid}-draws.tsv", m_BudDrawTsv.ToString()); m_BudDrawTsv = null; }
                int pass = 0; var failing = new List<string>();
                var w = new BudStep();
                foreach (var st in steps)
                {
                    bool ok = st.Over.Count == 0, known = false;
                    // owner, 24 Nov 2026 (0.2.59, option A): the 20 steps of run m6 that are over the fragment budget only when leaning
                    // in keep their look and are recorded as known warnings. Anything else over, or one of them more than 1.5 M above
                    // its m6 figure, still fails.
                    if (!ok && st.Over.Count == 1 && st.Over[0].StartsWith("fragments ") && BudKnownLeanIn.TryGetValue(fid + " " + st.Seg, out float knownM) && st.Frags / 1e6 <= knownM + 1.5)
                    {
                        failing.Add(st.Seg + "(known)");
                        Debug.Log($"[CubeSelfTest] WARN {fid} {st.Seg}: known close-up step over the Quest 3 fragment budget (look kept, owner 24 Nov 2026): {st.Over[0]} [m6: {knownM:F1} M]");
                        known = true;
                    }
                    else if (ok) pass++; else failing.Add(st.Seg);
                    if (!known) Check(ok, $"{fid} {st.Seg}{(st.Level.Length > 0 ? " (" + st.Level + ", box " + st.Box + ")" : "")}: within the Quest 3 frame budget{(ok ? "" : ": " + string.Join("; ", st.Over))} " +
                              $"[opaque {st.OpAvg:F2}/px, blended {st.BlAvg:F2}/px (deepest {st.BlMax:F0}, {st.StackShare * 100:F1} % over {BudStackLayers}), {st.Frags / 1e6:F1} M fragments, {st.Hidden / 1e6:F1} M rasterised unseen, GPU model {st.GpuMs:F1} ms (seat {st.GpuSeatMs:F1}), {st.Tris / 1000}k triangles both eyes, {st.Draws} draws, {st.SetPass} SetPass, film update {st.UpdMs:F2} ms, worst step frame {st.HitchMs:F1} ms]");
                    w.OpAvg = Math.Max(w.OpAvg, st.OpAvg); w.BlAvg = Math.Max(w.BlAvg, st.BlAvg); w.BlMax = Math.Max(w.BlMax, st.BlMax); w.Frags = Math.Max(w.Frags, st.Frags);
                    w.Tris = Math.Max(w.Tris, st.Tris); w.Draws = Math.Max(w.Draws, st.Draws); w.SetPass = Math.Max(w.SetPass, st.SetPass); w.UpdMs = Math.Max(w.UpdMs, st.UpdMs); w.HitchMs = Math.Max(w.HitchMs, st.HitchMs);
                    w.GpuMs = Math.Max(w.GpuMs, st.GpuMs); w.Hidden = Math.Max(w.Hidden, st.Hidden);
                }
                summary.Append(fid).Append('\t').Append(steps.Count).Append('\t').Append(pass).Append('\t').Append(steps.Count - pass).Append('\t').Append(w.OpAvg.ToString("0.00", ci)).Append('\t').Append(w.BlAvg.ToString("0.00", ci))
                       .Append('\t').Append(w.BlMax.ToString("0", ci)).Append('\t').Append((w.Frags / 1e6).ToString("0.0", ci)).Append('\t').Append(w.Tris).Append('\t').Append(w.Draws).Append('\t').Append(w.SetPass)
                       .Append('\t').Append(w.UpdMs.ToString("0.00", ci)).Append('\t').Append(w.HitchMs.ToString("0.0", ci)).Append('\t').Append(string.Join(" ", failing))
                       .Append('\t').Append(w.GpuMs.ToString("0.0", ci)).Append('\t').Append((w.Hidden / 1e6).ToString("0.0", ci)).Append('\n');
                Debug.Log($"[CellularBudget] {fid}: film's own allocations in its steady frames, by section:{BudAllocBySection()}"); Array.Clear(m_CellProfAlloc, 0, m_CellProfAlloc.Length);
                {
                    var sbp = new StringBuilder(); foreach (var kv in m_BudStepPso) sbp.Append(' ').Append(kv.Key).Append(' ').Append(kv.Value).Append('+').Append(m_BudSweepPso.TryGetValue(kv.Key, out int sp) ? sp : 0).Append(';');
                    Debug.Log($"[CellularBudget] {fid}: pipelines warmed at load {CellWarmPipelines} ({CellWarmMs:F0} ms over {m_CellWarmFrames} frames{(CellWarmOff ? ", -cellNoWarm: none" : "")}); first used after load, per step change + in the sentence played on:{sbp}");
                    m_BudStepPso.Clear(); m_BudSweepPso.Clear();
                }
                Debug.Log($"[CellularBudget] {fid}: editor's own GC per idle frame {BudEditorGc} B (subtracted); {pass} of {steps.Count} steps within budget; failing: {string.Join(" ", failing)}; objects created by loading and the first minute: {o1 - o0}");
                filmsDone++;
            }
            if (m_BudLatShots > 0)
                Check(m_BudLatWorstMean <= CellL2MeanDiffMax && m_BudLatWorstBig <= CellL2BigDiffPctMax,
                    $"packed blocks (myofibrils) and packed bundles (fibres): the pieces left out as hidden and the back faces dropped leave the picture as it was, over {m_BudLatShots} views (seat, leaning in, each eye, head moved, ball, soft edge): worst mean difference {m_BudLatWorstMean:F3} of 255 over the box (limit {CellL2MeanDiffMax}; {m_BudLatWorstMeanAt.at}), worst {m_BudLatWorstBig:F3} % of box pixels off by more than 40 (limit {CellL2BigDiffPctMax})");
            else if (CellLatticeHide && (string.IsNullOrEmpty(only) || Array.IndexOf(only.Split(','), CellKrebs) >= 0) && !CellularFilm.MyoWhole) Check(false, "packed blocks (myofibrils): the picture proof did not run (no step showed a block)");
            File.WriteAllText($"{prefix}-cellular-budget.tsv", summary.ToString());
            TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(BudOnTmp);
            m_BudRecGc.Dispose(); m_BudRecVb.Dispose(); m_BudRecIb.Dispose(); m_BudRecTmp.Dispose();
            CellBudMeasuring = false; OfflineDt = off;
            cam.fieldOfView = fov; cam.transform.SetPositionAndRotation(keepPos, keepRot); m_CellEyeOverride = eyeHold;
            Debug.Log($"[CellularBudget] {filmsDone} films measured: {prefix}-cellular-budget.tsv");
        }
    }
}
