using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR pixel cost, measured by the self-test (owner, 16 Nov: never under 72 FPS). The film is rendered with the count
    /// shader (every shaded fragment adds 1/32) and the sum is divided by the pixels the view cube covers, so each number is
    /// "layers shaded per pixel of the box" - the work a headset GPU does there, independent of this server's software renderer.
    ///
    /// Two ways a fragment is paid for on a tiled GPU (Quest 3's Adreno):
    ///  - a draw the GPU can depth-test before shading (no discard, or no depth write) shades only what passes the depth test;
    ///  - a draw that may discard AND writes depth is shaded before its depth test: every fragment it rasterises is shaded.
    /// The shader tells which of the two it is (_CellCountLate), so the measure counts each draw the way the headset pays for it.
    ///
    /// Every sentence of every film is measured at four points (three while the camera zooms in, one where it arrives), each
    /// with the new way of drawing, the old one (CellNoKill and CellFadeDepth off), and with CellFadeDepth on. The guard (CellShadeBudget) fails the self-
    /// test when the new way goes over its budget anywhere. With -cellDrawCost, also every draw alone, at two points per sentence.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        /// <summary>The most layers the film may shade per pixel of the view cube, anywhere along a film (zooms included), on the
        /// solid levels and among translucent membranes; and the most a draw that is shaded before its depth test may rasterise.
        /// From one calibration point (0.3.0-alpha1: about 80 M fragments a frame, discarded pixel by pixel, ran under 20 FPS on the
        /// headset: about 0.6 ns per fragment) and a 6 ms share of the 13.9 ms frame for the film: about 10 M fragments, 12 layers
        /// over the box's 0.8 M eye pixels at 1 m; half of it, as the box can be brought closer. To be set again from the first
        /// headset CSV (cellular-fps.csv) against this measure.</summary>
        /// (Set again on 16 Nov for the corrected, linear count: films12's figures were 3-6 x too high, see CellCostEnsure. Then
        /// 5.85 / 4.96 / 2.41; anatomycell's box-clipped model gives at most 1.74 shaded layers at the owner's four shots.)
        public const float CellShadeBudget = 3f, CellShadeBudgetSlab = 5f, CellLateBudget = 0.5f;
        /// <summary>The dot clouds (one dot = one haemoglobin, one cell): sphere impostors, so their round edge is a discard and the
        /// GPU shades every dot it rasterises before the depth test - by nature, not by a missing variant. Their shader is about a
        /// quarter of the film shader's work per pixel (no lighting model, no texture, one sqrt), so 4 layers of dots cost about
        /// one layer of the film. Making them early-depth would mean polygons for discs: 3 to 5 times the vertices of 64,000 dots
        /// (films12: 3.0 layers at most once counted as dots; 457-876 draws before the 4 x 4 x 4 grid).</summary>
        public const float CellDotBudget = 3f;
        /// <summary>L2 must not change the picture: per sentence (35 % and 85 %), the mean difference over the box's pixels with L2 on
        /// and off, and the share of box pixels that differ by more than 40 of 255 in a channel (edges moved by a pixel).</summary>
        public const float CellL2MeanDiffMax = 1.5f, CellL2BigDiffPctMax = 1.0f;
        /// <summary>m_CellCountDraw value that measures the dot clouds alone.</summary>
        const int CellCountDots = -2;
        /// <summary>The most draw calls the film may send in one frame (films12 had 457-876 with the 8 x 8 x 8 dot grid; about
        /// 50 elsewhere). Each costs the headset's CPU about 10 microseconds on both threads.</summary>
        public const int CellDrawBudget = 200;
        /// <summary>The most triangles the film may send in one frame, depth-first pass included (vertex work, both eyes by
        /// multiview). Provisional, from anatomycell's L1 target (150k drawn) plus the depth-first share; to be set from the owner's
        /// 0.2.55 headset CSV (cellular-fps.csv: gpu_ms_mean against triangles_max per step).</summary>
        public const int CellTriBudget = 260_000;   // (Krebs s2, the whole body at 1.3-0.5 m with full meshes and the depth-first pass, is about 237k)

        int[] m_CellCostInst = new int[0], m_CellCostTris = new int[0]; byte[] m_CellCostKind = new byte[0]; bool[] m_CellCostKill = new bool[0];
        /// <summary>Per draw, as sent this frame: its material and mesh, and whether the depth-first pass sent it a second time
        /// (the budget's per-draw list and its rasterised-fragment count, AnatomyCubeCellularBudget.cs).</summary>
        Material[] m_CellCostMat = new Material[0]; Mesh[] m_CellCostMesh = new Mesh[0]; bool[] m_CellCostPre = new bool[0];
        /// <summary>The draw measured alone (index in Draws), -1 = none.</summary>
        int m_CellCountDraw = -1;
        /// <summary>Draw calls the dot clouds sent this frame (CellDrawPoints).</summary>
        int m_CellDotDraws;
        static readonly int CellCountMeId = Shader.PropertyToID("_CellCountMe"), CellCountSelId = Shader.PropertyToID("_CellCountSel"), CellCountLateId = Shader.PropertyToID("_CellCountLate");
        static readonly string[] CellCostKinds = { "opaque", "opaque, depth first", "fading, depth written", "translucent / fading, no depth", "additive", "faint level, depth first, last" };

        void CellCostFrameBegin()
        {
            int n = m_Cell.Draws.Count;
            if (m_CellCostInst.Length != n) { m_CellCostInst = new int[n]; m_CellCostTris = new int[n]; m_CellCostKind = new byte[n]; m_CellCostKill = new bool[n]; m_CellCostMat = new Material[n]; m_CellCostMesh = new Mesh[n]; m_CellCostPre = new bool[n]; }
            else Array.Clear(m_CellCostInst, 0, n);
        }

        /// <summary>What one draw sent this frame (CellDrawAll): instances, triangles each, and how it is drawn.</summary>
        void CellCostNote(int di, int instances, int tris, Material mat, bool zFirst, bool kill, bool fadeSolid, Mesh mesh = null)
        {
            if (di < 0 || di >= m_CellCostInst.Length) return;
            m_CellCostInst[di] = instances; m_CellCostTris[di] = tris; m_CellCostKill[di] = kill;
            m_CellCostMat[di] = mat; m_CellCostMesh[di] = mesh; m_CellCostPre[di] = zFirst;
            Material m = mat; if (m != null && m_CellOffsetBase.TryGetValue(m, out var ob)) m = mat = ob;
            for (int i = 0; i < m_CellKillMats.Length; i++) if (ReferenceEquals(m_CellKillMats[i], mat)) { m = m_CellFastMats[i]; break; }
            m_CellCostKind[di] = (byte)(fadeSolid ? 5 : ReferenceEquals(m, m_CellAdd) ? 4 : ReferenceEquals(m, m_CellFade) || ReferenceEquals(m, m_CellFadeCull) ? 3
                : ReferenceEquals(m, m_CellFadeZ) || ReferenceEquals(m, m_CellFadeZCull) ? 2 : zFirst ? 1 : 0);
        }

        /// <summary>Sets ZTest on every counted material (Always: count what is rasterised, not what passes), or puts it back.</summary>
        float[] m_CellCountZTest;
        void CellCountZTestAlways(bool on)
        {
            if (m_CellCountMats == null) return;
            if (m_CellCountZTest == null || m_CellCountZTest.Length != m_CellCountMats.Length) m_CellCountZTest = new float[m_CellCountMats.Length];
            for (int i = 0; i < m_CellCountMats.Length; i++)
            {
                if (on) { m_CellCountZTest[i] = m_CellCountMats[i].GetFloat("_ZTest"); m_CellCountMats[i].SetFloat("_ZTest", (float)CompareFunction.Always); }
                else m_CellCountMats[i].SetFloat("_ZTest", m_CellCountZTest[i]);
            }
        }

        // ---- the measurement (self-test) ---------------------------------------------------------------------------------------

        RenderTexture m_CellCostRt; Texture2D m_CellCostTex;
        const int CellCostW = 640, CellCostH = 360;

        /// <summary>Renders what the film submitted this frame in count mode; returns the layers shaded per pixel of the box.
        /// late: 0 every draw as the count sees it, 1 only draws depth-tested before shading, 2 only the others (rasterised),
        /// 3 only the dot clouds (rasterised).</summary>
        double CellCountRender(Camera cam, int late, bool rasterised, float boxPx)
        {
            CellCostEnsure();
            var bg = cam.backgroundColor; var flags = cam.clearFlags; cam.backgroundColor = Color.black; cam.clearFlags = CameraClearFlags.SolidColor;
            bool uiWas = m_CellUi != null && m_CellUi.gameObject.activeSelf; if (uiWas) m_CellUi.gameObject.SetActive(false); bool cardWas = CellCardsHide();
            var hidden = new List<GameObject>();
            foreach (var c in m_CellCallouts) if (c != null && c.gameObject.activeSelf) { hidden.Add(c.gameObject); c.gameObject.SetActive(false); }
            foreach (var c in m_CellFocusTexts) if (c != null && c.gameObject.activeSelf) { hidden.Add(c.gameObject); c.gameObject.SetActive(false); }
            Shader.SetGlobalFloat(CellCountLateId, late);
            CellSetCount(true); if (rasterised) CellCountZTestAlways(true);
            cam.targetTexture = m_CellCostRt; cam.Render(); cam.targetTexture = null;
            if (rasterised) CellCountZTestAlways(false); CellSetCount(false);
            Shader.SetGlobalFloat(CellCountLateId, 0f);
            if (uiWas) m_CellUi.gameObject.SetActive(true); foreach (var g in hidden) g.SetActive(true); CellCardsRestore(cardWas);
            cam.backgroundColor = bg; cam.clearFlags = flags;
            var prev = RenderTexture.active; RenderTexture.active = m_CellCostRt;
            m_CellCostTex.ReadPixels(new Rect(0, 0, CellCostW, CellCostH), 0, 0); m_CellCostTex.Apply(); RenderTexture.active = prev;
            var px = m_CellCostTex.GetPixels(); double sum = 0; foreach (var p in px) sum += p.g;
            return sum * 32.0 / Math.Max(1f, boxPx);
        }

        /// <summary>The pixels the view cube covers in the count picture: the convex hull of its eight projected corners.</summary>
        RenderTexture m_CellPicRt; Texture2D m_CellPicTex;
        /// <summary>The film alone (panels, labels and text hidden), in colour, 4x MSAA, on black: for comparing two ways of drawing.</summary>
        Color32[] CellColourShot(Camera cam, int times = 1)
        {
            int CellCostW = AnatomyCubeSection.CellCostW * times, CellCostH = AnatomyCubeSection.CellCostH * times;   // (times > 1: a sharp picture for the eye, not for a count)
            if (m_CellPicRt != null && m_CellPicRt.width != CellCostW) { m_CellPicRt.Release(); Destroy(m_CellPicRt); Destroy(m_CellPicTex); m_CellPicRt = null; }
            if (m_CellPicRt == null) { m_CellPicRt = new RenderTexture(CellCostW, CellCostH, 24) { antiAliasing = 4 }; m_CellPicTex = new Texture2D(CellCostW, CellCostH, TextureFormat.RGB24, false); }
            var bg = cam.backgroundColor; var flags = cam.clearFlags; cam.backgroundColor = Color.black; cam.clearFlags = CameraClearFlags.SolidColor;
            bool uiWas = m_CellUi != null && m_CellUi.gameObject.activeSelf; if (uiWas) m_CellUi.gameObject.SetActive(false); bool cardWas = CellCardsHide();
            var hidden = new List<GameObject>();
            foreach (var c in m_CellCallouts) if (c != null && c.gameObject.activeSelf) { hidden.Add(c.gameObject); c.gameObject.SetActive(false); }
            foreach (var c in m_CellFocusTexts) if (c != null && c.gameObject.activeSelf) { hidden.Add(c.gameObject); c.gameObject.SetActive(false); }
            cam.targetTexture = m_CellPicRt; cam.Render(); cam.targetTexture = null;
            if (uiWas) m_CellUi.gameObject.SetActive(true); foreach (var g in hidden) g.SetActive(true); CellCardsRestore(cardWas);
            cam.backgroundColor = bg; cam.clearFlags = flags;
            var prev = RenderTexture.active; RenderTexture.active = m_CellPicRt;
            m_CellPicTex.ReadPixels(new Rect(0, 0, CellCostW, CellCostH), 0, 0); m_CellPicTex.Apply(); RenderTexture.active = prev;
            return m_CellPicTex.GetPixels32();
        }

        /// <summary>Mean absolute difference (0..255, over the three channels) per pixel of the box, and the share of box pixels
        /// (%) where a channel differs by more than 40.</summary>
        static void CellPictureDiff(Color32[] a, Color32[] b, Camera cam, float boxPx, out double mean, out double bigPct)
        {
            long sum = 0; int big = 0;
            for (int i = 0; i < a.Length && i < b.Length; i++)
            {
                int dr = Math.Abs(a[i].r - b[i].r), dg = Math.Abs(a[i].g - b[i].g), db = Math.Abs(a[i].b - b[i].b);
                sum += dr + dg + db; if (Math.Max(dr, Math.Max(dg, db)) > 40) big++;
            }
            mean = sum / (3.0 * Math.Max(1f, boxPx)); bigPct = 100.0 * big / Math.Max(1f, boxPx);
        }

        void CellCostEnsure()
        {
            // LINEAR half floats: films12's counts went to an sRGB target (the default in a linear-colour project), which stores
            // 1/32 as 49/255: one layer read as 6.1, two as 8.9, four as 12.4 - every layer figure up to films12 is inflated so, by
            // 3 to 6 times (anatomycell's PERF.md "caveat 2": its box-clipped model gave 1/3-1/6 of them).
            if (m_CellCostRt == null) { m_CellCostRt = new RenderTexture(CellCostW, CellCostH, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear); m_CellCostTex = new Texture2D(CellCostW, CellCostH, TextureFormat.RGBAHalf, false, true); }
        }

        float CellBoxPixels(Camera cam)
        {
            CellCostEnsure();
            var pts = new List<Vector2>(8);
            var rt = cam.targetTexture; cam.targetTexture = m_CellCostRt;
            for (int q = 0; q < 8; q++)
            {
                var w = m_CellBoxPos + m_CellBoxRot * new Vector3((q & 1) == 0 ? -CellHalf : CellHalf, (q & 2) == 0 ? -CellHalf : CellHalf, (q & 4) == 0 ? -CellHalf : CellHalf);
                var s = cam.WorldToScreenPoint(w); if (s.z > 0.01f) pts.Add(new Vector2(s.x, s.y));
            }
            cam.targetTexture = rt;
            if (pts.Count < 3) return CellCostW * CellCostH;
            // monotone chain hull, then its area
            pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            var h = new List<Vector2>();
            float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            foreach (var p in pts) { while (h.Count >= 2 && Cross(h[h.Count - 2], h[h.Count - 1], p) <= 0) h.RemoveAt(h.Count - 1); h.Add(p); }
            for (int i = pts.Count - 2, lo = h.Count + 1; i >= 0; i--) { var p = pts[i]; while (h.Count >= lo && Cross(h[h.Count - 2], h[h.Count - 1], p) <= 0) h.RemoveAt(h.Count - 1); h.Add(p); }
            double area = 0; for (int i = 0; i + 1 < h.Count; i++) area += (double)h[i].x * h[i + 1].y - (double)h[i + 1].x * h[i].y;
            return Mathf.Clamp((float)Math.Abs(area) * 0.5f, 1f, CellCostW * CellCostH);
        }

        /// <summary>The guard: the film's pixel work, the new way, within its budgets everywhere; never more than the old way.</summary>
        void CellShadeCheck(string fid, CellShadeResult r)
        {
            // (generated films staged for testing but not listed: measured and reported, not held to the budget yet; a listed one is)
            if (!CellIsListed(fid))
            {
                Debug.Log($"[CubeSelfTest] NOTE {fid} (not listed): pixel work at most {r.WorstSolid:F2} / {r.WorstSlab:F2} layers per box pixel (solid / membranes), {r.WorstLate:F2} shaded before the depth test, {r.WorstDots:F2} of dot clouds; at most {r.WorstDraws} draws; budgets {CellShadeBudget:F0} / {CellShadeBudgetSlab:F0} / {CellLateBudget:F1} / {CellDotBudget:F0}");
                return;
            }
            Debug.Log($"[CellularShade] {fid}: {r.Samples} points; worst {r.WorstSolid:F2} layers shaded per box pixel on the solid levels ({r.WorstSolidAt}), {r.WorstSlab:F2} among the membranes ({r.WorstSlabAt}); " +
                      $"drawn with a discard and depth: {r.WorstLate:F2} ({r.WorstLateAt}); dot clouds {r.WorstDots:F2} ({r.WorstDotsAt}); at most {r.WorstDraws} draws ({r.WorstDrawsAt}); the old way's worst {r.WorstBefore:F2}");
            Check(r.WorstTris <= CellTriBudget, $"{fid}: at most {r.WorstTris / 1000}k triangles a frame, depth-first pass included (budget {CellTriBudget / 1000}k, provisional until the headset CSV; {r.WorstTrisAt})");
            Check(r.WorstDots <= CellDotBudget && r.WorstDraws <= CellDrawBudget,
                $"{fid}: dot clouds at most {r.WorstDots:F2} layers per box pixel (budget {CellDotBudget:F0}: sphere impostors, a quarter of the film shader's work each; {r.WorstDotsAt}); at most {r.WorstDraws} draws a frame (budget {CellDrawBudget}; {r.WorstDrawsAt})");
            Check(r.Samples > 0 && r.WorstSolid <= CellShadeBudget && r.WorstSlab <= CellShadeBudgetSlab && r.WorstLate <= CellLateBudget,
                $"{fid}: pixel work along the whole film, zooms included: at most {r.WorstSolid:F2} layers shaded per pixel of the box on the solid levels (budget {CellShadeBudget:F0}; {r.WorstSolidAt}), " +
                $"{r.WorstSlab:F2} among the membranes (budget {CellShadeBudgetSlab:F0}), {r.WorstLate:F2} shaded before the depth test (budget {CellLateBudget:F1}); the old way's worst was {r.WorstBefore:F2}");
            if (m_Cell != null && m_Cell.PerfDraws > 0)
                Check(r.WorstL2Mean <= CellL2MeanDiffMax && r.WorstL2Big <= CellL2BigDiffPctMax,
                    $"{fid}: batch L2 ({m_Cell.PerfDraws} draws with variants, from {m_Cell.PerfSource}; span lists {(m_Cell.PerfKeysValid ? "valid" : "not for these keys: chunks by their boxes")}) leaves the picture as it was: worst mean difference {r.WorstL2Mean:F3} of 255 over the box (limit {CellL2MeanDiffMax}), {r.WorstL2Big:F3} % of box pixels off by more than 40 (limit {CellL2BigDiffPctMax}) ({r.WorstL2At}); triangles sent over the film {r.TrisL2On / 1000}k with L2, {r.TrisL2Off / 1000}k without ({(r.TrisL2Off > 0 ? 100.0 * (1 - (double)r.TrisL2On / r.TrisL2Off) : 0):F0} % fewer)");
            Check(r.Regressions == 0, $"{fid}: the cost cuts never shade more than the old way ({r.Regressions} of {r.Samples} points more{(r.FirstRegression != null ? "; first: " + r.FirstRegression : "")})");
        }

        public sealed class CellShadeResult { public double WorstSolid, WorstSlab, WorstLate, WorstBefore, WorstDots, WorstL2Mean, WorstL2Big; public long TrisL2On, TrisL2Off; public string WorstL2At = ""; public string WorstSolidAt = "", WorstSlabAt = "", WorstLateAt = "", WorstDotsAt = ""; public int Samples, Regressions, WorstDraws, WorstTris; public string WorstTrisAt = ""; public string FirstRegression, WorstDrawsAt = ""; }

        /// <summary>
        /// One film, every sentence: the layers shaded per box pixel, the new way and the old way, at 15 / 35 / 55 % of the
        /// sentence (the camera is still zooming there: CellCamTick eases over its first 82 %) and at 85 % (arrived). Writes
        /// {prefix}-cellular-{film}-shade.tsv; with perDraw, also {prefix}-cellular-{film}-drawcost.tsv (each draw alone, at 35 % and
        /// 85 %: what it rasterises, and what it shades after the depth test). The film must be running, guided, in the test camera.
        /// </summary>
        public IEnumerator CellShadeMeasure(string prefix, Camera cam, bool perDraw, CellShadeResult res, bool dense = false)
        {
            var film = m_Cell; if (film == null) yield break;
            var ci = CultureInfo.InvariantCulture;
            var tsv = new StringBuilder("sentence\tat\tt_s\tlevel\tbox\tbox_px\tshaded_layers\tof_which_shaded_before_depth_test\tof_which_dot_clouds\tshaded_layers_old_way\tsaving_pct\tshaded_layers_with_fade_depth\tdraws\tblended_draws\ttriangles\tslab\ttriangles_without_l2\tdraws_without_l2\tl2_triangles_left_out_by_chunks\tl2_mean_pixel_diff\tl2_big_diff_pct\n");
            StringBuilder l2diff = null;
            var dtsv = perDraw ? new StringBuilder("sentence\tat\tt_s\tlevel\tbox\tdraw\tname\tkind\tdiscard_variant\tinstances\ttriangles\trasterised_layers\tshaded_layers\tshare_of_shading_pct\n") : null;
            bool noKill = CellNoKill, fadeDepth = CellFadeDepth;
            float[] ats = { 0.15f, 0.35f, 0.55f, 0.85f };
            m_CellFreeze = true;   // (red cells and molecules hold still: the pictures with and without L2 must be of the same moment)
            {
                // the pixel size of the pictures compared (L2's thresholds assume Quest 3: about 830 px across the box at 1 m)
                CellCostEnsure(); var rt0 = cam.targetTexture; cam.targetTexture = m_CellCostRt;
                Vector3 r = m_CellBoxRot * Vector3.right * CellHalf, f = m_CellBoxRot * Vector3.forward * CellHalf;
                float mid = Vector3.Distance(cam.WorldToScreenPoint(m_CellBoxPos - r), cam.WorldToScreenPoint(m_CellBoxPos + r));
                float near = Vector3.Distance(cam.WorldToScreenPoint(m_CellBoxPos - f - r), cam.WorldToScreenPoint(m_CellBoxPos - f + r));
                cam.targetTexture = rt0;
                Debug.Log($"[CellularL2] {film.Id}: pictures compared at {CellCostW} x {CellCostH} px, {cam.fieldOfView:F0} deg vertical field of view; the 60 cm box spans {mid:F0} px at its middle (1 m), {near:F0} px at its near face");
            }
            for (int si = 0; si < film.Segs.Length; si++)
            {
                var sg = film.Segs[si];
                // -cellShadeDense: every 0.5 s of film time instead of four points (no pictures then)
                if (dense) { int np = Mathf.Max(1, Mathf.CeilToInt(sg.Dur / 0.5f)); ats = new float[np]; for (int k = 0; k < np; k++) ats[k] = (k + 0.5f) / np; }
                foreach (float at in ats)
                {
                    float t = sg.Start + sg.Dur * at;
                    // the camera as the film moves it (from the sentence before, eased), not the arrival view: a seek puts the
                    // view at the previous key, and playing to t runs the same ease the headset shows
                    CellSeek(sg.Start + 0.01f); CellSettle(); CellPause();
                    m_CellSeg = -1; CellTime = t; CellFilmTick(); CellSettle();
                    yield return null; yield return null;
                    var lv = film.InfoAt(m_CellSD); var slabLv = film.Levels[film.SlabLevel]; bool slab = slabLv.Vis && slabLv.Alpha > 0.02f;
                    float boxPx = CellBoxPixels(cam);
                    int draws = CellDrawCalls, blended = CellBlendedDraws, tris = CellTriangles, pre = CellPreTriangles;
                    double Shaded() => CellCountRender(cam, 1, false, boxPx) + CellCountRender(cam, 2, true, boxPx) + CellCountRender(cam, 3, true, boxPx);
                    double early = CellCountRender(cam, 1, false, boxPx), late = CellCountRender(cam, 2, true, boxPx), dots = CellCountRender(cam, 3, true, boxPx), now = early + late + dots;
                    CellFadeDepth = !fadeDepth; yield return null; yield return null;   // the other setting of the fade switch
                    double other = Shaded();
                    CellNoKill = false; CellFadeDepth = false; yield return null; yield return null;
                    double oldWay = Shaded();
                    CellNoKill = noKill; CellFadeDepth = fadeDepth; yield return null; yield return null;
                    // batch L2: the triangles sent without it, and (at 35 % and 85 %) the picture with and without it
                    int skippedL2 = CellL2TrianglesSkipped; bool l2Was = CellL2;
                    double meanDiff = -1, bigPct = -1; Color32[] on = null;
                    bool pic = at == 0.35f || at == 0.85f;
                    if (pic) on = CellColourShot(cam);
                    CellL2 = false; yield return null; yield return null;
                    int trisOff = CellTriangles, drawsOff = CellDrawCalls;
                    Color32[] off = pic ? CellColourShot(cam) : null;
                    if (pic) CellPictureDiff(on, off, cam, boxPx, out meanDiff, out bigPct);
                    CellL2 = l2Was; yield return null; yield return null;
                    // Only where it fails: each variant alone (L2 off for everything else) against the picture without L2, so the
                    // draw and the kind that change it are named.
                    if (pic && l2Was && (meanDiff > CellL2MeanDiffMax || bigPct > CellL2BigDiffPctMax))
                    {
                        if (l2diff == null) l2diff = new StringBuilder("sentence\tat\tbox\tbox_px\tdraw\tname\tkind\tmean_pixel_diff\tbig_diff_pct\n");
                        string head = $"{sg.Id}\t{at * 100:0}\t{CellularFilm.UnitStr(CellBoxRealSize)}\t{boxPx:0}";
                        l2diff.Append(head).Append("\tall\tevery variant\tall\t").Append(meanDiff.ToString("0.000", ci)).Append('\t').Append(bigPct.ToString("0.000", ci)).Append('\n');
                        for (int di = 0; di < film.Draws.Count; di++)
                        {
                            int kinds = CellL2Kinds(film.Draws[di]);
                            for (int bit = 1; bit <= 8; bit <<= 1)
                            {
                                if ((kinds & bit) == 0) continue;
                                m_CellL2SoloDraw = di; m_CellL2SoloKind = bit; yield return null; yield return null;
                                CellPictureDiff(CellColourShot(cam), off, cam, boxPx, out double m1, out double b1);
                                l2diff.Append(head).Append('\t').Append(di).Append('\t').Append(film.Draws[di].Name).Append('\t').Append(CellL2KindNames[bit])
                                      .Append('\t').Append(m1.ToString("0.000", ci)).Append('\t').Append(b1.ToString("0.000", ci)).Append('\n');
                                if (m1 > 0.01 || b1 > 0.001) Debug.Log($"[CellularL2] {film.Id} {sg.Id} at {at * 100:0}%: draw {di} '{film.Draws[di].Name}', {CellL2KindNames[bit]} alone: mean difference {m1:F3} of 255, {b1:F3} % of box pixels off by more than 40");
                            }
                        }
                        m_CellL2SoloDraw = -1; yield return null; yield return null;
                    }
                    res.Samples++; res.TrisL2On += tris; res.TrisL2Off += trisOff;
                    if (pic && (meanDiff > res.WorstL2Mean || bigPct > res.WorstL2Big)) res.WorstL2At = $"{film.Id} {sg.Id} at {at * 100:0}%";
                    if (pic) { res.WorstL2Mean = Math.Max(res.WorstL2Mean, meanDiff); res.WorstL2Big = Math.Max(res.WorstL2Big, bigPct); }
                    string where = $"{film.Id} {sg.Id} at {at * 100:0}% ({lv.Name}, box {CellularFilm.UnitStr(CellBoxRealSize)})";
                    if (slab) { if (now > res.WorstSlab) { res.WorstSlab = now; res.WorstSlabAt = where; } }
                    else if (now > res.WorstSolid) { res.WorstSolid = now; res.WorstSolidAt = where; }
                    if (late > res.WorstLate) { res.WorstLate = late; res.WorstLateAt = where; }
                    if (dots > res.WorstDots) { res.WorstDots = dots; res.WorstDotsAt = where; }
                    if (draws > res.WorstDraws) { res.WorstDraws = draws; res.WorstDrawsAt = where; }
                    if (tris + pre > res.WorstTris) { res.WorstTris = tris + pre; res.WorstTrisAt = where; }
                    res.WorstBefore = Math.Max(res.WorstBefore, oldWay);
                    if (now > oldWay * 1.05 + 0.05) { res.Regressions++; if (res.FirstRegression == null) res.FirstRegression = $"{where}: {now:F2} against {oldWay:F2} the old way"; }
                    tsv.Append(sg.Id).Append('\t').Append((at * 100).ToString("0", ci)).Append('\t').Append(t.ToString("0.0", ci)).Append('\t').Append(lv.Name).Append('\t').Append(CellularFilm.UnitStr(CellBoxRealSize))
                       .Append('\t').Append(boxPx.ToString("0", ci)).Append('\t').Append(now.ToString("0.00", ci)).Append('\t').Append(late.ToString("0.00", ci)).Append('\t').Append(dots.ToString("0.00", ci)).Append('\t').Append(oldWay.ToString("0.00", ci))
                       .Append('\t').Append((oldWay > 1e-6 ? 100 * (1 - now / oldWay) : 0).ToString("0", ci)).Append('\t').Append((fadeDepth ? now : other).ToString("0.00", ci)).Append('\t').Append(draws).Append('\t').Append(blended).Append('\t').Append(tris).Append('\t').Append(slab ? 1 : 0)
                       .Append('\t').Append(trisOff).Append('\t').Append(drawsOff).Append('\t').Append(skippedL2).Append('\t').Append(pic ? meanDiff.ToString("0.000", ci) : "").Append('\t').Append(pic ? bigPct.ToString("0.000", ci) : "").Append('\n');

                    if (perDraw)
                    {
                        int n = Math.Min(film.Draws.Count, m_CellCostInst.Length);
                        var shown = new List<int>(); for (int di = 0; di < n; di++) if (m_CellCostInst[di] > 0) shown.Add(di);
                        int dotsN = CellDots, dotDraws = m_CellDotDraws; if (dotsN > 0) shown.Add(CellCountDots);
                        Shader.SetGlobalFloat(CellCountSelId, 1f);
                        var rows = new List<(int di, double ras, double sh)>(); double total = 0;
                        foreach (int di in shown)
                        {
                            m_CellCountDraw = di; yield return null; yield return null;
                            // rasterised: everything it covers in the box; shaded: as the headset pays for it (after the depth test,
                            // unless it is drawn with the discard variant and writes depth)
                            double ras = CellCountRender(cam, 0, true, boxPx);
                            double sh = CellCountRender(cam, 1, false, boxPx) + CellCountRender(cam, 2, true, boxPx) + CellCountRender(cam, 3, true, boxPx);
                            rows.Add((di, ras, sh)); total += sh;
                        }
                        m_CellCountDraw = -1; Shader.SetGlobalFloat(CellCountSelId, 0f); yield return null;
                        rows.Sort((a, b) => b.sh.CompareTo(a.sh));
                        foreach (var (di, ras, sh) in rows)
                        {
                            if (di == CellCountDots)
                            {
                                dtsv.Append(sg.Id).Append('\t').Append((at * 100).ToString("0", ci)).Append('\t').Append(t.ToString("0.0", ci)).Append('\t').Append(lv.Name).Append('\t').Append(CellularFilm.UnitStr(CellBoxRealSize))
                                    .Append("\t-\tpoint clouds (dots: sphere impostors)\tdots, discard and depth\t1\t").Append(dotsN).Append('\t').Append(dotsN * 2).Append(" (").Append(dotDraws).Append(" draws)")
                                    .Append('\t').Append(ras.ToString("0.00", ci)).Append('\t').Append(sh.ToString("0.00", ci)).Append('\t').Append((total > 1e-9 ? 100 * sh / total : 0).ToString("0", ci)).Append('\n');
                                continue;
                            }
                            var d = film.Draws[di];
                            dtsv.Append(sg.Id).Append('\t').Append((at * 100).ToString("0", ci)).Append('\t').Append(t.ToString("0.0", ci)).Append('\t').Append(lv.Name).Append('\t').Append(CellularFilm.UnitStr(CellBoxRealSize))
                                .Append('\t').Append(di).Append('\t').Append(d.Name).Append('\t').Append(CellCostKinds[m_CellCostKind[di]]).Append('\t').Append(m_CellCostKill[di] ? 1 : 0)
                                .Append('\t').Append(m_CellCostInst[di]).Append('\t').Append(m_CellCostTris[di]).Append('\t').Append(ras.ToString("0.00", ci)).Append('\t').Append(sh.ToString("0.00", ci))
                                .Append('\t').Append((total > 1e-9 ? 100 * sh / total : 0).ToString("0", ci)).Append('\n');
                        }
                    }
                }
            }
            CellNoKill = noKill; CellFadeDepth = fadeDepth; m_CellFreeze = false;
            File.WriteAllText($"{prefix}-cellular-{film.Id}-shade.tsv", tsv.ToString());
            if (dtsv != null) File.WriteAllText($"{prefix}-cellular-{film.Id}-drawcost.tsv", dtsv.ToString());
            if (l2diff != null) File.WriteAllText($"{prefix}-cellular-{film.Id}-l2diff.tsv", l2diff.ToString());
        }
    }
}

