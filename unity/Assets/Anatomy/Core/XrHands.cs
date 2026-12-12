using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>What is driving a hand this frame.</summary>
    public enum HandSource { None, Controller, Hand }

    /// <summary>
    /// Both hands - controller or tracked hand, whichever is present - reduced to a pose,
    /// an aim ray, buttons and haptics.
    ///
    /// Uses Unity OpenXR's Feature API. The enabled Touch interaction profiles register
    /// the trigger, grip, buttons, stick and pose bindings at OpenXR startup.
    /// Hand-tracking devices are explicitly excluded from the controller path.
    ///
    /// Poses arrive in tracking space, so the anchors are parented to whatever the camera
    /// is parented to (the XR Origin's camera offset), which is the same space the head
    /// pose is delivered in. Hand joints arrive in that space too, which is what makes
    /// the two sources interchangeable.
    /// </summary>
    [DefaultExecutionOrder(-300)]
    public class XrHands : MonoBehaviour
    {
        public struct HandState
        {
            public bool Tracked;
            /// <summary>System gestures and their held-pinch recovery cannot activate the app.</summary>
            public bool InputSuppressed;
            public Vector3 Position;
            public Quaternion Rotation;

            /// <summary>Which device is driving this hand, for UI that has to say so.</summary>
            public HandSource Source;

            /// <summary>
            /// Where the ray starts and which way it goes. NOT the device pose - see
            /// <see cref="XrHands.AimTiltFallback"/> for why the two are different by
            /// tens of degrees on a Quest controller.
            /// </summary>
            public Vector3 AimOrigin;
            public Quaternion AimRotation;

            /// <summary>The fingertip, or the nose of the controller. What pokes a button.</summary>
            public Vector3 PokePoint;

            /// <summary>Out of the palm. Only meaningful when Source is Hand.</summary>
            public Vector3 PalmNormal;

            /// <summary>Centre of the palm, or the grip pose when a controller is driving.</summary>
            public Vector3 PalmPosition;
            public Vector3 PalmForward;   // wrist toward the middle knuckle (tracked hands only)

            public float Grip;          // 0..1
            public float Trigger;       // 0..1
            public Vector2 Stick;
            public bool Primary;        // A / X
            public bool Secondary;      // B / Y

            public bool GripHeld => Grip > 0.6f;
            public bool TriggerHeld => Trigger > 0.55f;

            public Vector3 Forward => Rotation * Vector3.forward;
            public Vector3 AimForward => AimRotation * Vector3.forward;
        }

        [Header("Aim")]
        /// <summary>
        /// Degrees to pitch the controller's device pose down by to get a ray, when the
        /// runtime does not publish an aim pose of its own.
        ///
        /// This is the bug behind "I point at something and it picks something else,
        /// higher up". <see cref="CommonUsages.deviceRotation"/> is the GRIP pose: its
        /// forward axis runs along the handle, which on a Touch controller sits some 35-45
        /// degrees above the direction the controller visually points. Raycasting along it
        /// therefore lands consistently high, by more than the width of most structures at
        /// arm's length - and with no ray drawn, the only symptom was that the wrong thing
        /// got picked.
        ///
        /// OpenXR publishes a separate aim pose for exactly this reason and it is
        /// preferred whenever the runtime exposes it (see ResolveAimUsages). This value
        /// only applies when it does not.
        /// </summary>
        [Tooltip("Fallback pitch, in degrees, from the controller's grip pose to its aim " +
                 "ray. Only used when the runtime publishes no aim pose.")]
        [Range(0f, 60f)] public float AimTiltFallback = 35f;

        [Tooltip("Metres forward of the controller's aim origin that a poke registers from.")]
        public float ControllerPokeReach = 0.02f;

        [Header("Hand tracking")]
        [Tooltip("Let a tracked hand drive this hand when no controller is tracked.")]
        public bool AllowHands = true;

        public HandState Left { get; private set; }
        public HandState Right { get; private set; }

        /// <summary>True on the frame the button went down.</summary>
        public bool LeftGripPressed { get; private set; }
        public bool LeftGripReleased { get; private set; }
        public bool RightTriggerPressed { get; private set; }
        public bool RightTriggerReleased { get; private set; }
        public bool RightPrimaryPressed { get; private set; }
        public bool RightSecondaryPressed { get; private set; }

        // The left-hand and right-grip edges. Added because callers that only had the
        // held state were forced to treat "finger resting on the control" as a press -
        // LauncherMenu launched a project off Left.TriggerHeld, so a hand at rest opened
        // whatever the gaze happened to be on.
        public bool LeftTriggerPressed { get; private set; }
        public bool LeftPrimaryPressed { get; private set; }
        public bool LeftSecondaryPressed { get; private set; }
        public bool RightGripPressed { get; private set; }
        public bool RightGripReleased { get; private set; }

        /// <summary>The device pose: where the hand is. Held objects hang off this.</summary>
        public Transform LeftAnchor { get; private set; }
        public Transform RightAnchor { get; private set; }

        /// <summary>The aim pose: where the ray starts. Everything that points reads this.</summary>
        public Transform LeftAim { get; private set; }
        public Transform RightAim { get; private set; }

        /// <summary>
        /// True once every button has been seen released at least once. Callers that
        /// track held state themselves - rather than using the edges below - need this
        /// to know when their own first sample is trustworthy.
        /// </summary>
        public bool Armed => m_Armed;
        bool m_InteractionLeft;
        int m_InteractionFrame=-1;
        // One pointer owns a press/hold until release. Either hand can acquire it.
        public bool InteractionLeft
        {
            get
            {
                if(m_InteractionFrame==Time.frameCount)return m_InteractionLeft;
                m_InteractionFrame=Time.frameCount;
                var current=m_InteractionLeft?Left:Right;
                if(Armed && current.Tracked && !current.InputSuppressed &&
                    (current.TriggerHeld||current.GripHeld))return m_InteractionLeft;
                if(LeftTriggerPressed||LeftGripPressed)m_InteractionLeft=true;
                else if(RightTriggerPressed||RightGripPressed)m_InteractionLeft=false;
                else if(!Right.Tracked&&Left.Tracked)m_InteractionLeft=true;
                else if(!Left.Tracked&&Right.Tracked)m_InteractionLeft=false;
                return m_InteractionLeft;
            }
        }
        public HandState Interaction => InteractionLeft?Left:Right;
        public Transform InteractionAnchor => InteractionLeft?LeftAnchor:RightAnchor;
        public Transform InteractionAim => InteractionLeft?LeftAim:RightAim;
        public Vector3 InteractionPokeWorld => InteractionLeft?LeftPokeWorld:RightPokeWorld;
        public XRNode InteractionNode => InteractionLeft?XRNode.LeftHand:XRNode.RightHand;
        public bool InteractionTriggerPressed => InteractionLeft?LeftTriggerPressed:RightTriggerPressed;
        public bool InteractionGripPressed => InteractionLeft?LeftGripPressed:RightGripPressed;
        public bool InteractionGripReleased => InteractionLeft?LeftGripReleased:RightGripReleased;
        public void PreferInteractionHand(bool left)
        {
            var current=m_InteractionLeft?Left:Right;
            if(current.Tracked && (current.TriggerHeld||current.GripHeld))return;
            m_InteractionLeft=left;m_InteractionFrame=Time.frameCount;
        }

        bool m_PrevLeftGrip, m_PrevRightTrigger, m_PrevRightPrimary, m_PrevRightSecondary;
        bool m_PrevLeftTrigger, m_PrevLeftPrimary, m_PrevLeftSecondary, m_PrevRightGrip;
        bool m_Armed;   // false until every button has been seen released once
        readonly InputReleaseGate m_ReleaseGate = new InputReleaseGate();
        bool m_Paused;

        public bool HasInputFocus
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return !m_Paused && Application.isFocused &&
                    UnityEngine.XR.OpenXR.OpenXRUtility.IsSessionFocused;
#else
                return !m_Paused && (Application.isBatchMode || Application.isFocused);
#endif
            }
        }

        void OnApplicationFocus(bool focus)
        {
            if (!focus) m_ReleaseGate.Reset();
        }

        void OnApplicationPause(bool paused)
        {
            m_Paused = paused;
            m_ReleaseGate.Reset();
        }

        void OnDisable()
        {
            m_ReleaseGate.Reset();
            m_Armed = false;
        }

        bool m_LeftTrigOn, m_RightTrigOn, m_LeftGripOn, m_RightGripOn;
        bool m_LeftSystemRelease, m_RightSystemRelease;

        /// <summary>
        /// Press only when the analogue value is clearly closed, release only when it
        /// is clearly open. A single 0.55 cut on a noisy hand distance is how a
        /// resting pinch became a held trigger.
        /// </summary>
        static bool Latch(ref bool on, float value)
        {
            if (on) { if (value < 0.40f) on = false; }
            else { if (value > 0.82f) on = true; }
            return on;
        }

        /// <summary>
        /// The tracking space every pose in <see cref="HandState"/> is expressed in.
        /// Poses are kept in it rather than in world space because that is how both
        /// sources deliver them, and converting once at the point of use is the only way
        /// the two can be guaranteed to agree.
        /// </summary>
        public Transform Space { get; private set; }

        /// <summary>The fingertip / controller nose, in world space. What pokes a button.</summary>
        public Vector3 RightPokeWorld => ToWorld(Right.PokePoint);
        public Vector3 LeftPokeWorld => ToWorld(Left.PokePoint);

        /// <summary>Out of the left palm, in world space. Zero unless a hand is tracked.</summary>
        public Vector3 LeftPalmNormalWorld =>
            Space != null ? Space.TransformDirection(Left.PalmNormal) : Left.PalmNormal;

        /// <summary>Left palm centre, in world space.</summary>
        public Vector3 LeftPalmPositionWorld =>
            Space != null ? Space.TransformPoint(Left.PalmPosition) : Left.PalmPosition;

        public Vector3 ToWorld(Vector3 trackingSpacePoint) =>
            Space != null ? Space.TransformPoint(trackingSpacePoint) : trackingSpacePoint;

        void Awake()
        {
            // Tracking space: the camera's parent. Falls back to this transform so the
            // rig still works in a scene without an XR Origin.
            var head = HeadRig.FindHeadCamera();
            Space = head != null && head.transform.parent != null ? head.transform.parent : transform;

            LeftAnchor = InstrumentUI.NewChild(Space, "LeftHand", Vector3.zero).transform;
            RightAnchor = InstrumentUI.NewChild(Space, "RightHand", Vector3.zero).transform;
            LeftAim = InstrumentUI.NewChild(Space, "LeftAim", Vector3.zero).transform;
            RightAim = InstrumentUI.NewChild(Space, "RightAim", Vector3.zero).transform;
        }

        void Update()
        {
            HeadPose(out var headPos, out var headRot);

            var left = Read(XRNode.LeftHand, false, headPos, headRot);
            var right = Read(XRNode.RightHand, true, headPos, headRot);

            ApplyFrame(left, right, HasInputFocus);
        }

        void ApplyFrame(HandState left, HandState right, bool focus)
        {
            m_InteractionFrame=-1;
            SuppressSystemGesture(ref left, ref m_LeftSystemRelease);
            SuppressSystemGesture(ref right, ref m_RightSystemRelease);
            m_Armed = m_ReleaseGate.Sample(left, right, focus);
            if (!m_Armed)
            {
                m_LeftTrigOn = m_RightTrigOn = m_LeftGripOn = m_RightGripOn = false;
                // Consumers of held state and poke positions must be silent too, not
                // only press edges. Keep reading raw tracking so recovery is possible.
                left = default;
                right = default;
            }

            // Hands only. A controller already has a mechanical detent; a tracked hand
            // reports a continuous millimetre distance that chatters through any single
            // threshold, and that chatter was firing extract / isolate / explode while
            // the fingers were just open.
            if (left.Source == HandSource.Hand)
            {
                left.Trigger = Latch(ref m_LeftTrigOn, left.Trigger) ? Mathf.Max(left.Trigger, 0.9f) : 0f;
                left.Grip = Latch(ref m_LeftGripOn, left.Grip) ? Mathf.Max(left.Grip, 0.9f) : 0f;
            }
            if (right.Source == HandSource.Hand)
            {
                right.Trigger = Latch(ref m_RightTrigOn, right.Trigger) ? Mathf.Max(right.Trigger, 0.9f) : 0f;
                right.Grip = Latch(ref m_RightGripOn, right.Grip) ? Mathf.Max(right.Grip, 0.9f) : 0f;
            }

            // No edge is reported until every button has been seen released once.
            //
            // A button held across a scene load is already down on the new scene's first
            // frame, and comparing it against an m_Prev that starts false turns it into a
            // fresh press: leaving the launcher on A advanced ToolBench a step before the
            // bench had finished appearing, and leaving on the trigger grabbed a part in
            // Anatomy. LauncherMenu has guarded its own side of this for a while; the
            // rule belongs here, under every consumer, rather than being re-remembered by
            // each one.
            LeftGripPressed = m_Armed && left.GripHeld && !m_PrevLeftGrip;
            LeftGripReleased = m_Armed && !left.GripHeld && m_PrevLeftGrip;
            RightTriggerPressed = m_Armed && right.TriggerHeld && !m_PrevRightTrigger;
            RightTriggerReleased = m_Armed && !right.TriggerHeld && m_PrevRightTrigger;
            RightPrimaryPressed = m_Armed && right.Primary && !m_PrevRightPrimary;
            RightSecondaryPressed = m_Armed && right.Secondary && !m_PrevRightSecondary;

            LeftTriggerPressed = m_Armed && left.TriggerHeld && !m_PrevLeftTrigger;
            LeftPrimaryPressed = m_Armed && left.Primary && !m_PrevLeftPrimary;
            LeftSecondaryPressed = m_Armed && left.Secondary && !m_PrevLeftSecondary;
            RightGripPressed = m_Armed && right.GripHeld && !m_PrevRightGrip;
            RightGripReleased = m_Armed && !right.GripHeld && m_PrevRightGrip;

            m_PrevLeftGrip = left.GripHeld;
            m_PrevRightTrigger = right.TriggerHeld;
            m_PrevRightPrimary = right.Primary;
            m_PrevRightSecondary = right.Secondary;
            m_PrevLeftTrigger = left.TriggerHeld;
            m_PrevLeftPrimary = left.Primary;
            m_PrevLeftSecondary = left.Secondary;
            m_PrevRightGrip = right.GripHeld;

            // Neutral recovery frames have no button edges.

            Left = left;
            Right = right;

            Apply(LeftAnchor, left.Tracked, left.Position, left.Rotation);
            Apply(RightAnchor, right.Tracked, right.Position, right.Rotation);
            Apply(LeftAim, left.Tracked, left.AimOrigin, left.AimRotation);
            Apply(RightAim, right.Tracked, right.AimOrigin, right.AimRotation);

            ReportSource(left, right);
        }

        static void SuppressSystemGesture(ref HandState state, ref bool waitForRelease)
        {
            if (!state.Tracked || state.Source != HandSource.Hand) { waitForRelease = false; return; }
            if (state.InputSuppressed) waitForRelease = true;
            else if (state.Trigger <= 0.4f && state.Grip <= 0.4f) waitForRelease = false;
            state.InputSuppressed |= waitForRelease;
            if (state.InputSuppressed) state.Trigger = state.Grip = 0f;
        }

        static void Apply(Transform t, bool tracked, Vector3 position, Quaternion rotation)
        {
            if (t == null) return;

            // A hand that is not tracked must not be drawn. Left visible it parks at the
            // tracking origin, which is inside the hologram - a large cylinder through the
            // middle of the figure that looks like a modelling mistake rather than an
            // absent device.
            if (t.gameObject.activeSelf != tracked) t.gameObject.SetActive(tracked);
            if (!tracked) return;

            t.localPosition = position;
            t.localRotation = rotation;
        }

        /// <summary>The head, in the same tracking space the hands are read in.</summary>
        void HeadPose(out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            var head = HeadRig.FindHeadCamera();
            if (head == null) return;

            // Local when the head shares the anchors' parent, which is the normal case;
            // world otherwise, which at least keeps the two in one frame of reference.
            if (Space != null)
            {
                position = Space.InverseTransformPoint(head.transform.position);
                rotation = Quaternion.Inverse(Space.rotation) * head.transform.rotation;
                return;
            }

            position = head.transform.position;
            rotation = head.transform.rotation;
        }

        // --- simulated right hand, for headless capture ----------------------

        bool m_SimulateRight;
        Vector3 m_SimOrigin;
        Quaternion m_SimRotation = Quaternion.identity;

        /// <summary>
        /// Drives the right hand from a pose instead of a device, in world space.
        ///
        /// There is no headset on the build machine and XR Simulation registers no
        /// controllers in batch mode, so the right hand is never tracked in a headless
        /// capture - and the ray, the reticle, the hover highlight and the structure label
        /// are all downstream of it being tracked. Without this, the entire aiming path
        /// could be wired backwards and every picture taken here would look identical and
        /// correct, which is the trap the wrist panel spent a month in.
        ///
        /// Only takes effect while no real device is reporting, so it can never mask one.
        /// </summary>
        /// <summary>Stop driving the simulated hands from a pose (headless captures).</summary>
        public void StopSimulateRight() { m_SimulateRight = false; m_SimulateLeft = false; }

        bool m_SimulateLeft; Vector3 m_SimOriginL; Quaternion m_SimRotationL = Quaternion.identity;
        /// <summary>The left controller from a pose, as SimulateRightHand (headless captures of the controller guide).</summary>
        public void SimulateLeftHand(Vector3 worldPosition, Quaternion worldRotation)
        {
            m_SimulateLeft = true;
            m_SimOriginL = Space != null ? Space.InverseTransformPoint(worldPosition) : worldPosition;
            m_SimRotationL = Space != null ? Quaternion.Inverse(Space.rotation) * worldRotation : worldRotation;
        }

        public void SimulateRightHand(Vector3 worldPosition, Quaternion worldRotation)
        {
            m_SimulateRight = true;
            m_SimOrigin = Space != null ? Space.InverseTransformPoint(worldPosition) : worldPosition;
            m_SimRotation = Space != null
                ? Quaternion.Inverse(Space.rotation) * worldRotation : worldRotation;
        }

        HandState Read(XRNode node, bool right, Vector3 headPos, Quaternion headRot)
        {
            var state = ReadController(node);
            if (state.Tracked) return state;

            // No controller. A tracked hand drives the same struct, so nothing downstream
            // has to know which one is in use - that decision is made here and only here.
            if (AllowHands && HandGestures.TryRead(right, headPos, headRot, out var gesture))
                return FromGesture(state, gesture);

            if (!right && m_SimulateLeft)
            {
                state.Tracked = true; state.Source = HandSource.Controller;
                state.Position = state.AimOrigin = m_SimOriginL; state.Rotation = state.AimRotation = m_SimRotationL;
                state.PokePoint = m_SimOriginL + m_SimRotationL * Vector3.forward * ControllerPokeReach;
            }
            if (right && m_SimulateRight)
            {
                state.Tracked = true;
                state.Source = HandSource.Controller;
                state.Position = m_SimOrigin;
                state.Rotation = m_SimRotation;
                state.AimOrigin = m_SimOrigin;
                state.AimRotation = m_SimRotation;
                state.PokePoint = m_SimOrigin + m_SimRotation * Vector3.forward * ControllerPokeReach;
            }

            return state;
        }

        /// <summary>A tracked hand, expressed as the same struct a controller produces.</summary>
        static HandState FromGesture(HandState state, GestureHand hand)
        {
            state.Tracked = true;
            state.Source = HandSource.Hand;
            state.InputSuppressed = hand.SystemGesture;
            state.Position = hand.PinchPoint;
            state.Rotation = hand.AimRotation;
            state.AimOrigin = hand.AimOrigin;
            state.AimRotation = hand.AimRotation;
            state.PokePoint = hand.IndexTip;
            state.PalmNormal = hand.PalmNormal;
            state.PalmPosition = hand.PalmPosition;
            state.PalmForward = hand.PalmForward;

            // Index pinch is the trigger, middle pinch the grip. Two gestures that cannot
            // be confused for one another, and neither of them a fist - a fist reads as
            // both at once, and half the app's verbs are "grip but not trigger".
            state.Trigger = hand.Pinch;
            state.Grip = hand.Grasp;

            // No stick and no face buttons on a hand. The controls they carry all have a
            // route through the wrist panel, which is why the panel is not optional and
            // why ISOLATE and PIN LABEL are rows on it.
            state.Stick = Vector2.zero;
            state.Primary = false;
            state.Secondary = false;
            return state;
        }

        HandState ReadController(XRNode node)
        {
            var state = new HandState();
            if (!TryGetController(node, out var device)) return state;
            if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out var pos) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rot)) return state;

            state.Tracked = true;
            state.Source = HandSource.Controller;
            state.Position = pos;
            state.Rotation = rot;
            state.PalmPosition = pos;

            AimPose(device, node, pos, rot, out state.AimOrigin, out state.AimRotation);
            state.PokePoint = state.AimOrigin + state.AimRotation * Vector3.forward * ControllerPokeReach;

            device.TryGetFeatureValue(CommonUsages.grip, out float grip);
            device.TryGetFeatureValue(CommonUsages.trigger, out float trigger);
            device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick);
            device.TryGetFeatureValue(CommonUsages.primaryButton, out bool primary);
            device.TryGetFeatureValue(CommonUsages.secondaryButton, out bool secondary);

            state.Grip = grip;
            state.Trigger = trigger;
            state.Stick = stick;
            state.Primary = primary;
            state.Secondary = secondary;
            return state;
        }

        readonly List<InputDevice> m_NodeDevices = new List<InputDevice>(4);

        // XRNode is a location, not a device type. A hand-tracking device can occupy
        // that node too. Inspect all candidates so a stale first device cannot mask
        // a live controller or prevent the hand-joint fallback.
        public static bool IsController(InputDeviceCharacteristics characteristics, XRNode node)
        {
            var side = node == XRNode.LeftHand ? InputDeviceCharacteristics.Left :
                InputDeviceCharacteristics.Right;
            var required = InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.TrackedDevice | side;
            return (characteristics & required) == required &&
                (characteristics & InputDeviceCharacteristics.HandTracking) == 0;
        }

        bool TryGetController(XRNode node, out InputDevice controller)
        {
            InputDevices.GetDevicesAtXRNode(node, m_NodeDevices);
            foreach (var device in m_NodeDevices)
            {
                if (!device.isValid || !IsController(device.characteristics, node)) continue;
                if (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked) continue;
                if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 _) ||
                    !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion _)) continue;
                controller = device;
                return true;
            }
            controller = default;
            return false;
        }

        // --- the aim pose ----------------------------------------------------

        /// <summary>What this device calls its aim pose, once we have found out.</summary>
        struct AimUsage
        {
            public bool Resolved;
            public bool Has;
            public InputFeatureUsage<Vector3> Position;
            public InputFeatureUsage<Quaternion> Rotation;
            public InputDevice Device;
        }

        AimUsage m_LeftAimUsage, m_RightAimUsage;

        static readonly List<InputFeatureUsage> s_Usages = new List<InputFeatureUsage>();

        void AimPose(InputDevice device, XRNode node, Vector3 gripPos, Quaternion gripRot,
                     out Vector3 origin, out Quaternion rotation)
        {
            ref var usage = ref (node == XRNode.LeftHand ? ref m_LeftAimUsage : ref m_RightAimUsage);

            if (!usage.Resolved || usage.Device != device)
                ResolveAimUsages(device, ref usage);

            if (usage.Has &&
                device.TryGetFeatureValue(usage.Position, out var aimPos) &&
                device.TryGetFeatureValue(usage.Rotation, out var aimRot))
            {
                origin = aimPos;
                rotation = aimRot;
                return;
            }

            // No aim pose from the runtime: pitch the grip pose down. See AimTiltFallback.
            origin = gripPos;
            rotation = gripRot * Quaternion.Euler(AimTiltFallback, 0f, 0f);
        }

        /// <summary>
        /// Asks the device what it publishes rather than guessing at a name.
        ///
        /// The usage that carries the aim pose is spelled differently by different
        /// providers ("PointerPosition" under the Oculus provider, "Pointer Position" and
        /// "AimPosition" elsewhere), and a wrong guess fails silently: TryGetFeatureValue
        /// returns false and the ray quietly falls back to the tilted grip pose, which is
        /// the exact bug this is here to fix. Enumerating the real feature list and
        /// matching on the words costs one call per device and cannot be wrong about a
        /// provider nobody tested against.
        /// </summary>
        void ResolveAimUsages(InputDevice device, ref AimUsage usage)
        {
            usage = new AimUsage { Resolved = true, Device = device };

            if (!device.TryGetFeatureUsages(s_Usages)) return;

            bool position = false, rotation = false;

            foreach (var u in s_Usages)
            {
                string n = u.name.Replace(" ", string.Empty);
                bool aimish = n.IndexOf("Pointer", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                              n.IndexOf("Aim", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!aimish) continue;

                if (!position && u.type == typeof(Vector3))
                {
                    usage.Position = u.As<Vector3>();
                    position = true;
                }
                else if (!rotation && u.type == typeof(Quaternion))
                {
                    usage.Rotation = u.As<Quaternion>();
                    rotation = true;
                }
            }

            usage.Has = position && rotation;

            Debug.Log(usage.Has
                ? $"[Anatomy] {device.name}: aim pose from '{usage.Position.name}' / " +
                  $"'{usage.Rotation.name}'."
                : $"[Anatomy] {device.name}: no aim pose published; " +
                  $"rays use the grip pose pitched {AimTiltFallback:0} degrees down.");
        }

        // --- diagnostics -----------------------------------------------------

        HandSource m_ReportedLeft = HandSource.None, m_ReportedRight = HandSource.None;
        bool m_Reported;

        /// <summary>
        /// Says once, per change, what is driving each hand.
        ///
        /// Which source is live decides which controls exist at all - a tracked hand has
        /// no thumbstick and no face buttons - so "the sticks do nothing" and "the app
        /// sees no hands" are the same log line away from each other. Once per change,
        /// not per frame: Android throttles a busy log and drops the message that mattered.
        /// </summary>
        void ReportSource(HandState left, HandState right)
        {
            // The first frame reports unconditionally. "Neither hand is being driven by
            // anything" is the single most useful thing this log can say and it is exactly
            // the state that never changes, so a report that only fires on a change is
            // silent in precisely the case worth hearing about.
            if (m_Reported && left.Source == m_ReportedLeft && right.Source == m_ReportedRight)
                return;

            m_Reported = true;
            m_ReportedLeft = left.Source;
            m_ReportedRight = right.Source;
            Debug.Log($"[Anatomy] input: left={m_ReportedLeft}, right={m_ReportedRight}" +
                      (HandGestures.Available ? " (hand tracking available)" : string.Empty));
        }

        /// <summary>
        /// The two-pulse "clunk": a sharp 40 ms hit followed by a soft 90 ms settle. The
        /// gap is what the hand reads as a part seating rather than a buzz - a single
        /// pulse of the same energy feels like an error tone, which is why this is two
        /// calls and not one.
        ///
        /// Tracked hands have no haptics at all, so on the hand path every one of these
        /// is silent and the visual feedback has to carry the whole message.
        /// </summary>
        public void SeatPulse(XRNode node)
        {
            StartCoroutine(SeatPulseRoutine(node));
        }

        System.Collections.IEnumerator SeatPulseRoutine(XRNode node)
        {
            Impulse(node, 0.9f, 0.04f);
            yield return new WaitForSeconds(0.06f);
            Impulse(node, 0.35f, 0.09f);
        }

        /// <summary>Single buzz - wrong part, rejected action.</summary>
        public void ErrorBuzz(XRNode node) => Impulse(node, 0.7f, 0.18f);

        public void Impulse(XRNode node, float amplitude, float duration)
        {
            if (!HasInputFocus || !m_Armed) return;
            var state = node == XRNode.LeftHand ? Left : Right;
            if (state.Source != HandSource.Controller || !TryGetController(node, out var device)) return;

            if (device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                device.SendHapticImpulse(0u, Mathf.Clamp01(amplitude), duration);
        }
    }
}
