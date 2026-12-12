using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>Marks a structure that has been pulled out of the body.</summary>
    public class ExtractedPiece : MonoBehaviour
    {
        public int SystemIndex = -1;
        public int StructureId = -1;
        public string DisplayName;
        public string System;

        /// <summary>
        /// Scale the piece had when it left the body. Scale limits are measured against
        /// this, not against whatever the piece happened to be when the current gesture
        /// started - otherwise the limits reset on every grab and six two-handed pulls
        /// take a femur to 6^6 times its size.
        /// </summary>
        [HideInInspector] public Vector3 OriginalScale = Vector3.one;

        [HideInInspector] public CornerBounds Bounds;

        /// <summary>Per-file path under StreamingAssets/anatomy/, for a high-res swap.</summary>
        [HideInInspector] public string SourceFile;

        /// <summary>Pinned in the room: the grab will not pick it up again.</summary>
        public bool Locked;

        [HideInInspector] public AnatomyPieceMenu Menu;
        public bool HighResLoaded;
        public bool HighResPending;
        public bool IsHub;

        [HideInInspector] public int[] MemberIds;
        [HideInInspector] public int[] MemberSys;
        [HideInInspector] public int[] TriangleToMember;
        [HideInInspector] public int[] TriangleToSys;
        [HideInInspector] public string[] MemberFiles;
        [HideInInspector] public string RegionKey;
        [HideInInspector] public string KindKey;
        [HideInInspector] public string TreeLevel;
        [HideInInspector] public Vector3[] MemberCenters;
        [HideInInspector] public float[] MemberVolumes;
        [HideInInspector] public ExtractedPiece ParentPiece;
        [HideInInspector] public LineRenderer BodyTether;
        [HideInInspector] public Transform BodyRoot;

        public int MemberAtTriangle(int tri)
        {
            if (TriangleToMember == null || tri < 0 || tri >= TriangleToMember.Length)
                return StructureId;
            return TriangleToMember[tri];
        }

        public int SystemAtTriangle(int tri)
        {
            if (TriangleToSys == null || tri < 0 || tri >= TriangleToSys.Length)
                return SystemIndex;
            return TriangleToSys[tri];
        }

        public bool HasMany
        {
            get
            {
                if (MemberIds == null) return false;
                return MemberIds.Length > 1;
            }
        }

        public bool HasManySystems
        {
            get
            {
                if (MemberSys == null || MemberSys.Length <= 1) return false;
                int first = MemberSys[0];
                for (int i = 1; i < MemberSys.Length; i++)
                    if (MemberSys[i] != first) return true;
                return false;
            }
        }
        [HideInInspector] public Mesh LowResMesh;
        [HideInInspector] public Mesh HighResMesh;
        [HideInInspector] public GameObject Ghost;
        [HideInInspector] public LineRenderer Tether;

        void LateUpdate()
        {
            if (Tether == null) return;
            Vector3 from;
            if (ParentPiece != null)
            {
                var pr = ParentPiece.GetComponent<Renderer>();
                from = pr != null ? pr.bounds.center : ParentPiece.transform.position;
            }
            else if (Ghost != null)
            {
                var gf = Ghost.GetComponent<MeshFilter>();
                from = gf != null && gf.sharedMesh != null
                    ? Ghost.transform.TransformPoint(gf.sharedMesh.bounds.center)
                    : Ghost.transform.position;
            }
            else
            {
                from = transform.position;
            }
            var rend = GetComponent<Renderer>();
            Vector3 to = rend != null ? rend.bounds.center : transform.position;
            Tether.SetPosition(0, from);
            Tether.SetPosition(1, to);

            if (BodyTether != null)
            {
                Vector3 hub = BodyRoot != null ? BodyRoot.position : from;
                BodyTether.SetPosition(0, hub);
                BodyTether.SetPosition(1, to);
            }
        }

        void OnDestroy()
        {
            if (Ghost != null) Destroy(Ghost);
            if (Tether != null) Destroy(Tether.gameObject);
            if (BodyTether != null) Destroy(BodyTether.gameObject);
            if (Menu != null) Destroy(Menu.gameObject);
            var filter = GetComponent<MeshFilter>();
            var visible = filter != null ? filter.sharedMesh : null;
            if (visible != null && visible != LowResMesh && visible != HighResMesh) Destroy(visible);
            if (LowResMesh != null) Destroy(LowResMesh);
            if (HighResMesh != null) Destroy(HighResMesh);
            var renderer = GetComponent<Renderer>();
            if (renderer != null && renderer.sharedMaterial != null) Destroy(renderer.sharedMaterial);
        }
    }

    /// <summary>
    /// Spatial manipulation of extracted structures: pull one out, move it anywhere in
    /// the room, scale and rotate it with both hands, leave it anchored where you let go.
    ///
    /// Four verbs, one finger each:
    ///   1. right trigger — pull a region out of the body, or peel tissue/part
    ///      off a cube
    ///   2. right grip    — move the cube you are pointing at
    ///   3. left grip     — explode the body sideways (AnatomyViewer)
    ///   4. both grips    — turn / size / place the whole body (AnatomyControls)
    ///
    /// Trigger never moves an existing cube. Grip never peels and never fans
    /// the body. After you let go, the sticks talk to the body again.
    ///
    /// Two hands on the same piece switches to transform: the distance between the
    /// controllers drives scale and their relative twist drives rotation, which is the
    /// gesture people already know from every map and photo app.
    /// </summary>
    [RequireComponent(typeof(AnatomyViewer))]
    [DefaultExecutionOrder(-100)]
    public class AnatomyGrab : MonoBehaviour
    {
        [Tooltip("Smallest and largest scale a piece can be taken to, relative to its original.")]
        public Vector2 ScaleLimits = new Vector2(0.25f, 6f);

        // Reach is no longer this class's business at all. It used to keep its own, and a
        // separate 4 m against the viewer's 3 m hover meant that between 3 and 4 m the ray
        // visibly landed on the body, nothing highlighted, and the trigger did nothing.
        // Both verbs now read AnatomyViewer.Pick, which is resolved once per frame at the
        // viewer's GrabRange, so there is no second number left to disagree with.

        AnatomyViewer m_Viewer;
        XrHands m_Hands;
        AnatomyWristMenu m_Menu;

        ExtractedPiece m_Held;              // primary (right) hand
        enum HoldBy { None, Trigger, Grip }
        HoldBy m_HoldBy;
        bool m_HoldLeft;
        bool m_JointDragCandidate;
        bool m_DraggingJoint;
        Vector3 m_JointPivotWorld, m_JointAxisWorld, m_JointStartLever;
        Vector3 m_JointStartAnchorPos, m_JointStartAimOrigin, m_JointStartAimDir;
        Quaternion m_JointStartAnchorRot;
        float m_JointDepth, m_JointStartDeg, m_JointMinDeg, m_JointMaxDeg;
        bool HasOwner => m_Held!=null || m_HeldSystem!=null || m_HeldClip!=null || m_JointDragCandidate || m_DraggingJoint;
        bool OwnerLeft => HasOwner?m_HoldLeft:m_Hands.InteractionLeft;
        XrHands.HandState OwnerState => OwnerLeft?m_Hands.Left:m_Hands.Right;
        Transform OwnerAnchor => OwnerLeft?m_Hands.LeftAnchor:m_Hands.RightAnchor;
        Transform OwnerAim => OwnerLeft?m_Hands.LeftAim:m_Hands.RightAim;
        XRNode OwnerNode => OwnerLeft?XRNode.LeftHand:XRNode.RightHand;
        ClipHandle m_HeldClip;
        Vector3 m_ClipGrabPos;
        Transform m_HeldParentAtGrab;
        Vector3 m_GrabLocalPos;
        Quaternion m_GrabLocalRot;

        // Two-handed transform baseline
        bool m_TwoHanded;
        float m_StartSpan;
        Vector3 m_StartScale;
        Quaternion m_StartRot;
        Quaternion m_StartHandRot;
        Vector3 m_StartOffset;        // piece position relative to the hand midpoint

        static readonly Color GrabTint = new Color(1f, 0.82f, 0.35f, 1f);
        static readonly Color IdleTint = new Color(0.55f, 0.9f, 1f, 1f);

        void Awake()
        {
            m_Viewer = GetComponent<AnatomyViewer>();
            m_Menu=GetComponent<AnatomyWristMenu>();
            m_Hands = GetComponent<XrHands>();
            if (m_Hands == null) m_Hands = gameObject.AddComponent<XrHands>();
        }

        // Whole-system grab. Distinct verb from the trigger on purpose: trigger takes
        // one structure out, grip moves an entire layer. Wanting to slide the skeleton
        // aside to see the viscera is a different intent from pulling out a femur, and
        // sharing one verb between them is what made the module feel like it could only
        // do one of the two.
        Transform m_HeldSystem;
        Vector3 m_SystemGrabPos;
        Quaternion m_SystemGrabRot;

        /// <summary>
        /// What the grip is doing for as long as it stays down, decided once when it goes
        /// down.
        ///
        /// The grip is overloaded: on a layer it drags, on nothing it scrubs the explode.
        /// That decision used to be retaken every frame from a fresh raycast, so a hand
        /// that drifted off the body mid-squeeze silently changed verb - the drag ended
        /// and the explode took over, and the body fanned 0.9 m apart under a hand that
        /// was trying to hold one layer still. "Trying to grab and it spreads and moves
        /// the models" is that, exactly. Latching the verb on the press edge means the
        /// gesture you started is the gesture you finish.
        /// </summary>
        enum GripVerb { None, DragSystem, Explode, Blocked }
        GripVerb m_GripVerb;

        public bool IsHolding => m_Held != null;
        public bool IsHoldingBody => m_HeldSystem != null && m_HeldSystem == m_Viewer.Body;
        public ExtractedPiece HeldPiece => m_Held;
        public bool IsTwoHanded => m_TwoHanded;
        public bool IsDraggingJoint => m_DraggingJoint;
        public bool IsManipulatingBody => m_Held != null || m_HeldSystem != null || m_HeldClip != null || m_TwoHanded || m_DraggingJoint;

        /// <summary>Apply stick adjustments without the next grab update undoing them.</summary>
        public void AdjustHeld(Vector2 left, Vector2 right, float yawRate, float distanceRate,
                               float heightRate, float scaleRate, float dt)
        {
            if (m_Held == null || m_Held.Locked || m_TwoHanded || OwnerAnchor == null) return;
            var head = HeadRig.FindHeadCamera();
            Vector3 away = HeadRig.FlatForward(head != null ? head.transform : null);
            m_Held.transform.position += (away * (left.y * distanceRate) +
                HeadRig.FlatRight(head != null ? head.transform : null) * (left.x * distanceRate)) * dt;
            m_Held.transform.rotation = Quaternion.AngleAxis(-right.x * yawRate * dt, Vector3.up)
                                        * m_Held.transform.rotation;
            float datum = Mathf.Max(Mathf.Abs(m_Held.OriginalScale.x), 1e-4f);
            float relative = m_Held.transform.localScale.x / datum;
            relative = Mathf.Clamp(relative * Mathf.Exp(right.y * scaleRate * dt),
                                   ScaleLimits.x, ScaleLimits.y);
            m_Held.transform.localScale = m_Held.OriginalScale * relative;

            var hand = OwnerAnchor;
            m_GrabLocalPos = hand.InverseTransformPoint(m_Held.transform.position);
            m_GrabLocalRot = Quaternion.Inverse(hand.rotation) * m_Held.transform.rotation;
        }

        void Update()
        {
            if (m_Hands == null || m_Viewer == null) return;
            if (m_Menu != null && m_Menu.IsInteractingWithPanel) { AbandonAll(); return; }

            // An untracked controller must not keep driving anything it was holding.
            // Read() reports a sleeping controller as nothing held, which fires the
            // release edges - but the anchor keeps its last pose, so a held piece would
            // otherwise sit frozen in mid-air still nominally grabbed.
            if (!m_Hands.Armed || !m_Hands.HasInputFocus || !OwnerState.Tracked || OwnerState.InputSuppressed)
            {
                if (m_Held != null) Release();
                if (m_HeldSystem != null) ReleaseSystem();
                ReleaseJointDrag();
                m_GripVerb = GripVerb.None;
                return;
            }

            // Both grips is the body gesture. Drop any piece so the two verbs
            // cannot fight over the same squeeze.
            if (m_Hands.Left.GripHeld && m_Hands.Right.GripHeld)
            {
                if (m_Held != null) Release();
                ReleaseJointDrag();
            }

            if (m_Held != null)
            {
                UpdateHeld();
                bool done = m_HoldBy == HoldBy.Grip
                    ? !OwnerState.GripHeld
                    : !OwnerState.TriggerHeld;
                if (done) Release();
            }
            else if (m_JointDragCandidate || m_DraggingJoint)
            {
                if (!OwnerState.TriggerHeld || OwnerState.GripHeld) ReleaseJointDrag();
                else UpdateJointDrag();
            }
            else if (m_Hands.InteractionTriggerPressed)
            {
                TryGrabOrExtract();
            }

            UpdateSystemGrab();
        }

        /// <summary>
        /// Right grip on a system drags that whole system; right grip on empty space
        /// still scrubs the explode, which is what it did before.
        /// </summary>
        void UpdateSystemGrab()
        {
            // A piece takes priority - but the layer being dragged has to be let go of
            // properly, not just abandoned. Returning here with m_HeldSystem still set
            // froze that layer in place and left SuppressExplode raised, so the explode
            // stayed dead until the grip was cycled again.
            if (m_Held != null)
            {
                if (m_HeldSystem != null) ReleaseSystem();
                return;
            }

            // Both grips down is the two-handed body gesture, which AnatomyControls owns.
            // Stand aside completely: let go of any layer, and keep the explode suppressed
            // so the right grip's analogue value does not fan the body apart underneath a
            // turn. Tested every frame rather than only on the press edge, because the
            // second hand usually arrives after the first - latching the verb on the edge
            // would mean the gesture you started is a layer drag no matter what the other
            // hand does next.
            if (m_Hands.Left.GripHeld && m_Hands.Right.GripHeld)
            {
                if (m_HeldSystem != null) ReleaseSystem();

                m_GripVerb = GripVerb.Blocked;
                m_Viewer.SuppressExplode = true;
                return;
            }

            if (!OwnerState.GripHeld)
            {
                if (m_HeldSystem != null) ReleaseSystem();
                m_GripVerb = GripVerb.None;
                return;
            }

            // Right grip on a cube MOVES it. It never peels, never explodes,
            // never drags a whole body layer — those were three other verbs
            // sharing one finger.
            if (m_Hands.InteractionGripPressed && m_GripVerb == GripVerb.None)
            {
                var pick = m_Viewer.Pick;

                if (pick.WristRow)
                {
                    m_GripVerb = GripVerb.Blocked;
                    return;
                }

                if (pick.Piece != null && !pick.Piece.Locked)
                {
                    BeginGrab(pick.Piece, HoldBy.Grip);
                    m_GripVerb = GripVerb.Blocked;
                    return;
                }

                if (pick.OnBody && m_Viewer.Body != null)
                {
                    if ((m_Viewer.BiomechanicsActive || m_Viewer.MacroOrganFocusActive) &&
                        pick.Distance >= 0.012f && pick.Structure >= 0)
                    {
                        var go = m_Viewer.ExtractFromBody(pick.System, pick.Structure);
                        if (go != null)
                        {
                            var fresh = go.GetComponent<ExtractedPiece>();
                            AttachBounds(fresh);
                            BeginGrab(fresh, HoldBy.Grip);
                            m_GripVerb = GripVerb.Blocked;
                            m_Hands.SeatPulse(OwnerNode);
                            return;
                        }
                    }
                    BeginSystemGrab(m_Viewer.Body);
                    return;
                }
                m_GripVerb = GripVerb.Blocked;
            }

            if (m_HeldSystem == null) return;

            var hand = OwnerAnchor;
            if (IsHoldingBody)
                m_Viewer.SetBodyPose(hand.TransformPoint(m_SystemGrabPos), hand.rotation * m_SystemGrabRot);
            else
            {
                m_HeldSystem.position = hand.TransformPoint(m_SystemGrabPos);
                m_HeldSystem.rotation = hand.rotation * m_SystemGrabRot;
            }
        }

        void BeginSystemGrab(Transform system)
        {
            m_HoldLeft=m_Hands.InteractionLeft;
            m_GripVerb = GripVerb.DragSystem;
            m_HeldSystem = system;

            var h = OwnerAnchor;
            m_SystemGrabPos = h.InverseTransformPoint(m_HeldSystem.position);
            m_SystemGrabRot = Quaternion.Inverse(h.rotation) * m_HeldSystem.rotation;

            // Both, and in this order. SuppressExplode stops the grip's analogue value
            // scrubbing the fan underneath the drag; HeldSystem tells the viewer's
            // LateUpdate pass to leave this one layer's transform alone. The second is
            // what actually makes the drag safe - the first is only there so the gesture
            // does not do two things at once.
            m_Viewer.SuppressExplode = true;
            m_Viewer.HeldSystem = m_HeldSystem;

            m_Hands.Impulse(OwnerNode, 0.28f, 0.035f);
        }

        void ReleaseSystem()
        {
            // Tell the viewer this is where the layer lives now, before handing the
            // explode back. Otherwise the first un-suppressed frame writes the system
            // straight back to its old home and the drag is undone.
            m_Viewer.CommitSystemPose(m_HeldSystem);

            m_HeldSystem = null;
            m_Viewer.HeldSystem = null;
            m_Viewer.SuppressExplode = false;
            m_GripVerb = GripVerb.None;
            m_Hands.SeatPulse(OwnerNode);
        }

        // --- acquiring -------------------------------------------------------

        void TryGrabOrExtract()
        {
            // The shared pick, not a private raycast.
            //
            // This used to raycast for itself and then read the hover the viewer had
            // resolved from a *different* raycast, so the two could disagree about what
            // the ray was on - and they disagreed constantly, because the viewer takes
            // the nearest collider while the body is nine nested shells deep. The pick is
            // resolved once per frame, by one rule, and everything reads that.
            var pick = m_Viewer.Pick;

            // The wrist panel owns the trigger whenever the ray is on it.
            if (pick.WristRow) return;

            if (pick.Piece != null)
            {
                if (pick.Piece.Locked) return;
                // Trigger walks the set tree one step: volume → tissue →
                // named group → last mesh. A leaf is just held.
                if (pick.Piece.HasMany)
                {
                    m_Viewer.PickOnPiece(pick.Piece, pick.Point, pick.Triangle,
                                         out int sys, out int id);
                    var peeled = m_Viewer.PeelNextLevel(pick.Piece, sys, id);
                    if (peeled != null)
                    {
                        AttachBounds(peeled);
                        BeginGrab(peeled, HoldBy.Trigger);
                        return;
                    }
                }
                BeginGrab(pick.Piece, HoldBy.Trigger);
                return;
            }

            // Empty space must not invent a structure. Parietal bone is atlas
            // id 0; a miss that folded to 0 was the "I clicked air and a bone
            // came out" report.
            if (!pick.OnBody || pick.Distance < 0.012f || pick.Structure < 0) return;

            var go = m_Viewer.ExtractFromBody(pick.System, pick.Structure);
            if (go == null) return;

            var fresh = go.GetComponent<ExtractedPiece>();
            AttachBounds(fresh);
            BeginGrab(fresh, HoldBy.Trigger);

            // Distinct from the hover tick: something left the body.
            m_Hands.SeatPulse(OwnerNode);
        }

        // Retired module: no controller/hand path may acquire or deform an anatomical joint.
        bool TryBeginJointDrag() => false;
        void UpdateJointDrag() { ReleaseJointDrag(); }

        void ReleaseJointDrag()
        {
            if (m_DraggingJoint) m_Hands.SeatPulse(OwnerNode);
            m_JointDragCandidate = false;
            m_DraggingJoint = false;
        }

        public void AttachBoundsPublic(ExtractedPiece piece) => AttachBounds(piece);

        void AttachBounds(ExtractedPiece piece)
        {
            if (piece == null) return;
            var mf = piece.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            var bounds = mf.sharedMesh.bounds;
            var box = piece.GetComponent<BoxCollider>();
            if (box == null) box = piece.gameObject.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = Vector3.Max(bounds.size, Vector3.one * 0.008f);

            if (m_Viewer != null && m_Viewer.RegionalDetail) return;
            piece.Bounds = CornerBounds.Attach(piece.transform, bounds, IdleTint);

            // A name on the piece itself.
            //
            // The hover label names whatever the ray is on and disappears the moment it
            // moves off, which is fine for browsing and useless for the one action that
            // takes a structure out of the body and leaves it in the room. You could pull
            // out four bones, put them on a table, and have nothing anywhere saying which
            // was which - and with 2,904 structures, most of them a variation on a
            // neighbour, "I will remember" is not true.
            //
            // Parented to the piece so it travels with it, in local metres so the
            // two-handed scale carries it, and just above the top of the bounds so it
            // never sits inside the geometry it names.
            var label = HoloFactory.Label(
                piece.transform, AnatomyLibrary.Ascii(piece.DisplayName, 34),
                new Vector3(bounds.center.x, bounds.max.y + LabelLift, bounds.center.z),
                LabelSize, new Color(1f, 1f, 1f, 0.92f), TextAlignmentOptions.Center);

            label.gameObject.name = "PieceLabel";

            // Y-only billboard, so it stays readable as the piece is turned over without
            // tumbling with it.
            label.gameObject.AddComponent<FaceUser>();
        }

        // Local metres. The piece keeps its parent's world scale, so these are in the
        // body's scaled space and the label tracks the piece through a resize.
        const float LabelLift = 0.02f;
        const float LabelSize = 0.022f;

        void BeginClip(ClipHandle clip)
        {
            m_HeldClip = clip;
            var hand = OwnerAnchor;
            m_ClipGrabPos = hand.InverseTransformPoint(clip.transform.position);
            m_Hands.Impulse(OwnerNode, 0.22f, 0.025f);
        }

        void UpdateClip()
        {
            if (m_HeldClip == null || OwnerAnchor == null) return;
            m_HeldClip.transform.position = OwnerAnchor.TransformPoint(m_ClipGrabPos);
            // Twist the plane with the controller so the cut can be re-aimed.
            m_HeldClip.transform.rotation = OwnerAnchor.rotation;
        }

        void BeginGrab(ExtractedPiece piece, HoldBy by = HoldBy.Trigger)
        {
            m_HoldLeft=m_Hands.InteractionLeft;
            m_Held = piece;
            m_HoldBy = by;
            m_Viewer.SelectedPiece = piece;
            m_Viewer.InspectedPiece = piece;
            m_HeldParentAtGrab = piece.transform.parent;

            // Record the offset so the piece keeps its pose relative to the hand
            // instead of snapping its origin onto the controller.
            var hand = OwnerAnchor;
            m_GrabLocalPos = hand.InverseTransformPoint(piece.transform.position);
            m_GrabLocalRot = Quaternion.Inverse(hand.rotation) * piece.transform.rotation;

            m_TwoHanded = false;
            piece.Bounds?.SetTint(GrabTint);
            m_Hands.Impulse(OwnerNode, 0.3f, 0.035f);
        }

        // --- holding ---------------------------------------------------------

        void UpdateHeld()
        {
            if (m_Held == null) return;

            var right = OwnerAnchor;
            var other=OwnerLeft?m_Hands.Right:m_Hands.Left;
            bool leftEngaged = other.Tracked && !other.InputSuppressed && other.TriggerHeld;

            if (leftEngaged && !m_TwoHanded) BeginTwoHanded();
            else if (!leftEngaged && m_TwoHanded)
            {
                // Hand the current pose back to the right hand. Its old one-hand
                // offsets predate the two-hand gesture and would snap the part back.
                m_TwoHanded = false;
                m_GrabLocalPos = right.InverseTransformPoint(m_Held.transform.position);
                m_GrabLocalRot = Quaternion.Inverse(right.rotation) * m_Held.transform.rotation;
            }

            if (m_TwoHanded)
            {
                UpdateTwoHanded();
                return;
            }

            m_Held.transform.position = right.TransformPoint(m_GrabLocalPos);
            m_Held.transform.rotation = right.rotation * m_GrabLocalRot;
        }

        void BeginTwoHanded()
        {
            m_TwoHanded = true;
            m_StartSpan = Mathf.Max(Span(), 0.02f);
            m_StartScale = m_Held.transform.localScale;
            m_StartRot = m_Held.transform.rotation;
            m_StartHandRot = HandsRotation();

            // Where the piece sits relative to the hands at the moment the second hand
            // joins. Without this the piece was teleported onto the midpoint on the
            // first frame of every two-handed grab: it had been held at whatever offset
            // the one-handed grab preserved, and then jumped into the gap between the
            // controllers. Keeping the offset means adding a hand changes nothing until
            // the hands actually move.
            m_StartOffset = m_Held.transform.position - Mid();

            m_Hands.Impulse(OwnerLeft?XRNode.RightHand:XRNode.LeftHand, 0.25f, 0.03f);
        }

        void UpdateTwoHanded()
        {
            float span = Mathf.Max(Span(), 0.02f);
            float factor = span / m_StartSpan;

            // Clamped, not gated. This used to skip the assignment entirely when the
            // result fell outside the limits, so at either end scaling stopped
            // responding rather than holding at the boundary - the gesture felt broken
            // instead of bounded.
            var original = m_Held.OriginalScale;
            float datum = Mathf.Abs(original.x) > 1e-5f ? original.x : 1f;
            float startRelative = m_StartScale.x / datum;
            float relative = Mathf.Clamp(startRelative * factor, ScaleLimits.x, ScaleLimits.y);

            m_Held.transform.localScale = original * relative;

            // Rotation from how the hand-to-hand axis has twisted since the grab.
            var delta = HandsRotation() * Quaternion.Inverse(m_StartHandRot);
            m_Held.transform.rotation = delta * m_StartRot;

            // The piece orbits and grows about the hand midpoint, carrying its offset
            // with it - so the midpoint is the pivot, not a magnet.
            float applied = startRelative > 1e-5f ? relative / startRelative : 1f;
            m_Held.transform.position = Mid() + delta * (m_StartOffset * applied);
        }

        Vector3 Mid() =>
            (m_Hands.LeftAnchor.position + m_Hands.RightAnchor.position) * 0.5f;

        float Span() =>
            Vector3.Distance(m_Hands.LeftAnchor.position, m_Hands.RightAnchor.position);

        Quaternion HandsRotation()
        {
            Vector3 axis = m_Hands.RightAnchor.position - m_Hands.LeftAnchor.position;
            if (axis.sqrMagnitude < 1e-6f) return Quaternion.identity;
            return Quaternion.LookRotation(axis.normalized, Vector3.up);
        }

        // --- releasing -------------------------------------------------------

        void Release()
        {
            if (m_Held == null) return;

            // Anchored in world space, not re-parented to the body: letting go leaves
            // it exactly where it is in the room, which is what "anchor anywhere in
            // physical space" means.
            //
            // The viewer's m_Extracted list is what owns these objects and what a reset
            // destroys, and it holds them from the moment they are created - so
            // unparenting here cannot orphan one. Previously the grab kept its own second
            // list and unparented into it, which meant "everything the reset knows about"
            // and "everything actually lying around the room" were two different sets
            // maintained by two classes.
            m_Held.transform.SetParent(null, true);
            m_Held.Bounds?.SetTint(IdleTint);

            m_Hands.SeatPulse(OwnerNode);
            m_Held = null;
            m_HoldBy = HoldBy.None;
            m_TwoHanded = false;
            if (m_Viewer != null) m_Viewer.SelectedPiece = null;
        }

        /// <summary>
        /// Let go of everything, without moving or committing anything.
        ///
        /// Called by the viewer at the top of ResetAll, so the reset does not have to
        /// trust its callers to do it. The old ForgetAll cleared the piece grab and the
        /// piece list but not the whole-system drag, so a reset performed mid-drag was
        /// undone one frame later by the drag that was still running, and then made
        /// permanent by the grip release committing that pose as the layer's home.
        ///
        /// Deliberately not ReleaseSystem: that commits the current pose as the new home,
        /// which is the exact opposite of what a reset wants.
        /// </summary>
        public void AbandonAll()
        {
            if (m_Held != null) m_Held.Bounds?.SetTint(IdleTint);

            m_Held = null;
            m_HoldBy = HoldBy.None;
            m_TwoHanded = false;
            m_JointDragCandidate = false;
            m_DraggingJoint = false;

            m_HeldSystem = null;
            m_GripVerb = GripVerb.None;

            if (m_Viewer != null) m_Viewer.SelectedPiece = null;

            if (m_Viewer != null)
            {
                m_Viewer.HeldSystem = null;
                m_Viewer.SuppressExplode = false;
            }
        }
    }
}