namespace Anatomy
{
    public sealed partial class CellularFilm
    {
        /// <summary>
        /// A flat polygon (CellMesh.Polygon: the same triangles, normals and uv) with a round hole of radius holeR around the
        /// origin cut out of the GEOMETRY, so it needs no discard (films12: the Krebs cross-section and its fascicle outlines
        /// were the last film draws shaded before the depth test, 0.92 layers each). The hole is a regular polygon of
        /// <paramref name="sides"/> sides drawn round the circle (512 sides at 1.4 mm: within 0.03 um of the circle the shader
        /// cut before). The origin need not be inside the outline (in Krebs it is 58 um from the muscle's edge).
        /// Every triangle is cut by one fixed partition of the plane - four pieces outside a square round the hole; inside it, the
        /// wedges between rays from the origin through the hole's corners, each cut at the hole's edge - so two triangles split
        /// a shared edge at the same points: no T-junction, no crack. Krebs: 244 triangles become about 1,700, 2,119 mm2 less the
        /// 3.0 mm2 of the hole that lies inside the muscle (checked against the outline offline).
        /// </summary>
        public static void PolygonWithHole(CellMesh.B b, IList<Vector2> pts, float z0, Vector2 uvScale, float holeR, int sides = 512)
        {
            var t = new CellMesh.B(); CellMesh.Polygon(t, pts, z0, uvScale);
            double rc = holeR / Math.Cos(Math.PI / sides), rb = rc * 1.25;   // circumscribed: the whole disc goes
            var hx = new double[sides + 1]; var hy = new double[sides + 1];
            for (int i = 0; i <= sides; i++) { double a = 2 * Math.PI * (i % sides) / sides; hx[i] = rc * Math.Cos(a); hy[i] = rc * Math.Sin(a); }   // counter-clockwise
            var nrm = new Vector3(0, 0, 1);
            void Emit(List<(double x, double y)> poly)
            {
                if (poly.Count < 3) return;
                double area = 0; for (int i = 0; i < poly.Count; i++) { var p = poly[i]; var q = poly[(i + 1) % poly.Count]; area += p.x * q.y - q.x * p.y; }
                if (Math.Abs(area) < 1e-6) return;
                int k0 = b.V.Count;
                foreach (var (x, y) in poly) b.Add(new Vector3((float)x, (float)y, z0), nrm, new Vector2((float)x * uvScale.x, (float)y * uvScale.y));
                for (int i = 1; i + 1 < poly.Count; i++) b.Tri(k0, k0 + i, k0 + i + 1);
            }
            // keeps nx * x + ny * y + c >= 0; the crossing point is found from the two ends in a fixed order, so a shared edge is
            // split at exactly the same point from both of its triangles
            List<(double x, double y)> Clip(List<(double x, double y)> poly, double nx, double ny, double c)
            {
                var o = new List<(double, double)>(poly.Count + 2);
                for (int k = 0; k < poly.Count; k++)
                {
                    var a = poly[k]; var e = poly[(k + 1) % poly.Count];
                    double da = nx * a.x + ny * a.y + c, de = nx * e.x + ny * e.y + c;
                    if (da >= 0) o.Add(a);
                    if ((da >= 0) != (de >= 0))
                    {
                        bool swap = e.x < a.x || (e.x == a.x && e.y < a.y);
                        var p = swap ? e : a; var q = swap ? a : e; double dp = swap ? de : da, dq = swap ? da : de;
                        double u = dp / (dp - dq); o.Add((p.x + (q.x - p.x) * u, p.y + (q.y - p.y) * u));
                    }
                }
                return o;
            }
            for (int k = 0; k < t.I.Count; k += 3)
            {
                var tri = new List<(double x, double y)>(3);
                for (int m = 0; m < 3; m++) { var v = t.V[t.I[k + m]]; tri.Add((v.x, v.y)); }
                // outside a square round the hole (half side Rb): at most four pieces, split only on the square's four lines
                var r = tri;
                for (int q = 0; q < 4 && r.Count >= 3; q++)
                {
                    double nx = q == 0 ? 1 : q == 2 ? -1 : 0, ny = q == 1 ? 1 : q == 3 ? -1 : 0;
                    Emit(Clip(r, nx, ny, -rb)); r = Clip(r, -nx, -ny, rb);
                }
                if (r.Count < 3) continue;
                for (int i = 0; i < sides; i++)
                {
                    // inside the square: the wedge between the rays through corners i and i + 1, beyond the hole's edge i
                    var w = Clip(r, -hy[i], hx[i], 0);                   // left of the ray through corner i
                    if (w.Count < 3) continue;
                    w = Clip(w, hy[i + 1], -hx[i + 1], 0);               // right of the ray through corner i + 1
                    if (w.Count < 3) continue;
                    double ex = hx[i + 1] - hx[i], ey = hy[i + 1] - hy[i];
                    w = Clip(w, ey, -ex, -(ey * hx[i] - ex * hy[i]));    // outside the edge i (right of it, as the hole runs counter-clockwise)
                    Emit(w);
                }
            }
        }
    }
}
