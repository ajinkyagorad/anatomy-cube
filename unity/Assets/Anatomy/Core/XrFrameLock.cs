using Unity.Collections;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
#if UNITY_ANDROID || UNITY_EDITOR
using UnityEngine.XR.OpenXR.Features.Meta;
#endif

namespace Anatomy
{
    /// <summary>
    /// Requests a supported refresh rate of at least 72 Hz and verifies it periodically.
    /// Display refresh is not a measurement or guarantee of application frame rate.
    /// </summary>
    public class XrFrameLock : MonoBehaviour
    {
        public const float TargetHz = 72f;
        public const float FloorHz = 72f;
        public float RequestedHz { get; private set; }
        public float ActualHz { get; private set; }
        /// <summary>Foveation level requested by a performance governor (0..1), or negative for the default.</summary>
        public static float FoveationOverride = -1f;
        /// <summary>The Meta foveation level (0 off, 1 low, 2 medium, 3 high) the runtime reports after the last request, -1 = not
        /// read (editor, no session). The read-back is what proves on the headset that the level took.</summary>
        public static int FoveationFbReadback = -1;
        /// <summary>-guardFovDynamic: let the runtime's dynamic FFR (XR_FB_foveation_configuration) move below the guard's level.
        /// Off by default: one controller owns the GPU time.</summary>
        public static bool FoveationDynamic;
        static XRDisplaySubsystem s_Display;
#if UNITY_ANDROID && !UNITY_EDITOR
        static int s_FbSent = -1;
#endif

        XRDisplaySubsystem m_Display;
        float m_NextCheck;
        bool m_WarnedUnsupported;

        void Awake()
        {
            FoveationDynamic = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-guardFovDynamic") >= 0;
            Application.targetFrameRate = AnatomyEdition.Desktop ? -1 : (int)TargetHz;
            QualitySettings.vSyncCount = 0;
            QualitySettings.maxQueuedFrames = 2;
        }

        void OnApplicationFocus(bool focus)
        {
            if (focus) ResetRequest();
        }

        void OnApplicationPause(bool paused)
        {
            if (!paused) ResetRequest();
        }

        void ResetRequest()
        {
            m_Display = null;
            RequestedHz = ActualHz = 0f;
            m_NextCheck = 0f;
            m_WarnedUnsupported = false;
        }

        void Update()
        {
            if (Time.unscaledTime < m_NextCheck) return;
            m_NextCheck = Time.unscaledTime + 1f;
            Apply();
        }

        /// <summary>Apply <see cref="FoveationOverride"/> now (the frame guard: a lever must act this frame, not within a second).
        /// Both routes: the XR display's level (the SRP foveation API) and Meta's FB foveation call in Unity's OpenXR plugin
        /// (the project's foveation method is the Legacy API, which Meta's own feature drives through FBSetFoveationLevel; the
        /// Meta XR Core SDK's OVRPlugin is not in the APK, so nothing else would).</summary>
        public static void PushFoveation()
        {
            if (AnatomyEdition.Desktop || FoveationOverride < 0f) return;
            var d = s_Display;
            if (d != null && d.running) d.foveatedRenderingLevel = FoveationOverride;
            PushFb(FoveationOverride, true);
        }

        /// <summary>0..1 to Meta's levels: off, low (up to 0.37), medium (up to 0.75), high.</summary>
        public static int FbLevel(float level) => level <= 0.01f ? 0 : level < 0.375f ? 1 : level < 0.75f ? 2 : 3;

