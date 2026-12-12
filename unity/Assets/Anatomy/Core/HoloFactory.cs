using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Procedural builders for every visual primitive the showcase uses.
    /// Nothing here needs a prefab or an imported asset, so a module is just code —
    /// which is what makes 20+ interface styles tractable.
    /// </summary>
    public static class HoloFactory
    {
        // ---- Cached meshes --------------------------------------------------
        static Mesh s_Quad, s_Sphere, s_Cube, s_Cylinder;
        static readonly Dictionary<int, Mesh> s_Rings = new Dictionary<int, Mesh>();

        public static Mesh Quad
        {
            get
            {
                if (s_Quad == null)
                {
                    s_Quad = new Mesh { name = "HoloQuad" };
                    s_Quad.vertices = new[]
                    {
                        new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                        new Vector3(-0.5f,  0.5f, 0f), new Vector3(0.5f,  0.5f, 0f)
                    };
                    s_Quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
                    s_Quad.normals = new[] { -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward };
                    s_Quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                    s_Quad.RecalculateBounds();
                }
                return s_Quad;
            }
        }

        public static Mesh Sphere => PrimitiveMesh(ref s_Sphere, PrimitiveType.Sphere);
        public static Mesh Cube => PrimitiveMesh(ref s_Cube, PrimitiveType.Cube);
        public static Mesh Cylinder => PrimitiveMesh(ref s_Cylinder, PrimitiveType.Cylinder);

        static Mesh PrimitiveMesh(ref Mesh cache, PrimitiveType type)
        {
            if (cache == null)
            {
                var temp = GameObject.CreatePrimitive(type);
                cache = temp.GetComponent<MeshFilter>().sharedMesh;
                Object.Destroy(temp);
            }
            return cache;
        }

        /// <summary>Flat annulus in the XY plane, UV.x running around the circumference.</summary>
        public static Mesh Ring(float innerRadius01, int segments = 64)
        {
            int key = Mathf.RoundToInt(innerRadius01 * 1000f) * 1000 + segments;
            if (s_Rings.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var mesh = new Mesh { name = $"HoloRing_{innerRadius01:F2}" };
            var verts = new Vector3[(segments + 1) * 2];
            var uvs = new Vector2[(segments + 1) * 2];
            var tris = new int[segments * 6];

            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float a = t * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);

                verts[i * 2] = dir * innerRadius01 * 0.5f;
                verts[i * 2 + 1] = dir * 0.5f;
                uvs[i * 2] = new Vector2(t, 0f);
                uvs[i * 2 + 1] = new Vector2(t, 1f);

                if (i < segments)
                {
                    int v = i * 2, o = i * 6;
                    tris[o] = v; tris[o + 1] = v + 1; tris[o + 2] = v + 2;
                    tris[o + 3] = v + 1; tris[o + 4] = v + 3; tris[o + 5] = v + 2;
                }
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            s_Rings[key] = mesh;
            return mesh;
        }

        // ---- Core builders --------------------------------------------------

        static GameObject NewChild(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go;
        }

        static MeshRenderer AddMesh(GameObject go, Mesh mesh, Material mat)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return mr;
        }

        /// <summary>Frosted glass panel. Size is in metres; the shader gets the aspect so corners stay round.</summary>
        public static HoloPanel Panel(Transform parent, string name, Vector3 localPos, Vector2 size,
                                      HoloPalette palette, float cornerRadius = 0.14f, float fillAlpha = 0.22f)
        {
            // The root stays unscaled so children can be positioned in real metres;
            // only the quad child carries the panel's non-uniform scale.
            var root = NewChild(parent, name, localPos);
            var go = NewChild(root.transform, "Glass", Vector3.zero);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);

            var mat = new Material(HoloTheme.Glass) { name = $"{name}_Glass" };
            mat.SetColor(HoloTheme.BaseColorId, palette.Fill);
            mat.SetColor(HoloTheme.TintColorId, palette.Tint);
            mat.SetColor(HoloTheme.EdgeColorId, palette.Edge);
            mat.SetFloat(HoloTheme.AspectId, Mathf.Max(size.x / Mathf.Max(size.y, 1e-4f), 0.01f));
            mat.SetFloat(HoloTheme.RadiusId, cornerRadius);
            mat.SetFloat(HoloTheme.FillAlphaId, fillAlpha);
            mat.SetFloat(HoloTheme.PhaseId, Random.value);

            AddMesh(go, Quad, mat);

            var panel = root.AddComponent<HoloPanel>();
            panel.Init(mat, size, palette);
            return panel;
        }

        /// <summary>World-space TextMeshPro label. Width/height bound the wrap box.</summary>
        public static TextMeshPro Label(Transform parent, string text, Vector3 localPos, float size,
                                        Color color, TextAlignmentOptions align = TextAlignmentOptions.Left,
                                        Vector2 box = default)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var tmp = go.AddComponent<TextMeshPro>();
            tmp.textPreprocessor = TextGlyphs.Instance;   // (characters the font lacks: see TextGlyphs)
            tmp.text = text;
            tmp.color = color;
            tmp.alignment = align;
            tmp.enableWordWrapping = box.x > 0.001f;
            tmp.overflowMode = box.x > 0.001f
                ? TextOverflowModes.Ellipsis
                : TextOverflowModes.Overflow;
            tmp.raycastTarget = false;

            // TMP line height in local units is roughly fontSize/10, so with a 0.01
            // transform scale, fontSize = size*1000 makes `size` land in metres.
            const float scale = 0.01f;
            tmp.fontSize = size * 1000f;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = box.x > 0.001f ? box / scale : new Vector2(2000f, 500f);
            rt.localScale = Vector3.one * scale;

            // Pivot follows the alignment so localPosition means "where the text starts".
            string a = align.ToString();
            rt.pivot = new Vector2(
                a.Contains("Left") ? 0f : a.Contains("Right") ? 1f : 0.5f,
                a.Contains("Top") ? 1f : a.Contains("Bottom") ? 0f : 0.5f);

            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return tmp;
        }

        /// <summary>Additive glow line. Points are local to <paramref name="parent"/>.</summary>
        public static LineRenderer Line(Transform parent, string name, Color color, float width,
                                        float intensity = 1.6f, float pulseIntensity = 2.2f)
        {
            var go = NewChild(parent, name, Vector3.zero);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.widthMultiplier = width;
            lr.numCapVertices = 2;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            var mat = new Material(HoloTheme.Edge) { name = $"{name}_Edge" };
            mat.SetColor(HoloTheme.BaseColorId, color);
            mat.SetFloat(HoloTheme.IntensityId, intensity);
            mat.SetFloat("_PulseIntensity", pulseIntensity);
            mat.SetFloat(HoloTheme.PhaseId, Random.value);
            lr.sharedMaterial = mat;
            return lr;
        }

        /// <summary>Glowing volumetric blob — organic, bioluminescent and crystal styles build on this.</summary>
        public static MeshRenderer Orb(Transform parent, string name, Vector3 localPos, float diameter,
                                       HoloPalette palette, float pulseAmount = 0.05f, Mesh mesh = null)
        {
            var go = NewChild(parent, name, localPos);
            go.transform.localScale = Vector3.one * diameter;

            var mat = new Material(HoloTheme.Orb) { name = $"{name}_Orb" };
            mat.SetColor(HoloTheme.BaseColorId, palette.Fill);
            mat.SetColor(HoloTheme.RimColorId, palette.Edge);
            mat.SetFloat("_PulseAmount", pulseAmount);
            mat.SetFloat(HoloTheme.PhaseId, Random.value * 10f);

            return AddMesh(go, mesh != null ? mesh : Sphere, mat);
        }

        /// <summary>Holo-deck base plate. Lies in the XY plane, so rotate X by 90 for a floor/table.</summary>
        public static MeshRenderer GridPlate(Transform parent, string name, Vector3 localPos, float size,
                                             HoloPalette palette, float divisions = 20f)
        {
            var go = NewChild(parent, name, localPos);
            go.transform.localScale = Vector3.one * size;

            var mat = new Material(HoloTheme.Grid) { name = $"{name}_Grid" };
            mat.SetColor(HoloTheme.BaseColorId, palette.Edge);
            mat.SetColor(HoloTheme.GlowColorId, palette.Accent);
            mat.SetFloat("_Divisions", divisions);

            return AddMesh(go, Quad, mat);
        }

        /// <summary>Iris portal disc.</summary>
        public static MeshRenderer Portal(Transform parent, string name, Vector3 localPos, float diameter,
                                          HoloPalette palette)
        {
            var go = NewChild(parent, name, localPos);
            go.transform.localScale = Vector3.one * diameter;

            var mat = new Material(HoloTheme.Portal) { name = $"{name}_Portal" };
            mat.SetColor(HoloTheme.InnerColorId, palette.Tint);
            mat.SetColor(HoloTheme.SwirlColorId, palette.Fill);
            mat.SetColor(HoloTheme.RimColorId, palette.Edge);
            mat.SetFloat(HoloTheme.PhaseId, Random.value * 10f);

            return AddMesh(go, Quad, mat);
        }

        /// <summary>Scanline hologram wrapper for any mesh (Sketchfab imports drop straight in here).</summary>
        public static MeshRenderer Hologram(Transform parent, string name, Vector3 localPos, Mesh mesh,
                                            float scale, HoloPalette palette)
        {
            var go = NewChild(parent, name, localPos);
            go.transform.localScale = Vector3.one * scale;

            var mat = new Material(HoloTheme.Hologram) { name = $"{name}_Holo" };
            mat.SetColor(HoloTheme.BaseColorId, palette.Fill);
            mat.SetColor(HoloTheme.RimColorId, palette.Edge);
            mat.SetFloat(HoloTheme.BoundsId, mesh != null ? Mathf.Max(mesh.bounds.size.y, 1e-3f) : 1f);

            return AddMesh(go, mesh != null ? mesh : Sphere, mat);
        }

        /// <summary>Thin glowing ring — orbits, radial menu tracks, focus indicators.</summary>
        public static MeshRenderer RingGlow(Transform parent, string name, Vector3 localPos, float diameter,
                                            float thickness, Color color, float intensity = 1.5f)
        {
            var go = NewChild(parent, name, localPos);
            go.transform.localScale = Vector3.one * diameter;

            var mat = new Material(HoloTheme.Edge) { name = $"{name}_Ring" };
            mat.SetColor(HoloTheme.BaseColorId, color);
            mat.SetFloat(HoloTheme.IntensityId, intensity);
            mat.SetFloat("_PulseIntensity", 1.2f);
            mat.SetFloat(HoloTheme.PhaseId, Random.value);

            float inner = Mathf.Clamp01(1f - thickness * 2f);
            return AddMesh(go, Ring(inner), mat);
        }
    }
}
