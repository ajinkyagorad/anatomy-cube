using UnityEngine;
using UnityEngine.XR.ARFoundation;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Meta;
#endif

namespace Anatomy
{
    /// <summary>
    /// The Guardian boundary, per room (17 Nov 2026, owner: "passthrough app: it must not show the Guardian boundary").
    ///
    /// Two owner rules hold at once. Round 11: the cube has VR rooms that hide the real room, so it is NOT a boundaryless
    /// app (no BOUNDARYLESS_APP in the manifest) and the Guardian stays on there. Round 2 of 0.2.54: while REAL ROOM
    /// (passthrough) is what the person sees, the Guardian is hidden, as a passthrough app may. Meta's
    /// XR_META_boundary_visibility (Unity's BoundaryVisibilityFeature, enabled for the cube APK only by
    /// AnatomyBuildHygiene.ConfigureBoundary, permission BOUNDARY_VISIBILITY kept by AnatomyAndroidManifest) does exactly
    /// that: the app asks for suppression while passthrough renders and the runtime refuses
    /// (XR_BOUNDARY_VISIBILITY_SUPPRESSION_NOT_ALLOWED_META) whenever it does not.
    ///
    /// The room is read from AnatomyEnvironment.Mode every frame, so no switch path can be missed. Entering a VR room asks
    /// for the Guardian back BEFORE the camera feed is switched off (AnatomyEnvironment.Apply calls Request first); a
    /// refused suppression is retried while passthrough is actually rendering; a runtime report of "suppressed" while a
    /// VR room is shown is answered at once with another "visible" request. Suppression is never asked for in a VR room.
    /// Every request and its XrResult is logged as [Boundary]; Status is shown on the frame-rate line (PerfHud).
    /// </summary>
    public sealed class AnatomyBoundary : MonoBehaviour
    {
        public enum Want { Unknown, Hidden, Shown }

        /// <summary>What the app is asking for: Hidden in REAL ROOM, Shown in every VR room.</summary>
        public static Want Desired { get; private set; } = Want.Unknown;
        /// <summary>Last runtime report: true = suppressed (hidden), false = visible, null = not reported yet.</summary>
        public static bool? RuntimeHidden { get; private set; }
        /// <summary>True when the feature is live on this device (the cube APK on a Quest); false in the editor and the store line.</summary>
        public static bool Available { get; private set; }
        /// <summary>Requests sent so far, and the last XrResult as an int (0 = XR_SUCCESS). Log and self-test.</summary>
        public static int Requests { get; private set; }
        public static int LastResult { get; private set; }
        /// <summary>One line for the frame-rate readout, e.g. "boundary: hidden (passthrough)". Empty when not applicable.</summary>
        public static string Status { get; private set; } = "";

        const int NotAllowed = 1000528000;   // XR_BOUNDARY_VISIBILITY_SUPPRESSION_NOT_ALLOWED_META
        static AnatomyBoundary s_Runner;
        static bool s_Ready;                  // the feature lookup has run (Start)
        static bool s_Accepted;               // the last request for Desired returned XR_SUCCESS
        static float s_NextTry;
        static int s_Refused, s_Sent;
        static volatile int s_Reported;       // set by the native callback (any thread): 0 none, 1 shown, 2 hidden

#if UNITY_ANDROID && !UNITY_EDITOR
        static BoundaryVisibilityFeature s_Feature;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (s_Runner != null) return;
            var go = new GameObject("AnatomyBoundary") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            s_Runner = go.AddComponent<AnatomyBoundary>();
        }

        void Start()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                s_Feature = OpenXRSettings.Instance != null ? OpenXRSettings.Instance.GetFeature<BoundaryVisibilityFeature>() : null;
                Available = s_Feature != null && s_Feature.enabled;
                if (Available)
                {
                    s_Feature.boundaryVisibilityChanged += (_, v) => s_Reported = v == XrBoundaryVisibility.VisibilitySuppressed ? 2 : 1;
                    var now = s_Feature.currentVisibility;
                    if (now == XrBoundaryVisibility.VisibilitySuppressed) RuntimeHidden = true;
                    else if (now == XrBoundaryVisibility.VisibilityNotSuppressed) RuntimeHidden = false;
                }
            }
            catch (System.Exception e) { Available = false; Debug.LogWarning("[Boundary] feature lookup failed: " + e.Message); }