        static void PushFb(float level, bool now)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (s_FbSent == -2) return;   // the plugin has no such call: said once, not tried again
            int fb = FbLevel(level);
            if (fb == s_FbSent && !now) { try { FBGetFoveationLevel(out uint r); FoveationFbReadback = (int)r; } catch { } return; }
            try
            {
                if (!Internal_GetXRSession(out ulong session) || session == 0) return;
                FBSetFoveationLevel(session, (uint)fb, 0f, FoveationDynamic && fb >= 2 ? 1u : 0u);
                s_FbSent = fb;
                FBGetFoveationLevel(out uint read); FoveationFbReadback = (int)read;
            }
            catch (System.Exception e) { if (s_FbSent != -2) Debug.LogWarning("[Anatomy] FB foveation call not available: " + e.Message); s_FbSent = -2; }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // Unity OpenXR plugin exports (libUnityOpenXR.so, ext_oculus_foveation): the same calls Meta.XR.MetaXRFoveationFeature makes.
        [System.Runtime.InteropServices.DllImport("UnityOpenXR", EntryPoint = "FBSetFoveationLevel")]
        static extern void FBSetFoveationLevel(ulong session, uint level, float verticalOffset, uint dynamic);
        [System.Runtime.InteropServices.DllImport("UnityOpenXR", EntryPoint = "FBGetFoveationLevel")]
        static extern void FBGetFoveationLevel(out uint level);
        [System.Runtime.InteropServices.DllImport("UnityOpenXR", EntryPoint = "OpenXRInputProvider_GetXRSession")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)]
        static extern bool Internal_GetXRSession(out ulong session);
#endif

        // Choose the lowest supported rate meeting the floor for the largest frame
        // budget. Never fall back to 60 or choose 120 just because it is listed last.
        public static float PreferRate(float chosen, float candidate)
        {
            if (float.IsNaN(candidate) || float.IsInfinity(candidate) || candidate < FloorHz)
                return chosen;
            return chosen <= 0f || candidate < chosen ? candidate : chosen;
        }

        void Apply()
        {
            var manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            var loader = manager != null ? manager.activeLoader : null;
            var display = loader != null ? loader.GetLoadedSubsystem<XRDisplaySubsystem>() : null;
            if (display == null || !display.running)
            {
                m_Display = null;
                RequestedHz = ActualHz = 0f;
                return;
            }

            if (m_Display != display)
            {
                m_Display = display;
                RequestedHz = ActualHz = 0f;
                m_WarnedUnsupported = false;
            }

            // The matching OpenXR Foveated Rendering feature must be enabled in settings.
            // This is a request; read-back alone does not certify GPU/runtime support.
            s_Display = display;
            if (!AnatomyEdition.Desktop) { display.foveatedRenderingLevel = FoveationOverride >= 0f ? FoveationOverride : 0.5f; PushFb(FoveationOverride >= 0f ? FoveationOverride : 0.5f, false); }

            ActualHz = display.TryGetDisplayRefreshRate(out float actual) ? actual : 0f;
            if (RequestedHz >= FloorHz && ActualHz >= FloorHz)
            {
                Application.targetFrameRate = Mathf.CeilToInt(ActualHz);
                return;
            }

#if UNITY_ANDROID || UNITY_EDITOR
            float pick = 0f;
            var rates = default(NativeArray<float>);
            try
            {
                if (!display.TryGetSupportedDisplayRefreshRates(Allocator.Temp, out rates)) return;
                for (int i = 0; i < rates.Length; i++) pick = PreferRate(pick, rates[i]);
            }
            finally
            {
                if (rates.IsCreated) rates.Dispose();
            }

            if (pick <= 0f)
            {
                if (!m_WarnedUnsupported)
                    Debug.LogWarning("[Anatomy] No supported display rate meets the 72 Hz minimum.");
                m_WarnedUnsupported = true;
                return;
            }

            if (display.TryRequestDisplayRefreshRate(pick))
            {
                if (RequestedHz != pick)
                    Debug.Log($"[Anatomy] requested {pick:0.#} Hz; actual refresh and app FPS require verification.");
                RequestedHz = pick;
                Application.targetFrameRate = Mathf.CeilToInt(pick);
            }
#else
            // Desktop refresh belongs to the active PC OpenXR runtime; the Meta
            // Android refresh-request extension is not compiled into Windows players.
            RequestedHz = ActualHz;
            Application.targetFrameRate = ActualHz > 0 ? Mathf.CeilToInt(ActualHz) : -1;
            if (ActualHz > 0 && ActualHz < FloorHz && !m_WarnedUnsupported)
            {
                Debug.LogWarning("[Anatomy] PC OpenXR runtime is below the 72 Hz minimum.");
                m_WarnedUnsupported = true;
            }
#endif
            // Continue after delayed startup, resume, or an accepted request that the
            // runtime has not applied. There is no startup-only retry deadline.
        }
    }
}
