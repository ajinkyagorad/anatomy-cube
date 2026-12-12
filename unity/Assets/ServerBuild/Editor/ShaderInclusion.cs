using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Guarantees the app's runtime-loaded shaders survive the build stripper.
///
/// Every custom material here is created in code via Shader.Find(...), so nothing in a
/// scene or prefab references those shaders as an asset. Unity's stripper works from
/// static references, concludes they are unused, and drops them from the player.
/// Shader.Find then returns null at runtime and Unity substitutes the magenta error
/// shader - which is why panels rendered pink in a build while looking perfectly correct
/// in the editor.
///
/// Adding them to Graphics Settings > Always Included Shaders is the documented fix.
/// Doing it here, as a build preprocessor, means it cannot silently regress when someone
/// adds a shader and forgets the checklist.
/// </summary>
public class ShaderInclusion : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    /// <summary>Shader names loaded by string at runtime. Keep in step with HoloTheme,
    /// InstrumentUI and AnatomyViewer.</summary>
    public static readonly string[] Required =
    {
        // The body itself.
        "Anatomy/Structure",
        "Anatomy/CubeSection", "Anatomy/CubeShell", "Anatomy/CubeIcon", "Anatomy/GhostHand", "Anatomy/LightBeam", "Anatomy/CubeWorld", "Anatomy/CubeWorldBaked", "Skybox/Panoramic",
        "Sprites/Default",   // the cube-section wire frame
        // SENSORS (0.2.42): the vitals instruments and their monitor.
        "Anatomy/CubeTrace", "Anatomy/CubeVitalsGlow", "Anatomy/CubeVitalsSolid", "Anatomy/CubeVitalsSkin", "Anatomy/CubeThermalMeasure",
        "Anatomy/CubeVitalsImage", "Anatomy/CubeEchoScan", "Anatomy/CubeEchoHolo", "Anatomy/CubeScan", "Anatomy/CubeVitalsGhost",

        // The glass family: the wrist panel and its chips.
        "Holo/Glass", "Holo/Orb", "Holo/Edge",

        // The instrument family: the loading board.
        "Bench/AngularPanel", "Bench/Beam",

        // Not ours, but loaded by string exactly like ours and therefore stripped the
        // same way: CornerBounds builds its material from it directly.
        "Universal Render Pipeline/Unlit",
    };

    public void OnPreprocessBuild(BuildReport report) => Apply();

    [MenuItem("Anatomy/Fix Included Shaders")]
    public static void ApplyFromMenu() => Apply();

    /// <summary>Adds any missing shader to Always Included. Idempotent.</summary>
    public static void Apply()
    {
        var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")
                                    .FirstOrDefault();
        if (settings == null)
        {
            Debug.LogError("[ShaderInclusion] Could not open GraphicsSettings.asset.");
            return;
        }

        var so = new SerializedObject(settings);
        var list = so.FindProperty("m_AlwaysIncludedShaders");
        if (list == null || !list.isArray)
        {
            Debug.LogError("[ShaderInclusion] m_AlwaysIncludedShaders not found.");
            return;
        }

        var present = new HashSet<Shader>();
        for (int i = 0; i < list.arraySize; i++)
        {
            var obj = list.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
            if (obj != null) present.Add(obj);
        }

        var added = new List<string>();
        var missing = new List<string>();

        foreach (var name in Required)
        {
            var shader = Shader.Find(name);
            if (shader == null)
            {
                // The shader file itself is absent or failed to compile. That is a
                // different (worse) problem than stripping, so call it out clearly.
                missing.Add(name);
                continue;
            }

            if (present.Contains(shader)) continue;

            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            present.Add(shader);
            added.Add(name);
        }

        if (added.Count > 0)
        {
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log($"[ShaderInclusion] Added {added.Count} shader(s) to Always Included: " +
                      string.Join(", ", added));
        }
        else
        {
            Debug.Log($"[ShaderInclusion] All {Required.Length} shaders already included.");
        }

        if (missing.Count > 0)
            Debug.LogError("[ShaderInclusion] NOT FOUND (these will render magenta in the build): " +
                           string.Join(", ", missing));
    }

    /// <summary>
    /// Reports what would happen without changing anything, and exits non-zero if
    /// anything is missing. An earlier version printed MISSING lines and then exited 0,
    /// so the one check that can catch a magenta build before it ships reported success
    /// to the script that ran it - which is worse than no check.
    /// </summary>
    public static void Report()
    {
        int missing = 0;
        foreach (var name in Required)
        {
            bool found = Shader.Find(name) != null;
            if (!found) missing++;
            Debug.Log($"[ShaderInclusion] {name} => {(found ? "found" : "MISSING")}");
        }

        Debug.Log($"[ShaderInclusion] {Required.Length - missing}/{Required.Length} resolved. " +
                  (missing == 0 ? "REPORT_OK" : "REPORT_FAILED"));
        EditorApplication.Exit(missing == 0 ? 0 : 1);
    }
}
