using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>
    /// Builds the Anatomy scene and registers it in Build Settings.
    ///
    /// The scene is generated rather than hand-authored: a scene asset edited by hand
    /// drifts from the code that populates it, and nothing notices until a build looks
    /// wrong in the headset. Everything in the scene is either the MR rig prefab or a
    /// component that builds its own content at runtime, so this file is the whole
    /// authoring surface.
    /// </summary>
    public static class AnatomySceneBuilder
    {
        public const string ScenePath = "Assets/Anatomy/Anatomy.unity";

        [MenuItem("Anatomy/Build Anatomy Scene")]
        public static void BuildMenu() => Build();

        /// <summary>Returns false if the scene was not built, so callers can react.</summary>
        public static bool Build() => Build(ScenePath, false);

        public const string CubeScenePath = "Assets/Anatomy/AnatomyCube.unity";

        /// <summary>Cube-section branch: the same app plus AnatomyCubeSection, saved to its own scene.</summary>
        public static bool BuildCube() => Build(CubeScenePath, true);

        static bool Build(string scenePath, bool cube)
        {
            AnatomyBuildHygiene.Apply();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // The MR rig: the template prefab, which carries the XR Origin, the tracked
            // pose driver, the AR session and the passthrough-capable camera.
            var rigPath = AssetDatabase.FindAssets("\"MR Interaction Setup\" t:Prefab")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => p.EndsWith(".prefab"));

            if (string.IsNullOrEmpty(rigPath))
            {
                Debug.LogError("[Anatomy] MR Interaction Setup prefab not found; scene not built.");
                return false;
            }

            PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(rigPath));

            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android)
            {
                var origin = Object.FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
                if (origin == null) throw new System.InvalidOperationException("XR origin missing.");
                origin.RequestedTrackingOriginMode = Unity.XR.CoreUtils.XROrigin.TrackingOriginMode.Device;
            }

            // The permissions prefab is not optional and its absence is silent. It
            // requests the Android runtime permissions Quest passthrough depends on;
            // without it the camera clears transparent exactly as intended and the
            // compositor still shows black, because passthrough was never granted.
            var permPath = AssetDatabase.FindAssets("\"Permissions Manager\" t:Prefab")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => p.EndsWith(".prefab"));

            if (string.IsNullOrEmpty(permPath))
                Debug.LogError("[Anatomy] Permissions Manager prefab not found - " +
                               "passthrough will be black on device.");
            else
                PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(permPath));

            var host = new GameObject("Anatomy");
            if (cube)
            {
                // The volume viewer only: no atlas viewer, wrist dock, region guide, organ
                // presets or Joint Action. Those stay in the store line; the owner asked for
                // them to be silenced here (2026-10-31). XrHands is added up front because the
                // components that used to create it are not in this scene.
                host.AddComponent<XrHands>();
                host.AddComponent<XrFrameLock>();
                host.AddComponent<PassthroughEnforcer>();
                host.AddComponent<PassthroughSession>();
                host.AddComponent<PerfHud>();
                AddControllerGuide(host);                // Touch Plus models + button labels
                host.AddComponent<AnatomyCubeSection>();
                DisableOrphanedTemplateManagers(scene);
                MuteTemplateRays(scene);
                Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
                EditorSceneManager.SaveScene(scene, scenePath);
                Debug.Log($"[Anatomy] cube scene built at {scenePath}");
                return true;
            }
            host.AddComponent<AnatomyViewer>();
            host.AddComponent<AnatomyGrab>();           // extract, move, two-hand transform
            host.AddComponent<AnatomyPointer>();        // the ray and reticle you aim with
            host.AddComponent<AnatomyControls>();       // thumbsticks: turn, move, resize
            host.AddComponent<AnatomyWristMenu>();      // left-wrist control panel
            host.AddComponent<XrFrameLock>();           // 72 Hz request
            host.AddComponent<PassthroughEnforcer>();   // permanent transparent clear
            host.AddComponent<PassthroughSession>();    // guarantees the AR session runs
            host.AddComponent<PerfHud>();               // FPS + visible triangle cost

            AddControllerGuide(host);

            DisableOrphanedTemplateManagers(scene);
            MuteTemplateRays(scene);

            Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
            EditorSceneManager.SaveScene(scene, scenePath);
            if (!cube) AddToBuildSettings();   // the cube branch passes its scene to BuildPlayer explicitly

            Debug.Log($"[Anatomy] scene built at {scenePath}");
            return true;
        }

        /// <summary>
        /// The official Meta Quest Touch Plus controller models (from the Meta XR Core SDK's
        /// OVRControllerPrefab) on both hands, with AnatomyControllerGuide labelling every
        /// button. It also hides the MR template's generic controller visuals.
        /// </summary>
        static void AddControllerGuide(GameObject host)
        {
            var guide = host.AddComponent<AnatomyControllerGuide>();
            var controllerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.meta.xr.sdk.core/Prefabs/OVRControllerPrefab.prefab");
            if (controllerPrefab == null) throw new System.InvalidOperationException("Official Touch Plus prefab missing.");
            var helper = controllerPrefab.GetComponent<OVRControllerHelper>();
            for (int side = 0; side < 2; side++)
            {
                var source = side == 0 ? helper.m_modelMetaTouchPlusLeftController : helper.m_modelMetaTouchPlusRightController;
                var model = Object.Instantiate(source,host.transform);
                model.name = "Official Touch Plus " + (side == 0 ? "Left" : "Right");
                model.transform.localPosition = source.transform.localPosition;
                model.transform.localRotation = source.transform.localRotation;
                model.transform.localScale = source.transform.localScale;
                model.SetActive(false);
                for (int control=0;control<5;control++)
                    if (AnatomyControllerGuide.FindControl(model.transform,side,control)==null)
                        throw new System.InvalidOperationException("Official controller control bone missing.");
                if (side == 0) guide.LeftModel=model.transform; else guide.RightModel=model.transform;
            }
        }

        /// <summary>
        /// Switches off the template's demo-content managers.
        ///
        /// They ship inside MR Interaction Setup, which has to be kept, but they
        /// dereference the sample scene's furniture - which is not here and never will
        /// be. Left enabled they throw once per frame, forever: the first play session
        /// of this app logged 2,400 NullReferenceExceptions out of GoalManager.Update in
        /// twenty seconds, plus one apiece from SpawnedObjectsManager and
        /// OcclusionManager at Start.
        ///
        /// That is not cosmetic. A log at that rate is throttled on Android, so the one
        /// message that would explain a real fault is the one that gets dropped, and the
        /// per-frame exception costs frames in an app whose whole budget argument is
        /// frames. Matched by type name rather than by reference because taking a
        /// compile-time dependency on the template assembly would make this builder stop
        /// compiling if the template is ever updated or removed.
        /// </summary>
        static void DisableOrphanedTemplateManagers(UnityEngine.SceneManagement.Scene scene)
        {
            string[] orphans =
            {
                "GoalManager", "SpawnedObjectsManager", "OcclusionManager",
                "ObjectSpawner", "ARTemplateMenuManager",
            };

            int disabled = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var b in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (b == null) continue;

                    foreach (var o in orphans)
                        if (b.GetType().Name == o) { b.enabled = false; disabled++; break; }
                }

            Debug.Log($"[Anatomy] disabled {disabled} orphaned template manager(s).");
        }

        /// <summary>
        /// The MR rig draws its own XRI rays on both hands. This app has one pointer,
        /// drawn by AnatomyPointer, and a second ray from the same hand is a bug.
        /// </summary>
        static void MuteTemplateRays(UnityEngine.SceneManagement.Scene scene)
        {
            string[] mute =
            {
                "XRInteractorLineVisual", "XRInteractorReticleVisual",
                "PinchVizController", "CurveVisualController",
            };

            int n = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var b in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (b == null) continue;
                    foreach (var o in mute)
                        if (b.GetType().Name == o) { b.enabled = false; n++; break; }
                }

            Debug.Log($"[Anatomy] muted {n} template ray visual(s) in the scene.");
        }

        /// <summary>
        /// One scene, at index 0. Written rather than appended: this is a single-scene
        /// app, and a stale entry left over from a rename would either ship a scene
        /// nobody meant to ship or open the wrong one.
        /// </summary>
        static void AddToBuildSettings()
        {
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log($"[Anatomy] Build Settings set to {ScenePath} at index 0.");
        }

        /// <summary>
        /// Headless entry point. Exits non-zero when the scene was not built: an earlier
        /// version exited 0 unconditionally, so a missing rig prefab logged an error and
        /// then told the calling script everything was fine, and the APK was built
        /// without the scene.
        /// </summary>
        public static void BuildCubeHeadless()
        {
            bool ok = BuildCube();
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void BuildHeadless()
        {
            bool ok = Build();
            AssetDatabase.SaveAssets();
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
