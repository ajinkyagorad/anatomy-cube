using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The urea cycle film's own simulation: a port of pathways/urea-cycle/site/app.html (v7, sha256 98acfe63...) lines
    /// 296-368 (simStep, routeTo, wander, drift, start, finish, drawSim, drawCyc), same rules, same numbers, same two time
    /// scales. The box (nm, slab = mitochondrion frame) runs from the matrix (y 172-229.5) through the inner membrane (y = 232),
    /// the intermembrane space (234.5-247.5), the outer membrane (y = 250, crossed only within 1.5 nm of one of three VDAC
    /// pores) to the cytosol (252.5-300).
    ///
    ///  - 1 microsecond of real time per second: every molecule is a random walk with D = 1.5e-10 m2/s, reflected at the walls
    ///    and at the outer membrane away from a pore. A molecule that touches a free enzyme that takes it (closer than 0.78 x the
    ///    enzyme's radius) is held there; catalysis takes far longer than this time scale, so nothing reacts.
    ///  - 100 milliseconds of real time per second: each free enzyme draws a reaction by chance at turnover x n / (n + 3) x real
    ///    dt (n = how many full sets of its substrates are free); the chosen molecules travel to it (through a pore when they
    ///    must change sides), it works 0.8 film seconds, and lets the products go. Mitochondrion: CPS1 (ammonium + bicarbonate +
    ///    2 ATP -> carbamoyl phosphate), OTC (carbamoyl phosphate + ornithine -> citrulline); ORNT1 swaps a citrulline out for
    ///    an ornithine in; cytosol: ASS1 (citrulline + aspartate + ATP -> argininosuccinate), ASL (-> arginine + fumarate),
    ///    arginase (-> urea + ornithine). Ammonium, bicarbonate, aspartate and ATP are resupplied at the side of the box. The
    ///    drift is drawn slowed (15 nm per film second, x 1.7 toward an enzyme), as the page says on screen.
    ///
    /// The random sequence is the page's own (mulberry32 seeded 9, started where the page's scene build leaves it: 956 draws);
    /// starting molecules and enzymes come from film.json "sim" (the page's own objects, checked to full precision).
    ///
    /// Differences from the page: carbamoyl phosphate is the one kind the simulation adds; the page lets it pile up (CPS1 makes
    /// it faster than OTC can use it: 21 after 60 film seconds, 147 after 600, all but 40 undrawn). With UseSlotCaps a CPS1
    /// turnover that finds that kind at its slot cap (lod.budget.suggestedCaps, 6) adds none (the content team's rule: stop
    /// adding a kind at its cap). Fumarate and urea leaving are likewise not shown beyond their caps. The random numbers are
    /// still drawn, so the sequence stays the page's. Per-frame tumble and flash life are scaled by the frame time (the page:
    /// per 1/60 s frame); the flash bubbles share one opacity (the newest).
    /// </summary>
    public sealed class CellFilmSimUrea : CellFilmSim
    {
        /// <summary>HOOK: the film's parsed film.json. The loader does not keep it yet: set this before CellularFilm.Load, or give
        /// CellularFilm `public object Json;` and say `Json = j;` in LoadFilm (it is then found by name in Init).</summary>
        public static object FilmJson;
        /// <summary>true: no kind is ADDED past its slot cap (carbamoyl phosphate; fumarate and urea on their way out). false: the
        /// page's own behaviour (carbamoyl phosphate grows without limit; drawn up to the 40 slots).</summary>
        public static bool UseSlotCaps = false;   // (off: carbamoyl phosphate is counted as the page counts it; drawn up to the draw's capacity)
        /// <summary>The page's r5 = rng(9) has produced this many numbers when its scene build ends (measured: sims/run_sim.mjs).</summary>
        public const int PageRngDrawsAtBuild = 956;

        // ---- the page's numbers (app.html line) ----------------------------------------------------------------------------
        const double D_NM2_PER_S = 1.5e8;                       // 296 (film.json sim.D_nm2_per_s)
        double SLOW, DRIFT;                                     // 297: film.json sim.timeScale.ms, sim.params.drift_nm_per_film_s
        const double ToEnzymeFactor = 1.7, BindFrac = .78, SiteFrac = .9, PoreNm = 1.5, PoreEdge = .6, Ornt1Side = 4.5, Jit = .5, Wander = .12;   // 301-327
        const double Busy = .8, ProdLife = 5, ProdRate = .5;    // 329, 338, 327 (sim.params.literal)
        const float FlashLife = .7f, FlashFrom = 4f, FlashGrow = 6f, TrackerScale = 2.6f;   // 330, 351, 345
        const double TumbleUs = .05, TumbleMs = .012;           // 347: per 1/60 s frame
        const int TrailPoints = 140; const double TrailBreakNm = 12;   // 350
        const float PanelEvery = .12f, EdgeFade = 1.2f;         // 359
        double BX0, BX1, BZ0, BZ1, IMY, OMY, IMSF; readonly double[] YM = new double[2], YI = new double[2], YC = new double[2];   // 253, 290
        double[] m_Pores;                                       // 264 (x, z, ...)

        public static readonly string[] Spec = { "NH4", "BCT", "ATP", "CP", "ORN", "CIR", "ASP", "AS1", "ARG", "FUM", "URE" };   // 276
        const int NH4 = 0, BCT = 1, ATP = 2, CP = 3, ORN = 4, CIR = 5, ASP = 6, AS1 = 7, ARG = 8, FUM = 9, URE = 10, NS = 11;
        static readonly string[] Steps = { "cps1", "otc", "ornt1", "ass", "asl", "arg" };   // 356 (also the enzyme ids here)
        static readonly string[] StepShort = { "CPS1", "OTC", "ORNT1", "ASS1", "ASL", "ARG1" };
        const int K_CPS1 = 0, K_OTC = 1, K_ORNT1 = 2, K_ASS = 3, K_ASL = 4, K_ARG = 5;
        // 299: what each enzyme takes: species, compartment (0 matrix, 1 intermembrane space + cytosol), how many
        static readonly int[][] RxS = { new[] { NH4, BCT, ATP }, new[] { CP, ORN }, new[] { CIR, ORN }, new[] { CIR, ASP, ATP }, new[] { AS1 }, new[] { ARG } };
        static readonly int[][] RxC = { new[] { 0, 0, 0 }, new[] { 0, 0 }, new[] { 0, 1 }, new[] { 1, 1, 1 }, new[] { 1 }, new[] { 1 } };
        static readonly int[][] RxN = { new[] { 1, 1, 2 }, new[] { 1, 1 }, new[] { 1, 1 }, new[] { 1, 1, 1 }, new[] { 1 }, new[] { 1 } };
        static readonly string[] RText = { "CPS1: ammonium + bicarbonate + 2 ATP -> carbamoyl phosphate", "OTC: carbamoyl phosphate + ornithine -> citrulline",
            "ORNT1 carrier: citrulline out, ornithine in", "ASS1: citrulline + aspartate + ATP -> argininosuccinate", "ASL: argininosuccinate -> arginine + fumarate",
            "arginase: arginine + water -> urea + ornithine" };   // 331
        readonly double[] m_Kcat = new double[6], m_Rad = new double[6];   // 257: film.json network.enzymes kcat, radiusNm

        sealed class Enz
        {
            public int Key; public double X, Y, Z, Sx, Sy, Sz, Busy;
            public readonly List<Mol> Held = new List<Mol>(4), Wait = new List<Mol>(4), Job = new List<Mol>(4); public bool Waiting, HasJob;
        }
        sealed class Mol
        {
            public int T, C; public double X, Y, Z, Qx, Qy, Qz, Qw = 1; public bool Bound, Cap; public Enz Go;
            public int PathN, PathHead; public readonly double[] Path = new double[9];   // up to 3 points: pore in, pore out, goal
            public bool HasPath => PathN - PathHead > 0;
            public CellHeld H;   // what is drawn (CellShow: display only)
        }
        sealed class Prod { public int T; public double X, Y, Z, Tx, Ty, Tz, Qx, Qy, Qz, Qw, Life; public CellHeld H; }
        struct Flash { public double X, Y, Z; public float Life; }
        struct Ev { public CellularFilm.Label L; public double Until; }

        public CellRng Rng;
        readonly List<Mol> m_Mols = new List<Mol>(96), m_Free = new List<Mol>(16);
        readonly List<Enz> m_Enz = new List<Enz>(24);
        readonly List<Prod> m_Prod = new List<Prod>(32), m_ProdFree = new List<Prod>(32);
        readonly List<Mol>[] m_Pool = { new List<Mol>(96), new List<Mol>(96), new List<Mol>(96) };
        // the page has no limit on its flash bubbles; at most 7 are alive at once in its own run at 1x (sims/run_sim.mjs, 600 film s).
        // 8 slots (1,216 triangles each); when they are full the oldest goes.
        readonly Flash[] m_Flash = new Flash[8]; int m_NFlash;
        bool m_Us = true, m_LastUs = true, m_Ready;
        CellularFilm m_Film;

        // counters (page: events, urea, flux, TR)
        public int Urea, Events, TrackSteps, TrackLaps;
        public readonly int[] Flux = new int[6];
        public readonly float[] EdgeT = new float[6];
        Mol m_Tr;

        // drawing
        readonly CellularFilm.Draw[] m_Draw = new CellularFilm.Draw[NS];
        readonly int[] m_Cnt = new int[NS], m_Cap = new int[NS];
        CellularFilm.Draw m_Tracker, m_FlashDraw; CellularFilm.Label m_TrackLabel;
        readonly Ev[] m_Ev = new Ev[3];   // behaviours.labels.reactionTexts: 3 slots, 3 film seconds
        readonly List<Vector3> m_Trail = new List<Vector3>(TrailPoints + 1);
        double m_Now;
        readonly StringBuilder m_Sb = new StringBuilder(1024);
        string m_Counter = ""; bool m_Dirty = true; float m_PanelAcc = 1f; readonly bool[] m_Lit = new bool[6];
        string[] m_Name = new string[NS];

        public override string CounterText { get { if (m_CounterStrVer != m_CounterVer) { m_CounterStrVer = m_CounterVer; m_Counter = m_Sb.ToString(); } return m_Counter; } }
        /// <summary>(the panel copies these characters: no string made twice a second - see CellFilmSimGeneric.CounterSb)</summary>
        public override StringBuilder CounterSb => m_CounterVer > 0 ? m_Sb : null;
        public override int CounterVersion => m_CounterVer;
        int m_CounterVer, m_CounterStrVer;

        // ---- set-up ---------------------------------------------------------------------------------------------------------

        public override void Init(CellularFilm film)
        {
            m_Film = film;
            object j = FilmJson ?? film.GetType().GetField("Json")?.GetValue(film);
            if (j == null) { Debug.LogWarning("[Cellular] urea cycle: film.json is not kept by the loader (CellFilmSimUrea.FilmJson / CellularFilm.Json): no simulation"); return; }
            try { Setup(j, PageRngDrawsAtBuild); Bind(film, j); }
            catch (Exception ex) { m_Ready = false; Debug.LogError("[Cellular] urea cycle: film.json sim data unusable, no simulation: " + ex.Message); }
        }

        static object G(object o, string k) => CellJson.Get(o, k);
        static double Nu(object o, string k) { var v = G(o, k); if (!(v is double d)) throw new System.IO.InvalidDataException("film.json: '" + k + "' missing"); return d; }
        static void Pair(object o, string k, double[] into) { var l = CellJson.Arr(G(o, k)); into[0] = CellJson.Num(l[0]); into[1] = CellJson.Num(l[1]); }

        /// <summary>The simulation state from film.json (sim: the page's own molecules, enzymes, pores, box; network.enzymes: the
        /// turnovers and radii of its ENZ table), and the random generator advanced by rngSkip draws. Public for the headless check.</summary>
        public void Setup(object json, int rngSkip)
        {
            var sim = G(json, "sim"); var cp = G(sim, "compartments");
            var t2 = new double[2];
            Pair(cp, "x", t2); BX0 = t2[0]; BX1 = t2[1]; Pair(cp, "z", t2); BZ0 = t2[0]; BZ1 = t2[1];
            Pair(cp, "matrixY", YM); Pair(cp, "intermembraneY", YI); Pair(cp, "cytosolY", YC);
            IMY = Nu(cp, "innerMembraneY"); OMY = Nu(cp, "outerMembraneY"); IMSF = Nu(cp, "outsideSplit");
            SLOW = Nu(G(sim, "timeScale"), "ms"); DRIFT = Nu(G(sim, "params"), "drift_nm_per_film_s");
            var pores = CellJson.Arr(G(sim, "pores")); m_Pores = new double[pores.Count * 2];
            for (int i = 0; i < pores.Count; i++) { var p = CellJson.Arr(pores[i]); m_Pores[2 * i] = CellJson.Num(p[0]); m_Pores[2 * i + 1] = CellJson.Num(p[1]); }
            foreach (var ej in CellJson.Arr(G(G(json, "network"), "enzymes")))
            {
                int k = Array.IndexOf(Steps, CellJson.Str(G(ej, "key"))); if (k < 0) continue;   // (VDAC: a pore, no reaction)
                m_Kcat[k] = Nu(ej, "kcat"); m_Rad[k] = Nu(ej, "radiusNm");
            }
            foreach (var ej in CellJson.Arr(G(sim, "enzymes")))
            {
                int k = Array.IndexOf(Steps, CellJson.Str(G(ej, "key")));
                if (k < 0) throw new System.IO.InvalidDataException("film.json sim.enzymes: unknown key " + CellJson.Str(G(ej, "key")));
                var p = CellJson.Arr(G(ej, "pos")); var s = CellJson.Arr(G(ej, "siteDir"));
                m_Enz.Add(new Enz { Key = k, X = CellJson.Num(p[0]), Y = CellJson.Num(p[1]), Z = CellJson.Num(p[2]), Sx = CellJson.Num(s[0]), Sy = CellJson.Num(s[1]), Sz = CellJson.Num(s[2]) });
            }
            foreach (var mj in CellJson.Arr(G(sim, "molecules")))
            {
                int t = Array.IndexOf(Spec, CellJson.Str(G(mj, "species"))); var p = CellJson.Arr(G(mj, "p")); var q = CellJson.Arr(G(mj, "q"));
                if (t < 0) throw new System.IO.InvalidDataException("film.json sim.molecules: unknown species " + CellJson.Str(G(mj, "species")));
                m_Mols.Add(new Mol { T = t, C = CellJson.Str(G(mj, "side")) == "matrix" ? 0 : 1, X = CellJson.Num(p[0]), Y = CellJson.Num(p[1]), Z = CellJson.Num(p[2]),
                    Qx = CellJson.Num(q[0]), Qy = CellJson.Num(q[1]), Qz = CellJson.Num(q[2]), Qw = CellJson.Num(q[3]) });
            }
            for (int i = 0; i < 16; i++) m_Free.Add(new Mol());
            for (int i = 0; i < 32; i++) m_ProdFree.Add(new Prod());
            for (int i = 0; i < NS; i++) { m_Cap[i] = 40; m_Name[i] = Spec[i]; }
            Rng = new CellRng(9); for (int i = 0; i < rngSkip; i++) Rng.Next();
            m_Ready = true;
        }

        /// <summary>The film's draws: one per species (pickKey met:N), the tracker bubble and its label; three reaction texts and
        /// one bubble draw for the flashes are added (the page makes those at run time).</summary>
        void Bind(CellularFilm film, object j)
        {
            var caps = G(G(G(j, "lod"), "budget"), "suggestedCaps");
            foreach (var dj in CellJson.Arr(G(j, "draws")))
            {
                string id = CellJson.Str(G(dj, "id")); if (CellJson.Str(G(dj, "fade")) != "slab" || !film.DrawById.TryGetValue(id, out var d)) continue;
                string pk = CellJson.Str(G(dj, "pickKey")), code = CellJson.Str(G(G(dj, "src"), "code"));
                if (pk.StartsWith("met:", StringComparison.Ordinal) && int.TryParse(pk.Substring(4), out int t) && t >= 0 && t < NS)
                {
                    m_Draw[t] = d; d.Moves = true; d.NoMerge = true; d.Count = 0;
                    // slot caps (lod.budget.suggestedCaps: 2 x the most seen at the narration keys, at least 4, at most the capacity):
                    // applied to what is ADDED; the conserved molecules are never hidden (up to the page's 40 slots)
                    int cap = 4; if (G(caps, id) is Dictionary<string, object> co && G(co, "cap") is double cv) cap = (int)cv;
                    m_Cap[t] = Mathf.Min(d.Local.Length, UseSlotCaps ? Mathf.Max(4, cap) : d.Local.Length);
                }
                else if (code.Contains("trSprite")) m_Tracker = d;
            }
            for (int t = 0; t < NS; t++) if (film.Ligands.TryGetValue(Spec[t], out var lg) && !string.IsNullOrEmpty(lg.Name)) m_Name[t] = lg.Name;
            foreach (var l in film.Labels) if (l.Text == "tracked molecule") m_TrackLabel = l;
            for (int i = 0; i < 3; i++) { var l = new CellularFilm.Label { Text = " ", Frame = film.SimFrame, Fade = film.SlabLevel, Hidden = true }; film.Labels.Add(l); m_Ev[i].L = l; }
            if (m_Tracker != null)
            {
                m_Tracker.Moves = true; m_Tracker.NoMerge = true;
                var fd = new CellularFilm.Draw
                {
                    Name = "reaction bubble (app.html start)", Frame = m_Tracker.Frame, Fade = m_Tracker.Fade, Mesh = m_Tracker.Mesh, Color = Color.white, Opacity = 1f,
                    Transparent = true, DepthWrite = false, Unlit = true, Bubble = true, Moves = true, NoMerge = true, Order = film.Draws.Count,
                    Local = new Matrix4x4[m_Flash.Length], Count = 0, Glow = new string[0], Mpb = new MaterialPropertyBlock(),
                };
                fd.Radius = (fd.Mesh.bounds.extents.magnitude + fd.Mesh.bounds.center.magnitude) * (FlashFrom + FlashGrow);
                film.Draws.Add(fd); m_FlashDraw = fd;
            }
        }

        /// <summary>For the headless check.</summary>
        public int MoleculeCount => m_Mols.Count;
        /// <summary>For the headless check: sum of x + 2y + 3z over the molecules (compared with the page's to 1e-9 nm), and how many are held.</summary>
        public double PositionChecksum() { double s = 0; foreach (var m in m_Mols) s += m.X + 2 * m.Y + 3 * m.Z; return s; }
        public int BoundCount() { int n = 0; foreach (var m in m_Mols) if (m.Bound) n++; return n; }
        public int ProductCount => m_Prod.Count;
        public int SpeciesCount(int t, int c = -1) { int n = 0; foreach (var m in m_Mols) if (m.T == t && (c < 0 || m.C == c)) n++; return n; }
        public string TrackedSpecies => m_Tr == null ? "" : Spec[m_Tr.T];
        public int DrawnNow(int t) => m_Cnt[t];

        /// <summary>The page's counters by their sim-keys.json names (species counts in both compartments, urea, flux, TR).</summary>
        public override bool TryCounter(string key, out double value)
        {
            value = 0;
            if (key.StartsWith("count.", StringComparison.Ordinal)) { int t = Array.IndexOf(Spec, key.Substring(6)); if (t < 0) return false; value = SpeciesCount(t); return true; }
            if (key.StartsWith("flow.", StringComparison.Ordinal)) { int k = Array.IndexOf(StepShort, key.Substring(5)); if (k < 0) return false; value = Flux[k]; return true; }
            switch (key)
            {
                case "ureaMade": value = Urea; return true;
                case "tracked.steps": value = TrackSteps; return true;
                case "tracked.laps": value = TrackLaps; return true;
            }
            return false;
        }

        // ---- the page's helpers -----------------------------------------------------------------------------------------------

        double R() => Rng.Next();
        double Gauss() => Math.Sqrt(-2 * Math.Log(Rng.Next() + 1e-12)) * Math.Cos(6.2832 * Rng.Next());   // line 78
        /// <summary>V8's Math.hypot (normalised by the largest, Kahan-summed), so that a borderline test falls the same way.</summary>
        static double Hypot(double a, double b)
        {
            a = Math.Abs(a); b = Math.Abs(b); double max = a > b ? a : b; if (max == 0) return 0;
            double sum = 0, comp = 0, n = a / max, s = n * n - comp, pre = sum + s; comp = (pre - sum) - s; sum = pre;
            n = b / max; s = n * n - comp; pre = sum + s; sum = pre;
            return Math.Sqrt(sum) * max;
        }
        static double Refl(double v, double a, double b) => v < a ? 2 * a - v : v > b ? 2 * b - v : v;   // 300
        double[] YR(int r) => r == 0 ? YM : r == 1 ? YI : YC;
        bool NearPore(double x, double z) { for (int i = 0; i < m_Pores.Length; i += 2) if (Hypot(x - m_Pores[i], z - m_Pores[i + 1]) < PoreNm) return true; return false; }   // 301
        void SitePos(Enz e, out double x, out double y, out double z)   // 302
        {
            if (e.Key == K_ORNT1) { x = e.X; y = e.Y; z = e.Z; return; }
            double k = m_Rad[e.Key] * SiteFrac; x = e.X + e.Sx * k; y = e.Y + e.Sy * k; z = e.Z + e.Sz * k;
        }
        int RegionOf(Mol m) => m.C == 0 ? 0 : m.Y < OMY ? 1 : 2;   // 303
        void RandReg(int r, out double x, out double y, out double z)   // 304
        {
            var yr = YR(r); x = BX0 + 2 + R() * (BX1 - BX0 - 4); y = yr[0] + 1.5 + R() * (yr[1] - yr[0] - 3); z = BZ0 + 2 + R() * (BZ1 - BZ0 - 4);
        }
        void RandIn(Mol m)   // 285
        {
            double y = m.C == 0 ? YM[0] + 1 + R() * (YM[1] - YM[0] - 2) : R() < IMSF ? YI[0] + 1 + R() * (YI[1] - YI[0] - 2) : YC[0] + 1 + R() * (YC[1] - YC[0] - 2);
            m.X = BX0 + 1 + R() * (BX1 - BX0 - 2); m.Y = y; m.Z = BZ0 + 1 + R() * (BZ1 - BZ0 - 2);
        }
        /// <summary>new Quaternion().setFromEuler(new Euler(r*6, r*6, r*6)) - three.js, order XYZ (line 284).</summary>
        void RandQ(out double qx, out double qy, out double qz, out double qw)
        {
            double ax = R() * 6, ay = R() * 6, az = R() * 6; qx = 0; qy = 0; qz = 0; qw = 1; Mul(ref qx, ref qy, ref qz, ref qw, ax, ay, az);
        }
        static void Mul(ref double x, ref double y, ref double z, ref double w, double ax, double ay, double az)
        {
            double c1 = Math.Cos(ax / 2), c2 = Math.Cos(ay / 2), c3 = Math.Cos(az / 2), s1 = Math.Sin(ax / 2), s2 = Math.Sin(ay / 2), s3 = Math.Sin(az / 2);
            double bx = s1 * c2 * c3 + c1 * s2 * s3, by = c1 * s2 * c3 - s1 * c2 * s3, bz = c1 * c2 * s3 + s1 * s2 * c3, bw = c1 * c2 * c3 - s1 * s2 * s3;
            double qx = x, qy = y, qz = z, qw = w;
            x = qx * bw + qw * bx + qy * bz - qz * by; y = qy * bw + qw * by + qz * bx - qx * bz; z = qz * bw + qw * bz + qx * by - qy * bx; w = qw * bw - qx * bx - qy * by - qz * bz;
        }
        static void Push(Mol m, double x, double y, double z) { int k = m.PathN * 3; m.Path[k] = x; m.Path[k + 1] = y; m.Path[k + 2] = z; m.PathN++; }
        static void ClearPath(Mol m) { m.PathN = 0; m.PathHead = 0; }

        /// <summary>routeTo (line 305): molecules outside the matrix change sides of the outer membrane only through a VDAC pore.</summary>
        void RouteTo(Mol m, double gx, double gy, double gz, int greg)
        {
            int r = RegionOf(m); ClearPath(m);
            if (r != 0 && greg != 0 && r != greg)
            {
                int best = 0;
                for (int i = 2; i < m_Pores.Length; i += 2) if (!(Hypot(m_Pores[best] - m.X, m_Pores[best + 1] - m.Z) < Hypot(m_Pores[i] - m.X, m_Pores[i + 1] - m.Z))) best = i;
                double px = m_Pores[best], pz = m_Pores[best + 1];
                Push(m, px, r == 1 ? YI[1] - PoreEdge : YC[0] + PoreEdge, pz); Push(m, px, r == 1 ? YC[0] + PoreEdge : YI[1] - PoreEdge, pz);
            }
            Push(m, gx, gy, gz);
        }
        void WanderTo(Mol m)   // 307
        {
            int r = RegionOf(m), to = r != 0 && R() < Wander ? 3 - r : r;
            RandReg(to, out double x, out double y, out double z); RouteTo(m, x, y, z, to);
        }
        /// <summary>drift (line 308): along the path at sp nm per film second; true when the path is done.</summary>
        static bool Drift(Mol m, double sp, double dt)
        {
            if (!m.HasPath) return true;
            int k = m.PathHead * 3; double gx = m.Path[k], gy = m.Path[k + 1], gz = m.Path[k + 2], dx = gx - m.X, dy = gy - m.Y, dz = gz - m.Z, l = Math.Sqrt(dx * dx + dy * dy + dz * dz), st = sp * dt;
            if (l <= st) { m.X = gx; m.Y = gy; m.Z = gz; m.PathHead++; return !m.HasPath; }
            double f = st / l; m.X += dx * f; m.Y += dy * f; m.Z += dz * f; return false;
        }

        // ---- one step (simStep, line 309) ---------------------------------------------------------------------------------------

        public override void Step(float dtFilm, bool microseconds) { if (m_Ready) StepCore(dtFilm, microseconds); }

        public void StepCore(double dt, bool us)
        {
            m_Us = us; m_Now += dt;
            double realDt = dt * (us ? 1e-6 : SLOW);
            if (us != m_LastUs)
            {
                m_LastUs = us;
                foreach (var m in m_Mols) { if (m.Cap) { m.Cap = false; m.Bound = false; } m.Go = null; ClearPath(m); }
                foreach (var e in m_Enz) { e.Held.Clear(); e.Waiting = false; e.Wait.Clear(); }
            }
            foreach (var e in m_Enz) if (e.Busy > 0) { e.Busy -= dt; if (e.Busy <= 0) Finish(e); }
            for (int i = 0; i < m_Mols.Count; i++)
            {
                var m = m_Mols[i]; if (m.Bound) continue;
                if (!us) { if (Drift(m, m.Go != null ? DRIFT * ToEnzymeFactor : DRIFT, dt) && m.Go == null) WanderTo(m); continue; }   // the simulation's slow drift (drawn held: CellShow, SYNC.md 5)
                double s = Math.Sqrt(2 * D_NM2_PER_S * realDt), y0 = m.Y;
                m.X = Refl(m.X + Gauss() * s, BX0, BX1); m.Z = Refl(m.Z + Gauss() * s, BZ0, BZ1); double y = y0 + Gauss() * s;
                if (m.C == 0) y = Refl(y, YM[0], YM[1]);
                else if (y0 < OMY) { if (y > YI[1]) y = NearPore(m.X, m.Z) ? YC[0] + (y - YI[1]) : 2 * YI[1] - y; if (y < YI[0]) y = 2 * YI[0] - y; }   // the outer membrane is crossed only through a VDAC pore
                else { if (y < YC[0]) y = NearPore(m.X, m.Z) ? YI[1] - (YC[0] - y) : 2 * YC[0] - y; if (y > YC[1]) y = 2 * YC[1] - y; }
                m.Y = y;
                // binding on a chance encounter; catalysis itself takes far longer than this time scale
                foreach (var e in m_Enz)
                {
                    if (e.Busy > 0) continue;
                    int nd = -1; var rs = RxS[e.Key]; for (int k = 0; k < rs.Length; k++) if (rs[k] == m.T && RxC[e.Key][k] == m.C) { nd = k; break; }
                    if (nd < 0) continue;
                    int held = 0; foreach (var h in e.Held) if (h.T == m.T) held++;
                    if (held >= RxN[e.Key][nd]) continue;
                    double dx = m.X - e.X, dy = m.Y - e.Y, dz = m.Z - e.Z, dd = Math.Sqrt(dx * dx + dy * dy + dz * dz), Rr = m_Rad[e.Key];
                    if (dd < Rr * BindFrac)
                    {
                        m.Bound = true; m.Cap = true; e.Held.Add(m);
                        if (e.Key != K_ORNT1) { double inv = 1 / (dd == 0 ? 1 : dd), k = Rr * SiteFrac; m.X = dx * inv * k + e.X; m.Y = dy * inv * k + e.Y; m.Z = dz * inv * k + e.Z; }
                        break;
                    }
                }
            }
            if (!us)
                foreach (var e in m_Enz)
                {
                    if (e.Busy > 0) continue;
                    if (e.Waiting)
                    {   // the chosen molecules first have to reach the enzyme
                        bool all = true; foreach (var m in e.Wait) if (m.HasPath) { all = false; break; }
                        if (all) { Start(e); e.Waiting = false; e.Wait.Clear(); }
                        continue;
                    }
                    var rs = RxS[e.Key]; int n = 1000000000;
                    for (int k = 0; k < rs.Length; k++)
                    {
                        var pl = m_Pool[k]; pl.Clear(); int c = RxC[e.Key][k];
                        foreach (var m in m_Mols) if (m.T == rs[k] && m.C == c && !m.Bound && m.Go == null) pl.Add(m);
                        n = Math.Min(n, pl.Count / RxN[e.Key][k]);
                    }
                    if (n < 1 || R() >= m_Kcat[e.Key] * ((double)n / (n + 3)) * realDt) continue;
                    e.Wait.Clear();
                    for (int k = 0; k < rs.Length; k++)
                        for (int jj = 0; jj < RxN[e.Key][k]; jj++)
                        {
                            var pl = m_Pool[k]; int ti = m_Tr != null ? pl.IndexOf(m_Tr) : -1;
                            int at = ti >= 0 && R() < .6 ? ti : (int)Math.Floor(R() * pl.Count);
                            e.Wait.Add(pl[at]); pl.RemoveAt(at);
                        }
                    SitePos(e, out double sx, out double sy, out double sz); e.Waiting = true;
                    foreach (var m in e.Wait)
                    {
                        m.Go = e;
                        if (e.Key == K_ORNT1) RouteTo(m, e.X, IMY + (m.C == 0 ? -Ornt1Side : Ornt1Side), e.Z, m.C == 0 ? 0 : 1);
                        else { double jx = Gauss() * Jit, jy = Gauss() * Jit, jz = Gauss() * Jit; RouteTo(m, sx + jx, sy + jy, sz + jz, e.Y < IMY ? 0 : 2); }
                    }
                }
            for (int i = m_Prod.Count - 1; i >= 0; i--)
            {
                var q = m_Prod[i]; q.Life -= dt;
                if (q.Life <= 0) { m_Prod.RemoveAt(i); m_ProdFree.Add(q); continue; }
                double a = Math.Min(1, dt * ProdRate); q.X += (q.Tx - q.X) * a; q.Y += (q.Ty - q.Y) * a; q.Z += (q.Tz - q.Z) * a;
            }
            for (int i = 0; i < 6; i++) { bool was = EdgeT[i] > 0; EdgeT[i] = Mathf.Max(0f, EdgeT[i] - (float)dt * EdgeFade); if (was != EdgeT[i] > 0) m_Dirty = true; }
            m_PanelAcc += (float)dt;
        }

        void Start(Enz e)   // line 329
        {
            e.Busy = Busy; e.Job.Clear(); e.Job.AddRange(e.Wait); e.HasJob = true;
            foreach (var m in e.Job) { m.Bound = true; m.Cap = false; m.Go = null; ClearPath(m); }
            SitePos(e, out double x, out double y, out double z); AddFlash(x, y, z);
        }

        Mol By(Enz e, int t) { foreach (var m in e.Job) if (m.T == t) return m; return null; }
        int Count(int t) { int n = 0; foreach (var m in m_Mols) if (m.T == t) n++; foreach (var q in m_Prod) if (q.T == t) n++; return n; }

        /// <summary>back (line 337): used up here; a fresh one drifts in from the side of the box.</summary>
        void Back(Mol m) { m.Bound = false; ClearPath(m); RandReg(m.C == 0 ? 0 : 2, out m.X, out m.Y, out m.Z); m.X = R() < .5 ? BX0 + 1 : BX1 - 1; }

        void Emit(int t, double sx, double sy, double sz, double tx, double ty, double tz)   // line 336
        {
            RandQ(out double qx, out double qy, out double qz, out double qw);
            if (UseSlotCaps && Count(t) >= m_Cap[t]) return;   // its draw is full: not shown (urea is still counted)
            var q = m_ProdFree.Count > 0 ? m_ProdFree[m_ProdFree.Count - 1] : new Prod(); if (m_ProdFree.Count > 0) m_ProdFree.RemoveAt(m_ProdFree.Count - 1);
            q.T = t; q.X = sx; q.Y = sy; q.Z = sz; q.Tx = tx; q.Ty = ty; q.Tz = tz; q.Qx = qx; q.Qy = qy; q.Qz = qz; q.Qw = qw; q.Life = ProdLife; q.H.Has = false; m_Prod.Add(q);
        }

        void Finish(Enz e)   // line 332-344
        {
            if (!e.HasJob || e.Job.Count == 0) { e.HasJob = false; return; }
            e.HasJob = false; int k = e.Key; SitePos(e, out double sx, out double sy, out double sz);
            Events++; EdgeT[k] = 1; Flux[k]++; m_Dirty = true;
            bool tracked = m_Tr != null && e.Job.Contains(m_Tr);
            ShowReaction(k, sx, sy, sz, tracked);
            if (tracked && k != K_CPS1) { TrackSteps++; if (k == K_ARG) TrackLaps++; m_Trail.Clear(); m_Film?.TrackTrail.Clear(); }
            if (k == K_CPS1)
            {   // ammonium, bicarbonate and ATP are resupplied
                foreach (var m in e.Job) Back(m);
                var cp = m_Free.Count > 0 ? m_Free[m_Free.Count - 1] : null; bool room = !UseSlotCaps || Count(CP) < m_Cap[CP];
                if (cp == null) cp = new Mol(); else m_Free.RemoveAt(m_Free.Count - 1);   // (a fresh one only past 16 spare: the page's behaviour, UseSlotCaps off)
                cp.T = CP; cp.C = 0; cp.Bound = false; cp.Cap = false; cp.Go = null; ClearPath(cp); cp.H.Has = false;
                RandQ(out cp.Qx, out cp.Qy, out cp.Qz, out cp.Qw); RandIn(cp); cp.X = sx; cp.Y = sy; cp.Z = sz;
                if (room) m_Mols.Add(cp); else m_Free.Add(cp);   // at its cap: none added (the random numbers are drawn all the same)
            }
            else if (k == K_OTC) { var c = By(e, CP); m_Mols.Remove(c); m_Free.Add(c); var o = By(e, ORN); o.T = CIR; o.Bound = false; }
            else if (k == K_ORNT1)
            {
                var c = By(e, CIR); var o = By(e, ORN); c.C = 1; o.C = 0; c.Bound = o.Bound = false;
                c.X = e.X; c.Y = IMY + Ornt1Side; c.Z = e.Z; o.X = e.X; o.Y = IMY - Ornt1Side; o.Z = e.Z;
            }
            else if (k == K_ASS)
            {   // aspartate and ATP are resupplied
                foreach (var m in e.Job) if (m.T == ASP) Back(m);
                foreach (var m in e.Job) if (m.T == ATP) Back(m);
                var c = By(e, CIR); c.T = AS1; c.Bound = false;
            }
            else if (k == K_ASL) { var m = e.Job[0]; m.T = ARG; m.Bound = false; double ox = (R() - .5) * 60; Emit(FUM, sx, sy, sz, sx + ox, sy + 25, sz + 20); }
            else { var m = e.Job[0]; m.T = ORN; m.Bound = false; Urea++; double ox = (R() - .5) * 30; Emit(URE, sx, sy, sz, sx + ox, sy + 70, sz + 10); }
            e.Job.Clear();
        }

        /// <summary>evShow (line 560): a free text slot (or, for the tracked molecule, the first) shows the reaction at the enzyme
        /// for 3 film seconds.</summary>
        void ShowReaction(int k, double x, double y, double z, bool tracked)
        {
            int slot = -1; for (int i = 0; i < 3; i++) if (m_Now >= m_Ev[i].Until) { slot = i; break; }
            if (slot < 0 && tracked) slot = 0;
            if (slot < 0) return;
            m_Ev[slot].Until = m_Now + 3;
            var l = m_Ev[slot].L; if (l == null) return;
            l.Text = tracked ? m_TrText[k] ?? (m_TrText[k] = "<color=#35E0FF>" + RText[k] + "</color>") : RText[k]; l.Pos = new Vector3((float)x, (float)y, (float)z); l.Hidden = false;
        }
        readonly string[] m_TrText = new string[6];

        void AddFlash(double x, double y, double z)
        {
            if (m_NFlash == m_Flash.Length) { Array.Copy(m_Flash, 1, m_Flash, 0, m_NFlash - 1); m_NFlash--; }   // full: the oldest goes
            m_Flash[m_NFlash++] = new Flash { X = x, Y = y, Z = z, Life = FlashLife };
        }

        // ---- drawing (drawSim, line 347) --------------------------------------------------------------------------------------

        public override void Draw(float clock, float dt) { if (m_Ready) DrawCore(clock, dt); }

        public void DrawCore(float clock, float dt)
        {
            m_Now = clock;
            for (int i = 0; i < NS; i++) m_Cnt[i] = 0;
            double tw = (m_Us ? TumbleUs : TumbleMs) * Math.Sqrt(Math.Max(0f, dt) * 60.0);   // per 1/60 s frame on the page: a random walk in time
            var sh = Show;
            foreach (var m in m_Mols)
            {
                // (the page's slow tumble is still computed - the random stream stays the page's - but never drawn: CellShow)
                if (!m.Bound) { double a = Gauss() * tw, b = Gauss() * tw, c = Gauss() * tw; Mul(ref m.Qx, ref m.Qy, ref m.Qz, ref m.Qw, a, b, c); }
                long sig = ((long)m.T * 8 + m.C) * 2 + (m.Bound ? 1 : 0);
                sh.Pose(ref m.H, sig, m.X, m.Y, m.Z, m.Qx, m.Qy, m.Qz, m.Qw, out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow);
                Put(m.T, px, py, pz, ox, oy, oz, ow);
            }
            foreach (var q in m_Prod)
            {
                if (sh.Product(ref q.H, q.X, q.Y, q.Z, q.Qx, q.Qy, q.Qz, q.Qw, out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow))
                    Put(q.T, px, py, pz, ox, oy, oz, ow);
            }
            for (int i = 0; i < NS; i++) if (m_Draw[i] != null) m_Draw[i].Count = Mathf.Min(m_Cnt[i], m_Draw[i].Local.Length);
            if (m_Tr == null || !m_Mols.Contains(m_Tr)) { m_Tr = null; foreach (var x in m_Mols) if (x.T == ORN && x.C == 1) { m_Tr = x; break; } }
            if (m_Tr != null)
            {
                double tx = m_Tr.H.Has ? m_Tr.H.X : m_Tr.X, ty = m_Tr.H.Has ? m_Tr.H.Y : m_Tr.Y, tz = m_Tr.H.Has ? m_Tr.H.Z : m_Tr.Z;   // where it is drawn
                var p = new Vector3((float)tx, (float)ty, (float)tz);
                if (m_Tracker != null) { m_Tracker.Count = 1; SetTRS(ref m_Tracker.Local[0], tx, ty, tz, 0, 0, 0, 1, TrackerScale); m_Tracker.Opacity = .35f + .6f * sh.Pulse; }
                if (m_TrackLabel != null) m_TrackLabel.Pos = p;
                var tt = m_Film != null ? m_Film.TrackTrail : m_Trail;
                if (sh.Held) tt.Clear();   // held: it has no path to draw
                else
                {
                    if (tt.Count > 0 && Vector3.Distance(tt[tt.Count - 1], p) > TrailBreakNm) tt.Clear();
                    tt.Add(p); if (tt.Count > TrailPoints) tt.RemoveAt(0);
                }
            }
            else if (m_Tracker != null) m_Tracker.Count = 0;
            // the reaction bubbles: grow from 4 to 10 and fade over 0.7 s
            int nf = 0; float newest = 0f;
            for (int i = 0; i < m_NFlash; i++)
            {
                var f = m_Flash[i]; f.Life -= Mathf.Max(0f, dt); if (f.Life <= 0f) continue;
                m_Flash[nf++] = f; newest = Mathf.Max(newest, f.Life / FlashLife);
                if (m_FlashDraw != null) SetTRS(ref m_FlashDraw.Local[nf - 1], f.X, f.Y, f.Z, 0, 0, 0, 1, FlashFrom + FlashGrow * (1f - f.Life / FlashLife));
            }
            m_NFlash = nf;
            if (m_FlashDraw != null) { m_FlashDraw.Count = nf; m_FlashDraw.Opacity = newest; }
            for (int i = 0; i < 3; i++) if (m_Ev[i].L != null && !m_Ev[i].L.Hidden && m_Now >= m_Ev[i].Until) m_Ev[i].L.Hidden = true;
            for (int i = 0; i < 6; i++) if (m_Lit[i] != EdgeT[i] > 0) { m_Lit[i] = EdgeT[i] > 0; m_Dirty = true; }
            if (m_Dirty && m_PanelAcc >= PanelEvery) { m_PanelAcc = 0f; m_Dirty = false; BuildCounter(); }
        }

        void Put(int t, double x, double y, double z, double qx, double qy, double qz, double qw)
        {
            var d = m_Draw[t]; int cap = d != null ? d.Local.Length : 40;
            if (m_Cnt[t] >= cap) return;   // the page's NI: never more than the draw's slots
            if (d != null) SetTRS(ref d.Local[m_Cnt[t]], x, y, z, qx, qy, qz, qw, 1f);
            m_Cnt[t]++;
        }

        /// <summary>Matrix4.compose(p, q, s) as three.js writes it (column-major, the film's right-handed frame).</summary>
        static void SetTRS(ref Matrix4x4 o, double px, double py, double pz, double qx, double qy, double qz, double qw, float s)
        {
            double x2 = qx + qx, y2 = qy + qy, z2 = qz + qz, xx = qx * x2, xy = qx * y2, xz = qx * z2, yy = qy * y2, yz = qy * z2, zz = qz * z2, wx = qw * x2, wy = qw * y2, wz = qw * z2;
            o.m00 = (float)(1 - (yy + zz)) * s; o.m10 = (float)(xy + wz) * s; o.m20 = (float)(xz - wy) * s; o.m30 = 0;
            o.m01 = (float)(xy - wz) * s; o.m11 = (float)(1 - (xx + zz)) * s; o.m21 = (float)(yz + wx) * s; o.m31 = 0;
            o.m02 = (float)(xz + wy) * s; o.m12 = (float)(yz - wx) * s; o.m22 = (float)(1 - (xx + yy)) * s; o.m32 = 0;
            o.m03 = (float)px; o.m13 = (float)py; o.m23 = (float)pz; o.m33 = 1;
        }

        // ---- the counter panel (drawCyc, line 359-368) ---------------------------------------------------------------------------

        static readonly int[] NodeT = { ORN, CIR, AS1, ARG };
        static readonly string[] NodeName = { "ornithine", "citrulline", "argininosuccinate", "arginine" };
        static readonly int[] NodeEdge = { K_ARG, K_OTC, K_ASS, K_ASL };   // the step that makes each node (lit while it runs)

        void BuildCounter()
        {
            var b = m_Sb; b.Clear();
            b.Append("<b>urea cycle</b>  <alpha=#BB>mitochondrion | cytosol<alpha=#FF>\n<size=85%>");
            for (int i = 0; i < 4; i++)
            {
                int t = NodeT[i]; bool tr = m_Tr != null && m_Tr.T == t, lit = EdgeT[NodeEdge[i]] > 0;
                if (tr) b.Append("<color=#35E0FF>"); else if (lit) b.Append("<color=#FFFFFF>");
                b.Append(NodeName[i]).Append(" <b>").AppendNum(SpeciesCount(t)).Append("</b>");
                if (tr || lit) b.Append("</color>");
                b.Append(i == 1 ? "\n" : i < 3 ? "   " : "\n");
            }
            b.Append(EdgeT[K_CPS1] > 0 ? "<color=#FFFFFF>" : "<color=#E8EEF5>").Append("CPS1 -> CP </color><b><color=#FF8AC2>").AppendNum(SpeciesCount(CP)).Append("</color></b>");
            b.Append(EdgeT[K_ORNT1] > 0 ? "   <color=#FFFFFF>ORNT1</color>\n" : "   <color=#FF8AC2>ORNT1</color>\n");
            b.Append("urea made <b><color=#5FD3C4>").AppendNum(Urea).Append("</color></b>\n");
            if (m_Tr != null) b.Append("<color=#35E0FF><b>tracked: ").Append(m_Name[m_Tr.T]).Append(" - ").AppendNum(TrackSteps).Append(" steps - ").AppendNum(TrackLaps).Append(" laps</b></color>\n");
            b.Append("<alpha=#BB>reactions at each step (flow) - 2D reference<alpha=#FF>\n");
            for (int i = 0; i < 6; i++) { b.Append(StepShort[i]).Append(" <b>").AppendNum(Flux[i]).Append("</b>"); if (i < 5) b.Append("   "); }
            m_CounterVer++;
        }
    }
}
