using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>
    /// Links a collider back to its row. Sits on the chip so a hit anywhere in the
    /// chip's hierarchy still resolves, which exact-transform comparison did not.
    /// </summary>
    public class WristRowTag : MonoBehaviour
    {
        internal WristRow Row;
    }

    /// <summary>One tappable row on the wrist panel.</summary>
    class WristRow
    {
        public HoloPanel Chip;
        public TextMeshPro Label;
        public System.Action Activate;
        public System.Func<bool> IsOn;
        public string Text;
        public int LayerIndex = -1;

        /// <summary>Chip size in metres, kept so the poke test needs no collider query.</summary>
        public Vector2 Size;

        /// <summary>True while a fingertip is inside this row's volume.</summary>
        public bool Poked;

        /// <summary>
        /// True when <see cref="IsOn"/> reports a state the user set, false when the row
        /// is a one-shot action.
        ///
        /// The distinction exists because the off state is drawn dim, and an action row
        /// is never on - so RESET ALL, FOCUS, RECENTER and CONTROLS were all permanently
        /// drawn at 45% alpha, which is the universal look of a disabled control. Six of
        /// the panel's nine rows appeared greyed out, on a panel whose entire job is to
        /// say what can be done.
        /// </summary>
        public bool Toggle;
        public bool Choice;
        public bool Slider;
        public bool RequiresLoadedAnatomy;
        public bool RequiresIdleTopic;
        public System.Action<float> WhileHeld;
        public System.Action<Vector3> Drag;
        public System.Action Released;
        public bool CanPoke = true;
        public Collider Volume;
        public bool PinchGrab;

        /// <summary>Overrides the label colour. Marks RECENTER and the BACK rows.</summary>
        public Color? Accent;

        /// <summary>Right-edge ON/off mark on toggle rows.</summary>
        public TextMeshPro StateMark;
    }

    /// <summary>World-locked anatomy workbench. Move explicitly; never follows the wrist or head.</summary>
    [RequireComponent(typeof(AnatomyViewer))]
    public partial class AnatomyWristMenu : MonoBehaviour
    {
        [Tooltip("How square-on the palm must face the head before the panel appears.")]
        [Range(0.1f, 0.95f)] public float FacingThreshold = 0.68f;

        [Tooltip("How far the facing must fall back past the threshold before the panel " +
                 "hides again. Stops a wrist held at the boundary from strobing.")]
        [Range(0f, 0.3f)] public float FacingHysteresis = 0.10f;

        [Tooltip("Metres the panel floats above a controller grip. Hands use the palm.")]
        public Vector3 Offset = new Vector3(0.00f, 0.16f, 0.04f);

        /// <summary>
        /// Hold the panel open regardless of where the palm is pointing.
        ///
        /// For headless capture. The panel only appears while the left palm faces the
        /// head, which is the right gesture and completely unreachable from batch mode -
        /// so the app's main control surface could be built, wired and wrong, and no
        /// picture taken on this machine would ever show it. Off in normal use.
        /// </summary>
        [HideInInspector] public bool ForceVisible;

        /// <summary>The panel currently built, for framing a capture on it.</summary>
        public Transform PanelTransform => m_Panel != null ? m_Panel.transform : null;

        /// <summary>True when a point is close enough that a fingertip should press, not a ray.</summary>
        public bool NearPanel(Vector3 world, float metres = 0.22f)
        {
            if (!m_Visible || m_Panel == null) return false;
            var local=m_Panel.transform.InverseTransformPoint(world);
            return Mathf.Abs(local.x)<=m_Panel.HalfWidth+.03f && Mathf.Abs(local.y)<=m_Panel.HalfHeight+.03f && Mathf.Abs(local.z)<=metres;
        }

        /// <summary>Which page is showing, so a capture can ask for a specific one.</summary>
        public void ShowSources() => ShowPage(Page.Sources);
        public void ShowFunctional() => ShowPage(Page.Sources);
        public void ShowControls() => ShowPage(Page.Controls);
        public void ShowAbout() => ShowPage(Page.About);
        public void ShowView() => ShowPage(Page.Sources);
        public void ShowRegions() => ShowPage(Page.Sources);
        public void ShowBiomechanics() => ShowPage(Page.Biomechanics);
        int m_RegionPage;

        /// <summary>True while the panel is frozen in the room instead of following the wrist.</summary>
        public bool AnchoredInSpace => m_AnchoredInSpace;
        public bool IsVisible => m_Visible;
        public const float MinPanelScale = 0.75f;
        public const float MaxPanelScale = 1.35f;
        float m_PanelScale = 1f;
        public float PanelScale => m_PanelScale;
        public bool IsMovingPanel => m_MovingPanel;
        public bool IsDraggingControl => m_DragRow != null;
        public bool IsInteractingWithPanel => m_MovingPanel || m_DragRow != null || QuickPaletteVisible;

        public void SetPanelScale(float scale)
        {
            if(!float.IsFinite(scale))return;
            m_PanelScale = Mathf.Clamp(scale, MinPanelScale, MaxPanelScale);
            if (m_Root != null) m_Root.localScale = Vector3.one * m_PanelScale;
        }

        public void AdjustPanelScale(float delta) => SetPanelScale(m_PanelScale + delta);

        AnatomyViewer m_Viewer;
        AnatomyGrab m_Grab;
        XrHands m_Hands;

        Transform m_Root;
        HoloPanel m_Panel;
        float m_PanelHeight;
        readonly List<WristRow> m_Rows = new List<WristRow>();
        TextMeshPro m_Title;
        TextMeshPro m_TargetLabel;
        WristRow m_RepeatRow;
        float m_NextVisualRefresh;

        bool m_Visible;
        WristRow m_Hover;
        int m_BuiltSystems = -1;
        int m_BuiltRegion = -1;
        AnatomyLearningMode m_BuiltLearningMode;
        bool m_BuiltAdultSelectionPending;

        // Two columns, because one column does not fit on a wrist.
        //
        // The list was one row per system plus one per action - fifteen rows at 30 mm,
        // which made the panel 0.495 m tall. Anchored 35 mm above the wrist it ran
        // 0.28 m above the hand and 0.21 m below it, subtended about 70 degrees at the
        // distance you actually hold a wrist, and put RESET ALL and MAIN MENU behind
        // your own forearm. Worse, the height grew with the system count, so the
        // manifest decided how big the UI was.
        //
        // Paired columns and tighter rows bring the same fourteen controls to 0.26 m.
        const float RowHeight = 0.024f;
        const float ChipHeight = 0.021f;
        const float PanelWidth = 0.26f;
        const float SideMargin = 0.014f;
        const float Gutter = 0.008f;
        const float PanelPadding = 0.016f;
        const float TitleSize = 0.026f;
        const float LabelSize = 0.0105f;
        const float SwatchSize = 0.010f;

        /// <summary>Width of one of the two columns.</summary>
        static float ColumnWidth => (PanelWidth - SideMargin * 2f - Gutter) * 0.5f;

        /// <summary>Centre x of column 0 or 1.</summary>
        static float ColumnX(int col) =>
            -PanelWidth * 0.5f + SideMargin + ColumnWidth * 0.5f + col * (ColumnWidth + Gutter);

        /// <summary>Centre x of a control spanning both columns.</summary>
        const float SpanX = 0f;
        static float SpanWidth => PanelWidth - SideMargin * 2f;

        void Awake()
        {
            m_Viewer = GetComponent<AnatomyViewer>();
            m_Grab = GetComponent<AnatomyGrab>();
            m_Hands = GetComponent<XrHands>();
            if (m_Hands == null) m_Hands = gameObject.AddComponent<XrHands>();
        }

        void Start() => Invoke(nameof(BuildDeferred), 1.0f);

        /// <summary>
        /// Which set of rows the panel is showing.
        ///
        /// A second page rather than a second panel. The wrist is one surface and the
        /// gesture that reveals it is turning your arm over; a separate floating panel
        /// for functional systems would be a second thing to find and a second thing in
        /// the room, and this is a passthrough scene. Same chips, same ray, same trigger.
        /// </summary>
        enum Page { Tools, Sources, Functional, Controls, About, View, Regions, Biomechanics }
        Page m_Page = Page.Sources;

        /// <summary>
        /// Built after a beat: the system rows mirror what actually loaded, and at
        /// Start the viewer is still streaming GLBs off disk.
        /// </summary>
        void BuildDeferred()
        {
            // A user gesture may already have opened the panel before Start's
            // delayed callback. Never build a second surface beside that panel.
            if (m_Panel != null) return;
            if (m_Hands.LeftAnchor == null) { Invoke(nameof(BuildDeferred), 0.5f); return; }
            if (m_Viewer.Body == null) { Invoke(nameof(BuildDeferred), 0.5f); return; }

            m_BuiltSystems = m_Viewer.SystemCount;
                m_BuiltRegion = m_Viewer.RegionRevision;
            Build();
        }

        /// <summary>
        /// Swap pages in place. The panel is rebuilt because its height is a function of
        /// its row count, and a fixed-height panel sized for the larger page would leave
        /// the smaller one floating in empty glass.
        /// </summary>
        void ShowPage(Page page, bool pulse = true)
        {
            DisposeQuickPalette();
            CancelInvoke(nameof(BuildDeferred));
            CancelDrag();
            m_Page = page;

            // The hover points at a WristRow that is about to be destroyed.
            ClearHover();
            m_RepeatRow = null;
            m_TargetLabel = null;

            if (m_Panel != null)
            {
                // Deactivated before being destroyed. Destroy does not take effect until
                // the end of the frame, so the outgoing page's row colliders would
                // otherwise still be sitting in front of the incoming page for one
                // frame's worth of raycasts.
                m_Panel.gameObject.SetActive(false);
                Destroy(m_Panel.gameObject);
            }

            m_Panel = null;
            m_Rows.Clear();

            Build();
            if (pulse) m_Hands.Impulse(XRNode.LeftHand, 0.2f, 0.025f);
        }

        void Build()
        {
            m_BuiltLearningMode=m_Viewer.LearningMode;
            m_BuiltAdultSelectionPending=m_Viewer.AdultSelectionPending;
            m_BuiltSystems=m_Viewer.SystemCount;m_BuiltRegion=m_Viewer.RegionRevision;
            if (m_Page == Page.Tools) { BuildTools(); return; }
            if (m_Page == Page.Controls) { BuildControls(); return; }
            if (m_Page == Page.About) { BuildAbout(); return; }
            if (m_Page == Page.Biomechanics) { BuildBiomechanicsDashboard(); return; }
            BuildDashboard();
        }

        /// <summary>
        /// What the sticks and buttons do. A reference card, not a control surface -
        /// every row here is inert except the way back.
        /// </summary>
        bool m_ControlsForHands;

        void BuildRegions()
        {
            EnsureRoot();
            var regions = new List<AnatomyRegion>();
            if (m_Viewer.RegionCatalog != null)
                foreach (var region in m_Viewer.RegionCatalog.regions)
                    if (region.children == null || region.children.Length == 0) regions.Add(region);
            const int perPage = 8;
            int pages = Mathf.Max(1, (regions.Count + perPage - 1) / perPage);
            m_RegionPage = Mathf.Clamp(m_RegionPage, 0, pages - 1);
            float height = .082f + (perPage + 2) * RowHeight;
            m_PanelHeight = height;
            m_Panel = HoloFactory.Panel(m_Root,"AllRegions",Vector3.zero,new Vector2(PanelWidth,height),HoloPalette.Ice);
            m_Panel.Padding=PanelPadding;BlockThroughShots(new Vector2(PanelWidth,height));
            m_Title=m_Panel.Title($"REGIONS {m_RegionPage+1}/{pages}",TitleSize);
            float Y(int row)=>height*.5f-.065f-row*RowHeight;
            var full=new Vector2(SpanWidth,ChipHeight);var half=new Vector2(ColumnWidth,ChipHeight);
            AddRow("BACK",new Vector2(SpanX,Y(0)),full,()=>ShowSources(),()=>false);
            for(int i=0;i<perPage;i++)
            {
                int index=m_RegionPage*perPage+i;if(index>=regions.Count)break;
                var region=regions[index];
                AddRow(region.name.ToUpperInvariant(),new Vector2(SpanX,Y(i+1)),full,
                    ()=>{ShowSources();m_Viewer.OpenRegion(region.key);},()=>m_Viewer.RegionKey==region.key);
            }
            AddRow("PREVIOUS",new Vector2(ColumnX(0),Y(perPage+1)),half,
                ()=>{m_RegionPage=(m_RegionPage+pages-1)%pages;ShowRegions();},()=>false);
            AddRow("NEXT",new Vector2(ColumnX(1),Y(perPage+1)),half,
                ()=>{m_RegionPage=(m_RegionPage+1)%pages;ShowRegions();},()=>false);
            ApplyVisibility();
        }

        void BuildView()
        {
            EnsureRoot();
            const int rows = 11;
            float height = .082f + rows * RowHeight;
            m_PanelHeight = height;
            m_Panel = HoloFactory.Panel(m_Root, "RegionalView", Vector3.zero, new Vector2(PanelWidth,height),HoloPalette.Ice);
            m_Panel.Padding=PanelPadding;
            BlockThroughShots(new Vector2(PanelWidth,height));
            m_Title=m_Panel.Title("STYLE / OPACITY / SIZE",TitleSize*.64f);
            float Y(int row)=>height*.5f-.065f-row*RowHeight;
            var half=new Vector2(ColumnWidth,ChipHeight);var full=new Vector2(SpanWidth,ChipHeight);
            AddRow("BACK TO LAYERS",new Vector2(SpanX,Y(0)),full,ShowSources,()=>false);
            AddStyle("REAL ANATOMY",ColorMode.Solid,new Vector2(ColumnX(0),Y(1)),half);
            AddStyle("HOLOGRAM",ColorMode.Anatomical,new Vector2(ColumnX(1),Y(1)),half);
            AddStyle("VIBRANT",ColorMode.Vibrant,new Vector2(ColumnX(0),Y(2)),half);
            AddStyle("DENSITY",ColorMode.Density,new Vector2(ColumnX(1),Y(2)),half);
            AddRow("OPAQUE",new Vector2(ColumnX(0),Y(3)),half,()=>m_Viewer.SetSurfaceMode(SurfaceMode.Opaque),()=>m_Viewer.Surface==SurfaceMode.Opaque,toggle:true);
            m_Rows[m_Rows.Count-1].Choice=true;
            AddRow("SEE-THROUGH",new Vector2(ColumnX(1),Y(3)),half,()=>m_Viewer.SetSurfaceMode(SurfaceMode.SeeThrough),()=>m_Viewer.Surface==SurfaceMode.SeeThrough,toggle:true);
            m_Rows[m_Rows.Count-1].Choice=true;
            AddRow("OPACITY -",new Vector2(ColumnX(0),Y(4)),half,()=>m_Viewer.AdjustOpacity(-.05f),()=>false);
            m_Rows[m_Rows.Count-1].WhileHeld=dt=>m_Viewer.AdjustOpacity(-dt*.4f);
            AddRow("OPACITY +",new Vector2(ColumnX(1),Y(4)),half,()=>m_Viewer.AdjustOpacity(.05f),()=>false);
            m_Rows[m_Rows.Count-1].WhileHeld=dt=>m_Viewer.AdjustOpacity(dt*.4f);
            AddRow("SMALLER",new Vector2(ColumnX(0),Y(5)),half,()=>m_Viewer.ScaleRegion(1f/1.05f),()=>false);
            m_Rows[m_Rows.Count-1].WhileHeld=dt=>m_Viewer.ScaleRegion(Mathf.Exp(-dt*.6f));
            AddRow("LARGER",new Vector2(ColumnX(1),Y(5)),half,()=>m_Viewer.ScaleRegion(1.05f),()=>false);
            m_Rows[m_Rows.Count-1].WhileHeld=dt=>m_Viewer.ScaleRegion(Mathf.Exp(dt*.6f));
            AddRow("EXPLODE",new Vector2(ColumnX(0),Y(6)),half,()=>m_Viewer.ToggleBurst(),()=>m_Viewer.Burst3D,toggle:true);
            AddRow("REASSEMBLE",new Vector2(ColumnX(1),Y(6)),half,()=>m_Viewer.SetRegionExplosion(0),()=>false);
            AddRow("LESS SPREAD",new Vector2(ColumnX(0),Y(7)),half,()=>m_Viewer.SetRegionExplosion(m_Viewer.BurstAmount-.25f),()=>false);
            AddRow("MORE SPREAD",new Vector2(ColumnX(1),Y(7)),half,()=>m_Viewer.SetRegionExplosion(m_Viewer.BurstAmount+.25f),()=>false);
            AddRow("ARRANGE PARTS",new Vector2(ColumnX(0),Y(8)),half,()=>m_Viewer.ArrangeLooseParts(),()=>false);
            AddRow("RETURN ALL",new Vector2(ColumnX(1),Y(8)),half,()=>m_Viewer.ReturnAllPieces(),()=>false);
            AddRow("CLIP",new Vector2(ColumnX(0),Y(9)),half,()=>m_Viewer.CycleClip(),()=>m_Viewer.ClipMode>0,toggle:true);
            AddRow("RECENTER",new Vector2(ColumnX(1),Y(9)),half,()=>m_Viewer.Recenter(),()=>false);
            AddRow("CLEAR SELECTION",new Vector2(ColumnX(0),Y(10)),half,()=>m_Viewer.ClearFocus(),()=>false);
            AddRow("SYSTEMS",new Vector2(ColumnX(1),Y(10)),half,()=>ShowPage(Page.Sources),()=>false);
            ApplyVisibility();
        }

        void AddStyle(string label,ColorMode mode,Vector2 pos,Vector2 size)
        {
            AddRow(label,pos,size,()=>m_Viewer.SetColorMode(mode),()=>m_Viewer.Coloring==mode,toggle:true,mark:false);
            var row=m_Rows[m_Rows.Count-1]; row.Choice=true;
            row.Label.transform.localPosition=new Vector3(-size.x*.5f+.029f,0,-.004f);
            ((RectTransform)row.Label.transform).sizeDelta=new Vector2((size.x-.034f)/.01f,ChipHeight/.01f);
            row.Label.enableAutoSizing=true;row.Label.fontSizeMin=5.2f;row.Label.fontSizeMax=8;
            var preview=new GameObject("Style preview");
            preview.transform.SetParent(row.Chip.transform,false);
            preview.transform.localPosition=new Vector3(-size.x*.5f+.015f,0,-.012f);
            preview.transform.localScale=new Vector3(.020f,.016f,.016f);
            preview.AddComponent<AnatomyStylePreview>().Build(mode);
        }

        void BuildControls()
        {
            EnsureRoot();

            // Deliberately terse. These are read at wrist distance on a chip about
            // sixteen characters wide, and LiberationSans SDF has no arrow glyphs, so
            // direction is spelled out.
            //
            // Which card is shown follows which device is actually driving the right hand.
            // A hand has no thumbstick and no face buttons, so four of the ten controller
            // rows below simply do not exist on that path - and a reference card listing
            // controls the user cannot perform is worse than no card, because it makes a
            // working app look broken. The controls that a hand loses all have a row on
            // the ANATOMY page instead, which is why that page is not optional.
            bool hands = m_Hands.Right.Source == HandSource.Hand ||
                         m_Hands.Left.Source == HandSource.Hand;

            (string key, string what)[] controllerLines =
            {
                ("R trigger",    "select region / pull part"),
                ("R grip",       "move part / whole region"),
                ("L grip",       "open wrist panel"),
                ("L X",          "toggle panel"),
                ("Both grips",   "4 turn / size body"),
                ("R stick L/R",  "turn body"),
                ("R stick U/D",  "push / pull"),
                ("L stick U/D",  "raise / lower"),
                ("L stick L/R",  "size"),
                ("CLIP ON",      "cut with R aim"),
                ("R A",          "highlight part"),
                ("R B",          "pin label"),
                ("ANCHOR",       "leave panel in room"),
            };

            (string key, string what)[] handLines =
            {
                ("Index pinch",  "select region / pull part"),
                ("R mid pinch",  "move part / whole region"),
                ("L mid pinch",  "open wrist panel"),
                ("Both middle",  "4 turn / size body"),
                ("Both index",   "size held part"),
                ("Touch a row",  "press it"),
                ("Palm to face", "this panel"),
                ("ANCHOR",       "leave panel in room"),
            };

            controllerLines = new[] {
                ("Either trigger", "select region / pull part"), ("Either grip", "move part / whole region"),
                ("L X", "toggle panel"), ("Both grips", "move / size body"),
                ("R stick L/R", "turn"), ("R stick U/D", "size"),
                ("L stick U/D", "push / pull"), ("L stick L/R", "move left / right"),
                ("R A", "hand palette / stick + trigger"), ("R B", "pin label"),
                ("Layer icon", "show / hide; presets below"), ("Main panel", "style / opacity / size") };
            handLines = new[] {
                ("Index pinch", "select region / pull part"), ("Either mid pinch", "move part / whole region"),
                ("Both index", "size held part"), ("Both middle", "move / size body"),
                ("Point + pinch", "press row"), ("Touch row", "press it"),
                ("Palm / MENU", "recover panel"), ("Layer icon", "show / hide; presets below"),
                ("Main panel", "style / opacity / size") };
            if (m_Viewer.SingleSystemMode)
            {
                controllerLines = new[] {
                    ("R trigger", "pull pointed part"), ("R grip", "move that part"),
                    ("L trigger", "hold to size part"), ("L X", "toggle panel"),
                    ("Both grips", "move / size body"), ("R stick L/R", "turn"),
                    ("R stick U/D", "size"), ("L stick U/D", "push / pull"),
                    ("L stick L/R", "move left / right"), ("R A", "highlight part"),
                    ("R B", "pin label"), ("LAYER ROW", "replace active layer"),
                    ("RESET ALL", "skeleton / default size") };
                handLines = new[] {
                    ("Index pinch", "pull pointed part"), ("R mid pinch", "move that part"),
                    ("Both index", "size held part"), ("Both middle", "move / size body"),
                    ("Point + pinch", "press row"), ("Touch row", "press it"), ("Palm / MENU", "recover panel"),
                    ("LAYER ROW", "replace active layer"), ("RESET ALL", "skeleton / default size") };
            }
            m_ControlsForHands = hands;

            var lines = hands ? handLines : controllerLines;

            const float TitleClearance = PanelPadding + TitleSize * 1.3f;
            const float LineStep = 0.0165f;
            const float GroupGap = 0.010f;
            const float BottomPad = 0.016f;

            float height = TitleClearance + lines.Length * LineStep + GroupGap
                         + RowHeight * 3 + BottomPad + .006f;

            m_Panel = HoloFactory.Panel(m_Root, "WristPanel", Vector3.zero,
                                        new Vector2(PanelWidth, height), NeutralPanelPalette);
            m_Panel.Padding = PanelPadding;
            BlockThroughShots(new Vector2(PanelWidth, height));
            m_PanelHeight = height;

            m_Title = m_Panel.Title("CONTROLS", TitleSize);

            float top = height * 0.5f - TitleClearance;
            float left = -PanelWidth * 0.5f + SideMargin;

            for (int i = 0; i < lines.Length; i++)
            {
                float y = top - LineStep * (i + 0.5f);

                HoloFactory.Label(m_Panel.transform, lines[i].key,
                                  new Vector3(left, y, -0.004f), LabelSize,
                                  new Color(1f, 1f, 1f, 0.55f), TextAlignmentOptions.Left);

                HoloFactory.Label(m_Panel.transform, lines[i].what,
                                  new Vector3(left + SpanWidth, y, -0.004f), LabelSize,
                                  Color.white, TextAlignmentOptions.Right);
            }

            AddRow("BACK", new Vector2(SpanX, top - lines.Length * LineStep - GroupGap
                                              - RowHeight * 0.5f),
                   new Vector2(SpanWidth, ChipHeight),
                   activate: () => ShowPage(Page.Sources),
                   isOn: () => false,
                   accent: new Color(0.75f, 0.9f, 1f));

            AddRow("PANEL -",new Vector2(-.07f,-height*.5f+.040f),new Vector2(.12f,.022f),
                ()=>AdjustPanelScale(-.10f),()=>false);
            AddRow("PANEL +",new Vector2(.07f,-height*.5f+.040f),new Vector2(.12f,.022f),
                ()=>AdjustPanelScale(.10f),()=>false);
            AddRow("FPS BEEP",new Vector2(-.07f,-height*.5f+.016f),new Vector2(.12f,.022f),
                ()=>{var h=GetComponent<PerfHud>();if(h!=null)h.BeepBelow60=!h.BeepBelow60;},
                ()=>GetComponent<PerfHud>()?.BeepBelow60==true);
            AddRow("BUTTON HELP",new Vector2(.07f,-height*.5f+.016f),new Vector2(.12f,.022f),
                ()=>{var g=GetComponent<AnatomyControllerGuide>();if(g!=null)g.SetHelpVisible(!g.HelpVisible);},
                ()=>GetComponent<AnatomyControllerGuide>()?.HelpVisible==true);
            ApplyPanelTheme();ApplyVisibility();
        }

        /// <summary>
        /// Credits the atlas this app is built on, names the maker, and states the
        /// two things the body itself cannot: it is male, and this export has no
        /// vessel tree.
        /// </summary>
        void BuildAbout()
        {
            EnsureRoot();

            string[] lines =
            {
                "Anatomy — Corpus Atlas XR", "A Nebulytic XR app. Male atlas.", "Not for clinical decisions.", "",
                AnatomyEdition.Desktop ? "PCVR HIGHER-RES MODELS" : "ORIGINAL REGIONAL DETAIL",
                AnatomyEdition.Desktop ? "Higher-resolution desktop data." : "Reduced mesh resolution for",
                AnatomyEdition.Desktop ? "Performance depends on your PC." : "Quest 3 mobile performance.",
                "", "DATA  Z-Anatomy / CC BY-SA 4.0",
                "BodyParts3D / DBCLS", "CC BY-SA 2.1 Japan", "",
                "Sources, processing and licences:", "github.com/ajinkyagorad/",
                "z-anatomy-xr", "",
                "Source includes additional terms.", "See bundled DATA-LICENSES.md.", "", "Geometry: LibTessDotNet", "SGI Free Software License B 2.0"
            };

            const float TitleClearance = PanelPadding + TitleSize * 1.3f;
            const float LineStep = 0.0135f;
            const float GroupGap = 0.010f;
            const float BottomPad = 0.016f;

            float height = TitleClearance + lines.Length * LineStep + GroupGap
                         + RowHeight * 2 + BottomPad + .006f;

            m_Panel = HoloFactory.Panel(m_Root, "WristPanel", Vector3.zero,
                                        new Vector2(PanelWidth, height), NeutralPanelPalette);
            m_Panel.Padding = PanelPadding;
            BlockThroughShots(new Vector2(PanelWidth, height));
            m_PanelHeight = height;

            m_Title = m_Panel.Title("ABOUT", TitleSize);

            float top = height * 0.5f - TitleClearance;
            float left = -PanelWidth * 0.5f + SideMargin;

            for (int i = 0; i < lines.Length; i++)
            {
                if (string.IsNullOrEmpty(lines[i])) continue;
                float y = top - LineStep * (i + 0.5f);
                bool head = lines[i].StartsWith("DATA") || lines[i].StartsWith("LOW-RES") ||
                            lines[i].StartsWith("Anatomy —") || lines[i].StartsWith("A Nebulytic");
                HoloFactory.Label(m_Panel.transform, lines[i],
                                  new Vector3(left, y, -0.004f),
                                  head ? LabelSize : LabelSize * 0.92f,
                                  head ? Color.white : new Color(1f, 1f, 1f, 0.72f),
                                  TextAlignmentOptions.Left);
            }

            AddRow("BACK", new Vector2(SpanX, top - lines.Length * LineStep - GroupGap
                                              - RowHeight * 0.5f),
                   new Vector2(SpanWidth, ChipHeight),
                   activate: () => ShowPage(Page.Sources),
                   isOn: () => false,
                   accent: new Color(0.75f, 0.9f, 1f));

            ApplyPanelTheme();ApplyVisibility();
        }

        /// <summary>
        /// Positioned by the wrist, oriented by the head - see TrackWrist().
        ///
        /// The previous version parented the panel to the controller anchor with a fixed
        /// 180 degree yaw, which put it 90 degrees off and upside down: a Quest
        /// controller's local axes are not the wrist's, and the offset that looks right
        /// for one hand pose is wrong for every other. Guessing a corrective rotation only
        /// moves which pose is wrong. Billboarding removes the question.
        ///
        /// Created once and kept across page changes, so switching pages does not restart
        /// the damping and throw the panel across the room.
        /// </summary>
        void EnsureRoot()
        {
            if (m_Root != null) return;

            m_Root = new GameObject("WristMenu").transform;
            m_Root.SetParent(null, false);
            m_Root.localScale = Vector3.one * m_PanelScale;

            // Switched off at birth, not merely "set to the current visibility".
            //
            // Build finished with SetVisible(false), which early-returns when the state
            // already matches - and m_Visible starts false, so it returned without ever
            // deactivating anything. The panel was therefore live from the moment it was
            // built until the first time the palm happened to face the user, sitting at
            // the world origin because TrackWrist only runs while it is visible: a control
            // panel on the floor under your feet, with its row colliders switched on and
            // eating any ray that crossed them.
            m_Root.gameObject.SetActive(false);
        }

        /// <summary>Re-assert the panel's current visibility after a rebuild.</summary>
        void ApplyVisibility()
        {
            if (m_Root != null) m_Root.gameObject.SetActive(m_Visible);
        }

        /// <summary>
        /// The functional systems page: respiration, digestion and the rest, each drawing
        /// its parts from several of the source folders at once.
        ///
        /// Only systems that actually have parts get a row. A classifier over structure
        /// names is approximate by construction, and a row that isolates nothing is worse
        /// than no row - it reads as a broken control rather than as an empty category.
        /// The count is on every row for the same reason: "Respiratory 118" is a claim
        /// that can be checked against the body, and "Respiratory" is not.
        /// </summary>
        void BuildFunctional()
        {
            EnsureRoot();

            var present = new List<int>();
            var counts = new List<int>();

            for (int f = 0; f < AnatomyFunction.Count; f++)
            {
                int n = m_Viewer.FunctionalCount(f);
                if (n <= 0) continue;

                present.Add(f);
                counts.Add(n);
            }

            int rows = (present.Count + 1) / 2;
            const int ActionRows = 3;                  // coverage + all/none + back

            const float TitleClearance = PanelPadding + TitleSize * 1.3f;
            const float GroupGap = 0.010f;
            const float BottomPad = 0.016f;

            float height = TitleClearance + rows * RowHeight + GroupGap
                         + ActionRows * RowHeight + BottomPad;

            m_Panel = HoloFactory.Panel(m_Root, "WristPanel", Vector3.zero,
                                        new Vector2(PanelWidth, height), NeutralPanelPalette);
            m_Panel.Padding = PanelPadding;
            BlockThroughShots(new Vector2(PanelWidth, height));

            m_PanelHeight = height;
            m_Title = m_Panel.Title("SYSTEMS", TitleSize);

            float top = height * 0.5f - TitleClearance;

            for (int i = 0; i < present.Count; i++)
            {
                int fn = present[i];
                float y = top - RowHeight * (i / 2 + 0.5f);

                // The count small and dim after the name, so it fits a half-width chip and
                // reads as a quantity rather than as part of the name. <alpha> has no
                // closing form in TMP - writing </alpha> renders those eight characters
                // literally - so it is reset with <alpha=#FF> instead.
                AddRow(AnatomyFunction.NameOf(fn),
                       new Vector2(ColumnX(i % 2), y),
                       new Vector2(ColumnWidth, ChipHeight),
                       activate: () => m_Viewer.ToggleFunctional(fn),
                       isOn: () => m_Viewer.IsFunctionalOn(fn),
                       swatch: FunctionalColor(fn),
                       toggle: true);
            }

            float actionTop = top - rows * RowHeight - GroupGap;
            float RowY(int r) => actionTop - RowHeight * (r + 0.5f);



            // How much of the body the mapping actually accounts for, on the panel rather
            // than in a log nobody wearing a headset can read. This is the number that
            // says whether the feature works, so it is not hidden behind a debug flag.
            HoloFactory.Label(m_Panel.transform,
                              AnatomyLibrary.Ascii(m_Viewer.FunctionalSummary, 28),
                              new Vector3(-SpanWidth * 0.5f + 0.010f, RowY(0), -0.004f),
                              LabelSize * 0.95f, new Color(1f, 1f, 1f, 0.55f),
                              TextAlignmentOptions.Left);

            var half = new Vector2(ColumnWidth, ChipHeight);

            AddRow("ALL", new Vector2(ColumnX(0), RowY(1)), half,
                   activate: () => m_Viewer.SetAllFunctional(true),
                   isOn: () => false);

            AddRow("NONE", new Vector2(ColumnX(1), RowY(1)), half,
                   activate: () => m_Viewer.SetAllFunctional(false),
                   isOn: () => false);

            AddRow("BACK", new Vector2(SpanX, RowY(2)), new Vector2(SpanWidth, ChipHeight),
                   activate: () => ShowPage(Page.Sources),
                   isOn: () => false,
                   accent: new Color(0.75f, 0.9f, 1f));

            ApplyVisibility();
        }

        /// <summary>
        /// A hue per functional system. Deliberately not the source-folder palette: the
        /// whole point is that these groups cut across the folders, so borrowing a
        /// folder's colour would say the opposite of what the page is for.
        /// </summary>
        static Color FunctionalColor(int fn)
        {
            if (fn == AnatomyFunction.Unclassified) return new Color(0.45f, 0.45f, 0.48f);

            // Golden-ratio hue stepping, same reasoning as AnatomyPalette.Vibrant: the
            // largest minimum gap between successive hues of any constant step.
            float h = Mathf.Repeat(fn * 0.6180339887f + 0.11f, 1f);
            return Color.HSVToRGB(h, 0.55f, 0.95f);
        }

        /// <summary>
        /// Makes the panel itself stop a ray, instead of being a pane of glass with holes
        /// between the rows.
        ///
        /// Only the rows had colliders, so the gaps around them - the title bar, the
        /// margins, every gutter, and the whole of the CONTROLS page, which is nine
        /// reference lines and one button - let the ray straight through onto the body
        /// behind. Aiming at a control and missing it by three millimetres did not do
        /// nothing: it picked whatever organ was behind your own wrist, and the trigger
        /// pulled that out of the body. A panel you can shoot through is worse than no
        /// panel, because the miss is silent and the consequence is somewhere else.
        ///
        /// Carries a <see cref="WristRowTag"/> with no row: that is what tells the pick
        /// "the panel owns this input" while leaving nothing to activate, so the grab and
        /// the explode are blocked and no row fires.
        /// </summary>
        void BlockThroughShots(Vector2 size)
        {
            var box = m_Panel.gameObject.AddComponent<BoxCollider>();

            // Thin: the row volumes reach 18 mm in front of the glass, and a blocker as
            // deep as they are would be hit first at an oblique angle and steal presses
            // from the rows it is meant to sit behind.
            box.size = new Vector3(size.x, size.y, 0.004f);

            m_Panel.gameObject.AddComponent<WristRowTag>();
        }

        void AddRow(string text, Vector2 pos, Vector2 size, System.Action activate,
                    System.Func<bool> isOn, Color? swatch = null, Color? accent = null,
                    bool toggle = false, bool mark = true)
        {
            var chip = m_Panel.Chip(text, pos, size, fillAlpha: 0.22f);

            bool showMark = toggle && mark;
            float markW = showMark ? 0.030f : 0f;
            float left = swatch.HasValue ? 0.024f : 0.010f;
            float textX = -size.x * 0.5f + left;
            float textW = Mathf.Max(0.04f, size.x - left - markW - 0.006f);

            var label = HoloFactory.Label(chip.transform, text,
                                          new Vector3(textX, 0f, -0.004f),
                                          LabelSize, Color.white, TextAlignmentOptions.Left,
                                          new Vector2(textW, ChipHeight));
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.enableAutoSizing = true;
            label.fontSizeMin = 5.5f; label.fontSizeMax = LabelSize * 1000f;

            if (swatch.HasValue)
                HoloFactory.Orb(chip.transform, "Swatch",
                                new Vector3(-size.x * 0.5f + 0.011f, 0f, -0.004f),
                                SwatchSize, new HoloPalette(swatch.Value, swatch.Value * 0.3f,
                                                            swatch.Value, swatch.Value));

            TextMeshPro stateMark = null;
            if (showMark)
            {
                stateMark = HoloFactory.Label(chip.transform, "off",
                                              new Vector3(size.x * 0.5f - 0.004f, 0f, -0.004f),
                                              LabelSize * 0.78f,
                                              new Color(1f, 1f, 1f, 0.45f),
                                              TextAlignmentOptions.Right);
            }

            var row = new WristRow
            {
                Chip = chip, Label = label, Activate = activate, IsOn = isOn, Text = text,
                Accent = accent, Toggle = toggle, Size = size, StateMark = stateMark
            };

            // A collider per row, plus a tag so a hit on any child still resolves to the
            // row. Depth is generous: a paper-thin trigger volume is very hard to hit with
            // a hand-held ray at arm's length.
            //
            // The target is deliberately larger than the chip it is drawn as. A 21 mm chip
            // on a 24 mm pitch subtends about three degrees at the distance a wrist is
            // actually held, which is inside the aiming noise of both a controller and a
            // hand ray - and the 3 mm gutter between chips was a dead strip that swallowed
            // presses without any feedback to say why. Filling the pitch means every point
            // on the panel belongs to some row, so a press that looks on target is on
            // target.
            var box = chip.gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(size.x + Gutter * 0.5f, RowHeight, PokeDepth * 2f);

            chip.gameObject.AddComponent<WristRowTag>().Row = row;

            m_Rows.Add(row);
        }

        void Update()
        {
            if (m_Root == null) return;
            if (!m_Hands.HasInputFocus)
            {
                ClearHover();
                ClearPoke();
                m_RepeatRow = null;
                CancelDrag();
                if(m_QuickPanel!=null)m_QuickPanel.gameObject.SetActive(false);
                SetVisible(false);
                UpdatePalmHint(false);
                return;
            }

            // The first system arrives in about a second; the other eight stream
            // in behind it. Building on "any system exists" used to freeze the
            // panel on Skeletal alone until the user changed page.
            bool contextChanged=m_BuiltLearningMode!=m_Viewer.LearningMode ||
                m_BuiltAdultSelectionPending!=m_Viewer.AdultSelectionPending;
            bool dataChanged=!m_Viewer.RegionLoading &&
                (m_Viewer.SystemCount!=m_BuiltSystems||m_BuiltRegion!=m_Viewer.RegionRevision);
            if (m_Panel != null && (contextChanged || dataChanged))
            {
                bool sameDashboard=(m_Page==Page.Sources || m_Page==Page.Biomechanics) && m_BuiltLearningMode==m_Viewer.LearningMode &&
                    (m_Page==Page.Biomechanics || m_BuiltAdultSelectionPending==m_Viewer.AdultSelectionPending);
                m_BuiltLearningMode = m_Viewer.LearningMode;
                m_BuiltAdultSelectionPending = m_Viewer.AdultSelectionPending;
                m_BuiltSystems = m_Viewer.SystemCount;
                m_BuiltRegion = m_Viewer.RegionRevision;
                // Learning modes have stable controls. Adult layer callbacks resolve
                // source IDs live, so changing a region only refreshes state.
                // Rebuild only when the dataset changes, not on each anatomy load.
                if(sameDashboard)
                {
                    DisposeQuickPalette();
                    if(m_Viewer.LearningMode==AnatomyLearningMode.AdultAnatomy && m_MiniBody!=null)
                        m_MiniBody.GetComponent<AnatomySelectionGuide>()?.Build(m_Viewer);
                }
                if (!sameDashboard && (m_Page == Page.Sources || m_Page == Page.Functional || m_Page == Page.View || m_Page == Page.Controls))
                    ShowPage(m_Page, pulse: false);
            }

            bool usingHands = m_Hands.Left.Source == HandSource.Hand || m_Hands.Right.Source == HandSource.Hand;
            if (m_Page == Page.Controls && (m_Hands.Left.Tracked || m_Hands.Interaction.Tracked) &&
                usingHands != m_ControlsForHands) ShowPage(Page.Controls, pulse: false);

            // X toggles the existing panel independently of grip. A grip squeeze can
            // spread or transform anatomy, so releasing it must never also open a menu.
            UpdateQuickPalette();
            UpdateControllerToggle();
            UpdatePalmRecall(PalmRecallRaised());
            bool want = ForceVisible || m_Latched || QuickPaletteVisible;
            SetVisible(want);
            UpdatePalmHint(!want);

            if (!m_Visible)
            {
                ClearHover();
                ClearPoke();
                return;
            }

            TrackWrist();
            if (m_Grab != null && m_Grab.IsManipulatingBody)
            {
                if (m_MovingPanel || m_DragRow != null) CancelDrag();
                ClearHover();
                ClearPoke();
                m_RepeatRow = null;
                if (Time.unscaledTime >= m_NextVisualRefresh)
                { RefreshStates(); m_NextVisualRefresh = Time.unscaledTime + .10f; }
                UpdateDashboard();
                return;
            }
            UpdateHover();
            ApplyQuickHover();
            UpdatePoke();
            if(Time.unscaledTime >= m_NextVisualRefresh)
            { RefreshStates(); m_NextVisualRefresh=Time.unscaledTime+.10f; }
            UpdateDashboard();
            UpdateDrag();

            // Not while the left grip is also down: that pair is the two-handed body
            // gesture, and a right grip that is part of it must not also press whatever
            // row the ray was crossing at the time.
            bool bodyGesture = m_Hands.Left.GripHeld && m_Hands.Right.GripHeld;

            // Direct grip on the panel glass frame moves the dock without requiring the corner handle.
            if (m_Hover == null && !m_MovingPanel && m_DragRow == null && !bodyGesture &&
                m_Hands.InteractionGripPressed && m_Panel != null &&
                m_Viewer.Pick.Row != null && m_Viewer.Pick.Row.transform == m_Panel.transform)
            {
                m_FrameDragRow ??= new WristRow { Text = "Panel frame", Drag = StartPanelMove, Released = FinishPanelMove };
                BeginDrag(m_FrameDragRow);
                m_Hands.SeatPulse(m_Hands.InteractionNode);
            }

            // Trigger or grip, and the grip is not an accident.
            //
            // A row under the ray lights up, so the panel says "this one" - and then only
            // one of the two buttons under the hand did anything, while the other was
            // swallowed silently by the grab's Blocked verb. Pressing the wrong one and
            // getting a highlight but no action is indistinguishable from the panel being
            // broken, which is how it was reported. The grip has no other meaning while
            // the ray is on a row - it is deliberately absorbed there - so there is
            // nothing for it to conflict with, and a control surface being forgiving about
            // which finger pressed it costs nothing.
            if (m_Hover != null &&
                (m_Hands.InteractionTriggerPressed || (m_Hands.InteractionGripPressed && !bodyGesture)))
                Activate(m_Hover);
            if (m_RepeatRow != null)
            {
                bool held = m_RepeatRow == m_Hover && (m_Hands.Interaction.TriggerHeld ||
                    (m_Hands.Interaction.GripHeld && !bodyGesture));
                if (RowAvailable(m_RepeatRow) && (held || m_RepeatRow.Poked)) m_RepeatRow.WhileHeld?.Invoke(Time.unscaledDeltaTime);
                else m_RepeatRow = null;
            }
        }

        void UpdateControllerToggle()
        {
            if (!m_Hands.LeftPrimaryPressed) return;
            m_Latched = !m_Visible;
            if(m_Latched && m_Root!=null) RecenterPanel();
        }

        bool RowAvailable(WristRow row) => row!=null && (!row.RequiresIdleTopic || !m_Viewer.TopicNavigationBusy) && (!row.RequiresLoadedAnatomy ||
            (!m_Viewer.NavigationBusy && !m_Viewer.AdultSelectionPending && m_Viewer.GeometryReady && m_Viewer.SystemCount>0));

        void Activate(WristRow row)
        {
            if(!RowAvailable(row))return;
            if (row.Drag != null) BeginDrag(row);
            m_RepeatRow = row.WhileHeld != null ? row : null;
            row.Activate?.Invoke();
            m_Hands.SeatPulse(m_Hands.InteractionNode);
            AnatomySounds.Click();
        }

        // --- poking ----------------------------------------------------------

        /// <summary>
        /// How far either side of the panel a fingertip still counts as touching a row.
        /// One constant, used both for the ray collider's depth and for the poke test:
        /// two numbers meaning the same distance is how a ray and a touch end up
        /// disagreeing about where a button is.
        /// </summary>
        const float PokeDepth = 0.018f;

        [Tooltip("Seconds after a poke before another one can register.")]
        public float PokeCooldown = 0.20f;

        float m_PokeReadyAt;

        /// <summary>
        /// Touching a row with the right index fingertip presses it.
        ///
        /// A wrist panel is the one surface in this app that is already within reach, and
        /// aiming a ray at your own forearm is an awkward gesture with either input
        /// device - the hand holding the panel and the hand pointing at it are 30 cm
        /// apart, so the ray arrives at a steep angle across rows 21 mm tall. Touching it
        /// is what the shape of the thing suggests, it needs no button at all, and on the
        /// hand-tracking path it is the only press that does not depend on a pinch being
        /// recognised.
        ///
        /// Tested against the row rectangles directly rather than through physics: the
        /// fingertip is a point, the rows are known rectangles on a known plane, and a
        /// trigger-collider setup would need rigidbodies on a panel that is teleported by
        /// its own damping every frame.
        /// </summary>
        void UpdatePoke()
        {
            if(m_DragRow==null)for(int side=0;side<2;side++)
            {
                var state=side==0?m_Hands.Left:m_Hands.Right;
                if(!state.Tracked||state.InputSuppressed||state.Source!=HandSource.Hand)continue;
                var point=side==0?m_Hands.LeftPokeWorld:m_Hands.RightPokeWorld;
                foreach(var candidate in m_Rows)
                    if(candidate.Volume!=null&&candidate.Volume.enabled&&candidate.Volume.gameObject.activeInHierarchy&&candidate.Volume.bounds.SqrDistance(point)<.000004f)
                    {m_Hands.PreferInteractionHand(side==0);break;}
            }
            if (!m_Hands.Armed || !m_Hands.Interaction.Tracked || m_Hands.Interaction.InputSuppressed) { ClearPoke(); return; }

            Vector3 tip = m_Hands.InteractionPokeWorld;

            foreach (var row in m_Rows)
            {
                if (row.Chip == null || (!row.Chip.gameObject.activeInHierarchy && (row.Volume==null || !row.Volume.gameObject.activeInHierarchy)) || !row.CanPoke || m_DragRow != null) continue;

                Vector3 local = row.Chip.transform.InverseTransformPoint(tip);

                bool inside = Mathf.Abs(local.x) <= (row.Size.x + Gutter * 0.5f) * 0.5f &&
                              Mathf.Abs(local.y) <= RowHeight * 0.5f &&
                              local.z < 0f && local.z >= -PokeDepth;

                if(row.Volume!=null && row.Volume.enabled) inside |= row.Volume.bounds.SqrDistance(tip) < .000004f;

                if(row.PinchGrab && !m_Hands.Interaction.TriggerHeld && !m_Hands.Interaction.GripHeld)inside=false;

                // Keep a parked finger latched while unavailable: completion must not manufacture a new poke.
                if(!RowAvailable(row)){row.Poked=inside;continue;}

                // Entry only. A fingertip resting inside a row - which is exactly what
                // happens while reading the panel with the other hand nearby - would
                // otherwise fire the row on every frame it stayed there.
                if (inside && !row.Poked && Time.unscaledTime >= m_PokeReadyAt)
                {
                    m_PokeReadyAt = Time.unscaledTime + PokeCooldown;
                    row.Poked = true;
                    Activate(row);
                    return; // Activation may rebuild the page and its row collection.
                }

                row.Poked = inside;
            }
        }

        void ClearPoke()
        {
            foreach (var row in m_Rows) row.Poked = false;
        }

        /// <summary>
        /// Sits by the wrist, squares up to the head.
        ///
        /// Position is world-space rather than parented, so the panel does not inherit
        /// the controller's roll — a wrist rotates constantly while you read, and a
        /// parented panel rotates with it and is unreadable. Damped so it settles
        /// instead of jittering with tracking noise.
        /// </summary>
        bool m_AnchoredInSpace = true;
        bool m_PanelPlaced;
        bool m_MovingPanel;
        bool m_PanelMovedDuringGrab;
        Vector3 m_PanelMoveStartRoot;
        Quaternion m_PanelMoveStartRotation;
        WristRow m_FrameDragRow;
        float m_MoveDistance;
        Vector3 m_MoveOffset, m_MovePlanePoint;

        void ToggleAnchor() => RecenterPanel();

        public void RecenterPanel()
        {
            if (m_Root == null) return;
            if (m_MovingPanel || m_DragRow != null) CancelDrag();
            var head = HeadRig.FindHeadCamera();
            if (head == null) return;
            var forward=HeadRig.FlatForward(head.transform);
            m_Root.position=head.transform.position+forward*.80f-HeadRig.FlatRight(head.transform)*.40f-Vector3.up*.15f;
            m_Root.rotation=Quaternion.LookRotation((m_Root.position-head.transform.position).normalized,Vector3.up);
            m_Root.localScale=Vector3.one*m_PanelScale;
            m_PanelPlaced=true;m_AnchoredInSpace=true;m_Latched=true;
        }
        void TrackWrist()
        {
            // A pose is assigned once, or when the user explicitly calls the panel.
            if (!m_PanelPlaced) RecenterPanel();
        }
        Vector3 m_PanelGrabPosition;
        Quaternion m_PanelGrabRotation;
        XRNode m_PanelGrabNode;
        HandSource m_PanelGrabSource;
        Transform PanelGrabHand => m_Hands.InteractionAnchor != null ? m_Hands.InteractionAnchor : m_Hands.InteractionAim;
        void StartPanelMove(Vector3 point)
        {
            if(m_MovingPanel)return;
            var hand=PanelGrabHand;if(hand==null)return;
            m_MoveOffset=m_Root.position-point;
            m_PanelMoveStartRoot=m_Root.position;
            m_PanelMoveStartRotation=m_Root.rotation;
            m_PanelMovedDuringGrab=false;
            m_PanelGrabNode=m_Hands.InteractionNode;
            m_PanelGrabSource=m_Hands.Interaction.Source;
            m_PanelGrabPosition=hand.InverseTransformPoint(m_Root.position);
            m_PanelGrabRotation=Quaternion.Inverse(hand.rotation)*m_Root.rotation;
            m_MovingPanel=true;m_AnchoredInSpace=false;
        }
        void FinishPanelMove(){m_MovingPanel=false;m_AnchoredInSpace=true;}
        void FinishTitleMove() => FinishPanelMove();
        void MoveGrabbedPanel()
        {
            var hand=PanelGrabHand;if(hand==null)return;
            m_Root.SetPositionAndRotation(hand.TransformPoint(m_PanelGrabPosition),hand.rotation*m_PanelGrabRotation);
            if(Vector3.Distance(m_Root.position,m_PanelMoveStartRoot)>.006f ||
                Quaternion.Angle(m_Root.rotation,m_PanelMoveStartRotation)>2.0f)
                m_PanelMovedDuringGrab=true;
            if(m_Hands!=null && m_Hands.Interaction.Tracked && Mathf.Abs(m_Hands.Interaction.Stick.y)>.2f)
            {
                AdjustPanelScale(m_Hands.Interaction.Stick.y*.45f*Time.unscaledDeltaTime);
                m_PanelMovedDuringGrab=true;
            }
        }

        /// <summary>
        /// Hover the panel above an open palm, not through it. A tracked hand gives a
        /// measured palm; a controller still uses the grip offset, raised so the glass
        /// sits over the hand instead of crossing the knuckles.
        /// </summary>
        Vector3 PalmPanelTarget()
        {
            if (m_Hands.Left.Source == HandSource.Hand)
            {
                Vector3 palm = m_Hands.LeftPalmPositionWorld;
                Vector3 normal = m_Hands.LeftPalmNormalWorld;
                if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
                // Bottom edge on the palm, like a tablet standing on the hand.
                // The root is the panel centre, so lift by half the height
                // along world up (the glass stays upright).
                float rise = m_PanelHeight * 0.5f + 0.008f;
                return palm + normal.normalized * 0.022f + Vector3.up * rise;
            }

            if (m_Hands.LeftAnchor == null) return m_Root.position;
            return m_Hands.LeftAnchor.TransformPoint(
                new Vector3(0f, m_PanelHeight * 0.5f + 0.018f, 0.045f));
        }

        // Hand tracking retains palm reveal. Controllers use X, leaving grip for
        // anatomy manipulation. This keeps the existing panel and its row layout.
        bool m_Latched = true;
        bool m_PalmRecallReady;
        void UpdatePalmRecall(bool raised)
        {
            if (m_MovingPanel || m_DragRow != null || (m_Grab != null && m_Grab.IsManipulatingBody)) return;
            bool rising=raised && m_PalmRecallReady;
            m_PalmRecallReady=!raised;
            if(!m_Latched && rising){m_Latched=true;RecenterPanel();}
        }
        bool PalmRecallRaised()
        {
            if(m_MovingPanel||m_DragRow!=null||(m_Grab!=null&&m_Grab.IsManipulatingBody))return false;
            if(m_Hands.Left.Source!=HandSource.Hand||!m_Hands.Left.Tracked)return false;
            var head=HeadRig.FindHeadCamera();if(head==null||m_Hands.LeftAnchor==null)return false;
            return Vector3.Dot(m_Hands.LeftPalmNormalWorld,(head.transform.position-m_Hands.LeftAnchor.position).normalized)>FacingThreshold;
        }
        float m_InteractingUntil;

        bool PalmFacingUser()
        {
            if (ForceVisible || m_DragRow != null) return true;
            if (m_Hands.Left.Source == HandSource.Controller) return m_Latched;
            if (m_Latched) return true;
            var tag = m_Viewer.Pick.Row;
            if (m_Visible && tag != null && tag.transform.IsChildOf(m_Root))
                m_InteractingUntil=Time.unscaledTime+.8f;
            if (m_Visible && Time.unscaledTime<m_InteractingUntil) return true;
            if (!m_Hands.Left.Tracked) return false;

            var head = HeadRig.FindHeadCamera();
            if (head == null) return false;

            Vector3 toHead = (head.transform.position - m_Hands.LeftAnchor.position).normalized;

            // With a tracked hand the palm direction is measured, not assumed: it comes
            // from the wrist and knuckle POSITIONS (see HandGestures), which mean the same
            // thing under every runtime. With a controller there is nothing to measure and
            // the old approximation stands - the controller's up axis roughly follows the
            // back of the hand, so the palm faces the opposite way.
            Vector3 palm = m_Hands.Left.Source == HandSource.Hand
                ? m_Hands.LeftPalmNormalWorld
                : -m_Hands.LeftAnchor.up;

            float facing = Vector3.Dot(palm, toHead);

            // Once it is up it takes a more decisive turn away to put it down. A single
            // threshold on a value that moves with tracking noise chatters through the
            // middle of its range, and every flip here fires a haptic tick, drops the
            // hover and logs - so a wrist parked near the boundary buzzed continuously
            // and the panel was unusable at exactly the angle people hold it. PalmPad
            // answers the same problem with a dwell timer, and says so.
            return facing > (m_Visible ? FacingThreshold - FacingHysteresis : FacingThreshold);
        }

        void SetVisible(bool visible)
        {
            if (visible == m_Visible) return;
            if (!visible) CancelDrag();
            m_Visible = visible;
            m_Root.gameObject.SetActive(visible);

            // A warning used to be logged here, to settle whether a mispositioned panel
            // was a tracking fault or a placement fault. It fires on every turn of the
            // wrist, which is several times a minute of ordinary use - on Android that
            // is enough to get the log throttled, and a throttled log drops whichever
            // message actually mattered. The question it was asked to answer has been
            // answered; if it needs asking again it should be asked once, not forever.
            if (visible) m_Hands.Impulse(XRNode.LeftHand, 0.18f, 0.02f);
        }

        /// <summary>
        /// Which row the right-hand ray is on.
        ///
        /// Resolves through <see cref="WristRowTag"/> rather than comparing transforms:
        /// the glass chip's collider is not necessarily on the transform the panel
        /// builder hands back, so `info.transform == row.Chip.transform` was usually
        /// false even with the ray dead on the row.
        ///
        /// The nearest hit wins, and it only counts if that nearest hit is a row. The
        /// previous version used RaycastAll and took the nearest *row*, ignoring
        /// everything else the ray passed through - which meant rows could be clicked
        /// straight through the body and through extracted pieces sitting in front of
        /// the panel. A control surface held in your hand should be blocked by whatever
        /// is physically between the pointer and it, and blocked by nothing behind it;
        /// the nearest hit gives exactly that, and it does not allocate.
        /// </summary>
        void UpdateHover()
        {
            // The viewer's shared pick, not a fourth raycast of our own.
            //
            // It already applies exactly the rule this method used to implement - nearest
            // hit wins, and it only counts if that nearest hit is a row, so a row cannot
            // be clicked through the body or through a piece floating in front of the
            // panel. Reading it here means the menu and the grab can no longer disagree
            // about whether the ray is on the panel, which they did at any distance
            // between this method's old 2.5 m and the viewer's 3 m.
            var tag = m_Viewer.Pick.Row;
            WristRow hit = tag != null && m_Rows.Contains(tag.Row) ? tag.Row : null;

            if (hit == m_Hover) return;

            m_Hover = hit;
            if (m_Hover != null)
            {
                m_Hands.Impulse(m_Hands.InteractionNode, 0.09f, 0.012f);
                AnatomySounds.Hover();
            }
        }

        void ClearHover() => m_Hover = null;

        /// <summary>
        /// The panel root is deliberately unparented - it is positioned from the wrist
        /// and oriented from the head, so inheriting the controller's roll would make it
        /// unreadable. That also means nothing else owns it, and disabling or destroying
        /// the viewer used to leave a live control panel floating in the room.
        /// </summary>
        void OnDestroy()
        {
            DisposeQuickPalette();
            if (m_MiniMaterial != null) Destroy(m_MiniMaterial);
            if (m_Root != null) Destroy(m_Root.gameObject);
            if (m_Hint != null) Destroy(m_Hint);
        }

        // --- back-of-hand hint ----------------------------------------------

        GameObject m_Hint;
        WristRow m_HintRow;

        /// <summary>
        /// Tiny chip on the back of the left hand while the main panel is down, so
        /// the menu is findable without the glass crossing through the palm.
        /// </summary>
        void UpdatePalmHint(bool show)
        {
            if (!show || !m_Hands.Left.Tracked)
            {
                if (m_Hint != null && m_Hint.activeSelf) m_Hint.SetActive(false);
                return;
            }

            if (m_Hint == null) BuildPalmHint();
            if (m_Hint == null) return;

            if (!m_Hint.activeSelf) m_Hint.SetActive(true);

            Vector3 palm = m_Hands.Left.Source == HandSource.Hand
                ? m_Hands.LeftPalmPositionWorld
                : m_Hands.LeftAnchor.position;
            Vector3 back = m_Hands.Left.Source == HandSource.Hand
                ? -m_Hands.LeftPalmNormalWorld
                : m_Hands.LeftAnchor.up;

            m_Hint.transform.position = palm + back.normalized * 0.022f;

            var head = HeadRig.FindHeadCamera();
            if (head != null)
            {
                Vector3 away = m_Hint.transform.position - head.transform.position;
                if (away.sqrMagnitude > 1e-6f)
                    m_Hint.transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
            }

            var tag = m_Viewer.Pick.Row;
            bool hover = tag != null && tag.Row == m_HintRow;
            if (hover && (m_Hands.InteractionTriggerPressed || m_Hands.InteractionGripPressed))
            {
                RecenterPanel();
                m_Hands.SeatPulse(m_Hands.InteractionNode);
            }

            if (m_HintRow?.Chip?.GlassMaterial != null)
            {
                m_HintRow.Chip.GlassMaterial.SetFloat(HoloTheme.FillAlphaId, hover ? 0.50f : 0.22f);
                m_HintRow.Chip.GlassMaterial.SetFloat(HoloTheme.EdgeIntensityId, hover ? 2.4f : 1.2f);
            }
        }

        void BuildPalmHint()
        {
            m_Hint = new GameObject("PalmHint");
            var size = new Vector2(0.055f, 0.022f);
            var panel = HoloFactory.Panel(m_Hint.transform, "Hint", Vector3.zero, size, NeutralPanelPalette);
            panel.Padding = 0.004f;

            var box = panel.gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(size.x, size.y, 0.016f);

            var label = HoloFactory.Label(panel.transform, "MENU",
                                          Vector3.zero, 0.009f, Color.white,
                                          TextAlignmentOptions.Center);

            m_HintRow = new WristRow
            {
                Chip = panel, Label = label, Size = size,
                Activate = RecenterPanel,
                IsOn = () => false
            };
            panel.gameObject.AddComponent<WristRowTag>().Row = m_HintRow;
        }

        /// <summary>Row appearance follows state, so the panel is never stale.</summary>
        void RefreshStates()
        {
            if (m_TargetLabel != null)
            {
                string target=m_Viewer.PointedEntry?.name;
                string text=string.IsNullOrEmpty(target)?"Point at a part to select it":AnatomyLibrary.Ascii(target,int.MaxValue);
                if(m_TargetLabel.text!=text)m_TargetLabel.text=text;
            }
            foreach (var row in m_Rows)
            {
                bool on = row.IsOn != null && row.IsOn();
                bool available=RowAvailable(row);
                bool hovered = available && row == m_Hover;

                var mat = row.Chip.GlassMaterial;
                if (mat != null)
                {
                    // On and off have to read as two states at a glance. The old 0.30
                    // vs 0.12 fill was a tint change, not a status change, and every
                    // off toggle looked merely dim.
                    // Clear glass rows: off is a faint pane with a visible rim, on is lit.
                    mat.SetFloat(HoloTheme.FillAlphaId, !available ? PanelGlass.RowUnavailableAlpha : hovered ? PanelGlass.RowHoverAlpha : on ? PanelGlass.RowOnAlpha : PanelGlass.RowOffAlpha);
                    mat.SetFloat(HoloTheme.EdgeIntensityId, !available ? .12f : hovered ? 1.5f : on ? 1.0f : .38f);
                    mat.SetColor(HoloTheme.BaseColorId, on ? PanelGlass.RowOn : row.Slider ? PanelGlass.RowSlider : PanelGlass.RowOff);
                }

                // Dim only a toggle that is off. An action row has no off state, so
                // dimming it says "unavailable" about a control that is perfectly
                // available - see WristRow.Toggle.
                var lit = PanelInk;if(!available)lit.a*=.55f;
                row.Label.color = lit;
                if (row.StateMark != null)
                {
                    string mark = row.LayerIndex >= 0
                        ? m_Viewer.LayerState(row.LayerIndex) switch {
                            AnatomyLayerState.Active => "SOLID", AnatomyLayerState.Context => "FADE", _ => "OFF" }
                        : row.Choice ? (on ? "SEL" : "") : on ? "ON" : "OFF";
                    if(row.StateMark.text!=mark)row.StateMark.text=mark;
                    row.StateMark.color=lit;
                }
                // The colour row shows which mode is active, so one row does the work
                // of three and the panel stays short enough to read on a wrist.
                if (row.Text == "COLOUR")
                {
                    string mode = m_Viewer.Coloring switch
                    {
                        ColorMode.Solid => "SOLID",
                        ColorMode.Vibrant => "VIBRANT",
                        ColorMode.Density => "DENSITY",
                        _ => "X-RAY",
                    };
                    row.Label.text = m_Viewer.AdvancedEnabled ? $"COLOUR: {mode}" : "SOLID / REGION LAYERS";
                }

                if (row.Text == "ISOLATE PART") row.Label.text=m_Viewer.IsIsolated?"RELEASE ISOLATE":"ISOLATE PART";
                if (row.Text.StartsWith("OPACITY ")) row.Label.text=$"{row.Text} {Mathf.RoundToInt(m_Viewer.EffectiveOpacity*100)}%";
                if (row.Text == "SMALLER" || row.Text == "LARGER") row.Label.text=$"{row.Text} {m_Viewer.BodyHeight*100:F0}cm";
                if (row.Text == "CLIP")
                    row.Label.text = m_Viewer.AdvancedEnabled ? m_Viewer.ClipLabel : "CLIP (LAB)";

                if (row.Text == "ROOM")
                    row.Label.text = AnatomyEnvironment.Label;

                if (row.Text == "SYSTEMS" && m_Page != Page.Sources)
                    row.Label.text = m_Viewer.Filter == -1 ? "SYSTEMS..." : "SYSTEMS (FILTERED)";

                if (row.Text == "BY REGION")
                    row.Label.text = m_Viewer.ExtractByRegion ? "BY REGION" : "BY ORGAN";

                if (row.Text == "SHOW ALL")
                    row.Label.text = m_Viewer.ShowAllSystems
                        ? "SHOWING ALL"
                        : "SHOW ALL";
            }
        }

        /// <summary>
        /// Show only the layer the pointed-at structure belongs to.
        ///
        /// Reads PointedStructure, not the live hover. Pressing this row means aiming at
        /// the panel, which takes the ray off the body and clears the hover, so the old
        /// version read null every single time and the row did nothing at all.
        /// </summary>
        void FocusHovered()
        {
            var entry = m_Viewer.PointedEntry;
            if (entry == null) { m_Hands.ErrorBuzz(XRNode.RightHand); return; }

            // Isolate the pointed structure. Do not flip system visibility: FOCUS
            // used to turn everything off except the owner layer, which if the last
            // pick was a bone looked like "focus always starts on the skeleton".
            m_Viewer.FocusPointed();
            Debug.Log($"[Anatomy] focus on {entry.name}");
        }

        /// <summary>"4: Muscular system" -> "Muscular system".</summary>
        static string Short(string system)
        {
            int colon = system.IndexOf(':');
            return colon >= 0 && colon + 2 < system.Length
                ? system.Substring(colon + 2) : system;
        }

        /// <summary>
        /// The name as it goes on a half-width chip - about sixteen characters.
        ///
        /// Blind truncation at 22 used to turn "Nervous system & Sense organs" into
        /// "Nervous system & Sense", cut mid-phrase with nothing to say it had been cut.
        /// These names all carry a generic tail ("system", "organs", "of human body")
        /// that says nothing once they are stacked in a list under the heading ANATOMY,
        /// so the tail is what goes. Anything unrecognised still gets truncated, but
        /// visibly.
        /// </summary>
        static string RowLabel(string system)
        {
            string s = Short(system);
            return s switch
            {
                "Skeletal system" => "Skeletal",
                "Muscular insertions" => "Insertions",
                "Joints" => "Joints",
                "Muscular system" => "Muscular",
                "Cardiovascular system" => "Cardiovasc.",
                "Lymphoid organs" => "Lymphoid",
                "Nervous system & Sense organs" => "Nervous",
                "Visceral systems" => "Visceral",
                "Regions of human body" => "Regions",
                _ => s.Length > 16 ? s.Substring(0, 14) + ".." : s,
            };
        }
    }
}
