// CELLULAR-MECH: one Reactome pathway as a true-scale molecular scene (Tier C / B), generated from the pack data.
//
//  - Everything is in nanometres in the scene's own frame (the box centre is the origin); the app turns that into the room.
//  - What is drawn and why (DESIGN.md 0): enzymes are their real PDB structures (or AlphaFold, labelled PREDICTED; or a
//    labelled placeholder shell), small molecules their real 3D models; positions, copy numbers and the crowding are SIMULATED.
//  - Two time scales, as in the films: DIFFUSION (1 us of real time per second: random walks at real diffusion
//    coefficients) and REACTIONS (100 ms per second: turnovers at kcat by chance at the enzyme; the drift between is slowed
//    for the eye and says so). Nothing is forced: a reaction happens only when an enzyme copy draws it at its rate.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>A compartment template's free space (batch T2): per zone the y ranges (nm) relative to the membrane's surface
    /// h(x, z), and keep-out boxes around structures that cross the layers (pores, crista junctions). Scene frame (z negated).</summary>
    public sealed class MechZones
    {
        public readonly Dictionary<int, List<Vector2>> Follow = new Dictionary<int, List<Vector2>>();
        public float[,] H; public float X0, Z0, Step = 4f, Foot = 80f;
        public readonly List<Bounds> KeepOut = new List<Bounds>();
        public float SurfaceY(float x, float zScene)
        {
            if (H == null) return 0f;
            float z = -zScene, fi = Mathf.Clamp((x - X0) / Step, 0f, H.GetLength(0) - 1.001f), fk = Mathf.Clamp((z - Z0) / Step, 0f, H.GetLength(1) - 1.001f);
            int i = (int)fi, k = (int)fk; float u = fi - i, v = fk - k;
            return Mathf.Lerp(Mathf.Lerp(H[i, k], H[i + 1, k], u), Mathf.Lerp(H[i, k + 1], H[i + 1, k + 1], u), v);
        }
        public bool Blocked(Vector3 p, float r) { foreach (var b in KeepOut) { var e = b; e.Expand(2f * r); if (e.Contains(p)) return true; } return false; }
    }

    public sealed class MechScene
    {
        // ---- compartment templates: which one a box shows (a membrane's own, or for a lumen the membrane that bounds it) -----
        static readonly Dictionary<string, (string a, string b)> Sides = new Dictionary<string, (string, string)>
        {
            { "mitochondrial inner membrane", ("mitochondrial intermembrane space", "mitochondrial matrix") }, { "endoplasmic reticulum membrane", ("cytosol", "endoplasmic reticulum lumen") },
            { "Golgi membrane", ("cytosol", "Golgi lumen") }, { "lysosomal membrane", ("cytosol", "lysosomal lumen") }, { "peroxisomal membrane", ("cytosol", "peroxisomal matrix") },
            { "endosome membrane", ("cytosol", "endosome lumen") }, { "nuclear envelope", ("cytosol", "nucleoplasm") }, { "plasma membrane", ("extracellular region", "cytosol") },
        };
        static readonly Dictionary<string, string> LumenMembrane = new Dictionary<string, string>
        {
            { "mito_matrix", "mitochondrial inner membrane" }, { "er_lumen", "endoplasmic reticulum membrane" }, { "golgi_lumen", "Golgi membrane" }, { "lysosome", "lysosomal membrane" },
            { "peroxisome", "peroxisomal membrane" }, { "vesicle", "endosome membrane" }, { "nucleoplasm", "nuclear envelope" }, { "extracellular", "plasma membrane" },
        };
        static readonly Dictionary<string, string> TemplateAlias = new Dictionary<string, string>
        {
            { "late-endosome-membrane", "endosome-membrane" }, { "early-endosome-membrane", "endosome-membrane" }, { "endocytic-vesicle-membrane", "endosome-membrane" },
            { "golgi-associated-vesicle-membrane", "endosome-membrane" }, { "secretory-granule-membrane", "endosome-membrane" }, { "phagocytic-vesicle-membrane", "endosome-membrane" },
        };
        public static string Slug(string s) { var b = new System.Text.StringBuilder(); foreach (char c in (s ?? "").ToLowerInvariant()) b.Append(char.IsLetterOrDigit(c) ? c : '-'); return b.ToString().Trim('-'); }
        public static string TemplateId(MechPack.Template t)
        {
            if (t == null || string.IsNullOrEmpty(t.Membrane)) return t?.Id;
            string id = Slug(t.Membrane); return TemplateAlias.TryGetValue(id, out var a) ? a : id;
        }
        public string TemplateNow => TemplateId(Tpl);

        // ---- the numbers (each with its source; shown in the side text) ------------------------------------------------------
        public const float DSmallNm2PerS = 1.5e8f;      // small metabolite in cytoplasm, about 1.5e-10 m2/s (3-4x below water; as in the films)
        public const float DProteinNm2PerS = 2.5e7f;    // GFP-sized protein in cytoplasm, about 25 um2/s (Swaminathan et al. 1997); scaled by 1/radius
        public const float CrowdFraction = 0.20f;       // macromolecules fill 20-30% of the cytoplasm (Ellis 2001); the low end
        public const float CrowdDrawn = 0.08f;          // about one in twelve crowders drawn, as faint shells, so the pathway stays visible
        public const float CrowdRadiusNm = 2.5f;        // a typical 50 kDa protein is about 5 nm across
        public const float BilayerNm = 3.7f;            // head group to head group, fluid DOPC (Kucerka et al. 2008)
        public const float SlowUs = 1e-6f, SlowMs = 0.1f;   // real seconds per shown second in the two modes

        public sealed class Kind
        {
            public string Key, Name, Label, Src, Lab; public int Sp; public bool Protein, Enzyme, Molecule, Placeholder, Crowd, Currency, Site;
            public Mesh Mesh; public Color Colour = Color.white; public float RadiusNm = 1f; public readonly List<Item> Items = new List<Item>();
            public float Glow;
        }
        public sealed class Item
        {
            public Kind K; public Vector3 P, From, To; public Quaternion Q = Quaternion.identity; public float T = -1f, Life = -1f; public bool Hidden;
            public Enzyme E; public int Zone;   // 0 whole box, 1 side A (y > 0), 2 side B (y < 0), 3 membrane plane
            public Vector2 YRange = new Vector2(float.MinValue, float.MaxValue);   // the template's free space for this item (zones), else unbounded
        }
        public sealed class Enzyme { public Item It; public readonly List<MechPack.Reaction> Rx = new List<MechPack.Reaction>(); public float Busy; public bool Site; }   // Site: an uncatalysed step (binding, transport) - no enzyme
        public sealed class Event { public MechPack.Reaction Rx; public Enzyme E; public string Text; public float Age; }

        public MechPack Pack; public MechPack.Pathway Pw;
        public float BoxNm = 60f;                       // the simulated volume (cube edge)
        public readonly List<Kind> Kinds = new List<Kind>();
        public readonly List<Enzyme> Enzymes = new List<Enzyme>();
        public readonly List<Event> Events = new List<Event>();
        public readonly Dictionary<int, Kind> BySpecies = new Dictionary<int, Kind>();
        public readonly HashSet<int> Fired = new HashSet<int>();
        public int Turnovers; public float SimSeconds;  // real (simulated) time so far
        public bool Reactions = true;                   // REACTIONS mode (default: something happens) or DIFFUSION
        public float Rate = 1f;
        public MechPack.Template Tpl;                    // the compartments in the box: the window's own (data), else the pathway's
        public bool HasMembrane => Tpl != null && !string.IsNullOrEmpty(Tpl.Membrane);
        public string NotShown = "";
        public MechZones Zones;   // the active template's free space, or null
        readonly System.Random m_Rng;

        public MechScene(int seed) { m_Rng = new System.Random(seed); }
        float U() => (float)m_Rng.NextDouble();
        Vector3 InBox(float margin) { float h = BoxNm / 2f - margin; return new Vector3((U() * 2 - 1) * h, (U() * 2 - 1) * h, (U() * 2 - 1) * h); }
        Quaternion RandQ() => Quaternion.Euler(U() * 360f, U() * 360f, U() * 360f);

        public int ZoneOf(string comp)
        {
            if (!HasMembrane || string.IsNullOrEmpty(comp)) return 0;
            if (comp == Tpl.Membrane) return 3;
            if (comp == Tpl.SideA) return 1;
            if (comp == Tpl.SideB) return 2;
            return -1;   // elsewhere: not in this box
        }

        Vector3 Place(int zone, float r) { var yr = new Vector2(float.MinValue, float.MaxValue); return Place(zone, r, ref yr); }
        Vector3 Place(int zone, float r, ref Vector2 yr)
        {
            var p = InBox(r);
            if (Zones != null && Zones.Follow.TryGetValue(zone, out var ranges) && ranges.Count > 0)
            {
                // a free range the item fits in, measured from the membrane's own surface (thin compartments: the intermembrane
                // space, the ER lumen, the envelope gap), outside the keep-out boxes (pores, crista junctions); a few tries
                var fit = new List<Vector2>(); foreach (var g in ranges) if (g.y - g.x >= 2f * r) fit.Add(g);
                var gsel = fit.Count > 0 ? fit[m_Rng.Next(fit.Count)] : ranges[m_Rng.Next(ranges.Count)];
                yr = gsel; float lo = gsel.x + Mathf.Min(r, (gsel.y - gsel.x) / 2f), hi = gsel.y - Mathf.Min(r, (gsel.y - gsel.x) / 2f), half = Mathf.Min(BoxNm / 2f - r, Zones.Foot - r);
                for (int t = 0; t < 12; t++)
                {
                    p.x = (U() * 2 - 1) * half; p.z = (U() * 2 - 1) * half;
                    p.y = Mathf.Clamp(Zones.SurfaceY(p.x, p.z) + Mathf.Lerp(lo, hi, U()), -BoxNm / 2f + r, BoxNm / 2f - r);
                    if (!Zones.Blocked(p, r)) break;
                }
                return p;
            }
            if (zone == 1) p.y = Mathf.Lerp(BilayerNm / 2f + r, BoxNm / 2f - r, U());
            else if (zone == 2) p.y = -Mathf.Lerp(BilayerNm / 2f + r, BoxNm / 2f - r, U());
            else if (zone == 3) p.y = 0f;
            return p;
        }

        /// <summary>Builds the scene. surface(key) and molecule(key) return the loaded meshes (null: not available).</summary>
        public const int MaxEnzymeKinds = 14, MaxMoleculeKinds = 24, MaxParticipantKinds = 10;
        public const float SiteRatePerShownSecond = 0.33f;   // uncatalysed steps: an ILLUSTRATIVE pace (Reactome gives no rates), said in the side text
        public bool HasSites;   // the frame budget: a large pathway is shown a window of its reactions at a time

        /// <summary>The window of reactions shown, starting at reaction 'start' in the pathway's order: as many as fit in
        /// MaxEnzymeKinds distinct enzymes (at least one reaction).</summary>
        public static List<int> Window(MechPack pack, MechPack.Pathway pw, int start, out int end)
        {
            var rs = new List<int>(); var enz = new HashSet<int>(); end = start;
            for (int k = Math.Max(0, start); k < pw.Rx.Length; k++)
            {
                if (!pack.Rx.TryGetValue(pw.Rx[k], out var rx)) { end = k + 1; continue; }
                int add = 0; foreach (int c in rx.Cat) if (!enz.Contains(c)) add++;
                if (rs.Count > 0 && enz.Count + add > MaxEnzymeKinds) break;
                foreach (int c in rx.Cat) enz.Add(c); rs.Add(pw.Rx[k]); end = k + 1;
            }
            return rs;
        }
        public int WindowStart, WindowEnd; public readonly List<int> WindowRx = new List<int>();
        public bool Windowed => WindowStart > 0 || WindowEnd < Pw.Rx.Length;

        public static MechScene Build(MechPack pack, MechPack.Pathway pw, MechShapes shapes, Func<string, Mesh> surface, Func<string, Mesh> molecule, Mesh crowdMesh, Mesh placeholderMesh, int seed, int start = 0,
                                      Func<string, bool> hasTemplate = null, Func<string, MechZones> zonesOf = null)
        {
            var s = new MechScene(seed) { Pack = pack, Pw = pw, Tpl = pw.Tpl };
            MechPack.Win win = null; foreach (var w in pw.Windows) if (w.S <= start && start < w.E) { win = w; break; }
            if (win != null)
            {
                for (int k = win.S; k < Math.Min(win.E, pw.Rx.Length); k++) if (pack.Rx.ContainsKey(pw.Rx[k])) s.WindowRx.Add(pw.Rx[k]);
                s.WindowStart = win.S; s.WindowEnd = Math.Min(win.E, pw.Rx.Length); if (win.Tpl != null) s.Tpl = win.Tpl;
            }
            else { s.WindowRx.AddRange(Window(pack, pw, start, out int wEnd)); s.WindowStart = Math.Max(0, start); s.WindowEnd = wEnd; }
            // a lumen box shows the membrane that bounds it (cristae around the matrix, the ER sheet around its lumen), lumen on its real side
            if (hasTemplate != null && s.Tpl != null && string.IsNullOrEmpty(s.Tpl.Membrane) && LumenMembrane.TryGetValue(s.Tpl.Id ?? "", out var mem) && Sides.TryGetValue(mem, out var sd)
                && hasTemplate(TemplateId(new MechPack.Template { Membrane = mem })))
            {
                bool lumenIsA = mem == "plasma membrane";
                s.Tpl = new MechPack.Template { Main = s.Tpl.Main, Id = s.Tpl.Id, Membrane = mem, SideA = lumenIsA ? s.Tpl.Main : sd.a, SideB = lumenIsA ? sd.b : s.Tpl.Main, Elsewhere = s.Tpl.Elsewhere };
            }
            s.Zones = zonesOf?.Invoke(TemplateId(s.Tpl));
            var wEnz = new List<int>(); foreach (int r in s.WindowRx) if (pack.Rx.TryGetValue(r, out var wr)) foreach (int c in wr.Cat) if (!wEnz.Contains(c)) wEnz.Add(c);
            // Box size: room for the biggest enzyme a few times over (60 nm at least, 160 nm at most).
            float big = 0f;
            foreach (int e in wEnz) if (pack.Sp.TryGetValue(e, out var sp) && shapes.All.TryGetValue(sp.Shape, out var inf)) big = Mathf.Max(big, inf.Ext);
            s.BoxNm = Mathf.Clamp(big * 5f, 60f, 160f);
            var notShown = new List<string>();
            // Enzymes (catalysts of the pathway's reactions).
            foreach (int e in wEnz)
            {
                if (!pack.Sp.TryGetValue(e, out var sp)) continue;
                int zone = s.ZoneOf(sp.Comp); if (zone < 0) { notShown.Add(sp.Name + " (" + sp.Comp + ")"); continue; }
                shapes.All.TryGetValue(sp.Shape, out var inf);
                var k = new Kind { Key = sp.Shape, Sp = e, Protein = true, Enzyme = true, Name = sp.Name, Label = sp.Genes.Length > 0 && sp.Genes.Length <= 3 ? string.Join("/", sp.Genes) : sp.Name, Colour = EnzymeColour(s.Kinds.Count) };
                k.Mesh = inf != null ? surface(sp.Shape) : null;
                if (k.Mesh == null) { k.Mesh = placeholderMesh; k.Placeholder = true; int len = sp.Len > 0 ? sp.Len : 400; k.RadiusNm = MechShapes.PlaceholderRadiusNm(len); k.Lab = "PLACEHOLDER (no structure available): a sphere of the volume of its " + len + " residues" + (sp.Len > 0 ? " (UniProt)" : " (length unknown: a typical 400)"); k.Src = "none"; }
                else { k.RadiusNm = Mathf.Max(1.5f, inf.Ext / 2f); k.Lab = inf.Lab; k.Src = inf.Src; }
                s.Kinds.Add(k); s.BySpecies[e] = k;
                for (int c = 0; c < pack.CopiesEnzyme; c++)
                {
                    var it = new Item { K = k, Zone = zone, Q = s.RandQ() }; it.P = s.Place(zone, k.RadiusNm, ref it.YRange); k.Items.Add(it);
                    var en = new Enzyme { It = it }; it.E = en;
                    foreach (int r in s.WindowRx) if (pack.Rx.TryGetValue(r, out var rx) && Array.IndexOf(rx.Cat, e) >= 0) en.Rx.Add(rx);
                    if (en.Rx.Count > 0) s.Enzymes.Add(en);
                }
            }
            // Small molecules: the main metabolites, then the cofactors (fewer copies); water and protons are not drawn.
            var mets = new List<int>();
            foreach (int r in s.WindowRx) if (pack.Rx.TryGetValue(r, out var rx)) { foreach (int i in rx.In) if (!mets.Contains(i)) mets.Add(i); foreach (int o in rx.Out) if (!mets.Contains(o)) mets.Add(o); }
            { var main = new List<int>(); var cur = new List<int>(); foreach (int m in mets) (pack.Sp.TryGetValue(m, out var q) && q.Cur ? cur : main).Add(m); mets = main; mets.AddRange(cur); }   // main metabolites first, cofactors after
            int molKinds = 0;
            foreach (int m in mets)
            {
                if (!pack.Sp.TryGetValue(m, out var sp) || sp.Kind != "small" || s.BySpecies.ContainsKey(m)) continue;
                if (sp.Chebi == "15377" || sp.Chebi == "15378") continue;   // H2O, H+: everywhere, not drawn (said in the side text)
                int zone = s.ZoneOf(sp.Comp); if (zone < 0) continue;
                if (molKinds++ >= MaxMoleculeKinds) { notShown.Add(sp.Name + " (beyond the frame budget)"); continue; }
                shapes.All.TryGetValue(sp.Shape, out var inf);
                var k = new Kind { Key = sp.Shape, Sp = m, Molecule = true, Currency = sp.Cur, Name = sp.Label, Label = sp.Name, Colour = Color.white };
                k.Mesh = inf != null ? molecule(sp.Shape) : null;
                if (k.Mesh == null) { k.Mesh = placeholderMesh; k.Placeholder = true; k.RadiusNm = 0.4f; k.Lab = "PLACEHOLDER: no single 3D structure (a class of molecules or none in PDB / PubChem)"; k.Src = "ChEBI " + sp.Chebi; }
                else { k.RadiusNm = Mathf.Max(0.2f, inf.Ext / 2f); k.Lab = inf.Lab; k.Src = inf.Src; }
                s.Kinds.Add(k); s.BySpecies[m] = k;
                int n = sp.Cur ? Mathf.Max(2, pack.CopiesMolecule / 2) : pack.CopiesMolecule;
                for (int c = 0; c < n; c++) { var it = new Item { K = k, Zone = zone, Q = s.RandQ() }; it.P = s.Place(zone, k.RadiusNm, ref it.YRange); k.Items.Add(it); }
            }
            // Protein and complex participants (what binds, moves or is modified: signalling, gene expression, transport), as their
            // own structures; a complex whose structure is a component cluster says so in its label.
            int partKinds = 0;
            foreach (int m in mets)
            {
                if (!pack.Sp.TryGetValue(m, out var sp) || sp.Kind == "small" || s.BySpecies.ContainsKey(m)) continue;
                int zone = s.ZoneOf(sp.Comp); if (zone < 0) continue;
                if (partKinds++ >= MaxParticipantKinds) { notShown.Add(sp.Name + " (beyond the frame budget)"); continue; }
                shapes.All.TryGetValue(sp.Shape, out var inf);
                var k = new Kind { Key = sp.Shape, Sp = m, Protein = true, Name = sp.Name, Label = sp.Genes.Length > 0 && sp.Genes.Length <= 3 ? string.Join("/", sp.Genes) : sp.Name, Colour = Color.Lerp(EnzymeColour(s.Kinds.Count), new Color(0.85f, 0.85f, 0.85f), 0.45f) };
                k.Mesh = inf != null && inf.Kind == "prot" ? surface(sp.Shape) : null;
                if (k.Mesh == null) { k.Mesh = placeholderMesh; k.Placeholder = true; int len = sp.Len > 0 ? sp.Len : 400; k.RadiusNm = MechShapes.PlaceholderRadiusNm(len); k.Lab = "PLACEHOLDER (no structure available): a sphere of the volume of its " + len + " residues" + (sp.Len > 0 ? " (UniProt)" : " (length unknown: a typical 400)"); k.Src = sp.Kind == "rna" || sp.Kind == "gene" ? "a nucleic acid: not drawn as a structure" : "none"; }
                else { k.RadiusNm = Mathf.Max(1.5f, inf.Ext / 2f); k.Lab = inf.Lab; k.Src = inf.Src; }
                s.Kinds.Add(k); s.BySpecies[m] = k;
                for (int c = 0; c < pack.CopiesEnzyme; c++) { var it = new Item { K = k, Zone = zone, Q = s.RandQ() }; it.P = s.Place(zone, k.RadiusNm, ref it.YRange); k.Items.Add(it); }
            }
            // Uncatalysed steps: an invisible site that fires them at an illustrative pace (labelled), where their inputs are.
            {
                var siteKind = new Kind { Key = "site", Name = "uncatalysed step", Label = "no enzyme", Site = true, Lab = "SIMULATED pace (Reactome gives no rate)", Src = "Reactome" };
                foreach (int r in s.WindowRx)
                {
                    if (!pack.Rx.TryGetValue(r, out var rx) || rx.Cat.Length > 0) continue;
                    bool any = false; foreach (int i in rx.In) if (s.BySpecies.ContainsKey(i)) any = true; foreach (int o in rx.Out) if (s.BySpecies.ContainsKey(o)) any = true;
                    if (!any) continue;
                    var it = new Item { K = siteKind, Hidden = true, Zone = 0 }; it.P = s.InBox(5f);
                    var en = new Enzyme { It = it, Site = true }; it.E = en; en.Rx.Add(rx); s.Enzymes.Add(en); s.HasSites = true;
                }
            }
            // Crowding: the other proteins of the compartment (generic, labelled), one in four drawn.
            if (crowdMesh != null)
            {
                var k = new Kind { Key = "crowd", Name = "other proteins of the compartment (crowding)", Label = "crowding", Crowd = true, Placeholder = true, Mesh = crowdMesh, RadiusNm = CrowdRadiusNm, Colour = new Color(0.75f, 0.8f, 0.85f),
                                   Lab = "PLACEHOLDER shells at SIMULATED places: about 20% of the volume is other protein (Ellis 2001); about one in twelve drawn, faint", Src = "Ellis, Trends Biochem Sci 2001" };
                float v = s.BoxNm * s.BoxNm * s.BoxNm, one = 4f / 3f * Mathf.PI * CrowdRadiusNm * CrowdRadiusNm * CrowdRadiusNm;
                int n = Mathf.Min(150, Mathf.RoundToInt(CrowdFraction * v / one * CrowdDrawn));   // at most 150 faint shells (v0252a picture)
                int mainZone = !s.HasMembrane ? 0 : s.Tpl.Main == s.Tpl.SideA ? 1 : 2;   // only in the pathway's own compartment, which fills half the box
                if (s.HasMembrane) n /= 2;
                for (int c = 0; c < n; c++) { var it = new Item { K = k, Zone = mainZone, Q = s.RandQ() }; it.P = s.Place(mainZone, CrowdRadiusNm, ref it.YRange); k.Items.Add(it); }
                s.Kinds.Add(k);
            }
            if (notShown.Count > 0) s.NotShown = "Not in this box (other compartments): " + string.Join(", ", notShown.GetRange(0, Mathf.Min(6, notShown.Count))) + (notShown.Count > 6 ? " ..." : "");
            return s;
        }

        static Color EnzymeColour(int i)
        {
            // Calm, distinct, not a rainbow: a few muted hues that read on passthrough.
            Color[] c = { new Color(.37f, .83f, .77f), new Color(.55f, .70f, 1f), new Color(.80f, .62f, 1f), new Color(1f, .62f, .78f), new Color(1f, .74f, .42f), new Color(.85f, .85f, .45f), new Color(.55f, .85f, .55f), new Color(.7f, .78f, .86f) };
            return c[i % c.Length];
        }

        // ---- time ------------------------------------------------------------------------------------------------------------
        public float RealPerShown => Reactions ? SlowMs : SlowUs;

        /// <summary>Advances the simulation by dt shown seconds (times the speed).</summary>
        public void Tick(float dt)
        {
            dt *= Rate; float real = dt * RealPerShown; SimSeconds += real;
            // Motion: DIFFUSION = real random walks (rms step sqrt(2 D t) per axis); REACTIONS = the same walk slowed to about 6 nm per second.
            foreach (var k in Kinds)
            {
                float d = k.Protein || k.Crowd ? DProteinNm2PerS * (2.5f / Mathf.Max(1f, k.RadiusNm)) : DSmallNm2PerS;
                float step = Reactions ? 6f * Mathf.Sqrt(dt) * (k.Protein || k.Crowd ? 0.35f : 1f) : Mathf.Sqrt(2f * d * real);
                foreach (var it in k.Items)
                {
                    if (it.Hidden) continue;
                    if (it.T >= 0f)
                    {
                        // carried along a short path (into the enzyme, or out of it)
                        it.T += dt / 0.6f;
                        it.P = Vector3.Lerp(it.From, it.To, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, it.T)));
                        if (it.T >= 1f) { it.T = -1f; if (it.Life == 0f) it.Hidden = true; }
                        continue;
                    }
                    if (it.E != null && it.E.Busy > 0f) continue;
                    var g = new Vector3(Gauss(), Gauss(), Gauss()) * step;
                    if (it.Zone == 3) g.y = 0f;
                    it.P = ReflectIn(it.P + g, it, k.RadiusNm);
                    if (!k.Molecule) it.Q = Quaternion.Euler(g * 3f) * it.Q; else it.Q = Quaternion.Euler(g * 25f) * it.Q;
                }
                if (k.Glow > 0f) k.Glow = Mathf.Max(0f, k.Glow - dt * 0.8f);
            }
            for (int i = Events.Count - 1; i >= 0; i--) { Events[i].Age += dt; if (Events[i].Age > 3.5f) Events.RemoveAt(i); }
            // Reactions: each enzyme copy turns over at kcat (the default with its source, labelled) by chance.
            foreach (var en in Enzymes)
            {
                if (en.Busy > 0f) { en.Busy -= dt; continue; }
                float p = en.Site ? (Reactions ? SiteRatePerShownSecond * dt : 0f) : Pack.KcatDefault * real;   // expected events in this step
                if (U() >= 1f - Mathf.Exp(-p)) Fire(en, en.Rx[m_Rng.Next(en.Rx.Count)]);
            }
        }

        float Gauss() { float u1 = Mathf.Max(1e-7f, U()), u2 = U(); return Mathf.Sqrt(-2f * Mathf.Log(u1)) * Mathf.Cos(2f * Mathf.PI * u2); }

        Vector3 Reflect(Vector3 p, int zone, float r)
        {
            float h = BoxNm / 2f - r;
            for (int a = 0; a < 3; a++) { if (p[a] > h) p[a] = 2 * h - p[a]; if (p[a] < -h) p[a] = -2 * h - p[a]; p[a] = Mathf.Clamp(p[a], -h, h); }
            if (zone == 1 && p.y < BilayerNm / 2f + r) p.y = BilayerNm + 2 * r - p.y;
            if (zone == 2 && p.y > -BilayerNm / 2f - r) p.y = -BilayerNm - 2 * r - p.y;
            return p;
        }
        Vector3 ReflectIn(Vector3 p, Item it, float r)
        {
            if (Zones != null && it.YRange.x > float.MinValue)
            {
                // the template's free space: the box walls, the range from the surface, and the keep-out boxes (blocked: stay put)
                float h = BoxNm / 2f - r;
                for (int a = 0; a < 3; a += 2) { if (p[a] > h) p[a] = 2 * h - p[a]; if (p[a] < -h) p[a] = -2 * h - p[a]; p[a] = Mathf.Clamp(p[a], -h, h); }
                float sy = Zones.SurfaceY(p.x, p.z), lo = sy + it.YRange.x + Mathf.Min(r, (it.YRange.y - it.YRange.x) / 2f), hi = sy + it.YRange.y - Mathf.Min(r, (it.YRange.y - it.YRange.x) / 2f);
                if (p.y > hi) p.y = Mathf.Max(lo, 2 * hi - p.y); if (p.y < lo) p.y = Mathf.Min(hi, 2 * lo - p.y);
                p.y = Mathf.Clamp(p.y, -h, h);
                if (Zones.Blocked(p, r)) return it.P;
                return p;
            }
            p = Reflect(p, it.Zone, r);
            return p;
        }

        /// <summary>One turnover at this enzyme copy: the nearest free substrates come in, the products leave. A missing
        /// substrate arrives from outside the box (the box is a small part of a larger compartment), said so on the event.</summary>
        void Fire(Enzyme en, MechPack.Reaction rx)
        {
            var at = en.It.P; bool supplied = false;
            if (en.Site)   // an uncatalysed step happens where its first input is
                foreach (int i in rx.In) if (BySpecies.TryGetValue(i, out var k0)) { foreach (var it0 in k0.Items) if (!it0.Hidden && it0.T < 0f) { at = it0.P; break; } break; }
            foreach (int i in rx.In)
            {
                if (!BySpecies.TryGetValue(i, out var k) || k.Enzyme) continue;
                Item best = null; float bd = float.MaxValue;
                foreach (var it in k.Items) { if (it.Hidden || it.T >= 0f) continue; float d = (it.P - at).sqrMagnitude; if (d < bd) { bd = d; best = it; } }
                if (best == null)
                {
                    best = new Item { K = k, Zone = en.It.Zone == 3 ? 1 : en.It.Zone, Q = RandQ() }; best.P = EdgePoint(best.Zone, k.RadiusNm, ref best.YRange); k.Items.Add(best); supplied = true;
                }
                best.From = best.P; best.To = at; best.T = 0f; best.Life = 0f;   // consumed on arrival
            }
            foreach (int o in rx.Out)
            {
                if (!BySpecies.TryGetValue(o, out var k) || k.Enzyme) continue;
                Item it = null;
                foreach (var x in k.Items) if (x.Hidden) { it = x; break; }
                if (it == null) { it = new Item { K = k, Q = RandQ() }; k.Items.Add(it); }
                it.Hidden = false; it.Zone = ZoneOf(Pack.Sp.TryGetValue(o, out var so) ? so.Comp : null); if (it.Zone < 0) it.Zone = en.It.Zone == 3 ? 1 : en.It.Zone;
                Place(it.Zone, k.RadiusNm, ref it.YRange);   // the free range of its compartment (template zones)
                var dir = new Vector3(Gauss(), Gauss(), Gauss()).normalized; it.From = at; it.To = ReflectIn(at + dir * ((en.Site ? 0f : en.It.K.RadiusNm) + 4f), it, k.RadiusNm); it.P = at; it.T = 0f; it.Life = -1f;
                k.Glow = 1f;
                int live = 0; foreach (var x in k.Items) if (!x.Hidden) live++;
                int cap = k.Protein ? Pack.CopiesEnzyme + 1 : k.Currency ? Pack.CopiesMolecule / 2 + 1 : Pack.CopiesMolecule + 2;   // a product made here diffuses away: the box keeps a steady count (frame budget)
                if (live > cap) foreach (var x in k.Items) if (!x.Hidden && x.T < 0f && x != it) { x.From = x.P; x.To = EdgePoint(x.Zone, k.RadiusNm); x.T = 0f; x.Life = 0f; break; }   // leaves the box
            }
            en.Busy = 0.9f; en.It.K.Glow = 1f; Turnovers++; Fired.Add(rx.Id);
            Events.Add(new Event { Rx = rx, E = en, Age = 0f, Text = EventText(en, rx) + (supplied ? "  (substrate from outside the box)" : "") });
            if (Events.Count > 6) Events.RemoveAt(0);
        }

        Vector3 EdgePoint(int zone, float r) { var yr = new Vector2(float.MinValue, float.MaxValue); return EdgePoint(zone, r, ref yr); }
        Vector3 EdgePoint(int zone, float r, ref Vector2 yr)
        {
            var p = Place(zone, r, ref yr); int a = m_Rng.Next(zone == 0 ? 3 : 2); if (zone != 0 && a == 1) a = 2;
            p[a] = (U() < 0.5f ? -1f : 1f) * (BoxNm / 2f - r); return p;
        }

        public string EventText(Enzyme en, MechPack.Reaction rx)
        {
            string Names(int[] ids)
            {
                var l = new List<string>();
                foreach (int i in ids) if (Pack.Sp.TryGetValue(i, out var sp) && sp.Chebi != "15378") l.Add(sp.Name);
                return string.Join(" + ", l);
            }
            return (en.Site ? "(no enzyme)" : en.It.K.Label) + ":  " + Names(rx.In) + "  ->  " + Names(rx.Out);
        }

        // ---- picking (scene frame, nm) ---------------------------------------------------------------------------------------
        /// <summary>The thing under the ray: the nearest hit sphere along it (proteins and molecules; not the crowding).</summary>
        public Item Pick(Ray ray, float tolNm)
        {
            Item best = null; float bt = float.MaxValue;
            foreach (var k in Kinds)
            {
                if (k.Crowd) continue;
                float r = k.RadiusNm * (k.Protein ? 0.8f : 1f) + tolNm;
                foreach (var it in k.Items)
                {
                    if (it.Hidden) continue;
                    var oc = it.P - ray.origin; float t = Vector3.Dot(oc, ray.direction); if (t < 0f) continue;
                    float d2 = oc.sqrMagnitude - t * t; if (d2 > r * r) continue;
                    if (Mathf.Abs(it.P.x) > BoxNm / 2f || Mathf.Abs(it.P.y) > BoxNm / 2f || Mathf.Abs(it.P.z) > BoxNm / 2f) continue;
                    if (t < bt) { bt = t; best = it; }
                }
            }
            return best;
        }

        public int CountLive(Kind k) { int n = 0; foreach (var it in k.Items) if (!it.Hidden) n++; return n; }
    }
}
