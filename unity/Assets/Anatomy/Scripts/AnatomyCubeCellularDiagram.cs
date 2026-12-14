using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// A film's mechanism diagram (data/diagrams/SCHEMA.md, staged as &lt;film&gt;/diagram.json): the 2D textbook drawing of the
    /// pathway that stands beside the view at the molecules, like the Krebs cycle panel (owner, 0.2.54: "the electron transport
    /// chain has NO mechanism diagram at the side: add one, and for every mechanism"). x / y run 0..1 over a panel `aspect`
    /// times as high as it is wide; sizes are in panel widths (node h in panel heights). Every number and every lit arrow is
    /// a counter the film's own simulation answers (CellFilmSim.TryCounter). Pure data: no Unity objects.
    /// </summary>
    public sealed class CellMechDiagram
    {
        public sealed class Comp { public string Id = "", Label = "", Kind = "region", Align = "left"; public Vector4 Rect; public Vector2 LabelAt; public bool HasLabel; public Color Colour; }
        public sealed class Node
        {
            public string Id = "", Label = "", Kind = "metabolite", Counter, Align = "center", Sub, SubAlign = "center";
            public Vector2 At, Size, LabelAt, SubAt; public Color Colour = Color.white;
        }
        /// <summary>An edge between nodes, or (IsArrow) one of the free arrows (the respiratory chain's protons).</summary>
        public sealed class Edge
        {
            public string Id = "", Style = "main", Enzyme = "", Align = "center", Side = "", SideAlign = "center", Label = "";
            public string[] Light = None, LightBack = None; public bool Reversible, Unlit, IsArrow; public Vector2[] Path = new Vector2[0];
            public Vector2 LabelAt, SideAt;
        }
        public sealed class Readout { public string Label = "", Counter; public Vector2 At; }
        public sealed class Tally { public string Label = "", Counter; }
        public sealed class LegendItem { public string Style = "", Label = ""; }
        static readonly string[] None = new string[0];

        public string Film = "", Title = "", Subtitle = "";
        public float Aspect = 1f, NodeR = 0.034f, LitDecay = 1.2f;
        public readonly Dictionary<string, float> Font = new Dictionary<string, float>
        { { "title", 0.042f }, { "subtitle", 0.026f }, { "label", 0.032f }, { "box", 0.029f }, { "enzyme", 0.028f }, { "side", 0.024f }, { "count", 0.03f }, { "region", 0.026f }, { "tally", 0.026f } };
        public Color EdgeCol = Hex("#46536a"), EdgeLit = Color.white, EdgeLitBack = Hex("#5aa8ff"), EnzymeCol = Hex("#e8eef5"), SideCol = Hex("#9fb0c0"),
                     LabelCol = Hex("#e8eef5"), TitleCol = Color.white, ProtonCol = Hex("#ff7a7a"), ElectronCol = Hex("#ffd27a"), RegulationCol = Hex("#9fb0c0");
        public Comp[] Comps = new Comp[0]; public Node[] Nodes = new Node[0]; public Edge[] Edges = new Edge[0], Arrows = new Edge[0];
        public Readout Centre, Counter;
        public string TallyTitle = ""; public Vector4 TallyRect; public Tally[] Tallies = new Tally[0];
        public Vector2 LegendAt; public LegendItem[] Legend = new LegendItem[0];
        /// <summary>unlit[].lightOnCounter: counters that can still light an edge no reaction fires (glycolysis' transports).</summary>
        public readonly List<string> UnlitCounters = new List<string>();

        public float F(string k) => Font.TryGetValue(k, out var v) && v > 0f ? v : 0.03f;

        /// <summary>Every TryCounter key the diagram reads: node counts, edge and arrow lights, the centre, the headline, the tallies.</summary>
        public List<string> Keys()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal); var l = new List<string>();
            void K(string k) { if (!string.IsNullOrEmpty(k) && seen.Add(k)) l.Add(k); }
            foreach (var n in Nodes) K(n.Counter);
            foreach (var e in Edges) { foreach (var k in e.Light) K(k); foreach (var k in e.LightBack) K(k); }
            foreach (var a in Arrows) foreach (var k in a.Light) K(k);
            if (Centre != null) K(Centre.Counter); if (Counter != null) K(Counter.Counter);
            foreach (var t in Tallies) K(t.Counter);
            foreach (var k in UnlitCounters) K(k);
            return l;
        }

        /// <summary>"#rrggbb" or "#rrggbbaa".</summary>
        public static Color Hex(string s) => Hex(s, Color.white);
        public static Color Hex(string s, Color fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            s = s.TrimStart('#');
            if ((s.Length != 6 && s.Length != 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return fallback;
            if (s.Length == 6) v = (v << 8) | 0xFF;
            return new Color(((v >> 24) & 0xFF) / 255f, ((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f);
        }

        /// <summary>The film's diagram.json (bytes, or null: the film has none). A file that does not parse is reported and
        /// ignored: the film plays without its diagram.</summary>
        public static CellMechDiagram FromBytes(byte[] bytes, string film)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try { return Parse(System.Text.Encoding.UTF8.GetString(bytes)); }
            catch (Exception e) { Debug.LogWarning($"[Cellular] {film}/diagram.json not used: {e.Message}"); return null; }
        }

        static object G(object o, string k) => CellJson.Get(o, k);
        static string S(object o, string k) => CellJson.Str(G(o, k));
        static List<object> L(object o, string k) => G(o, k) as List<object> ?? new List<object>();
        static Vector2 V2(object o, Vector2 fallback) { var l = o as List<object>; return l != null && l.Count >= 2 ? new Vector2(CellJson.F(l[0]), CellJson.F(l[1])) : fallback; }
        static Vector4 V4(object o) { var l = o as List<object>; return l != null && l.Count >= 4 ? new Vector4(CellJson.F(l[0]), CellJson.F(l[1]), CellJson.F(l[2]), CellJson.F(l[3])) : Vector4.zero; }
        static string[] Strs(object o) { var l = o as List<object>; if (l == null || l.Count == 0) return None; var r = new string[l.Count]; for (int i = 0; i < r.Length; i++) r[i] = CellJson.Str(l[i]); return r; }
        static string Opt(object o, string k) => G(o, k) is string s && s.Length > 0 ? s : null;
        static Vector2[] Path(object o)
        {
            var l = o as List<object>; if (l == null) return new Vector2[0];
            var r = new List<Vector2>(l.Count);
            foreach (var p in l) { var v = V2(p, new Vector2(float.NaN, 0f)); if (!float.IsNaN(v.x) && (r.Count == 0 || (r[r.Count - 1] - v).sqrMagnitude > 1e-12f)) r.Add(v); }
            return r.ToArray();
        }

        public static CellMechDiagram Parse(string json)
        {
            var j = CellJson.Parse(json);
            if (S(j, "format") != "anatomy-cube mechanism diagram") throw new System.IO.InvalidDataException("not an 'anatomy-cube mechanism diagram' (format '" + S(j, "format") + "')");
            var d = new CellMechDiagram { Film = S(j, "film"), Title = S(j, "title"), Subtitle = S(j, "subtitle") };
            d.Aspect = G(j, "aspect") is double a && a > 0.2 && a < 4 ? (float)a : 1f;
            var st = G(j, "style");
            if (G(st, "nodeR") is double nr && nr > 0) d.NodeR = (float)nr;
            if (G(st, "font") is Dictionary<string, object> fonts) foreach (var kv in fonts) if (kv.Value is double fv && fv > 0) d.Font[kv.Key] = (float)fv;
            var c = G(st, "colours");
            d.EdgeCol = Hex(S(c, "edge"), d.EdgeCol); d.EdgeLit = Hex(S(c, "edgeLit"), d.EdgeLit); d.EdgeLitBack = Hex(S(c, "edgeLitBackward"), d.EdgeLitBack);
            d.EnzymeCol = Hex(S(c, "enzyme"), d.EnzymeCol); d.SideCol = Hex(S(c, "side"), d.SideCol); d.LabelCol = Hex(S(c, "label"), d.LabelCol); d.TitleCol = Hex(S(c, "title"), d.TitleCol);
            d.ProtonCol = Hex(S(c, "proton"), d.ProtonCol); d.ElectronCol = Hex(S(c, "electron"), d.ElectronCol); d.RegulationCol = Hex(S(c, "regulation"), d.RegulationCol);
            if (G(st, "litDecayPerSecond") is double ld && ld > 0) d.LitDecay = (float)ld;

            var comps = new List<Comp>();
            foreach (var o in L(j, "compartments"))
            {
                var k = new Comp { Id = S(o, "id"), Label = S(o, "label"), Kind = S(o, "kind"), Rect = V4(G(o, "rect")), Colour = Hex(S(o, "colour"), Hex("#0f2a33")) };
                k.HasLabel = G(o, "labelAt") != null && k.Label.Length > 0; k.LabelAt = V2(G(o, "labelAt"), Vector2.zero); k.Align = Opt(o, "labelAlign") ?? "left";
                comps.Add(k);
            }
            d.Comps = comps.ToArray();
            var nodes = new List<Node>();
            foreach (var o in L(j, "nodes"))
            {
                var n = new Node { Id = S(o, "id"), Label = S(o, "label"), Kind = S(o, "kind"), Counter = Opt(o, "counter"), Colour = Hex(S(o, "colour"), Color.white) };
                n.At = new Vector2(CellJson.F(G(o, "x")), CellJson.F(G(o, "y"))); n.Size = new Vector2(CellJson.F(G(o, "w")), CellJson.F(G(o, "h")));
                n.LabelAt = V2(G(o, "labelAt"), n.At); n.Align = Opt(o, "labelAlign") ?? "center";
                n.Sub = Opt(o, "sub"); n.SubAt = V2(G(o, "subAt"), n.At); n.SubAlign = Opt(o, "subAlign") ?? "center";
                nodes.Add(n);
            }
            d.Nodes = nodes.ToArray();
            var unlit = new HashSet<string>(StringComparer.Ordinal);
            foreach (var u in L(j, "unlit")) { string id = Opt(u, "edge") ?? Opt(u, "arrow"); if (id != null) unlit.Add(id); foreach (var k in Strs(G(u, "lightOnCounter"))) d.UnlitCounters.Add(k); }
            Edge E(object o, bool arrow)
            {
                var e = new Edge { Id = S(o, "id"), Style = Opt(o, "style") ?? (arrow ? "proton" : "main"), IsArrow = arrow, Path = Path(G(o, "path")), Light = Strs(G(o, "light")), LightBack = Strs(G(o, "lightBackward")) };
                e.Reversible = G(o, "reversible") is bool rv && rv;
                // "unlit" (no reaction the simulation fires): drawn dashed and dim. One with lightOnCounter still lights from that counter.
                e.Unlit = unlit.Contains(e.Id) || e.Light.Length + e.LightBack.Length == 0;
                e.Enzyme = S(o, "enzyme"); e.LabelAt = V2(G(o, "labelAt"), e.Path.Length > 0 ? e.Path[0] : Vector2.zero); e.Align = Opt(o, "labelAlign") ?? "center";
                e.Side = S(o, "side"); e.SideAt = V2(G(o, "sideAt"), e.LabelAt); e.SideAlign = Opt(o, "sideAlign") ?? "center";
                e.Label = S(o, "label");
                return e;
            }
            var edges = new List<Edge>(); foreach (var o in L(j, "edges")) edges.Add(E(o, false)); d.Edges = edges.ToArray();
            var arrows = new List<Edge>(); foreach (var o in L(j, "arrows")) arrows.Add(E(o, true)); d.Arrows = arrows.ToArray();
            Readout R(object o) => o == null ? null : new Readout { Label = S(o, "label"), Counter = Opt(o, "counter"), At = V2(G(o, "at"), new Vector2(0.5f, 0.5f)) };
            d.Centre = R(G(j, "centre")); d.Counter = R(G(j, "counter"));
            var ta = G(j, "tallies");
            if (ta != null)
            {
                d.TallyTitle = S(ta, "title"); d.TallyRect = V4(G(ta, "rect"));
                var ts = new List<Tally>(); foreach (var o in L(ta, "items")) ts.Add(new Tally { Label = S(o, "label"), Counter = Opt(o, "counter") }); d.Tallies = ts.ToArray();
            }
            var lg = G(j, "legend");
            if (lg != null)
            {
                d.LegendAt = V2(G(lg, "at"), new Vector2(0.05f, 0.95f));
                var li = new List<LegendItem>(); foreach (var o in L(lg, "items")) li.Add(new LegendItem { Style = S(o, "style"), Label = S(o, "label") }); d.Legend = li.ToArray();
            }
            return d;
        }
    }

    public sealed partial class CellularFilm
    {
        /// <summary>The film's mechanism diagram (diagram.json beside film.json), or null: no side diagram for this film.</summary>
        public CellMechDiagram Diagram;
    }

    public partial class AnatomyCubeSection
    {
        // ---- the side mechanism diagram (DIAGRAM on the hand menu) ---------------------------------------------------------
        // Where the Krebs cycle panel stands: right of the view, turned 30 degrees toward the viewer, its top level with the
        // view's, only while the molecules are in view. The callouts then all go left (as with the Krebs panel) and the
        // ASSETS / FACTS card already moves out beside it. The counter panel stays at the left: it carries what the diagram
        // does not (reactions per step forwards / backwards, ATP and NADH, the tracked molecule, the time scale).
        // Built once per film: one mesh (compartments, glow under the arrows, arrows, nodes, bars) and its TMP labels; per frame
        // only the arrows' colours change, and the counts are written when they change (read ten times a second).

        /// <summary>The side mechanism diagram at the molecules (hand menu: DIAGRAM; it also hides the Krebs cycle panel).</summary>
        public bool CellDiagramOn { get; private set; } = true;
        public void CellToggleDiagram() { CellDiagramOn = !CellDiagramOn; }
        /// <summary>Is a mechanism diagram standing beside the view now.</summary>
        public bool CellDiagramShown { get; private set; }
        /// <summary>This film draws its own diagram (it has one, and a simulation to drive it), and DIAGRAM is on.</summary>
        bool CellDiagramWanted => CellDiagramOn && m_Cell != null && m_Cell.Data && m_Cell.Diagram != null && m_Cell.Sim != null;
        /// <summary>Arrows lit since the panel was built (each time one of an arrow's counters went up).</summary>
        public int CellDiagramLights => m_CellDiag != null ? m_CellDiag.Lights : 0;

        sealed class CellDiagPanel
        {
            public CellularFilm Film; public CellMechDiagram D; public Transform Root, Glass; public float W, Hh; public float CountPoll; public bool Visible;
            public Mesh Mesh; public Vector3[] V; public Color32[] C;
            public Vector3[] HaloV; public bool[] HaloOn; public bool FillsInGlass;   // the glow strips' own vertices; an unlit glow (alpha 0) is folded to a point
            public CellMechDiagram.Edge[] Items;   // the edges, then the free arrows
            public int[] Start, Count, HaloStart, HaloCount; public Color32[] Dim, LitCol, BackCol; public float[] Lit, Shown; public bool[] Back;
            public double[][] Last, LastBack;
            public TextMeshPro[] Counts; public string[] CountKey; public long[] CountVal;
            public TextMeshPro CentreVal, CounterVal; public string CounterFmt = ""; public long CentreLast = long.MinValue, CounterLast = long.MinValue;
            public int[] BarStart; public long[] BarVal; public float[] BarCx; public float BarHalf, BarBottom, BarMax;
            public float Poll; public bool Primed; public int Lights, Texts, NodesBuilt, EdgesBuilt, ArrowsBuilt;
        }
        CellDiagPanel m_CellDiag; readonly Dictionary<CellularFilm, CellDiagPanel> m_CellDiags = new Dictionary<CellularFilm, CellDiagPanel>();
        /// <summary>The diagram's region fills drawn by its glass (one blended layer) - off only for the self-test's comparison.</summary>
        public static bool CellDiagGlassFill = true;
        int m_CellDiagShots;
        /// <summary>The self-test: the film's diagram panel is built again at its next frame (after CellDiagGlassFill changed).</summary>
        public void CellDiagRebuild()
        {
            if (m_CellDiag != null) { Destroy(m_CellDiag.Root.gameObject); if (m_CellDiag.Film != null) m_CellDiags.Remove(m_CellDiag.Film); m_CellDiag = null; }
        }
        Material m_CellDiagMat;

        /// <summary>Each frame, from CellUpdateUi: the film's diagram beside the view while its molecules are shown.</summary>
        void CellDrawDiagram(bool slabOn, float dt)
        {
            var film = m_Cell;
            if (m_CellDiag != null && m_CellDiag.Film != film) { m_CellDiag.Root.gameObject.SetActive(false); m_CellDiag = null; }
            bool want = slabOn && CellDiagramWanted;
            if (want && m_CellDiag == null && !m_CellDiags.TryGetValue(film, out m_CellDiag))
            {
                try { m_CellDiag = CellBuildDiagram(film); }
                catch (Exception e) { Debug.LogException(e); Debug.LogWarning("[Cellular] " + film.Id + ": its diagram could not be built; the film plays without it"); film.Diagram = null; m_CellDiag = null; }
                m_CellDiags[film] = m_CellDiag;
            }
            var p = m_CellDiag; CellDiagramShown = want && p != null;
            if (p == null) return;
            // (another film's diagram is deactivated at the switch; this one, once active, is only shown or hidden by its renderers)
            if (!p.Root.gameObject.activeSelf) { p.Root.gameObject.SetActive(true); CellDiagShow(p, CellDiagramShown); }
            else if (p.Visible != CellDiagramShown) CellDiagShow(p, CellDiagramShown);
            if (!CellDiagramShown)
            {
                // hidden: nothing is read; when it is shown again it starts from the counts as they are then (no burst of lights)
                p.Primed = false; for (int i = 0; i < p.Lit.Length; i++) p.Lit[i] = 0f;
                return;
            }
            CellDiagTick(p, Mathf.Min(dt, 0.05f));
        }

        /// <summary>(frame budget) Shown or hidden by its renderers: activating it laid out every text of it again (5-30 ms here).</summary>
        static void CellDiagShow(CellDiagPanel p, bool on)
        {
            p.Visible = on;
            foreach (var r in p.Root.GetComponentsInChildren<Renderer>(true)) r.enabled = on;
        }

        static bool CellDiagRose(CellFilmSim sim, string[] keys, double[] last, bool primed)
        {
            bool rose = false;
            for (int k = 0; k < keys.Length; k++)
                if (sim.TryCounter(keys[k], out double v)) { if (primed && v > last[k] + 1e-9) rose = true; last[k] = v; }
            return rose;
        }

        void CellDiagTick(CellDiagPanel p, float dt)
        {
            var sim = p.Film.Sim; var d = p.D;
            p.Poll -= dt;
            if (p.Poll <= 0f || !p.Primed)
            {
                p.Poll = 0.1f;   // ten times a second, as the Krebs panel's counter
                for (int i = 0; i < p.Items.Length; i++)
                {
                    var e = p.Items[i];
                    bool fwd = CellDiagRose(sim, e.Light, p.Last[i], p.Primed), back = CellDiagRose(sim, e.LightBack, p.LastBack[i], p.Primed);
                    if (fwd || back) { p.Lit[i] = 1f; p.Back[i] = back && !fwd; p.Lights++; }
                }
                p.CountPoll -= 0.1f; bool counts = p.CountPoll <= 0f || !p.Primed; if (counts) p.CountPoll = 0.25f;   // (frame budget: numbers 4 x a second)
                for (int k = 0; k < p.Counts.Length && counts; k++)
                {
                    var t = p.Counts[k]; if (t == null) continue;
                    bool ok = sim.TryCounter(p.CountKey[k], out double v); long n = ok ? (long)Math.Round(v) : long.MinValue + 1;
                    if (n == p.CountVal[k]) continue;
                    p.CountVal[k] = n; if (ok) CellSetText(t, "{0:0}", (float)n); else t.text = "-";
                }
                if (p.CentreVal != null && counts)
                {
                    bool ok = sim.TryCounter(d.Centre.Counter, out double v); long n = ok ? (long)Math.Round(v) : long.MinValue + 1;
                    if (n != p.CentreLast) { p.CentreLast = n; if (ok) CellSetText(p.CentreVal, "{0:0}", (float)n); else p.CentreVal.text = "-"; }
                }
                if (p.CounterVal != null && counts)
                {
                    bool ok = sim.TryCounter(d.Counter.Counter, out double v); long n = ok ? (long)Math.Round(v) : long.MinValue + 1;
                    if (n != p.CounterLast) { p.CounterLast = n; if (ok) CellSetText(p.CounterVal, p.CounterFmt, (float)n); else p.CounterVal.text = d.Counter.Label + "  -"; }
                }
                if (p.BarStart.Length > 0)
                {
                    bool changed = false; long mx = 4;   // bars scaled to the largest value, at least 4 (drawCyc)
                    for (int k = 0; k < p.BarStart.Length; k++)
                    {
                        long n = sim.TryCounter(d.Tallies[k].Counter, out double v) ? (long)Math.Round(v) : 0;
                        if (n != p.BarVal[k]) { p.BarVal[k] = n; changed = true; }
                        mx = Math.Max(mx, n);
                    }
                    if (changed)
                    {
                        for (int k = 0; k < p.BarStart.Length; k++)
                        {
                            float h = Mathf.Max(0.0008f, p.BarMax * Mathf.Max(0, p.BarVal[k]) / mx), x = p.BarCx[k]; int s = p.BarStart[k];
                            p.V[s] = new Vector3(x - p.BarHalf, p.BarBottom, -0.001f); p.V[s + 1] = new Vector3(x + p.BarHalf, p.BarBottom, -0.001f);
                            p.V[s + 2] = new Vector3(x + p.BarHalf, p.BarBottom + h, -0.001f); p.V[s + 3] = new Vector3(x - p.BarHalf, p.BarBottom + h, -0.001f);
                        }
                        p.Mesh.SetVertices(p.V);
                    }
                }
                p.Primed = true;
            }
            // A lit arrow turns white (blue when the step ran backwards) with a glow under it, and fades at litDecayPerSecond.
            bool dirty = false, moved = false;
            for (int i = 0; i < p.Items.Length; i++)
            {
                float l = p.Lit[i];
                if (l != p.Shown[i])
                {
                    var to = p.Back[i] ? p.BackCol[i] : p.LitCol[i];
                    var col = l <= 0f ? p.Dim[i] : Color32.Lerp(p.Dim[i], to, Mathf.Min(1f, l * 1.25f));
                    for (int v = p.Start[i], e = v + p.Count[i]; v < e; v++) p.C[v] = col;
                    var halo = to; halo.a = (byte)(255f * 0.35f * Mathf.Clamp01(l));
                    for (int v = p.HaloStart[i], e = v + p.HaloCount[i]; v < e; v++) p.C[v] = halo;
                    if (p.HaloOn[i] != halo.a > 0) { CellDiagHalo(p, i, halo.a > 0); moved = true; }
                    p.Shown[i] = l; dirty = true;
                }
                if (l > 0f) p.Lit[i] = Mathf.Max(0f, l - dt * d.LitDecay);
            }
            if (dirty) p.Mesh.SetColors(p.C);
            if (moved) p.Mesh.SetVertices(p.V);
        }

        /// <summary>An arrow's glow strip unfolded (lit) or folded to its first vertex (unlit: alpha 0, nothing to see).</summary>
        static void CellDiagHalo(CellDiagPanel p, int i, bool on)
        {
            p.HaloOn[i] = on; int s = p.HaloStart[i], e = s + p.HaloCount[i]; if (e <= s) return;
            for (int v = s; v < e; v++) p.V[v] = on ? p.HaloV[v] : p.HaloV[s];
        }

        // ---- building ----------------------------------------------------------------------------------------------------

        /// <summary>The panel's one mesh, in the panel's own metres (x right, y up), drawn in list order.</summary>
        sealed class CellDiagB
        {
            public readonly List<Vector3> V = new List<Vector3>(4096); public readonly List<Color32> C = new List<Color32>(4096); public readonly List<int> I = new List<int>(8192);
            readonly List<Vector2> m_Two = new List<Vector2>(2);
            int Add(Vector2 p, Color32 c) { V.Add(new Vector3(p.x, p.y, -0.001f)); C.Add(c); return V.Count - 1; }
            public void Tri(Vector2 a, Vector2 b, Vector2 c, Color32 col) { int k = Add(a, col); Add(b, col); Add(c, col); I.Add(k); I.Add(k + 1); I.Add(k + 2); }
            public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 col) { int k = Add(a, col); Add(b, col); Add(c, col); Add(d, col); I.Add(k); I.Add(k + 1); I.Add(k + 2); I.Add(k); I.Add(k + 2); I.Add(k + 3); }
            public void Fan(List<Vector2> poly, Vector2 centre, Color32 col)
            {
                int c0 = Add(centre, col), k = V.Count, n = poly.Count;
                foreach (var p in poly) Add(p, col);
                for (int i = 0; i < n; i++) { I.Add(c0); I.Add(k + i); I.Add(k + (i + 1) % n); }
            }
            public void Disc(Vector2 c, float r, Color32 col, int seg = 32)
            {
                int c0 = Add(c, col), k = V.Count;
                for (int i = 0; i < seg; i++) { float a = i * 2f * Mathf.PI / seg; Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, col); }
                for (int i = 0; i < seg; i++) { I.Add(c0); I.Add(k + i); I.Add(k + (i + 1) % seg); }
            }
            /// <summary>A line of width w along the points, mitred at the bends (no overlaps, so a translucent line stays even).</summary>
            public void Strip(List<Vector2> pts, float w, Color32 col, bool closed = false)
            {
                int n = pts.Count; if (n < 2) return; float h = w * 0.5f; int k0 = V.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = i > 0 ? pts[i - 1] : closed ? pts[n - 1] : pts[i], b = pts[i], c = i < n - 1 ? pts[i + 1] : closed ? pts[0] : pts[i];
                    Vector2 d0 = b - a, d1 = c - b;
                    if (d0.sqrMagnitude < 1e-14f) d0 = d1; if (d1.sqrMagnitude < 1e-14f) d1 = d0;
                    d0.Normalize(); d1.Normalize();
                    Vector2 t = d0 + d1; if (t.sqrMagnitude < 1e-8f) t = d1; t.Normalize();
                    Vector2 nrm = new Vector2(-t.y, t.x);
                    float m = Mathf.Max(0.5f, Vector2.Dot(nrm, new Vector2(-d1.y, d1.x)));
                    Add(b + nrm * (h / m), col); Add(b - nrm * (h / m), col);
                }
                int segs = closed ? n : n - 1;
                for (int i = 0; i < segs; i++) { int a = k0 + 2 * i, b = k0 + 2 * ((i + 1) % n); I.Add(a); I.Add(b); I.Add(a + 1); I.Add(a + 1); I.Add(b); I.Add(b + 1); }
            }
            public void Seg(Vector2 a, Vector2 b, float w, Color32 col) { m_Two.Clear(); m_Two.Add(a); m_Two.Add(b); Strip(m_Two, w, col); }
            /// <summary>Dashes along the points (dash, gap in metres), carried round the bends.</summary>
            public void Dashed(List<Vector2> pts, float w, Color32 col, float dash, float gap)
            {
                bool on = true; float left = dash;
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    Vector2 a = pts[i], dir = pts[i + 1] - a; float L = dir.magnitude; if (L < 1e-7f) continue; dir /= L;
                    float u = 0f;
                    while (u < L - 1e-7f)
                    {
                        float step = Mathf.Min(left, L - u);
                        if (on) Seg(a + dir * u, a + dir * (u + step), w, col);
                        u += step; left -= step;
                        if (left <= 1e-7f) { on = !on; left = on ? dash : gap; }
                    }
                }
            }
            public void Head(Vector2 tip, Vector2 dir, float len, float half, Color32 col)
            {
                var n = new Vector2(-dir.y, dir.x); Tri(tip, tip - dir * len + n * half, tip - dir * len - n * half, col);
            }
        }

        static void CellDiagTrim(List<Vector2> pts, float d, bool end)
        {
            while (pts.Count >= 2 && d > 0f)
            {
                int i = end ? pts.Count - 1 : 0, j = end ? pts.Count - 2 : 1;
                Vector2 b = pts[i], a = pts[j]; float L = (b - a).magnitude;
                if (L > d) { pts[i] = b + (a - b) / L * d; return; }
                d -= L; pts.RemoveAt(i);
            }
        }

        static void CellDiagRoundRect(List<Vector2> o, float x0, float y0, float x1, float y1, float r)
        {
            o.Clear(); r = Mathf.Max(0f, Mathf.Min(r, Mathf.Min((x1 - x0) * 0.5f, (y1 - y0) * 0.5f)));
            void Corner(float cx, float cy, float a0) { for (int i = 0; i <= 5; i++) { float a = (a0 + i * 18f) * Mathf.Deg2Rad; o.Add(new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r)); } }
            Corner(x1 - r, y1 - r, 0f); Corner(x0 + r, y1 - r, 90f); Corner(x0 + r, y0 + r, 180f); Corner(x1 - r, y0 + r, 270f);
        }

        CellDiagPanel CellBuildDiagram(CellularFilm film)
        {
            var d = film.Diagram; var p = new CellDiagPanel { Film = film, D = d };
            // 0.42 m wide like the Krebs panel (its labels about 13 mm high), at most 0.6 m tall: the tallest diagrams are narrower.
            float A = d.Aspect, W = Mathf.Min(0.42f, 0.6f / A), Hh = W * A; p.W = W; p.Hh = Hh;
            float H = CellHalf;
            var root = new GameObject("Cellular diagram " + film.Id).transform; root.SetParent(m_CellUi, false);
            root.localPosition = new Vector3(H + 0.51f, 0.28f - Hh * 0.5f, -H * 0.5f); root.localRotation = Quaternion.Euler(0f, 30f, 0f);
            p.Root = root;
            p.Glass = CellGlass(root, "diagram back", new Vector3(0, 0, 0.001f), new Vector2(W, Hh));
            // (frame budget, 18 Nov: the region fills are drawn by the glass itself, in the same pixel - Anatomy/DiagramGlass - and
            //  not as a second blended layer over most of the panel. Their rims, the arrows and the nodes stay in the drawing.)
            var glassMat = CellDiagGlassFill && d.Comps.Length <= 8 ? p.Glass.GetComponent<HoloPanel>()?.GlassMaterial : null;
            var fillShader = glassMat != null ? Resources.Load<Shader>("AnatomyDiagramGlass") : null;
            bool fillsInGlass = fillShader != null && fillShader.isSupported;
            var compRect = new Vector4[8]; var compCol = new Vector4[8]; var compShape = new Vector4[8]; int compN = 0;
            Vector2 U(Vector2 u) => new Vector2((u.x - 0.5f) * W, (0.5f - u.y) * Hh);   // file units (y down, 0..1 of the height) -> metres
            Vector2 UW(float x, float yWidths) => new Vector2((x - 0.5f) * W, Hh * 0.5f - yWidths * W);   // y in panel widths from the top
            var b = new CellDiagB(); var poly = new List<Vector2>(64); var line = new List<Vector2>(64);

            // 1. compartments: regions are filled rounded boxes with a rim, membranes a band
            foreach (var c in d.Comps)
            {
                Vector2 lo = U(new Vector2(c.Rect.x, c.Rect.w)), hi = U(new Vector2(c.Rect.z, c.Rect.y));
                bool memb = c.Kind == "membrane";
                var col = c.Colour; col.a = memb ? 0.55f : 0.9f;
                if (fillsInGlass)
                {
                    Color32 c32 = col;   // (the value a vertex colour would carry)
                    float rr = memb ? 0f : Mathf.Max(0f, Mathf.Min(0.025f * W, Mathf.Min((hi.x - lo.x) * 0.5f, (hi.y - lo.y) * 0.5f)));
                    compRect[compN] = new Vector4(Mathf.Min(lo.x, hi.x), Mathf.Min(lo.y, hi.y), Mathf.Max(lo.x, hi.x), Mathf.Max(lo.y, hi.y));
                    compCol[compN] = new Vector4(c32.r / 255f, c32.g / 255f, c32.b / 255f, c32.a / 255f); compShape[compN] = new Vector4(rr, 0, 0, 0); compN++;
                }
                if (memb) { if (!fillsInGlass) b.Quad(lo, new Vector2(hi.x, lo.y), hi, new Vector2(lo.x, hi.y), col); }
                else
                {
                    CellDiagRoundRect(poly, lo.x, lo.y, hi.x, hi.y, 0.025f * W);
                    if (!fillsInGlass) b.Fan(poly, (lo + hi) * 0.5f, col);
                    b.Strip(poly, 0.0025f * W, CellMechDiagram.Hex("#2c4250"), true);
                }
            }

            if (fillsInGlass)
            {
                int q = glassMat.renderQueue; glassMat.shader = fillShader; glassMat.renderQueue = q;   // (a new shader resets the queue: the glass must stay under the drawing)
                glassMat.SetVectorArray("_CompRect", compRect); glassMat.SetVectorArray("_CompCol", compCol); glassMat.SetVectorArray("_CompShape", compShape);
                glassMat.SetFloat("_CompN", compN); glassMat.SetVector("_PanelSize", new Vector4(W, Hh, 0, 0));
            }
            p.FillsInGlass = fillsInGlass;

            // 2. the arrows: glow first (under everything that lights), then the lines and their heads
            var items = new List<CellMechDiagram.Edge>(d.Edges); items.AddRange(d.Arrows);
            int n = items.Count; p.Items = items.ToArray();
            p.Start = new int[n]; p.Count = new int[n]; p.HaloStart = new int[n]; p.HaloCount = new int[n];
            p.Dim = new Color32[n]; p.LitCol = new Color32[n]; p.BackCol = new Color32[n]; p.Lit = new float[n]; p.Shown = new float[n]; p.Back = new bool[n];
            p.Last = new double[n][]; p.LastBack = new double[n][];
            float Width(string s) => 1.3f * W * (s == "transport" ? 0.006f : s == "electron" ? 0.0079f : s == "side" ? 0.0042f : s == "regulation" ? 0.0037f : s == "inhibition" ? 0.0042f : s == "proton" ? 0.0046f : 0.0074f);
            Color Dim(CellMechDiagram.Edge e)
            {
                Color c = e.IsArrow ? (e.Style == "electron" ? d.ElectronCol : d.ProtonCol)
                        : e.Style == "electron" ? d.ElectronCol : e.Style == "regulation" ? d.RegulationCol : e.Style == "inhibition" ? CellMechDiagram.Hex("#ff8a8a")
                        : e.Style == "side" ? d.EdgeCol * 0.85f : d.EdgeCol;
                if (e.Unlit) c *= 0.75f;
                c.a = 1f; return c;
            }
            void PathOf(CellMechDiagram.Edge e, List<Vector2> into) { into.Clear(); foreach (var q in e.Path) into.Add(U(q)); }
            for (int i = 0; i < n; i++)
            {
                var e = items[i];
                p.Last[i] = new double[e.Light.Length]; p.LastBack[i] = new double[e.LightBack.Length];
                p.LitCol[i] = d.EdgeLit; p.BackCol[i] = d.EdgeLitBack;
                p.HaloStart[i] = b.V.Count;
                if (e.Path.Length >= 2 && e.Light.Length + e.LightBack.Length > 0) { PathOf(e, line); b.Strip(line, Width(e.Style) * 2.8f, new Color32(255, 255, 255, 0)); }
                p.HaloCount[i] = b.V.Count - p.HaloStart[i];
            }
            for (int i = 0; i < n; i++)
            {
                var e = items[i]; p.Start[i] = b.V.Count;
                if (e.Path.Length >= 2)
                {
                    if (e.IsArrow) p.ArrowsBuilt++; else p.EdgesBuilt++;
                    PathOf(e, line);
                    Color32 col = Dim(e); p.Dim[i] = col;
                    float w = Width(e.Style), small = e.Style == "side" || e.Style == "regulation" ? 0.8f : 1f;
                    float hl = 0.024f * W * small, hw = 0.011f * W * small;
                    Vector2 end = line[line.Count - 1], endDir = (end - line[line.Count - 2]).normalized;
                    Vector2 st = line[0], stDir = (st - line[1]).normalized;
                    bool bar = e.Style == "inhibition", headStart = e.Reversible && e.Style != "regulation" && !e.IsArrow;
                    if (!bar) CellDiagTrim(line, hl * 0.8f, true);
                    if (headStart) CellDiagTrim(line, hl * 0.6f, false);
                    if (e.Unlit || e.Style == "regulation") b.Dashed(line, w, col, 0.014f * W, 0.009f * W); else b.Strip(line, w, col);
                    if (bar) { var nn = new Vector2(-endDir.y, endDir.x) * (0.015f * W); b.Seg(end - nn, end + nn, 0.0055f * W, col); }
                    else b.Head(end, endDir, hl, hw, col);
                    if (headStart) b.Head(st, stDir, hl * 0.7f, hw * 0.7f, col);
                }
                p.Count[i] = b.V.Count - p.Start[i];
            }

            // 3. the nodes: a metabolite is a disc with its count inside; a complex, carrier or regulator a rounded box
            float r = d.NodeR * W;
            foreach (var nd in d.Nodes)
            {
                p.NodesBuilt++;
                var c = U(nd.At);
                if (nd.Kind == "metabolite") b.Disc(c, r, nd.Colour);
                else if (nd.Kind != "compartment")
                {
                    float w = Mathf.Max(nd.Size.x * W, 0.01f), h = Mathf.Max(nd.Size.y * Hh, 0.01f);
                    CellDiagRoundRect(poly, c.x - w * 0.5f, c.y - h * 0.5f, c.x + w * 0.5f, c.y + h * 0.5f, 0.012f * W);
                    b.Fan(poly, c, nd.Colour); b.Strip(poly, 0.002f * W, new Color(1f, 1f, 1f, 0.33f), true);
                }
            }

            // 4. the legend's line samples and the tallies' bars (their heights are set from the counters)
            var legendText = new List<(Vector2 at, string text, Color col)>();
            if (d.Legend.Length > 0)
            {
                float x = d.LegendAt.x, y = d.LegendAt.y;
                foreach (var it in d.Legend)
                {
                    Color col = it.Style == "electron" ? d.ElectronCol : it.Style == "proton" ? d.ProtonCol : d.EdgeCol;
                    b.Seg(U(new Vector2(x, y)), U(new Vector2(x + 0.05f, y)), 0.0055f * W, col);
                    legendText.Add((new Vector2(x + 0.06f, y), it.Label, col));
                    x += 0.08f + it.Label.Length * d.F("side") * 0.56f;   // (the data tool's own width estimate, so the items sit where it checked them)
                }
            }
            p.BarStart = new int[d.Tallies.Length]; p.BarVal = new long[d.Tallies.Length]; p.BarCx = new float[d.Tallies.Length];
            if (d.Tallies.Length > 0)
            {
                Vector4 tr = d.TallyRect; int k = d.Tallies.Length;
                float x0 = (tr.x - 0.5f) * W, x1 = (tr.z - 0.5f) * W;
                p.BarBottom = U(new Vector2(0f, tr.w)).y + 0.03f * W;                      // (y1 - 0.03 panel widths, as the preview draws it)
                p.BarMax = Mathf.Max(0.005f, (tr.w - tr.y) * Hh - 0.07f * W);
                p.BarHalf = (x1 - x0) / k * 0.3f;
                var teal = CellMechDiagram.Hex("#5fd3c4");
                for (int i = 0; i < k; i++)
                {
                    p.BarCx[i] = x0 + (x1 - x0) * (i + 0.5f) / k; p.BarVal[i] = -1; p.BarStart[i] = b.V.Count;
                    var bl = new Vector2(p.BarCx[i] - p.BarHalf, p.BarBottom); var br = new Vector2(p.BarCx[i] + p.BarHalf, p.BarBottom);
                    b.Quad(bl, br, br + Vector2.up * 0.0008f, bl + Vector2.up * 0.0008f, teal);
                }
            }

            var go = new GameObject("diagram drawing"); go.transform.SetParent(root, false);
            var mesh = new Mesh { name = "Cellular diagram " + film.Id };
            if (b.V.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            p.V = b.V.ToArray(); p.C = b.C.ToArray();
            // (frame budget: an arrow's glow is drawn at alpha 0 until the arrow lights - a strip 2.8 x the line's width along every
            //  arrow, rasterised and blended for nothing. It is folded to a point while it is unlit, and unfolded when it lights.)
            p.HaloV = (Vector3[])p.V.Clone(); p.HaloOn = new bool[n];
            for (int i = 0; i < n; i++) CellDiagHalo(p, i, false);
            mesh.SetVertices(p.V); mesh.SetColors(p.C); mesh.SetTriangles(b.I, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(W, Hh, 0.02f));
            mesh.MarkDynamic();
            p.Mesh = mesh;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (m_CellDiagMat == null) m_CellDiagMat = new Material(Shader.Find("Sprites/Default")) { name = "Cellular diagram", renderQueue = 2990 };   // after the glass (2985), before the text
            mr.sharedMaterial = m_CellDiagMat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            // 5. every label at its place, through the factory (TextGlyphs maps what LiberationSans lacks)
            TextMeshPro T(string s, Vector2 m, float size, string align, Color col, FontStyles style = FontStyles.Normal)
            {
                var al = align == "left" ? TextAlignmentOptions.Left : align == "right" ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
                var t = HoloFactory.Label(root, s, new Vector3(m.x, m.y, -0.002f), size * W, col, al);
                t.gameObject.name = "diagram text"; t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow; t.richText = true;
                if (style != FontStyles.Normal) t.fontStyle = style;
                p.Texts++;
                return t;
            }
            foreach (var c in d.Comps)
                if (c.HasLabel) T(c.Label, U(c.LabelAt), d.F("region"), c.Align, c.Kind == "membrane" ? CellMechDiagram.Hex("#e8d48a") : CellMechDiagram.Hex("#8fb3c0"), FontStyles.Italic);
            T(d.Title, UW(0.04f, 0.035f), d.F("title"), "left", d.TitleCol, FontStyles.Bold);
            if (d.Subtitle.Length > 0 && d.Title.Length * d.F("title") * 0.56f * 1.1f + d.Subtitle.Length * d.F("subtitle") * 0.9f * 0.56f < 0.9f)
                T(d.Subtitle, UW(0.96f, 0.035f), d.F("subtitle") * 0.9f, "right", CellMechDiagram.Hex("#8899aa"));
            foreach (var e in items)
            {
                if (e.Enzyme.Length > 0) T(e.Enzyme, U(e.LabelAt), d.F("enzyme"), e.Align, d.EnzymeCol, FontStyles.Bold);
                if (e.Side.Length > 0) T(e.Side, U(e.SideAt), d.F("side"), e.SideAlign, d.SideCol);
                if (e.IsArrow && e.Label.Length > 0) T(e.Label, U(e.LabelAt), d.F("side"), e.Align, Dim(e));
            }
            p.Counts = new TextMeshPro[d.Nodes.Length]; p.CountKey = new string[d.Nodes.Length]; p.CountVal = new long[d.Nodes.Length];
            for (int i = 0; i < d.Nodes.Length; i++)
            {
                var nd = d.Nodes[i];
                bool box = nd.Kind != "metabolite" && nd.Kind != "compartment", inside = box && (nd.LabelAt - nd.At).sqrMagnitude < 1e-8f;
                if (nd.Label.Length > 0)
                {
                    if (nd.Kind == "compartment") T(nd.Label, U(nd.LabelAt), d.F("label") * 0.9f, nd.Align, CellMechDiagram.Hex("#c8d3de"), FontStyles.Italic);
                    else if (inside) T(nd.Label, U(nd.LabelAt), d.F("box"), "center", Color.black, FontStyles.Bold);
                    else T(nd.Label, U(nd.LabelAt), d.F("label"), nd.Align, d.LabelCol);
                }
                if (nd.Sub != null) T(nd.Sub, U(nd.SubAt), d.F("side"), nd.SubAlign, d.SideCol);
                if (nd.Kind == "metabolite" && nd.Counter != null)
                {
                    // the count inside its disc: black on the molecule's colour, shrunk only when it would not fit
                    var t = T("", U(nd.At), d.F("count"), "center", Color.black, FontStyles.Bold);
                    t.rectTransform.sizeDelta = new Vector2(2f * r * 0.9f, 2f * r) / 0.01f;
                    t.enableAutoSizing = true; t.fontSizeMax = d.F("count") * W * 1000f; t.fontSizeMin = t.fontSizeMax * 0.5f;
                    p.Counts[i] = t; p.CountKey[i] = nd.Counter; p.CountVal[i] = long.MinValue;
                }
            }
            if (d.Centre != null)
            {
                var at = d.Centre.At;
                T(d.Centre.Label, U(at) + new Vector2(0f, 0.022f * W), 0.028f, "center", Color.white);
                if (d.Centre.Counter != null) p.CentreVal = T("", U(at) - new Vector2(0f, 0.02f * W), 0.042f, "center", CellMechDiagram.Hex("#5fd3c4"), FontStyles.Bold);
            }
            if (d.Counter != null && d.Counter.Counter != null)
            {
                p.CounterFmt = d.Counter.Label.Replace("{", "(").Replace("}", ")") + "  {0:0}";
                p.CounterVal = T(d.Counter.Label, U(d.Counter.At), 0.032f, "left", CellMechDiagram.Hex("#5fd3c4"), FontStyles.Bold);
            }
            if (d.Tallies.Length > 0)
            {
                Vector4 tr = d.TallyRect;
                if (d.TallyTitle.Length > 0) T(d.TallyTitle, U(new Vector2((tr.x + tr.z) * 0.5f, tr.y)) - new Vector2(0f, 0.012f * W), d.F("tally"), "center", CellMechDiagram.Hex("#9fb0c0"));
                for (int i = 0; i < d.Tallies.Length; i++) T(d.Tallies[i].Label, new Vector2(p.BarCx[i], U(new Vector2(0f, tr.w)).y + 0.012f * W), d.F("tally") * 0.9f, "center", CellMechDiagram.Hex("#e8eef5"));
            }
            foreach (var (at, text, col) in legendText) T(text, U(at), d.F("side"), "left", CellMechDiagram.Hex("#c8d3de"));

            Debug.Log($"[Cellular] {film.Id}: mechanism diagram '{d.Title}' built: {p.NodesBuilt} nodes, {p.EdgesBuilt} edges, {p.ArrowsBuilt} arrows, {p.Texts} labels, {mesh.vertexCount} vertices, {W * 100f:F0} x {Hh * 100f:F0} cm");
            return p;
        }

        // ---- projected outlines (the self-test's overlap check) --------------------------------------------------------------

        /// <summary>The convex outline of points as a camera sees them (viewport units); points behind it are left out.</summary>
        static List<Vector2> CellScreenHull(Camera cam, IEnumerable<Vector3> world)
        {
            var pts = new List<Vector2>();
            foreach (var w in world) { var v = cam.WorldToViewportPoint(w); if (v.z > 0.01f) pts.Add(new Vector2(v.x, v.y)); }
            pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            if (pts.Count < 3) return pts;
            float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            var h = new List<Vector2>(pts.Count * 2);
            for (int i = 0; i < pts.Count; i++) { while (h.Count >= 2 && Cross(h[h.Count - 2], h[h.Count - 1], pts[i]) <= 0f) h.RemoveAt(h.Count - 1); h.Add(pts[i]); }
            for (int i = pts.Count - 2, lo = h.Count + 1; i >= 0; i--) { while (h.Count >= lo && Cross(h[h.Count - 2], h[h.Count - 1], pts[i]) <= 0f) h.RemoveAt(h.Count - 1); h.Add(pts[i]); }
            h.RemoveAt(h.Count - 1);
            return h;
        }

        /// <summary>How far apart two convex outlines are along their best separating axis (viewport units; 0 or less: they
        /// overlap). An outline with fewer than three points (not in front of the camera) is never in the way.</summary>
        static float CellHullGap(List<Vector2> a, List<Vector2> b)
        {
            if (a.Count < 3 || b.Count < 3) return float.MaxValue;
            float best = float.MinValue;
            foreach (var poly in new[] { a, b })
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector2 e = poly[(i + 1) % poly.Count] - poly[i]; if (e.sqrMagnitude < 1e-14f) continue;
                    Vector2 ax = new Vector2(-e.y, e.x).normalized;
                    float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
                    foreach (var q in a) { float d = Vector2.Dot(q, ax); a0 = Mathf.Min(a0, d); a1 = Mathf.Max(a1, d); }
                    foreach (var q in b) { float d = Vector2.Dot(q, ax); b0 = Mathf.Min(b0, d); b1 = Mathf.Max(b1, d); }
                    best = Mathf.Max(best, Mathf.Max(b0 - a1, a0 - b1));
                }
            return best;
        }

        /// <summary>The four corners of a HoloFactory glass quad (the "Glass" child of a CellGlass), or of a TMP label's text.</summary>
        static Vector3[] CellQuadCorners(Transform quad) => new[] { quad.TransformPoint(-0.5f, -0.5f, 0f), quad.TransformPoint(0.5f, -0.5f, 0f), quad.TransformPoint(0.5f, 0.5f, 0f), quad.TransformPoint(-0.5f, 0.5f, 0f) };
        static Vector3[] CellTextCorners(TextMeshPro t)
        {
            var b = t.textBounds; var tr = t.transform;
            return new[] { tr.TransformPoint(new Vector3(b.min.x, b.min.y, 0f)), tr.TransformPoint(new Vector3(b.max.x, b.min.y, 0f)), tr.TransformPoint(new Vector3(b.max.x, b.max.y, 0f)), tr.TransformPoint(new Vector3(b.min.x, b.max.y, 0f)) };
        }
    }
}
