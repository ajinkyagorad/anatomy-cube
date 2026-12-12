using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Finding the camera the user is actually looking through.
    ///
    /// Everything head-relative in this app - the body's placement, the wrist panel's
    /// billboard, the hover label, the HUD rows - is measured against one camera, and
    /// picking the wrong one is invisible in every diagnostic except a screenshot.
    /// </summary>
    public static class HeadRig
    {
        /// <summary>
        /// The camera actually rendering, which is not necessarily <see cref="Camera.main"/>.
        ///
        /// Under XR Simulation the rig supplies its own camera and the template's tagged
        /// MainCamera can be left disabled - anchoring to that one puts the whole scene
        /// outside the view that is really being drawn, while every viewport calculation
        /// against it still says the geometry is centred. That combination is very hard
        /// to read from a screenshot, so pick the camera that is enabled and drawn last.
        /// </summary>
        public static Camera FindHeadCamera()
        {
            // GetAllCameras into a reused buffer rather than reading Camera.allCameras,
            // which allocates a fresh array on every access. This is called from Update
            // by the hover label, the wrist menu (twice) and the perf HUD - several times
            // a frame at 72 Hz, which was quietly producing garbage in the one app that
            // ships a frame-rate readout because frame rate matters.
            int count = Camera.allCamerasCount;
            if (count == 0) return Camera.main;

            if (s_Cameras.Length < count) s_Cameras = new Camera[count];
            Camera.GetAllCameras(s_Cameras);                // enabled cameras only

            Camera best = null;
            for (int i = 0; i < count; i++)
            {
                var cam = s_Cameras[i];
                if (cam == null || cam.targetTexture != null) continue;
                if (best == null || cam.depth > best.depth) best = cam;
            }

            return best != null ? best : Camera.main;
        }

        static Camera[] s_Cameras = new Camera[8];

        /// <summary>
        /// A forward direction flattened to the horizon.
        ///
        /// Anything placed in front of the user inherits head pitch and roll unless it is
        /// flattened first, and a body that tilts with your neck feels seasick. Every
        /// placement in this app goes through here so they cannot disagree.
        /// </summary>
        public static Vector3 FlatForward(Transform head)
        {
            if (head == null) return Vector3.forward;

            Vector3 fwd = head.forward;
            fwd.y = 0f;

            // Looking straight up or down leaves nothing to flatten. Falling back to the
            // world axis is arbitrary but stable; normalising a zero vector is not.
            return fwd.sqrMagnitude < 1e-4f ? Vector3.forward : fwd.normalized;
        }

        /// <summary>Head right, flattened to the floor — explode fans this way.</summary>
        public static Vector3 FlatRight(Transform head)
        {
            if (head == null) return Vector3.right;
            Vector3 r = head.right;
            r.y = 0f;
            return r.sqrMagnitude < 1e-4f ? Vector3.right : r.normalized;
        }
    }
}
