using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0): the matrix simulation of the Krebs film, on two honest time scales (DESIGN.md 0.2).
    ///
    ///  - 1 microsecond of real time per second: every metabolite is a random walk with D = 1.5e-10 m2/s (Partikian et al.
    ///    1998: matrix diffusion 3-4x slower than water), reflected at the box walls. Nothing is pushed along a ring.
    ///  - 1 millisecond of real time per second: catalysis - an enzyme turns over when a substrate happens to be bound, at its
    ///    kcat (citrate synthase 280 /s, BioNumbers 101151; the others about 150 /s, order of magnitude) with a saturation term
    ///    n / (n + 3). The molecules' own motion at this scale would be a blur: the slow drift below is only the simulation's schedule
    ///    (who meets which enzyme when); it is DRAWN held, each molecule shown where it reacts (CellShow, behaviours.motion), and
    ///    the level line says so.
    ///
    /// 10 of each intermediate are shown: the right order of magnitude (at 0.1 mM this volume, 4.5e-19 L, holds about 27; an
    /// earlier "less than one" was a 1000x arithmetic error, which the size audit caught). Metabolites, NADH, GTP and CO2 are drawn as their real structures (PDB Chemical Component
    /// Dictionary ideal coordinates, heavy atoms, ball-and-stick, 1:1).
    /// </summary>
    public sealed partial class CellularFilm
    {
        public sealed class Enzyme { public string Key; public Vector3 Pos; public float Busy; public int Instance; public Draw Surface, ActiveSurface; }
        public sealed class Molecule { public int T; public Vector3 P, Goal; public bool HasGoal; public Quaternion Q; public float Bound; public Enzyme Enz; public bool Consumed; public CellHeld H; }   // (H: what is drawn, CellShow)
        sealed class Product { public Vector3 P, To; public string C; public float Life; public Quaternion Q; public CellHeld H; }

        public readonly List<Enzyme> Enzymes = new List<Enzyme>();
        public readonly List<Molecule> Mols = new List<Molecule>();
        readonly int[] m_FreeByType = new int[9];
        readonly List<Product> m_Prod = new List<Product>();
        readonly List<Draw> m_ReactionSurfaces = new List<Draw>();
        public CellRng Rng;
        public bool Microseconds;                       // true: 1 us of real time per second; false: 1 ms
        public int Events; public readonly int[] Flux = new int[8]; public readonly float[] EdgeFlash = new float[8];
        public readonly int[] MetCount = new int[9];
        public const double DiffusionNm2PerS = 1.5e8;    // small metabolite in the matrix: 1.5e-10 m2/s
        public const int MoleculesPerIntermediate = 10, AcetylCoA = 6;
        public const float DriftNmPerSecond = 14f;       // the drawn (slowed) drift at the millisecond clock
        public Draw[] MetDraws; public readonly Dictionary<string, Draw> ProductDraws = new Dictionary<string, Draw>();
        public Draw ProtonDraw, TrackDraw;
        // One tracked molecule (like an isotope label): the same rules as all the others, only marked, so the cycle can be followed
        // inside the crowd. Disclosed bias: when it is among an enzyme's free substrates, that enzyme takes it half the time.
        public Molecule Tracked; public int TrackSteps, TrackLaps;
        public readonly List<Vector3> TrackTrail = new List<Vector3>();
        public Label TrackLabel, ReactionLabel;
        public string LastReaction = ""; public float LastReactionAge = 99f; public Vector3 LastReactionAt;
        // Carbon takes the tint; O, N, P, S the app's own; the others CPK (Jmol) colours: every element in the films' ligands.json
        // (C N O P S H, and Na K Ca Mg Fe Zn Cl F Pb).
        static readonly Dictionary<string, int> ElementColour = new Dictionary<string, int> { { "O", 0xff3b30 }, { "N", 0x3b7bff }, { "P", 0xffa020 }, { "S", 0xffe14a },
            { "H", 0xffffff }, { "Na", 0xab5cf2 }, { "K", 0x8f40d4 }, { "Ca", 0x3dff00 }, { "Mg", 0x8aff00 }, { "Fe", 0xe06633 }, { "Zn", 0x7d80b0 },
            { "Cl", 0x1ff01f }, { "F", 0x90e050 }, { "Pb", 0x575961 } };

        /// <summary>A ligand as ball-and-stick, in nanometres: atoms 0.07 nm balls coloured by element (carbon = the tint),
        /// bonds 0.018 nm sticks.</summary>
        public Mesh BallStick(string ccd, Color tint)
        {
            var lg = Ligands[ccd]; var b = new CellMesh.B { Colours = true };
            for (int i = 0; i < lg.Pos.Length; i++)
            {
                b.Paint = ElementColour.TryGetValue(lg.El[i], out int c) ? (Color32)Hex(c) : (Color32)tint;
                CellMesh.Ico(b, lg.Pos[i], 0.07f, 0, true);
            }
            b.Paint = Hex(0xdddddd);
            for (int i = 0; i < lg.Bonds.Length; i += 2) CellMesh.Tube(b, lg.Pos[lg.Bonds[i]], lg.Pos[lg.Bonds[i + 1]], 0.018f, 5);
            return b.Build("Cellular " + lg.Name);
        }

        /// <summary>The same molecule, light: every heavy atom still at its real place, as a small 8-triangle bead, no bonds. All
        /// molecules are drawn like this (instanced); only the ONE that is selected gets its full ball-and-stick structure
        /// (owner, alpha1: "show one selected molecule with its correct structure at a time, others as light instanced shapes").</summary>
        public Mesh LightMolecule(string ccd, Color tint)
        {
            var lg = Ligands[ccd]; var b = new CellMesh.B { Colours = true };
            for (int i = 0; i < lg.Pos.Length; i++)
            {
                b.Paint = ElementColour.TryGetValue(lg.El[i], out int c) ? (Color32)Hex(c) : (Color32)tint;
                Vector3 p = lg.Pos[i]; const float r = 0.085f; int k = b.V.Count;
                Vector3[] v = { p + Vector3.up * r, p + Vector3.right * r, p + Vector3.forward * r, p - Vector3.right * r, p - Vector3.forward * r, p - Vector3.up * r };
                foreach (var q in v) b.Add(q, (q - p).normalized, Vector2.zero);
                int[] t = { 0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1, 5, 2, 1, 5, 3, 2, 5, 4, 3, 5, 1, 4 };
                foreach (int j in t) b.I.Add(k + j);
            }
            return b.Build("Cellular " + lg.Name + " (light)");
        }
        public readonly Dictionary<string, Mesh> FullMolecule = new Dictionary<string, Mesh>();
        public Molecule Selected; public Draw SelectedDraw;
        /// <summary>The one molecule shown with its full structure (null: none).</summary>
        public void SelectMolecule(Molecule m) { Selected = m; }

        Vector3 RandBox() { float x = BX[0] + Rng.F() * (BX[1] - BX[0]), y = BY[0] + Rng.F() * (BY[1] - BY[0]), z = (Rng.F() - 0.5f) * 2 * (GZ - 1); return new Vector3(x, y, z); }
        static Quaternion EulerXyz(float x, float y, float z) =>
            Quaternion.AngleAxis(x * Mathf.Rad2Deg, Vector3.right) * Quaternion.AngleAxis(y * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(z * Mathf.Rad2Deg, Vector3.forward);

        void BuildMolecules()
        {
            int n = 9 * MoleculesPerIntermediate + AcetylCoA;
            MetDraws = new Draw[9];
            for (int t = 0; t < 9; t++)
            {
                var ms = new List<Matrix4x4>(); for (int i = 0; i < n; i++) ms.Add(Matrix4x4.identity);
                FullMolecule[Ccd[t]] = BallStick(Ccd[t], Hex(MetColour[t]));
                var d = AddInstanced(Met[t] + " (PDB ligand " + Ccd[t] + ")", FrameMito, FadeSlab, LightMolecule(Ccd[t], Hex(MetColour[t])), Color.white, ms, "mets");
                d.VertexColour = true; d.Met = t; d.Count = 0; d.Radius = 1.2f; MetDraws[t] = d;
            }
            foreach (var (k, col) in new[] { ("CO2", 0xdddddd), ("NAI", 0x7ef7a0), ("GTP", 0xffd27a) })
            {
                var ms = new List<Matrix4x4>(); for (int i = 0; i < 40; i++) ms.Add(Matrix4x4.identity);
                FullMolecule[k] = BallStick(k, Hex(col));
                var d = AddInstanced(Ligands[k].Name + " (PDB ligand " + k + ")", FrameMito, FadeSlab, LightMolecule(k, Hex(col)), Color.white, ms, "mets");
                d.VertexColour = true; d.Product = k; d.Count = 0; d.Radius = 1.2f; ProductDraws[k] = d;
            }
            { var ms = new List<Matrix4x4>(); for (int i = 0; i < 60; i++) ms.Add(Matrix4x4.identity);
              ProtonDraw = AddInstanced("protons (H+), shown as red dots", FrameMito, FadeSlab, Make("proton", b => CellMesh.Ico(b, Vector3.zero, 0.5f, 0, false)), Hex(0xff5050), ms);
              ProtonDraw.Unlit = true; ProtonDraw.Count = 0; ProtonDraw.Radius = 0.6f; ProtonDraw.Moves = true; }
            SelectedDraw = Add("the selected molecule, full structure", FrameMito, FadeSlab, FullMolecule["CIT"], Color.white);
            SelectedDraw.VertexColour = true; SelectedDraw.Count = 0; SelectedDraw.Radius = 1.2f; SelectedDraw.Moves = true;
            TrackDraw = Add("tracked molecule", FrameMito, FadeSlab, MetDraws[0].Mesh, Color.white);
            TrackDraw.VertexColour = true; TrackDraw.Radius = 1.2f; TrackDraw.Moves = true;
            TrackDraw.Emissive = new Color(0.06f, 0.32f, 0.42f);
            // Share the measured protein mesh. A reacting copy switches batches for its bound time, then rejoins its siblings.
            var activeByKey = new Dictionary<string, Draw>();
            foreach (var e in Enzymes)
            {
                if (!activeByKey.TryGetValue(e.Key, out var active))
                {
                    var surface = Draws.Find(d => d.Prot == e.Key);
                    surface.StateHide = new bool[surface.Count]; surface.StateShown = surface.Count;
                    active = AddInstanced("reacting " + surface.Name, FrameMito, FadeSlab, surface.Mesh, surface.Color, new List<Matrix4x4>(surface.Local));
                    active.Emissive = new Color(0.72f, 0.45f, 0.1f); active.Moves = true;
                    active.Closed = surface.Closed; active.Radius = surface.Radius; active.Count = 0;
                    activeByKey.Add(e.Key, active); m_ReactionSurfaces.Add(active);
                }
                e.Surface = Draws.Find(d => d.Prot == e.Key); e.ActiveSurface = active;
            }
            TrackLabel = new Label { Text = "tracked molecule", Frame = FrameMito, Fade = FadeSlab }; Labels.Add(TrackLabel);
            ReactionLabel = new Label { Text = "", Frame = FrameMito, Fade = FadeSlab, Hidden = true }; Labels.Add(ReactionLabel);
            for (int i = 0; i < n; i++) Mols.Add(new Molecule { T = i < 9 * MoleculesPerIntermediate ? i / MoleculesPerIntermediate : 8 });
            foreach (var m in Mols) { m.P = RandBox(); float ex = Rng.F() * 6, ey = Rng.F() * 6, ez = Rng.F() * 6; m.Q = EulerXyz(ex, ey, ez); }
            Tracked = Mols[0];   // a citrate
        }

        static readonly (float x, float y, int s)[] s_PumpSites = { (100, -40, -1), (132, -82, -1), (150, -38, -1), (140, -90, 1), (108, -28, 1), (98, -72, 1) };   // (not made anew every frame)
        static float Refl(float v, float a, float b) => v < a ? 2 * a - v : v > b ? 2 * b - v : v;

        /// <summary>One step: dtFilm seconds of film, i.e. dtFilm microseconds or milliseconds of real time.</summary>
        public void SimStep(float dtFilm)
        {
            double realDt = dtFilm * (Microseconds ? 1e-6 : 1e-3);
            float sigma = Microseconds ? (float)Math.Sqrt(2 * DiffusionNm2PerS * realDt) : 0f;
            foreach (var m in Mols)
            {
                if (m.Bound > 0) { m.Bound -= dtFilm; if (m.Bound <= 0) Finish(m); continue; }
                if (Microseconds)
                {
                    float s = sigma;
                    float dx = Rng.Gauss() * s, dy = Rng.Gauss() * s, dz = Rng.Gauss() * s;
                    m.P = new Vector3(Refl(m.P.x + dx, BX[0], BX[1]), Refl(m.P.y + dy, BY[0], BY[1]), Refl(m.P.z + dz, -GZ + 1, GZ - 1));
                }
                else
                {
                    // At this time scale the real motion would be a blur (a molecule crosses the box thousands of times a second), so
                    // the simulation's slow drift - toward a random point, then the next (drawn held: CellShow, SYNC.md 5) (DESIGN
                    // 0.58: molecules must be followable; no per-frame reshuffling). The reactions keep their real relative rates.
                    if (!m.HasGoal || Vector3.Distance(m.P, m.Goal) < 2f) { m.Goal = RandBox(); m.HasGoal = true; }
                    m.P += (m.Goal - m.P).normalized * (dtFilm * DriftNmPerSecond);
                }
            }
            if (!Microseconds)
            {
                // Count once after all releases. Reservations below are visible to later enzymes this tick.
                Array.Clear(m_FreeByType, 0, m_FreeByType.Length);
                foreach (var m in Mols) if (m.Bound <= 0) m_FreeByType[m.T]++;
                foreach (var e in Enzymes)
                {
                    if (e.Busy > 0) { e.Busy -= dtFilm; continue; }
                    int st = Subs[e.Key], available = m_FreeByType[st];
                    int n = e.Key == "cs" ? Mathf.Min(available, m_FreeByType[8]) : available;
                    double rate = Enz[e.Key].kcat * (n / (n + 3.0)) * realDt;
                    if (n > 0 && Rng.Next() < rate)
                    {
                        int pick = (int)(Rng.Next() * available), seen = 0; Molecule sub = null;
                        if (Tracked != null && Tracked.T == st && Tracked.Bound <= 0 && Rng.Next() < 0.5) sub = Tracked;
                        else foreach (var m in Mols) if (m.T == st && m.Bound <= 0) { if (seen++ == pick) { sub = m; break; } sub = m; }
                        if (sub != null)
                        {
                            StartReaction(e, sub);
                            m_FreeByType[st]--;
                            if (e.Key == "cs") m_FreeByType[8]--;
                        }
                    }
                }
            }
            for (int i = m_Prod.Count - 1; i >= 0; i--)
            {
                var q = m_Prod[i]; q.Life -= dtFilm;
                if (q.Life <= 0) { m_Prod.RemoveAt(i); continue; }
                q.P = Vector3.Lerp(q.P, q.To, Mathf.Min(1f, dtFilm * 1.2f));
            }
            for (int i = 0; i < 8; i++) EdgeFlash[i] = Mathf.Max(0f, EdgeFlash[i] - dtFilm * 1.5f);
            LastReactionAge += dtFilm; if (LastReactionAge > 2.2f) ReactionLabel.Hidden = true;
        }

        void StartReaction(Enzyme e, Molecule m)
        {
            e.Busy = 0.6f; m.Bound = 0.6f; m.Enz = e;
            float gx = Rng.Gauss(), gy = Rng.Gauss(), gz = Rng.Gauss();
            m.P = e.Pos + new Vector3(gx, gy, gz) * 1.5f;
            if (e.Key == "cs")
                foreach (var a in Mols) if (a.T == 8 && a.Bound <= 0) { a.Bound = 0.6f; a.Enz = e; a.P = e.Pos; a.Consumed = true; break; }
        }

        void Finish(Molecule m)
        {
            var e = m.Enz;
            if (m.Consumed) { m.Consumed = false; m.T = 8; m.P = RandBox(); return; }   // acetyl-CoA is resupplied (from pyruvate and fatty acids)
            string k = e.Key; int s = Subs[k];
            // No unexplained blinking: each reaction is written out - enzyme: substrate -> product.
            string from = k == "cs" ? "oxaloacetate + acetyl-CoA" : Met[s], extra = k == "idh" || k == "ogdh" ? " + CO2 + NADH" : k == "mdh" ? " + NADH" : k == "scs" ? " + GTP" : "";
            LastReaction = Enz[k].name + ": " + from + " -> " + Met[(s + 1) % 8] + extra; LastReactionAge = 0f; LastReactionAt = e.Pos;
            ReactionLabel.Text = LastReaction; ReactionLabel.Pos = e.Pos + new Vector3(0, 7f, 0); ReactionLabel.Hidden = false;
            m.T = (s + 1) % 8; Events++; Flux[s]++; EdgeFlash[s] = 1f;
            if (m == Tracked) { TrackSteps++; if (k == "cs") TrackLaps++; TrackTrail.Clear(); }
            void Emit(string c, Vector3 to, float life) => m_Prod.Add(new Product { P = e.Pos, To = to, C = c, Life = life, Q = m.Q });
            if (k == "idh" || k == "ogdh") { Emit("CO2", e.Pos + new Vector3(0, 60, 0), 2.5f); Emit("NAI", NearestC1(e.Pos), 2.2f); }
            if (k == "mdh") Emit("NAI", NearestC1(e.Pos), 2.2f);
            if (k == "scs") Emit("GTP", e.Pos + new Vector3(0, 0, 8), 1.5f);
        }

        /// <summary>The products on their way (CO2, NADH, GTP): place and CCD id, for pointing at them.</summary>
        public IEnumerable<(Vector3 pos, string ccd)> ProductsNow() { foreach (var q in m_Prod) yield return (q.P, q.C); }

        Vector3 NearestC1(Vector3 p) { Vector3 best = C1Sites[0]; foreach (var c in C1Sites) if (Vector3.Distance(c, p) < Vector3.Distance(best, p)) best = c; return best; }

        /// <summary>Writes the molecules into their instance matrices (and tumbles them on the microsecond scale).</summary>
        public void DrawSim(float clock, float dt)
        {
            for (int t = 0; t < 9; t++) { MetDraws[t].Count = 0; MetCount[t] = 0; }
            SelectedDraw.Count = Selected != null ? 1 : 0;
            TrackDraw.Count = 0;
            var sh = Show;
            bool replaceOaa = HandoffCargo != null && HandoffCargo.Count > 0;
            foreach (var m in Mols)
            {
                // (the slow tumble is still computed - the random stream is unchanged - but never drawn: CellShow)
                if (Microseconds) { float a = Rng.Gauss() * 0.05f, b = Rng.Gauss() * 0.05f, c = Rng.Gauss() * 0.05f; m.Q = m.Q * EulerXyz(a, b, c); }
                MetCount[m.T]++;
                sh.Pose(ref m.H, (long)m.T * 2 + (m.Bound > 0 ? 1 : 0), m.P, m.Q, out var mp, out var mq);
                if (replaceOaa && m.T == 7 && m != Selected && m != Tracked)
                {
                    replaceOaa = false; continue;
                }
                if (m == Selected) { SelectedDraw.Mesh = FullMolecule[Ccd[m.T]]; SelectedDraw.Local[0] = Matrix4x4.TRS(mp, mq, Vector3.one); continue; }
                var d = MetDraws[m.T];
                if (m == Tracked) { TrackDraw.Mesh = d.Mesh; d = TrackDraw; }
                d.Local[d.Count++] = Matrix4x4.TRS(mp, mq, Vector3.one);
            }
            foreach (var kv in ProductDraws) kv.Value.Count = 0;
            foreach (var q in m_Prod) { var d = ProductDraws[q.C]; if (d.Count >= 40) continue; if (sh.Product(ref q.H, q.P, q.Q, out var qp, out var qq)) d.Local[d.Count++] = Matrix4x4.TRS(qp, qq, Vector3.one); }
            foreach (var d in m_ReactionSurfaces) d.Count = 0;
            foreach (var e in Enzymes)
            {
                var d = e.Surface;
                bool staged = HandoffReplaces(e);
                bool reacting = e.Busy > 0;
                bool hidden = staged || reacting;
                if (d.StateHide[e.Instance] != hidden)
                {
                    d.StateHide[e.Instance] = hidden;
                    d.StateShown += hidden ? -1 : 1;
                }
                if (reacting && !staged && d.HiddenInstance != e.Instance)
                    e.ActiveSurface.Local[e.ActiveSurface.Count++] = d.Local[e.Instance];
            }
            // The trail follows the actual molecule during the microsecond random walk.
            if (Tracked != null)
            {
                var tp = Tracked.H.Has ? new Vector3((float)Tracked.H.X, (float)Tracked.H.Y, (float)Tracked.H.Z) : Tracked.P;   // where it is drawn
                TrackLabel.Pos = tp;
                if (Microseconds && !sh.Held) { TrackTrail.Add(tp); if (TrackTrail.Count > 90) TrackTrail.RemoveAt(0); } else TrackTrail.Clear();
            }
            float fd = sh.FilmDt;
            if (ProtonDirection != m_LastProtonDirection)
            {
                m_ProtonN = 0; m_NextPump = 0; m_PumpPhase = 1; m_LastProtonDirection = ProtonDirection;
            }
            if (ProtonDirection == 0) { ProtonDraw.Count = 0; return; }
            int j = 0;
            for (int i = 0; i < m_ProtonN; i++)
            {
                var pm = m_Protons[i]; pm.Life -= fd;
                if (pm.Life > 0 && pm.Direction == ProtonDirection) m_Protons[j++] = pm;
            }
            m_ProtonN = j;
            if (fd > 0f && sh.ProtonRate > 0)
            {
                if (ProtonDirection < 0)
                {
                    // One equivalent per eighth-turn, staggered across the four synthases at steady state.
                    float before = RotorAngle * (4f / Mathf.PI);
                    float after = before + (float)(sh.ProtonRate * fd);
                    for (int i = 0; i < Atp.Count; i++)
                    {
                        float phase = (float)i / Atp.Count;
                        if (Mathf.FloorToInt(before + phase) == Mathf.FloorToInt(after + phase)) continue;
                        var p = Atp[i].group.MultiplyPoint3x4(new Vector3(RotorAxis.x, 0, RotorAxis.y));
                        AddCrossing(p);
                    }
                }
                else
                {
                    // Start at the framed complex I and distribute the steady-state total over the modeled pumps.
                    m_PumpPhase += sh.ProtonRate * fd * Atp.Count;
                    while (m_PumpPhase >= 1)
                    {
                        var (x, y, side) = s_PumpSites[m_NextPump];
                        AddCrossing(new Vector3(x, y, side * MZ));
                        m_NextPump = (m_NextPump + 1) % s_PumpSites.Length;
                        m_PumpPhase--;
                    }
                }
            }
            j = 0;
            for (int i = 0; i < m_ProtonN; i++)
            {
                var pm = m_Protons[i];
                float progress = Mathf.Clamp01((ProtonLife - pm.Life) / ProtonTravel);
                float fade = Mathf.Clamp01(pm.Life / 0.25f);
                Vector3 p = pm.P;
                p.z += Mathf.Sign(p.z) * pm.Direction * Mathf.Lerp(-7f, 7f, progress);
                ProtonDraw.Local[j++] = Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * fade);
            }
            ProtonDraw.Count = j;
        }

        /// <summary>Mean displacement of a metabolite in one microsecond (nm): what the narration calls "about thirty".</summary>
        public static double RmsStepNmPerMicrosecond => Math.Sqrt(6 * DiffusionNm2PerS * 1e-6);
        /// <summary>The ATP synthase rotor turns and the protons cross (behaviours.motion.perSeg: only where the narration says so).</summary>
        public bool RotorMoves = true;
        // The red dot represents a proton equivalent crossing the membrane, slowed to show transport direction.
        public int ProtonDirection; // +1 matrix to crista lumen, -1 lumen to matrix
        int m_LastProtonDirection, m_NextPump; double m_PumpPhase;
        void AddCrossing(Vector3 centre)
        {
            if (m_ProtonN < m_Protons.Length)
                m_Protons[m_ProtonN++] = new ProtonMark { P = centre, Direction = ProtonDirection, Life = ProtonLife };
        }
        struct ProtonMark { public Vector3 P; public int Direction; public float Life; }
        readonly ProtonMark[] m_Protons = new ProtonMark[60]; int m_ProtonN;
        const float ProtonLife = 1.0f, ProtonTravel = 0.75f;
    }
}
