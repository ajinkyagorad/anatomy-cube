using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>
    /// ANATOMY_JOINT_REVIEW=&lt;dir&gt;: opens every Joint Action joint, poses it at rest, half and
    /// full range, and renders the anatomy from the side of the hinge (the plane the joint
    /// moves in) plus the joint panel over a dim and a bright room. Editor renders, not a
    /// headset; they show shape and direction, not frame rate.
    /// </summary>
    public static class AnatomyJointReview
    {
        static Task<bool> s_Running;
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static bool Tick(AnatomyViewer viewer)
        {
            if (viewer == null) return false;
            if (s_Running == null) s_Running = Run(viewer, Environment.GetEnvironmentVariable("ANATOMY_JOINT_REVIEW"));
            if (!s_Running.IsCompleted) return false;
            if (s_Running.IsFaulted) { Debug.LogError("[AnatomyJointReview] FAILED " + s_Running.Exception); EditorApplication.Exit(1); return false; }
            return true;
        }

        static async Task Frames(int n) { for (int i = 0; i < n; i++) await Task.Yield(); }
        static async Task Settled(AnatomyViewer viewer)
        {
            float deadline = Time.realtimeSinceStartup + 180f;
            while (viewer.NavigationBusy || viewer.BiomechanicsTransitionBusy || (!viewer.GeometryReady && !viewer.AdultSelectionPending))
            {
                if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("viewer did not settle");
                await Task.Yield();
            }
            await Frames(4);
        }

        static async Task<bool> Run(AnatomyViewer viewer, string dir)
        {
            Directory.CreateDirectory(dir);
            await Settled(viewer);
            var menu = viewer.GetComponent<AnatomyWristMenu>();
            menu.ForceVisible = true;
            menu.ShowSources(); await Frames(6);
            if (viewer.AdultSelectionPending) { viewer.OpenRegion("right-elbow"); await Settled(viewer); menu.ShowSources(); await Frames(6); }
            RenderPanel(menu, Path.Combine(dir, "panel-main-dim.png"), new Color(.16f, .15f, .14f));
            RenderPanel(menu, Path.Combine(dir, "panel-main-bright.png"), new Color(.78f, .76f, .72f));

            foreach (BiomechanicsJointId joint in new[] { BiomechanicsJointId.Elbow, BiomechanicsJointId.Knee, BiomechanicsJointId.Shoulder, BiomechanicsJointId.Jaw })
            {
                await viewer.OpenBiomechanicsJointAsync(joint);
                await Settled(viewer);
                bool reversed = joint == BiomechanicsJointId.Knee || joint == BiomechanicsJointId.Jaw;
                float[] phases = reversed ? new[] { .88f, .5f, .12f } : new[] { .12f, .5f, .88f };
                string[] names = { "rest", "half", "full" };
                if (joint == BiomechanicsJointId.Elbow)
                {
                    typeof(AnatomyWristMenu).GetMethod("ShowBiomechanics", Flags).Invoke(menu, null);
                    await Frames(8);
                }
                for (int i = 0; i < phases.Length; i++)
                {
                    viewer.SetBiomechanicsPhase(phases[i]);
                    await Frames(30);   // let the settle commit run (collider + wireframe)
                    string stem = $"{joint.ToString().ToLowerInvariant()}-{names[i]}";
                    RenderJoint(viewer, Path.Combine(dir, stem + "-side.png"), side: true);
                    RenderJoint(viewer, Path.Combine(dir, stem + "-front.png"), side: false);
                    Debug.Log($"[AnatomyJointReview] {stem}: {viewer.BiomechanicsDegrees:0.0} deg, pivot {viewer.BiomechanicsPivotLocal:F3}, axis {viewer.BiomechanicsHingeAxisLocal:F2}, " +
                              $"agonist insertion {viewer.BiomechanicsAgonistInsertionLocal:F3}, antagonist insertion {viewer.BiomechanicsAntagonistInsertionLocal:F3}");
                }
                if (joint == BiomechanicsJointId.Elbow)
                {
                    viewer.SetBiomechanicsPhase(.7f); await Frames(30);
                    RenderPanel(menu, Path.Combine(dir, "panel-joint-bright.png"), new Color(.78f, .76f, .72f));
                }
            }
            Debug.Log("[AnatomyJointReview] DONE " + dir);
            return true;
        }

        static int FreeLayer()
        {
            var used = new HashSet<int>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None)) if (r.enabled && r.gameObject.activeInHierarchy) used.Add(r.gameObject.layer);
            for (int l = 30; l >= 8; l--) if (!used.Contains(l)) return l;
            return 31;
        }

        static void Render(List<Renderer> renderers, Vector3 center, Quaternion rotation, float halfHeight, float depth, Color background, string path, int width = 1400, int height = 1400)
        {
            int layer = FreeLayer(); var layers = new Dictionary<GameObject, int>();
            var go = new GameObject("Joint review camera"); var cam = go.AddComponent<Camera>(); cam.enabled = false;
            cam.orthographic = true; cam.orthographicSize = halfHeight; cam.aspect = (float)width / height;
            cam.nearClipPlane = .01f; cam.farClipPlane = depth * 2f + 2f; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = background;
            cam.cullingMask = 1 << layer; cam.stereoTargetEye = StereoTargetEyeMask.None; cam.allowMSAA = false;
            go.transform.SetPositionAndRotation(center - rotation * Vector3.forward * (depth + 1f), rotation);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var prior = RenderTexture.active; Texture2D image = null;
            try
            {
                foreach (var r in renderers) if (!layers.ContainsKey(r.gameObject)) { layers.Add(r.gameObject, r.gameObject.layer); r.gameObject.layer = layer; }
                rt.Create(); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                image = new Texture2D(width, height, TextureFormat.RGB24, false); image.ReadPixels(new Rect(0, 0, width, height), 0, 0); image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                Debug.Log("[AnatomyJointReview] wrote " + path);
            }
            finally
            {
                foreach (var kv in layers) if (kv.Key != null) kv.Key.layer = kv.Value;
                RenderTexture.active = prior; cam.targetTexture = null; rt.Release();
                UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(go); if (image != null) UnityEngine.Object.DestroyImmediate(image);
            }
        }

        static List<Renderer> Visible(Transform root)
        {
            var list = new List<Renderer>();
            if (root == null) return list;
            foreach (var r in root.GetComponentsInChildren<Renderer>(false)) if (r.enabled) list.Add(r);
            return list;
        }

        static void RenderJoint(AnatomyViewer viewer, string path, bool side)
        {
            var body = viewer.Body;
            var renderers = Visible(body);
            Vector3 axis = body.TransformDirection(viewer.BiomechanicsHingeAxisLocal).normalized;
            Vector3 pivot = body.TransformPoint(viewer.BiomechanicsPivotLocal);
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, axis).normalized;
            Vector3 forward = side ? axis : Vector3.Cross(axis, up).normalized;
            if (!side && Vector3.Dot(forward, body.forward) > 0f) forward = -forward;   // look at the front of the body
            if (!side) up = Vector3.up;
            var rot = Quaternion.LookRotation(forward, up);
            float scale = body.lossyScale.x;
            float half = viewer.ActiveBiomechanicsJoint == BiomechanicsJointId.Jaw ? .09f : .26f;
            Render(renderers, pivot, rot, half * scale, 1f, new Color(.12f, .13f, .15f), path);
        }

        static void RenderPanel(AnatomyWristMenu menu, string path, Color room)
        {
            var panel = menu.PanelTransform;
            if (panel == null) { Debug.LogWarning("[AnatomyJointReview] no panel"); return; }
            var renderers = Visible(panel);
            var bounds = renderers.Count > 0 ? renderers[0].bounds : new Bounds(panel.position, Vector3.one * .3f);
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            var rot = Quaternion.LookRotation(panel.forward, panel.up);
            Render(renderers, bounds.center, rot, Mathf.Max(bounds.extents.y, bounds.extents.x * .75f) * 1.08f, 1f, room, path, 1200, 1600);
        }
    }
}
