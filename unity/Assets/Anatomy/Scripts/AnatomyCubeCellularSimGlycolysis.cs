using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The glycolysis film's own simulation: a port of pathways/glycolysis/site/app.html (v7) lines 249-330 (simStep, start,
    /// finish, drawSim, drawCyc), same rules, same numbers, same two time scales. The box is the cytosol between the sarcolemma
    /// (y = 310 nm) and the outer mitochondrial membrane (r = 250 nm), mitochondrion frame, nm.
    ///
    ///  - 1 microsecond of real time per second: every molecule is a random walk with D = 2.22e-10 m2/s (ATP in solution at
    ///    37 °C, Hubley et al. 1996, x 0.5 inside muscle cells, Kushmerick and Podolsky 1969: data/films-port/SYNC.md section 8 (1); the
    ///    page's 3.3e-10 was a 25 °C water value), reflected at the box walls. No reactions run.
    ///  - 1 millisecond per second: an enzyme turns over when its substrate happens to be free, at its turnover (200 /s, triose
    ///    phosphate isomerase 5,800 /s) x n / (n + 3); the seven near-equilibrium steps also run backwards at K_REV = 0.5 of the
    ///    forward constant (the page calls this illustrative). GLUT4 brings glucose in (300 /s while fewer than 8 are free),
    ///    free pyruvate goes to the mitochondrion (VDAC, then MPC) and free lactate leaves through MCT1 at 0.3 per film second
    ///    each. The drift is drawn slowed and smooth (14 nm per film second), as on the page, and the level line says so.
    ///
    /// What the page has and this does not: the reaction flash bubbles (the page makes a new Mesh per reaction; film.json has no
    /// draw for them), the colour of a reaction text (tracked = cyan) and the fate line of the tracked molecule (kept, not shown
    /// on the page either). Everything else is driven: see Init for the draws.
    /// </summary>
    public sealed class CellFilmSimGlycolysis : CellFilmSim
    {
        /// <summary>The film's parsed film.json (for lod.budget.suggestedCaps). The loader does not keep it yet: set this before
        /// CellularFilm.Load, or (once CellularFilm has `public object Json;` and LoadFilm says `Json = j;`) read film.Json in Init.
        /// Null: the page's own limits only (CAP = 40 slots per kind).</summary>
        public static object FilmJson;
        /// <summary>true: no molecule kind grows past its slot cap (lod.budget.suggestedCaps: 2 x the most seen at the narration
        /// keys), by the page's own rule (a reaction that would make more of a kind that is full does not start). false: page only.</summary>
        public static bool UseSlotCaps = false;   // (off: the page's own limits, so the counters are the page's chemistry; the caps cut NADH by 41 % in glycolysis)
        /// <summary>The random seed: 9, as the page's r5 (fixed; only the offline numeric check runs other seeds).</summary>
        public static int Seed = 9;
        /// <summary>The page's r5 = rng(9) has produced this many numbers when its scene layout (230-232: the enzymes, their turns,
        /// the grey crowd) is done and the first molecule is made (252). Measured: sims/keys/probe.mjs, 1,376 draws by the end of
        /// the build, less the 588 the molecules and the outside glucose take here. With seed 9 the run is the page's own.</summary>
        public const int PageRngDrawsBeforeMolecules = 788;

        // ---- the page's numbers (app.html line given) ---------------------------------------------------------------------
        // All in doubles, as the page computes (JavaScript numbers): a float rounding moves a borderline test (a molecule at its
        // goal, a reflection, a probability) and the run leaves the page's own from there.
        const double RO = 250, RI = 232, SY = 310, MT = 5;                           // 198: outer / inner membrane radius, sarcolemma mid-plane, membrane thickness
        const double BX0 = -60, BX1 = 60, BZ0 = -60, BZ1 = 60;                       // 209: the cytosol box
        const double YH = SY - MT / 2;                                               // 209
        static double Ylo(double x) => Math.Sqrt(RO * RO - x * x) + MT / 2;          // 209: the outer membrane under the box
        const int NT = 13, ATPT = 12, CAP = 40;                                      // 237: 12 intermediates + ATP; 40 slots per kind
        const int EXT = 12; const double EXH = 40;                                   // 254: glucose outside the cell, in a 40 nm layer
        const double D_NM2_PER_S = 2.22e8;                                           // 262 (the page: 3.3e8; sourced 37 °C value, SYNC.md section 8 (1); sim-keys.json regenerated with it)
        const double K_REV = 0.5, K_TRANSPORT = 300, K_EXPORT = 0.3;                 // 263-264
        const double DriftNmPerSecond = 14;                                          // 273

        static readonly string[] Order = { "hk", "gpi", "pfk", "ald", "tpi", "gapdh", "pgk", "pgam", "eno", "pk", "ldh" };   // 213
        static readonly string[] EnzName = { "hexokinase 2", "glucose-6-phosphate isomerase", "phosphofructokinase, muscle", "aldolase A", "triose phosphate isomerase",
            "glyceraldehyde-3-phosphate DH", "phosphoglycerate kinase 1", "phosphoglycerate mutase", "enolase 3 (beta-enolase)", "pyruvate kinase M1", "lactate dehydrogenase A" };   // 215-216
        static readonly double[] Kcat = { 200, 200, 200, 200, 5800, 200, 200, 200, 200, 200, 200 };                                   // 215-216 (turnover used, /s)
        static readonly string[] EnzShort = { "HK", "GPI", "PFK", "ALD", "TPI", "GAPDH", "PGK", "PGAM", "ENO", "PK", "LDH" };          // 312
        // 218-219 (Reactome R-HSA-70171): substrate kinds -> product kinds; rev = runs close to equilibrium; co / cor = released
        // forwards / backwards (product bead kinds below: 0 ATP, 1 ADP, 2 NADH, 3 NAD+)
        static readonly int[][] RxS = { new[] { 0 }, new[] { 1 }, new[] { 2 }, new[] { 3 }, new[] { 4 }, new[] { 5 }, new[] { 6 }, new[] { 7 }, new[] { 8 }, new[] { 9 }, new[] { 10 } };
        static readonly int[][] RxP = { new[] { 1 }, new[] { 2 }, new[] { 3 }, new[] { 5, 4 }, new[] { 5 }, new[] { 6 }, new[] { 7 }, new[] { 8 }, new[] { 9 }, new[] { 10 }, new[] { 11 } };
        static readonly bool[] Rev = { false, true, false, true, true, true, true, true, true, false, true };
        static readonly int[][] Co = { new[] { 1 }, new int[0], new[] { 1 }, new int[0], new int[0], new[] { 2 }, new[] { 0 }, new int[0], new int[0], new[] { 0 }, new[] { 3 } };
        static readonly int[][] Cor = { new int[0], new int[0], new int[0], new int[0], new int[0], new[] { 3 }, new[] { 1 }, new int[0], new int[0], new int[0], new[] { 2 } };
        static readonly string[] Met = { "glucose", "glucose-6-phosphate", "fructose-6-phosphate", "fructose-1,6-bisphosphate", "dihydroxyacetone phosphate", "glyceraldehyde-3-phosphate",
            "1,3-bisphosphoglycerate", "3-phosphoglycerate", "2-phosphoglycerate", "phosphoenolpyruvate", "pyruvate", "L-lactate", "ATP" };   // 220
        static readonly string[] Short = { "Glc", "G6P", "F6P", "F1,6BP", "DHAP", "GA3P", "1,3BPG", "3PG", "2PG", "PEP", "Pyr", "Lac" };   // 221
        // product beads (247-248, in the page's order): ATP, ADP, NADH, NAD+, pyruvate on its way in, lactate on its way out, glucose coming in
        const int P_ATP = 0, P_ADP = 1, P_NAI = 2, P_NAD = 3, P_PYR = 4, P_LAC = 5, P_BGC = 6, NP = 7;
        static readonly string[] ProdKey = { "met:ATP", "met:ADP", "met:NAI", "met:NAD", "met:PYR", "met:2OP", "met:BGC" };
        static readonly string[] CoName = { "ATP", "ADP", "NADH", "NAD+" };          // 298

        sealed class Mol { public int T, Enz, Dir; public CellV3 P, G; public bool HasG, Lead, Dead; public Quaternion Q; public double Bound; public CellHeld H; }   // (H: what is drawn, CellShow)
        sealed class Prod { public int C; public CellV3 P; public readonly CellV3[] Path = new CellV3[4]; public int PathI, PathN; public double Life; public Quaternion Q; public bool Glucose; public CellHeld H; }
        struct Enzyme { public int K; public CellV3 Pos; public double Busy; }
        struct Ext { public CellV3 P, G; public bool HasG; public Quaternion Q; public CellHeld H; }
        sealed class Callout { public CellularFilm.Label L; public float Until; }

        CellularFilm m_Film; CellRng m_Rng; bool m_Us = true; float m_Clock;
        readonly List<Mol> m_Mols = new List<Mol>(128); readonly Stack<Mol> m_MolPool = new Stack<Mol>();
        readonly List<Prod> m_Prod = new List<Prod>(64); readonly Stack<Prod> m_ProdPool = new Stack<Prod>();
        Enzyme[] m_Enz; Ext[] m_Ext; CellV3[] m_Glut4, m_Mct1, m_Vdac, m_Mpc;
        CellularFilm.Draw[] m_MolDraw = new CellularFilm.Draw[NT], m_ProdDraw = new CellularFilm.Draw[NP]; CellularFilm.Draw m_ExtDraw, m_TrackDraw;
        readonly int[] m_DrawCap = new int[NT], m_ProdCap = new int[NP], m_SimCap = new int[NT];
        readonly int[] m_Fr = new int[NT], m_Tot = new int[NT], m_Pend = new int[NT], m_Cnt = new int[NT], m_PCnt = new int[NP], m_PageCnt = new int[NT];
        string[] m_TextF, m_TextB;

        // the page's counters (259): reactions, ATP made - used, NADH made - used, pyruvate to the mitochondrion, lactate out,
        // glucose in, glucose on its way in; forwards / backwards per step; the step that just ran (313: lit 1 / 1.2 s)
        public int Events, Atp, Nadh, Mito, Lac, Glc, Pend;
        public readonly int[] Fwd = new int[11], Back = new int[11];
        readonly float[] m_EdgeT = new float[11]; readonly int[] m_EdgeDir = new int[11];

        // the tracked molecule (315): a molecule, or the bead it became on its way out
        Mol m_TrkM; Prod m_TrkQ; int m_TrkNext; public int TrackSteps, TrackDone; public string TrackFate = "";
        static readonly string[] Fates = { "", "entered the mitochondrion", "left the cell as lactate" };
        readonly Vector3[] m_Trail = new Vector3[90]; int m_TrailN;
        CellularFilm.Label m_TrackLabel; CellularFilm.LineSet m_TrailLine; static Vector3[][] s_TrailPts;
        readonly Callout[] m_Ev = new Callout[3];

        readonly StringBuilder m_Sb = new StringBuilder(640); string m_Counter = ""; float m_CycAcc = 1f;
        public override string CounterText { get { if (m_CounterStrVer != m_CounterVer) { m_CounterStrVer = m_CounterVer; m_Counter = m_Sb.ToString(); } return m_Counter; } }
        /// <summary>(the panel copies these characters: no string made twice a second - see CellFilmSimGeneric.CounterSb)</summary>
        public override StringBuilder CounterSb => m_CounterVer > 0 ? m_Sb : null;
        public override int CounterVersion => m_CounterVer;
        int m_CounterVer, m_CounterStrVer;
        public string Error = "";

        public override void Init(CellularFilm film)
        {
            m_Film = film; m_Rng = new CellRng(Seed); for (int i = 0; i < PageRngDrawsBeforeMolecules; i++) m_Rng.Next();   // the page's r5 = rng(9), past the layout's draws
            // The draws, by what they are (pickKey) in page order: the 13 molecule kinds (246), the 7 product beads (248), the
            // glucose outside (255: the second draw of met:0), the tracked-molecule bubble (316: the slab's one bubble draw).
            int seen0 = 0;
            foreach (var d in film.Draws)
            {
                if (d.Fade != film.SlabLevel) continue;
                if (d.PickKey == "met:0") { if (seen0++ == 0) m_MolDraw[0] = d; else m_ExtDraw = d; continue; }
                if (d.PickKey != null && d.PickKey.StartsWith("met:", StringComparison.Ordinal))
                {
                    if (int.TryParse(d.PickKey.Substring(4), out int t) && t > 0 && t < NT) m_MolDraw[t] = d;
                    else for (int k = 0; k < NP; k++) if (d.PickKey == ProdKey[k]) m_ProdDraw[k] = d;
                    continue;
                }
                if (d.Bubble && m_TrackDraw == null) m_TrackDraw = d;
            }
            for (int t = 0; t < NT; t++) if (m_MolDraw[t] == null) Error += " no draw met:" + t;
            for (int k = 0; k < NP; k++) if (m_ProdDraw[k] == null) Error += " no draw " + ProdKey[k];
            if (m_ExtDraw == null || m_TrackDraw == null) Error += " no outside-glucose or tracker draw";
            // Enzymes (230-231: ORDER x copies, in that order) and carriers (229), where the film placed them.
            var enz = new List<Enzyme>();
            for (int k = 0; k < Order.Length; k++) { var d = ByPick(Order[k]); if (d == null) { Error += " no enzyme " + Order[k]; continue; } for (int c = 0; c < d.Count; c++) enz.Add(new Enzyme { K = k, Pos = CellV3.From(d.Local[c].GetColumn(3)) }); }
            m_Enz = enz.ToArray();
            m_Glut4 = Places("glut4", 0); m_Mct1 = Places("mct1", 0); m_Vdac = Places("vdac", RO); m_Mpc = Places("mpc", RI);
            if (Error.Length > 0) { Debug.LogWarning("[Cellular] glycolysis simulation off:" + Error); return; }

            // Slot caps: what is drawn, and how far a kind may grow (the page: 40 slots, a reaction does not start when a product
            // kind already has 38).
            var caps = CellJson.Get(CellJson.Get(CellJson.Get(FilmJson, "lod"), "budget"), "suggestedCaps");
            int Cap(CellularFilm.Draw d)
            {
                int c = d.Local.Length;
                if (UseSlotCaps && caps is Dictionary<string, object> cd)
                    foreach (var kv in film.DrawById) if (kv.Value == d && cd.TryGetValue(kv.Key, out var o)) { int s = (int)CellJson.Num(CellJson.Get(o, "cap")); if (s > 0) c = Mathf.Min(c, s); }
                return c;
            }
            for (int t = 0; t < NT; t++) { m_DrawCap[t] = Mathf.Min(CAP, Cap(m_MolDraw[t])); m_SimCap[t] = m_DrawCap[t]; m_MolDraw[t].Count = 0; }
            for (int k = 0; k < NP; k++) { m_ProdCap[k] = Mathf.Min(40, Cap(m_ProdDraw[k])); m_ProdDraw[k].Count = 0; }

            // The reaction texts (298), written once: enzyme: substrates -> products + cofactor (backwards).
            m_TextF = new string[11]; m_TextB = new string[11];
            for (int k = 0; k < 11; k++) { m_TextF[k] = RxText(k, 1); m_TextB[k] = Rev[k] ? RxText(k, -1) : ""; }

            // 252: 6 of each intermediate (2 of 1,3-bisphosphoglycerate, 3 of pyruvate and lactate) and 24 ATP; 254: 12 glucose outside.
            for (int t = 0; t < 12; t++) for (int i = 0, n = t == 6 ? 2 : t < 10 ? 6 : 3; i < n; i++) AddMol(t, RandGap(), false);
            for (int i = 0; i < 24; i++) AddMol(ATPT, RandGap(), false);
            m_Ext = new Ext[EXT];
            for (int i = 0; i < EXT; i++) { m_Ext[i].P = ExtBox(); m_Ext[i].Q = RandQ(); }
            m_ExtDraw.Count = Mathf.Min(EXT, m_ExtDraw.Local.Length);

            // The tracked-molecule label and path (318, 317), and three reaction texts that stay 3 s each (520).
            foreach (var l in film.Labels) if (l.Fade == film.SlabLevel && l.Text == "tracked molecule") m_TrackLabel = l;
            foreach (var ls in film.Lines) if (ls.Fade == film.SlabLevel && ls.Pts.Length == 0) m_TrailLine = ls;
            if (s_TrailPts == null) { s_TrailPts = new Vector3[90][]; for (int i = 0; i < 90; i++) s_TrailPts[i] = new Vector3[2 * i]; }
            for (int i = 0; i < 3; i++) { m_Ev[i] = new Callout { L = new CellularFilm.Label { Text = " ", Frame = film.SimFrame, Fade = film.SlabLevel, Hidden = true } }; film.Labels.Add(m_Ev[i].L); }
            m_TrackDraw.Count = 1;
        }

        CellularFilm.Draw ByPick(string key) { foreach (var d in m_Film.Draws) if (d.Fade == m_Film.SlabLevel && d.PickKey == key) return d; return null; }
        /// <summary>The carriers where the page put them (226-229): x and z are whole nanometres; y is the sarcolemma (r = 0) or the
        /// membrane circle of radius r, computed again here in doubles (the stored matrices are floats).</summary>
        CellV3[] Places(string key, double r)
        {
            var d = ByPick(key); if (d == null) { Error += " no carrier " + key; return new CellV3[0]; }
            var p = new CellV3[d.Count];
            for (int i = 0; i < p.Length; i++)
            {
                Vector3 f = d.Local[i].GetColumn(3); double x = Math.Round(f.x), z = Math.Round(f.z), y = r > 0 ? r * Math.Cos(Math.Asin(x / r)) : SY;
                p[i] = Math.Abs(x - f.x) < 1e-3 && Math.Abs(z - f.z) < 1e-3 && Math.Abs(y - f.y) < 1e-3 ? new CellV3(x, y, z) : CellV3.From(f);
            }
            return p;
        }
        static string RxText(int k, int dir)
        {
            var ins = dir > 0 ? RxS[k] : RxP[k]; var outs = dir > 0 ? RxP[k] : RxS[k]; var co = dir > 0 ? Co[k] : Cor[k];
            var sb = new StringBuilder(EnzName[k]).Append(": ");
            for (int i = 0; i < ins.Length; i++) sb.Append(i > 0 ? " + " : "").Append(Met[ins[i]]);
            sb.Append(" -> ");
            for (int i = 0; i < outs.Length; i++) sb.Append(i > 0 ? " + " : "").Append(Met[outs[i]]);
            foreach (int c in co) sb.Append(" + ").Append(CoName[c]);
            if (dir < 0) sb.Append(" (backwards)");
            return sb.ToString();
        }

        // ---- the page's helpers -------------------------------------------------------------------------------------------
        CellV3 RandGap() { double x = BX0 + m_Rng.Next() * (BX1 - BX0), z = BZ0 + m_Rng.Next() * (BZ1 - BZ0); double a = Ylo(x) + 1; double y = a + m_Rng.Next() * (YH - 1 - a); return new CellV3(x, y, z); }   // 249
        CellV3 ExtBox() { double x = BX0 + m_Rng.Next() * (BX1 - BX0), z = BZ0 + m_Rng.Next() * (BZ1 - BZ0); return new CellV3(x, SY + MT / 2 + 1 + m_Rng.Next() * (EXH - 2), z); }   // 254
        Quaternion RandQ() { float x = (float)(m_Rng.Next() * 6), y = (float)(m_Rng.Next() * 6), z = (float)(m_Rng.Next() * 6); return EulerXyz(x, y, z); }   // 250 (a turn: drawn, not simulated)
        double Gauss() => Math.Sqrt(-2 * Math.Log(m_Rng.Next() + 1e-12)) * Math.Cos(6.2832 * m_Rng.Next());   // 78
        CellV3 GaussV() { double x = Gauss(), y = Gauss(), z = Gauss(); return new CellV3(x, y, z); }
        static double Refl(double v, double a, double b) => v < a ? Math.Min(b, 2 * a - v) : v > b ? Math.Max(a, 2 * b - v) : v;   // 266
        static double Dist(CellV3 a, CellV3 b) => (a - b).Length;   // three.js distanceTo
        static CellV3 Nearest(CellV3[] list, CellV3 p) { var best = list[0]; for (int i = 1; i < list.Length; i++) if (!(Dist(best, p) < Dist(list[i], p))) best = list[i]; return best; }   // 267
        static CellV3 Radial(CellV3 p) => Norm(new CellV3(p.x, p.y, 0));   // 268
        /// <summary>three.js normalize: divided by the length (as x 1/length), or left at zero.</summary>
        static CellV3 Norm(CellV3 v) { double l = v.Length; return v * (1 / (l == 0 ? 1 : l)); }

        Mol AddMol(int t, CellV3 p, bool givenP)   // 251 (the position is drawn first when not given, then the turn)
        {
            var m = m_MolPool.Count > 0 ? m_MolPool.Pop() : new Mol();
            m.T = t; m.P = p; m.Bound = 0; m.Q = RandQ(); m.HasG = false; m.Lead = false; m.Dead = false; m.Enz = -1; m.Dir = 0; m.H.Has = false;
            m_Mols.Add(m); return m;
        }
        Prod AddProd(int c, CellV3 p, double life, Quaternion q)
        {
            var r = m_ProdPool.Count > 0 ? m_ProdPool.Pop() : new Prod();
            r.C = c; r.P = p; r.Life = life; r.Q = q; r.PathI = 0; r.PathN = 0; r.Glucose = false; r.H.Has = false; m_Prod.Add(r); return r;
        }
        void RemoveDead() { int j = 0; for (int i = 0; i < m_Mols.Count; i++) { var m = m_Mols[i]; if (m.Dead) m_MolPool.Push(m); else m_Mols[j++] = m; } if (j < m_Mols.Count) m_Mols.RemoveRange(j, m_Mols.Count - j); }

        // ---- simStep (269-291) ------------------------------------------------------------------------------------------
        public override void Step(float dtFilm, bool microseconds)
        {
            if (Error.Length > 0) return;
            m_Us = microseconds; m_Clock += dtFilm;
            double dt = dtFilm, realDt = dt * (m_Us ? 1e-6 : 1e-3);
            double s = Math.Sqrt(2 * D_NM2_PER_S * realDt);
            for (int i = 0; i < m_Mols.Count; i++)   // (a molecule added by finish is moved in the same pass, as in the page's for-of)
            {
                var m = m_Mols[i]; if (m.Dead) continue;
                if (m.Bound > 0) { m.Bound -= dt; if (m.Bound <= 0) Finish(m); continue; }
                if (m_Us)
                {
                    double x = Refl(m.P.x + Gauss() * s, BX0, BX1), z = Refl(m.P.z + Gauss() * s, BZ0, BZ1);
                    double y = Refl(m.P.y + Gauss() * s, Ylo(x) + 1, YH - 1); m.P = new CellV3(x, y, z);
                }
                else
                {
                    // real motion at this time scale would be a blur (each molecule crosses the box thousands of times per ms):
                    // the simulation's slow drift (its schedule; drawn held, shown where they react: CellShow, SYNC.md section 5)
                    if (!m.HasG || Dist(m.P, m.G) < 2) { m.G = RandGap(); m.HasG = true; }
                    m.P = m.P + Norm(m.G - m.P) * (dt * DriftNmPerSecond); m.P.y = Math.Max(m.P.y, Ylo(m.P.x) + 1);
                }
            }
            for (int i = 0; i < m_Ext.Length; i++)
            {
                ref var e = ref m_Ext[i];
                if (m_Us)
                {
                    double x = Refl(e.P.x + Gauss() * s, BX0, BX1), z = Refl(e.P.z + Gauss() * s, BZ0, BZ1);
                    double y = Refl(e.P.y + Gauss() * s, SY + MT / 2 + 1, SY + MT / 2 + EXH - 1); e.P = new CellV3(x, y, z);
                }
                else { if (!e.HasG || Dist(e.P, e.G) < 2) { e.G = ExtBox(); e.HasG = true; } e.P = e.P + Norm(e.G - e.P) * (dt * DriftNmPerSecond); }
            }
            RemoveDead();
            Array.Clear(m_Fr, 0, NT); Array.Clear(m_Tot, 0, NT);
            foreach (var m in m_Mols) { m_Tot[m.T]++; if (m.Bound <= 0) m_Fr[m.T]++; }
            if (!m_Us)
            {
                for (int ei = 0; ei < m_Enz.Length; ei++)
                {
                    ref var e = ref m_Enz[ei];
                    if (e.Busy > 0) { e.Busy -= dt; continue; }
                    int k = e.K; double kk = Kcat[k] * realDt;
                    int nf = MinFree(RxS[k]), nr = Rev[k] ? MinFree(RxP[k]) : 0;
                    double pf = kk * nf / (nf + 3), pr = K_REV * kk * nr / (nr + 3), u = m_Rng.Next();
                    int dir = u < pf ? 1 : u < pf + pr ? -1 : 0; if (dir == 0) continue;
                    var ins = dir > 0 ? RxS[k] : RxP[k]; var outs = dir > 0 ? RxP[k] : RxS[k];
                    if (Full(outs)) continue;
                    Mol g0 = Take(ins[0]), g1 = ins.Length > 1 ? Take(ins[1]) : null;
                    if (g0 == null || (ins.Length > 1 && g1 == null)) continue;
                    foreach (int t in ins) m_Fr[t]--;
                    Start(ei, dir, g0, g1);
                }
                // glucose in through GLUT4 (net inward: hexokinase keeps free glucose low), pyruvate into the mitochondrion (VDAC,
                // then MPC), lactate out through MCT1 (282-288)
                foreach (var g in m_Glut4)
                {
                    if (!(m_Fr[0] + Pend < 8) || !(m_Rng.Next() < K_TRANSPORT * realDt)) continue;
                    if (UseSlotCaps && (m_Tot[0] + m_Pend[0] + Pend >= m_SimCap[0] || CountProd(P_BGC) >= m_ProdCap[P_BGC])) continue;   // slot cap
                    Pend++; var q = AddProd(P_BGC, g + new CellV3(0, 16, 0), 5, RandQ()); q.Path[0] = g + new CellV3(0, -7, 0); q.PathN = 1; q.Glucose = true;
                }
                foreach (var m in m_Mols)
                {
                    if (m.Bound > 0 || m.Dead || (m.T != 10 && m.T != 11) || m_Rng.Next() > K_EXPORT * dt) continue;
                    int pc = m.T == 10 ? P_PYR : P_LAC; if (UseSlotCaps && CountProd(pc) >= m_ProdCap[pc]) continue;   // slot cap
                    m.Dead = true; Prod q;
                    if (m.T == 10)
                    {
                        CellV3 v = Nearest(m_Vdac, m.P), c = Nearest(m_Mpc, v), rv = Radial(v), rc = Radial(c); Mito++;
                        if (m == m_TrkM) m_TrkNext = 1;
                        q = AddProd(P_PYR, m.P, 9, m.Q); q.Path[0] = v + rv * 5; q.Path[1] = v + rv * -9; q.Path[2] = c + rc * 5; q.Path[3] = c + rc * -14; q.PathN = 4;
                    }
                    else
                    {
                        var t = Nearest(m_Mct1, m.P); Lac++; if (m == m_TrkM) m_TrkNext = 2;
                        q = AddProd(P_LAC, m.P, 7, m.Q); q.Path[0] = t + new CellV3(0, -6, 0); q.Path[1] = t + new CellV3(0, 16, 0); q.PathN = 2;
                    }
                    if (m_TrkNext != 0) { m_TrkQ = q; m_TrkM = null; TrackFate = Fates[m_TrkNext]; m_TrkNext = 0; }
                }
                RemoveDead();
            }
            for (int i = m_Prod.Count - 1; i >= 0; i--)
            {
                var q = m_Prod[i]; q.Life -= dt;
                if (q.PathI < q.PathN) { var to = q.Path[q.PathI]; q.P = q.P + (to - q.P) * Math.Min(1, dt * 2.4); if (Dist(q.P, to) < 1.2) q.PathI++; }
                if (q.Life <= 0 || q.PathI >= q.PathN)
                {
                    if (q.Glucose) { Pend--; Glc++; AddMol(0, q.P, true); }
                    if (q == m_TrkQ) { m_TrkQ = null; TrackDone++; }
                    m_Prod.RemoveAt(i); m_ProdPool.Push(q);
                }
            }
            // drawCyc (319): the lit steps fade in 1 / 1.2 s of film time; the panel text is rewritten every 0.12 s
            for (int k = 0; k < 11; k++) m_EdgeT[k] = Mathf.Max(0f, m_EdgeT[k] - dtFilm * 1.2f);
            m_CycAcc += dtFilm; if (m_CycAcc >= 0.12f) { m_CycAcc = 0f; WriteCounter(); }
        }

        int MinFree(int[] kinds) { int n = int.MaxValue; foreach (int t in kinds) n = Mathf.Min(n, m_Fr[t]); return n; }
        bool Full(int[] outs)
        {
            foreach (int t in outs)
            {
                if (m_Tot[t] >= CAP - 2) return true;                                           // the page's rule (280)
                if (UseSlotCaps && m_Tot[t] + m_Pend[t] >= m_SimCap[t]) return true;           // slot cap: counting reactions under way
            }
            return false;
        }
        Mol Take(int t)   // 281: the tracked molecule half the time when it is a free one of this kind, else the first free one
        {
            if (m_TrkM != null && m_TrkM.T == t && m_TrkM.Bound <= 0 && !m_TrkM.Dead && m_Rng.Next() < 0.5) return m_TrkM;
            foreach (var m in m_Mols) if (m.T == t && m.Bound <= 0 && !m.Dead) return m;
            return null;
        }
        int CountProd(int c) { int n = 0; foreach (var q in m_Prod) if (q.C == c) n++; return n; }

        void Start(int ei, int dir, Mol g0, Mol g1)   // 292 (the page's flash bubble has no draw in film.json: not shown)
        {
            ref var e = ref m_Enz[ei]; double dw = Math.Min(0.6, 1000 / Kcat[e.K]); e.Busy = dw;
            for (int i = 0; i < 2; i++)
            {
                var m = i == 0 ? g0 : g1; if (m == null) break;
                m.Bound = dw; m.Enz = ei; m.Dir = dir; m.Lead = i == 0; m.P = e.Pos + GaussV() * 1.5f;
            }
            int[] outs = dir > 0 ? RxP[e.K] : RxS[e.K], ins = dir > 0 ? RxS[e.K] : RxP[e.K];
            foreach (int t in outs) m_Pend[t]++; foreach (int t in ins) m_Pend[t]--;
        }

        void Finish(Mol m)   // 294-300
        {
            ref var e = ref m_Enz[m.Enz]; int k = e.K, dir = m.Dir;
            if (!m.Lead) { m.Dead = true; if (m == m_TrkM) { m_TrkM = null; TrackFate = "joined into fructose-1,6-bisphosphate"; TrackDone++; } return; }
            int[] outs = dir > 0 ? RxP[k] : RxS[k], ins = dir > 0 ? RxS[k] : RxP[k];
            foreach (int t in outs) m_Pend[t]--; foreach (int t in ins) m_Pend[t]++;
            if (m == m_TrkM) { TrackSteps++; m_TrailN = 0; }
            m.T = outs[0]; for (int i = 1; i < outs.Length; i++) AddMol(outs[i], e.Pos + GaussV(), true);
            Events++; if (dir > 0) Fwd[k]++; else Back[k]++; m_EdgeT[k] = 1f; m_EdgeDir[k] = dir;
            if (k != 4 || m == m_TrkM || FreeCallouts() > 1) EvShow(e.Pos, dir > 0 ? m_TextF[k] : m_TextB[k], m == m_TrkM);   // TPI fires often: only when two slots are free
            foreach (int c in dir > 0 ? Co[k] : Cor[k])
            {
                var path = e.Pos + GaussV() * 9; var q = AddProd(c, e.Pos, 1.8, RandQ()); q.Path[0] = path; q.PathN = 1;
                if (c == P_ATP) Atp++; if (c == P_ADP) Atp--; if (c == P_NAI) Nadh++; if (c == P_NAD) Nadh--;
            }
        }

        int FreeCallouts() { int n = 0; foreach (var c in m_Ev) if (m_Clock >= c.Until) n++; return n; }
        void EvShow(CellV3 pos, string text, bool tracked)   // 521: up to three at a time, each 3 s beside the enzyme that acted
        {
            Callout c = null; foreach (var x in m_Ev) if (m_Clock >= x.Until) { c = x; break; }
            if (c == null) { if (!tracked) return; c = m_Ev[0]; }
            c.L.Pos = pos.ToVector3(); c.Until = m_Clock + 3f; c.L.Text = text; c.L.Hidden = false;
        }

        // ---- drawSim (301-309) ------------------------------------------------------------------------------------------
        public override void Draw(float clock, float dt)
        {
            if (Error.Length > 0) return;
            Array.Clear(m_Cnt, 0, NT); Array.Clear(m_PageCnt, 0, NT);
            var sh = Show;
            foreach (var m in m_Mols)
            {
                int t = m.T; if (m_PageCnt[t] >= CAP) continue; m_PageCnt[t]++;   // 302: the page turns (and draws) the first 40 of a kind
                // (the page's tumble is still computed - the random stream stays the page's - but never drawn: CellShow)
                if (m_Us) { float a = (float)(Gauss() * 0.05), b = (float)(Gauss() * 0.05), c = (float)(Gauss() * 0.05); m.Q = m.Q * EulerXyz(a, b, c); }
                sh.Pose(ref m.H, (long)t * 2 + (m.Bound > 0 ? 1 : 0), m.P.ToVector3(), m.Q, out var mp, out var mq);
                if (m_Cnt[t] < m_DrawCap[t]) m_MolDraw[t].Local[m_Cnt[t]++] = Trs(mp, mq, 1f);
            }
            for (int t = 0; t < NT; t++) m_MolDraw[t].Count = m_Cnt[t];
            for (int i = 0; i < m_ExtDraw.Count; i++) { sh.Pose(ref m_Ext[i].H, 0, m_Ext[i].P.ToVector3(), m_Ext[i].Q, out var ep, out var eq); m_ExtDraw.Local[i] = Trs(ep, eq, 1f); }
            if (m_TrkM == null && m_TrkQ == null)
            {
                foreach (var m in m_Mols) if (m.T == 0 && !m.Dead) { m_TrkM = m; break; }
                if (m_TrkM == null) foreach (var m in m_Mols) if (m.T < 10 && !m.Dead) { m_TrkM = m; break; }
                m_TrailN = 0;
            }
            if (m_TrkM != null || m_TrkQ != null)
            {
                var th = m_TrkQ != null ? m_TrkQ.H : m_TrkM.H;   // where it is drawn
                var q = th.Has ? new Vector3((float)th.X, (float)th.Y, (float)th.Z) : (m_TrkQ != null ? m_TrkQ.P : m_TrkM.P).ToVector3();
                m_TrackDraw.Local[0] = Trs(q, Quaternion.identity, 2.6f); m_TrackDraw.Count = 1;
                m_TrackDraw.Opacity = 0.35f + 0.6f * sh.Pulse;
                if (m_TrackLabel != null) m_TrackLabel.Pos = q;
                if (m_Us && !sh.Held) { if (m_TrailN == m_Trail.Length) { Array.Copy(m_Trail, 1, m_Trail, 0, m_TrailN - 1); m_TrailN--; } m_Trail[m_TrailN++] = q; } else m_TrailN = 0;
            }
            else m_TrackDraw.Count = 0;
            if (m_TrailLine != null)
            {
                var pts = s_TrailPts[Mathf.Max(0, m_TrailN - 1)];
                for (int i = 0; i + 1 < m_TrailN; i++) { pts[2 * i] = m_Trail[i]; pts[2 * i + 1] = m_Trail[i + 1]; }
                m_TrailLine.Pts = pts;
            }
            Array.Clear(m_PCnt, 0, NP);
            foreach (var q in m_Prod) { int c = q.C; if (m_PCnt[c] >= m_ProdCap[c]) continue; if (sh.Product(ref q.H, q.P.ToVector3(), q.Q, out var qp, out var qq)) m_ProdDraw[c].Local[m_PCnt[c]++] = Trs(qp, qq, 1f); }
            for (int c = 0; c < NP; c++) m_ProdDraw[c].Count = m_PCnt[c];
            foreach (var c in m_Ev) c.L.Hidden = m_Clock >= c.Until;
        }

        // ---- the counter panel (drawCyc, 319-329): live count of each intermediate, reactions per step, the totals ----------
        void WriteCounter()
        {
            var sb = m_Sb; sb.Length = 0;
            int tt = m_TrkM != null ? m_TrkM.T : m_TrkQ != null ? (m_TrkQ.C == P_PYR ? 10 : 11) : -1;
            Array.Clear(m_Cnt, 0, NT); foreach (var m in m_Mols) m_Cnt[m.T]++;
            sb.Append("<b>GLYCOLYSIS</b>  <size=80%>2D reference, not the 3D layout</size>\n");
            for (int t = 0; t < 12; t++)
            {
                if (t == tt) sb.Append("<color=#35E0FF>"); sb.Append(Short[t]).Append(" <b>").AppendNum(m_Cnt[t]).Append("</b>"); if (t == tt) sb.Append("</color>");
                sb.Append(t % 4 == 3 ? "\n" : "   ");
            }
            sb.Append("<size=85%>reactions per step: forwards / backwards</size>\n");
            for (int k = 0; k < 11; k++)
            {
                bool lit = m_EdgeT[k] > 0f;
                if (lit) sb.Append(m_EdgeDir[k] > 0 ? "<color=#FFF07A>" : "<color=#5AA8FF>");
                sb.Append(EnzShort[k]).Append(' ').AppendNum(Fwd[k]); if (Rev[k]) sb.Append('/').AppendNum(Back[k]);
                if (lit) sb.Append("</color>");
                sb.Append(k == 3 || k == 7 ? "\n" : k == 10 ? "\n" : "   ");
            }
            sb.Append("<b><color=#5FD3C4>").AppendNum(Events).Append(" reactions so far</color></b>\n");
            sb.Append("ATP made - used ").Append(Atp >= 0 ? "+" : "-").AppendNum(Math.Abs(Atp)).Append("   NADH ").Append(Nadh >= 0 ? "+" : "-").AppendNum(Math.Abs(Nadh)).Append('\n');
            sb.Append("glucose in ").AppendNum(Glc).Append("   to mitochondrion ").AppendNum(Mito).Append("   lactate out ").AppendNum(Lac).Append('\n');
            sb.Append("<b><color=#35E0FF>tracked: ").Append(tt >= 0 ? Met[tt] : "").Append(", ").AppendNum(TrackSteps).Append(" steps</color></b>");
            m_CounterVer++;
        }

        /// <summary>Live molecules of kind t (0..12), bound ones included: the panel's numbers.</summary>
        public int CountOf(int t) { int n = 0; foreach (var m in m_Mols) if (m.T == t) n++; return n; }
        public int Molecules => m_Mols.Count;
        public int Beads => m_Prod.Count;

        /// <summary>The page's counters by their sim-keys.json names (drawCyc's n[m.t], fx, stat, TRK).</summary>
        public override bool TryCounter(string key, out double value)
        {
            value = 0;
            if (key.StartsWith("count.", StringComparison.Ordinal)) { int t = Array.IndexOf(Short, key.Substring(6)); if (t < 0) return false; value = CountOf(t); return true; }
            if (key.StartsWith("flow.", StringComparison.Ordinal))
            {
                int dot = key.IndexOf('.', 5); if (dot < 0) return false;
                int k = Array.IndexOf(EnzShort, key.Substring(5, dot - 5)); string dir = key.Substring(dot + 1);
                if (k < 0) return false;
                if (dir == "forward") { value = Fwd[k]; return true; }
                if (dir == "backward" && Rev[k]) { value = Back[k]; return true; }
                return false;
            }
            switch (key)
            {
                case "reactionsSoFar": value = Events; return true;
                case "atpNet": value = Atp; return true;
                case "nadhNet": value = Nadh; return true;
                case "glucoseIn": value = Glc; return true;
                case "toMitochondrion": value = Mito; return true;
                case "lactateOut": value = Lac; return true;
                case "tracked.steps": value = TrackSteps; return true;
            }
            return false;
        }

        // ---- three.js maths, without the engine (Euler order XYZ as THREE.Quaternion.setFromEuler; compose as Matrix4.compose) --
        static Quaternion EulerXyz(float x, float y, float z)
        {
            float c1 = Mathf.Cos(x / 2), c2 = Mathf.Cos(y / 2), c3 = Mathf.Cos(z / 2), s1 = Mathf.Sin(x / 2), s2 = Mathf.Sin(y / 2), s3 = Mathf.Sin(z / 2);
            return new Quaternion(s1 * c2 * c3 + c1 * s2 * s3, c1 * s2 * c3 - s1 * c2 * s3, c1 * c2 * s3 + s1 * s2 * c3, c1 * c2 * c3 - s1 * s2 * s3);
        }
        static Matrix4x4 Trs(Vector3 p, Quaternion q, float s)
        {
            float x = q.x, y = q.y, z = q.z, w = q.w, x2 = x + x, y2 = y + y, z2 = z + z;
            float xx = x * x2, xy = x * y2, xz = x * z2, yy = y * y2, yz = y * z2, zz = z * z2, wx = w * x2, wy = w * y2, wz = w * z2;
            var m = new Matrix4x4();
            m.m00 = (1 - (yy + zz)) * s; m.m10 = (xy + wz) * s; m.m20 = (xz - wy) * s;
            m.m01 = (xy - wz) * s; m.m11 = (1 - (xx + zz)) * s; m.m21 = (yz + wx) * s;
            m.m02 = (xz + wy) * s; m.m12 = (yz - wx) * s; m.m22 = (1 - (xx + yy)) * s;
            m.m03 = p.x; m.m13 = p.y; m.m23 = p.z; m.m33 = 1;
            return m;
        }
    }
}
