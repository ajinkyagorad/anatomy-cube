using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Colour identity for a module. Each showcase entry picks a palette so the
    /// styles stay visually distinct while sharing one material language.
    /// </summary>
    [System.Serializable]
    public struct HoloPalette
    {
        public Color Fill;    // body of the glass
        public Color Tint;    // darker gradient end
        public Color Edge;    // border / glow / text accent
        public Color Accent;  // highlights, pulses, active states

        public HoloPalette(Color fill, Color tint, Color edge, Color accent)
        {
            Fill = fill;
            Tint = tint;
            Edge = edge;
            Accent = accent;
        }

        // Colours are authored above 1.0 on the edge/accent channels so they still
        // read as "hot" once bloom is applied.
        public static readonly HoloPalette Aqua = new HoloPalette(
            new Color(0.16f, 0.44f, 0.66f, 1f),
            new Color(0.04f, 0.10f, 0.22f, 1f),
            new Color(0.45f, 0.92f, 1.25f, 1f),
            new Color(0.30f, 1.00f, 1.40f, 1f));

        public static readonly HoloPalette Violet = new HoloPalette(
            new Color(0.34f, 0.20f, 0.62f, 1f),
            new Color(0.10f, 0.04f, 0.22f, 1f),
            new Color(0.78f, 0.52f, 1.30f, 1f),
            new Color(0.95f, 0.45f, 1.35f, 1f));

        public static readonly HoloPalette Magenta = new HoloPalette(
            new Color(0.52f, 0.16f, 0.42f, 1f),
            new Color(0.18f, 0.04f, 0.14f, 1f),
            new Color(1.30f, 0.45f, 0.95f, 1f),
            new Color(1.40f, 0.35f, 0.80f, 1f));

        public static readonly HoloPalette Amber = new HoloPalette(
            new Color(0.60f, 0.36f, 0.10f, 1f),
            new Color(0.20f, 0.10f, 0.02f, 1f),
            new Color(1.35f, 0.85f, 0.35f, 1f),
            new Color(1.40f, 0.70f, 0.20f, 1f));

        public static readonly HoloPalette Mint = new HoloPalette(
            new Color(0.12f, 0.52f, 0.42f, 1f),
            new Color(0.02f, 0.16f, 0.14f, 1f),
            new Color(0.40f, 1.30f, 0.95f, 1f),
            new Color(0.30f, 1.40f, 0.80f, 1f));

        public static readonly HoloPalette Ice = new HoloPalette(
            new Color(0.30f, 0.42f, 0.58f, 1f),
            new Color(0.08f, 0.12f, 0.20f, 1f),
            new Color(0.85f, 0.95f, 1.30f, 1f),
            new Color(0.95f, 1.00f, 1.35f, 1f));

        public static readonly HoloPalette Ember = new HoloPalette(
            new Color(0.62f, 0.20f, 0.14f, 1f),
            new Color(0.20f, 0.04f, 0.03f, 1f),
            new Color(1.40f, 0.52f, 0.30f, 1f),
            new Color(1.45f, 0.40f, 0.22f, 1f));

        public static HoloPalette ByIndex(int i)
        {
            HoloPalette[] all = { Aqua, Violet, Mint, Amber, Magenta, Ice, Ember };
            return all[((i % all.Length) + all.Length) % all.Length];
        }
    }

    /// <summary>
    /// Cached shader references and property IDs, plus the global look constants
    /// every module should follow so the showcase reads as one design system.
    /// </summary>
    public static class HoloTheme
    {
        // ---- Layout constants (metres) -------------------------------------
        // Tuned for a seated/standing user with content at comfortable arm's reach.
        public const float ContentDistance = 1.15f;   // default z of a module's main content
        public const float EyeHeightOffset = -0.10f;  // content sits slightly below eye line
        public const float PanelThinPadding = 0.02f;
        public const float TextSizeTitle = 0.5f;
        public const float TextSizeBody = 0.32f;
        public const float TextSizeSmall = 0.24f;

        // ---- Shader property IDs -------------------------------------------
        public static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        public static readonly int TintColorId = Shader.PropertyToID("_TintColor");
        public static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        public static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        public static readonly int InnerColorId = Shader.PropertyToID("_InnerColor");
        public static readonly int SwirlColorId = Shader.PropertyToID("_SwirlColor");
        public static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
        public static readonly int AspectId = Shader.PropertyToID("_Aspect");
        public static readonly int RadiusId = Shader.PropertyToID("_Radius");
        public static readonly int EdgeWidthId = Shader.PropertyToID("_EdgeWidth");
        public static readonly int EdgeIntensityId = Shader.PropertyToID("_EdgeIntensity");
        public static readonly int FillAlphaId = Shader.PropertyToID("_FillAlpha");
        public static readonly int RevealId = Shader.PropertyToID("_Reveal");
        public static readonly int DimId = Shader.PropertyToID("_Dim");
        public static readonly int PhaseId = Shader.PropertyToID("_Phase");
        public static readonly int OpenId = Shader.PropertyToID("_Open");
        public static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        public static readonly int BoundsId = Shader.PropertyToID("_Bounds");

        // ---- Shaders --------------------------------------------------------
        static Shader s_Glass, s_Hologram, s_Orb, s_Edge, s_Grid, s_Portal;

        public static Shader Glass => Get(ref s_Glass, "Holo/Glass");
        public static Shader Hologram => Get(ref s_Hologram, "Holo/Hologram");
        public static Shader Orb => Get(ref s_Orb, "Holo/Orb");
        public static Shader Edge => Get(ref s_Edge, "Holo/Edge");
        public static Shader Grid => Get(ref s_Grid, "Holo/Grid");
        public static Shader Portal => Get(ref s_Portal, "Holo/Portal");

        static Shader Get(ref Shader cache, string name)
        {
            if (cache == null)
            {
                cache = Shader.Find(name);
                if (cache == null)
                {
                    Debug.LogError($"[Anatomy] Shader '{name}' not found. " +
                                   "Make sure Assets/Anatomy/Shaders is imported and, for builds, " +
                                   "that the Holo shaders are in Project Settings > Graphics > Always Included Shaders.");
                }
            }
            return cache;
        }
    }
}
