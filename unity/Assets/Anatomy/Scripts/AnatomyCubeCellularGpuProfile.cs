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
    /// PROFILE GPU (0.2.68): an A/B sweep on the headset itself (FPS-HANDOVER-20261202.md section 7.5). The Krebs fascicles cost
    /// 17-18 ms of app GPU on the Quest 3 while the editor's budget model says 10-12 ms, so the culprit cannot be found on the
    /// server. Pressed (CELLULAR hand page, or P in the editor), with the film held at its current frame and the camera wherever
    /// the user holds it: for each case - apply it, wait 0.5 s, average Meta's app GPU time over 1 s (plus the median frame time),
    /// restore it. The cases: the baseline; each of the film's draw categories hidden (by the draw flags and levels of whatever
    /// film is playing, nothing named for Krebs); the bundles' back-face pass off; labels / halos / glow; panels and the hand menu;
    /// the room; render scale 0.5; MSAA off; foveation off and high; all film geometry hidden (the fixed cost of app + compositor).
    /// The table (sorted by GPU saved) stays beside the view until the button is pressed again; each sweep is appended to
    /// cellular-gpu-profile.csv next to cellular-fps.csv. While it runs the frame guard is held (it would fight the levers) and the
    /// per-step FPS record skips its frames. Nothing of it runs until pressed.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // hide bits for the film's draws (CellDrawAll asks GpuProfHides)
        const int GpHBundles = 1, GpHMoving = 2, GpHSheets = 4, GpHContext = 8, GpHLabels = 16, GpHAll = 32, GpHLevel = 64;

        sealed class GpCase
        {
            public Transform[] PanelRoots;
            public string Name; public int Hide; public int Level = -1; public bool NoBack; public int Kind;   // Kind: 0 film/none, 1 panels, 2 room, 3 render scale 0.5, 4 MSAA off, 5 foveation off, 6 foveation high
            public float Gpu = -1f, FrameMs, Rs; public int N, Tris, Verts, Draws, EyeW, EyeH, Msaa;
        }

        /// <summary>The sweep is running (the guard is held, the FPS record skips these frames).</summary>
        public bool GpuProfRunning { get; private set; }
        /// <summary>The result table is on screen.</summary>
        public bool GpuProfShown => m_GpPanel != null && m_GpPanel.gameObject.activeSelf;
        /// <summary>The last sweep's table, as on the panel (null until one ran); the cases and their results.</summary>
        public string GpuProfTable { get; private set; }
        public string GpuProfCsvPath => Path.Combine(Application.persistentDataPath, "cellular-gpu-profile.csv");
        /// <summary>Self-test: every case applied and restored in the last sweep, and the names of those that were not.</summary>
        public int GpuProfApplied { get; private set; }
        public int GpuProfRestored { get; private set; }
        public int GpuProfCases { get; private set; }
        /// <summary>Settle and measure times (s); the self-test shortens them.</summary>
        public static float GpuProfSettle = 0.5f, GpuProfMeasure = 1.0f;

        // Snapshot immediately before panel ribbons, text and overlays add their submissions.
        int m_GpFilmTris, m_GpFilmVerts, m_GpFilmDraws;
        bool m_GpHlKeep;
        int m_GpHide, m_GpLevel = -1; bool m_GpNoBack;
        readonly List<Renderer> m_GpOff = new List<Renderer>();
        Transform m_GpPanel; TextMeshPro m_GpText; Coroutine m_GpRun;
        bool m_GpSkyHeld; Material m_GpSky;
        float m_GpBaseTris = 1f, m_GpBaseRs = 1f;
        List<GpCase> m_GpLast;
        /// <summary>Self-test: a case of the last sweep by name: GPU ms, film triangles (both eyes), render scale, MSAA; false if absent.</summary>
        public bool GpuProfCase(string name, out float gpu, out int tris, out float rs, out int msaa)
        {
            gpu = -1f; tris = 0; rs = 0f; msaa = 0;
            if (m_GpLast != null) foreach (var c in m_GpLast) if (c.Name == name) { gpu = c.Gpu; tris = c.Tris; rs = c.Rs; msaa = c.Msaa; return true; }
            return false;
        }

        /// <summary>CellDrawAll: whether the sweep hides this draw now.</summary>
        bool GpuProfHides(CellularFilm.Draw d)
        {
            int h = m_GpHide;
            if ((h & GpHAll) != 0) return true;
            if ((h & GpHLevel) != 0 && d.Fade == m_GpLevel) return true;
            return (h & GpCat(d)) != 0;
        }

        /// <summary>The category of a draw, from its flags and its level only (generic over every film).</summary>
        int GpCat(CellularFilm.Draw d)
        {
            if (d.Bubble || d.Additive) return GpHLabels;
            if (d.Bundle || d.BundleOpen || d.FibBody || d.FibCap || d.Lattice != null) return GpHBundles;
            if (d.Moves || m_Cell != null && d == m_Cell.RbcDraw) return GpHMoving;
            if (d.Context || CellIsShell(d) || m_Cell != null && d.Fade < m_Cell.TissueLevel) return GpHContext;
            if (d.Transparent) return GpHSheets;
            return 0;
        }

        /// <summary>The PROFILE GPU button: start a sweep, or close the table.</summary>
        public void GpuProfPress()
        {
            if (GpuProfRunning) { Notify("GPU profile running - wait for the table", false); return; }
            if (GpuProfShown) { GpuProfHidePanel(); return; }
            if (!CellularActive || m_Cell == null) { Notify("PROFILE GPU: open a film first", true); return; }
            m_GpRun = StartCoroutine(GpuProfSweep());
        }

        void GpuProfHidePanel() { if (m_GpPanel != null) m_GpPanel.gameObject.SetActive(false); }

        /// <summary>Each frame (Govern): the panel follows the box, and the case's hidden renderers stay hidden.</summary>
        void GpuProfFrame()
        {
            if (GpuProfShown && !CellularActive && !GpuProfRunning) GpuProfHidePanel();
            if (GpuProfShown) GpuProfPlace();
            if (!GpuProfRunning) return;
            if (m_GpSkyHeld && RenderSettings.skybox != null) RenderSettings.skybox = null;
        }

        void GpuProfPlace()
        {
            // beside the FPS line (the box's top front edge), to the right of the box, turned to the eyes
            var head = CellHead; Vector3 at = m_CellBoxPos + m_CellBoxRot * new Vector3(CellHalf + 0.26f, CellHalf - 0.06f, -CellHalf);
            Vector3 look = head != null ? at - head.position : m_CellBoxRot * Vector3.forward;
            m_GpPanel.SetPositionAndRotation(at, Quaternion.LookRotation(look.sqrMagnitude > 1e-6f ? look.normalized : Vector3.forward, Vector3.up));
        }

        void GpuProfShow(string text)
        {
            if (m_GpPanel == null)
            {
                m_GpPanel = new GameObject("Cellular GPU profile").transform; m_GpPanel.SetParent(transform, false);
                CellGlass(m_GpPanel, "gpu profile back", new Vector3(0, 0, 0.001f), new Vector2(0.46f, 0.36f));
                m_GpText = CellText(m_GpPanel, new Vector3(0, 0, -0.001f), 0.0105f, TextAlignmentOptions.TopLeft, new Vector2(0.44f, 0.34f));
                m_GpText.textWrappingMode = TextWrappingModes.Normal; m_GpText.enableAutoSizing = true; m_GpText.fontSizeMin = 5f; m_GpText.fontSizeMax = 10.5f;
            }
            m_GpText.text = text;
            m_GpPanel.gameObject.SetActive(true);
            GpuProfPlace();
        }

        static UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset GpUrp => GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;

        /// <summary>The eye buffer as the XR display allocated it now; in the editor, the camera's own pixels.</summary>
        void GpuProfEye(out int w, out int h)
        {
            w = h = 0;
            var d = GuardDisplay();
            if (d != null) { try { if (d.GetRenderPassCount() > 0) { d.GetRenderPass(0, out var pass); w = pass.renderTargetDesc.width; h = pass.renderTargetDesc.height; } } catch { } }
            if (w <= 0) { w = XRSettings.eyeTextureWidth; h = XRSettings.eyeTextureHeight; }
            if (w <= 0) { var c = Camera.main; if (c != null) { var urp = GpUrp; float s = urp != null ? urp.renderScale : 1f; w = Mathf.RoundToInt(c.pixelWidth * s); h = Mathf.RoundToInt(c.pixelHeight * s); } }
        }

        /// <summary>One frame's app GPU time (ms) from the best source, or -1. Self-test (GuardFakeLoadMs): a model of what is drawn.</summary>
        float GpuProfSample(out string source)
        {
            if (GuardFakeLoadMs > 0f)
            {
                source = "test model";
                float share = Mathf.Clamp01((CellTriangles + CellPreTriangles) / Mathf.Max(1f, m_GpBaseTris));
                var urp = GpUrp; float rs = urp != null ? urp.renderScale : 1f, k = rs * rs / Mathf.Max(0.01f, m_GpBaseRs * m_GpBaseRs);
                float msaa = urp != null && urp.msaaSampleCount <= 1 ? 0.9f : 1f, fov = XrFrameLock.FoveationOverride >= 0.99f ? 0.92f : XrFrameLock.FoveationOverride <= 0.01f ? 1.05f : 1f;
                return GuardFakeLoadMs * (0.3f + 0.7f * share) * (0.4f + 0.6f * k) * msaa * fov;
            }
            if (m_MetaAppGpuRaw > 0f) { source = "meta"; return m_MetaAppGpuRaw; }
            float x = CellXrGpuMs(); if (x > 0f) { source = "xr"; return x; }
            var t = m_Timing[0]; if (t.gpuFrameTime > 0) { source = "frame timing"; return (float)t.gpuFrameTime; }
            source = "none"; return -1f;
        }

        /// <summary>The cases for what is on screen now: hide-cases only for categories / levels that draw something now.</summary>
        List<GpCase> GpuProfCasesNow()
        {
            var f = m_Cell; int cats = 0; bool bundles = false; var levels = new List<int>();
            foreach (var d in f.Draws)
            {
                if (d.Retired || d.Count == 0) continue;
                var lv = f.Levels[d.Fade]; if (!lv.Vis || lv.Alpha * d.Opacity < 0.02f) continue;
                cats |= GpCat(d); if (d.Bundle) bundles = true;
                if (!levels.Contains(d.Fade)) levels.Add(d.Fade);
            }
            var list = new List<GpCase> { new GpCase { Name = "baseline" } };
            void Hide(int bit, string name) { if ((cats & bit) != 0) list.Add(new GpCase { Name = name, Hide = bit }); }
            Hide(GpHBundles, "hide fibre bundles / fascicles");
            if (bundles) list.Add(new GpCase { Name = "bundle back-face pass off", NoBack = true });
            Hide(GpHMoving, "hide moving copies (red blood cells)");
            Hide(GpHSheets, "hide translucent sheets (capillaries, perimysium)");
            Hide(GpHContext, "hide context above the tissue (body, thigh)");
            list.Add(new GpCase { Name = "hide labels, halos, glow", Hide = GpHLabels });
            if (levels.Count > 1) foreach (int i in levels) list.Add(new GpCase { Name = "hide level " + f.Levels[i].Name, Hide = GpHLevel, Level = i });
            list.Add(new GpCase { Name = "hide text panels, hand menu, other objects", Kind = 1 });
            void Panel(string name, params Transform[] roots)
            {
                foreach (var root in roots)
                    if (root != null && root.gameObject.activeInHierarchy)
                    {
                        list.Add(new GpCase { Name = name, PanelRoots = roots });
                        break;
                    }
            }
            Panel("hide micrograph renderers", m_CellObsRoot);
            Panel("hide composition panel renderers", m_CellCompRoot);
            Panel("hide info panel renderers", m_CellSideRoot, m_CellCardRoot);
            Panel("hide subtitle strip renderers", m_CellSubRoot);
            Panel("hide cycle panel renderers", m_CellCycleRoot);
            Panel("hide hand menu renderers", m_HandMenu != null ? m_HandMenu.transform : null);
            list.Add(new GpCase { Name = WorldMode == 0 ? "hide room (passthrough: none drawn by the app)" : "hide room / sky", Kind = 2 });
            list.Add(new GpCase { Name = "render scale 0.5", Kind = 3 });
            list.Add(new GpCase { Name = "MSAA off", Kind = 4 });
            list.Add(new GpCase { Name = "foveation off", Kind = 5 });
            list.Add(new GpCase { Name = "foveation high", Kind = 6 });
            list.Add(new GpCase { Name = "all film geometry hidden", Hide = GpHAll });
            list.Add(new GpCase { Name = "repeat baseline" });
            return list;
        }

        /// <summary>Scene renderers on now, by kind: the film's labels / callouts / cue tags, the room, everything else (panels,
        /// hand menu, rays...). The profile's own panel is never touched.</summary>
        void GpuProfRenderers(int kind, List<Renderer> into)
        {
            into.Clear();
            var labels = new HashSet<Transform>();
            foreach (var t in m_CellCallouts) if (t != null) labels.Add(t.transform);
            foreach (var t in m_CellFocusTexts) if (t != null) labels.Add(t.transform);
            if (m_CueScreenRoot != null) labels.Add(m_CueScreenRoot);
            var room = new HashSet<Transform>();
            if (m_WorldRoot != null) room.Add(m_WorldRoot.transform);
            foreach (var w in m_Worlds) if (w != null) room.Add(w.transform);
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                var t = r.transform; if (m_GpPanel != null && t.IsChildOf(m_GpPanel)) continue;
                int k = 1;
                for (var p = t; p != null; p = p.parent) { if (labels.Contains(p)) { k = 0; break; } if (room.Contains(p)) { k = 2; break; } }
                if (k == kind) into.Add(r);
            }
        }

        float m_GpFovKeep; int m_GpMsaaKeep; float m_GpRsKeep;

        void GpuProfApply(GpCase c)
        {
            m_GpHide = c.Hide; m_GpLevel = c.Level; m_GpNoBack = c.NoBack;
            var urp = GpUrp;
            if (c.PanelRoots != null)
            {
                foreach (var root in c.PanelRoots)
                    if (root != null)
                        foreach (var r in root.GetComponentsInChildren<Renderer>())
                            if (!r.forceRenderingOff) { m_GpOff.Add(r); r.forceRenderingOff = true; }
            }
            if (c.Hide == GpHLabels) { CellHlOff = true; GpuProfRenderers(0, m_GpOff); foreach (var r in m_GpOff) r.forceRenderingOff = true; }
            if (c.Kind == 1) { GpuProfRenderers(1, m_GpOff); foreach (var r in m_GpOff) r.forceRenderingOff = true; }
            if (c.Kind == 2) { GpuProfRenderers(2, m_GpOff); foreach (var r in m_GpOff) r.forceRenderingOff = true; m_GpSky = RenderSettings.skybox; m_GpSkyHeld = true; RenderSettings.skybox = null; }
            if (c.Kind == 3 && urp != null) urp.renderScale = 0.5f;
            if (c.Kind == 4 && urp != null) urp.msaaSampleCount = 1;
            if (c.Kind == 5 || c.Kind == 6) { XrFrameLock.FoveationOverride = c.Kind == 5 ? 0f : 1f; XrFrameLock.PushFoveation(); }
            GpuProfApplied++;
        }

        void GpuProfRestore()
        {
            m_GpHide = 0; m_GpLevel = -1; m_GpNoBack = false; CellHlOff = m_GpHlKeep;
            foreach (var r in m_GpOff) if (r != null) r.forceRenderingOff = false;
            m_GpOff.Clear();
            if (m_GpSkyHeld) { RenderSettings.skybox = m_GpSky; m_GpSkyHeld = false; m_GpSky = null; }
            var urp = GpUrp;
            if (urp != null) { if (Mathf.Abs(urp.renderScale - m_GpRsKeep) > 1e-4f) urp.renderScale = m_GpRsKeep; if (urp.msaaSampleCount != m_GpMsaaKeep) urp.msaaSampleCount = m_GpMsaaKeep; }
            if (XrFrameLock.FoveationOverride != m_GpFovKeep) { XrFrameLock.FoveationOverride = m_GpFovKeep; if (m_GpFovKeep >= 0f) XrFrameLock.PushFoveation(); }
            GpuProfRestored++;
        }

        IEnumerator GpuProfSweep()
        {
            var f = m_Cell; string film = m_CellFilmId; var ci = CultureInfo.InvariantCulture;
            bool wasPlaying = CellPlaying, freeze = m_CellFreeze;
            if (wasPlaying) CellPause();
            m_CellFreeze = true;   // the film held at this frame (the camera stays wherever the user holds it)
            m_GpHlKeep = CellHlOff;
            GpuProfRunning = true; GpuProfApplied = GpuProfRestored = 0;
            var urp = GpUrp;
            m_GpRsKeep = urp != null ? urp.renderScale : 1f; m_GpMsaaKeep = urp != null ? urp.msaaSampleCount : 1; m_GpFovKeep = XrFrameLock.FoveationOverride;
            m_GpBaseRs = Mathf.Max(0.05f, m_GpRsKeep); m_GpBaseTris = Mathf.Max(1f, CellTriangles + CellPreTriangles);
            string step = m_CellSeg >= 0 && m_CellSeg < f.Segs.Length ? f.Segs[m_CellSeg].Id : "-", level = f.InfoAt(m_CellSD).Name; float filmT = CellTime;
            var cases = GpuProfCasesNow(); GpuProfCases = cases.Count;
            var frames = new List<float>(128); string source = "none"; bool aborted = false;
            Debug.Log($"[GpuProfile] sweep of {cases.Count} cases at {film} {step} ({level}), film {filmT:0.0} s");
            for (int ci0 = 0; ci0 < cases.Count; ci0++)
            {
                var c = cases[ci0];
                GpuProfShow($"<b>GPU PROFILE</b>  {ci0 + 1}/{cases.Count}  {c.Name} ...\n<size=80%>{film} {step} {level}, film {filmT:0.0} s. Hold still; about {Mathf.CeilToInt(cases.Count * (GpuProfSettle + GpuProfMeasure) + 1f)} s in all.</size>");
                GpuProfApply(c);
                float until = Time.unscaledTime + GpuProfSettle;
                while (Time.unscaledTime < until) { yield return null; if (!CellularActive || m_Cell != f) { aborted = true; break; } }
                if (aborted) { GpuProfRestore(); break; }
                double sum = 0; int n = 0; frames.Clear(); int tris = 0, verts = 0, draws = 0;
                until = Time.unscaledTime + GpuProfMeasure;
                while (Time.unscaledTime < until)
                {
                    yield return null;
                    if (!CellularActive || m_Cell != f) { aborted = true; break; }
                    float g = GpuProfSample(out string src); if (g > 0f) { sum += g; n++; source = src; }
                    frames.Add(Time.unscaledDeltaTime * 1000f);
                    tris = Mathf.Max(tris, m_GpFilmTris * 2); verts = Mathf.Max(verts, m_GpFilmVerts * 2); draws = Mathf.Max(draws, m_GpFilmDraws);
                }
                c.Gpu = n > 0 ? (float)(sum / n) : -1f; c.N = n; c.Tris = tris; c.Verts = verts; c.Draws = draws;
                frames.Sort(); c.FrameMs = frames.Count > 0 ? frames[frames.Count / 2] : 0f;
                GpuProfEye(out c.EyeW, out c.EyeH); c.Rs = urp != null ? urp.renderScale : 1f; c.Msaa = urp != null ? urp.msaaSampleCount : 1;
                GpuProfRestore();
                if (aborted) break;
            }
            m_CellFreeze = freeze;
            GpuProfRunning = false; m_GpRun = null;
            if (aborted) { GpuProfHidePanel(); Debug.Log("[GpuProfile] aborted: the film was closed"); yield break; }
            if (wasPlaying && CellularActive && !CellPlaying) CellPlay();

            // the table, sorted by GPU saved
            var b0 = cases[0]; float baseG = b0.Gpu;
            var rest = cases.GetRange(1, cases.Count - 1);
            static float Saved(GpCase c, float bg) => c.Gpu > 0f ? bg - c.Gpu : float.NegativeInfinity;   // (no reading: last)
            rest.Sort((a, b) => Saved(b, baseG).CompareTo(Saved(a, baseG)));
            var sb = new StringBuilder(2048);
            sb.Append("<b>GPU PROFILE</b>  ").Append(film).Append(' ').Append(step).Append(' ').Append(level).Append(", film ").Append(filmT.ToString("0.0", ci)).Append(" s   (GPU: ").Append(source).Append(")\n<size=80%>")
              .Append("baseline film: ").Append(b0.Tris / 1000).Append("k triangles  ").Append(b0.Verts / 1000).Append("k vertices  ").Append(b0.Draws).Append(" draws  eye ")
              .Append(b0.EyeW).Append('x').Append(b0.EyeH).Append("  render ").Append(Mathf.RoundToInt(b0.Rs * 100f)).Append(" %  MSAA ").Append(b0.Msaa).Append("x  frame ").Append(b0.FrameMs.ToString("0.0", ci)).Append(" ms</size>\n")
              .Append("<size=85%><b>case<pos=58%>GPU ms<pos=72%>saved<pos=86%>% of base</b>\n");
            void Row(GpCase c, bool isBase)
            {
                sb.Append(c.Name);
                if (c.Kind == 3) sb.Append(" (eye ").Append(c.EyeW).Append('x').Append(c.EyeH).Append(')');
                sb.Append("<pos=58%>").Append(c.Gpu > 0f ? c.Gpu.ToString("0.0", ci) : "n/a");
                float saved = baseG > 0f && c.Gpu > 0f ? baseG - c.Gpu : float.NaN;
                sb.Append("<pos=72%>").Append(isBase ? "-" : float.IsNaN(saved) ? "n/a" : saved.ToString("+0.0;-0.0;0.0", ci));
                sb.Append("<pos=86%>").Append(baseG > 0f && c.Gpu > 0f ? Mathf.RoundToInt(100f * c.Gpu / baseG).ToString(ci) + " %" : "n/a").Append('\n');
            }
            Row(b0, true); foreach (var c in rest) Row(c, false);
            sb.Append("</size><size=70%>PROFILE GPU again closes this. Saved in cellular-gpu-profile.csv.</size>");
            GpuProfTable = sb.ToString();
            m_GpLast = cases;
            GpuProfShow(GpuProfTable);
            GpuProfCsv(cases, film, step, level, filmT, source);
            Debug.Log($"[GpuProfile] done: baseline GPU {baseG:0.00} ms ({source}), {cases.Count} cases, applied {GpuProfApplied}, restored {GpuProfRestored}");
        }

        void GpuProfCsv(List<GpCase> cases, string film, string step, string level, float filmT, string source)
        {
            try
            {
                var ci = CultureInfo.InvariantCulture; string path = GpuProfCsvPath;
                const string head = "utc,app_version,film,step,level,film_time_s,case,gpu_ms,saved_ms,pct_of_baseline,frame_ms_median,gpu_source,samples,triangles,vertices,draws,eye_w,eye_h,render_scale,msaa";
                bool fresh = !File.Exists(path);
                var sb = new StringBuilder(); if (fresh) sb.Append(head).Append('\n');
                string utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", ci); float baseG = cases[0].Gpu;
                static string Q(string s) => s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
                foreach (var c in cases)
                    sb.Append(utc).Append(',').Append(Application.version).Append(',').Append(Q(film)).Append(',').Append(Q(step)).Append(',').Append(Q(level ?? "")).Append(',').Append(filmT.ToString("0.00", ci))
                      .Append(',').Append(Q(c.Name)).Append(',').Append(c.Gpu > 0f ? c.Gpu.ToString("0.000", ci) : "").Append(',').Append(c.Gpu > 0f && baseG > 0f ? (baseG - c.Gpu).ToString("0.000", ci) : "")
                      .Append(',').Append(c.Gpu > 0f && baseG > 0f ? (100f * c.Gpu / baseG).ToString("0.0", ci) : "").Append(',').Append(c.FrameMs.ToString("0.00", ci)).Append(',').Append(Q(source)).Append(',').Append(c.N)
                      .Append(',').Append(c.Tris).Append(',').Append(c.Verts).Append(',').Append(c.Draws).Append(',').Append(c.EyeW).Append(',').Append(c.EyeH).Append(',').Append(c.Rs.ToString("0.00", ci)).Append(',').Append(c.Msaa).Append('\n');
                File.AppendAllText(path, sb.ToString());
                Debug.Log("[GpuProfile] appended " + cases.Count + " rows to " + path);
            }
            catch (Exception e) { Debug.LogWarning("[GpuProfile] CSV: " + e.Message); }
        }
    }
}
