#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Anatomy.EditorTools
{
    // Meta Core205 injects its Editor IPC token at callback order1 even with its
    // DevAgent disabled. That token must never accompany a distributable APK.
    // This safeguard is independent of Anatomy's separately compiled USB harness.
    public sealed class AnatomyNormalBuildSafety : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        const string SettingsPath = "Assets/Resources/DevAgentSettings.asset";
        static readonly List<string> InjectedTokens = new List<string>();
        static bool scrubbed;
        public int callbackOrder => int.MaxValue;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android) return;
            scrubbed = false;
            InjectedTokens.Clear();
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(SettingsPath);
            if (asset == null) throw new BuildFailedException("Missing Meta DevAgent settings; cannot verify safe packaging.");
            if (asset.GetType().FullName != "Meta.XR.ImmersiveDebugger.DevAgent.RuntimeSettings")
                throw new BuildFailedException("Unexpected Meta DevAgent settings type; cannot verify safe packaging.");
            var settings = new SerializedObject(asset);
            var enabled = Required(settings, "enabled", SerializedPropertyType.Boolean);
            enabled.boolValue = false;
            foreach (var name in new[] { "accessToken", "witClientAccessToken" })
            {
                var field = Required(settings, name, SerializedPropertyType.String);
                if (!string.IsNullOrEmpty(field.stringValue)) InjectedTokens.Add(field.stringValue);
                field.stringValue = string.Empty;
            }
            Required(settings, "serverAddress", SerializedPropertyType.String).stringValue = string.Empty;
            settings.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            settings.Update();
            if (Required(settings, "enabled", SerializedPropertyType.Boolean).boolValue ||
                Required(settings, "accessToken", SerializedPropertyType.String).stringValue.Length != 0 ||
                Required(settings, "witClientAccessToken", SerializedPropertyType.String).stringValue.Length != 0 ||
                Required(settings, "serverAddress", SerializedPropertyType.String).stringValue.Length != 0)
                throw new BuildFailedException("Meta DevAgent settings were not cleared.");
            scrubbed = true;
            Debug.Log("[AnatomyNormalBuildSafety] Developer agent disabled; connection and token fields cleared before packaging.");
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android) return;
            try
            {
                if (!scrubbed) throw new BuildFailedException("Developer-agent packaging safeguard did not run.");
                var output = report.summary.outputPath;
                if (!File.Exists(output) || !output.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                    throw new BuildFailedException("Expected completed APK for developer-token verification.");
                var patterns = new List<byte[]>();
                foreach (var token in InjectedTokens)
                {
                    patterns.Add(Encoding.UTF8.GetBytes(token));
                    patterns.Add(Encoding.Unicode.GetBytes(token));
                    patterns.Add(Encoding.BigEndianUnicode.GetBytes(token));
                }
                int entries = 0;
                using (var zip = ZipFile.OpenRead(output))
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.Length == 0) continue;
                        if (entry.Length > int.MaxValue) throw new BuildFailedException("APK entry exceeds verification limit.");
                        using (var input = entry.Open())
                        using (var buffer = new MemoryStream())
                        {
                            input.CopyTo(buffer);
                            var bytes = buffer.ToArray();
                            foreach (var pattern in patterns)
                                if (bytes.AsSpan().IndexOf(pattern.AsSpan()) >= 0)
                                    throw new BuildFailedException("Developer token found in APK; artifact must not be distributed.");
                        }
                        entries++;
                    }
                Debug.Log($"[AnatomyNormalBuildSafety] APK_TOKEN_SCAN_OK entries={entries} tokenFields={InjectedTokens.Count}; no developer token packaged.");
            }
            finally
            {
                InjectedTokens.Clear();
                scrubbed = false;
            }
        }

        static SerializedProperty Required(SerializedObject settings, string name, SerializedPropertyType type)
        {
            var field = settings.FindProperty(name);
            if (field == null || field.propertyType != type)
                throw new BuildFailedException("Meta DevAgent settings schema changed: " + name);
            return field;
        }
    }
}
#endif
