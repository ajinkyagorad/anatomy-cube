using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Tissue categories and anatomical colours (round 4, owner on 0.2.5):
    ///  - "you have vastly simplified the amount of categories. There's no fascia ... joints,
    ///    fascia, ligament ... enable subcategorization ... load and save the preset";
    ///  - "missing the subcategorization for vessels: arteries, veins ... different colors";
    ///  - "all organs the same flesh colour ... use anatomical colours ... a distinctive colour for tissue".
    ///
    /// Every structure gets a CATEGORY (23 of them) from its name and atlas system, and an
    /// ANATOMICAL colour (arteries red, veins blue - pulmonary the other way round - nerves yellow,
    /// liver red-brown, lungs pink, cartilage blue-white ...), with a little per-structure variation
    /// so neighbours stay apart. Both go into one id-indexed texture (rgb colour, alpha category)
    /// the shader reads; a 32-entry on/off table says which categories the lens draws. Atlas
    /// systems are still the unit of loading: a system's chunks are drawn when any category it holds
    /// is on, and the shader drops the structures of the categories that are off.
    /// Capillaries are not modelled in this atlas, so they cannot be shown.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public enum Cat
        {
            Other, Bone, Cartilage, Ligament, Capsule, Fascia, Tendon, Muscle, Attach, Artery, Vein, Heart, Lymph,
            Nerve, Cns, Sense, Resp, Digest, Urinary, Repro, Glands, Skin, Fat
        }
        public const int CatCount = 23;
        public static readonly string[] CatNames =
        {
            "OTHER", "BONE", "CARTILAGE", "LIGAMENTS", "CAPSULES", "FASCIA", "TENDONS", "MUSCLE", "ATTACH", "ARTERIES", "VEINS", "HEART", "LYMPH",
            "NERVES", "BRAIN+CORD", "SENSES", "LUNGS+AIRWAY", "DIGESTIVE", "URINARY", "REPRODUCT.", "GLANDS", "SKIN", "FAT PADS"
        };
        static readonly string[] CatTips =
        {
            "Structures that fit no other group.", "Bones.", "Cartilage: joint surfaces, menisci, discs, rib cartilage.", "Ligaments and membranes that hold bones together.",
            "Joint capsules, bursae and synovial sheaths.", "Fascia, aponeuroses, septa and sheaths around muscles.", "Tendons.", "Muscles.",
            "Where muscles attach to bone (origins and insertions).", "Arteries (red; the pulmonary arteries blue: they carry used blood).",
            "Veins (blue; the pulmonary veins red: they carry fresh blood).", "The heart: chambers, walls, valves.", "Lymph nodes and vessels, spleen, thymus, tonsils.",
            "Nerves, plexuses, ganglia and roots.", "Brain and spinal cord.", "Eye, ear and the other sense organs.", "Lungs, bronchi, trachea, larynx, nose.",
            "Mouth to anus: teeth, tongue, oesophagus, stomach, intestines, liver, pancreas.", "Kidneys, ureters, bladder, urethra.", "Reproductive organs.",
            "Endocrine and salivary glands: thyroid, adrenal, pituitary ...", "Skin (a simpler model than the rest).", "Fat pads."
        };
        static int B(params Cat[] c) { int m = 0; foreach (var x in c) m |= 1 << (int)x; return m; }
        // A const: static field initialisers in different files of a partial class run in no fixed order,
        // and the presets (AnatomyCubeSection.Lenses) read this one.
        public const int AllCats = ((1 << CatCount) - 1) & ~(1 << (int)Cat.Skin);

        /// <summary>Quick groups (the TISSUE row on the lens controls and the hand): name, categories, icon, tip.</summary>
        public static readonly (string name, int cats, string icon, string tip)[] TissueGroups =
        {
            ("BONE", B(Cat.Bone), "bone", "BONE on / off."),
            ("JOINTS", B(Cat.Cartilage, Cat.Ligament, Cat.Capsule), "joints", "JOINTS on / off: cartilage, ligaments, capsules and bursae."),
            ("MUSCLE", B(Cat.Muscle, Cat.Tendon, Cat.Attach), "muscle", "MUSCLE on / off: muscles, tendons and their attachments."),
            ("FASCIA", B(Cat.Fascia), "fascia", "FASCIA on / off: the sheets around and between muscles."),
            ("ARTERIES", B(Cat.Artery), "artery", "ARTERIES on / off (red)."),
            ("VEINS", B(Cat.Vein), "vein", "VEINS on / off (blue)."),
            ("LYMPH", B(Cat.Lymph), "lymph", "LYMPH on / off: nodes, vessels, spleen, thymus."),
            ("NERVES", B(Cat.Nerve, Cat.Cns, Cat.Sense), "nerves", "NERVES on / off: nerves, brain, spinal cord, sense organs."),
            ("ORGANS", B(Cat.Heart, Cat.Resp, Cat.Digest, Cat.Urinary, Cat.Repro, Cat.Glands, Cat.Fat, Cat.Other), "organs", "ORGANS on / off: heart, lungs, gut, kidneys, glands ..."),
            ("SKIN", B(Cat.Skin), "skin", "SKIN on / off, inside the lens."),
        };

        public int TissueCats { get; private set; } = AllCats;
        readonly int[] m_TissueCounts = new int[CatCount], m_PartsCounts = new int[CatCount];
        byte[] m_Cat;                         // category per structure id
        Texture2D m_AnatTex;
        readonly int[] m_SysCats = new int[8];   // categories present in each atlas system
        readonly float[] m_CatOnUpload = new float[32];
        public bool CatOn(Cat c) => (TissueCats & (1 << (int)c)) != 0;
        public bool GroupOn(int g) => (TissueCats & TissueGroups[g].cats) == TissueGroups[g].cats;

        /// <summary>The atlas systems the lens draws: those holding any category that is on.</summary>
        int LensMask
        {
            get
            {
                if (m_Cat == null) return 0xFF;
                int m = 0;
                for (int s = 0; s < 8; s++) if ((m_SysCats[s] & TissueCats) != 0) m |= 1 << s;
                return m;
            }
        }

        public string LensName
        {
            get
            {
                int t = TissueCats;
                if (t == 0) return "NONE";
                if (t == AllCats) return "ALL TISSUE";
                if ((t & AllCats) == AllCats) return "ALL + SKIN";
                foreach (var l in Lenses) if (l.Mask == t) return l.Name;
                var parts = new List<string>(); int left = t;
                foreach (var g in TissueGroups) if ((left & g.cats) == g.cats) { parts.Add(g.name); left &= ~g.cats; }
                for (int c = 0; c < CatCount; c++) if ((left & (1 << c)) != 0) parts.Add(CatNames[c]);
                return parts.Count > 3 ? string.Join(" + ", parts.GetRange(0, 3)) + $" +{parts.Count - 3}" : string.Join(" + ", parts);
            }
        }

        void SetCats(int cats, string what = null)
        {
            // An empty lens is allowed (NONE): only the bone guide shows, then pick what you want.
            TissueCats = cats & ((1 << CatCount) - 1); m_Lens = -1;
            for (int i = 0; i < Lenses.Length; i++) if (Lenses[i].Mask == cats) m_Lens = i;
            m_CapValid = false;
            UploadCats();
            ApplyScheme();
            Notify("TISSUE " + (what ?? LensName), false);
        }

        // Round 5 ("every time I change the category, it goes to default"): tissue changes no longer stop a
        // sequence; during one they filter its resting structures (the active ones always show).
        public void ToggleGroup(int g)
        {
            int c = TissueGroups[g].cats;
            EnterCube(); SetCats(GroupOn(g) ? TissueCats & ~c : TissueCats | c);
        }

        public void ToggleCat(Cat c)
        {
            EnterCube(); SetCats(TissueCats ^ (1 << (int)c));
            // Round 12 (owner: "the fat is empty ... it's not rendering anything"): the atlas has no fat layer at all - its
            // only fat is the two infrapatellar pads behind the kneecaps. Say so, rather than look broken.
            if (CatOn(c) && CountCat(c) == 0 && m_IndexReady)
                Notify(CatNames[(int)c] + " is unavailable in this atlas", false);
            else if (!PartsActive && c == Cat.Fat && CatOn(Cat.Fat))
                Notify("FAT PADS: this atlas has only the two knee fat pads (behind the kneecaps) - no fat under the skin or around the organs", false);
        }
        public void AllTissue() { EnterCube(); SetCats(AllCats | (TissueCats & (1 << (int)Cat.Skin))); }
        public void NoTissue() { EnterCube(); SetCats(0); }

        void UploadCats()
        {
            m_CentreName = ""; m_CentreClock = 0f;
            for (int c = 0; c < 32; c++) m_CatOnUpload[c] = c < CatCount && (TissueCats & (1 << c)) != 0 ? 1f : 0f;
            Shader.SetGlobalFloatArray("_CatOn", m_CatOnUpload);
        }

        // ---- classification and colours ------------------------------------------------------

        static bool Any(string n, params string[] keys) { foreach (var k in keys) if (n.Contains(k)) return true; return false; }

        /// <summary>The category of one structure, from its name and atlas system (0-7 in Files order).</summary>
        public static Cat Classify(string name, int system)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (Any(n, "fat pad", "fat body", "adipose")) return Cat.Fat;   // in any system (the knee's fat pads sit in joints)
            switch (system)
            {
                case 0: return Any(n, "cartilage") ? Cat.Cartilage : Any(n, "tooth", "teeth", "incisor", "canine", "molar") ? Cat.Digest : Cat.Bone;
                case 1: return Cat.Attach;
                case 2:
                    if (Any(n, "cartilage", "menisc", "disc", "nucleus pulposus", "annulus fibrosus", "anulus fibrosus", "labrum", "symphysis")) return Cat.Cartilage;
                    if (Any(n, "fascia", "aponeuro")) return Cat.Fascia;
                    if (Any(n, "capsule", "bursa", "synovi", "sheath")) return Cat.Capsule;
                    return Cat.Ligament;
                case 3:
                    if (Any(n, "fascia", "aponeuro", "septum", "sheath", "retinacul", "tract", "linea alba")) return Cat.Fascia;
                    if (Any(n, "tendon", "tendinous")) return Cat.Tendon;
                    return Cat.Muscle;
                case 4:
                    // A coronary leaflet is a valve component. An interventricular artery is a vessel.
                    if (Any(n, "leaflet", "valve", "cusp")) return Cat.Heart;
                    if (Any(n, "aortic sinus", "artery", "arteries")) return Cat.Artery;
                    if (Any(n, "vein", "venous", "vena", "sinus", "venae")) return Cat.Vein;
                    if (Any(n, "heart", "ventric", "atri", "valve", "cusp", "papillary", "chordae", "myocard", "pericard", "auricle", "trabecul", "septum", "fossa ovalis", "crista terminalis")) return Cat.Heart;
                    return Cat.Artery;
                case 5: return Cat.Lymph;
                case 6:
                    // Check neural structures before sense-organ terms. "ear" also occurs in forearm and trochlear.
                    if (Any(n, "nucleus", "nuclei", "choroid plexus", "vestibulospinal tract")) return Cat.Cns;
                    if (Any(n, "nerve", "chorda tympani")) return Cat.Nerve;
                    if (Any(n, "eye", "bulb", "retina", "cornea", "lens", "iris", "sclera", "choroid", "ciliary", "vitreous", "cochle", "external ear", "middle ear", "inner ear", "tympan", "ossicl", "malleus",
                            "incus", "stapes", "labyrinth", "semicircular", "vestibul", "lacrimal", "conjunctiv", "eyelid", "palpebr", "tarsal plate", "macula", "auditory", "pinna")) return Cat.Sense;
                    if (Any(n, "nerve", "plexus", "ganglion", "ganglia", "ramus", "rami", "root", "branch", "cauda", "trunk", "nervus", "cutaneous")) return Cat.Nerve;
                    return Cat.Cns;
                default:
                    if (Any(n, "heart", "ventric", "atrium", "pericard")) return Cat.Heart;
                    if (Any(n, "lung", "bronch", "trache", "laryn", "pleura", "nasal", "nose", "epiglott", "vocal", "alveol", "glottis", "concha")) return Cat.Resp;
                    if (Any(n, "suprarenal gland", "adrenal gland")) return Cat.Glands;
                    if (Any(n, "gallbladder", "gall bladder")) return Cat.Digest;
                    if (Any(n, "kidney", "renal", "ureter", "bladder", "urethr", "calyx", "calice", "nephr")) return Cat.Urinary;
                    if (Any(n, "ejaculatory duct", "uter", "ovar", "vagin", "testi", "epididym", "prostat", "penis", "scrot", "seminal", "deferens", "fallop", "clitor", "labium", "labia", "mammary", "breast", "cervix", "corpus cavernosum", "spongiosum", "glans")) return Cat.Repro;
                    if (Any(n, "thyroid", "adrenal", "suprarenal", "pituitar", "hypophys", "pineal", "salivary", "parotid", "submandibular gland", "sublingual gland")) return Cat.Glands;
                    if (Any(n, "fat", "adipose")) return Cat.Fat;
                    if (Any(n, "spleen", "thymus", "tonsil", "lymph")) return Cat.Lymph;
                    return Cat.Digest;
            }
        }

        /// <summary>Anatomical colour of one structure (sRGB), before the per-structure variation.</summary>
        public static Color AnatomicalColour(string name, Cat cat)
        {
            string n = (name ?? "").ToLowerInvariant();
            switch (cat)
            {
                case Cat.Bone: return new Color(0.93f, 0.88f, 0.76f);
                case Cat.Cartilage: return new Color(0.72f, 0.86f, 0.95f);
                case Cat.Ligament: return new Color(0.82f, 0.82f, 0.74f);
                case Cat.Capsule: return new Color(0.78f, 0.84f, 0.88f);
                case Cat.Fascia: return new Color(0.9f, 0.88f, 0.8f);
                case Cat.Tendon: return new Color(0.96f, 0.94f, 0.86f);
                case Cat.Muscle: return new Color(0.72f, 0.18f, 0.16f);
                case Cat.Attach: return new Color(0.95f, 0.8f, 0.45f);
                case Cat.Artery: return n.Contains("pulmonary") ? new Color(0.25f, 0.38f, 0.9f) : new Color(0.86f, 0.1f, 0.12f);
                case Cat.Vein: return n.Contains("pulmonary") ? new Color(0.86f, 0.1f, 0.12f) : new Color(0.22f, 0.35f, 0.88f);
                case Cat.Heart: return Any(n, "valve", "leaflet", "cusp", "chordae") ? new Color(0.95f, 0.88f, 0.8f) : new Color(0.62f, 0.12f, 0.12f);
                case Cat.Lymph: return n.Contains("spleen") ? new Color(0.5f, 0.16f, 0.3f) : new Color(0.45f, 0.8f, 0.42f);
                case Cat.Nerve: return new Color(1f, 0.85f, 0.3f);
                case Cat.Cns: return Any(n, "white matter", "corpus callosum", "tract", "capsule", "lemnisc", "fascicul", "funicul", "column", "commissure", "peduncle")
                                    ? new Color(0.95f, 0.93f, 0.86f) : new Color(0.82f, 0.68f, 0.68f);
                case Cat.Sense:
                    if (Any(n, "iris")) return new Color(0.3f, 0.5f, 0.85f);
                    if (Any(n, "retina")) return new Color(0.9f, 0.45f, 0.3f);
                    if (Any(n, "sclera", "cornea", "lens", "vitreous")) return new Color(0.95f, 0.95f, 0.97f);
                    return new Color(0.9f, 0.75f, 0.65f);
                case Cat.Resp: return Any(n, "trache", "laryn", "cartilage", "bronch") && !n.Contains("lung") ? new Color(0.78f, 0.86f, 0.93f) : new Color(0.95f, 0.6f, 0.64f);
                case Cat.Digest:
                    if (Any(n, "liver", "hepat")) return new Color(0.48f, 0.14f, 0.11f);
                    if (Any(n, "gall", "bile", "cystic duct")) return new Color(0.32f, 0.58f, 0.27f);
                    if (Any(n, "pancrea")) return new Color(0.96f, 0.8f, 0.55f);
                    if (Any(n, "tooth", "teeth", "incisor", "canine", "molar")) return new Color(0.97f, 0.96f, 0.9f);
                    if (Any(n, "tongue")) return new Color(0.86f, 0.45f, 0.45f);
                    if (Any(n, "oesophag", "esophag", "pharyn")) return new Color(0.88f, 0.5f, 0.48f);
                    if (Any(n, "stomach", "gastr")) return new Color(0.9f, 0.55f, 0.52f);
                    if (Any(n, "colon", "caec", "cecum", "rectum", "append", "sigmoid")) return new Color(0.8f, 0.58f, 0.44f);
                    if (Any(n, "duoden", "jejun", "ileum", "intestin")) return new Color(0.94f, 0.7f, 0.6f);
                    if (Any(n, "peritone", "omentum", "mesenter")) return new Color(0.96f, 0.88f, 0.7f);
                    return new Color(0.9f, 0.62f, 0.56f);
                case Cat.Urinary:
                    // Keep the cortex, pyramids and collecting system distinct on a cut face.
                    if (Any(n, "calyx", "calice", "renal pelvis", "ureter")) return new Color(0.94f, 0.79f, 0.60f);
                    if (Any(n, "renal pyramid", "renal papilla")) return new Color(0.78f, 0.38f, 0.31f);
                    if (Any(n, "renal sinus")) return new Color(0.91f, 0.72f, 0.44f);
                    if (Any(n, "kidney", "renal")) return new Color(0.55f, 0.17f, 0.15f);
                    if (Any(n, "bladder")) return new Color(0.95f, 0.82f, 0.45f);
                    return new Color(0.93f, 0.78f, 0.62f);
                case Cat.Repro:
                    if (Any(n, "testis", "testicle", "epididym")) return new Color(0.95f, 0.85f, 0.78f);
                    if (Any(n, "prostat")) return new Color(0.8f, 0.55f, 0.42f);
                    if (Any(n, "penis", "corpus cavernosum", "corpus spongiosum")) return new Color(0.86f, 0.55f, 0.55f);
                    return new Color(0.88f, 0.6f, 0.62f);
                case Cat.Glands: return Any(n, "adrenal", "suprarenal") ? new Color(0.95f, 0.75f, 0.3f) : new Color(0.82f, 0.45f, 0.36f);
                case Cat.Skin: return new Color(0.93f, 0.74f, 0.62f);
                case Cat.Fat: return new Color(0.98f, 0.88f, 0.55f);
                default: return new Color(0.8f, 0.75f, 0.7f);
            }
        }

        /// <summary>Once the index is ready: classify every structure, build the colour / category texture.</summary>
        void BuildAnatomy(byte[] system, int width)
        {
            m_Cat = new byte[width];
            Array.Clear(m_SysCats, 0, 8);
            var px = new Color32[width];
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var counts = m_TissueCounts;
            Array.Clear(counts, 0, counts.Length);
            for (int id = 0; id < width; id++)
            {
                if (!m_Names.TryGetValue(id, out var name) || system == null || id >= system.Length || system[id] >= 8) { m_Cat[id] = 255; px[id] = new Color32(200, 190, 180, 0); continue; }
                int s = system[id];
                var c = BodyPartsOnly ? (Cat)m_PrimaryTissues[id] : Classify(name, s);
                m_Cat[id] = (byte)c; counts[(int)c]++;
                if (s < 8) m_SysCats[s] |= 1 << (int)c;
                // A little lightness variation per structure, so neighbours of one kind stay apart.
                float v = 0.9f + 0.2f * Mathf.Repeat(Mathf.Sin(id * 12.9898f) * 43758.5453f, 1f);
                var col = AnatomicalColour(name, c) * v; col.a = 1f;
                if (linear) col = col.linear;
                px[id] = new Color32((byte)Mathf.Clamp(col.r * 255f, 0, 255), (byte)Mathf.Clamp(col.g * 255f, 0, 255), (byte)Mathf.Clamp(col.b * 255f, 0, 255), (byte)c);
            }
            // A whole spatial chunk can be skipped only if every one of its IDs is filtered out.
            foreach (var sd in m_Systems)
            {
                if (sd.ChunkIds == null) continue;
                for (int i = 0; i < sd.Chunks.Length; i++)
                {
                    int mask = 0;
                    foreach (var id in sd.ChunkIds[i])
                        mask |= m_Cat[id] < CatCount ? 1 << m_Cat[id] : 1 << (int)Cat.Other;
                    sd.Chunks[i].Categories = mask;
                }
            }
            // The skin model (one welded structure, build_skin.py) is not in the lens systems' index:
            // give its id the SKIN category and colour, so SKIN in the lens draws it.
            if (m_Shells.Count == 2 && m_Shells[1].Chunks.Length > 0)
            {
                var sk = m_Shells[1];
                int sid = BitConverter.ToUInt16(sk.Bytes, (int)sk.Chunks[0].VertOff + 6);
                if (sid > 0 && sid < width)
                {
                    var sc = AnatomicalColour("skin", Cat.Skin); if (linear) sc = sc.linear;
                    px[sid] = new Color32((byte)(sc.r * 255f), (byte)(sc.g * 255f), (byte)(sc.b * 255f), (byte)Cat.Skin);
                    m_Cat[sid] = (byte)Cat.Skin; counts[(int)Cat.Skin] = 1;
                }
            }
            m_AnatTex = new Texture2D(width, 1, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Anatomy colours" };
            m_AnatTex.SetPixels32(px); m_AnatTex.Apply(false, false);
            Shader.SetGlobalTexture("_AnatTex", m_AnatTex);
            Shader.SetGlobalFloat("_AnatReady", 1f);
            UploadCats();
            var log = new List<string>(); for (int c = 0; c < CatCount; c++) if (counts[c] > 0) log.Add($"{CatNames[c]} {counts[c]}");
            Debug.Log("[CubeTissue] categories: " + string.Join(", ", log));
        }

        /// <summary>How many named structures are in a category (empty id slots are not counted).</summary>
        public int CountCat(Cat c) => (PartsActive ? m_PartsCounts : m_TissueCounts)[(int)c];

        // ---- the DETAIL page and presets ------------------------------------------------------

        public const int TissuePage = 5;   // kept for callers; DETAIL is now its own floating strip
        const string PresetKey = "anatomycube.preset.";
        AnatomyCubeMenu m_Detail;
        public bool DetailOpen { get; private set; }
        const float DetailW = 0.34f, DetailH = 0.53f;   // round 9: 3D kind icons need taller rows

        /// <summary>
        /// TISSUE DETAIL as a strip floating to the RIGHT of the panel (round 4, owner: "spawn a separate
        /// thing ... floating buttons to the right of the panel ... I don't want to change the panel all
        /// the time"). DETAIL opens and closes it; the panel stays on its page.
        /// </summary>
        public void ToggleDetail() => OpenFly(FlyMore);   // round 8: the fly-out beside the panel has pages (AnatomyCubePanel)

        static readonly (string head, Cat[] cats)[] KindGroups =
        {
            ("SKELETON + JOINTS", new[] { Cat.Bone, Cat.Cartilage, Cat.Ligament, Cat.Capsule }),
            ("MUSCLE", new[] { Cat.Muscle, Cat.Tendon, Cat.Fascia, Cat.Attach }),
            ("BLOOD + LYMPH", new[] { Cat.Artery, Cat.Vein, Cat.Heart, Cat.Lymph }),
            ("NERVOUS SYSTEM", new[] { Cat.Nerve, Cat.Cns, Cat.Sense }),
            ("ORGANS", new[] { Cat.Resp, Cat.Digest, Cat.Urinary, Cat.Repro, Cat.Glands }),
            ("SURFACE + OTHER", new[] { Cat.Skin, Cat.Fat, Cat.Other }),
        };

        /// <summary>A small 3D model for each kind (round 9: "everything is a green dot or nothing ... and a number. Nobody
        /// understands that"): the nearest of the app's procedural icons.</summary>
        static string KindIcon(Cat c)
        {
            switch (c)
            {
                case Cat.Bone: return "bone"; case Cat.Cartilage: case Cat.Capsule: return "joints"; case Cat.Ligament: return "knee";
                case Cat.Muscle: return "muscle"; case Cat.Tendon: case Cat.Attach: return "attach"; case Cat.Fascia: return "fascia";
                case Cat.Artery: return "artery"; case Cat.Vein: return "vein"; case Cat.Heart: return "heart"; case Cat.Lymph: return "lymph";
                case Cat.Nerve: return "nerves"; case Cat.Cns: return "brain"; case Cat.Sense: return "eye";
                case Cat.Resp: return "lungs"; case Cat.Digest: return "stomach"; case Cat.Skin: case Cat.Fat: return "skin";
                case Cat.Other: return "cube";
                default: return "organs";
            }
        }

        /// <summary>Every kind of structure, grouped, each with its 3D model; on / off. Used by the MORE sheet and by the
        /// hand menu's DETAIL page. Returns the y under the last row.</summary>
        float BuildTissueKinds(AnatomyCubeMenu menu, float y)
        {
            foreach (var (head, cats) in KindGroups)
            {
                menu.Heading(head, y + 0.001f, 0f, 0f);
                y -= 0.018f;
                for (int k = 0; k < cats.Length; k++)
                {
                    var c = cats[k];
                    float x = (k % 4 - 1.5f) * 0.0805f;
                    string unavailable = CatNames[(int)c] + " <alpha=#66>(none)";
                    var b = menu.Add(CatNames[(int)c], x, y, 0.079f, () => ToggleCat(c), () => CatOn(c),
                        () => CountCat(c) > 0 ? CatNames[(int)c] : unavailable, 0.03f, AnatomyCubeMenu.Kind.Choice, KindIcon(c));
                    b.Tip = CatTips[(int)c];
                    if (k % 4 == 3 && k < cats.Length - 1) y -= 0.033f;
                }
                y -= 0.036f;
            }
            return y;
        }

        void BuildDetail()
        {
            m_Detail = AnatomyCubeMenu.Create(DetailW, DetailH);
            m_Detail.gameObject.name = "Cube tissue detail";
            var dm = m_Detail;
            dm.AddPage = FlyMore;
            float y = DetailH / 2 - 0.02f;
            dm.Heading("MORE TISSUE  -  every kind of structure, on or off", y + 0.002f); y -= 0.02f;
            y = BuildTissueKinds(dm, y);
            T(dm.Add("ALL", -0.121f, y, 0.078f, AllTissue, () => (TissueCats & AllCats) == AllCats, null, 0.028f, AnatomyCubeMenu.Kind.Choice), "Every kind on (skin as it is).");
            T(dm.Add("NONE", -0.041f, y, 0.078f, NoTissue, () => TissueCats == 0, null, 0.028f, AnatomyCubeMenu.Kind.Choice), "Everything off: then turn on just what you want.");
            T(dm.Add("CLOSE", 0.121f, y, 0.078f, ToggleDetail), "Close this strip.");
            y -= 0.034f;
            dm.Heading("PRESETS  -  save this lens setup (tissue, style, colour, shape, cuts) on the headset", y + 0.002f, 0f, 0f);
            y -= 0.02f;
            for (int k = 0; k < 3; k++)
            {
                int slot = k; float x = (k - 1) * 0.105f;
                T(dm.Add("SAVE", x - 0.026f, y, 0.048f, () => SavePreset(slot), null, () => "SAVE " + (slot + 1), 0.027f), $"Save the current lens setup as preset {slot + 1}.");
                T(dm.Add("LOAD", x + 0.026f, y, 0.05f, () => LoadPreset(slot), null, () => "LOAD " + (slot + 1), 0.027f, AnatomyCubeMenu.Kind.Choice), $"Load preset {slot + 1}.");
            }
            y -= 0.022f;
            dm.LiveLine(() => $"<alpha=#AA>1: {PresetSummary(0)}    2: {PresetSummary(1)}    3: {PresetSummary(2)}", y, 0.0062f, 0.016f);
            FitPage(dm, FlyMore, y - 0.01f);
            dm.BakeIcons(FlyMore);
            BuildFlyPages();
            m_Detail.gameObject.SetActive(false);
        }

        /// <summary>Keep the strip beside the panel's right edge, top-aligned, facing the same way.</summary>
        void UpdateDetail()
        {
            if (m_Detail == null || !DetailOpen || m_Menu == null) return;
            var mt = m_Menu.transform;
            m_Detail.transform.SetPositionAndRotation(mt.TransformPoint(new Vector3(PanelW / 2 + 0.012f + DetailW / 2, PanelH / 2 - DetailH / 2, 0f)), mt.rotation);
        }

        // Round 10 (owner: "save/load is broken: I save one configuration and loading gives another"): two faults. Loading a
        // SLICE preset while the lens was already a slice turned the slice to the NEXT plane (SetShape's own press-again
        // behaviour), and a preset kept only the lens, not the view and skin around it. A preset is now the whole setup:
        // tissue|style|colour|shape|plane|filled|view|skin|glass bones|sides|lens size|lens position on the body (x;y;z).
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        string PresetString()
        {
            var lp = BodyT.InverseTransformPoint(m_Cube.position);
            return string.Join("|", TissueCats, Style, Segment, (int)LensShape, m_SliceAxis, FilledCuts ? 1 : 0, View, Skin, GlassBones ? 1 : 0, SideMode ? 1 : 0,
                RequestedSize.ToString("0.####", Inv), $"{lp.x.ToString("0.####", Inv)};{lp.y.ToString("0.####", Inv)};{lp.z.ToString("0.####", Inv)}");
        }

        public void SavePreset(int slot)
        {
            try { PlayerPrefs.SetString(PresetKey + slot, PresetString()); PlayerPrefs.Save(); } catch (Exception) { }
            Notify($"PRESET {slot + 1} saved: {LensName}, {StyleNames[Style]}, {ShapeName}", false);
        }

        public bool LoadPreset(int slot)
        {
            string s = "";
            try { s = PlayerPrefs.GetString(PresetKey + slot, ""); } catch (Exception) { }
            var f = s.Split('|');
            if (f.Length < 6 || !int.TryParse(f[0], out int cats)) { Notify($"preset {slot + 1} is empty: SAVE it first", true); return false; }
            StopStory();
            bool full = f.Length >= 12;
            // The view first: ALL MESHES sets its own tissue and skin, which the preset then overrides.
            if (full && int.TryParse(f[6], out int view) && view != View) SetView(view);
            int.TryParse(f[3], out int shape); int.TryParse(f[4], out int axis);
            var sh = (Shape)Mathf.Clamp(shape, 0, 5);
            if (sh == Shape.Slice && LensShape == Shape.Slice) LensShape = Shape.Box;   // so SetShape(Slice) does not step the plane
            SetShape(sh);
            if (sh == Shape.Slice) { m_SliceAxis = Mathf.Clamp(axis, 0, 2); m_WireFilter.sharedMesh = m_Wires[5 + m_SliceAxis]; UploadLens(); }
            int.TryParse(f[1], out int style); int.TryParse(f[2], out int seg);
            SetStyle(style); SetSegment(seg);
            SetFilledCuts(f[5] == "1");
            SetCats(cats);
            if (full)
            {
                if (int.TryParse(f[7], out int skin)) { m_StorySkinAuto = false; SetSkin(skin); }
                SetGlassBones(f[8] == "1");
                if ((f[9] == "1") != SideMode) SetSideMode(f[9] == "1");
                if (float.TryParse(f[10], System.Globalization.NumberStyles.Float, Inv, out float size)) { RequestedSize = Mathf.Clamp(size, MinSize, MaxSize); m_HoldSize = false; }
                var p = f[11].Split(';');
                if (p.Length == 3 && float.TryParse(p[0], System.Globalization.NumberStyles.Float, Inv, out float x)
                    && float.TryParse(p[1], System.Globalization.NumberStyles.Float, Inv, out float y) && float.TryParse(p[2], System.Globalization.NumberStyles.Float, Inv, out float z))
                    m_Cube.position = BodyT.TransformPoint(new Vector3(x, y, z));
                // SetSegment turns SIDES off when it changes the colour: the saved SIDES wins.
                if ((f[9] == "1") != SideMode) SetSideMode(f[9] == "1");
            }
            Notify($"PRESET {slot + 1}: {LensName}, {StyleNames[Style]}, {ShapeName}", false);
            return true;
        }

        string PresetSummary(int slot)
        {
            string s = "";
            try { s = PlayerPrefs.GetString(PresetKey + slot, ""); } catch (Exception) { }
            var f = s.Split('|');
            if (f.Length < 6 || !int.TryParse(f[0], out int cats)) return "empty";
            int saved = TissueCats; TissueCats = cats; string n = LensName; TissueCats = saved;
            int.TryParse(f[1], out int st);
            return n.Length > 22 ? n.Substring(0, 20) + ".." : n + (st >= 0 && st < StyleNames.Length ? " " + StyleNames[st] : "");
        }
    }
}
