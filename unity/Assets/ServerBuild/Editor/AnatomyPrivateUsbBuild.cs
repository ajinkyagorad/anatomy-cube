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
public static class AnatomyPrivateUsbBuild
{
    // An isolated output is useful for controller test APKs that are not published.
    static string OutputDir => Environment.GetEnvironmentVariable("ANATOMY_BUILD_OUTDIR")
        ?? "/home/triton/builds/z-anatomy-xr";

    const string Product = "AnatomyXR";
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

        PlayerSettings.productName = Product;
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
            extraScriptingDefines = new[] { "ANATOMY_USB_AUTOMATION" },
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
