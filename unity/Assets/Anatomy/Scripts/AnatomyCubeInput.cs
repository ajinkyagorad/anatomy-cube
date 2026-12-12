using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Anatomy Cube input: a laser for the lens and the panel, the trigger or the grip for the
    /// body, sticks and face buttons for everything else.
    ///
    /// Why 0.2.1 jumped (owner field report, 31 Oct): the grip carry set the body's pose from
    /// the hand's YAW every frame, read from Transform.eulerAngles of the grip pose. That
    /// couples the body to every wrist twist about a pivot in the hand - the body swung (and
    /// orbited) around the controller - and an Euler yaw is unstable when the controller
    /// points steeply up or down: it flips by up to 180 degrees between frames, so the body
    /// teleported. The left stick also turned the body about the LENS, not about itself.
    ///
    /// Now every body motion is incremental and 1:1: each frame the body moves by exactly the
    /// hand's (or the ray point's) displacement since the last frame. Rotation and scale only
    /// ever come from the sticks or from two hands, about the body's own centre. A trigger
    /// press that does not travel past a dead zone (1.5 cm, 1.5 degrees) is a CLICK: it
    /// selects (spotlights) a structure and can never move the body. The self-test replays
    /// clicks, grips and drags and asserts exactly that.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        enum Hold { None, Lens, Panel, BodyRay, BodyGrip, Slider, Viewer, Prop, Monitor }

        sealed class HandCtl
        {
            public bool Left;
            public Hold Mode;
            public bool Box3;                  // round 16d: this hand holds box 3 on its own (not the row)
            public Vector3 Local;              // lens or panel in the aim frame
            public Quaternion RotLocal;        // a held viewer's content, in the holding hand's frame
            public float Dist;                 // body drag: distance along the ray
            public Vector3 LastPoint, LastGrip;
            public Vector3 PressPos, PressDir;
            public float PressTime;
            public bool Dragging, WasSelected;
            public bool ByGrip;                // round 10: held with the grip (released with the grip), not the trigger
            public VitProp Prop;               // SENSORS (0.2.42): the instrument this hand carries
            public LineRenderer Ray;
            public AnatomyCubeMenu.Button Hover, Held, TipButton;
            public AnatomyCubeMenu HoverMenu, HeldMenu;   // which menu the ray is on / holds a slider on
            public float HoverSince;
            public bool TouchTimeline;
            public int TouchTimelineFrame;
            public float TouchTimelineX;
            public string CellPointed;         // CELLULAR: the molecule or protein this ray points at (for the hover tick)
            // The body is hit only by its real structures (round 3: no invisible bounding box).
            // The ray test is a vertex scan, so it runs every few frames and on every press.
            public float BodyDist = float.MaxValue; public int BodyFrame = -100;
        }
        readonly HandCtl m_LeftCtl = new HandCtl { Left = true }, m_RightCtl = new HandCtl();
        bool m_TwoHand; Vector3 m_TwoMid; float m_TwoDist;

        public const float ClickMove = 0.015f, ClickAngle = 1.5f, ClickTime = 0.6f;
        public const float MinBodyScale = 0.1f, MaxBodyScale = 3f;

        XrHands m_Hands;
        XrHands Hands
        {
            get
            {
                if (m_Hands == null) m_Hands = GetComponent<XrHands>();
                if (m_Hands == null) m_Hands = gameObject.AddComponent<XrHands>();
                return m_Hands;
            }
        }

        AnatomyControllerGuide m_Guide;
        public bool GuideVisible => m_Guide != null && m_Guide.HelpVisible;
        void ToggleGuide() { if (m_Guide != null) m_Guide.SetHelpVisible(!m_Guide.HelpVisible); else Notify("no controller guide in this build", true); }

        void Awake()
        {
            m_Guide = GetComponent<AnatomyControllerGuide>();
            if (m_Guide != null)
            {
                m_Guide.LabelSource = GuideLabel; m_Guide.IconSource = GuideIcon; m_Guide.WordSource = GuideWord; m_Guide.SwatchSource = GuideSwatch;
                // Round 11 (owner: "re-skin the controller in a different anatomical theme"): ivory, like the bones.
                var skin = new Material(Shader.Find("Anatomy/CubeShell")) { name = "Controller bone skin" };
                skin.EnableKeyword("_FAST"); skin.SetColor("_Tint", new Color(0.93f, 0.89f, 0.8f, 1f)); skin.SetFloat("_Gloss", 22f); skin.SetFloat("_Spec", 0.25f);
                m_Guide.SkinOverride = skin;
                m_Guide.SetHelpVisible(true);
            }
        }

        // ---- direct touch (round 15) ------------------------------------------------------------
        // A fingertip (or a controller's tip) pressing a button: it must cross from at least 8 mm in front of the glass to the
        // glass (2 mm), so passing a hand behind or alongside a panel never presses anything. One press per crossing.
        // Round 16d (owner: "the panel buttons don't respond to hand touches ... not clean"): a quick poke moves several millimetres a
        // frame, so "8 mm in front on the PREVIOUS frame" missed most real presses. Now the tip ARMS once it has been in front of the
        // panel (8 mm - 20 cm) on its way in, presses at the button's own surface (4 mm), with 3 mm of grace around each button,
        // and re-arms only after it pulls back out.
        public const float TouchArm = 0.008f, TouchHit = 0.004f, TouchBehind = 0.03f;
        readonly Dictionary<(AnatomyCubeMenu, bool), float> m_TouchFront = new Dictionary<(AnatomyCubeMenu, bool), float>();
        readonly Dictionary<(AnatomyCubeMenu, bool), bool> m_TouchArmed = new Dictionary<(AnatomyCubeMenu, bool), bool>();
        public int TouchPresses { get; private set; }

        void UpdateTouch()
        {
            var hands = Hands; var cam = Camera.main; if (hands == null || cam == null || !Ready) return;
            Vector3 eye = cam.transform.position;
            foreach (var menu in new[] { m_HandMenu, m_Menu, m_Detail, m_Steps, m_TourCard, m_Watch, m_AddonPrompt })
            {
                if (menu == null || !menu.gameObject.activeInHierarchy || menu == m_Watch) continue;   // the watch has its own touch
                for (int side = 0; side < 2; side++)
                {
                    bool left = side == 0;
                    var st = left ? hands.Left : hands.Right;
                    if (!st.Tracked || (left && menu == m_HandMenu && !HandHosted)) continue;   // the hand that holds the hand menu cannot press it
                    Vector3 tip = left ? hands.LeftPokeWorld : hands.RightPokeWorld;
                    TouchStep(menu, left, tip, eye, left ? m_LeftCtl : m_RightCtl);
                }
            }
        }

        /// <summary>One fingertip against one panel this frame (also driven directly by the self-test).</summary>
        bool TouchStep(AnatomyCubeMenu menu, bool left, Vector3 tip, Vector3 eye, HandCtl ctl)
        {
            var b = menu.TouchProbe(tip, eye, out float front, out Vector2 local);
            var key = (menu, left);
            m_TouchFront[key] = front;
            if (menu == m_HandMenu && ctl.TouchTimeline)
            {
                bool continuous = Time.frameCount - ctl.TouchTimelineFrame <= 1;
                if (continuous && CellularActive && menu.CurrentPage == HandCellular && b == m_CellTimeline &&
                    front < TouchArm && front >= -TouchBehind && ctl.Mode == Hold.None)
                {
                    ctl.TouchTimelineFrame = Time.frameCount;
                    if (Mathf.Abs(local.x - ctl.TouchTimelineX) >= 0.0007f)
                    {
                        ctl.TouchTimelineX = local.x;
                        b.Set?.Invoke(Mathf.Clamp01((local.x - b.Rect.xMin) / b.Rect.width));
                    }
                    return true;
                }
                ctl.TouchTimeline = false;
            }
            bool armed = m_TouchArmed.TryGetValue(key, out bool a) && a;
            // Armed by being seen IN FRONT of this panel (8 mm - 20 cm) - never by sliding in from the side (front = MaxValue off the
            // panel) or coming up from behind; disarmed when it leaves, goes behind, or presses.
            if (front >= TouchArm && front < 0.2f) armed = true;
            else if (front >= 0.2f || front < -TouchBehind) armed = false;
            m_TouchArmed[key] = armed;
            if (b == null || !armed || front > TouchHit || front < -TouchBehind) return false;
            m_TouchArmed[key] = false;
            if (b == m_CellTimeline && CellularActive)
            {
                if (ctl.Mode != Hold.None) return false;
                ctl.TouchTimeline = true;
                ctl.TouchTimelineFrame = Time.frameCount;
                ctl.TouchTimelineX = local.x;
            }
            NotePress(tip);   // 0.2.63: where it was pressed (a locked film's GET ADD-ON card opens there)
            if (b.Kind == AnatomyCubeMenu.Kind.Slider) b.Set?.Invoke(Mathf.Clamp01((local.x - b.Rect.xMin) / Mathf.Max(b.Rect.width, 1e-4f)));
            else if (b.Click != null) b.Click();
            else return false;
            TouchPresses++;
            UiFeedback(true, tip, ctl);
            Hands.Impulse(left ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.4f, 0.03f);
            return true;
        }

        public bool Holding => m_LeftCtl.Mode == Hold.Lens || m_RightCtl.Mode == Hold.Lens;

        // ---- lens selection and the hand grid --------------------------------------------------
        // Owner, round 2: "when the CUBE is selected, the left joystick cycles the visualization
        // style; a grid on the hand with the three parameters." Click the lens (trigger, no
        // drag) to select it; grabbing selects it too; a click anywhere else deselects. While it
        // is selected, left stick X steps the value of the active row, Y picks the row.

        public bool LensSelected { get; private set; }
        public int GridRow { get; private set; }
        static readonly string[] GridRows = { "STYLE", "COLOUR", "TISSUE", "BODY" };   // round 16d: BODY = the skin (off / glass / solid)
        int m_StickX, m_StickY; float m_StickRepeat;

        /// <summary>
        /// Round 10 (owner: "trigger should select the cube; grip should grab/move/rotate ... the active component does not change
        /// when I grab the latest cube"): one ACTIVE box at a time - the lens or the enlarged / sequence box. The trigger
        /// selects it, the grip grabs it (and makes it active). The active one pulses white; the right stick sizes it.
        /// </summary>
        public bool ViewerActive { get; private set; }

        void SelectViewer()
        {
            if (LensSelected) { LensSelected = false; }
            if (!ViewerActive) Notify("BOX SELECTED: grip to move and turn it, right stick to size it", false);
            ViewerActive = true;
        }

        public void SelectLens(bool on)
        {
            if (on) ViewerActive = false;
            if (LensSelected == on) return;
            LensSelected = on;
            Notify(on ? "LENS SELECTED: left stick steps " + GridRows[GridRow] : "lens released", false);
        }

        int GridCount(int row) => row == 0 ? StyleNames.Length : row == 1 ? SegmentNames.Length : row == 2 ? Lenses.Length : SkinNames.Length;
        int GridValue(int row) => row == 0 ? Style : row == 1 ? Segment : row == 2 ? m_Lens : Skin;

        /// <summary>Step the active grid row's value (the left stick, or a test).</summary>
        public void GridStep(int d)
        {
            if (GridRow == 0) SetStyle(Style + d);
            else if (GridRow == 1) SetSegment(Segment + d);
            else if (GridRow == 2) SetLens(m_Lens + d);   // round 16d: no StopStory - TISSUE filters a running sequence's resting parts
            else SetSkin(Skin + d);
        }

        public void GridMoveRow(int d) { GridRow = ((GridRow + d) % 4 + 4) % 4; Notify("left stick steps " + GridRows[GridRow], false); }

        /// <summary>Round 16d (owner: "when the panel is there, the joystick shouldn't activate its menu ... only when the menu is
        /// hidden"): the stick grid works only with the hand menu closed and the big panel hidden.</summary>
        public bool MenusHidden => !HandOpen && !BigPanelShown;

        /// <summary>Left stick while the lens is selected: flick X to step, Y to change row; hold to repeat.</summary>
        void GridStick(Vector2 stick, float dt)
        {
            int x = stick.x > 0.6f ? 1 : stick.x < -0.6f ? -1 : 0, y = stick.y > 0.6f ? 1 : stick.y < -0.6f ? -1 : 0;
            // Round 16b (owner: "when I try to move the joystick, it should appear briefly and then go away"): the strip of the row
            // being stepped shows on this stick while it is pushed, and fades after it is let go.
            if (stick.sqrMagnitude > 0.04f) ShowPicker(0, GridRow + 1);
            if (x != m_StickX || y != m_StickY)
            {
                if (x != 0 && x != m_StickX) { GridStep(x); StepFeedback(0); }
                else if (y != 0 && y != m_StickY) { GridMoveRow(-y); StepFeedback(0); }
                m_StickX = x; m_StickY = y; m_StickRepeat = 0.45f;
                return;
            }
            if (x == 0) return;
            m_StickRepeat -= dt;
            if (m_StickRepeat <= 0f) { GridStep(x); StepFeedback(0); m_StickRepeat = 0.22f; }
        }

        /// <summary>The body's own centre (middle of its bounds), the pivot for turning and resizing.</summary>
        public Vector3 BodyCentre => BodyT.TransformPoint((m_BodyMin + m_BodyMax) * 0.5f);

        public void MoveBody(Vector3 delta) { if (m_Body != null) m_Body.position += delta; }

        /// <summary>Box 2 (with box 3 beside it) or the REMOTE box is the selected one: the sticks move it, not the body (round 16b).</summary>
        public bool BoxSelected => ViewerActive && (Remote || StoryZoomed) && m_Viewer != null && m_Viewer.gameObject.activeInHierarchy;
        public void MoveBox(Vector3 delta) { if (m_Viewer != null) m_Viewer.position += delta; }

        public void TurnBody(float degrees) { if (m_Body != null) m_Body.RotateAround(BodyCentre, Vector3.up, degrees); }

        // TURN BODY slider (round 4, owner: "a slider to change the 360 degree view orientation of the
        // skeleton"): 0 = facing you as placed by RECENTER, a full turn across the slider.
        float m_YawBase;
        public float BodyTurnFraction => m_Body == null ? 0f : Mathf.Repeat(m_Body.eulerAngles.y - m_YawBase, 360f) / 360f;
        public void SetBodyTurn(float f)
        {
            if (m_Body == null) return;
            float delta = Mathf.DeltaAngle(BodyTurnFraction * 360f, Mathf.Repeat(f, 1f) * 360f);   // wraps: dragging past an end keeps turning
            if (Mathf.Abs(delta) > 0.01f) TurnBody(delta);
        }
        static readonly List<float> s_TurnMarks = new List<float> { 0f, 0.25f, 0.5f, 0.75f, 1f };

        public void ScaleBody(float factor, Vector3 about)
        {
            if (m_Body == null) return;
            float old = m_Body.localScale.x, s = Mathf.Clamp(old * factor, MinBodyScale, MaxBodyScale);
            if (Mathf.Approximately(s, old)) return;
            m_Body.position = about + (m_Body.position - about) * (s / old);
            m_Body.localScale = Vector3.one * s;
            // Round 9: the lens scales with the body, so it keeps holding the same anatomy (a full-size lens on a small
            // body drew the whole chest at 5-10 FPS; on a bigger body the lens looked like it shrank). The lens keeps its
            // place on the body.
            var onBody = (m_Cube.position - about) * (s / old) + about;
            m_Cube.position = onBody;
            RequestedSize = Mathf.Clamp(RequestedSize * (s / old), MinSize * Mathf.Min(1f, s), MaxSize);
            m_Size = Mathf.Min(m_Size * (s / old), RequestedSize);
        }

        static float Stick(float v) => Mathf.Abs(v) < 0.25f ? 0f : Mathf.Sign(v) * (Mathf.Abs(v) - 0.25f) / 0.75f;

        void HandleInput(float dt)
        {
            // Keyboard (editor sessions are the only desk test there is).
            var arrows = DeskKeys.Arrows();
            if (arrows != Vector2.zero) m_Cube.position += new Vector3(arrows.x, arrows.y, 0f) * 0.4f * dt;
            if (DeskKeys.Held(DeskKey.E)) RequestedSize = Mathf.Min(MaxSize, RequestedSize + 0.2f * dt);
            if (DeskKeys.Held(DeskKey.F)) RequestedSize = Mathf.Max(MinSize, RequestedSize - 0.2f * dt);
            if (DeskKeys.Pressed(DeskKey.R) && m_Body != null) { RecenterBody(); PlaceCubeNearBody(); }
            if (Ready)
            {
                if (DeskKeys.Pressed(DeskKey.Tab)) SetLens(m_Lens + 1);
                if (DeskKeys.Pressed(DeskKey.Space)) ToggleSpotAtLens();
            }
            if (m_Body == null) return;
            // CELLULAR begin (0.3.0): the film has its own controls (AnatomyCubeCellularUi)
            if (CellularActive) { CellularInput(dt); return; }
            if (CellMapActive) { CellMapInput(dt); return; }   // BODY MAP (AnatomyCubeCellularMap)
            if (MechActive) { MechInput(dt); return; }   // CELLULAR-MECH
            // CELLULAR end

            // The lens rides with the body unless a hand holds it.
            Vector3 lensInBody = m_Body.InverseTransformPoint(m_Cube.position);
            Vector3 p0 = m_Body.position; Quaternion r0 = m_Body.rotation; float s0 = m_Body.localScale.x;

            var hands = Hands;
            UpdateTouch();   // round 15: fingertips press buttons by touch
            UpdateHand(m_LeftCtl, hands.Left, hands.LeftAim, hands.LeftAnchor, hands.LeftTriggerPressed, hands.LeftGripPressed, dt, m_RightCtl.Mode == Hold.BodyGrip);
            UpdateHand(m_RightCtl, hands.Right, hands.RightAim, hands.RightAnchor, hands.RightTriggerPressed, hands.RightGripPressed, dt, m_LeftCtl.Mode == Hold.BodyGrip);
            TwoHands(hands.LeftAnchor, hands.RightAnchor);
            TwoHandViewer(hands.LeftAnchor, hands.RightAnchor);
            TwoHandLens(hands.LeftAnchor, hands.RightAnchor);
            var hover = m_RightCtl.Hover ?? m_LeftCtl.Hover;
            if (m_Menu != null) m_Menu.SetHover(hover);
            if (m_HandMenu != null) m_HandMenu.SetHover(hover);
            if (m_Detail != null) m_Detail.SetHover(hover);
            if (m_Steps != null) m_Steps.SetHover(hover);
            if (m_Watch != null) m_Watch.SetHover(hover);
            if (m_TourCard != null) m_TourCard.SetHover(hover);
            if (m_AddonPrompt != null) m_AddonPrompt.SetHover(hover);

            // Free sticks. Left: X turns the body about its own centre, Y moves it away / closer.
            // Right: Y raises / lowers the body, X sizes the lens.
            // Round 16b (owner: "when I have selected the second cube or the third cube, when I move with the joystick, it still moves
            // the first thing ... rotating rotates all of them, but moving should move only the selected cube"): with a box selected,
            // push / pull and raise / lower move that box (box 3 keeps its place beside box 2), the right stick sizes it; turning
            // still turns the body and the boxes together.
            bool box = BoxSelected;
            if (m_LeftCtl.Mode == Hold.None && LearnOpen) LearnStick(hands.Left.Stick, dt);
            else if (m_LeftCtl.Mode == Hold.None && LensSelected && MenusHidden) GridStick(hands.Left.Stick, dt);
            else if (m_LeftCtl.Mode == Hold.None)
            {
                float x = Stick(hands.Left.Stick.x), y = Stick(hands.Left.Stick.y);
                if (x != 0f) TurnBody(x * 90f * dt);
                if (y != 0f) { if (box) MoveBox(HeadForward() * y * 0.8f * dt); else MoveBody(HeadForward() * y * 0.8f * dt); }
            }
            if (m_RightCtl.Mode == Hold.None)
            {
                float x = Stick(hands.Right.Stick.x), y = Stick(hands.Right.Stick.y);
                if (y != 0f) { if (box) MoveBox(Vector3.up * y * 0.6f * dt); else MoveBody(Vector3.up * y * 0.6f * dt); }
                // A selected box: the right stick sizes it. During a sequence it otherwise scrubs it like a video (round 4); else it
                // sizes the lens.
                // Round 16d (owner: "I move the joystick ... it stops the video and resets the play"): the stick no longer scrubs a
                // sequence (the timeline on the menu does); during one it only sizes a selected box.
                if (x != 0f && box && !RemoteLocked) RemoteEdge = Mathf.Clamp(RemoteEdge * (1f + x * 0.9f * dt), 0.2f, 1.2f);
                else if (x != 0f && !m_StoryActive) RequestedSize = Mathf.Clamp(RequestedSize * (1f + x * 0.9f * dt), MinSize, MaxSize);
            }

            if (!Holding && (m_Body.position != p0 || m_Body.rotation != r0 || !Mathf.Approximately(m_Body.localScale.x, s0)))
                m_Cube.position = m_Body.TransformPoint(lensInBody);

            if (!Ready) return;
            // Round 16: a stick that moves says what it does, by the controller (the owner could not tell).
            if (m_LeftCtl.Mode == Hold.None && !(LensSelected && MenusHidden) && !LearnOpen && hands.Left.Stick.sqrMagnitude > 0.25f) StickHint(0, StickWords(0));
            if (m_RightCtl.Mode == Hold.None && hands.Right.Stick.sqrMagnitude > 0.25f) StickHint(1, StickWords(1));
            // Round 16c (owner: "there's like multiple buttons for the same thing ... make it coherent"): ONE control per job.
            //   trigger: select (the lens, a box, a button)      grip: hold (the lens, a box, a panel, the body)
            //   left stick, lens selected: its look - STYLE, COLOUR, TISSUE (the strip above the stick); otherwise turn / move the body
            //   right stick: raise the body; left / right sizes the lens (a held lens: its own stick sizes and pushes it)
            //   X: the lens shape.  Y, A, B: free (they used to repeat the tissue, the style, the spotlight and the size).
            if (hands.LeftPrimaryPressed && !m_StoryActive) { NextShape(); ShowPicker(0, 0); StepFeedback(0); }   // no lens in a sequence: X never stops it
            // Round 16d (owner: "what does Y do? ... a way into and out of HOW IT WORKS on the controller"): Y opens the LEARN strip on
            // the left stick - EXPLORE (no sequence) and every sequence; rest on one for a moment and it plays, EXPLORE ends it.
            if (hands.LeftSecondaryPressed) { if (PickerShown && m_PickerRow == LearnRow) m_PickerUntil = 0f; else OpenLearn(); StepFeedback(0); }
        }

        Vector3 HeadForward()
        {
            var cam = Camera.main;
            Vector3 f = cam != null ? Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up) : Vector3.forward;
            return f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        }

        /// <summary>
        /// Both hands holding the remote viewer (two triggers, or two pinches): the hand distance
        /// resizes it, the midpoint carries it (round 4, owner: "grab the remote viewer ... and scale
        /// down using two pinch hands").
        /// </summary>
        /// <summary>
        /// Round 13 (owner: hands could not move or size the lens; a hand has no stick): both hands holding the lens (two pinches,
        /// or two grips) - the midpoint carries it, the hand distance sizes it (the frame budget still caps how big it gets).
        /// </summary>
        void TwoHandLens(Transform lg, Transform rg)
        {
            if (m_LeftCtl.Mode != Hold.Lens || m_RightCtl.Mode != Hold.Lens || lg == null || rg == null) { m_TwoLens = false; return; }
            Vector3 mid = (lg.position + rg.position) * 0.5f; float d = Vector3.Distance(lg.position, rg.position);
            if (m_TwoLens)
            {
                m_Cube.position += mid - m_TwoLensMid;
                if (m_TwoLensDist > 0.02f && d > 0.02f) RequestedSize = Mathf.Clamp(RequestedSize * d / m_TwoLensDist, MinSize, MaxSize);
            }
            else { m_LeftCtl.Dragging = m_RightCtl.Dragging = true; SelectLens(true); }
            m_TwoLens = true; m_TwoLensMid = mid; m_TwoLensDist = d;
        }
        bool m_TwoLens; Vector3 m_TwoLensMid; float m_TwoLensDist;
        public bool LensTwoHanded => m_TwoLens;

        void TwoHandViewer(Transform lg, Transform rg)
        {
            if (m_LeftCtl.Mode != Hold.Viewer || m_RightCtl.Mode != Hold.Viewer || lg == null || rg == null || RemoteLocked) { m_TwoViewer = false; return; }
            float d = Vector3.Distance(lg.position, rg.position);
            if (m_TwoViewer && m_TwoViewerDist > 0.02f && d > 0.02f)
                RemoteEdge = Mathf.Clamp(RemoteEdge * d / m_TwoViewerDist, 0.15f, 1.5f);
            m_TwoViewer = true; m_TwoViewerDist = d;
        }
        bool m_TwoViewer; float m_TwoViewerDist;
        public bool ViewerTwoHanded => m_TwoViewer;

        /// <summary>Both grips: the midpoint carries the body 1:1 and the hand distance resizes it. No rotation.</summary>
        void TwoHands(Transform lg, Transform rg)
        {
            if (m_LeftCtl.Mode != Hold.BodyGrip || m_RightCtl.Mode != Hold.BodyGrip || lg == null || rg == null) { m_TwoHand = false; return; }
            Vector3 mid = (lg.position + rg.position) * 0.5f; float d = Vector3.Distance(lg.position, rg.position);
            if (m_TwoHand)
            {
                MoveBody(mid - m_TwoMid);
                if (m_TwoDist > 0.02f && d > 0.02f) ScaleBody(d / m_TwoDist, mid);
            }
            m_TwoHand = true; m_TwoMid = mid; m_TwoDist = d;
        }

        void UpdateHand(HandCtl h, XrHands.HandState state, Transform aim, Transform grip, bool triggerPressed, bool gripPressed, float dt, bool otherGripping)
        {
            bool byHand = state.Source == HandSource.Hand;   // a tracked hand: index pinch = trigger, middle pinch = grip
            bool tracked = state.Tracked && aim != null;
            if (h.Ray == null) h.Ray = MakeRay(h.Left ? "Left cube ray" : "Right cube ray");
            if (!tracked) { h.Mode = Hold.None; h.Ray.enabled = false; return; }

            var ray = new Ray(aim.position, aim.forward);
            AnatomyCubeMenu.Button button = null; float menuDist = float.MaxValue; bool onPanel = false;
            AnatomyCubeMenu hitMenu = null;
            if (m_Menu != null && m_Menu.Raycast(ray, out button, out float md, out onPanel)) { menuDist = md; if (onPanel) hitMenu = m_Menu; }
            // The tour's card.
            if (TourActive && m_TourCard != null && m_TourCard.Raycast(ray, out var tb, out float tdist, out bool onCard) && onCard && (!onPanel || tdist < menuDist))
            { button = tb; menuDist = tdist; onPanel = true; hitMenu = m_TourCard; }
            // The STEPS strip beside the caption.
            if (m_Steps != null && m_Steps.gameObject.activeSelf && m_Steps.Raycast(ray, out var sb2, out float sd2, out bool onSteps) && onSteps && (!onPanel || sd2 < menuDist))
            { button = sb2; menuDist = sd2; onPanel = true; hitMenu = m_Steps; }
            // SENSORS: the vitals monitor beside the body.
            if (m_Monitor != null && m_Monitor.gameObject.activeSelf && m_Monitor.Raycast(ray, out var mb2, out float mdist, out bool onMon) && onMon && (!onPanel || mdist < menuDist))
            { button = mb2; menuDist = mdist; onPanel = true; hitMenu = m_Monitor; }
            // The tissue DETAIL strip beside the panel.
            if (m_Detail != null && DetailOpen && m_Detail.Raycast(ray, out var db, out float dd, out bool onDetail) && onDetail && (!onPanel || dd < menuDist))
            { button = db; menuDist = dd; onPanel = true; hitMenu = m_Detail; }
            // The hand menu rides on the LEFT controller: only the right ray points at it.
            if (HandMenuRayable(h) && m_HandMenu.Raycast(ray, out var hb, out float hd, out bool onHand) && onHand && (!onPanel || hd < menuDist))   // (0.2.63: either ray on the main panel)
            { button = hb; menuDist = hd; onPanel = true; hitMenu = m_HandMenu; }
            AddonPromptRay(ray, ref button, ref menuDist, ref onPanel, ref hitMenu);   // 0.2.63: the GET ADD-ON card at a pressed locked film
            if (!h.Left && m_Watch != null && m_Watch.gameObject.activeSelf && m_Watch.Raycast(ray, out var wb, out float wd, out bool onWatch) && onWatch && (!onPanel || wd < menuDist))
            { button = wb; menuDist = wd; onPanel = true; hitMenu = m_Watch; }
            float lensDist = (m_StoryActive || m_Cube == null) ? float.MaxValue : LensRay(ray, grip);
            if (triggerPressed || m_Frame - h.BodyFrame >= 4) { h.BodyDist = BodyRay(ray); h.BodyFrame = m_Frame; }
            float bodyDist = h.BodyDist;
            float viewerDist = ViewerRay(ray);
            // SENSORS: an instrument (the thermal camera, the probe) under the ray is picked up before the body or a box.
            float propDist = VitalsPropRay(ray, out var propHit);
            // A menu under the ray always wins, even behind the remote viewer or the body: the
            // controls can never be locked away (round 4).
            bool menuFirst = onPanel;
            bool propFirst = !menuFirst && propHit != null && propDist <= Mathf.Min(viewerDist, bodyDist) + 0.05f;
            if (propFirst) { viewerDist = float.MaxValue; bodyDist = float.MaxValue; }
            bool viewerFirst = !menuFirst && viewerDist < Mathf.Min(lensDist, bodyDist);
            bool lensFirst = !menuFirst && !viewerFirst && !LensHidden && lensDist < float.MaxValue;
            bool bodyFirst = !menuFirst && !lensFirst && !viewerFirst && bodyDist < float.MaxValue;

            switch (h.Mode)
            {
                case Hold.Lens:
                    if (h.ByGrip ? !state.GripHeld : !state.TriggerHeld)
                    {
                        // A click on the lens (no drag) selects it, or releases a selected one.
                        if (!h.Dragging && Time.unscaledTime - h.PressTime < ClickTime) SelectLens(!h.WasSelected);
                        h.Mode = Hold.None; break;
                    }
                    if (!h.Dragging)
                    {
                        if ((aim.position - h.PressPos).magnitude <= ClickMove && Vector3.Angle(aim.forward, h.PressDir) <= ClickAngle) break;
                        // Past the dead zone: carry it from where it is now (no jump), and it is selected.
                        h.Dragging = true; SelectLens(true);
                        h.Local = Quaternion.Inverse(aim.rotation) * (m_Cube.position - aim.position);
                    }
                    // Stick Y pushes the lens along the ray or pulls it in; stick X resizes it (round 16c: A / B no longer repeat that).
                    if (Mathf.Abs(state.Stick.y) > 0.25f) h.Local *= Mathf.Clamp(1f + state.Stick.y * 1.4f * dt, 0.5f, 1.5f);
                    float dist = h.Local.magnitude;
                    if (dist < 0.05f) h.Local = h.Local.normalized * 0.05f; else if (dist > 3f) h.Local = h.Local.normalized * 3f;
                    if (Mathf.Abs(state.Stick.x) > 0.25f) RequestedSize = Mathf.Clamp(RequestedSize * (1f + state.Stick.x * 0.9f * dt), MinSize, MaxSize);
                    if (!m_TwoLens) m_Cube.position = aim.position + aim.rotation * h.Local;   // two hands: TwoHandLens carries and sizes it
                    else h.Local = Quaternion.Inverse(aim.rotation) * (m_Cube.position - aim.position);   // no jump when one hand lets go
                    break;

                case Hold.Slider:
                    if (!state.TriggerHeld || h.Held == null) { h.Mode = Hold.None; h.Held = null; break; }
                    h.Held.Set?.Invoke((h.HeldMenu ?? m_Menu).SliderFraction(ray, h.Held));
                    break;

                case Hold.Viewer:
                    if ((h.ByGrip ? !state.GripHeld : !state.TriggerHeld) || RemoteLocked) { h.Mode = Hold.None; break; }
                    if (h.Box3) { if (SubCubeShown) MoveBox3To(aim.position + aim.rotation * h.Local); }   // box 3 on its own (round 16d)
                    else if (!m_TwoViewer) HoldViewer(aim, h.Local, HoldFrame(state, grip, aim), h.RotLocal, state.Stick, dt);   // two hands: TwoHandViewer resizes
                    break;

                case Hold.Prop:
                    if (h.ByGrip ? !state.GripHeld : !state.TriggerHeld) { DropProp(h); break; }
                    CarryProp(h, aim, state.Stick, dt);
                    break;

                case Hold.Monitor:
                    if ((h.ByGrip ? !state.GripHeld : !state.TriggerHeld) || m_Monitor == null) { h.Mode = Hold.None; break; }
                    m_Monitor.transform.position = aim.position + aim.rotation * h.Local; m_MonitorMoved = true;
                    FaceMonitor();
                    break;

                case Hold.Panel:
                    if (h.ByGrip ? !state.GripHeld : !state.TriggerHeld) { h.Mode = Hold.None; break; }
                    m_Menu.transform.position = aim.position + aim.rotation * h.Local;
                    var cam = Camera.main;
                    if (cam != null) m_Menu.transform.rotation = Quaternion.LookRotation(m_Menu.transform.position - cam.transform.position, Vector3.up);
                    break;

                case Hold.BodyRay:
                    if (!state.TriggerHeld)
                    {
                        // Released inside the dead zone: a click. It selects, it never moves.
                        if (!h.Dragging && Time.unscaledTime - h.PressTime < ClickTime) ClickBody(ray);
                        h.Mode = Hold.None; break;
                    }
                    if (!h.Dragging)
                    {
                        if ((aim.position - h.PressPos).magnitude > ClickMove || Vector3.Angle(aim.forward, h.PressDir) > ClickAngle)
                        {
                            // Start from where the ray is NOW, so crossing the dead zone is not a jump.
                            h.Dragging = true; h.LastPoint = aim.position + aim.forward * h.Dist;
                        }
                        break;
                    }
                    {
                        float sy = Stick(state.Stick.y), sx = Stick(state.Stick.x);
                        if (sy != 0f) h.Dist = Mathf.Clamp(h.Dist * (1f + sy * 1.4f * dt), 0.2f, 6f);
                        var p = aim.position + aim.forward * h.Dist;
                        MoveBody(p - h.LastPoint); h.LastPoint = p;
                        if (sx != 0f) TurnBody(sx * 90f * dt);
                    }
                    break;

                case Hold.BodyGrip:
                    if (!state.GripHeld || grip == null) { h.Mode = Hold.None; break; }
                    if (!otherGripping)
                    {
                        MoveBody(grip.position - h.LastGrip);
                        float sx = Stick(state.Stick.x), sy = Stick(state.Stick.y);
                        if (sx != 0f) TurnBody(sx * 90f * dt);
                        if (sy != 0f) ScaleBody(1f + sy * 0.8f * dt, BodyCentre);
                    }
                    h.LastGrip = grip.position;
                    break;

                default:
                    if (triggerPressed)
                    {
                        if (menuFirst && button != null) UiFeedback(true, ray.GetPoint(menuDist), h);
                        if (menuFirst && button != null && button.Kind == AnatomyCubeMenu.Kind.Slider)
                        {
                            h.Mode = Hold.Slider; h.Held = button; h.HeldMenu = hitMenu; button.Set?.Invoke(hitMenu.SliderFraction(ray, button));
                        }
                        else if (propFirst)
                        {
                            h.ByGrip = false; GrabProp(h, propHit, aim); UiFeedback(true, ray.GetPoint(propDist), h);
                        }
                        else if (menuFirst && button == null && hitMenu == m_Monitor)
                        {
                            h.ByGrip = false; h.Mode = Hold.Monitor; h.Local = Quaternion.Inverse(aim.rotation) * (m_Monitor.transform.position - aim.position);
                            UiFeedback(true, ray.GetPoint(menuDist), h);
                        }
                        else if (viewerFirst && byHand)
                        {
                            // Round 13 (owner: "I'm unable to move the cube using hand"): a hand's pinch grabs the box too.
                            SelectViewer(); h.ByGrip = false; h.Box3 = RayOnBox3(ray); UiFeedback(true, h.Box3 ? SubCubeCentre : ViewerPosition, h);
                            h.Mode = Hold.Viewer; h.Local = Quaternion.Inverse(aim.rotation) * ((h.Box3 ? SubCubeCentre : ViewerPosition) - aim.position);
                            h.RotLocal = Quaternion.Inverse(HoldFrame(state, grip, aim)) * ViewerContentRotation;
                        }
                        else if (viewerFirst) { SelectViewer(); UiFeedback(true, ViewerPosition, h); }   // the trigger selects the box; the grip grabs it
                        else if (menuFirst && button != null)
                        {
                            if (button.Drag && hitMenu == m_Menu) { h.ByGrip = false; h.Mode = Hold.Panel; h.Local = Quaternion.Inverse(aim.rotation) * (m_Menu.transform.position - aim.position); }
                            else button.Click?.Invoke();
                        }
                        // Round 9 (owner: "I cannot move the panel just by grabbing anywhere on the panel"): any part of the
                        // glass that is not a button picks the panel up, as the title does.
                        else if (menuFirst && button == null && (hitMenu == m_Menu || hitMenu == m_Detail || (hitMenu == m_HandMenu && HandHosted)))
                        {
                            h.ByGrip = false; h.Mode = Hold.Panel; h.Local = Quaternion.Inverse(aim.rotation) * (m_Menu.transform.position - aim.position);
                            UiFeedback(true, ray.GetPoint(menuDist), h);
                        }
                        else if (lensFirst && byHand)
                        {
                            // Round 13 (owner: "I'm unable to move the cube using hand. Why?"): with a hand the grab was the MIDDLE-finger
                            // pinch (the grip), which nobody finds; the natural index pinch only selected. Now the pinch takes the lens:
                            // released where it was pressed it selects / releases (as before), moved past the dead zone it carries it.
                            h.ByGrip = false; h.Mode = Hold.Lens; h.Dragging = false; h.WasSelected = LensSelected; UiFeedback(true, m_Cube.position, h);
                            h.PressPos = aim.position; h.PressDir = aim.forward; h.PressTime = Time.unscaledTime;
                            h.Local = Quaternion.Inverse(aim.rotation) * (m_Cube.position - aim.position);
                        }
                        else if (lensFirst) { SelectLens(!LensSelected); UiFeedback(true, m_Cube.position, h); }   // the trigger selects (or releases) the lens; the grip grabs it
                        else if (bodyFirst)
                        {
                            h.Mode = Hold.BodyRay; h.Dragging = false; h.Dist = Mathf.Max(bodyDist, 0.2f); SelectLens(false);
                            h.PressPos = aim.position; h.PressDir = aim.forward; h.PressTime = Time.unscaledTime;
                        }
                        else if (!menuFirst) { SelectLens(false); if (SpotId > 0) { SetSpot(0); Notify("spotlight released", false); } }
                    }
                    if (h.Mode == Hold.None && gripPressed && grip != null)
                    {
                        h.ByGrip = true;
                        // Round 10 (owner: "panels cannot be grabbed and moved ... grip grabs/moves panels"): the grip on any
                        // panel glass (button or not) picks the panel up; on a box it grabs the box; elsewhere it carries the body.
                        if (propFirst) { GrabProp(h, propHit, aim); UiFeedback(true, ray.GetPoint(propDist), h); }
                        else if (menuFirst && hitMenu == m_Monitor && m_Monitor != null)
                        {
                            h.Mode = Hold.Monitor; h.Local = Quaternion.Inverse(aim.rotation) * (m_Monitor.transform.position - aim.position);
                            UiFeedback(true, ray.GetPoint(menuDist), h);
                        }
                        else if (menuFirst && (hitMenu == m_Menu || hitMenu == m_Detail || (hitMenu == m_HandMenu && HandHosted)))
                        {
                            h.Mode = Hold.Panel; h.Local = Quaternion.Inverse(aim.rotation) * (m_Menu.transform.position - aim.position);
                            UiFeedback(true, ray.GetPoint(menuDist), h);
                        }
                        else if (viewerFirst)
                        {
                            SelectViewer(); h.Box3 = RayOnBox3(ray); UiFeedback(true, h.Box3 ? SubCubeCentre : ViewerPosition, h);
                            h.Mode = Hold.Viewer; h.Local = Quaternion.Inverse(aim.rotation) * ((h.Box3 ? SubCubeCentre : ViewerPosition) - aim.position);
                            h.RotLocal = Quaternion.Inverse(HoldFrame(state, grip, aim)) * ViewerContentRotation;
                        }
                        else if (lensFirst)
                        {
                            SelectLens(true); UiFeedback(true, m_Cube.position, h);
                            h.Mode = Hold.Lens; h.Dragging = true; h.WasSelected = true; h.PressTime = Time.unscaledTime;
                            h.Local = Quaternion.Inverse(aim.rotation) * (m_Cube.position - aim.position);
                        }
                        else { h.Mode = Hold.BodyGrip; h.LastGrip = grip.position; }
                    }
                    break;
            }

            // The ray: white on the panel, yellow on the lens, green on the body, faint otherwise.
            float end = h.Mode == Hold.Lens || h.Mode == Hold.Prop ? h.Local.magnitude : h.Mode == Hold.BodyRay ? h.Dist : propFirst ? propDist
                : Mathf.Min(menuFirst ? menuDist : viewerFirst ? viewerDist : lensFirst ? lensDist : bodyFirst ? bodyDist : 2.5f, 2.5f);
            if (end >= float.MaxValue || end <= 0f) end = 1.2f;
            Color c = h.Mode == Hold.Lens ? new Color(1f, .85f, .3f, 1f) : h.Mode == Hold.BodyRay ? new Color(.5f, 1f, .6f, 1f)
                    : menuFirst ? new Color(1f, 1f, 1f, .9f) : viewerFirst ? new Color(.3f, .9f, 1f, .9f) : lensFirst ? new Color(1f, .85f, .3f, .9f)
                    : bodyFirst ? new Color(.5f, 1f, .6f, .6f) : new Color(.5f, .9f, 1f, .35f);
            h.Ray.enabled = true;
            h.Ray.SetPosition(0, ray.origin); h.Ray.SetPosition(1, ray.GetPoint(end));
            h.Ray.startColor = c; h.Ray.endColor = new Color(c.r, c.g, c.b, c.a * 0.4f);
            var hoverNow = menuFirst ? button : null;
            if (hoverNow != null && hoverNow != h.Hover && hoverNow.Click != null) UiFeedback(false, ray.GetPoint(menuDist), h);
            h.Hover = hoverNow;
            h.HoverMenu = menuFirst ? hitMenu : null;
            UpdateTooltip(h, ray, menuDist);
        }

        void ClickBody(Ray ray)
        {
            if (!Ready || !m_IndexReady || m_StoryActive) return;
            int id = PickStructure(ray, out _);
            if (id == 0) { Notify(View == 2 ? "LENS ONLY view: switch to SKELETON or ALL MESHES to click structures" : "nothing under the ray", true); return; }
            if (id == SpotId) { SetSpot(0); Notify("spotlight released", false); }
            else SetSpot(id);
        }

        /// <summary>
        /// Distance along the ray to the first REAL structure it touches (world metres), MaxValue
        /// if it passes through empty space. Round 3: the 0.2.3 test was the body's bounding box, so
        /// a ray beside the head or between the legs "hit" an invisible cube.
        /// </summary>
        public float BodyRay(Ray ray)
        {
            if (m_Body == null || !Ready) return float.MaxValue;
            return PickStructure(ray, out float t) > 0 ? t : float.MaxValue;
        }

        /// <summary>The 0.2.3 test, kept only so the self-test can show the difference.</summary>
        public float BoundsRay(Ray ray)
        {
            if (m_Body == null) return float.MaxValue;
            Vector3 o = m_Body.InverseTransformPoint(ray.origin), d = m_Body.InverseTransformDirection(ray.direction).normalized;
            var pad = Vector3.one * 0.03f;
            return RayBox(o, d, m_BodyMin - pad, m_BodyMax + pad, out float t) ? t * BodyScale : float.MaxValue;
        }

        /// <summary>Distance along the ray to the lens, 0 if the grip is inside it, MaxValue if missed.</summary>
        float LensRay(Ray ray, Transform grip)
        {
            Vector3 half = LensHalf;
            float margin = 0.06f / Mathf.Max(m_Size, .01f);
            if (grip != null)
            {
                var g = m_Cube.InverseTransformPoint(grip.position);
                bool inside = LensShape == Shape.Sphere ? g.magnitude < 0.5f + margin
                    : Mathf.Abs(g.x) < half.x + margin && Mathf.Abs(g.y) < half.y + margin && Mathf.Abs(g.z) < half.z + margin;
                if (inside) return 0f;
            }
            // Ray in the lens's unit space; InverseTransformVector keeps t in world metres.
            Vector3 o = m_Cube.InverseTransformPoint(ray.origin), d = m_Cube.InverseTransformVector(ray.direction);
            if (LensShape == Shape.Sphere)
            {
                const float r = 0.55f;   // a slightly generous target so a 4 cm lens is still easy to hit
                float a = Vector3.Dot(d, d), b = 2f * Vector3.Dot(o, d), cc = Vector3.Dot(o, o) - r * r;
                float disc = b * b - 4f * a * cc;
                if (disc < 0f) return float.MaxValue;
                float t = (-b - Mathf.Sqrt(disc)) / (2f * a);
                return t > 0f ? t : float.MaxValue;
            }
            Vector3 hr = half * 1.1f;
            float tmin = 0f, tmax = 100f;
            for (int k = 0; k < 3; k++)
            {
                if (Mathf.Abs(d[k]) < 1e-6f) { if (Mathf.Abs(o[k]) > hr[k]) return float.MaxValue; continue; }
                float t0 = (-hr[k] - o[k]) / d[k], t1 = (hr[k] - o[k]) / d[k];
                if (t0 > t1) { var tt = t0; t0 = t1; t1 = tt; }
                tmin = Mathf.Max(tmin, t0); tmax = Mathf.Min(tmax, t1);
                if (tmin > tmax) return float.MaxValue;
            }
            return tmin;
        }

        LineRenderer MakeRay(string name)
        {
            var go = new GameObject(name);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true; lr.positionCount = 2; lr.widthMultiplier = 0.0025f; lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off; lr.receiveShadows = false;
            lr.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Cube ray" };
            return lr;
        }

        /// <summary>The controller guide's icons (round 11): trigger selects (a box), grip grabs (a hand), the stick turns (a cycle);
        /// left X shape (round 16c: Y, A and B are free - their jobs are on the left stick).</summary>
        /// Round 16 (owner: "what the empty cubes are ... the diamond ... the blue yellow stuff ... which button?"): A shows the style it
        /// sets (a live bubble, not the left / right colours), Y the tissue, and every icon has its word under it (GuideWord).
        string GuideIcon(int side, int control)
        {
            if (!Ready) return "";
            if (CellularActive) return CellGuideIcon(side, control);   // CELLULAR
            if (CellMapActive) return CellMapGuideIcon(side, control);   // BODY MAP
            switch (control)
            {
                case 0: return "box";
                case 1: return "hand";
                case 2: return "cycle";
                case 3: return side == 0 && !m_StoryActive ? "swatch" : "";   // X: the lens's own wire outline (GuideSwatch); no lens in a sequence
                default: return side == 0 ? "play" : "";
            }
        }

        /// <summary>The word under each controller icon (round 16).</summary>
        string GuideWord(int side, int control)
        {
            if (!Ready) return "";
            if (CellularActive) return CellGuideWord(side, control);   // CELLULAR
            if (CellMapActive) return CellMapGuideWord(side, control);   // BODY MAP
            var h = side == 0 ? m_LeftCtl : m_RightCtl;
            switch (control)
            {
                case 0: return "SELECT";
                case 1: return h.Mode == Hold.None ? "GRAB" : "HOLDING";
                case 2: return h.Mode == Hold.Lens ? "SIZE / PUSH" : side == 0 ? (LensSelected ? "LOOK < >" : "TURN BODY") : BoxSelected ? "BOX" : m_StoryActive ? "SCRUB" : "SIZE";
                case 3: return side == 0 ? (m_StoryActive ? "" : "SHAPE") : "";
                default: return side == 0 ? "LEARN" : "";
            }
        }

        /// <summary>X's icon: the wire outline of the lens shape it sets, exactly as the lens is drawn (round 16c).</summary>
        (Mesh, Material) GuideSwatch(int side, int control) => (LensWireMesh((int)LensShape), LensWireIconMat);

        /// <summary>The controller guide's labels: what each button does right now.</summary>
        string GuideLabel(int side, int control)
        {
            if (!Ready) return "";
            if (CellularActive) return CellGuideLabel(side, control);   // CELLULAR
            if (CellMapActive) return CellMapGuideLabel(side, control);   // BODY MAP
            var h = side == 0 ? m_LeftCtl : m_RightCtl;
            bool lens = h.Mode == Hold.Lens, body = h.Mode == Hold.BodyRay || h.Mode == Hold.BodyGrip;
            switch (control)
            {
                case 0: return body ? "Dragging body" : side == 1 ? "Select lens / box  -  body: spotlight" : "Select lens / box";
                case 1: return lens ? "Holding lens" : h.Mode == Hold.Viewer ? "Holding box" : h.Mode == Hold.Panel ? "Moving panel"
                             : h.Mode == Hold.BodyGrip ? (m_TwoHand ? "Both: resize body" : "Carrying body 1:1") : "Grab lens, box, panel or body";
                case 2:
                    if (lens) return "Push / size lens";
                    if (body) return h.Mode == Hold.BodyGrip ? "Turn / resize body" : "Turn / push body";
                    if (side == 0 && LensSelected) return "Style < >   row ^ v";
                    return side == 0 ? "Turn / move body" : "Raise body / lens size";
                case 3: return side == 0 ? "Shape: " + ShapeName : "";
                default: return side == 0 ? "How it works" : "";
            }
        }
    }
}
