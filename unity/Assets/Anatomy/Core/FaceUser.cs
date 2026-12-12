using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Turns this transform to face the head, about the world vertical only.
    ///
    /// Y-only on purpose. A label that also pitches to face a head looking down at it
    /// tips backwards, and one that rolls with the object it is attached to becomes
    /// unreadable the moment the object is turned over - which is precisely what
    /// happens to a structure held in two hands. Keeping the text upright in the world
    /// and only spinning it about the vertical is the behaviour of every legible label
    /// in every 3D tool.
    ///
    /// Written in LateUpdate so it wins against whatever moved its parent this frame.
    /// </summary>
    public class FaceUser : MonoBehaviour
    {
        [Tooltip("Extra degrees of turn per second. Zero snaps.")]
        public float Damping = 14f;

        void LateUpdate()
        {
            var head = HeadRig.FindHeadCamera();
            if (head == null) return;

            Vector3 away = transform.position - head.transform.position;
            away.y = 0f;

            // Directly above or below the head there is no horizontal bearing to face.
            // Holding the last rotation is the only stable answer; normalising a zero
            // vector is not.
            if (away.sqrMagnitude < 1e-6f) return;

            var want = Quaternion.LookRotation(away.normalized, Vector3.up);

            transform.rotation = Damping > 0f
                ? Quaternion.Slerp(transform.rotation, want,
                                   1f - Mathf.Exp(-Time.deltaTime * Damping))
                : want;
        }
    }
}
