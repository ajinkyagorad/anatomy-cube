using System.Linq;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

/// <summary>
/// One-shot: make the Standalone (Linux PCVR) target able to start OpenXR.
///
/// The Standalone loader list keeps SimulationLoader FIRST - that is what the shot
/// tool's editor play sessions run on, and XR Simulation is editor-only so it is
/// stripped from the player anyway. OpenXR is appended after it: invisible in the
/// editor, the only loader left in the built player.
///
/// Features are enabled through FeatureHelpers on the one existing settings asset -
/// never by cloning or creating settings assets, because MetaQuestFeatureBuildHooks
/// dereferences AssetDatabase.FindAssets("t:MetaQuestFeature") and a second asset
/// silently breaks every Android boot.config after it (see CLAUDE.md gotcha 3).
/// </summary>
public static class ConfigureStandaloneXR
{
    public static void Apply()
    {
        if (!EditorBuildSettings.TryGetConfigObject(
                XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget all))
        {
            Debug.LogError("[ConfigureStandaloneXR] no XRGeneralSettingsPerBuildTarget");
            EditorApplication.Exit(1);
            return;
        }

        var settings = all.SettingsForBuildTarget(BuildTargetGroup.Standalone);
        if (settings == null || settings.Manager == null)
        {
            Debug.LogError("[ConfigureStandaloneXR] no Standalone settings/manager");
            EditorApplication.Exit(1);
            return;
        }

        var mgr = settings.Manager;
        if (mgr.activeLoaders.Any(l => l != null && l.GetType().Name == "OpenXRLoader"))
        {
            Debug.Log("[ConfigureStandaloneXR] OpenXR loader already assigned");
        }
        else if (!XRPackageMetadataStore.AssignLoader(
                     mgr, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Standalone))
        {
            Debug.LogError("[ConfigureStandaloneXR] AssignLoader failed");
            EditorApplication.Exit(1);
            return;
        }

        Debug.Log("[ConfigureStandaloneXR] loaders now: " +
                  string.Join(", ", mgr.activeLoaders.Select(l => l.GetType().Name)));

        FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
        var oxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
        if (oxr == null)
        {
            Debug.LogError("[ConfigureStandaloneXR] no Standalone OpenXRSettings");
            EditorApplication.Exit(1);
            return;
        }

        // WineOpenXR and the cloud compositor do not correctly carry the texture-array
        // view index from Unity Single Pass Instanced. Render each eye independently for
        // the Windows PCVR player, the compatibility path Unity documents as Multi Pass.
        // This is scoped to Standalone, so the native Quest build retains its efficient
        // single-pass setting.
        oxr.renderMode = OpenXRSettings.RenderMode.MultiPass;
        Debug.Log("[ConfigureStandaloneXR] Standalone render mode: MultiPass");

        // Touch controllers because that is what a streamed Quest 3 reports; hand
        // tracking because the app's tracked-hand path is a first-class control scheme.
        string[] want = { "OculusTouchControllerProfile", "MetaQuestTouchProControllerProfile",
                          "HandTracking" };
        foreach (var f in oxr.GetFeatures())
        {
            var name = f.GetType().Name;
            if (want.Any(w => name.Contains(w)) && !f.enabled)
            {
                f.enabled = true;
                Debug.Log($"[ConfigureStandaloneXR] enabled {name}");
            }
        }

        foreach (var f in oxr.GetFeatures().Where(f => f.enabled))
            Debug.Log($"[ConfigureStandaloneXR] active feature: {f.GetType().Name}");

        EditorUtility.SetDirty(oxr);
        EditorUtility.SetDirty(all);
        AssetDatabase.SaveAssets();
        Debug.Log("[ConfigureStandaloneXR] CONFIGURE_OK");
        EditorApplication.Exit(0);
    }
}
