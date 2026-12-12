using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    /// <summary>One anatomical structure as described by the z-anatomy manifest.</summary>
    [Serializable]
    public class StructureEntry
    {
        public string system;       // "1: Skeletal system"
        public string name;         // "Parietal bone.r"
        public string file;         // "01-skeletal-system/0001-parietal-bone-r.glb"
        public int source_faces;
        public int bytes;

        /// <summary>
        /// Atlas centroid in body space. Combined-tier only; the per-file
        /// loader leaves this unset and RegionKey falls back to the AABB.
        /// </summary>
        [NonSerialized] public Vector3 AtlasCentroid;
        [NonSerialized] public bool HasAtlasCentroid;
    }

    [Serializable]
    public class AnatomyManifest
    {
        public int version;
        public string tier;
        public StructureEntry[] objects;
    }

    /// <summary>
    /// A whole anatomical system baked into one renderable mesh.
    ///
    /// The combine is the entire point. The manifest holds 2,904 separate structures
    /// totalling 3.65 M faces; drawn as 2,904 renderers that is ~2,904 draw calls
    /// against a Quest budget of roughly 100-200 for a comfortable 72-90 Hz, and no
    /// amount of mesh simplification fixes a draw-call wall. Combining per system
    /// gives nine draw calls instead.
    ///
    /// Per-structure identity survives the combine because it moves into the vertex
    /// data: every vertex carries its structure's index in UV1.x, and the shader
    /// compares that against a highlight id. So colouring, hover and isolation all
    /// still work per structure without a GameObject per structure.
    /// </summary>
    public class SystemMesh
    {
        public bool RegionCropped;
        public int RegionCapFaces;
        public string SystemName;
        public int SystemIndex;
        public Mesh Mesh;

        /// <summary>Structure index per triangle, for resolving a raycast hit.</summary>
        public int[] TriangleToStructure;

        /// <summary>Structures in this system, indexed by the id baked into UV1.x.</summary>
        public readonly List<StructureEntry> Structures = new List<StructureEntry>();

        /// <summary>
        /// Local-space bounds per structure, parallel to <see cref="Structures"/>.
        /// Needed for the density mode: triangles alone say nothing without the volume
        /// they occupy.
        /// </summary>
        public readonly List<Bounds> StructureBounds = new List<Bounds>();

        /// <summary>Triangles per cubic metre. Zero-volume structures report 0.</summary>
        public float DensityOf(int structureId)
        {
            if (structureId < 0 || structureId >= StructureBounds.Count) return 0f;

            var size = StructureBounds[structureId].size;
            float volume = Mathf.Max(size.x * size.y * size.z, 1e-9f);
            return Structures[structureId].source_faces / volume;
        }

        public int FaceCount => TriangleToStructure?.Length ?? 0;

        /// <summary>Structures the manifest promised for this system.</summary>
        public int Expected;

        /// <summary>How many of them did not load. Nonzero is a partial body.</summary>
        public int Failed;

        /// <summary>
        /// Why the first one failed, in words. Carried on the mesh rather than only
        /// logged: there is no console in a headset, so the only place this can be read
        /// on device is a panel, and a panel needs the string.
        /// </summary>
        public string FirstError;

        public StructureEntry StructureAtTriangle(int triangleIndex)
        {
            if (TriangleToStructure == null ||
                triangleIndex < 0 || triangleIndex >= TriangleToStructure.Length)
                return null;

            int id = TriangleToStructure[triangleIndex];
            return id >= 0 && id < Structures.Count ? Structures[id] : null;
        }
    }

    /// <summary>
    /// Maps the loaded structures onto functional systems.
    ///
    /// The nine folders the data ships in are not functional systems. They are how
    /// z-anatomy organises its files: skeletal, muscular insertions, joints, muscular,
    /// cardiovascular, lymphoid, nervous and sense organs, visceral, regions. Asking for
    /// "the respiratory system" cuts across several of them at once - the lungs and
    /// trachea are in visceral, the diaphragm and the intercostals are in muscular, the
    /// ribs that move are in skeletal - so no amount of toggling source folders will ever
    /// isolate it.
    ///
    /// This is a name-based classifier and it is therefore approximate. Two things keep
    /// it honest rather than magic:
    ///
    ///   - it does not guess where it does not need to. Four of the nine folders ARE
    ///     their functional system: bones, insertions and joints are musculoskeletal by
    ///     definition, cardiovascular is circulatory, lymphoid is lymphatic. Those are
    ///     mapped by source with no name matching at all, which is why coverage is high
    ///     without any single rule having to be clever;
    ///
    ///   - where it does guess, the keyword pass is gated to the folders that actually
    ///     need splitting. Run ungated, "nasal" claims the nasal bone for respiration and
    ///     "temporal" claims the temporal bone for the nervous system - a classifier that
    ///     scores well on the visceral folder by quietly corrupting the skeleton. Every
    ///     rule below states the folder it applies to.
    ///
    /// Rules are ordered and the first match wins, because ordering is the disambiguation
    /// mechanism: "adrenal" contains "renal", so endocrine has to be asked before urinary
    /// or every adrenal gland lands in the urinary system. To correct a misclassification,
    /// move or edit one line in <see cref="Rules"/> - and <see cref="Explain"/> will tell
    /// you which line is responsible for any given structure.
    /// </summary>
    public static class AnatomyFunction
    {
        public const int Musculoskeletal = 0;
        public const int Circulatory = 1;
        public const int Respiratory = 2;
        public const int Digestive = 3;
        public const int Nervous = 4;
        public const int Sensory = 5;
        public const int Urinary = 6;
        public const int Reproductive = 7;
        public const int Endocrine = 8;
        public const int Lymphatic = 9;
        public const int Integumentary = 10;
        public const int Regions = 11;
        public const int Unclassified = 12;

        public const int Count = 13;

        // ASCII, and short: these go on wrist chips about sixteen characters wide.
        static readonly string[] s_Names =
        {
            "Musculoskel.", "Circulatory", "Respiratory", "Digestive", "Nervous",
            "Sensory", "Urinary", "Reproductive", "Endocrine", "Lymphatic",
            "Integument.", "Regions", "Unclassified",
        };

        public static string NameOf(int functional) =>
            functional >= 0 && functional < s_Names.Length ? s_Names[functional] : "Unclassified";

        /// <summary>
        /// One rule: within source folder <see cref="Source"/>, a structure whose name
        /// contains any of <see cref="Keywords"/> belongs to <see cref="Functional"/>.
        /// Source 0 means "any folder".
        /// </summary>
        public readonly struct Rule
        {
            public readonly int Source;
            public readonly int Functional;
            public readonly string[] Keywords;

            public Rule(int source, int functional, params string[] keywords)
            {
                Source = source; Functional = functional; Keywords = keywords;
            }
        }

        /// <summary>
        /// The whole mapping, in evaluation order. Public so it can be dumped, diffed and
        /// argued with rather than taken on trust.
        /// </summary>
        public static readonly Rule[] Rules =
        {
            // --- folder 4, muscular: the hand-curated crossovers -------------------
            //
            // Deliberately short. These are the muscles whose function is unambiguously
            // not locomotion, and every one of them is here because it was named, not
            // because a pattern caught it. Accessory muscles of respiration - scalenes,
            // sternocleidomastoid - are contested and are left musculoskeletal.
            new Rule(4, Respiratory, "diaphragm", "intercostal", "laryng"),
            new Rule(4, Digestive, "pharyng", "glossus", "masseter", "pterygoid", "temporalis"),

            // --- folder 7, nervous and sense organs --------------------------------
            //
            // The folder holds both, so the sense organs are named out and everything
            // left over is nervous tissue. That default is the right way round: a folder
            // called "nervous system" is mostly nerves.
            new Rule(7, Sensory,
                     "eye", "ocul", "retina", "cornea", "iris", "sclera", "choroid",
                     "conjunctiv", "lacrim", "eyelid", "palpebr", "vitreous", "ciliary",
                     "ear", "tympan", "cochlea", "vestibul", "labyrinth", "malleus",
                     "incus", "stapes", "auricle", "olfact", "gustat", "taste"),

            // --- folder 8, visceral: where the real splitting happens ---------------
            //
            // Endocrine first: "adrenal" and "suprarenal" both contain "renal", so asking
            // urinary first puts every adrenal gland in the wrong system.
            new Rule(8, Endocrine,
                     "thyroid", "parathyroid", "pituitar", "hypophys", "adrenal",
                     "suprarenal", "pineal", "islet"),
            new Rule(8, Respiratory,
                     "lung", "trachea", "bronch", "pleur", "laryn", "alveol",
                     "nasal", "nostril", "nasopharyn", "paranasal", "epiglott"),
            new Rule(8, Urinary,
                     "kidney", "renal", "ureter", "bladder", "urethra", "urinar", "nephr"),
            new Rule(8, Reproductive,
                     "ovar", "uter", "vagin", "testis", "testicul", "epididym", "prostate",
                     "penis", "scrot", "seminal", "deferens", "fallopian", "salping",
                     "clitor", "mammary", "breast", "placenta", "ejaculatory"),
            new Rule(8, Lymphatic, "spleen", "lymph", "tonsil", "thymus"),
            new Rule(8, Digestive,
                     "stomach", "gaster", "gastric", "intestin", "duoden", "jejun",
                     "ileum", "ileal", "colon", "caec", "cec", "rect", "anal", "anus",
                     "liver", "hepat", "pancrea", "gallbladder", "bile", "biliar",
                     "esophag", "oesophag", "tongue", "lingual", "tooth", "teeth",
                     "dent", "salivar", "parotid", "mandibular gland", "sublingual",
                     "appendix", "periton", "omentum", "mesenter", "pharyn", "palate",
                     "uvula", "lip", "cheek", "oral", "gingiva", "taenia", "meso-appendix"),

            // --- folder 9, regions --------------------------------------------------
            new Rule(9, Integumentary, "skin", "nail", "hair", "epidermis", "dermis"),
        };

        /// <summary>
        /// The source folder's leading number, or 0 if the name does not carry one.
        /// The manifest writes these as "8: Visceral systems".
        /// </summary>
        public static int SourceIndex(string system)
        {
            if (string.IsNullOrEmpty(system)) return 0;
            return system[0] >= '1' && system[0] <= '9' ? system[0] - '0' : 0;
        }

        /// <summary>
        /// Where a folder lands when no rule fires. Four of these are exact - the folder
        /// is the functional system - and the rest are honest defaults.
        /// </summary>
        static int DefaultFor(int source) => source switch
        {
            1 => Musculoskeletal,   // exact: bones
            2 => Musculoskeletal,   // exact: muscle attachment sites on bone
            3 => Musculoskeletal,   // exact: joints
            4 => Musculoskeletal,   // exact once the crossovers above are taken out
            5 => Circulatory,       // exact: heart and vessels
            6 => Lymphatic,         // exact: lymphoid organs
            7 => Nervous,           // whatever is not a sense organ
            9 => Regions,           // topographic, not functional - see the report

            // Folder 8 is the only one with no defensible default. A visceral structure
            // that matched none of the rules above is genuinely unclassified, and saying
            // so is the point: it is the number that says whether this feature works.
            _ => Unclassified,
        };

        public static int Classify(string name, string system) => Classify(name, system, out _);

        /// <summary>
        /// Classify, and report which rule did it. Index -1 means the folder default.
        /// This is what makes the table auditable instead of a black box.
        /// </summary>
        public static int Classify(string name, string system, out int ruleIndex)
        {
            ruleIndex = -1;

            int source = SourceIndex(system);
            if (string.IsNullOrEmpty(name)) return DefaultFor(source);

            string lower = name.ToLowerInvariant();

            for (int r = 0; r < Rules.Length; r++)
            {
                var rule = Rules[r];
                if (rule.Source != 0 && rule.Source != source) continue;

                foreach (var key in rule.Keywords)
                    if (lower.Contains(key)) { ruleIndex = r; return rule.Functional; }
            }

            return DefaultFor(source);
        }

        /// <summary>One line saying how a structure was classified and why.</summary>
        public static string Explain(StructureEntry e)
        {
            int f = Classify(e.name, e.system, out int rule);
            return Ascii($"{e.name} -> {NameOf(f)} " +
                         (rule < 0 ? $"(default for folder {SourceIndex(e.system)})"
                                   : $"(rule {rule})"), 120);
        }

        static string Ascii(string s, int max) => AnatomyLibrary.Ascii(s, max);

        /// <summary>Functional system per structure, parallel to the system's structure list.</summary>
        public static int[] ClassifySystem(SystemMesh sys)
        {
            int n = Mathf.Max(sys?.Structures.Count ?? 0, 1);
            var map = new int[n];
            for (int i = 0; i < n; i++) map[i] = Unclassified;

            if (sys == null) return map;

            for (int i = 0; i < sys.Structures.Count; i++)
            {
                var e = sys.Structures[i];
                map[i] = Classify(e.name, e.system);
            }
            return map;
        }
    }

    /// <summary>How the body is coloured. Cycled from the wrist menu.</summary>
    public enum ColorMode
    {
        /// <summary>System hue, varied per structure. Reads as anatomy.</summary>
        Anatomical,
        /// <summary>Anatomical colours, fully opaque. Same hues as Anatomical.</summary>
        Solid,
        /// <summary>Maximum separation between neighbours. Reads as a diagram.</summary>
        Vibrant,
        /// <summary>Mesh density as a heatmap — where the detail actually is.</summary>
        Density,
    }

    /// <summary>
    /// Colour ramps for the structure palette.
    ///
    /// Colour lives in a per-structure texture rather than in vertex colours so a mode
    /// change is a few-hundred-texel upload instead of rewriting millions of vertices.
    /// </summary>
    public static class AnatomyPalette
    {
        // The golden ratio conjugate. Stepping hue by this per index gives the largest
        // minimum gap between successive hues of any constant step — no two structures
        // near each other in the list can land on a similar colour, which random
        // jitter cannot promise. Anatomically adjacent parts are usually adjacent in
        // the manifest too, so sequence separation buys spatial separation.
        const float GoldenStep = 0.6180339887f;

        public static Color Vibrant(int indexInSystem, int systemIndex)
        {
            // Offset per system so two systems do not start on the same hue.
            float h = Mathf.Repeat(indexInSystem * GoldenStep + systemIndex * 0.137f, 1f);

            // Alternate value slightly so even a hue collision at distance still
            // separates by brightness.
            float v = (indexInSystem & 1) == 0 ? 1.0f : 0.82f;
            return Color.HSVToRGB(h, 0.85f, v);
        }

        /// <summary>
        /// Triangles per unit volume, mapped blue → cyan → green → yellow → red.
        ///
        /// Density is the honest way to see where a scan spent its detail: a dense
        /// structure is either genuinely intricate or over-tessellated, and both are
        /// worth seeing. Log scale because the range spans four orders of magnitude
        /// and a linear ramp would show one red speck and an otherwise blue body.
        /// </summary>
        public static Color Density(float trianglesPerCubicMetre, float logMin, float logMax)
        {
            float t = 0f;
            if (trianglesPerCubicMetre > 0f && logMax > logMin)
            {
                float l = Mathf.Log10(trianglesPerCubicMetre);
                t = Mathf.Clamp01((l - logMin) / (logMax - logMin));
            }

            // Five-stop ramp. Perceptually ordered, so "hotter" always means denser.
            if (t < 0.25f) return Color.Lerp(new Color(0.10f, 0.20f, 0.85f),
                                             new Color(0.10f, 0.85f, 0.90f), t / 0.25f);
            if (t < 0.50f) return Color.Lerp(new Color(0.10f, 0.85f, 0.90f),
                                             new Color(0.25f, 0.90f, 0.30f), (t - 0.25f) / 0.25f);
            if (t < 0.75f) return Color.Lerp(new Color(0.25f, 0.90f, 0.30f),
                                             new Color(0.98f, 0.85f, 0.20f), (t - 0.50f) / 0.25f);
            return Color.Lerp(new Color(0.98f, 0.85f, 0.20f),
                              new Color(1.00f, 0.20f, 0.15f), (t - 0.75f) / 0.25f);
        }
    }

    /// <summary>
    /// Where one system's import has got to. Reported per file so a display can show
    /// which of the nine systems is loading and how far in it is — a bare spinner over
    /// a set that takes minutes says nothing anyone can act on.
    /// </summary>
    public struct SystemLoad
    {
        public int Done;            // files attempted
        public int Expected;        // files the manifest lists for this system
        public int Failed;
        public string Current;      // structure being imported right now
        public string FirstError;   // why the first failure failed, or null
    }

    /// <summary>
    /// The manifest, or the reason there isn't one. A bare null told the caller the
    /// load had failed and nothing about why, which on device is the difference
    /// between "the assets did not ship" and "the JSON does not match the schema" —
    /// two completely different fixes that look identical from inside the headset.
    /// </summary>
    public struct ManifestLoad
    {
        public AnatomyManifest Manifest;
        public string Error;

        public bool Ok => Manifest != null && Manifest.objects != null &&
                          Manifest.objects.Length > 0;
    }

    /// <summary>
    /// Loads the z-anatomy GLB set out of StreamingAssets and bakes each system into
    /// a single mesh.
    ///
    /// Files are read with UnityWebRequest rather than File IO because on Android
    /// StreamingAssets lives inside the APK's jar, where a path is not a file.
    /// </summary>
    public static class AnatomyLibrary
    {
        public const string Root = "anatomy";

        /// <summary>
        /// Distinct hue per system, so a structure's system is readable before its
        /// label is. Saturation stays moderate: over passthrough, fully saturated
        /// translucent surfaces stack into mud.
        /// </summary>
        public static readonly (string key, Color color)[] SystemPalette =
        {
            ("1:", new Color(0.93f, 0.90f, 0.82f)),   // skeletal — bone
            ("2:", new Color(0.85f, 0.55f, 0.50f)),   // muscular insertions
            ("3:", new Color(0.86f, 0.87f, 0.89f)),   // joints — cartilage
            ("4:", new Color(0.78f, 0.30f, 0.30f)),   // muscular — meat
            ("5:", new Color(0.85f, 0.20f, 0.25f)),   // cardiovascular
            ("6:", new Color(0.55f, 0.75f, 0.45f)),   // lymphoid
            ("7:", new Color(0.95f, 0.85f, 0.45f)),   // nervous
            ("8:", new Color(0.80f, 0.55f, 0.75f)),   // visceral
            ("9:", new Color(0.83f, 0.66f, 0.54f)),   // regions — skin
        };

        public static Color SystemColor(string system)
        {
            foreach (var (key, color) in SystemPalette)
                if (!string.IsNullOrEmpty(system) && system.StartsWith(key, StringComparison.Ordinal))
                    return color;
            return Color.grey;
        }

        /// <summary>
        /// Per-structure colour: the system hue, nudged deterministically per structure
        /// so neighbouring structures of the same system stay distinguishable. Same
        /// structure always gets the same colour across runs, which matters when
        /// someone is learning the anatomy from it.
        /// </summary>
        public static Color StructureColor(StructureEntry e, int indexInSystem)
        {
            Color baseColor = SystemColor(e.system);
            Color.RGBToHSV(baseColor, out float h, out float s, out float v);

            // Stable hash of the name, not the index: adding a structure must not
            // recolour every structure after it.
            int hash = 0;
            foreach (char c in e.name) hash = hash * 31 + c;

            // Three independent draws from the hash. Driving hue, saturation and value
            // from one number makes them move together, so structures land along a
            // single line through colour space and adjacent organs still look alike —
            // which is exactly the "colour each organ differently" complaint.
            float j1 = ((hash       & 0x3FF) / 1023f) - 0.5f;
            float j2 = ((hash >> 10 & 0x3FF) / 1023f) - 0.5f;
            float j3 = ((hash >> 20 & 0x3FF) / 1023f) - 0.5f;

            // Wide enough to separate neighbours, bounded so a structure still reads as
            // belonging to its system. Hue does most of the work; eyes discriminate it
            // far better than brightness.
            h = Mathf.Repeat(h + j1 * 0.06f, 1f);
            s = Mathf.Clamp(s + j2 * 0.16f, 0.28f, 0.88f);
            v = Mathf.Clamp(v + j3 * 0.12f, 0.50f, 0.96f);

            // Left and right of a pair get a deliberate split, so laterality is visible
            // rather than accidental.
            if (e.name.EndsWith(".l", System.StringComparison.OrdinalIgnoreCase))
                h = Mathf.Repeat(h + 0.035f, 1f);

            return Color.HSVToRGB(h, s, v);
        }

        public static string Url(string relative, string root = Root)
        {
            string path = Path.Combine(Application.streamingAssetsPath, root, relative)
                              .Replace('\\', '/');

            // Everywhere except Android already yields a bare path; UnityWebRequest
            // needs a scheme.
            return path.Contains("://") ? path : "file://" + path;
        }

        /// <summary>
        /// Everything dynamic on its way to a TMP label goes through here.
        ///
        /// The project's LiberationSans SDF has no arrows, box-drawing, smart quotes or
        /// long dashes, and a device error string is under no obligation to be ASCII: an
        /// unlucky one renders as a row of hollow boxes, which is less use than the
        /// message it replaced. Truncated too, because a panel row that overruns its
        /// width is also unreadable.
        /// </summary>
        public static string Ascii(string s, int max = 88)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;

            var sb = new System.Text.StringBuilder(Mathf.Min(s.Length, max));
            foreach (char c in s)
            {
                if (sb.Length >= max) { sb.Append(".."); break; }

                // Newlines and tabs would break a single-line row as surely as a glyph
                // the font does not have.
                sb.Append(c >= ' ' && c <= '~' ? c : ' ');
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// Blender leftover: a collection exported as a mesh, named like
        /// "Nervous system &amp; Sense organs.g". It is not anatomy, it is a
        /// parent folder that survived the leaf export, and it draws as a
        /// stray blob that hides the real branching.
        /// </summary>
        public static bool IsLeftoverGroup(string name) =>
            !string.IsNullOrEmpty(name) &&
            name.EndsWith(".g", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// ".l", ".r", or empty. Laterality stays on the key so a right nerve
        /// is never pulled out with its left twin.
        /// </summary>
        public static string Laterality(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string n = name.Trim();
            if (n.Length > 2 &&
                (n.EndsWith(".l", StringComparison.OrdinalIgnoreCase) ||
                 n.EndsWith(".r", StringComparison.OrdinalIgnoreCase)))
                return n.Substring(n.Length - 2).ToLowerInvariant();
            return "";
        }

        public static string Stem(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string n = name.Trim();
            if (n.Length > 2 &&
                (n.EndsWith(".l", StringComparison.OrdinalIgnoreCase) ||
                 n.EndsWith(".r", StringComparison.OrdinalIgnoreCase)))
                n = n.Substring(0, n.Length - 2).Trim();
            return n;
        }

        /// <summary>
        /// First grab unit, laterality kept: "deep branch of radial nerve.r"
        /// groups with "Radial nerve.r", never with the left side.
        /// </summary>
        public static string GroupKey(string name)
        {
            if (string.IsNullOrEmpty(name) || IsLeftoverGroup(name)) return name ?? "";

            string side = Laterality(name);
            string n = Stem(name);

            int of = n.LastIndexOf(" of ", StringComparison.OrdinalIgnoreCase);
            if (of >= 0 && n.Length - of - 4 >= 8)
                n = n.Substring(of + 4).Trim();

            return n.ToLowerInvariant() + side;
        }

        /// <summary>Body midline in local X. Atlas space is not centred on zero.</summary>
        public static float RegionMidX;

        /// <summary>
        /// Limb / trunk bucket for one structure. The name wins when it names a
        /// hand, arm, rib, heart, … because AABB centres of long muscles sit
        /// in the wrong slab and a Y-only cut put the humerus in "neck".
        /// </summary>
        public static string RegionOf(StructureEntry e, Vector3 boundsCenter)
        {
            Vector3 p = e != null && e.HasAtlasCentroid ? e.AtlasCentroid : boundsCenter;
            return RegionKey(e != null ? e.name : null, p);
        }

        public static string RegionKey(Vector3 p) => RegionKey(null, p);

        public static string RegionKey(string name, Vector3 p)
        {
            string named = RegionFromName(name);
            string side = Laterality(name);
            // This atlas puts named .r on negative X. Spatial fallback matches that
            // so a nameless vessel on the same side joins the named bones.
            if (string.IsNullOrEmpty(side))
                side = (p.x - RegionMidX) < 0f ? ".r" : ".l";

            if (named != null)
            {
                if (named == "head" || named == "neck" || named == "chest" ||
                    named == "belly" || named == "pelvis")
                    return named;
                return named.IndexOf('.') >= 0 ? named : named + side;
            }

            float x = p.x - RegionMidX;
            float ax = Mathf.Abs(x);
            string cside = x < 0f ? ".r" : ".l";

            if (p.y >= 1.50f) return "head";
            if (p.y >= 1.22f && ax < 0.12f) return "neck";

            // Off-midline is a limb. Chest/neck never claim a hand or humerus.
            if (ax > 0.16f)
            {
                if (p.y >= 0.92f) return "arm" + cside;
                if (p.y >= 0.62f && ax > 0.22f && p.y < 0.92f) return "hand" + cside;
                if (p.y >= 0.62f) return "arm" + cside;
                if (p.y < 0.20f) return "foot" + cside;
                return "leg" + cside;
            }

            if (p.y >= 1.22f) return "neck";
            if (p.y >= 0.92f) return "chest";
            if (p.y >= 0.68f) return "belly";
            if (p.y >= 0.48f) return "pelvis";
            if (p.y < 0.20f) return "foot" + cside;
            return "leg" + cside;
        }

        public static bool IsLimbRegion(string key) =>
            !string.IsNullOrEmpty(key) &&
            (key.StartsWith("hand", StringComparison.Ordinal) ||
             key.StartsWith("arm", StringComparison.Ordinal) ||
             key.StartsWith("leg", StringComparison.Ordinal) ||
             key.StartsWith("foot", StringComparison.Ordinal));

        public static bool IsTrunkRegion(string key) =>
            key == "head" || key == "neck" || key == "chest" ||
            key == "belly" || key == "pelvis";

        static string RegionFromName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.ToLowerInvariant();

            bool Has(string a) => n.IndexOf(a, StringComparison.Ordinal) >= 0;
            bool Any(params string[] keys)
            {
                for (int i = 0; i < keys.Length; i++)
                    if (Has(keys[i])) return true;
                return false;
            }

            // Foot before hand: "phalanx of … finger of foot".
            if (Any(" of foot", "toe", "metatarsal", "tarsal bone", "calcane",
                    "talus", "cuneiform", "cuboid bone", "navicular bone",
                    "plantar", "hallux", "malleolus"))
                return "foot";

            if (Any(" of hand", "metacarpal", "carpal bone", "thenar", "hypothenar",
                    "scaphoid", "lunate bone", "triquetral", "triquetrum", "pisiform",
                    "trapezium", "capitate bone", "hamate", "pollex", "thumb",
                    "intercarpal", "carpometacarpal", "radiocarpal"))
                return "hand";
            if (Has("trapezoid bone")) return "hand";
            if ((Any("finger", "phalanx") && !Any("foot", "toe")) || Has("palmar digital"))
                return "hand";

            if (Any("humerus", "radius", "ulna", "forearm", "brachialis",
                    "brachioradialis", "biceps brachii", "triceps brachii",
                    "coracobrachialis", "anconeus", "elbow", "olecranon",
                    "cubital", "antebrach", "scapula", "clavicle", "acromion",
                    "coracoid", "glenoid", "supraspinatus", "infraspinatus",
                    "subscapular", "teres major", "teres minor", "deltoid",
                    "axilla", "axillary", "radial nerve", "ulnar nerve",
                    "median nerve", "radial arter", "ulnar arter", "brachial",
                    "cephalic vein", "basilic"))
                return "arm";

            if (Any("femur", "tibia", "fibula", "patella", "thigh", "femoral",
                    "knee", "popliteal", "saphenous", "peroneal", "tibial nerve",
                    "shin", "gastroc", "soleus", "quadriceps", "hamstring",
                    "iliotibial"))
                return "leg";

            if (Any("cranium", "skull", "mandible", "maxilla", "occipital",
                    "parietal", "frontal bone", "temporal bone", "sphenoid",
                    "ethmoid", "zygomatic", "nasal bone", "vomer", "brain",
                    "cerebr", "cerebell", "sulcus", "gyrus", "cortex",
                    "orbit", "retina", "cornea", "cochlea", "tympan",
                    "tongue"))
                return "head";
            if (Has("eye") && !Has("eyebrow")) return "head";

            if (Any("rib", "sternum", "costal", "thorac", "heart", "atrium",
                    "ventricle", "lung", "pulmonary", "bronch", "pleura",
                    "pericard", "thymus", "pectoralis", "mammary",
                    "mediastin"))
                return "chest";

            if (Any("cervical vertebra", "hyoid", "thyroid cartilage", "cricoid",
                    "sternocleidomastoid", "scalene", "pharynx", "larynx"))
                return "neck";
            if (Has("cervical") && !Has("thoracic")) return "neck";

            if (Any("liver", "stomach", "intestin", "colon", "ileum", "jejunum",
                    "duoden", "spleen", "pancrea", "kidney", "renal", "abdomen",
                    "omentum", "periton", "gallbladder", "umbilic"))
                return "belly";

            if (Any("pelvi", "ilium", "iliac", "ischium", "pubis", "sacrum",
                    "coccyx", "bladder", "uterus", "prostate", "rectum",
                    "acetabul"))
                return "pelvis";

            return null;
        }

        public static string RegionTitle(string key) => key switch
        {
            "head" => "Head",
            "neck" => "Neck",
            "chest" => "Chest",
            "belly" => "Abdomen",
            "pelvis" => "Pelvis",
            "arm.l" => "Left arm",
            "arm.r" => "Right arm",
            "hand.l" => "Left hand",
            "hand.r" => "Right hand",
            "leg.l" => "Left leg",
            "leg.r" => "Right leg",
            "foot.l" => "Left foot",
            "foot.r" => "Right foot",
            _ => GroupTitle(key),
        };

        public static string KindTitle(string system)
        {
            if (string.IsNullOrEmpty(system)) return "";
            if (system.StartsWith("1:", StringComparison.Ordinal)) return "Bones";
            if (system.StartsWith("2:", StringComparison.Ordinal)) return "Insertions";
            if (system.StartsWith("3:", StringComparison.Ordinal)) return "Joints";
            if (system.StartsWith("4:", StringComparison.Ordinal)) return "Muscle";
            if (system.StartsWith("5:", StringComparison.Ordinal)) return "Vessels";
            if (system.StartsWith("6:", StringComparison.Ordinal)) return "Lymph";
            if (system.StartsWith("7:", StringComparison.Ordinal)) return "Nerves";
            if (system.StartsWith("8:", StringComparison.Ordinal)) return "Organs";
            if (system.StartsWith("9:", StringComparison.Ordinal)) return "Regions";
            return GroupTitle(system);
        }

        public static string CubeTitle(string region, string kind, string extra = null)
        {
            string r = string.IsNullOrEmpty(region) ? "" : RegionTitle(region);
            string k = string.IsNullOrEmpty(kind) ? "" : KindTitle(kind);
            string e = string.IsNullOrEmpty(extra) ? "" : GroupTitle(extra);
            if (r.Length > 0 && k.Length > 0 && e.Length > 0) return Ascii($"{r} - {k} - {e}", 36);
            if (r.Length > 0 && k.Length > 0) return Ascii($"{r} - {k}", 32);
            if (r.Length > 0 && e.Length > 0) return Ascii($"{r} - {e}", 32);
            if (k.Length > 0 && e.Length > 0) return Ascii($"{k} - {e}", 32);
            if (r.Length > 0) return r;
            if (k.Length > 0) return k;
            return e;
        }

        public static string PartKey(string name)
        {
            if (string.IsNullOrEmpty(name) || IsLeftoverGroup(name)) return name ?? "";
            return Stem(name).ToLowerInvariant() + Laterality(name);
        }

        public static string GroupTitle(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            var parts = key.Split(' ');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                parts[i] = char.ToUpperInvariant(parts[i][0]) +
                           (parts[i].Length > 1 ? parts[i].Substring(1) : "");
            }
            return Ascii(string.Join(" ", parts), 28);
        }

        /// <summary>
        /// Why a file would not load, in one line.
        ///
        /// Only ever run after something has already failed, so the extra round trip
        /// costs nothing in the normal case. It separates the two failures that look
        /// identical from inside a headset: the bytes are not in the APK at all, or the
        /// bytes are there and the importer refused them. The first is a packaging bug,
        /// the second is a data bug, and guessing between them has cost a build cycle
        /// before.
        /// </summary>
        public static async Task<string> Probe(string relative, string root = Root)
        {
            using var req = UnityWebRequest.Get(Url(relative, root));
            await req.SendWebRequestAsync();

            if (req.result != UnityWebRequest.Result.Success)
                return Ascii($"{req.result} {req.responseCode} {req.error}");

            var data = req.downloadHandler?.data;
            if (data == null || data.Length == 0) return "file reads back empty";
            if (data.Length < 12) return $"file is only {data.Length} bytes";

            // A glTF binary opens with the ASCII magic 'glTF'.
            bool glb = data[0] == 0x67 && data[1] == 0x6C && data[2] == 0x54 && data[3] == 0x46;
            return glb
                ? $"{data.Length} bytes of valid glb - the importer rejected it"
                : $"{data.Length} bytes, but not a glb";
        }

        public static async Task<ManifestLoad> LoadManifest()
        {
            using var req = UnityWebRequest.Get(Url("manifest.json"));
            await req.SendWebRequestAsync();

            if (req.result != UnityWebRequest.Result.Success)
            {
                string error = Ascii($"manifest: {req.result} {req.responseCode} {req.error}");
                Debug.LogError($"[Anatomy] {error} (url {Url("manifest.json")})");
                return new ManifestLoad { Error = error };
            }

            AnatomyManifest manifest;
            try
            {
                manifest = JsonUtility.FromJson<AnatomyManifest>(req.downloadHandler.text);
            }
            catch (Exception e)
            {
                // JsonUtility throws on malformed JSON. Uncaught this propagated out
                // through an async void Start, where the only trace of it was a line in
                // logcat and a scene that stayed empty forever.
                string error = Ascii($"manifest is not valid json: {e.Message}");
                Debug.LogError($"[Anatomy] {error}");
                return new ManifestLoad { Error = error };
            }

            // FromJson returns null for "null", and a document whose array is named
            // something else parses happily into an object with a null array - so
            // manifest.objects.Length was one NullReferenceException away at all times.
            if (manifest == null || manifest.objects == null || manifest.objects.Length == 0)
            {
                string error = $"manifest parsed but lists no structures " +
                               $"({req.downloadHandler.text?.Length ?? 0} bytes read)";
                Debug.LogError($"[Anatomy] {error}");
                return new ManifestLoad { Manifest = manifest, Error = error };
            }

            Debug.Log($"[Anatomy] manifest v{manifest.version}: {manifest.objects.Length} structures.");
            return new ManifestLoad { Manifest = manifest };
        }

        /// <summary>
        /// Loads every structure of one system and bakes them into a single mesh.
        ///
        /// <paramref name="onProgress"/> reports counts rather than a fraction, because
        /// a display that can say "412 of 703, 2 failed" is worth having and one that
        /// can only say "58%" is not. This runs for minutes over the whole set, and a
        /// view with nothing in it and nothing to read is indistinguishable from a crash.
        /// </summary>
        public static async Task<SystemMesh> BuildSystem(
            AnatomyManifest manifest, string system, int systemIndex,
            Action<SystemLoad> onProgress = null)
        {
            var entries = new List<StructureEntry>();
            foreach (var o in manifest.objects)
                if (o.system == system) entries.Add(o);

            if (entries.Count == 0)
            {
                Debug.LogWarning($"[Anatomy] no structures for system '{system}'.");
                return null;
            }

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var colors = new List<Color>();
            var ids = new List<Vector2>();      // UV1.x = structure index
            var tris = new List<int>();
            var triToStructure = new List<int>();

            var result = new SystemMesh
            {
                SystemName = system,
                SystemIndex = systemIndex,
                Expected = entries.Count,
            };

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                onProgress?.Invoke(new SystemLoad
                {
                    Done = i,
                    Expected = entries.Count,
                    Failed = result.Failed,
                    Current = entry.name,
                    FirstError = result.FirstError,
                });

                var gltf = new GltfImport();
                bool ok = await gltf.Load(Url(entry.file));
                if (!ok)
                {
                    result.Failed++;

                    // Ask the file itself what happened, once per system. glTFast
                    // returns a bare false, which cannot distinguish "not in the APK"
                    // from "in the APK and unreadable" - and that distinction is the
                    // whole of the fix either way.
                    if (result.FirstError == null)
                    {
                        string why = await Probe(entry.file);
                        result.FirstError = Ascii($"{entry.file}: {why}");
                        Debug.LogError($"[Anatomy] {result.FirstError}");
                    }
                    else if (result.Failed <= 5)
                    {
                        // Named individually for the first few only. If a whole system is
                        // missing that is seven hundred lines of identical warning, and
                        // Android throttles a log that busy - the run count below and the
                        // count on the board say it better anyway.
                        Debug.LogWarning($"[Anatomy] failed to load {entry.file}");
                    }

                    gltf.Dispose();
                    continue;
                }

                // Instantiate off-screen purely to read the baked meshes back out;
                // glTFast has no mesh-only path that also applies node transforms.
                var holder = new GameObject($"__load_{i}");
                holder.SetActive(false);
                var inst = new GameObjectInstantiator(gltf, holder.transform);
                await gltf.InstantiateMainSceneAsync(inst);

                int structureId = result.Structures.Count;
                Color color = StructureColor(entry, structureId);
                bool any = false;

                var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);

                foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (mesh == null) continue;

                    Matrix4x4 local = holder.transform.worldToLocalMatrix *
                                      filter.transform.localToWorldMatrix;

                    int baseVertex = verts.Count;
                    var mv = mesh.vertices;
                    var mn = mesh.normals;

                    for (int v = 0; v < mv.Length; v++)
                    {
                        var p = local.MultiplyPoint3x4(mv[v]);
                        lo = Vector3.Min(lo, p);
                        hi = Vector3.Max(hi, p);

                        // The position itself. This line was missing: p was computed,
                        // measured into the bounds and then dropped, so every system
                        // baked a mesh with no vertices at all while the normals,
                        // colours, ids and triangles all filled up around it. Unity
                        // then refused the mismatched attribute arrays and refused the
                        // out-of-range indices, and what reached the renderer was an
                        // empty mesh - a scene that loads, reports 2,904 structures,
                        // holds 72 FPS because there is nothing to draw, and shows a
                        // completely empty room.
                        verts.Add(p);

                        norms.Add(mn.Length == mv.Length
                            ? local.MultiplyVector(mn[v]).normalized
                            : Vector3.up);
                        colors.Add(color);
                        ids.Add(new Vector2(structureId, 0f));
                    }

                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        var st = mesh.GetTriangles(sub);
                        for (int t = 0; t < st.Length; t += 3)
                        {
                            tris.Add(baseVertex + st[t]);
                            tris.Add(baseVertex + st[t + 1]);
                            tris.Add(baseVertex + st[t + 2]);
                            triToStructure.Add(structureId);
                        }
                    }
                    any = true;
                }

                UnityEngine.Object.Destroy(holder);
                gltf.Dispose();

                if (any)
                {
                    result.Structures.Add(entry);

                    var bounds = new Bounds();
                    bounds.SetMinMax(lo, hi);
                    result.StructureBounds.Add(bounds);
                }
            }

            // The attribute arrays are parallel by construction, and a mismatch is not a
            // warning-and-carry-on situation: Unity drops the shorter ones, drops any
            // index that overruns, and hands back a mesh that renders as nothing at all
            // while every count the module reports about itself still looks right. That
            // is precisely how a missing verts.Add went unnoticed, so it is checked here
            // rather than trusted, and it is stated in words the panel can show.
            if (verts.Count != norms.Count || verts.Count != colors.Count ||
                verts.Count != ids.Count)
            {
                result.FirstError = Ascii($"attribute mismatch: {verts.Count} verts, " +
                                          $"{norms.Count} normals, {colors.Count} colours, " +
                                          $"{ids.Count} ids");
                Debug.LogError($"[Anatomy] {system}: {result.FirstError}");
            }
            else if (verts.Count == 0 && tris.Count > 0)
            {
                result.FirstError = $"{tris.Count / 3} triangles over no vertices";
                Debug.LogError($"[Anatomy] {system}: {result.FirstError}");
            }

            var combined = new Mesh { name = $"Anatomy_{systemIndex:00}" };
            // 3.65 M faces across the set: 16-bit indices top out at 65 535 vertices,
            // so a combined system needs 32-bit whatever its size.
            combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.SetVertices(verts);
            combined.SetNormals(norms);
            combined.SetColors(colors);
            combined.SetUVs(1, ids);
            combined.SetTriangles(tris, 0);
            combined.RecalculateBounds();

            result.Mesh = combined;
            result.TriangleToStructure = triToStructure.ToArray();

            onProgress?.Invoke(new SystemLoad
            {
                Done = entries.Count,
                Expected = entries.Count,
                Failed = result.Failed,
                Current = null,
                FirstError = result.FirstError,
            });

            // Vertex count first, because it is the number that says whether anything
            // was actually built. Triangles and structures can both be healthy over an
            // empty vertex buffer.
            Debug.Log($"[Anatomy] {system}: {verts.Count:N0} verts, " +
                      $"{triToStructure.Count:N0} tris, {result.Structures.Count} structures, " +
                      $"{result.Failed} failed, bounds {combined.bounds.size}.");
            return result;
        }

        /// <summary>
        /// One structure's original GLB, as a standalone mesh in body space.
        ///
        /// Used when a part has already been taken out of the combined body and the
        /// user asks for the undecimated file. Same importer path as the per-file
        /// tier, one request, not 2,904.
        /// </summary>
        public const string HighResRoot = "anatomy-hires";

        public static async Task<Mesh> LoadPartMesh(string relative)
        {
            if (string.IsNullOrEmpty(relative)) return null;

            // Originals first. The individual folder for some systems (cardio after
            // the vessel pass) holds the *decimated* extract, which made HI-RES a
            // no-op. anatomy-hires keeps the Blender leaf as exported.
            var mesh = await LoadPartMeshFrom(relative, HighResRoot);
            if (mesh != null) return mesh;
            return await LoadPartMeshFrom(relative, Root);
        }

        static async Task<Mesh> LoadPartMeshFrom(string relative, string root)
        {
            var gltf = new GltfImport();
            if (!await gltf.Load(Url(relative, root)))
            {
                if (root == Root)
                {
                    string why = await Probe(relative, root);
                    Debug.LogError($"[Anatomy] high-res {relative}: {why}");
                }
                gltf.Dispose();
                return null;
            }

            var holder = new GameObject("__part");
            holder.SetActive(false);
            await gltf.InstantiateMainSceneAsync(new GameObjectInstantiator(gltf, holder.transform));

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var colors = new List<Color>();
            var tris = new List<int>();

            foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var mv = mesh.vertices;
                var mn = mesh.normals;
                if (mn == null || mn.Length != mv.Length)
                {
                    mesh.RecalculateNormals();
                    mn = mesh.normals;
                }

                Matrix4x4 local = holder.transform.worldToLocalMatrix *
                                  filter.transform.localToWorldMatrix;
                int baseVertex = verts.Count;

                for (int v = 0; v < mv.Length; v++)
                {
                    verts.Add(local.MultiplyPoint3x4(mv[v]));
                    norms.Add(local.MultiplyVector(mn[v]).normalized);
                    colors.Add(Color.white);
                }

                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var st = mesh.GetTriangles(sub);
                    for (int t = 0; t < st.Length; t++)
                        tris.Add(baseVertex + st[t]);
                }
            }

            UnityEngine.Object.Destroy(holder);
            gltf.Dispose();

            if (verts.Count == 0 || tris.Count == 0)
            {
                Debug.LogError($"[Anatomy] high-res {relative}: empty mesh.");
                return null;
            }

            var result = new Mesh { name = Path.GetFileNameWithoutExtension(relative) };
            result.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            result.SetVertices(verts);
            result.SetNormals(norms);
            result.SetColors(colors);
            result.SetTriangles(tris, 0);
            result.RecalculateBounds();
            return result;
        }
    }

    /// <summary>await support for UnityWebRequest without pulling in a dependency.</summary>
    public static class WebRequestExtensions
    {
        public static Task SendWebRequestAsync(this UnityWebRequest request)
        {
            var tcs = new TaskCompletionSource<object>();
            var op = request.SendWebRequest();
            op.completed += _ => tcs.TrySetResult(null);
            return tcs.Task;
        }
    }
}
