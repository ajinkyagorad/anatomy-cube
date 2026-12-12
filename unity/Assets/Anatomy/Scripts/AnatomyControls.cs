using UnityEngine;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>
    /// Turning, moving, raising and resizing the figure - the controls that decide
    /// whether this is an anatomy atlas or a poster.
    ///
    /// Everything else in this app operates on the body from wherever the user happens
    /// to be standing when it appears. Placement latches on the first settled head pose
    /// and is never revisited, hover needs the ray to reach, and the wrist menu can only
    /// switch layers on and off - so a figure that arrived facing the wrong way, too far
    /// off, or too big for the room stayed that way for the rest of the session. Most of
    /// all: there was no way to see the back of it. The body faces the user by
    /// construction and nothing could turn it, so half of every structure in the atlas
    /// was unreachable unless you got up and walked around, which is not a thing anyone
    /// does in a seated headset session.
    ///
    /// The thumbsticks were completely unbound, which is what makes this cheap: no
    /// existing gesture has to be displaced, and the MR template rig ships no locomotion
    /// providers, so nothing else is listening to them either.
    ///
    ///   right stick   X  turn the body        Y  smaller / larger
    ///   left stick    X  move left / right    Y  push away / pull closer
    ///
    /// Every one of them has a key as well, because there is no headset on the build
    /// machine and editor play mode is the only place any of this can be exercised
    /// before an APK exists.
    /// </summary>
    [RequireComponent(typeof(AnatomyViewer))]
    public class AnatomyControls : MonoBehaviour
    {
        [Header("Rates (per second at full deflection)")]
        public float YawRate = 90f;
        public float DistanceRate = 0.6f;
        public float HeightRate = 0.5f;
        public float ScaleRate = 0.6f;

        [Header("Limits (metres)")]
        [Tooltip("How near and far the body may be pushed.")]
        public Vector2 DistanceRange = new Vector2(0.12f, 3.5f);

        [Tooltip("How far the body's centre may sit below or above the eye line.")]
        public Vector2 DropRange = new Vector2(-0.4f, 1.2f);

        [Tooltip("Height the figure may be scaled between.")]
        public Vector2 HeightRange = new Vector2(AnatomyViewer.MinBodyHeight, AnatomyViewer.MaxBodyHeight);

        [Tooltip("Stick travel ignored, so a resting thumb does not creep the body.")]
        [Range(0f, 0.5f)] public float Deadzone = 0.18f;

        AnatomyViewer m_Viewer;
        AnatomyGrab m_Grab;
        XrHands m_Hands;
        AnatomyWristMenu m_Menu;
        ExtractedPiece m_PreviousTarget;
        bool m_SticksReady = true;
        bool m_PreviousBurst;

        void Awake()
        {
            m_Viewer = GetComponent<AnatomyViewer>();
            m_Menu = GetComponent<AnatomyWristMenu>();
            m_Grab = GetComponent<AnatomyGrab>();
            m_Hands = GetComponent<XrHands>();
            if (m_Hands == null) m_Hands = gameObject.AddComponent<XrHands>();
        }

        void Update()
        {
            if (m_Viewer == null) return;
            if (!m_Hands.HasInputFocus)
            {
                m_TwoHanded = false;
                m_SticksReady = false;
                return;
            }

            if (m_Menu != null && m_Menu.IsInteractingWithPanel) { m_TwoHanded = false; m_SticksReady = false; return; }
            var target = m_Grab != null ? m_Grab.HeldPiece : null;
            if (!object.ReferenceEquals(target, m_PreviousTarget) || m_Viewer.Burst3D != m_PreviousBurst)
                m_SticksReady = false;
            m_PreviousTarget = target;
            m_PreviousBurst = m_Viewer.Burst3D;
            if (!m_SticksReady && Stick(m_Hands.Left) == Vector2.zero &&
                Stick(m_Hands.Right) == Vector2.zero && DeskKeys.Arrows() == Vector2.zero)
                m_SticksReady = true;

            // Two hands first: while it is engaged it owns turn, size, push and raise, and
            // letting the sticks run underneath it would fight the gesture.
            //
            // Only the sticks stand aside, though. The keyboard is a different device
            // entirely and cannot be part of the gesture, so suppressing it here would
            // mean a two-handed grab in the editor silently disabled recenter, reset,
            // colour, labels and every layer digit - which is most of what an editor play
            // session can do at all.
            if (TwoHandedBody() || (m_Grab != null && (m_Grab.IsTwoHanded || m_Grab.IsDraggingJoint)))
                m_SticksReady = false;
            else if (m_SticksReady && (m_Grab == null || (!m_Grab.IsHoldingBody && !m_Grab.IsDraggingJoint)))
            {
                if (m_Grab != null && m_Grab.IsHolding &&
                         m_Viewer.SelectedPiece != null && !m_Viewer.SelectedPiece.Locked)
                    PieceControls();
                else
                    ContinuousControls();
            }

            DiscreteControls();
        }

        // --- both hands on the body ------------------------------------------

        bool m_TwoHanded;
        float m_StartSpan, m_StartHeight, m_StartAngle, m_StartYaw;
        Vector3 m_StartMid, m_StartBodyPosition;
        Quaternion m_StartBodyRotation;
        Transform m_TwoHandBody;

        [Tooltip("Smallest hand separation treated as a real span, in metres.")]
        public float MinSpan = 0.08f;

        /// <summary>
        /// Both grips held: turn, resize and move the whole figure with two hands.
        ///
        /// The thumbsticks do all four of these, and a tracked hand has no thumbstick - so
        /// on the hand path the body could not be turned at all, and half of every
        /// structure in the atlas was unreachable unless you got up and walked round it.
        /// That is the same failure the sticks were added to fix, one input device along.
        ///
        /// Bound to both grips rather than to a hand-only gesture on purpose: it is the
        /// map-and-photo gesture everybody already has, it is identical on a controller
        /// (squeeze both grips) and on a hand (pinch thumb to middle finger on both), and
        /// one gesture that works everywhere beats two that each work in half the app.
        ///
        /// The grip is spoken for elsewhere - right grip drags a layer or scrubs the
        /// explode, left grip latches the wrist panel - so both of those stand aside while
        /// both grips are down. That handover lives in AnatomyGrab and AnatomyWristMenu,
        /// on the same condition tested here.
        /// </summary>
        bool TwoHandedBody()
        {
            bool engaged = m_Hands != null && m_Hands.Armed && m_Hands.HasInputFocus &&
                           m_Hands.Left.Tracked && m_Hands.Right.Tracked &&
                           !m_Hands.Left.InputSuppressed && !m_Hands.Right.InputSuppressed &&
                           m_Hands.Left.GripHeld && m_Hands.Right.GripHeld;
            var body = m_Viewer != null ? m_Viewer.Body : null;
            var head = HeadRig.FindHeadCamera();
            if (!engaged || body == null || head == null)
            {
                m_TwoHanded = false;
                m_TwoHandBody = null;
                return false;
            }

            Vector3 left = m_Hands.LeftAnchor.position;
            Vector3 right = m_Hands.RightAnchor.position;

            float span = Mathf.Max(Vector3.Distance(left, right), MinSpan);
            Vector3 mid = (left + right) * 0.5f;
            float angle = HandAngle(left, right);

            if (!m_TwoHanded || m_TwoHandBody != body)
            {
                m_TwoHanded = true;
                m_TwoHandBody = body;
                m_StartSpan = span;
                m_StartMid = mid;
                m_StartAngle = angle;
                m_StartYaw = m_Viewer.Yaw;
                m_StartHeight = m_Viewer.BodyHeight;
                m_StartBodyPosition = body.position;
                m_StartBodyRotation = body.rotation;

                m_Hands.Impulse(XRNode.LeftHand, 0.25f, 0.03f);
                m_Hands.Impulse(XRNode.RightHand, 0.25f, 0.03f);
                return true;
            }

            // Turn the actual free-grab pose around world up. Keep its existing tilt
            // and the viewer's yaw metadata rather than reconstructing a startup pose.
            float turn = Mathf.DeltaAngle(m_StartAngle, angle);
            m_Viewer.Yaw = Mathf.Repeat(m_StartYaw + turn, 360f);
            var rotation = Quaternion.AngleAxis(turn, Vector3.up) * m_StartBodyRotation;

            // Carry the whole midpoint displacement, including sideways motion. Project
            // only for limits: Reach/EyeDrop describe placement, not a freely grabbed
            // body's current distance. Repeated frames always use the original anchors.
            Vector3 delta = mid - m_StartMid;
            Vector3 position = m_StartBodyPosition + delta;
            if (delta != Vector3.zero)
            {
                var forward = HeadRig.FlatForward(head.transform);
                float depth = Vector3.Dot(position - head.transform.position, forward);
                position += forward * (Mathf.Clamp(depth, DistanceRange.x, DistanceRange.y) - depth);
                float drop = head.transform.position.y - position.y;
                position.y = head.transform.position.y - Mathf.Clamp(drop, DropRange.x, DropRange.y);
            }
            m_Viewer.SetBodyPose(position, rotation);

            // Size from the separation, measured against the span at the start of the
            // gesture rather than the previous frame's - a per-frame ratio compounds its
            // own rounding and the figure creeps while the hands are still.
            m_Viewer.SetBodyHeight(Mathf.Clamp(m_StartHeight * (span / m_StartSpan),
                                               HeightRange.x, HeightRange.y));
            return true;
        }

        /// <summary>Compass bearing of the hand-to-hand axis, in degrees.</summary>
        static float HandAngle(Vector3 left, Vector3 right)
        {
            Vector3 axis = right - left;
            axis.y = 0f;
            return axis.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;
        }

        /// <summary>Held controls: the sticks, and the arrow keys standing in for them.</summary>
        void ContinuousControls()
        {
            Vector2 right = Stick(m_Hands.Right);
            Vector2 left = Stick(m_Hands.Left);

            // Arrows drive the right stick, shift-arrows the left. Both are added rather
            // than switched between, so a controller and a keyboard can be used at once
            // without one silently winning.
            var arrows = DeskKeys.Arrows();
            if (DeskKeys.ShiftHeld()) left += arrows; else right += arrows;

            ApplySticks(left,right,Time.deltaTime);
        }

        /// <summary>Left moves in the room; right rotates/scales. Grip handles height.</summary>
        public void ApplySticks(Vector2 left, Vector2 right, float dt)
        {
            if (m_Viewer == null || m_Viewer.Body == null || dt <= 0) return;
            var head=HeadRig.FindHeadCamera();
            var forward=HeadRig.FlatForward(head!=null ? head.transform : null);
            var sideways=HeadRig.FlatRight(head!=null ? head.transform : null);
            var origin=head!=null ? head.transform.position : Vector3.zero;
            var position=m_Viewer.Body.position;
            float depth=Vector3.Dot(position-origin,forward);
            // Constrain the actual current pose, not the old startup anchor.
            float nextDepth=Mathf.Clamp(depth+left.y*DistanceRate*dt,DistanceRange.x,DistanceRange.y);
            if (left!=Vector2.zero)
                position+=sideways*(left.x*DistanceRate*dt)+forward*(nextDepth-depth);
            var rotation=Quaternion.AngleAxis(-right.x*YawRate*dt,Vector3.up)*m_Viewer.Body.rotation;
            if (left!=Vector2.zero || right.x!=0) m_Viewer.SetBodyPose(position,rotation);
            if (right.y!=0) m_Viewer.SetBodyHeight(Mathf.Clamp(m_Viewer.BodyHeight*
                Mathf.Exp(right.y*ScaleRate*dt),HeightRange.x,HeightRange.y));
        }

        /// <summary>
        /// Explicit burst mode uses right Y to adjust layer separation.
        /// </summary>
        float m_NextBurstStep;
        void BurstControls()
        {
            Vector2 right = Stick(m_Hands.Right);
            var arrows = DeskKeys.Arrows();
            if (!DeskKeys.ShiftHeld()) right += arrows;
            if (Mathf.Abs(right.y) > .5f && Time.unscaledTime >= m_NextBurstStep && m_Viewer.GeometryReady)
            {
                m_Viewer.SetBurstAmount(m_Viewer.BurstAmount + Mathf.Sign(right.y) * .25f);
                m_NextBurstStep = Time.unscaledTime + .4f;
            }
        }

        void PieceControls()
        {
            // Same axes as the body: left movement, right rotation and scale.
            // The grab owns the offsets, so these changes persist.
            Vector2 left = Stick(m_Hands.Left);
            Vector2 right = Stick(m_Hands.Right);
            var arrows = DeskKeys.Arrows();
            if (DeskKeys.ShiftHeld()) left += arrows; else right += arrows;
            m_Grab.AdjustHeld(left, right, YawRate, DistanceRate, HeightRate,
                              ScaleRate, Time.deltaTime);
        }
        /// <summary>One-shot controls. Keyboard only for now: every controller button is
        /// already spoken for by the grab, the wrist menu and the isolate.</summary>
        void DiscreteControls()
        {
            if (DeskKeys.Pressed(DeskKey.R)) m_Viewer.Recenter();
            if (DeskKeys.Pressed(DeskKey.C)) m_Viewer.CycleColorMode();
            if (DeskKeys.Pressed(DeskKey.X)) m_Viewer.ResetAll();
            if (DeskKeys.Pressed(DeskKey.L)) m_Viewer.LabelsEnabled = !m_Viewer.LabelsEnabled;
            if (DeskKeys.Pressed(DeskKey.F)) m_Viewer.ToggleIsolate();
            if (DeskKeys.Pressed(DeskKey.Tab)) m_Viewer.StepStructure(DeskKeys.ShiftHeld() ? -1 : 1);

            // Digits toggle a layer each. This is the control that makes a headless
            // capture of one system possible, and the fastest way to answer "what is
            // underneath this" without going through the wrist panel.
            for (int i = 0; i < 9; i++)
                if (DeskKeys.DigitPressed(i) && i < m_Viewer.SystemCount)
                    m_Viewer.SetSystemVisible(i, !m_Viewer.IsSystemVisible(i));
        }

        /// <summary>
        /// One stick, deadzoned and rescaled so the live range still starts at zero.
        ///
        /// Subtracting the deadzone rather than merely gating on it matters: gating
        /// alone means the control jumps straight to 18% the instant it engages, which
        /// on a yaw reads as the body flicking rather than starting to turn.
        /// </summary>
        Vector2 Stick(XrHands.HandState hand)
        {
            if (!hand.Tracked) return Vector2.zero;

            var v = hand.Stick;
            return new Vector2(Rescale(v.x), Rescale(v.y));
        }

        float Rescale(float v)
        {
            float m = Mathf.Abs(v);
            if (m <= Deadzone) return 0f;
            return Mathf.Sign(v) * (m - Deadzone) / (1f - Deadzone);
        }
    }
}
