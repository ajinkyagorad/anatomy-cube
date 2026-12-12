using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Palette for the bench. Amber is reserved exclusively for the focused part
    /// and the active step - it is the only warm thing in the scene, which is what
    /// makes the eye land on it without any other affordance.
    /// </summary>
    public static class InstrumentPalette
    {
        public static readonly Color Cyan   = new Color(0.22f, 0.78f, 1.00f);
        public static readonly Color Amber  = new Color(1.00f, 0.66f, 0.21f);
        public static readonly Color Alert  = new Color(1.00f, 0.35f, 0.28f);
        public static readonly Color Steel  = new Color(0.35f, 0.48f, 0.55f);

        /// <summary>Panel fill. Very dark and mostly opaque so text stays legible over passthrough.</summary>
        public static readonly Color Fill   = new Color(0.03f, 0.09f, 0.14f, 0.72f);

        public static readonly Color Ink    = new Color(0.78f, 0.93f, 1.00f);
        public static readonly Color Muted  = new Color(0.42f, 0.58f, 0.68f);
    }

    /// <summary>
    /// Builders for the angular HUD: panels, labels, rules and readouts.
    /// Everything is procedural and created at runtime, so every shader used here
    /// must be in Always Included Shaders (Tool Bench XR/Register Shaders For Build).
    /// </summary>
    public static class InstrumentUI
    {
        static Shader s_Panel, s_Blueprint, s_MagRing, s_Beam, s_Radial, s_Volume;

        public static Shader PanelShader => Get(ref s_Panel, "Bench/AngularPanel");
        public static Shader BlueprintShader => Get(ref s_Blueprint, "Bench/Blueprint");
        public static Shader MagRingShader => Get(ref s_MagRing, "Bench/MagRing");
        public static Shader BeamShader => Get(ref s_Beam, "Bench/Beam");
        public static Shader RadialShader => Get(ref s_Radial, "Bench/Radial");
        public static Shader VolumeShader => Get(ref s_Volume, "Bench/Volume");

        /// <summary>Every shader created at runtime, for the Always Included registration.</summary>
        public static readonly string[] AllShaders =
        {
            "Bench/AngularPanel", "Bench/Blueprint", "Bench/MagRing",
            "Bench/Beam", "Bench/Radial", "Bench/Volume"
        };

        static Shader Get(ref Shader cache, string name)
        {
            if (cache == null)
            {
                cache = Shader.Find(name);
                if (cache == null)
                    Debug.LogError($"[Anatomy] Shader '{name}' not found. Add it to " +
                                   "Project Settings > Graphics > Always Included Shaders for builds.");
            }
            return cache;
        }

        public static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        public static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        public static readonly int BracketColorId = Shader.PropertyToID("_BracketColor");
        public static readonly int AspectId = Shader.PropertyToID("_Aspect");
        public static readonly int ChamferId = Shader.PropertyToID("_Chamfer");
        public static readonly int RevealId = Shader.PropertyToID("_Reveal");
        public static readonly int DimId = Shader.PropertyToID("_Dim");
        public static readonly int PhaseId = Shader.PropertyToID("_Phase");

        public static GameObject NewChild(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go;
        }

        /// <summary>
        /// An angular panel of <paramref name="size"/> metres. Returns the root, whose
        /// scale stays 1 - only the surface child is stretched, so labels parented to
        /// <see cref="InstrumentPanel.Content"/> keep square glyphs on a non-square panel.
        /// </summary>
        public static InstrumentPanel Panel(Transform parent, string name, Vector2 size,
                                       Vector3 localPos, Quaternion localRot = default)
        {
            var root = NewChild(parent, name, localPos);
            root.transform.localRotation = localRot == default ? Quaternion.identity : localRot;

            var surface = NewChild(root.transform, "Surface", Vector3.zero);
            surface.transform.localScale = new Vector3(size.x, size.y, 1f);

            var mf = surface.AddComponent<MeshFilter>();
            mf.sharedMesh = InstrumentMesh.Grid();

            var mr = surface.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var mat = new Material(PanelShader) { name = $"{name}_AngularPanel" };
            mat.SetColor(BaseColorId, InstrumentPalette.Fill);
            mat.SetColor(EdgeColorId, InstrumentPalette.Cyan);
            mat.SetColor(BracketColorId, Color.Lerp(InstrumentPalette.Cyan, Color.white, 0.35f));
            mat.SetFloat(AspectId, size.x / Mathf.Max(size.y, 1e-4f));
            // Sweeps on identical panels in lockstep read as one animated object
            // rather than several instruments, so every panel gets its own phase.
            mat.SetFloat(PhaseId, Random.value);
            mr.sharedMaterial = mat;

            var ripple = surface.AddComponent<RippleSurface>();

            var panel = root.AddComponent<InstrumentPanel>();
            panel.Bind(size, surface.transform, mat, ripple);
            return panel;
        }

        /// <summary>
        /// All-caps holographic text. Sizing follows the project convention:
        /// TMP line height is about fontSize/10 in local units, so fontSize = size*1000
        /// with a 0.01 scale makes <paramref name="size"/> land in metres.
        /// ASCII only - LiberationSans SDF has no arrows, checkmarks or box glyphs.
        /// </summary>
        public static TextMeshPro Label(Transform parent, string text, Vector3 localPos, float size,
                                        Color color, TextAlignmentOptions align = TextAlignmentOptions.TopLeft,
                                        Vector2 box = default, float spacing = 6f)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var tmp = go.AddComponent<TextMeshPro>();
            tmp.textPreprocessor = TextGlyphs.Instance;   // (characters the font lacks: see TextGlyphs)
            tmp.text = text;
            tmp.color = color;
            tmp.alignment = align;
            tmp.characterSpacing = spacing;
            tmp.enableWordWrapping = box.x > 0.001f;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;

            const float scale = 0.01f;
            tmp.fontSize = size * 1000f;

            var rt = (RectTransform)go.transform;
            rt.sizeDelta = box.x > 0.001f ? box / scale : new Vector2(2000f, 500f);
            rt.localScale = Vector3.one * scale;

            // Pivot must follow alignment or TopLeft text starts half a box to the left
            // of where it was placed.
            rt.pivot = PivotFor(align);

            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return tmp;
        }

        /// <summary>Matched on the enum name so it survives TMP reshuffling the alignment bits.</summary>
        internal static Vector2 PivotFor(TextAlignmentOptions align)
        {
            string n = align.ToString();
            float x = n.Contains("Left") ? 0f : n.Contains("Right") ? 1f : 0.5f;
            float y = n.Contains("Top") ? 1f : n.Contains("Bottom") ? 0f : 0.5f;
            return new Vector2(x, y);
        }

        /// <summary>
        /// A line drawn with the beam optics: divergence, energy transport, tip bloom.
        /// Used for controller rays, leader lines, dimension lines and panel rules -
        /// they are all the same physical thing at different lengths and gains.
        /// </summary>
        public static LineRenderer Beam(Transform parent, string name, Color color, float width,
                                        float pulseGain = 1.4f, float tipGlow = 2f)
        {
            var go = NewChild(parent, name, Vector3.zero);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.widthMultiplier = width;
            lr.numCapVertices = 0;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;  // u runs 0..1 along the beam
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            var mat = new Material(BeamShader) { name = $"{name}_Beam" };
            mat.SetColor(BaseColorId, color);
            mat.SetColor("_TipColor", Color.Lerp(color, Color.white, 0.5f));
            mat.SetFloat("_PulseGain", pulseGain);
            mat.SetFloat("_TipGlow", tipGlow);
            lr.sharedMaterial = mat;
            return lr;
        }

        /// <summary>
        /// Panel rule: the same beam with the transport and tip bloom turned off, and
        /// a long Rayleigh range so it stays a constant hairline over its short run.
        /// </summary>
        public static LineRenderer Rule(Transform parent, Vector3 from, Vector3 to, Color color, float width = 0.0016f)
        {
            var lr = Beam(parent, "Rule", color, width, pulseGain: 0f, tipGlow: 0f);
            lr.alignment = LineAlignment.TransformZ;
            lr.SetPosition(0, from);
            lr.SetPosition(1, to);
            lr.sharedMaterial.SetFloat("_Rayleigh", 8f);
            lr.sharedMaterial.SetFloat("_Waist", 0.55f);
            lr.sharedMaterial.SetFloat("_Intensity", 1.1f);
            return lr;
        }
    }
}
