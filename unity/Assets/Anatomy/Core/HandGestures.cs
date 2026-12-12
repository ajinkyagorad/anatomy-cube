using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Anatomy
{
    /// <summary>
    /// One hand, reduced to the handful of quantities the rest of the app needs. Poses
    /// are in tracking space - the same space <see cref="UnityEngine.XR.CommonUsages"/>
    /// delivers controller poses in - so a hand and a controller are interchangeable to
    /// everything downstream.
    /// </summary>
    public struct GestureHand
    {
        public bool Tracked;
        public bool SystemGesture;

        /// <summary>Between the thumb and index tips: where a pinch happens.</summary>
        public Vector3 PinchPoint;

        public Vector3 IndexTip;
        public Vector3 PalmPosition;

        /// <summary>Out of the palm, away from the back of the hand.</summary>
        public Vector3 PalmNormal;

        /// <summary>Along the fingers, wrist to knuckles.</summary>
        public Vector3 PalmForward;

        /// <summary>Thumb to index, 0 open, 1 closed. Stands in for the trigger.</summary>
        public float Pinch;

        /// <summary>Thumb to middle, 0 open, 1 closed. Stands in for the grip.</summary>
        public float Grasp;

        /// <summary>Where the ray starts, and which way it goes.</summary>
        public Vector3 AimOrigin;
        public Quaternion AimRotation;
    }

    /// <summary>
    /// Hand tracking, read straight off <see cref="XRHandSubsystem"/> and boiled down to
    /// a pose, a ray and two pinch strengths.
    ///
    /// Everything here is computed from joint POSITIONS and never from joint rotations.
    /// OpenXR runtimes disagree about joint orientation conventions, and there is no
    /// headset on this machine to catch a disagreement - a palm test built on rotations
    /// is mirrored or inside-out on device while looking perfect in the editor. Positions
    /// have one meaning everywhere.
    ///
    /// This is a source of input, not a consumer of it: <see cref="XrHands"/> owns the
    /// decision about when a hand stands in for a controller, so there is exactly one
    /// place in the app that knows which is driving.
    /// </summary>
    public static class HandGestures
    {
        /// <summary>True when a hand-tracking subsystem exists and is running.</summary>
        public static bool Available => Subsystem() != null;

        static readonly List<XRHandSubsystem> s_Subsystems = new List<XRHandSubsystem>();
        static XRHandSubsystem s_Cached;

        static XRHandSubsystem Subsystem()
        {
            if (s_Cached != null && s_Cached.running) return s_Cached;

            s_Cached = null;
            SubsystemManager.GetSubsystems(s_Subsystems);
            foreach (var s in s_Subsystems)
                if (s != null && s.running) { s_Cached = s; break; }

            return s_Cached;
        }

        // Thumb-to-fingertip distances, in metres, for a hand of nominal size. Rescaled
        // per hand below by the wrist-to-knuckle span, so a small hand does not have to
        // squeeze harder than it can to reach "closed".
        //
        // These used to be 55 mm open / 22 mm closed. A resting Quest hand sits around
        // 35-45 mm between thumb and index, which already mapped to trigger > 0.55, so
        // the app treated every open hand as a pinch. Isolate, extract and every panel
        // row then fired on their own. Closed has to be a real pinch, not a relaxed pose.
        const float NominalSpan = 0.085f;   // wrist to middle knuckle on an adult hand
        const float PinchOpen = 0.032f;     // start of a deliberate pinch
        const float PinchClosed = 0.014f;   // pads touching

        /// <summary>
        /// Samples one hand. <paramref name="headPosition"/> and
        /// <paramref name="headRotation"/> are in the same tracking space as the joints,
        /// and are used only to build the aim ray.
        /// </summary>
        public static bool TryRead(bool right, Vector3 headPosition, Quaternion headRotation,
                                   out GestureHand result)
        {
            result = default;

            var subsystem = Subsystem();
            if (subsystem == null) return false;

            var hand = right ? subsystem.rightHand : subsystem.leftHand;
            if (!hand.isTracked) return false;

            if (!Joint(hand, XRHandJointID.Wrist, out var wrist)) return false;
            if (!Joint(hand, XRHandJointID.IndexProximal, out var indexKnuckle)) return false;
            if (!Joint(hand, XRHandJointID.LittleProximal, out var littleKnuckle)) return false;
            if (!Joint(hand, XRHandJointID.MiddleProximal, out var middleKnuckle)) return false;
            if (!Joint(hand, XRHandJointID.ThumbTip, out var thumbTip)) return false;
            if (!Joint(hand, XRHandJointID.IndexTip, out var indexTip)) return false;

            // Middle tip is the only optional one: some runtimes report a partial skeleton
            // while the hand is half out of view, and losing the grip gesture is a better
            // outcome than losing the hand.
            bool hasMiddle = Joint(hand, XRHandJointID.MiddleTip, out var middleTip);

            float span = Vector3.Distance(wrist, middleKnuckle);
            // Clamp the scale. A half-tracked crumpled skeleton reports a 2 cm span,
            // which used to shrink the pinch threshold to nothing and latch trigger
            // on every frame the hand was visible.
            float scale = span > 1e-3f ? Mathf.Clamp(span / NominalSpan, 0.8f, 1.35f) : 1f;

            result.Tracked = true;
            result.IndexTip = indexTip;
            result.PinchPoint = (thumbTip + indexTip) * 0.5f;
            result.PalmPosition = (wrist + middleKnuckle) * 0.5f;

            Vector3 toIndex = indexKnuckle - wrist;
            Vector3 toLittle = littleKnuckle - wrist;

            // Which way is out of the palm.
            //
            // Take a right hand held up with the palm toward you and the fingers up, you looking
            // down +z: the index knuckle sits on the thumb side, up and right of the wrist (1,1,0),
            // the little knuckle up and left (-1,1,0). Vector3.Cross(index, little) = (0,0,2): +z,
            // AWAY from you, out of the back of the hand. So out of the palm is (little, index) for
            // a right hand; a left hand is the mirror image and takes (index, little).
            // (Round 8, owner: the watch at -PalmNormal sat on the palm side of the wrist - the
            // comment here used to claim the opposite, and only the watch reads this.)
            Vector3 normal = right
                ? Vector3.Cross(toLittle, toIndex)
                : Vector3.Cross(toIndex, toLittle);

            result.PalmNormal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up;
            result.PalmForward = toIndex.sqrMagnitude > 1e-8f
                ? (middleKnuckle - wrist).normalized : Vector3.forward;

            result.Pinch = Strength(Vector3.Distance(thumbTip, indexTip), scale);
            result.Grasp = hasMiddle ? Strength(Vector3.Distance(thumbTip, middleTip), scale) : 0f;

            Aim(right, result.PinchPoint, result.PalmForward, headPosition, headRotation,
                out result.AimOrigin, out result.AimRotation);
            ApplyNativeAim(right, ref result);

            return true;
        }

        // Meta's runtime supplies a calibrated aim ray and pinch strengths. Keep the
        // joint-derived palm and fingertip for revealing the panel and touching rows.
        // Other runtimes retain the joint-based fallback above.
        public static void ApplyNativeAim(bool right, ref GestureHand result)
        {
            var aim = right ? MetaAimHand.right : MetaAimHand.left;
            if (aim == null || !aim.added) return;
            var flags = (MetaAimFlags)aim.aimFlags.ReadValue();
            if ((flags & MetaAimFlags.Computed) == 0) return;
            result.SystemGesture = (flags & (MetaAimFlags.SystemGesture | MetaAimFlags.MenuPressed)) != 0;
            if (!aim.isTracked.isPressed || (flags & MetaAimFlags.Valid) == 0) return;
            result.AimOrigin = aim.devicePosition.ReadValue();
            result.AimRotation = aim.deviceRotation.ReadValue();
            result.Pinch = Mathf.Clamp01(aim.pinchStrengthIndex.ReadValue());
            result.Grasp = Mathf.Clamp01(aim.pinchStrengthMiddle.ReadValue());
        }

        static float Strength(float distance, float scale) =>
            Mathf.Clamp01(Mathf.InverseLerp(PinchOpen * scale, PinchClosed * scale, distance));

        /// <summary>Raw joint positions (tracking space) of one hand, for gestures built on top of these.</summary>
        public static bool TryJoints(bool right, XRHandJointID[] ids, Vector3[] positions)
        {
            var subsystem = Subsystem();
            if (subsystem == null) return false;
            var hand = right ? subsystem.rightHand : subsystem.leftHand;
            if (!hand.isTracked) return false;
            for (int i = 0; i < ids.Length; i++) if (!Joint(hand, ids[i], out positions[i])) return false;
            return true;
        }

        static bool Joint(XRHand hand, XRHandJointID id, out Vector3 position)
        {
            position = Vector3.zero;
            if (!hand.GetJoint(id).TryGetPose(out var pose)) return false;

            position = pose.position;
            return true;
        }

        /// <summary>
        /// The pointing ray for a tracked hand.
        ///
        /// Not the direction the fingers happen to point: a finger-axis ray is driven by
        /// the noisiest joints in the skeleton and swings several degrees while the hand
        /// is held still. The ray that people can actually aim runs from a virtual
        /// shoulder, through the hand - the arm becomes the pointer and the hand only has
        /// to be placed, which is the same reason a laser pointer is easy and a torch
        /// beam held at the wrist is not.
        ///
        /// The shoulder is derived from the head rather than tracked, because it is not
        /// tracked by anything on this headset. Down and back from the eyes, out to the
        /// correct side; the exact offset matters far less than its stability.
        /// </summary>
        static void Aim(bool right, Vector3 pinchPoint, Vector3 palmForward,
                        Vector3 headPosition, Quaternion headRotation,
                        out Vector3 origin, out Quaternion rotation)
        {
            origin = pinchPoint;

            var shoulder = headPosition + headRotation *
                           new Vector3(right ? 0.17f : -0.17f, -0.24f, -0.05f);

            Vector3 dir = pinchPoint - shoulder;

            // A hand tucked against the shoulder leaves no direction to speak of. Falling
            // back to the palm axis keeps the ray somewhere sensible instead of letting a
            // near-zero vector normalise into a spin.
            rotation = dir.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(dir.normalized, Vector3.up)
                : Quaternion.LookRotation(palmForward, Vector3.up);
        }
    }
}
