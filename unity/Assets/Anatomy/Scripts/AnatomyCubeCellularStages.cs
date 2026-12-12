using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    // CELLULAR: the journey's stages side by side (DESIGN 0.597; owner, 16 Nov: "the 4-5 scale stages shown in cubes all at
    // once, with one cube at the start, not two"). The film starts with its one box. Each time the narration goes a scale
    // deeper, the scale it leaves stays in view as a small cube in a row above the box, joined to the next by the lines of
    // the region it magnifies - so at the molecules the whole way down from the person is on screen at once.
    // Only the box is live. A small cube is a picture of that stage taken from this app's own render of it (stages/<n>.jpg,
    // made by the self-test), so the row costs four quads and some lines, whatever the film.
    public sealed partial class CellularFilm
    {
        public sealed class Stage
        {
            public string Title, Seg; public double Box; public HashSet<string> Segs = new HashSet<string>();
            /// <summary>Where the next stage's target lies in this stage's picture (-0.5 .. 0.5 across the cube), and how large its cube is there.</summary>
            public Vector2 Mark; public float MarkSize;
        }
        public Stage[] Stages = new Stage[0];

        /// <summary>film.json "stages": scale order, each with the sentences that show it and its camera (body metres).</summary>
        public static Stage[] ParseStages(object film)
        {
            if (!(CellJson.Get(CellJson.Get(film, "stages"), "list") is List<object> list)) return new Stage[0];
            var st = new Stage[list.Count]; var t = new double[list.Count][]; var dir = new double[list.Count][];
            for (int i = 0; i < st.Length; i++)
            {
                var o = list[i];
                st[i] = new Stage { Title = CellJson.Str(CellJson.Get(o, "title")), Seg = CellJson.Str(CellJson.Get(o, "seg")), Box = CellJson.Num(CellJson.Get(o, "box")) };
                if (CellJson.Get(o, "segments") is List<object> sg) foreach (var s in sg) st[i].Segs.Add(CellJson.Str(s));
                t[i] = Vec(CellJson.Get(o, "t")); dir[i] = Vec(CellJson.Get(o, "dir"));
            }
            for (int i = 0; i + 1 < st.Length; i++)
            {
                // this stage's picture: seen along -dir, up = body +Y (the schema's camera rule)
                double[] f = dir[i], r = Norm(Cross(new double[] { 0, 1, 0 }, f)), u = Cross(f, r);
                double[] d = { t[i + 1][0] - t[i][0], t[i + 1][1] - t[i][1], t[i + 1][2] - t[i][2] };
                double box = Math.Max(st[i].Box, 1e-30);
                st[i].Mark = new Vector2(Mathf.Clamp((float)(Dot(d, r) / box), -0.5f, 0.5f), Mathf.Clamp((float)(Dot(d, u) / box), -0.5f, 0.5f));
                st[i].MarkSize = Mathf.Clamp((float)(st[i + 1].Box / box), 0.04f, 1f);   // (never drawn smaller than 4 % of the cube: it must be seen)
            }
            return st;
            double[] Vec(object o) { var l = o as List<object>; return l != null && l.Count == 3 ? new[] { CellJson.Num(l[0]), CellJson.Num(l[1]), CellJson.Num(l[2]) } : new double[] { 0, 0, 1 }; }
            double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
            double[] Norm(double[] a) { double l = Math.Sqrt(Dot(a, a)); return l > 1e-12 ? new[] { a[0] / l, a[1] / l, a[2] / l } : new double[] { 1, 0, 0 }; }
        }

        /// <summary>The stage a sentence belongs to (-1: none named it).</summary>
        public int StageOf(string segId) { for (int i = 0; i < Stages.Length; i++) if (Stages[i].Segs.Contains(segId)) return i; return -1; }
    }

    public partial class AnatomyCubeSection
    {
        const int CellStageMax = 6; const float CellStageSize = 0.1f, CellStagePitch = 0.15f;
        Transform m_CellStageRoot; readonly Transform[] m_CellStageCube = new Transform[CellStageMax];
        readonly Renderer[] m_CellStageQuad = new Renderer[CellStageMax], m_CellStageBack = new Renderer[CellStageMax];   // (the dark back only until the picture covers it: one layer of fill, not two)
        readonly TextMeshPro[] m_CellStageText = new TextMeshPro[CellStageMax];
        readonly float[] m_CellStageIn = new float[CellStageMax];
        readonly Dictionary<string, Texture2D> m_CellStagePics = new Dictionary<string, Texture2D>();
        int m_CellStage = -1; string m_CellStageFilm;
        /// <summary>The row of stage cubes above the box (hand menu: STAGES).</summary>
        public bool CellStages { get; private set; } = true;
        public void CellToggleStages() { CellStages = !CellStages; }
        /// <summary>How many earlier stages are shown beside the live box now, and which stage the box is at.</summary>
        public int CellStagesShown { get; private set; }
        int m_CellStageDeep;   // the deepest stage of the sentences up to the live one
        public int CellStageNow => m_CellStage;

        // The simulation's live counters (a data film's own panel: what reacted, what was made), on the left of the box where
        // the micrograph stands at the larger scales. Shown only while the molecules are in view.
        Transform m_CellCountRoot, m_CellCountGlass; TextMeshPro m_CellCountText; string m_CellCountShown;
        /// <summary>The counter panel's text now (null: not shown).</summary>
        public string CellCounters => m_CellCountRoot != null && m_CellCountRoot.gameObject.activeSelf ? (m_CellCountVer >= 0 ? m_CellCountText.text : m_CellCountShown) : null;
        CellFilmSim m_CellCountSim; int m_CellCountVer = -1;   // the simulation's CounterVersion on the panel (-1: the panel shows a CounterText string)
        void BuildCellCounters()
        {
            float H = CellHalf;
            m_CellCountRoot = new GameObject("Cellular counters").transform; m_CellCountRoot.SetParent(m_CellUi, false);
            m_CellCountRoot.localPosition = new Vector3(-H - 0.36f, 0.02f, -H * 0.5f); m_CellCountRoot.localRotation = Quaternion.Euler(0f, -34f, 0f);
            // The root is the panel's TOP edge; the text keeps one readable size and the glass grows down to fit it (no auto-shrink:
            // heme's twenty counter lines came out unreadable in films8).
            m_CellCountGlass = CellGlass(m_CellCountRoot, "counters back", new Vector3(0, -0.13f, 0.001f), new Vector2(0.34f, 0.26f));
            m_CellCountText = CellText(m_CellCountRoot, new Vector3(0, -0.012f, -0.001f), 0.0085f, TextAlignmentOptions.TopLeft, new Vector2(0.32f, 0.6f));
            m_CellCountText.rectTransform.pivot = new Vector2(0.5f, 1f);
            m_CellCountText.textWrappingMode = TextWrappingModes.Normal; m_CellCountText.enableAutoSizing = false; m_CellCountText.overflowMode = TextOverflowModes.Overflow;
            m_CellCountRoot.gameObject.SetActive(false);
        }
        float m_CellCountClock; int m_CellCountLines = -1;
        void CellDrawCounters(bool slabOn)
        {
            if (m_CellCountRoot == null) return;
            var sim = m_Cell.Sim;
            var sb = slabOn && sim != null && CellLabels ? sim.CounterSb : null;
            if (sb != null) { CellDrawCountersSb(sim, sb); return; }
            if (m_CellCountVer >= 0) { m_CellCountVer = -1; m_CellCountShown = null; m_CellCountLines = -1; }
            string t = slabOn && sim != null && CellLabels && sim.CounterSb == null ? sim.CounterText : null;
            // Under the micrograph when one stands there, level with the box otherwise.
            float y = m_CellObsRoot != null && m_CellObsRoot.gameObject.activeSelf ? -0.25f : 0.17f;   // (top edge: under the micrograph, or level with the box's top)
            if (Mathf.Abs(m_CellCountRoot.localPosition.y - y) > 1e-4f) { var p = m_CellCountRoot.localPosition; p.y = y; m_CellCountRoot.localPosition = p; }
            bool on = !string.IsNullOrEmpty(t);
            if (m_CellCountRoot.gameObject.activeSelf != on) { m_CellCountRoot.gameObject.SetActive(on); if (!on) { m_CellCountShown = null; m_CellCountLines = -1; } }
            m_CellCountClock += Time.unscaledDeltaTime; if (OfflineDt > 0f) m_CellCountClock += OfflineDt - Time.unscaledDeltaTime;
            bool fresh = on && m_CellCountShown == null;
            if (on && !ReferenceEquals(t, m_CellCountShown) && (fresh || m_CellCountClock >= 0.5f) && t != m_CellCountShown)
            {
                m_CellCountShown = t; m_CellCountText.text = t; m_CellCountClock = 0f;
                int lines = 1; foreach (char ch in t) if (ch == '\n') lines++;
                var quad = lines != m_CellCountLines && m_CellCountGlass != null ? m_CellCountGlass.Find("Glass") : null;
                m_CellCountLines = lines;
                if (quad != null)
                {
                    m_CellCountText.ForceMeshUpdate();
                    float th = m_CellCountText.textBounds.size.y * m_CellCountText.transform.localScale.y; if (!(th > 0f) || th > 0.58f) th = 0.58f;
                    float gh = th + 0.024f;
                    if (Mathf.Abs(quad.localScale.y - gh) > 0.004f)
                    {
                        quad.localScale = new Vector3(quad.localScale.x, gh, quad.localScale.z);
                        m_CellCountGlass.localPosition = new Vector3(0f, -gh * 0.5f, 0.001f);
                        var hp = m_CellCountGlass.GetComponent<HoloPanel>(); if (hp != null) hp.GlassMaterial.SetFloat(HoloTheme.AspectId, 0.34f / gh);
                    }
                }
            }
        }

        /// <summary>CellDrawCounters for a simulation that builds its text in a StringBuilder: the panel copies the characters (no
        /// string is made), twice a second at most, as before.</summary>
        void CellDrawCountersSb(CellFilmSim sim, System.Text.StringBuilder sb)
        {
            float y = m_CellObsRoot != null && m_CellObsRoot.gameObject.activeSelf ? -0.25f : 0.17f;
            if (Mathf.Abs(m_CellCountRoot.localPosition.y - y) > 1e-4f) { var p = m_CellCountRoot.localPosition; p.y = y; m_CellCountRoot.localPosition = p; }
            bool on = sb.Length > 0;
            if (m_CellCountRoot.gameObject.activeSelf != on) { m_CellCountRoot.gameObject.SetActive(on); if (!on) { m_CellCountShown = null; m_CellCountLines = -1; m_CellCountVer = -1; } }
            m_CellCountClock += Time.unscaledDeltaTime; if (OfflineDt > 0f) m_CellCountClock += OfflineDt - Time.unscaledDeltaTime;
            if (!on) return;
            if (!ReferenceEquals(sim, m_CellCountSim)) { m_CellCountSim = sim; m_CellCountVer = -1; }   // (another film's simulation counts from 1 again)
            int ver = sim.CounterVersion; bool fresh = m_CellCountVer < 0;
            if (ver == m_CellCountVer || !(fresh || m_CellCountClock >= 0.5f)) return;
            m_CellCountVer = ver; m_CellCountShown = null; CellSetText(m_CellCountText, sb); m_CellCountClock = 0f;
            int lines = 1; for (int i = 0; i < sb.Length; i++) if (sb[i] == '\n') lines++;
            var quad = lines != m_CellCountLines && m_CellCountGlass != null ? m_CellCountGlass.Find("Glass") : null;
            m_CellCountLines = lines;
            if (quad == null) return;
            m_CellCountText.ForceMeshUpdate();
            float th = m_CellCountText.textBounds.size.y * m_CellCountText.transform.localScale.y; if (!(th > 0f) || th > 0.58f) th = 0.58f;
            float gh = th + 0.024f;
            if (Mathf.Abs(quad.localScale.y - gh) > 0.004f)
            {
                quad.localScale = new Vector3(quad.localScale.x, gh, quad.localScale.z);
                m_CellCountGlass.localPosition = new Vector3(0f, -gh * 0.5f, 0.001f);
                var hp = m_CellCountGlass.GetComponent<HoloPanel>(); if (hp != null) hp.GlassMaterial.SetFloat(HoloTheme.AspectId, 0.34f / gh);
            }
        }

        void BuildCellStages()
        {
            BuildCellCounters();
            m_CellStageRoot = new GameObject("Cellular stages").transform; m_CellStageRoot.SetParent(m_CellUi, false);
            for (int i = 0; i < CellStageMax; i++)
            {
                var c = new GameObject("stage " + i).transform; c.SetParent(m_CellStageRoot, false); m_CellStageCube[i] = c;
                m_CellStageBack[i] = CellQuad(c, "stage back", new Vector3(0, 0, 0.0005f), Vector2.one * CellStageSize, new Color(0.02f, 0.03f, 0.045f, 0.92f));
                m_CellStageQuad[i] = CellQuad(c, "stage picture", Vector3.zero, Vector2.one * CellStageSize, Color.white);
                m_CellStageText[i] = CellText(c, new Vector3(0, CellStageSize * 0.5f + 0.017f, -0.001f), 0.0105f, TextAlignmentOptions.Center, new Vector2(CellStagePitch - 0.006f, 0.03f));
                m_CellStageText[i].textWrappingMode = TextWrappingModes.Normal; m_CellStageText[i].enableAutoSizing = true; m_CellStageText[i].fontSizeMin = 7f; m_CellStageText[i].fontSizeMax = 10.5f;
                c.gameObject.SetActive(false);
            }
        }

        /// <summary>The film in the box changed: the row is that film's (titles, real sizes, pictures on demand).</summary>
        void CellStagesChanged()
        {
            if (m_CellStageRoot == null) return;
            m_CellStage = -1; m_CellStageDeep = 0; m_CellStageFilm = m_CellFilmId; CellStagesShown = 0;
            for (int i = 0; i < CellStageMax; i++)
            {
                m_CellStageIn[i] = 0f; m_CellStageCube[i].gameObject.SetActive(false);
                if (m_Cell == null || i >= m_Cell.Stages.Length) continue;
                var s = m_Cell.Stages[i];
                m_CellStageText[i].text = $"<b>{AnatomyLibrary.Ascii(s.Title)}</b>\n<size=85%><color=#9FE8DE>{CellularFilm.UnitStr(s.Box)} across</color></size>";
                m_CellStageQuad[i].sharedMaterial.mainTexture = null; m_CellStageQuad[i].gameObject.SetActive(false); m_CellStageBack[i].gameObject.SetActive(true);
                StartCoroutine(LoadCellStagePicture(m_CellFilmId, i));
            }
        }

        /// <summary>Before the stage row exists (the first film of a session): its pictures are read now, not when the row is made.</summary>
        void CellStagePicturesRequest()
        {
            if (m_Cell == null || m_CellStageRoot != null) return;   // (the row asks for them itself: CellStagesChanged)
            for (int i = 0; i < Mathf.Min(m_Cell.Stages.Length, CellStageMax); i++)
                if (!m_CellStagePics.ContainsKey(m_CellFilmId + "/" + i) && m_CellStageAsked.Add(m_CellFilmId + "/" + i)) StartCoroutine(LoadCellStagePicture(m_CellFilmId, i));
        }
        readonly HashSet<string> m_CellStageAsked = new HashSet<string>();

        /// <summary>Every stage picture of the film in the box has been read (or failed).</summary>
        bool CellStagePicturesIn()
        {
            if (m_Cell == null) return true;
            for (int i = 0; i < Mathf.Min(m_Cell.Stages.Length, CellStageMax); i++) if (!m_CellStagePics.ContainsKey(m_CellFilmId + "/" + i)) return false;
            return true;
        }

        IEnumerator LoadCellStagePicture(string film, int i)
        {
            string key = film + "/" + i;
            if (!m_CellStagePics.TryGetValue(key, out var tex))
            {
                using (var req = UnityWebRequestTexture.GetTexture(CellUri(film, "stages/" + i + ".jpg"), true))
                {
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success) { tex = CellTimedLoad(() => DownloadHandlerTexture.GetContent(req)); tex.name = "Cellular stage " + key; tex.wrapMode = TextureWrapMode.Clamp; }
                    else Debug.LogWarning("[Cellular] stage picture " + key + ": " + req.error);
                }
                m_CellStagePics[key] = tex;
            }
            if (tex == null || m_CellStageFilm != film) yield break;
            m_CellStageQuad[i].sharedMaterial.mainTexture = tex; m_CellStageQuad[i].gameObject.SetActive(true); m_CellStageBack[i].gameObject.SetActive(false);
        }

        /// <summary>The self-test: the stage cubes in the row now (bit i: stage i) and the cube whose square is joined into the
        /// live box (-1: none).</summary>
        public int CellStageMask { get; private set; }
        /// <summary>The self-test: the row's next frame at its settled state (what a viewer sees 0.4 s after a seek), not mid-fade.</summary>
        public bool CellStageSnap;
        public int CellStageIntoBox { get; private set; } = -1;

        /// <summary>Each frame: which stage the BOX is at; the stages above it in scale that the narration came through, as cubes
        /// in a row over the box, each joined to the next by the lines of what it magnifies, the last one into the box.
        /// (0.2.58, owner: "a square zooming on mitochondria while the whole human is shown". The row used to hold every stage
        /// down to the deepest one heard so far except the live one, and joined the last of them into the box: at the end of
        /// every film, back at the body, the mitochondrion's picture with its square was wired into the whole person; after
        /// kidney kg14 (back at the cortex) the brush-border square was wired into the cortex. Now a cube is never deeper
        /// than the box, and the square that leads into the box is always the box's own scale.)</summary>
        void CellDrawStages(Vector3 eye, float dt)
        {
            if (m_CellStageRoot == null) return;
            var film = m_Cell; int n = Mathf.Min(film.Stages.Length, CellStageMax);
            // the stages heard up to the live sentence (a seek back forgets the deeper ones), and the sentence's own
            int seen = 0, narr = m_CellStage;
            if (m_CellSeg >= 0 && m_CellSeg < film.Segs.Length)
            {
                for (int k = 0; k <= m_CellSeg; k++) { int s = film.StageOf(film.Segs[k].Id); if (s >= 0 && s < n) seen |= 1 << s; }
                int sn = film.StageOf(film.Segs[m_CellSeg].Id); if (sn >= 0 && sn < n) narr = sn;
            }
            narr = Mathf.Clamp(narr, 0, Mathf.Max(0, n - 1)); seen |= 1 << narr;
            // The live stage is what the box shows NOW: the sentence's stage, unless the camera is on its way through another
            // scale the narration has shown (a zoom within a sentence, the ease after a seek, the zoom back out to the body):
            // then the stage nearest the box's real size (by a factor of 3 or more nearer than the sentence's).
            double real = Math.Log(Math.Max(CellBoxRealSize, 1e-15)); int live = narr;
            double Dist(int i) => Math.Abs(Math.Log(Math.Max(film.Stages[i].Box, 1e-15)) - real);
            double bestD = Dist(narr) - 1.0986;
            for (int i = 0; i < n; i++) if ((seen & (1 << i)) != 0 && i != narr && Dist(i) < bestD) { bestD = Dist(i); live = i; }
            m_CellStage = live; m_CellStageDeep = live;
            int mask = 0, shown = 0; bool any = false;
            for (int i = 0; i < n; i++)
            {
                bool on = CellStages && n > 1 && i < live && (seen & (1 << i)) != 0; if (on) { shown++; mask |= 1 << i; }
                m_CellStageIn[i] = Mathf.MoveTowards(m_CellStageIn[i], on ? 1f : 0f, CellStageSnap ? 1f : dt * 2.5f); any |= m_CellStageIn[i] > 0f;
            }
            CellStageSnap = false;
            CellStagesShown = shown; CellStageMask = mask; CellStageIntoBox = -1;
            if (m_CellStageRoot.gameObject.activeSelf != any) m_CellStageRoot.gameObject.SetActive(any);
            if (!any) return;
            float H = CellHalf, y = H + 0.075f + CellStageSize * 0.5f;
            // the row leans toward the face (it is above eye level: its top comes forward)
            Vector3 centre = m_CellUi.TransformPoint(new Vector3(0, y, -H)); Vector3 toEye = Quaternion.Inverse(m_CellBoxRot) * (eye - centre);
            float pitch = Mathf.Clamp(Mathf.Atan2(toEye.y, -toEye.z) * Mathf.Rad2Deg, -45f, 45f);
            m_CellStageRoot.localPosition = new Vector3(0, y, -H); m_CellStageRoot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            Color32 edge = new Color(0.62f, 0.91f, 0.87f, 0.9f), link = new Color(1f, 1f, 1f, 0.55f);
            // slots in order, with no gap for a stage that is not in the row (the old row was placed by stage index)
            int slots = 0; for (int i = 0; i < n; i++) if (m_CellStageIn[i] > 0f) slots++;
            float h = CellStageSize * 0.5f; float x0 = -(slots - 1) * 0.5f * CellStagePitch; int slot = 0;
            for (int i = 0; i < n; i++)
            {
                var c = m_CellStageCube[i]; float a = m_CellStageIn[i]; bool on = a > 0f;
                if (c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
                if (!on) continue;
                float e = a * a * (3f - 2f * a);
                c.localPosition = new Vector3(x0 + slot++ * CellStagePitch, 0, 0); c.localScale = Vector3.one * e;
                Vector3 P(float px, float py) => c.TransformPoint(new Vector3(px, py, -0.0008f));
                m_CellUiLines.Seg(P(-h, -h), P(h, -h), 0.0012f, edge, eye); m_CellUiLines.Seg(P(h, -h), P(h, h), 0.0012f, edge, eye);
                m_CellUiLines.Seg(P(h, h), P(-h, h), 0.0012f, edge, eye); m_CellUiLines.Seg(P(-h, h), P(-h, -h), 0.0012f, edge, eye);
                if (i + 1 >= film.Stages.Length) continue;
                // the square marks where stage i+1 lies in this picture: drawn only when stage i+1 is on screen, as the next cube
                // or as the live box, and only joined to that
                bool toCube = i + 1 < n && (mask & (1 << (i + 1))) != 0 && m_CellStageIn[i + 1] > 0.5f, toBox = i + 1 == live && (mask & (1 << i)) != 0 && a > 0.5f;
                if (!toCube && !toBox) continue;
                var s = film.Stages[i]; float m = Mathf.Max(0.004f, s.MarkSize * CellStageSize * 0.5f);
                float mx = Mathf.Clamp(s.Mark.x * CellStageSize, -h + m, h - m), my = Mathf.Clamp(s.Mark.y * CellStageSize, -h + m, h - m);
                m_CellUiLines.Seg(P(mx - m, my - m), P(mx + m, my - m), 0.001f, link, eye); m_CellUiLines.Seg(P(mx + m, my - m), P(mx + m, my + m), 0.001f, link, eye);
                m_CellUiLines.Seg(P(mx + m, my + m), P(mx - m, my + m), 0.001f, link, eye); m_CellUiLines.Seg(P(mx - m, my + m), P(mx - m, my - m), 0.001f, link, eye);
                if (toCube)
                {
                    var nx = m_CellStageCube[i + 1];
                    m_CellUiLines.Seg(P(mx + m, my + m), nx.TransformPoint(new Vector3(-h, h, -0.0008f)), 0.0009f, link, eye);
                    m_CellUiLines.Seg(P(mx + m, my - m), nx.TransformPoint(new Vector3(-h, -h, -0.0008f)), 0.0009f, link, eye);
                }
                else
                {
                    CellStageIntoBox = i;
                    m_CellUiLines.Seg(P(mx - m, my - m), m_CellUi.TransformPoint(new Vector3(-H, H, -H)), 0.0009f, link, eye);
                    m_CellUiLines.Seg(P(mx + m, my - m), m_CellUi.TransformPoint(new Vector3(H, H, -H)), 0.0009f, link, eye);
                }
            }
        }
    }
}
