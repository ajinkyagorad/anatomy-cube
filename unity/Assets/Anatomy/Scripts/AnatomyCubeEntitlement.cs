using System.Collections;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Store entitlement (VRC.Quest.Security.1; owner, 1 Nov 2026, App ID 1413278335201519). A paid app must check on start
    /// that the user owns it, and quit if not. Pattern from ListeningGarden's EntitlementCheck, which passed review.
    ///
    /// Compiled only with ANATOMY_CUBE_PLATFORM, which ServerBuild.BuildCubeAndroid sets for the cube APK alone (the
    /// Meta Platform SDK 205 is installed in the cube build project only; the 0.1.x line and the editor never see it):
    ///  - define off (editor, renders, self-test): logs ENTITLEMENT_SKIPPED, no platform call, no network;
    ///  - define on: Core.AsyncInitialize(AppId), then Entitlements.IsUserEntitledToApplication. ENTITLEMENT_OK goes on.
    ///    An error, a failed initialisation or no answer within 20 s logs ENTITLEMENT_FAIL, says so on the panel, and
    ///    quits a few seconds later.
    /// Only the platform uses the user ID to answer; the app never reads, stores or sends it (privacy policy).
    /// Testing: a build with the check quits when sideloaded by an account that does not own the app; install it from a
    /// release channel (ALPHA) the account is on.
    /// Meta's free trial (Try Before You Buy) is handled by the store: the check passes while the trial runs.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const string StoreAppId = "1413278335201519";   // the Quest App ID (public; the app secret is never in the app)
        const float EntitlementTimeout = 20f;
        public bool EntitlementDone { get; private set; }

        IEnumerator CheckEntitlement()
        {
#if ANATOMY_CUBE_PLATFORM && ANATOMY_CUBE_META_STORE
            bool done = false; string fail = null;
            void Fail(string why) { if (!done) { done = true; fail = why; } }
            try
            {
                void Ask() => Oculus.Platform.Entitlements.IsUserEntitledToApplication().OnComplete(m =>
                {
                    if (done) return;
                    if (m == null || m.IsError) { Fail("not entitled: " + (m != null ? m.GetError().Message : "no message")); return; }
                    done = true;
                });
                if (Oculus.Platform.Core.IsInitialized()) Ask();
                else Oculus.Platform.Core.AsyncInitialize(StoreAppId).OnComplete(init =>
                {
                    if (done) return;
                    if (init == null || init.IsError) { Fail("platform init: " + (init != null ? init.GetError().Message : "no message")); return; }
                    if (init.Data != null && init.Data.Result != Oculus.Platform.Models.PlatformInitializeResult.Success) { Fail("platform init: " + init.Data.Result); return; }
                    Ask();
                });
            }
            catch (System.Exception e) { Fail(e.GetType().Name + ": " + e.Message); }
            float end = Time.realtimeSinceStartup + EntitlementTimeout;
            while (!done && Time.realtimeSinceStartup < end) yield return null;
            if (!done) Fail($"no answer from the platform in {EntitlementTimeout:0} s");
            if (fail == null) { Debug.Log("[Cube] ENTITLEMENT_OK"); EntitlementDone = true; yield break; }
            Debug.LogError("[Cube] ENTITLEMENT_FAIL " + fail);
            Notify("This copy could not be verified with the Meta store. Please start Anatomy Cube from your library.", true);
            m_NoticeUntil = Time.unscaledTime + 30f;
            yield return new WaitForSecondsRealtime(8f);
            Application.Quit();
#else
            Debug.Log("[Cube] ENTITLEMENT_SKIPPED (private distribution)");
            EntitlementDone = true;
            yield break;
#endif
        }
    }
}
