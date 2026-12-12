using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The beta-oxidation film's own simulation: a port of pathways/beta-oxidation/site/app.html (v7, sha256 216611f7...)
    /// lines 285-347 (simStep, arrive, release, finish, drawSim, drawCyc), same rules, same numbers, same two time scales. The
    /// box is the edge of the mitochondrion just under the cut plane (nm, mitochondrion frame = the slab frame): cytosol and
    /// the lipid droplet's surface | outer membrane (r = 250) | intermembrane space | inner boundary membrane (r = 232) | matrix.
    ///
    ///  - 1 microsecond of real time per second: every molecule is a random walk with D = 1.5e-10 m2/s (Partikian et al. 1998);
    ///    a step into a membrane, a wall or the droplet is rejected (the molecule stays where it was). No reactions start.
    ///  - 20 milliseconds of real time per second: each free enzyme meets one of its free substrates by chance at
    ///    kcat x n / (n + 1) x real dt (kcat 15 /s for every enzyme, CPT1B x 0.15 because it controls the flux; the page calls
    ///    both order of magnitude / illustrative). The chosen molecule travels to the enzyme (45 nm per film second; the enzyme
    ///    is reserved for it), is held 1 film second (the trifunctional protein: 2 s, three steps at once) and is let go nearby,
    ///    changed. Everything else drifts slowed and smooth (14 nm per film second), as the page says on screen.
    ///  - The shuttle: palmitate (cytosol) -ACSL1-> palmitoyl-CoA -CPT1B-> palmitoylcarnitine -VDAC-> intermembrane space
    ///    -CACT-> matrix -CPT2-> C16 acyl-CoA; then four steps a round (acyl-CoA dehydrogenase: FADH2, electrons to ETF;
    ///    hydratase; 3-hydroxyacyl-CoA dehydrogenase: NADH; thiolase: acetyl-CoA, chain - 2 C) until C4 gives two acetyl-CoA;
    ///    the last acetyl-CoA condenses at citrate synthase and a new palmitate leaves the droplet. Nothing is added or removed:
    ///    the 29 molecules of the page change kind. Products (electron pairs, NADH, acetyl-CoA) fly to ETF / complex I / CS.
    ///
    /// The random sequence is the page's own: mulberry32 seeded 9 (r5), started where the page's scene build leaves it (520
    /// draws), so that with the page's frame steps it runs the page's own trajectory (checked against the page run in Node:
    /// scratchpad sims/run_sim.mjs). Starting molecules, enzymes and sites come from film.json "sim" (the page's own objects).
    ///
    /// Differences from the page, all of presentation, none of the rules: the per-frame tumble (0.05 rad a frame) and the
    /// flash life (1/60 a frame) are scaled by the frame time, so 72 Hz looks like the page's 60 Hz; the flash bubbles share one
    /// opacity (the newest); products are not emitted beyond the slot caps (see Init); the tracked molecule's trail is written to
    /// CellularFilm.TrackTrail (drawn by the app only for Krebs today).
    /// </summary>
    public sealed class CellFilmSimBetaOxidation : CellFilmSim
    {
        /// <summary>HOOK: the film's parsed film.json. The loader does not keep it yet: set this before CellularFilm.Load, or give
        /// CellularFilm `public object Json;` and say `Json = j;` in LoadFilm (it is then found by name in Init).</summary>
        public static object FilmJson;
        /// <summary>true: products (electron pairs, NADH, acetyl-CoA on their way) are not emitted while their draw holds its slot
        /// cap (lod.budget.suggestedCaps). The counters do not change. false: the page's own limit (CAP = 24 a kind) only.</summary>
        public static bool UseSlotCaps = true;
        /// <summary>The page's r5 = rng(9) has produced this many numbers when its scene build ends (measured: sims/run_sim.mjs).</summary>
        public const int PageRngDrawsAtBuild = 520;

        // ---- the page's numbers (app.html line) ----------------------------------------------------------------------------
        const double D_NM2_PER_S = 1.5e8, MS = 20, KCAT = 15, HOLD = 1, SLOW = .15;      // 286-287 (also film.json sim.params)
        const double ArriveNm = 1.5, ToEnzymeNmPerS = 45, DriftNmPerS = 14, GoalNm = 2;    // 295-296
        const double BoundJitterNm = 1.2, ReleaseFrom = 3, ReleaseTo = 40, ReleaseStep = 1.5;   // 306-307
        const double ProdRate = 1.6, ProdNextNm = 1.5;                                     // 299
        const double LifeE = 3.2, LifeNai = 2.6, LifeAco = 2.6;                            // 314-318
        const float FlashLife = .7f, FlashFrom = 5f, FlashGrow = 5f, TrackerScale = 2.6f;  // 302, 325, 334
        const double TumbleRad = .05;                                                      // 330: per 1/60 s frame
        const int TrailPoints = 90;                                                        // 333
        const float PanelEvery = .12f, EdgeFade = 1.2f;                                    // 341
        double BX0, BX1, BY0, BY1, ZH, RIn, ROut, MT, LDx, LDy, LDz, RLDN;                 // 213, 201: film.json sim.compartments

        // molecule kinds (page m.k) and compartments
        const int PLM = 0, PKZ = 1, PCC = 2, PCI = 3, PCM = 4, ACYL = 5, ACO = 6, CAR = 7, COA = 8;
        static readonly string[] KindKey = { "plm", "pkz", "pcc", "pci", "pcm", "acyl", "aco", "car", "coa" };
        const int MAT = 0, IMS = 1, CYT = 2;
        // the drawn kinds (page TINT keys in insertion order + E; line 266, 278-279)
        static readonly string[] Cid = { "152", "PLM", "PKZ", "PCAR", "MYA", "DCC", "MFK", "CO8", "HXC", "BCO", "COO", "3HC", "CAA", "ACO", "COA", "NAI", "E" };
        const int C_CAR = 0, C_PLM = 1, C_PKZ = 2, C_PCAR = 3, C_BCO = 9, C_ACO = 13, C_COA = 14, C_NAI = 15, C_E = 16, NC = 17;
        static int AcylCid(int n, int sub) => n == 16 ? C_PKZ : n == 14 ? 4 : n == 12 ? 5 : n == 10 ? 6 : n == 8 ? 7 : n == 6 ? 8 : n == 4 ? C_BCO + sub : -1;   // 264
        // enzymes (line 223, 303)
        static readonly string[] EnzKey = { "acsl1", "cpt1b", "vdac", "cact", "cpt2", "vlcad", "tfp", "mcad", "scad", "echs1", "hadh", "acaa2", "cs" };
        static readonly string[] EnzName = { "ACSL1", "CPT1B", "VDAC pore", "CACT carrier", "CPT2", "VLCAD", "trifunctional protein", "MCAD", "SCAD", "crotonase", "HADH", "thiolase", "citrate synthase" };
        static readonly string[] Extra = { " (ATP -> AMP + PPi)", " + CoA", " (into the intermembrane space)", " (into the matrix; carnitine out)", " + carnitine",
            " + FADH2 on the enzyme", " + NADH + acetyl-CoA", " + FADH2 on the enzyme", " + FADH2 on the enzyme", "", " + NADH", " + acetyl-CoA", "" };   // 304
        const int E_ACSL1 = 0, E_CPT1B = 1, E_VDAC = 2, E_CACT = 3, E_CPT2 = 4, E_VLCAD = 5, E_TFP = 6, E_MCAD = 7, E_SCAD = 8, E_ECHS1 = 9, E_HADH = 10, E_ACAA2 = 11, E_CS = 12;
        static readonly string[] SubName = { "acyl", "enoyl", "3-hydroxyacyl", "3-ketoacyl" };
        // the counter panel (line 336-347)
        static readonly string[] StepText = { "1  -2 H -> FAD (on the enzyme)", "2  + H<sub>2</sub>O", "3  -2 H -> NADH", "4  + CoA -> acetyl-CoA, chain -2 C" };
        static readonly string[] FlowName = { "ACSL1", "CPT1", "pore", "CACT", "CPT2", "step 1", "step 2", "step 3", "step 4" };
        static readonly int[] ChainN = { 16, 14, 12, 10, 8, 6, 4 };

        sealed class Enz { public int Key; public double X, Y, Z, Busy; }
        sealed class Mol
        {
            public int K, N, Sub, C; public double X, Y, Z, Qx, Qy, Qz, Qw = 1, Bound;
            public Enz Tg, At; public bool HasG; public double Gx, Gy, Gz; public int Gc;
            public CellHeld H;   // what is drawn (CellShow: display only)
        }
        sealed class Prod { public int C; public double X, Y, Z, Qx, Qy, Qz, Qw, Life; public int NPath, Head; public double Ax, Ay, Az, Bx, By, Bz; public CellHeld H; }
        struct Flash { public double X, Y, Z; public float Life; }
        struct Ev { public CellularFilm.Label L; public double Until; }

        public CellRng Rng;
        readonly List<Mol> m_Mols = new List<Mol>(32);
        readonly List<Enz> m_Enz = new List<Enz>(32);
        readonly List<Prod> m_Prod = new List<Prod>(64), m_ProdFree = new List<Prod>(64);
        // the page has no limit on its flash bubbles; at most 7 are alive at once in its own run at 1x (sims/run_sim.mjs, 600 film s).
        // 8 slots (1,216 triangles each); when they are full the oldest goes.
        readonly Flash[] m_Flash = new Flash[8]; int m_NFlash;
        double[] m_Etf, m_Etfdh, m_Cs, m_C1;   // sites (x, y, z, ...)
        bool m_Us = true, m_Ready;
        CellularFilm m_Film;

        // counters (page: tot, events, flow, TR)
        public int AcetylCoA, Fadh2, Nadh, Palmitates, Events;
        public readonly int[] Flow = new int[9];
        public readonly float[] EdgeT = new float[4];
        public int TrackSteps, TrackRounds, TrackLaps;
        Mol m_Tr;

        // drawing
        readonly CellularFilm.Draw[] m_Draw = new CellularFilm.Draw[NC];
        readonly int[] m_Cnt = new int[NC], m_ProdCap = new int[NC];
        CellularFilm.Draw m_Tracker, m_FlashDraw; CellularFilm.Label m_TrackLabel;
        readonly Ev[] m_Ev = new Ev[3];   // behaviours.labels.reactionTexts: 3 slots, 3 film seconds
        double m_Now;
        readonly Dictionary<long, string> m_Text = new Dictionary<long, string>();
        readonly StringBuilder m_Sb = new StringBuilder(1024);
        string m_Counter = ""; bool m_Dirty = true; float m_PanelAcc = 1f; readonly bool[] m_Lit = new bool[4];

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
            if (j == null) { Debug.LogWarning("[Cellular] beta-oxidation: film.json is not kept by the loader (CellFilmSimBetaOxidation.FilmJson / CellularFilm.Json): no simulation"); return; }
            try { Setup(j, PageRngDrawsAtBuild); Bind(film, j); }
            catch (Exception ex) { m_Ready = false; Debug.LogError("[Cellular] beta-oxidation: film.json sim data unusable, no simulation: " + ex.Message); }
        }

        static object G(object o, string k) => CellJson.Get(o, k);
        static double Nu(object o, string k) { var v = G(o, k); if (!(v is double d)) throw new System.IO.InvalidDataException("film.json sim: '" + k + "' missing"); return d; }
        static double[] V3(object a) { var l = CellJson.Arr(a); return new[] { CellJson.Num(l[0]), CellJson.Num(l[1]), CellJson.Num(l[2]) }; }
        static double[] V3List(object a) { var l = CellJson.Arr(a); var r = new double[l.Count * 3]; for (int i = 0; i < l.Count; i++) { var p = V3(l[i]); r[3 * i] = p[0]; r[3 * i + 1] = p[1]; r[3 * i + 2] = p[2]; } return r; }

        /// <summary>The simulation state from film.json "sim" (the page's own molecules, enzymes and sites), and the random
        /// generator advanced by rngSkip draws. Public for the headless check.</summary>
        public void Setup(object json, int rngSkip)
        {
            var sim = G(json, "sim"); var cp = G(sim, "compartments"); var box = G(cp, "box");
            var bx = CellJson.Arr(G(box, "x")); var by = CellJson.Arr(G(box, "y"));
            BX0 = CellJson.Num(bx[0]); BX1 = CellJson.Num(bx[1]); BY0 = CellJson.Num(by[0]); BY1 = CellJson.Num(by[1]); ZH = Nu(box, "zHalf");
            RIn = Nu(cp, "RI"); ROut = Nu(cp, "RO"); MT = Nu(cp, "MT"); var ld = V3(G(cp, "dropletCentre")); LDx = ld[0]; LDy = ld[1]; LDz = ld[2]; RLDN = Nu(cp, "dropletRadius");
            foreach (var ej in CellJson.Arr(G(sim, "enzymes")))
            {
                int k = Array.IndexOf(EnzKey, CellJson.Str(G(ej, "key"))); var p = V3(G(ej, "bind"));
                if (k < 0) throw new System.IO.InvalidDataException("film.json sim.enzymes: unknown key " + CellJson.Str(G(ej, "key")));
                m_Enz.Add(new Enz { Key = k, X = p[0], Y = p[1], Z = p[2] });
            }
            var sites = G(sim, "sites");
            m_Etf = V3List(G(sites, "etf")); m_Etfdh = V3List(G(sites, "etfdh")); m_Cs = V3List(G(sites, "cs")); m_C1 = V3List(G(sim, "complexITips"));
            foreach (var mj in CellJson.Arr(G(sim, "molecules")))
            {
                int k = Array.IndexOf(KindKey, CellJson.Str(G(mj, "k"))); var p = V3(G(mj, "p")); var q = CellJson.Arr(G(mj, "q"));
                if (k < 0) throw new System.IO.InvalidDataException("film.json sim.molecules: unknown kind " + CellJson.Str(G(mj, "k")));
                string c = CellJson.Str(G(mj, "compartment"));
                m_Mols.Add(new Mol { K = k, N = (int)CellJson.Num(G(mj, "n")), Sub = (int)CellJson.Num(G(mj, "sub")), C = c == "mat" ? MAT : c == "ims" ? IMS : CYT,
                    X = p[0], Y = p[1], Z = p[2], Qx = CellJson.Num(q[0]), Qy = CellJson.Num(q[1]), Qz = CellJson.Num(q[2]), Qw = CellJson.Num(q[3]) });
            }
            for (int i = 0; i < 64; i++) m_ProdFree.Add(new Prod());
            Rng = new CellRng(9); for (int i = 0; i < rngSkip; i++) Rng.Next();
            for (int i = 0; i < NC; i++) m_ProdCap[i] = 24;
            m_Ready = true;
        }

        /// <summary>The film's draws: one per drawn kind (userData.cid; the electron pair by its code line), the tracker bubble, its
        /// label; three reaction texts and one bubble draw for the flashes are added (the page makes those at run time).</summary>
        void Bind(CellularFilm film, object j)
        {
            var caps = G(G(G(j, "lod"), "budget"), "suggestedCaps");
            foreach (var dj in CellJson.Arr(G(j, "draws")))
            {
                string id = CellJson.Str(G(dj, "id")); if (CellJson.Str(G(dj, "fade")) != "slab" || !film.DrawById.TryGetValue(id, out var d)) continue;
                string cid = CellJson.Str(G(G(dj, "userData"), "cid")), code = CellJson.Str(G(G(dj, "src"), "code"));
                int c = cid.Length > 0 ? Array.IndexOf(Cid, cid) : code.Contains("molMesh.E = m") ? C_E : -1;
                if (c >= 0)
                {
                    m_Draw[c] = d; d.Moves = true; d.NoMerge = true; d.Count = 0;
                    // slot caps (lod.budget.suggestedCaps: 2 x the most seen at the narration keys, at least 4, at most the capacity).
                    // Applied to what is ADDED (products); the molecules themselves are never hidden: the 29 of them are conserved.
                    int cap = 4; if (G(caps, id) is Dictionary<string, object> co && G(co, "cap") is double cv) cap = (int)cv;
                    m_ProdCap[c] = Mathf.Min(d.Local.Length, UseSlotCaps ? Mathf.Max(4, cap) : d.Local.Length);
                }
                else if (code.Contains("trSprite")) m_Tracker = d;
            }
            foreach (var l in film.Labels) if (l.Text == "tracked fatty acid") m_TrackLabel = l;
            for (int i = 0; i < 3; i++) { var l = new CellularFilm.Label { Text = " ", Frame = film.SimFrame, Fade = film.SlabLevel, Hidden = true }; film.Labels.Add(l); m_Ev[i].L = l; }
            if (m_Tracker != null)
            {
                m_Tracker.Moves = true; m_Tracker.NoMerge = true;
                var fd = new CellularFilm.Draw
                {
                    Name = "reaction bubble (app.html flash)", Frame = m_Tracker.Frame, Fade = m_Tracker.Fade, Mesh = m_Tracker.Mesh, Color = Color.white, Opacity = 1f,
                    Transparent = true, DepthWrite = false, Unlit = true, Bubble = true, Moves = true, NoMerge = true, Order = film.Draws.Count,
                    Local = new Matrix4x4[m_Flash.Length], Count = 0, Glow = new string[0], Mpb = new MaterialPropertyBlock(),
                };
                fd.Radius = (fd.Mesh.bounds.extents.magnitude + fd.Mesh.bounds.center.magnitude) * (FlashFrom + FlashGrow);
                film.Draws.Add(fd); m_FlashDraw = fd;
            }
        }

        /// <summary>For the headless check: the counters and kinds, as the page's __sim debug hook prints them.</summary>
        public int MoleculeCount => m_Mols.Count;
        /// <summary>For the headless check: sum of x + 2y + 3z over the molecules (compared with the page's to 1e-9 nm), and how many are held.</summary>
        public double PositionChecksum() { double s = 0; foreach (var m in m_Mols) s += m.X + 2 * m.Y + 3 * m.Z; return s; }
        public int BoundCount() { int n = 0; foreach (var m in m_Mols) if (m.Bound > 0) n++; return n; }
        public int ProductCount => m_Prod.Count;
        public int ChainCount(int n) { int c = 0; foreach (var m in m_Mols) if (m.K == ACYL && m.N == n) c++; return c; }
        public string TrackedKind => m_Tr == null ? "" : KindKey[m_Tr.K] + (m_Tr.K == ACYL ? m_Tr.N.ToString() : "");
        public int DrawnNow(int cid) => m_Cnt[cid];
        public static int CidIndex(string cid) => Array.IndexOf(Cid, cid);

        static readonly string[] FlowKey = { "ACSL1", "CPT1", "pore", "CACT", "CPT2", "step1", "step2", "step3", "step4" };   // sim-keys.json flow.* (FlowName order)
        /// <summary>The page's counters by their sim-keys.json names (chain rows, tot, events, flow, TR).</summary>
        public override bool TryCounter(string key, out double value)
        {
            value = 0;
            if (key.StartsWith("chain.C", StringComparison.Ordinal)) { if (!int.TryParse(key.Substring(7), out int n) || Array.IndexOf(ChainN, n) < 0) return false; value = ChainCount(n); return true; }
            if (key.StartsWith("flow.", StringComparison.Ordinal)) { int k = Array.IndexOf(FlowKey, key.Substring(5)); if (k < 0) return false; value = Flow[k]; return true; }
            switch (key)
            {
                case "acetylCoAMade": value = AcetylCoA; return true;
                case "fadh2Made": value = Fadh2; return true;
                case "nadhMade": value = Nadh; return true;
                case "palmitatesFinished": value = Palmitates; return true;
                case "reactionsInAll": value = Events; return true;
                case "tracked.steps": value = TrackSteps; return true;
                case "tracked.round": value = m_Tr != null && m_Tr.K == ACYL ? Math.Min(7, TrackRounds + 1) : 0; return true;   // the panel's "round r of 7"; 0 = on the way in
                case "tracked.finished": value = TrackLaps; return true;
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
        static double Dist(double ax, double ay, double az, double bx, double by, double bz) { double dx = ax - bx, dy = ay - by, dz = az - bz; return Math.Sqrt(dx * dx + dy * dy + dz * dz); }
        static int CompOf(Mol m) => m.K == ACYL || m.K == PCM || m.K == ACO ? MAT : m.K == PCI ? IMS : m.K == CAR || m.K == COA ? m.C : CYT;   // 265
        static int CidOf(Mol m) => m.K == ACYL ? AcylCid(m.N, m.Sub) : m.K == PLM ? C_PLM : m.K == PKZ ? C_PKZ : m.K == ACO ? C_ACO : m.K == CAR ? C_CAR : m.K == COA ? C_COA : C_PCAR;   // 264
        /// <summary>enzFor(m).includes(key) (line 266-267).</summary>
        static bool Takes(Mol m, int e)
        {
            switch (m.K)
            {
                case PLM: return e == E_ACSL1; case PKZ: return e == E_CPT1B; case PCC: return e == E_VDAC; case PCI: return e == E_CACT; case PCM: return e == E_CPT2; case ACO: return e == E_CS;
                case ACYL:
                    if (m.Sub == 0) return m.N >= 14 ? e == E_VLCAD : m.N == 12 ? e == E_VLCAD || e == E_MCAD : m.N >= 8 ? e == E_MCAD : m.N == 6 ? e == E_MCAD || e == E_SCAD : e == E_SCAD;
                    return m.N >= 12 ? e == E_TFP : e == (m.Sub == 1 ? E_ECHS1 : m.Sub == 2 ? E_HADH : E_ACAA2);
                default: return false;
            }
        }
        bool InComp(double x, double y, double z, int c)   // line 268-269
        {
            if (x < BX0 || x > BX1 || y < BY0 || y > BY1 || Math.Abs(z) > ZH) return false;
            double r = Hypot(x, y);
            return c == MAT ? r < RIn - MT / 2 - 1 : c == IMS ? r > RIn + MT / 2 + 1 && r < ROut - MT / 2 - 1 : r > ROut + MT / 2 + 1 && Dist(x, y, z, LDx, LDy, LDz) > RLDN + 1.5;
        }
        void RandIn(int c, out double x, out double y, out double z)   // line 270
        {
            do { x = c == MAT ? BX0 + R() * (RIn - BX0) : c == IMS ? 210 + R() * 40 : 232 + R() * 58; y = BY0 + R() * (BY1 - BY0); z = (R() - .5) * 2 * ZH; }
            while (!InComp(x, y, z, c));
        }
        static string NameOf(Mol m) => m.K == ACYL ? "C" + m.N + " " + SubName[m.Sub] + "-CoA" : m.K == PLM ? "palmitate" : m.K == PKZ ? "palmitoyl-CoA" : m.K == ACO ? "acetyl-CoA" : "palmitoylcarnitine";   // 302
        static int StateCode(Mol m) => m.K == ACYL ? 16 + m.N * 4 + m.Sub : m.K;
        readonly Dictionary<int, string> m_Names = new Dictionary<int, string>();
        string NameCached(Mol m) { int k = StateCode(m); if (!m_Names.TryGetValue(k, out var s)) m_Names[k] = s = NameOf(m); return s; }

        // ---- one step (simStep, line 291) ---------------------------------------------------------------------------------------

        public override void Step(float dtFilm, bool microseconds) { if (m_Ready) StepCore(dtFilm, microseconds); }

        public void StepCore(double dt, bool us)
        {
            m_Us = us; m_Now += dt;
            double realDt = dt * (us ? 1e-6 : MS * 1e-3);
            for (int i = 0; i < m_Mols.Count; i++)
            {
                var m = m_Mols[i];
                if (m.Bound > 0) { m.Bound -= dt; if (m.Bound <= 0) Finish(m); continue; }
                int c = CompOf(m);
                if (us)
                {
                    // random walk; a step into a membrane or wall is rejected
                    double s = Math.Sqrt(2 * D_NM2_PER_S * realDt), tx = m.X + Gauss() * s, ty = m.Y + Gauss() * s, tz = m.Z + Gauss() * s;
                    if (InComp(tx, ty, tz, c)) { m.X = tx; m.Y = ty; m.Z = tz; }
                }
                else if (m.Tg != null)
                {
                    // on its way to the enzyme that it will bind
                    var e = m.Tg; double dd = Dist(m.X, m.Y, m.Z, e.X, e.Y, e.Z);
                    if (dd < ArriveNm) Arrive(m);
                    else { double vx = e.X - m.X, vy = e.Y - m.Y, vz = e.Z - m.Z, l = Math.Sqrt(vx * vx + vy * vy + vz * vz), inv = 1 / (l == 0 ? 1 : l), st = Math.Min(dd, dt * ToEnzymeNmPerS); m.X += vx * inv * st; m.Y += vy * inv * st; m.Z += vz * inv * st; }
                }
                else
                {
                    // the simulation's slow drift (real motion at this time scale would be a blur: drawn held, CellShow, SYNC.md 5)
                    if (!m.HasG || m.Gc != c || Dist(m.X, m.Y, m.Z, m.Gx, m.Gy, m.Gz) < GoalNm) { RandIn(c, out m.Gx, out m.Gy, out m.Gz); m.HasG = true; m.Gc = c; }
                    double vx = m.Gx - m.X, vy = m.Gy - m.Y, vz = m.Gz - m.Z, l = Math.Sqrt(vx * vx + vy * vy + vz * vz), inv = 1 / (l == 0 ? 1 : l), k = dt * DriftNmPerS;
                    double tx = vx * inv * k + m.X, ty = vy * inv * k + m.Y, tz = vz * inv * k + m.Z;
                    if (InComp(tx, ty, tz, c)) { m.X = tx; m.Y = ty; m.Z = tz; } else m.HasG = false;
                }
            }
            if (!us)
                for (int i = 0; i < m_Enz.Count; i++)
                {
                    var e = m_Enz[i];
                    if (e.Busy > 0) { e.Busy -= dt; continue; }
                    int n = 0; bool trIn = false;
                    foreach (var m in m_Mols) if (m.Bound <= 0 && m.Tg == null && Takes(m, e.Key)) { n++; if (m == m_Tr) trIn = true; }
                    if (n > 0 && R() < KCAT * (e.Key == E_CPT1B ? SLOW : 1) * ((double)n / (n + 1)) * realDt)
                    {
                        Mol pick = null;
                        if (m_Tr != null && trIn && R() < .5) pick = m_Tr;
                        else { int want = (int)Math.Floor(R() * n), seen = 0; foreach (var m in m_Mols) if (m.Bound <= 0 && m.Tg == null && Takes(m, e.Key)) { if (seen++ == want) { pick = m; break; } } }
                        e.Busy = 1e9; pick.Tg = e;   // start(): a chance meeting is drawn; the molecule heads for this enzyme, which is reserved for it
                    }
                }
            for (int i = m_Prod.Count - 1; i >= 0; i--)
            {
                var q = m_Prod[i]; q.Life -= dt;
                if (q.Life <= 0) { m_Prod.RemoveAt(i); m_ProdFree.Add(q); continue; }
                double a = Math.Min(1, dt * ProdRate), px = q.Head == 0 ? q.Ax : q.Bx, py = q.Head == 0 ? q.Ay : q.By, pz = q.Head == 0 ? q.Az : q.Bz;
                q.X += (px - q.X) * a; q.Y += (py - q.Y) * a; q.Z += (pz - q.Z) * a;
                if (q.NPath - q.Head > 1 && Dist(q.X, q.Y, q.Z, px, py, pz) < ProdNextNm) q.Head++;
            }
            for (int i = 0; i < 4; i++) { bool was = EdgeT[i] > 0; EdgeT[i] = Mathf.Max(0f, EdgeT[i] - (float)dt * EdgeFade); if (was != EdgeT[i] > 0) m_Dirty = true; }
            m_PanelAcc += (float)dt;
        }

        void Arrive(Mol m)   // line 306
        {
            var e = m.Tg; double hold = e.Key == E_TFP ? 2 * HOLD : HOLD; m.Tg = null; e.Busy = hold; m.Bound = hold; m.At = e;
            double gx = Gauss(), gy = Gauss(), gz = Gauss(); m.X = e.X + gx * BoundJitterNm; m.Y = e.Y + gy * BoundJitterNm; m.Z = e.Z + gz * BoundJitterNm;
            AddFlash(e.X, e.Y, e.Z);
        }

        void Release(Mol m, Enz e)   // line 307
        {
            int c = CompOf(m); m.HasG = false;
            if (m.K != PLM)
                for (double r = ReleaseFrom; r < ReleaseTo; r += ReleaseStep)
                {
                    double gx = Gauss(), gy = Gauss(), gz = Gauss(), tx = e.X + gx * r, ty = e.Y + gy * r, tz = e.Z + gz * r;
                    if (InComp(tx, ty, tz, c)) { m.X = tx; m.Y = ty; m.Z = tz; return; }
                }
            RandIn(c, out m.X, out m.Y, out m.Z);
        }

        void Nearest(double[] list, double x, double y, double z, out double bx, out double by, out double bz)   // line 308
        {
            int best = 0; for (int i = 1; i * 3 < list.Length; i++) if (!(Dist(list[3 * best], list[3 * best + 1], list[3 * best + 2], x, y, z) < Dist(list[3 * i], list[3 * i + 1], list[3 * i + 2], x, y, z))) best = i;
            bx = list[3 * best]; by = list[3 * best + 1]; bz = list[3 * best + 2];
        }

        void Emit(int c, Enz e, Mol m, double ax, double ay, double az, int nPath, double bx, double by, double bz, double life)
        {
            if (UseSlotCaps)
            {
                int now = 0; foreach (var o in m_Mols) if (CidOf(o) == c) now++; foreach (var o in m_Prod) if (o.C == c) now++;
                if (now >= m_ProdCap[c]) return;   // that kind's draw holds its cap: this one is not shown (the counters still count it)
            }
            var q = m_ProdFree.Count > 0 ? m_ProdFree[m_ProdFree.Count - 1] : new Prod(); if (m_ProdFree.Count > 0) m_ProdFree.RemoveAt(m_ProdFree.Count - 1);
            q.C = c; q.X = e.X; q.Y = e.Y; q.Z = e.Z; q.Qx = m.Qx; q.Qy = m.Qy; q.Qz = m.Qz; q.Qw = m.Qw; q.Life = life;
            q.NPath = nPath; q.Head = 0; q.Ax = ax; q.Ay = ay; q.Az = az; q.Bx = bx; q.By = by; q.Bz = bz; q.H.Has = false;
            m_Prod.Add(q);
        }

        void RefStep(int i) { EdgeT[i] = 1; Flow[5 + i]++; }   // line 338

        void Finish(Mol m)   // line 309-320
        {
            var e = m.At; Events++; if (e.Key <= E_CPT2) Flow[e.Key]++; m_Dirty = true;
            string beforeName = NameCached(m); long key0 = ((long)e.Key * 128 + StateCode(m)) * 128;
            if (m.K == PLM) m.K = PKZ;                                  // ACSL1: palmitate + CoA + ATP -> palmitoyl-CoA + AMP + PPi
            else if (m.K == PKZ) m.K = PCC;                             // CPT1B: palmitoyl-CoA + carnitine -> palmitoylcarnitine + CoA
            else if (m.K == PCC) m.K = PCI;                             // through the VDAC pore into the intermembrane space
            else if (m.K == PCI) m.K = PCM;                             // CACT: palmitoylcarnitine in, free carnitine out
            else if (m.K == PCM) { m.K = ACYL; m.N = 16; m.Sub = 0; }   // CPT2: back to palmitoyl-CoA, now in the matrix
            else if (m.K == ACO) { Palmitates++; m.K = PLM; if (m == m_Tr) { TrackLaps++; TrackRounds = 0; } }   // the last acetyl-CoA condenses at citrate synthase; a new palmitate leaves the droplet
            else
                for (int i = e.Key == E_TFP ? 3 : 1; i > 0; i--)
                {
                    RefStep(m.Sub);
                    if (m.Sub == 0)
                    {   // step 1: acyl-CoA dehydrogenase, FAD -> FADH2 (stays on the enzyme; the electrons go on via ETF)
                        Fadh2++; m.Sub = 1; Nearest(m_Etf, e.X, e.Y, e.Z, out double ax, out double ay, out double az);
                        Emit(C_E, e, m, ax, ay, az, 2, m_Etfdh[0], m_Etfdh[1], m_Etfdh[2], LifeE);
                    }
                    else if (m.Sub == 1) m.Sub = 2;                     // step 2: hydratase adds water
                    else if (m.Sub == 2)
                    {   // step 3: 3-hydroxyacyl-CoA dehydrogenase, NAD+ -> NADH
                        Nadh++; m.Sub = 3; Nearest(m_C1, e.X, e.Y, e.Z, out double ax, out double ay, out double az);
                        Emit(C_NAI, e, m, ax, ay, az, 1, 0, 0, 0, LifeNai);
                    }
                    else
                    {   // step 4: thiolase; acetoacetyl-CoA (C4) gives two acetyl-CoA
                        AcetylCoA++; if (m == m_Tr) TrackRounds++; Emit(C_ACO, e, m, m_Cs[0], m_Cs[1], m_Cs[2], 1, 0, 0, 0, LifeAco);
                        if (m.N == 4) { AcetylCoA++; m.K = ACO; } else { m.N -= 2; m.Sub = 0; }
                    }
                }
            ShowReaction(e, key0 + StateCode(m), beforeName, m, m == m_Tr);
            Release(m, e); if (m == m_Tr) { TrackSteps++; m_Film?.TrackTrail.Clear(); }
        }

        /// <summary>evShow (line 548): a free text slot (or, for the tracked molecule, the first) shows "enzyme: before -> after"
        /// at the enzyme for 3 film seconds. The texts are made once per kind of reaction.</summary>
        void ShowReaction(Enz e, long key, string beforeName, Mol m, bool tracked)
        {
            if (!m_Text.TryGetValue(key, out string text))
            {
                text = e.Key == E_CS ? "citrate synthase: acetyl-CoA + oxaloacetate -> citrate" : EnzName[e.Key] + ": " + beforeName + " -> " + (m.K == ACO ? "2 acetyl-CoA" : NameCached(m) + Extra[e.Key]);
                m_Text[key] = text;
            }
            int slot = -1; for (int i = 0; i < 3; i++) if (m_Now >= m_Ev[i].Until) { slot = i; break; }
            if (slot < 0 && tracked) slot = 0;
            if (slot < 0) return;
            m_Ev[slot].Until = m_Now + 3;
            var l = m_Ev[slot].L; if (l == null) return;
            l.Text = tracked ? "<color=#35E0FF>" + text + "</color>" : text; l.Pos = new Vector3((float)e.X, (float)e.Y, (float)e.Z); l.Hidden = false;
        }

        void AddFlash(double x, double y, double z)
        {
            if (m_NFlash == m_Flash.Length) { Array.Copy(m_Flash, 1, m_Flash, 0, m_NFlash - 1); m_NFlash--; }   // full: the oldest goes
            m_Flash[m_NFlash++] = new Flash { X = x, Y = y, Z = z, Life = FlashLife };
        }

        // ---- drawing (drawSim, line 329) --------------------------------------------------------------------------------------

        public override void Draw(float clock, float dt) { if (m_Ready) DrawCore(clock, dt); }

        public void DrawCore(float clock, float dt)
        {
            m_Now = clock;
            for (int i = 0; i < NC; i++) m_Cnt[i] = 0;
            double tw = TumbleRad * Math.Sqrt(Math.Max(0f, dt) * 60.0);   // 0.05 rad a 1/60 s frame, as a random walk in time
            var sh = Show;
            for (int i = 0; i < m_Mols.Count; i++)
            {
                var m = m_Mols[i]; int id = CidOf(m);
                // (the page's tumble is still computed - the random stream stays the page's - but never drawn: CellShow)
                if (m_Us && m.Bound <= 0) { double a = Gauss() * tw, b = Gauss() * tw, c = Gauss() * tw; Tumble(m, a, b, c); }
                // a bound molecule is drawn AT its enzyme's site: the page's 1.2 nm random offset (BoundJitterNm) stays in the
                // simulation's state, not in the picture (SYNC.md section 6: a bound substrate does not vibrate)
                bool atSite = m.Bound > 0 && m.At != null;
                double x = atSite ? m.At.X : m.X, y = atSite ? m.At.Y : m.Y, z = atSite ? m.At.Z : m.Z;
                long sig = ((long)StateCode(m) * 4 + CompOf(m)) * 2 + (m.Bound > 0 ? 1 : 0);
                sh.Pose(ref m.H, sig, x, y, z, m.Qx, m.Qy, m.Qz, m.Qw, out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow);
                Put(id, px, py, pz, ox, oy, oz, ow);
            }
            foreach (var q in m_Prod)
            {
                if (sh.Product(ref q.H, q.X, q.Y, q.Z, q.Qx, q.Qy, q.Qz, q.Qw, out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow))
                    Put(q.C, px, py, pz, ox, oy, oz, ow);
            }
            for (int i = 0; i < NC; i++) if (m_Draw[i] != null) m_Draw[i].Count = Mathf.Min(m_Cnt[i], m_Draw[i].Local.Length);
            if (m_Tr == null) { foreach (var x in m_Mols) if (x.K == PLM) { m_Tr = x; break; } if (m_Tr == null && m_Mols.Count > 0) m_Tr = m_Mols[0]; }
            if (m_Tr != null)
            {
                double tx = m_Tr.H.Has ? m_Tr.H.X : m_Tr.X, ty = m_Tr.H.Has ? m_Tr.H.Y : m_Tr.Y, tz = m_Tr.H.Has ? m_Tr.H.Z : m_Tr.Z;   // where it is drawn
                var p = new Vector3((float)tx, (float)ty, (float)tz);
                if (m_Tracker != null) { m_Tracker.Count = 1; SetTRS(ref m_Tracker.Local[0], tx, ty, tz, 0, 0, 0, 1, TrackerScale); m_Tracker.Opacity = .35f + .6f * sh.Pulse; }
                if (m_TrackLabel != null) m_TrackLabel.Pos = p;
                if (m_Film != null) { var tt = m_Film.TrackTrail; if (sh.Held) tt.Clear(); else { tt.Add(p); if (tt.Count > TrailPoints) tt.RemoveAt(0); } }
            }
            // the reaction bubbles: grow from 5 to 10 and fade over 0.7 s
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
            for (int i = 0; i < 4; i++) if (m_Lit[i] != EdgeT[i] > 0) { m_Lit[i] = EdgeT[i] > 0; m_Dirty = true; }
            if (m_Dirty && m_PanelAcc >= PanelEvery) { m_PanelAcc = 0f; m_Dirty = false; BuildCounter(); }
        }

        void Put(int id, double x, double y, double z, double qx, double qy, double qz, double qw)
        {
            var d = m_Draw[id]; int cap = d != null ? d.Local.Length : 24;
            if (m_Cnt[id] >= cap) return;   // the page's CAP: never more than the draw's slots
            if (d != null) SetTRS(ref d.Local[m_Cnt[id]], x, y, z, qx, qy, qz, qw, 1f);
            m_Cnt[id]++;
        }

        /// <summary>m.q.multiply(new Quaternion().setFromEuler(new Euler(a, b, c))) - three.js, Euler order XYZ.</summary>
        static void Tumble(Mol m, double ax, double ay, double az)
        {
            double c1 = Math.Cos(ax / 2), c2 = Math.Cos(ay / 2), c3 = Math.Cos(az / 2), s1 = Math.Sin(ax / 2), s2 = Math.Sin(ay / 2), s3 = Math.Sin(az / 2);
            double bx = s1 * c2 * c3 + c1 * s2 * s3, by = c1 * s2 * c3 - s1 * c2 * s3, bz = c1 * c2 * s3 + s1 * s2 * c3, bw = c1 * c2 * c3 - s1 * s2 * s3;
            double x = m.Qx, y = m.Qy, z = m.Qz, w = m.Qw;
            m.Qx = x * bw + w * bx + y * bz - z * by; m.Qy = y * bw + w * by + z * bx - x * bz; m.Qz = z * bw + w * bz + x * by - y * bx; m.Qw = w * bw - x * bx - y * by - z * bz;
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

        // ---- the counter panel (drawCyc, line 339-347) ---------------------------------------------------------------------------

        void BuildCounter()
        {
            var b = m_Sb; b.Clear();
            b.Append("<b>2D reference: four steps, repeated 7 times</b>\n<size=85%>");
            for (int i = 0; i < ChainN.Length; i++)
            {
                int n = ChainN[i]; bool tr = m_Tr != null && m_Tr.K == ACYL && m_Tr.N == n;
                if (tr) b.Append("<color=#35E0FF>"); b.Append('C').AppendNum(n).Append(" <b>").AppendNum(ChainCount(n)).Append("</b>"); if (tr) b.Append("</color>");
                b.Append(i < ChainN.Length - 1 ? "   " : "\n");
            }
            for (int i = 0; i < 4; i++) b.Append(EdgeT[i] > 0 ? "<color=#FFFF88><b>" : "<alpha=#99>").Append(StepText[i]).Append(EdgeT[i] > 0 ? "</b></color>\n" : "<alpha=#FF>\n");
            b.Append("acetyl-CoA made <b><color=#5FD3C4>").AppendNum(AcetylCoA).Append("</color></b>   FADH<sub>2</sub> made <b><color=#5FD3C4>").AppendNum(Fadh2).Append("</color></b>\n");
            b.Append("NADH made <b><color=#5FD3C4>").AppendNum(Nadh).Append("</color></b>   palmitates finished <b><color=#5FD3C4>").AppendNum(Palmitates).Append("</color></b>\n");
            if (m_Tr != null)
            {
                string cid = Cid[CidOf(m_Tr)], nm = cid; if (m_Film != null && m_Film.Ligands.TryGetValue(cid, out var lg) && !string.IsNullOrEmpty(lg.Name)) nm = lg.Name;
                int cut = nm.IndexOf(" (", StringComparison.Ordinal); if (cut >= 0) nm = nm.Substring(0, cut);
                b.Append("<color=#35E0FF><b>tracked: ").Append(nm); if (m_Tr.K == ACYL) b.Append(", C").AppendNum(m_Tr.N);
                b.Append("</b>\n").AppendNum(TrackSteps).Append(" steps - ");
                if (m_Tr.K == ACYL) b.Append("round ").AppendNum(Math.Min(7, TrackRounds + 1)).Append(" of 7"); else b.Append("on the way in");
                b.Append(" - ").AppendNum(TrackLaps).Append(" finished</color>\n");
            }
            b.Append("<alpha=#BB>reactions run at each step (flow) - ").AppendNum(Events).Append(" in all<alpha=#FF>\n");
            for (int i = 0; i < 9; i++) { b.Append(FlowName[i]).Append(" <b>").AppendNum(Flow[i]).Append("</b>"); b.Append(i == 4 ? "\n" : i < 8 ? "   " : "\n"); }
            b.Append("<alpha=#BB>1 palmitate: 7 rounds -> 8 acetyl-CoA + 7 FADH<sub>2</sub> + 7 NADH");
            m_CounterVer++;
        }
    }
}
