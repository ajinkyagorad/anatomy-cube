using System;
using System.IO;
using TMPro;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>Offscreen captures of the actual Unity meshes, plus branded cover renders.</summary>
    public static class AnatomyStoreCapture
    {
        static int stage, due;
        static bool prepared, done;
        static ExtractedPiece capturePiece;
        static readonly int[] Systems = { 0, 0, 3, 4, 0 };
        static readonly string[] Names = { "01-skeleton", "02-skeleton-side", "03-muscles", "04-vessels", "05-extracted-part" };
        public static bool Tick(AnatomyViewer viewer)
        {
            string directory = Environment.GetEnvironmentVariable("ANATOMY_STORE_DIR");
            if (string.IsNullOrEmpty(directory) || done) return true;
            if (viewer == null || viewer.SystemCount < 9 || !viewer.GeometryReady || Time.frameCount < due) return false;
            if (!prepared)
            {
                viewer.ResetAll();
                viewer.SetSystemVisible(Systems[stage], true);
                viewer.Yaw = stage == 1 ? 75f : 0f;
                viewer.ApplyBodyTransform();
                if (stage == 4)
                {
                    // Index 151 is Femur.r in the pinned 3,813-structure mobile atlas.
                    // Fail on an atlas change instead of silently illustrating another part.
                    var piece = viewer.ExtractFromBody(0, 151);
                    capturePiece = piece != null ? piece.GetComponent<ExtractedPiece>() : null;
                    if (capturePiece == null || !capturePiece.DisplayName.ToLowerInvariant().Contains("femur"))
                        throw new InvalidOperationException("Store capture femur no longer matches the pinned atlas.");
                    capturePiece.transform.localScale = capturePiece.OriginalScale * 2.5f;
                    capturePiece.transform.rotation = Quaternion.Euler(0, 0, -18f);
                    var bodyRenderer = viewer.Body.GetComponentInChildren<MeshRenderer>();
                    var partRenderer = capturePiece.GetComponent<MeshRenderer>();
                    Vector3 target = bodyRenderer.bounds.center + new Vector3(0.115f, 0.015f, 0);
                    // Extracted meshes retain body-local vertices; position their bounds,
                    // not their transform origin, at the intended presentation point.
                    capturePiece.transform.position += target - partRenderer.bounds.center;
                }
                prepared = true; due = Time.frameCount + 30; return false;
            }
            try
            {
                Directory.CreateDirectory(directory);
                Render(viewer, Path.Combine(directory, Names[stage] + ".png"), 2560, 1440, false, false);
                if (stage == 0)
                {
                    Render(viewer, Path.Combine(directory, "cover-landscape.png"), 2560, 1440, true, false);
                    Render(viewer, Path.Combine(directory, "cover-square.png"), 1440, 1440, true, false);
                    Render(viewer, Path.Combine(directory, "cover-portrait.png"), 1008, 1440, true, false);
                    Render(viewer, Path.Combine(directory, "hero.png"), 3000, 900, true, false);
                    Render(viewer, Path.Combine(directory, "mini-landscape.png"), 1080, 360, true, false);
                    Render(viewer, Path.Combine(directory, "icon.png"), 512, 512, true, false);
                    Render(viewer, Path.Combine(directory, "logo.png"), 1800, 500, true, true);
                }
                stage++; prepared = false;
                if (stage >= Systems.Length)
                {
                    File.WriteAllText(Path.Combine(directory, "CAPTURE-NOTES.md"),
                        "# Anatomy — Corpus Atlas XR Store Artwork\n\nRendered on Hetzner from the actual current Unity mobile meshes. Five unbranded 2560x1440 renders plus branded covers (`Anatomy — Corpus Atlas XR`). These are Editor offscreen renders on a solid dark background, not physical Quest passthrough screenshots or proof of headset performance. Use covers as draft artwork; replace or validate screenshots against the headset before submission. All data notices in DATA-LICENSES.md apply. Do not publish until model rights are cleared.\n");
                    done = true;
                    Debug.Log("[AnatomyStoreCapture] STORE_DRAFTS_OK");
                    return true;
                }
            }
            catch (Exception e) { Debug.LogException(e); UnityEditor.EditorApplication.Exit(1); }
            return false;
        }

        public static void Render(AnatomyViewer viewer, string path, int width, int height, bool cover, bool logo)
        {
            var layer = 30; // Temporary exclusive capture layer, restored below.
            var objects = new System.Collections.Generic.List<(GameObject go, int layer)>();
            Bounds bounds = default; bool any = false;
            foreach (var renderer in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                bool anatomy = renderer.transform.IsChildOf(viewer.Body) || renderer.GetComponent<ExtractedPiece>() != null;
                if (!anatomy || logo) continue;
                Bounds actual = renderer.bounds;
                if (renderer is SkinnedMeshRenderer skin)
                {
                    var posed = new Mesh();
                    try
                    {
                        skin.BakeMesh(posed, false); posed.RecalculateBounds();var local=posed.bounds;var matrix=skin.localToWorldMatrix;
                        actual=new Bounds(matrix.MultiplyPoint3x4(local.center),Vector3.zero);
                        for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
                            actual.Encapsulate(matrix.MultiplyPoint3x4(local.center+Vector3.Scale(local.extents,new Vector3(x,y,z))));
                    }
                    finally { UnityEngine.Object.DestroyImmediate(posed); }
                }
                objects.Add((renderer.gameObject, renderer.gameObject.layer));
                if (!any) { bounds = actual; any = true; } else bounds.Encapsulate(actual);
            }
            if(!any && !logo)throw new InvalidOperationException("No visible anatomy renderer; refusing background-only capture.");
            foreach(var item in objects)item.go.layer=layer;
            var cameraGo = new GameObject("StoreCaptureCamera");
            var camera = cameraGo.AddComponent<Camera>();
            camera.cullingMask = 1 << layer;
            camera.orthographic = true;
            float aspect = (float)width / height;
            float bodyHeight = any ? Mathf.Max(bounds.size.y, bounds.size.x / aspect) : 0.2f;
            camera.orthographicSize = logo ? 0.14f : bodyHeight * (cover ? 0.82f : 0.75f);
            camera.nearClipPlane = 0.001f; camera.farClipPlane = 10f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = logo ? Color.clear : new Color(0.025f, 0.045f, 0.065f, 1f);
            Vector3 center = any ? bounds.center : Vector3.zero;
            // Fixed viewing direction preserves the requested side view.
            cameraGo.transform.position = center + Vector3.back;
            cameraGo.transform.rotation = Quaternion.identity;
            if (cover && !logo && aspect > 1.35f) cameraGo.transform.position += Vector3.left * bodyHeight * 0.45f;
            if (cover && !logo && aspect <= 1.35f) cameraGo.transform.position += Vector3.up * bodyHeight * 0.12f;
            bool icon = Path.GetFileName(path) == "icon.png";
            if (icon)
            {
                camera.orthographicSize = bodyHeight * 0.21f;
                cameraGo.transform.position = center + Vector3.back + Vector3.up * bodyHeight * 0.34f;
            }
            GameObject titleGo = null;
            if (cover && !icon)
            {
                titleGo = new GameObject("CoverBrand"); titleGo.layer = layer;
                titleGo.transform.SetParent(cameraGo.transform, false);
                var title = titleGo.AddComponent<TextMeshPro>();
                title.text = "Anatomy — Corpus Atlas XR";
                title.fontSize = 1f;
                title.color = new Color(0.84f, 0.96f, 1f, 1f);
                title.alignment = TextAlignmentOptions.Center;
                title.fontStyle = FontStyles.Bold;
                title.enableWordWrapping = false;
                title.rectTransform.sizeDelta = new Vector2(camera.orthographicSize * aspect * 1.6f, camera.orthographicSize * 0.4f);
                titleGo.transform.localPosition = logo ? new Vector3(0,0,0.1f)
                    : aspect > 1.35f ? new Vector3(-bodyHeight * 0.65f, 0,0.1f)
                    : new Vector3(0, bodyHeight * 0.61f,0.1f);
                if (title.font != null)
                    title.fontSharedMaterial = title.font.material;
                title.ForceMeshUpdate();
                Vector3 textSize = title.textBounds.size;
                float desiredWidth = logo ? camera.orthographicSize * aspect * 1.6f
                    : aspect > 1.35f ? bodyHeight * 1.10f : camera.orthographicSize * aspect * 1.65f;
                float desiredHeight = logo ? camera.orthographicSize * 0.6f : bodyHeight * 0.11f;
                float fit = Mathf.Min(desiredWidth / Mathf.Max(textSize.x, 0.0001f),
                    desiredHeight / Mathf.Max(textSize.y, 0.0001f));
                titleGo.transform.localScale = Vector3.one * fit;
                if (!logo && aspect >= 3f)
                {
                    cameraGo.transform.position = center + Vector3.back + Vector3.up * bodyHeight * 0.12f;
                    titleGo.transform.localPosition = new Vector3(0, bodyHeight * 0.60f, 0.1f);
                    float heroFit=Mathf.Min(camera.orthographicSize*aspect*1.15f/Mathf.Max(textSize.x,.0001f),
                        camera.orthographicSize*.32f/Mathf.Max(textSize.y,.0001f));
                    titleGo.transform.localScale=Vector3.one*heroFit;
                }
            }
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var prior = RenderTexture.active;
            try
            {
                camera.targetTexture = rt; camera.Render();
                if (UnityEditor.ShaderUtil.ShaderHasError(Shader.Find("Anatomy/Structure")))
                    throw new InvalidOperationException("Anatomy shader has compilation errors; refusing artwork.");
                RenderTexture.active = rt;
                var image = new Texture2D(width,height,logo ? TextureFormat.RGBA32 : TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,width,height),0,0); image.Apply();
                File.WriteAllBytes(path,image.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(image);
            }
            finally
            {
                RenderTexture.active = prior; camera.targetTexture = null;
                rt.Release(); UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(cameraGo);
                foreach (var item in objects) if (item.go != null) item.go.layer = item.layer;
            }
            Debug.Log($"[AnatomyStoreCapture] {width}x{height} {path}");
        }
    }
}
