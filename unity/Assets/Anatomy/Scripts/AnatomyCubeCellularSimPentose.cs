using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The pentose phosphate film's own simulation: a port of pathways/pentose-phosphate/site/app.html (v12) lines 216-341
    /// (simStep, start, finish, drawSim, drawCyc), same rules, same numbers, same two time scales. The box is 60 x 60 x 40 nm of
    /// red-cell cytosol (cloud frame, nm), with its 444 haemoglobins and 121 glutathiones at their real counts (5.1 mM, 1.4 mM).
    ///
    ///  - 1 microsecond of real time per second: every small molecule is a random walk with D = 1.8e-10 m2/s x (229 / mass)^(1/3)
    ///    (ergothioneine in rat red cells, Garcia-Perez et al. 1999, BioNumbers 104648; Stokes-Einstein for the other sizes),
    ///    reflected at the box walls; a step that would end inside a protein is not taken. No reactions run.
    ///  - 1 millisecond per second: each enzyme fires one of its reactions at 400 /s (order of magnitude only, the page says)
    ///    x the product of n / (n + 1) over its substrates (n / (n + 30) for glutathione). Reversible steps are listed both ways:
    ///    the net direction comes from supply and removal. G6P is made at 1.2 per film second while fewer than 8 are free; F6P
    ///    and G3P leave to glycolysis at 0.5 per film second when more than 1 is free; H2O2 appears next to a haemoglobin at
    ///    1.2 per film second while fewer than 5 are free; CO2 leaves after 3 film seconds. The drift is drawn slowed (12 nm/s).
    ///
    /// The haemoglobin itself (its draw and its dot clouds) is the player's; only its places are read here (excluded volume).
    /// </summary>
    public sealed class CellFilmSimPentose : CellFilmSim
    {
        /// <summary>The film's parsed film.json (for lod.budget.suggestedCaps). The loader does not keep it yet: set this before
        /// CellularFilm.Load, or (once CellularFilm has `public object Json;` and LoadFilm says `Json = j;`) read film.Json in Init.
        /// Null: the draws' capacities only (the page's own limit: it draws no more than an instanced mesh holds).</summary>
        public static object FilmJson;
        /// <summary>true: no molecule kind grows past its slot cap (lod.budget.suggestedCaps): a reaction or a supply that would
        /// make a kind exceed it does not run (the page has no such limit; glycolysis's page has the same rule at 38 of 40).</summary>
        public static bool UseSlotCaps = false;   // (off: the page's own limits, so the counters are the page's chemistry; the caps cut NADH by 41 % in glycolysis)
        /// <summary>The random seed: 9, as the page's r5 (fixed; only the offline numeric check runs other seeds).</summary>
        public static int Seed = 9;
        // The page's r5 = rng(9) is replayed from its first number: the enzymes' turns (226), the haemoglobin packing (229) and
        // their turns (233) are drawn here as the page draws them, so the molecules (251) start from the page's own state.

        // ---- the page's numbers (app.html line given) ---------------------------------------------------------------------
        // All in doubles, as the page computes (JavaScript numbers): a float rounding moves a borderline test and the run leaves
        // the page's own from there.
        const double BX0 = -30, BX1 = 30, BY0 = -30, BY1 = 30, GZ = 20;                        // 204: the sample box
        const double KCAT = 400;                                                                // 221
        static readonly string[] Order = { "g6pd", "pgls", "pgd", "rpia", "rpe", "tkt", "taldo", "gsr", "gpx" };   // 222-224
        static readonly double[] EnzR = { 6.2, 2.9, 4.4, 3.3, 4, 4.7, 4.2, 4.9, 4.6 };                    // 222-224: radius (nm)
        static readonly string[] EnzShort = { "G6PD", "PGLS", "PGD", "RPIA", "RPE", "TKT", "TALDO1", "GSR", "GPX1" };   // 300
        const double HBR = 2.75;                                                                // 230: haemoglobin as a sphere
        // 237-238: the small molecules (kind index = film.json network.metabolites index), their names and starting numbers
        const int G6P = 0, PGL = 1, PG = 2, RU5P = 3, R5P = 4, XU5P = 5, S7P = 6, E4P = 7, F6P = 8, G3P = 9, NADP = 10, NADPH = 11, GSH = 12, GSSG = 13, H2O2 = 14, CO2 = 15, NS = 16;
        static readonly string[] Name = { "G6P", "6PGL", "6PG", "Ru5P", "R5P", "Xu5P", "S7P", "E4P", "F6P", "G3P", "NADP+", "NADPH", "GSH", "GSSG", "H2O2", "CO2" };
        static readonly int[] Start0 = { 8, 1, 2, 2, 2, 2, 1, 1, 1, 1, 2, 10, -1, 2, 2, 0 };   // GSH: round(1.4 mM x NA x 60 x 60 x 40 nm3) = 121
        static readonly double[] Mass = { 260, 258, 276, 230, 230, 230, 290, 200, 260, 170, 744, 745, 307, 613, 34, 44 };   // 240
        const double D_NM2_PER_S = 1.8e8;                                                       // 270
        const double DriftNmPerSecond = 12;                                                     // 279
        // 265-268: the reactions as [enzyme, substrates, products]; reversible steps once each way
        static readonly int[] RxE = { 0, 1, 2, 3, 3, 4, 4, 5, 5, 5, 5, 6, 6, 7, 8 };
        static readonly int[][] RxIn = { new[] { G6P, NADP }, new[] { PGL }, new[] { PG, NADP }, new[] { RU5P }, new[] { R5P }, new[] { RU5P }, new[] { XU5P },
            new[] { XU5P, R5P }, new[] { G3P, S7P }, new[] { XU5P, E4P }, new[] { G3P, F6P }, new[] { S7P, G3P }, new[] { E4P, F6P }, new[] { GSSG, NADPH }, new[] { H2O2, GSH, GSH } };
        static readonly int[][] RxOut = { new[] { PGL, NADPH }, new[] { PG }, new[] { RU5P, NADPH, CO2 }, new[] { R5P }, new[] { RU5P }, new[] { XU5P }, new[] { RU5P },
            new[] { G3P, S7P }, new[] { XU5P, R5P }, new[] { G3P, F6P }, new[] { XU5P, E4P }, new[] { E4P, F6P }, new[] { S7P, G3P }, new[] { GSH, GSH, NADP }, new[] { GSSG } };
        const int NR = 15;

        sealed class Mol { public int T, Rx = -1, Gen; public CellV3 P, G, To; public bool HasG, Lead; public Quaternion Q; public double Bound, Hold, Life; public readonly Mol[] Used = new Mol[3]; public int UsedN, Enz; public CellHeld H; }   // (H: what is drawn, CellShow)
        struct Enzyme { public CellV3 Pos; public double Busy; }
        struct Flash { public Vector3 P; public float Life, R; }
        sealed class Callout { public CellularFilm.Label L; public float Until; }

        CellularFilm m_Film; CellRng m_Rng; bool m_Us = true; float m_Clock;
        readonly List<Mol> m_Mols = new List<Mol>(256); readonly Stack<Mol> m_Pool = new Stack<Mol>();
        Enzyme[] m_Enz = new Enzyme[9]; CellV3[] m_Hb; float[] m_Px;   // excluded volume: x, y, z, (0.9 r)^2 per protein, in floats as the page's Float32Array
        readonly CellularFilm.Draw[] m_Draw = new CellularFilm.Draw[NS]; CellularFilm.Draw m_FlashDraw, m_MarkDraw, m_TrackDraw;
        readonly int[] m_DrawCap = new int[NS], m_SimCap = new int[NS], m_Tot = new int[NS], m_Free = new int[NS], m_Pend = new int[NS], m_Cnt = new int[NS];
        readonly double[] m_Dk = new double[NS];
        readonly Flash[] m_Flash = new Flash[10];
        string[] m_Text;

        // the page's counters: reactions, reactions per enzyme; the enzyme and the step that just ran (lit 1 / 1.2 s)
        public int Events; public readonly int[] Fired = new int[9];
        readonly float[] m_FlashT = new float[9], m_RxT = new float[NR];
        // the tracked sugar (318): steps taken, and how many times it went to glycolysis
        Mol m_Tr; int m_TrGen; public int TrackSteps, TrackExits;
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
            m_Film = film; m_Rng = new CellRng(Seed);   // the page's r5 = rng(9)
            // The draws, by what they are, in page order: the 16 molecule kinds (249), the enzymes (226), haemoglobin (234), and the
            // slab's three bubble draws: the reaction flashes (257, 10), the H2O2 markers (259, 8), the tracked sugar (320, 1).
            var bubbles = new List<CellularFilm.Draw>(); CellularFilm.Draw hb = null;
            foreach (var d in film.Draws)
            {
                if (d.Fade != film.SlabLevel) continue;
                if (d.Bubble) { bubbles.Add(d); continue; }
                if (d.PickKey == "hb") { hb = d; continue; }
                if (d.PickKey != null && d.PickKey.StartsWith("met:", StringComparison.Ordinal) && int.TryParse(d.PickKey.Substring(4), out int t) && t >= 0 && t < NS) { m_Draw[t] = d; continue; }
                for (int k = 0; k < 9; k++) if (d.PickKey == Order[k]) m_Enz[k] = new Enzyme { Pos = Whole(d.Local[0].GetColumn(3)) };   // 221: whole nanometres
            }
            for (int t = 0; t < NS; t++) if (m_Draw[t] == null) Error += " no draw met:" + t;
            if (hb == null) Error += " no haemoglobin draw";
            if (bubbles.Count == 3 && bubbles[0].Local.Length == 10 && bubbles[1].Local.Length == 8 && bubbles[2].Local.Length == 1) { m_FlashDraw = bubbles[0]; m_MarkDraw = bubbles[1]; m_TrackDraw = bubbles[2]; }
            else Error += " the slab's bubble draws are not (flashes 10, markers 8, tracker 1)";
            foreach (var k in Order) { bool found = false; foreach (var d in film.Draws) if (d.Fade == film.SlabLevel && d.PickKey == k) found = true; if (!found) Error += " no enzyme " + k; }
            if (Error.Length > 0) { Debug.LogWarning("[Cellular] pentose phosphate simulation off:" + Error); return; }

            // 226: the enzymes' turns; 229: haemoglobin packed by random sequential addition among the enzymes, as the page packs
            // it (the film stores the result as floats: the replay must land on every one of them); 233: their turns.
            for (int i = 0; i < 27; i++) m_Rng.Next();
            m_Hb = new CellV3[hb.Count]; int nHb = 0;
            var placed = new List<(CellV3 p, double r)>(9 + m_Hb.Length); for (int k = 0; k < 9; k++) placed.Add((m_Enz[k].Pos, EnzR[k]));
            for (int t = 0; nHb < m_Hb.Length && t < 600000; t++)
            {
                double x = BX0 + m_Rng.Next() * 60, y = BY0 + m_Rng.Next() * 60, z = (m_Rng.Next() - .5) * 2 * GZ; var p = new CellV3(x, y, z); bool free = true;
                foreach (var (q, r) in placed) if (!((q - p).Length > HBR + r)) { free = false; break; }
                if (free) { placed.Add((p, HBR)); m_Hb[nHb++] = p; }
            }
            for (int i = 0; i < m_Hb.Length && Error.Length == 0; i++) if (i >= nHb || (m_Hb[i].ToVector3() - (Vector3)hb.Local[i].GetColumn(3)).magnitude > 1e-3f) Error = " the haemoglobin packing does not replay the film's (" + i + ")";
            if (Error.Length > 0) { Debug.LogWarning("[Cellular] pentose phosphate simulation off:" + Error); return; }
            for (int i = 0; i < 3 * m_Hb.Length; i++) m_Rng.Next();
            // 250: enzymes then haemoglobin as spheres (the page's `placed` list), 0.9 x radius
            m_Px = new float[(9 + m_Hb.Length) * 4]; int j = 0;
            for (int k = 0; k < 9; k++) { var p = m_Enz[k].Pos; double r9 = EnzR[k] * .9; m_Px[j++] = (float)p.x; m_Px[j++] = (float)p.y; m_Px[j++] = (float)p.z; m_Px[j++] = (float)(r9 * r9); }
            foreach (var p in m_Hb) { double r9 = HBR * .9; m_Px[j++] = (float)p.x; m_Px[j++] = (float)p.y; m_Px[j++] = (float)p.z; m_Px[j++] = (float)(r9 * r9); }
            BuildGrid();
            { var chk = new CellRng(1); for (int i = 0; i < 4000; i++) { var p = new CellV3(-34 + chk.Next() * 68, -34 + chk.Next() * 68, -24 + chk.Next() * 48); if (InProt(p) != InProtAll(p)) { Error = " excluded-volume grid disagrees with the full test"; break; } } }
            if (Error.Length > 0) { Debug.LogWarning("[Cellular] pentose phosphate simulation off:" + Error); return; }

            // Slot caps: what is drawn (the page: no more than the instanced mesh holds), and how far a kind may grow.
            var caps = CellJson.Get(CellJson.Get(CellJson.Get(FilmJson, "lod"), "budget"), "suggestedCaps");
            for (int t = 0; t < NS; t++)
            {
                var d = m_Draw[t]; int c = d.Local.Length;
                if (UseSlotCaps && caps is Dictionary<string, object> cd)
                    foreach (var kv in film.DrawById) if (kv.Value == d && cd.TryGetValue(kv.Key, out var o)) { int s = (int)CellJson.Num(CellJson.Get(o, "cap")); if (s > 0) c = Mathf.Min(c, s); }
                m_DrawCap[t] = c; m_SimCap[t] = c; d.Count = 0;
                m_Dk[t] = Math.Cbrt(229 / Mass[t]);   // 271
            }

            // The reaction texts (297, 299), written once: enzyme: substrates -> products.
            m_Text = new string[NR];
            for (int r = 0; r < NR; r++) m_Text[r] = EnzShort[RxE[r]] + ": " + SumOf(RxIn[r]) + " -> " + SumOf(RxOut[r]) + (RxE[r] == 8 ? " + 2 H2O" : "");

            // 251: the starting numbers, each at a random place outside the proteins
            for (int t = 0; t < NS; t++) for (int i = 0, n = t == GSH ? (int)Math.Round(1.4e-3 * 6.02214076e23 * 60 * 60 * 40 * 1e-24) : Start0[t]; i < n; i++) NewMol(t, default, false);

            foreach (var l in film.Labels) if (l.Fade == film.SlabLevel && l.Text == "tracked sugar") m_TrackLabel = l;
            foreach (var ls in film.Lines) if (ls.Fade == film.SlabLevel && ls.Pts.Length == 0) m_TrailLine = ls;
            if (s_TrailPts == null) { s_TrailPts = new Vector3[90][]; for (int i = 0; i < 90; i++) s_TrailPts[i] = new Vector3[2 * i]; }
            for (int i = 0; i < 3; i++) { m_Ev[i] = new Callout { L = new CellularFilm.Label { Text = " ", Frame = film.SimFrame, Fade = film.SlabLevel, Hidden = true } }; film.Labels.Add(m_Ev[i].L); }
            m_FlashDraw.Count = 0; m_MarkDraw.Count = 0; m_TrackDraw.Count = 0;
            float rMax = 0f; foreach (double r in EnzR) rMax = Mathf.Max(rMax, (float)r);
            m_FlashDraw.Radius = Mathf.Max(m_FlashDraw.Radius, rMax * 2.3f);   // a bubble grows to 2.3 x its enzyme's radius (the export saw it at 1)
        }

        static string SumOf(int[] l)   // 296: "2 GSH + H2O2"
        {
            var sb = new StringBuilder();
            for (int i = 0; i < l.Length; i++)
            {
                bool first = true; for (int k = 0; k < i; k++) if (l[k] == l[i]) first = false; if (!first) continue;
                int n = 0; foreach (int s in l) if (s == l[i]) n++;
                if (sb.Length > 0) sb.Append(" + "); if (n > 1) sb.Append(n).Append(' '); sb.Append(Name[l[i]]);
            }
            return sb.ToString();
        }

        // ---- the page's helpers -------------------------------------------------------------------------------------------
        static CellV3 Whole(Vector3 v) => new CellV3(Math.Round(v.x), Math.Round(v.y), Math.Round(v.z));
        bool InProtAll(CellV3 p)   // 252, as the page tests it: every protein sphere (doubles against the Float32Array)
        {
            for (int i = 0; i < m_Px.Length; i += 4) { double dx = p.x - m_Px[i], dy = p.y - m_Px[i + 1], dz = p.z - m_Px[i + 2]; if (dx * dx + dy * dy + dz * dz < m_Px[i + 3]) return true; }
            return false;
        }
        // The same test, only on the spheres that reach into the point's 4 nm cell (453 spheres x 158 molecules every frame is
        // 0.7 ms; this is the same answer, checked against the full test at Init). A point outside the box uses the edge cell,
        // which holds every sphere reaching past that edge.
        const double GC = 4; int m_Gx, m_Gy, m_Gz; int[] m_GStart, m_GList;
        int Cell(double v, double lo, int n) { int i = (int)Math.Floor((v - lo) / GC); return i < 0 ? 0 : i >= n ? n - 1 : i; }
        void BuildGrid()
        {
            m_Gx = (int)Math.Ceiling((BX1 - BX0) / GC); m_Gy = (int)Math.Ceiling((BY1 - BY0) / GC); m_Gz = (int)Math.Ceiling(2 * GZ / GC);
            int nc = m_Gx * m_Gy * m_Gz; var count = new int[nc + 1];
            for (int pass = 0; pass < 2; pass++)
            {
                var fill = pass == 1 ? new int[nc] : null;
                for (int i = 0; i < m_Px.Length; i += 4)
                {
                    double r = Math.Sqrt(m_Px[i + 3]) + 1e-3;   // (a hair wider: a sphere is never missed at a cell's edge)
                    int x0 = Cell(m_Px[i] - r, BX0, m_Gx), x1 = Cell(m_Px[i] + r, BX0, m_Gx), y0 = Cell(m_Px[i + 1] - r, BY0, m_Gy), y1 = Cell(m_Px[i + 1] + r, BY0, m_Gy), z0 = Cell(m_Px[i + 2] - r, -GZ, m_Gz), z1 = Cell(m_Px[i + 2] + r, -GZ, m_Gz);
                    for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                    { int c = (x * m_Gy + y) * m_Gz + z; if (pass == 0) count[c + 1]++; else m_GList[m_GStart[c] + fill[c]++] = i; }
                }
                if (pass == 0) { for (int c = 0; c < nc; c++) count[c + 1] += count[c]; m_GStart = count; m_GList = new int[count[nc]]; }
            }
        }
        bool InProt(CellV3 p)
        {
            int c = (Cell(p.x, BX0, m_Gx) * m_Gy + Cell(p.y, BY0, m_Gy)) * m_Gz + Cell(p.z, -GZ, m_Gz);
            for (int k = m_GStart[c], e = m_GStart[c + 1]; k < e; k++) { int i = m_GList[k]; double dx = p.x - m_Px[i], dy = p.y - m_Px[i + 1], dz = p.z - m_Px[i + 2]; if (dx * dx + dy * dy + dz * dz < m_Px[i + 3]) return true; }
            return false;
        }
        CellV3 RandBox() { var p = default(CellV3); for (int k = 0; k < 8; k++) { double x = BX0 + m_Rng.Next() * 60, y = BY0 + m_Rng.Next() * 60, z = (m_Rng.Next() - .5) * 2 * GZ; p = new CellV3(x, y, z); if (!InProt(p)) break; } return p; }   // 253
        double Gauss() => Math.Sqrt(-2 * Math.Log(m_Rng.Next() + 1e-12)) * Math.Cos(6.2832 * m_Rng.Next());   // 80
        CellV3 GaussV() { double x = Gauss(), y = Gauss(), z = Gauss(); return new CellV3(x, y, z); }
        /// <summary>three.js normalize: divided by the length (as x 1/length), or left at zero.</summary>
        static CellV3 Norm(CellV3 v) { double l = v.Length; return v * (1 / (l == 0 ? 1 : l)); }
        static double Refl(double v, double a, double b) => v < a ? 2 * a - v : v > b ? 2 * b - v : v;   // 278
        Mol NewMol(int t, CellV3 at, bool given)   // 254
        {
            var m = m_Pool.Count > 0 ? m_Pool.Pop() : new Mol();
            m.T = t; m.P = given ? at : RandBox(); float ex = (float)(m_Rng.Next() * 6), ey = (float)(m_Rng.Next() * 6), ez = (float)(m_Rng.Next() * 6); m.Q = EulerXyz(ex, ey, ez);
            m.Bound = 0; m.Hold = 0; m.Life = t == CO2 ? 3 : 0; m.HasG = false; m.Lead = false; m.Rx = -1; m.UsedN = 0; m.Gen++;
            m_Mols.Add(m); return m;
        }
        void RemoveAt(int i) { var m = m_Mols[i]; m_Mols.RemoveAt(i); m.Gen++; m_Pool.Push(m); }
        int Count(int t) { int n = 0; foreach (var m in m_Mols) if (m.T == t && m.Bound <= 0) n++; return n; }   // 252
        bool Tracked => m_Tr != null && m_Tr.Gen == m_TrGen;

        // ---- simStep (274-291) ------------------------------------------------------------------------------------------
        public override void Step(float dtFilm, bool microseconds)
        {
            if (Error.Length > 0) return;
            m_Us = microseconds; m_Clock += dtFilm;
            double dt = dtFilm, realDt = dt * (m_Us ? 1e-6 : 1e-3);
            for (int i = m_Mols.Count - 1; i >= 0; i--)   // (backwards, removing as it goes, exactly as the page's loop)
            {
                if (i >= m_Mols.Count) continue;
                var m = m_Mols[i];
                if (m.Bound > 0) { m.Bound -= dt; if (m.Bound <= 0 && m.Lead) Finish(m); continue; }
                if (m.Life > 0 && !m_Us) { m.Life -= dt; if (m.Life <= 0) { RemoveAt(i); continue; } }   // CO2 leaves the box
                if (m.Hold > 0 && !m_Us) { m.Hold -= dt; m.P = m.P + (m.To - m.P) * Math.Min(1, dt * 1.6); continue; }
                if (m_Us)
                {
                    double s = Math.Sqrt(2 * D_NM2_PER_S * m_Dk[m.T] * realDt);
                    double x = Refl(m.P.x + Gauss() * s, BX0, BX1), y = Refl(m.P.y + Gauss() * s, BY0, BY1), z = Refl(m.P.z + Gauss() * s, -GZ, GZ);
                    var to = new CellV3(x, y, z); if (!InProt(to)) m.P = to;
                }
                else
                {
                    // real motion at this time scale would be a blur (the box is crossed in about 10 us): simulated slowed, drawn held (CellShow)
                    if (!m.HasG || (m.P - m.G).Length < 2) { m.G = RandBox(); m.HasG = true; }
                    m.P = m.P + Norm(m.G - m.P) * (dt * DriftNmPerSecond);
                }
            }
            if (!m_Us)
            {
                Array.Clear(m_Tot, 0, NS); Array.Clear(m_Free, 0, NS);
                foreach (var m in m_Mols) { m_Tot[m.T]++; if (m.Bound <= 0) m_Free[m.T]++; }
                for (int k = 0; k < 9; k++)
                {
                    ref var e = ref m_Enz[k];
                    if (e.Busy > 0) { e.Busy -= dt; continue; }
                    for (int r = 0; r < NR; r++)
                    {
                        if (RxE[r] != k) continue;
                        double sat = 1; var ins = RxIn[r];
                        for (int a = 0; a < ins.Length && sat > 0; a++)
                        {
                            int s = ins[a]; bool first = true; for (int b = 0; b < a; b++) if (ins[b] == s) first = false; if (!first) continue;
                            int need = 0; foreach (int x in ins) if (x == s) need++;
                            int n = m_Free[s]; if (n < need) { sat = 0; break; }
                            sat *= n / (n + (s == GSH ? 30.0 : 1.0));
                        }
                        if (sat > 0 && m_Rng.Next() < KCAT * sat * realDt) { if (!Full(r)) Start(k, r); break; }
                    }
                }
                // supply and removal at the edge of the pathway (rates the page chose for visibility)
                if (m_Free[G6P] < 8 && m_Rng.Next() < 1.2 * dt && Room(G6P)) { NewMol(G6P, default, false); m_Tot[G6P]++; m_Free[G6P]++; }   // hexokinase makes G6P from blood glucose (not shown)
                foreach (int s in s_Exits)
                {
                    if (!(Count(s) > 1) || !(m_Rng.Next() < 0.5 * dt)) continue;   // taken up by glycolysis (not shown)
                    for (int i = 0; i < m_Mols.Count; i++)
                    {
                        var m = m_Mols[i]; if (m.T != s || m.Bound > 0 || m.Hold > 0) continue;
                        if (Tracked && m_Tr == m) { m_Tr = null; TrackExits++; }
                        RemoveAt(i); m_Tot[s]--; break;
                    }
                }
                if (Count(H2O2) < 5 && m_Rng.Next() < 1.2 * dt && Room(H2O2))   // H2O2 appears next to a haemoglobin
                {
                    var h = m_Hb[(int)Math.Floor(m_Rng.Next() * m_Hb.Length)]; var m = NewMol(H2O2, h + Norm(GaussV()) * 3.4, true); m.Hold = 0.8; m.To = m.P; m_Tot[H2O2]++;
                }
            }
            // drawCyc (324): the lit enzymes and steps fade in 1 / 1.2 s of film time; the panel text is rewritten every 0.12 s
            for (int k = 0; k < 9; k++) m_FlashT[k] = Mathf.Max(0f, m_FlashT[k] - dtFilm * 1.2f);
            for (int r = 0; r < NR; r++) m_RxT[r] = Mathf.Max(0f, m_RxT[r] - dtFilm * 1.2f);
            m_CycAcc += dtFilm; if (m_CycAcc >= 0.12f) { m_CycAcc = 0f; WriteCounter(); }
        }
        static readonly int[] s_Exits = { F6P, G3P };

        /// <summary>Slot cap: would reaction r leave any kind it makes above its cap, counting the reactions under way?</summary>
        bool Full(int r)
        {
            if (!UseSlotCaps) return false;
            foreach (int s in RxOut[r]) { int d = 0; foreach (int x in RxOut[r]) if (x == s) d++; foreach (int x in RxIn[r]) if (x == s) d--; if (d > 0 && m_Tot[s] + m_Pend[s] + d > m_SimCap[s]) return true; }
            return false;
        }
        bool Room(int s) => !UseSlotCaps || m_Tot[s] + m_Pend[s] + 1 <= m_SimCap[s];

        void Start(int k, int r)   // 292
        {
            ref var e = ref m_Enz[k]; e.Busy = 0.6; var ins = RxIn[r]; Mol lead = null;
            for (int a = 0; a < ins.Length; a++)
            {
                int t = ins[a]; Mol m = null;
                if (Tracked && m_Tr.T == t && m_Tr.Bound <= 0 && !Used(lead, m_Tr) && m_Rng.Next() < 0.5) m = m_Tr;
                else foreach (var x in m_Mols) if (x.T == t && x.Bound <= 0 && !Used(lead, x)) { m = x; break; }
                if (lead == null) lead = m;
                lead.Used[a] = m; lead.UsedN = a + 1;
                m.Bound = 0.6; m.Lead = false; m.Enz = k; m.P = e.Pos + Norm(GaussV()) * (EnzR[k] * .8);
                m_Free[t]--;
            }
            lead.Lead = true; lead.Rx = r;
            foreach (int s in RxOut[r]) m_Pend[s]++; foreach (int s in ins) m_Pend[s]--;
            for (int i = 0; i < m_Flash.Length; i++) if (m_Flash[i].Life <= 0) { m_Flash[i].P = e.Pos.ToVector3(); m_Flash[i].Life = 0.9f; m_Flash[i].R = (float)EnzR[k]; break; }
        }
        static bool Used(Mol lead, Mol x) { if (lead == null) return false; for (int i = 0; i < lead.UsedN; i++) if (lead.Used[i] == x) return true; return false; }

        void Finish(Mol m0)   // 298-303
        {
            int r = m0.Rx, k = RxE[r]; m0.Rx = -1; var e = m_Enz[k]; var outs = RxOut[r]; int nUsed = m0.UsedN;
            Events++; Fired[k]++; m_FlashT[k] = 1f; m_RxT[r] = 1f;
            bool tracked = false; for (int i = 0; i < nUsed; i++) if (Tracked && m0.Used[i] == m_Tr) tracked = true;
            EvShow(e.Pos, m_Text[r], tracked);
            foreach (int s in outs) m_Pend[s]--; foreach (int s in RxIn[r]) m_Pend[s]++;
            for (int i = 0; i < outs.Length; i++)
            {
                int s = outs[i]; var m = i < nUsed ? m0.Used[i] : NewMol(s, e.Pos, true);
                m.T = s; m.Bound = 0; m.Lead = false; m.Life = s == CO2 ? 3 : 0;
                m.P = e.Pos + Norm(GaussV()) * EnzR[k]; m.Hold = 1.1;
                var to = m.P + GaussV() * 5; m.To = new CellV3(Refl(to.x, BX0, BX1), Refl(to.y, BY0, BY1), Refl(to.z, -GZ, GZ));
            }
            if (tracked) { TrackSteps++; m_TrailN = 0; }
            for (int i = outs.Length; i < nUsed; i++) { int at = m_Mols.IndexOf(m0.Used[i]); if (at >= 0) RemoveAt(at); }
            m0.UsedN = 0;
        }

        void EvShow(CellV3 pos, string text, bool tracked)   // 535: up to three at a time, each 3 s beside the enzyme that acted
        {
            Callout c = null; foreach (var x in m_Ev) if (m_Clock >= x.Until) { c = x; break; }
            if (c == null) { if (!tracked) return; c = m_Ev[0]; }
            c.L.Pos = pos.ToVector3(); c.Until = m_Clock + 3f; c.L.Text = text; c.L.Hidden = false;
        }

        // ---- drawSim (304-313) ------------------------------------------------------------------------------------------
        public override void Draw(float clock, float dt)
        {
            if (Error.Length > 0) return;
            Array.Clear(m_Cnt, 0, NS); int nm = 0;
            var sh = Show;
            foreach (var m in m_Mols)
            {
                int t = m.T; if (m_Cnt[t] >= m_DrawCap[t]) continue;
                // (the page's tumble is still computed - the random stream stays the page's - but never drawn: CellShow)
                if (m_Us) { float a = (float)(Gauss() * 0.05), b = (float)(Gauss() * 0.05), c = (float)(Gauss() * 0.05); m.Q = m.Q * EulerXyz(a, b, c); }
                sh.Pose(ref m.H, ((long)m.Gen * 64 + t) * 2 + (m.Bound > 0 ? 1 : 0), m.P.ToVector3(), m.Q, out var mp, out var mq);
                m_Draw[t].Local[m_Cnt[t]++] = Trs(mp, mq, 1f);
                if (t == H2O2 && nm < m_MarkDraw.Local.Length) m_MarkDraw.Local[nm++] = Trs(mp, Quaternion.identity, 1.3f);   // a small red bubble: H2O2 is two atoms
            }
            for (int t = 0; t < NS; t++) m_Draw[t].Count = m_Cnt[t];
            m_MarkDraw.Count = nm;
            if (!Tracked) { m_Tr = null; foreach (var x in m_Mols) if (x.T == G6P && x.Bound <= 0) { m_Tr = x; m_TrGen = x.Gen; break; } m_TrailN = 0; }
            if (m_Tr != null)
            {
                var q = m_Tr.H.Has ? new Vector3((float)m_Tr.H.X, (float)m_Tr.H.Y, (float)m_Tr.H.Z) : m_Tr.P.ToVector3();   // where it is drawn
                m_TrackDraw.Local[0] = Trs(q, Quaternion.identity, 1.6f); m_TrackDraw.Count = 1;
                m_TrackDraw.Opacity = 0.35f + 0.6f * sh.Pulse;   // (the page also multiplies by the slab's alpha: the player does)
                if (m_TrackLabel != null) m_TrackLabel.Pos = q;
                if (m_Us && !sh.Held) { if (m_TrailN == m_Trail.Length) { Array.Copy(m_Trail, 1, m_Trail, 0, m_TrailN - 1); m_TrailN--; } m_Trail[m_TrailN++] = q; } else m_TrailN = 0;
            }
            else { m_TrackDraw.Count = 0; m_TrailN = 0; }
            if (m_TrailLine != null)
            {
                var pts = s_TrailPts[Mathf.Max(0, m_TrailN - 1)];
                for (int i = 0; i + 1 < m_TrailN; i++) { pts[2 * i] = m_Trail[i]; pts[2 * i + 1] = m_Trail[i + 1]; }
                m_TrailLine.Pts = pts;
            }
            // the reaction bubbles: a fixed pool of 10, each growing and fading over 0.9 s (the page counts 1/60 s per frame). One
            // opacity per draw here: the brightest live bubble's (each bubble has its own on the page; rarely two at once).
            int nf = 0; float op = 0f;
            for (int i = 0; i < m_Flash.Length; i++)
            {
                ref var f = ref m_Flash[i]; if (f.Life > 0) f.Life -= dt;
                float u = Mathf.Max(0f, f.Life / 0.9f); if (u <= 0f) continue;
                m_FlashDraw.Local[nf++] = Trs(f.P, Quaternion.identity, (f.R > 0 ? f.R : 5f) * (1.1f + 1.2f * (1f - u))); op = Mathf.Max(op, u);
            }
            m_FlashDraw.Count = nf; m_FlashDraw.Opacity = op;
            foreach (var c in m_Ev) c.L.Hidden = m_Clock >= c.Until;
        }

        // ---- the counter panel (drawCyc, 324-341): live free count of each molecule, the tracked sugar, reactions per enzyme ---
        static readonly int[][] s_Rows = { new[] { G6P, PGL, PG, RU5P }, new[] { R5P, XU5P, S7P, E4P, F6P, G3P }, new[] { NADP, NADPH, GSH, GSSG, H2O2 } };
        static readonly string[] s_RowName = { "oxidative branch", "non-oxidative branch (both ways), F6P and G3P to glycolysis", "NADPH and glutathione loop" };
        void WriteCounter()
        {
            var sb = m_Sb; sb.Length = 0; int tt = Tracked ? m_Tr.T : -1;
            Array.Clear(m_Cnt, 0, NS); foreach (var m in m_Mols) if (m.Bound <= 0) m_Cnt[m.T]++;
            sb.Append("<b>PENTOSE PHOSPHATE PATHWAY</b>  <size=80%>2D reference, not the 3D layout</size>\n");
            for (int row = 0; row < 3; row++)
            {
                sb.Append("<size=80%>").Append(s_RowName[row]).Append("</size>\n");
                var l = s_Rows[row];
                for (int i = 0; i < l.Length; i++)
                {
                    int s = l[i]; if (s == tt) sb.Append("<color=#35E0FF>"); sb.Append(Name[s]).Append(" <b>").AppendNum(m_Cnt[s]).Append("</b>"); if (s == tt) sb.Append("</color>");
                    sb.Append(i == 2 && l.Length > 4 ? "\n" : i + 1 < l.Length ? "   " : "\n");
                }
            }
            sb.Append("<size=85%>H2O2 + 2 GSH -> 2 H2O + GSSG</size>\n");
            if (tt >= 0) sb.Append("<b><color=#35E0FF>tracked sugar: ").Append(Name[tt]).Append(", ").AppendNum(TrackSteps).Append(" steps, ").AppendNum(TrackExits).Append("x to glycolysis</color></b>\n");
            sb.Append("<size=85%>reactions run at each step (flow), total </size><b><color=#5FD3C4>").AppendNum(Events).Append("</color></b>\n");
            for (int k = 0; k < 9; k++)
            {
                if (m_FlashT[k] > 0f) sb.Append("<color=#FFFFFF><b>"); sb.Append(EnzShort[k]); if (k == 2) sb.Append(" (CO2 out)"); sb.Append(' ').AppendNum(Fired[k]); if (m_FlashT[k] > 0f) sb.Append("</b></color>");
                sb.Append(k == 2 || k == 6 || k == 8 ? "\n" : "   ");
            }
            m_CounterVer++;
        }

        /// <summary>Free molecules of kind t (the panel's numbers, as the page's count()).</summary>
        public int FreeOf(int t) => Count(t);
        public int TotalOf(int t) { int n = 0; foreach (var m in m_Mols) if (m.T == t) n++; return n; }
        public int Molecules => m_Mols.Count;

        /// <summary>The page's counters by their sim-keys.json names (count() = free molecules, events, fired, TR).</summary>
        public override bool TryCounter(string key, out double value)
        {
            value = 0;
            if (key.StartsWith("count.", StringComparison.Ordinal))
            {
                // the page writes NADP⁺ and H₂O₂ (superscript plus, subscript two); the names here are ASCII
                int t = Array.IndexOf(Name, key.Substring(6).Replace('⁺', '+').Replace('₂', '2')); if (t < 0) return false;
                value = FreeOf(t); return true;
            }
            if (key.StartsWith("flow.", StringComparison.Ordinal)) { int k = Array.IndexOf(EnzShort, key.Substring(5)); if (k < 0) return false; value = Fired[k]; return true; }
            switch (key)
            {
                case "reactionsTotal": value = Events; return true;
                case "tracked.steps": value = TrackSteps; return true;
                case "tracked.toGlycolysis": value = TrackExits; return true;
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
