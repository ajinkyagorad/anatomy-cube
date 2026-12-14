using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;              // NamedBuildTarget
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;          // GraphicsDeviceType

/// <summary>
/// Headless APK build for Z-Anatomy XR on the build server.
///
/// Deliberately does NOT override the XR, URP or SDK settings - the project is already
/// configured for Quest, and a build script that quietly reconfigures the player is a
/// build that cannot be reproduced by pressing Build in the editor. Only the product
/// identity and the version are stamped here, so every artefact agrees about them.
/// </summary>
public static class ServerBuild
{
    // An isolated output is useful for controller test APKs that are not published.
    static string OutputDir => Environment.GetEnvironmentVariable("ANATOMY_BUILD_OUTDIR")
        ?? "/home/triton/builds/z-anatomy-xr";

    const string Product = "AnatomyXR";
    const string DisplayTitle = "Anatomy — Corpus Atlas XR";
    const string Company = "Triton";
    const string BundleId = "com.triton.zanatomyxr";

    // Marketing version. Bump by hand for a real release; the build number after it
    // comes from bundleVersionCode, which increments on every build.
    const string ReleaseVersion = "0.1";

    static string[] EnabledScenes() =>
        EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();

    /// <summary>
    /// Refuses to build under -nographics.
    ///
    /// This is the most expensive failure this class of project has: with no graphics
    /// device Unity writes a boot.config without the Vulkan xr-* entries, so the player
    /// comes up with no XR display subsystem and the headset shows a black screen instead
    /// of passthrough - while the build log reports complete success and the APK installs
    /// and launches normally. Nothing downstream can detect it, and on the device there is
    /// no console to ask. So it is caught at the only point where it is still cheap.
    ///
    /// Checked two ways because either can be true on its own: the flag as passed, and the
    /// graphics device Unity actually ended up with.
    /// </summary>
    static bool HeadlessGraphics(out string why)
    {
        if (Environment.GetCommandLineArgs().Any(a => a == "-nographics"))
        {
            why = "-nographics was passed on the command line";
            return true;
        }

        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
        {
            why = "Unity has no graphics device (graphicsDeviceType=Null)";
            return true;
        }

        why = null;
        return false;
    }

    public static void Diagnostics()
    {
        Debug.Log($"[ServerBuild] Unity {Application.unityVersion}");
        Debug.Log($"[ServerBuild] product={PlayerSettings.productName} company={PlayerSettings.companyName}");
        Debug.Log($"[ServerBuild] minSdk={PlayerSettings.Android.minSdkVersion} " +
                  $"targetSdk={PlayerSettings.Android.targetSdkVersion} " +
                  $"arch={PlayerSettings.Android.targetArchitectures}");
        Debug.Log($"[ServerBuild] androidSupported={BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android)}");
        Debug.Log($"[ServerBuild] graphicsDeviceType={SystemInfo.graphicsDeviceType} " +
                  $"headless={HeadlessGraphics(out _)}");

        var enabled = EnabledScenes();
        for (int i = 0; i < enabled.Length; i++)
            Debug.Log($"[ServerBuild] scene[{i}]={enabled[i]}");

        Debug.Log("[ServerBuild] DIAGNOSTICS_OK");
        EditorApplication.Exit(0);
    }

    /// <summary>
    /// Compile-only check. Reaching this method at all means both script assemblies
    /// built, because Unity will not invoke an editor method out of an assembly that
    /// failed to compile - which makes it a far more dependable answer than grepping a
    /// log for "error CS".
    /// </summary>
    public static void Compile()
    {
        Debug.Log($"[ServerBuild] COMPILE_OK - Unity {Application.unityVersion}");
        EditorApplication.Exit(0);
    }

