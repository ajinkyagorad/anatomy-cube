using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

/// <summary>Use Meta's controller assets without enabling its unrelated runtime features.</summary>
public sealed class AnatomyBuildHygiene : IPreprocessBuildWithReport
{
    public int callbackOrder => int.MaxValue;
    public static void Apply()
    {
        foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
        {
            var settings=OpenXRSettings.GetSettingsForBuildTargetGroup(group);
            if (settings==null) continue;
            foreach (var feature in settings.GetFeatures<OpenXRFeature>())
            {
                if (feature==null || feature.GetType().Namespace?.StartsWith("Meta.XR",StringComparison.Ordinal)!=true) continue;
                feature.enabled=false;
                EditorUtility.SetDirty(feature);
            }
            EditorUtility.SetDirty(settings);
        }
        // The store line (com.triton.zanatomyxr) is entirely passthrough: whole-app BOUNDARYLESS_APP is maintained by
        // AnatomyAndroidManifest, and it never makes contextual boundary requests. Anatomy Cube (".cube") has VR rooms,
        // so it keeps the Guardian (no BOUNDARYLESS_APP) and instead hides the boundary only while passthrough is shown,
        // through XR_META_boundary_visibility (AnatomyBoundary at runtime) - owner, 17 Nov 2026 (0.2.54 round 2).
        var android = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (android == null) throw new InvalidOperationException("Android OpenXR settings missing.");
        ConfigureBoundary(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android).EndsWith(".cube", StringComparison.Ordinal));
        var camera = android.GetFeature<UnityEngine.XR.OpenXR.Features.Meta.ARCameraFeature>();
        if (camera == null) throw new InvalidOperationException("Unity Meta passthrough camera feature missing.");
        camera.enabled = true;
        camera.passthroughPreSplashScreen = true;
        EditorUtility.SetDirty(camera);
        EditorUtility.SetDirty(android);
        var quest = android.GetFeature<UnityEngine.XR.OpenXR.Features.MetaQuestSupport.MetaQuestFeature>();
        if (quest == null) throw new InvalidOperationException("Unity Meta Quest feature missing.");
        var questSettings = new SerializedObject(quest);
        var devices = questSettings.FindProperty("targetDevices");
        bool quest3Found = false;
        for (int i = 0; i < devices.arraySize; i++)
        {
            var device = devices.GetArrayElementAtIndex(i);
            string name = device.FindPropertyRelative("manifestName").stringValue;
            bool selected = name == "eureka" || name == "quest3";
            device.FindPropertyRelative("enabled").boolValue = selected;
            quest3Found |= selected;
        }
        if (!quest3Found) throw new InvalidOperationException("Unity Quest 3 target missing.");
        questSettings.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(quest);
        var config = OVRProjectConfig.CachedProjectConfig;
        if (config == null) throw new InvalidOperationException("Meta project configuration missing.");
        config.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
        config.handTrackingFrequency = OVRProjectConfig.HandTrackingFrequency.LOW;
        config.eyeTrackingSupport = OVRProjectConfig.FeatureSupport.None;
        config.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Required;
        // Match Unity MetaOpenXR ARCameraFeature pre-splash metadata (no black override).
        config.systemLoadingScreenBackground = OVRProjectConfig.SystemLoadingScreenBackground.ContextualPassthrough;
        config.targetDeviceTypes = new System.Collections.Generic.List<OVRProjectConfig.DeviceType> {
            OVRProjectConfig.DeviceType.Quest3 };
        OVRProjectConfig.CommitProjectConfig(config);
        var agent=AssetDatabase.LoadMainAssetAtPath("Assets/Resources/DevAgentSettings.asset");
        if (agent!=null)
        {
            var serialized=new SerializedObject(agent);
            var enabled=serialized.FindProperty("enabled");
            if (enabled!=null) enabled.boolValue=false;
            foreach (var name in new[] {"accessToken","witClientAccessToken"})
            {
                var token=serialized.FindProperty(name);
                if (token!=null && token.propertyType==SerializedPropertyType.String) token.stringValue="";
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(agent);
        }
        foreach (var path in new[] { "Assets/Resources/PerformanceTestRunInfo.json", "Assets/Resources/PerformanceTestRunSettings.json" })
            if (AssetDatabase.LoadMainAssetAtPath(path)!=null) AssetDatabase.DeleteAsset(path);
        ConfigureSplashAsset();
        AssetDatabase.SaveAssets();
    }
    /// <summary>
    /// Meta's Boundary Visibility feature (XR_META_boundary_visibility), Android: ON for Anatomy Cube, OFF for the store
    /// line. Its "suppress at startup" switch is always turned off for the cube: that would hide the Guardian ~12 s
    /// after launch whatever room is shown; AnatomyBoundary asks per room instead (hidden only in REAL ROOM).
    /// Returns the previous (enabled, suppress-at-startup) so ServerBuild.BuildCubeAndroid can put the settings asset
    /// back exactly as it found it (restoreSuppress).
    /// </summary>
    public static (bool enabled, bool suppress) ConfigureBoundary(bool cube, bool? restoreSuppress = null)
    {
        var android = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        var boundary = android != null ? android.GetFeature<UnityEngine.XR.OpenXR.Features.Meta.BoundaryVisibilityFeature>() : null;
        if (boundary == null)
        {
            if (cube) throw new InvalidOperationException("Unity Meta Boundary Visibility feature missing (com.unity.xr.meta-openxr).");
            return (false, false);
        }
        var so = new SerializedObject(boundary);
        var suppress = so.FindProperty("m_SuppressVisibility");
        var old = (boundary.enabled, suppress != null && suppress.boolValue);
        if (suppress != null)
        {
            if (cube) suppress.boolValue = false;
            else if (restoreSuppress.HasValue) suppress.boolValue = restoreSuppress.Value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        boundary.enabled = cube;   // after the SerializedObject write-back, which would otherwise restore the old m_enabled
        EditorUtility.SetDirty(boundary);
        UnityEngine.Debug.Log($"[AnatomyBuild] Boundary Visibility feature (Android): {(cube ? "ON - per-room requests, no startup suppression" : "off")}");
        return old;
    }
    static void ConfigureSplashAsset()
    {
        const string splashPath = "Assets/Resources/splash.png";
        var importer = AssetImporter.GetAtPath(splashPath) as TextureImporter;
        if (importer != null)
        {
            bool dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (importer.alphaSource != TextureImporterAlphaSource.FromInput) { importer.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
            if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; dirty = true; }
            if (!importer.isReadable) { importer.isReadable = true; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (importer.wrapMode != UnityEngine.TextureWrapMode.Clamp) { importer.wrapMode = UnityEngine.TextureWrapMode.Clamp; dirty = true; }
            if (dirty) importer.SaveAndReimport();
        }
        PlayerSettings.SplashScreen.show = false;
        PlayerSettings.SplashScreen.showUnityLogo = false;
        PlayerSettings.virtualRealitySplashScreen = null;
        PlayerSettings.SplashScreen.logos = System.Array.Empty<PlayerSettings.SplashScreenLogo>();
    }
    public void OnPreprocessBuild(BuildReport report)
    {
        Apply();
        if (report.summary.platform == BuildTarget.Android) IncludeUnityAndroidLoader();
        UnityEngine.Debug.Log("[AnatomyBuild] Unity OpenXR retained; development agent disabled and credentials cleared.");
    }
    static void IncludeUnityAndroidLoader()
    {
        const string production = "Packages/com.unity.xr.openxr/RuntimeLoaders/android/openxr_loader.aar";
        var loader = AssetImporter.GetAtPath(production) as PluginImporter;
        if (loader == null || !loader.GetCompatibleWithPlatform(BuildTarget.Android))
            throw new BuildFailedException("Unity's production Android OpenXR loader is unavailable.");
        foreach (var importer in PluginImporter.GetAllImporters())
        {
            if (!importer.GetCompatibleWithPlatform(BuildTarget.Android) ||
                !importer.assetPath.Contains("openxr_loader")) continue;
            bool include = importer.assetPath == production;
            importer.SetIncludeInBuildDelegate(_ => include);
        }
        UnityEngine.Debug.Log("[AnatomyBuild] Included production Unity Android OpenXR loader; mock loaders excluded.");
    }

}

/// <summary>Run before Unity's loader selection (0) and Meta's callback (99999).</summary>
public sealed class AnatomyEarlyBuildHygiene : IPreprocessBuildWithReport
{
    public int callbackOrder => -10000;
    public void OnPreprocessBuild(BuildReport report) => AnatomyBuildHygiene.Apply();
}
