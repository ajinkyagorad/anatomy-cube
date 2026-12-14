using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>
    /// Anatomy Cube: a life-size body and a lens you move around it - inside the lens, the
    /// full-resolution original anatomy, filtered to the tissue you choose, drawn in one of
    /// twelve styles and four colourings. Around it, a low-resolution reference (the skeleton,
    /// the whole low-resolution anatomy, optionally the skin). A clicked structure is SPOTLIT:
    /// drawn whole at full resolution while the rest dims. And narrated phenomenon demos
    /// (AnatomyCubeStory) that animate the real meshes.
    ///
    /// Frame rate is the hard rule (owner: never below 70 FPS; below 60 the store rejects it).
    ///  1. OFFLINE  - DataPipeline/cube/build_cube_chunks.py: kd-tree chunks of at most 3,000
    ///     triangles, 12-byte vertices with smooth normals (format v2).
    ///  2. BUDGET   - AnatomyCubeGovernor's budget is the WHOLE frame's triangles. The reference
    ///     body is planned first (skin, then full-view systems are shed when it does not fit),
    ///     the lens gets what is left and its size adapts to that. The panel shows the meter.
    ///  3. GPU      - a chunk the lens cannot touch is drawn with the _FAST shader variant (no
    ///     clip, no discard), so the Quest's early depth pass stays on and hidden layers cost
    ///     nothing; only chunks the lens cuts (or the eye-to-lens tunnel crosses) clip.
    ///  4. CONTROL  - the governor watches real frames and GPU time every 0.25 s and trades
    ///     see-through styles, skin, triangle budget, foveation and resolution.
    ///
    /// Input lives in AnatomyCubeInput.cs, the self-test in AnatomyCubeSelfTest.cs.
    /// </summary>
    public partial class AnatomyCubeSection : MonoBehaviour
    {
        const string Folder = "anatomy-cube";
        const int Stride = 12;   // chunk format v2
        static readonly string[] Files =
        {
            "01-skeletal-system", "02-muscular-insertions", "03-joints", "04-muscular-system",
            "05-cardiovascular-system", "06-lymphoid-organs", "07-nervous-system-sense-organs",
            "08-visceral-systems",
        };
        static readonly string[] SystemShort = { "bone", "insertions", "joints", "muscle", "vessels", "lymph", "nerves", "organs" };
        // Tissue materials: tint, gloss, specular. Bone is a warm ivory, muscle a wet deep red.
        static readonly Color[] Tints =
        {
            new Color(0.93f, 0.87f, 0.74f), new Color(0.92f, 0.78f, 0.6f), new Color(0.7f, 0.85f, 0.92f),
            new Color(0.74f, 0.2f, 0.17f), new Color(0.82f, 0.14f, 0.16f), new Color(0.55f, 0.82f, 0.5f),
            new Color(0.96f, 0.85f, 0.45f), new Color(0.86f, 0.55f, 0.58f),
        };
        static readonly Vector2[] GlossSpec =
        {
            new Vector2(18f, 0.22f), new Vector2(30f, 0.3f), new Vector2(40f, 0.35f), new Vector2(42f, 0.38f),
            new Vector2(50f, 0.45f), new Vector2(30f, 0.3f), new Vector2(36f, 0.3f), new Vector2(46f, 0.42f),
        };

        /// <summary>What the lens shows: a set of systems.</summary>
        public struct Lens
        {
            public string Name; public int Mask;
            public Lens(string n, int m) { Name = n; Mask = m; }
        }
        // Presets (the left stick's TISSUE row, the Y button, the activation API's "tissue"): category
        // masks (AnatomyCubeTissue.Cat). The TISSUE row and the DETAIL page set any mix.
        public static readonly Lens[] Lenses =
        {
            new Lens("ALL TISSUE", AllCats),
            new Lens("BONE + JOINTS", B(Cat.Bone, Cat.Cartilage, Cat.Ligament, Cat.Capsule)),
            new Lens("MUSCLES", B(Cat.Muscle, Cat.Tendon, Cat.Fascia, Cat.Attach)),
            new Lens("VESSELS", B(Cat.Artery, Cat.Vein, Cat.Heart)),
            new Lens("NERVES + SENSES", B(Cat.Nerve, Cat.Cns, Cat.Sense)),
            new Lens("ORGANS", B(Cat.Heart, Cat.Lymph, Cat.Resp, Cat.Digest, Cat.Urinary, Cat.Repro, Cat.Glands, Cat.Fat, Cat.Other)),
        };

        public enum Shape { Box, Sphere, Hexagon, Octahedron, Dodecahedron, Slice }
        public static readonly string[] ShapeNames = { "BOX", "SPHERE", "HEXAGON", "OCTAHEDRON", "DODECAHEDRON", "SLICE" };
        public static readonly string[] SliceAxes = { "CORONAL", "AXIAL", "SAGITTAL" };
        public static readonly string[] StyleNames =
            { "SOLID", "X-RAY", "GLASS", "HOLOGRAM", "CEL", "CLAY", "NORMALS", "DEPTH", "CONTOUR", "SLICES", "SECTION", "INK" };
        static readonly bool[] SeeThrough = { false, true, true, true, false, false, false, false, false, false, true, false };
        // Round 4: ANATOMICAL replaces BY TISSUE - every structure in its own anatomical colour.
        public static readonly string[] SegmentNames = { "ANATOMICAL", "BY STRUCTURE", "LEFT / RIGHT", "LAYERS" };
        // ALL MESHES (round 3): the skeleton, the skin (glass by default) and every tissue in the lens.
        // The decimated whole-body model (FULL LOD) is internal only: owner, round 3, "a poor
        // representation for consumers"; it is reachable from the activation API as view "full-lod".
        public static readonly string[] ViewNames = { "SKELETON", "ALL MESHES", "LENS ONLY", "FULL LOD (internal)", "BODYPARTS3D" };
        public static readonly string[] SkinNames = { "SKIN OFF", "SKIN GLASS", "SKIN SOLID" };
        // Full view: the order systems are shed in when the budget is short (organs stay longest).
        static readonly int[] FullShedOrder = { 1, 2, 5, 3, 4, 6 };

        public int DrawBudget = 600;
        int m_LastStory = -1;
        public bool SideMode { get; private set; }
        /// <summary>WHAT HAPPENS: the resting structures as glass, so the active ones show through (round 4; on by default).</summary>
        /// <summary>SEE INSIDE level (round 5: "multiple levels of see inside ... instead of manually choosing
        /// the shader, it should just be the button"): 0 OFF, 1 LIGHT (faint glass), 2 DENSE (default:
        /// denser hollow glass), 3 HOLLOW (round 16, owner: "if I choose even hollow, the opaque still is opaque": the parts being
        /// explained are glass too, so what is inside them - the lens and retina in the eye - shows).</summary>
        public int StorySeeLevel = 3;   // round 16c (owner: "by default, have it hollow"): HOLLOW is the default
        public static readonly string[] SeeLevelNames = { "OFF", "LIGHT", "DENSE", "HOLLOW" };
        int m_LessonSeeLevel = 0;
        int CurrentSeeLevel => FullDetailLesson ? m_LessonSeeLevel : StorySeeLevel;
        public bool StoryHollow => CurrentSeeLevel == 3;
        public bool StorySeeThrough => CurrentSeeLevel > 0;
        Material m_SkinLensMat, m_RefLensMat;
        bool m_StoryGlassApplied;
        /// <summary>X-RAY THROUGH (round 11): nothing resting is drawn between the eye and the parts being explained.</summary>
        public bool XrayThrough;
        /// <summary>The low-res skeleton inside the lens when BONE is not one of its tissues (on by default).</summary>
        public bool BoneGuide = true;
        /// <summary>The reference between the eye and the lens: 0 cut away, 1 glass (default), 2 solid.</summary>
        public int TunnelMode = 1;
        /// <summary>Round 9: the lens can be put away (HIDE LENS); the body is then drawn whole. Grabbing nothing brings it back:
        /// the LENS button does.</summary>
        public bool LensHidden { get; set; }
        int m_StoryThin; float m_StorySlowFor, m_StoryFastFor;   // the sequence frame guard (0 = everything drawn)
        public int StoryThinning => m_StoryThin;
        static readonly string[] TunnelNames = { "CUT AWAY", "GLASS", "SOLID" };
        public bool GlassBones { get; private set; } = true;   // round 5: glass bones by default
        TextMeshPro m_SideL, m_SideR;
        bool m_StoryApplying;   // a sequence step is setting the lens: do not stop the sequence for it
        public float RequestedSize = 0.18f;   // edge length, metres
        public float MinSize = 0.04f, MaxSize = 1.20f;
        public const int MinLensBudget = 30_000, LensReserve = 60_000;
        /// <summary>Debug only: mirror X. The chunk files are already in Unity's handedness.</summary>
        public bool FlipX;

        struct Chunk
        {
            public Vector3 Min, Max;
            public int Verts, Tris;
            public long VertOff, IdxOff;
            public Mesh Mesh;
            public int LastUsed, Categories; // zero until indexed
        }

        class SystemData
        {
            public byte[] Bytes;
            public Chunk[] Chunks;
            public Material Mat, Fast, Story, Overlay, Ghost, Sub, SubGhost;   // lens-clipped, no-clip (cull back), sequence, sequence x-ray overlay, sequence see-through
            public ushort[][] ChunkIds;         // which structures each chunk holds (background scan)
        }

        readonly List<SystemData> m_Systems = new List<SystemData>();
        // The low-resolution reference: decimated skeleton and the skin of the regions system.
        readonly List<SystemData> m_Shells = new List<SystemData>();
        // FULL ANATOMY: every system decimated about 70x (full-NN-*.chk), drawn with the skeleton
        // shell as its bone.
        readonly List<SystemData> m_Full = new List<SystemData>();
        // MID (round 5, owner: "some optimized mesh size ... not the highest optimized but mid optimized"):
        // every system at about 30 % of its triangles, structures under 800 triangles exact
        // (mid-NN-*.chk). Sequences draw from it; the lens, caps and spotlight stay full resolution.
        readonly List<SystemData> m_Mid = new List<SystemData>();
        // Endocrine lessons use a small set of exact targets. Choose the tier before
        // building the chunk list and keep it stable until every draw is finished.
        // RunScenario selects chunk IDs before it sets m_StoryActive. Keep
        // the ID table and the vertex buffer on the same tier throughout.
        // A circulating bolus lights successive vessel groups. Do not duplicate
        // the complete venous and arterial tree as resting glass at every cue.
        bool CirculationLesson => !UsingPartsLesson && (m_StorySource?.Id=="hormone-vasopressin" || m_StorySource?.Id=="hormone-insulin");
        bool FullDetailLesson => m_StorySource?.Category == "hormones" || m_StorySource?.Category == "treatments";
        SystemData Geo(int s) => UsingPartsLesson ? m_PartsLessonBank : !FullDetailLesson && m_Mid.Count == m_Systems.Count && m_Mid[s].ChunkIds != null ? m_Mid[s] : m_Systems[s];
        public bool StoryMidTier => !FullDetailLesson && m_Mid.Count == m_Systems.Count && m_Systems.Count > 0 && m_Mid[0].ChunkIds != null;
        readonly Material[] m_SpotMats = new Material[8];
        readonly Dictionary<int, string> m_Names = new Dictionary<int, string>();
        // Round 10 field report (67 FPS while zooming, "must be >= 71"; "not sharp any more"): sharpness is never traded -
        // no resolution or foveation rungs - and the budget probes upward more carefully: a lower ceiling, a longer memory
        // of the budget that failed, and back to 90 % (not 95 %) of it.
        readonly AnatomyCubeGovernor m_Governor = new AnatomyCubeGovernor { SharpnessRungs = false, MinBudget = 100_000, MaxBudget = 450_000, BudgetStep = 20_000, CeilingMemory = 90f, CeilingFactor = 0.9f };
        /// <summary>Fixed foveation for the cube: light (0.25), so text and the panel edges stay sharp (the default was 0.5).</summary>
        public const float CubeFoveation = 0.25f;
        Transform m_Body;
        bool m_HoldSize;   // self-test pins the size; adaptation is off while it measures
        Transform m_Cube;
        TextMeshPro m_Label;
        Vector3 m_BodyMin = new Vector3(-0.3f, 0f, -0.2f), m_BodyMax = new Vector3(0.3f, 1.85f, 0.2f);

        int m_Lens;
        public Shape LensShape { get; private set; }
        int m_SliceAxis;
        // Style and colouring are remembered per shape.
        readonly int[] m_ShapeStyle = new int[6], m_ShapeSegment = new int[6];
        public int Style => m_ShapeStyle[(int)LensShape];
        public int Segment => m_ShapeSegment[(int)LensShape];
        public int View { get; private set; }
        public int Skin { get; private set; }
        bool m_SeeThroughApplied, m_GovernorActive, m_GovernorLate; float m_LastCpuWaitMs = -1f, m_LastCpuRenderMs = -1f;
        string m_Notice = ""; float m_NoticeUntil;

        // Budget bookkeeping, per frame.
        int m_ContextTris, m_LensBudget, m_SpotTris, m_StoryLensTris;
        int m_FullMask; bool m_SkinShed, m_RefShed;
        readonly int[] m_LensSystemTris = new int[8];
        public float BudgetUsed => m_Governor.Budget > 0 ? (m_ContextTris + m_SubmittedTris + m_SpotTris) / (float)m_Governor.Budget : 0f;
        public bool LensLimited => !m_StoryActive && m_Size < RequestedSize * 0.95f;

        // Spotlight: one structure drawn whole at full resolution (filtered index buffers).
        public int SpotId { get; private set; }
        readonly List<(int system, int chunk, Mesh mesh, int tris)> m_SpotMeshes = new List<(int, int, Mesh, int)>();
        TextMeshPro m_SpotLabel;
        Vector3 m_SpotCentre;

        float m_Size;
        int m_Frame, m_SubmittedTris, m_Draws, m_Meshes, m_LoadedBytes;
        AnatomyCubeMenu m_Menu;
        readonly AnatomyCubeStory m_PrimaryStory = new AnatomyCubeStory();
        readonly List<AnatomyCubeStory.Scenario> m_Scenarios = new List<AnatomyCubeStory.Scenario>();
        /// <summary>Round 9 (owner: "the small intestines are jagged, broken meshes ... the animations are incomplete"):
        /// sequences not ready are left out of the release (files kept; -cubeAllSequences loads them for work).</summary>
        static readonly string[] HeldBack = { "digestion", "hearing" };   // round 11: HEARING lost its ear parts in the licence clearance
        AnatomyCubeStory.Scenario m_StorySource;   // the scenario as authored (m_Story.Current may be its narrated copy)
        bool m_StoryActive, m_IndexReady, m_Narration = true, m_Muted;
        // Demo meshes: each chunk that holds a demo structure, re-indexed to ONLY the demo's
        // triangles, so a nerve costs its own triangles and is always full resolution.
        readonly List<(int system, int chunk)> m_StoryChunks = new List<(int, int)>();
        readonly List<(int system, int chunk, Mesh mesh, int tris)> m_StoryMeshes = new List<(int, int, Mesh, int)>();
        int m_StoryBuilt;
        HashSet<int> m_StoryIdSet;
        readonly Mesh[] m_Wires = new Mesh[8];   // box, sphere, hexagon, octahedron, dodecahedron, 3 slice axes
        MeshFilter m_WireFilter;
        MeshRenderer m_WireRenderer;
        TextMeshPro m_StoryLabel;
        AudioSource m_Voice;
        AnatomyCubeActivation m_Activation;
        float m_FrameAvg, m_FrameMax, m_LogClock, m_LastFrameMs, m_LastGpuMs = -1f, m_LastCpuMs = -1f;
        int m_FrameCount;
        readonly FrameTiming[] m_Timing = new FrameTiming[1];
        string m_Status = "loading";
        // Which part is active: what fills the lens, and the structure at its centre.
        string m_CentreName = ""; float m_CentreClock;

        public int SubmittedTriangles => m_SubmittedTris;
        public int ContextTriangles => m_ContextTris;
        public int Draws => m_Draws;
        public float Size => m_Size;
        public int TriangleBudget => m_Governor.Budget;
        public AnatomyCubeGovernor Governor => m_Governor;
        public bool Ready => m_Systems.Count == Files.Length && m_Shells.Count == 2;
        public Transform Cube => m_Cube;
        public Transform BodyAnchor => m_Body;
        public string ShapeName => LensShape == Shape.Slice ? "SLICE " + SliceAxes[m_SliceAxis] : ShapeNames[(int)LensShape];
        public bool StoryActive => m_StoryActive;
        public AnatomyCubeStory Story => m_Story;
        public bool IndexReady => m_IndexReady;
        public bool Muted => m_Muted;
        /// <summary>The narrator only (round 4: "it should be narration based sound button, not the global sound"). SOUND stays the master.</summary>
        public bool VoiceOff { get; private set; }
        public void ToggleVoice()
        {
            VoiceOff = !VoiceOff;
            if (m_Voice != null) m_Voice.mute = m_Muted || VoiceOff;
            if (VoiceOff) AnatomyCubeTts.Stop();
            Notify(VoiceOff ? "VOICE OFF: captions only" : "VOICE ON", false);
        }
        public IReadOnlyList<AnatomyCubeStory.Scenario> Scenarios => m_Scenarios;

        const int MeshCacheLimit = 1600;
        int m_MeshBuildsPerFrame = 24;

        /// <summary>One line naming everything that is active: shown on the panel and above the lens.</summary>
        public string ModeLine =>
            $"{ShapeName}  |  {StyleNames[EffectiveStyle]}  |  {SegmentNames[Segment]}  |  {LensName}  |  {ViewNames[View]}" +
            (Skin > 0 ? "  |  " + SkinNames[Skin] : "") + (Remote ? $"  |  ENLARGED {RemoteMagnification:F1}x" : "") + (SideMode ? "  |  L/R" : "") + (GlassBones ? "  |  GLASS BONES" : "");

        /// <summary>What is active right now: the systems filling the lens, the structure at its centre, the spotlight, the demo step.</summary>
        public string ActiveLine
        {
            get
            {
                if (m_StoryActive) return "<color=#9FE8FF>LIT NOW:</color> " + AnatomyLibrary.Ascii(string.Join(", ", m_Story.ActiveNames(4)), 140);
                string s = "<color=#9FE8FF>IN LENS:</color> " + LensShares();
                if (!string.IsNullOrEmpty(m_CentreName)) s += "\n<color=#9FE8FF>CENTRE:</color> " + m_CentreName;
                if (SpotId > 0) s += "   <color=#FFFFFF>SPOTLIGHT: " + StructureName(SpotId) + "</color>";
                return s;
            }
        }

        string LensShares()
        {
            int total = 0; foreach (int t in m_LensSystemTris) total += t;
            if (total == 0) return "nothing";
            var parts = new List<(int pct, string name)>();
            for (int s = 0; s < 8; s++) if (m_LensSystemTris[s] * 100 / total >= 5) parts.Add((m_LensSystemTris[s] * 100 / total, SystemShort[s]));
            parts.Sort((a, b) => b.pct.CompareTo(a.pct));
            return string.Join("  ", parts.ConvertAll(p => $"{p.name} {p.pct}%"));
        }

        int EffectiveStyle => SeeThrough[Style] && !m_Governor.GhostAllowed ? 0 : Style;

        IEnumerator Start()
        {
            StartCoroutine(CheckEntitlement());   // store builds only (AnatomyCubeEntitlement)
            ConfigurePrimaryAtlas(Resources.Load<TextAsset>("BodyPartsOnly"));
            m_FirstLaunchAtStart = !NoticeSeen();
            if (!BodyPartsOnly) StartCoroutine(PlayIntro());          // round 11: the opening plays while the body loads (AnatomyCubeIntro)
            XrFrameLock.FoveationOverride = CubeFoveation;   // from the first frame, not only once the governor acts
            m_Size = RequestedSize;
            // The governor needs real compositor-paced frames. In the editor (and the batch
            // captures) frame times say nothing about a headset, so it only runs on a device
            // unless forced with -cubeGovernor.
            // (0.2.62: also in every Android player. The app ships only to the headset, and in 0.2.60 the Cellular guard read
            //  "full detail" at 31 FPS, which only an inactive governor explains - see Govern for the late switch-on.)
            m_GovernorActive = XRSettings.isDeviceActive || (Application.platform == RuntimePlatform.Android && !Application.isEditor) || HasArg("-cubeGovernor");
            Debug.Log($"[CubeMetrics] governor at start: XR device active {XRSettings.isDeviceActive}, platform {Application.platform}, governor {(m_GovernorActive ? "on" : "off")}");
            Debug.Log($"[FrameGuard] at start: {(CellGuardOn ? "on" : "off (no XR device; -cellGuard forces it)")}, target {m_Guard.TargetMs:0.0} ms GPU, viewport scale down to {m_Guard.MinScale:0.00}");
            BuildCubeObject();
            SetShape(Shape.Box);
            m_Activation = new AnatomyCubeActivation(this);

            m_Body = new GameObject("CubeBody").transform;
            var shader = Shader.Find("Anatomy/CubeSection");
            var shellShader = Shader.Find("Anatomy/CubeShell");
            if (shader == null || shellShader == null) { m_Status = "shader missing"; Debug.LogError("[Cube] cube shaders not resolvable"); yield break; }

            // Shells first: they are 3 MB and give the user a body to aim at within a second.
            string[] shellFiles = { "shell-skeleton", "shell-skin" };
            for (int i = 0; i < shellFiles.Length; i++)
            {
                SystemData sd = null;
                yield return Load(shellFiles[i], $"loading body {i + 1}/2", d => sd = d);
                if (sd == null) yield break;
                sd.Mat = new Material(shellShader) { name = "CubeShell " + shellFiles[i] };
                sd.Fast = new Material(sd.Mat) { name = "CubeShell fast " + shellFiles[i] };
                sd.Fast.EnableKeyword("_FAST");
                if (i == 0)
                {
                    foreach (var m in new[] { sd.Mat, sd.Fast })
                    {
                        m.SetColor("_Tint", Tints[0]); m.SetFloat("_Gloss", 18f); m.SetFloat("_Spec", 0.22f);
                        m.renderQueue = (int)RenderQueue.Geometry;
                    }
                    m_BodyMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue); m_BodyMax = -m_BodyMin;
                    foreach (var c in sd.Chunks) { m_BodyMin = Vector3.Min(m_BodyMin, c.Min); m_BodyMax = Vector3.Max(m_BodyMax, c.Max); }
                }
                m_Shells.Add(sd);
            }
            SetSkin(0);
            RecenterBody();
            PlaceCubeNearBody();
            BuildMenu();
            PlaceMenu();
            StartCoroutine(RecenterWhenTracked());
            yield return LoadNames();
            if (!BodyPartsOnly) StartCoroutine(LoadPhenomena());

            for (int i = 0; i < Files.Length; i++)
            {
                SystemData sd = null;
                yield return Load(Files[i], $"loading detail {i + 1}/{Files.Length}", d => sd = d);
                if (sd == null) yield break;
                sd.Mat = SystemMaterial(shader, i, "CubeSection " + Files[i], fast: false, cull: CullMode.Off);
                sd.Fast = SystemMaterial(shader, i, "CubeSection fast " + Files[i], fast: true, cull: CullMode.Back);
                sd.Story = SystemMaterial(shader, i, "CubeStory " + Files[i], fast: true, cull: CullMode.Off);
                sd.Story.SetFloat("_StoryMat", 1f);
                // The x-ray / ghost overlay: the same meshes, additive, seen through everything.
                sd.Overlay = SystemMaterial(shader, i, "CubeStory overlay " + Files[i], fast: true, cull: CullMode.Back);
                sd.Overlay.SetFloat("_StoryMat", 1f); sd.Overlay.SetFloat("_Overlay", 1f);
                sd.Overlay.SetFloat("_SrcBlend", (float)BlendMode.One); sd.Overlay.SetFloat("_DstBlend", (float)BlendMode.One);
                sd.Overlay.SetFloat("_ZWrite", 0f); sd.Overlay.SetFloat("_ZTest", (float)CompareFunction.Always);
                sd.Overlay.renderQueue = (int)RenderQueue.Transparent + 20;
                // SEE INSIDE: the same meshes again; only the resting structures survive its vertex stage.
                sd.Ghost = SystemMaterial(shader, i, "CubeStory see-through " + Files[i], fast: true, cull: CullMode.Back);
                sd.Ghost.SetFloat("_StoryMat", 1f); sd.Ghost.SetFloat("_StoryGhost", 1f);
                SetBlend(sd.Ghost, true);
                sd.Ghost.renderQueue = (int)RenderQueue.Transparent + 10;
                // SUB-CUBE: the clipping variant (never the fast one), only for the few chunks of a tiny live part.
                sd.Sub = SystemMaterial(shader, i, "CubeStory sub-cube " + Files[i], fast: false, cull: CullMode.Back);
                sd.Sub.SetFloat("_StoryMat", 1f); sd.Sub.SetFloat("_SubCube", 1f);
                // Round 11 (owner: "the eye scene's last zoom shows only one mesh - show the whole eyeball in context"): the boxes
                // draw the resting parts in their region too, as glass, after the solid explained parts.
                sd.SubGhost = SystemMaterial(shader, i, "CubeStory box see-through " + Files[i], fast: false, cull: CullMode.Back);
                sd.SubGhost.SetFloat("_StoryMat", 1f); sd.SubGhost.SetFloat("_SubCube", 1f); sd.SubGhost.SetFloat("_StoryGhost", 1f);
                SetBlend(sd.SubGhost, true); sd.SubGhost.renderQueue = (int)RenderQueue.Transparent + 11;
                m_Systems.Add(sd);
                yield return null;
            }
            // Round 10 (owner: "skin shows broken patches/holes ... when zooming ... when zoomed it must be intact"): the skin
            // INSIDE the lens is its own fine model (450k triangles, one closed surface, DataPipeline/cube/remesh_skin.py);
            // only the chunks the lens touches draw. Optional: without it the lens uses the body's skin.
            if (!BodyPartsOnly) yield return Load("lens-skin", "loading skin detail", d => m_LensSkin = d, optional: true);
            // Round 12: a 36k-triangle copy of the skin for a sequence's automatic glass outline (the 110k skin took a third of
            // the frame budget away from the boxes). Optional; the user's own SKIN choice keeps the full skin.
            if (!BodyPartsOnly) yield return Load("story-skin", "loading skin outline", d => m_StorySkin = d, optional: true);
            if (m_StorySkin != null && m_Shells.Count == 2) { m_StorySkin.Mat = m_Shells[1].Mat; m_StorySkin.Fast = m_Shells[1].Fast; }
            if (!BodyPartsOnly && m_LensSkin == null) Debug.LogWarning("[Cube] lens-skin unavailable: the lens uses the body skin");
            // The full-anatomy view is optional: a missing file only disables that view.
            for (int i = 0; !BodyPartsOnly && i < Files.Length; i++)
            {
                SystemData sd = null;
                yield return Load("full-" + Files[i], $"loading full view {i + 1}/{Files.Length}", d => sd = d, optional: true);
                if (sd == null) { m_Full.Clear(); Debug.LogWarning("[Cube] full anatomy view unavailable"); break; }
                sd.Mat = SystemMaterial(shader, i, "CubeFull " + Files[i], fast: false, cull: CullMode.Off);
                sd.Fast = SystemMaterial(shader, i, "CubeFull fast " + Files[i], fast: true, cull: CullMode.Back);
                sd.Mat.SetFloat("_Context", 1f); sd.Fast.SetFloat("_Context", 1f);
                m_Full.Add(sd);
            }
            for (int i = 0; !BodyPartsOnly && i < Files.Length; i++)
            {
                SystemData sd = null;
                yield return Load("mid-" + Files[i], $"loading sequence meshes {i + 1}/{Files.Length}", d => sd = d, optional: true);
                if (sd == null) { m_Mid.Clear(); Debug.LogWarning("[Cube] mid tier unavailable: sequences use full resolution"); break; }
                m_Mid.Add(sd);
            }
            ApplyScheme(force: true);
            // Round 14 (owner: peeking inside the model with the head dropped the frame rate): nothing nearer the eye than 12 cm is
            // drawn (closer than the headset can focus); see CubeSection / CubeShell.
            Shader.SetGlobalFloat("_NearFade", 0.12f);
            // Round 15: the panel style the user chose last time (GLASS by default).
            try { int th = PlayerPrefs.GetInt("anatomycube.panelTheme", 0); if (th != 0 && !HasArg("-cubeSelfTest") && !HasArg("-cubeStore")) AnatomyCubeMenu.SetTheme(th); } catch (System.Exception) { }
            m_Status = "ready";
            bool firstLaunch = !NoticeSeen();
            ShowFirstLaunchNotice();
            if (!BodyPartsOnly) { QueueFirstTour(); StartCoroutine(LoadTour()); }
            // Round 11 (owner: "we probably only need the hand panel ... hide the main menu panel completely for one test (keep a
            // small button to bring it back)"): after the first launch the big panel starts hidden; ? HELP > BIG PANEL brings it.
            if (!firstLaunch && !HasArg("-cubeSelfTest") && !HasArg("-cubeStore") && m_Menu != null) m_Menu.gameObject.SetActive(false);
            StartCoroutine(BuildIndex());
            if (BodyPartsOnly) { Debug.Log("[Cube] BodyParts3D viewer ready"); yield break; }
            if (HasArg("-cellModuleTest")) s_ModulesHold = true;   // (the self-test first checks the state without a module)
            StartCoroutine(ModulesStart());   // ADD-ON MODULES: the module files already on the headset (AnatomyCubeModules)
            StartCoroutine(IapStart());       // 0.2.62: store builds ask Meta for the add-on's purchase and file (AnatomyCubeAddonStore)
            if (ShipMotion || HasArg("-cubeMotion")) StartCoroutine(LoadMotion());   // round 11: MOTION and its data are not in this release
            string st = Arg("-cubeSelfTest"); if (st != null) StartCoroutine(SelfTest(st));
            string vd = Arg("-cubeVideo"); if (vd != null) StartCoroutine(VideoRun(vd, Arg("-cubeVideoIds") ?? "all"));
            string storeDir = Arg("-cubeStore"); if (storeDir != null) StartCoroutine(StoreRun(storeDir));
            string measure = Arg("-cubeMeasure"); if (measure != null) StartCoroutine(MeasureRun(measure));
            Debug.Log($"[Cube] ready: {m_Systems.Count} systems, {TotalChunks()} chunks, {m_LoadedBytes / 1048576f:F0} MB, " +
                      $"{m_Names.Count} names, full view {(m_Full.Count == Files.Length ? "on" : "off")}, governor {(m_GovernorActive ? "on" : "off (no XR device)")}");
        }

        static Material SystemMaterial(Shader shader, int system, string name, bool fast, CullMode cull)
        {
            var m = new Material(shader) { name = name };
            m.SetColor("_Tint", Tints[system]);
            m.SetFloat("_Gloss", GlossSpec[system].x); m.SetFloat("_Spec", GlossSpec[system].y);
            m.SetFloat("_Cull", (float)cull);
            if (fast) m.EnableKeyword("_FAST");
            return m;
        }

        int TotalChunks() { int n = 0; foreach (var s in m_Systems) n += s.Chunks.Length; return n; }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }

        static bool HasArg(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;

        /// <summary>The URL of a file under StreamingAssets/anatomy-cube/: from a mounted add-on module when one holds that path
        /// (AnatomyCubeModules), else from the APK / StreamingAssets as always.</summary>
        static string Uri(string file)
        {
            if (s_ModuleFiles.Count > 0 && s_ModuleFiles.TryGetValue(file, out var abs)) return ModuleUri(abs);
            string path = Path.Combine(Application.streamingAssetsPath, Folder, file);
            return path.Contains("://") ? path : "file://" + path;
        }

        IEnumerator Load(string file, string label, Action<SystemData> done, bool optional = false)
        {
            using (var req = UnityWebRequest.Get(Uri(file + ".chk")))
            {
                req.downloadHandler = new DownloadHandlerBuffer();
                var op = req.SendWebRequest();
                while (!op.isDone) { m_Status = $"{label} {(int)(req.downloadProgress * 100)}%"; yield return null; }
                if (req.result != UnityWebRequest.Result.Success)
                {
                    if (optional) { done(null); yield break; }
                    m_Status = "load failed: " + file;
                    Debug.LogError($"[Cube] {file}: {req.error}");
                    yield break;
                }
                var sd = new SystemData { Bytes = req.downloadHandler.data };
                if (!ParseIndex(sd))
                {
                    m_Status = "old data: " + file;
                    Debug.LogError($"[Cube] {file}: not chunk format v2 (rebuild with build_cube_chunks.py)");
                    if (optional) done(null);
                    yield break;
                }
                m_LoadedBytes += sd.Bytes.Length;
                done(sd);
            }
        }

        /// <summary>names.tsv: "id TAB name" per structure, from the atlas the chunks were cut from.</summary>
        IEnumerator LoadNames()
        {
            using (var req = UnityWebRequest.Get(Uri("names.tsv")))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Debug.LogWarning("[Cube] names.tsv: " + req.error); yield break; }
                foreach (var line in req.downloadHandler.text.Split('\n'))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0 && int.TryParse(line.Substring(0, tab), out int id))
                        m_Names[id] = AnatomyLibrary.Ascii(line.Substring(tab + 1).Trim());
                }
            }
        }

        /// <summary>
        /// The demos: phenomena/index.json lists anatomy-activation/1 scripts; each narrated
        /// step has voice/&lt;id&gt;/&lt;step&gt;.ogg (Kokoro "bm_george", the British narrator Eureka
        /// uses). The built-in C# demos are the fallback when the folder is missing.
        /// </summary>
        IEnumerator LoadPhenomena()
        {
            string index = null;
            using (var req = UnityWebRequest.Get(Uri("phenomena/index.json")))
            {
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success) index = req.downloadHandler.text;
            }
            var list = index != null ? JsonUtility.FromJson<IndexDto>(index) : null;
            if (list?.files != null)
                foreach (var f in list.files)
                {
                    using (var req = UnityWebRequest.Get(Uri("phenomena/" + f)))
                    {
                        yield return req.SendWebRequest();
                        if (req.result != UnityWebRequest.Result.Success) { Debug.LogWarning($"[CubeStory] {f}: {req.error}"); continue; }
                        var sc = AnatomyCubeStory.Parse(req.downloadHandler.text, out string err);
                        if (sc == null) { Debug.LogWarning($"[CubeStory] {f}: {err}"); continue; }
                        if (System.Array.IndexOf(HeldBack, f.Replace(".json", "")) >= 0 && !HasArg("-cubeAllSequences")) { Debug.Log($"[CubeStory] {f}: held back from this release"); continue; }
                        m_Scenarios.Add(sc);
                    }
                }
            if (m_Scenarios.Count == 0) m_Scenarios.AddRange(AnatomyCubeStory.All);
            // Normal function first, then conditions & disease (the menu groups them the same way).
            // SENSES, then BODY FUNCTIONS, then CONDITIONS (round 4). Stable within a group.
            int Rank(AnatomyCubeStory.Scenario x) => x.Category == "treatments" ? 7 : x.Category == "hormones" ? 6 : x.Category == "senses" ? 0 : x.Category == "condition" ? 2 : x.Category == "sensors" ? 3 : x.Category == "implants" ? 4 : x.Category == "surgery" ? 5 /* SURGERY */ : x.Category == "imaging" ? 3 : 1;
            var order = new List<AnatomyCubeStory.Scenario>(m_Scenarios);
            m_Scenarios.Sort((a, b) => Rank(a) != Rank(b) ? Rank(a).CompareTo(Rank(b)) : order.IndexOf(a).CompareTo(order.IndexOf(b)));
            Debug.Log($"[CubeStory] {m_Scenarios.Count} phenomena: {string.Join(", ", m_Scenarios.ConvertAll(s => s.Name))}");
            // 1x sentence lengths (the narrated timeline is warped to them); the clips themselves are
            // loaded per sequence and speed when it starts (AnatomyCubePlayer.LoadClips).
            int timed = 0;
            foreach (var sc in m_Scenarios)
            {
                if (string.IsNullOrEmpty(sc.Id)) continue;
                using (var req = UnityWebRequest.Get(Uri($"voice/{sc.Id}/durations.json")))
                {
                    yield return req.SendWebRequest();
                    if (req.result != UnityWebRequest.Result.Success) continue;
                    var d = JsonUtility.FromJson<DurationsDto>(req.downloadHandler.text);
                    if (d?.seconds == null) continue;
                    foreach (var b in sc.Beats) if (b.JsonIndex < d.seconds.Length && d.seconds[b.JsonIndex] > 0f) { b.VoiceLength = d.seconds[b.JsonIndex]; timed++; }
                }
            }
            BuildHormoneLibrary();
            BuildTreatmentLibrary();
            RebuildDemoButtons();
            BuildHandStories();   // round 9: the same sequences on the hand menu
            Debug.Log($"[CubeStory] narration: {timed} timed sentences");
        }

        [Serializable] sealed class DurationsDto { public float[] seconds; }
        [Serializable] sealed class IndexDto { public string schema; public string[] files; }

        public string StructureName(int id) => (PartsActive || UsingPartsLesson) && id > 0 && id < m_PartsNames.Length ? m_PartsNames[id] : m_Names.TryGetValue(id, out var n) ? n : "#" + id;

        static bool ParseIndex(SystemData sd)
        {
            var b = sd.Bytes;
            if (b.Length < 16 || b[0] != 'A' || b[1] != 'C' || b[2] != 'H' || b[3] != 'K') throw new InvalidDataException("bad .chk");
            if (BitConverter.ToInt32(b, 4) != 2) return false;
            int n = BitConverter.ToInt32(b, 8);
            sd.Chunks = new Chunk[n];
            for (int i = 0; i < n; i++)
            {
                int o = 16 + i * 48;
                sd.Chunks[i] = new Chunk
                {
                    Min = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8)),
                    Max = new Vector3(BitConverter.ToSingle(b, o + 12), BitConverter.ToSingle(b, o + 16), BitConverter.ToSingle(b, o + 20)),
                    Verts = BitConverter.ToInt32(b, o + 24),
                    Tris = BitConverter.ToInt32(b, o + 28),
                    VertOff = BitConverter.ToInt64(b, o + 32),
                    IdxOff = BitConverter.ToInt64(b, o + 40),
                };
            }
            return true;
        }

        static void SetBlend(Material m, bool translucent)
        {
            m.SetFloat("_SrcBlend", (float)(translucent ? BlendMode.SrcAlpha : BlendMode.One));
            m.SetFloat("_DstBlend", (float)(translucent ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            m.SetFloat("_ZWrite", translucent ? 0f : 1f);
            m.renderQueue = (int)(translucent ? RenderQueue.Transparent : RenderQueue.Geometry);
        }

        /// <summary>See-through styles blend; only while the governor can afford it.</summary>
        void ApplyScheme(bool force = false)
        {
            RefreshSwatches();   // the previews follow the style / colouring (round 4)
            bool see = SeeThrough[EffectiveStyle];
            if (!force && see == m_SeeThroughApplied) return;
            m_SeeThroughApplied = see;
            for (int k = 0; k < m_Systems.Count; k++) { bool g = see || (k == 0 && GlassBones); SetBlend(m_Systems[k].Mat, g); SetBlend(m_Systems[k].Fast, g); }
            if (View == PartsView)
            {
                SetBlend(m_PartsLens.Mat, see); SetBlend(m_PartsLens.Fast, see);
                SetBlend(m_PartsShell.Mat, see); SetBlend(m_PartsShell.Fast, see);
            }
            foreach (var sd in m_Full) { SetBlend(sd.Mat, see); SetBlend(sd.Fast, see); }
        }

        public void SetSkin(int mode)
        {
            Skin = ((mode % 3) + 3) % 3;
            if (m_Shells.Count < 2) return;
            var sd = m_Shells[1];
            bool glass = Skin == 1;
            foreach (var m in new[] { sd.Mat, sd.Fast })
            {
                m.SetColor("_Tint", glass ? new Color(0.75f, 0.85f, 0.95f, 0.12f) : new Color(0.93f, 0.74f, 0.64f, 1f));
                m.SetFloat("_Rim", glass && !(m_StoryActive && FullDetailLesson) ? 1f : 0f); m.SetFloat("_Gloss", 14f); m.SetFloat("_Spec", glass ? 0.1f : 0.12f);
                SetBlend(m, glass);
                m.SetFloat("_Cull", (float)CullMode.Back);
            }
            if (Skin > 0 && !m_SkinQuiet) Notify(SkinNames[Skin], false);
        }

        bool m_StorySkinAuto, m_SkinQuiet;
        SystemData m_LensSkin;   // the fine skin for inside the lens (null: the body's skin is used)
        SystemData m_StorySkin;  // the light skin outline for sequences (null: the body's skin is used)
        void SetSkinQuiet(int mode) { m_SkinQuiet = true; SetSkin(mode); m_SkinQuiet = false; }

        // ---- lens shapes: convex polytopes in the lens's unit space ----------------------------

        sealed class Poly { public Vector4[] Planes; public Vector3[] Verts; public int[] Edges; public Vector3 Half; public float Radius; }
        static Poly[] s_Polys;

        static Poly MakePoly(Vector4[] planes, Vector3[] verts, int[] edges)
        {
            var p = new Poly { Planes = planes, Verts = verts, Edges = edges };
            foreach (var v in verts) { p.Half = Vector3.Max(p.Half, new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z))); p.Radius = Mathf.Max(p.Radius, v.magnitude); }
            return p;
        }

        /// <summary>Edges of a regular solid: the vertex pairs at the shortest distance.</summary>
        static int[] ShortestEdges(Vector3[] v)
        {
            float best = float.MaxValue;
            for (int i = 0; i < v.Length; i++) for (int j = i + 1; j < v.Length; j++) best = Mathf.Min(best, (v[i] - v[j]).magnitude);
            var e = new List<int>();
            for (int i = 0; i < v.Length; i++) for (int j = i + 1; j < v.Length; j++) if ((v[i] - v[j]).magnitude < best * 1.01f) { e.Add(i); e.Add(j); }
            return e.ToArray();
        }

        static Poly BoxPoly(Vector3 h)
        {
            var v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), h);
            var e = new List<int>();
            for (int i = 0; i < 8; i++) for (int b = 0; b < 3; b++) if ((i & (1 << b)) == 0) { e.Add(i); e.Add(i | (1 << b)); }
            return MakePoly(new[] { new Vector4(1, 0, 0, h.x), new Vector4(0, 1, 0, h.y), new Vector4(0, 0, 1, h.z) }, v, e.ToArray());
        }

        static void BuildPolys()
        {
            if (s_Polys != null) return;
            s_Polys = new Poly[8];   // Box, (sphere), Hexagon, Octahedron, Dodecahedron, Slice x3
            s_Polys[0] = BoxPoly(Vector3.one * 0.5f);
            // Regular hexagonal prism facing the viewer (axis = body front-back): a regular hexagon,
            // vertex radius 0.5, and a depth equal to its side, so every face is a regular polygon.
            {
                const float R = 0.5f, half = 0.25f; float inr = R * Mathf.Sqrt(3f) / 2f;
                var planes = new List<Vector4>();
                for (int k = 0; k < 3; k++) { float a = k * Mathf.PI / 3f; planes.Add(new Vector4(Mathf.Cos(a), Mathf.Sin(a), 0f, inr)); }
                planes.Add(new Vector4(0f, 0f, 1f, half));
                var v = new Vector3[12]; var e = new List<int>();
                for (int k = 0; k < 6; k++)
                {
                    float a = Mathf.PI / 6f + k * Mathf.PI / 3f;
                    v[k] = new Vector3(Mathf.Cos(a) * R, Mathf.Sin(a) * R, -half); v[k + 6] = new Vector3(v[k].x, v[k].y, half);
                    e.Add(k); e.Add((k + 1) % 6); e.Add(k + 6); e.Add((k + 1) % 6 + 6); e.Add(k); e.Add(k + 6);
                }
                s_Polys[2] = MakePoly(planes.ToArray(), v, e.ToArray());
            }
            // Regular octahedron, vertices on the axes.
            {
                const float r = 0.62f; float h = r / Mathf.Sqrt(3f);
                var v = new[] { new Vector3(r, 0, 0), new Vector3(-r, 0, 0), new Vector3(0, r, 0), new Vector3(0, -r, 0), new Vector3(0, 0, r), new Vector3(0, 0, -r) };
                var n = new[] { new Vector3(1, 1, 1), new Vector3(1, 1, -1), new Vector3(1, -1, 1), new Vector3(-1, 1, 1) };
                var planes = Array.ConvertAll(n, x => { var u = x.normalized; return new Vector4(u.x, u.y, u.z, h); });
                s_Polys[3] = MakePoly(planes, v, ShortestEdges(v));
            }
            // Regular dodecahedron, inradius 0.5 (its face normals are the icosahedron's vertices).
            {
                float phi = (1f + Mathf.Sqrt(5f)) / 2f, ip = 1f / phi;
                var raw = new List<Vector3>();
                for (int i = 0; i < 8; i++) raw.Add(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1));
                for (int a = -1; a <= 1; a += 2) for (int b = -1; b <= 1; b += 2)
                {
                    raw.Add(new Vector3(0, a * ip, b * phi)); raw.Add(new Vector3(a * ip, b * phi, 0)); raw.Add(new Vector3(a * phi, 0, b * ip));
                }
                // Face normals of THIS vertex set (round 4 fix: 0.2.2-0.2.4 used (0, 1, phi) and its
                // cyclic shifts, which touch one vertex each - the lens clipped a dodecahedron turned
                // differently from the outline drawn, and the panel icon had no faces).
                var n = new[] { new Vector3(0, phi, 1), new Vector3(0, phi, -1), new Vector3(1, 0, phi), new Vector3(-1, 0, phi), new Vector3(phi, 1, 0), new Vector3(phi, -1, 0) };
                float inr = 0f; var u0 = n[0].normalized; foreach (var p in raw) inr = Mathf.Max(inr, Vector3.Dot(p, u0));
                float s = 0.5f / inr;
                var v = raw.ConvertAll(p => p * s).ToArray();
                var planes = Array.ConvertAll(n, x => { var u = x.normalized; return new Vector4(u.x, u.y, u.z, 0.5f); });
                s_Polys[4] = MakePoly(planes, v, ShortestEdges(v));
            }
            for (int ax = 0; ax < 3; ax++) s_Polys[5 + ax] = BoxPoly(SliceHalf(ax));
        }

        /// <summary>A slice is a flat box: thin along one body axis, wide along the other two.</summary>
        static Vector3 SliceHalf(int axis)
        {
            var h = Vector3.one * 1.5f;
            h[axis == 0 ? 2 : axis == 1 ? 1 : 0] = 0.04f;
            return h;
        }

        Poly CurrentPoly => LensShape == Shape.Sphere ? null : LensShape == Shape.Slice ? s_Polys[5 + m_SliceAxis] : s_Polys[(int)LensShape];

        /// <summary>The lens's bounding half extents in its own unit space.</summary>
        public Vector3 LensHalf => CurrentPoly?.Half ?? Vector3.one * 0.5f;
        float LensRadius => CurrentPoly?.Radius ?? 0.5f;

        /// <summary>Lens-unit-space point inside the lens?</summary>
        bool InsideLens(Vector3 l)
        {
            var p = CurrentPoly;
            if (p == null) return l.sqrMagnitude <= 0.25f;
            foreach (var pl in p.Planes) if (Mathf.Abs(l.x * pl.x + l.y * pl.y + l.z * pl.z) > pl.w) return false;
            return true;
        }

        readonly Vector4[] m_PolyUpload = new Vector4[8];

        void UploadLens()
        {
            var p = CurrentPoly;
            Shader.SetGlobalFloat("_LensShape", p == null ? 1f : 0f);
            int n = p == null ? 0 : p.Planes.Length;
            for (int k = 0; k < 8; k++) m_PolyUpload[k] = k < n ? p.Planes[k] : Vector4.zero;
            Shader.SetGlobalVectorArray("_PolyN", m_PolyUpload);
            Shader.SetGlobalFloat("_PolyCount", n);
            Shader.SetGlobalVector("_CubeHalf", LensHalf);
        }

        // ---- the lens object -----------------------------------------------------------------

        void BuildCubeObject()
        {
            BuildPolys();
            var go = new GameObject("CubeSection");
            m_Cube = go.transform;
            for (int k = 0; k < 8; k++)
            {
                if (k == 1) continue;
                var p = s_Polys[k];
                var m = new Mesh { name = "LensWire" + k };
                m.SetVertices(p.Verts); m.SetIndices(p.Edges, MeshTopology.Lines, 0);
                m_Wires[k] = m;
            }
            // Sphere: three great circles of the unit-diameter sphere.
            {
                var m = new Mesh { name = "SphereWire" }; var sv = new List<Vector3>(); var si = new List<int>();
                const int seg = 48;
                for (int axis = 0; axis < 3; axis++)
                    for (int k = 0; k < seg; k++)
                    {
                        float a = k * Mathf.PI * 2f / seg;
                        var p = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.5f;
                        sv.Add(axis == 0 ? p : axis == 1 ? new Vector3(p.x, 0f, p.y) : new Vector3(0f, p.x, p.y));
                        si.Add(axis * seg + k); si.Add(axis * seg + (k + 1) % seg);
                    }
                m.SetVertices(sv); m.SetIndices(si, MeshTopology.Lines, 0); m_Wires[1] = m;
            }
            m_WireFilter = go.AddComponent<MeshFilter>(); m_WireFilter.sharedMesh = m_Wires[0];
            m_WireRenderer = go.AddComponent<MeshRenderer>();
            var wire = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Hidden/InternalErrorShader")) { color = new Color(0.3f, 0.9f, 1f, 1f) };
            m_WireRenderer.sharedMaterial = wire; m_WireRenderer.shadowCastingMode = ShadowCastingMode.Off;

            var lab = new GameObject("CubeLabel");
            lab.transform.SetParent(m_Cube, false);
            m_Label = lab.AddComponent<TextMeshPro>();
            m_Label.fontSize = 0.7f; m_Label.alignment = TextAlignmentOptions.Bottom; m_Label.color = new Color(0.8f, 1f, 1f);
            m_Label.rectTransform.sizeDelta = new Vector2(10f, 3f); m_Label.textWrappingMode = TextWrappingModes.NoWrap;
            m_Label.richText = true;

            var voice = new GameObject("Narration");
            m_Voice = voice.AddComponent<AudioSource>();
            m_Voice.playOnAwake = false; m_Voice.spatialBlend = 0f; m_Voice.volume = 0.95f;
        }

        Transform BodyT => m_Body != null ? m_Body : transform;
        public float BodyScale => m_Body != null ? m_Body.localScale.x : 1f;

        /// <summary>
        /// Real size, 0.9 m in front of the head, facing the user. The chunk data faces +Z
        /// (build_cube_chunks.py converts it to Unity's handedness), so the anchor's +Z
        /// points back at the user.
        /// </summary>
        public void RecenterBody()
        {
            var cam = Camera.main != null ? Camera.main.transform : null;
            Vector3 eye = cam != null ? cam.position : new Vector3(0f, 1.6f, 0f);
            Vector3 fwd = cam != null ? Vector3.ProjectOnPlane(cam.forward, Vector3.up) : Vector3.forward;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            m_Body.rotation = Quaternion.LookRotation(-fwd, Vector3.up);
            m_YawBase = m_Body.eulerAngles.y;
            // Round 9 (owner: "the legs go below the floor"): the body stands on the floor, its feet on the tracked
            // floor (the XR origin's height), 0.9 m in front of you - no longer hung from the eye height.
            m_Body.localScale = Vector3.one;
            var p = eye + fwd * 0.9f;
            m_Body.position = new Vector3(p.x, FloorY() - m_BodyMin.y, p.z);
        }

        /// <summary>The floor: the XR origin's height (floor-level tracking), else 0.</summary>
        static float FloorY()
        {
            var origin = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
            return origin != null ? origin.transform.position.y : 0f;
        }

        /// <summary>
        /// Owner, round 8: "when I start the app the skeleton is not in front of me ... when I reset, it comes in
        /// front". The first recenter runs as the body finishes loading, which on Quest can be before the head pose
        /// is tracked and settled, so the body lands in front of where the head was assumed to be. Recenter again
        /// once the head has been tracked for a moment (unless the body was already moved), and whenever the
        /// system's own recenter moves the tracking origin.
        /// </summary>
        IEnumerator RecenterWhenTracked()
        {
            if (Application.isBatchMode) yield break;
            var subs = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(subs);
            foreach (var x in subs) x.trackingOriginUpdated += _ => m_OriginMoved = true;
            Vector3 bodyPos = m_Body.position; Quaternion bodyRot = m_Body.rotation;
            float tracked = 0f;
            for (float t = 0f; t < 8f && tracked < 0.6f; t += Time.unscaledDeltaTime)
            {
                var head = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
                bool ok = head.isValid && head.TryGetFeatureValue(CommonUsages.isTracked, out bool tr) && tr;
                tracked = ok ? tracked + Time.unscaledDeltaTime : 0f;
                yield return null;
            }
            if ((m_Body.position - bodyPos).sqrMagnitude < 1e-6f && Quaternion.Angle(m_Body.rotation, bodyRot) < 0.1f)
                RecenterAll();
        }

        bool m_OriginMoved;

        void RecenterAll()
        {
            RecenterBody(); PlaceCubeNearBody(); PlaceMenu();
            if (Remote) PlaceViewer();
            if (WorldMode > 0) PlaceWorld(); else PlacePlatform();
        }

        void PlaceCubeNearBody()
        {
            // Start over the chest so something is visible straight away.
            m_Cube.position = BodyT.TransformPoint(new Vector3(0f, 1.25f, 0f));
        }

        // ---- panel ---------------------------------------------------------------------------

        readonly List<AnatomyCubeMenu.Button> m_DemoButtons = new List<AnatomyCubeMenu.Button>();
        float m_DemoTop;
        const float PanelW = 0.34f, PanelH = 0.58f;   // round 8: 0.64 before the minimal face
        static readonly string[] ShapeIcons = { "box", "sphere", "hexagon", "octahedron", "dodecahedron", "slice" };
        static readonly string[] TissueIcons = { "all-tissue", "bone", "muscle", "vessels", "nerves", "organs" };
        static readonly string[] TissueShort = { "ALL", "BONE", "MUSCLE", "VESSELS", "NERVES", "ORGANS" };
        static readonly string[] ViewIcons = { "view-skeleton", "view-all", "view-lens" };
        static readonly string[] SkinIcons = { "skin-off", "skin-glass", "skin-solid" };
        public const int AboutPage = 3;
        /// <summary>Round 7 (owner, release: "a build which would have no motion and no AI in it"): the
        /// MOTION and ASK AI tabs are left out of the panel; their code stays for a later version.</summary>
        public const bool ShipMotion = false, ShipAi = false, ShipThumb = false;
        const bool ComingSoon = false;
        public const int SoonMotionPage = 6, SoonAskPage = 7;
        Transform m_PerfHud;

        void BuildSoon(float top, string title, string body)
        {
            float y = top - 0.01f;
            m_Menu.LiveLine(() => "<b>" + title + "</b>", y, 0.0095f, 0.03f, new Color(.6f, .92f, 1f));
            y -= 0.07f;
            m_Menu.HelpLine(body, y, 0.1f);
        }

        void BuildMenu()
        {
            const float W = PanelW, H = PanelH;
            m_Menu = AnatomyCubeMenu.Create(W, H);
            AnatomyCubeMenu.PolyProvider = k => (s_Polys[k].Planes, s_Polys[k].Verts);
            // 0.2.63 (owner, 26 Nov: "the hand menu has different tabs than the main menu, and main menu is so awkwardly big ... modify
            // the main menu like hand menu so the tabs would match"): the main panel's page 0 CARRIES THE HAND MENU itself - the same
            // tab bar, pages and buttons, scaled for its distance (AnatomyCubeMainPanel.cs) - so the two can never differ again.
            // The minimal face of round 8 (AnatomyCubePanel.cs: BuildFaceHeader, BuildExplorePage, BuildBodyPage, BuildSettingsPage,
            // and the sequence page below) is archived there, no longer built; every feature it had is on the hand menu's tabs.
            float top = BuildMainFrame(W, H), y;
            m_DemoTop = top;

            // ---- page 3: about, credits, terms; page 4: ask AI ----
            m_Menu.AddPage = AboutPage; BuildAbout(top);
            m_Menu.AddPage = AskPage; BuildAsk(top);
            m_Menu.AddPage = MotionPage; BuildMotionPage(top);
            m_Menu.AddPage = SoonMotionPage; BuildSoon(top, "MOTION  -  COMING SOON",
                "The skeleton walking, jumping, pushing and stretching on a real biomechanics rig, with the\n" +
                "muscles that do the work shortening and lengthening, and their tension shown.\n\n" +
                "Later: your own hand mirrored by the anatomical hand, bones and vessels inside it.");
            m_Menu.AddPage = SoonAskPage; BuildSoon(top, "ASK AI  -  COMING SOON",
                "Ask a question by voice; the answer plays as a narrated sequence on this body.\n\n" +
                "Sign-in will happen in the browser, no keys to type.");

            m_Menu.AddPage = -1;
            m_Menu.SetPage(0);
            BuildHandMenu();
            BuildDetail();
            BuildTooltip();
            BuildFeedback();
            if (!IncludedFilmsBuild) BuildAddonPrompt();
            BuildSideLetters();
            RefreshSwatches();
            // Round 12: buttons that open a sheet are not switches - they never ghost (faint would read as unavailable).
            foreach (var menu in new[] { m_Menu, m_HandMenu })
                if (menu != null) foreach (var b in menu.Buttons) if (Openers.Contains(b.Text)) b.NoGhost = true;
        }
        static readonly HashSet<string> Openers = new HashSet<string> { "ROOM", "MORE", "LOOK", "LENS OPTIONS", "DETAIL" };

        /// <summary>Demo buttons are made once the phenomena have loaded (their count is data):
        /// NORMAL FUNCTION first, then CONDITIONS &amp; DISEASE under its own heading and tint, then the player.</summary>
        void RebuildDemoButtons()
        {
            if (m_Menu == null || m_DemoButtons.Count > 0 || m_DemoArchivedDone) return;
            try { int saved = SpeedIndex(PlayerPrefs.GetFloat(SpeedKey, 1f)); if (saved >= 0 && !HasArg("-cubeSelfTest")) m_SpeedIdx = saved; } catch (Exception) { }
            if (MainFaceArchived) { m_DemoArchivedDone = true; return; }   // 0.2.63: the sequences live on the hand menu's HOW IT WORKS tab (shown on the main panel too)
            m_Menu.AddPage = 2;
            float y = m_DemoTop;
            int col = 0; string cat = null;
            foreach (var sc0 in m_Scenarios)
            {
                var sc = sc0; int k = m_Scenarios.IndexOf(sc);
                if (sc.Category == "treatments") continue;
                if (sc.Category != cat)
                {
                    if (col != 0) { y -= 0.031f; col = 0; }
                    cat = sc.Category;
                    bool cond = cat == "condition", senses = cat == "senses", sensors = cat == "sensors" || cat == "implants" || cat == "imaging" || cat == "surgery";   // SURGERY: with the devices
                    m_Menu.Icon(cond ? "condition" : senses ? "eye" : sensors ? "heart" : "normal", new Vector3(-0.152f, y + 0.002f, -0.009f), 0.012f);
                    m_Menu.Heading(cond ? "CONDITIONS & DISEASE  -  educational, not medical advice" : senses ? "SENSES  -  how we perceive" : cat == "surgery" ? "SURGERY  -  how keyhole and robotic surgery work (educational, not medical advice)" /* SURGERY */ : cat == "implants" ? "IMPLANTS  -  repair and enhancement" : sensors ? "SENSORS  -  how each vital signal is made" : "BODY FUNCTIONS  -  how the body works",
                        y + 0.002f, 0.008f, PanelW - 0.04f);
                    y -= 0.021f;
                }
                // Three to a row (round 4: 15 sequences in three groups).
                float x = (col - 1) * 0.105f;
                var bt = m_Menu.Add(sc.Name, x, y, 0.102f, () => ToggleStory(k), () => m_StoryActive && m_StorySource == sc, null, 0.029f, AnatomyCubeMenu.Kind.Demo, sc.Icon);
                bt.Tip = (sc.Category == "condition" ? "CONDITION (educational, not medical advice): " : "") + "plays '" + sc.Name + "' on the real anatomy, narrated. Press again to stop.";
                if (sc.Category == "condition") bt.Tint = new Color(.30f, .30f, .30f);
                m_DemoButtons.Add(bt);
                if (++col == 3) { col = 0; y -= 0.031f; }
            }
            if (col != 0) y -= 0.031f;
            // The player.
            y -= 0.006f;
            m_Menu.Slider(0f, y, PanelW - 0.04f, 0.009f, () => StoryFraction, SeekFraction, StepMarks);
            y -= 0.022f;
            var R = AnatomyCubeMenu.Kind.Round;
            T(m_Menu.Add("", -0.15f, y, 0.03f, PrevStep, null, null, 0.03f, R, "prev"), "Previous step. (With controllers, the right stick scrubs.)");
            // Round 4: PLAY turns into PAUSE while a sequence plays (owner: "this play button should convert to pause").
            T(m_Menu.SwapButton(-0.118f, y, 0.03f, TogglePlay, () => m_StoryActive && !m_Paused && !m_Story.Ended, "play", "pause"),
              "PLAY / PAUSE: shows PAUSE while the sequence plays.");
            T(m_Menu.Add("", -0.086f, y, 0.03f, NextStep, null, null, 0.03f, R, "next"), "Next step.");
            T(m_Menu.Add("", -0.054f, y, 0.03f, Replay, null, null, 0.03f, R, "replay"), "Replay from the start.");
            // The narrator's own on / off, beside the player (SOUND at the top stays the master).
            T(m_Menu.SwapButton(-0.022f, y, 0.03f, ToggleVoice, () => VoiceOff, "speaker", "speaker-muted"), "VOICE: the narrator on / off (captions stay). SOUND at the top is everything.");
            T(m_Menu.Add("<", 0.014f, y, 0.024f, () => SetSpeed(m_SpeedIdx - 1), null, null, 0.024f, R), "Slower (down to 0.5x). Your speed is remembered.");
            T(m_Menu.Slider(0.055f, y, 0.054f, 0.008f, () => SpeedFraction, SetSpeedFraction, () => s_SpeedMarks),
              "SPEED: slide to any of the 8 speeds, 0.5x to 4x - voice and animation together. Your speed is remembered.");
            T(m_Menu.Add(">", 0.096f, y, 0.024f, () => SetSpeed(m_SpeedIdx + 1), null, null, 0.024f, R), "Faster (up to 4x). Your speed is remembered.");
            T(m_Menu.Add("NEXT", 0.14f, y, 0.045f, NextDemo, null, null, 0.03f, AnatomyCubeMenu.Kind.Action), "The next sequence.");
            y -= 0.026f;
            m_Menu.LiveLine(() => PlayerLine, y, 0.0075f, 0.02f);
            y -= 0.026f;
            // Round 9 (owner: "the slider is for where you only have the human without any cube extension, or one level
            // cube extension or second level"): the BOX slider - BODY only, ONE box, TWO boxes (a box from the box), AUTO
            // until moved (each sequence opens what its smallest parts need). SEE INSIDE has one setting now (round 9:
            // LIGHT too transparent, DENSE too solid, HOLO removed the colour).
            ZoomIcons(m_Menu, 0f, 0.15f, y); y -= 0.024f;   // round 14: the levels as cube pictures over the slider's stops
            m_Menu.LiveLine(() => "BOXES   <b>" + (StoryZoomMode == 0 ? "AUTO" : StoryZoomMode == 1 ? "BODY ONLY" : StoryZoomMode == 2 ? "ONE BOX" : "TWO BOXES") + "</b>",
                y + 0.001f, 0.0075f, 0.02f, AnatomyCubeMenu.CubeGlass.SubInk).transform.localPosition = new Vector3(-0.09f, y + 0.001f, -0.006f);
            T(m_Menu.Slider(0.075f, y, 0.15f, 0.009f, () => StoryZoomMode == 0 ? 0.5f : (StoryZoomMode - 1) / 2f,
                f => { int m = 1 + Mathf.Clamp(Mathf.RoundToInt(f * 2f), 0, 2); if (m != StoryZoomMode) { StoryZoomMode = m; ApplyZoomMode(); } },
                () => s_BoxMarks), "BOXES: BODY ONLY (real size, nothing magnified), ONE BOX (the region magnified beside the body), TWO BOXES (and a box from that box, for the smallest parts). Each box opens to the right of the last.");
            y -= 0.031f;
            T(m_Menu.Add("STOP", -0.12f, y, 0.075f, StopStory), "Stop the sequence and go back to the lens.");
            T(m_Menu.Add("LOOP", -0.04f, y, 0.075f, () => StoryLoop = !StoryLoop, () => StoryLoop, null, 0.03f, AnatomyCubeMenu.Kind.Toggle), "LOOP: play the sequence again and again (off: it ends).");
            T(m_Menu.Add("ARROWS", 0.04f, y, 0.075f, () => StoryPointers = !StoryPointers, () => StoryPointers, null, 0.03f, AnatomyCubeMenu.Kind.Toggle),
              "ARROWS: the yellow labels with lines to the parts lit right now. On by default; off for a clean view.");
            T(m_Menu.Add("TIMING", 0.12f, y, 0.075f, () => StoryTiming = !StoryTiming, () => StoryTiming, null, 0.03f, AnatomyCubeMenu.Kind.Toggle),
              "TIMING: a clock of how long each stage really takes in the body (milliseconds for nerves, seconds for breath, hours for digestion), and a timing plot beside the flow.");
            m_Menu.BakeIcons(2);
            m_Menu.AddPage = -1;
            m_Menu.SetPage(m_Menu.CurrentPage);
        }

        void PlaceMenu()
        {
            if (m_Menu == null) return;
            var cam = Camera.main != null ? Camera.main.transform : null;
            PlaceMenuFor(cam != null ? cam.position : new Vector3(0f, 1.6f, 0f), cam != null ? cam.forward : Vector3.forward);
        }

        /// <summary>
        /// Owner rule (all panels): the panel faces the eyes, so a panel below eye level has its top
        /// leaning BACK, never tipping down or away from the face. LookRotation from the eye does
        /// exactly that at any viewer height; the self-test checks it at 1.2, 1.6 and 1.9 m.
        /// </summary>
        public void PlaceMenuFor(Vector3 eye, Vector3 forward)
        {
            Vector3 fwd = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            var p = eye + fwd * 0.55f - right * 0.45f - Vector3.up * 0.16f;
            m_Menu.transform.SetPositionAndRotation(p, Quaternion.LookRotation(p - eye, Vector3.up));
        }

        public void ToggleMute()
        {
            m_Muted = !m_Muted;
            if (m_Voice != null) m_Voice.mute = m_Muted || VoiceOff;
            if (m_Muted) AnatomyCubeTts.Stop();
            Notify(m_Muted ? "SOUND OFF: captions only" : "SOUND ON", false);
        }

        /// <summary>The hand menu's short meter line (round 14): budget used and left, and the frame rate.</summary>
        (float, string, bool) HandMeterReading()
        {
            var (used, _, limited) = MeterReading();
            float fps = m_LastFrameMs > 0f ? 1000f / m_LastFrameMs : 0f;
            int total = m_ContextTris + m_SubmittedTris + m_SpotTris, budget = Mathf.Max(1, m_Governor.Budget);
            return (used, $"FRAME BUDGET  {Mathf.Min(used, 9.99f) * 100f:F0}% used  <alpha=#99>{Mathf.Max(0, budget - total) / 1000}k of {budget / 1000}k triangles left   {fps:F0} fps", limited);
        }

        (float, string, bool) MeterReading()
        {
            float used = BudgetUsed;
            float fps = m_LastFrameMs > 0f ? 1000f / m_LastFrameMs : 0f;
            int total = m_ContextTris + m_SubmittedTris + m_SpotTris;
            bool trimmed = View == 3 && m_FullMask != FullWanted();
            bool limited = LensLimited || m_SkinShed || trimmed || m_RefShed || (m_StoryActive && m_StoryThin > 0);
            bool slow = m_GovernorActive && fps > 0f && fps < 70f;
            // Round 3: red means the frame rate is actually at risk (over budget, or below 70 FPS).
            // The governor trimming the lens or the skin to hold the rate is yellow: it is working.
            string zone = slow || used >= 1.0f ? "<color=#FF6B5E>RED</color>" : limited || used >= 0.7f ? "<color=#FFD54A>YELLOW</color>" : "<color=#5CF27A>GREEN</color>";
            string gpu = (m_LastCpuMs > 0f ? $"  CPU {m_LastCpuMs:F1}" : "") + (m_LastGpuMs > 0f ? $"  GPU {m_LastGpuMs:F1} ms" : "");
            string s = $"{zone}  {total / 1000}k / {m_Governor.Budget / 1000}k triangles ({used * 100f:F0}%)   {fps:F0} fps{gpu}";
            if (LensLimited) s += $"   lens held at {m_Size * 100f:F0} cm";
            else if (m_SkinShed) s += "   skin paused";
            else if (trimmed) s += "   full view trimmed";
            else if (m_RefShed) s += "   glass skeleton paused";
            if (m_StoryActive && m_StoryThin >= 3) s += "   see-inside paused (frame rate)";
            if (m_StoryActive && m_StoryDropped > 0) s += $"   {m_StoryDropped / 1000}k far parts hidden (frame rate)";
            if (CellGuardOn && !m_Guard.FullQuality) { var gb = new System.Text.StringBuilder(48); m_Guard.AppendPhrase(gb); s += "   " + gb; }   // 0.2.66 frame guard
            return (slow ? 1.05f : used, s, limited);
        }

        string StoryProgress()
        {
            var r = m_Story.Current; if (r == null) return "";
            return $"{m_Story.Clock:F0} / {r.Period:F0} s";
        }

        // ---- shape, style, colouring, view ------------------------------------------------------

        public void SetShape(Shape s)
        {
            if (m_StoryActive && !m_StoryApplying) StopStory();
            // Pressing SLICE again turns the slice to the next body plane.
            if (s == Shape.Slice && LensShape == Shape.Slice) m_SliceAxis = (m_SliceAxis + 1) % 3;
            LensShape = s;
            m_CapValid = false;
            m_WireFilter.sharedMesh = s == Shape.Slice ? m_Wires[5 + m_SliceAxis] : m_Wires[(int)s];
            UploadLens();
            ApplyScheme();
            Notify(ShapeName + " LENS  -  " + StyleNames[Style], false);
        }

        public void NextShape() => SetShape(LensShape == Shape.Slice && m_SliceAxis < 2 ? Shape.Slice : (Shape)(((int)LensShape + 1) % 6));

        public void SetStyle(int s)
        {
            // Round 4: style and colour no longer stop a sequence; they restyle its resting body.
            int n = StyleNames.Length;
            m_ShapeStyle[(int)LensShape] = ((s % n) + n) % n;
            ApplyScheme();
            if (SeeThrough[Style] && !m_Governor.GhostAllowed) Notify(StyleNames[Style] + " is paused to hold the frame rate", true);
            else Notify("STYLE " + StyleNames[Style] + "  (colour: " + ColourShort[Segment] + ")", false);
        }

        public void SetSegment(int s)
        {
            int n = SegmentNames.Length;
            m_ShapeSegment[(int)LensShape] = ((s % n) + n) % n;
            // Round 4: SIDES L / R (VIEW + BODY) overrides every colouring - the owner saw yellow "stuck"
            // after choosing ANATOMY. Picking a colour now turns SIDES off.
            if (SideMode && !m_StoryApplying) { SetSideMode(false); Notify("SIDES L / R turned off: COLOUR " + SegmentNames[Segment], false); }
            RefreshSwatches();
            Notify("COLOUR " + SegmentNames[Segment] + "  over  " + StyleNames[Style], false);
        }

        public void SetView(int v)
        {
            if (v == 3 && m_Full.Count != Files.Length) { Notify("the decimated whole-body view is not in this build", true); return; }
            if (BodyPartsOnly && (v < 0 || v > 2)) return;
            if (v == PartsView)
            {
                if (!Ready || m_StoryActive || MotionActive || MechActive || CellularActive || View == PartsView) return;
                m_PartsWanted = true;
                if (!m_PartsLoading) StartCoroutine(LoadParts());
                return;
            }
            m_PartsWanted = false;
            if (View == PartsView)
            {
                if (m_StoryActive) StopStory();
                SetSpot(0);
                ReleaseParts();
            }
            View = v;
            // ALL MESHES: every tissue in the lens and the skin around it (glass unless already chosen).
            if (v == 1) { SetLens(0); if (Skin == 0) SetSkin(1); }
            Notify("VIEW " + ViewNames[v] + (v == 1 ? "  -  skeleton + skin outside, every tissue in the lens" : ""), false);
        }

        // ---- spotlight --------------------------------------------------------------------------

        public void SetSpot(int id)
        {
            SpotId = id;
            foreach (var m in m_SpotMeshes) Destroy(m.mesh);
            m_SpotMeshes.Clear(); m_SpotTris = 0;
            if (id <= 0 || !m_IndexReady || (PartsActive && id >= m_PartsCentres.Length)) { SpotId = 0; if (m_SpotLabel != null) m_SpotLabel.gameObject.SetActive(false); return; }
            var shader = Shader.Find("Anatomy/CubeSection");
            var ids = new HashSet<int> { id };
            for (int s = 0; s < (PartsActive ? 1 : m_Systems.Count); s++)
            {
                var bank = PartsActive ? m_PartsLens : m_Systems[s];
                var cids = bank.ChunkIds;
                for (int i = 0; i < cids.Length; i++)
                {
                    if (Array.IndexOf(cids[i], (ushort)id) < 0) continue;
                    var mesh = BuildFilteredMesh(bank.Bytes, in bank.Chunks[i], ids, out int tris);
                    if (mesh == null) continue;
                    m_SpotMeshes.Add((s, i, mesh, tris)); m_SpotTris += tris;
                    if (m_SpotMats[s] == null)
                    {
                        m_SpotMats[s] = SystemMaterial(shader, s, "CubeSpot " + Files[s], fast: true, cull: CullMode.Off);
                        m_SpotMats[s].SetFloat("_Spot", 1f);
                    }
                }
            }
            m_SpotCentre = PartsActive ? m_PartsCentres[id] : m_Story.CentroidOf(id, Vector3.zero);
            if (m_SpotLabel == null)
            {
                var go = new GameObject("Spotlight label");
                m_SpotLabel = go.AddComponent<TextMeshPro>();
                m_SpotLabel.fontSize = 0.22f; m_SpotLabel.alignment = TextAlignmentOptions.Bottom; m_SpotLabel.richText = true;
                m_SpotLabel.rectTransform.sizeDelta = new Vector2(1.2f, 0.3f); m_SpotLabel.color = new Color(1f, .92f, .6f);
            }
            m_SpotLabel.gameObject.SetActive(true);
            m_SpotLabel.text = $"<b>{StructureName(id)}</b>\n<size=60%>full detail  |  B or click elsewhere to release</size>";
            Notify("SPOTLIGHT " + StructureName(id), false);
            Debug.Log($"[Cube] spotlight {id} '{StructureName(id)}': {m_SpotMeshes.Count} meshes, {m_SpotTris / 1000f:F1}k tris (own triangles only)");
        }

        /// <summary>B: spotlight the structure nearest the lens centre (among the systems the tissue filter shows), or release.</summary>
        public bool ToggleSpotAtLens()
        {
            if (SpotId > 0) { SetSpot(0); Notify("spotlight released", false); return false; }
            if (!m_IndexReady) { Notify("still indexing structures - a few seconds", true); return false; }
            int id = NearestStructure(BodyT.InverseTransformPoint(m_Cube.position), LensMask, 0.08f, out float dist);
            if (id == 0) { Notify("no structure at the lens centre", true); return false; }
            SetSpot(id);
            Debug.Log($"[Cube] spotlight at lens centre: {Mathf.Sqrt(dist) * 1000f:F1} mm away");
            return true;
        }

        int NearestStructure(Vector3 c, int mask, float maxR, out float best)
        {
            bool parts = PartsActive;
            if (FlipX) c.x = -c.x;
            best = float.MaxValue; int bestId = 0;
            for (float r = 0.01f; r <= maxR && bestId == 0; r *= 2f)
                for (int s = 0; s < (parts ? 1 : m_Systems.Count); s++)
                {
                    if (!parts && (mask & (1 << s)) == 0) continue;
                    var sd = parts ? m_PartsLens : m_Systems[s]; var b = sd.Bytes;
                    foreach (var ch in sd.Chunks)
                    {
                        if (ch.Categories != 0 && (ch.Categories & TissueCats) == 0) continue;
                        Vector3 q = Vector3.Max(ch.Min - c, Vector3.Max(Vector3.zero, c - ch.Max));
                        if (q.sqrMagnitude > r * r) continue;
                        Vector3 ext = (ch.Max - ch.Min) / 65535f;
                        for (int v = 0; v < ch.Verts; v++)
                        {
                            int o = (int)ch.VertOff + v * Stride;
                            float x = ch.Min.x + (b[o] | (b[o + 1] << 8)) * ext.x - c.x;
                            float y = ch.Min.y + (b[o + 2] | (b[o + 3] << 8)) * ext.y - c.y;
                            float z = ch.Min.z + (b[o + 4] | (b[o + 5] << 8)) * ext.z - c.z;
                            float d = x * x + y * y + z * z;
                            if (d < best && d < r * r)
                            {
                                int id = b[o + 6] | (b[o + 7] << 8);
                                int cat = parts ? m_PartsColours[id].a : m_Cat[id];
                                if (cat >= CatCount || (TissueCats & (1 << cat)) == 0) continue;
                                best = d; bestId = id;
                            }
                        }
                    }
                }
            return bestId;
        }

        /// <summary>
        /// The structure a ray first touches, among the systems that are visible outside the
        /// lens (skeleton, or the tissue filter in the full view). Vertices within a few
        /// millimetres of the ray, nearest along it; runs on a click only.
        /// </summary>
        public int PickStructure(Ray world, out float hitDistance)
        {
            hitDistance = 0f;
            // What is visible outside the lens and can be clicked: the skeleton (SKELETON, ALL MESHES),
            // the tissue filter in the internal decimated view, nothing in LENS ONLY.
            int mask = View == 3 ? LensMask : View == 0 || View == 1 || PartsActive ? 1 : 0;
            if (mask == 0 || m_Body == null) return 0;
            Vector3 o = m_Body.InverseTransformPoint(world.origin), d = m_Body.InverseTransformDirection(world.direction).normalized;
            if (FlipX) { o.x = -o.x; d.x = -d.x; }
            float bestT = float.MaxValue; int bestId = 0;
            for (int s = 0; s < m_Systems.Count; s++)
            {
                if ((mask & (1 << s)) == 0) continue;
                var sd = PartsActive ? m_PartsShell : m_Systems[s]; var b = sd.Bytes;
                foreach (var ch in sd.Chunks)
                {
                    if (!RayBox(o, d, ch.Min - Vector3.one * 0.01f, ch.Max + Vector3.one * 0.01f, out float t0) || t0 > bestT) continue;
                    Vector3 ext = (ch.Max - ch.Min) / 65535f;
                    for (int v = 0; v < ch.Verts; v++)
                    {
                        int k = (int)ch.VertOff + v * Stride;
                        float px = ch.Min.x + (b[k] | (b[k + 1] << 8)) * ext.x - o.x;
                        float py = ch.Min.y + (b[k + 2] | (b[k + 3] << 8)) * ext.y - o.y;
                        float pz = ch.Min.z + (b[k + 4] | (b[k + 5] << 8)) * ext.z - o.z;
                        float t = px * d.x + py * d.y + pz * d.z;
                        if (t <= 0f || t >= bestT) continue;
                        float perp2 = px * px + py * py + pz * pz - t * t;
                        float tol = 0.004f + 0.004f * t;
                        if (perp2 < tol * tol) { bestT = t; bestId = b[k + 6] | (b[k + 7] << 8); }
                    }
                }
            }
            hitDistance = bestId > 0 ? bestT * BodyScale : 0f;
            return bestId;
        }

        static bool RayBox(Vector3 o, Vector3 d, Vector3 lo, Vector3 hi, out float tmin)
        {
            tmin = 0f; float tmax = float.MaxValue;
            for (int k = 0; k < 3; k++)
            {
                if (Mathf.Abs(d[k]) < 1e-7f) { if (o[k] < lo[k] || o[k] > hi[k]) return false; continue; }
                float a = (lo[k] - o[k]) / d[k], c = (hi[k] - o[k]) / d[k];
                if (a > c) { var t = a; a = c; c = t; }
                tmin = Mathf.Max(tmin, a); tmax = Mathf.Min(tmax, c);
                if (tmin > tmax) return false;
            }
            return true;
        }

        // ---- phenomenon demos -----------------------------------------------------------------

        public void ToggleStory(int index)
        {
            if (index < 0 || index >= m_Scenarios.Count) return;
            var sc = m_Scenarios[index];
            // Pressing the running one again starts it over (round 8: it used to stop it and drop back to the menu).
            if (m_StoryActive && m_StorySource == sc) { m_Paused = false; SeekStory(0f); return; }
            StartStory(index);
        }

        public bool StartStory(int index) => index >= 0 && index < m_Scenarios.Count && RunScenario(m_Scenarios[m_LastStory = index]);

        /// <summary>Run any sequence: a built-in demo, or one from the activation API / an AI harness.</summary>
        public bool RunScenario(AnatomyCubeStory.Scenario sc)
        {
            if (!m_IndexReady) { Notify("sequences are still indexing - a few seconds", true); return false; }
            if (m_StoryActive) StopStory();
            StopMotion();
            m_StorySource = sc;
            var run = m_Narration ? AnatomyCubeStory.Narrated(sc) : sc;
            if (m_PartsWanted) m_PartsWanted = false;
            if (View == PartsView) SetSpot(0);
            BeginAtlasLesson(sc, run);
            m_StoryChunks.Clear(); m_StoryMeshes.Clear(); m_StoryBuilt = 0;
            m_StoryIdSet = new HashSet<int>(m_Story.Ids);
            for (int s = 0; s < StorySystemCount; s++)
            {
                var ids = Geo(s).ChunkIds;
                for (int i = 0; i < ids.Length; i++)
                    foreach (var id in ids[i])
                        if (m_StoryIdSet.Contains(id)) { m_StoryChunks.Add((s, i)); break; }
            }
            m_StoryActive = true; m_Paused = false; m_VoiceStep = -2; m_VoiceRestart = true; m_StoryLens = false; m_StoryDim = 0f;
            m_StoryOrderVersion = -1; m_CaptionStep = -99;
            // Round 5 ("it looks like a chicken leg ... good to have the skin on top visible"; "if you are
            // showing zoom, you have to show the body"): the skin as faint glass for the sequence, unless
            // the user chose a skin; it goes back off when the sequence ends.
            if (!FullDetailLesson && Skin == 0 && m_Shells.Count == 2) { SetSkinQuiet(1); m_StorySkinAuto = true; }
            m_ViewerSpin = Quaternion.identity;   // round 8: every sequence starts square to the body, however the viewer was turned
            BeginZoom();
            m_SavedLens = (LensShape, Style, RequestedSize, m_Cube.position);
            // The low-resolution skeleton becomes a faint glass figure around the sequence.
            ApplySkeletonLook();
            Shader.SetGlobalTexture("_StoryTex", m_Story.Texture);
            Shader.SetGlobalFloat("_StoryClock", 0f);
            if (m_Menu != null) m_Menu.SetPage(2);
            BeginVitals(sc);   // SENSORS (0.2.42): the instrument and its monitor, when the sequence explains one
            StartCoroutine(LoadClips(sc, m_SpeedIdx));
            string atlas = View != PartsView ? "" : UsingPartsLesson ? "BP3D • " : "Original atlas • ";
            Notify(atlas + sc.Title, false);
            Debug.Log($"[CubeStory] start {sc.Name}: {m_Story.Ids.Count} structures in {m_StoryChunks.Count} chunks, period {run.Period:F1} s, {m_Story.StepCount} steps" +
                      (run != sc ? " (narrated)" : "") + (m_Story.Missing.Count > 0 ? $"; unmatched: {string.Join(", ", m_Story.Missing)}" : ""));
            return true;
        }

        (Shape shape, int style, float size, Vector3 pos) m_SavedLens;

        public void StopStory()
        {
            if (!m_StoryActive) return;
            m_StoryActive = false;
            Shader.SetGlobalVector("_LessonKnee", Vector4.zero);
            m_StoryThin = 0; m_StorySlowFor = m_StoryFastFor = 0f;
            EndVitals();
            EndZoom();
            m_Story.End(); EndAtlasLesson(); m_StorySource = null;
            foreach (var m in m_StoryMeshes) Destroy(m.mesh);
            ClearStoryGroups();
            m_StoryChunks.Clear(); m_StoryMeshes.Clear(); m_OverlayMeshes.Clear();
            if (m_Voice != null) m_Voice.Stop();
            AnatomyCubeTts.Stop();
            EndFocus();
            if (m_StoryLens)
            {
                // Put the lens back the way the user had it.
                m_StoryApplying = true;
                SetShape(m_SavedLens.shape); SetStyle(m_SavedLens.style);
                m_StoryApplying = false;
                RequestedSize = m_SavedLens.size; m_Cube.position = m_SavedLens.pos;
                m_StoryLens = false;
            }
            if (m_StorySkinAuto) { m_StorySkinAuto = false; if (Skin == 1) SetSkinQuiet(0); }
            ApplySkeletonLook();
            ApplyScheme(force: true);
            Shader.SetGlobalFloat("_StoryDim", 0f); Shader.SetGlobalFloat("_StoryActiveGlass", 0f);
            if (m_StoryLabel != null) m_StoryLabel.text = "";
            if (m_Steps != null) m_Steps.gameObject.SetActive(false);
            HideCallouts(); HideStimuli();
        }

        /// <summary>The reference skeleton: ivory, or glass (rim-lit, see-through) for GLASS BONES and during sequences.</summary>
        void ApplySkeletonLook()
        {
            if (m_Shells.Count == 0) return;
            bool glass = m_StoryActive || GlassBones;
            foreach (var m in new[] { m_Shells[0].Mat, m_Shells[0].Fast })
            {
                SetBlend(m, glass);
                // Round 16 (owner: "in passthrough the body is so faint that I can't see the body or where it's focusing"): the
                // sequence's glass skeleton is dense enough to read against a bright room (it was 0.14, then dimmed again).
                m.SetColor("_Tint", m_StoryActive && FullDetailLesson ? new Color(.62f,.60f,.57f,.24f) : glass ? new Color(0.93f, 0.87f, 0.74f, m_StoryActive ? 0.36f : 0.2f) : Tints[0]);
                m.SetFloat("_Rim", glass && !(m_StoryActive && FullDetailLesson) ? 1f : 0f);
                if (!glass) m.renderQueue = (int)RenderQueue.Geometry;
            }
        }

        public void SetGlassBones(bool on)
        {
            ApplyGlassBones(on);
            Notify(on ? "GLASS BONES: the skeleton is see-through" : "bones solid", false);
        }

        bool m_LookApplied;

        void ApplyGlassBones(bool on)
        {
            GlassBones = on;
            ApplySkeletonLook();
            // In the lens too: the bone system is drawn as glass, so what is inside bone shows.
            if (m_Systems.Count > 0)
                foreach (var m in new[] { m_Systems[0].Mat, m_Systems[0].Fast })
                {
                    m.SetFloat("_SwatchStyle", on ? 2f : -1f);
                    SetBlend(m, on || SeeThrough[EffectiveStyle]);
                }
        }

        public void SetSideMode(bool on)
        {
            SideMode = on;
            Shader.SetGlobalFloat("_SideMode", on && m_IndexReady ? 1f : 0f);
            Notify(on ? "SIDES: left = blue + dots, right = orange + stripes" : "sides off", false);
        }

        /// <summary>Big L and R letters floating beside the body, shown with SIDES (they turn with the body).</summary>
        void BuildSideLetters()
        {
            TextMeshPro Letter(string t, Color c)
            {
                var go = new GameObject("Side letter " + t);
                var l = go.AddComponent<TextMeshPro>();
                l.text = t; l.fontSize = 1.4f; l.alignment = TextAlignmentOptions.Center; l.color = c; l.fontStyle = FontStyles.Bold;
                l.rectTransform.sizeDelta = new Vector2(0.3f, 0.3f);
                go.SetActive(false);
                return l;
            }
            m_SideL = Letter("L", new Color(0.2f, 0.6f, 1f)); m_SideR = Letter("R", new Color(1f, 0.7f, 0.1f));
        }

        void UpdateSideLetters()
        {
            if (m_SideL == null) return;
            bool show = SideMode && m_Body != null;
            m_SideL.gameObject.SetActive(show); m_SideR.gameObject.SetActive(show);
            if (!show) return;
            var cam = Camera.main;
            // The body's right is +X in body space (its "R" goes on ITS right, which faces the viewer's left).
            m_SideR.transform.position = BodyT.TransformPoint(new Vector3(m_BodyMax.x + 0.12f, 1.2f, 0f));
            m_SideL.transform.position = BodyT.TransformPoint(new Vector3(m_BodyMin.x - 0.12f, 1.2f, 0f));
            if (cam != null)
                foreach (var l in new[] { m_SideL, m_SideR }) l.transform.rotation = Quaternion.LookRotation(l.transform.position - cam.transform.position, Vector3.up);
        }

        /// <summary>A chunk's mesh with only the triangles of the given structures (shared vertex buffer, filtered indices).</summary>
        static Mesh BuildFilteredMesh(byte[] bytes, in Chunk c, HashSet<int> ids, out int tris)
        {
            var keep = new List<ushort>(c.Tris * 3);
            int io = (int)c.IdxOff;
            for (int t = 0; t < c.Tris; t++)
            {
                int a = bytes[io + t * 6] | (bytes[io + t * 6 + 1] << 8);
                int vo = (int)c.VertOff + a * Stride;
                if (!ids.Contains(bytes[vo + 6] | (bytes[vo + 7] << 8))) continue;
                for (int k = 0; k < 3; k++) keep.Add((ushort)(bytes[io + t * 6 + k * 2] | (bytes[io + t * 6 + k * 2 + 1] << 8)));
            }
            tris = keep.Count / 3;
            if (tris == 0) return null;
            var m = new Mesh { name = "filtered", indexFormat = IndexFormat.UInt16 };
            m.SetVertexBufferParams(c.Verts, Layout);
            m.SetVertexBufferData(bytes, (int)c.VertOff, 0, c.Verts * Stride, 0, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.SetIndexBufferParams(keep.Count, IndexFormat.UInt16);
            m.SetIndexBufferData(keep, 0, 0, keep.Count, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.subMeshCount = 1;
            m.SetSubMesh(0, new SubMeshDescriptor(0, keep.Count), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.bounds = new Bounds(new Vector3(0.5f, 0.5f, 0.5f), Vector3.one);
            m.UploadMeshData(true);
            return m;
        }

        readonly List<int> m_OverlayMeshes = new List<int>();
        int m_OverlayVersion = -1, m_StoryTris;
        bool m_OverlayShed;

        static readonly int LessonMotionId = Shader.PropertyToID("_LessonMotion");

        void DrawStory()
        {
            var motion = m_Story.LessonMotion(m_Story.Clock);
            Shader.SetGlobalVector(LessonMotionId, motion);
            Vector4 joint = ImplantLandmarks.TibiaPlateau;
            joint.w = (m_Story.Current.Id == "care-knee" || m_Story.Current.Id=="knee-reflex") && !UsingPartsLesson ? .16f*motion.x : 0;
            Shader.SetGlobalVector("_LessonKnee", joint);
            // Build the filtered meshes progressively (a few per frame) so starting a sequence never stalls.
            int per = m_Governor.UnderPressure ? 8 : 32;
            for (int b = 0; b < per && m_StoryBuilt < m_StoryChunks.Count; b++, m_StoryBuilt++)
            {
                var (s, i) = m_StoryChunks[m_StoryBuilt];
                var mesh = BuildFilteredMesh(Geo(s).Bytes, in Geo(s).Chunks[i], m_StoryIdSet, out int tris);
                if (mesh != null) { m_StoryMeshes.Add((s, i, mesh, tris)); m_OverlayVersion = -1; }
            }
            BuildStoryGroups();
            var body2world = StoryBodyToWorld;   // zoomed sequences are drawn magnified beside the body
            int total = 0;
            // A see-through style chosen during the sequence also makes its resting body glass.
            // Frame guard (round 4: "during animation the FPS gets below 60, looking through it"): the
            // glass layers cost fill rate; held below ~70 FPS for 0.75 s they are thinned in order
            // (x-ray overlay, glass skeleton, the see-through rest), and come back after 3 s at speed.
            // (0.2.66: only once the frame guard has run out of pixel levers and hands out the shed stage - one controller)
            bool slow = m_GovernorActive && m_LastFrameMs > 14.3f && m_Guard.Shed >= 1;
            m_StorySlowFor = slow ? m_StorySlowFor + Time.unscaledDeltaTime : 0f;
            m_StoryFastFor = slow ? 0f : m_StoryFastFor + Time.unscaledDeltaTime;
            // Round 7 (dips to 44 FPS mid-sequence): react within 0.3 s, come back only after 4 s at speed.
            if (m_StorySlowFor > 0.3f && m_StoryThin < 4) { m_StoryThin++; m_StorySlowFor = 0f; }
            if (m_StoryFastFor > 4f && m_StoryThin > 0) { m_StoryThin--; m_StoryFastFor = 0f; }
            bool see = (StorySeeThrough || (!FullDetailLesson && SeeThrough[Style])) && m_StoryThin < 3;
            Shader.SetGlobalFloat("_StorySeeThrough", see ? 1f : 0f);
            Shader.SetGlobalFloat("_StorySeeLevel", StorySeeThrough ? CurrentSeeLevel : 1f);
            // Round 11 (owner: "the How it works view is faint: I cannot see anything there"): the ACTIVE parts are always solid
            // and bright - only the resting structures around them are glass (drawn after them, so the active parts show
            // through). They used to be glass too, behind glass skin and a glass skeleton: three veils deep.
            // Round 16: HOLLOW makes the explained parts glass as well (in the body and in the boxes). Round 16c (owner, BREATHING:
            // "even if I select hollow it shows the lung as a solid ... I'm selecting the styles, nothing affects the lung, only the
            // hologram"): every see-through STYLE (X-RAY, GLASS, HOLOGRAM, SECTION) does the same, each in its own way (shader), and
            // the glass draws front faces only - the lobes behind one another no longer stack up into a solid.
            bool hollow = (StoryHollow || (!FullDetailLesson && SeeThrough[Style])) && see;
            if (m_StoryGlassApplied != hollow)
            {
                m_StoryGlassApplied = hollow;
                foreach (var sd in m_Systems)
                {
                    SetBlend(sd.Story, hollow); SetBlend(sd.Sub, hollow);
                    sd.Story.SetFloat("_Cull", (float)(hollow ? CullMode.Back : CullMode.Off));
                    sd.Story.renderQueue = sd.Sub.renderQueue = hollow ? (int)RenderQueue.Transparent + 5 : (int)RenderQueue.Geometry;
                }
            }
            Shader.SetGlobalFloat("_StoryActiveGlass", hollow ? 1f : 0f);
            {
                var lb = m_Story.LiveBounds(out bool anyLive);
                Shader.SetGlobalFloat("_XrayThrough", XrayThrough && anyLive ? 1f : 0f);
                if (anyLive) Shader.SetGlobalVector("_StoryFocusWS", new Vector4(0, 0, 0, 0) + (Vector4)BodyT.TransformPoint(lb.center) + new Vector4(0, 0, 0, lb.extents.magnitude * BodyScale));
            }
            // Round 5 ("it went to 40-50 FPS on the heartbeat ... 279k triangles ... have the FPS correction
            // all the time"): a sequence's meshes are inside the frame budget too. Chunks holding a live
            // structure always draw; the resting ones draw nearest-to-the-action first until the budget
            // (which the governor lowers when the rate drops) is used, and at guard level 4 they get 60 %.
            StoryDrawOrder();
            m_StoryWant = 0; foreach (var sm in m_StoryMeshes) m_StoryWant += see ? sm.tris + sm.tris / 4 : sm.tris;
            // What must draw whatever happens (the live parts): the skeleton stays unless even these do not fit beside it.
            m_StoryLiveWant = 0;
            if (StoryGroupsReady) { GroupDrawOrder(); for (int k = 0; k < m_StoryGroups.Count; k++) if (m_GroupLive[k]) m_StoryLiveWant += m_StoryGroups[k].Tris; }
            else for (int k = 0; k < m_StoryMeshes.Count; k++) if (k < m_StoryLiveChunk.Length && m_StoryLiveChunk[k]) m_StoryLiveWant += m_StoryMeshes[k].tris;
            if (see) m_StoryLiveWant += m_StoryLiveWant / 4;
            int detail = PrepareTissueDetail();
            int detailReserve = detail;
            // 3 % kept back (round 8): with the skeleton kept, TOUCH / SMELL / DIGESTION landed at 301k of 300k.
            float cap = Mathf.Max(60000f, m_Governor.Budget * 0.97f - m_ContextTris - detailReserve) * (m_StoryThin >= 4 ? 0.6f : 1f);
            // Round 11: the boxes redraw their regions, inside the same budget - with boxes shown the body's resting parts get
            // 60 % of it and the boxes the rest (lit parts always draw in the body).
            // Round 12 (owner: "on the second level even the mesh is half rendered ... patches missing"): the boxes are what you
            // look at, so they draw FIRST, up to 60 % of the budget (box 2 takes up to 70 % of that when box 3 is on); the body's
            // resting parts get what is left (its lit parts always draw). Until 0.2.30 the body went first and the boxes got the
            // leftovers - whole chunks were cut out of them.
            float capAll = cap;
            m_StoryDropped = 0; m_BoxNeed = 0; m_BoxSkipped = 0; m_Box2Drawn = m_Box3Drawn = false;
            // Round 16: when box 2 holds the whole local system it is what you read, so it gets 85 % (the body keeps its lit parts,
            // which always draw, and sheds the resting copies first); box 3 is small (an eye) and takes the rest.
            int boxTris = 0; float boxCap = capAll * (StoryZoomed && m_ZoomLocal ? 0.85f : 0.6f);
            if (FullDetailLesson) boxCap=Mathf.Min(boxCap, Mathf.Max(0,capAll-m_StoryLiveWant));
            if (StoryZoomed) boxTris = DrawZoomBox(boxCap * (StoryZoomMode == 3 ? (m_ZoomLocal ? 0.82f : 0.7f) : 1f));
            if (m_StoryThin < 1) boxTris += DrawSubCube(Mathf.Max(0f, boxCap - boxTris)); else { SubCubeShown = false; HideBox3(); }
            cap = Mathf.Max(0f, capAll - boxTris);
            if (StoryGroupsReady) total = DrawStoryGroups(body2world, see, cap);
            else foreach (int k in m_StoryOrder)
            {
                var (s, i, mesh, tris) = m_StoryMeshes[k];
                if (CirculationLesson && !m_StoryLiveChunk[k]) continue;
                if (!m_StoryLiveChunk[k] && total + tris > cap) { m_StoryDropped += tris; continue; }
                var m = body2world * ChunkMatrix(in Geo(s).Chunks[i]);
                var rp = new RenderParams(m_Systems[s].Story) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                Graphics.RenderMesh(rp, mesh, 0, m);
                total += tris;
                if (see)
                {
                    // Each triangle is drawn by one of the two passes (the other collapses it): extra vertex work only.
                    var rg = new RenderParams(m_Systems[s].Ghost) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                    Graphics.RenderMesh(rg, mesh, 0, m);
                    total += tris / 4;
                }
            }
            // Box 2 redraws the chunks in its region, clipped to it (round 11); box 3 the newest part's, the first thing the
            // frame guard drops. Before the x-ray overlay, which is shed when the budget is already full.
            total += boxTris;   // the boxes were drawn first (above)
            // X-ray / ghost: the meshes that hold a live x-ray or ghosted structure, drawn again through everything.
            // The overlay is extra vertex work: it is dropped when the sequence already fills the budget.
            m_OverlayShed = m_Story.GhostLive && (total + m_ContextTris > m_Governor.Budget * 0.9f || m_StoryThin >= 1);
            if (m_Story.GhostLive && !m_OverlayShed)
            {
                if (m_OverlayVersion != m_Story.LiveVersion)
                {
                    m_OverlayVersion = m_Story.LiveVersion; m_OverlayMeshes.Clear();
                    var want = new HashSet<int>();
                    foreach (int b in m_Story.Live) foreach (int id in m_Story.BeatIds(b)) want.Add(id);
                    for (int k = 0; k < m_StoryMeshes.Count; k++)
                        foreach (var id in Geo(m_StoryMeshes[k].system).ChunkIds[m_StoryMeshes[k].chunk])
                            if (want.Contains(id)) { m_OverlayMeshes.Add(k); break; }
                }
                foreach (int k in m_OverlayMeshes)
                {
                    var (s, i, mesh, tris) = m_StoryMeshes[k];
                    var rp = new RenderParams(m_Systems[s].Overlay) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                    Graphics.RenderMesh(rp, mesh, 0, body2world * ChunkMatrix(in Geo(s).Chunks[i]));
                    total += tris / 2;   // vertex-bound only: counted at half
                }
            }
            int tissueDraws = detail > 0 ? DrawTissueDetail(body2world) : 0;
            if (tissueDraws>0) total += detail; // Prepare returns the sum for all detail layers.
            m_StoryTris = total; m_SubmittedTris = total;
            m_Draws = (StoryGroupsReady ? StoryDraws : m_StoryMeshes.Count) + tissueDraws;
            DrawBeams();
        }

        readonly HashSet<int> m_StoryLiveIds = new HashSet<int>();
        readonly List<int> m_StoryOrder = new List<int>();
        bool[] m_StoryLiveChunk = new bool[0];
        int m_StoryOrderVersion = -1, m_StoryDropped, m_StoryWant, m_StoryLiveWant;
        /// <summary>Triangles of resting structures left out this frame to hold the frame rate.</summary>
        public int StoryDropped => m_StoryDropped;

        /// <summary>Live chunks first, then the rest by distance from what is happening (rebuilt when the live set changes).</summary>
        void StoryDrawOrder()
        {
            if (m_StoryOrderVersion == m_Story.LiveVersion && m_StoryOrder.Count == m_StoryMeshes.Count) return;
            m_StoryOrderVersion = m_Story.LiveVersion;
            int n = m_StoryMeshes.Count;
            var want = m_StoryLiveIds; want.Clear();
            foreach (int b in m_Story.Live) foreach (int id in m_Story.BeatIds(b)) want.Add(id);
            var lb = m_Story.LiveBounds(out bool any);
            Vector3 c = any ? lb.center : m_Story.ShownBounds().center;
            if (m_StoryLiveChunk.Length < n) m_StoryLiveChunk = new bool[Mathf.Max(n, 64) * 2];
            var key = new float[n];
            m_StoryOrder.Clear();
            for (int k = 0; k < n; k++)
            {
                var (s, i, _, _) = m_StoryMeshes[k];
                bool live = false;
                foreach (var id in Geo(s).ChunkIds[i]) if (want.Contains(id)) { live = true; break; }
                m_StoryLiveChunk[k] = live;
                ref var ch = ref Geo(s).Chunks[i];
                var mid = (ch.Min + ch.Max) * 0.5f; if (FlipX) mid.x = -mid.x;
                key[k] = live ? -1f : (mid - c).sqrMagnitude;
                m_StoryOrder.Add(k);
            }
            m_StoryOrder.Sort((a, b) => key[a].CompareTo(key[b]));
        }

        /// <summary>
        /// Which structures each chunk holds, and every structure's body-space bounds and
        /// centroid. A worker thread reads the packed vertices once (about 11M), so the demos
        /// can draw exactly the triangles they name and animate about real centroids.
        /// </summary>
        IEnumerator BuildIndex()
        {
            var bytes = new List<byte[]>(); var chunks = new List<Chunk[]>();
            foreach (var sd in m_Systems) { bytes.Add(sd.Bytes); chunks.Add(sd.Chunks); }
            var task = System.Threading.Tasks.Task.Run(() => ScanIds(bytes, chunks));
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) { Debug.LogError("[Cube] index scan failed: " + task.Exception); yield break; }
            var r = task.Result;
            for (int s = 0; s < m_Systems.Count; s++) m_Systems[s].ChunkIds = r.ids[s];
            if (m_Mid.Count == m_Systems.Count)
            {
                var mb = new List<byte[]>(); var mc = new List<Chunk[]>();
                foreach (var sd in m_Mid) { mb.Add(sd.Bytes); mc.Add(sd.Chunks); }
                var mt = System.Threading.Tasks.Task.Run(() => ScanIds(mb, mc));
                while (!mt.IsCompleted) yield return null;
                if (!mt.IsFaulted) for (int s = 0; s < m_Mid.Count; s++) m_Mid[s].ChunkIds = mt.Result.ids[s];
            }
            AnatomyCubeStory.SetNameSet(m_Names.Values);
            m_Story.Bind(r.width, r.min, r.max, r.centroid, r.system, m_Names);
            BuildAnatomy(r.system, r.width);
            m_Story.RegionPoint = RegionPoint;
            m_Story.EyeInBody = () => Camera.main != null ? BodyT.InverseTransformPoint(Camera.main.transform.position) : new Vector3(0f, 1.6f, 1f);
            Shader.SetGlobalTexture("_StoryTex", m_Story.Texture);
            m_IndexReady = true;
            Debug.Log($"[Cube] structure index: {r.count} structures, ids < {r.width}, {r.ms:F0} ms on a worker thread");
        }

        static (ushort[][][] ids, Vector3[] min, Vector3[] max, Vector3[] centroid, byte[] system, int width, int count, double ms)
            ScanIds(List<byte[]> bytes, List<Chunk[]> chunks)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int N = 65536;
            var min = new Vector3[N]; var max = new Vector3[N]; var sum = new Vector3[N]; var n = new int[N];
            var stamp = new int[N]; int serial = 0, maxId = 0;
            var sys = new byte[N]; for (int k = 0; k < N; k++) sys[k] = 255;
            var ids = new ushort[bytes.Count][][];
            var list = new List<ushort>(64);
            for (int s = 0; s < bytes.Count; s++)
            {
                var b = bytes[s]; var cs = chunks[s];
                ids[s] = new ushort[cs.Length][];
                for (int i = 0; i < cs.Length; i++)
                {
                    var c = cs[i]; serial++; list.Clear();
                    Vector3 ext = (c.Max - c.Min) / 65535f;
                    int o = (int)c.VertOff;
                    for (int v = 0; v < c.Verts; v++, o += Stride)
                    {
                        int id = b[o + 6] | (b[o + 7] << 8);
                        var p = new Vector3(c.Min.x + (b[o] | (b[o + 1] << 8)) * ext.x,
                                            c.Min.y + (b[o + 2] | (b[o + 3] << 8)) * ext.y,
                                            c.Min.z + (b[o + 4] | (b[o + 5] << 8)) * ext.z);
                        if (n[id] == 0) { min[id] = p; max[id] = p; }
                        else { min[id] = Vector3.Min(min[id], p); max[id] = Vector3.Max(max[id], p); }
                        sum[id] += p; n[id]++;
                        if (stamp[id] != serial) { stamp[id] = serial; list.Add((ushort)id); if (id > maxId) maxId = id; if (sys[id] == 255) sys[id] = (byte)s; }
                    }
                    ids[s][i] = list.ToArray();
                }
            }
            int width = maxId + 1, count = 0;
            var cen = new Vector3[width]; var mn = new Vector3[width]; var mx = new Vector3[width]; var sy = new byte[width];
            for (int id = 0; id < width; id++)
            {
                if (n[id] == 0) { sy[id] = 255; continue; }
                count++; cen[id] = sum[id] / n[id]; mn[id] = min[id]; mx[id] = max[id]; sy[id] = sys[id];
            }
            return (ids, mn, mx, cen, sy, width, count, sw.Elapsed.TotalMilliseconds);
        }

        // ---- tissue filter ----------------------------------------------------------------------

        public void SetLens(int index)
        {
            m_Lens = ((index % Lenses.Length) + Lenses.Length) % Lenses.Length;
            TissueCats = Lenses[m_Lens].Mask;
            m_CapValid = false;
            UploadCats();
            ApplyScheme();
            Notify("TISSUE " + Lenses[m_Lens].Name, false);
        }

        void Notify(string text, bool warn)
        {
            m_Notice = warn ? $"<color=#FFC34D>{text}</color>" : text;
            m_NoticeUntil = Time.unscaledTime + 4f;
        }

        /// <summary>Store renders (0.2.49): a fixed frame time while frames are taken offline (each takes about a second to
        /// render), so what animates by time - an implant sliding into place, a hologram turning, the physiology - moves at the
        /// video's 30 frames a second. Now is the app's clock: the real one, or the offline one while it runs.</summary>
        internal static float OfflineDt = -1f;
        float m_OfflineNow;
        internal float Now => m_OfflineNow;   // one continuous clock (real frame times, or the fixed offline step), so nothing jumps when renders switch it

        // ---- per frame -------------------------------------------------------------------

        void Update()
        {
            if (m_OriginMoved) { m_OriginMoved = false; if (m_Body != null && m_Shells.Count == 2) RecenterAll(); }
            m_Frame++;
            float dt = OfflineDt > 0f ? OfflineDt : Time.unscaledDeltaTime;
            m_OfflineNow += dt;
            TrackFrameTime(dt);
            if (m_Cube == null) return;
            PhaseStart();
            HandleInput(dt);
            UpdatePicker();
            Phase(0);
            if (m_Body != null) m_Cube.rotation = m_Body.rotation;   // the lens stays square to the body
            m_Cube.localScale = Vector3.one * m_Size;
            Shader.SetGlobalMatrix("_CubeWorldToLocal", m_Cube.worldToLocalMatrix);
            Shader.SetGlobalVector("_CubeCenterSize", new Vector4(m_Cube.position.x, m_Cube.position.y, m_Cube.position.z, m_Size));
            Shader.SetGlobalFloat("_Style", EffectiveStyle);
            Shader.SetGlobalFloat("_Segment", Segment);
            Shader.SetGlobalFloat("_StoryStyle", Style);
            Shader.SetGlobalFloat("_TunnelMode", TunnelMode);
            Shader.SetGlobalFloat("_SpotId", m_StoryActive ? 0f : SpotId);
            Shader.SetGlobalFloat("_SpotDim", 0.4f);
            Shader.SetGlobalFloat("_StoryMode", m_StoryActive ? 1f : 0f);
            Shader.SetGlobalMatrix("_BodyWorldToLocal", BodyT.worldToLocalMatrix);
            Shader.SetGlobalMatrix("_BodyLocalToWorld", BodyT.localToWorldMatrix);
            // No lens outline at all during WHAT HAPPENS (round 8: "I don't want to see the cube ... and why there is
            // still a circle" - a step's sphere lens): a step's lens still reveals its detail, without the frame.
            m_WireRenderer.enabled = !m_StoryActive && !MotionActive && !LensHidden;
            Shader.SetGlobalFloat("_SideMode", SideMode && m_IndexReady ? 1f : 0f);
            // The lens wire is the budget meter in the world: green, yellow, red. Pulsing white while selected.
            var zone = AnatomyCubeMenu.Zone(BudgetUsed, LensLimited);
            // Remote: the in-body lens is a gently pulsing outline (its content is in the viewer).
            if (Remote) zone = Color.Lerp(zone, Color.white, 0.25f + 0.25f * Mathf.Sin(Time.unscaledTime * 3f));
            m_WireRenderer.sharedMaterial.color = LensSelected ? Color.Lerp(Color.white, zone, 0.25f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f)) : zone;
            m_Label.gameObject.SetActive(!m_StoryActive && !m_VideoMode && !LensHidden);
            m_Activation?.Poll(dt);
            PollAsk(dt);
            UpdateDetail();
            UpdateTour(dt);
            Phase(1);

            // The opening: nothing else is drawn until the cube flies into the body (AnatomyCubeIntro).
            if (m_IntroHold)
            {
                if (m_Menu != null && m_Menu.gameObject.activeSelf) m_Menu.gameObject.SetActive(false);
                m_WireRenderer.enabled = false; if (m_Label != null) m_Label.gameObject.SetActive(false);   // the lens appears when the cube lands
                return;
            }

            if (!Ready)
            {
                if (m_Shells.Count == 2) DrawContext();
                SetLabel();
                return;
            }
            if (!m_LookApplied) { m_LookApplied = true; ApplyGlassBones(GlassBones); }   // glass bones by default (round 5)
            if (m_PerfHud == null && m_Frame % 30 == 0)
            {
                // Round 7: the FPS readout lower in view, out of the way of what you look at.
                var hud = GameObject.Find("Perf HUD");
                if (hud != null) { m_PerfHud = hud.transform; var lp = m_PerfHud.localPosition; m_PerfHud.localPosition = new Vector3(lp.x, -0.27f, lp.z); }
            }
            // CELLULAR begin (0.3.0): while the Krebs film runs it is the whole frame - no body, no lens, no sequence.
            if (CellularActive)
            {
                if (m_StoryActive) StopCellular();   // a sequence was started from somewhere else: it takes over
                else
                {
                    // One body, one cube (owner, 16 Nov): the film shows the whole person in its own view; the app's body is not drawn.
                    CellUpdBegin();   // (the film's own main-thread time and allocations: AnatomyCubeCellularBudget.cs)
                    Govern(dt); CellProf(1);
                    if (m_Platform != null && m_Platform.activeSelf) m_Platform.SetActive(false);
                    m_SubmittedTris = 0; m_Draws = 0;
                    CellularFrame(dt); CellMapFilmTick(); CellProf(18); UpdateHandMenu(dt); CellUpdEnd(); return;
                }
            }
            // BODY MAP: the CELLULAR tab's main view while no film plays (AnatomyCubeCellularMap), the whole frame like a film.
            if (CellMapActive)
            {
                if (m_StoryActive || MechActive) CellMapClose();
                else
                {
                    Govern(dt);
                    if (m_Platform != null && m_Platform.activeSelf) m_Platform.SetActive(false);
                    m_SubmittedTris = 0; m_Draws = 0;
                    CellMapFrame(dt); UpdateHandMenu(dt); return;
                }
            }
            // CELLULAR end
            // CELLULAR-MECH begin: while a mechanism runs it is the whole frame, like the film.
            if (MechActive) { if (m_StoryActive || CellularActive) MechStop(); else { Govern(dt); Shader.SetGlobalFloat("_StoryMode", 1f); m_SubmittedTris = 0; m_Draws = 0; if ((m_BenchSkip & BenchSkip.Context) == 0) DrawContext(); MechFrame(dt); UpdateHandMenu(dt); return; } }
            // CELLULAR-MECH end
            Govern(dt);
            UpdateThumbSticks(dt);
            UpdateMotion(dt);
            Phase(2);
            UpdateRemote(dt);
            UpdateSideLetters();
            Phase(3);
            if (m_StoryActive)
            {
                m_SpotTris = 0;
                if ((m_BenchSkip & BenchSkip.Context) == 0) DrawContext();
                Phase(4);
                if (VitalsLive) VitalsDriveStory(dt); else PlayerTick(dt);   // LIVE: the instrument leads, the body follows
                Phase(5);
                UpdateZoom();
                Phase(6);
                StoryStarts();
                if (!VitalsLive) Narrate();
                Phase(7);
                if ((m_BenchSkip & BenchSkip.Story) == 0) DrawStory();
                Phase(8);
                if (m_StoryLens && (m_BenchSkip & BenchSkip.StoryLens) == 0)
                {
                    // A step put the lens on a part: the full-resolution anatomy around it, in what is left of the budget.
                    int storyTris = m_StoryTris;
                    m_LensBudget = Math.Max(MinLensBudget, m_Governor.Budget - m_ContextTris - storyTris);
                    DrawChunks();
                    if (!m_HoldSize) AdaptSize();
                    m_StoryLensTris = m_SubmittedTris;
                    m_SubmittedTris = storyTris + m_StoryLensTris;
                }
                Phase(9);
                UpdateFocus(dt);
                SetStoryLabel();
                UpdateVitals(dt);
                UpdateHandMenu(dt);
                Phase(10);
                return;
            }
            if (m_StoryLabel != null && m_StoryLabel.gameObject.activeSelf) m_StoryLabel.gameObject.SetActive(false);
            if ((m_BenchSkip & BenchSkip.Context) == 0) DrawContext();
            if (MotionActive || LensHidden)
            {
                // A motion: the moving skeleton only (the lens steps aside until it stops). LENS hidden (round 9: "the lens
                // cube sticks on ... I don't know how to get rid of it"): the body alone, whole.
                m_SubmittedTris = 0; m_Draws = 0;
                SetLabel(); UpdateHandMenu(dt);
                return;
            }
            DrawChunks();
            UpdateCaps(dt, Remote ? RemoteMatrix * BodyT.localToWorldMatrix : BodyT.localToWorldMatrix);
            DrawSpot();
            if (!m_HoldSize) AdaptSize();
            UpdateCentreName(dt);
            SetLabel();
            UpdateHandMenu(dt);
        }

        /// <summary>Feed the governor the measured frame, and apply whatever it decides.</summary>
        void Govern(float dt)
        {
            FrameTimingManager.CaptureFrameTimings();
            float gpu = FrameTimingManager.GetLatestTimings(1, m_Timing) > 0 && m_Timing[0].gpuFrameTime > 0
                ? (float)m_Timing[0].gpuFrameTime : -1f;
            if (gpu > 0f) m_LastGpuMs = m_LastGpuMs < 0f ? gpu : m_LastGpuMs * 0.9f + gpu * 0.1f;
            // CPU main thread too (round 7: which one is slow - drawing, or the app's own work?).
            float cpu = m_Timing[0].cpuMainThreadFrameTime > 0 ? (float)m_Timing[0].cpuMainThreadFrameTime : -1f;
            if (cpu > 0f) m_LastCpuMs = m_LastCpuMs < 0f ? cpu : m_LastCpuMs * 0.9f + cpu * 0.1f;
            // (the main thread's time includes waiting for the display: at half rate it reads a whole frame and says nothing.
            //  The wait and the render thread are kept apart for the FPS line.)
            if (cpu > 0f) { float w = (float)m_Timing[0].cpuMainThreadPresentWaitTime, rt = (float)m_Timing[0].cpuRenderThreadFrameTime; m_LastCpuWaitMs = m_LastCpuWaitMs < 0f ? w : m_LastCpuWaitMs * 0.9f + w * 0.1f; m_LastCpuRenderMs = m_LastCpuRenderMs < 0f ? rt : m_LastCpuRenderMs * 0.9f + rt * 0.1f; }
            // The guard was decided once in Start from XRSettings.isDeviceActive. Where the headset's display starts after this
            // object, that read "no device" for the whole session and nothing was ever shed (0.2.60: "full detail" at 31 FPS is
            // consistent with this; not confirmed on a device). Asked again until the device is there (Start now also switches it
            // on in any Android player; this covers a device that comes up late elsewhere).
            if (!m_GovernorActive && !m_GovernorLate && !Measuring && XRSettings.isDeviceActive) { m_GovernorActive = m_GovernorLate = true; Debug.Log("[CubeMetrics] governor on: the XR device became active after start"); }
            // 0.2.66: ONE controller owns the GPU time (AnatomyFrameGuard.cs): foveation, the eye viewport scale, the shed stage of
            // whatever is on screen (the film's rungs, or this governor's ladder, which now only steps down when the guard hands
            // it the shed stage), MSAA. Everywhere in the app, on the runtime's own app GPU time.
            GpuProfFrame();   // PROFILE GPU (AnatomyCubeCellularGpuProfile.cs): while it sweeps, the guard and the governor are held
            if (!CellGuardOn || GpuProfRunning) { CellMetaSample(); return; }
            GuardTick(Time.unscaledDeltaTime, gpu);
            if (!m_GovernorActive) return;
            int before = m_Governor.Changes;
            // The budget binds when it is what keeps the lens smaller than asked, or the reference trimmed.
            bool binding = m_Size < RequestedSize * 0.98f || m_SkinShed || (View == 3 && m_FullMask != FullWanted()) || BudgetUsed > 0.85f
                           || (m_StoryActive && m_StoryTris + m_ContextTris > m_Governor.Budget * 0.8f);
            // (the governor is fed the guard's GPU time: Meta's app GPU time where the runtime gives it, not Unity's, which on
            //  Quest may be the frame interval)
            if (!m_Governor.Tick(dt, m_Guard.Blind ? -1f : m_Guard.GpuMs, SeeThrough[Style], binding)) return;

            if (m_Governor.Changes > before) Notify("Holding 72 FPS: " + m_Governor.LastChange, true);
            ApplyScheme();
        }

        int FullWanted() => LensMask & ~1;   // bone comes from the skeleton shell

        // ---- drawing --------------------------------------------------------------------------

        Vector3 m_TunnelMin, m_TunnelMax;   // body space: the lens's box plus the eye (chunks here may need clipping)

        void ComputeTunnel()
        {
            var body = BodyT; Vector3 half = LensHalf;
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
            for (int i = 0; i < 8; i++)
            {
                var p = body.InverseTransformPoint(m_Cube.TransformPoint(Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), half)));
                mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
            }
            var cam = Camera.main;
            if (cam != null) { var e = body.InverseTransformPoint(cam.transform.position); mn = Vector3.Min(mn, e); mx = Vector3.Max(mx, e); }
            m_TunnelMin = mn - Vector3.one * 0.01f; m_TunnelMax = mx + Vector3.one * 0.01f;
        }

        bool InTunnel(in Chunk c) => !Remote && InTunnelBox(in c);
        bool InTunnelBox(in Chunk c) => !(c.Min.x > m_TunnelMax.x || c.Max.x < m_TunnelMin.x || c.Min.y > m_TunnelMax.y || c.Max.y < m_TunnelMin.y ||
                                       c.Min.z > m_TunnelMax.z || c.Max.z < m_TunnelMin.z);

        /// <summary>
        /// The reference body, planned against the budget FIRST: the skeleton shell always (it is
        /// the reference), the full-view systems in order, the skin if asked, until the budget
        /// minus a lens reserve is spent. The lens gets the rest.
        /// </summary>
        void DrawContext()
        {
            ComputeTunnel();
            int budget = m_Governor.Budget;
            int room = budget - LensReserve;
            var body2world = BodyT.localToWorldMatrix;
            int ctx = 0;
            bool story = m_StoryActive;
            bool skeleton = story || View == 0 || View == 1 || View == 3;
            bool clipBody = !story && !Remote && !MotionActive && !LensHidden;   // remote: the body stays whole, the lens content is in the viewer
            // The skeleton grounds a sequence (owner, round 8: "no grounding of the skeleton ... the user loses track"),
            // so it now outranks the sequence's RESTING parts: those are shed farthest-first (DrawStory's cap), and the
            // skeleton goes only when the live parts alone do not fit beside it, or the frame guard is at level 2.
            // Until round 8 it went whenever the whole sequence wanted the budget (HEARTBEAT: 279k + 1k body).
            var reference = UsingPartsLesson ? m_PartsReference : m_Shells[0];
            m_RefShed = story && (m_StoryLiveWant + TotalTris(reference) + WorldTriangles > budget || m_StoryThin >= 2);   // the VR room counts too (round 9: 105 % on the sky island)
            if (skeleton && !m_RefShed) ctx += DrawSystem(reference, body2world, clipBody, false);
            if (skeleton && !m_RefShed && clipBody && TunnelMode == 1) ctx += DrawTunnelGlass(body2world);
            // Full view: shed systems in order until it fits.
            m_FullMask = 0;
            if (View == 3 && !story && m_Full.Count == Files.Length && Ready)
            {
                int mask = FullWanted(), cost = FullCost(mask);
                foreach (int s in FullShedOrder)
                {
                    if (ctx + cost <= room) break;
                    if ((mask & (1 << s)) != 0) { mask &= ~(1 << s); cost = FullCost(mask); }
                }
                m_FullMask = mask;
                for (int s = 0; s < m_Full.Count; s++) if ((mask & (1 << s)) != 0) ctx += DrawSystem(m_Full[s], body2world, !Remote, true);
            }
            // Skin: asked for, allowed by the governor, and affordable.
            m_SkinShed = false;
            if (PartsActive) ctx += DrawSystem(m_PartsShell, body2world, clipBody, true);
            if (Skin > 0 && !MotionActive && !(story && (m_StorySource?.Id=="care-knee" || m_StorySource?.Id=="knee-reflex")) && (!PartsActive || m_PartsOutline?.Mat != null))
            {
                var skinSd = (UsingPartsLesson || PartsActive) ? m_PartsOutline : story && m_StorySkinAuto && m_StorySkin != null ? m_StorySkin : m_Shells[1];
                int skinCost = TotalTris(skinSd);
                // In a sequence the skin is context only: it draws when the whole sequence still fits beside it.
                if (!m_Governor.SkinAllowed || ctx + skinCost > room || (story && (ctx + skinCost + m_StoryWant > budget || m_StoryThin >= 1))) m_SkinShed = true;
                else ctx += DrawSystem(skinSd, body2world, clipBody, false);
            }
            ctx += WorldTriangles;   // the VR room, when one is on
            m_ContextTris = ctx;
            m_LensBudget = Math.Max(MinLensBudget, budget - ctx - m_SpotTris);
        }

        Material m_TunnelDepth, m_TunnelGlass;

        /// <summary>
        /// GLASS sight line: the skeleton chunks between the eye and the lens, drawn twice more and kept
        /// only inside the sight line - a depth pass, then rim-lit glass with ZTest Equal - so the
        /// nearest bone shows as glass over the lens and nothing behind it stacks (no dots).
        /// </summary>
        int DrawTunnelGlass(Matrix4x4 body2world)
        {
            var sk = m_Shells[0];
            if (m_TunnelDepth == null)
            {
                m_TunnelDepth = new Material(sk.Mat) { name = "Sight line depth" };
                m_TunnelDepth.DisableKeyword("_FAST");
                m_TunnelDepth.SetFloat("_TunnelOnly", 1f); m_TunnelDepth.SetFloat("_ColorMask", 0f);
                m_TunnelDepth.SetFloat("_ZWrite", 1f); m_TunnelDepth.SetFloat("_SrcBlend", (float)BlendMode.One); m_TunnelDepth.SetFloat("_DstBlend", (float)BlendMode.Zero);
                m_TunnelDepth.renderQueue = (int)RenderQueue.Transparent + 1;
                m_TunnelGlass = new Material(m_TunnelDepth) { name = "Sight line glass" };
                m_TunnelGlass.SetFloat("_ColorMask", 15f); m_TunnelGlass.SetFloat("_ZTest", (float)CompareFunction.Equal);
                SetBlend(m_TunnelGlass, true); m_TunnelGlass.renderQueue = (int)RenderQueue.Transparent + 2;
                m_TunnelGlass.SetFloat("_Rim", 1f);
                var t = Tints[0]; m_TunnelGlass.SetColor("_Tint", new Color(t.r, t.g, t.b, 0.28f));
            }
            var rd = new RenderParams(m_TunnelDepth) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
            var rg = new RenderParams(m_TunnelGlass) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
            int tris = 0;
            for (int i = 0; i < sk.Chunks.Length; i++)
            {
                ref var c = ref sk.Chunks[i];
                if (c.Mesh == null || !InTunnel(in c)) continue;
                var m = body2world * ChunkMatrix(in c);
                Graphics.RenderMesh(rd, c.Mesh, 0, m); Graphics.RenderMesh(rg, c.Mesh, 0, m);
                tris += c.Tris;   // two vertex passes, almost all fragments discarded: counted once
            }
            return tris;
        }

        static int TotalTris(SystemData sd) { int t = 0; foreach (var c in sd.Chunks) t += c.Tris; return t; }
        int FullCost(int mask) { int t = 0; for (int s = 0; s < m_Full.Count; s++) if ((mask & (1 << s)) != 0) t += TotalTris(m_Full[s]); return t; }

        int DrawSystem(SystemData sd, Matrix4x4 body2world, bool clipNearLens, bool styled)
        {
            bool slices = styled && EffectiveStyle == 9;
            var rpClip = new RenderParams(sd.Mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
            var rpFast = new RenderParams(sd.Fast) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
            if (sd == m_PartsShell) rpClip.matProps = rpFast.matProps = m_PartsProps;
            int tris = 0;
            for (int i = 0; i < sd.Chunks.Length; i++)
            {
                ref var c = ref sd.Chunks[i];
                if (c.Mesh == null) c.Mesh = BuildMesh(sd.Bytes, in c);
                bool clip = clipNearLens && (slices || InTunnel(in c));
                Graphics.RenderMesh(clip ? rpClip : rpFast, c.Mesh, 0, body2world * ChunkMatrix(in c));
                tris += c.Tris;
            }
            return tris;
        }

        void DrawChunks()
        {
            bool parts = PartsActive;
            var body = BodyT;
            float bodyScale = Mathf.Max(BodyScale, 1e-3f);
            Vector3 half = LensHalf;

            // Lens bounding-box corners into body space -> one conservative AABB.
            Vector3 bmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), bmax = -bmin;
            for (int i = 0; i < 8; i++)
            {
                var c = m_Cube.TransformPoint(Vector3.Scale(new Vector3((i & 1) * 2 - 1, ((i >> 1) & 1) * 2 - 1, ((i >> 2) & 1) * 2 - 1), half));
                var p = body.InverseTransformPoint(c);
                if (FlipX) p.x = -p.x;
                bmin = Vector3.Min(bmin, p); bmax = Vector3.Max(bmax, p);
            }
            // Bounding sphere of the lens (exact for the sphere, a cheap reject for the solids).
            Vector3 sc = body.InverseTransformPoint(m_Cube.position); if (FlipX) sc.x = -sc.x;
            float sr = LensRadius * m_Size / bodyScale, sr2 = sr * sr;
            bool boxLike = LensShape == Shape.Slice || LensShape == Shape.Box;
            // Body space -> lens unit space, to find chunks wholly inside the lens (no clipping needed).
            var bodyToLens = m_Cube.worldToLocalMatrix * body.localToWorldMatrix;
            bool slices = EffectiveStyle == 9;
            m_MeshBuildsPerFrame = m_Governor.UnderPressure ? 6 : 16;
            int mask = LensMask;
            int tris = 0, draws = 0, built = 0;
            Array.Clear(m_LensSystemTris, 0, 8);
            var body2world = Remote ? RemoteMatrix * body.localToWorldMatrix : body.localToWorldMatrix;
            for (int s = 0; s < (parts ? 1 : m_Systems.Count); s++)
            {
                if (!parts && (mask & (1 << s)) == 0) continue;
                var sd = parts ? m_PartsLens : m_Systems[s];
                var rpClip = new RenderParams(sd.Mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                var rpFast = new RenderParams(sd.Fast) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                if (parts) rpClip.matProps = rpFast.matProps = m_PartsProps;
                for (int i = 0; i < sd.Chunks.Length; i++)
                {
                    ref var c = ref sd.Chunks[i];
                    if (c.Categories != 0 && (c.Categories & TissueCats) == 0) continue;
                    if (c.Min.x > bmax.x || c.Max.x < bmin.x || c.Min.y > bmax.y || c.Max.y < bmin.y ||
                        c.Min.z > bmax.z || c.Max.z < bmin.z) continue;
                    if (!boxLike && (Vector3.Max(c.Min - sc, Vector3.Max(Vector3.zero, sc - c.Max))).sqrMagnitude > sr2) continue;
                    tris += c.Tris; m_LensSystemTris[s] += c.Tris;
                    if (c.Mesh == null)
                    {
                        if (built >= m_MeshBuildsPerFrame) continue;
                        c.Mesh = BuildMesh(sd.Bytes, in c); built++; m_Meshes++;
                    }
                    c.LastUsed = m_Frame;
                    bool inside = !slices && ChunkInsideLens(in c, bodyToLens);
                    Graphics.RenderMesh(inside ? rpFast : rpClip, c.Mesh, 0, body2world * ChunkMatrix(in c));
                    draws++;
                }
            }
            // SKIN in the tissue set: the skin model, clipped to the lens like the rest.
            if (!parts && CatOn(Cat.Skin) && m_Shells.Count == 2)
            {
                var sk = m_LensSkin ?? m_Shells[1];
                if (m_SkinLensMat == null)
                {
                    m_SkinLensMat = SystemMaterial(Shader.Find("Anatomy/CubeSection"), 0, "CubeSection skin in lens", fast: false, cull: CullMode.Off);
                    m_SkinLensMat.SetColor("_Tint", new Color(0.93f, 0.74f, 0.62f));
                }
                SetBlend(m_SkinLensMat, SeeThrough[EffectiveStyle]);
                var rp = new RenderParams(m_SkinLensMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                for (int i = 0; i < sk.Chunks.Length; i++)
                {
                    ref var c = ref sk.Chunks[i];
                    if (c.Min.x > bmax.x || c.Max.x < bmin.x || c.Min.y > bmax.y || c.Max.y < bmin.y || c.Min.z > bmax.z || c.Max.z < bmin.z) continue;
                    if (c.Mesh == null) { c.Mesh = BuildMesh(sk.Bytes, in c); m_Meshes++; }
                    c.LastUsed = m_Frame;
                    Graphics.RenderMesh(rp, c.Mesh, 0, body2world * ChunkMatrix(in c));
                    tris += c.Tris; draws++;
                }
            }
            // BONE GUIDE (round 4, owner: "the hand vanishes when something else appears"): with BONE
            // not in the lens, the low-res skeleton stays inside it as faint glass, for orientation.
            if (!parts && BoneGuide && !CatOn(Cat.Bone) && !Remote && m_Shells.Count == 2 && View != 2)
            {
                var sk = m_Shells[0];
                if (m_RefLensMat == null)
                {
                    m_RefLensMat = new Material(sk.Mat) { name = "CubeShell skeleton in lens" };
                    m_RefLensMat.DisableKeyword("_FAST");
                    m_RefLensMat.SetFloat("_InLens", 1f); m_RefLensMat.SetFloat("_Rim", 1f);
                    var t = Tints[0]; m_RefLensMat.SetColor("_Tint", new Color(t.r, t.g, t.b, 0.35f));
                    SetBlend(m_RefLensMat, true); m_RefLensMat.renderQueue = (int)RenderQueue.Transparent + 2;
                }
                var rp = new RenderParams(m_RefLensMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                for (int i = 0; i < sk.Chunks.Length; i++)
                {
                    ref var c = ref sk.Chunks[i];
                    if (c.Min.x > bmax.x || c.Max.x < bmin.x || c.Min.y > bmax.y || c.Max.y < bmin.y || c.Min.z > bmax.z || c.Max.z < bmin.z) continue;
                    if (c.Mesh == null) { c.Mesh = BuildMesh(sk.Bytes, in c); m_Meshes++; }
                    c.LastUsed = m_Frame;
                    Graphics.RenderMesh(rp, c.Mesh, 0, body2world * ChunkMatrix(in c));
                    tris += c.Tris; draws++;
                }
            }
            m_SubmittedTris = tris; m_Draws = draws;
            if (m_Meshes > MeshCacheLimit && (m_Frame & 15) == 0) TrimMeshes();
        }

        bool ChunkInsideLens(in Chunk c, Matrix4x4 bodyToLens)
        {
            for (int k = 0; k < 8; k++)
            {
                var p = new Vector3((k & 1) == 0 ? c.Min.x : c.Max.x, (k & 2) == 0 ? c.Min.y : c.Max.y, (k & 4) == 0 ? c.Min.z : c.Max.z);
                if (FlipX) p.x = -p.x;
                if (!InsideLens(bodyToLens.MultiplyPoint3x4(p))) return false;
            }
            return true;
        }

        void DrawSpot()
        {
            if (SpotId <= 0 || m_SpotMeshes.Count == 0) { if (m_SpotLabel != null && m_SpotLabel.gameObject.activeSelf) m_SpotLabel.gameObject.SetActive(false); return; }
            var body2world = BodyT.localToWorldMatrix;
            foreach (var (s, i, mesh, _) in m_SpotMeshes)
            {
                var rp = new RenderParams(m_SpotMats[s]) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, layer = gameObject.layer };
                var bank = PartsActive ? m_PartsLens : m_Systems[s];
                if (PartsActive) rp.matProps = m_PartsProps;
                Graphics.RenderMesh(rp, mesh, 0, body2world * ChunkMatrix(in bank.Chunks[i]));
            }
            if (m_SpotLabel != null)
            {
                m_SpotLabel.gameObject.SetActive(true);
                m_SpotLabel.transform.position = BodyT.TransformPoint(m_SpotCentre) + Vector3.up * 0.12f * BodyScale;
                var cam = Camera.main;
                if (cam != null) m_SpotLabel.transform.rotation = Quaternion.LookRotation(m_SpotLabel.transform.position - cam.transform.position, Vector3.up);
            }
        }

        Matrix4x4 ChunkMatrix(in Chunk c)
        {
            var ext = c.Max - c.Min;
            var local = Matrix4x4.TRS(c.Min, Quaternion.identity, new Vector3(Mathf.Max(ext.x, 1e-6f), Mathf.Max(ext.y, 1e-6f), Mathf.Max(ext.z, 1e-6f)));
            return FlipX ? Matrix4x4.Scale(new Vector3(-1, 1, 1)) * local : local;
        }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.UNorm16, 4),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
        };

        static Mesh BuildMesh(byte[] bytes, in Chunk c)
        {
            var m = new Mesh { name = "chunk", indexFormat = IndexFormat.UInt16 };
            m.SetVertexBufferParams(c.Verts, Layout);
            m.SetVertexBufferData(bytes, (int)c.VertOff, 0, c.Verts * Stride, 0, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.SetIndexBufferParams(c.Tris * 3, IndexFormat.UInt16);
            m.SetIndexBufferData(bytes, (int)c.IdxOff, 0, c.Tris * 6, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.subMeshCount = 1;
            m.SetSubMesh(0, new SubMeshDescriptor(0, c.Tris * 3), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            m.bounds = new Bounds(new Vector3(0.5f, 0.5f, 0.5f), Vector3.one);
            m.UploadMeshData(true);
            return m;
        }

        void TrimMeshes()
        {
            // Free everything not drawn for a while; they rebuild in microseconds.
            int dropped = 0;
            foreach (var sd in m_Systems) Trim(sd);
            if (m_PartsLens != null) Trim(m_PartsLens);
            void Trim(SystemData sd)
            {
                for (int i = 0; i < sd.Chunks.Length; i++)
                {
                    ref var c = ref sd.Chunks[i];
                    if (c.Mesh != null && m_Frame - c.LastUsed > 120) { Destroy(c.Mesh); c.Mesh = null; dropped++; }
                }
            }
            m_Meshes -= dropped;
        }

        void AdaptSize()
        {
            // The lens is sized to whatever the reference body leaves of the governor's budget:
            // shrink fast when over, creep back toward the requested size when well under.
            int budget = m_LensBudget;
            // Fill to 88 % of what is left, so the meter settles in yellow at worst, never red.
            bool over = m_SubmittedTris > budget * 0.88f || m_Draws > DrawBudget;
            bool roomy = m_SubmittedTris < budget * 0.6f && m_Draws < DrawBudget * 0.6f;
            // Round 9 (owner: body made smaller, the lens stayed large, the whole chest drew at 5-10 FPS and hung):
            // the minimum follows the body's scale (4 cm of a quarter-size body is 16 cm of anatomy), and the step is
            // proportional - triangles grow with the lens volume, so the cube root of the overshoot is the size that
            // fits, reached in one or two frames instead of seconds of 6 % steps.
            float minSize = MinSize * Mathf.Min(1f, BodyScale);
            if (over && m_SubmittedTris > 0)
            {
                float fit = Mathf.Pow(budget * 0.8f / m_SubmittedTris, 1f / 3f);
                m_Size = Mathf.Max(minSize, m_Size * Mathf.Clamp(fit, 0.5f, 0.94f));
            }
            else if (over) m_Size = Mathf.Max(minSize, m_Size * 0.94f);
            else if (roomy && m_Size < RequestedSize) m_Size = Mathf.Min(RequestedSize, m_Size * 1.01f);
            else if (m_Size > RequestedSize) m_Size = RequestedSize;
        }

        /// <summary>Which structure sits at the lens centre (twice a second, 2 cm search).</summary>
        void UpdateCentreName(float dt)
        {
            m_CentreClock -= dt;
            if (m_CentreClock > 0f || !m_IndexReady) return;
            m_CentreClock = 0.5f;
            int id = NearestStructure(BodyT.InverseTransformPoint(m_Cube.position), LensMask, 0.02f, out _);
            m_CentreName = id > 0 ? (PartsActive ? m_PartsNames[id] : StructureName(id)) : "";
        }

        void TrackFrameTime(float dt)
        {
            m_FrameAvg += dt; m_FrameCount++; m_FrameMax = Mathf.Max(m_FrameMax, dt);
            m_LogClock += dt;
            if (m_LogClock < 2f) return;
            m_LastFrameMs = m_FrameAvg / m_FrameCount * 1000f;
            Debug.Log($"[CubeMetrics] frame avg {m_LastFrameMs:F1} ms max {m_FrameMax * 1000f:F1} ms gpu {m_LastGpuMs:F1} | " +
                      $"budget {m_Governor.Budget} used {BudgetUsed * 100f:F0}% ctx {m_ContextTris} lens {m_SubmittedTris} (lens budget {m_LensBudget}) spot {m_SpotTris} " +
                      $"draws {m_Draws} meshes {m_Meshes} | lens {ShapeName} {m_Size * 100f:F0} cm (asked {RequestedSize * 100f:F0}) style {StyleNames[EffectiveStyle]} " +
                      $"view {ViewNames[View]} fullmask {m_FullMask:X} skin {Skin}{(m_SkinShed ? " shed" : "")} seethrough {(m_Governor.GhostAllowed ? 1 : 0)} " +
                      $"fov {(m_Governor.HighFoveation ? 1 : 0)} lowres {(m_Governor.LowResolution ? 1 : 0)} tissue '{LensName}' spot {SpotId} body {BodyScale:F2} status {m_Status}");
            m_FrameAvg = 0f; m_FrameCount = 0; m_FrameMax = 0f; m_LogClock = 0f;
        }

        void SetLabel()
        {
            if (m_Label == null) return;
            m_Label.transform.localPosition = new Vector3(0f, LensHalf.y + 0.06f, 0f);
            // Billboard: the lens turns with the body, the text should not read mirrored.
            var cam = Camera.main;
            if (cam != null) m_Label.transform.rotation = Quaternion.LookRotation(m_Label.transform.position - cam.transform.position, Vector3.up);
            m_Label.transform.localScale = Vector3.one / Mathf.Max(0.01f, m_Size) * 0.1f;
            if (!Ready) { m_Label.text = "ANATOMY CUBE  " + m_Status; return; }
            string centre = string.IsNullOrEmpty(m_CentreName) ? "" : $"<color=#9FE8FF>{m_CentreName}</color>\n";
            string sel = LensSelected ? "<color=#FFFFFF>SELECTED - left stick: " + GridRows[GridRow].ToLowerInvariant() + "</color>\n" : "";
            // Round 4: no "4 cm, 98% of budget" here - it read as stray text inside the body; the
            // panel's meter says it. The lens says what it shows.
            string line = $"{sel}{centre}<size=80%>{ShapeName}  {StyleNames[EffectiveStyle]}  {ColourShort[Segment]}</size>";
            m_Label.text = Time.unscaledTime < m_NoticeUntil ? m_Notice + "\n" + line : line;
        }
    }
}
