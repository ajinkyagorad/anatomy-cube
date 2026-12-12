using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Holds every rendering camera at a transparent clear, permanently.
    ///
    /// There is already a scene-load guard that does this for a few seconds. This one
    /// runs for the life of the scene, on purpose, because the failure it prevents is
    /// the worst one in the app: an opaque clear means the user sees a black void
    /// instead of their room, with no error anywhere and nothing to diagnose from
    /// inside the headset.
    ///
    /// Several things re-open the hole after a one-shot fix has run: the XR rig can
    /// bring up its camera late, a scene can be loaded additively, the AR camera
    /// manager rewrites the background when a passthrough session (re)starts, and the
    /// rig prefab ships as a package sample so a reimport restores its bad alpha. A
    /// per-frame check of a handful of cameras costs nothing measurable and closes all
    /// of those at once.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class PassthroughEnforcer : MonoBehaviour
    {
        static readonly Color Transparent = new Color(0f, 0f, 0f, 0f);

        [Tooltip("Log the first time each camera has to be corrected.")]
        public bool LogCorrections = true;

        int m_Corrected;

        void OnEnable() => Apply();

        void LateUpdate() => Apply();

        // Reused buffer. Camera.allCameras allocates a fresh array on every access, and
        // this runs in LateUpdate for the life of the scene - so the guard that exists to
        // protect passthrough was quietly producing garbage every frame in the one app
        // here that ships a frame-rate readout because frame rate matters. Same fault
        // and same fix as HeadRig.FindHeadCamera.
        static Camera[] s_Cameras = new Camera[8];

        void Apply()
        {
            int count = Camera.allCamerasCount;
            if (count == 0) return;

            if (s_Cameras.Length < count) s_Cameras = new Camera[count];
            Camera.GetAllCameras(s_Cameras);

            bool vr = AnatomyEnvironment.Mode != RoomMode.Passthrough;
            var room = AnatomyEnvironment.Mode == RoomMode.Theater
                ? new Color(0.04f, 0.05f, 0.07f, 1f)
                : new Color(0.78f, 0.80f, 0.82f, 1f);

            for (int i = 0; i < count; i++)
            {
                var cam = s_Cameras[i];
                // Offscreen cameras are capture rigs shooting against a deliberate
                // background. Leave them exactly as their owner set them.
                if (cam == null || cam.targetTexture != null) continue;

                if (vr)
                {
                    // TERRACE: the open sky (RenderSettings.skybox, set by AnatomyCubeWorld); STUDIO: soft light.
                    if (AnatomyEnvironment.Mode == RoomMode.Terrace && RenderSettings.skybox != null) { cam.clearFlags = CameraClearFlags.Skybox; continue; }
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = AnatomyEnvironment.Mode == RoomMode.Studio ? new Color(0.58f, 0.57f, 0.56f, 1f) : room;   // round 10: the studio dimmed ("too bright")
                    continue;
                }

                bool wrong = cam.clearFlags != CameraClearFlags.SolidColor ||
                             cam.backgroundColor.a > 0.001f;

                if (!wrong) continue;

                if (LogCorrections && m_Corrected < 8)
                {
                    m_Corrected++;
                    Debug.Log($"[Passthrough] '{cam.name}' was {cam.clearFlags} " +
                              $"alpha {cam.backgroundColor.a:0.##} - forcing transparent clear.");
                }

                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Transparent;
            }
        }
    }
}
