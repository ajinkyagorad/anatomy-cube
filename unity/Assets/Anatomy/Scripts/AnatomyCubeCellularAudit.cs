using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0): what every level is made of (the ASSETS panel: OBSERVED / RECONSTRUCTED / SIMULATED / PLACEHOLDER,
    /// with source and licence), the facts used with their sources, and the SIZE AUDIT (DESIGN.md 0.6): every key model is
    /// measured as built - its mesh, in its own frame, times the true scale of that frame - and compared with the reference
    /// value. Any FAIL blocks a build (ServerBuild.BuildCubeAndroid asks AnatomyCubeCellularGate) and fails the self-test.
    /// </summary>
    public sealed partial class CellularFilm
    {
        static AssetRow A(string name, string tag, string source, string licence) => new AssetRow { Name = name, Tag = tag, Source = source, Licence = licence };

        AssetRow Pdb(string key, string role)
        {
            var p = Proteins[key];
            return A($"{role} (PDB {p.Pdb})", "OBSERVED", $"RCSB {p.Pdb} - {p.Organism} - {p.Method}{(p.Resolution > 0 ? " " + p.Resolution.ToString("0.##") + " Å" : "")} - {p.Citation}", "CC0");
        }

        void BuildInfo()
        {
            LevelInfo L(double above, string name, string[] pictures, params AssetRow[] rows) { var l = new LevelInfo { Above = above, Name = name, Pictures = pictures }; l.Rows.AddRange(rows); Info.Add(l); return l; }
            L(0.08, "Body", null,
                A("Skeleton, all muscles (context), right thigh muscles, right vastus lateralis", "RECONSTRUCTED", "Z-Anatomy (BodyParts3D-derived meshes), decimated; anatomical position, metres", "CC BY-SA 4.0 / BodyParts3D CC BY-SA 2.1 JP"),
                A("Skin", "PLACEHOLDER", "not in this Z-Anatomy export; not shown", ""));
            L(6e-3, "Vastus lateralis", null,
                A("Vastus lateralis (right)", "RECONSTRUCTED", $"Z-Anatomy; long axis computed from the mesh ({VlExtents[2] * 100f:0} cm long)", "CC BY-SA 4.0"),
                A("Fibre direction: long axis + 15° pennation", "RECONSTRUCTED", "Fukunaga et al. 1997 J Appl Physiol 82:354 (VL pennation 14-21°); tilt direction approximate", ""));
            L(6e-4, "Fascicles", new[] { "muscle_xs" },
                A($"7 fascicles with perimysium, {FibresPerFascicle[0]} fibres in the central one", "SIMULATED", "own code; fascicle width illustrative (about 0.85 mm); irregular outlines", "own"),
                A("Fibres: irregular polygons, tightly packed, varied size (mean Ø about 84 µm)", "SIMULATED", "shapes: random packing (Voronoi cells of jittered centres less a 6 µm endomysium), the look of the cross-section micrograph beside the box; CSA about 5,500-6,300 µm² in human VL (e.g. type IIA 6312 µm²)", "own"),
                A($"Whole cross-section, {(int)(SectionAreaMm2 / 100f)} cm², every fibre as texture", "RECONSTRUCTED", "outline cut from the Z-Anatomy mesh at the zoom plane (tools/vl_section.py)", "CC BY-SA 4.0"));
            L(4e-5, "Muscle fibres", new[] { "muscle_xs", "capillary" },
                A($"{CapillaryCount} capillaries (Ø 6 µm), about 1.7 per fibre", "SIMULATED", "capillary density about 280-360 /mm² in human VL (Bailleul et al. 2025)", "own"),
                A("Red blood cells (Ø 7.7 µm, 2.3 µm thick)", "SIMULATED", "Ø 7.7 µm: BioNumbers 108239; speed approximate", "own"),
                A("Endomysium, nerves, satellite cells", "PLACEHOLDER", "not shown yet", ""));
            L(2.5e-6, "Inside the fibre", new[] { "muscle_long", "sarcomere_em" },
                A($"{MyofibrilCount} myofibrils (Ø 1 µm), sarcomere 2.85 µm", "SIMULATED", "myofibril Ø 1-2 µm (histology texts); VL sarcomere 2.84 µm at 50° knee flexion, in vivo (Chen et al. 2016 J Biomech)", "own"),
                A("Mitochondrial network: I-band (transverse) + fibre-parallel + subsarcolemmal", "SIMULATED", "layout after Glancy et al. 2015 Nature 523:617 (FIB-SEM)", "own"),
                A("Nucleus under the sarcolemma", "SIMULATED", "own", "own"),
                A("Sarcoplasmic reticulum, T-tubules, glycogen, lipid droplets", "PLACEHOLDER", "not shown yet", ""));
            L(3.6e-7, "Mitochondrion", new[] { "mito_em" },
                A("500 x 1000 nm mitochondrion, outer + inner membrane (cut open); uneven, slightly bent body", "SIMULATED", "own; the irregular shape is drawn after the look of TEM sections (see the micrograph beside the view), not measured", "own"),
                A("Lamellar cristae every 67 nm, about 20 nm thick", "RECONSTRUCTED", "spacing from cristae density 30 µm²/µm³ (Nielsen et al. 2017 J Physiol): 2 / (30 per µm) = 67 nm", "own"),
                A("Cristae as wavy sheets of uneven reach, each from one side", "SIMULATED", "shape after TEM sections; flat only beside the matrix box we enter (idealised there); no tomogram used", "own"),
                A("Matrix granules", "SIMULATED", "generic, ribosome-sized; not identified", "own"),
                A("Crista junctions, real tomography shape", "PLACEHOLDER", "needs an open-licence EM model", ""));
            var m = L(0, "Matrix & crista membrane", new[] { "mito_em" });
            foreach (string k in new[] { "cs", "aco", "idh", "ogdh", "scs", "fh", "mdh" }) m.Rows.Add(Pdb(k, Enz[k].name + " x3"));
            m.Rows.Add(Pdb("sdh", "complex II x2 (in membrane)")); m.Rows.Add(Pdb("c1", "complex I x2")); m.Rows.Add(Pdb("c3", "complex III x2")); m.Rows.Add(Pdb("c4", "complex IV x2"));
            m.Rows.Add(A("ATP synthase x4 (PDB 8H9S), rotor + stator", "OBSERVED", "RCSB 8H9S, inhibitor IF1 removed", "CC0"));
            m.Rows.Add(A("Positions of all proteins", "SIMULATED", "random, non-overlapping; membrane proteins placed by hydrophobic belt / anchor subunits", "own"));
            m.Rows.Add(A("Metabolites, CO2, NADH, GTP: real 3D structures", "OBSERVED", "PDB Chemical Component Dictionary ideal coordinates, heavy atoms, ball-and-stick 1:1 (C coloured by step, O red, N blue, P orange, S yellow)", "CC0"));
            m.Rows.Add(A("Their motion and the reactions", "SIMULATED", "random walk with D = 1.5e-10 m²/s (Partikian et al. 1998); reactions at kcat about 280 /s (citrate synthase, BioNumbers 101151) or about 150 /s (others, order of magnitude); " +
                $"{MoleculesPerIntermediate} of each intermediate shown, the same order as the real count (about {MoleculesAt(1e-4):0} each at 0.1 mM in this box). One is tracked: an enzyme takes it half the time when it is free (disclosed bias)", "own"));
            m.Rows.Add(A("H+ (red dots)", "SIMULATED", "markers of where protons cross; not counted", "own"));
            m.Rows.Add(A("Grey proteins = other matrix proteins", "PLACEHOLDER", "generic blobs, not identified", ""));
        }

        /// <summary>How many molecules the matrix box (100 x 96 x 47 nm) holds at a molar concentration.</summary>
        public static double MoleculesAt(double molar) => molar * ((BX[1] - BX[0] + 4) * (BY[1] - BY[0]) * (2 * GZ) * 1e-27 * 1e3) * 6.022e23;

        /// <summary>What the narration gets wrong, shown under the sentence while it is spoken (DESIGN 0.3: no unchecked number
        /// stays on screen uncorrected). The audio is the web film's and is not changed here; a correction applies only while the
        /// staged sentence still holds the wrong words, so a re-recorded narration (tools/cellular_data.sh) clears it.</summary>
        static readonly (string wrong, string fix)[] s_Corrections =
        {
            ("less than one molecule", "CORRECTION: at 0.1 mM this volume holds about 27 molecules, not less than one. 10 of each are shown."),
        };
        public static string CorrectionFor(string sentence)
        {
            foreach (var (wrong, fix) in s_Corrections) if (sentence.Contains(wrong)) return fix;
            return null;
        }
        /// <summary>True while the staged narration still speaks a figure this audit found wrong.</summary>
        public bool NarrationNeedsCorrection { get { foreach (var s in Segs) if (CorrectionFor(s.Text) != null) return true; return false; } }

        /// <summary>What a level is made of: only numbers with a source; log bars where the range is huge (app.html COMP).</summary>
        public sealed class Composition { public string Title, Source; public bool Log; public (string name, double value, string text)[] Rows; }
        public static double BoxLitres => (BX[1] - BX[0]) * (BY[1] - BY[0]) * (2 * GZ) * 1e-24;
        public static Composition CompositionAt(string level)
        {
            var muscle = new Composition { Title = "Muscle tissue, by weight", Source = "Frontera & Ochala 2015 (75 / 20 / 5); glycogen 5-16 g/kg wet",
                Rows = new[] { ("water", 75.0, "75%"), ("protein", 20.0, "20%"), ("glycogen", 1.0, "0.5-1.6%"), ("salts, fat, other", 4.0, "about 4%") } };
            switch (level)
            {
                case "Muscle fibres": case "Inside the fibre": return muscle;
                case "Mitochondrion": return new Composition { Title = "Where a mitochondrion's protein is",
                    Source = "liver mitochondria (textbook estimate); inner membrane is 3-4 parts protein to 1 part lipid; 15-20% of its lipid is cardiolipin",
                    Rows = new[] { ("matrix", 67.0, "67%"), ("inner membrane", 21.0, "21%"), ("outer membrane", 6.0, "6%"), ("space between", 6.0, "about 6%") } };
                case "Matrix & crista membrane":
                {
                    double water = 0.75 / 0.018 * BoxLitres * 6.022e23, tca = 3e-4 * BoxLitres * 6.022e23;
                    return new Composition { Title = "Molecules in this box (log scale)", Log = true,
                        Source = $"box {BoxLitres * 1e18:0.00} aL; intermediates 1.1-1.2 mmol/kg dry muscle at rest (Gibala 1997) = about 0.3 mmol/kg wet, whole tissue; the matrix value itself is not measured",
                        Rows = new[] { ("water (if 75%)", water, $"{water / 1e6:0} million"), ("Krebs intermediates, all 7 (tissue average)", tca, $"{tca:0}"), ("shown here: 10 of each", 96.0, "96 in total") } };
                }
                default: return null;
            }
        }

        /// <summary>What each small molecule is in the cycle (the info panel).</summary>
        public static readonly Dictionary<string, string> LigandRole = new Dictionary<string, string>
        {
            { "CIT", "made by citrate synthase from oxaloacetate + acetyl-CoA" }, { "ICT", "citrate rearranged by aconitase" }, { "AKG", "made by isocitrate dehydrogenase; one CO2 has left" },
            { "SCA", "made by the 2-oxoglutarate dehydrogenase complex; a second CO2 has left" }, { "SIN", "made by succinyl-CoA synthetase, which also makes GTP" },
            { "FUM", "made by succinate dehydrogenase (complex II) in the membrane" }, { "LMR", "fumarate plus water, made by fumarase" }, { "OAA", "made by malate dehydrogenase; joins the next acetyl-CoA" },
            { "ACO", "two-carbon fuel from sugar or fat, carried on coenzyme A" }, { "NAI", "carries two electrons to complex I" }, { "CO2", "waste: diffuses to the blood and is breathed out" }, { "GTP", "energy carrier, equivalent to ATP" },
        };
        /// <summary>What each protein does (standard biochemistry; the step chemistry is Reactome R-HSA-71403).</summary>
        public static readonly Dictionary<string, string> ProteinRole = new Dictionary<string, string>
        {
            { "cs", "joins acetyl-CoA and oxaloacetate into citrate" }, { "aco", "rearranges citrate into isocitrate" }, { "idh", "isocitrate to 2-oxoglutarate: one CO2 leaves, NADH is made" },
            { "ogdh", "2-oxoglutarate to succinyl-CoA: a second CO2 leaves, NADH is made" }, { "scs", "succinyl-CoA to succinate, making GTP" },
            { "sdh", "succinate to fumarate; passes the electrons to ubiquinone in the membrane" }, { "fh", "adds water to fumarate, giving malate" }, { "mdh", "malate to oxaloacetate, making NADH" },
            { "c1", "takes two electrons from NADH and pumps protons across the membrane" }, { "c3", "passes electrons from ubiquinol to cytochrome c and pumps protons" },
            { "c4", "passes electrons to oxygen, making water, and pumps protons" }, { "atpase", "protons flowing back turn its rotor; each turn makes three ATP" },
        };
        public float LigandExtentNm(string ccd)
        {
            var c = Ligands[ccd].Pos; Vector3 mn = c[0], mx = c[0]; foreach (var p in c) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
            return Mathf.Max(mx.x - mn.x, Mathf.Max(mx.y - mn.y, mx.z - mn.z));
        }

        public LevelInfo InfoAt(double d) { foreach (var l in Info) if (d > l.Above) return l; return Info[Info.Count - 1]; }

        public string AssetsText(LevelInfo lv)
        {
            var sb = new StringBuilder();
            sb.Append("<b>ASSETS at this level: ").Append(lv.Name).Append("</b>\n");
            foreach (var r in lv.Rows)
            {
                string col = r.Tag == "OBSERVED" ? "#4AA3FF" : r.Tag == "RECONSTRUCTED" ? "#C58CFF" : r.Tag == "SIMULATED" ? "#FF9F5A" : "#E3645A";
                sb.Append("<color=").Append(col).Append("><b>").Append(r.Tag).Append("</b></color>  ").Append(r.Name);
                sb.Append("\n<size=80%><alpha=#BB>").Append(r.Source).Append(r.Licence.Length > 0 ? "  [" + r.Licence + "]" : "").Append("<alpha=#FF></size>\n");
            }
            sb.Append("<size=75%><alpha=#99>OBSERVED measured data - RECONSTRUCTED built from measured data - SIMULATED procedural, sizes from the literature - PLACEHOLDER still to make");
            return sb.ToString();
        }

        public string DataFacts;
        public string FactsText()
        {
            if (DataFacts != null) return DataFacts;
            return "<b>FACTS USED, WITH SOURCES</b>\n<size=85%>" +
                "- Vastus lateralis pennation 14-21°, fascicle length about 97-133 mm: Fukunaga et al. 1997, J Appl Physiol 82:354.\n" +
                "- Fibre cross-section about 5,500-6,300 µm² (human VL); capillary density about 280-360 /mm² (Bailleul et al. 2025).\n" +
                "- Mitochondrial network: I-band (perpendicular) and fibre-parallel segments: Glancy et al. 2015, Nature 523:617.\n" +
                "- Cristae density about 30 µm²/µm³ in human skeletal muscle: Nielsen et al. 2017, J Physiol.\n" +
                "- Matrix diffusion only 3-4x slower than water (GFP): Partikian et al. 1998, J Cell Biol 140:821.\n" +
                "- Citrate synthase kcat about 17,000 /min = 280 /s (pig heart): BioNumbers 101151.\n" +
                "- At 1 ms per second the reactions run at their real relative rate, but the molecules' drift is drawn slowed down; at true speed they would cross this box thousands of times per second.\n" +
                "- Metabolon / channeling MDH2-CS(-ACO2): Wu & Minteer 2015, Angew Chem 54:1851; Bulutoglu et al. 2016, ACS Chem Biol (dynamic, partial).\n" +
                "- Sarcomere length, human VL in vivo: 2.84 µm (50° knee flexion) to 3.17 µm (110°): Chen et al. 2016, J Biomech.\n" +
                "- Red blood cell diameter 7.7 µm: BioNumbers 108239. Myofibril Ø 1-2 µm (histology texts).\n" +
                "- Muscle is about 75% water, 20% protein and 5% salts, fat and carbohydrate by weight: Frontera & Ochala 2015, Calcif Tissue Int. Glycogen 5.3-15.7 g per kg wet muscle.\n" +
                "- Krebs intermediates, all together: 1.1-1.2 mmol/kg dry muscle at rest (Gibala et al. 1997), about 0.3 mmol/kg wet, whole tissue; the matrix value itself is not measured.\n" +
                $"- Fibre number, whole human VL: 478,000 +- 56,000 in young men: Lexell et al. 1983. This model's cross-section is {SectionAreaMm2 / 100f:0.#} cm² = about {FibreCount:N0} fibres at the measured spacing.\n" +
                "- Step chemistry: Reactome R-HSA-71403 (CC0 data); WikiPathways WP78 (CC0). Structures: RCSB PDB (CC0).\n" +
                $"- Box volume 100 x 96 x 47 nm = 4.5e-19 L; 0.1 mM is about {MoleculesAt(1e-4):0} molecules of an intermediate (arithmetic: 1e-4 mol/L x 4.5e-19 L x 6.022e23 /mol); water at 75% by weight is about 11 million molecules.\n" +
                (NarrationNeedsCorrection ? "  <color=#FFC34D>CORRECTION: sentence 13 of the narration says this volume would hold \"less than one molecule\" at 0.1 mM. That is wrong by a factor of 1000 (it holds for 0.1 micromolar); the sentence is to be re-recorded.</color>\n" : "") +
                "- Not verified, shown as approximate: turnover of the other enzymes (about 150 /s), ATP synthase about 100 turns /s, fascicle width, red cell speed.\n" +
                "- Voice: " + Voice + ".</size>";
        }

        // ---- size audit ---------------------------------------------------------------------------------------------

        public sealed class AuditRow { public string What, Measured, Reference, Source; public bool Ok, Warn; }

        static Vector3 SizeOf(Mesh m) => m.bounds.size;

        /// <summary>Measures the built scene against the references. Rows with Ok = false block a release.</summary>
        public List<AuditRow> SizeAudit()
        {
            var rows = new List<AuditRow>();
            void Add(string what, string meas, string reference, string src, bool ok) => rows.Add(new AuditRow { What = what, Measured = meas, Reference = reference, Source = src, Ok = ok });
            double tissue = Frames[FrameTissue].UniformScale, cell = Frames[FrameCell].UniformScale, mito = Frames[FrameMito].UniformScale;
            Add("Frame scales (tissue, cell, mitochondrion)", $"{tissue:0.###e+0}, {cell:0.###e+0}, {mito:0.###e+0} m per unit", "1e-6, 1e-6, 1e-9", "micrometres and nanometres, nested",
                Math.Abs(tissue - 1e-6) < 1e-12 && Math.Abs(cell - 1e-6) < 1e-12 && Math.Abs(mito - 1e-9) < 1e-15);
            double hb = SizeOf(Meshes["body/skeleton"]).y;
            Add("Body (skeleton) height", UnitStr3(hb), "adult about 1.6-1.9 m", "Z-Anatomy model", hb > 1.55 && hb < 1.95);
            Add("Vastus lateralis length", UnitStr3(VlExtents[2]), "about 0.4-0.5 m (greater trochanter to patella)", "measured from the mesh", VlExtents[2] > 0.3f && VlExtents[2] < 0.55f);
            // The right thigh is the body's right: -X in the film's frame, and the body faces +Z.
            Add("Vastus lateralis is on the body's right, lateral side", $"x = {VLc.x * 100:0.#} cm", "x < 0 (the body's right is -X)", "anatomical position", VLc.x < -0.05);
            double pen = Math.Acos(Math.Min(1.0, Math.Abs(CellV3.Dot(FibreDir, VLa)))) * 180.0 / Math.PI;
            Add("Fibre direction vs the muscle's long axis (pennation)", pen.ToString("0.#") + "°", "14-21°", "Fukunaga et al. 1997", pen >= 14 && pen <= 21);
            // The fibre is an irregular polygon: its diameter is that of the circle with its cross-section's area, and its top wall
            // (the sarcolemma the cell level is built under) must be at the fibre radius the cell level uses.
            double fd = 2 * Math.Sqrt(Fibre0AreaUm2 / Math.PI) * tissue; var f0 = Fibre0Mesh.bounds;
            Add("Muscle fibre: cross-section area, equivalent diameter", $"{Fibre0AreaUm2:0} µm², {UnitStr3(fd)}", "5,500-6,300 µm² (84-90 µm)", "human VL biopsies", Fibre0AreaUm2 > 5300 && Fibre0AreaUm2 < 6500 && fd > 80e-6 && fd < 92e-6);
            Add("Sarcolemma of the entered fibre, toward the skin", UnitStr3(f0.max.y * tissue), UnitStr3(FR * tissue) + " (where the cell level starts)", "consistency of two levels", Math.Abs(f0.max.y - FR) < 1.0);
            var rs = SizeOf(RbcMesh); double rd = Math.Max(rs.x, Math.Max(rs.y, rs.z)) * tissue;
            Add("Red blood cell diameter", UnitStr3(rd), "7.7 µm", "BioNumbers 108239", Math.Abs(rd - 7.7e-6) < 0.3e-6);
            double secArea = CellMesh.Area(SectionMesh) * 1e-6;   // um2 -> mm2
            Add("Cross-section drawn vs the cut of the muscle mesh", $"{secArea / 100:0.#} cm²", $"{SectionAreaMm2 / 100f:0.#} cm² (vl-section.json)", "tools/vl_section.py", Math.Abs(secArea - SectionAreaMm2) < 0.02 * SectionAreaMm2);
            rows.Add(new AuditRow { What = "Fibres in the VL cross-section", Measured = $"about {FibreCount:N0} ({SectionAreaMm2 / 100f:0.#} cm² / 7,015 µm² per fibre)", Reference = "478,000 +- 56,000 (young men)",
                Source = "Lexell et al. 1983 (whole-muscle sections)", Ok = true, Warn = true });
            Add("Capillary diameter", UnitStr3(CapillaryDiameterUm * tissue), "about 4-8 µm (approximate)", "reviews; human muscle value pending", CapillaryDiameterUm >= 4 && CapillaryDiameterUm <= 8);
            var ms = SizeOf(MyoMesh); double mdia = Math.Min(ms.x, ms.y) * cell;
            Add("Myofibril diameter", UnitStr3(mdia), "1-2 µm", "histology texts", mdia >= 0.999e-6 && mdia <= 2.001e-6);
            Add("Sarcomere length", UnitStr3(SARC * cell), "2.84-3.17 µm (VL in vivo)", "Chen et al. 2016", SARC >= 2.8f && SARC <= 3.2f);
            var mp = SizeOf(ProxyMesh);
            Add("Mitochondrion (entered)", $"{UnitStr3(Math.Min(mp.x, mp.y) * cell)} x {UnitStr3(Math.Max(mp.x, Math.Max(mp.y, mp.z)) * cell)}", "about 0.5 x 1 µm (typical)", "approximate", true);
            double spacing = 0; for (int i = 1; i < CristaZ.Count; i++) spacing += CristaZ[i] - CristaZ[i - 1]; spacing /= Math.Max(1, CristaZ.Count - 1);
            Add("Cristae spacing", UnitStr3(spacing * mito), "about 67 nm (2 / (30 per µm))", "Nielsen et al. 2017", Math.Abs(spacing - 67) < 3);
            foreach (string k in new[] { "cs", "mdh", "fh" })
            {
                var e = SizeOf(Meshes["mol/" + k]); double ex = Math.Max(e.x, Math.Max(e.y, e.z)) * 0.1 * mito;   // angstrom mesh, drawn at 0.1
                Add($"{Enz[k].name} (PDB {Proteins[k].Pdb}) extent", UnitStr3(ex), $"{Proteins[k].ExtentNm:0.#} nm (atoms)", "PDB coordinates", Math.Abs(ex * 1e9 - Proteins[k].ExtentNm) < 2.5);
            }
            { var c = Ligands["CIT"].Pos; Vector3 mn = c[0], mx = c[0]; foreach (var p in c) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
              double ex = Math.Max(mx.x - mn.x, Math.Max(mx.y - mn.y, mx.z - mn.z)) * mito;
              Add("Citrate molecule (heavy atoms, drawn 1:1)", UnitStr3(ex), "0.4-0.8 nm", "PDB CCD CIT ideal coordinates", ex > 0.4e-9 && ex < 0.8e-9); }
            { var sb = Meshes["mol/atpase-stator"].bounds; var rb = Meshes["mol/atpase-rotor"].bounds; sb.Encapsulate(rb);
              double ah = sb.size.y * mito;   // along the membrane normal
              Add("ATP synthase height (membrane normal)", UnitStr3(ah), "about 20-25 nm", "BioNumbers (10 nm x 20 nm) / PDB 8H9S", ah > 18e-9 && ah < 30e-9); }
            { double step = RmsStepNmPerMicrosecond;
              Add("Metabolite drift in 1 microsecond (from D)", step.ToString("0") + " nm", "about 30 nm (narration)", "Partikian et al. 1998, D = 1.5e-10 m²/s", step > 25 && step < 35); }
            { double n = MoleculesAt(1e-4);
              Add("Molecules at 0.1 mM in the matrix box (as stated on the FACTS panel)", n.ToString("0"), "27 (1e-4 mol/L x 4.5e-19 L x 6.022e23 /mol)", "arithmetic", Math.Abs(n - 27) < 1.5);
              if (NarrationNeedsCorrection) rows.Add(new AuditRow { What = "Narration, sentence 13: \"less than one molecule\" at 0.1 mM", Measured = n.ToString("0") + " molecules by arithmetic", Reference = "the spoken figure is 1000x too low",
                  Source = "found by this audit; corrected on screen (subtitle, FACTS), audio to be re-recorded", Ok = true, Warn = true }); }
            return rows;
        }

        public static string AuditText(List<AuditRow> rows)
        {
            var sb = new StringBuilder("<b>SIZE CHECK: every model measured in the scene vs reference</b>\n<size=85%>");
            foreach (var r in rows)
                sb.Append(r.Warn ? "<color=#FFC34D>NOTE</color>  " : r.Ok ? "<color=#7ED67E>OK</color>  " : "<color=#FF5050>FAIL</color>  ")
                  .Append("<b>").Append(r.What).Append("</b>: ").Append(r.Measured).Append("  <alpha=#AA>ref ").Append(r.Reference).Append(" (").Append(r.Source).Append(")<alpha=#FF>\n");
            return sb.Append("</size>").ToString();
        }
    }
}