#endif
            s_Ready = true;
            Debug.Log(Available ? "[Boundary] XR_META_boundary_visibility live: Guardian hidden in REAL ROOM only, shown in VR rooms"
                                : "[Boundary] boundary visibility not live here (editor, store line, or a runtime without the extension): the Guardian is left to the system");
            Request();
        }

        void Update()
        {
            int reported = s_Reported;
            if (reported != 0) { s_Reported = 0; OnRuntime(reported == 2); }
            var want = WantFor(AnatomyEnvironment.Mode);
            if (want != Desired) { Request(); return; }
            if (Time.unscaledTime < s_NextTry) return;
            bool done = s_Accepted && (want == Want.Hidden ? RuntimeHidden != false : RuntimeHidden != true);
            if (done) return;
            // Suppression only once passthrough is actually rendering (the runtime refuses it before that).
            if (want == Want.Hidden && !PassthroughRendering()) { s_NextTry = Time.unscaledTime + 0.25f; return; }
            Send(want);
        }

        static Want WantFor(RoomMode mode) => mode == RoomMode.Passthrough ? Want.Hidden : Want.Shown;

        /// <summary>
        /// Ask for the visibility that matches the current room. AnatomyEnvironment.Apply calls this at the top of every
        /// room change, so leaving REAL ROOM brings the Guardian back while the camera feed is still on.
        /// </summary>
        public static void Request()
        {
            var want = WantFor(AnatomyEnvironment.Mode);
            bool changed = want != Desired;
            Desired = want; s_Accepted = false; s_Refused = 0; s_Sent = 0; s_NextTry = 0f;
            if (changed) Debug.Log($"[Boundary] room {AnatomyEnvironment.Mode}: want the Guardian {(want == Want.Hidden ? "HIDDEN (passthrough)" : "SHOWN (VR room)")}");
            if (s_Ready && (want == Want.Shown || PassthroughRendering())) Send(want);
            UpdateStatus();
        }

        static void Send(Want want)
        {
            // Never suppress in a VR room: the room is checked again at the moment of the call.
            if (want == Want.Hidden && AnatomyEnvironment.Mode != RoomMode.Passthrough) return;
            if (!s_Ready) return;   // Update sends it once Start has looked the feature up
            if (!Available) { s_Accepted = true; UpdateStatus(); return; }   // (editor, store line: nothing to ask)
            int result = 0;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                result = (int)s_Feature.TryRequestBoundaryVisibility(want == Want.Hidden
                    ? XrBoundaryVisibility.VisibilitySuppressed : XrBoundaryVisibility.VisibilityNotSuppressed);
            }
            catch (System.Exception e) { result = -1; Debug.LogWarning("[Boundary] request threw: " + e.Message); }
#endif
            Requests++; s_Sent++;
            LastResult = result;
            s_Accepted = result == 0;
            string what = want == Want.Hidden ? "SUPPRESSED" : "NOT_SUPPRESSED";
            if (s_Accepted)
            {
                if (s_Refused > 0 || s_Sent <= 3 || s_Sent % 30 == 0)
                    Debug.Log($"[Boundary] request {what}: XR_SUCCESS (0){(s_Refused > 0 ? $" after {s_Refused} refusal(s)" : "")}{(s_Sent > 1 ? $", request {s_Sent} for this room (the runtime had not followed)" : "")}");
                s_Refused = 0;
                s_NextTry = Time.unscaledTime + 2f;   // if the runtime has not followed within 2 s, ask again
            }
            else
            {
                s_Refused++;
                // Quick retries while passthrough comes up (splash, a room switch), then every 2 s.
                s_NextTry = Time.unscaledTime + (s_Refused < 40 ? 0.25f : 2f);
                if (s_Refused <= 3 || s_Refused % 20 == 0)
                    Debug.Log($"[Boundary] request {what} refused: " +
                              (result == NotAllowed ? "XR_BOUNDARY_VISIBILITY_SUPPRESSION_NOT_ALLOWED_META" : "XrResult") +
                              $" ({result}), try {s_Refused}, room {AnatomyEnvironment.Mode}; retrying");
            }
            UpdateStatus();
        }

        static void OnRuntime(bool hidden)
        {
            RuntimeHidden = hidden;
            Debug.Log($"[Boundary] runtime reports the Guardian {(hidden ? "HIDDEN" : "SHOWN")} (room {AnatomyEnvironment.Mode})");
            bool vrRoom = AnatomyEnvironment.Mode != RoomMode.Passthrough;
            // A VR room must never run without the Guardian: ask again at once.
            if (hidden && vrRoom) { s_Accepted = false; s_NextTry = 0f; }
            // REAL ROOM but the runtime brought it back (resume, focus loss, passthrough paused): retry suppression.
            else if (!hidden && !vrRoom) { s_Accepted = false; s_NextTry = Time.unscaledTime + 0.5f; }
            UpdateStatus();
        }

        /// <summary>Passthrough is what the person sees: REAL ROOM, a tracking AR session and a live camera feed.</summary>
        static bool PassthroughRendering()
        {
            if (AnatomyEnvironment.Mode != RoomMode.Passthrough) return false;
#if UNITY_EDITOR
            return true;
#else
            if (ARSession.state < ARSessionState.SessionTracking) return false;
            var cam = Camera.main;
            var manager = cam != null ? cam.GetComponent<ARCameraManager>() : null;
            return manager == null || manager.enabled;
#endif
        }

        static void UpdateStatus()
        {
            // Only where the feature is live (the cube APK on a Quest): the editor's captures and the store line show nothing.
            if (!Available) { Status = ""; return; }
            string room = Desired == Want.Hidden ? "passthrough" : "VR room";
            string asked = Desired == Want.Hidden ? "hidden" : "shown";
            string state;
            if (RuntimeHidden.HasValue && (s_Accepted || RuntimeHidden.Value == (Desired == Want.Hidden))) state = RuntimeHidden.Value ? "hidden" : "shown";
            else if (!s_Accepted && Desired == Want.Hidden && s_Refused > 0) state = $"shown, asking to hide ({s_Refused})";
            else state = s_Accepted ? asked : "asking";
            Status = $"boundary: {state} ({room})";
        }
    }
}
