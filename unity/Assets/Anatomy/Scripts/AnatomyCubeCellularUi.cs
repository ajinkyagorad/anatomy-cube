using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// CELLULAR (0.3.0): what surrounds the film - the specimen box and its one scale bar, the subtitle strip fixed in the
    /// room under the box, the level line, the observed micrograph (left), the ASSETS / FACTS / SIZE CHECK / protein card
    /// (right), the 2D textbook-cycle counter, the 3D callouts with 45 degree / flat leaders, the focus rings, a protein's
    /// atoms on demand, the CELLULAR page of the hand menu and the controls (DESIGN.md 0.5 - 0.56).
    ///
    /// Controls (controllers; with tracked hands the index pinch is the trigger and the middle pinch the grip):
    ///   left grip   move the box (keeps its offset to the hand, turns with the hand's yaw, never snaps)
    ///   right grip  turn the model                     trigger  a menu button, or a protein: load its atoms
    ///   left stick  turn the model                     right stick  Y zoom, X turn (time: the TIME slider, A / B)
    ///   A / B       next / previous sentence           X  play / pause      Y  guided / explore
    /// </summary>
    public partial class AnatomyCubeSection
    {
        // ---- ribbons: lines with a width, facing the eye ------------------------------------------------------------------
        sealed class CellRibbons
        {
            struct RibbonVertex
            {
                public Vector3 Position;
                public Color32 Color;
                public RibbonVertex(Vector3 position, Color32 color) { Position = position; Color = color; }
            }

            readonly List<RibbonVertex> m_Vertices = new List<RibbonVertex>(4096);
            public readonly Mesh Mesh = new Mesh { name = "Cellular lines" };
            int m_Capacity;
            public CellRibbons() { Mesh.MarkDynamic(); }
            public int Segments => m_Vertices.Count / 4;
            public void Clear() { m_Vertices.Clear(); }
            public void Seg(Vector3 a, Vector3 b, float width, Color32 c, Vector3 eye)
            {
                Vector3 side = Vector3.Cross(b - a, eye - (a + b) * 0.5f);
                if (side.sqrMagnitude < 1e-16f) return;
                side = side.normalized * (width * 0.5f);
                m_Vertices.Add(new RibbonVertex(a - side, c));
                m_Vertices.Add(new RibbonVertex(a + side, c));
                m_Vertices.Add(new RibbonVertex(b + side, c));
                m_Vertices.Add(new RibbonVertex(b - side, c));
            }
            public void Apply(Bounds b)
            {
                int count = m_Vertices.Count;
                if (count == 0) return; // Callers skip empty ribbons.
                if (count > m_Capacity)
                {
                    m_Capacity = Mathf.NextPowerOfTwo(count);
                    Mesh.indexFormat = m_Capacity > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    Mesh.SetVertexBufferParams(m_Capacity,
                        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                        new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4));
                    var indices = new int[m_Capacity / 4 * 6];
                    for (int i = 0, v = 0; i < indices.Length; i += 6, v += 4)
                    {
                        indices[i] = v; indices[i + 1] = v + 1; indices[i + 2] = v + 2;
                        indices[i + 3] = v; indices[i + 4] = v + 2; indices[i + 5] = v + 3;
                    }
                    Mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);
                }
                // Positions and colours move with the eye. All ribbons reuse the same quad index pattern.
                Mesh.SetVertexBufferData(m_Vertices, 0, 0, count);
                Mesh.SetSubMesh(0, new SubMeshDescriptor(0, Segments * 6) { vertexCount = count, bounds = b },
                    MeshUpdateFlags.DontRecalculateBounds);
                Mesh.bounds = b;
            }
        }

        Transform m_CellUi;
        TextMeshPro m_CellTopText, m_CellSubText, m_CellScaleText, m_CellObsText, m_CellSideText, m_CellCycleTitle, m_CellCycleCount, m_CellCycleTrack, m_CellCompTitle, m_CellCompSource;
        readonly TextMeshPro[] m_CellCompNames = new TextMeshPro[4], m_CellCompValues = new TextMeshPro[4];
        readonly Renderer[] m_CellCompBars = new Renderer[4];
        Transform m_CellCompRoot, m_CellCycleMark; string m_CellCompKey;
        Mesh m_CellCycleEdges;
        readonly int[] m_CellEdgeStarts = new int[9];
        readonly bool[] m_CellCycleEdgeLit = new bool[8];
        readonly List<Color> m_CellEdgeColours = new List<Color>();
        readonly float[] m_CellFlowHeights = new float[8];
        static readonly Color CellEdgeDim = new Color(0.30f, 0.34f, 0.42f), CellEdgeLit = new Color(1f, 1f, 0.53f);
        /// <summary>The composition card (what this level is made of, sourced bars).</summary>
        public bool CellComposition { get; private set; } = true;
        public void CellToggleComposition() { CellComposition = !CellComposition; }
        public string CellCompositionShown => m_CellCompRoot != null && m_CellCompRoot.gameObject.activeSelf ? m_CellCompKey : null;
        readonly TextMeshPro[] m_CellCycleNums = new TextMeshPro[8], m_CellFlowNums = new TextMeshPro[8];
        readonly Renderer[] m_CellFlowBars = new Renderer[8]; TextMeshPro m_CellFlowTitle, m_CellReactionText;
        Renderer m_CellSubBack, m_CellObsQuad, m_CellObsBack, m_CellSideBack, m_CellCycleBack;
        Transform m_CellSideGlass;
        Transform m_CellObsRoot, m_CellSideRoot, m_CellCycleRoot, m_CellSubRoot;
        CellRibbons m_CellLevelLines, m_CellTopLines, m_CellUiLines;
        Material m_CellLineTop;
        readonly List<TextMeshPro> m_CellCallouts = new List<TextMeshPro>();
        readonly Matrix4x4[] m_CellOne = { Matrix4x4.identity };
        string m_CellSubKey, m_CellTopKey, m_CellSideKey, m_CellObsKey, m_CellScaleKey; int m_CellTopHash, m_CellSubPair = -9;
        /// <summary>The right-hand panel: 0 off, 1 ASSETS at this level, 2 FACTS with sources, 3 SIZE CHECK.</summary>
        public int CellSidePanel { get; private set; } = 1;
        public bool CellPictures { get; private set; } = true;
        public int CellCalloutsShown { get; private set; }
        public int CellRingsShown { get; private set; }
        public string CellSubtitleShown { get; private set; } = "";
        readonly Dictionary<string, Texture2D> m_CellPics = new Dictionary<string, Texture2D>();
        readonly HashSet<string> m_CellPicLoading = new HashSet<string>();
        List<CellularFilm.AuditRow> m_CellAudit;
        static readonly List<float> s_CellMarks = new List<float>();

        static Renderer CellQuad(Transform parent, string name, Vector3 pos, Vector2 size, Color c)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.name = name;
            var col = q.GetComponent<Collider>(); if (col != null) Destroy(col);
            q.transform.SetParent(parent, false); q.transform.localPosition = pos; q.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = q.GetComponent<Renderer>(); r.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Cellular " + name, color = c };
            // Backings before pictures and bars, all before the text on them (left to the distance sort, a backing can draw over its text).
            r.sharedMaterial.renderQueue = name.EndsWith("back") || name.EndsWith("strip") ? 2985 : name.EndsWith("tracked node") ? 2990 : 2995;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        /// <summary>A lit, solid thing on a panel (a sphere, a bar, a key): real 3D, never clipped by the view region.</summary>
        Material CellSolidMaterial(Color c)
        {
            var m = new Material(m_CellOpaque) { name = "Cellular solid", enableInstancing = false };
            m.SetColor("_Color", c); m.SetVector("_Flags2", new Vector4(0, 0, 1, 0)); m.SetMatrix("_CellM", Matrix4x4.identity);
            return m;
        }
        Renderer CellSolid(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Color c)
        {
            var go = GameObject.CreatePrimitive(type); go.name = name;
            var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);
            go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>(); r.sharedMaterial = CellSolidMaterial(c); r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        /// <summary>A panel's backing in the app's own glass (owner, alpha1: "the black background looks odd"): the hand menu's
        /// glass, a little denser so text stays legible over passthrough and in the VR rooms.</summary>
        static Transform CellGlass(Transform parent, string name, Vector3 pos, Vector2 size)
        {
            var g = HoloFactory.Panel(parent, name, pos, size, new HoloPalette(AnatomyCubeMenu.CubeGlass.Fill, AnatomyCubeMenu.CubeGlass.Tint, AnatomyCubeMenu.CubeGlass.Edge, Color.white), 0.05f, 0.62f);
            var m = g.GlassMaterial; m.SetFloat("_ScanIntensity", 0f); m.SetFloat("_Grain", 0f); m.SetFloat("_SheenIntensity", 0.02f); m.SetFloat("_SheenSpeed", 0f); m.renderQueue = 2985;
            m.SetFloat(HoloTheme.FillAlphaId, 0.72f); m.SetFloat(HoloTheme.EdgeIntensityId, 0.3f);   // a calm dark glass with a thin rim: text on it must stay legible
            return g.transform;
        }

        static TextMeshPro CellText(Transform parent, Vector3 pos, float size, TextAlignmentOptions align, Vector2 box)
        {
            var t = HoloFactory.Label(parent, "", pos, size, Color.white, align, box);
            t.richText = true; t.overflowMode = TextOverflowModes.Truncate;
            return t;
        }

        void BuildCellUi()
        {
            if (m_CellUi != null) return;
            m_CellUi = new GameObject("Cellular UI").transform;
            float H = CellHalf;
            for (int i = 0; i < m_CellCaptionBack.Length; i++)
            {
                m_CellCaptionBack[i] = CellGlass(m_CellUi, "Film caption", Vector3.zero, new Vector2(.168f, .059f));
                m_CellCaptionBack[i].GetComponent<HoloPanel>().GlassMaterial.SetFloat(HoloTheme.FillAlphaId, .94f);
                m_CellCaptionBack[i].gameObject.SetActive(false);
            }
            // The level line over the box's front edge.
            // Its lines stack upward from just over the edge with a fifth of a line between them (films9/10: the cyan "in focus" line
            // touched the time / level line); the box is tall enough for all four lines, so nothing is truncated or squeezed.
            m_CellTopText = CellText(m_CellUi, new Vector3(0, H + 0.012f, -H), 0.0125f, TextAlignmentOptions.Bottom, new Vector2(0.9f, 0.17f));   // (0.17: the molecules' clock, behaviours.motion, takes two lines)
            m_CellTopText.textWrappingMode = TextWrappingModes.Normal; m_CellTopText.lineSpacing = 20f;
            // Subtitles: a two-line strip fixed in the room under the front edge of the box, tilted 20 degrees toward the eyes. It
            // never follows the head.
            m_CellSubRoot = new GameObject("Cellular subtitles").transform; m_CellSubRoot.SetParent(m_CellUi, false);
            m_CellSubRoot.localPosition = new Vector3(0, -H - 0.117f, -H - 0.02f); m_CellSubRoot.localRotation = Quaternion.Euler(20f, 0f, 0f);
            CellGlass(m_CellSubRoot, "subtitle strip", Vector3.zero, new Vector2(0.64f, 0.078f));
            m_CellSubText = CellText(m_CellSubRoot, new Vector3(0, 0, -0.002f), 0.0235f, TextAlignmentOptions.Center, new Vector2(0.62f, 0.074f));
            m_CellSubText.textWrappingMode = TextWrappingModes.NoWrap; m_CellSubText.enableAutoSizing = true; m_CellSubText.fontSizeMin = 12f; m_CellSubText.fontSizeMax = 23.5f;
            m_CellSubText.lineSpacing = -8f;
            m_CellScaleText = CellText(m_CellUi, new Vector3(-H + 0.06f, -H - 0.045f, -H), 0.016f, TextAlignmentOptions.Center, new Vector2(0.2f, 0.024f));
            // The observed micrograph: a panel left of the box, turned toward the viewer.
            m_CellObsRoot = new GameObject("Cellular micrograph").transform; m_CellObsRoot.SetParent(m_CellUi, false);
            m_CellObsRoot.localPosition = new Vector3(-H - 0.53f, 0.02f, -H * 0.5f); m_CellObsRoot.localRotation = Quaternion.Euler(0f, -34f, 0f); m_CellObsRoot.localScale = Vector3.one * 1.15f;
            CellGlass(m_CellObsRoot, "micrograph back", new Vector3(0, -0.012f, 0.001f), new Vector2(0.28f, 0.31f));
            m_CellObsQuad = CellQuad(m_CellObsRoot, "micrograph", new Vector3(0, 0.02f, 0), new Vector2(0.26f, 0.22f), Color.white);
            m_CellObsText = CellText(m_CellObsRoot, new Vector3(0, -0.128f, -0.001f), 0.0088f, TextAlignmentOptions.Center, new Vector2(0.265f, 0.06f));
            m_CellObsText.textWrappingMode = TextWrappingModes.Normal;
            // ASSETS / FACTS / SIZE CHECK / the protein card: right of the box.
            m_CellSideRoot = new GameObject("Cellular panel").transform; m_CellSideRoot.SetParent(m_CellUi, false);
            m_CellSideRoot.localPosition = new Vector3(H + 0.44f, -0.02f, -H * 0.5f); m_CellSideRoot.localRotation = Quaternion.Euler(0f, 35f, 0f);
            m_CellSideGlass = CellGlass(m_CellSideRoot, "panel back", new Vector3(0, 0, 0.001f), new Vector2(0.44f, 0.6f));
            m_CellSideText = CellText(m_CellSideRoot, new Vector3(-0.21f, 0.29f, -0.001f), 0.0095f, TextAlignmentOptions.TopLeft, new Vector2(0.42f, 0.58f));
            m_CellSideText.textWrappingMode = TextWrappingModes.Normal; m_CellSideText.enableAutoSizing = true; m_CellSideText.fontSizeMin = 6.5f; m_CellSideText.fontSizeMax = 13f;
            m_CellSideProto = m_CellSideText;   // (empty: the cards carry the texts, CellSideCard)
            // The textbook cycle: a labelled 2D reference at the side, never the 3D arrangement (DESIGN 0.2).
            m_CellCycleRoot = new GameObject("Cellular cycle counter").transform; m_CellCycleRoot.SetParent(m_CellUi, false);
            // to the RIGHT of the view, 0.32 m wide, whenever the molecular level is on screen (owner: match the 3D to the process)
            m_CellCycleRoot.localPosition = new Vector3(H + 0.51f, 0.1f, -H * 0.5f); m_CellCycleRoot.localRotation = Quaternion.Euler(0f, 30f, 0f); m_CellCycleRoot.localScale = Vector3.one * 1.5f;   // 0.42 m wide: its labels were too small to tell the molecules apart
            CellGlass(m_CellCycleRoot, "cycle back", new Vector3(0, -0.035f, 0.001f), new Vector2(0.28f, 0.3f));
            // The flow: how many reactions have run at each step (a bar per step, in the colour of its product), and the last
            // reaction written out.
            m_CellFlowTitle = CellText(m_CellCycleRoot, new Vector3(0, -0.105f, -0.001f), 0.0064f, TextAlignmentOptions.Center, new Vector2(0.27f, 0.014f));
            m_CellFlowTitle.text = "reactions run at each step (flow)";
            for (int i = 0; i < 8; i++)
            {
                m_CellFlowBars[i] = CellSolid(m_CellCycleRoot, PrimitiveType.Cube, "flow bar " + i, new Vector3((i - 3.5f) * 0.03f, -0.16f, -0.008f), new Vector3(0.02f, 0.001f, 0.012f), CellularFilm.Hex(CellularFilm.MetColour[(i + 1) % 8]));
                m_CellFlowNums[i] = CellText(m_CellCycleRoot, new Vector3((i - 3.5f) * 0.03f, -0.167f, -0.001f), 0.0072f, TextAlignmentOptions.Center, new Vector2(0.03f, 0.01f));
            }
            m_CellReactionText = CellText(m_CellCycleRoot, new Vector3(0, -0.181f, -0.001f), 0.0072f, TextAlignmentOptions.Center, new Vector2(0.275f, 0.016f));
            m_CellReactionText.color = new Color(1f, 0.94f, 0.47f);
            m_CellCycleTitle = CellText(m_CellCycleRoot, new Vector3(0, 0.098f, -0.001f), 0.0078f, TextAlignmentOptions.Center, new Vector2(0.28f, 0.02f));
            m_CellCycleTitle.text = "Krebs cycle   ·   One-way →   Reversible ↔";
            m_CellCycleCount = CellText(m_CellCycleRoot, new Vector3(0, 0.002f, -0.001f), 0.0085f, TextAlignmentOptions.Center, new Vector2(0.09f, 0.03f));
            m_CellCycleTrack = CellText(m_CellCycleRoot, new Vector3(0, -0.03f, -0.001f), 0.0062f, TextAlignmentOptions.Center, new Vector2(0.1f, 0.026f));
            m_CellCycleTrack.color = new Color(0.208f, 0.878f, 1f); m_CellCycleTrack.textWrappingMode = TextWrappingModes.Normal;
            {
                // the tracked molecule on the diagram: a bubble round its intermediate's sphere
                var bub = CellSolid(m_CellCycleRoot, PrimitiveType.Sphere, "cycle tracked bubble", Vector3.zero, Vector3.one * 0.036f, new Color(0.208f, 0.878f, 1f, 0.95f));
                var bm = new Material(m_CellFade) { name = "Cellular cycle bubble", enableInstancing = false }; bm.SetMatrix("_CellM", Matrix4x4.identity);
                bm.SetColor("_Color", new Color(0.208f, 0.878f, 1f, 0.95f)); bm.SetVector("_Flags2", new Vector4(1, 0, 1, 1)); bm.renderQueue = (int)RenderQueue.Transparent + 5;
                bub.sharedMaterial = bm; m_CellCycleMark = bub.transform;
            }
            // The composition card: what this level is made of, as sourced bars (left of the box, under the micrograph).
            m_CellCompRoot = new GameObject("Cellular composition").transform; m_CellCompRoot.SetParent(m_CellUi, false);
            m_CellCompRoot.localPosition = new Vector3(-H - 0.53f, -0.34f, -H * 0.5f); m_CellCompRoot.localRotation = Quaternion.Euler(0f, -34f, 0f); m_CellCompRoot.localScale = Vector3.one * 1.4f;   // (the left panel's text was too small)
            CellGlass(m_CellCompRoot, "composition back", new Vector3(0, 0, 0.001f), new Vector2(0.28f, 0.19f));
            m_CellCompTitle = CellText(m_CellCompRoot, new Vector3(-0.132f, 0.08f, -0.001f), 0.0092f, TextAlignmentOptions.Left, new Vector2(0.264f, 0.02f));
            for (int i = 0; i < 4; i++)
            {
                float y = 0.052f - i * 0.027f;
                m_CellCompNames[i] = CellText(m_CellCompRoot, new Vector3(-0.132f, y, -0.001f), 0.0068f, TextAlignmentOptions.Left, new Vector2(0.115f, 0.026f));
                m_CellCompNames[i].textWrappingMode = TextWrappingModes.Normal;
                m_CellCompBars[i] = CellQuad(m_CellCompRoot, "composition bar " + i, new Vector3(0, y + 0.004f, -0.001f), new Vector2(0.1f, 0.007f), Color.white);
                m_CellCompValues[i] = CellText(m_CellCompRoot, new Vector3(-0.012f, y - 0.007f, -0.001f), 0.0066f, TextAlignmentOptions.Left, new Vector2(0.14f, 0.012f));
                m_CellCompValues[i].color = new Color(0.81f, 0.93f, 0.93f);
            }
            m_CellCompSource = CellText(m_CellCompRoot, new Vector3(-0.132f, -0.068f, -0.001f), 0.0056f, TextAlignmentOptions.Left, new Vector2(0.264f, 0.04f));
            m_CellCompSource.textWrappingMode = TextWrappingModes.Normal; m_CellCompSource.color = new Color(0.6f, 0.67f, 0.73f);
            // All eight nodes use the tracked bubble's sphere mesh. Keep its silhouette and normals in a single draw.
            var sphere = m_CellCycleMark.GetComponent<MeshFilter>().sharedMesh;
            var sphereVertices = sphere.isReadable ? sphere.vertices : null;
            var sphereNormals = sphere.isReadable ? sphere.normals : null;
            var sphereTriangles = sphere.isReadable ? sphere.triangles : null;
            var nodes = new CellMesh.B();
            var nodeColours = new List<Color>();
            var arrows = new CellMesh.B();
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI / 2 - ((i + 1) % 8) * Mathf.PI / 4;   // clockwise from the top, as the page draws it
                var p = new Vector3(Mathf.Cos(a) * 0.068f, Mathf.Sin(a) * 0.068f - 0.012f, 0f);
                // The cycle as a 3D network (only its text is flat): a sphere per intermediate, its name and live count beside it.
                Vector3 centre = p + new Vector3(0, 0, -0.012f);
                Color colour = CellularFilm.Hex(CellularFilm.MetColour[i]);
                if (sphereVertices == null)
                    CellSolid(m_CellCycleRoot, PrimitiveType.Sphere, "cycle node " + CellularFilm.Met[i], centre, Vector3.one * 0.021f, colour);
                else
                {
                    int first = nodes.V.Count;
                    colour = CellPanelVertexColour(colour);
                    for (int v = 0; v < sphereVertices.Length; v++)
                    {
                        nodes.Add(centre + sphereVertices[v] * 0.021f, sphereNormals[v], Vector2.zero);
                        nodeColours.Add(colour);
                    }
                    foreach (int index in sphereTriangles) nodes.I.Add(first + index);
                }
                var outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                m_CellCycleNums[i] = CellText(m_CellCycleRoot, p + outward * 0.036f + new Vector3(0, 0, -0.002f), 0.0074f, TextAlignmentOptions.Center, new Vector2(0.085f, 0.024f));
                m_CellCycleNums[i].textWrappingMode = TextWrappingModes.NoWrap;
                // The step that makes this intermediate: a tube from the one before it, with an arrowhead, that lights up on each reaction.
                {
                    float a0 = Mathf.PI / 2 - (i % 8) * Mathf.PI / 4;   // the substrate's node (intermediate i - 1)
                    Vector3 from = new Vector3(Mathf.Cos(a0) * 0.068f, Mathf.Sin(a0) * 0.068f - 0.012f, -0.012f), to = p + new Vector3(0, 0, -0.012f);
                    Vector3 dir = (to - from).normalized;
                    // Product indices for citrate synthase, isocitrate DH and 2-oxoglutarate DH.
                    bool oneWay = CellOneWayStep(i);
                    var shaftStart = from + dir * (oneWay ? 0.014f : 0.02f);
                    var shaftEnd = to - dir * 0.02f;
                    m_CellEdgeStarts[i] = arrows.V.Count;
                    CellMesh.Tube(arrows, shaftStart, shaftEnd, 0.0022f, 8);
                    AddCycleArrowhead(arrows, shaftEnd, dir);
                    if (!oneWay) AddCycleArrowhead(arrows, shaftStart, -dir);
                }
            }
            m_CellEdgeStarts[8] = arrows.V.Count;
            Color edgeColour = CellPanelVertexColour(CellEdgeDim);
            for (int i = 0; i < arrows.V.Count; i++) m_CellEdgeColours.Add(edgeColour);
            var solids = CellSolidMaterial(Color.white);
            solids.SetVector("_Flags", new Vector4(0, 0, 0, 1));
            if (nodes.V.Count > 0) CycleMesh(nodes, nodeColours, "cycle nodes");
            m_CellCycleEdges = CycleMesh(arrows, m_CellEdgeColours, "cycle steps");
            Mesh CycleMesh(CellMesh.B data, List<Color> colours, string name)
            {
                Mesh mesh = data.Build(name); mesh.SetColors(colours);
                var go = new GameObject(name); go.transform.SetParent(m_CellCycleRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterial = solids;
                renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                return mesh;
            }
            m_CellLevelLines = new CellRibbons(); m_CellTopLines = new CellRibbons(); m_CellUiLines = new CellRibbons();
            m_CellLineTop = new Material(m_CellLine) { name = "Cellular rings" };
            m_CellLineTop.SetFloat("_ZTest", (float)CompareFunction.Always); m_CellLineTop.renderQueue = (int)RenderQueue.Transparent + 55;
            BuildCellStages();
            CellFilmChanged();
        }

        /// <summary>Another film is in the box: the timeline's marks, the chapter marks and the size table are that film's.</summary>
        void CellFilmChanged()
        {
            if (m_Cell == null) return;
            s_CellMarks.Clear(); foreach (var s in m_Cell.Segs) s_CellMarks.Add(s.Start / m_Cell.Total);
            m_CellAudit = m_Cell.Data ? null : m_Cell.SizeAudit();
            foreach (var r in m_CellChapterMarks) if (r != null) Destroy(r.gameObject);
            m_CellChapterMarks.Clear(); m_CellChaptersBuilt = false;
            m_CellTopHash = 0; m_CellTopKey = null; m_CellTopShown.Clear(); m_CellSubKey = null; m_CellSideKey = null; m_CellCompKey = null; m_CellScaleKey = null; m_CellObsKey = null;
            CellStagesChanged();
        }

        public void CellSetSidePanel(int k) { CellSidePanel = CellSidePanel == k ? 0 : k; m_CellSideKey = null; }
        public void CellTogglePictures() { CellPictures = !CellPictures; }
        /// <summary>The box back in front of you, the model's turn undone.</summary>
        public void CellResetBox() { m_CellPlaced = false; m_CellUser = Quaternion.identity; }

        // ---- per frame ------------------------------------------------------------------------------------------------------

        int m_CellTopNow; float m_CellTopClock; double m_CellScaleReal = -1;
        readonly Dictionary<string, CellularFilm.Composition> m_CellComps = new Dictionary<string, CellularFilm.Composition>();
        CellularFilm.Composition CellCompositionAt(string level) { if (!m_CellComps.TryGetValue(level, out var c)) m_CellComps[level] = c = CellularFilm.CompositionAt(level); return c; }
        void CellUpdateUi(float dt)
        {
            var film = m_Cell; float H = CellHalf;
            m_CellUi.SetPositionAndRotation(m_CellBoxPos, m_CellBoxRot);
            var head = CellHead;
            Vector3 eye = head != null ? head.position : m_CellBoxPos - m_CellBoxRot * Vector3.forward * 1f + Vector3.up * 0.05f;
            Vector3 hr = head != null ? head.right : m_CellBoxRot * Vector3.right, hu = head != null ? head.up : Vector3.up, hf = head != null ? head.forward : m_CellBoxRot * Vector3.forward;
            var lv = film.InfoAt(m_CellSD);
            var slab = film.Levels[film.SlabLevel];
            bool slabOn = slab.Vis && slab.Alpha > 0.5f, krebsOn = slabOn && !film.Data;

            // The level line: level, narration position, what the box is in reality, the time scale of what moves. Its text is
            // made again only when something on it changes (no string work on an ordinary frame).
            // (frame budget: the frame time is NOT part of the key - with it the whole line, rich text and all, was parsed and its
            // mesh rebuilt on every frame on the headset. What moves by itself - the time, the box's real size, the FPS figures -
            // is taken at most four times a second; what the film or the viewer changes, at once.)
            int topNow = (lv.Name.GetHashCode() * 31 + (slabOn ? 7 : 0) + (film.Microseconds ? 13 : 0) + m_CellSeg * 101 + m_CellLod * 1009 + (CellPerfShown ? 3 : 0) + (CellLabels ? 5 : 0)) * 31 + (CellPlaying ? 1 : 0) + m_CellSeekN * 7919;
            int topSlow = (int)CellTime * 31 + m_CellPerfTick * 17 + (int)(Math.Log10(Math.Max(CellBoxRealSize, 1e-12)) * 40) * 4099;
            m_CellTopClock += dt;
            if (topNow != m_CellTopNow || (topSlow != m_CellTopHash && m_CellTopClock >= 0.25f))
            {
            m_CellTopHash = topSlow; m_CellTopNow = topNow; m_CellTopClock = 0f;
            // (frame budget, 18 Nov: made in a StringBuilder and copied into the text - the string it was made as, up to four
            //  times a second, was the GC page the budget caught at krebs s1 and heme; the pieces that rarely change are kept)
            string note = CellTimeNote(lv.Name);
            var top = m_CellTopSb; top.Clear();
            top.Append("<b>").AppendClock(CellTime).Append(" / ").AppendClock(m_Cell.Total).Append("</b>  |  <b>").Append(lv.Name).Append("</b>  |  box = ").Append(CellUnitStrLast(CellBoxRealSize)).Append(" in reality");
            if (CellPerfShown && note.Length > 70) top.Append("\n<size=85%>").Append(note).Append("</size>"); else if (CellPerfShown) top.Append("  |  ").Append(note);
            if (CellPerfShown) { top.Append(CellFocusLineCached()); CellAppendPerfLine(top); }
            if (CellPerfShown && (krebsOn || slabOn && film.DataPicks.Count > 0)) top.Append("\n<size=80%><alpha=#BB>point at any molecule or protein and pull the trigger: what it is, enlarged");
            if (m_CellTopKey == null || !top.SameAs(m_CellTopShown)) { m_CellTopKey = ""; m_CellTopShown.CopyFrom(top); CellSetText(m_CellTopText, top); }
            }

            // Subtitles: two lines at a time, stepping through the sentence as it is spoken.
            m_CellSubRoot.gameObject.SetActive(CellSubtitles && !CellFilmEnded);
            if (CellSubtitles && m_CellSeg >= 0)
            {
                var seg = film.Segs[m_CellSeg];
                if(m_CellSeg==0 && m_CellShortText!=null && CellTime>=m_CellShortOpening)
                {
                    seg.Text=m_CellShortText;
                    seg.Speech=m_CellShortOpening;
                    seg.SubtitlePageStarts=null;
                }
                if(m_CellScienceText!=null)
                {
                    seg.Text=m_CellScienceText;
                    seg.Dur=m_CellSkipCountsAt-seg.Start;
                    seg.SubtitlePageStarts=null;
                }
                var lines = CellWrap(CellSaid(seg.Text), 52);
                int pair = CellSubtitlePair(seg, lines.Count, CellTime);
                if (pair + m_CellSeg * 1000 != m_CellSubPair || m_CellSubKey == null)
                {
                m_CellSubPair = pair + m_CellSeg * 1000;
                string show = lines[Mathf.Min(pair, lines.Count - 1)] + (pair + 1 < lines.Count ? "\n" + lines[pair + 1] : "");
                // In quotation marks: it is the narrator speaking.
                show = (pair == 0 ? "\"" : "") + show; if (pair + 2 >= lines.Count) show += "\"";
                string fix = film.Data ? null : CellularFilm.CorrectionFor(seg.Text);
                if (fix != null) show += "\n<size=62%><color=#FFC34D>" + fix + "</color></size>";
                if (show != m_CellSubKey) { m_CellSubKey = show; m_CellSubText.text = show; CellSubtitleShown = show; }
                }
            }

            CellProf(7);
            // Lines in the levels (the muscle's outline, the cristae and membrane edges), clipped to the box by the shader.
            var big = new Bounds(m_CellBoxPos, Vector3.one * 4f);
            m_CellLevelLines.Clear(); m_CellTopLines.Clear(); m_CellUiLines.Clear();
            foreach (var ls in film.Lines)
            {
                var l = film.Levels[ls.Fade]; if (!l.Vis) continue;
                var M = m_CellLevelM[ls.Frame]; var B = m_CellLevelBox[ls.Frame];
                var c = (Color32)(ls.Tinted ? new Color(ls.Color.r, ls.Color.g, ls.Color.b, l.Alpha * ls.Opacity) : new Color(1f, 1f, 1f, l.Alpha * ls.Opacity));
                for (int i = 0; i + 1 < ls.Pts.Length; i += 2)
                {
                    Vector3 a = ls.Pts[i], b = ls.Pts[i + 1];
                    if (ls.MitoClip && film.HasMitoClip && Vector3.Dot(film.MitoClipNormal, (a + b) * 0.5f - film.MitoClipPoint) < 0f) continue;   // the opened half of the mitochondrion
                    Vector3 pb = B.MultiplyPoint3x4((a + b) * 0.5f);
                    if (Mathf.Abs(pb.x) > H * 1.2f || Mathf.Abs(pb.y) > H * 1.2f || Mathf.Abs(pb.z) > H * 1.2f) continue;
                    m_CellLevelLines.Seg(M.MultiplyPoint3x4(a), M.MultiplyPoint3x4(b), 0.0011f, c, eye);
                }
            }

            // The tracked molecule's path over the last 90 frames of the microsecond clock.
            if ((krebsOn || slabOn && film.Sim != null) && film.TrackTrail.Count > 1 && m_CellLod < 3)
            {
                var M = m_CellLevelM[film.SimFrame]; var tc = (Color32)new Color(0.208f, 0.878f, 1f, 0.8f);
                Vector3 prev = M.MultiplyPoint3x4(film.TrackTrail[0]);
                for (int i = 1; i < film.TrackTrail.Count; i++) { Vector3 q = M.MultiplyPoint3x4(film.TrackTrail[i]); m_CellTopLines.Seg(prev, q, 0.0012f, tc, eye); prev = q; }
            }

            // The composition card for this level (only numbers with a source).
            {
                var comp = CellComposition && m_CellInfo == null && !film.Data ? CellCompositionAt(lv.Name) : null;   // (made once per level: it was new objects every frame)
                if (m_CellCompRoot.gameObject.activeSelf != (comp != null)) m_CellCompRoot.gameObject.SetActive(comp != null);
                if (comp != null && m_CellCompKey != comp.Title)
                {
                    m_CellCompKey = comp.Title; m_CellCompTitle.text = "<b>" + comp.Title + "</b>"; m_CellCompSource.text = comp.Source;
                    double mx = 0; foreach (var r in comp.Rows) mx = Math.Max(mx, r.value);
                    for (int i = 0; i < 4; i++)
                    {
                        bool on = i < comp.Rows.Length;
                        m_CellCompNames[i].gameObject.SetActive(on); m_CellCompValues[i].gameObject.SetActive(on); m_CellCompBars[i].gameObject.SetActive(on);
                        if (!on) continue;
                        var r = comp.Rows[i];
                        double w = comp.Log ? Math.Max(0.03, (Math.Log10(Math.Max(r.value, 0.01)) + 2) / (Math.Log10(mx) + 2)) : Math.Max(0.02, r.value / mx);
                        float len = 0.14f * (float)w;
                        m_CellCompNames[i].text = r.name; m_CellCompValues[i].text = r.text;
                        m_CellCompBars[i].transform.localScale = new Vector3(len, 0.007f, 1f);
                        var lp = m_CellCompBars[i].transform.localPosition; m_CellCompBars[i].transform.localPosition = new Vector3(-0.012f + len * 0.5f, lp.y, lp.z);
                    }
                }
            }

            // The view region's outline (it can be hidden): the cube's edges, or three great circles of the sphere.
            var box = Matrix4x4.TRS(m_CellBoxPos, m_CellBoxRot, Vector3.one);
            if ((CellOutline || m_CueBoxNow) && !CellSphere)
            {
                var edge = m_CueBoxNow ? (Color32)CellCueColour : (Color32)new Color(1f, 1f, 1f, 0.7f); float ew = m_CueBoxNow ? 0.003f : 0.0014f;
                for (int i = 0; i < 8; i++)
                    for (int bit = 1; bit < 8; bit <<= 1)
                        if ((i & bit) == 0)
                        {
                            Vector3 P(int q) => box.MultiplyPoint3x4(new Vector3((q & 1) == 0 ? -H : H, (q & 2) == 0 ? -H : H, (q & 4) == 0 ? -H : H));
                            m_CellUiLines.Seg(P(i), P(i | bit), ew, edge, eye);
                        }
            }
            else if (CellOutline || m_CueBoxNow)
            {
                var edge = m_CueBoxNow ? (Color32)CellCueColour : (Color32)new Color(1f, 1f, 1f, 0.45f);
                for (int ax = 0; ax < 3; ax++)
                    for (int i = 0; i < 64; i++)
                    {
                        float a0 = i / 64f * 6.2832f, a1 = (i + 1) / 64f * 6.2832f;
                        Vector3 C(float a) => box.MultiplyPoint3x4(ax == 0 ? new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * H : ax == 1 ? new Vector3(0, Mathf.Cos(a), Mathf.Sin(a)) * H : new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * H);
                        m_CellUiLines.Seg(C(a0), C(a1), 0.0012f, edge, eye);
                    }
            }
            // One scale bar with a round value under the front edge, like a figure in a paper (no ruler along the edge).
            {
                double real = CellularFilm.Nice(2 * H / m_CellK / 4); float len = (float)(real * m_CellK);
                Vector3 s0 = new Vector3(-H + 0.02f, -H - 0.022f, -H), s1 = s0 + Vector3.right * len;
                m_CellUiLines.Seg(box.MultiplyPoint3x4(s0), box.MultiplyPoint3x4(s1), 0.003f, Color.white, eye);
                m_CellUiLines.Seg(box.MultiplyPoint3x4(s0 + Vector3.up * 0.006f), box.MultiplyPoint3x4(s0 - Vector3.up * 0.006f), 0.0016f, Color.white, eye);
                m_CellUiLines.Seg(box.MultiplyPoint3x4(s1 + Vector3.up * 0.006f), box.MultiplyPoint3x4(s1 - Vector3.up * 0.006f), 0.0016f, Color.white, eye);
                if (real != m_CellScaleReal || m_CellScaleKey == null)   // (frame budget: a new string only when the value changes)
                {
                    m_CellScaleReal = real; string lab = CellularFilm.UnitStr(real);
                    if (lab != m_CellScaleKey) { m_CellScaleKey = lab; m_CellScaleText.text = "<b>" + lab + "</b>"; }
                }
                m_CellScaleText.transform.localPosition = new Vector3(-H + 0.02f + len * 0.5f, -H - 0.045f, -H);
            }

            // What the ray points at. Never shed by the 72 FPS guard (one small draw): from step 1 on the headset it was gone, and
            // pointing at a protein then showed nothing (owner, 0.2.54).
            bool hoverOn = m_Frame - m_CellHoverFrame <= 1;
            if (hoverOn) CellBubble(m_CellHoverAt, m_CellHoverR, new Color(1f, 1f, 1f, 0.9f), false, 0);   // (the pointer's own mark, not a film highlight)
            // ... and its name beside the ring (a small molecule's ring alone was easy to miss: the owner never saw one hover)
            if (hoverOn && m_CellHoverText == null) { m_CellHoverText = CellText(m_CellUi, Vector3.zero, 0.0095f, TextAlignmentOptions.Left, new Vector2(0.3f, 0.03f)); m_CellHoverText.rectTransform.pivot = new Vector2(0f, 0.5f); }
            if (m_CellHoverText != null)
            {
                bool show = hoverOn && CellLabels && !string.IsNullOrEmpty(CellHoverName);
                if (m_CellHoverText.gameObject.activeSelf != show) m_CellHoverText.gameObject.SetActive(show);
                if (show)
                {
                    if (!ReferenceEquals(m_CellHoverTextShown, CellHoverName)) { m_CellHoverTextShown = CellHoverName; m_CellHoverText.text = "<b>" + AnatomyLibrary.Ascii(CellHoverName) + "</b>"; }
                    Vector3 nameSide = Vector3.Cross(Vector3.up, m_CellHoverAt - eye).normalized; if (nameSide.sqrMagnitude < 0.5f) nameSide = hr;
                    m_CellHoverText.transform.SetPositionAndRotation(m_CellHoverAt + nameSide * (m_CellHoverR + 0.008f), Quaternion.LookRotation(m_CellHoverAt - eye, Vector3.up));
                }
            }
            // Calm callouts (DESIGN 0.595): labels and highlight texts are laid out from ONE fixed viewpoint in front of the view
            // region - where the viewer stood when the box was placed - in the box's own frame, not from the head. Looking around
            // or leaning never moves them; only the model's own motion does, and that is eased.
            Vector3 fixedEye = m_CellBoxPos + m_CellBoxRot * new Vector3(0f, 0.05f, -1f), fr = m_CellBoxRot * Vector3.right, fu = m_CellBoxRot * Vector3.up, ff = m_CellBoxRot * Vector3.forward;
            CellProf(8);
            m_CellCaptionSlots = 0;
            CellDrawRings(fixedEye, fr, fu); CellProf(9);
            CellDrawCallouts(fixedEye, fr, fu, ff); CellProf(10);
            CellDrawCues(fixedEye, fr, fu, eye); CellProf(11);   // the narration cues spoken now (AnatomyCubeCellularCues.cs)
            for (int slot = 0; slot < m_CellCaptionBack.Length; slot++)
            {
                bool on = (m_CellCaptionSlots & (1 << slot)) != 0;
                if (m_CellCaptionBack[slot].gameObject.activeSelf != on) m_CellCaptionBack[slot].gameObject.SetActive(on);
            }
            CellDrawCycle(krebsOn && CellDiagramOn, eye, dt);
            CellDrawDiagram(slabOn, dt); CellProf(12);   // the other films' mechanism diagram, where the cycle panel stands (AnatomyCubeCellularDiagram.cs)
            CellDrawStages(eye, dt);
            CellDrawCounters(slabOn); CellProf(13);

            m_CellLevelLines.Apply(big); m_CellTopLines.Apply(big); m_CellUiLines.Apply(big);
            void Lines(CellRibbons r, Material m)
            {
                if (r.Segments == 0) return;
                CellSubmit(new RenderParams(m) { worldBounds = big, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, r.Mesh, m_CellOne, 1);
                CellDrawCalls++; CellTriangles += r.Segments * 2; CellVertices += r.Segments * 4;
            }
            Lines(m_CellLevelLines, m_CellLine); Lines(m_CellTopLines, m_CellLineTop); Lines(m_CellUiLines, m_CellLineUi);
            CellProf(14);

            // The observed micrograph that matches this level (real images, open licence, source and tissue named).
            CellularFilm.Picture pic = null;
            if (CellPictures && lv.Pictures != null && lv.Pictures.Length > 0) film.Pictures.TryGetValue(lv.Pictures[Mathf.FloorToInt(CellTime / 8f) % lv.Pictures.Length], out pic);
            Texture2D tex = null;
            string picKey = pic != null ? CellPicKey(pic) : null;   // (made once per picture, not every frame)
            if (pic != null && !m_CellPics.TryGetValue(picKey, out tex) && !m_CellPicLoading.Contains(picKey)) StartCoroutine(LoadCellPicture(pic.Key));
            bool showPic = pic != null && tex != null;
            if (m_CellObsRoot.gameObject.activeSelf != showPic) m_CellObsRoot.gameObject.SetActive(showPic);
            if (showPic && m_CellObsKey != pic.Key)
            {
                m_CellObsKey = pic.Key;
                m_CellObsQuad.sharedMaterial.mainTexture = tex;
                float h = Mathf.Min(0.22f, 0.26f * tex.height / Mathf.Max(1, tex.width)), w = h * tex.width / Mathf.Max(1, tex.height);
                m_CellObsQuad.transform.localScale = new Vector3(Mathf.Min(0.26f, w), h, 1f);
                m_CellObsText.text = $"<b><color=#5FD3C4>OBSERVED</color></b>  {(pic.Em ? "electron micrograph" : "light micrograph")}{(pic.Tissue.Length > 0 ? " (" + pic.Tissue + ")" : "")}\n"
                    + $"<size=85%>{pic.License} - {(pic.Artist.Length > 0 ? pic.Artist : "Wikimedia Commons")}</size>";
            }

            // The panel at the right: the protein card when one is selected, else ASSETS / FACTS / SIZE CHECK.
            string side = CellSideKey(lv.Name);   // (cached: the same string object while nothing changes)
            bool showSide = side.Length > 0;
            if (m_CellSideRoot.gameObject.activeSelf != showSide) m_CellSideRoot.gameObject.SetActive(showSide);
            // A selected item's card stands at full size beside the cycle panel, so it can be read (owner, alpha1).
            m_CellSideRoot.localPosition = new Vector3(H + (slabOn ? 0.97f : 0.56f), -0.02f, -H * (slabOn ? 1.1f : 0.5f));
            m_CellSideRoot.localRotation = Quaternion.Euler(0f, slabOn ? 55f : 35f, 0f);
            CellCardFollow();
            if (CellModelShown)
            {
                // Enlarged and turning over its card. The structure's own frame is right-handed, so one axis is flipped here as it
                // is in the box: a protein must not be shown as its mirror image.
                m_CellModelSpin += dt * 0.5f * Mathf.Rad2Deg;
                var bd = m_CellModel.bounds; float k = m_CellModelSize / Mathf.Max(bd.size.x, Mathf.Max(bd.size.y, bd.size.z));
                var mm = m_CellSideRoot.localToWorldMatrix * Matrix4x4.TRS(new Vector3(0f, 0.19f, -0.09f), Quaternion.Euler(0f, m_CellModelSpin, 0f), new Vector3(k, k, -k)) * Matrix4x4.Translate(-bd.center);
                if (m_CellModelMpb == null) m_CellModelMpb = new MaterialPropertyBlock();
                m_CellModelMpb.SetMatrix(CellMId, Matrix4x4.identity); m_CellModelMpb.SetColor(CellColorId, m_CellModelColour); m_CellModelMpb.SetColor(CellEmisId, Color.black); m_CellModelMpb.SetFloat(CellGlowId, 0f);
                m_CellModelMpb.SetVector(CellFlagsId, new Vector4(0, 0, 0, m_CellModelVertexColour ? 1 : 0)); m_CellModelMpb.SetVector(CellFlags2Id, new Vector4(0, 0, 1, 0));
                bool atomsIn = m_CellSel != null && m_CellSel.A != null;   // the real structure, every atom a round shaded ball, enlarged
                if (atomsIn)
                {
                    if (m_CellAtomMpb == null) m_CellAtomMpb = new MaterialPropertyBlock();
                    foreach (var at in new[] { m_CellSel.A, m_CellSel.B })
                    {
                        if (at == null) continue;
                        m_CellAtomMpb.SetMatrix(CellMId, Matrix4x4.identity); m_CellAtomMpb.SetFloat("_Radius", at.Angstrom ? 1.6f : 0.16f); m_CellAtomMpb.SetFloat("_NoClip", 1f);
                        m_CellOne[0] = mm;
                        CellSubmit(new RenderParams(m_CellAtomMat) { matProps = m_CellAtomMpb, worldBounds = big, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, at.Mesh, m_CellOne, 1);
                        CellDrawCalls++; CellTriangles += at.N * 2;
                    }
                }
                m_CellOne[0] = mm;
                if (!atomsIn) CellSubmit(new RenderParams(m_CellOpaque) { matProps = m_CellModelMpb, worldBounds = big, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, m_CellModel, m_CellOne, 1);
                m_CellOne[0] = Matrix4x4.identity; CellDrawCalls++; CellTriangles += (int)(m_CellModel.GetIndexCount(0) / 3);
            }
            if (showSide && side != m_CellSideKey)
            {
                m_CellSideKey = side;
                // (frame budget: each text has its own text object, laid out once and then only shown or hidden - auto-sizing a
                // long card again on every level change took 5-48 ms here, the stutter of a scrub across the levels; the card's
                // text starts under the turning structure)
                bool card = m_CellInfo != null;
                var sc = CellSideCard(card ? m_CellInfo : CellSidePanel == 1 ? CellAssetsText(lv) : CellSidePanel == 2 || film.Data ? film.FactsText() : CellularFilm.AuditText(m_CellAudit), card);
                CellSideShow(sc.T);
                // The glass is as tall as what is on it (no large empty slab); its top edge stays where it is.
                var quad = m_CellSideGlass != null ? m_CellSideGlass.Find("Glass") : null;
                if (quad != null)
                {
                    float th = sc.H;
                    if (!(th > 0f) || th > 0.6f) th = 0.57f;
                    float gh = Mathf.Clamp((m_CellInfo != null ? 0.22f : 0f) + th + 0.035f, 0.14f, 0.6f);
                    quad.localScale = new Vector3(quad.localScale.x, gh, quad.localScale.z);
                    m_CellSideGlass.localPosition = new Vector3(0f, 0.3f - gh * 0.5f, 0.001f);
                    var hp = m_CellSideGlass.GetComponent<HoloPanel>(); if (hp != null) hp.GlassMaterial.SetFloat(HoloTheme.AspectId, 0.44f / gh);
                }
            }

            CellProf(15);
            // Leaving the tab ends the film (the other tabs are the anatomy cube and its sequences).
            if (m_HandMenu != null && HandOpen && m_HandMenu.CurrentPage != HandCellular && m_HandMenu.CurrentPage != HandHelp) StopCellular();
        }

        sealed class CellSideCardT { public TextMeshPro T; public float H; }
        readonly Dictionary<string, CellSideCardT> m_CellSideCards = new Dictionary<string, CellSideCardT>();
        readonly Dictionary<CellularFilm.LevelInfo, string> m_CellAssetsTexts = new Dictionary<CellularFilm.LevelInfo, string>();
        string CellAssetsText(CellularFilm.LevelInfo lv) { if (!m_CellAssetsTexts.TryGetValue(lv, out var s)) m_CellAssetsTexts[lv] = s = m_Cell.AssetsText(lv); return s; }
        /// <summary>The side panel's text object for this text: made and laid out (auto-sized) once, then kept hidden until shown.</summary>
        CellSideCardT CellSideCard(string txt, bool card)
        {
            string key = card ? "\u0001" + txt : txt;
            if (m_CellSideCards.TryGetValue(key, out var c) && c.T != null) return c;
            if (m_CellSideCards.Count >= 40)
            {
                var keep = new List<KeyValuePair<string, CellSideCardT>>();
                foreach (var kv in m_CellSideCards) { if (kv.Value.T == m_CellSideText) keep.Add(kv); else if (kv.Value.T != null) Destroy(kv.Value.T.gameObject); }
                m_CellSideCards.Clear(); foreach (var kv in keep) m_CellSideCards[kv.Key] = kv.Value;
            }
            if (m_CellCardRoot == null) { m_CellCardRoot = new GameObject("Cellular panel texts").transform; CellCardFollow(); }
            var t = CellText(m_CellCardRoot, new Vector3(-0.21f, card ? 0.08f : 0.29f, -0.001f), 0.0095f, TextAlignmentOptions.TopLeft, new Vector2(0.42f, card ? 0.37f : 0.58f));
            t.gameObject.name = "Cellular panel text";
            t.textWrappingMode = TextWrappingModes.Normal; t.enableAutoSizing = true; t.fontSizeMin = 6.5f; t.fontSizeMax = 13f;
            t.text = txt; t.ForceMeshUpdate();
            c = new CellSideCardT { T = t, H = t.textBounds.size.y * t.transform.localScale.y };
            if (t != m_CellSideText) CellCardShown(t, false);
            m_CellSideCards[key] = c;
            return c;
        }
        /// <summary>The cards' own root: never deactivated (activating a text object lays it out again), it stands where the side
        /// panel stands, every frame. Hidden with the film by the shown card's renderers.</summary>
        Transform m_CellCardRoot; TextMeshPro m_CellSideProto;
        void CellCardFollow() { if (m_CellCardRoot != null && m_CellSideRoot != null) { m_CellCardRoot.SetPositionAndRotation(m_CellSideRoot.position, m_CellSideRoot.rotation); m_CellCardRoot.localScale = m_CellSideRoot.lossyScale; } }
        /// <summary>Hides the shown card (the film stops, or a test picture of the film alone); true if one was shown.</summary>
        bool CellCardsHide()
        {
            if (m_CellSideText == null || m_CellSideText == m_CellSideProto || m_CellSideText.transform.parent != m_CellCardRoot) return false;
            var r = m_CellSideText.GetComponent<Renderer>(); if (r == null || !r.enabled) return false;
            CellCardShown(m_CellSideText, false); return true;
        }
        void CellCardsRestore(bool was) { if (was && m_CellSideText != null) CellCardShown(m_CellSideText, true); }
        /// <summary>Shown or hidden by its renderers only: activating or reparenting a text object lays it out again.</summary>
        static void CellCardShown(TextMeshPro t, bool on) { foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.enabled = on; }
        void CellSideShow(TextMeshPro t)
        {
            if (m_CellSideText == t) return;
            if (m_CellSideText != null) CellCardShown(m_CellSideText, false);
            CellCardShown(t, true); m_CellSideText = t;
        }
        /// <summary>At a film's start, before it plays: the ASSETS card of every level of the film, one a frame.</summary>
        IEnumerator CellPrepareCards()
        {
            // (a pool of callouts made now, not when a sentence first needs one more: a text object is a new mesh and material)
            while (m_CellCallouts.Count < 14) CellNewCallout().gameObject.SetActive(false);
            var film = m_Cell; if (film == null || m_CellSideRoot == null || CellSidePanel != 1) yield break;
            foreach (var li in film.Info)
            {
                if (film != m_Cell || !CellularActive) yield break;
                string key = CellAssetsText(li);
                if (!m_CellSideCards.ContainsKey(key)) { CellSideCard(key, false); yield return null; }
            }
        }

        readonly System.Text.StringBuilder m_CellTopSb = new System.Text.StringBuilder(2048), m_CellTopShown = new System.Text.StringBuilder(2048);   // (0.2.66: room for the longest level line, so no buffer grows in a steady frame)
        double m_CellUnitLastV = double.NaN; string m_CellUnitLast = "";
        /// <summary>UnitStr of the box's size, made again only when the size changes (it stands still in a steady frame).</summary>
        string CellUnitStrLast(double v) { if (v != m_CellUnitLastV) { m_CellUnitLastV = v; m_CellUnitLast = CellularFilm.UnitStr(v); } return m_CellUnitLast; }
        string m_CellFocusStr = ""; int m_CellFocusSeg = -2; CellularFilm m_CellFocusFilm; bool m_CellFocusLabels;
        /// <summary>CellFocusLine, made once per sentence.</summary>
        string CellFocusLineCached()
        {
            if (m_CellFocusSeg != m_CellSeg || m_CellFocusFilm != m_Cell || m_CellFocusLabels != CellLabels) { m_CellFocusSeg = m_CellSeg; m_CellFocusFilm = m_Cell; m_CellFocusLabels = CellLabels; m_CellFocusStr = CellFocusLine(); }
            return m_CellFocusStr;
        }
        /// <summary>CellPerfLine appended digit by digit (no string made).</summary>
        void CellAppendPerfLine(System.Text.StringBuilder b)
        {
            if (!CellPerfShown) return;
            float ms = m_LastFrameMs > 0f ? m_LastFrameMs : Time.smoothDeltaTime * 1000f;
            b.Append("\n<size=80%><color=#FFC34D>").AppendNum(ms > 0f ? Mathf.RoundToInt(1000f / ms) : 0).Append(" fps  ").AppendFixed1(ms).Append(" ms");
            // 0.2.66: the one frame guard's state in one phrase ("guard: res 84 %, fov high, shed 1"; AnatomyFrameGuard.cs)
            b.Append("   |   "); m_Guard.AppendPhrase(b, CellGuardOn);
            // 0.2.63: Meta's own app GPU / CPU times first (AnatomyCubeCellularFps.cs CellAppendMetaLine), then Unity's frame timing,
            // labelled as such (its GPU time on Quest may be the frame interval; its CPU time includes waiting for the GPU)
            CellAppendMetaLine(b);
            b.Append("\nUnity timing: ");
            if (CellGpuNow > 0f) b.Append("GPU ").AppendFixed1(CellGpuNow).Append(" ms (").Append(CellGpuSource).Append(')'); else if (m_LastGpuMs > 0f) b.Append("GPU ").AppendFixed1(m_LastGpuMs).Append(" ms"); else b.Append("GPU n/a");
            // CPU: the app's own main-thread work (the wait for the display taken out) + the render thread
            if (m_LastCpuMs > 0f) { b.Append("  CPU ").AppendFixed1(Mathf.Max(0f, m_LastCpuMs - Mathf.Max(0f, m_LastCpuWaitMs))); if (m_LastCpuRenderMs > 0f) b.Append(" + render ").AppendFixed1(m_LastCpuRenderMs); b.Append(" ms"); }
            // second line: what the frame is drawn into and what is sent (both eyes, the depth-first pass included)
            b.Append("   |   ");
            // 0.2.67: what the headset applies (AnatomyFrameGuard.cs AppendQualityFacts): the eye buffer the display allocated, URP's render
            // scale, the viewport as applied, MSAA, Meta's foveation level read back, Meta's app GPU time, where the guard's GPU time comes from
            b.Append('\n'); AppendQualityFacts(b, m_CellPerfEyeW, m_CellPerfEyeH, m_CellPerfMsaa); b.Append("  ").AppendNum(m_CellPerfHz).Append(" Hz");
            b.Append("   |   ").AppendNum(CellDrawCalls).Append(" draws  ").AppendNum(CellInstances).Append(" instances  ")
             .AppendNum((CellTriangles + CellPreTriangles) * 2 / 1000).Append("k triangles  ").AppendNum(CellVertices * 2 / 1000).Append("k vertices (both eyes)   |   ").Append(CellRenderPath).Append("</color></size>");
            for (int i = 0; i < m_CellFpsSlowSb.Length; i++) b.Append(m_CellFpsSlowSb[i]);
        }

        string CellGuardPhrase() { var b = new System.Text.StringBuilder(64); m_Guard.AppendPhrase(b, CellGuardOn); return b.ToString(); }

        /// <summary>Frame rate and what is drawn, to read off in the headset (FPS on the CELLULAR tab).</summary>
        string CellPerfLine()
        {
            if (!CellPerfShown) return "";
            float ms = m_LastFrameMs > 0f ? m_LastFrameMs : Time.smoothDeltaTime * 1000f;
            return $"\n<size=80%><color=#FFC34D>{(ms > 0f ? 1000f / ms : 0f):0} fps  {ms:0.0} ms" + (CellGpuNow > 0f ? $"  GPU {CellGpuNow:0.0} ms" : m_LastGpuMs > 0f ? $"  GPU {m_LastGpuMs:0.0} ms" : "  GPU n/a") + (m_LastCpuMs > 0f ? $"  CPU {m_LastCpuMs:0.0} ms" : "") +
                   $"   |   {CellGuardPhrase()}\neye {m_CellPerfEyeW}x{m_CellPerfEyeH}  MSAA {m_CellPerfMsaa}x  {m_CellPerfHz} Hz   |   {CellDrawCalls} draws  {CellInstances} instances  {(CellTriangles + CellPreTriangles) * 2 / 1000}k triangles  {CellVertices * 2 / 1000}k vertices (both eyes)   |   {CellRenderPath}</color></size>" + CellFpsSlowestLine;
        }

        /// <summary>What is highlighted now, in words (also for what is too big for a bubble).</summary>
        string CellFocusLine()
        {
            if (!CellLabels || m_CellSeg < 0 || !m_Cell.Focus.TryGetValue(m_Cell.Segs[m_CellSeg].Id, out var focus)) return "";
            string line = "";
            foreach (var (g, pr) in focus) if (m_Cell.FocusTexts.TryGetValue(g, out string t)) line += (line.Length > 0 ? "   |   " : "") + t;
            return line.Length > 0 ? "\n<size=85%><color=#35E0FF>" + line + "</color></size>" : "";
        }

        [Serializable] sealed class CellSubtitlePage { public string film, id, text; public float[] starts; }
        [Serializable] sealed class CellSubtitleTimings { public CellSubtitlePage[] pages; }
        static Dictionary<(string, string), CellSubtitlePage> s_CellSubtitlePages;

        static void CellBindSubtitleTiming(string filmId, CellularFilm film)
        {
            if (s_CellSubtitlePages == null)
            {
                s_CellSubtitlePages = new Dictionary<(string, string), CellSubtitlePage>();
                var asset = Resources.Load<TextAsset>("CellularSubtitleTiming");
                if (asset != null)
                {
                    var timing = JsonUtility.FromJson<CellSubtitleTimings>(asset.text);
                    foreach (var page in timing.pages) s_CellSubtitlePages[(page.film, page.id)] = page;
                }
            }
            for (int i = 0; i < film.Segs.Length; i++)
            {
                ref var seg = ref film.Segs[i];
                if (s_CellSubtitlePages.TryGetValue((filmId, seg.Id), out var page) && page.text == seg.Text)
                    seg.SubtitlePageStarts = page.starts;
            }
        }

        static int CellSubtitlePair(CellularFilm.Seg seg, int lines, float filmTime)
        {
            if (lines <= 2) return 0;
            float elapsed = filmTime - seg.Speech;
            if (seg.SubtitlePageStarts != null && seg.SubtitlePageStarts.Length == (lines - 1) / 2)
            {
                int page = 0;
                while (page < seg.SubtitlePageStarts.Length && elapsed >= seg.SubtitlePageStarts[page]) page++;
                return 2 * page;
            }
            // A new or edited add-on transcript can still play before word timings are authored for it.
            float speak = Mathf.Max(1f, seg.Dur - (seg.Speech - seg.Start) - 0.5f);
            return Mathf.FloorToInt(Mathf.Clamp(elapsed / speak, 0f, 0.999f) * lines / 2f) * 2;
        }

        static readonly Dictionary<string, List<string>> s_CellWrap = new Dictionary<string, List<string>>();
        /// <summary>Breaks a sentence into lines of at most n characters (rich-text tags do not count).</summary>
        static List<string> CellWrap(string text, int n)
        {
            if (s_CellWrap.TryGetValue(text, out var done)) return done;
            var lines = new List<string>(); string line = ""; int len = 0;
            foreach (string w in text.Split(' '))
            {
                int wl = w.Replace("<sup>", "").Replace("</sup>", "").Length;
                if (len + wl > n && line.Length > 0) { lines.Add(line.Trim()); line = ""; len = 0; }
                line += w + " "; len += wl + 1;
            }
            lines.Add(line.Trim());
            s_CellWrap[text] = lines;
            return lines;
        }

        IEnumerator LoadCellPicture(string key)
        {
            string film = m_CellFilmId; string name = key; key = film + "/" + key;   // (two films may name a picture alike)
            m_CellPicLoading.Add(key);
            using (var req = UnityWebRequestTexture.GetTexture(CellRef(film, "img/" + name + ".jpg", CellShipFiles(film)), true))
            {
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success) { var t = CellTimedLoad(() => DownloadHandlerTexture.GetContent(req)); t.name = "Cellular micrograph " + key; m_CellPics[key] = t; }
                else { Debug.LogWarning("[Cellular] picture " + key + ": " + req.error); m_CellPics[key] = null; }
            }
            m_CellPicLoading.Remove(key);
        }

        // ---- highlights: 3D bubbles, never circles turned to the eye (DESIGN 0.595) ---------------------------------------------
        Mesh m_CellBubbleMesh; Material m_CellBubbleMat; MaterialPropertyBlock m_CellBubbleMpb;
        readonly List<TextMeshPro> m_CellFocusTexts = new List<TextMeshPro>();
        /// <summary>A focus text (a pool: made at the film's load, CellPrefillUi, not when a sentence needs one).</summary>
        TextMeshPro CellNewFocusText()
        {
            var t = HoloFactory.Label(null, "", Vector3.zero, 0.01f, CellGlowColour, TextAlignmentOptions.Center);
            t.gameObject.name = "Cellular focus text"; t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow; t.fontStyle = FontStyles.Bold;
            var fm = t.fontMaterial; if (fm.HasProperty("unity_GUIZTestMode")) fm.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            fm.renderQueue = (int)RenderQueue.Transparent + 70; t.rectTransform.pivot = new Vector2(0.5f, 0f);
            m_CellFocusTexts.Add(t); return t;
        }
        /// <summary>Callouts and highlight texts shown (one key hides them all).</summary>
        public bool CellLabels { get; private set; } = true;
        public void CellToggleLabels() { CellLabels = !CellLabels; }

        /// <summary>A translucent shell with a bright rim around something (room coordinates), cut by the view region like the rest.</summary>
        /// <summary>Bubbles drawn since the film started as a narration cue's highlight / as a sentence's focus ring. Both stay 0
        /// (owner, 24 Nov 2026: a highlight is the thing itself in its own shape, never a sphere, ring or box round it); the
        /// self-test fails if either moves.</summary>
        public int CellBubblesCue { get; private set; }
        public int CellBubblesSentence { get; private set; }
        void CellBubble(Vector3 centre, float radius, Color colour, bool clip, int from)
        {
            if (from == 1) CellBubblesCue++; else if (from == 2) CellBubblesSentence++;
            if (m_CellBubbleMesh == null)
            {
                var b = new CellMesh.B(); CellMesh.Sphere(b, Vector3.zero, Vector3.one, 32, 20); m_CellBubbleMesh = b.Build("Cellular bubble");
                m_CellBubbleMat = new Material(m_CellFade) { name = "Cellular bubble" }; m_CellBubbleMat.renderQueue = (int)RenderQueue.Transparent + 45;
                m_CellBubbleMpb = new MaterialPropertyBlock();
            }
            m_CellBubbleMpb.SetMatrix(CellMId, Matrix4x4.identity); m_CellBubbleMpb.SetColor(CellColorId, colour); m_CellBubbleMpb.SetColor(CellEmisId, Color.black); m_CellBubbleMpb.SetFloat(CellGlowId, 0f);
            m_CellBubbleMpb.SetVector(CellFlagsId, Vector4.zero); m_CellBubbleMpb.SetVector(CellFlags2Id, new Vector4(1, 0, clip ? 0 : 1, 1));
            m_CellOne[0] = Matrix4x4.TRS(centre, Quaternion.identity, Vector3.one * radius);
            CellSubmit(new RenderParams(m_CellBubbleMat) { matProps = m_CellBubbleMpb, worldBounds = new Bounds(m_CellBoxPos, Vector3.one * 4f), layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, m_CellBubbleMesh, m_CellOne, 1);
            m_CellOne[0] = Matrix4x4.identity; CellDrawCalls++; CellTriangles += (int)(m_CellBubbleMesh.GetIndexCount(0) / 3);
        }

        /// <summary>Whatever the narration is about (up to three, by priority): its short text "in focus: ..." over it. The thing
        /// itself glows in its own shape (CellGlowTick); until 0.2.59 a bubble stood round it (owner, 24 Nov 2026: wrong).</summary>
        // Put caption cards in the two side gutters. Project to the front plane
        // from the box's fixed eye so head motion cannot shuffle the labels.
        readonly Transform[] m_CellCaptionBack = new Transform[3];
        int m_CellCaptionSlots;
        bool CellPlaceCaption(TextMeshPro label, string text, Vector3 target, Color colour, bool leader, bool primary)
        {
            if (CellFilmEnded || string.IsNullOrEmpty(text) || m_CellCaptionSlots==7) return false;
            Vector3 local = Quaternion.Inverse(m_CellBoxRot) * (target - m_CellBoxPos);
            const float plane=-CellHalf-.022f;
            Vector3 eyeLocal=new Vector3(0,.05f,-1);
            Vector3 start=eyeLocal+(local-eyeLocal)*((plane+1f)/Mathf.Max(.12f,1f+local.z));
            int slot=m_CellCaptionSlots==0?0:m_CellCaptionSlots==1?1:2;
            float side=leader ? (start.x<0 ? -1 : 1) : -1;
            float bestY=0, best=float.PositiveInfinity;
            // Keep neighbouring labels separate even when their targets coincide.
            for(int j=-4;j<=4;j++)
            {
                float y=j*.065f, dy=Mathf.Abs(y-start.y);
                bool free=true;
                for(int k=0;k<slot;k++)
                {
                    var q=m_CellCaptionBack[k].localPosition;
                    if(q.x*side>0 && Mathf.Abs(y-q.y)<.064f) free=false;
                }
                if (!free) continue;
                float score=Mathf.Abs(dy-.055f)+(dy<.025f?.1f:0f);
                if(score<best){best=score;bestY=y;}
            }
            if(float.IsPositiveInfinity(best))return false;
            var centre=new Vector3(side*(CellHalf+.119f),bestY,plane);
            m_CellCaptionSlots|=1<<slot;
            m_CellCaptionBack[slot].localPosition=centre+Vector3.forward*.002f;
            Vector3 at=m_CellBoxPos+m_CellBoxRot*centre;
            label.transform.SetPositionAndRotation(at, m_CellBoxRot);
            if (!label.enableAutoSizing || label.rectTransform.sizeDelta.x != 16.1f)
            {
                label.transform.localScale = Vector3.one * .01f;
                label.rectTransform.pivot = new Vector2(.5f, .5f);
                label.rectTransform.sizeDelta = new Vector2(16.1f, 5.45f);
                label.enableAutoSizing = true;
                label.fontSizeMin = 9f; label.fontSizeMax = 15f;
                label.alignment = TextAlignmentOptions.Center;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.overflowMode = TextOverflowModes.Ellipsis;
            }
            if (label.text != text) label.text = text;
            if (label.color != colour) label.color = colour;
            if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);
            if (leader)
            {
                Vector3 end=centre-Vector3.right*(side*.084f);
                float rise=end.y-start.y;
                float diag=Mathf.Min(Mathf.Abs(rise),Mathf.Max(0,side*(end.x-start.x)-.011f));
                Vector3 bend=start+new Vector3(side*diag,Mathf.Sign(rise)*diag,0);
                Vector3 eye=CellHead!=null?CellHead.position:m_CellBoxPos+m_CellBoxRot*eyeLocal;
                void Stroke(Vector3 a,Vector3 b)
                {
                    if ((b-a).sqrMagnitude<1e-8f)return;
                    a=m_CellBoxPos+m_CellBoxRot*a; b=m_CellBoxPos+m_CellBoxRot*b;
                    m_CellUiLines.Seg(a,b,.0028f,new Color32(9,20,34,232),eye);
                    m_CellUiLines.Seg(a,b,.00135f,(Color32)colour,eye);
                }
                Stroke(local,bend);
                var elbow=new Vector3(bend.x,end.y,plane);
                Stroke(bend,elbow);
                Stroke(elbow,end);
            }
            return true;
        }

        void CellDrawRings(Vector3 eye, Vector3 right, Vector3 up)
        {
            CellRingsShown = 0; int texts = 0, items = 0, cuedTexts = 0;
            var toBox = Quaternion.Inverse(m_CellBoxRot);
            if (!CellGuidedVisualCue && m_CellSeg >= 0 && m_Cell.Focus.TryGetValue(m_Cell.Segs[m_CellSeg].Id, out var focus))
            {
                var list = m_CellRingList; list.Clear(); list.AddRange(focus); list.Sort(s_CellByPriority);
                foreach (var (g, pr) in list)
                {
                    if (items >= 3) break;
                    if (!m_Cell.Halos.TryGetValue(g, out var h)) continue;
                    var lv = m_Cell.Levels[h.Fade]; if (!lv.Vis || lv.Alpha < 0.5f) continue;
                    var M = m_CellLevelM[h.Frame];
                    // steady (it used to pulse at 0.6 / 1.1 / 2 Hz, which read as vibration under a 1 µs clock: SYNC.md section 6)
                    const float u = 0.5f;
                    float r = h.R * M.GetColumn(0).magnitude * (1.05f + 0.1f * u);
                    Vector3 c = M.MultiplyPoint3x4(h.Pos);
                    Vector3 inBox = toBox * (c - m_CellBoxPos);
                    // A bubble marks a thing IN the view. What is bigger (it fills the view: it glows) or too small for a bubble is
                    // still named: its "in focus" text stands at its top, kept inside the view, from any angle (owner, 0.2.54).
                    bool ring = r <= CellHalf * 0.5f && r >= 0.004f;
                    float reach = ring ? 0f : r;
                    if (Mathf.Abs(inBox.x) - reach > CellHalf || Mathf.Abs(inBox.y) - reach > CellHalf || Mathf.Abs(inBox.z) - reach > CellHalf) continue;
                    items++;
                    if (ring)
                    {
                        var col = CellGlowColour; col.a = 0.45f + 0.5f * u;
                        // (no bubble: what the group names glows in its own shape - CellGlowTick, CellularFilm.FocusLit)
                        if (CellHlLegacy && m_CellLod < 1) CellBubble(c, r, col, true, 2);
                        CellRingsShown++;
                    }
                    if (!CellLabels || !m_Cell.FocusTexts.TryGetValue(g, out string txt)) continue;
                    if (CellCueGroup(g)) { cuedTexts++; continue; }   // a narration cue names it now: the cue's own words stand there instead (CellDrawCues)
                    if (texts >= m_CellFocusTexts.Count) CellNewFocusText();
                    var ft = m_CellFocusTexts[texts];
                    if (CellPlaceCaption(ft, txt, c, CellGlowColour, true, false)) texts++;
                }
            }
            CellFocusTextsShown = texts + cuedTexts;
            for (int i = texts; i < m_CellFocusTexts.Count; i++) if (m_CellFocusTexts[i].gameObject.activeSelf) m_CellFocusTexts[i].gameObject.SetActive(false);
        }
        /// <summary>The "in focus" texts drawn this frame.</summary>
        public int CellFocusTextsShown { get; private set; }

        /// <summary>Which of the film's cuts take away what a label marks: 1 the mitochondrion's opening, 2 the organ's cut. A label
        /// is on the draws of its own level and frame; it is cut where those are.</summary>
        int CellLabelClip(CellularFilm.Label l)
        {
            if (m_CellLabelClip.TryGetValue(l, out int k)) return k;
            k = 0;
            foreach (var d in m_Cell.Draws) if (d.Frame == l.Frame && d.Fade == l.Fade) { if (d.MitoClip) k |= 1; if (d.Cut) k |= 2; }
            m_CellLabelClip[l] = k; return k;
        }
        readonly Dictionary<CellularFilm.Label, int> m_CellLabelClip = new Dictionary<CellularFilm.Label, int>();

        void CellHideCallouts() { foreach (var t in m_CellCallouts) if (t != null) t.gameObject.SetActive(false); foreach (var t in m_CellFocusTexts) if (t != null) t.gameObject.SetActive(false); CellHideCues(); }

        /// <summary>Link visible, intact label targets to the available captions beside the specimen.</summary>
        void CellDrawCallouts(Vector3 E, Vector3 r, Vector3 u, Vector3 f)
        {
            const float tan = .62f;
            var items = m_CellCalloutItems; items.Clear();
            // A label tied to a focus group shows only while that group has a ring (film.json behaviours.labels.focusLabels).
            (string group, int pr)[] ringed = null; if (m_CellSeg >= 0) m_Cell.Focus.TryGetValue(m_Cell.Segs[m_CellSeg].Id, out ringed);
            bool Ringed(string g) { if (ringed != null) foreach (var (rg, _) in ringed) if (rg == g) return true; return false; }
            // A label never points at geometry that is not drawn (films10, 07: "outer membrane" pointed into the opened half). The
            // planes that cut the film's draws, in the room: the mitochondrion opened along its length, the organ cut at the zoom.
            var none = new Vector4(0, 0, 0, 1);
            Vector4 mitoPl = m_Cell.HasMitoClip ? CellPlane(m_Cell.MitoClipFrame, m_Cell.MitoClipPoint, m_Cell.MitoClipNormal) : none;
            Vector4 cutPl = m_Cell.HasCut && m_CellSD <= m_Cell.CutBelow ? CellPlane(m_Cell.CutFrame, m_Cell.CutPoint, m_Cell.CutNormal) : none;
            var toBoxRot = Quaternion.Inverse(m_CellBoxRot);
            foreach (var l in m_Cell.Labels)
            {
                if (!CellLabels || l.Hidden || m_CellLod >= 3 || (CellGuidedVisualCue && !l.Cued)) continue;
                if (l.Focus != null && !Ringed(l.Focus) && !l.Cued) continue;   // (a label a narration cue names is shown while it is spoken)
                var lv = m_Cell.Levels[l.Fade]; if (!lv.Vis || lv.Alpha < 0.6f) continue;
                Vector3 pw = m_CellLevelM[l.Frame].MultiplyPoint3x4(l.Pos);
                int clip = CellLabelClip(l);
                if ((clip & 1) != 0)
                {
                    // on the opened half: anchored on the same structure's kept half instead (it is cut along its length, so the
                    // mirror point across the cut lies on the same membrane / crista, and that half is drawn)
                    float s = Vector3.Dot((Vector3)mitoPl, pw) + mitoPl.w;
                    if (s < 0f) pw -= 2f * s * (Vector3)mitoPl;
                }
                if ((clip & 2) != 0 && Vector3.Dot((Vector3)cutPl, pw) + cutPl.w < 0f) continue;   // cut away with the organ: no label
                Vector3 pb = toBoxRot * (pw - m_CellBoxPos);
                if (Mathf.Abs(pb.x) > CellHalf || Mathf.Abs(pb.y) > CellHalf || Mathf.Abs(pb.z) > CellHalf) continue;   // only what is in the box
                Vector3 v = pw - E; float D = Vector3.Dot(v, f); if (D <= 0.05f) continue;
                float x = Vector3.Dot(v, r) / (D * tan), y = Vector3.Dot(v, u) / (D * tan);
                if (Mathf.Abs(x) > 0.95f || Mathf.Abs(y) > 0.9f) continue;
                items.Add((l, pw));
            }
            int n = 0;
            CellCalloutAnchors.Clear();
            m_CellCalloutUsed.Clear(); m_CellCalloutClaim.Clear();
            foreach (var it in items)
                if (m_CellCalloutOf.TryGetValue(it.label, out var own) && own != null && m_CellCalloutOwner.TryGetValue(own, out var owner) && owner == it.label)
                    m_CellCalloutClaim.Add(own);
            // Named structures get first choice. Lower-priority context labels fill spare slots only.
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var it in items)
                {
                    if (it.label.Cued != (pass == 0)) continue;
                    if (it.label.Cued && m_CueHasPoint && m_CueActiveN > 0 && m_Cell.Cues[m_CueActive[0]].FilmLabel == it.label) continue;
                    if (m_CellCaptionSlots == 7) break;
                    var caption = CellCalloutText(it.label, it.label.Text);
                    if (!CellPlaceCaption(caption, it.label.Text, it.target, it.label.Cued ? CellCueColour : Color.white, true, it.label.Cued))
                    {
                        m_CellCalloutUsed.Remove(caption);
                        continue;
                    }
                    n++;
                    CellCalloutAnchors.Add((it.label.Text, it.target));
                    it.label.ShownFrame = m_Frame;
                }
            }
            foreach (var c in m_CellCallouts) if (c != null && !m_CellCalloutUsed.Contains(c) && c.gameObject.activeSelf) c.gameObject.SetActive(false);
            CellCalloutsShown = n;
        }
        readonly Dictionary<CellularFilm.Label, TextMeshPro> m_CellCalloutOf = new Dictionary<CellularFilm.Label, TextMeshPro>();
        readonly Dictionary<TextMeshPro, CellularFilm.Label> m_CellCalloutOwner = new Dictionary<TextMeshPro, CellularFilm.Label>();
        readonly HashSet<TextMeshPro> m_CellCalloutUsed = new HashSet<TextMeshPro>(), m_CellCalloutClaim = new HashSet<TextMeshPro>();
        /// <summary>The text object of a callout: the one it had while it stays shown (no text set, nothing laid out again); else a
        /// free one, one already saying this text first; else a new one.</summary>
        TextMeshPro CellCalloutText(CellularFilm.Label l, string txt)
        {
            if (m_CellCalloutOf.TryGetValue(l, out var t) && t != null && m_CellCalloutOwner.TryGetValue(t, out var o) && o == l && !m_CellCalloutUsed.Contains(t)) { m_CellCalloutUsed.Add(t); return t; }
            t = null;
            foreach (var c in m_CellCallouts)
            {
                if (c == null || m_CellCalloutUsed.Contains(c) || m_CellCalloutClaim.Contains(c)) continue;
                if (c.text == txt) { t = c; break; }
                if (t == null) t = c;
            }
            if (t == null) t = CellNewCallout();
            if (m_CellCalloutOwner.TryGetValue(t, out var prev) && prev != null && prev != l) m_CellCalloutOf.Remove(prev);
            m_CellCalloutOf[l] = t; m_CellCalloutOwner[t] = l; m_CellCalloutUsed.Add(t);
            return t;
        }

        TextMeshPro CellNewCallout()
        {
            var t = HoloFactory.Label(null, "", Vector3.zero, 0.01f, Color.white, TextAlignmentOptions.Left);
            t.gameObject.name = "Cellular callout"; t.textWrappingMode = TextWrappingModes.NoWrap; t.overflowMode = TextOverflowModes.Overflow; t.fontStyle = FontStyles.Bold;
            // Drawn over the model, as the leader is: a label hidden behind a fibre says nothing.
            var fm = t.fontMaterial; if (fm.HasProperty("unity_GUIZTestMode")) fm.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            fm.renderQueue = (int)RenderQueue.Transparent + 70;
            m_CellCallouts.Add(t);
            return t;
        }

        /// <summary>The callouts drawn this frame: their text and the room point their cross marks (the self-test checks that none
        /// is in a part of the film that is cut away).</summary>
        public readonly List<(string text, Vector3 at)> CellCalloutAnchors = new List<(string, Vector3)>();
        /// <summary>Is a room point in a part of the film the shader cuts away (the opened half of the mitochondrion, the organ
        /// in front of the zoom cut), for a label of this level?</summary>
        public bool CellCutAway(Vector3 room, int frame, int fade)
        {
            int k = 0; foreach (var d in m_Cell.Draws) if (d.Frame == frame && d.Fade == fade) { if (d.MitoClip) k |= 1; if (d.Cut) k |= 2; }
            if ((k & 1) != 0 && m_Cell.HasMitoClip) { var pl = CellPlane(m_Cell.MitoClipFrame, m_Cell.MitoClipPoint, m_Cell.MitoClipNormal); if (Vector3.Dot((Vector3)pl, room) + pl.w < -1e-4f) return true; }
            if ((k & 2) != 0 && m_Cell.HasCut && m_CellSD <= m_Cell.CutBelow) { var pl = CellPlane(m_Cell.CutFrame, m_Cell.CutPoint, m_Cell.CutNormal); if (Vector3.Dot((Vector3)pl, room) + pl.w < -1e-4f) return true; }
            return false;
        }

        /// <summary>The cycle counter: how many of each intermediate are in the box, and the reactions so far; an arc lights for a
        /// second when its step happens. A 2D teaching layout, labelled as one.</summary>
        float m_CellCycleClock;
        static Color CellPanelVertexColour(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;
        static void AddCycleArrowhead(CellMesh.B mesh, Vector3 centre, Vector3 dir)
        {
            Vector3 u = Vector3.Cross(dir, Vector3.forward).normalized, w = Vector3.Cross(dir, u);
            int tip = mesh.Add(centre + dir * 0.0075f, dir, Vector2.zero);
            for (int q = 0; q <= 10; q++)
            {
                float angle = q * (2f * Mathf.PI / 10f);
                Vector3 radial = u * Mathf.Cos(angle) + w * Mathf.Sin(angle);
                mesh.Add(centre + radial * 0.0055f, (radial + dir * 0.5f).normalized, Vector2.zero);
            }
            for (int q = 0; q < 10; q++) mesh.Tri(tip, tip + 1 + q, tip + 2 + q);
        }

        static bool CellOneWayStep(int product) => product == 0 || product == 2 || product == 3;

        static readonly string[] CellFlowCaptions = {
            "Aconitase: citrate ↔ isocitrate", "Isocitrate dehydrogenase: isocitrate → 2-oxoglutarate",
            "2-oxoglutarate dehydrogenase: 2-oxoglutarate → succinyl-CoA",
            "Succinyl-CoA synthetase: succinyl-CoA ↔ succinate",
            "Succinate dehydrogenase: succinate ↔ fumarate", "Fumarase: fumarate ↔ malate",
            "Malate dehydrogenase: malate ↔ oxaloacetate", "Citrate synthase: oxaloacetate + acetyl-CoA → citrate"
        };
        int m_CellFlowHoverFrame = -10, m_CellFlowHovered;

        void CellDrawCycle(bool on, Vector3 eye, float dt)
        {
            if (m_CellCycleRoot.gameObject.activeSelf != on) m_CellCycleRoot.gameObject.SetActive(on);
            if (!on) return;
            // (frame budget: its numbers are read, not watched - they are written at most four times a second)
            m_CellCycleClock += dt; bool write = m_CellCycleClock >= 0.25f; if (write) m_CellCycleClock = 0f;
            bool explainDirection = false;
            if (!m_Cell.Data && m_CellSeg >= 0 && m_CellSeg < m_Cell.CueFrom.Length && m_Cell.Segs[m_CellSeg].Id == "s12"
                && m_Cell.CueFrom[m_CellSeg] < m_Cell.CueTo[m_CellSeg])
            {
                var cue = m_Cell.Cues[m_Cell.CueFrom[m_CellSeg]];
                explainDirection = cue.Id == "s12.1" && CellTime >= cue.T && CellTime < cue.Until;
            }
            bool edgesChanged = false;
            for (int i = 0; i < 8; i++)
            {
                if (write && m_CellCycleShown[i] != m_Cell.MetCount[i]) { m_CellCycleShown[i] = m_Cell.MetCount[i]; m_CellCycleNums[i].text = CellularFilm.Met[i] + "  <b>" + m_Cell.MetCount[i] + "</b>"; }
                // the tube INTO intermediate i is the step whose substrate is intermediate i - 1: it lights for a second per reaction
                bool lit = explainDirection ? CellOneWayStep(i) : m_Cell.EdgeFlash[(i + 7) % 8] > 0f;
                if (lit != m_CellCycleEdgeLit[i])
                {
                    m_CellCycleEdgeLit[i] = lit;
                    var colour = CellPanelVertexColour(lit ? CellEdgeLit : CellEdgeDim);
                    for (int v = m_CellEdgeStarts[i]; v < m_CellEdgeStarts[i + 1]; v++) m_CellEdgeColours[v] = colour;
                    edgesChanged = true;
                }
            }
            if (edgesChanged) m_CellCycleEdges.SetColors(m_CellEdgeColours);
            if (write && m_CellCycleEvents != m_Cell.Events) { m_CellCycleEvents = m_Cell.Events; m_CellCycleCount.text = "reactions\n<b><color=#5FD3C4>" + m_Cell.Events + "</color></b>"; }
            int maxFlux = 1; for (int i = 0; i < 8; i++) maxFlux = Mathf.Max(maxFlux, m_Cell.Flux[i]);
            for (int i = 0; i < 8; i++)
            {
                float hgt = 0.001f + 0.04f * m_Cell.Flux[i] / maxFlux;
                if (m_CellFlowHeights[i] != hgt)
                {
                    m_CellFlowHeights[i] = hgt;
                    m_CellFlowBars[i].transform.localScale = new Vector3(0.02f, hgt, 0.012f);
                    m_CellFlowBars[i].transform.localPosition = new Vector3((i - 3.5f) * 0.03f, -0.16f + hgt * 0.5f, -0.008f);
                }
                if (write && m_CellFlowShown[i] != m_Cell.Flux[i]) { m_CellFlowShown[i] = m_Cell.Flux[i]; m_CellFlowNums[i].text = m_Cell.Flux[i].ToString(); }
            }
            string rx = m_Cell.LastReactionAge < 4f ? m_Cell.LastReaction : "";
            if (explainDirection) rx = "One-way: citrate synthase, isocitrate dehydrogenase,\n2-oxoglutarate dehydrogenase";
            if (Time.frameCount - m_CellFlowHoverFrame <= 1) rx = CellFlowCaptions[m_CellFlowHovered];
            if (m_CellReactionText.text != rx) m_CellReactionText.text = rx;
            var tr = m_Cell.Tracked;
            bool marked = tr != null && tr.T < 8;   // (acetyl-CoA has no node on the ring)
            if (m_CellCycleMark.gameObject.activeSelf != marked) m_CellCycleMark.gameObject.SetActive(marked);
            if (tr != null)
            {
                if (marked) { float a = Mathf.PI / 2 - ((tr.T + 1) % 8) * Mathf.PI / 4; m_CellCycleMark.localPosition = new Vector3(Mathf.Cos(a) * 0.068f, Mathf.Sin(a) * 0.068f - 0.012f, -0.012f); }
                int tk = (tr.T * 100003 + m_Cell.TrackSteps) * 31 + m_Cell.TrackLaps;
                if (write && tk != m_CellCycleTrackKey) { m_CellCycleTrackKey = tk; m_CellCycleTrack.text = "tracked: " + CellularFilm.Met[tr.T] + "\n" + m_Cell.TrackSteps + " steps - " + m_Cell.TrackLaps + " laps"; }
            }
        }

        // ---- a protein's atoms, on demand ------------------------------------------------------------------------------------

        sealed class CellAtoms { public Mesh Mesh; public bool Angstrom; public int N; }
        sealed class CellSelection { public CellularFilm.Pick Pick; public CellAtoms A, B; }
        CellSelection m_CellSel; string m_CellInfo;
        readonly Dictionary<string, CellAtoms> m_CellAtomCache = new Dictionary<string, CellAtoms>();
        static readonly int[] CellCpk = { 0x909090, 0x3050f8, 0xff2010, 0xffff30, 0xff8000, 0xe06633 };
        public bool CellAtomsShown => m_CellSel != null && m_CellSel.A != null;
        public int CellAtomCount => m_CellSel == null ? 0 : (m_CellSel.A != null ? m_CellSel.A.N : 0) + (m_CellSel.B != null ? m_CellSel.B.N : 0);
        public string CellInfoCard => m_CellInfo;

        void CellClearSelection()
        {
            if (m_CellSel != null) { m_CellSel.Pick.D.HiddenInstance = -1; if (m_CellSel.Pick.D2 != null) m_CellSel.Pick.D2.HiddenInstance = -1; }
            m_CellSel = null; m_CellInfo = null; m_CellSideKey = null; m_CellModel = null; if (m_Cell != null) m_Cell.SelectMolecule(null);
        }

        /// <summary>What a ray points at in the matrix. Small molecules are far too small to hit (under 1 nm beside 8-12 nm
        /// enzymes), so they are taken by nearest-to-ray within an angle; a protein by its bounding sphere.</summary>
        sealed class CellTarget
        {
            public CellularFilm.Pick Protein; public string Ligand; public CellularFilm.Molecule Mol; public Vector3 SlabPos; public float RingRadius; public string Id;
            /// <summary>A film read from data: what is pointed at (AnatomyCubeCellularPick.cs), which copy, and the frame SlabPos is in (-1: SimFrame).</summary>
            public CellularFilm.DataPick Data; public int Instance; public int Frame = -1;
        }

        // Pointing at a small molecule (owner, 0.2.58: "small molecules (ADP etc.) can't be selected"). ADP is 1.4 nm, glucose
        // 0.6 nm: 0.1-0.9 degrees across at arm's length in the molecule steps (a box of 50-380 nm, 1 m away), where a
        // controller held still wanders about half a degree and a tracked hand one to two. The old rule took a molecule only
        // within 0.8 degrees of the ray, 0.4 with a protein behind it, and only in front of that protein's (inflated) bounding
        // sphere - so every molecule bound at an enzyme was out of reach. Now: a cone of 2.3 degrees beyond the molecule's own
        // edge (1.4 over a protein), counted to the protein's middle, not its front; the molecule under a hand stays chosen
        // until another is clearly nearer (x1.8), so a molecule that drifts keeps its hover and the trigger takes what the ring is on.
        const float CellMolCone = 0.04f, CellMolConeOverProtein = 0.025f, CellMolStick = 1.8f;
        /// <summary>The cone a small molecule must lie in. Over a protein it is CellMolConeOverProtein whatever the caller asks
        /// (m1, 18 Nov: the hand passed tol = CellMolCone, and Max(tol, over-protein) made the cone over a protein the free one,
        /// 2.3 deg: aimed at the middle of a protein, a molecule 2 deg away took the hover - krebs scs, beta-oxidation vlcad,
        /// lipolysis plin1 could not be pointed at). Free of proteins: the larger of the two.</summary>
        static float CellMolConeFor(bool overProtein, float tol) => overProtein ? CellMolConeOverProtein : Mathf.Max(tol, CellMolCone);
        /// <summary>A hand whose ray leaves the box forgets the molecule it held (the next aim starts fresh, as the ring does).</summary>
        void CellForgetStick(int hand) { if (hand < 0 || hand > 1) return; m_CellStickDp[hand] = null; m_CellStickI[hand] = -1; m_CellStickMol[hand] = null; }
        readonly CellularFilm.DataPick[] m_CellStickDp = new CellularFilm.DataPick[2]; readonly int[] m_CellStickI = { -1, -1 };
        readonly CellularFilm.Molecule[] m_CellStickMol = new CellularFilm.Molecule[2];

        CellTarget CellTargetAt(Ray ray, float tol, int hand = -1)
        {
            if (m_Cell.Data) return CellTargetData(ray, tol, hand);
            var slab = m_Cell.Levels[m_Cell.SlabLevel];
            if (!slab.Vis || slab.Alpha < 0.5f) return null;
            var M = m_CellLevelM[m_Cell.SimFrame]; var B = m_CellLevelBox[m_Cell.SimFrame];
            bool InBox(Vector3 p) { var b = B.MultiplyPoint3x4(p); return Mathf.Abs(b.x) <= CellHalf && Mathf.Abs(b.y) <= CellHalf && Mathf.Abs(b.z) <= CellHalf; }
            // What the ray hits first among the proteins (their bounding spheres).
            var inv = M.inverse; float scale = M.GetColumn(0).magnitude;
            Vector3 o = inv.MultiplyPoint3x4(ray.origin), dir = inv.MultiplyVector(ray.direction).normalized; float near = float.MaxValue; CellTarget prot = null;
            for (int i = 0; i < m_Cell.Picks.Count; i++)
            {
                var p = m_Cell.Picks[i]; if (!InBox(p.Pos)) continue;
                Vector3 oc = o - p.Pos; float bq = Vector3.Dot(oc, dir), cc = Vector3.Dot(oc, oc) - p.R * p.R, disc = bq * bq - cc; if (disc < 0f) continue;
                float t = -bq - Mathf.Sqrt(disc); if (t <= 0f || t >= near) continue;
                near = t; prot = new CellTarget { Protein = p, SlabPos = p.Pos, RingRadius = p.R * scale * 1.1f, Id = "protein" + i };
            }
            // A small molecule is taken only when it lies IN FRONT of that protein and close to the ray (closer still when a
            // protein is behind it): pointing at a big molecule selects the big molecule.
            float reach = prot != null ? (near + prot.Protein.R * 0.5f) * scale : float.MaxValue;   // metres along the ray to the protein's middle
            CellTarget best = null; float bs = CellMolConeFor(prot != null, tol);
            void Test(Vector3 p, string ccd, CellularFilm.Molecule mol)
            {
                if (!InBox(p)) return;
                Vector3 v = M.MultiplyPoint3x4(p) - ray.origin; float t = Vector3.Dot(v, ray.direction); if (t <= 0f || t >= reach) return;
                float d = (v - ray.direction * t).magnitude / t;
                if (hand >= 0 && mol != null && mol == m_CellStickMol[hand]) d /= CellMolStick;
                if (d < bs) { bs = d; best = new CellTarget { Ligand = ccd, Mol = mol, SlabPos = p, RingRadius = 0.012f, Id = ccd + Mathf.RoundToInt(p.x) }; }
            }
            foreach (var m in m_Cell.Mols) Test(m.P, CellularFilm.Ccd[m.T], m);
            foreach (var (pos, ccd) in m_Cell.ProductsNow()) Test(pos, ccd, null);
            if (hand >= 0) m_CellStickMol[hand] = best != null ? best.Mol : null;
            return best ?? prot;
        }

        /// <summary>
        /// The same rule for a film read from data (17 Nov 2026: the ray found nothing in these films - CellTargetAt returned
        /// null for every one of them): the first protein the ray hits (a sphere round each copy's own mesh), unless a small
        /// molecule lies in front of it close to the ray. Read live from the draws (molecules move); reused objects, no strings.
        /// What is drawn faint does not stand in the way (films21: the pentose film thins its 444 haemoglobins to 14 % opacity
        /// from q8 on so the sugars among them can be seen, yet every one of them still took the ray, so no molecule could be
        /// pointed at): a copy under CellSeeThrough opacity is pointed at only when nothing solid and no molecule is on the ray.
        /// </summary>
        const float CellSeeThrough = 0.6f;
        readonly CellTarget m_CellTgtProt = new CellTarget(), m_CellTgtMol = new CellTarget();
        CellTarget CellTargetData(Ray ray, float tol, int hand = -1)
        {
            var film = m_Cell; var slab = film.Levels[film.SlabLevel];
            if (!slab.Vis || slab.Alpha < 0.5f || film.DataPicks.Count == 0) return null;
            Vector3 dir = ray.direction.normalized;
            bool InBox(int frame, Vector3 p) { var b = m_CellLevelBox[frame].MultiplyPoint3x4(p); return Mathf.Abs(b.x) <= CellHalf && Mathf.Abs(b.y) <= CellHalf && Mathf.Abs(b.z) <= CellHalf; }
            float near = float.MaxValue, nearF = float.MaxValue; CellularFilm.DataPick hitP = null, hitPF = null; int hitI = -1, hitIF = -1; float hitR = 0f, hitRF = 0f; Vector3 hitPos = default, hitPosF = default;
            foreach (var dp in film.DataPicks)
            {
                if (dp.Protein == null) continue;
                var d = dp.D; if (d.Mesh == null) continue;
                float a = film.Levels[d.Fade].Alpha * d.Opacity; if (a < 0.02f) continue;   // not drawn at all (CellDrawAll): nothing to point at
                bool faint = a < CellSeeThrough;
                var M = m_CellLevelM[d.Frame]; float lvScale = M.GetColumn(0).magnitude;
                var bb = d.Mesh.bounds; float ext = Mathf.Lerp(Mathf.Max(bb.extents.x, Mathf.Max(bb.extents.y, bb.extents.z)), bb.extents.magnitude, 0.5f);
                int n = Mathf.Min(d.Count, d.Local.Length);
                for (int i = 0; i < n; i++)
                {
                    var L = d.Local[i]; Vector3 lp = L.MultiplyPoint3x4(bb.center);
                    if (!InBox(d.Frame, lp)) continue;
                    float r = ext * L.GetColumn(0).magnitude * lvScale;   // metres
                    Vector3 oc = ray.origin - M.MultiplyPoint3x4(lp); float bq = Vector3.Dot(oc, dir), cc = Vector3.Dot(oc, oc) - r * r, disc = bq * bq - cc;
                    if (disc < 0f) continue;
                    float t = -bq - Mathf.Sqrt(disc); if (t <= 0f) continue;
                    if (faint) { if (t < nearF) { nearF = t; hitPF = dp; hitIF = i; hitRF = r; hitPosF = lp; } continue; }
                    if (t >= near) continue;
                    near = t; hitP = dp; hitI = i; hitR = r; hitPos = lp;
                }
            }
            bool solid = hitP != null;
            if (!solid && hitPF != null) { hitP = hitPF; hitI = hitIF; hitR = hitRF; hitPos = hitPosF; }   // only something faint on the ray: that
            CellTarget prot = null;
            if (hitP != null)
            {
                prot = m_CellTgtProt; prot.Protein = null; prot.Ligand = null; prot.Mol = null; prot.Data = hitP; prot.Instance = hitI; prot.Frame = hitP.D.Frame;
                prot.SlabPos = hitPos; prot.RingRadius = hitR * 1.1f; prot.Id = hitI < hitP.Ids.Length ? hitP.Ids[hitI] : hitP.Protein;
            }
            // A small molecule only IN FRONT of that protein and close to the ray (closer still when a protein is behind it).
            // (a faint copy in front does not count: the molecule behind it is seen through it)
            // (to the protein's middle, not its front: a molecule bound at an enzyme sits inside the enzyme's bounding sphere)
            CellTarget best = null; float bs = CellMolConeFor(solid, tol), bestR = 0f;
            float reach = hitP != null ? near + hitR * 0.5f : float.MaxValue;
            foreach (var dp in film.DataPicks)
            {
                if (dp.Ligand == null) continue;
                var d = dp.D; if (film.Levels[d.Fade].Alpha * d.Opacity < 0.02f) continue;
                var M = m_CellLevelM[d.Frame]; int n = Mathf.Min(d.Count, d.Local.Length); float lvScale = M.GetColumn(0).magnitude;
                float ext = d.Mesh != null ? d.Mesh.bounds.extents.magnitude : 0f;
                for (int i = 0; i < n; i++)
                {
                    Vector3 lp = d.Local[i].GetColumn(3); if (!InBox(d.Frame, lp)) continue;
                    Vector3 v = M.MultiplyPoint3x4(lp) - ray.origin; float t = Vector3.Dot(v, dir); if (t <= 0f || t >= reach) continue;
                    float r = ext * d.Local[i].GetColumn(0).magnitude * lvScale;   // the molecule's own drawn radius, metres
                    float dd = Mathf.Max(0f, (v - dir * t).magnitude - r) / t;      // angle from the ray to its EDGE
                    if (hand >= 0 && dp == m_CellStickDp[hand] && i == m_CellStickI[hand]) dd /= CellMolStick;
                    if (dd < bs)
                    {
                        bs = dd; bestR = r; best = m_CellTgtMol; best.Protein = null; best.Mol = null; best.Ligand = dp.Ligand; best.Data = dp; best.Instance = i; best.Frame = d.Frame;
                        best.SlabPos = lp; best.Id = i < dp.Ids.Length ? dp.Ids[i] : dp.Ligand;
                    }
                }
            }
            if (best != null) best.RingRadius = Mathf.Max(0.012f, bestR * 1.4f);
            if (hand >= 0) { m_CellStickDp[hand] = best != null ? best.Data : null; m_CellStickI[hand] = best != null ? best.Instance : -1; }
            return best ?? prot;
        }

        /// <summary>Point at something in the matrix and pull the trigger: a panel opens to the right of the box with the structure
        /// enlarged and turning, its name, role, real size and source. A protein also loads every heavy atom in place (its smoothed
        /// surface steps aside); the same protein again puts the surface back.</summary>
        public bool CellPickRay(Ray ray, float tol = CellMolCone) => CellPickTarget(CellTargetAt(ray, tol));
        /// <summary>The trigger: what the hover ring is on this frame (the same target, not a second search).</summary>
        bool CellPickTarget(CellTarget t)
        {
            if (t == null) return false;
            if (t.Protein != null) { CellSelect(t.Protein); return true; }
            if (t.Data != null && t.Data.Protein != null)
            {
                // A film read from data: the copy pointed at, as a pick (its atoms come from atoms/<key>.bin, the film's own or a pack's).
                var dp = t.Data;
                CellSelect(new CellularFilm.Pick { Key = dp.Protein, AtomsKey = dp.Protein, Pos = t.SlabPos, R = t.RingRadius, D = dp.D, D2 = dp.D2, Instance = t.Instance });
                return true;
            }
            CellShowLigand(t.Ligand, t.Mol);
            return true;
        }

        /// <summary>A small molecule's card: its name and role (the film's own words where it has them), real size, source and
        /// licence, and its full ball-and-stick structure enlarged and turning over the card.</summary>
        void CellShowLigand(string key, CellularFilm.Molecule mol)
        {
            CellClearSelection();
            var lg = m_Cell.Ligands[key]; float ex = m_Cell.LigandExtentNm(key);
            var (name, role) = m_Cell.LigandText(key);
            // The code on the card is the PDB code only when ligands.json's url is that very code's page: 6PL (pentose, from
            // PubChem), QH2 (ubiquinol, U10's coordinates), MAG (monoglyceride, built from DGA), PCAR (built from PLM + 152) are
            // not those PDB components (CCD 6PL, QH2 and MAG are other molecules; PCAR is none).
            string url = lg.Url ?? "", self = "rcsb.org/ligand/" + key;
            bool ccd = url.EndsWith(self, StringComparison.OrdinalIgnoreCase) || url.Length == 0 && !key.StartsWith("pc_", StringComparison.Ordinal);
            string from = !ccd && url.Contains("rcsb.org/ligand/") ? url.Substring(url.LastIndexOf('/') + 1) : null;
            int heavy = 0; foreach (var e in lg.El) if (e != "H") heavy++;
            string lic = lg.License != null && lg.License.Length > 0 ? lg.License : "CC0";
            m_CellInfo = $"<b><color=#5FD3C4>{name}</color></b>  -  small molecule ({(ccd ? "PDB ligand " + lg.Id : from != null ? "built from PDB ligand " + from : "PubChem 3D conformer")})\n" +
                         (role.Length > 0 ? role + "\n" : "") +
                         $"\n<b>Real size: {ex:0.00} nm across</b> ({heavy} heavy atoms), drawn 1:1 with the proteins, so it looks tiny next to an 8-12 nm enzyme. Enlarged above.\n" +
                         "\nReal 3D coordinates, ball-and-stick: " + (m_Cell.Data ? "carbon grey" : "carbon coloured by step") + ", oxygen red, nitrogen blue, phosphorus orange, sulfur yellow, any other element in its CPK colour (hydrogen white, iron orange-brown, sodium violet).\n" +
                         (ccd || from != null ? "Source: PDB Chemical Component Dictionary (ideal coordinates), " + lic : "Source: " + lic) + "\n<alpha=#99>point at empty space to close";
            if (!m_Cell.Data) m_Cell.SelectMolecule(mol);   // Krebs: this one is now drawn with its full structure, in place
            m_CellModel = m_Cell.Data ? m_Cell.FullMoleculeOf(key) : m_Cell.FullMolecule.TryGetValue(key, out var mesh) ? mesh : m_Cell.FullMoleculeOf(key);
            m_CellModelColour = Color.white; m_CellModelVertexColour = true; m_CellModelSize = 0.13f;
            m_CellSideKey = null;
            CellPickedLigand = key; CellPicks++;
        }
        /// <summary>The self-test: the last small molecule shown, and how many items the trigger has opened.</summary>
        public string CellPickedLigand { get; private set; }
        public int CellPicks { get; private set; }

        // The enlarged, turning structure over the card.
        Mesh m_CellModel; Color m_CellModelColour; bool m_CellModelVertexColour; float m_CellModelSize, m_CellModelSpin;
        MaterialPropertyBlock m_CellModelMpb;
        public bool CellModelShown => m_CellModel != null && m_CellInfo != null;
        // The small white ring on what a ray points at (with the soft tick and the light buzz when it changes).
        Vector3 m_CellHoverAt; float m_CellHoverR; int m_CellHoverFrame = -10;
        public int CellHoverTicks { get; private set; }
        /// <summary>The self-test: hover ticks heard (not muted) and buzzes sent, and the key of what the ray last pointed at.</summary>
        public int CellHoverSounds { get; private set; }
        public int CellHoverBuzzes { get; private set; }
        public string CellHoverWhat { get; private set; }
        /// <summary>The name shown beside the hover ring (the self-test reads it).</summary>
        public string CellHoverName { get; private set; }
        TextMeshPro m_CellHoverText; string m_CellHoverTextShown;

        public void CellSelect(CellularFilm.Pick pick)
        {
            if (m_CellSel != null && (m_CellSel.Pick == pick || m_CellSel.Pick.D == pick.D && m_CellSel.Pick.Instance == pick.Instance)) { CellClearSelection(); return; }
            CellClearSelection();
            m_CellSel = new CellSelection { Pick = pick }; CellPicks++;
            m_CellInfo = CellCard(pick, null); m_CellSideKey = null;
            m_CellModel = pick.D.Mesh; m_CellModelColour = pick.D.Color; m_CellModelVertexColour = false; m_CellModelSize = 0.16f;
            StartCoroutine(LoadCellAtoms(m_CellSel));
        }

        string CellCard(CellularFilm.Pick pick, CellSelection loaded)
        {
            m_Cell.Proteins.TryGetValue(pick.Key, out var p);
            var (name, role) = m_Cell.ProteinText(pick.Key);
            bool af = p != null && p.Pdb != null && p.Pdb.StartsWith("AF-", StringComparison.Ordinal);
            string head = $"<b><color=#5FD3C4>{name}</color></b>\n{(af ? "AlphaFold model" : "PDB")} {(p != null ? p.Pdb : "8H9S")} - {(p != null ? p.Organism : "Homo sapiens")}" +
                          (p != null && p.Method.Length > 0 ? $" - {p.Method}{(p.Resolution > 0 ? " " + p.Resolution.ToString("0.##") + " Å" : "")}" : "");
            if (role.Length > 0) head += "\n" + role;
            if (p != null && p.ExtentNm > 0) head += $"\n<b>Real size: about {p.ExtentNm:0.#} nm across</b>, drawn 1:1. Enlarged above.";
            if (loaded == null) return head + "\nloading all atoms ...";
            int n = (loaded.A != null ? loaded.A.N : 0) + (loaded.B != null ? loaded.B.N : 0);
            return head + $"\n\nShowing all <b>{n:N0}</b> heavy atoms at their measured positions (C grey, N blue, O red, S yellow, P orange)." +
                   "\n\nBefore: a smoothed surface computed from these atoms (Gaussian, sigma 2.4 Å, simplified to a few thousand triangles): the real shape, with less detail." +
                   (p != null ? "\n\n" + p.Title + "\n" + p.Citation : "") +
                   (af ? "\n\nSource: AlphaFold Protein Structure Database (EMBL-EBI), " + (p.License.Length > 0 ? p.License : "CC BY 4.0") : "\n\nSource: RCSB Protein Data Bank, " + (p != null && p.License.Length > 0 ? p.License : "CC0")) +
                   "\n<alpha=#99>point at it again to close";
        }

        IEnumerator LoadCellAtoms(CellSelection sel)
        {
            foreach (string key in new[] { sel.Pick.AtomsKey, sel.Pick.AtomsKey2 })
            {
                if (key == null) continue;
                if (!m_CellAtomCache.TryGetValue(key, out var atoms))
                {
                    // (--gzip: ".bin.gz", inflated here; on the Quest the APK holds it inflated as ".bin": CellFetch tries both)
                    string err = null; byte[] ab = null;
                    yield return CellFetch(CellRefPath(m_CellFilmId, "atoms/" + key + ".bin", CellShipFiles(m_CellFilmId)), (b, e) => { ab = b; err = e; });
                    if (err == null && ab != null) { try { atoms = CellBuildAtoms(key, ab); } catch (Exception e) { err = e.Message; } }
                    else err = err ?? "empty";
                    if (err != null) { Debug.LogWarning("[Cellular] atoms " + key + ": " + err); if (m_CellSel == sel) { m_CellInfo = CellCard(sel.Pick, null).Replace("loading all atoms ...", "its atom file could not be loaded (" + key + "): the smoothed surface stays"); m_CellSideKey = null; } yield break; }
                    m_CellAtomCache[key] = atoms;
                    yield return null;
                }
                if (m_CellSel != sel) yield break;
                if (key == sel.Pick.AtomsKey) sel.A = atoms; else sel.B = atoms;
            }
            if (m_CellSel != sel) yield break;
            sel.Pick.D.HiddenInstance = sel.Pick.Instance; if (sel.Pick.D2 != null) sel.Pick.D2.HiddenInstance = sel.Pick.Instance;
            m_CellInfo = CellCard(sel.Pick, sel); m_CellSideKey = null;
            Debug.Log($"[Cellular] atoms on demand: {sel.Pick.Key} {CellAtomCount} heavy atoms");
        }

        /// <summary>atoms/&lt;key&gt;.bin -> one quad per atom (centre in every corner, the corner in uv, the element's colour).</summary>
        static CellAtoms CellBuildAtoms(string key, byte[] b)
        {
            if (b.Length < 9 || b[0] != 'C' || b[1] != 'A' || b[2] != 'T' || b[3] != 'M') throw new System.IO.InvalidDataException("atoms " + key);
            int n = BitConverter.ToInt32(b, 4); bool ang = b[8] == 0; int o = 9, eo = 9 + n * 12;
            var v = new Vector3[n * 4]; var uv = new Vector2[n * 4]; var c = new Color32[n * 4]; var idx = new int[n * 6];
            var cols = new Color32[CellCpk.Length]; for (int i = 0; i < cols.Length; i++) cols[i] = CellularFilm.Hex(CellCpk[i]);
            Vector3 mn = Vector3.one * float.MaxValue, mx = -mn;
            for (int i = 0; i < n; i++, o += 12)
            {
                var p = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
                mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
                var col = cols[Mathf.Min(b[eo + i], cols.Length - 1)]; int k = i * 4;
                v[k] = v[k + 1] = v[k + 2] = v[k + 3] = p;
                uv[k] = new Vector2(-1, -1); uv[k + 1] = new Vector2(1, -1); uv[k + 2] = new Vector2(1, 1); uv[k + 3] = new Vector2(-1, 1);
                c[k] = c[k + 1] = c[k + 2] = c[k + 3] = col;
                int q = i * 6; idx[q] = k; idx[q + 1] = k + 1; idx[q + 2] = k + 2; idx[q + 3] = k; idx[q + 4] = k + 2; idx[q + 5] = k + 3;
            }
            var m = new Mesh { name = "Cellular atoms " + key, indexFormat = n * 4 > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.vertices = v; m.uv = uv; m.colors32 = c; m.triangles = idx; m.bounds = new Bounds((mn + mx) * 0.5f, mx - mn);
            return new CellAtoms { Mesh = m, Angstrom = ang, N = n };
        }

        MaterialPropertyBlock m_CellAtomMpb;
        void CellDrawAtoms()
        {
            if (m_CellSel == null || m_CellSel.A == null || (m_GpHide & GpHAll) != 0) return;
            if (m_CellAtomMpb == null) m_CellAtomMpb = new MaterialPropertyBlock();
            var bounds = new Bounds(m_CellBoxPos, Vector3.one * 2f);
            void One(CellAtoms a, CellularFilm.Draw d)
            {
                if (a == null || d == null) return;
                m_CellAtomMpb.SetMatrix(CellMId, m_CellLevelM[d.Frame]);   // (Krebs: FrameMito = SimFrame; a film read from data: the draw's own)
                m_CellAtomMpb.SetFloat("_Radius", a.Angstrom ? 1.6f : 0.16f);   // an atom drawn 0.32 nm across
                m_CellAtomMpb.SetFloat("_NoClip", 0f);
                m_CellOne[0] = d.Local[m_CellSel.Pick.Instance];
                CellSubmit(new RenderParams(m_CellAtomMat) { matProps = m_CellAtomMpb, worldBounds = bounds, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, a.Mesh, m_CellOne, 1);
                CellDrawCalls++; CellTriangles += a.N * 2;
                m_CellOne[0] = Matrix4x4.identity;
            }
            One(m_CellSel.A, m_CellSel.Pick.D); One(m_CellSel.B, m_CellSel.Pick.D2);
        }

        // ---- the CELLULAR tab of the hand menu ----------------------------------------------------------------------------
        // Owner, on 0.3.0-alpha1: "reuse the existing Anatomy Cube hand / wrist menu exactly ... add the cellular entries into
        // it". So this tab is built like HOW IT WORKS and DEVICES, with the menu's own controls and nothing of its own: the
        // films as the same three-across buttons, the same timeline, the same previous / play / next / STOP / mute row with
        // the same speed slider, then rows of the menu's toggles and choices. Same anchor, tilt, open / close and style,
        // because it IS the same menu (AnatomyCubeHandMenu / AnatomyCubeHandTabs).

        static readonly List<float> s_CellRateMarks = new List<float> { 0f, 1f / 6f, 2f / 6f, 3f / 6f, 4f / 6f, 5f / 6f, 1f };
        bool m_CellChaptersBuilt; float m_CellSliderY; readonly List<Renderer> m_CellChapterMarks = new List<Renderer>();
        TextMeshPro m_CellTimeLabel;
        AnatomyCubeMenu.Button m_CellTimeline;

        void CellJumpSection(int direction)
        {
            if (m_Cell == null || m_Cell.Segs.Length == 0) return;
            int current = m_Cell.SegAt(CellTime), chapter = 0, previous = 0;
            for (int i = 1; i < m_Cell.Segs.Length; i++)
            {
                if (m_Cell.ChapterSegs.Length > 0 && Array.IndexOf(m_Cell.ChapterSegs, m_Cell.Segs[i].Id) < 0) continue;
                if (i > current)
                {
                    if (direction > 0) CellSeek(m_Cell.Segs[i].Start);
                    break;
                }
                previous = chapter;
                chapter = i;
            }
            if (direction < 0) CellSeek(m_Cell.Segs[previous].Start);
        }
        /// <summary>The time readout on the hand menu's player, as last drawn (empty: not built or no film).</summary>
        public string CellTimeLabelShown => m_CellTimeLabel != null ? m_CellTimeLabel.text : "";
        /// <summary>The line over the view, as last drawn.</summary>
        public string CellTopLineShown => m_CellTopText != null ? m_CellTopText.text : "";

        string CellStatusLine()
        {
            if (!CellularActive || m_Cell == null) return ModuleLine() ?? AddonPointerLine() ?? "Pick a film: it plays in a 60 cm view region in your room.";   // (INSTALL ADD-ON: its progress and result here; while films are locked, where to install them)
            int si = m_Cell.SegAt(CellTime);
            return $"sentence {si + 1} of {m_Cell.Segs.Length}   |   {m_Cell.InfoAt(m_CellSD).Name}   |   {(CellGuided ? "GUIDED" : "EXPLORE")}" + (m_CellZoom != 1.0 ? $"   |   zoom x{1.0 / m_CellZoom:0.#}" : "");
        }

        /// <summary>The taller marks of the timeline: one per chapter (the sentence marks are the slider's own). Made once the
        /// film's timeline is known.</summary>
        void BuildCellChapterMarks()
        {
            if (m_CellChaptersBuilt || m_Cell == null || m_HandMenu == null) return;
            m_CellChaptersBuilt = true; int saved = m_HandMenu.AddPage; m_HandMenu.AddPage = HandCellular; float w = HandW - 0.04f;
            foreach (string id in m_Cell.ChapterSegs)
                foreach (var sg in m_Cell.Segs)
                    if (sg.Id == id) m_CellChapterMarks.Add(m_HandMenu.Quad("Cellular chapter mark", new Vector3(-w / 2f + w * sg.Start / m_Cell.Total, m_CellSliderY, -0.0058f), new Vector2(0.0014f, 0.014f), new Color(1f, 1f, 1f, 0.8f)));
            m_HandMenu.AddPage = saved; m_HandMenu.SetPage(m_HandMenu.CurrentPage);
        }

        // ---- the film chooser (0.2.55; owner standard 16 Nov, points 7 and 8) ------------------------------------------------
        // The films of the CELLULAR tab are finished, narrated journeys from the whole person to the molecules. They are browsed
        // as the staged catalogue (cellular/catalogue.json, a copy of the data team's films-catalogue.json) arranges them -
        // system > category - filtered to the app's own LISTED ids (CellListed), so a category with no listed film never
        // appears. A first row of category chips (a 3D icon over a plain word), a row with RECENT, FAVOURITES and FAVOURITE (for
        // the film that is playing), a line saying where you are, then the chosen category's films as large picture tiles: at
        // most three at a time (a category with more gets MORE), so the page never grows the panel. With ten films there is no
        // search box: every film is two presses away.

        /// <summary>A film as the chooser shows it (from the staged catalogue).</summary>
        public sealed class CellFilmEntry { public string Id, Short, One, Title, Line, Path, Reactome, Category; public float Seconds; }
        /// <summary>A chip of the chooser: a branch of the catalogue's browse tree holding at least one listed film.</summary>
        public sealed class CellCategory { public string Id, Label, About, Icon, System; public readonly List<string> Films = new List<string>(); }
        sealed class CellSlot { public AnatomyCubeMenu.Button B; public Renderer Pic; public Material PicMat; public TextMeshPro Title, Line; public string Id, TitleText = "", LineText = ""; public float X = float.NaN; public int Look = -1, Stamp = -1; public bool Fav, Locked; }

        public const int CellChipRecent = -1, CellChipFavourites = -2, CellTileSlots = 3, CellRecentShown = 3;
        const float CellBarH = 0.032f;   // 0.2.63: the GET ADD-ON bar at the top of the CELLULAR page
        float m_CellBarY;
        const float CellChipH = 0.05f, CellTileH = 0.14f, CellTilePic = 0.088f, CellTileTitle = 0.0088f, CellTileTitleMin = 7.8f;
        readonly Dictionary<string, CellFilmEntry> m_CellEntries = new Dictionary<string, CellFilmEntry>();
        readonly List<CellCategory> m_CellCats = new List<CellCategory>();
        readonly List<string> m_CellCatsHidden = new List<string>();          // catalogue categories with no listed film (not shown)
        readonly Dictionary<string, int> m_CellBrowseSeen = new Dictionary<string, int>();   // listed id -> times in the browse tree
        readonly CellSlot[] m_CellSlots = new CellSlot[CellTileSlots];
        readonly List<AnatomyCubeMenu.Button> m_CellChipButtons = new List<AnatomyCubeMenu.Button>();
        readonly List<string> m_CellChipList = new List<string>(), m_CellPageList = new List<string>();
        readonly Dictionary<string, Texture2D> m_CellTileTex = new Dictionary<string, Texture2D>();   // null: looked, no picture
        AnatomyCubeMenu.Button m_CellMore, m_CellAddonFile; TextMeshPro m_CellChooserText, m_CellHeading;   // m_CellAddonFile: ADD-ON FROM FILE (AnatomyCubeModulePick)
        float m_CellChipY, m_CellTileY, m_CellInfoY; bool m_CellChipsBuilt, m_CellCatalogueDone; int m_CellListVer, m_CellLineKey = int.MinValue; string m_CellChooserLine = "";
        /// <summary>The staged catalogue was read (false: not yet, or it failed and every listed film is under one chip).</summary>
        public bool CellCatalogueLoaded { get; private set; }
        public string CellCatalogueNote { get; private set; } = "";
        public IReadOnlyList<CellCategory> CellCategories => m_CellCats;
        /// <summary>The chooser's selection: a category index, CellChipRecent or CellChipFavourites; and its page of tiles.</summary>
        public int CellChip { get; private set; }
        public int CellChipPage { get; private set; }

        /// <summary>A chip pressed: its films. The chip that is already chosen turns to its next page when it has more than fit.</summary>
        public void CellSelectChip(int chip)
        {
            if (chip == CellChip) { CellNextPage(); return; }
            CellChip = chip; CellChipPage = 0; m_CellListVer++;
        }
        public void CellNextPage() { int p = CellChipPages(); CellChipPage = p > 1 ? (CellChipPage + 1) % p : 0; m_CellListVer++; }
        public int CellChipPages() => Mathf.Max(1, (CellChipFilms(CellChip).Count + CellTileSlots - 1) / CellTileSlots);

        /// <summary>The films under a chip, listed ones only (RECENT: the last three opened, newest first; FAVOURITES: in the
        /// order they were marked). The list is reused: copy it to keep it.</summary>
        public List<string> CellChipFilms(int chip)
        {
            m_CellChipList.Clear();
            if (chip >= 0) { if (chip < m_CellCats.Count) m_CellChipList.AddRange(m_CellCats[chip].Films); return m_CellChipList; }
            var src = chip == CellChipRecent ? (m_CellRecent ?? (m_CellRecent = CellIds("cell.recent"))) : (m_CellFav ?? (m_CellFav = CellIds("cell.fav")));
            foreach (var id in src)
            {
                if (!CellIsListed(id) || m_CellChipList.Contains(id)) continue;
                m_CellChipList.Add(id);
                if (chip == CellChipRecent && m_CellChipList.Count >= CellRecentShown) break;
            }
            return m_CellChipList;
        }

        /// <summary>The tiles of the chosen chip's page (at most CellTileSlots).</summary>
        List<string> CellPageFilms()
        {
            var all = CellChipFilms(CellChip); m_CellPageList.Clear();
            int pages = Mathf.Max(1, (all.Count + CellTileSlots - 1) / CellTileSlots);
            if (CellChipPage >= pages) CellChipPage = 0;
            for (int i = CellChipPage * CellTileSlots; i < all.Count && m_CellPageList.Count < CellTileSlots; i++) m_CellPageList.Add(all[i]);
            return m_CellPageList;
        }

        static string CellPlural(int n, string one) => n + " " + one + (n == 1 ? "" : "s");

        /// <summary>The line under the chips: where you are, in words.</summary>
        string CellChooserLine()
        {
            int n = CellChipFilms(CellChip).Count, pages = Mathf.Max(1, (n + CellTileSlots - 1) / CellTileSlots);
            int key = ((CellChip * 31 + CellChipPage) * 31 + n) * 31 + m_CellListVer + (m_CellCatalogueDone ? 7 : 0) * 1000003;
            if (key == m_CellLineKey) return m_CellChooserLine;
            m_CellLineKey = key;
            string page = pages > 1 ? $"  -  page {CellChipPage + 1} of {pages}" : "";
            if (!m_CellCatalogueDone) m_CellChooserLine = "reading the list of films ...";
            else if (CellChip == CellChipRecent)
                m_CellChooserLine = n == 0 ? "<b>RECENT</b>   none yet: choose a film under a category above" : $"<b>RECENT</b>   the last {CellPlural(n, "film")} you opened, newest first";
            else if (CellChip == CellChipFavourites)
                m_CellChooserLine = n == 0 ? "<b>FAVOURITES</b>   none yet: play a film and press FAVOURITE" : $"<b>FAVOURITES</b>   {CellPlural(n, "film")} you marked (gold titles){page}";
            else if (CellChip < m_CellCats.Count)
            {
                var c = m_CellCats[CellChip];
                m_CellChooserLine = (c.System.Length > 0 ? c.System.ToUpperInvariant() + "  >  " : "") + $"<b>{c.Label}</b>   {c.About}   ({CellPlural(n, "film")}){page}";
            }
            else m_CellChooserLine = "";
            return m_CellChooserLine;
        }

        string CellFilmShort(string id) => m_CellEntries.TryGetValue(id, out var e) ? e.Short : id.Replace('-', ' ').ToUpperInvariant();
        string CellFilmTip(string id)
        {
            if (CellLocked(id)) return "ADD-ON: " + CellLockedText(id);
            if (!m_CellEntries.TryGetValue(id, out var e)) return CellFilmShort(id) + ": a narrated film. Press again to stop.";
            return $"{e.Short}: {e.Title}. {e.Line}." + (e.Path.Length > 0 ? $" {e.Path}" + (e.Reactome.Length > 0 ? $" (Reactome {e.Reactome})." : ".") : "")
                 + (e.Seconds > 0f ? $" {Mathf.RoundToInt(e.Seconds / 60f)} min, narrated." : " Narrated.") + " Press again to stop.";
        }

        /// <summary>Reads the staged catalogue and makes the chips (once). Without it, every listed film goes under one chip.</summary>
        IEnumerator LoadCellCatalogue()
        {
            yield return CellReadApkFilms();   // ADD-ON MODULES: which films are locked, before the tiles first show
            string text = null, err = null;
            using (var req = UnityWebRequest.Get(Uri("cellular/catalogue.json")))
            {
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success) text = req.downloadHandler.text; else err = req.error;
            }
            try { if (text != null) CellReadCatalogue(CellJson.Parse(text)); }
            catch (Exception e) { err = e.Message; m_CellCats.Clear(); m_CellEntries.Clear(); }
            CellCatalogueLoaded = err == null && m_CellCats.Count > 0;
            if (!CellCatalogueLoaded)
            {
                // Never an empty tab: the listed films under one chip, by their ids.
                Debug.LogWarning("[Cellular] catalogue.json: " + (err ?? "no listed film in it") + "; the chooser lists the films under one chip");
                CellCatalogueNote = "catalogue not read (" + (err ?? "no listed film in it") + ")";
                m_CellCats.Clear();
                var all = new CellCategory { Id = "all", Label = "FILMS", About = "every narrated film", Icon = "cell-other", System = "" };
                foreach (var id in CellListed) { all.Films.Add(id); if (!m_CellEntries.ContainsKey(id)) m_CellEntries[id] = CellBareEntry(id); m_CellEntries[id].Category = all.Id; }
                m_CellCats.Add(all);
            }
            // The chip of the film opened last, else the first.
            CellChip = 0; var recent = m_CellRecent ?? (m_CellRecent = CellIds("cell.recent"));
            foreach (var id in recent) if (CellIsListed(id) && m_CellEntries.TryGetValue(id, out var e)) { int k = m_CellCats.FindIndex(c => c.Id == e.Category); if (k >= 0) { CellChip = k; break; } }
            CellChipPage = 0; m_CellListVer++; m_CellCatalogueDone = true;
            foreach (var id in CellListed) if (!m_CellTileTex.ContainsKey(id)) StartCoroutine(LoadCellTile(id));
            BuildCellChips();
        }

        static CellFilmEntry CellBareEntry(string id) =>
            new CellFilmEntry { Id = id, Short = id.Replace('-', ' ').ToUpperInvariant(), One = "", Title = id.Replace('-', ' '), Line = "", Path = "", Reactome = "", Category = "" };

        void CellReadCatalogue(object j)
        {
            m_CellEntries.Clear(); m_CellCats.Clear(); m_CellCatsHidden.Clear(); m_CellBrowseSeen.Clear();
            foreach (var fo in CellJson.Get(j, "films") as List<object> ?? new List<object>())
            {
                string id = CellJson.Str(CellJson.Get(fo, "id")); if (!CellIsListed(id)) continue;
                var path = new List<string>(); foreach (var p in CellJson.Get(fo, "path") as List<object> ?? new List<object>()) path.Add(CellJson.Str(p));
                string title = CellJson.Str(CellJson.Get(fo, "title")), sh = CellJson.Str(CellJson.Get(fo, "short"));
                m_CellEntries[id] = new CellFilmEntry
                {
                    Id = id, Title = AnatomyLibrary.Ascii(title, 120), Line = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(fo, "line")), 200),
                    Short = AnatomyLibrary.Ascii(sh.Length > 0 ? sh : title.ToUpperInvariant(), 24), One = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(fo, "one")), 40),
                    Path = AnatomyLibrary.Ascii(string.Join(" > ", path), 200), Reactome = CellJson.Str(CellJson.Get(fo, "reactome")), Seconds = CellJson.F(CellJson.Get(fo, "durationS")), Category = ""
                };
            }
            foreach (var id in CellListed) if (!m_CellEntries.ContainsKey(id)) m_CellEntries[id] = CellBareEntry(id);
            // The lay names, icons and order of the chips.
            var lay = new List<(string id, string label, string icon, string about)>();
            foreach (var co in CellJson.Get(j, "categories") as List<object> ?? new List<object>())
                lay.Add((CellJson.Str(CellJson.Get(co, "id")), CellJson.Str(CellJson.Get(co, "label")), CellJson.Str(CellJson.Get(co, "icon")), CellJson.Str(CellJson.Get(co, "about"))));
            var found = new List<CellCategory>(); var systems = new HashSet<CellCategory>();   // (a system's own-films bucket: not a category when empty)
            void Collect(object node, CellCategory into)
            {
                // the sub-branches first (glycolysis before the pentose phosphate pathway, which hangs off the category itself)
                if (CellJson.Get(node, "children") is Dictionary<string, object> ch) foreach (var kv in ch) Collect(kv.Value, into);
                foreach (var f in CellJson.Get(node, "films") as List<object> ?? new List<object>())
                {
                    string id = CellJson.Str(f); if (!CellIsListed(id)) continue;
                    m_CellBrowseSeen[id] = (m_CellBrowseSeen.TryGetValue(id, out int s) ? s : 0) + 1;
                    if (m_CellEntries[id].Category.Length == 0) { m_CellEntries[id].Category = into.Id; into.Films.Add(id); }   // (twice in the tree: shown once, under the first)
                }
            }
            CellCategory Make(string id, string name, string system)
            {
                int k = lay.FindIndex(l => l.id == id);
                return new CellCategory { Id = id, System = system, Label = k >= 0 ? lay[k].label : AnatomyLibrary.Ascii(name, 12).ToUpperInvariant(), Icon = k >= 0 && lay[k].icon.Length > 0 ? lay[k].icon : "cell-other",
                                          About = k >= 0 ? lay[k].about : AnatomyLibrary.Ascii(name, 60) };
            }
            if (CellJson.Get(j, "browse") is Dictionary<string, object> browse)
                foreach (var top in browse)
                {
                    string sys = AnatomyLibrary.Ascii(CellJson.Str(CellJson.Get(top.Value, "name")), 40);
                    // system > category: the system's own films (if any) are a category of their own; then one per child
                    var own = Make(top.Key, sys, top.Key == "_root" ? "" : sys);
                    if (top.Key == "_root") { Collect(top.Value, own); found.Add(own); continue; }   // (films outside Reactome: one category)
                    foreach (var f in CellJson.Get(top.Value, "films") as List<object> ?? new List<object>())
                    {
                        string id = CellJson.Str(f); if (!CellIsListed(id)) continue;
                        m_CellBrowseSeen[id] = (m_CellBrowseSeen.TryGetValue(id, out int s) ? s : 0) + 1;
                        if (m_CellEntries[id].Category.Length == 0) { m_CellEntries[id].Category = own.Id; own.Films.Add(id); }
                    }
                    found.Add(own); systems.Add(own);
                    if (CellJson.Get(top.Value, "children") is Dictionary<string, object> cats)
                        foreach (var kv in cats) { var c = Make(kv.Key, CellJson.Str(CellJson.Get(kv.Value, "name")), sys); Collect(kv.Value, c); found.Add(c); }
                }
            // A listed film the tree does not hold still has a place.
            var rest = new CellCategory { Id = "_unsorted", Label = "OTHER", About = "films not yet sorted into a category", Icon = "cell-other", System = "" };
            foreach (var id in CellListed) if (m_CellEntries[id].Category.Length == 0) { m_CellEntries[id].Category = rest.Id; rest.Films.Add(id); }
            found.Add(rest);
            // Shown: the categories holding a listed film. Hidden (and counted): the catalogue's other categories.
            foreach (var c in found) if (c.Films.Count > 0) m_CellCats.Add(c); else if (c != rest && !systems.Contains(c)) m_CellCatsHidden.Add(c.Label);
            m_CellCats.Sort((a, b) => Order(a).CompareTo(Order(b)));
            int Order(CellCategory c) { int k = lay.FindIndex(l => l.id == c.Id); return k >= 0 ? k : lay.Count + found.IndexOf(c); }
            int twice = 0; foreach (var kv in m_CellBrowseSeen) if (kv.Value > 1) twice++;
            CellCatalogueNote = $"{m_CellCats.Count} categories with listed films, {m_CellCatsHidden.Count} without (hidden)" + (twice > 0 ? $", {twice} listed films in more than one branch (shown once)" : "") + (rest.Films.Count > 0 ? $", {rest.Films.Count} not in the tree (under OTHER)" : "");
            try { CellMapReadCatalogue(j); } catch (Exception e) { Debug.LogWarning("[Cellular] body map sites: " + e.Message); }   // BODY MAP: each listed film's site (AnatomyCubeCellularMap)
        }

        /// <summary>The category chips, once the catalogue is read: a 3D icon over a plain word, as wide as the row allows.</summary>
        void BuildCellChips()
        {
            if (m_HandMenu == null || m_CellChipsBuilt || m_CellCats.Count == 0) return;
            m_CellChipsBuilt = true;
            int saved = m_HandMenu.AddPage; m_HandMenu.AddPage = HandCellular;
            int n = m_CellCats.Count; float pitch = Mathf.Min(0.08f, (HandW - 0.02f) / n), w = pitch - 0.004f;
            for (int i = 0; i < n; i++)
            {
                int k = i; var c = m_CellCats[i]; float x = (i - (n - 1) * 0.5f) * pitch;
                var b = m_HandMenu.Add(c.Label, x, m_CellChipY, w, () => CellSelectChip(k), () => CellChip == k, null, CellChipH, AnatomyCubeMenu.Kind.Choice);
                b.NoGhost = true;   // it opens a list (not a switch): its word and icon stay bright; the chosen one is filled
                if (b.Label != null)
                {
                    b.Label.transform.localPosition = new Vector3(x, m_CellChipY - CellChipH * 0.28f, -0.006f);
                    b.Label.rectTransform.sizeDelta = new Vector2((w - 0.005f) * 100f, 1.6f); b.Label.fontSizeMax = 9.5f;
                }
                m_HandMenu.ButtonIcon(b, c.Icon, new Vector3(x, m_CellChipY + CellChipH * 0.17f, -0.009f), 0.027f);
                b.Tip = $"{c.Label}: {c.About} - {CellPlural(c.Films.Count, "narrated film")}" + (c.System.Length > 0 ? $" ({c.System})." : ".") + " Press again for more when they do not all fit.";
                m_CellChipButtons.Add(b);
            }
            if (m_CellHeading != null) m_CellHeading.text = $"CELLULAR  -  {CellPlural(CellListed.Length, "narrated film")}";
            m_HandMenu.BakeIcons(HandCellular);
            m_HandMenu.AddPage = saved; m_HandMenu.SetPage(m_HandMenu.CurrentPage);
        }

        /// <summary>Every frame (UpdateHandMenu): the tiles show the chosen page's films, centred, each with its picture or, while
        /// it has none, its title alone; unused tiles and MORE are not there at all (not drawn, never hit).</summary>
        void CellChooserUpdate()
        {
            if (m_HandMenu == null || m_CellSlots[0] == null || m_HandMenu.CurrentPage != HandCellular || !m_HandMenu.isActiveAndEnabled) return;
            var ids = CellPageFilms(); int n = ids.Count;
            float pitch = (HandW - 0.02f) / CellTileSlots, tw = pitch - 0.004f;
            for (int i = 0; i < CellTileSlots; i++)
            {
                var s = m_CellSlots[i]; string id = i < n ? ids[i] : null; bool on = id != null;
                if (s.Locked && ModuleBusy && id == s.Id) s.B.Tip = CellFilmTip(id);   // (the tip follows an unpack in progress)
                if (id != s.Id || s.Stamp != ModuleStamp)   // (ADD-ON MODULES: a mount changes what a tile says)
                {
                    s.Id = id; s.Look = -1; s.Stamp = ModuleStamp; s.Locked = on && CellLocked(id);
                    s.B.Tip = on ? CellFilmTip(id) : "A film of the chosen category appears here.";
                    s.LineText = !on ? "" : s.Locked ? "<color=#C9B07A>ADD-ON  -  not installed</color>" : m_CellEntries.TryGetValue(id, out var e) ? e.One : "";
                    if (on && !m_CellTileTex.ContainsKey(id)) StartCoroutine(LoadCellTile(id));
                }
                bool fav = on && CellIsFavourite(id);
                // A locked film: its title greyed (it stays in the list; pressing it says which add-on holds it).
                if (s.Look < 0 || fav != s.Fav) { s.Fav = fav; s.TitleText = !on ? "" : s.Locked ? "<color=#8C969E><b>" + CellFilmShort(id) + "</b></color>" : (fav ? "<color=#FFE066><b>" : "<b>") + CellFilmShort(id) + (fav ? "</b></color>" : "</b>"); }
                s.B.Hidden = !on;
                if (s.B.Chip.gameObject.activeSelf != on) s.B.Chip.gameObject.SetActive(on);
                if (s.B.Label != null && s.B.Label.gameObject.activeSelf != on) s.B.Label.gameObject.SetActive(on);
                Texture2D tex = null; if (on) m_CellTileTex.TryGetValue(id, out tex);
                bool pic = tex != null; int look = pic ? 1 : 0;
                float x = on ? (i - (n - 1) * 0.5f) * pitch : s.X;
                if (on && (look != s.Look || !Mathf.Approximately(x, s.X)))
                {
                    s.Look = look; s.X = x; float yy = m_CellTileY;
                    s.B.Rect = new Rect(x - tw / 2f, yy - CellTileH / 2f, tw, CellTileH);
                    s.B.Chip.transform.localPosition = new Vector3(x, yy, s.B.Chip.transform.localPosition.z);
                    if (s.B.Label != null) s.B.Label.transform.localPosition = new Vector3(x, yy, s.B.Label.transform.localPosition.z);
                    s.Pic.transform.localPosition = new Vector3(x, yy + 0.021f, -0.0052f);
                    // With its picture: the title and line under it. Without one yet: the title and line in the middle of the tile.
                    s.Title.transform.localPosition = new Vector3(x, yy + (pic ? -0.036f : 0.008f), -0.006f);
                    s.Line.transform.localPosition = new Vector3(x, yy + (pic ? -0.053f : -0.012f), -0.006f);
                    if (pic) { s.PicMat.mainTexture = tex; s.PicMat.color = Color.white; }
                }
                if (s.Pic.enabled != (on && pic)) s.Pic.enabled = on && pic;
            }
            // MORE: only when the chip has more films than the tiles; the line beside it makes room for it.
            bool more = CellChipPages() > 1;
            m_CellMore.Hidden = !more;
            if (m_CellMore.Chip.gameObject.activeSelf != more) m_CellMore.Chip.gameObject.SetActive(more);
            if (m_CellMore.Label != null && m_CellMore.Label.gameObject.activeSelf != more) m_CellMore.Label.gameObject.SetActive(more);
            // GET ADD-ON (0.2.63: the bar at the top): only while a listed film is locked (or a pick / purchase / download runs);
            // the heading takes the row otherwise.
            m_CellAddonTargetFilm = null;
            foreach (string id in ids) if (CellLocked(id)) { m_CellAddonTargetFilm = id; break; }
            bool bar = !IncludedFilmsBuild && m_CellAddonTargetFilm != null;
            if (m_CellAddonFile != null)
            {
                m_CellAddonFile.Hidden = !bar;
                if (m_CellAddonFile.Chip.gameObject.activeSelf != bar) m_CellAddonFile.Chip.gameObject.SetActive(bar);
                if (m_CellAddonFile.Label != null && m_CellAddonFile.Label.gameObject.activeSelf != bar) m_CellAddonFile.Label.gameObject.SetActive(bar);
            }
            if (m_CellHeading != null && m_CellHeading.gameObject.activeSelf == bar) m_CellHeading.gameObject.SetActive(!bar);
            const bool addon = false;   // (the chooser line no longer makes room for a button at its left)
            float left = addon ? -0.064f : -(HandW - 0.03f) * 0.5f, right = more ? 0.09f : (addon ? 0.155f : (HandW - 0.03f) * 0.5f);
            if (more && !addon) left = -0.16f;
            float lx = (left + right) * 0.5f, lw = right - left;
            if (!Mathf.Approximately(m_CellChooserText.transform.localPosition.x, lx))
            { m_CellChooserText.transform.localPosition = new Vector3(lx, m_CellInfoY, -0.006f); m_CellChooserText.rectTransform.sizeDelta = new Vector2(lw * 100f, m_CellChooserText.rectTransform.sizeDelta.y); }
        }

        static List<string> CellIds(string key)
        {
            var r = new List<string>();
            try { foreach (var x in PlayerPrefs.GetString(key, "").Split(',')) if (x.Length > 0) r.Add(x); } catch (Exception) { }
            return r;
        }
        static void CellSaveIds(string key, List<string> ids) { try { PlayerPrefs.SetString(key, string.Join(",", ids)); PlayerPrefs.Save(); } catch (Exception) { } }
        List<string> m_CellFav, m_CellRecent;
        public bool CellIsFavourite(string id) => id != null && (m_CellFav ?? (m_CellFav = CellIds("cell.fav"))).Contains(id);
        public void CellToggleFavourite(string id)
        {
            if (id == null) return;
            if (!CellIsFavourite(id)) m_CellFav.Add(id); else m_CellFav.Remove(id);
            CellSaveIds("cell.fav", m_CellFav); m_CellListVer++;
        }
        /// <summary>A film tile was pressed: that film plays (the one that is playing stops). It goes to the front of RECENT.</summary>
        string m_CellAddonTargetFilm;

        public void CellChoose(string id)
        {
            if (CellularActive && m_CellFilmId == id) { StopCellular(); return; }
            if (CellLocked(id)) { CellLockedPress(id); return; }   // ADD-ON MODULES: its add-on is not installed: said, nothing loads
            if (m_CellRecent == null) m_CellRecent = CellIds("cell.recent");
            m_CellRecent.Remove(id); m_CellRecent.Insert(0, id);
            if (m_CellRecent.Count > 20) m_CellRecent.RemoveRange(20, m_CellRecent.Count - 20);
            CellSaveIds("cell.recent", m_CellRecent); m_CellListVer++;
            OpenCellFilm(id);
        }
        /// <summary>Load the catalogue artwork shared by the hand chooser and body map, including locked films.</summary>
        IEnumerator LoadCellTile(string id)
        {
            if (m_CellTileTex.ContainsKey(id)) yield break;
            m_CellTileTex[id] = null;
            using (var req = UnityWebRequestTexture.GetTexture(Uri("cellular/previews/" + id + ".jpg"), true))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) yield break;
                var tex = DownloadHandlerTexture.GetContent(req);
                if (tex == null || tex.width < 8) yield break;
                tex.name = "Cellular tile " + id; tex.wrapMode = TextureWrapMode.Clamp;
                m_CellTileTex[id] = tex;
            }
        }

        void BuildHandCellular(float top)
        {
            var R = AnatomyCubeMenu.Kind.Round; var Tg = AnatomyCubeMenu.Kind.Toggle; var K = AnatomyCubeMenu.Kind.Choice;
            int saved = m_HandMenu.AddPage; m_HandMenu.AddPage = HandCellular; float y = top;
            void Do(Action a) { if (CellularActive) a(); else Notify("choose a film first", true); }
            // 0.2.63 (owner on 0.2.62: "at each place you could just have a button to get add-on"): the top row is the GET ADD-ON bar
            // while any listed film is locked (it replaces the heading; gone once the add-on is in), the heading otherwise. The same
            // single action as every add-on button (AddonInstallPressed). It is the old INSTALL ADD-ON button of the chooser row, made
            // a full-width bar at the top (m_CellAddonFile: the same object the module self-test presses).
            m_CellBarY = y - CellBarH * 0.5f + 0.004f;
            if (IncludedFilmsBuild) m_CellHeading = m_HandMenu.Heading("CELLULAR", m_CellBarY, 0f, HandW - 0.03f);
            if (!IncludedFilmsBuild)
            {
                float buttonWidth = (HandW - 0.036f) * 0.5f;
                float offset = (buttonWidth + 0.006f) * 0.5f;
                float getX = AddonStoreMode ? 0f : -offset;
                float getWidth = AddonStoreMode ? HandW - 0.03f : buttonWidth;
                m_CellHeading = m_HandMenu.Heading("CELLULAR", m_CellBarY, getX, getWidth);
                m_CellAddonFile = m_HandMenu.Add(AddonInstallLabel, getX, m_CellBarY, getWidth, () => AddonGetFor(m_CellAddonTargetFilm),
                    () => ModulePicking || IapBusy, () => AddonLabelFor(m_CellAddonTargetFilm), CellBarH, AnatomyCubeMenu.Kind.Action);
                m_CellAddonFile.NoGhost = true;
                m_CellAddonFile.Tint = new Color(.55f, .42f, .12f);
                if (!AddonStoreMode) AddBrowseButton(m_HandMenu, offset, m_CellBarY, buttonWidth, CellBarH);
                if (m_CellAddonFile.Label != null) m_CellAddonFile.Label.fontSizeMax = 11f;
            }
            y -= CellBarH + 0.002f;
            // The film chooser (0.2.55; see "the film chooser" above). Only finished, narrated films are listed (owner, 16 Nov); the
            // raw pathway library (Scripts/Mech) is kept in the app but has no button.
            // Row 1: the categories - tall chips, a 3D icon over a word - made when the catalogue has been read (BuildCellChips).
            m_CellChipY = y - CellChipH * 0.5f; y -= CellChipH + 0.004f;
            // Row 2: RECENT and FAVOURITES (chips), and FAVOURITE for the film that is playing.
            const float rb = 0.032f; y -= rb * 0.5f;
            var recentChip = m_HandMenu.Add("RECENT", -0.112f, y, 0.092f, () => CellSelectChip(CellChipRecent), () => CellChip == CellChipRecent, null, rb, K, "cell-recent");
            recentChip.NoGhost = true; T(recentChip, "RECENT: the last three films you opened, newest first.");
            var favChip = m_HandMenu.Add("FAVOURITES", -0.005f, y, 0.114f, () => CellSelectChip(CellChipFavourites), () => CellChip == CellChipFavourites, null, rb, K, "cell-star");
            favChip.NoGhost = true; T(favChip, "FAVOURITES: the films you marked with FAVOURITE (their titles are gold). Press again for more when they do not all fit.");
            m_HandMenu.Quad("Cellular chooser divider", new Vector3(0.0565f, y, -0.0062f), new Vector2(0.0016f, 0.024f), new Color(1f, 1f, 1f, 0.35f));
            T(m_HandMenu.Add("FAVOURITE", 0.11f, y, 0.096f, () => Do(() => { CellToggleFavourite(m_CellFilmId); }), () => CellularActive && CellIsFavourite(m_CellFilmId), null, rb, Tg),
              "FAVOURITE: marks the film that is playing (its title turns gold) and adds it to FAVOURITES; press again to unmark it.");
            y -= rb * 0.5f + 0.004f;
            // Where you are, in words; MORE (only when a chip has more films than the tiles) at its right.
            y -= 0.012f; m_CellInfoY = y;
            m_CellChooserText = m_HandMenu.LiveLabel(CellChooserLine, 0f, y, HandW - 0.03f, 0.0068f, AnatomyCubeMenu.CubeGlass.Ink);
            m_CellMore = m_HandMenu.Add("MORE", 0.128f, y, 0.06f, CellNextPage, null, () => "MORE " + (CellChipPage + 1) + "/" + CellChipPages(), 0.024f);
            m_CellMore.Tip = "MORE: the next films of this chip (the tiles show three at a time).";
            // INSTALL ADD-ON (0.2.61, was ADD-ON FROM FILE): at the left of the same row, only while a listed film is locked
            // (CellChooserUpdate); the same button as the ? page's ADD-ONS card (AnatomyCubeAddonCard), and the status line under the
            // player points at it while films are locked (AddonPointerLine).
            // (0.2.63: the INSTALL ADD-ON button that sat at the left of this row is the GET ADD-ON bar at the top of the page now.)
            y -= 0.012f + 0.003f;
            // The films: large picture tiles, at most three (one row: the page never grows the panel), centred. A picture of the film
            // itself (its deepest stage) to choose by and a title that reads at arm's length (owner, 16 Nov: "text too small",
            // "select by diagram / 3D icons"); a film whose picture is not staged yet shows its title alone.
            {
                float pitch = (HandW - 0.02f) / CellTileSlots, tw = pitch - 0.004f;
                y -= CellTileH * 0.5f; m_CellTileY = y;
                for (int i = 0; i < CellTileSlots; i++)
                {
                    int k = i; float x = (i - 1) * pitch; var s = new CellSlot();
                    s.B = m_HandMenu.Add("", x, y, tw, () => { var id = m_CellSlots[k].Id; if (id != null) CellChoose(id); },
                        () => m_CellSlots[k].Id != null && CellularActive && m_CellFilmId == m_CellSlots[k].Id, null, CellTileH, K);
                    s.B.Tip = "A film of the chosen category appears here."; s.B.NoGhost = true;
                    s.Pic = m_HandMenu.Quad("Cellular film picture " + i, new Vector3(x, y + 0.021f, -0.0052f), new Vector2(CellTilePic, CellTilePic), Color.white);
                    s.PicMat = s.Pic.material; s.Pic.enabled = false;
                    s.Title = m_HandMenu.LiveLabel(() => m_CellSlots[k].TitleText, x, y - 0.036f, tw - 0.006f, CellTileTitle, AnatomyCubeMenu.CubeGlass.Ink);
                    s.Title.fontSizeMin = CellTileTitleMin;   // never smaller than the 0.2.54 tiles' titles
                    s.Line = m_HandMenu.LiveLabel(() => m_CellSlots[k].LineText, x, y - 0.053f, tw - 0.006f, 0.0066f);
                    m_CellSlots[i] = s;
                }
                y -= CellTileH * 0.5f + 0.004f;
            }
            StartCoroutine(LoadCellCatalogue());
            // The player, exactly as on HOW IT WORKS: the time readout, the timeline (point and drag; the marks are the sentences),
            // then the transport.
            y -= 0.02f;
            m_CellTimeLabel = m_HandMenu.LiveLabel(() => CellularActive ? "<b>" + CellTimeReadout + "</b>" : "", 0f, y + 0.0125f, 0.12f, 0.0088f, AnatomyCubeMenu.CubeGlass.Ink);
            // BODY MAP: HOME beside the player - the film stops and the CELLULAR body map is back (AnatomyCubeCellularMap).
            T(m_HandMenu.Add("HOME", -0.125f, y + 0.0145f, 0.075f, CellHome, () => CellMapActive, null, 0.019f, AnatomyCubeMenu.Kind.Action, "view-all"),
              "HOME: back to the CELLULAR body map - the film stops; point at a glowing dot on the body to choose the next one.");
            y -= 0.022f;
            m_CellSliderY = y;
            m_CellTimeline = m_HandMenu.Slider(0f, y, HandW - 0.04f, 0.018f, () => CellFraction, f => { if (CellularActive) CellSeekFraction(f); }, () => s_CellMarks);
            T(m_CellTimeline, "TIME: touch and slide, or point and hold a pinch or trigger to scrub. Short marks are sentences. Tall marks are sections.");
            y -= 0.038f;
            T(m_HandMenu.Add("", -0.15f, y, 0.03f, () => Do(() => CellJump(-1)), null, null, 0.03f, R, "prev"), "Previous sentence.");
            T(m_HandMenu.SwapButton(-0.115f, y, 0.03f, () => Do(CellTogglePlay), () => CellularActive && CellPlaying, "play", "pause"), "Play / pause");
            T(m_HandMenu.Add("", -0.08f, y, 0.03f, () => Do(() => CellJump(1)), null, null, 0.03f, R, "next"), "Next sentence.");
            T(m_HandMenu.Add("STOP", -0.033f, y, 0.05f, CellStopAll, null, null, 0.029f), "Stop the film (and the body map): back to the anatomy cube. HOME goes back to the body map instead.");
            T(m_HandMenu.SwapButton(0.012f, y, 0.03f, ToggleVoice, () => VoiceOff, "speaker", "speaker-muted"), "MUTE: the narrator off / on (the subtitles stay).");
            T(m_HandMenu.Slider(0.07f, y - 0.005f, 0.064f, 0.0065f, () => CellRateFraction, CellSetRateFraction, () => s_CellRateMarks),
              "SPEED: slide to any of the 7 speeds, 0.75x to 4x - narration and animation together. 1x is the second stop.");
            m_HandMenu.LiveLabel(() => "SPEED <b>" + CellRate.ToString("0.##") + "x</b>", 0.07f, y + 0.008f, 0.066f);
            T(m_HandMenu.Add("GUIDED", 0.14f, y, 0.05f, () => CellSetGuided(!CellGuided), () => CellGuided, null, 0.029f, Tg),
              "GUIDED restores the film angle and resets hand zoom. Seek to zero for the full introduction. Off = EXPLORE: the angle is yours (turning by hand switches to it); the narration, its zoom and the subject in the middle play on in time.");
            y -= 0.03f;
            T(m_HandMenu.Add("PREVIOUS SECTION", -0.082f, y, 0.153f, () => Do(() => CellJumpSection(-1)), null, null, 0.029f), "Jump to the beginning of the previous film section.");
            T(m_HandMenu.Add("NEXT SECTION", 0.082f, y, 0.153f, () => Do(() => CellJumpSection(1)), null, null, 0.029f), "Jump to the beginning of the next film section.");
            y -= 0.033f;
            m_HandMenu.LiveLine(CellStatusLine, y, 0.0068f, 0.016f, AnatomyCubeMenu.CubeGlass.SubInk);
            y -= 0.024f;
            m_HandMenu.Heading("VIEW REGION", y + 0.002f); y -= 0.019f;
            T(m_HandMenu.Add("SPHERE", -0.121f, y, 0.078f, () => { if (!CellSphere) CellToggleShape(); }, () => CellSphere, null, 0.029f, K), "The view region is a sphere.");
            T(m_HandMenu.Add("CUBE", -0.041f, y, 0.078f, () => { if (CellSphere) CellToggleShape(); }, () => !CellSphere, null, 0.029f, K), "The view region is a cube.");
            T(m_HandMenu.Add("SOFT EDGE", 0.041f, y, 0.078f, CellToggleSoftEdge, () => CellSoftEdge, null, 0.029f, Tg), "SOFT EDGE: the content fades out into the room at the edge; off = a sharp cut.");
            T(m_HandMenu.Add("OUTLINE", 0.121f, y, 0.078f, CellToggleOutline, () => CellOutline, null, 0.029f, Tg), "OUTLINE: the view region's outline shown or hidden.");
            y -= 0.033f;
            T(m_HandMenu.Add("SUBTITLES", -0.121f, y, 0.078f, CellToggleSubtitles, () => CellSubtitles, null, 0.029f, Tg), "SUBTITLES: the narrator's words on the strip under the view.");
            T(m_HandMenu.Add("LABELS", -0.041f, y, 0.078f, CellToggleLabels, () => CellLabels, null, 0.029f, Tg), "LABELS: the callouts and the 'in focus' texts.");
            T(m_HandMenu.Add("FPS", 0.041f, y, 0.078f, CellTogglePerf, () => CellPerfShown, null, 0.029f, Tg), "FPS: frame rate, frame time, draws and triangles on the line over the view.");
            T(m_HandMenu.Add("PROFILE GPU", 0.121f, y, 0.078f, () => Do(GpuProfPress), () => GpuProfRunning || GpuProfShown, null, 0.029f, Tg),
              "PROFILE GPU: pause where it is slow (the camera stays where you hold it) and press - about 20 s of A/B cases (each part hidden, render scale, MSAA, foveation), then a table of the GPU time each one saves. Press again to close it; also in cellular-gpu-profile.csv.");
            y -= 0.036f;
            m_HandMenu.Heading("PANELS BESIDE THE VIEW", y + 0.002f); y -= 0.019f;
            T(m_HandMenu.Add("ASSETS", -0.106f, y, 0.102f, () => CellSetSidePanel(1), () => CellSidePanel == 1, null, 0.029f, Tg),
              "ASSETS at this level: what each thing is - OBSERVED, RECONSTRUCTED, SIMULATED or PLACEHOLDER - with source and licence.");
            T(m_HandMenu.Add("FACTS", 0f, y, 0.102f, () => CellSetSidePanel(2), () => CellSidePanel == 2, null, 0.029f, Tg), "FACTS used, each with its source.");
            T(m_HandMenu.Add("SIZE CHECK", 0.106f, y, 0.102f, () => CellSetSidePanel(3), () => CellSidePanel == 3, null, 0.029f, Tg),
              "SIZE CHECK: every model measured in the scene against its reference value.");
            y -= 0.033f;
            T(m_HandMenu.Add("MICROGRAPH", -0.121f, y, 0.078f, CellTogglePictures, () => CellPictures, null, 0.029f, Tg), "Real micrographs (open licence) beside the view at the matching level.");
            T(m_HandMenu.Add("COMPOSITION", -0.041f, y, 0.078f, CellToggleComposition, () => CellComposition, null, 0.029f, Tg), "COMPOSITION: what this level is made of, as bars - only numbers with a source.");
            T(m_HandMenu.Add("DIAGRAM", 0.041f, y, 0.078f, CellToggleDiagram, () => CellDiagramOn, null, 0.029f, Tg),
              "DIAGRAM: the textbook diagram of the mechanism beside the view at the molecules - each molecule counted live, each arrow lighting as its reaction runs.");
            T(m_HandMenu.Add("RESET VIEW", 0.121f, y, 0.078f, () => { if (CellMapActive) CellMapResetView(); else Do(CellResetBox); }, null, null, 0.029f), "The view region back in front of you, the model's turn undone.");
            y -= 0.034f;
            var help = m_HandMenu.LiveLine(() => "<b>LEFT GRIP</b> move the view   <b>RIGHT GRIP</b> turn the model   <b>RIGHT STICK</b> zoom, < > turn\n" +
                "<b>LEFT STICK</b> turn   <b>A / B</b> next / previous sentence   <b>X</b> play / pause   <b>Y</b> guided / explore\n" +
                "<b>TRIGGER</b> on a molecule or protein: what it is", y - 0.006f, 0.0072f, 0.05f, AnatomyCubeMenu.CubeGlass.SubInk);
            help.textWrappingMode = TextWrappingModes.Normal;
            y -= 0.036f;
            AnatomyCubePanel_FitHand(HandCellular, y);
            m_HandMenu.BakeIcons(HandCellular);
            m_HandMenu.AddPage = saved;
        }

        // ---- input ---------------------------------------------------------------------------------------------------------

        sealed class CellGrab { public bool Active, Turn; public Vector3 Off; public float Yaw0; public Quaternion Rot0, Q0, User0; }
        readonly CellGrab m_CellGrabL = new CellGrab(), m_CellGrabR = new CellGrab();

        static bool CellYaw(Transform t, out float yaw)
        {
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up); yaw = 0f;
            if (f.sqrMagnitude < 0.09f) return false;   // pointing steeply up or down: its yaw means nothing, keep the last one
            yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; return true;
        }

        /// <summary>All input while the film runs (called from HandleInput instead of the cube's own).</summary>
        void CellularInput(float dt)
        {
            var hands = Hands;
            UpdateTouch();
            CellHand(m_LeftCtl, m_CellGrabL, hands.Left, hands.LeftAim, hands.LeftAnchor, hands.LeftTriggerPressed, hands.LeftGripPressed);
            CellHand(m_RightCtl, m_CellGrabR, hands.Right, hands.RightAim, hands.RightAnchor, hands.RightTriggerPressed, hands.RightGripPressed);
            var hover = m_RightCtl.Hover ?? m_LeftCtl.Hover;
            if (m_Menu != null) m_Menu.SetHover(hover);
            if (m_HandMenu != null) m_HandMenu.SetHover(hover);
            if (m_Watch != null) m_Watch.SetHover(hover);
            if (m_AddonPrompt != null) m_AddonPrompt.SetHover(hover);
            if (m_Cell == null) return;

            // The sticks are angle and zoom only (both turn the model; the right one's up / down zooms). Time is the TIME slider
            // and the sentence skips: nothing the hands do to look round moves the narration.
            CellSticks(new Vector2(Stick(hands.Left.Stick.x), Stick(hands.Left.Stick.y)), new Vector2(Stick(hands.Right.Stick.x), Stick(hands.Right.Stick.y)),
                       dt, m_CellGrabL.Active, m_CellGrabR.Active);
            if (DeskKeys.Pressed(DeskKey.P)) GpuProfPress();   // PROFILE GPU (editor)
            if (hands.LeftPrimaryPressed) { CellTogglePlay(); StepFeedback(0); }
            if (hands.LeftSecondaryPressed) { CellSetGuided(!CellGuided); Notify(CellGuided ? "GUIDED: the film's camera angles" : "EXPLORE: the view is yours", false); StepFeedback(0); }
            if (hands.RightPrimaryPressed) { CellJump(1); StepFeedback(1); }
            if (hands.RightSecondaryPressed) { CellJump(-1); StepFeedback(1); }
        }

        /// <summary>Zoom by hand: a factor on the film's own distance (0.1 - 10x), so the narration's zoom, its level and its
        /// time carry on underneath. Manual zoom persists through sentences and seeks until GUIDED is restored.</summary>
        public void CellZoom(float factor)
        {
            m_CellZoom = Math.Min(10.0, Math.Max(0.1, m_CellZoom * factor));
            if (m_Cell != null) CellFilmView();
        }

        /// <summary>Turn the model inside the box (degrees about the box's up and right axes) - the angle only: the time, the zoom
        /// and the framing go on as they are. Switches to EXPLORE, which keeps the sentence's subject at the centre of the turn.</summary>
        public void CellTurn(float yaw, float pitch)
        {
            if (CellGuided) CellSetGuided(false);
            m_CellUser = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(pitch, Vector3.right) * m_CellUser;
        }

        float CellBoxRay(Ray ray)
        {
            Vector3 o = Quaternion.Inverse(m_CellBoxRot) * (ray.origin - m_CellBoxPos), d = Quaternion.Inverse(m_CellBoxRot) * ray.direction;
            float tmin = 0f, tmax = 100f;
            for (int k = 0; k < 3; k++)
            {
                if (Mathf.Abs(d[k]) < 1e-6f) { if (Mathf.Abs(o[k]) > CellHalf) return float.MaxValue; continue; }
                float t0 = (-CellHalf - o[k]) / d[k], t1 = (CellHalf - o[k]) / d[k];
                if (t0 > t1) { var tt = t0; t0 = t1; t1 = tt; }
                tmin = Mathf.Max(tmin, t0); tmax = Mathf.Min(tmax, t1);
                if (tmin > tmax) return float.MaxValue;
            }
            return tmin;
        }

        void CellBeginMove(CellGrab g, Transform grip)
        {
            g.Active = true; g.Turn = false; g.Off = m_CellBoxPos - grip.position; g.Rot0 = m_CellBoxRot;
            if (!CellYaw(grip, out g.Yaw0)) g.Yaw0 = float.NaN;
        }

        void CellHand(HandCtl h, CellGrab g, XrHands.HandState state, Transform aim, Transform grip, bool triggerPressed, bool gripPressed)
        {
            bool byHand = state.Source == HandSource.Hand;
            bool tracked = state.Tracked && aim != null;
            if (h.Ray == null) h.Ray = MakeRay(h.Left ? "Left cube ray" : "Right cube ray");
            if (!tracked) { h.Mode = Hold.None; g.Active = false; h.Ray.enabled = false; h.Hover = null; return; }
            var ray = new Ray(aim.position, aim.forward);
            AnatomyCubeMenu.Button button = null; float menuDist = float.MaxValue; bool onPanel = false; AnatomyCubeMenu hitMenu = null;
            if (m_Menu != null && m_Menu.Raycast(ray, out button, out float md, out onPanel)) { menuDist = md; if (onPanel) hitMenu = m_Menu; }
            if (HandMenuRayable(h) && m_HandMenu.Raycast(ray, out var hb, out float hd, out bool onHand) && onHand && (!onPanel || hd < menuDist))
            { button = hb; menuDist = hd; onPanel = true; hitMenu = m_HandMenu; }
            AddonPromptRay(ray, ref button, ref menuDist, ref onPanel, ref hitMenu);   // 0.2.63: the GET ADD-ON card
            if (!h.Left && m_Watch != null && m_Watch.gameObject.activeSelf && m_Watch.Raycast(ray, out var wb, out float wd, out bool onWatch) && onWatch && (!onPanel || wd < menuDist))
            { button = wb; menuDist = wd; onPanel = true; hitMenu = m_Watch; }
            if (!onPanel) button = null;
            float boxDist = CellBoxRay(ray);
            // A panel BEHIND the view region does not take the ray from a molecule or protein in it (the big panel or the hand
            // menu standing beyond the box used to swallow every hover and trigger there; owner, 0.2.54). One in front still does.
            CellTarget aimed = null;
            if (m_Cell != null && boxDist < float.MaxValue && !g.Active && h.Mode == Hold.None)
            {
                aimed = CellTargetAt(ray, CellMolCone, h.Left ? 0 : 1);
                if (aimed != null && onPanel && menuDist > boxDist) { onPanel = false; button = null; hitMenu = null; menuDist = float.MaxValue; }
            }
            else CellForgetStick(h.Left ? 0 : 1);

            if (h.Mode == Hold.Slider)
            {
                if (!state.TriggerHeld || h.Held == null) { h.Mode = Hold.None; h.Held = null; }
                else h.Held.Set?.Invoke((h.HeldMenu ?? m_HandMenu).SliderFraction(ray, h.Held));
            }
            else if (g.Active)
            {
                bool held = g.Turn ? state.GripHeld : (h.ByGrip ? state.GripHeld : state.TriggerHeld);
                if (!held || grip == null) { g.Active = false; h.Mode = Hold.None; }
                else if (g.Turn)
                {
                    // The right grip turns the model: the hand's rotation since the grab, in the box's own frame.
                    var dq = grip.rotation * Quaternion.Inverse(g.Q0);
                    m_CellUser = Quaternion.Inverse(m_CellBoxRot) * dq * m_CellBoxRot * g.User0;
                }
                else
                {
                    // The left grip moves the box relative to the hand: it keeps its offset, turns with the hand's yaw, never snaps.
                    float dy = 0f;
                    if (!float.IsNaN(g.Yaw0) && CellYaw(grip, out float yaw)) dy = Mathf.DeltaAngle(g.Yaw0, yaw);
                    var q = Quaternion.AngleAxis(dy, Vector3.up);
                    m_CellBoxPos = grip.position + q * g.Off; m_CellBoxRot = q * g.Rot0;
                }
            }
            else
            {
                bool touchingTimeline = h.TouchTimeline && h.TouchTimelineFrame == Time.frameCount;
                if (touchingTimeline) triggerPressed = false;
                bool home = !onPanel && CellHomePill(h, ray, triggerPressed);   // BODY MAP: the HOME pill beside the subtitle strip
                if (triggerPressed && !home)
                {
                    if (onPanel && button != null)
                    {
                        UiFeedback(true, ray.GetPoint(menuDist), h);
                        if (button.Kind == AnatomyCubeMenu.Kind.Slider) { h.Mode = Hold.Slider; h.Held = button; h.HeldMenu = hitMenu; button.Set?.Invoke(hitMenu.SliderFraction(ray, button)); }
                        else button.Click?.Invoke();
                    }
                    else if (!onPanel && m_Cell != null)
                    {
                        if (CellPickTarget(aimed)) { UiFeedback(true, ray.GetPoint(Mathf.Min(boxDist, 2f)), h); Hands.Impulse(h.Left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.25f, 0.025f); }
                        else if (m_CellSel != null || m_CellInfo != null) CellClearSelection();
                        else if (byHand && boxDist < float.MaxValue && grip != null) { h.ByGrip = false; h.Mode = Hold.Viewer; CellBeginMove(g, grip); UiFeedback(true, m_CellBoxPos, h); }   // a hand's pinch takes the box
                    }
                }
                if (h.Mode == Hold.None && !g.Active && gripPressed && grip != null && !onPanel)
                {
                    h.ByGrip = true; h.Mode = Hold.Viewer;
                    if (h.Left) CellBeginMove(g, grip);
                    else { g.Active = true; g.Turn = true; g.Q0 = grip.rotation; g.User0 = m_CellUser; if (CellGuided) CellSetGuided(false); }
                    UiFeedback(true, m_CellBoxPos, h);
                }
            }

            // Hover in the matrix: a small ring on the molecule or protein under the ray, a soft tick and a light buzz when it changes.
            string pointed = null;
            if (!onPanel && !g.Active && h.Mode == Hold.None && m_Cell != null)
            {
                // (found above, once per frame: only what is inside the view region is pointable, so a ray that misses it has none)
                var t = aimed;
                if (t != null)
                {
                    pointed = t.Id;
                    m_CellHoverAt = m_CellLevelM[t.Frame >= 0 ? t.Frame : m_Cell.SimFrame].MultiplyPoint3x4(t.SlabPos); m_CellHoverR = t.RingRadius; m_CellHoverFrame = m_Frame;
                    CellHoverWhat = t.Data != null ? (t.Data.Protein ?? t.Data.Ligand) : t.Protein != null ? t.Protein.Key : t.Ligand;
                    if (pointed != h.CellPointed)
                    {
                        string pk = t.Data != null ? t.Data.Protein : t.Protein != null ? t.Protein.Key : null;
                        CellHoverName = pk != null ? m_Cell.ProteinText(pk).name : m_Cell.LigandText(t.Data != null ? t.Data.Ligand : t.Ligand).name;
                        CellHoverTicks++;
                        if (!m_Muted && m_UiAudio != null) { m_UiAudio.transform.position = m_CellHoverAt; m_UiAudio.PlayOneShot(m_HoverClip, 0.4f); CellHoverSounds++; }
                        Hands.Impulse(h.Left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.06f, 0.01f); CellHoverBuzzes++;
                    }
                }
            }
            h.CellPointed = pointed;

            float end = onPanel ? menuDist : boxDist < float.MaxValue ? Mathf.Max(boxDist, 0.05f) + CellHalf : 1.2f;
            Color c = g.Active ? new Color(.3f, .9f, 1f, 1f) : onPanel ? new Color(1f, 1f, 1f, .9f) : boxDist < float.MaxValue ? new Color(.3f, .9f, 1f, .7f) : new Color(.5f, .9f, 1f, .35f);
            h.Ray.enabled = true; h.Ray.SetPosition(0, ray.origin); h.Ray.SetPosition(1, ray.GetPoint(Mathf.Min(end, 2.5f)));
            h.Ray.startColor = c; h.Ray.endColor = new Color(c.r, c.g, c.b, c.a * 0.4f);
            var hoverNow = onPanel ? button : null;
            // Soft hover feedback: a very soft tick and a very light buzz when the ray enters a button; firmer on the press.
            if (hoverNow != null && hoverNow != h.Hover && (hoverNow.Click != null || hoverNow.Kind == AnatomyCubeMenu.Kind.Slider)) UiFeedback(false, ray.GetPoint(menuDist), h);
            h.Hover = hoverNow; h.HoverMenu = onPanel ? hitMenu : null;
            UpdateTooltip(h, ray, menuDist);
        }

        // The controller labels while the film runs.
        string CellGuideLabel(int side, int control)
        {
            switch (control)
            {
                case 0: return "Menu button  -  a protein: its atoms";
                case 1: return side == 0 ? "Move the box" : "Turn the model";
                case 2: return side == 0 ? "Turn the model" : "Zoom  -  < > turn";
                case 3: return side == 0 ? "Play / pause" : "Next sentence";
                default: return side == 0 ? (CellGuided ? "Guided -> explore" : "Explore -> guided") : "Previous sentence";
            }
        }
        string CellGuideWord(int side, int control)
        {
            switch (control)
            {
                case 0: return "SELECT";
                case 1: return side == 0 ? "MOVE BOX" : "TURN";
                case 2: return side == 0 ? "TURN" : "ZOOM / TURN";
                case 3: return side == 0 ? "PLAY" : "NEXT";
                default: return side == 0 ? "GUIDED" : "BACK";
            }
        }
        string CellGuideIcon(int side, int control)
        {
            switch (control)
            {
                case 0: return "box";
                case 1: return "hand";
                case 2: return "cycle";
                case 3: return side == 0 ? (CellPlaying ? "pause" : "play") : "next";
                default: return side == 0 ? (CellGuided ? "guided" : "explore") : "prev";
            }
        }
    }
}
