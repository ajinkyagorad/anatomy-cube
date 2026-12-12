using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ServerTools
{
    /// <summary>
    /// Enters play mode headlessly, lets a scene build itself, then writes a PNG of what
    /// the head camera sees plus a dump of the numbers that decide whether passthrough
    /// will work.
    ///
    /// This exists because "it is black on the headset" is not a debuggable statement.
    /// The editor Game view has no passthrough behind it, so an opaque clear and a
    /// correct one look identical there - and on the device there is no console. The PNG
    /// is written **with its alpha channel intact**, which is the whole point: if the
    /// background comes out transparent the clear is right and the fault is elsewhere,
    /// and if it comes out opaque black the clear is still wrong. That is the one
    /// question a screenshot can settle and reasoning cannot.
    ///
    ///   Unity -batchmode -executeMethod ServerTools.SceneShot.Run \
    ///         -shotScene Assets/Anatomy/Anatomy.unity -shotOut /tmp/anatomy.png
    ///
    /// No -quit: play mode needs frames to run, so the exit is ours to call.
    /// </summary>
    [InitializeOnLoad]
    public static class SceneShot
    {
        // Capture size, overridable with -shotWidth / -shotHeight.
        //
        // Through SessionState rather than a static, for the same reason every other job
        // parameter here is: the capture happens on the far side of a domain reload,
        // which wipes statics. A plain field set in Run() would be back to 1280x720 by
        // the time anything read it, and the failure is silent - a correct-looking
        // screenshot at the wrong resolution.
        //
        // 1280x720 remains the default because that is what the build page's gallery
        // strip wants. Store listings need 2560x1440, and upscaling a render is visibly
        // soft next to one that was actually drawn at size.
        const string WidthKey = "SceneShot.Width";
        const string HeightKey = "SceneShot.Height";

        static int Width => SessionState.GetInt(WidthKey, 1280);
        static int Height => SessionState.GetInt(HeightKey, 720);

        // Entering play mode reloads the domain, which wipes every static in this class
        // and silently drops an EditorApplication.update subscription made before the
        // switch - the run then hangs forever with no error. SessionState survives the
        // reload (and only the reload; it is gone when the editor exits), so the job is
        // parked there and picked up again on the other side.
        const string PendingKey = "SceneShot.Pending";
        const string OutKey = "SceneShot.Out";
        const string FramesKey = "SceneShot.Frames";
        const string DeadlineKey = "SceneShot.Deadline";

        static int s_Frames;

        /// <summary>Runs again after the domain reload; re-arms the capture if one is due.</summary>
        static SceneShot()
        {
            if (SessionState.GetBool(PendingKey, false) && EditorApplication.isPlayingOrWillChangePlaymode)
                Arm();
        }

        /// <summary>
        /// Idempotent, and deliberately called from both sides of the play-mode switch.
        ///
        /// The SessionState hand-off above assumes entering play mode always reloads the
        /// domain. It usually does - but Project Settings > Editor > Enter Play Mode
        /// Options can turn the reload off, and then the static constructor never runs
        /// again, nothing is ever subscribed, and the whole run sits there forever. So
        /// Run subscribes too: with a reload this is replaced by the one above, without
        /// one it is the only subscription there is.
        /// </summary>
        static void Arm()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        public static void Run()
        {
            string scene = Arg("-shotScene", "Assets/Anatomy/Anatomy.unity");

            if (!File.Exists(scene))
            {
                Debug.LogError($"[SceneShot] no such scene: {scene}");
                EditorApplication.Exit(2);
                return;
            }

            SessionState.SetBool(PendingKey, true);
            SessionState.SetString(OutKey, Arg("-shotOut", "/tmp/sceneshot.png"));
            SessionState.SetInt(FramesKey,
                int.TryParse(Arg("-shotFrames", "240"), out var f) ? f : 240);
            SessionState.SetInt(WidthKey,
                int.TryParse(Arg("-shotWidth", "1280"), out var w) ? w : 1280);
            SessionState.SetInt(HeightKey,
                int.TryParse(Arg("-shotHeight", "720"), out var h) ? h : 720);

            // A wall-clock deadline, because every other way this run can end assumes it
            // reaches play mode and stays there. A compile error, a refused EnterPlaymode
            // or a play session that stops early all leave the job pending with nothing
            // ticking, and there is no -quit - so the editor would sit on the build server
            // until someone noticed. timeSinceStartup is editor-process uptime and
            // survives the domain reload, which is exactly what this needs to measure.
            int timeout = int.TryParse(Arg("-shotTimeout", "600"), out var t) ? t : 600;
            SessionState.SetFloat(DeadlineKey, (float)EditorApplication.timeSinceStartup + timeout);

            Debug.Log($"[SceneShot] opening {scene}");
            EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);

            // Load a subset of the body. A capture waits a fixed number of frames, and
            // the whole set takes long enough that a full load never finishes inside any
            // reasonable frame budget - so without this the only photographable state is
            // the loading board. "-shotSystems 1,5" shoots the skeleton and the heart in
            // seconds; "-shotSystems all" is the default and shoots everything.
            string systems = Arg("-shotSystems", null);
            if (!string.IsNullOrEmpty(systems) && systems != "all")
            {
                var viewer = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>();
                if (viewer != null)
                {
                    // The manifest names systems "1: Skeletal system", so a leading digit
                    // plus the colon is a prefix match for a whole folder.
                    viewer.AutoLoad = systems.Split(',')
                        .Select(s => s.Trim() + ":")
                        .Where(s => s.Length > 1)
                        .ToArray();
                    Debug.Log($"[SceneShot] AutoLoad = {string.Join(" ", viewer.AutoLoad)}");
                }
                else
                {
                    Debug.LogWarning("[SceneShot] -shotSystems given but no AnatomyViewer in this scene");
                }
            }

            // Turn the body before shooting it. Yaw is a runtime control with no keyboard
            // reachable from batch mode, so without this the only angle this machine can
            // ever photograph is the front - which is exactly the limitation the control
            // was added to remove, and it would go unverified.
            string yaw = Arg("-shotYaw", null);
            if (!string.IsNullOrEmpty(yaw) && float.TryParse(yaw, out float degrees))
                SessionState.SetFloat(YawKey, degrees);
            else
                SessionState.SetFloat(YawKey, 0f);

            Arm();
            EditorApplication.EnterPlaymode();
        }

        const string YawKey = "SceneShot.Yaw";

        static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return fallback;
        }

        static void Tick()
        {
            // Checked before anything else, so it still fires on the paths that never
            // reach play mode at all.
            float deadline = SessionState.GetFloat(DeadlineKey, 0f);
            if (deadline > 0f && EditorApplication.timeSinceStartup > deadline)
            {
                EditorApplication.update -= Tick;
                SessionState.SetBool(PendingKey, false);
                Debug.LogError($"[SceneShot] TIMED OUT at {EditorApplication.timeSinceStartup:0}s " +
                               $"editor uptime, deadline was {deadline:0}s " +
                               $"(playing={EditorApplication.isPlaying}, " +
                               $"compiling={EditorApplication.isCompiling}, frames={s_Frames}). " +
                               "No capture was written.");
                EditorApplication.Exit(3);
                return;
            }

            if (!EditorApplication.isPlaying) return;

            // Opt-in readiness gate for full-atlas review captures. Editor update ticks
            // can exhaust a frame budget while asynchronous meshes are still loading.
            if (int.TryParse(Environment.GetEnvironmentVariable("ANATOMY_SHOT_REQUIRE_SYSTEMS"), out int required)
                && required > 0)
            {
                var anatomy = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>();
                var menu = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyWristMenu>();
                if (anatomy == null || anatomy.SystemCount < required || menu == null || menu.PanelTransform == null)
                    return; // The existing wall-clock timeout still applies.
            }

            if (Environment.GetEnvironmentVariable("ANATOMY_RELEASE_VALIDATE") == "1" &&
                !Anatomy.EditorTools.AnatomyReleaseValidation.Tick(UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>()))
                return;

            if (!Anatomy.EditorTools.AnatomyStoreCapture.Tick(UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>())) return;

            int target = SessionState.GetInt(FramesKey, 240);
            s_Frames++;

            // Ninety frames of lead-in, so a panel that has to be built, placed and
            // damped into position is settled by the time it is photographed.
            if (!s_Opened && s_Frames >= Mathf.Max(1, target - 90))
            {
                s_Opened = true;
                try { OpenWristPanel(); }
                catch (Exception e) { Debug.LogError($"[SceneShot] opening the wrist panel: {e}"); }
                try { ExtractSamplePiece(); }
                catch (Exception e) { Debug.LogError($"[SceneShot] extracting a sample piece: {e}"); }
                try { OpenExplode(); }
                catch (Exception e) { Debug.LogError($"[SceneShot] opening the explode: {e}"); }
            }

            // Re-aimed every frame once armed, because the body is still being placed and
            // scaled while the lead-in runs; a pose set once lands beside the figure.
            if (s_Opened)
            {
                try { AimTheRay(); }
                catch (Exception e) { Debug.LogError($"[SceneShot] aiming the ray: {e}"); }
            }

            if (s_Frames < target) return;

            EditorApplication.update -= Tick;
            SessionState.SetBool(PendingKey, false);

            try { Capture(SessionState.GetString(OutKey, "/tmp/sceneshot.png")); }
            catch (Exception e) { Debug.LogError($"[SceneShot] {e}"); }

            Debug.Log("[SceneShot] SHOT_DONE");
            EditorApplication.Exit(0);
        }

        static bool s_Opened;
        static Transform s_WristFocus;

        /// <summary>
        /// Opens the wrist panel for the capture, if one was asked for.
        ///
        /// The panel appears only while the left palm faces the head. That is the right
        /// gesture in a headset and completely unreachable from batch mode, so without
        /// this the app's main control surface could be built, wired and visibly wrong
        /// and no picture taken on this machine would ever show it - which is precisely
        /// the state the whole app was in before it was first photographed.
        /// </summary>
        /// <summary>The focus values that open and frame the wrist panel.</summary>
        static bool IsWristFocus(string focus) =>
            focus == "wrist" || focus == "functional" || focus == "controls" || focus == "about";

        static void OpenWristPanel()
        {
            string want = Arg("-shotFocus", "body");
            if (!IsWristFocus(want)) return;

            var menu = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyWristMenu>();
            if (menu == null)
            {
                Debug.LogWarning("[SceneShot] no AnatomyWristMenu in this scene");
                return;
            }

            menu.ForceVisible = true;
            if (want == "functional") menu.ShowFunctional();
            else if (want == "controls") menu.ShowControls();
            else if (want == "about") menu.ShowAbout();

            Debug.Log($"[SceneShot] wrist panel opened on page '{want}'");
        }

        static bool s_Extracted;

        /// <summary>
        /// Pulls one structure out so the sci-cube on an extracted part can be framed.
        /// Unreachable from batch mode otherwise: extract is a trigger pull.
        /// </summary>
        static void ExtractSamplePiece()
        {
            if (Arg("-shotFocus", "body") != "piece") return;
            if (s_Extracted) return;

            var viewer = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>();
            if (viewer == null || viewer.SystemCount == 0) return;

            var go = viewer.ExtractStructure(0, 0);
            if (go == null) return;

            s_Extracted = true;
            if (viewer.Body != null)
                go.transform.position = viewer.Body.position
                    + viewer.Body.right * (viewer.BodyHeight * 0.55f)
                    + Vector3.up * (viewer.BodyHeight * 0.15f);

            Debug.Log($"[SceneShot] extracted '{go.name}' for the piece menu.");
        }

        /// <summary>
        /// Holds the grip fan open so the per-layer names can be photographed.
        /// Batch mode has no grip, and those labels only exist while the fan is up.
        /// </summary>
        static void OpenExplode()
        {
            if (Arg("-shotFocus", "body") != "explode") return;

            var viewer = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>();
            if (viewer == null) return;

            viewer.ForcedExplode = 1f;
            Debug.Log("[SceneShot] explode forced open for layer captions.");
        }

        /// <summary>
        /// Points the right hand at something, so the aiming path can be photographed.
        ///
        /// XR Simulation registers no controllers in batch mode, so the right hand is
        /// never tracked here - and the ray, the reticle, the hover highlight and the
        /// structure label all hang off it being tracked. Every capture taken before this
        /// existed showed a body with no pointer in it, which is exactly what a completely
        /// broken pointer also looks like.
        ///
        /// -shotFocus pointer aims at the body; -shotFocus wrist aims at the wrist panel,
        /// which is the only way to see a row highlight under the ray.
        /// </summary>
        static void AimTheRay()
        {
            string want = Arg("-shotFocus", "body");
            if (want != "pointer" && want != "piece" && !IsWristFocus(want)) return;

            var hands = UnityEngine.Object.FindAnyObjectByType<Anatomy.XrHands>();
            if (hands == null) return;

            var cam = HeadCamera();
            if (cam == null) return;

            Transform target = null;
            if (want == "pointer")
            {
                var viewer = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>();
                target = viewer != null ? viewer.Body : null;
            }
            else if (want == "piece")
            {
                var cube = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyPieceMenu>();
                target = cube != null ? cube.transform : null;
            }
            else
            {
                var menu = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyWristMenu>();
                target = menu != null ? menu.PanelTransform : null;
            }

            if (target == null) return;

            // Down and to the right of the eyes: where a hand actually is, so the ray
            // arrives at the same oblique angle it does in use rather than straight down
            // the view axis, where a mis-aimed ray would be invisible.
            Vector3 hand = cam.transform.TransformPoint(new Vector3(0.22f, -0.28f, 0.12f));

            Vector3 aim = target.position - hand;
            if (aim.sqrMagnitude < 1e-4f) return;

            hands.SimulateRightHand(hand, Quaternion.LookRotation(aim.normalized, Vector3.up));
        }

        /// <summary>The enabled camera drawn last, matching how HeadRig picks one.</summary>
        static Camera HeadCamera()
        {
            Camera best = null;
            foreach (var cam in Camera.allCameras)
            {
                if (cam == null || cam.targetTexture != null) continue;
                if (best == null || cam.depth > best.depth) best = cam;
            }
            return best != null ? best : Camera.main;
        }

        static void Capture(string outPath)
        {
            var cam = HeadCamera();
            if (cam == null)
            {
                Debug.LogError("[SceneShot] no camera in the scene");
                return;
            }

            // XR Simulation drops a fake room (floor, wall, table) into play mode. It is
            // editor-only and never in the build, but it fills the background, so with it
            // present the capture cannot show what the app actually draws over
            // passthrough - which is the only reason this tool exists.
            // Destroying the root does not work: XR Simulation loads the environment into
            // a scene of its own and puts it back. Disabling the renderers does, and is
            // reversible, which matters because this runs against the live play session.
            int hidden = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                var root = r.transform.root;
                if (root == null || !root.name.StartsWith("DefaultSimulationEnvironment")) continue;
                r.enabled = false;
                hidden++;
            }
            Debug.Log($"[SceneShot] hid {hidden} simulation-environment renderers");

            // Anything whose shader failed to resolve renders black or magenta on device
            // while looking perfectly fine in the editor, where the shader is still in the
            // project. This is the check for that.
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                var m = r.sharedMaterial;
                if (m == null) { Debug.LogWarning($"[SceneShot] NULL MATERIAL on '{Path(r.transform)}'"); continue; }
                if (m.shader == null || m.shader.name.Contains("InternalError"))
                    Debug.LogWarning($"[SceneShot] BROKEN SHADER on '{Path(r.transform)}': {m.shader?.name}");
            }

            // What the app writes over passthrough is decided by this clear, so report it
            // as it stands at capture time rather than as it was set at Start.
            Debug.Log($"[SceneShot] clear at capture: flags={cam.clearFlags} alpha={cam.backgroundColor.a:0.###}");

            var bg = cam.backgroundColor;
            Debug.Log($"[SceneShot] camera='{cam.name}' clearFlags={cam.clearFlags} " +
                      $"background=({bg.r:0.###},{bg.g:0.###},{bg.b:0.###},a={bg.a:0.###}) " +
                      $"pos={cam.transform.position} fwd={cam.transform.forward} " +
                      $"near={cam.nearClipPlane}");

            // Everything the camera could possibly be looking at, and how far away it is.
            // A menu placed before the XR rig settles ends up somewhere absurd, and this
            // is what makes that obvious rather than inferred.
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                float d = Vector3.Distance(cam.transform.position, r.bounds.center);
                if (d > 12f) continue;
                Debug.Log($"[SceneShot]   renderer '{Path(r.transform)}' " +
                          $"d={d:0.###} centre={r.bounds.center} size={r.bounds.size} " +
                          $"mat={(r.sharedMaterial != null ? r.sharedMaterial.shader.name : "none")}");
            }

            // Frame the content rather than shooting from wherever the rig happens to
            // look. Under XR Simulation the head camera sits off to one side and points
            // at the floor, so every panel lands skewed at the edge of frame - which
            // makes correct layouts look broken and invites fixing things that are fine.
            // This is not cosmetic: a judgement about alignment taken from an oblique
            // shot is worthless.
            // The body root, not the whole scene. Framing everything drawn would include
            // the head-anchored HUD rows, which sit a metre from the eye and would drag
            // the frame onto them - the subject is the figure.
            var viewer = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyViewer>();
            Transform focus = viewer != null ? viewer.Body : null;

            // The wrist panel, when one was asked for and opening it worked. Opened
            // ninety frames ago by OpenWristPanel, not here: the panel is damped toward
            // the wrist, so framing it on the frame it is switched on catches it in
            // flight from wherever it was last parked. Resolved now rather than cached
            // then, because switching page destroys and rebuilds the panel object.
            // Gated on the request, not merely on the lead-in having run. s_Opened is set
            // on every capture - OpenWristPanel is what decides whether to do anything -
            // so keying off it alone stole the framing for every body shot too: the wrist
            // menu builds itself after a second whether or not it is visible, so
            // PanelTransform was non-null, the frame was aimed at an inactive panel with
            // no enabled renderers under it, and the capture silently fell all the way
            // back to the raw head pose. That is how the body ended up cropped at the
            // neck in a shot that reported success.
            // Tested against the pages that actually open the panel rather than against
            // "not body", because 'pointer' is also not 'body' and frames the figure - and
            // the not-body test quietly handed it a panel that was never made visible,
            // which fell through to the same uncropped-head-pose failure described above.
            bool framingPanel = false;
            if (s_Opened && IsWristFocus(Arg("-shotFocus", "body")))
            {
                var menu = UnityEngine.Object.FindAnyObjectByType<Anatomy.AnatomyWristMenu>();
                s_WristFocus = menu != null ? menu.PanelTransform : null;

                if (s_WristFocus != null) { focus = s_WristFocus; framingPanel = true; }
                else Debug.LogWarning("[SceneShot] wrist panel was never built - " +
                                      "framing the body instead");
            }

            if (Arg("-shotFocus", "body") == "piece" && viewer != null && viewer.InspectedPiece != null)
            {
                var card = viewer.InspectedPiece.Menu;
                if (card != null) { focus = card.transform; framingPanel = true; }
            }

            // Sampled BEFORE the yaw is applied, and this ordering is the whole point of
            // the feature. The camera stands where the user stands, which does not move
            // when the body turns - but it is derived from the body's own forward, so
            // reading it afterwards would swing the camera around with the figure and
            // every yaw would photograph the front. A back view that silently shows the
            // front is worse than no back view: it looks like proof.
            // The two subjects present opposite faces, and it is worth stating rather
            // than guessing: the body is rotated to LOOK AT the user, so its +Z points
            // back down the line the user stands on; the wrist panel is billboarded to
            // face AWAY from the head, so its readable side is -Z. One sign either way
            // and the capture is of the back of the subject, which for a panel is a blank
            // rectangle and for a skeleton is not obviously wrong at all.
            Vector3 viewDir = focus != null ? focus.forward : cam.transform.forward;
            if (framingPanel) viewDir = -viewDir;

            float wantYaw = SessionState.GetFloat(YawKey, 0f);
            if (viewer != null && Mathf.Abs(wantYaw) > 0.01f)
            {
                viewer.Yaw = wantYaw;
                viewer.ApplyBodyTransform();
                Debug.Log($"[SceneShot] body yawed to {wantYaw:0.#} degrees");
            }

            var bounds = new Bounds(cam.transform.position, Vector3.zero);
            bool any = false;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (!r.enabled) continue;
                if (focus != null && !r.transform.IsChildOf(focus)) continue;
                if (any) bounds.Encapsulate(r.bounds);
                else { bounds = r.bounds; any = true; }
            }

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1
            };

            // A camera of our own, so the live rig is never disturbed and the clear is
            // ours to set.
            var shotGo = new GameObject("SceneShotCam");
            var shotCam = shotGo.AddComponent<Camera>();
            shotCam.fieldOfView = cam.fieldOfView;
            shotCam.nearClipPlane = 0.01f;
            shotCam.farClipPlane = 200f;
            shotCam.cullingMask = cam.cullingMask;

            if (any && focus != null)
            {
                // Stand where the user is meant to stand. The body root is rotated to
                // face the user, so its +Z already points back down the line the user is
                // standing on - the camera goes along +Z and looks back down it. Getting
                // this sign wrong shoots the figure from behind, which is not obviously
                // wrong in a picture of a skeleton and would be believed.
                float radius = Mathf.Max(bounds.extents.magnitude, 0.2f);
                float dist = radius / Mathf.Tan(shotCam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
                shotGo.transform.position = bounds.center + viewDir * dist;
                shotGo.transform.rotation = Quaternion.LookRotation(-viewDir, Vector3.up);
                Debug.Log($"[SceneShot] framing {bounds.center} radius {radius:0.###} from {dist:0.###} m");
            }
            else
            {
                shotGo.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);

                // Loud, because this is a silent-degradation path: the capture still
                // succeeds, still writes a PNG and still exits zero, but the framing is
                // whatever the XR-simulated head happened to be doing - which is off to
                // one side, aimed at the floor. A cropped subject then looks like a
                // layout fault in the app rather than a fallback in the capture tool.
                Debug.LogWarning($"[SceneShot] NOTHING TO FRAME (focus=" +
                                 $"{(focus != null ? focus.name : "none")}, any={any}) - " +
                                 "shooting from the head pose, so the framing means nothing");
            }

            var prevActive = RenderTexture.active;

            // Diagnostic override, not a fix: AR Foundation leaves the live camera on
            // CameraClearFlags.Nothing because the compositor supplies the background.
            // Rendering that into an offscreen RT gives an uncleared buffer full of
            // garbage, so the alpha readings below would be meaningless. Clearing to
            // transparent here reproduces what the Quest compositor hands the app, and
            // makes "how much of the view does this scene claim as opaque" measurable.
            // A transparent clear is right for measuring coverage, but useless for judging
            // whether additive glow is visible: the PNG then gets composited onto white by
            // whatever views it, and additive light on white is invisible by definition.
            // -shotOnDark clears to a dim room colour instead, which is much closer to what
            // passthrough actually looks like in a normal room.
            bool onDark = Arg("-shotOnDark", "0") == "1";

            // The measuring pass is ALWAYS on a transparent clear, whatever the PNG is
            // wanted for. Coverage is read from the alpha channel, and the dim-room clear
            // writes alpha 1 across the whole frame - so with -shotOnDark every scene
            // scored opaque=100% passthrough=0.0%, a number that looks like a damning
            // measurement and is actually just the clear colour being reported back. The
            // dark pass is a second render, for looking at rather than for measuring.
            shotCam.clearFlags = CameraClearFlags.SolidColor;
            shotCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            shotCam.targetTexture = rt;
            shotCam.Render();

            RenderTexture.active = rt;
            var shot = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            shot.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            shot.Apply();

            ReportCoverage(shot);

            if (onDark)
            {
                shotCam.backgroundColor = Environment.GetEnvironmentVariable("ANATOMY_SHOT_DAYLIGHT")=="1" ? new Color(.82f,.82f,.78f,1f) : new Color(0.07f, 0.075f, 0.085f, 1f);
                shotCam.Render();
                shot.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                shot.Apply();
                Debug.Log("[SceneShot] re-rendered on a dim room colour for viewing; " +
                          "the coverage above is from the transparent pass.");
            }

            RenderTexture.active = prevActive;
            UnityEngine.Object.DestroyImmediate(shotGo);

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            File.WriteAllBytes(outPath, shot.EncodeToPNG());

            var corner = shot.GetPixel(2, 2);
            var centre = shot.GetPixel(Width / 2, Height / 2);
            Debug.Log($"[SceneShot] corner rgba=({corner.r:0.##},{corner.g:0.##},{corner.b:0.##},{corner.a:0.##}) " +
                      $"centre rgba=({centre.r:0.##},{centre.g:0.##},{centre.b:0.##},{centre.a:0.##})");
            Debug.Log($"[SceneShot] wrote {outPath}");
        }

        /// <summary>
        /// The number that decides whether this scene is usable in mixed reality: what
        /// fraction of the view the app claims as opaque. Every such pixel is one the
        /// user cannot see the real world through. Only meaningful on a transparent
        /// clear - see the caller.
        /// </summary>
        static void ReportCoverage(Texture2D shot)
        {
            var px = shot.GetPixels();
            int opaque = 0, partial = 0;
            foreach (var p in px)
            {
                if (p.a >= 0.95f) opaque++;
                else if (p.a > 0.02f) partial++;
            }
            Debug.Log($"[SceneShot] coverage: opaque={100f * opaque / px.Length:0.0}% " +
                      $"partial={100f * partial / px.Length:0.0}% " +
                      $"passthrough={100f * (px.Length - opaque - partial) / px.Length:0.0}%");
        }

        static string Path(Transform t)
        {
            var s = t.name;
            while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }
    }
}