    public static void BuildAndroid()
    {
        if (HeadlessGraphics(out string why))
        {
            Debug.LogError($"[ServerBuild] REFUSING TO BUILD: {why}. The APK would ship " +
                           "without the Vulkan xr-* entries in boot.config and show a black " +
                           "screen instead of passthrough, with a completely successful build " +
                           "log. Run Unity under xvfb-run instead of -nographics.");
            EditorApplication.Exit(5);
            return;
        }

        Directory.CreateDirectory(OutputDir);

        // Regenerate the scene rather than trusting whatever is on disk. The scene is
        // generated from code, so a stale asset is a build of an older app that reports
        // itself as the current one.
        if (!Anatomy.EditorTools.AnatomySceneBuilder.Build())
        {
            Debug.LogError("[ServerBuild] scene build failed; refusing to package.");
            EditorApplication.Exit(4);
            return;
        }

        var scenes = EnabledScenes();
        if (scenes.Length == 0)
        {
            Debug.LogError("[ServerBuild] No enabled scenes in Build Settings.");
            EditorApplication.Exit(4);
            return;
        }

        for (int i = 0; i < scenes.Length; i++)
            Debug.Log($"[ServerBuild] scene[{i}]={scenes[i]}");

        PlayerSettings.productName = DisplayTitle;
        PlayerSettings.companyName = Company;
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, BundleId);

        // Monotonic build number: Android refuses to install an older versionCode over a
        // newer one, so this must only ever go up.
        int build = Mathf.Max(1, PlayerSettings.Android.bundleVersionCode + 1);
        PlayerSettings.Android.bundleVersionCode = build;
        PlayerSettings.bundleVersion = $"{ReleaseVersion}.{build}";

        AssetDatabase.SaveAssets();

        // Name the delivered APK explicitly; Gradle's launcher-release.apk is only an intermediate.
        var apk = Path.Combine(OutputDir, $"{Product}-Quest3-v{PlayerSettings.bundleVersion}.apk");

