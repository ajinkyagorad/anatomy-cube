using System.IO;
using System.Xml;
using UnityEditor.Android;

/// <summary>Keep the merged manifest consistent with the Quest input and room modes.</summary>
public sealed class AnatomyAndroidManifest : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 10000;
    const string Android = "http://schemas.android.com/apk/res/android";
    public void OnPostGenerateGradleAndroidProject(string path)
    {
        // XR Management contributes a separate library manifest. Cleaning only the
        // app manifest lets unused permissions/requirements merge back from there.
        foreach (string relative in new[] { "src/main/AndroidManifest.xml", "xrmanifest.androidlib/AndroidManifest.xml" })
        {
            string file = Path.Combine(path, relative);
            if (!File.Exists(file)) continue;
            var doc = new XmlDocument(); doc.Load(file);
            Apply(doc);
            doc.Save(file);
        }
    }

    public static void Apply(XmlDocument doc)
    {
        var manifest = doc.DocumentElement;
        Set(doc, manifest, "uses-feature", "com.oculus.feature.BOUNDARYLESS_APP", "required", "true");
        Set(doc, manifest, "uses-feature", "com.oculus.feature.PASSTHROUGH", "required", "true");
        // Optional means users can enter with either Touch controllers or hands.
        Set(doc, manifest, "uses-feature", "oculus.software.handtracking", "required", "false");
        Set(doc, manifest, "uses-permission", "com.oculus.permission.HAND_TRACKING");
        Remove(manifest, "uses-feature", "oculus.software.eye_tracking");
        foreach (var permission in new[] { "EYE_TRACKING", "IMPORT_EXPORT_IOT_MAP_DATA",
            "USE_SCENE", "USE_ANCHOR_API", "BOUNDARY_VISIBILITY", "USE_COLOCATION_DISCOVERY_API" })
            Remove(manifest, "uses-permission", "com.oculus.permission." + permission);
        var application = (XmlElement)manifest.SelectSingleNode("application");
        if (application == null) throw new System.InvalidOperationException("Android application missing.");
        Set(doc, application, "meta-data", "com.oculus.handtracking.frequency", "value", "LOW");
        Set(doc, application, "meta-data", "com.oculus.supportedDevices", "value", "quest3");
        if (UnityEditor.PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android).EndsWith(".cube")) ApplyCube(doc, manifest);
    }

    /// <summary>
    /// Anatomy Cube only (round 4, ASK AI): the Quest system keyboard (its microphone key
    /// dictates), the microphone for on-device speech-to-text (asked for at runtime, only when
    /// the user presses SPEAK), and visibility of the speech recognition service (Android 11+).
    /// Also the supported devices (Quest 3 + 3S). The store line (com.triton.zanatomyxr) is untouched.
    /// </summary>
    static void ApplyCube(XmlDocument doc, XmlElement manifest)
    {
        // Store release (1 Nov 2026): Quest 3 and 3S (same XR2 Gen 2, so the same 300k budget). A future Horizon OS
        // headset is added here by name once Meta publishes it; Meta's glasses do not run store apps.
        Set(doc, (XmlElement)manifest.SelectSingleNode("application"), "meta-data", "com.oculus.supportedDevices", "value", "quest3|quest3s");
        // SAFETY (round 11, owner: "in VR mode ... I do not see the boundary ... dangerous"): Anatomy Cube has VR rooms that
        // hide the real room, so it must NOT be a boundaryless app - the Guardian stays on. (The store line is passthrough-only
        // and keeps BOUNDARYLESS_APP.)
        // AND (17 Nov 2026, owner: "passthrough app: it must not show the Guardian boundary"): both rules hold because the
        // boundary is hidden per room, not per app. BOUNDARYLESS_APP would remove the Guardian for the whole app, VR rooms
        // included, so it stays removed. BOUNDARY_VISIBILITY is the permission for XR_META_boundary_visibility: at runtime
        // AnatomyBoundary asks the runtime to suppress the Guardian only while REAL ROOM (passthrough) is shown and asks for
        // it back the moment a VR room hides the room; the runtime itself refuses suppression whenever passthrough is not
        // rendering. So the cube keeps BOUNDARY_VISIBILITY (re-added last in CubeDevicesLast, after Meta's own step removes it).
        Remove(manifest, "uses-feature", "com.oculus.feature.BOUNDARYLESS_APP");
        Set(doc, manifest, "uses-permission", "com.oculus.permission.BOUNDARY_VISIBILITY");
        Set(doc, manifest, "uses-feature", "oculus.software.overlay_keyboard", "required", "false");
        if (!Anatomy.AnatomyCubeSection.ShipAi) return;   // release without ASK AI: no microphone, no speech service
        Set(doc, manifest, "uses-permission", "android.permission.RECORD_AUDIO");
        if (manifest.SelectSingleNode("queries[intent/action[@*[local-name()='name']='android.speech.RecognitionService']]") == null)
        {
            var queries = doc.CreateElement("queries");
            var intent = doc.CreateElement("intent");
            var action = doc.CreateElement("action");
            action.SetAttribute("name", Android, "android.speech.RecognitionService");
            intent.AppendChild(action); queries.AppendChild(intent); manifest.AppendChild(queries);
        }
    }

    /// <summary>
    /// Anatomy Cube's devices, last word (1 Nov 2026): the Meta SDK's own gradle step (callbackOrder 99999) rewrote
    /// com.oculus.supportedDevices to "quest3" in 0.2.18-0.2.20 whatever the project config said. This runs after it,
    /// for the cube package only, and sets the value in place (keeping its tools:replace).
    /// </summary>
    public sealed class CubeDevicesLast : IPostGenerateGradleAndroidProject
    {
        public const string Devices = "quest3|quest3s";
        public int callbackOrder => 200000;
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            if (!UnityEditor.PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android).EndsWith(".cube")) return;
            foreach (string relative in new[] { "src/main/AndroidManifest.xml", "xrmanifest.androidlib/AndroidManifest.xml" })
            {
                string file = Path.Combine(path, relative);
                if (!File.Exists(file)) continue;
                var doc = new XmlDocument(); doc.Load(file);
                bool changed = false;
                // The Guardian stays on (round 11): whatever an earlier step wrote, no boundaryless flag in the cube.
                foreach (XmlNode node in doc.SelectNodes("/manifest/uses-feature"))
                    if (node is XmlElement uf && uf.GetAttribute("name", Android) == "com.oculus.feature.BOUNDARYLESS_APP")
                    { uf.ParentNode.RemoveChild(uf); changed = true; UnityEngine.Debug.Log($"[AnatomyManifest] {relative}: BOUNDARYLESS_APP removed (Guardian on)"); }
                // ...and the Guardian is hidden only while passthrough is shown (17 Nov 2026): the dynamic boundary-visibility
                // permission, which Meta's own gradle step (99999) removes when OVRProjectConfig.boundaryVisibilitySupport is None.
                // Only the main manifest carries it (one declaration; the library manifest merges into it).
                if (relative == "src/main/AndroidManifest.xml")
                {
                    bool has = false;
                    foreach (XmlNode node in doc.SelectNodes("/manifest/uses-permission"))
                        if (node is XmlElement up && up.GetAttribute("name", Android) == "com.oculus.permission.BOUNDARY_VISIBILITY") has = true;
                    if (!has)
                    {
                        var perm = doc.CreateElement("uses-permission");
                        perm.SetAttribute("name", Android, "com.oculus.permission.BOUNDARY_VISIBILITY");
                        doc.DocumentElement.AppendChild(perm); changed = true;
                        UnityEngine.Debug.Log($"[AnatomyManifest] {relative}: BOUNDARY_VISIBILITY kept (Guardian hidden in passthrough only)");
                    }
                }
                foreach (XmlNode node in doc.SelectNodes("/manifest/application/meta-data"))
                    if (node is XmlElement e && e.GetAttribute("name", Android) == "com.oculus.supportedDevices" && e.GetAttribute("value", Android) != Devices)
                    { e.SetAttribute("value", Android, Devices); changed = true; }
                if (changed) { doc.Save(file); UnityEngine.Debug.Log($"[AnatomyManifest] {relative}: supportedDevices = {Devices}"); }
            }
        }
    }

    static void Remove(XmlElement parent, string tag, string name)
    {
        foreach (XmlNode node in parent.SelectNodes(tag))
            if (node is XmlElement item && item.GetAttribute("name", Android) == name)
                parent.RemoveChild(node);
    }

    static void Set(XmlDocument doc, XmlElement parent, string tag, string name,
        string attribute = null, string value = null)
    {
        Remove(parent, tag, name);
        var item = doc.CreateElement(tag);
        item.SetAttribute("name", Android, name);
        if (attribute != null) item.SetAttribute(attribute, Android, value);
        parent.AppendChild(item);
    }
}
