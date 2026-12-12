using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The generic compartment engine of the generated films (data/films-gen: film.json "sim" + "network"), so that any
    /// generated film plays without film-specific C#. There is no page code for these films: the specification is film.json
    /// itself and data/films-gen/SIM.md (batch G1). The data team's reference, data/films-gen/tools/sim_ref.mjs, is this engine
    /// ported line by line to JavaScript (the same state machine, the same random stream, the same film clock): the two must
    /// stay equal, seed for seed (CellSimKeyCheck.RunFilm against &lt;film&gt;/sim-keys.json). The numbers film.json does not state
    /// are the urea-cycle page's (the generator says "as the urea-cycle film"): the constants below, each overridable by a key
    /// of the same name in sim.params.
    ///
    /// The box (nm, the slab level's frame) is made of the data's pieces (sim.compartments.regions): bands with their own x / z
    /// ranges (insets beside the box), sphere and tube lumens, membrane slabs (a membrane compartment: molecules move in x-z
    /// only), each band keeping out of the spheres, tubes and solids that are not its own; the y faces of a band find their
    /// neighbour at (x, z), across a planar membrane (sim.compartments.membranes, with an x range where given) or joined with
    /// none. Pieces of one compartment and the two sides of the pore membrane (sim.poreMembrane: VDAC, at sim.pores) are one
    /// pool, which is what a reaction's "X@region" names.
    ///
    ///  - Walk modes (sim.timeScales[m].motion "random walk..."): every free molecule is a random walk with D, reflected at
    ///    walls and membranes, through a VDAC pore within PoreNm, into a touching tube of its own compartment. A molecule closer
    ///    than 0.78 R to a free enzyme that takes it is held at 0.9 R; a full set reacts at once (sim.engine). A molecule meeting
    ///    a membrane that a carrier-less transport of its kind crosses goes through (it fires) or leaves the box.
    ///  - Drawn modes: each free enzyme copy draws one reaction per frame with probability kcat x rate x n/(n+3) x dt_real (n =
    ///    full input sets free in their pool, or in the enzyme's own sheet of a membrane compartment); the chosen molecules
    ///    drift to it along joined pieces, the pore, a tube's mouth (15 nm per film s, x1.7), it works busyFilmSeconds, then the
    ///    inputs become the outputs. rate = min(1, K) forwards and min(1, 1/K) backwards for a step with a sourced equilibrium
    ///    (reactions[].equilibrium), 1 for the rest (run as written).
    ///  - Outputs: resupplied inputs go back to the side of their piece; an output no reaction takes, or listed in
    ///    reactions[].transientOut, is a short-lived product; an output in another compartment than the enzyme's appears just
    ///    across the membrane, at the enzyme. A reaction does not start while a lasting output's kind is at its capacity
    ///    (network.metabolites[].cap). Hidden intermediates (network.hiddenSpecies, reactions[].hiddenIn / hiddenOut) are counted,
    ///    not drawn. Reactions marked simulated:false (protein-state steps) are not run; an onGranule step with no listed input
    ///    runs at kcat (the granule saturates it). Event molecules (sim.molecules[].event) stay where placed and take part in
    ///    nothing (with eventReacts: from their segment on). A blocked enzyme lets go of what it holds or waits for.
    ///  - The counter is network.counterPanel.counts (reaction ids); a panel node counts what is drawn of its species in its
    ///    region (bound molecules, products still drawn there) plus its hidden intermediates.
    ///
    /// Fixed seed (Seed), one random sequence; no allocation per frame except the panel text (rebuilt at most every 0.12 s).
    /// </summary>
    public sealed class CellFilmSimGeneric : CellFilmSim
    {
        /// <summary>The film's parsed film.json (CellFilmSims.Make sets it from CellularFilm.Json before Init).</summary>
        public static object FilmJson;
        /// <summary>The random seed (fixed; only the offline check runs other seeds).</summary>
        public static int Seed = 9;
        /// <summary>true: in a walk mode an enzyme that holds all its inputs reacts (sim.engine: "an enzyme reacts when all its
        /// inputs are bound"), and a carrier-less transport fires where its molecule meets the membrane.</summary>
        public static bool ReactAtContactInWalk = true;

        /// <summary>true when film.json asks for this engine (sim.engine starts "generic compartment engine").</summary>
        public static bool Handles(object json) => CellJson.Str(CellJson.Get(CellJson.Get(json, "sim"), "engine")).StartsWith("generic compartment engine", StringComparison.Ordinal);

        // ---- engine constants (the urea-cycle page's; sim.params may override each by name) -------------------------------------
        double PoreNm = 1.5, PoreEdge = .6, SideIn = 2, Jit = .5, Wander = .12, ToEnzymeFactor = 1.7, BindFrac = .78, SiteFrac = .9, ProdRate = .5, ProdSpread = 15;
        double TumbleUs = .05, TumbleMs = .012; const int TrailPoints = 140; const double TrailBreakNm = 12; const int MaxProducts = 64;
        const float PanelEvery = .5f, EdgeFade = 1.2f, TrackerScale = 2.6f;   // (panel text twice a second, as the app shows it: a new string 8 x a second was the steady GC of heme's molecules)
        // ---- from film.json sim.params ------------------------------------------------------------------------------------------
        double D, DRIFT, BUSY, PRODLIFE, KCAT0 = 10; int CAPK = 40; float FlashLife = .7f, FlashFrom = 4f, FlashTo = 10f;
        int EvSlots = 3; double EvSeconds = 3;

        // ---- geometry: the data's pieces ----------------------------------------------------------------------------------------
        const int KBand = 0, KSphere = 1, KTube = 2, KSlab = 3;
        const int HopPore = 0, HopOpen = 1, HopLat = 2, HopJump = 3;
        sealed class Excl { public int K; public double Cx, Cy, Cz, R, Z0, Z1; public double[] Lo, Hi; }
        sealed class Nb { public int H; public double Gap; public int Memb = -1; public bool Open, Pore; }
        sealed class Memb { public string Id; public double Y, Th; public bool HasX; public double X0, X1; }
        sealed class Shell { public string Id; public double Cx, Cy, Cz, R, Th, Z0, Z1; }   // a sphere (centre) or a tube (at = Cx, Cy; z range)
        sealed class Region
        {
            public int I, K, Kind, Pool, IdIx; public string Id, Name, Sid, Tid;
            public double X0, X1, Y0, Y1, Z0, Z1, Cx, Cy, Cz, Rad, Ax, Ay;
            public Excl[] Ex = new Excl[0]; public bool Simple;
            public Nb[] Up = new Nb[0], Dn = new Nb[0]; public int UpOut = -1, DnOut = -1; public int[] Lat = new int[0];
            public int[] FromUp = new int[0], FromDn = new int[0];
        }
        sealed class Hop { public int A, B, K; }
        double BX0, BX1, BZ0, BZ1; Region[] m_Reg; Memb[] m_Memb; Shell[] m_Sph, m_Tub; double[] m_Pores; int NP; int[][] m_PoolRegs; bool[] m_SlabPool;
        Hop[][] m_Hops; int m_NR; string m_PoreMemb;
        readonly Dictionary<string, int[]> m_RegById = new Dictionary<string, int[]>();

        // ---- network --------------------------------------------------------------------------------------------------------------
        sealed class Kind { public string Key, Name; public double Kcat, Rad; public bool Carrier; public int[] Rxs = new int[0]; public bool Blocked; public int Inactive; }
        sealed class Face { public int G, H = -1; public bool Up; public double Y; }
        sealed class Rx
        {
            public string Id, Text = "", TextTr = "", Short = ""; public int Kind = -1, Fwd = -1; public bool Transport, Leaves, Granule, Blocked, Counts, Back, HasEq; public double Rate = 1, K = 1;
            public int[] InT, InP, InR, InN; public bool[] InRes; public int[] OutT, OutP, OutR; public bool[] OutTr;
            public int[] HInH = new int[0], HInP = new int[0], HOutH = new int[0], HOutP = new int[0];
            public int[] Gain; public int NIn; public Face[] Faces; public bool PoreTransit; public int PtFrom, PtTo;
        }
        sealed class Site
        {
            public int Kind = -1, VRx = -1, Reg = -1, MembKind, Lo = -1, Hi = -1; public double X, Y, Z, Sx, Sy, Sz, Busy, JX, JY, JZ, Nx, Ny, Nz, Th; public bool Carrier, Waiting, HasJob;
            public int HeldRx = -1, WaitRx = -1, JobRx = -1; public int[] Sides = new int[0], Reach; public Face Face;
            public readonly List<Mol> Held = new List<Mol>(4), Wait = new List<Mol>(4), Job = new List<Mol>(4);
            // a two-state protein (behaviours.states): its pair, its copy there (the instance of draws A and B), when it last fired
            public CellularFilm.StatePair Pair; public int PairI = -1, Ord = -1; public double FiredAt = double.NegativeInfinity;
        }
        sealed class Mol
        {
            public int T, P, Reg; public double X, Y, Z, Qx, Qy, Qz, Qw = 1; public bool Bound, Cap, Dead, Fixed, Slab, EventReacts; public Site Go; public string Event;
            public int PathN, PathHead; public double[] Path; public int[] PathReg;
            public bool HasPath => PathN - PathHead > 0;
            public CellHeld H;   // what is drawn (CellShow: display only)
        }
        sealed class Prod { public int T, Reg; public double X, Y, Z, Tx, Ty, Tz, Qx, Qy, Qz, Qw, Life; public CellHeld H; }
        struct Flash { public double X, Y, Z; public float Life; }
        struct Ev { public CellularFilm.Label L; public double Until; }

        int NS, NH; string[] m_SpId, m_SpName, m_Hid; Kind[] m_Kind; Rx[] m_Rx; int[] m_PoreTransits; readonly List<Site> m_Sites = new List<Site>(48);
        readonly List<Mol> m_Mols = new List<Mol>(128), m_Spare = new List<Mol>(512), m_Reuse = new List<Mol>(8), m_Pick = new List<Mol>(64);
        readonly List<Prod> m_Prod = new List<Prod>(MaxProducts), m_ProdSpare = new List<Prod>(MaxProducts);
        int[] m_Cap, m_Total, m_Reserved, m_Free, m_Init, m_Hidden; readonly double[] m_PSum = new double[8]; readonly int[] m_PRx = new int[8];
        readonly List<string> m_Notes = new List<string>(), m_Skipped = new List<string>();

        // ---- time scales ---------------------------------------------------------------------------------------------------------
        string[] m_ModeKey, m_ClockText, m_Said, m_LevelLine; double[] m_ModeRs; bool[] m_ModeWalk; int m_DefMode, m_WalkMode;
        readonly Dictionary<string, int> m_ModeBySeg = new Dictionary<string, int>(); readonly Dictionary<string, string[]> m_BlockBySeg = new Dictionary<string, string[]>();
        int m_SegMode = -1, m_Mode = -1; bool m_LastWalk = true, m_Ready; double m_Now;

        // ---- drawing, tracker, panel -------------------------------------------------------------------------------------------
        sealed class Node { public string[] Ids; public int T = -1, Pool, Reg, IdIx; public int[] Ts, Hs; public string Label, RegId; }
        sealed class Edge { public int A, B, K; public string Key; }
        CellularFilm m_Film; CellularFilm.Draw[] m_Draw; int[] m_Cnt; CellularFilm.Draw m_Tracker, m_FlashDraw; CellularFilm.Label m_TrackLabel;
        readonly Flash[] m_Flash = new Flash[8]; int m_NFlash; Ev[] m_Ev;
        readonly List<Vector3> m_Trail = new List<Vector3>(TrailPoints + 1);
        Mol m_TrM; Prod m_TrQ; int m_TrT = -1, m_TrP = -1;
        string m_Title = "", m_CounterName = ""; Node[] m_Nodes; Edge[] m_Edges;
        readonly StringBuilder m_Sb = new StringBuilder(1536); string m_Counter = ""; int m_CounterVer, m_CounterStrVer; bool m_Dirty = true; float m_PanelAcc = 1f; bool[] m_Lit;
        readonly Dictionary<string, int> m_CounterKey = new Dictionary<string, int>();
        CellRng Rng;

        // ---- public state (counters; the headless check reads these) -------------------------------------------------------------
        public int Events, Transports, Made, Left, TrackSteps;
        public int[] Fired; public float[] EdgeT; public string Error = "";
        /// <summary>(made into a string only when something reads it - the self-test; the panel takes CounterSb)</summary>
        public override string CounterText { get { if (m_CounterStrVer != m_CounterVer) { m_CounterStrVer = m_CounterVer; m_Counter = m_Sb.ToString(); } return m_Counter; } }
        /// <summary>The counter panel's text as built (m1, 18 Nov: heme's steady frames took a 4 KB GC page now and then - the panel's
        /// string made anew twice a second, with every number in it a string of its own): the panel copies these characters, nothing
        /// is allocated. CounterVersion changes with each rebuild.</summary>
        public override StringBuilder CounterSb => m_CounterVer > 0 ? m_Sb : null;
        public override int CounterVersion => m_CounterVer;
        /// <summary>The current time scale's key (sim.timeScales), e.g. "us" or "ms".</summary>
        public string Mode => m_Mode >= 0 ? m_ModeKey[m_Mode] : "";
        /// <summary>What one second of film is in this time scale, e.g. "100 milliseconds of real time" (behaviours.sim.filmSecondIs).</summary>
        public string ClockText => m_Mode >= 0 ? m_ClockText[m_Mode] : "";
        /// <summary>The words the narration says for this time scale (sim.timeScales[m].said).</summary>
        public string SaidText => m_Mode >= 0 ? m_Said[m_Mode] : "";
        /// <summary>The line for the level readout, e.g. "molecules: 1 s of film = 1 microsecond of real time (random walk)".</summary>
        public string LevelLine => m_Mode >= 0 ? m_LevelLine[m_Mode] : "";
        public double RealSecondsPerFilmSecond => m_Mode >= 0 ? m_ModeRs[m_Mode] : 0;
        public bool Walk => m_Mode >= 0 && m_ModeWalk[m_Mode];
        public int MoleculeCount => m_Mols.Count;
        public int ProductCount => m_Prod.Count;
        public int ReactionCount => m_Rx == null ? 0 : m_Rx.Length;
        public string ReactionId(int r) => m_Rx[r].Id;
        public int SpeciesCount => NS;
        public string SpeciesId(int t) => m_SpId[t];
        public int PoolCount => NP;
        public string TrackedSpecies => m_TrM != null ? m_SpId[m_TrM.T] : m_TrQ != null ? m_SpId[m_TrQ.T] + " (leaving)" : "";
        /// <summary>The time scale index sim.modeBySeg gives the current segment (as Step resolves it).</summary>
        public string ResolvedMode(bool microseconds) => m_Ready ? m_ModeKey[ResolveMode(microseconds)] : "";

        // =====================================================================================================================
        // set-up
        // =====================================================================================================================

        public override void Init(CellularFilm film)
        {
            m_Film = film;
            object j = FilmJson ?? film.Json;
            if (j == null) { Error = "film.json is not kept by the loader (CellFilmSimGeneric.FilmJson / CellularFilm.Json)"; Debug.LogWarning("[Cellular] generic engine: " + Error + ": no simulation"); return; }
            try { Setup(j); Bind(film); m_Ready = true; }
            catch (Exception ex) { m_Ready = false; Error = ex.Message; Debug.LogError("[Cellular] generic engine: film.json sim data unusable, no simulation: " + ex.Message); }
        }

        static object G(object o, string k) => CellJson.Get(o, k);
        static string S(object o, string k) => CellJson.Str(G(o, k));
        static List<object> L(object o, string k) => G(o, k) as List<object> ?? new List<object>();
        static double Nu(object o, string k) { var v = G(o, k); if (!(v is double d)) throw new System.IO.InvalidDataException("film.json: '" + k + "' missing"); return d; }
        static double Opt(object o, string k, double def) => G(o, k) is double d ? d : def;
        static double[] Nums(object a) { var l = CellJson.Arr(a); var r = new double[l.Count]; for (int i = 0; i < r.Length; i++) r[i] = CellJson.Num(l[i]); return r; }
        static double[] NumsOr(object o, string k, double[] def) => G(o, k) is List<object> ? Nums(G(o, k)) : def;
        static bool Truthy(object o, string k) { var v = G(o, k); return v is bool b ? b : v is string s ? s.Length > 0 : v is double d ? d != 0 : v != null; }

        void Setup(object j)
        {
            var sim = G(j, "sim"); var net = G(j, "network"); var cp = G(sim, "compartments");
            if (sim == null || net == null || cp == null) throw new System.IO.InvalidDataException("film.json: no sim / network / sim.compartments");
            m_Title = S(j, "title").ToUpperInvariant();
            D = Nu(sim, "D_nm2_per_s");
            var pa = G(sim, "params");
            DRIFT = Opt(pa, "drift_nm_per_film_s", 15); CAPK = (int)Opt(pa, "moleculeCapacityPerKind", 40); BUSY = Opt(pa, "busyFilmSeconds", .8); PRODLIFE = Opt(pa, "productLifeFilmSeconds", 5);
            var fl = G(pa, "flash"); FlashLife = (float)Opt(fl, "lifeFilmSeconds", .7); FlashFrom = (float)Opt(fl, "scaleFrom", 4); FlashTo = (float)Opt(fl, "scaleTo", 10);
            PoreNm = Opt(pa, "PoreNm", PoreNm); PoreEdge = Opt(pa, "PoreEdge", PoreEdge); SideIn = Opt(pa, "SideIn", SideIn); Jit = Opt(pa, "Jit", Jit); Wander = Opt(pa, "Wander", Wander);
            ToEnzymeFactor = Opt(pa, "ToEnzymeFactor", ToEnzymeFactor); BindFrac = Opt(pa, "BindFrac", BindFrac); SiteFrac = Opt(pa, "SiteFrac", SiteFrac); ProdRate = Opt(pa, "ProdRate", ProdRate);
            ProdSpread = Opt(pa, "ProdSpread", ProdSpread); TumbleUs = Opt(pa, "TumbleUs", TumbleUs); TumbleMs = Opt(pa, "TumbleMs", TumbleMs);
            KCAT0 = Opt(G(sim, "kcat"), "value", 10);
            var rt = G(G(G(j, "behaviours"), "labels"), "reactionTexts");
            EvSlots = Math.Max(1, (int)Opt(rt, "slots", 3)); EvSeconds = Opt(rt, "seconds", 3);
            SetupGeometry(sim, net, cp);
            SetupNetwork(sim, net);
            SetupMolecules(j, sim, net);
            SetupModes(j, sim);
            SetupPanel(j, net);
            ParseTracked(S(sim, "tracked"));
            Rng = new CellRng(Seed);
            RecountTotals();
        }

        // ---- geometry (sim_ref.mjs setupGeometry) -------------------------------------------------------------------------------
        void SetupGeometry(object sim, object net, object cp)
        {
            var bx = Nums(G(cp, "x")); var bz = Nums(G(cp, "z")); BX0 = bx[0]; BX1 = bx[1]; BZ0 = bz[0]; BZ1 = bz[1];
            var ml = L(cp, "membranes"); m_Memb = new Memb[ml.Count];
            for (int i = 0; i < ml.Count; i++)
            {
                var m = new Memb { Id = S(ml[i], "id"), Y = Nu(ml[i], "y"), Th = Opt(ml[i], "thickness", double.NaN) };
                if (G(ml[i], "x") is List<object>) { var x = Nums(G(ml[i], "x")); m.HasX = true; m.X0 = x[0]; m.X1 = x[1]; }
                m_Memb[i] = m;
            }
            var sl = L(cp, "spheres"); m_Sph = new Shell[sl.Count];
            for (int i = 0; i < sl.Count; i++) { var c = Nums(G(sl[i], "centre")); m_Sph[i] = new Shell { Id = S(sl[i], "id"), Cx = c[0], Cy = c[1], Cz = c[2], R = Nu(sl[i], "r"), Th = Opt(sl[i], "thickness", double.NaN) }; }
            var tl = L(cp, "tubes"); m_Tub = new Shell[tl.Count];
            for (int i = 0; i < tl.Count; i++) { var at = Nums(G(tl[i], "at")); var z = Nums(G(tl[i], "z")); m_Tub[i] = new Shell { Id = S(tl[i], "id"), Cx = at[0], Cy = at[1], R = Nu(tl[i], "r"), Th = Opt(tl[i], "thickness", double.NaN), Z0 = z[0], Z1 = z[1] }; }
            var solids = L(cp, "solids");

            var rl = L(cp, "regions"); if (rl.Count == 0) throw new System.IO.InvalidDataException("film.json: sim.compartments.regions is empty");
            int nr = rl.Count; m_NR = nr; m_Reg = new Region[nr]; var kOf = new Dictionary<string, int>(); var idIx = new Dictionary<string, int>();
            for (int i = 0; i < nr; i++)
            {
                var r = rl[i]; var g = new Region { I = i, Id = S(r, "id") }; g.Name = S(r, "name"); if (g.Name.Length == 0) g.Name = g.Id;
                kOf.TryGetValue(g.Id, out int k0); g.K = kOf.ContainsKey(g.Id) ? k0 + 1 : 0; kOf[g.Id] = g.K;
                if (!idIx.TryGetValue(g.Id, out g.IdIx)) idIx[g.Id] = g.IdIx = idIx.Count;
                string sph = G(r, "sphere") as string, tub = G(r, "tube") as string, mem = G(r, "membrane") as string;
                g.Kind = !string.IsNullOrEmpty(sph) ? KSphere : !string.IsNullOrEmpty(tub) ? KTube : !string.IsNullOrEmpty(mem) ? KSlab : KBand;
                var x = NumsOr(r, "x", bx); var y = Nums(G(r, "y")); var z = NumsOr(r, "z", bz);
                g.X0 = x[0]; g.X1 = x[1]; g.Y0 = Math.Min(y[0], y[1]); g.Y1 = Math.Max(y[0], y[1]); g.Z0 = z[0]; g.Z1 = z[1];
                if (g.Kind == KSphere)
                {
                    var s = Array.Find(m_Sph, q => q.Id == sph); if (s == null && G(r, "centre") == null) throw new System.IO.InvalidDataException("film.json: region " + g.Id + " names sphere " + sph + ", not in sim.compartments.spheres");
                    var c = G(r, "centre") is List<object> ? Nums(G(r, "centre")) : new[] { s.Cx, s.Cy, s.Cz }; g.Cx = c[0]; g.Cy = c[1]; g.Cz = c[2]; g.Rad = G(r, "radius") is double rr ? rr : s.R; g.Sid = sph;
                }
                if (g.Kind == KTube)
                {
                    var t = Array.Find(m_Tub, q => q.Id == tub); if (t == null) throw new System.IO.InvalidDataException("film.json: region " + g.Id + " names tube " + tub + ", not in sim.compartments.tubes");
                    var a = G(r, "axis") is List<object> ? Nums(G(r, "axis")) : new[] { t.Cx, t.Cy }; g.Ax = a[0]; g.Ay = a[1]; g.Rad = G(r, "tubeRadius") is double tr ? tr : t.R; g.Tid = tub;
                    var tz = G(r, "z") is List<object> ? Nums(G(r, "z")) : new[] { t.Z0, t.Z1 }; g.Z0 = tz[0]; g.Z1 = tz[1];
                }
                m_Reg[i] = g;
            }
            var R = m_Reg;
            // exclusions: a band or slab keeps out of every sphere and tube that is not a lumen of its own compartment, and of the
            // solids; a sphere lumen keeps out of the smaller spheres nested in it (an insulin granule's dense core)
            foreach (var g in R)
            {
                var ex = new List<Excl>();
                if (g.Kind == KBand || g.Kind == KSlab)
                {
                    foreach (var s in m_Sph) { bool own = false; foreach (var h in R) if (h.Sid == s.Id && h.Id == g.Id) own = true; if (!own) ex.Add(new Excl { K = 0, Cx = s.Cx, Cy = s.Cy, Cz = s.Cz, R = s.R + Th0(s.Th) / 2 }); }
                    foreach (var t in m_Tub) { bool own = false; foreach (var h in R) if (h.Tid == t.Id && h.Id == g.Id) own = true; if (!own) ex.Add(new Excl { K = 1, Cx = t.Cx, Cy = t.Cy, R = t.R + Th0(t.Th) / 2, Z0 = t.Z0, Z1 = t.Z1 }); }
                    foreach (var so in solids)
                        if (S(so, "kind") == "cylZ") ex.Add(new Excl { K = 2, Cx = Nu(so, "x"), Cy = Nu(so, "y"), R = Nu(so, "r") });
                        else ex.Add(new Excl { K = 3, Lo = Nums(G(so, "lo")), Hi = Nums(G(so, "hi")) });
                }
                if (g.Kind == KSphere)
                    foreach (var s in m_Sph) if (s.Id != g.Sid && s.R < g.Rad && Math.Sqrt((s.Cx - g.Cx) * (s.Cx - g.Cx) + (s.Cy - g.Cy) * (s.Cy - g.Cy) + (s.Cz - g.Cz) * (s.Cz - g.Cz)) < g.Rad)
                        ex.Add(new Excl { K = 0, Cx = s.Cx, Cy = s.Cy, Cz = s.Cz, R = s.R + Th0(s.Th) / 2 });
                g.Ex = ex.ToArray();
                g.Simple = g.Kind == KBand && g.Ex.Length == 0 && g.X0 == bx[0] && g.X1 == bx[1] && g.Z0 == bz[0] && g.Z1 == bz[1];
            }
            // the pore membrane (VDAC): sim.poreMembrane, else the membrane of a reaction-less carrier with kcat 0
            m_PoreMemb = G(sim, "poreMembrane") as string;
            var pl = L(sim, "pores"); m_Pores = new double[pl.Count * 2];
            for (int i = 0; i < pl.Count; i++) { var p = CellJson.Arr(pl[i]); m_Pores[2 * i] = CellJson.Num(p[0]); m_Pores[2 * i + 1] = CellJson.Num(p[1]); }
            if (m_PoreMemb == null && pl.Count > 0)
            {
                var rxEnz = new HashSet<string>(); foreach (var r in L(net, "reactions")) if (G(r, "enzyme") is string s) rxEnz.Add(s);
                foreach (var e in L(net, "enzymes")) if (Truthy(e, "transporter") && !rxEnz.Contains(S(e, "key")) && G(e, "kcat") is double kc && kc == 0) { m_PoreMemb = G(e, "in") as string; break; }
            }
            bool havePores = m_Pores.Length > 0;
            // y-face neighbours of every band piece
            double maxGap = 1; foreach (var m in m_Memb) maxGap = Math.Max(maxGap, double.IsNaN(m.Th) ? 0 : m.Th); maxGap += .5; const double eps = 1e-6;
            int MembAt(double ya, double yb, Region g, Region h)
            {
                int best = -1; double bd = double.PositiveInfinity, xs0 = Math.Max(g.X0, h.X0), xs1 = Math.Min(g.X1, h.X1);
                for (int i = 0; i < m_Memb.Length; i++)
                {
                    var m = m_Memb[i]; if (m.Y < ya - eps || m.Y > yb + eps) continue; if (m.HasX && (m.X1 < xs0 || m.X0 > xs1)) continue;
                    double c = Math.Abs(m.Y - (ya + yb) / 2); if (c < bd) { bd = c; best = i; }
                }
                return best;
            }
            foreach (var g in R)
            {
                if (g.Kind != KBand) continue;
                var up = new List<Nb>(); var dn = new List<Nb>();
                foreach (var h in R)
                {
                    if (h == g || h.Kind != KBand) continue;
                    if (h.X1 <= g.X0 || h.X0 >= g.X1 || h.Z1 <= g.Z0 || h.Z0 >= g.Z1) continue;
                    if (h.Y0 >= g.Y1 - eps && h.Y0 - g.Y1 <= maxGap) { int m = MembAt(g.Y1, h.Y0, g, h); up.Add(new Nb { H = h.I, Gap = h.Y0 - g.Y1, Memb = m, Open = m < 0 && h.Y0 - g.Y1 < 1e-6 }); }
                    if (h.Y1 <= g.Y0 + eps && g.Y0 - h.Y1 <= maxGap) { int m = MembAt(h.Y1, g.Y0, g, h); dn.Add(new Nb { H = h.I, Gap = g.Y0 - h.Y1, Memb = m, Open = m < 0 && g.Y0 - h.Y1 < 1e-6 }); }
                }
                g.Up = StableByGap(up); g.Dn = StableByGap(dn);
                // the faces at the edge of the box: a membrane just beyond (for transports that leave the box)
                if (g.Up.Length == 0) for (int i = 0; i < m_Memb.Length; i++) { var m = m_Memb[i]; if (m.Y >= g.Y1 - eps && m.Y - g.Y1 <= maxGap && (!m.HasX || (m.X0 < g.X1 && m.X1 > g.X0))) g.UpOut = i; }
                if (g.Dn.Length == 0) for (int i = 0; i < m_Memb.Length; i++) { var m = m_Memb[i]; if (m.Y <= g.Y0 + eps && g.Y0 - m.Y <= maxGap && (!m.HasX || (m.X0 < g.X1 && m.X1 > g.X0))) g.DnOut = i; }
            }
            // pools: the pieces of one compartment; pieces joined with no membrane; the two sides of the pore membrane
            var root = new int[nr]; for (int k = 0; k < nr; k++) root[k] = k;
            int Find(int a) { while (root[a] != a) a = root[a] = root[root[a]]; return a; }
            void Join(int a, int b) { root[Find(a)] = Find(b); }
            foreach (var g in R) foreach (var h in R) if (g.Id == h.Id) Join(g.I, h.I);
            foreach (var g in R) foreach (var n in g.Up) if (n.Open || (n.Memb >= 0 && m_Memb[n.Memb].Id == m_PoreMemb && havePores)) Join(g.I, n.H);
            var pid = new Dictionary<int, int>(); NP = 0;
            foreach (var g in R) { int f = Find(g.I); if (!pid.TryGetValue(f, out int p)) pid[f] = p = NP++; g.Pool = p; }
            m_PoolRegs = new int[NP][];
            for (int p = 0; p < NP; p++) { var l = new List<int>(); foreach (var g in R) if (g.Pool == p) l.Add(g.I); m_PoolRegs[p] = l.ToArray(); }
            foreach (var g in R) { foreach (var n in g.Up) n.Pore = n.Memb >= 0 && m_Memb[n.Memb].Id == m_PoreMemb && havePores && R[n.H].Pool == g.Pool; foreach (var n in g.Dn) n.Pore = n.Memb >= 0 && m_Memb[n.Memb].Id == m_PoreMemb && havePores && R[n.H].Pool == g.Pool; }
            // lateral joins (a band piece and a tube or sphere lumen of the same compartment that touch: the crista space and its rim)
            bool Touch(Region a, Region b) => !(a.X1 < b.X0 - 1 || a.X0 > b.X1 + 1 || a.Y1 < b.Y0 - 1 || a.Y0 > b.Y1 + 1 || a.Z1 < b.Z0 - 1 || a.Z0 > b.Z1 + 1);
            foreach (var g in R)
            {
                var lat = new List<int>();
                foreach (var h in R) if (g != h && g.Id == h.Id && (g.Kind == KTube || h.Kind == KTube || g.Kind == KSphere || h.Kind == KSphere) && g.Kind != KSlab && h.Kind != KSlab && Touch(g, h)) lat.Add(h.I);
                g.Lat = lat.ToArray();
            }
            var byId = new Dictionary<string, List<int>>(); foreach (var g in R) { if (!byId.TryGetValue(g.Id, out var l)) byId[g.Id] = l = new List<int>(); l.Add(g.I); }
            foreach (var kv in byId) m_RegById[kv.Key] = kv.Value.ToArray();
            m_SlabPool = new bool[NP]; foreach (var g in R) if (g.Kind == KSlab) m_SlabPool[g.Pool] = true;
            // the routes between every two pieces (sim_ref hops, cached there on first use: all of them here, so nothing is made while it plays)
            m_Hops = new Hop[nr * nr][];
            for (int a = 0; a < nr; a++) for (int b = 0; b < nr; b++) if (a != b) m_Hops[a * nr + b] = Search(a, b, false) ?? (R[a].Kind != KSlab && R[b].Kind != KSlab ? Search(a, b, true) : null);
        }
        static double Th0(double th) => double.IsNaN(th) ? 0 : th;
        static Nb[] StableByGap(List<Nb> l) { var a = l.ToArray(); var keys = new double[a.Length]; var ix = new int[a.Length]; for (int i = 0; i < a.Length; i++) { keys[i] = a[i].Gap; ix[i] = i; } Array.Sort(ix, (p, q) => keys[p] != keys[q] ? keys[p].CompareTo(keys[q]) : p.CompareTo(q)); var o = new Nb[a.Length]; for (int i = 0; i < a.Length; i++) o[i] = a[ix[i]]; return o; }

        /// <summary>sim_ref hops: the pieces a molecule passes from piece a to piece b of its pool (joined faces, the pore, a tube's
        /// mouth; with jumps, a straight drift between pieces of one compartment that touch nothing). Breadth first, in the
        /// reference's neighbour order.</summary>
        Hop[] Search(int a, int b, bool jumps)
        {
            var R = m_Reg; int nr = R.Length; var prevC = new int[nr]; var prevK = new int[nr]; for (int i = 0; i < nr; i++) prevC[i] = -2; prevC[a] = -1;
            var q = new Queue<int>(); q.Enqueue(a);
            while (q.Count > 0)
            {
                int c = q.Dequeue(); if (c == b) break; var g = R[c];
                void Add(int h, int k) { if (prevC[h] == -2) { prevC[h] = c; prevK[h] = k; q.Enqueue(h); } }
                foreach (var n in g.Up) if ((n.Open || n.Pore) && R[n.H].Pool == g.Pool) Add(n.H, n.Pore ? HopPore : HopOpen);
                foreach (var n in g.Dn) if ((n.Open || n.Pore) && R[n.H].Pool == g.Pool) Add(n.H, n.Pore ? HopPore : HopOpen);
                foreach (int h in g.Lat) Add(h, HopLat);
                if (jumps && g.Kind != KSlab) foreach (int h in m_RegById[g.Id]) if (h != c && R[h].Kind != KSlab) Add(h, HopJump);
            }
            if (prevC[b] == -2) return null;
            var o = new List<Hop>(); for (int c = b; prevC[c] >= 0; c = prevC[c]) o.Insert(0, new Hop { A = prevC[c], B = c, K = prevK[c] });
            return o.ToArray();
        }

        // ---- network (sim_ref.mjs setupNetwork) ----------------------------------------------------------------------------------
        void SetupNetwork(object sim, object net)
        {
            var R = m_Reg;
            var mets = L(net, "metabolites"); NS = mets.Count; m_SpId = new string[NS]; m_SpName = new string[NS];
            var spIx = new Dictionary<string, int>();
            for (int i = 0; i < NS; i++) { int ix = G(mets[i], "index") is double dv ? (int)dv : i; if (ix < 0 || ix >= NS) ix = i; m_SpId[ix] = S(mets[i], "id"); m_SpName[ix] = S(mets[i], "name"); }
            for (int i = 0; i < NS; i++) { if (m_SpId[i] == null) throw new System.IO.InvalidDataException("film.json: network.metabolites index " + i + " missing"); spIx[m_SpId[i]] = i; if (string.IsNullOrEmpty(m_SpName[i])) m_SpName[i] = m_SpId[i]; }
            var hl = L(net, "hiddenSpecies"); NH = hl.Count; m_Hid = new string[NH]; var hIx = new Dictionary<string, int>();
            for (int i = 0; i < NH; i++) { m_Hid[i] = S(hl[i], "id"); hIx[m_Hid[i]] = i; }
            void Spec(string s, out string sp, out int r, out int p)
            {
                int at = s.IndexOf('@'); if (at <= 0) throw new System.IO.InvalidDataException("film.json: reaction species '" + s + "' is not X@region");
                sp = s.Substring(0, at); if (!m_RegById.TryGetValue(s.Substring(at + 1), out var rs)) throw new System.IO.InvalidDataException("film.json: reaction species " + s + ": unknown region");
                r = rs[0]; p = R[r].Pool;
            }
            var ens = L(net, "enzymes"); m_Kind = new Kind[ens.Count]; var kIx = new Dictionary<string, int>();
            for (int i = 0; i < ens.Count; i++)
            {
                m_Kind[i] = new Kind { Key = S(ens[i], "key"), Name = S(ens[i], "name"), Kcat = Opt(ens[i], "kcat", KCAT0), Rad = Opt(ens[i], "radiusNm", 4), Carrier = Truthy(ens[i], "transporter") };
                if (m_Kind[i].Name.Length == 0) m_Kind[i].Name = m_Kind[i].Key; kIx[m_Kind[i].Key] = i;
            }
            var rxl = new List<Rx>(); var rjOf = new List<object>();
            foreach (var rj in L(net, "reactions"))
            {
                string kind = S(rj, "kind"); if (kind.Length == 0) kind = "reaction";
                var x = new Rx { Id = S(rj, "id"), Text = S(rj, "text"), Transport = kind == "transport" };
                if (G(rj, "enzyme") is string ek) { if (!kIx.TryGetValue(ek, out x.Kind)) throw new System.IO.InvalidDataException("film.json: reaction " + x.Id + ": enzyme " + ek + " not in network.enzymes"); }
                var res = new HashSet<string>(); foreach (var s in L(rj, "resupplied")) res.Add(CellJson.Str(s));
                var it = new List<int>(); var ip = new List<int>(); var ir = new List<int>(); var inn = new List<int>(); var irs = new List<bool>();
                foreach (var so in L(rj, "in"))
                {
                    string s = CellJson.Str(so); Spec(s, out string sp, out int r, out int p); if (!spIx.TryGetValue(sp, out int t)) throw new System.IO.InvalidDataException("film.json: reaction " + x.Id + ": species " + s);
                    int f = -1; for (int k = 0; k < it.Count; k++) if (it[k] == t && ir[k] == r) { f = k; break; }
                    if (f >= 0) inn[f]++; else { it.Add(t); ir.Add(r); ip.Add(p); inn.Add(1); irs.Add(res.Contains(s)); }
                }
                var ot = new List<int>(); var op = new List<int>(); var or = new List<int>();
                foreach (var so in L(rj, "out")) { string s = CellJson.Str(so); Spec(s, out string sp, out int r, out int p); if (!spIx.TryGetValue(sp, out int t)) throw new System.IO.InvalidDataException("film.json: reaction " + x.Id + ": species " + s); ot.Add(t); or.Add(r); op.Add(p); }
                var hih = new List<int>(); var hip = new List<int>(); var hoh = new List<int>(); var hop = new List<int>();
                foreach (var so in L(rj, "hiddenIn")) { Spec(CellJson.Str(so), out string sp, out _, out int p); if (!hIx.TryGetValue(sp, out int h)) throw new System.IO.InvalidDataException("film.json: reaction " + x.Id + ": hidden species " + sp + " not in network.hiddenSpecies"); hih.Add(h); hip.Add(p); }
                foreach (var so in L(rj, "hiddenOut")) { Spec(CellJson.Str(so), out string sp, out _, out int p); if (!hIx.TryGetValue(sp, out int h)) throw new System.IO.InvalidDataException("film.json: reaction " + x.Id + ": hidden species " + sp + " not in network.hiddenSpecies"); hoh.Add(h); hop.Add(p); }
                x.InT = it.ToArray(); x.InR = ir.ToArray(); x.InP = ip.ToArray(); x.InN = inn.ToArray(); x.InRes = irs.ToArray();
                x.OutT = ot.ToArray(); x.OutR = or.ToArray(); x.OutP = op.ToArray(); x.OutTr = new bool[ot.Count];
                x.HInH = hih.ToArray(); x.HInP = hip.ToArray(); x.HOutH = hoh.ToArray(); x.HOutP = hop.ToArray();
                x.Leaves = x.Transport && ot.Count == 0; x.Granule = kind == "onGranule";
                // a protein-state step (simulated: false; or nothing to take or give; or no enzyme and not a transport) is not run;
                // an onGranule step is (its substrate is the granule itself)
                bool noMol = it.Count == 0 && hih.Count == 0;
                if (G(rj, "simulated") is bool sb && !sb || (noMol && !x.Granule) || (x.Kind < 0 && !x.Transport) || (noMol && ot.Count == 0 && hoh.Count == 0 && !x.Granule))
                { string why = S(rj, "simNote"); m_Skipped.Add(x.Id + " (" + (why.Length > 0 ? why : x.Kind < 0 ? "no enzyme and not a transport" : "no molecule to take or give") + ")"); continue; }
                var eq = G(rj, "equilibrium"); if (eq != null && G(eq, "K") is double K) { x.HasEq = true; x.K = K; x.Rate = Math.Min(1, K); }
                rxl.Add(x); rjOf.Add(rj);
            }
            // short-lived products: an output no reaction takes in its pool, or one listed in reactions[].transientOut
            for (int r = 0; r < rxl.Count; r++)
            {
                var x = rxl[r]; var tr = new HashSet<string>(); foreach (var s in L(rjOf[r], "transientOut")) tr.Add(CellJson.Str(s)); var outs = L(rjOf[r], "out");
                for (int o = 0; o < x.OutT.Length; o++)
                {
                    bool taken = false; foreach (var y in rxl) for (int q = 0; q < y.InT.Length && !taken; q++) if (y.InT[q] == x.OutT[o] && y.InP[q] == x.OutP[o]) taken = true;
                    x.OutTr[o] = (!x.Transport && !taken) || tr.Contains(CellJson.Str(outs[o]));
                }
            }
            // backwards steps of the reactions with a sourced equilibrium: the lasting outputs back to the inputs that are not resupplied
            int nf = rxl.Count;
            for (int r = 0; r < nf; r++)
            {
                var x = rxl[r]; if (!x.HasEq || x.Transport) continue;
                var it = new List<int>(); var ip = new List<int>(); var ir = new List<int>(); var inn = new List<int>();
                for (int o = 0; o < x.OutT.Length; o++)
                {
                    if (x.OutTr[o]) continue; int f = -1; for (int k = 0; k < it.Count; k++) if (it[k] == x.OutT[o] && ip[k] == x.OutP[o]) { f = k; break; }
                    if (f >= 0) inn[f]++; else { it.Add(x.OutT[o]); ip.Add(x.OutP[o]); ir.Add(x.OutR[o]); inn.Add(1); }
                }
                var ot = new List<int>(); var op = new List<int>(); var or = new List<int>();
                for (int k = 0; k < x.InT.Length; k++) if (!x.InRes[k]) for (int q = 0; q < x.InN[k]; q++) { ot.Add(x.InT[k]); op.Add(x.InP[k]); or.Add(x.InR[k]); }
                if (it.Count == 0 || ot.Count == 0) continue;
                rxl.Add(new Rx { Id = x.Id + "-back", Text = x.Text.Length > 0 ? x.Text + " (backwards)" : "", Kind = x.Kind, Transport = x.Transport, Leaves = x.Leaves, Granule = x.Granule, HasEq = true, K = x.K, Rate = Math.Min(1, 1 / x.K), Back = true, Fwd = r,
                    InT = it.ToArray(), InP = ip.ToArray(), InR = ir.ToArray(), InN = inn.ToArray(), InRes = new bool[it.Count], OutT = ot.ToArray(), OutP = op.ToArray(), OutR = or.ToArray(), OutTr = new bool[ot.Count] });
            }
            m_Rx = rxl.ToArray();
            for (int i = 0; i < m_Kind.Length; i++) { var l = new List<int>(); for (int r = 0; r < m_Rx.Length; r++) if (m_Rx[r].Kind == i) l.Add(r); m_Kind[i].Rxs = l.ToArray(); }
            foreach (var x in m_Rx)
            {
                x.Gain = new int[NS]; x.NIn = 0;
                for (int k = 0; k < x.InT.Length; k++) { x.NIn += x.InN[k]; if (!x.InRes[k]) x.Gain[x.InT[k]] -= x.InN[k]; }
                for (int o = 0; o < x.OutT.Length; o++) if (!x.OutTr[o]) x.Gain[x.OutT[o]]++;
            }
            // carrier-less transports: the faces they cross (an input-pool band face toward the output pool, through a membrane; or,
            // with no output, a face at the edge of the box); one within a pool (cytosol -> IMS) counts a VDAC passage that way
            var pt = new List<int>();
            for (int ri = 0; ri < m_Rx.Length; ri++)
            {
                var x = m_Rx[ri]; if (!x.Transport || x.Kind >= 0) continue; var faces = new List<Face>();
                if (x.InT.Length != 1 || x.InN[0] != 1) { Error += " transport " + x.Id + ": carrier-less with more than one input molecule: never crosses;"; x.Faces = new Face[0]; continue; }
                foreach (var g in R)
                {
                    if (g.Pool != x.InP[0] || g.Kind != KBand) continue;
                    for (int s = 0; s < 2; s++)
                    {
                        bool up = s == 0; var list = up ? g.Up : g.Dn;
                        if (x.Leaves) { if (list.Length == 0) faces.Add(new Face { G = g.I, Up = up, Y = up ? (g.UpOut >= 0 ? m_Memb[g.UpOut].Y : g.Y1) : (g.DnOut >= 0 ? m_Memb[g.DnOut].Y : g.Y0) }); continue; }
                        foreach (var n in list) if (!n.Open && !n.Pore && n.Memb >= 0 && R[n.H].Pool == x.OutP[0]) faces.Add(new Face { G = g.I, Up = up, Y = m_Memb[n.Memb].Y, H = n.H });
                    }
                }
                if (!x.Leaves && x.InP[0] == x.OutP[0])
                {
                    x.PoreTransit = true; x.PtFrom = x.InR[0]; x.PtTo = x.OutR[0]; x.Faces = new Face[0]; pt.Add(ri);
                    m_Notes.Add("transport " + x.Id + ": " + R[x.InR[0]].Id + " and " + R[x.OutR[0]].Id + " are one pool (VDAC): counted each time its molecule passes a pore that way");
                    continue;
                }
                x.Faces = faces.ToArray();
                if (faces.Count == 0) Error += " transport " + x.Id + ": no membrane between " + R[x.InR[0]].Id + " and " + (x.Leaves ? "the edge of the box" : R[x.OutR[0]].Id) + ";";
            }
            m_PoreTransits = pt.ToArray();

            // the enzyme copies where the film placed them (sim.enzymes[].inactive: buried, not placed), then one site per carrier-less transport
            var ordOf = new Dictionary<int, int>();   // (the copy's place among its kind's entries: the draw's instance, where positions cannot say)
            foreach (var ej in L(sim, "enzymes"))
            {
                string key = S(ej, "key"); if (!kIx.TryGetValue(key, out int k)) throw new System.IO.InvalidDataException("film.json sim.enzymes: unknown key " + key);
                ordOf.TryGetValue(k, out int ord); ordOf[k] = ord + 1;
                if (m_Kind[k].Rxs.Length == 0) continue;
                if (Truthy(ej, "inactive")) { m_Kind[k].Inactive++; continue; }
                var p = Nums(G(ej, "pos")); var st = G(ej, "site") is List<object> ? Nums(G(ej, "site")) : p;
                var e = new Site { Kind = k, X = p[0], Y = p[1], Z = p[2], Sx = st[0], Sy = st[1], Sz = st[2], Carrier = Truthy(ej, "transporter"), Ord = ord };
                string inId = S(ej, "in");
                if (e.Carrier)
                {
                    var mb = Array.Find(m_Memb, m => m.Id == inId); var tb = Array.Find(m_Tub, t => t.Id == inId); var sp = Array.Find(m_Sph, s => s.Id == inId);
                    if (mb != null) { e.Nx = 0; e.Ny = 1; e.Nz = 0; e.Th = mb.Th; e.MembKind = 1; e.Sy = mb.Y; }
                    else if (tb != null) { double dx = e.X - tb.Cx, dy = e.Y - tb.Cy, l = Hypot(dx, dy); if (l == 0 || double.IsNaN(l)) l = 1; e.Nx = dx / l; e.Ny = dy / l; e.Nz = 0; e.Th = tb.Th; e.MembKind = 2; }
                    else if (sp != null) { double dx = e.X - sp.Cx, dy = e.Y - sp.Cy, dz = e.Z - sp.Cz, l = Hypot3(dx, dy, dz); if (l == 0 || double.IsNaN(l)) l = 1; e.Nx = dx / l; e.Ny = dy / l; e.Nz = dz / l; e.Th = sp.Th; e.MembKind = 3; }
                    else throw new System.IO.InvalidDataException("film.json sim.enzymes: carrier " + key + " in unknown membrane " + inId);
                    e.Sx = e.X; e.Sz = e.Z; double o = e.Th / 2 + .5;
                    e.Lo = RegionAt(e.X - e.Nx * o, e.Y - e.Ny * o, e.Z - e.Nz * o); e.Hi = RegionAt(e.X + e.Nx * o, e.Y + e.Ny * o, e.Z + e.Nz * o); int at = RegionAt(e.X, e.Y, e.Z);
                    var sides = new List<int>(); foreach (int r in new[] { at, e.Lo, e.Hi }) if (r >= 0) sides.Add(r); e.Sides = sides.ToArray();
                    if (e.Lo < 0 && e.Hi < 0) Error += " carrier " + key + ": no compartment on either side of " + inId + ";";
                }
                else
                {
                    m_RegById.TryGetValue(inId, out var ids); ids = ids ?? new int[0]; e.Reg = -1;
                    foreach (int r in ids) if (Inside(R[r], e.Sx, e.Sy, e.Sz)) { e.Reg = r; break; }
                    if (e.Reg < 0) foreach (int r in ids) if (Inside(R[r], e.X, e.Y, e.Z)) { e.Reg = r; break; }
                    if (e.Reg < 0) e.Reg = ids.Length > 0 ? ids[0] : RegionAt(e.Sx, e.Sy, e.Sz);
                    if (e.Reg < 0) throw new System.IO.InvalidDataException("film.json sim.enzymes: " + key + " is in no compartment");
                }
                m_Sites.Add(e);
            }
            // a membrane compartment in separate sheets: an enzyme reaches only the sheet it sits in (a carrier) or the nearest one
            foreach (var e in m_Sites)
            {
                e.Reach = new int[NP]; for (int p = 0; p < NP; p++) e.Reach[p] = -1;
                for (int p = 0; p < NP; p++)
                {
                    if (!m_SlabPool[p]) continue; int own = -1; foreach (int r in e.Sides) if (R[r].Pool == p && R[r].Kind == KSlab) { own = r; break; }
                    e.Reach[p] = own >= 0 ? own : NearestRegionOfPool(p, e.Sx, e.Sy, e.Sz);
                }
            }
            for (int ri = 0; ri < m_Rx.Length; ri++) if (m_Rx[ri].Transport && m_Rx[ri].Kind < 0 && m_Rx[ri].Faces != null && m_Rx[ri].Faces.Length > 0) { var vs = new Site { VRx = ri, Carrier = true, Face = m_Rx[ri].Faces[0], Reach = new int[NP] }; for (int p = 0; p < NP; p++) vs.Reach[p] = -1; m_Sites.Add(vs); }   // (no entry: the whole pool)
            // carrier-less crossings on their faces (walk mode)
            var fu = new List<int>[R.Length]; var fd = new List<int>[R.Length]; for (int i = 0; i < R.Length; i++) { fu[i] = new List<int>(); fd[i] = new List<int>(); }
            for (int ri = 0; ri < m_Rx.Length; ri++) if (m_Rx[ri].Faces != null) foreach (var f in m_Rx[ri].Faces) (f.Up ? fu[f.G] : fd[f.G]).Add(ri);
            for (int i = 0; i < R.Length; i++) { R[i].FromUp = fu[i].ToArray(); R[i].FromDn = fd[i].ToArray(); }
        }

        // ---- molecules (sim_ref.mjs setupMolecules) ------------------------------------------------------------------------------
        void SetupMolecules(object j, object sim, object net)
        {
            var R = m_Reg; var mets = L(net, "metabolites");
            // capacity per kind: network.metabolites[].cap, else the molecule draw's slots, else params.moleculeCapacityPerKind
            var drawCap = new Dictionary<int, int>();
            foreach (var d in L(j, "draws")) if (G(d, "pickKey") is string pk && pk.StartsWith("met:", StringComparison.Ordinal) && S(d, "fade") == "slab" && int.TryParse(pk.Substring(4), out int t) && G(d, "capacity") is double c) drawCap[t] = (int)c;
            m_Cap = new int[NS]; for (int t = 0; t < NS; t++) m_Cap[t] = G(mets[t], "cap") is double c ? (int)c : drawCap.TryGetValue(t, out int dc) ? dc : CAPK;
            m_Total = new int[NS]; m_Reserved = new int[NS]; m_Free = new int[NS * NP]; m_Init = new int[NS * NP]; m_Hidden = new int[Math.Max(1, NH * NP)];
            int maxHops = 0; foreach (var h in m_Hops) if (h != null) maxHops = Math.Max(maxHops, h.Length);
            int pathLen = 2 * maxHops + 3;   // (out of a pore, two points per hop, the goal)
            var mols = L(sim, "molecules");
            int spare = mols.Count + 16; for (int t = 0; t < NS; t++) spare += m_Cap[t];
            for (int i = 0; i < spare; i++) m_Spare.Add(new Mol { Path = new double[3 * pathLen], PathReg = new int[pathLen] });
            m_Mols.Capacity = Math.Max(m_Mols.Capacity, spare); m_Spare.Capacity = Math.Max(m_Spare.Capacity, spare); m_Pick.Capacity = Math.Max(m_Pick.Capacity, spare);   // (no list grows while it plays)
            int maxIn = 8; foreach (var x in m_Rx) maxIn = Math.Max(maxIn, x.NIn); m_Reuse.Capacity = Math.Max(m_Reuse.Capacity, maxIn);
            for (int i = 0; i < MaxProducts; i++) m_ProdSpare.Add(new Prod());
            var spIx = new Dictionary<string, int>(); for (int t = 0; t < NS; t++) spIx[m_SpId[t]] = t;
            foreach (var mj in mols)
            {
                string sp = S(mj, "species"); if (!spIx.TryGetValue(sp, out int t)) throw new System.IO.InvalidDataException("film.json sim.molecules: unknown species " + sp);
                var p = Nums(G(mj, "p")); var q = Nums(G(mj, "q"));
                int r = -1; if (m_RegById.TryGetValue(S(mj, "region"), out var ids)) { int pc = (int)Opt(mj, "piece", 0); if (pc >= 0 && pc < ids.Length) r = ids[pc]; }
                if (r < 0) r = RegionAt(p[0], p[1], p[2]); if (r < 0) r = 0;
                var m = NewMol(); m.T = t; m.Reg = r; m.P = R[r].Pool; m.X = p[0]; m.Y = p[1]; m.Z = p[2]; m.Qx = q[0]; m.Qy = q[1]; m.Qz = q[2]; m.Qw = q[3];
                m.Event = G(mj, "event") as string; if (m.Event == "") m.Event = null; m.Fixed = m.Event != null; m.EventReacts = Truthy(mj, "eventReacts"); m.Slab = R[r].Kind == KSlab;
                m_Init[t * NP + m.P]++;
            }
        }

        // ---- time scales ---------------------------------------------------------------------------------------------------------
        void SetupModes(object j, object sim)
        {
            var tss = G(sim, "timeScales") as Dictionary<string, object>; var ts1 = G(sim, "timeScale") as Dictionary<string, object>;
            var keys = new List<string>(); if (tss != null && tss.Count > 0) keys.AddRange(tss.Keys); else if (ts1 != null) keys.AddRange(ts1.Keys);
            if (keys.Count == 0) throw new System.IO.InvalidDataException("film.json: sim.timeScales missing");
            int nm = keys.Count; m_ModeKey = keys.ToArray(); m_ModeRs = new double[nm]; m_ModeWalk = new bool[nm]; m_ClockText = new string[nm]; m_Said = new string[nm]; m_LevelLine = new string[nm];
            var fsi = G(G(G(j, "behaviours"), "sim"), "filmSecondIs");
            m_WalkMode = -1;
            for (int i = 0; i < nm; i++)
            {
                var tj = G(tss, m_ModeKey[i]);
                m_ModeRs[i] = G(tj, "realSecondsPerFilmSecond") is double rs ? rs : Opt(ts1, m_ModeKey[i], .001);
                string motion = S(tj, "motion"); m_Said[i] = S(tj, "said");
                m_ModeWalk[i] = motion.Length > 0 ? motion.StartsWith("random walk", StringComparison.OrdinalIgnoreCase) : m_ModeRs[i] <= 1e-5;
                m_ClockText[i] = S(fsi, m_ModeKey[i]); if (m_ClockText[i].Length == 0) m_ClockText[i] = SecText(m_ModeRs[i]);
                m_LevelLine[i] = (m_ModeWalk[i] ? "molecules: 1 s of film = " : "reactions: 1 s of film = ") + m_ClockText[i] + (m_ModeWalk[i] ? " (random walk)" : " - molecules held still, shown where they react");   // (the app shows behaviours.motion.modes[m].clock where the film has it)
                if (m_ModeWalk[i] && m_WalkMode < 0) m_WalkMode = i;
            }
            m_DefMode = Math.Max(0, Array.IndexOf(m_ModeKey, S(sim, "defaultMode")));
            if (G(sim, "modeBySeg") is Dictionary<string, object> mbs) foreach (var kv in mbs) { int i = Array.IndexOf(m_ModeKey, CellJson.Str(kv.Value)); if (i >= 0) m_ModeBySeg[kv.Key] = i; }
            if (G(sim, "blockedBySeg") is Dictionary<string, object> bbs) foreach (var kv in bbs) { var l = CellJson.Arr(kv.Value); var a = new string[l.Count]; for (int i = 0; i < a.Length; i++) a[i] = CellJson.Str(l[i]); m_BlockBySeg[kv.Key] = a; }
            m_Mode = m_DefMode; m_LastWalk = m_ModeWalk[m_Mode];
        }

        // ---- the side panel (network.counterPanel), the reaction texts, the counter names ---------------------------------------
        void SetupPanel(object j, object net)
        {
            var rt = G(G(G(j, "behaviours"), "labels"), "reactionTexts");
            string evCol = S(rt, "colour"), trCol = S(rt, "trackedColour"); if (trCol.Length == 0) trCol = "#35e0ff";
            string Wrap(string text, string col) => text.Length > 0 && col.Length > 0 ? "<color=" + col + ">" + text + "</color>" : text;
            Fired = new int[m_Rx.Length]; EdgeT = new float[m_Rx.Length]; m_Lit = new bool[m_Rx.Length];
            var cpan = G(net, "counterPanel"); m_CounterName = S(cpan, "counter");
            var spIx = new Dictionary<string, int>(); for (int t = 0; t < NS; t++) spIx[m_SpId[t]] = t;
            var hIx = new Dictionary<string, int>(); for (int h = 0; h < NH; h++) hIx[m_Hid[h]] = h;
            var nodes = L(cpan, "nodes"); m_Nodes = new Node[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = CellJson.Arr(nodes[i]); var idl = n[0] as List<object>; var ids = idl != null ? new string[idl.Count] : new[] { CellJson.Str(n[0]) };
                if (idl != null) for (int k = 0; k < ids.Length; k++) ids[k] = CellJson.Str(idl[k]);
                string reg = n.Count > 2 ? CellJson.Str(n[2]) : ""; if (!m_RegById.TryGetValue(reg, out var rs)) throw new System.IO.InvalidDataException("film.json counterPanel: node region " + reg);
                var ts = new List<int>(); var hs = new List<int>(); foreach (var s in ids) { if (spIx.TryGetValue(s, out int t)) ts.Add(t); if (hIx.TryGetValue(s, out int h)) hs.Add(h); if (!spIx.ContainsKey(s) && !hIx.ContainsKey(s)) Error += " counterPanel node " + s + ": no species;"; }
                string label = n.Count > 1 ? CellJson.Str(n[1]) : ""; if (label.Length == 0) label = string.Join("+", ids);
                m_Nodes[i] = new Node { Ids = ids, T = spIx.TryGetValue(ids[0], out int t0) ? t0 : -1, Ts = ts.ToArray(), Hs = hs.ToArray(), Label = label, RegId = reg, Reg = rs[0], Pool = m_Reg[rs[0]].Pool, IdIx = m_Reg[rs[0]].IdIx };
            }
            var kIx = new Dictionary<string, int>(); for (int i = 0; i < m_Kind.Length; i++) kIx[m_Kind[i].Key] = i;
            var edges = L(cpan, "edges"); m_Edges = new Edge[edges.Count];
            for (int i = 0; i < edges.Count; i++)
            {
                var e = CellJson.Arr(edges[i]); string key = e.Count > 2 ? e[2] as string : null;
                m_Edges[i] = new Edge { A = NodeOf(CellJson.Str(e[0])), B = NodeOf(CellJson.Str(e[1])), K = key != null && kIx.TryGetValue(key, out int kk) ? kk : -1, Key = key };
            }
            // the counter's reactions: counterPanel.counts (reaction ids); else the edges into the last node
            if (G(cpan, "counts") is List<object> counts)
            {
                foreach (var c in counts) { string id = CellJson.Str(c); int r = Array.FindIndex(m_Rx, x => x.Id == id); if (r >= 0) m_Rx[r].Counts = true; else Error += " counterPanel.counts: reaction " + id + " is not simulated;"; }
            }
            else if (m_Nodes.Length > 0)
            {
                int last = m_Nodes.Length - 1;
                foreach (var e in m_Edges) if (e.B == last && e.K >= 0) foreach (int r in m_Kind[e.K].Rxs) if (Array.IndexOf(m_Rx[r].OutT, m_Nodes[last].T) >= 0) m_Rx[r].Counts = true;
            }
            foreach (var x in m_Rx)
            {
                x.TextTr = Wrap(x.Text, trCol); x.Text = Wrap(x.Text, evCol);
                if (x.Kind >= 0) x.Short = m_Kind[x.Kind].Name;
                else if (x.InT.Length > 0)
                {
                    int ni = -1; for (int i = 0; i < m_Nodes.Length; i++) if (m_Nodes[i].T == x.InT[0]) { ni = i; break; }
                    x.Short = (ni >= 0 ? m_Nodes[ni].Label : m_SpName[x.InT[0]]) + (x.Leaves ? " out" : " > " + m_Reg[x.OutR[0]].Id);
                }
                else x.Short = x.Id;
            }
            // the counters by their sim-keys.json names (sim_ref.mjs counters())
            for (int i = 0; i < m_Nodes.Length; i++) { string nm = i + "." + string.Join("+", m_Nodes[i].Ids) + "@" + m_Nodes[i].RegId; m_CounterKey["count." + nm] = CK(0, i); m_CounterKey["countPool." + nm] = CK(1, i); }
            for (int i = 0; i < m_Edges.Length; i++)
            {
                var e = m_Edges[i]; if (e.K < 0) continue; m_CounterKey["flow." + i + "." + e.Key] = CK(2, i);
                bool back = false; foreach (int r in m_Kind[e.K].Rxs) if (m_Rx[r].Back) back = true; if (back) m_CounterKey["flow." + i + "." + e.Key + ".backward"] = CK(3, i);
            }
            for (int r = 0; r < m_Rx.Length; r++) m_CounterKey["fired." + m_Rx[r].Id] = CK(4, r);
            m_CounterKey["made"] = CK(5, 0); m_CounterKey["reactionsSoFar"] = CK(6, 0); m_CounterKey["transports"] = CK(7, 0); m_CounterKey["leftTheBox"] = CK(8, 0); m_CounterKey["tracked.steps"] = CK(9, 0); m_CounterKey["tracked.state"] = CK(10, 0);
        }
        static int CK(int kind, int i) => kind << 20 | i;
        /// <summary>The panel node an edge names: "X" (the first node of that species) or "X@region".</summary>
        int NodeOf(string sp)
        {
            int at = sp.IndexOf('@'); string s = at > 0 ? sp.Substring(0, at) : sp, reg = at > 0 ? sp.Substring(at + 1) : null;
            for (int i = 0; i < m_Nodes.Length; i++) if (m_Nodes[i].Ids[0] == s && (reg == null || m_Nodes[i].RegId == reg)) return i;
            return -1;
        }

        static string SecText(double v) => v >= 1 ? v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + (v == 1 ? " second" : " seconds") + " of real time" : v >= 1e-3 ? (v * 1e3).ToString("0.###") + (v == 1e-3 ? " millisecond" : " milliseconds") + " of real time" : v >= 1e-6 ? (v * 1e6).ToString("0.###") + (v == 1e-6 ? " microsecond" : " microseconds") + " of real time" : (v * 1e9).ToString("0.###") + " nanoseconds of real time";

        /// <summary>sim.tracked is a sentence ("the first pyruvate in the cytosol (molecules[] order)"): the species and region
        /// whose names it contains (longest match); else the first node of the panel's path.</summary>
        void ParseTracked(string text)
        {
            string low = text.ToLowerInvariant(); int bestLen = 0;
            for (int t = 0; t < NS; t++) foreach (var w in new[] { m_SpName[t], m_SpId[t] }) if (w.Length > bestLen && Word(low, w.ToLowerInvariant())) { bestLen = w.Length; m_TrT = t; }
            bestLen = 0;
            foreach (var g in m_Reg) foreach (var w in new[] { g.Name, g.Id }) if (w.Length > bestLen && Word(low, w.ToLowerInvariant())) { bestLen = w.Length; m_TrP = g.Pool; }
            if (m_TrT < 0 && m_Nodes.Length > 0) { m_TrT = m_Nodes[0].T; m_TrP = -1; }
        }
        static bool Word(string s, string w)
        {
            if (w.Length == 0) return false;
            for (int i = s.IndexOf(w, StringComparison.Ordinal); i >= 0; i = s.IndexOf(w, i + 1, StringComparison.Ordinal))
                if ((i == 0 || !char.IsLetterOrDigit(s[i - 1])) && (i + w.Length == s.Length || !char.IsLetterOrDigit(s[i + w.Length]))) return true;
            return false;
        }

        /// <summary>The film's draws: one per species (pickKey met:N), the bubble draw as the tracker; one more bubble draw for the
        /// reaction flashes and the reaction-text labels are added (the urea page makes those at run time).</summary>
        void Bind(CellularFilm film)
        {
            m_Draw = new CellularFilm.Draw[NS]; m_Cnt = new int[NS];
            foreach (var d in film.Draws)
            {
                if (d.Fade != film.SlabLevel) continue;
                if (d.PickKey != null && d.PickKey.StartsWith("met:", StringComparison.Ordinal) && int.TryParse(d.PickKey.Substring(4), out int t) && t >= 0 && t < NS && m_Draw[t] == null)
                { m_Draw[t] = d; d.Moves = true; d.NoMerge = true; d.Count = 0; continue; }
                if (d.Bubble && m_Tracker == null) m_Tracker = d;
            }
            foreach (var l in film.Labels) if (l.Fade == film.SlabLevel && l.Text == "tracked molecule") m_TrackLabel = l;
            if (film.TrackTrail.Capacity < TrailPoints + 1) film.TrackTrail.Capacity = TrailPoints + 1;   // (no growth while it plays)
            m_Ev = new Ev[EvSlots];
            for (int i = 0; i < EvSlots; i++) { var l = new CellularFilm.Label { Text = " ", Frame = film.SimFrame, Fade = film.SlabLevel, Hidden = true }; film.Labels.Add(l); m_Ev[i].L = l; }
            if (m_Tracker != null) { m_Tracker.Moves = true; m_Tracker.NoMerge = true; m_Tracker.Count = 0; }
            if (m_Tracker != null && m_Tracker.Mesh != null)   // (no mesh: the offline check, where no Unity object can be made)
            {
                var fd = new CellularFilm.Draw
                {
                    Name = "reaction flash (generic engine)", Frame = m_Tracker.Frame, Fade = m_Tracker.Fade, Mesh = m_Tracker.Mesh, Color = Color.white, Opacity = 1f,
                    Transparent = true, DepthWrite = false, Unlit = true, Bubble = true, Moves = true, NoMerge = true, Order = film.Draws.Count,
                    Local = new Matrix4x4[m_Flash.Length], Count = 0, Glow = new string[0], Mpb = new MaterialPropertyBlock(),
                };
                fd.Radius = fd.Mesh != null ? (fd.Mesh.bounds.extents.magnitude + fd.Mesh.bounds.center.magnitude) * FlashTo : FlashTo;
                film.Draws.Add(fd); m_FlashDraw = fd;
            }
            BindStates(film);
        }

        // ---- two-state proteins (film.json behaviours.states; CellularFilm.StatePair) ---------------------------------------------
        readonly List<Site> m_StateSites = new List<Site>(16); double m_StateHold = .8;
        /// <summary>Where a two-state protein's copies are drawn: each enzyme copy of that kind is the instance of draw A at its
        /// position (the film placed both from sim.enzymes: instance i = the i-th entry of that key), else that i-th instance.</summary>
        public string StatesBound = "";
        void BindStates(CellularFilm film)
        {
            m_StateSites.Clear(); m_StateHold = film.StateHoldFilmSeconds; var sb = new StringBuilder();
            foreach (var p in film.StatePairs)
            {
                for (int i = 0; i < p.Copies; i++) p.Set(i, false);
                int k = Array.FindIndex(m_Kind, x => x.Key == p.Protein);
                if (k < 0) { sb.Append(p.Protein).Append(": no enzyme of that key in the network (always state A); "); continue; }
                var taken = new bool[p.Copies]; int byPos = 0, byOrd = 0, none = 0; bool sameFrame = p.A.Frame == film.SimFrame;
                foreach (var e in m_Sites)
                {
                    if (e.Kind != k) continue;
                    int best = -1; double bd = 1.0;   // within 1 nm
                    if (sameFrame)
                        for (int i = 0; i < p.Copies; i++)
                        {
                            if (taken[i]) continue; var c = p.A.Local[i].GetColumn(3);
                            double dx = c.x - e.X, dy = c.y - e.Y, dz = c.z - e.Z, d2 = dx * dx + dy * dy + dz * dz; if (d2 < bd) { bd = d2; best = i; }
                        }
                    if (best >= 0) byPos++;
                    else if (e.Ord >= 0 && e.Ord < p.Copies && !taken[e.Ord]) { best = e.Ord; byOrd++; }
                    if (best < 0) { none++; continue; }
                    taken[best] = true; e.Pair = p; e.PairI = best; e.FiredAt = double.NegativeInfinity; m_StateSites.Add(e);
                }
                int unbound = 0; foreach (bool t in taken) if (!t) unbound++;
                sb.Append(p.Protein).Append(": ").Append(byPos + byOrd).Append(" of ").Append(p.Copies).Append(" copies (").Append(byPos).Append(" by position, ").Append(byOrd).Append(" by order)");
                if (none > 0) sb.Append(", ").Append(none).Append(" enzyme copies with no instance");
                if (unbound > 0) sb.Append(", ").Append(unbound).Append(" instances with no enzyme copy (always A)");
                sb.Append("; ");
            }
            StatesBound = sb.ToString();
        }

        /// <summary>Per copy of a two-state protein: B while busy (its reaction started, busyFilmSeconds) or for holdFilmSeconds after
        /// it fired, else A (in the engine's film clock, which runs only while the molecules are stepped). No allocation.</summary>
        void WriteStates()
        {
            for (int i = 0; i < m_StateSites.Count; i++) { var e = m_StateSites[i]; e.Pair.Set(e.PairI, e.Busy > 0 || m_Now - e.FiredAt < m_StateHold); }
        }
        /// <summary>The copy of a two-state protein is in state B by the rule now (the offline check: s = index in StateSites).</summary>
        public int StateSiteCount => m_StateSites.Count;
        public string StateSiteProtein(int s) => m_StateSites[s].Pair.Protein;
        public int StateSiteCopy(int s) => m_StateSites[s].PairI;
        public bool StateSiteBusy(int s) => m_StateSites[s].Busy > 0;
        public double StateSiteFiredAt(int s) => m_StateSites[s].FiredAt;
        public double Now => m_Now;
        public double StateHold => m_StateHold;

        // =====================================================================================================================
        // the segment: time scale, blocks, event molecules
        // =====================================================================================================================

        /// <summary>Call when the narration enters a segment (also while the stage is hidden): its time scale (sim.modeBySeg, else
        /// sim.defaultMode), its blocked enzymes (sim.blockedBySeg: enzyme keys or reaction ids; inhibited, no flash: a blocked copy
        /// lets go of what it holds and of the molecules on their way to it), and the event molecules that take part from this
        /// segment on (sim.molecules[].eventReacts).</summary>
        public void SetSegment(string segId)
        {
            if (!m_Ready) return;
            m_SegMode = segId != null && m_ModeBySeg.TryGetValue(segId, out int md) ? md : m_DefMode;
            if (segId != null) foreach (var m in m_Mols) if (m.Fixed && m.EventReacts && m.Event == segId) m.Fixed = false;
            string[] bl = null; if (segId != null) m_BlockBySeg.TryGetValue(segId, out bl);
            foreach (var k in m_Kind) k.Blocked = bl != null && Array.IndexOf(bl, k.Key) >= 0;
            foreach (var x in m_Rx) x.Blocked = (bl != null && (Array.IndexOf(bl, x.Id) >= 0 || (x.Fwd >= 0 && Array.IndexOf(bl, m_Rx[x.Fwd].Id) >= 0))) || (x.Kind >= 0 && m_Kind[x.Kind].Blocked);
            foreach (var e in m_Sites)
            {
                bool kb = e.Kind >= 0 ? m_Kind[e.Kind].Blocked : m_Rx[e.VRx].Blocked;   // (also a block by reaction id)
                bool wb = kb || (e.Waiting && e.WaitRx >= 0 && m_Rx[e.WaitRx].Blocked), hb = kb || (e.HeldRx >= 0 && m_Rx[e.HeldRx].Blocked); if (!wb && !hb) continue;
                if (wb && e.Waiting) { var x = m_Rx[e.WaitRx]; Reserve(x, -1); TakeHidden(x, -1); foreach (var m in e.Wait) { m.Go = null; ClearPath(m); } e.Waiting = false; e.Wait.Clear(); }
                if (hb && e.Held.Count > 0) { foreach (var m in e.Held) { m.Bound = false; m.Cap = false; } e.Held.Clear(); e.HeldRx = -1; }
            }
            m_Dirty = true;
        }

        int ResolveMode(bool microseconds) => m_SegMode >= 0 ? m_SegMode : microseconds && m_WalkMode >= 0 ? m_WalkMode : m_DefMode;

        // =====================================================================================================================
        // helpers
        // =====================================================================================================================

        double R() => Rng.Next();
        double Gauss() => Math.Sqrt(-2 * Math.Log(Rng.Next() + 1e-12)) * Math.Cos(6.2832 * Rng.Next());
        /// <summary>V8's Math.hypot (Kahan-summed, normalised by the largest), so that the reference's numbers are reproduced.</summary>
        static double Hypot(double a, double b)
        {
            a = Math.Abs(a); b = Math.Abs(b); double max = a > b ? a : b; if (max == 0) return 0;
            double sum = 0, comp = 0, n = a / max, s = n * n - comp, pre = sum + s; comp = (pre - sum) - s; sum = pre;
            n = b / max; s = n * n - comp; pre = sum + s; sum = pre;
            return Math.Sqrt(sum) * max;
        }
        static double Hypot3(double a, double b, double c)
        {
            a = Math.Abs(a); b = Math.Abs(b); c = Math.Abs(c); double max = 0; if (a > max) max = a; if (b > max) max = b; if (c > max) max = c; if (max == 0) return 0;
            double sum = 0, comp = 0, n = a / max, s = n * n - comp, pre = sum + s; comp = (pre - sum) - s; sum = pre;
            n = b / max; s = n * n - comp; pre = sum + s; comp = (pre - sum) - s; sum = pre;
            n = c / max; s = n * n - comp; pre = sum + s; sum = pre;
            return Math.Sqrt(sum) * max;
        }
        static double Refl(double v, double a, double b) { v = v < a ? 2 * a - v : v > b ? 2 * b - v : v; return v < a ? a : v > b ? b : v; }
        static bool Has(int[] a, int v) { for (int i = 0; i < a.Length; i++) if (a[i] == v) return true; return false; }
        bool NearPore(double x, double z) { for (int i = 0; i < m_Pores.Length; i += 2) if (Hypot(x - m_Pores[i], z - m_Pores[i + 1]) < PoreNm) return true; return false; }

        static bool Excluded(Region g, double x, double y, double z)
        {
            var ex = g.Ex;
            for (int i = 0; i < ex.Length; i++)
            {
                var e = ex[i];
                if (e.K == 0) { double dx = x - e.Cx, dy = y - e.Cy, dz = z - e.Cz; if (dx * dx + dy * dy + dz * dz < e.R * e.R) return true; }
                else if (e.K == 1) { if (z >= e.Z0 && z <= e.Z1 && (x - e.Cx) * (x - e.Cx) + (y - e.Cy) * (y - e.Cy) < e.R * e.R) return true; }
                else if (e.K == 2) { if ((x - e.Cx) * (x - e.Cx) + (y - e.Cy) * (y - e.Cy) < e.R * e.R) return true; }
                else if (x > e.Lo[0] && x < e.Hi[0] && y > e.Lo[1] && y < e.Hi[1] && z > e.Lo[2] && z < e.Hi[2]) return true;
            }
            return false;
        }
        static bool Inside(Region g, double x, double y, double z, double tol = 1e-9)
        {
            if (g.Kind == KSphere) { double dx = x - g.Cx, dy = y - g.Cy, dz = z - g.Cz; if (dx * dx + dy * dy + dz * dz > g.Rad * g.Rad) return false; }
            else if (g.Kind == KTube) { if (z < g.Z0 - tol || z > g.Z1 + tol || (x - g.Ax) * (x - g.Ax) + (y - g.Ay) * (y - g.Ay) > g.Rad * g.Rad) return false; }
            else if (x < g.X0 - tol || x > g.X1 + tol || y < g.Y0 - tol || y > g.Y1 + tol || z < g.Z0 - tol || z > g.Z1 + tol) return false;
            return !Excluded(g, x, y, z);
        }
        int RegionAt(double x, double y, double z, int pool = -1) { foreach (var g in m_Reg) if ((pool < 0 || g.Pool == pool) && Inside(g, x, y, z)) return g.I; return -1; }
        Nb NbAt(Region g, bool up, double x, double z) { var l = up ? g.Up : g.Dn; for (int i = 0; i < l.Length; i++) { var h = m_Reg[l[i].H]; if (x >= h.X0 && x <= h.X1 && z >= h.Z0 && z <= h.Z1) return l[i]; } return null; }
        double ClampY(int r, double y) { var g = m_Reg[r]; return Math.Max(g.Y0, Math.Min(g.Y1, y)); }
        double ClampX(int r, double x) { var g = m_Reg[r]; return Math.Max(g.X0 + 1, Math.Min(g.X1 - 1, x)); }
        double ClampZ(int r, double z) { var g = m_Reg[r]; return Math.Max(g.Z0 + 1, Math.Min(g.Z1 - 1, z)); }
        /// <summary>A random point of piece r (a band: x, y, z in that order, as the urea page; other shapes and pieces with
        /// exclusions: drawn again until free, at most 40 times).</summary>
        void RandReg(int r, out double x, out double y, out double z)
        {
            var g = m_Reg[r]; x = y = z = 0;
            for (int t = 0; t < 40; t++)
            {
                if (g.Kind == KBand || g.Kind == KSlab) { double h = g.Y1 - g.Y0; x = g.X0 + 2 + R() * (g.X1 - g.X0 - 4); y = g.Kind == KSlab ? (g.Y0 + g.Y1) / 2 : h > 3 ? g.Y0 + 1.5 + R() * (h - 3) : (g.Y0 + g.Y1) / 2; z = g.Z0 + 2 + R() * (g.Z1 - g.Z0 - 4); }
                else if (g.Kind == KSphere) { double rr = g.Rad - 1.5; x = g.Cx + (2 * R() - 1) * rr; y = g.Cy + (2 * R() - 1) * rr; z = g.Cz + (2 * R() - 1) * rr; }
                else { double rr = g.Rad - 1.5; x = g.Ax + (2 * R() - 1) * rr; y = g.Ay + (2 * R() - 1) * rr; z = g.Z0 + 2 + R() * (g.Z1 - g.Z0 - 4); }
                if (g.Simple || Inside(g, x, y, z)) return;
            }
        }
        /// <summary>The point nearest to (x, y, z) inside piece r, with a margin: where a molecule waits beside an enzyme of another compartment.</summary>
        void NearestIn(int r, double x, double y, double z, out double qx, out double qy, out double qz)
        {
            var g = m_Reg[r]; double m = Math.Min(1.5, (g.Y1 - g.Y0) / 2);
            if (g.Kind == KSphere || g.Kind == KTube)
            {
                bool sp = g.Kind == KSphere; double cx = sp ? g.Cx : g.Ax, cy = sp ? g.Cy : g.Ay, cz = sp ? g.Cz : z;
                double dx = x - cx, dy = y - cy, dz = sp ? z - cz : 0, l = Hypot3(dx, dy, dz); if (l == 0 || double.IsNaN(l)) l = 1; double k = Math.Min(1, (g.Rad - 1.5) / l);
                qx = cx + dx * k; qy = cy + dy * k; qz = sp ? cz + dz * k : Math.Max(g.Z0 + 1, Math.Min(g.Z1 - 1, z)); return;
            }
            qx = Math.Max(g.X0 + 1, Math.Min(g.X1 - 1, x)); qy = Math.Max(g.Y0 + m, Math.Min(g.Y1 - m, y)); qz = Math.Max(g.Z0 + 1, Math.Min(g.Z1 - 1, z));
        }
        int NearestRegionOfPool(int p, double x, double y, double z)
        {
            int best = m_PoolRegs[p][0]; double bd = double.PositiveInfinity;
            foreach (int r in m_PoolRegs[p]) { NearestIn(r, x, y, z, out double qx, out double qy, out double qz); double d = (qx - x) * (qx - x) + (qy - y) * (qy - y) + (qz - z) * (qz - z); if (d < bd) { bd = d; best = r; } }
            return best;
        }
        /// <summary>Where a carrier takes or gives a molecule on one side of its membrane (a plane: just inside that side; a tube or
        /// sphere membrane: along its normal; a membrane slab: in its middle).</summary>
        void SidePoint(Site e, int side, double x, double z, out double px, out double py, out double pz)
        {
            var g = m_Reg[side]; double h = Math.Min(SideIn, (g.Y1 - g.Y0) / 2);
            if (g.Kind == KSlab) { px = x; py = (g.Y0 + g.Y1) / 2; pz = z; return; }
            if (e.MembKind == 1) { px = ClampX(side, x); py = g.Y1 <= e.Sy + 1e-6 ? g.Y1 - h : g.Y0 + h; pz = ClampZ(side, z); return; }
            double sgn = side == e.Hi ? 1 : -1, o = e.Th / 2 + SideIn; px = e.X + sgn * e.Nx * o; py = e.Y + sgn * e.Ny * o; pz = e.Z + sgn * e.Nz * o;
        }
        int SideOfPool(Site e, int p) { foreach (int r in e.Sides) if (m_Reg[r].Pool == p) return r; return -1; }
        void RandQ(out double qx, out double qy, out double qz, out double qw) { double ax = R() * 6, ay = R() * 6, az = R() * 6; qx = 0; qy = 0; qz = 0; qw = 1; Mul(ref qx, ref qy, ref qz, ref qw, ax, ay, az); }
        static void Mul(ref double x, ref double y, ref double z, ref double w, double ax, double ay, double az)
        {
            double c1 = Math.Cos(ax / 2), c2 = Math.Cos(ay / 2), c3 = Math.Cos(az / 2), s1 = Math.Sin(ax / 2), s2 = Math.Sin(ay / 2), s3 = Math.Sin(az / 2);
            double bx = s1 * c2 * c3 + c1 * s2 * s3, by = c1 * s2 * c3 - s1 * c2 * s3, bz = c1 * c2 * s3 + s1 * s2 * c3, bw = c1 * c2 * c3 - s1 * s2 * s3;
            double qx = x, qy = y, qz = z, qw = w;
            x = qx * bw + qw * bx + qy * bz - qz * by; y = qy * bw + qw * by + qz * bx - qx * bz; z = qz * bw + qw * bz + qx * by - qy * bx; w = qw * bw - qx * bx - qy * by - qz * bz;
        }

        bool m_PoolOut;
        Mol NewMol()
        {
            if (m_Spare.Count == 0) { if (!m_PoolOut) { m_PoolOut = true; Error += " molecule pool exhausted;"; } return null; }   // (said once: appended on every try it made the string grow every frame - heme's molecular steps)
            var m = m_Spare[m_Spare.Count - 1]; m_Spare.RemoveAt(m_Spare.Count - 1);
            m.T = 0; m.P = 0; m.Reg = 0; m.X = m.Y = m.Z = 0; m.Qx = m.Qy = m.Qz = 0; m.Qw = 1;
            m.Bound = false; m.Cap = false; m.Dead = false; m.Fixed = false; m.Slab = false; m.EventReacts = false; m.Event = null; m.Go = null; m.PathN = 0; m.PathHead = 0;
            m.H.Has = false;   // (a new molecule: drawn where it appears)
            m_Mols.Add(m); return m;
        }
        void FreeMol(Mol m) { m_Mols.Remove(m); m_Spare.Add(m); if (m == m_TrM) m_TrM = null; }
        void RecountTotals() { Array.Clear(m_Total, 0, NS); foreach (var m in m_Mols) m_Total[m.T]++; }

        static void Push(Mol m, double x, double y, double z, int reg) { int k = m.PathN; if (k >= m.PathReg.Length) return; m.Path[3 * k] = x; m.Path[3 * k + 1] = y; m.Path[3 * k + 2] = z; m.PathReg[k] = reg; m.PathN++; }
        static void ClearPath(Mol m) { m.PathN = 0; m.PathHead = 0; }

        /// <summary>routeTo: a molecule changes piece within its pool along joined faces, through a pore across the pore membrane,
        /// by a tube's mouth, or (an inset no piece joins) by a straight drift.</summary>
        void RouteTo(Mol m, double gx, double gy, double gz, int greg)
        {
            var Rg = m_Reg; ClearPath(m);
            if (m.Y < Rg[m.Reg].Y0 || m.Y > Rg[m.Reg].Y1)
            {   // part-way through a pore: it carries on from the piece of its pool it is nearest to, straight out of the channel first
                double bd = double.PositiveInfinity;
                foreach (int k in m_PoolRegs[m.P]) { var g = Rg[k]; double d = m.Y < g.Y0 ? g.Y0 - m.Y : m.Y > g.Y1 ? m.Y - g.Y1 : 0; if (d < bd) { bd = d; m.Reg = k; } }
                var gr = Rg[m.Reg]; Push(m, m.X, m.Y < gr.Y0 ? gr.Y0 + PoreEdge : gr.Y1 - PoreEdge, m.Z, m.Reg);
            }
            int r = m.Reg;
            if (greg >= 0 && greg != r)
            {
                var hops = m_Hops[r * m_NR + greg];
                if (hops != null)
                {
                    int pi = -1;
                    for (int i = 0; i < hops.Length; i++)
                    {
                        var hp = hops[i]; var A = Rg[hp.A]; var B = Rg[hp.B]; bool up = B.Y0 >= A.Y1 - 1e-6;
                        if (hp.K == HopPore)
                        {
                            if (pi < 0) { pi = 0; var p = m_Pores; for (int q = 2; q < p.Length; q += 2) if (!(Hypot(p[pi] - m.X, p[pi + 1] - m.Z) < Hypot(p[q] - m.X, p[q + 1] - m.Z))) pi = q; }
                            double px = m_Pores[pi], pz = m_Pores[pi + 1];
                            Push(m, px, up ? A.Y1 - PoreEdge : A.Y0 + PoreEdge, pz, hp.A); Push(m, px, up ? B.Y0 + PoreEdge : B.Y1 - PoreEdge, pz, hp.B);
                        }
                        else if (hp.K == HopOpen && !(A.Simple && B.Simple))
                        {
                            double x = Math.Max(Math.Max(A.X0, B.X0) + 1, Math.Min(Math.Min(A.X1, B.X1) - 1, m.X)), z = Math.Max(Math.Max(A.Z0, B.Z0) + 1, Math.Min(Math.Min(A.Z1, B.Z1) - 1, m.Z));
                            Push(m, x, up ? B.Y0 + PoreEdge : B.Y1 - PoreEdge, z, hp.B);
                        }
                        else if (hp.K == HopLat || (hp.K == HopJump && hp.B != greg)) { NearestIn(hp.B, m.X, m.Y, m.Z, out double qx, out double qy, out double qz); Push(m, qx, qy, qz, hp.B); }
                    }
                }
            }
            Push(m, gx, gy, gz, greg >= 0 ? greg : r);
        }
        void WanderTo(Mol m)   // urea page line 307: now and then to another piece of its pool (a membrane molecule stays in its sheet)
        {
            double x, y, z;
            if (m.Slab) { RandReg(m.Reg, out x, out y, out z); RouteTo(m, x, m.Y, z, m.Reg); return; }
            var pr = m_PoolRegs[m.P]; int n = 0; foreach (int r in pr) if (m_Reg[r].Kind != KSlab) n++;
            int to = m.Reg;
            if (n > 1 && R() < Wander)
            {
                if (n == 2) { int a = NthNonSlab(pr, 0), b = NthNonSlab(pr, 1); to = a == m.Reg ? b : a; }
                else { int i = (int)Math.Floor(R() * (n - 1)); if (NthNonSlab(pr, i) == m.Reg) i = n - 1; to = NthNonSlab(pr, i); }
            }
            RandReg(to, out x, out y, out z); RouteTo(m, x, y, z, to);
        }
        int NthNonSlab(int[] pr, int i) { foreach (int r in pr) if (m_Reg[r].Kind != KSlab) { if (i == 0) return r; i--; } return -1; }
        bool Drift(Mol m, double sp, double dt)   // urea page line 308
        {
            if (!m.HasPath) return true;
            int k = m.PathHead * 3; double gx = m.Path[k], gy = m.Path[k + 1], gz = m.Path[k + 2], dx = gx - m.X, dy = (m.Slab ? m.Y : gy) - m.Y, dz = gz - m.Z, l = Math.Sqrt(dx * dx + dy * dy + dz * dz), st = sp * dt;
            if (l <= st) { int from = m.Reg; m.X = gx; if (!m.Slab) m.Y = gy; m.Z = gz; m.Reg = m.PathReg[m.PathHead]; m.PathHead++; if (from != m.Reg) Transit(m, from); return !m.HasPath; }
            double f = st / l; m.X += dx * f; m.Y += dy * f; m.Z += dz * f; return false;
        }
        /// <summary>A transport within one pool (cytosol -> IMS through VDAC): counted when its molecule passes a pore that way.</summary>
        int PoreTransitFor(Mol m, int from, int to)
        {
            for (int i = 0; i < m_PoreTransits.Length; i++)
            {
                var x = m_Rx[m_PoreTransits[i]];
                if (!x.Blocked && x.InT[0] == m.T && m_Reg[x.PtFrom].IdIx == m_Reg[from].IdIx && m_Reg[x.PtTo].IdIx == m_Reg[to].IdIx) return m_PoreTransits[i];
            }
            return -1;
        }
        void Transit(Mol m, int from) { if (m_PoreTransits.Length == 0) return; int ri = PoreTransitFor(m, from, m.Reg); if (ri >= 0) FireTransit(m, ri, m.X, m.Y, m.Z); }
        void FireTransit(Mol m, int ri, double x, double y, double z)
        {
            var t = m_Rx[ri]; Fired[ri]++; Events++; Transports++; EdgeT[ri] = 1; m_Dirty = true;
            bool tracked = m == m_TrM; if (tracked) TrackSteps++;
            m_XCounted = ri; m_XTracked = tracked;
            ShowReaction(t, x, y, z, tracked); AddFlash(x, y, z);
        }
        int m_XCounted = -1; bool m_XTracked;
        void Uncount() { Fired[m_XCounted]--; Events--; Transports--; if (m_XTracked) TrackSteps--; m_XCounted = -1; m_Dirty = true; }

        bool CapOk(Rx x)
        {
            for (int t = 0; t < NS; t++) if (x.Gain[t] > 0 && m_Total[t] + m_Reserved[t] + x.Gain[t] > m_Cap[t]) return false;
            for (int i = 0; i < x.HInH.Length; i++) if (m_Hidden[x.HInH[i] * NP + x.HInP[i]] < 1) return false;
            return true;
        }
        void Reserve(Rx x, int sign) { for (int t = 0; t < NS; t++) if (x.Gain[t] > 0) m_Reserved[t] += sign * x.Gain[t]; }
        /// <summary>A hidden input is taken when the job is chosen; given back if it is called off.</summary>
        void TakeHidden(Rx x, int sign) { for (int i = 0; i < x.HInH.Length; i++) m_Hidden[x.HInH[i] * NP + x.HInP[i]] -= sign; }

        // =====================================================================================================================
        // one step
        // =====================================================================================================================

        public override void Step(float dtFilm, bool microseconds) { if (m_Ready) StepCore(dtFilm, ResolveMode(microseconds)); }

        public void StepCore(double dt, int mode)
        {
            if (mode != m_Mode) { m_Mode = mode; m_Dirty = true; }
            bool walk = m_ModeWalk[mode];
            if (walk != m_LastWalk)
            {   // the urea page: a change of time scale lets go of everything held or on its way (jobs under way finish)
                m_LastWalk = walk;
                foreach (var m in m_Mols) { if (m.Cap) { m.Cap = false; m.Bound = false; } m.Go = null; ClearPath(m); }
                foreach (var e in m_Sites) { e.Held.Clear(); e.HeldRx = -1; if (e.Waiting) { Reserve(m_Rx[e.WaitRx], -1); TakeHidden(m_Rx[e.WaitRx], -1); } e.Waiting = false; e.Wait.Clear(); }
            }
            if (dt <= 0) return;
            m_Now += dt;
            double realDt = dt * m_ModeRs[mode];
            for (int i = 0; i < m_Sites.Count; i++) { var e = m_Sites[i]; if (e.Busy > 0) { e.Busy -= dt; if (e.Busy <= 0) Finish(e); } }
            if (walk) WalkStep(realDt); else DrawnStep(dt, realDt);
            for (int i = m_Prod.Count - 1; i >= 0; i--)
            {
                var q = m_Prod[i]; q.Life -= dt;
                if (q.Life <= 0) { m_Prod.RemoveAt(i); m_ProdSpare.Add(q); if (q == m_TrQ) { m_TrQ = null; m_Dirty = true; } continue; }
                double a = Math.Min(1, dt * ProdRate); q.X += (q.Tx - q.X) * a; q.Y += (q.Ty - q.Y) * a; q.Z += (q.Tz - q.Z) * a;
            }
            int nf = 0;
            for (int i = 0; i < m_NFlash; i++) { var f = m_Flash[i]; f.Life -= (float)dt; if (f.Life > 0f) m_Flash[nf++] = f; }
            m_NFlash = nf;
            for (int i = 0; i < EdgeT.Length; i++) EdgeT[i] = Mathf.Max(0f, EdgeT[i] - (float)dt * EdgeFade);
        }

        void WalkStep(double realDt)
        {
            double s = Math.Sqrt(2 * D * realDt); bool any = false;
            for (int i = 0; i < m_Mols.Count; i++)
            {
                var m = m_Mols[i]; if (m.Bound || m.Dead || m.Fixed) continue;
                double gx = Gauss() * s, gz = Gauss() * s, gy = Gauss() * s; var g = m_Reg[m.Reg];
                if (g.Simple)
                {   // a box-wide band with nothing inside it: the urea page's own path
                    m.X = Refl(m.X + gx, BX0, BX1); m.Z = Refl(m.Z + gz, BZ0, BZ1); double y = m.Y + gy;
                    if (y > g.Y1) y = Cross(m, true, y); else if (y < g.Y0) y = Cross(m, false, y);
                    if (m.Dead) { any = true; continue; }
                    m.Y = ClampY(m.Reg, y);
                }
                else WalkGeneral(m, g, gx, gy, gz);
                if (m.Dead) { any = true; continue; }
                BindAt(m);
            }
            if (any) { for (int i = m_Mols.Count - 1; i >= 0; i--) if (m_Mols[i].Dead) { var m = m_Mols[i]; m_Mols.RemoveAt(i); m.Dead = false; m_Spare.Add(m); } RecountTotals(); }
        }

        void WalkGeneral(Mol m, Region g, double gx, double gy, double gz)
        {
            double ox = m.X, oy = m.Y, oz = m.Z; int oreg = m.Reg, op = m.P;
            if (g.Kind == KSlab)
            {   // in a membrane sheet: x-z only
                double x = Refl(m.X + gx, g.X0, g.X1), z = Refl(m.Z + gz, g.Z0, g.Z1);
                if (!Excluded(g, x, m.Y, z) || Excluded(g, m.X, m.Y, m.Z)) { m.X = x; m.Z = z; }
                return;
            }
            double px = m.X + gx, py = m.Y + gy, pz = m.Z + gz;
            if (!Inside(g, px, py, pz)) foreach (int h in g.Lat) if (Inside(m_Reg[h], px, py, pz)) { m.Reg = h; m.X = px; m.Y = py; m.Z = pz; return; }
            if (g.Kind == KBand)
            {
                m.X = Refl(px, g.X0, g.X1); m.Z = Refl(pz, g.Z0, g.Z1); double y = py;
                m_XCounted = -1; if (y > g.Y1) y = Cross(m, true, y); else if (y < g.Y0) y = Cross(m, false, y);
                if (m.Dead) return;
                m.Y = ClampY(m.Reg, y);
                if (Excluded(m_Reg[m.Reg], m.X, m.Y, m.Z) && !Excluded(m_Reg[oreg], ox, oy, oz)) { m.X = ox; m.Y = oy; m.Z = oz; m.Reg = oreg; m.P = op; if (m_XCounted >= 0) Uncount(); }   // (one left inside an obstacle by a drift walks out: the crossing is undone, pool and counters too)
                return;
            }
            // a sphere or tube lumen: mirrored at its wall
            if (g.Kind == KSphere) { double dx = px - g.Cx, dy = py - g.Cy, dz = pz - g.Cz, l = Hypot3(dx, dy, dz); if (l > g.Rad) { double k = (2 * g.Rad - l) / l; px = g.Cx + dx * k; py = g.Cy + dy * k; pz = g.Cz + dz * k; } }
            else { double dx = px - g.Ax, dy = py - g.Ay, l = Hypot(dx, dy); if (l > g.Rad) { double k = (2 * g.Rad - l) / l; px = g.Ax + dx * k; py = g.Ay + dy * k; } pz = Refl(pz, g.Z0, g.Z1); }
            if (Inside(g, px, py, pz) || !Inside(g, m.X, m.Y, m.Z)) { m.X = px; m.Y = py; m.Z = pz; }
        }

        /// <summary>The y step took molecule m past its piece's face: into the joined piece found at (x, z), through a pore, through a
        /// carrier-less transport of its kind that crosses here (it fires), or reflected.</summary>
        double Cross(Mol m, bool up, double y)
        {
            m_XCounted = -1;   // what this crossing counted, so that a reverted crossing can be uncounted
            var g = m_Reg[m.Reg]; double edge = up ? g.Y1 : g.Y0, over = up ? y - edge : edge - y; var n = NbAt(g, up, m.X, m.Z);
            if (n != null && (n.Open || (n.Pore && NearPore(m.X, m.Z))))
            {
                var h = m_Reg[n.H];
                if (m_PoreTransits.Length > 0 && ReactAtContactInWalk) { int ri = PoreTransitFor(m, g.I, h.I); if (ri >= 0) FireTransit(m, ri, m.X, n.Memb >= 0 ? m_Memb[n.Memb].Y : edge, m.Z); }
                m.Reg = n.H; return up ? h.Y0 + over : h.Y1 - over;
            }
            if (ReactAtContactInWalk)
            {
                var list = up ? g.FromUp : g.FromDn;
                for (int i = 0; i < list.Length; i++)
                {
                    int ri = list[i]; var x = m_Rx[ri]; if (x.Blocked || x.InT[0] != m.T || x.InP[0] != m.P) continue;
                    Face f = null; foreach (var ff in x.Faces) if (ff.G == g.I && ff.Up == up) { f = ff; break; }
                    if (!x.Leaves && (n == null || n.H != f.H)) continue;
                    Fired[ri]++; Events++; Transports++; EdgeT[ri] = 1; m_Dirty = true;
                    bool tracked = m == m_TrM; if (tracked) { TrackSteps++; m_Trail.Clear(); m_Film?.TrackTrail.Clear(); }
                    m_XCounted = ri; m_XTracked = tracked;
                    ShowReaction(x, m.X, f.Y, m.Z, tracked); AddFlash(m.X, f.Y, m.Z);
                    if (x.Leaves) { Leave(m, f.Y, up ? 1 : -1, m.X, m.Z); return edge; }
                    var h = m_Reg[n.H];
                    if (x.OutTr[0])
                    {   // a kept-supplied or end product: carried away
                        double y2 = up ? h.Y0 + over : h.Y1 - over;
                        double tx = ClampX(n.H, m.X + Gauss() * ProdSpread), ty = ClampY(n.H, y2 + Gauss() * ProdSpread), tz = ClampZ(n.H, m.Z + Gauss() * ProdSpread);
                        Emit(x.OutT[0], m.X, y2, m.Z, tx, ty, tz, n.H);
                        if (m == m_TrM) m_TrM = null; m.Dead = true; return edge;
                    }
                    m.P = x.OutP[0]; m.Reg = n.H; return up ? h.Y0 + over : h.Y1 - over;
                }
            }
            return 2 * edge - y;
        }

        void BindAt(Mol m)
        {
            for (int ei = 0; ei < m_Sites.Count; ei++)
            {
                var e = m_Sites[ei]; if (e.Kind < 0 || e.Busy > 0 || e.HasJob) continue;
                double dx = m.X - e.X, dy = m.Y - e.Y, dz = m.Z - e.Z, d2 = dx * dx + dy * dy + dz * dz, Rr = m_Kind[e.Kind].Rad, rb = Rr * BindFrac;
                if (!(d2 < rb * rb) || m_Kind[e.Kind].Blocked) continue;
                int rx = Accepts(e, m); if (rx < 0) continue;
                if (e.Carrier && !Has(e.Sides, m.Reg)) continue;
                double dd = Math.Sqrt(d2); m.Bound = true; m.Cap = true; e.Held.Add(m); e.HeldRx = rx;
                if (!e.Carrier) { double inv = 1 / (dd == 0 ? 1 : dd), k = Rr * SiteFrac; m.X = dx * inv * k + e.X; m.Y = ClampY(m.Reg, dy * inv * k + e.Y); m.Z = dz * inv * k + e.Z; }
                if (ReactAtContactInWalk && e.Held.Count == m_Rx[rx].NIn && CapOk(m_Rx[rx])) { Reserve(m_Rx[rx], 1); TakeHidden(m_Rx[rx], 1); StartJob(e, rx, e.Held); e.Held.Clear(); e.HeldRx = -1; }
                break;
            }
        }

        int Accepts(Site e, Mol m)
        {
            var rs = m_Kind[e.Kind].Rxs;
            for (int i = 0; i < rs.Length; i++)
            {
                int r = rs[i]; if (e.HeldRx >= 0 && r != e.HeldRx) continue; var x = m_Rx[r]; if (x.Blocked || x.Back) continue;   // (contact: forwards only)
                for (int k = 0; k < x.InT.Length; k++)
                {
                    if (x.InT[k] != m.T || x.InP[k] != m.P) continue;
                    int held = 0; foreach (var h in e.Held) if (h.T == m.T && h.P == m.P) held++;
                    if (held < x.InN[k] && (e.Held.Count > 0 || CapOk(x))) return r;
                }
            }
            return -1;
        }

        void DrawnStep(double dt, double realDt)
        {
            for (int i = 0; i < m_Mols.Count; i++)
            {
                var m = m_Mols[i]; if (m.Bound || m.Fixed) continue;
                if (Drift(m, m.Go != null ? DRIFT * ToEnzymeFactor : DRIFT, dt) && m.Go == null) WanderTo(m);   // the simulation's slow drift (sim_ref's schedule; drawn held: CellShow, SYNC.md 5)
            }
            Array.Clear(m_Free, 0, m_Free.Length);
            foreach (var m in m_Mols) if (!m.Bound && m.Go == null && !m.Fixed) m_Free[m.T * NP + m.P]++;
            for (int ei = 0; ei < m_Sites.Count; ei++)
            {
                var e = m_Sites[ei]; if (e.Busy > 0 || e.HasJob) continue;
                if (e.Waiting)
                {   // the chosen molecules first have to reach the enzyme
                    bool all = true; foreach (var m in e.Wait) if (m.HasPath) { all = false; break; }
                    if (all) { StartJob(e, e.WaitRx, e.Wait); e.Waiting = false; e.Wait.Clear(); }
                    continue;
                }
                int nc = 0;
                if (e.Kind >= 0) { if (m_Kind[e.Kind].Blocked) continue; var rs = m_Kind[e.Kind].Rxs; for (int i = 0; i < rs.Length && nc < m_PRx.Length; i++) Candidate(rs[i], m_Kind[e.Kind].Kcat, realDt, ref nc, e); }
                else Candidate(e.VRx, KCAT0, realDt, ref nc, e);
                if (nc == 0) continue;
                double u = R(); int rx = -1; for (int c = 0; c < nc; c++) if (u < m_PSum[c]) { rx = m_PRx[c]; break; }
                if (rx < 0) continue;
                Choose(e, rx);
            }
        }

        /// <summary>The molecules of kind t free in pool p that enzyme e can reach (its own sheet of a membrane compartment).</summary>
        int FreeAt(Site e, int t, int p)
        {
            if (e == null || !m_SlabPool[p] || e.Reach == null || e.Reach[p] < 0) return m_Free[t * NP + p];
            int r = e.Reach[p], c = 0; foreach (var m in m_Mols) if (m.T == t && m.P == p && m.Reg == r && !m.Bound && m.Go == null && !m.Fixed) c++; return c;
        }

        void Candidate(int r, double kcat, double realDt, ref int nc, Site e)
        {
            var x = m_Rx[r]; if (x.Blocked) return;
            int n = int.MaxValue; for (int k = 0; k < x.InT.Length; k++) n = Math.Min(n, FreeAt(e, x.InT[k], x.InP[k]) / x.InN[k]);
            for (int i = 0; i < x.HInH.Length; i++) n = Math.Min(n, m_Hidden[x.HInH[i] * NP + x.HInP[i]]);
            if (n < 1 || !CapOk(x)) return;
            double sat = n == int.MaxValue ? 1 : (double)n / (n + 3);   // an onGranule step with nothing listed to take: the granule saturates it
            double p = kcat * x.Rate * sat * realDt;
            m_PSum[nc] = (nc > 0 ? m_PSum[nc - 1] : 0) + p; m_PRx[nc] = r; nc++;
        }

        void Choose(Site e, int rx)   // urea page line 322-327
        {
            var x = m_Rx[rx]; e.Wait.Clear();
            for (int k = 0; k < x.InT.Length; k++)
            {
                int sr = m_SlabPool[x.InP[k]] && e.Reach != null && e.Reach[x.InP[k]] >= 0 ? e.Reach[x.InP[k]] : -1;
                m_Pick.Clear(); foreach (var m in m_Mols) if (m.T == x.InT[k] && m.P == x.InP[k] && !m.Bound && m.Go == null && !m.Fixed && (sr < 0 || m.Reg == sr)) m_Pick.Add(m);
                for (int jj = 0; jj < x.InN[k] && m_Pick.Count > 0; jj++)
                {
                    int ti = m_TrM != null ? m_Pick.IndexOf(m_TrM) : -1;
                    int at = ti >= 0 && R() < .6 ? ti : (int)Math.Floor(R() * m_Pick.Count);
                    e.Wait.Add(m_Pick[at]); m_Pick.RemoveAt(at); m_Free[x.InT[k] * NP + x.InP[k]]--;
                }
            }
            Reserve(x, 1); TakeHidden(x, 1); e.Waiting = true; e.WaitRx = rx;
            if (e.Kind >= 0 && !e.Carrier)
            {
                foreach (var m in e.Wait)
                {
                    m.Go = e; double jx = Gauss() * Jit, jy = Gauss() * Jit, jz = Gauss() * Jit;
                    if (m_Reg[e.Reg].Pool == m.P) RouteTo(m, e.Sx + jx, ClampY(e.Reg, e.Sy + jy), e.Sz + jz, e.Reg);
                    else
                    {   // an input from another compartment waits at the enzyme's side of its own compartment
                        int r = m_SlabPool[m.P] && e.Reach != null && e.Reach[m.P] >= 0 ? e.Reach[m.P] : NearestRegionOfPool(m.P, e.Sx, e.Sy, e.Sz);
                        NearestIn(r, e.Sx + jx, e.Sy + jy, e.Sz + jz, out double qx, out double qy, out double qz); RouteTo(m, qx, m.Slab ? m.Y : qy, qz, r);
                    }
                }
                return;
            }
            bool first = true;
            foreach (var m in e.Wait)
            {
                m.Go = e;
                if (e.VRx >= 0)
                {
                    var f = FaceFor(m_Rx[e.VRx], m); e.Face = f; var g = m_Reg[f.G];
                    double gx = ClampX(f.G, m.X), gz = ClampZ(f.G, m.Z), gy = f.Up ? g.Y1 - Math.Min(SideIn, (g.Y1 - g.Y0) / 2) : g.Y0 + Math.Min(SideIn, (g.Y1 - g.Y0) / 2);
                    RouteTo(m, gx, gy, gz, f.G); if (first) { e.JX = gx; e.JY = f.Y; e.JZ = gz; first = false; }
                    continue;
                }
                int side = SideOfPool(e, m.P); if (side < 0) side = m.Reg;
                SidePoint(e, side, e.X, e.Z, out double px, out double py, out double pz); RouteTo(m, px, py, pz, side);
            }
        }
        Face FaceFor(Rx x, Mol m)
        {
            Face best = x.Faces[0]; double bd = double.PositiveInfinity;
            foreach (var f in x.Faces) { if (m_Reg[f.G].Pool != m.P) continue; double d = (m.Reg == f.G ? 0 : 1e6) + Math.Abs(m.Y - f.Y); if (d < bd) { bd = d; best = f; } }
            return best;
        }

        void StartJob(Site e, int rx, List<Mol> mols)   // urea page line 329
        {
            e.Busy = BUSY; e.Job.Clear(); for (int i = 0; i < mols.Count; i++) e.Job.Add(mols[i]); e.HasJob = true; e.JobRx = rx;
            foreach (var m in e.Job) { m.Bound = true; m.Cap = false; m.Go = null; ClearPath(m); }
            if (e.VRx >= 0 && e.Job.Count > 0) { var m0 = e.Job[0]; e.JX = m0.X; e.JY = e.Face.Y; e.JZ = m0.Z; }
            SitePos(e, out double sx, out double sy, out double sz); AddFlash(sx, sy, sz);
        }
        void SitePos(Site e, out double x, out double y, out double z) { if (e.VRx >= 0) { x = e.JX; y = e.JY; z = e.JZ; } else { x = e.Sx; y = e.Sy; z = e.Sz; } }

        /// <summary>back (urea page line 337): a resupplied input, used up here; a fresh one drifts in from the side of its piece.</summary>
        void Back(Mol m, int reg)
        {
            m.Bound = false; m.Go = null; ClearPath(m); m.Reg = reg; m.P = m_Reg[reg].Pool; RandReg(reg, out m.X, out m.Y, out m.Z);
            var g = m_Reg[reg]; m.Slab = g.Kind == KSlab; if (g.Kind == KBand || g.Kind == KSlab) m.X = R() < .5 ? g.X0 + 1 : g.X1 - 1;
        }

        Prod Emit(int t, double sx, double sy, double sz, double tx, double ty, double tz, int reg)   // urea page line 336
        {
            RandQ(out double qx, out double qy, out double qz, out double qw);
            if (m_Prod.Count >= MaxProducts || m_ProdSpare.Count == 0) return null;
            var q = m_ProdSpare[m_ProdSpare.Count - 1]; m_ProdSpare.RemoveAt(m_ProdSpare.Count - 1);
            q.T = t; q.Reg = reg; q.X = sx; q.Y = sy; q.Z = sz; q.Tx = tx; q.Ty = ty; q.Tz = tz; q.Qx = qx; q.Qy = qy; q.Qz = qz; q.Qw = qw; q.Life = PRODLIFE; q.H.Has = false; m_Prod.Add(q); return q;
        }

        /// <summary>A molecule leaves the box at y (dir +1 up, -1 down): it goes on outwards as a short-lived product.</summary>
        void Leave(Mol m, double y, int dir, double x, double z)
        {
            bool tr = m == m_TrM; Left++;
            var q = Emit(m.T, x, y, z, x, y + dir * 20, z, -1);
            m.Dead = true; m.Bound = false;
            if (tr) { m_TrM = null; m_TrQ = q; }
        }

        void Finish(Site e)   // urea page line 332-344, made generic
        {
            if (!e.HasJob) return;
            e.HasJob = false; var x = m_Rx[e.JobRx]; int ri = e.JobRx; Reserve(x, -1);
            if (e.Job.Count == 0 && x.InT.Length > 0) return;
            SitePos(e, out double sx, out double sy, out double sz);
            Fired[ri]++; Events++; if (x.Transport) Transports++; if (x.Counts) Made++; EdgeT[ri] = 1; m_Dirty = true; e.FiredAt = m_Now;
            bool tracked = m_TrM != null && e.Job.Contains(m_TrM);
            ShowReaction(x, sx, sy, sz, tracked);
            if (tracked) { TrackSteps++; m_Trail.Clear(); m_Film?.TrackTrail.Clear(); }
            for (int i = 0; i < x.HOutH.Length; i++) m_Hidden[x.HOutH[i] * NP + x.HOutP[i]]++;
            m_Reuse.Clear();
            foreach (var m in e.Job)
            {
                m.Bound = false; m.Cap = false; m.Go = null; ClearPath(m);
                int k = -1; for (int q = 0; q < x.InT.Length; q++) if (x.InT[q] == m.T && x.InP[q] == m.P) { k = q; break; }
                if (k >= 0 && x.InRes[k]) { Back(m, x.InR[k]); continue; }
                if (m == m_TrM) m_Reuse.Insert(0, m); else m_Reuse.Add(m);
            }
            Mol firstOut = null;
            if (x.Leaves)
            {
                var f = e.VRx >= 0 ? e.Face : null;
                foreach (var m in m_Reuse) { Leave(m, f != null ? f.Y : e.Y, f != null ? (f.Up ? 1 : -1) : m.Y > e.Y ? -1 : 1, m.X, m.Z); m_Mols.Remove(m); m.Dead = false; m_Spare.Add(m); }
            }
            else if (x.Transport)
            {   // the molecules come out on the other side of the membrane, at the carrier (or where they crossed)
                int k = 0;
                for (int o = 0; o < x.OutT.Length; o++)
                {
                    int side; if (e.VRx >= 0) side = e.Face.H; else { side = SideOfPool(e, x.OutP[o]); if (side < 0) side = x.OutR[o]; }
                    if (x.OutTr[o])
                    {
                        var src = k < m_Reuse.Count ? m_Reuse[k] : null; double ox = e.VRx >= 0 && src != null ? src.X : e.X, oz = e.VRx >= 0 && src != null ? src.Z : e.Z; var g = m_Reg[side];
                        double px, py, pz;
                        if (e.VRx >= 0) { px = ClampX(side, ox); py = e.Face.Up ? g.Y0 + 1 : g.Y1 - 1; pz = ClampZ(side, oz); } else SidePoint(e, side, ox, oz, out px, out py, out pz);
                        double tx = ClampX(side, px + Gauss() * ProdSpread), ty = ClampY(side, py + Gauss() * ProdSpread), tz = ClampZ(side, pz + Gauss() * ProdSpread);
                        Emit(x.OutT[o], px, py, pz, tx, ty, tz, side); continue;
                    }
                    var m = k < m_Reuse.Count ? m_Reuse[k++] : NewMol(); if (m == null) continue;
                    double mx = e.VRx >= 0 ? m.X : e.X, mz = e.VRx >= 0 ? m.Z : e.Z;
                    m.T = x.OutT[o]; m.P = x.OutP[o]; m.Reg = side; m.Slab = m_Reg[side].Kind == KSlab;
                    if (e.VRx >= 0) { var g = m_Reg[side]; double h = Math.Min(SideIn, (g.Y1 - g.Y0) / 2); m.X = ClampX(side, mx); m.Y = e.Face.Up ? g.Y0 + h : g.Y1 - h; m.Z = ClampZ(side, mz); }
                    else SidePoint(e, side, mx, mz, out m.X, out m.Y, out m.Z);
                    if (firstOut == null) firstOut = m;
                }
                for (; k < m_Reuse.Count; k++) FreeMol(m_Reuse[k]);
            }
            else
            {   // the inputs become the outputs at the site; an output nothing takes drifts away and fades
                int k = 0;
                for (int o = 0; o < x.OutT.Length; o++)
                {
                    int t = x.OutT[o], rg = x.OutR[o];
                    if (x.OutTr[o])
                    {
                        double tx = ClampX(rg, sx + Gauss() * ProdSpread), ty = ClampY(rg, sy + Gauss() * ProdSpread), tz = ClampZ(rg, sz + Gauss() * ProdSpread);
                        Emit(t, sx, sy, sz, tx, ty, tz, rg); continue;
                    }
                    int op = x.OutP[o], oreg = e.Reg >= 0 && m_Reg[e.Reg].Pool == op ? e.Reg : e.Carrier ? SideOfPool(e, op) : -1;
                    Mol m; bool reused = k < m_Reuse.Count;
                    if (reused) m = m_Reuse[k++];
                    else { m = NewMol(); if (m == null) continue; RandQ(out m.Qx, out m.Qy, out m.Qz, out m.Qw); m.X = sx; m.Y = sy; m.Z = sz; }
                    m.T = t; m.P = op;
                    if (oreg >= 0)
                    {
                        if (e.Carrier && (!reused || m.Reg != oreg)) SidePoint(e, oreg, e.X, e.Z, out m.X, out m.Y, out m.Z);
                        m.Reg = oreg; m.Y = ClampY(oreg, m.Y);
                    }
                    else if (reused && m_Reg[m.Reg].Pool == op) { }   // it stays where it waited, beside the enzyme in its own compartment
                    else
                    {   // at the enzyme, just across into the output's compartment
                        int r = m_SlabPool[op] && e.Reach != null && e.Reach[op] >= 0 ? e.Reach[op] : NearestRegionOfPool(op, sx, sy, sz); NearestIn(r, sx, sy, sz, out double qx, out double qy, out double qz);
                        m.Reg = r; m.X = qx; m.Y = m_Reg[r].Kind == KSlab ? (m_Reg[r].Y0 + m_Reg[r].Y1) / 2 : qy; m.Z = qz;
                    }
                    m.Slab = m_Reg[m.Reg].Kind == KSlab;
                    if (firstOut == null) firstOut = m;
                }
                for (; k < m_Reuse.Count; k++) FreeMol(m_Reuse[k]);
            }
            if (tracked && m_TrM == null && m_TrQ == null) m_TrM = firstOut;
            e.Job.Clear(); RecountTotals();
        }

        /// <summary>evShow (urea page line 560): a free text slot (or, for the tracked molecule, the first) shows the reaction at
        /// the enzyme for reactionTexts.seconds of film.</summary>
        void ShowReaction(Rx x, double px, double py, double pz, bool tracked)
        {
            if (x.Text.Length == 0 || m_Ev == null) return;
            int slot = -1; for (int i = 0; i < m_Ev.Length; i++) if (m_Now >= m_Ev[i].Until) { slot = i; break; }
            if (slot < 0 && tracked) slot = 0;
            if (slot < 0) return;
            m_Ev[slot].Until = m_Now + EvSeconds;
            var l = m_Ev[slot].L; if (l == null) return;
            l.Text = tracked ? x.TextTr : x.Text; l.Pos = new Vector3((float)px, (float)py, (float)pz); l.Hidden = false;
        }

        void AddFlash(double x, double y, double z)
        {
            if (m_NFlash == m_Flash.Length) { Array.Copy(m_Flash, 1, m_Flash, 0, m_NFlash - 1); m_NFlash--; }   // full: the oldest goes
            m_Flash[m_NFlash++] = new Flash { X = x, Y = y, Z = z, Life = FlashLife };
        }

        // =====================================================================================================================
        // drawing
        // =====================================================================================================================

        public override void Draw(float clock, float dt) { if (m_Ready) DrawCore(clock, dt); }

        public void DrawCore(float clock, float dt)
        {
            WriteStates();
            for (int i = 0; i < NS; i++) m_Cnt[i] = 0;
            double tw = (Walk ? TumbleUs : TumbleMs) * Math.Sqrt(Math.Max(0f, dt) * 60.0);   // per 1/60 s frame on the page
            var sh = Show;
            foreach (var m in m_Mols)
            {
                // (the page's slow tumble is still computed - the random stream stays sim_ref's - but never drawn: CellShow)
                if (!m.Bound && !m.Fixed && tw > 0) { double a = Gauss() * tw, b = Gauss() * tw, c = Gauss() * tw; Mul(ref m.Qx, ref m.Qy, ref m.Qz, ref m.Qw, a, b, c); }
                long sig = (((long)m.T * 4096 + m.P) * 4096 + m_Reg[m.Reg].IdIx) * 2 + (m.Bound ? 1 : 0);
                sh.Pose(ref m.H, sig, m.X, m.Y, m.Z, m.Qx, m.Qy, m.Qz, m.Qw, out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow);
                Put(m.T, px, py, pz, ox, oy, oz, ow);
            }
            foreach (var q in m_Prod)
            {
                if (sh.Product(ref q.H, q.X, q.Y, q.Z, q.Qx, q.Qy, q.Qz, q.Qw, out double px, out double py, out double pz, out double ox, out double oy, out double oz, out double ow))
                    Put(q.T, px, py, pz, ox, oy, oz, ow);
            }
            for (int i = 0; i < NS; i++) if (m_Draw[i] != null) m_Draw[i].Count = Mathf.Min(m_Cnt[i], m_Draw[i].Local.Length);
            if (m_TrM == null && m_TrQ == null) { PickTracked(); if (m_TrM != null) m_Dirty = true; }
            if (m_TrM != null || m_TrQ != null)
            {
                // where it is drawn (held: where it last reacted)
                var th = m_TrM != null ? m_TrM.H : m_TrQ.H;
                double x = th.Has ? th.X : m_TrM != null ? m_TrM.X : m_TrQ.X, y = th.Has ? th.Y : m_TrM != null ? m_TrM.Y : m_TrQ.Y, z = th.Has ? th.Z : m_TrM != null ? m_TrM.Z : m_TrQ.Z;
                var p = new Vector3((float)x, (float)y, (float)z);
                if (m_Tracker != null && m_Tracker.Local.Length > 0) { m_Tracker.Count = 1; SetTRS(ref m_Tracker.Local[0], x, y, z, 0, 0, 0, 1, TrackerScale); m_Tracker.Opacity = .35f + .6f * sh.Pulse; }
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
            float newest = 0f; int nf = 0;
            for (int i = 0; i < m_NFlash; i++)
            {
                var f = m_Flash[i]; newest = Mathf.Max(newest, f.Life / FlashLife);
                if (m_FlashDraw != null && nf < m_FlashDraw.Local.Length) SetTRS(ref m_FlashDraw.Local[nf++], f.X, f.Y, f.Z, 0, 0, 0, 1, FlashFrom + (FlashTo - FlashFrom) * (1f - f.Life / FlashLife));
            }
            if (m_FlashDraw != null) { m_FlashDraw.Count = nf; m_FlashDraw.Opacity = newest; }
            for (int i = 0; i < m_Ev.Length; i++) if (m_Ev[i].L != null && !m_Ev[i].L.Hidden && m_Now >= m_Ev[i].Until) m_Ev[i].L.Hidden = true;
            for (int i = 0; i < m_Lit.Length; i++) if (m_Lit[i] != EdgeT[i] > 0) { m_Lit[i] = EdgeT[i] > 0; m_Dirty = true; }
            m_PanelAcc += Mathf.Max(0f, dt);
            if (m_Dirty && m_PanelAcc >= PanelEvery) { m_PanelAcc = 0f; m_Dirty = false; BuildCounter(); }
        }

        void PickTracked()
        {
            foreach (var m in m_Mols) if (m.T == m_TrT && (m_TrP < 0 || m.P == m_TrP) && !m.Dead && !m.Fixed) { m_TrM = m; return; }
            foreach (var m in m_Mols) if (m.T == m_TrT && !m.Dead && !m.Fixed) { m_TrM = m; return; }
            for (int i = 0; i < m_Nodes.Length; i++) foreach (var m in m_Mols) if (m.T == m_Nodes[i].T && !m.Dead && !m.Fixed) { m_TrM = m; return; }
        }

        void Put(int t, double x, double y, double z, double qx, double qy, double qz, double qw)
        {
            var d = m_Draw[t]; if (d == null) return;
            if (m_Cnt[t] >= d.Local.Length) return;   // never more than the draw's slots
            SetTRS(ref d.Local[m_Cnt[t]], x, y, z, qx, qy, qz, qw, 1f); m_Cnt[t]++;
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

        // =====================================================================================================================
        // the side panel and the counters
        // =====================================================================================================================

        /// <summary>Molecules of kind t in pool p (p &lt; 0: all).</summary>
        public int CountOf(int t, int p) { int n = 0; foreach (var m in m_Mols) if (m.T == t && (p < 0 || m.P == p)) n++; return n; }
        /// <summary>A panel node as it is drawn: its species' molecules in its region (bound ones too), the short-lived products of
        /// its kind still drawn there, and its hidden intermediates.</summary>
        int CountRegion(Node n)
        {
            int c = 0;
            foreach (var m in m_Mols) if (Has(n.Ts, m.T) && m_Reg[m.Reg].IdIx == n.IdIx) c++;
            foreach (var q in m_Prod) if (q.Reg >= 0 && Has(n.Ts, q.T) && m_Reg[q.Reg].IdIx == n.IdIx) c++;
            foreach (int h in n.Hs) c += m_Hidden[h * NP + n.Pool];
            return c;
        }
        int CountPool(Node n) { int c = 0; foreach (var m in m_Mols) if (Has(n.Ts, m.T) && m.P == n.Pool) c++; foreach (int h in n.Hs) c += m_Hidden[h * NP + n.Pool]; return c; }

        /// <summary>The counters by their sim-keys.json names (data/films-gen/SIM.md section 8.3): count.&lt;i&gt;.&lt;species&gt;@&lt;region&gt;,
        /// countPool.*, flow.&lt;edge&gt;.&lt;enzyme&gt;[.backward], fired.&lt;reaction&gt;, made, reactionsSoFar, transports, leftTheBox,
        /// tracked.steps, tracked.state.</summary>
        public override bool TryCounter(string key, out double value)
        {
            value = 0; if (!m_Ready || key == null || !m_CounterKey.TryGetValue(key, out int ck)) return false;
            int kind = ck >> 20, i = ck & 0xFFFFF;
            switch (kind)
            {
                case 0: value = CountRegion(m_Nodes[i]); return true;
                case 1: value = CountPool(m_Nodes[i]); return true;
                case 2: value = KindFired(m_Edges[i].K, false); return true;
                case 3: value = KindFired(m_Edges[i].K, true); return true;
                case 4: value = Fired[i]; return true;
                case 5: value = Made; return true;
                case 6: value = Events; return true;
                case 7: value = Transports; return true;
                case 8: value = Left; return true;
                case 9: value = TrackSteps; return true;
                case 10: value = m_TrM != null ? m_TrM.T : m_TrQ != null ? m_TrQ.T : -1; return true;
            }
            return false;
        }

        void BuildCounter()
        {
            var b = m_Sb; b.Clear();
            int trT = m_TrM != null ? m_TrM.T : -1, trI = m_TrM != null ? m_Reg[m_TrM.Reg].IdIx : -1;
            b.Append("<b>").Append(m_Title).Append("</b>  <alpha=#BB>2D reference, not the 3D layout<alpha=#FF>\n<size=85%>");
            int prevReg = -1;
            for (int i = 0; i < m_Nodes.Length; i++)
            {
                var n = m_Nodes[i];
                if (n.IdIx != prevReg) { prevReg = n.IdIx; b.Append("<alpha=#BB>").Append(m_Reg[n.Reg].Name).Append("<alpha=#FF>\n"); }
                bool tr = Has(n.Ts, trT) && n.IdIx == trI, lit = false;
                foreach (var e in m_Edges) if (e.B == i && EdgeLit(e.K)) lit = true;
                if (tr) b.Append("<color=#35E0FF>"); else if (lit) b.Append("<color=#FFFFFF>");
                b.Append(n.Label).Append(" <b>").AppendNum(CountRegion(n)).Append("</b>");
                if (tr || lit) b.Append("</color>");
                bool first = true;
                foreach (var e in m_Edges)
                {
                    if (e.A != i || e.K < 0) continue;
                    b.Append(first ? "   > " : " / "); first = false;
                    bool el = EdgeLit(e.K); if (el) b.Append("<color=#FFF07A>");
                    b.Append(m_Kind[e.K].Name).Append(' ').AppendNum(KindFired(e.K, false)); int bk = KindFired(e.K, true); if (bk > 0) b.Append('/').AppendNum(bk); if (el) b.Append("</color>");
                }
                b.Append('\n');
            }
            bool anyT = false;
            for (int r = 0; r < m_Rx.Length; r++)
            {
                var x = m_Rx[r]; if (!x.Transport) continue;
                b.Append(anyT ? "   " : "<alpha=#BB>across membranes<alpha=#FF>  "); anyT = true;
                bool el = EdgeT[r] > 0; if (el) b.Append("<color=#FFF07A>"); b.Append(x.Short).Append(' ').AppendNum(Fired[r]); if (el) b.Append("</color>");
            }
            if (anyT) b.Append('\n');
            if (m_CounterName.Length > 0) b.Append("<b><color=#5FD3C4>").Append(m_CounterName).Append(' ').AppendNum(Made).Append("</color></b>   ");
            b.AppendNum(Events).Append(" reactions so far\n");
            if (m_TrM != null || m_TrQ != null)
                b.Append("<color=#35E0FF><b>tracked: ").Append(m_TrM != null ? m_SpName[m_TrM.T] : m_SpName[m_TrQ.T] + ", leaving the box").Append(" - ").AppendNum(TrackSteps).Append(" steps</b></color>\n");
            if (m_Mode >= 0) b.Append("<alpha=#BB>1 s of film = ").Append(m_ClockText[m_Mode]).Append("<alpha=#FF>");
            m_CounterVer++;
        }
        bool EdgeLit(int kind) { if (kind < 0) return false; foreach (int r in m_Kind[kind].Rxs) if (EdgeT[r] > 0) return true; return false; }
        int KindFired(int kind, bool back) { int n = 0; foreach (int r in m_Kind[kind].Rxs) if (m_Rx[r].Back == back) n += Fired[r]; return n; }

        // =====================================================================================================================
        // checks (the headless harness; not called by the app)
        // =====================================================================================================================

        /// <summary>sim_ref check(): every free molecule in its own pool and inside its piece (or at a pore, or on its way), no
        /// kind over its capacity, no draw over its slots. Empty = all hold.</summary>
        public string CheckInvariants()
        {
            var sb = new StringBuilder();
            foreach (var m in m_Mols)
            {
                var g = m_Reg[m.Reg];
                if (g.Pool != m.P) sb.Append($"{m_SpId[m.T]} pool {m.P} in {g.Id}; ");
                bool inBox = g.Kind == KBand || g.Kind == KSlab ? m.X >= g.X0 - 1e-6 && m.X <= g.X1 + 1e-6 && m.Y >= g.Y0 - 1e-6 && m.Y <= g.Y1 + 1e-6 && m.Z >= g.Z0 - 1e-6 && m.Z <= g.Z1 + 1e-6 : true;
                if (!m.Fixed && !m.Bound && !m.HasPath && !(inBox && Excluded(g, m.X, m.Y, m.Z)) && !Inside(g, m.X, m.Y, m.Z, 1e-6) && !NearPore(m.X, m.Z)) sb.Append($"{m_SpId[m.T]} outside {g.Id}#{g.K} at {m.X:F2},{m.Y:F2},{m.Z:F2}; ");
            }
            for (int t = 0; t < NS; t++)
            {
                if (m_Total[t] > m_Cap[t]) sb.Append($"{m_SpId[t]} {m_Total[t]} over capacity {m_Cap[t]}; ");
                if (m_Draw != null && m_Draw[t] != null && m_Draw[t].Count > m_Draw[t].Local.Length) sb.Append($"draw {m_SpId[t]} count over slots; ");
            }
            return sb.ToString();
        }

        /// <summary>Mass balance per kind and pool: now = start + sum over reactions of (times fired x what it makes - what it uses;
        /// resupplied inputs, short-lived products and VDAC passages not counted). Empty = it holds for every kind.</summary>
        public string MassBalance()
        {
            var sb = new StringBuilder();
            for (int t = 0; t < NS; t++)
                for (int p = 0; p < NP; p++)
                {
                    long want = m_Init[t * NP + p];
                    for (int r = 0; r < m_Rx.Length; r++)
                    {
                        var x = m_Rx[r]; if (Fired[r] == 0 || x.PoreTransit) continue; int net = 0;
                        for (int k = 0; k < x.InT.Length; k++) if (x.InT[k] == t && x.InP[k] == p && !x.InRes[k]) net -= x.InN[k];
                        for (int k = 0; k < x.OutT.Length; k++) if (x.OutT[k] == t && x.OutP[k] == p && !x.OutTr[k]) net++;
                        want += (long)net * Fired[r];
                    }
                    int have = CountOf(t, p);
                    if (have != want) sb.Append($"mass {m_SpId[t]}@pool{p}: {have} != {want}; ");
                }
            int made = 0; for (int r = 0; r < m_Rx.Length; r++) if (m_Rx[r].Counts) made += Fired[r];
            if (made != Made) sb.Append($"counter {Made} != sum of its reactions {made}; ");
            int ev = 0; foreach (int f in Fired) ev += f; if (ev != Events) sb.Append($"events {Events} != sum of fired {ev}; ");
            return sb.ToString();
        }

        /// <summary>For the check: the pool index of a region id, and the pieces, routes and reactions.</summary>
        public int PoolOfRegion(string id) { foreach (var g in m_Reg) if (g.Id == id) return g.Pool; return -1; }
        public string Describe()
        {
            var sb = new StringBuilder();
            string[] kn = { "band", "sphere", "tube", "slab" };
            foreach (var g in m_Reg)
            {
                sb.Append($"region {g.Id}#{g.K}:{kn[g.Kind]}:pool{g.Pool} x [{g.X0}, {g.X1}] y [{g.Y0}, {g.Y1}] z [{g.Z0}, {g.Z1}] simple {g.Simple} excl {g.Ex.Length} lat [{string.Join(",", g.Lat)}]");
                foreach (var n in g.Up) sb.Append($" up>{n.H}{(n.Open ? " open" : "")}{(n.Pore ? " pore" : "")}{(n.Memb >= 0 ? " " + m_Memb[n.Memb].Id : "")}");
                foreach (var n in g.Dn) sb.Append($" dn>{n.H}{(n.Open ? " open" : "")}{(n.Pore ? " pore" : "")}{(n.Memb >= 0 ? " " + m_Memb[n.Memb].Id : "")}");
                sb.Append('\n');
            }
            sb.Append($"pore membrane {m_PoreMemb ?? "-"} ({m_Pores.Length / 2} pores)\n");
            foreach (var x in m_Rx) sb.Append($"rx {x.Id}: enzyme {(x.Kind >= 0 ? m_Kind[x.Kind].Key : "-")} transport {x.Transport} leaves {x.Leaves} granule {x.Granule} rate {x.Rate:G4} faces {(x.Faces == null ? 0 : x.Faces.Length)} poreTransit {x.PoreTransit} counts {x.Counts} transientOut [{string.Join(",", x.OutTr)}] resupplied [{string.Join(",", x.InRes)}] hidden {x.HInH.Length}/{x.HOutH.Length}\n");
            foreach (var s in m_Skipped) sb.Append("not simulated: " + s + "\n");
            foreach (var s in m_Notes) sb.Append("note: " + s + "\n");
            sb.Append($"sites {m_Sites.Count}; modes "); for (int i = 0; i < m_ModeKey.Length; i++) sb.Append($"{m_ModeKey[i]}={m_ModeRs[i]} walk={m_ModeWalk[i]} '{m_ClockText[i]}'; ");
            sb.Append($"\ntracked species {(m_TrT >= 0 ? m_SpId[m_TrT] : "-")} pool {m_TrP}; caps "); for (int t = 0; t < NS; t++) sb.Append(m_Cap[t]).Append(' ');
            if (StatesBound.Length > 0) sb.Append("\ntwo-state proteins: " + StatesBound);
            if (Error.Length > 0) sb.Append("\nERROR:" + Error);
            return sb.ToString();
        }
    }
}