        Debug.Log($"[ServerBuild] {Product} {PlayerSettings.bundleVersion} " +
                  $"(code {build}) -> {Path.GetFileName(apk)}");

        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = apk,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.None,
        });

        var summary = report.summary;
        Debug.Log($"[ServerBuild] result={summary.result} errors={summary.totalErrors} " +
                  $"warnings={summary.totalWarnings} duration={summary.totalTime}");

        if (summary.result != BuildResult.Succeeded || summary.totalErrors > 0)
        {
            foreach (var step in report.steps)
                foreach (var msg in step.messages.Where(m =>
                             m.type == LogType.Error || m.type == LogType.Exception).Take(5))
                    Debug.LogError($"[ServerBuild] {step.name}: {msg.content}");

            Debug.LogError($"[ServerBuild] BUILD FAILED: {summary.result}");
            EditorApplication.Exit(1);
            return;
        }

        if (!File.Exists(apk))
        {
            Debug.LogError($"[ServerBuild] SUCCESS REPORTED BUT ARTIFACT MISSING: {apk}");
            EditorApplication.Exit(2);
            return;
        }

        // Native OpenXR loads this dynamically, so ordinary ELF dependency checks
        // and a successful Unity build do not catch its absence.
        using (var zip = System.IO.Compression.ZipFile.OpenRead(apk))
        {
            foreach (var library in new[] { "libopenxr_loader.so", "libUnityOpenXR.so" })
                if (zip.GetEntry("lib/arm64-v8a/" + library) == null)
                    throw new BuildFailedException("APK cannot start XR: missing " + library);
        }

        Debug.Log($"[ServerBuild] BUILD_OK {apk} ({new FileInfo(apk).Length / (1024f * 1024f):F1} MB)");
        EditorApplication.Exit(0);
    }

    // Cube branch version: bump both for every cube APK so older ones are never overwritten.
    // One version line (owner, 15 Nov 2026: "no alpha / beta labels ... continue the store numbering"): the store has
    // 0.2.50 (code 20051); Cellular and surgery are added on top of it as 0.2.51, 0.2.52, ... The two test builds named
    // 0.3.0-alpha1 / -alpha2 (codes 20300, 20301) were never published; a headset holding one must uninstall it once.
    const string CubeVersion = "0.2.85";
    const int CubeCode = 20086;
    const string CubeLabel = "";         // never a label again; kept so the file name line below stays as it was

    // A runtime view change is not a distribution switch. This private variant
    // accepts only the independently generated primary bank and approved skies.
    public static bool VerifyCubeAtlas()
    {
        string marker = Path.Combine(Application.dataPath, "Resources/BodyPartsOnly.txt");
        string manifest = Path.GetFullPath(Path.Combine(Application.dataPath, "../bodyparts_viewer.sha256"));
        var args = Environment.GetCommandLineArgs();
        bool only = args.Contains("-cubeBodyPartsOnly");
        if (!only && !File.Exists(marker) && !File.Exists(manifest))
        {
            CubeAtlasLock.Verify(Path.Combine(Application.streamingAssetsPath, "anatomy-cube"));
            return false;
        }
        if (!only || !File.Exists(marker) || !File.Exists(manifest) ||
            !args.Contains("-cubePrivateServer") || args.Contains("-cubeIncludedFilms"))
            throw new InvalidDataException("BodyParts3D viewer requires an isolated stage, -cubeBodyPartsOnly and -cubePrivateServer, without films.");
        if (CubeAtlasLock.Digest(manifest) != "b41de2c520c53775f03c10ce6f94e26abf76a9831b5d513e48889c96875aada2")
            throw new InvalidDataException("Unknown BodyParts3D manifest");
        var expected = File.ReadAllLines(manifest).ToDictionary(x => "anatomy-cube/" + x.Substring(66), x => x.Substring(0, 64));
        if (CubeAtlasLock.Digest(marker) != expected["anatomy-cube/parts.tsv"])
            throw new InvalidDataException("Incorrect BodyParts3D tissue table");
        string root = Application.streamingAssetsPath;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".meta", StringComparison.Ordinal)) continue;
            string name = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!expected.TryGetValue(name, out string hash) || CubeAtlasLock.Digest(file) != hash)
                throw new InvalidDataException("Unapproved viewer input: " + name);
            expected.Remove(name);
        }
        if (expected.Count != 0) throw new InvalidDataException("Missing viewer input: " + expected.Keys.First());
        foreach (string folder in new[] { "Resources", "Anatomy/Resources" })
            foreach (string file in Directory.EnumerateFiles(Path.Combine(Application.dataPath, folder), "*", SearchOption.AllDirectories))
                if (new[] { ".json", ".png", ".jpg" }.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    throw new InvalidDataException("Unreviewed viewer resource: " + Path.GetFileName(file));
        Debug.Log("[ServerBuild] Verified isolated BodyParts3D viewer");
        return true;
    }

    /// <summary>
    /// Anatomy Cube build (AnatomyCube-v<CubeVersion>.apk, package ...zanatomyxr.cube; the
    /// name until 0.2.1 was "AnatomyXR-Cube"/"Anatomy Cube (alpha)"; the package id is unchanged.
    /// Up to 0.2.17 debug-signed; from 0.2.18 the production key, so a headset holding a debug build must
    /// uninstall it once).
    /// Never touches the 0.1.x line: identity and version are restored afterwards and
    /// Build Settings still point at Anatomy.unity. The caller stages
    /// Assets/StreamingAssets/anatomy-cube before and removes it after.
    /// </summary>
    public static void BuildCubeAndroid()
    {
        if (HeadlessGraphics(out string why))
        {
            Debug.LogError($"[ServerBuild] REFUSING TO BUILD: {why}");
            EditorApplication.Exit(5);
            return;
        }
        Directory.CreateDirectory(OutputDir);
        if (!Directory.Exists(Path.Combine(Application.streamingAssetsPath, "anatomy-cube")))
        {
            Debug.LogError("[ServerBuild] StreamingAssets/anatomy-cube not staged.");
            EditorApplication.Exit(4);
            return;
        }
        bool partsOnly = VerifyCubeAtlas();
        if (!Anatomy.EditorTools.AnatomySceneBuilder.BuildCube())
        {
            Debug.LogError("[ServerBuild] cube scene build failed.");
            EditorApplication.Exit(4);
            return;
        }
        // CELLULAR begin (0.3.0): the size audit gates every build (DESIGN.md 0.6: any FAIL blocks a release)
        Anatomy.EditorTools.AnatomyCubeCellularGate.EnsureMaterials();
        if (!partsOnly && !Anatomy.EditorTools.AnatomyCubeCellularGate.Check(out string cellAudit))
        {
            Debug.LogError("[ServerBuild] REFUSING TO BUILD: the Cellular size audit failed.\n" + cellAudit);
            EditorApplication.Exit(8);
            return;
        }
        // CELLULAR end
        // ADD-ON MODULES (0.2.60): a module's minAppCode is compared with the app's own code, which the runtime holds itself.
        int appCode = Anatomy.AnatomyCubeSection.CubeAppCode;   // (a variable: two constants compared would warn as unreachable code)
        if (appCode != CubeCode)
        {
            Debug.LogError($"[ServerBuild] REFUSING TO BUILD: AnatomyCubeSection.CubeAppCode ({appCode}) differs from CubeCode ({CubeCode}): add-on modules would compare against the wrong version.");
            EditorApplication.Exit(9);
            return;
        }

        // Production key (1 Nov 2026, owner: "new key proper for production"). Meta refuses debug-signed uploads and the
        // key of the first upload is the app's key for good, so a cube APK is never built without it. Backup:
        // /srv/storage/keystore-backup. The password is read from the .pass file and never logged.
        string ks = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "keystores", "anatomycube-release.keystore");
        string ksPass = File.Exists(Path.ChangeExtension(ks, ".pass")) ? File.ReadAllText(Path.ChangeExtension(ks, ".pass")).Trim() : "";
        if (!File.Exists(ks) || ksPass.Length == 0)
        {
            Debug.LogError("[ServerBuild] REFUSING TO BUILD: the Anatomy Cube release keystore or its .pass file is missing.");
            EditorApplication.Exit(6);
            return;
        }

        // The store entitlement check (AnatomyCubeEntitlement) needs the Meta Platform SDK, installed in the cube build
        // project only; it is compiled in with ANATOMY_CUBE_PLATFORM for this APK alone.
        bool platformSdk = System.AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetType("Oculus.Platform.Core") != null);
        if (!platformSdk)
        {
            Debug.LogError("[ServerBuild] REFUSING TO BUILD: the Meta Platform SDK (com.meta.xr.sdk.platform) is missing; the entitlement check needs it.");
            EditorApplication.Exit(7);
            return;
        }
        string oldDefines = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android);
        bool devBuild = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-cubeDevBuild") >= 0 || System.Environment.GetEnvironmentVariable("CUBE_DEV_BUILD") == "1";
        bool privateServer = devBuild || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-cubePrivateServer") >= 0 || System.Environment.GetEnvironmentVariable("CUBE_PRIVATE_SERVER") == "1";
        bool metaStore = !privateServer;
        // Both distributions include the complete library. Private installs must
        // run from the APK alone. Meta provides required install-time files.
        bool includedFilms = metaStore && !partsOnly;
        bool embeddedFilms = privateServer && !partsOnly;
        if (embeddedFilms || includedFilms)
        {
            string root = Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "cellular");
            bool split = File.Exists(Path.Combine(root, "apk-films.json"));
            if (split != includedFilms)
                throw new BuildFailedException(embeddedFilms
                    ? "Private Quest builds require all films in the APK. Use tools/stage_quest_films.py."
                    : "Stage the included Meta content files and starter manifest before a store build.");
            if (!File.Exists(Path.Combine(root, "catalogue.json")))
                throw new BuildFailedException("Missing cellular catalogue");
            if (embeddedFilms)
            {
                foreach (var id in Anatomy.AnatomyCubeSection.CellListed)
                    if (!File.Exists(Path.Combine(root, id, "film.json")))
                        throw new BuildFailedException("Missing embedded film: " + id);
                if (Directory.EnumerateFiles(root, "*.acm", SearchOption.AllDirectories).Any())
                    throw new BuildFailedException("Unexpected external film archive in a standalone build");
            }
        }
        var cubeDefines = new System.Collections.Generic.List<string>(oldDefines.Split(';'));
        cubeDefines.RemoveAll(d => d == "" || d == "ANATOMY_CUBE_PLATFORM" || d == "ANATOMY_CUBE_DEV" || d == "ANATOMY_CUBE_META_STORE" || d == "ANATOMY_CUBE_INCLUDED_FILMS" || d == "ANATOMY_CUBE_EMBEDDED_FILMS");
        cubeDefines.Add("ANATOMY_CUBE_PLATFORM");
        if (devBuild) cubeDefines.Add("ANATOMY_CUBE_DEV");
        if (metaStore) cubeDefines.Add("ANATOMY_CUBE_META_STORE");
        if (includedFilms) cubeDefines.Add("ANATOMY_CUBE_INCLUDED_FILMS");
        if (embeddedFilms) cubeDefines.Add("ANATOMY_CUBE_EMBEDDED_FILMS");
        if (embeddedFilms) Debug.Log("[ServerBuild] Standalone APK: " + Anatomy.AnatomyCubeSection.CellListed.Length + " films");
        Debug.Log("[ServerBuild] Cube distribution: " + (metaStore ? "Meta store" : devBuild ? "private development" : "private server"));

        string oldName = PlayerSettings.productName, oldVer = PlayerSettings.bundleVersion;
        string oldId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        int oldCode = PlayerSettings.Android.bundleVersionCode;
        bool oldTiming = PlayerSettings.enableFrameTimingStats;
        bool oldCustomKey = PlayerSettings.Android.useCustomKeystore;
        bool oldSplash = PlayerSettings.SplashScreen.show, oldSplashLogo = PlayerSettings.SplashScreen.showUnityLogo;
        var oldTarget = PlayerSettings.Android.targetSdkVersion; var oldOrient = PlayerSettings.defaultInterfaceOrientation;
        // Quest 3 and 3S (1 Nov 2026). The Meta SDK writes com.oculus.supportedDevices from its project config AFTER our
        // manifest hook (0.2.18's first build still said quest3), so the devices are set there, and restored afterwards.
        var ovr = OVRProjectConfig.CachedProjectConfig;
        var oldDevices = new System.Collections.Generic.List<OVRProjectConfig.DeviceType>(ovr.targetDeviceTypes);
        string oldKs = PlayerSettings.Android.keystoreName, oldAlias = PlayerSettings.Android.keyaliasName;
        var apk = Path.Combine(OutputDir, $"AnatomyCube-v{CubeVersion}{CubeLabel}{(partsOnly ? "-bp3d" : devBuild ? "-dev" : includedFilms ? "-included" : metaStore ? "-store" : "")}.apk");   // CELLULAR: + label; a development build never takes the store APK's name
        (bool enabled, bool suppress)? oldBoundary = null;
        try
        {
            // Boundary (17 Nov 2026, owner: "passthrough app: it must not show the Guardian"): Meta's Boundary Visibility
            // feature ON for this APK, so AnatomyBoundary can hide the Guardian while REAL ROOM (passthrough) is shown and
            // bring it back in every VR room. AnatomyBuildHygiene repeats this in the preprocess (the id is .cube by then);
            // the settings asset is put back in finally.
            oldBoundary = AnatomyBuildHygiene.ConfigureBoundary(true);
            ovr.targetDeviceTypes = new System.Collections.Generic.List<OVRProjectConfig.DeviceType> { OVRProjectConfig.DeviceType.Quest3, OVRProjectConfig.DeviceType.Quest3S };
            OVRProjectConfig.CommitProjectConfig(ovr);
            AssetDatabase.SaveAssets();   // Commit only marks it dirty; the manifest step reads the saved asset (0.2.19 still said quest3)
            PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, string.Join(";", cubeDefines));
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = ks;
            PlayerSettings.Android.keystorePass = ksPass;
            PlayerSettings.Android.keyaliasName = "anatomycube";
            PlayerSettings.Android.keyaliasPass = ksPass;
            PlayerSettings.productName = "Anatomy Cube";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, BundleId + ".cube");
            PlayerSettings.bundleVersion = CubeVersion;
            PlayerSettings.Android.bundleVersionCode = CubeCode;
            // The cube governor reads GPU time from FrameTimingManager; without this it gets 0.
            PlayerSettings.enableFrameTimingStats = true;
            // Round 11 (owner: "no Unity splash"): the app opens on its own 3D opening (AnatomyCubeIntro), never Unity's splash.
            PlayerSettings.SplashScreen.show = false; PlayerSettings.SplashScreen.showUnityLogo = false;
            // Meta's upload validator (2 Nov 2026, 0.2.31 refused): "Target SDK version is 36, but should be 34 or lower" and
            // "APK screen orientation is not landscape". This editor bundles android-34, so 34 builds offline.
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel34;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            Anatomy.EditorTools.AnatomyGeneratorBuildGate.BuildingCubeOnly = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Anatomy.EditorTools.AnatomySceneBuilder.CubeScenePath },
                locationPathName = apk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            });
            var summary = report.summary;
            Debug.Log($"[ServerBuild] CUBE result={summary.result} errors={summary.totalErrors} duration={summary.totalTime}");
            if (summary.result != BuildResult.Succeeded || summary.totalErrors > 0 || !File.Exists(apk))
            {
                Debug.LogError("[ServerBuild] CUBE BUILD FAILED");
                EditorApplication.Exit(1);
                return;
            }
        }
        finally
        {
            Anatomy.EditorTools.AnatomyGeneratorBuildGate.BuildingCubeOnly = false;
            PlayerSettings.productName = oldName;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, oldId);
            PlayerSettings.bundleVersion = oldVer;
            PlayerSettings.Android.bundleVersionCode = oldCode;
            PlayerSettings.enableFrameTimingStats = oldTiming;
            PlayerSettings.SplashScreen.show = oldSplash; PlayerSettings.SplashScreen.showUnityLogo = oldSplashLogo;
            PlayerSettings.Android.targetSdkVersion = oldTarget; PlayerSettings.defaultInterfaceOrientation = oldOrient;
            ovr.targetDeviceTypes = oldDevices; OVRProjectConfig.CommitProjectConfig(ovr);
            PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, oldDefines);
            PlayerSettings.Android.useCustomKeystore = oldCustomKey;
            PlayerSettings.Android.keystoreName = oldKs; PlayerSettings.Android.keyaliasName = oldAlias;
            PlayerSettings.Android.keystorePass = ""; PlayerSettings.Android.keyaliasPass = "";
            if (oldBoundary.HasValue) AnatomyBuildHygiene.ConfigureBoundary(oldBoundary.Value.enabled, oldBoundary.Value.suppress);
            AssetDatabase.SaveAssets();
        }
        Debug.Log($"[ServerBuild] BUILD_OK {apk} ({new FileInfo(apk).Length / (1024f * 1024f):F1} MB)");
        EditorApplication.Exit(0);
    }

    // PCVR is a separate project. These legacy entry points fail before changing
    // this Quest checkout or producing another incorrectly attributed desktop build.
    public static void BuildLinux() => RejectDesktopBuild();
    public static void BuildWindows() => RejectDesktopBuild();
    static void RejectDesktopBuild()
    {
        Debug.LogError("[ServerBuild] Use the separate PCVR project folder; this checkout builds Quest APKs only.");
        EditorApplication.Exit(4);
    }
}
