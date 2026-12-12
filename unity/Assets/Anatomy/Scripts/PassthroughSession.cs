using System.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Anatomy
{
    /// <summary>
    /// Guarantees the AR session actually runs, which is what puts the headset into
    /// passthrough rather than opaque VR.
    ///
    /// A transparent camera clear is necessary but not sufficient. OpenXR only switches
    /// its environment blend mode to alpha-blend while an AR session is *running* with
    /// an enabled camera manager; with no session the runtime stays in opaque mode and
    /// the app renders as normal VR — the room never appears no matter what the camera
    /// clears to. That is the difference between "black void" and "loads in VR", and
    /// only the session fixes the second one.
    ///
    /// Everything here is defensive because the rig comes from a prefab: the session
    /// may be missing, present but disabled, or brought up a frame late. Rather than
    /// assume the prefab is wired correctly in this scene, find each piece, create what
    /// is absent, enable what is disabled, and keep checking while the session settles.
    /// </summary>
    [DefaultExecutionOrder(-150)]
    public class PassthroughSession : MonoBehaviour
    {
        [Tooltip("Seconds to keep re-checking while the XR rig finishes coming up.")]
        public float SettleSeconds = 10f;

        ARSession m_Session;

        IEnumerator Start()
        {
            if (AnatomyEdition.Desktop)
            {
                foreach (var session in FindObjectsByType<ARSession>(FindObjectsInactive.Include)) session.enabled = false;
                foreach (var cameraManager in FindObjectsByType<ARCameraManager>(FindObjectsInactive.Include)) cameraManager.enabled = false;
                AnatomyEnvironment.Set(RoomMode.Theater);
                yield break;
            }
            float deadline = Time.unscaledTime + SettleSeconds;
            bool announced = false;

            while (Time.unscaledTime < deadline)
            {
                Ensure();

                if (!announced && ARSession.state == ARSessionState.SessionTracking)
                {
                    announced = true;
                    Debug.Log("[Passthrough] AR session tracking - passthrough should be live.");
                }

                yield return new WaitForSeconds(0.25f);
            }

            // One clear line in the log that says which of the two failures happened.
            Debug.Log($"[Passthrough] final state: {ARSession.state}, " +
                      $"session={(m_Session != null ? (m_Session.enabled ? "enabled" : "disabled") : "MISSING")}");
        }

        void Ensure()
        {
            // --- session ---
            if (m_Session == null) m_Session = FindAnyObjectByType<ARSession>(FindObjectsInactive.Include);

            if (m_Session == null)
            {
                var go = new GameObject("AR Session");
                m_Session = go.AddComponent<ARSession>();
                go.AddComponent<ARInputManager>();
                Debug.LogWarning("[Passthrough] no ARSession in scene - created one. " +
                                 "Without it the runtime stays in opaque VR mode.");
            }

            if (!m_Session.gameObject.activeSelf) m_Session.gameObject.SetActive(true);
            if (!m_Session.enabled) m_Session.enabled = true;

            // AR Foundation will not start a session that was left switched off.
            m_Session.attemptUpdate = true;

            // --- camera manager on whichever camera is actually rendering ---
            foreach (var cam in Camera.allCameras)
            {
                if (cam == null || cam.targetTexture != null) continue;

                // A VR room chosen during the first seconds keeps the feed off (AnatomyEnvironment.Apply).
                bool feed = AnatomyEnvironment.Mode == RoomMode.Passthrough;
                var manager = cam.GetComponent<ARCameraManager>();
                if (manager == null) manager = cam.gameObject.AddComponent<ARCameraManager>();
                if (manager.enabled != feed) manager.enabled = feed;

                // The background is what composites the passthrough feed under the scene.
                var background = cam.GetComponent<ARCameraBackground>();
                if (background == null) background = cam.gameObject.AddComponent<ARCameraBackground>();
                if (background.enabled != feed) background.enabled = feed;
            }

            MuteRoomBoundary();
        }

        /// <summary>
        /// This is a passthrough app: the room is the environment. AR plane/mesh
        /// visualisers and the Quest guardian are a second "room" drawn on top of
        /// the real one, which is the opposite of what passthrough is for.
        /// </summary>
        static void MuteRoomBoundary()
        {
            string[] mute =
            {
                "ARPlaneManager", "ARMeshManager", "ARPlane",
                "AROcclusionManager", "ARAnchorManager",
            };

            foreach (var b in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (b == null) continue;
                string t = b.GetType().Name;
                for (int i = 0; i < mute.Length; i++)
                    if (t == mute[i])
                    {
                        b.enabled = false;
                        if (t == "ARPlane") b.gameObject.SetActive(false);
                        break;
                    }
            }
        }
    }
}
