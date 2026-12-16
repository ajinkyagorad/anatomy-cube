using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0): the Krebs-cycle zoom as a scene model - one continuous true-scale zoom from the body to the right
    /// vastus lateralis, its fascicles, one fibre, one mitochondrion and the matrix between two cristae. A port of
    /// krebs/site/app.html (v18), same data files, same numbers, same seeds.
    ///
    /// Plain C# (no MonoBehaviour): the app draws it (AnatomyCubeCellular), the editor measures it (the size audit that
    /// gates every build, DESIGN.md 0.6). Every level sits in its parent at its real position, scale and orientation:
    ///   body (m)  >  tissue (micrometres; z = fibre axis, y = toward the skin)  >  cell  >  mitochondrion (nm)  >  matrix slab.
    /// </summary>
    public sealed partial class CellularFilm
    {
        // ---- levels -----------------------------------------------------------------------------------------------
        public const int FrameBody = 0, FrameTissue = 1, FrameCell = 2, FrameMito = 3;
        public const int FadeBody = 0, FadeTissue = 1, FadeFibre0 = 2, FadeCell = 3, FadeProxy = 4, FadeMito = 5, FadeSlab = 6;

        public sealed class Level
        {
            public string Name; public int Frame;
            public double In0, In1, Out0, Out1;   // camera distances (m) between which it fades in / out; 0 = none
            public float Alpha; public bool Vis;
            public float ShowFrom, ShowUntil;   // optional half-open interval on the narration clock, in seconds
        }

        public sealed class Draw
        {
            public string Name; public int Frame, Fade;
            public Mesh Mesh; public Matrix4x4[] Local; public int Count; public float Radius;   // bounding radius of one instance (level units)
            public Color Color = Color.white, Emissive = Color.black; public float Opacity = 1f;
            public bool Transparent, DepthWrite = true, Unlit, VertexColour, Cut, MitoClip, Additive, Bubble;
            public Texture Tex; public float HoleR; public int Order;
            public string[] Glow;
            public string Prot; public int Met = -1; public string Product;
            public string PickKey;            // a film read from data: what this draw is when pointed at (a protein key, or "met:N")
            public bool NoMerge;              // a film read from data: keeps its instances (it moves, can be picked, or its count changes)
            public Color32[] InstanceColours; // one colour per instance: baked into the vertices when the instances are merged
            public Mesh Full;                 // the full-detail mesh, where Mesh is the light variant
            public int HiddenInstance = -1;   // its atoms are shown instead
            public bool NoCull;               // bigger than any box: never culled per instance
            public bool BoundsCull;           // (with NoCull, one instance) not sent while its mesh's bounds miss the view region (0.2.64)
            public bool Moves;                // its instances move every frame (red cells, molecules, rotors): never merged
            public Mesh Thin;                 // generic filler only: the same with every second instance, for a headset short of frame time
            public bool Closed;               // a closed surface from measured data (body, proteins): its inside faces are never drawn
            public bool Context;              // translucent context that can be shed to hold the frame rate (other muscles, sheaths, the inner membrane)
            public MaterialPropertyBlock Mpb; public float GlowNow;
            // The highlight of this frame (owner, 24 Nov 2026: the object itself glows in its own shape, never a bubble round it):
            // HlMask = only the part of this draw inside that sphere is lit (one instance among many, or a part of a large mesh;
            // null = the whole draw); HlRank = who set it (1 the sentence's focus, 2 a narration cue: a cue wins); HlPulse 0..1 =
            // the attention pulse now (film time, AnatomyCubeCellularCues.cs CellHlPulse).
            public Halo HlMask; public int HlRank; public float HlPulse; public int HlFrame = -9;
            public string Part;               // a film read from data: draws[].journey.part (the model's own name of this piece), or null
            public bool KeepOrder;            // translucent sheets that overlap themselves (cristae): chunked only in the mesh's own triangle order (L2)
            public DrawPerf Perf;             // a film read from data: its batch-L2 cost variants (AnatomyCubeCellularL2.cs), or null
            public sbyte OneFace;             // translucent: one face per crossing drawn at 1-(1-a)^2 is exact here (1), not (-1), not yet known (0) - CellOneFaceOk
            public Vector2 TexRep = Vector2.one, TexOff;
            public Vector2 PolyOffset;        // a film read from data: material.polygonOffset (factor, units); zero = none   // a film read from data: the map's uv repeat and offset, baked into Mesh's uv
            public bool[] StateHide;          // a draw of a two-state protein (behaviours.states): per instance, not drawn now (null: every one drawn)
            public int StateShown;            // with StateHide: how many of its instances are drawn now (0: the draw is skipped)
            /// <summary>A merged draw (MergeStatic): its instances and mesh before the merge, so that what a focus ring marks is still
            /// measured instance by instance, as the data measure it (framing_measure.mjs groupSphere); null for a draw not merged.</summary>
            public Matrix4x4[] PreMergeLocal; public Mesh PreMergeMesh; public int PreMergeCount;
            public bool NoPre;                // small pieces drawn nearest first: never laid into depth first (it would only send them twice)
            public Lattice Lattice;           // pieces of a packed block: those the block itself hides are not sent (CellLatticeNeeded); null = none
            public bool Bundle;               // a packed bundle of closed parts: front faces, then only the back faces an eye may look into (AnatomyCubeCellularBundle.cs)
            public bool BundleOpen;           // a packed bundle with no closed part (open tubes): drawn as before, without the depth-first pass
            public bool Retired;              // 0.2.65: replaced by the fascicle bodies (AnatomyCubeCellularFascicles.cs): never drawn
            public bool FibBody, FibCap;      // 0.2.65: the fascicle bodies (fibres in the shader) and their cut faces on the view region
            public byte[] LodStates;          // 0.2.65 live LOD, per copy: 0 whole, 1 light stand-in, 2 too small to send (AnatomyCubeCellular.cs)
        }

        /// <summary>A block packed so tightly with opaque rods along the level's z axis that no line of sight gets far across it
        /// (the myofibrils of the fibre). The block in the level's own units: |x| up to X, y from Y0, inside the circle Rt round the
        /// z axis, |z| up to Z. A piece (Half = half its length along z) more than Hide across the block from where the line from
        /// the eye enters block and view region is behind at least three rods in every direction: it cannot be seen. The test
        /// runs in the vertex shader, for each eye (AnatomyCellular.shader CellLatHidden).</summary>
        public sealed class Lattice { public float X, Y0, Rt, Z, Half, Hide, R; public int PerRod = 1; }   // (PerRod: the pieces of one rod are consecutive, along +z, abutting)

        /// <summary>-cellMyoWhole: the myofibrils as until 0.2.61, one mesh of whole tubes (the frame budget's proof that it now
        /// fails that drawing). MyoHideUm: how far across the packed block a piece is still sent.</summary>
        public static bool MyoWhole; public static float MyoHideUm = 4f;

        public sealed class Label { public string Text, Focus; public int Frame, Fade; public Vector3 Pos; public bool Hidden; public int Side; public float Y; public bool Laid; public bool Cued; public int ShownFrame = -1; }   // (Cued: a narration cue names it now; ShownFrame: drawn as a callout in that frame)
        public sealed class Halo { public int Frame, Fade; public Vector3 Pos; public float R; }
        public sealed class LineSet { public int Frame, Fade; public Vector3[] Pts; public bool MitoClip; public float Opacity = 1f; public Color Color = Color.white; public bool Tinted; }   // pairs of points
        public struct Seg { public string Id, Scene, Text; public float Start, Speech, Dur; public float[] SubtitlePageStarts; }
        public sealed class Key { public CellV3 T; public double D; public CellV3 Dir; }
        public sealed class Protein { public string Key, Pdb, Organism, Method, Citation, Title, Url, License; public float Resolution, ExtentNm; public int Atoms; }
        public sealed class Ligand { public string Id, Name, License, Url; public Vector3[] Pos; public string[] El; public int[] Bonds; }   // El: element symbols ("C", "Na", "Fe")
        public sealed class Picture { public string Key, File, Page, Image, License, Artist; public bool Em; public string Tissue; }
        /// <summary>A protein you can point at: its place in the slab, and the instance(s) that draw it.</summary>
        public sealed class Pick { public string Key, AtomsKey, AtomsKey2; public Vector3 Pos; public float R; public Draw D, D2; public int Instance; }
        public sealed class AssetRow { public string Name, Tag, Source, Licence; }
        public sealed class LevelInfo { public double Above; public string Name; public List<AssetRow> Rows = new List<AssetRow>(); public string[] Pictures; }

        public Level[] Levels = new Level[7];
        public CellM4[] Frames = new CellM4[4];

        // ---- which film this is (AnatomyCubeCellularFilmData.cs reads the others from their own files) -------------
        public string Id = "krebs", Title = "Krebs cycle", SourceUri;
        /// <summary>Read from film.json (true), or built by this file's own code (false: the Krebs cycle).</summary>
        public bool Data;
        public int SlabLevel = FadeSlab, TissueLevel = FadeTissue, SimFrame = FrameMito;
        /// <summary>The cut through the organ (kept side: normal . p + constant >= 0, in the frame's own units), on below CutBelow metres.</summary>
        public bool HasCut = true; public int CutFrame = FrameTissue; public Vector3 CutPoint = new Vector3(0, 0, LEN / 2), CutNormal = new Vector3(0, 0, -1); public float CutBelow = 0.2f;
        public bool HasMitoClip = true; public int MitoClipFrame = FrameMito; public Vector3 MitoClipPoint = Vector3.zero, MitoClipNormal = new Vector3(0, -1, 0);
        public Dictionary<string, string> FocusTexts = FocusText;
        public string[] ChapterSegs = Chapters; public string[] ChapterNames;
        public HashSet<string> MicroSegs = new HashSet<string> { "s9", "s10" };
        public bool MicrosecondsAt(string segId) => MicroSegs.Contains(segId);
        public string VoiceBase = "voice/narration";
        public CellV3 StartT = new CellV3(0, 0.95, 0), StartDir = Front, StartExplore = ExploreDir; public double StartD = 2.7;
        public CellFilmSim Sim;
        public readonly List<Draw> Draws = new List<Draw>();
        public readonly List<Label> Labels = new List<Label>();
        public readonly List<LineSet> Lines = new List<LineSet>();
        public readonly Dictionary<string, Halo> Halos = new Dictionary<string, Halo>();
        public readonly Dictionary<string, List<Draw>> GlowGroups = new Dictionary<string, List<Draw>>();
        public readonly Dictionary<string, Key> Keys = new Dictionary<string, Key>();
        public readonly Dictionary<string, (string group, int pr)[]> Focus = new Dictionary<string, (string, int)[]>();
        public readonly Dictionary<string, Protein> Proteins = new Dictionary<string, Protein>();
        public readonly Dictionary<string, Ligand> Ligands = new Dictionary<string, Ligand>();
        public readonly Dictionary<string, Picture> Pictures = new Dictionary<string, Picture>();
        public readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();
        public readonly List<Pick> Picks = new List<Pick>();
        public readonly List<LevelInfo> Info = new List<LevelInfo>();
        public Seg[] Segs; public float Total; public string Voice;

        // ---- the numbers (each with its source in the ASSETS / FACTS panels) ----------------------------------------
        public const float FR = 42f, SP = 90f, LEN = 2500f;        // fibre radius (CSA about 5,500 um2), centre spacing, shown length (um)
        public const float FASC = 870f;                             // fascicle centre spacing (um), illustrative
        public const float SARC = 2.85f, MFR = 0.5f, MSP = 1.25f, CW = 15f, CL = 15f;   // sarcomere, myofibril radius and spacing, shown cell block (um)
        public const float CR = 67f, CT = 20f;                      // cristae spacing and thickness (nm)
        public const float GZ = 23.5f, MZ = 26f;                    // matrix gap half-width, membrane centre (nm)
        public static readonly float[] BX = { 82f, 178f }, BY = { -108f, -12f };   // the matrix box (nm, mitochondrion frame)
        public const float RbcDiameterUm = 7.7f, CapillaryDiameterUm = 6f, PennationDeg = 15f;
        public static readonly Vector3 MitoAt = new Vector3(-1.2f, FR - 0.8f, 1.5f);   // the mitochondrion we enter (cell frame, um)

        public static readonly string[] Order = { "cs", "aco", "idh", "ogdh", "scs", "sdh", "fh", "mdh" };
        public static readonly Dictionary<string, int> Subs = new Dictionary<string, int> { { "cs", 7 }, { "aco", 0 }, { "idh", 1 }, { "ogdh", 2 }, { "scs", 3 }, { "sdh", 4 }, { "fh", 5 }, { "mdh", 6 } };
        public static readonly Dictionary<string, (string name, int colour, float kcat)> Enz = new Dictionary<string, (string, int, float)>
        {
            { "cs", ("citrate synthase", 0x5fd3c4, 280f) }, { "aco", ("aconitase", 0x4aa3ff, 150f) }, { "idh", ("isocitrate DH", 0x8f7dff, 150f) },
            { "ogdh", ("2-OG DH", 0xc58cff, 150f) }, { "scs", ("succinyl-CoA synthetase", 0xff8ac2, 150f) }, { "sdh", ("succinate DH (complex II)", 0xffb35c, 150f) },
            { "fh", ("fumarase", 0xe6d84a, 150f) }, { "mdh", ("malate DH", 0x7ed67e, 150f) },
        };
        public static readonly string[] Met = { "citrate", "isocitrate", "2-oxoglutarate", "succinyl-CoA", "succinate", "fumarate", "malate", "oxaloacetate", "acetyl-CoA" };
        public static readonly int[] MetColour = { 0x5fd3c4, 0x4aa3ff, 0x8f7dff, 0xc58cff, 0xff8ac2, 0xffb35c, 0xe6d84a, 0x7ed67e, 0xffffff };
        public static readonly string[] Ccd = { "CIT", "ICT", "AKG", "SCA", "SIN", "FUM", "LMR", "OAA", "ACO" };
        public static readonly Dictionary<string, string> ProteinNames = new Dictionary<string, string>
        {
            { "cs", "citrate synthase" }, { "aco", "aconitase" }, { "idh", "isocitrate dehydrogenase 3 (alpha-gamma part)" }, { "ogdh", "2-oxoglutarate dehydrogenase E1" },
            { "scs", "succinyl-CoA synthetase" }, { "fh", "fumarase" }, { "mdh", "malate dehydrogenase 2" }, { "sdh", "succinate dehydrogenase = complex II" },
            { "c1", "complex I (NADH:ubiquinone oxidoreductase)" }, { "c3", "complex III (cytochrome bc1)" }, { "c4", "complex IV (cytochrome c oxidase)" },
            { "atpase", "ATP synthase (stator + rotor: gamma, delta, epsilon, c-ring)" },
        };

        // ---- derived frames -----------------------------------------------------------------------------------------
        public CellV3 VLc, VLa, FibreDir, TX, TY;
        public float[] VlExtents = new float[3];
        public Vector2[] Outline; public float SectionAreaMm2; public int FibreCount;
        public Vector2 RotorAxis;
        public int CapillaryCount, MyofibrilCount;
        public readonly List<float> CristaZ = new List<float>();
        public Mesh RbcMesh, Fibre0Mesh, MyoMesh, ProxyMesh;
        public readonly List<Vector3> NearCaps = new List<Vector3>();
        /// <summary>Every capillary's centre (tissue frame, um), nearest fibre 0 first.</summary>
        public readonly List<Vector3> CapCentres = new List<Vector3>();
        public Draw RbcDraw, RotorDraw, StatorDraw;
        public readonly List<(Matrix4x4 group, Vector3 head)> Atp = new List<(Matrix4x4, Vector3)>();
        public readonly List<Vector3> C1Sites = new List<Vector3>();
        public const int RbcPerCapillary = 14;

        public static Color Hex(int rgb, float a = 1f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        /// <summary>Reads one of the film's files (StreamingAssets/anatomy-cube/cellular/krebs/...).</summary>
        public delegate byte[] Reader(string file);

        /// <summary>Builds the whole film from its data files. Throws if a file is missing or malformed.</summary>
        public static CellularFilm Build(Reader read)
        {
            CellularFilm f = null; var e = BuildSteps(read, x => f = x);
            while (e.MoveNext()) { }
            return f;
        }

        /// <summary>The same build, one part per frame (the loader yields between them: no single frame of the whole build, which
        /// is about 0.7 s of main thread in the editor and more on the headset; a frozen frame in the headset reads as a hang).</summary>
        public static System.Collections.IEnumerator BuildSteps(Reader read, Action<CellularFilm> done)
        {
            var f = new CellularFilm();
            f.LoadData(read); yield return null;
            f.BuildLevels();
            f.BuildBody(); yield return null;
            f.BuildTissue(); yield return null;
            f.BuildCell(); yield return null;
            f.BuildMito(); yield return null;
            f.BuildSlab(); yield return null;
            f.BuildCamera();
            f.BuildHandoff();
            f.BuildInfo();
            f.MergeStatic(); yield return null;
            if (LoadL2) f.KrebsL2();   // the hand-built film's own cost variants (AnatomyCubeCellularL2.cs)
            yield return null;
            { var pb = f.PrepBundlesSteps(); while (pb.MoveNext()) yield return null; }   // packed bundles: the fibres (AnatomyCubeCellularBundle.cs)
            foreach (var d in f.Draws) { d.Mpb = new MaterialPropertyBlock(); if (d.Radius <= 0f) d.Radius = d.Mesh != null ? d.Mesh.bounds.extents.magnitude + d.Mesh.bounds.center.magnitude : 1f; }
            done(f);
        }

        /// <summary>Everything that stands still and is drawn many times (capillaries, myofibrils, the mitochondrial network, cristae,
        /// granules, crowders) becomes ONE mesh per kind: one draw each, whatever the graphics device does with instancing. What
        /// moves, and every protein that can be picked apart into atoms, keeps its instances.</summary>
        void MergeStatic()
        {
            foreach (var d in Draws)
            {
                if (d.NoMerge || d.Moves || d.Prot != null || d.Met >= 0 || d.Product != null || d.Local.Length < 2) continue;
                bool filler = d.Name == "matrix granules" || d.Name.StartsWith("other matrix proteins");
                // batch L2: the instances go in the order of their chunks, so each chunk is one range of the merged triangles
                int[] order = d.Perf != null ? d.Perf.InstanceOrder(d.Local.Length) : null;
                Mesh Merge(int step, Mesh src = null)
                {
                    src = src ?? d.Mesh;
                    var v = src.vertices; var n = src.normals; var uv = src.uv; var t = src.triangles; var col = src.colors32;
                    int count = (d.Local.Length + step - 1) / step;
                    var V2 = new Vector3[v.Length * count]; var N2 = new Vector3[v.Length * count]; var U2 = new Vector2[v.Length * count]; var T2 = new int[t.Length * count];
                    var ic = d.InstanceColours; bool vc = col != null && col.Length == v.Length;
                    var C2 = vc || ic != null ? new Color32[v.Length * count] : null;
                    for (int k = 0, ii = 0; ii < d.Local.Length; ii += step, k++)
                    {
                        int i = step == 1 && order != null ? order[ii] : ii;
                        var m = d.Local[i]; var nm = m.inverse.transpose; int o = k * v.Length;
                        for (int j = 0; j < v.Length; j++)
                        {
                            V2[o + j] = m.MultiplyPoint3x4(v[j]); N2[o + j] = nm.MultiplyVector(n.Length == v.Length ? n[j] : Vector3.up).normalized;
                            if (uv.Length == v.Length) U2[o + j] = uv[j];
                            if (C2 != null) C2[o + j] = ic == null ? col[j] : vc ? (Color32)((Color)col[j] * (Color)ic[i]) : ic[i];
                        }
                        int to = k * t.Length; for (int j = 0; j < t.Length; j++) T2[to + j] = t[j] + o;
                    }
                    var mesh = new Mesh { name = src.name + " (merged)", indexFormat = V2.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                    mesh.vertices = V2; mesh.normals = N2; mesh.uv = U2; if (C2 != null) mesh.colors32 = C2; mesh.triangles = T2; mesh.RecalculateBounds();
                    return mesh;
                }
                d.PreMergeLocal = d.Local; d.PreMergeMesh = d.Mesh; d.PreMergeCount = d.Count;   // (the framing measures the instances)
                var whole = Merge(1);
                if (filler) d.Thin = Merge(2);
                if (d.Perf != null) d.Perf.Merged(whole, d.Mesh, src => Merge(1, src));
                d.Mesh = whole; d.Local = new[] { Matrix4x4.identity }; d.Count = 1; d.NoCull = true;
                if (d.InstanceColours != null) { d.VertexColour = true; d.InstanceColours = null; }
            }
        }

        static string Text(Reader read, string file) => Encoding.UTF8.GetString(read(file));

        void LoadData(Reader read)
        {
            ReadMeshes(read("meshes.bin"), "meshes.bin", Meshes);
            if (LoadL2) { var lod = Opt(read, "meshes-lod.bin"); if (lod != null) ReadMeshes(lod, "meshes-lod.bin", Meshes, KrebsLodNames); }   // the body's light meshes (KrebsL2)

            var tl = CellJson.Parse(Text(read, "timeline-zoom.json"));
            Total = CellJson.F(CellJson.Get(tl, "total")); Voice = CellJson.Str(CellJson.Get(tl, "voice"));
            var segs = CellJson.Arr(CellJson.Get(tl, "segments")); Segs = new Seg[segs.Count];
            for (int i = 0; i < segs.Count; i++)
                Segs[i] = new Seg { Id = CellJson.Str(CellJson.Get(segs[i], "id")), Scene = CellJson.Str(CellJson.Get(segs[i], "scene")), Text = CellJson.Str(CellJson.Get(segs[i], "text")),
                    Start = CellJson.F(CellJson.Get(segs[i], "start")), Speech = CellJson.F(CellJson.Get(segs[i], "speech")), Dur = CellJson.F(CellJson.Get(segs[i], "dur")) };

            var body = CellJson.Parse(Text(read, "body2.json"));
            CellV3 V3(object a) { var l = CellJson.Arr(a); return new CellV3(CellJson.Num(l[0]), CellJson.Num(l[1]), CellJson.Num(l[2])); }
            VLc = V3(CellJson.Get(body, "vl_centroid")); VLa = V3(CellJson.Get(body, "vl_long_axis_up")).Normalized;
            var ext = CellJson.Arr(CellJson.Get(body, "vl_extents_m")); for (int i = 0; i < 3; i++) VlExtents[i] = CellJson.F(ext[i]);

            var sec = CellJson.Parse(Text(read, "vl-section.json"));
            var ol = CellJson.Arr(CellJson.Get(sec, "outline_um")); Outline = new Vector2[ol.Count];
            for (int i = 0; i < ol.Count; i++) { var p = CellJson.Arr(ol[i]); Outline[i] = new Vector2(CellJson.F(p[0]), CellJson.F(p[1])); }
            SectionAreaMm2 = CellJson.F(CellJson.Get(sec, "area_mm2"));
            FibreCount = Mathf.RoundToInt(SectionAreaMm2 * 1e6f / (SP * SP * Mathf.Sqrt(3f) / 2f));

            var memb = CellJson.Parse(Text(read, "membrane.json"));
            var ax = CellJson.Arr(CellJson.Get(CellJson.Get(memb, "atpase"), "rotor_axis_xz_nm")); RotorAxis = new Vector2(CellJson.F(ax[0]), CellJson.F(ax[1]));

            LoadCatalogues(read);
        }

        // ---- the ship form's --gzip files (data/films-ship/SHIP.md "Size flags") ----------------------------------------
        /// <summary>The name a fetched file is stored and looked up under: without a trailing ".gz" ("meshes.bin" and
        /// "meshes.bin.gz" are one file; the bytes kept are the inflated ones, to which block offsets refer).</summary>
        /// <summary>An element symbol as ligands.json gives it ("C", "Na", "CL"), as "C", "Na", "Cl" (two letters kept: the first
        /// letter alone drew Na as N, Fe as F, Cl as C); empty -> "C".</summary>
        public static string ElementSymbol(string e)
        {
            e = (e ?? "").Trim(); if (e.Length == 0) return "C";
            return e.Length == 1 ? e.ToUpperInvariant() : char.ToUpperInvariant(e[0]) + e.Substring(1).ToLowerInvariant();
        }
        public static string CellKey(string f) => f.EndsWith(".gz", StringComparison.Ordinal) ? f.Substring(0, f.Length - 3) : f;
        /// <summary>The bytes as the readers want them: a URI or path ending in ".gz" is inflated, anything else returned as it is.</summary>
        /// (By the gzip magic 1f 8b, not by the name: on Android the build has already inflated "x.bin.gz" into "x.bin".)
        public static byte[] CellUnpack(string uriOrPath, byte[] b) => b != null && b.Length >= 18 && b[0] == 0x1f && b[1] == 0x8b ? CellInflate(b, uriOrPath) : b;
        /// <summary>gzip (RFC 1952, one member, as ship.mjs writes it) to its bytes. The output is allocated once at the size the
        /// trailer states (ISIZE), so the peak is the compressed plus the inflated buffer; a member that is not exactly that size throws.</summary>
        public static byte[] CellInflate(byte[] gz, string file = "")
        {
            if (gz == null || gz.Length < 18 || gz[0] != 0x1f || gz[1] != 0x8b) throw new InvalidDataException(file + ": not gzip");
            int n = BitConverter.ToInt32(gz, gz.Length - 4);
            if (n < 0) throw new InvalidDataException(file + ": gzip says " + (uint)n + " bytes inflated (over 2 GB)");
            var o = new byte[n];
            using (var i = new MemoryStream(gz, false))
            using (var z = new System.IO.Compression.GZipStream(i, System.IO.Compression.CompressionMode.Decompress))
            {
                int got = 0; while (got < n) { int r = z.Read(o, got, n - got); if (r <= 0) break; got += r; }
                if (got != n || z.ReadByte() != -1) throw new InvalidDataException(file + ": gzip inflates to " + (got != n ? got.ToString() : "more than " + n) + " bytes, its trailer says " + n);
            }
            return o;
        }

        /// <summary>A mesh file: CMSH (positions and indices), CMS2 (also normals, uv and vertex colours, where a flag says so) or
        /// CMQ1 (the ship form's --quant16: CMS2's records with unorm16 positions, octahedral normals and u16 indices where a flag
        /// says so; data/films-ship/SHIP.md "Size flags"). Any other magic, an unknown flag or bytes left over throw.</summary>
        /// <param name="only">A pack file (data/films-ship/SHIP.md, ship.meshPick): only these names are taken, the other records skipped. Null = all.</param>
        public static void ReadMeshes(byte[] mb, string file, Dictionary<string, Mesh> into, HashSet<string> only = null)
        {
            bool q1 = mb.Length >= 12 && mb[0] == 'C' && mb[1] == 'M' && mb[2] == 'Q' && mb[3] == '1';
            bool v2 = !q1 && mb.Length >= 8 && mb[0] == 'C' && mb[1] == 'M' && mb[2] == 'S' && mb[3] == '2';
            if (!q1 && !v2 && (mb.Length < 8 || mb[0] != 'C' || mb[1] != 'M' || mb[2] != 'S' || mb[3] != 'H'))
                throw new InvalidDataException(file + ": bad header (" + (mb.Length >= 4 ? "'" + Encoding.ASCII.GetString(mb, 0, 4) + "'" : mb.Length + " bytes") + "; CMSH, CMS2 or CMQ1 expected)");
            bool wide = v2 || q1;   // u16 name length and a flags byte
            int o = 4; int count = BitConverter.ToInt32(mb, o); o += 4;
            if (q1) { uint src = BitConverter.ToUInt32(mb, o); o += 4; if (src > 1) throw new InvalidDataException(file + ": CMQ1 source format " + src + " (0 CMSH, 1 CMS2)"); }
            for (int k = 0; k < count; k++)
            {
                int nl = wide ? BitConverter.ToUInt16(mb, o) : mb[o]; o += wide ? 2 : 1;
                string name = Encoding.UTF8.GetString(mb, o, nl); o += nl;
                int nv = BitConverter.ToInt32(mb, o); o += 4; int ni = BitConverter.ToInt32(mb, o); o += 4;
                int flags = wide ? mb[o++] : 0;
                if (v2 && (flags & ~7) != 0) throw new InvalidDataException(file + ": " + name + ": unknown CMS2 flags " + flags);
                if ((flags & ~63) != 0) throw new InvalidDataException(file + ": " + name + ": unknown CMQ1 flags " + flags);
                if ((flags & 16) != 0 && (flags & 1) == 0) throw new InvalidDataException(file + ": " + name + ": CMQ1 octahedral flag without normals");
                long posB = (flags & 8) != 0 ? 24 + nv * 6L : nv * 12L, nrmB = (flags & 1) == 0 ? 0 : (flags & 16) != 0 ? nv * 4L : nv * 12L;
                int idxW = (flags & 32) != 0 ? 2 : 4;
                long recB = posB + nrmB + ((flags & 2) != 0 ? nv * 8L : 0) + ((flags & 4) != 0 ? nv * 12L : 0) + (long)ni * idxW;
                if (nv < 0 || ni < 0 || o + recB > mb.Length) throw new InvalidDataException(file + ": " + name + ": record runs past the end of the file");
                if (only != null && !only.Contains(name)) { o += (int)recB; continue; }
                Vector3[] V3s() { var a = new Vector3[nv]; for (int i = 0; i < nv; i++, o += 12) a[i] = new Vector3(BitConverter.ToSingle(mb, o), BitConverter.ToSingle(mb, o + 4), BitConverter.ToSingle(mb, o + 8)); return a; }
                var m = new Mesh { name = "Cellular " + name };
                if (nv > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                if ((flags & 8) != 0)
                {
                    // unorm16 positions: x = offset.x + scale.x * q, per axis
                    float ox = BitConverter.ToSingle(mb, o), oy = BitConverter.ToSingle(mb, o + 4), oz = BitConverter.ToSingle(mb, o + 8);
                    float sx = BitConverter.ToSingle(mb, o + 12), sy = BitConverter.ToSingle(mb, o + 16), sz = BitConverter.ToSingle(mb, o + 20); o += 24;
                    var v = new Vector3[nv];
                    for (int i = 0; i < nv; i++, o += 6) v[i] = new Vector3(ox + sx * BitConverter.ToUInt16(mb, o), oy + sy * BitConverter.ToUInt16(mb, o + 2), oz + sz * BitConverter.ToUInt16(mb, o + 4));
                    m.vertices = v;
                }
                else m.vertices = V3s();
                if ((flags & 1) != 0)
                {
                    if ((flags & 16) != 0)
                    {
                        // octahedral snorm16 normals
                        var nn = new Vector3[nv];
                        for (int i = 0; i < nv; i++, o += 4)
                        {
                            float x = Math.Max(BitConverter.ToInt16(mb, o) / 32767f, -1f), y = Math.Max(BitConverter.ToInt16(mb, o + 2) / 32767f, -1f);
                            float z = 1f - Math.Abs(x) - Math.Abs(y), t = Math.Max(-z, 0f);
                            x += x >= 0f ? -t : t; y += y >= 0f ? -t : t;
                            nn[i] = new Vector3(x, y, z).normalized;   // |(x, y, z)| >= 1/sqrt(3): never near zero
                        }
                        m.normals = nn;
                    }
                    else m.normals = V3s();
                }
                if ((flags & 2) != 0) { var uv = new Vector2[nv]; for (int i = 0; i < nv; i++, o += 8) uv[i] = new Vector2(BitConverter.ToSingle(mb, o), BitConverter.ToSingle(mb, o + 4)); m.uv = uv; }
                if ((flags & 4) != 0)
                {
                    // Linear in the file; the shader multiplies vertex colours as they are (sRGB values, like the Krebs film's own).
                    var c = new Color32[nv];
                    for (int i = 0; i < nv; i++, o += 12) c[i] = new Color(Mathf.LinearToGammaSpace(BitConverter.ToSingle(mb, o)), Mathf.LinearToGammaSpace(BitConverter.ToSingle(mb, o + 4)), Mathf.LinearToGammaSpace(BitConverter.ToSingle(mb, o + 8)), 1f);
                    m.colors32 = c;
                }
                var idx = new int[ni];
                if (idxW == 2) for (int i = 0; i < ni; i++, o += 2) idx[i] = BitConverter.ToUInt16(mb, o);
                else for (int i = 0; i < ni; i++, o += 4) idx[i] = BitConverter.ToInt32(mb, o);
                m.triangles = idx; if ((flags & 1) == 0) m.RecalculateNormals(); m.RecalculateBounds();
                into[name] = m;
            }
            if (o != mb.Length) throw new InvalidDataException(file + ": " + (mb.Length - o) + " bytes after the last record");
        }

        /// <summary>proteins.json, ligands.json and img/images.json: the same files in every film.</summary>
        void LoadCatalogues(Reader read)
        {
            foreach (var p in CellJson.Arr(CellJson.Parse(Text(read, "proteins.json"))))
            {
                var pr = new Protein { Key = CellJson.Str(CellJson.Get(p, "key")), Pdb = CellJson.Str(CellJson.Get(p, "pdb")), Organism = CellJson.Str(CellJson.Get(p, "organism")),
                    Method = CellJson.Str(CellJson.Get(p, "method")), Citation = CellJson.Str(CellJson.Get(p, "citation")), Title = CellJson.Str(CellJson.Get(p, "title")),
                    Url = CellJson.Str(CellJson.Get(p, "url")), Resolution = CellJson.F(CellJson.Get(p, "resolution")), ExtentNm = CellJson.F(CellJson.Get(p, "extent_nm")),
                    Atoms = (int)CellJson.Num(CellJson.Get(p, "atoms")), License = CellJson.Str(CellJson.Get(p, "license")) };
                Proteins[pr.Key] = pr;
            }
            foreach (var kv in CellJson.Obj(CellJson.Parse(Text(read, "ligands.json"))))
            {
                var atoms = CellJson.Arr(CellJson.Get(kv.Value, "atoms")); var bonds = CellJson.Arr(CellJson.Get(kv.Value, "bonds"));
                var lg = new Ligand { Id = kv.Key, Name = CellJson.Str(CellJson.Get(kv.Value, "name")), License = CellJson.Str(CellJson.Get(kv.Value, "license")), Url = CellJson.Str(CellJson.Get(kv.Value, "url")), Pos = new Vector3[atoms.Count], El = new string[atoms.Count], Bonds = new int[bonds.Count * 2] };
                for (int i = 0; i < atoms.Count; i++) { var a = CellJson.Arr(atoms[i]); lg.Pos[i] = new Vector3(CellJson.F(a[0]), CellJson.F(a[1]), CellJson.F(a[2])); lg.El[i] = ElementSymbol(CellJson.Str(a[3])); }
                for (int i = 0; i < bonds.Count; i++) { var b = CellJson.Arr(bonds[i]); lg.Bonds[2 * i] = (int)CellJson.Num(b[0]); lg.Bonds[2 * i + 1] = (int)CellJson.Num(b[1]); }
                Ligands[kv.Key] = lg;
            }
            foreach (var p in CellJson.Arr(CellJson.Parse(Text(read, "img/images.json"))))
            {
                var pic = new Picture { Key = CellJson.Str(CellJson.Get(p, "key")), File = CellJson.Str(CellJson.Get(p, "file")), Page = CellJson.Str(CellJson.Get(p, "page")),
                    Image = CellJson.Str(CellJson.Get(p, "image")), License = CellJson.Str(CellJson.Get(p, "license")), Artist = CellJson.Str(CellJson.Get(p, "artist")) };
                // CC BY-SA needs a name; this file's Commons page gives no author, so the uploader is credited, and said to be that.
                if (pic.Artist.Length == 0 && pic.Key == "muscle_long") pic.Artist = "Commons user Reytan (uploader; no author given)";
                pic.Em = pic.File.Contains("TEM");
                int c = pic.File.IndexOf(", ", StringComparison.Ordinal), t = pic.File.IndexOf(" - TEM", StringComparison.Ordinal);
                pic.Tissue = c > 0 && t > c ? pic.File.Substring(c + 2, t - c - 2).Trim() : "";
                Pictures[pic.Key] = pic;
            }
        }

        Level Lv(int i, string name, int frame, double in0, double in1, double out0, double out1) => Levels[i] = new Level { Name = name, Frame = frame, In0 = in0, In1 = in1, Out0 = out0, Out1 = out1 };

        void BuildLevels()
        {
            // The fibre direction: the muscle's long axis tilted 15 degrees toward the lateral (depth) direction = pennation
            // (Fukunaga et al. 1997: 14-21 degrees).
            var lat = new CellV3(-1, 0, 0);
            var latPerp = (lat - VLa * CellV3.Dot(VLa, lat)).Normalized;
            double pen = PennationDeg * Math.PI / 180.0;
            FibreDir = (VLa * Math.Cos(pen) + latPerp * Math.Sin(pen)).Normalized;
            TY = (lat - FibreDir * CellV3.Dot(FibreDir, lat)).Normalized;
            TX = CellV3.Cross(TY, FibreDir);
            Frames[FrameBody] = CellM4.Identity;
            Frames[FrameTissue] = CellM4.Basis(VLc, TX, TY, FibreDir, 1e-6);
            Frames[FrameCell] = Frames[FrameTissue] * CellM4.Translate(0, 0, LEN / 2 - 60);
            Frames[FrameMito] = Frames[FrameCell] * CellM4.Translate(MitoAt.x, MitoAt.y, MitoAt.z) * CellM4.Scale(1e-3);
            Lv(FadeBody, "body", FrameBody, 0, 0, 0.02, 0.004);
            Lv(FadeTissue, "tissue", FrameTissue, 0.03, 0.008, 4e-5, 1.6e-5);
            Lv(FadeFibre0, "fibre0", FrameTissue, 0, 0, 1.6e-4, 5e-5);
            Lv(FadeCell, "cell", FrameCell, 1.6e-4, 6e-5, 6e-7, 2e-7);
            Lv(FadeProxy, "proxy", FrameCell, 0, 0, 1.2e-5, 5e-6);
            Lv(FadeMito, "mito", FrameMito, 1.2e-5, 5e-6, 2.2e-7, 1.2e-7);
            Lv(FadeSlab, "slab", FrameMito, 6e-7, 3e-7, 0, 0);
        }

        static double Ease(double x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

        public static float AlphaOf(Level l, double d)
        {
            double a = 1, lg = Math.Log(d);
            if (l.In0 > 0) a *= Ease((Math.Log(l.In0) - lg) / (Math.Log(l.In0) - Math.Log(l.In1)));
            if (l.Out0 > 0) a *= 1 - Ease((Math.Log(l.Out0) - lg) / (Math.Log(l.Out0) - Math.Log(l.Out1)));
            return (float)a;
        }

        public void ApplyFades(double d, float filmTime)
        {
            foreach (var l in Levels)
            {
                bool on = l.ShowUntil <= 0f || (filmTime >= l.ShowFrom && filmTime < l.ShowUntil);
                l.Alpha = on ? AlphaOf(l, d) : 0f;
                l.Vis = l.Alpha > 0.01f;
            }
            if (m_TimedMoves.Count > 0) ApplyTimedMoves(filmTime);
        }

        // ---- builders -----------------------------------------------------------------------------------------------

        Draw Add(string name, int frame, int fade, Mesh mesh, Color colour, params string[] glow)
        {
            var d = new Draw { Name = name, Frame = frame, Fade = fade, Mesh = mesh, Color = colour, Local = new[] { Matrix4x4.identity }, Count = 1, Glow = glow, Order = Draws.Count };
            Draws.Add(d);
            foreach (var g in glow) { if (!GlowGroups.TryGetValue(g, out var l)) GlowGroups[g] = l = new List<Draw>(); l.Add(d); }
            return d;
        }

        Draw AddInstanced(string name, int frame, int fade, Mesh mesh, Color colour, List<Matrix4x4> local, params string[] glow)
        {
            var d = Add(name, frame, fade, mesh, colour, glow);
            d.Local = local.ToArray(); d.Count = local.Count;
            return d;
        }

        void AddLabel(string text, int frame, int fade, Vector3 pos) => Labels.Add(new Label { Text = text, Frame = frame, Fade = fade, Pos = pos });

        static Mesh Make(string name, Action<CellMesh.B> build) { var b = new CellMesh.B(); build(b); return b.Build("Cellular " + name); }

        void BuildBody()
        {
            // Z-Anatomy (BodyParts3D-derived), decimated; anatomical position, metres. RECONSTRUCTED.
            // The original presentation (owner, 16 Nov: "the original was better"): the journey starts from the whole person, in
            // the one view cube. The app's own body is not drawn while the film runs, so there is one body and one cube.
            var skel = Add("skeleton", FrameBody, FadeBody, Meshes["body/skeleton"], Hex(0xe8e2d4));
            skel.NoCull = true; skel.Closed = true;
            var vl = Add("vastus lateralis (right)", FrameBody, FadeBody, Meshes["body/vastus_lateralis_r"], Hex(0xe0303a), "vl");
            vl.Emissive = Hex(0x3a0808); vl.Cut = true; vl.NoCull = true; vl.Closed = true;
            var thigh = Add("thigh muscles (right)", FrameBody, FadeBody, Meshes["body/thigh_r"], Hex(0xb0484f));
            thigh.Transparent = true; thigh.Opacity = 0.55f; thigh.Cut = true; thigh.NoCull = true; thigh.Closed = true;
            var ctx = Add("all muscles (context)", FrameBody, FadeBody, Meshes["body/muscles_context"], Hex(0x9c4048));
            ctx.Transparent = true; ctx.Opacity = 0.22f; ctx.DepthWrite = false; ctx.NoCull = true; ctx.Closed = true; ctx.Context = true;
            AddLabel("right vastus lateralis", FrameBody, FadeBody, (VLc + new CellV3(-0.12, 0.1, 0.05)).ToVector3());
            Halos["vl"] = new Halo { Frame = FrameBody, Fade = FadeBody, Pos = VLc.ToVector3(), R = 0.045f };
        }

        static Texture2D LatticeTexture(int px, string name, Action<Color32[], int, int> draw)
        {
            int w = px, h = Mathf.RoundToInt(px * Mathf.Sqrt(3f));
            var pix = new Color32[w * h]; draw(pix, w, h);
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            t.SetPixels32(pix); t.Apply(true, true);
            return t;
        }

        // ---- tissue: irregular, tightly packed fibres (DESIGN 0.59: no perfectly periodic geometry without a micrograph for it) ----

        static List<Vector2> ClipHalfPlane(List<Vector2> poly, Vector2 point, Vector2 normal)
        {
            // keeps the side where (p - point) . normal <= 0
            var o = new List<Vector2>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(a - point, normal), db = Vector2.Dot(b - point, normal);
                if (da <= 0f) o.Add(a);
                if ((da < 0f && db > 0f) || (da > 0f && db < 0f)) o.Add(a + (b - a) * (da / (da - db)));
            }
            return o;
        }

        /// <summary>The Voronoi cell of a site among its neighbours, each wall moved in by inset (half the endomysium).</summary>
        static List<Vector2> VoronoiCell(Vector2 site, List<Vector2> sites, float reach, float inset)
        {
            var cell = new List<Vector2> { site + new Vector2(-reach, -reach), site + new Vector2(reach, -reach), site + new Vector2(reach, reach), site + new Vector2(-reach, reach) };
            foreach (var q in sites)
            {
                Vector2 d = q - site; float l = d.magnitude; if (l < 1e-3f || l > 2f * reach) continue;
                d /= l; cell = ClipHalfPlane(cell, site + d * (l * 0.5f - inset), d);
                if (cell.Count < 3) break;
            }
            return cell;
        }

        /// <summary>Corner cutting (Chaikin): a polygonal cell with softened corners, as fibres look in a cross-section.</summary>
        static List<Vector2> Soften(List<Vector2> p, int times)
        {
            for (int t = 0; t < times; t++)
            {
                var o = new List<Vector2>(p.Count * 2);
                for (int i = 0; i < p.Count; i++) { Vector2 a = p[i], b = p[(i + 1) % p.Count]; o.Add(Vector2.Lerp(a, b, 0.25f)); o.Add(Vector2.Lerp(a, b, 0.75f)); }
                p = o;
            }
            return p;
        }

        static float PolygonArea(List<Vector2> p) { double a = 0; for (int i = 0; i < p.Count; i++) { var u = p[i]; var v = p[(i + 1) % p.Count]; a += (double)u.x * v.y - (double)v.x * u.y; } return Mathf.Abs((float)a) * 0.5f; }

        /// <summary>A closed prism along Z over a convex outline: a filled fibre, cut faces included.</summary>
        static void Prism(CellMesh.B b, List<Vector2> o, float len)
        {
            Vector2 c = Vector2.zero; foreach (var p in o) c += p; c /= o.Count; int n = o.Count;
            int k0 = b.V.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 nn = ((o[i] - o[(i + n - 1) % n]).normalized + (o[(i + 1) % n] - o[i]).normalized); nn = new Vector2(nn.y, -nn.x).normalized;
                if (Vector2.Dot(nn, o[i] - c) < 0f) nn = -nn;
                b.Add(new Vector3(o[i].x, o[i].y, -len / 2), new Vector3(nn.x, nn.y, 0), new Vector2((float)i / n, 0)); b.Add(new Vector3(o[i].x, o[i].y, len / 2), new Vector3(nn.x, nn.y, 0), new Vector2((float)i / n, 1));
            }
            for (int i = 0; i < n; i++) { int a = k0 + 2 * i, d = k0 + 2 * ((i + 1) % n); b.Tri(a, d, a + 1); b.Tri(a + 1, d, d + 1); }
            for (int s = -1; s <= 1; s += 2)
            {
                var nz = new Vector3(0, 0, s); int cc = b.Add(new Vector3(c.x, c.y, s * len / 2), nz, new Vector2(0.5f, 0.5f)); int r0 = b.V.Count;
                for (int i = 0; i < n; i++) b.Add(new Vector3(o[i].x, o[i].y, s * len / 2), nz, Vector2.zero);
                for (int i = 0; i < n; i++) b.Tri(cc, r0 + i, r0 + (i + 1) % n);
            }
        }

        /// <summary>A tile of irregular packed cells that repeats without a seam: every fibre of the whole cross-section as texture.
        /// cols x rows jittered sites; inside a cell the fill colour, between cells the gap colour; optional dots where three meet.</summary>
        static Texture2D CellTile(string name, int px, int cols, int rows, float jitter, float gapFrac, Color32 fill, Color32 gap, Color32 dot, bool lines, int seed)
        {
            int w = px, h = Mathf.RoundToInt(px * rows * 0.866f / cols);
            var rnd = new CellRng(seed); var sites = new Vector2[cols * rows];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    sites[r * cols + c] = new Vector2((c + (r & 1) * 0.5f + (rnd.F() - 0.5f) * jitter) / cols, (r + 0.5f + (rnd.F() - 0.5f) * jitter) / rows);
            float aspect = rows * 0.866f / cols; var pix = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w, v = (y + 0.5f) / h; float d1 = 9f, d2 = 9f, d3 = 9f;
                    int c0 = Mathf.FloorToInt(u * cols), r0 = Mathf.FloorToInt(v * rows);
                    for (int dr = -2; dr <= 2; dr++)
                        for (int dc = -2; dc <= 2; dc++)
                        {
                            int rr = r0 + dr, cc = c0 + dc; int wr = ((rr % rows) + rows) % rows, wc = ((cc % cols) + cols) % cols;
                            Vector2 s = sites[wr * cols + wc] + new Vector2((cc - wc) / (float)cols, (rr - wr) / (float)rows);
                            float dx = s.x - u, dy = (s.y - v) * aspect, d = Mathf.Sqrt(dx * dx + dy * dy);
                            if (d < d1) { d3 = d2; d2 = d1; d1 = d; } else if (d < d2) { d3 = d2; d2 = d; } else if (d < d3) d3 = d;
                        }
                    float cell = 1f / cols;                       // one cell's width in u
                    float edge = (d2 - d1) / cell;                // 0 on a wall
                    Color32 col;
                    if (lines) { byte al = (byte)Mathf.RoundToInt(230f * Mathf.Clamp01(1.5f - edge / gapFrac)); col = new Color32(255, 255, 255, al); }
                    else
                    {
                        col = edge < gapFrac ? gap : fill;
                        if ((d3 - d1) / cell < gapFrac * 1.3f) col = dot;   // where three fibres meet: a capillary
                    }
                    pix[y * w + x] = col;
                }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            t.SetPixels32(pix); t.Apply(true, true);
            return t;
        }

        public float Fibre0AreaUm2; public int[] FibresPerFascicle = new int[7];
        public const float EndomysiumHalfUm = 3f;   // half the gap between two fibres (endomysium, with the capillaries in it)

        void BuildTissue()
        {
            // 7 fascicles around the zoom path (SIMULATED geometry; sizes from the literature). Fibres are irregular polygons with
            // softened corners, tightly packed, of varied size - as in the cross-section micrograph shown at this level - not
            // identical cylinders on a lattice: jittered centres, each fibre the Voronoi cell of its centre less the endomysium.
            var rnd = new CellRng(5); float sq3 = Mathf.Sqrt(3f);
            var fasc = new List<Vector2> { Vector2.zero };
            for (int k = 0; k < 6; k++) { float a = k * Mathf.PI / 3 + Mathf.PI / 6; fasc.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * FASC); }
            // each fascicle's own irregular outline: radius 425 um with slow random bumps
            var bump = new float[7][]; for (int f = 0; f < 7; f++) { bump[f] = new float[6]; for (int i = 0; i < 6; i++) bump[f][i] = rnd.F() * 6.2832f; }
            float OutlineR(int f, float ang) => 425f * (1f + 0.07f * Mathf.Sin(2 * ang + bump[f][0]) + 0.05f * Mathf.Sin(3 * ang + bump[f][1]) + 0.03f * Mathf.Sin(5 * ang + bump[f][2]));
            int FascicleOf(Vector2 p) { for (int f = 0; f < 7; f++) { Vector2 d = p - fasc[f]; if (d.magnitude < OutlineR(f, Mathf.Atan2(d.y, d.x)) - SP * 0.35f) return f; } return -1; }
            // centres: a lattice (turned so that fibre 0 has a neighbour straight toward the skin) with every centre but fibre 0's
            // and its six neighbours' moved at random
            var sites = new List<Vector2>(); var owner = new List<int>();
            for (int q = -20; q <= 20; q++)
                for (int r = -20; r <= 20; r++)
                {
                    var p = new Vector2(SP * (r * sq3 / 2f), SP * (q + r / 2f));
                    if (p.magnitude > 1380f) continue;
                    bool fixedSite = p.magnitude < SP * 1.2f;
                    float jx = (rnd.F() - 0.5f) * 0.42f * SP, jy = (rnd.F() - 0.5f) * 0.42f * SP;
                    if (!fixedSite) p += new Vector2(jx, jy);
                    sites.Add(p); owner.Add(FascicleOf(p));
                }
            // (0.2.64: the neighbouring fascicles' fibres one mesh per fascicle - each with its own bounds, so a box among the central
            //  fascicle's fibres sends none of them; until 0.2.63 one mesh of 20k triangles round the whole ring, sent at every box)
            var b0 = new CellMesh.B(); var b1 = new CellMesh.B[7]; for (int f = 0; f < 7; f++) b1[f] = new CellMesh.B(); var corners = new List<Vector2>();
            List<Vector2> cell0 = null;
            for (int i = 0; i < sites.Count; i++)
            {
                if (owner[i] < 0) continue;   // between the fascicles: perimysium, no fibre
                var cell = VoronoiCell(sites[i], sites, SP * 1.6f, EndomysiumHalfUm);
                if (cell.Count < 3) continue;
                FibresPerFascicle[owner[i]]++;
                if (sites[i].magnitude < 1f) { cell0 = Soften(cell, 2); continue; }   // fibre 0 is its own draw
                Prism(owner[i] == 0 ? b0 : b1[KrebsOneRing ? 1 : owner[i]], Soften(cell, 1), LEN);
                if (owner[i] == 0) foreach (var c in VoronoiCell(sites[i], sites, SP * 1.6f, 0f)) corners.Add(c);
            }
            if (cell0 == null) throw new InvalidOperationException("fibre 0 has no cell");
            Fibre0AreaUm2 = PolygonArea(cell0);
            var fa = Add("fibres (central fascicle)", FrameTissue, FadeTissue, b0.Build("Cellular fibres 0"), Hex(0xa63b45)); fa.NoCull = true;
            for (int f = 1; f < 7; f++)
            {
                if (b1[f].V.Count == 0) continue;
                var fb = Add("fibres (neighbouring fascicles)", FrameTissue, FadeTissue, b1[f].Build(KrebsOneRing ? "Cellular fibres 1" : "Cellular fibres 1." + f), Hex(0x8e333c)); fb.NoCull = true; fb.BoundsCull = true;
            }
            Fibre0Mesh = Make("fibre 0", b => Prism(b, cell0, LEN));
            var f0 = Add("the fibre we enter", FrameTissue, FadeFibre0, Fibre0Mesh, Hex(0xd2505a), "fibre0"); f0.NoCull = true;
            // perimysium: a pale sheet round each fascicle, following its own outline
            var sheath = new CellMesh.B();
            for (int f = 0; f < 7; f++)
            {
                int k0 = sheath.V.Count; const int N = 72;
                for (int i = 0; i <= N; i++)
                {
                    float a = 2f * Mathf.PI * i / N; var n = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var p = fasc[f] + n * (OutlineR(f, a) + SP * 0.2f);
                    sheath.Add(new Vector3(p.x, p.y, -LEN / 2), new Vector3(n.x, n.y, 0), Vector2.zero); sheath.Add(new Vector3(p.x, p.y, LEN / 2), new Vector3(n.x, n.y, 0), Vector2.zero);
                }
                for (int i = 0; i < N; i++) { int a = k0 + 2 * i; sheath.Tri(a, a + 2, a + 1); sheath.Tri(a + 1, a + 2, a + 3); }
            }
            var sh = Add("perimysium", FrameTissue, FadeTissue, sheath.Build("Cellular perimysium"), Hex(0xf3e6d8), "fascicle");
            sh.Transparent = true; sh.Opacity = 0.16f; sh.DepthWrite = false; sh.NoCull = true; sh.Context = true;

            // The whole muscle cross-section, cut from the real mesh (vl-section.json), with every fibre drawn as texture at the
            // true spacing (irregular cells, a capillary where three meet) and the fascicle outlines over it. One flat face.
            var fibTex = CellTile("Cellular fibre tile", 256, 6, 6, 0.42f, 2f * EndomysiumHalfUm / SP * 1.4f, Hex(0xa63b45), Hex(0xc99a92), Hex(0xc0151f), false, 31);
            var fasTex = CellTile("Cellular fascicle tile", 256, 3, 3, 0.45f, 0.035f, Color.white, Color.white, Color.white, true, 47);
            // The 1.4 mm round hole where the fascicles stand is cut out of the geometry (PolygonWithHole), not discarded per pixel:
            // the GPU can then test depth before shading (films12). The size audit still measures the whole section (SectionMesh).
            const float HoleUm = 1400f;
            var capMesh = Make("VL cross-section", b => CellMesh.Polygon(b, Outline, LEN / 2, new Vector2(1f / (6f * SP), 1f / (6f * SP * sq3 / 2f))));
            var capHoled = Make("VL cross-section, holed", b => PolygonWithHole(b, Outline, LEN / 2, new Vector2(1f / (6f * SP), 1f / (6f * SP * sq3 / 2f)), HoleUm));
            var capD = Add("whole vastus lateralis cross-section", FrameTissue, FadeTissue, capHoled, Color.white, "section");
            capD.Tex = fibTex; capD.NoCull = true; SectionMesh = capMesh;
            var fasMesh = Make("VL fascicle outlines", b => PolygonWithHole(b, Outline, LEN / 2 + 0.5f, new Vector2(1f / (3f * FASC), 1f / (3f * FASC * sq3 / 2f)), HoleUm));
            var fasD = Add("fascicle outlines", FrameTissue, FadeTissue, fasMesh, Color.white, "fascicle");
            fasD.Tex = fasTex; fasD.Transparent = true; fasD.DepthWrite = false; fasD.Unlit = true; fasD.NoCull = true;
            var ol = new Vector3[Outline.Length * 2];
            for (int i = 0; i < Outline.Length; i++) { var a = Outline[i]; var c = Outline[(i + 1) % Outline.Length]; ol[2 * i] = V(a.x, a.y, LEN / 2 + 1); ol[2 * i + 1] = V(c.x, c.y, LEN / 2 + 1); }
            Lines.Add(new LineSet { Frame = FrameTissue, Fade = FadeTissue, Pts = ol });
            AddLabel($"whole vastus lateralis cross-section: {(int)(SectionAreaMm2 / 100f)} cm², about {FibreCount / 1000},000 fibres", FrameTissue, FadeTissue,
                V(Outline[0].x * 0.8f, Outline[0].y * 0.8f, LEN / 2));

            // Capillaries run in the endomysium where three fibres meet (about 1.7 per fibre), red cells in the nearest ones.
            var caps = new List<Vector3>();
            foreach (var c in corners)
            {
                if (c.magnitude > 400f) continue;
                bool dup = false; foreach (var e in caps) if ((new Vector2(e.x, e.y) - c).magnitude < 6f) { dup = true; break; }
                if (dup) continue;
                int touching = 0; foreach (var s in sites) if ((s - c).magnitude < SP * 0.75f) touching++;
                if (touching >= 3 && rnd.Next() < 0.85) caps.Add(V(c.x, c.y, 0));
            }
            // nearest first; equal distances (the six round fibre 0 are all 51.96 um away) by angle, so the order - and with it the
            // "caps" ring, the label and the red cells' capillaries - is the same on every runtime (List.Sort is not stable: Mono,
            // IL2CPP and .NET put tied elements in different orders)
            caps.Sort((p, q) => { int c = Mathf.RoundToInt(p.magnitude * 1000f).CompareTo(Mathf.RoundToInt(q.magnitude * 1000f)); return c != 0 ? c : Ang(p).CompareTo(Ang(q)); });
            float Ang(Vector3 v) { float a = Mathf.Atan2(v.y, v.x); return a < 0f ? a + 2f * Mathf.PI : a; }
            CapCentres.Clear(); CapCentres.AddRange(caps);
            CapillaryCount = caps.Count;
            var capCyl = Make("capillary", b => CellMesh.CylinderZ(b, CapillaryDiameterUm / 2f, LEN, 10, true));
            var cm = new List<Matrix4x4>(); foreach (var c in caps) cm.Add(Matrix4x4.Translate(c));
            var cd = AddInstanced("capillaries", FrameTissue, FadeTissue, capCyl, Hex(0xff7a7a), cm, "caps");
            cd.Transparent = true; cd.Opacity = 0.45f; cd.DepthWrite = false; cd.Radius = LEN * 0.5f + 4f;
            foreach (var c in caps) if (c.magnitude < 75f && NearCaps.Count < 6) NearCaps.Add(c);
            // 7.7 um disc (BioNumbers 108239), about 2.3 um thick
            RbcMesh = Make("red blood cell", b => CellMesh.Sphere(b, Vector3.zero, V(RbcDiameterUm / 2f, RbcDiameterUm / 2f, RbcDiameterUm / 2f * 0.3f), 14, 8));
            var rm = new List<Matrix4x4>(); for (int i = 0; i < NearCaps.Count * RbcPerCapillary; i++) rm.Add(Matrix4x4.identity);
            RbcDraw = AddInstanced("red blood cells", FrameTissue, FadeTissue, RbcMesh, Hex(0xd01c24), rm, "caps");
            RbcDraw.Radius = 4f; RbcDraw.Moves = true;
            AddLabel("muscle fibre = one cell (Ø about 84 µm)", FrameTissue, FadeTissue, V(0, FR + 25, 300));
            AddLabel("capillary + red blood cells", FrameTissue, FadeTissue, V(NearCaps.Count > 0 ? NearCaps[0].x : 0, (NearCaps.Count > 0 ? NearCaps[0].y : 0) + 14, 520));
            AddLabel("fascicle (wrapped in perimysium)", FrameTissue, FadeTissue, V(0, 470, -200));
            Halos["section"] = new Halo { Frame = FrameTissue, Fade = FadeTissue, Pos = V(0, 0, LEN / 2), R = 2500f };
            Halos["fascicle"] = new Halo { Frame = FrameTissue, Fade = FadeTissue, Pos = V(0, 0, LEN / 2), R = 440f };
            Halos["fibre0"] = new Halo { Frame = FrameTissue, Fade = FadeTissue, Pos = V(0, 0, LEN / 2), R = 46f };
            Halos["caps"] = new Halo { Frame = FrameTissue, Fade = FadeTissue, Pos = caps.Count > 0 ? V(caps[0].x, caps[0].y, LEN / 2) : V(0, 0, LEN / 2), R = 7f };
        }
        public Mesh SectionMesh;
        /// <summary>-cellKrebsOneRing: the neighbouring fascicles' fibres as one mesh, as until 0.2.63 (the before pictures and counts).</summary>
        public static bool KrebsOneRing;

        /// <summary>Red cells move along their capillaries at about real speed (the only clock at this level).</summary>
        public void MoveRedCells(float clock)
        {
            int j = 0;
            for (int i = 0; i < NearCaps.Count; i++)
                for (int k = 0; k < RbcPerCapillary; k++)
                {
                    float z = Mathf.Repeat(i * 37f + k * LEN / RbcPerCapillary + clock * 250f, LEN) - LEN / 2;
                    var q = Quaternion.AngleAxis(k * Mathf.Rad2Deg, Vector3.forward) * Quaternion.AngleAxis(1.2f * Mathf.Rad2Deg, Vector3.right);
                    RbcDraw.Local[j++] = Matrix4x4.TRS(V(NearCaps[i].x, NearCaps[i].y, z), q, V(0.75f, 0.75f, 1f));
                }
        }

        void BuildCell()
        {
            // Myofibrils under the sarcolemma (the fibre surface at radius FR, toward +y), striped by sarcomeres.
            var myo = new List<Matrix4x4>(); var myoRnd = new CellRng(17);
            for (float y = FR - 12; y < FR - 1.5f; y += MSP * 0.866f)
                for (float x = -CW; x <= CW; x += MSP)
                {
                    float xx = x + ((Mathf.FloorToInt(y / (MSP * 0.866f) + 0.5f) & 1) * MSP / 2);
                    // packed, but not on a perfect grid and not all the same thickness (1-2 um in the literature): each is moved a
                    // little and 0.9-1.15 um across. Along the fibre they stay in register - the banding the micrograph shows.
                    if (Mathf.Sqrt(xx * xx + y * y) < FR - 1.5f)
                    {
                        float jx = (myoRnd.F() - 0.5f) * 0.22f, jy = (myoRnd.F() - 0.5f) * 0.22f, sc = 1f + myoRnd.F() * 0.15f, sc2 = 1f + myoRnd.F() * 0.15f;
                        myo.Add(Matrix4x4.TRS(V(xx + jx, Mathf.Min(y + jy, FR - 1.6f - MFR), 0), Quaternion.AngleAxis(myoRnd.F() * 180f, Vector3.forward), V(sc, sc2, 1f)));
                    }
                }
            MyofibrilCount = myo.Count;
            // one sarcomere: Z | I | A (H zone) | I | Z
            var band = new Texture2D(4, 100, TextureFormat.RGBA32, true) { name = "Cellular sarcomere", wrapMode = TextureWrapMode.Repeat };
            var bp = new Color32[400];
            for (int y = 0; y < 100; y++)
            {
                Color32 c = Hex(0xf2c9c9);
                if (y >= 18 && y < 82) c = Hex(0xa5404b);
                if (y >= 45 && y < 55) c = Hex(0xc4646d);
                if (y < 2 || y >= 98) c = Hex(0x3d1418);
                for (int x = 0; x < 4; x++) bp[y * 4 + x] = c;
            }
            band.SetPixels32(bp); band.Apply(true, true);
            MyoMesh = Make("myofibril", b => { CellMesh.CylinderZ(b, MFR, 2 * CL, 12, false); for (int i = 0; i < b.UV.Count; i++) b.UV[i] = new Vector2(b.UV[i].x, b.UV[i].y * 2 * CL / SARC); });
            if (MyoWhole)
            {
                var md = AddInstanced("myofibrils", FrameCell, FadeCell, MyoMesh, Color.white, myo, "myo");
                md.Tex = band; md.Radius = CL + 1f;
            }
            else
            {
                // The same tubes, drawn one sarcomere at a time (0.2.62). Until 0.2.61 the block was ONE mesh of whole tubes: near
                // the fibre every pixel of the box had some 26 walls behind the one that is seen, each rasterised twice (depth
                // first, then colour) under 4x multisampling - the headset's 24 ms GPU at "inside the fibre" (owner, 25 Nov).
                // Pieces can be left out where the packed lattice hides them (Draw.Lattice, CellLatticeNeeded): the picture
                // is the same, the walls nobody sees are not sent.
                int nFull = Mathf.FloorToInt(2 * CL / SARC + 1e-4f); float rest = 2 * CL - nFull * SARC;
                var segMeshMyo = Make("myofibril sarcomere", b => CellMesh.CylinderZ(b, MFR, SARC, 12, true));
                var segsMyo = new List<Matrix4x4>(myo.Count * nFull);
                foreach (var t in myo) for (int k = 0; k < nFull; k++) segsMyo.Add(t * Matrix4x4.Translate(V(0, 0, -CL + (k + 0.5f) * SARC)));
                var md = AddInstanced("myofibrils", FrameCell, FadeCell, segMeshMyo, Color.white, segsMyo, "myo");
                md.Tex = band; md.Radius = Mathf.Sqrt(SARC * SARC / 4 + MFR * MFR * 1.33f) + 0.02f; md.NoMerge = true; md.NoPre = true;
                md.PreMergeLocal = myo.ToArray(); md.PreMergeMesh = MyoMesh; md.PreMergeCount = myo.Count;   // (the framing measures whole myofibrils, as before)
                // (the block's bounds lie ON the outermost rods' axes, not round them: a line just inside is already among rods)
                Lattice Lat(float half, int per) => new Lattice { X = CW, Y0 = FR - 12, Rt = FR - 1.5f - MFR, Z = CL, Half = half, Hide = MyoHideUm, R = MFR * 1.15f, PerRod = per };
                md.Lattice = Lat(SARC / 2, nFull);
                // what is left of each tube, one piece per rod and a lattice of its own: the part sarcomere and the cap at the far
                // end (+z), and the cap at the near end (-z). (Until the vertex shader's hiding, one merged mesh with its own
                // depth-first pass: at "inside the fibre" it rasterised as much as all the sarcomeres together.)
                float ks = 2 * CL / SARC;
                void Cap(CellMesh.B b, float s, float z)
                {
                    var n = new Vector3(0, 0, s); int c = b.Add(new Vector3(0, 0, z), n, new Vector2(0.5f, 0.5f * ks)); int r0 = b.V.Count;
                    for (int i = 0; i <= 12; i++) { float a = 2f * Mathf.PI * i / 12; b.Add(new Vector3(Mathf.Cos(a) * MFR, Mathf.Sin(a) * MFR, z), n, new Vector2(0.5f + 0.5f * Mathf.Cos(a), (0.5f + 0.5f * Mathf.Sin(a)) * ks)); }
                    for (int i = 0; i < 12; i++) { if (s > 0) b.Tri(c, r0 + i, r0 + i + 1); else b.Tri(c, r0 + i + 1, r0 + i); }
                }
                float hr = Mathf.Max(rest, 0.02f) / 2;
                var endMesh = Make("myofibril far end", b =>
                {
                    if (rest > 1e-3f) { CellMesh.CylinderZ(b, MFR, rest, 12, true); for (int i = 0; i < b.UV.Count; i++) b.UV[i] = new Vector2(b.UV[i].x, b.UV[i].y * rest / SARC); }
                    Cap(b, 1, hr);
                });
                var capMesh = Make("myofibril near end", b => Cap(b, -1, 0f));
                var far = new List<Matrix4x4>(myo.Count); var near = new List<Matrix4x4>(myo.Count);
                foreach (var t in myo) { far.Add(t * Matrix4x4.Translate(V(0, 0, CL - hr))); near.Add(t * Matrix4x4.Translate(V(0, 0, -CL))); }
                var me = AddInstanced("myofibrils", FrameCell, FadeCell, endMesh, Color.white, far, "myo");
                me.Tex = band; me.Radius = Mathf.Sqrt(hr * hr + MFR * MFR * 1.33f) + 0.02f; me.NoMerge = true; me.NoPre = true; me.Lattice = Lat(hr, 1);
                var mc = AddInstanced("myofibrils", FrameCell, FadeCell, capMesh, Color.white, near, "myo");
                mc.Tex = band; mc.Radius = MFR * 1.2f + 0.02f; mc.NoMerge = true; mc.NoPre = true; mc.Lattice = Lat(0.02f, 1);
            }

            var mitoBlue = Hex(0x3a8dff);
            var r2 = new CellRng(11); var segs = new List<Matrix4x4>();
            for (float z = -CL + SARC; z < CL; z += SARC)
                foreach (float dz in new[] { -0.55f, 0.55f })
                    for (float y = FR - 11.5f; y < FR - 1.6f; y += MSP * 0.866f * 2)
                        if (r2.Next() < 0.8)
                        {
                            float px = r2.F() * 2 * CW - CW; float len = 1.5f + r2.F() * 3;
                            segs.Add(Matrix4x4.TRS(V(px, y + MSP * 0.43f, z + dz), Quaternion.FromToRotation(Vector3.up, Vector3.right), V(1, len, 1)));   // I-band, across the fibre
                        }
            for (int i = 0; i < 60; i++)
            {
                float px = r2.F() * 2 * CW - CW, py = FR - 11 + r2.F() * 9, pz = r2.F() * 2 * CL - CL; float len = 2 + r2.F() * 5;
                segs.Add(Matrix4x4.TRS(V(px, py, pz), Quaternion.FromToRotation(Vector3.up, Vector3.forward), V(1, len, 1)));   // fibre-parallel
            }
            var segMesh = Make("mitochondrial segment", b => CellMesh.Capsule(b, 0.13f, 1f, 8, 4, 1));
            var net = AddInstanced("mitochondrial network", FrameCell, FadeCell, segMesh, mitoBlue, segs, "imf"); net.Radius = 4f;
            net.Emissive = Hex(0x0c2f66);   // they must stand out between the myofibrils (owner, alpha1: "the striation level hides the mitochondria")

            var nucMesh = Make("nucleus", b => CellMesh.Sphere(b, Vector3.zero, V(3.4f, 1.4f, 7f), 28, 16));
            var nuc = Add("nucleus", FrameCell, FadeCell, nucMesh, Hex(0x8a5cc8), "nucleus");
            nuc.Local[0] = Matrix4x4.Translate(V(4.5f, FR - 2.1f, 0));

            var r3 = new CellRng(21); var ss = new List<Vector3>();
            for (int i = 0; i < 40; i++)
            {
                float px = -3.5f + r3.F() * 13, py = FR - 1.25f + r3.F() * 0.7f, pz = -7 + r3.F() * 14; var p = V(px, py, pz);
                float hx = (p.x - 4.5f) / 3.6f, hz = p.z / 7.2f;
                if (Vector3.Distance(p, MitoAt) > 1 && Mathf.Sqrt(hx * hx + hz * hz) > 1) ss.Add(p);
            }
            ProxyMesh = Make("subsarcolemmal mitochondrion", b => CellMesh.Capsule(b, 0.25f, 0.5f, 12, 6, 2));
            var ssm = new List<Matrix4x4>();
            foreach (var p in ss) { float yaw = r3.F() * 0.8f - 0.4f; float sz = 0.8f + r3.F() * 0.5f; ssm.Add(Matrix4x4.TRS(p, Quaternion.AngleAxis(yaw * Mathf.Rad2Deg, Vector3.up), V(1, 1, sz))); }
            var ssd = AddInstanced("subsarcolemmal mitochondria", FrameCell, FadeCell, ProxyMesh, mitoBlue, ssm, "ssmito"); ssd.Radius = 0.8f; ssd.Emissive = Hex(0x0c2f66);
            var proxy = Add("the mitochondrion we enter", FrameCell, FadeProxy, ProxyMesh, Hex(0x9fe8ff), "ssmito");
            proxy.Local[0] = Matrix4x4.Translate(MitoAt);
            AddLabel("myofibrils (sarcomeres about 2.85 µm)", FrameCell, FadeCell, V(-9, FR - 7, CL + 1));
            AddLabel("nucleus", FrameCell, FadeCell, V(4.5f, FR + 0.6f, 0));
            AddLabel("mitochondria (I-band network)", FrameCell, FadeCell, V(10, FR - 5, CL + 1));
            AddLabel("subsarcolemmal mitochondria", FrameCell, FadeCell, V(-4, FR + 0.5f, 4));
            Halos["ssmito"] = new Halo { Frame = FrameCell, Fade = FadeCell, Pos = MitoAt, R = 0.9f };
            Halos["myo"] = new Halo { Frame = FrameCell, Fade = FadeCell, Pos = V(-6, FR - 6, 0), R = 3f };
            Halos["imf"] = new Halo { Frame = FrameCell, Fade = FadeCell, Pos = V(4, FR - 6, 13), R = 3.5f };
            Halos["nucleus"] = new Halo { Frame = FrameCell, Fade = FadeCell, Pos = V(4.5f, FR - 2.1f, 0), R = 3.6f };
        }

        // ---- the mitochondrion: organic, as in electron micrographs (owner, alpha1 evening: "not fabricated-looking") -------------
        // Sizes are the measured ones (0.5 x 1 um; cristae every 67 nm, 20 nm thick); the SHAPES are irregular the way TEM
        // sections show them - a slightly bent, uneven body; cristae as wavy sheets of uneven reach, each hanging from one side
        // - and are SIMULATED (no open-licence tomogram is used yet; the ASSETS panel says so). Around the slab we enter the two
        // cristae are kept flat, so the matrix box between them keeps its 47 nm.

        /// <summary>How far the mitochondrion's wall is from its axis at an angle and a place along it, as a factor of the radius.</summary>
        static float MitoBump(float ang, float z) =>
            1f + 0.035f * Mathf.Sin(2f * ang + 0.7f + z * 0.004f) + 0.025f * Mathf.Sin(3f * ang - 1.1f - z * 0.007f) + 0.02f * Mathf.Sin(z * 0.011f + 0.4f) + 0.012f * Mathf.Sin(5f * ang + z * 0.02f);
        /// <summary>The body's gentle bend: its axis is not a straight line.</summary>
        static Vector2 MitoBend(float z) => new Vector2(-14f * Mathf.Cos(Mathf.PI * z / 1000f) + 14f, 9f * Mathf.Sin(Mathf.PI * z / 700f));
        /// <summary>1 near the slab we enter (its two cristae stay flat there), 0 away from it.</summary>
        static float SlabFlat(float x, float y, float z)
        {
            if (Mathf.Abs(z) >= 60f) return 0f;
            float d = Mathf.Sqrt((x - 130f) * (x - 130f) + (y + 60f) * (y + 60f)), t = Mathf.Clamp01((d - 95f) / 55f);
            return 1f - t * t * (3f - 2f * t);
        }

        static Mesh OrganicCapsule(string name, float radius, float len, int seg, int rings)
        {
            return Make(name, b =>
            {
                CellMesh.Capsule(b, radius, len, seg, rings, 2);
                for (int i = 0; i < b.V.Count; i++)
                {
                    Vector3 p = b.V[i]; float ang = Mathf.Atan2(p.y, p.x); float f = MitoBump(ang, p.z); float keep = SlabFlat(p.x, p.y, p.z);
                    f = Mathf.Lerp(f, Mathf.Max(f, 1f), keep);   // never thinner than the model radius beside the matrix box
                    Vector2 bend = MitoBend(p.z) * (1f - keep);
                    b.V[i] = new Vector3(p.x * f + bend.x, p.y * f + bend.y, p.z);
                }
            });
        }

        void BuildMito()
        {
            var outerMesh = OrganicCapsule("outer membrane", 250f, 500f, 48, 16); var innerMesh = OrganicCapsule("inner membrane", 232f, 500f, 48, 16);
            outerMesh.RecalculateNormals(); innerMesh.RecalculateNormals();
            var outer = Add("outer membrane", FrameMito, FadeMito, outerMesh, Hex(0x5aa0ff), "outer");
            outer.Transparent = true; outer.Opacity = 0.5f; outer.DepthWrite = false; outer.MitoClip = true; outer.NoCull = true;
            var inner = Add("inner membrane", FrameMito, FadeMito, innerMesh, Hex(0x8fd0ff));
            inner.Transparent = true; inner.Opacity = 0.45f; inner.DepthWrite = false; inner.MitoClip = true; inner.NoCull = true; inner.Context = true;
            var cb = new CellMesh.B(); var edges = new List<Vector3>(); var rc = new CellRng(33);
            const int A = 56, Rn = 5;
            for (int k = -7; k <= 6; k++)
            {
                float z0 = CR / 2 + k * CR, az = Mathf.Abs(z0);
                float rMax = (az < 250 ? 232f : Mathf.Sqrt(Mathf.Max(0, 232f * 232f - (az - 250) * (az - 250)))) - 12;
                if (rMax < 40) continue;
                CristaZ.Add(z0);
                bool atSlab = k == -1 || k == 0;
                // each crista hangs from one side of the inner membrane and stops short of the other, alternately
                float reachLoss = atSlab ? 0.04f : 0.08f + 0.2f * rc.F(), side = (k & 1) == 0 ? 1f : -1f, sideAng = rc.F() * 6.2832f;
                float ph1 = rc.F() * 6.28f, ph2 = rc.F() * 6.28f, ph3 = rc.F() * 6.28f, amp = 6f + 5f * rc.F(), thick = CT + (atSlab ? 0f : (rc.F() - 0.5f) * 5f);
                Vector3 P(int ai, int ri, float sgn)
                {
                    float ang = 2f * Mathf.PI * ai / A, t = (float)ri / Rn;
                    // its outline: the wall's own shape, pulled in on the far side and a little uneven
                    float far = 0.5f + 0.5f * Mathf.Cos(ang - sideAng) * side;                 // 1 on the side it stops short of
                    float edge = rMax * MitoBump(ang, z0) * (1f - reachLoss * far * 2f * (atSlab ? 0.3f : 1f)) * (1f + (atSlab ? 0f : 0.04f * Mathf.Sin(4f * ang + ph3)));
                    float x = Mathf.Cos(ang) * edge * t, y = Mathf.Sin(ang) * edge * t;
                    float wave = amp * (Mathf.Sin(x * 0.021f + ph1) * Mathf.Cos(y * 0.017f + ph2) + 0.5f * Mathf.Sin((x + y) * 0.034f + ph3));
                    float flat = SlabFlat(x, y, z0); Vector2 bend = MitoBend(z0) * (1f - flat);
                    float tr = Mathf.Clamp01((t - 0.82f) / 0.18f), rim = 1f - 0.65f * tr * tr;   // the sheet thins toward its rounded edge
                    return new Vector3(x + bend.x, y + bend.y, z0 + wave * (1f - flat) + sgn * thick * 0.5f * rim);
                }
                foreach (float sgn in new[] { -1f, 1f })
                {
                    int k0 = cb.V.Count;
                    for (int ri = 0; ri <= Rn; ri++) for (int ai = 0; ai <= A; ai++) cb.Add(P(ai, ri, sgn), new Vector3(0, 0, sgn), Vector2.zero);
                    for (int ri = 0; ri < Rn; ri++) for (int ai = 0; ai < A; ai++) { int a0 = k0 + ri * (A + 1) + ai, d0 = a0 + A + 1; cb.Tri(a0, d0, a0 + 1); cb.Tri(a0 + 1, d0, d0 + 1); }
                    for (int ai = 0; ai < A; ai++) { edges.Add(P(ai, Rn, sgn)); edges.Add(P(ai + 1, Rn, sgn)); }
                }
                { int k0 = cb.V.Count;   // the rim joining the two faces
                  for (int ai = 0; ai <= A; ai++) { Vector3 lo = P(ai, Rn, -1f), hi = P(ai, Rn, 1f); var n = new Vector3(lo.x, lo.y, 0).normalized; cb.Add(lo, n, Vector2.zero); cb.Add(hi, n, Vector2.zero); }
                  for (int ai = 0; ai < A; ai++) { int a0 = k0 + 2 * ai; cb.Tri(a0, a0 + 2, a0 + 1); cb.Tri(a0 + 1, a0 + 2, a0 + 3); } }
            }
            var cristaMesh = cb.Build("Cellular cristae"); cristaMesh.RecalculateNormals();
            var cr = Add("cristae", FrameMito, FadeMito, cristaMesh, Hex(0xdde8f2), "cristae");
            cr.Transparent = true; cr.Opacity = 0.3f; cr.DepthWrite = false; cr.MitoClip = true; cr.NoCull = true;
            // (lit sheets one behind another, blended without depth: the picture depends on the order its triangles are drawn in.
            //  0.2.59's spatial chunks re-ordered them - Krebs s8, mean 3.2 of 255 over the box against the unchunked mesh.)
            cr.KeepOrder = true;
            Lines.Add(new LineSet { Frame = FrameMito, Fade = FadeMito, Pts = edges.ToArray(), MitoClip = true, Opacity = 0.8f });

            // Matrix granules (ribosome-sized, generic): SIMULATED, kept out of the slab we enter and clear of the cristae.
            var r4 = new CellRng(4); var gr = new List<Matrix4x4>(); int guard = 0;
            while (gr.Count < 1600 && guard++ < 200000)
            {
                float px = (r4.F() - 0.5f) * 440, py = -r4.F() * 220, pz = (r4.F() - 0.5f) * 960;
                if (px * px + py * py > 205f * 205f || Mathf.Abs(pz) > 470) continue;
                if (px > 70 && px < 190 && py > -120 && py < 0 && Mathf.Abs(pz) < 30) continue;
                float m = ((pz % CR) + CR) % CR;
                if (m > CR / 2 - CT / 2 - 12 && m < CR / 2 + CT / 2 + 12) continue;   // (the sheets wave by up to about 10 nm)
                Vector2 bend = MitoBend(pz) * (1f - SlabFlat(px, py, pz));
                gr.Add(Matrix4x4.Translate(V(px + bend.x, py + bend.y, pz)));
            }
            var g = AddInstanced("matrix granules", FrameMito, FadeMito, Make("granule", b => CellMesh.Ico(b, Vector3.zero, 3.5f, 0, false)), Hex(0xeeeeee), gr);
            g.MitoClip = true; g.Radius = 4f;
            AddLabel("outer membrane", FrameMito, FadeMito, V(0, 270, 300));
            AddLabel("cristae, 67 nm apart", FrameMito, FadeMito, V(-150, 30, -200));
            AddLabel("matrix", FrameMito, FadeMito, V(-80, -150, 120));
            Halos["cristae"] = new Halo { Frame = FrameMito, Fade = FadeMito, Pos = Vector3.zero, R = 300f };
            Halos["outer"] = new Halo { Frame = FrameMito, Fade = FadeMito, Pos = Vector3.zero, R = 330f };
        }

        static Quaternion Rx(float rad) => Quaternion.AngleAxis(rad * Mathf.Rad2Deg, Vector3.right);

        void BuildSlab()
        {
            // The 47 nm gap between two cristae at z = +-23.5 nm, with the two crista membranes as pale slabs with white edges.
            var slabMesh = Make("crista membrane", b => CellMesh.Box(b, Vector3.zero, V(BX[1] - BX[0] + 20, BY[1] - BY[0] + 20, 5)));
            var mm = new List<Matrix4x4>(); var edge = new List<Vector3>();
            foreach (int s in new[] { -1, 1 })
            {
                var c = V((BX[0] + BX[1]) / 2, (BY[0] + BY[1]) / 2, s * MZ); mm.Add(Matrix4x4.Translate(c));
                Vector3 h = V(BX[1] - BX[0] + 20, BY[1] - BY[0] + 20, 5) * 0.5f;
                for (int i = 0; i < 8; i++)
                    for (int bit = 1; bit < 8; bit <<= 1)
                        if ((i & bit) == 0)
                        {
                            Vector3 P(int q) => c + V((q & 1) == 0 ? -h.x : h.x, (q & 2) == 0 ? -h.y : h.y, (q & 4) == 0 ? -h.z : h.z);
                            edge.Add(P(i)); edge.Add(P(i | bit));
                        }
            }
            var md = AddInstanced("crista membranes", FrameMito, FadeSlab, slabMesh, Hex(0xd8e6f2), mm);
            md.Transparent = true; md.Opacity = 0.16f; md.DepthWrite = false; md.NoCull = true;
            Lines.Add(new LineSet { Frame = FrameMito, Fade = FadeSlab, Pts = edge.ToArray(), Opacity = 0.85f });

            var placed = new List<(Vector3 p, float r)>(); var r5 = Rng = new CellRng(9);
            bool Free(Vector3 p, float r) { foreach (var (q, s) in placed) if (Vector3.Distance(q, p) <= r + s) return false; return true; }

            // Respiratory chain in the two membranes (real PDB surfaces, nm): placed by their hydrophobic belt / anchor subunits.
            var wall = new (string k, int col, float x, float y, int s)[]
            {
                ("c1", 0x56b6ff, 100, -40, -1), ("c3", 0xc58cff, 132, -82, -1), ("c4", 0x7ed67e, 150, -38, -1), ("sdh", 0xffb35c, 112, -96, -1),
                ("c1", 0x56b6ff, 140, -90, 1), ("c4", 0x7ed67e, 98, -72, 1), ("sdh", 0xffb35c, 150, -55, 1), ("c3", 0xc58cff, 108, -28, 1),
            };
            var wallDraw = new Dictionary<string, Draw>(); var wallM = new Dictionary<string, List<Matrix4x4>>();
            foreach (var w in wall)
            {
                if (!wallM.TryGetValue(w.k, out var l)) wallM[w.k] = l = new List<Matrix4x4>();
                l.Add(Matrix4x4.TRS(V(w.x, w.y, w.s * MZ), Rx(w.s < 0 ? Mathf.PI / 2 : -Mathf.PI / 2), Vector3.one));
                placed.Add((V(w.x, w.y, w.s * (MZ - 8)), 9));
                if (w.k == "c1") C1Sites.Add(V(w.x, w.y, w.s * (MZ - 14)));
                if (w.k == "sdh") Enzymes.Add(new Enzyme { Key = "sdh", Instance = l.Count - 1, Pos = V(w.x, w.y, w.s * (MZ - 6)) });
            }
            foreach (var kv in wallM)
            {
                int col = 0; foreach (var w in wall) if (w.k == kv.Key) col = w.col;
                var d = kv.Key == "sdh" ? AddInstanced("complex II (PDB " + Proteins["sdh"].Pdb + ")", FrameMito, FadeSlab, Meshes["mol/sdh"], Hex(col), kv.Value, "enz", "sdh")
                                        : AddInstanced(ProteinNames[kv.Key] + " (PDB " + Proteins[kv.Key].Pdb + ")", FrameMito, FadeSlab, Meshes["mol/" + kv.Key], Hex(col), kv.Value, "etc");
                d.Prot = kv.Key; d.Radius = 22f; d.Closed = true; wallDraw[kv.Key] = d;
            }
            { var seen = new Dictionary<string, int>();
              foreach (var w in wall) { seen.TryGetValue(w.k, out int n); seen[w.k] = n + 1; Picks.Add(new Pick { Key = w.k, AtomsKey = w.k, Pos = V(w.x, w.y, w.s * (MZ - 8)), R = 9f, D = wallDraw[w.k], Instance = n }); } }

            // ATP synthase rows at the crista edge: stator fixed, rotor turning about its own axis (membrane.json).
            var st = new List<Matrix4x4>(); var ro = new List<Matrix4x4>();
            foreach (var (x, y, s) in new (float, float, int)[] { (172, -30, -1), (172, -48, -1), (170, -82, 1), (170, -100, 1) })
            {
                var grp = Matrix4x4.TRS(V(x, y, s * MZ), Rx(s < 0 ? Mathf.PI / 2 : -Mathf.PI / 2), Vector3.one);
                st.Add(grp); ro.Add(grp);
                Atp.Add((grp, V(x, y, s * (MZ - 17)))); placed.Add((V(x, y, s * (MZ - 12)), 10));
            }
            StatorDraw = AddInstanced("ATP synthase, stator (PDB 8H9S)", FrameMito, FadeSlab, Meshes["mol/atpase-stator"], Hex(0xff7a7a), st, "atp");
            RotorDraw = AddInstanced("ATP synthase, rotor (PDB 8H9S)", FrameMito, FadeSlab, Meshes["mol/atpase-rotor"], Hex(0xffe066), ro, "atp");
            StatorDraw.Prot = RotorDraw.Prot = "atpase"; StatorDraw.Radius = RotorDraw.Radius = 26f; RotorDraw.Moves = true; StatorDraw.Closed = RotorDraw.Closed = true;
            for (int i = 0; i < Atp.Count; i++) Picks.Add(new Pick { Key = "atpase", AtomsKey = "atpase-stator", AtomsKey2 = "atpase-rotor", Pos = Atp[i].group.MultiplyPoint3x4(V(0, 8, 0)), R = 11f, D = StatorDraw, D2 = RotorDraw, Instance = i });

            // The Krebs-cycle enzymes: three copies each, at random, non-overlapping places (SIMULATED positions, OBSERVED shapes).
            // Their GLBs are in angstrom, so each is drawn at 0.1.
            foreach (string k in Order)
            {
                if (k == "sdh") continue;
                var ms = new List<Matrix4x4>();
                for (int c = 0; c < 3; c++)
                {
                    Vector3 p; int tries = 0;
                    do { float px = BX[0] + 6 + r5.F() * (BX[1] - BX[0] - 12), py = BY[0] + 6 + r5.F() * (BY[1] - BY[0] - 12), pz = (r5.F() - 0.5f) * 2 * (GZ - 7); p = V(px, py, pz); }
                    while (!Free(p, 6.5f) && ++tries < 400);
                    placed.Add((p, 6));
                    float ex = r5.F() * 6, ey = r5.F() * 6, ez = r5.F() * 6;
                    var q = Quaternion.AngleAxis(ex * Mathf.Rad2Deg, Vector3.right) * Quaternion.AngleAxis(ey * Mathf.Rad2Deg, Vector3.up) * Quaternion.AngleAxis(ez * Mathf.Rad2Deg, Vector3.forward);
                    ms.Add(Matrix4x4.TRS(p, q, Vector3.one * 0.1f));
                    Enzymes.Add(new Enzyme { Key = k, Instance = c, Pos = p });
                }
                var d = AddInstanced(Enz[k].name + " (PDB " + Proteins[k].Pdb + ")", FrameMito, FadeSlab, Meshes["mol/" + k], Hex(Enz[k].colour), ms, "enz", k);
                d.Prot = k; d.Radius = 8f; d.Closed = true;   // (the mesh is in angstrom and drawn at 0.1: 8 nm in the level's units)
                for (int c = 0; c < 3; c++) Picks.Add(new Pick { Key = k, AtomsKey = k, Pos = ms[c].GetColumn(3), R = 6f, D = d, Instance = c });
            }
            // Grey = other matrix proteins: generic blobs, not identified (PLACEHOLDER, labelled as such).
            var crowd = new List<Matrix4x4>();
            for (int i = 0; i < 400 && crowd.Count < 50; i++)
            {
                float px = BX[0] + r5.F() * (BX[1] - BX[0]), py = BY[0] + r5.F() * (BY[1] - BY[0]), pz = (r5.F() - 0.5f) * 2 * (GZ - 4); var p = V(px, py, pz);
                float r = 2.5f + r5.F() * 2;
                if (Free(p, r + 0.5f)) { placed.Add((p, r)); crowd.Add(Matrix4x4.TRS(p, Quaternion.identity, V(r, r * 0.85f, r))); }
            }
            var cd = AddInstanced("other matrix proteins (generic)", FrameMito, FadeSlab, Make("crowder", b => CellMesh.Ico(b, Vector3.zero, 1f, 1, true)), Hex(0x9aa2ad), crowd);
            cd.Transparent = true; cd.Opacity = 0.75f; cd.Radius = 5f;
            AddLabel("crista membrane", FrameMito, FadeSlab, V(130, -5, -MZ));
            AddLabel("crista membrane", FrameMito, FadeSlab, V(130, -5, MZ));
            AddLabel("ATP synthase (crista edge)", FrameMito, FadeSlab, V(172, -2, -MZ + 4));
            AddLabel("complex I", FrameMito, FadeSlab, V(100, -40, -MZ + 22));
            AddLabel("grey = other matrix proteins", FrameMito, FadeSlab, V(95, -118, 0));
            BuildMolecules();
            Vector3 EnzPos(string k) { foreach (var e in Enzymes) if (e.Key == k) return e.Pos; return Vector3.zero; }
            Halos["enz"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = V(130, -60, 0), R = 52f };
            Halos["cs"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = EnzPos("cs"), R = 6.5f };
            Halos["mdh"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = EnzPos("mdh"), R = 6.5f };
            Halos["mets"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = V(130, -60, 0), R = 40f };
            Halos["etc"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = V(100, -40, -MZ + 6), R = 13f };
            Halos["sdh"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = V(112, -96, -MZ + 4), R = 7f };
            Halos["atp"] = new Halo { Frame = FrameMito, Fade = FadeSlab, Pos = V(172, -30, -MZ + 10), R = 13f };
        }

        /// <summary>The rotors turn about their own axis: 100 turns per second of real time, at the film's time scale.</summary>
        public float RotorAngle;
        public void TurnRotors()
        {
            var spin = Matrix4x4.Translate(V(RotorAxis.x, 0, RotorAxis.y)) * Matrix4x4.Rotate(Quaternion.AngleAxis(RotorAngle * Mathf.Rad2Deg, Vector3.up)) * Matrix4x4.Translate(V(-RotorAxis.x, 0, -RotorAxis.y));
            for (int i = 0; i < Atp.Count; i++) RotorDraw.Local[i] = Atp[i].group * spin;
        }

        // ---- camera: one continuous log-scale path --------------------------------------------------------------------
        public CellV3 BodyTarget = new CellV3(0, 0.95, 0);
        public static readonly CellV3 Front = new CellV3(0.05, 0.08, 1).Normalized;
        public static readonly CellV3 ExploreDir = new CellV3(-0.5, 0.32, 0.8).Normalized;   // one oblique view (front, lateral, slightly above) that shows every level

        CellV3 W(int frame, float x, float y, float z) => Frames[frame].Point(new CellV3(x, y, z));
        CellV3 TD(double x, double y, double z) => Frames[FrameTissue].Dir(new CellV3(x, y, z)).Normalized;

        void BuildCamera()
        {
            var body = BodyTarget; var vl = VLc;
            var fibreTop = W(FrameTissue, 0, FR * 0.5f, LEN / 2); var fasc = W(FrameTissue, 0, 0, LEN / 2);
            var mito = W(FrameCell, MitoAt.x, MitoAt.y, MitoAt.z); var mfib = W(FrameCell, 4, FR - 6, 13);
            var slab = W(FrameMito, 130, -60, 0); var c1 = W(FrameMito, 118, -50, 0); var atp = W(FrameMito, 170, -40, -10); var sdeep = W(FrameMito, 125, -60, 4);
            var dirz = (TD(0, 1, 0.5) + new CellV3(0, 0.15, 0)).Normalized;   // tissue: from the skin side, slightly along the fibres
            void K(string id, CellV3 t, double d, CellV3 dir) => Keys[id] = new Key { T = t, D = d, Dir = dir };
            // The first and last sentences speak of the whole body: that is the app's own body, standing in the room. The cube
            // starts (and ends) on the right thigh at about life size, where the web film starts on its own whole-body model.
            K("s1", body, 2.7, Front); K("s2", vl, 0.62, new CellV3(-0.75, 0.1, 0.65).Normalized);
            K("s3", fasc, 3.4e-3, TD(0.25, 0.6, 1)); K("s4", fibreTop, 3.4e-4, TD(0.35, 0.55, 1));
            K("s5", mito, 2.6e-5, dirz); K("s6", mfib, 1.6e-5, TD(0.5, 0.7, 1));
            K("s7", mito, 1.5e-6, dirz);   // (the web film: 1.7e-6; owner, alpha1: the mitochondrion should fill the view)
            K("s8", slab, 2.4e-7, TD(0.2, 1, 0.04)); K("s9", sdeep, 1.25e-7, TD(0.2, 1, 0.04));
            K("s10", sdeep, 1.4e-7, TD(-0.35, 1, 0.05)); K("s11", slab, 1.9e-7, TD(0.1, 1, 0.03));
            K("s12", slab, 2.1e-7, TD(0.45, 1, 0.08)); K("s13", slab, 3.2e-7, TD(0.2, 1, 0.1));
            K("s14", c1, 1.1e-7, TD(-0.2, 1, 0.12)); K("s15", atp, 7e-8, TD(-0.7, 1, 0.1)); K("s16", body, 2.7, Front);
            void F(string id, params (string, int)[] f) => Focus[id] = f;
            F("s2", ("vl", 3)); F("s3", ("section", 1), ("fascicle", 3)); F("s4", ("fibre0", 3), ("caps", 2)); F("s5", ("myo", 1), ("nucleus", 1), ("ssmito", 3));
            F("s6", ("imf", 3)); F("s7", ("ssmito", 2), ("cristae", 3), ("outer", 1)); F("s8", ("enz", 3)); F("s9", ("mets", 3)); F("s10", ("cs", 3));
            F("s11", ("mets", 2), ("enz", 1)); F("s12", ("cs", 3), ("mdh", 3)); F("s13", ("mets", 2)); F("s14", ("etc", 3)); F("s15", ("atp", 3)); F("s16", ("myo", 2), ("vl", 2));
        }

        /// <summary>What each highlight is: a short text next to its bubble (DESIGN 0.595: every highlight says what it is).</summary>
        public static readonly Dictionary<string, string> FocusText = new Dictionary<string, string>
        {
            { "vl", "in focus: right vastus lateralis" }, { "section", "in focus: cut through the muscle, every fibre" }, { "fascicle", "in focus: one fascicle (a bundle of fibres)" },
            { "fibre0", "in focus: one muscle fibre = one cell" }, { "caps", "in focus: capillary with red blood cells" }, { "ssmito", "in focus: mitochondria under the cell membrane" },
            { "myo", "in focus: myofibrils" }, { "imf", "in focus: mitochondrial network between myofibrils" }, { "nucleus", "in focus: nucleus" }, { "cristae", "in focus: cristae (folded inner membrane)" },
            { "outer", "in focus: outer membrane" }, { "enz", "in focus: the eight Krebs-cycle enzymes" }, { "cs", "in focus: citrate synthase" }, { "mdh", "in focus: malate dehydrogenase" },
            { "mets", "in focus: the small molecules (intermediates)" }, { "etc", "in focus: complex I takes electrons from NADH" }, { "sdh", "in focus: complex II (succinate dehydrogenase)" }, { "atp", "in focus: ATP synthase" },
        };
        /// <summary>The film's chapters (the sentence each starts at): the taller marks on the time slider.</summary>
        public static readonly string[] Chapters = { "s1", "s2", "s3", "s4", "s5", "s7", "s8", "s9", "s11", "s14", "s16" };

        /// <summary>The simulation's time scale during a sentence: microseconds while diffusion is explained, else milliseconds.</summary>
        public static bool MicrosecondsIn(string segId) => segId == "s9" || segId == "s10";

        public int SegAt(float t)
        {
            for (int i = 0; i < Segs.Length; i++) if (t >= Segs[i].Start && t < Segs[i].Start + Segs[i].Dur) return i;
            return t >= Total ? Segs.Length - 1 : 0;
        }

        public static string Say(string s) => s.Replace("N A D H", "NADH").Replace("N A D", "NAD<sup>+</sup>").Replace("A T P", "ATP");

        static readonly (double k, string s)[] s_Units = { (1, "m"), (1e-2, "cm"), (1e-3, "mm"), (1e-6, "µm"), (1e-9, "nm") };
        public static string UnitStr(double m, int digits = 2)
        {
            foreach (var (k, s) in s_Units) if (m >= k * 0.999) return Sig(m / k, digits) + " " + s;
            return Sig(m / 1e-9, digits) + " nm";
        }
        /// <summary>Three significant digits: the audit's measured values.</summary>
        public static string UnitStr3(double m) => UnitStr(m, 3);
        static string Sig(double v, int digits)
        {
            if (v <= 0) return "0";
            double e = Math.Floor(Math.Log10(v)); double f = Math.Pow(10, e - (digits - 1));
            double r = Math.Round(v / f, MidpointRounding.AwayFromZero) * f;
            return r.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }
        /// <summary>A round value (1, 2 or 5 times a power of ten) not above m: the scale bar of a figure in a paper.</summary>
        public static double Nice(double m) { double e = Math.Floor(Math.Log10(m)), b = m / Math.Pow(10, e); return (b >= 5 ? 5 : b >= 2 ? 2 : 1) * Math.Pow(10, e); }
        public static string Clock(float t) => $"{(int)(t / 60)}:{(int)(t % 60):00}";
    }
}
