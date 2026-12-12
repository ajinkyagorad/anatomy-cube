using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// One angular HUD panel: the shader surface, a content plane a millimetre in
    /// front of it, and the reveal animation. Content is parented to an unscaled
    /// transform so text on a 3:1 panel is not stretched 3:1 with it.
    /// </summary>
    public class InstrumentPanel : MonoBehaviour
    {
        /// <summary>Content sits slightly proud of the surface so the ripple never clips through text.</summary>
        const float ContentOffset = -0.004f;

        public Vector2 Size { get; private set; }
        public Transform Surface { get; private set; }
        public Transform Content { get; private set; }
        public Material Material { get; private set; }
        public RippleSurface Ripple { get; private set; }

        [Tooltip("Seconds for the reveal wipe when the panel is shown.")]
        public float RevealDuration = 0.45f;

        float m_Reveal = 1f;
        float m_RevealTarget = 1f;

        internal void Bind(Vector2 size, Transform surface, Material material, RippleSurface ripple)
        {
            Size = size;
            Surface = surface;
            Material = material;
            Ripple = ripple;

            Content = InstrumentUI.NewChild(transform, "Content", new Vector3(0f, 0f, ContentOffset)).transform;
        }

        /// <summary>Panel-local metres from the top-left inside corner, for laying out content.</summary>
        public Vector3 TopLeft(float inset = 0.02f) =>
            new Vector3(-Size.x * 0.5f + inset, Size.y * 0.5f - inset, 0f);

        public float InnerWidth(float inset = 0.02f) => Size.x - inset * 2f;

        /// <summary>Header line plus the rule under it. Returns the y of the first content row.</summary>
        public float Header(string title, float inset = 0.02f, float size = 0.022f)
        {
            var tl = TopLeft(inset);
            InstrumentUI.Label(Content, title.ToUpperInvariant(), tl, size, InstrumentPalette.Cyan);

            float ruleY = tl.y - size * 1.5f;
            InstrumentUI.Rule(Content,
                new Vector3(tl.x, ruleY, 0f),
                new Vector3(tl.x + InnerWidth(inset), ruleY, 0f),
                InstrumentPalette.Cyan * 0.7f);

            return ruleY - size * 0.9f;
        }

        /// <summary>Label / value row in the instrument style: muted key left, bright value right.</summary>
        public TextMeshPro Row(string key, string value, float y, float inset = 0.02f, float size = 0.017f)
        {
            var tl = TopLeft(inset);

            // Shrink the row when the pair cannot fit side by side. The glyphs are
            // roughly half an em wide at this spacing, so the estimate is crude but
            // it is enough to stop a long value colliding with its key - which it
            // did on the project card, where the value simply overprinted the label.
            float estimate = (key.Length + value.Length + 3) * size * 0.5f;
            float available = InnerWidth(inset);
            if (estimate > available) size *= Mathf.Max(available / estimate, 0.65f);

            InstrumentUI.Label(Content, key.ToUpperInvariant(), new Vector3(tl.x, y, 0f), size, InstrumentPalette.Muted);
            return InstrumentUI.Label(Content, value, new Vector3(tl.x + available, y, 0f), size,
                                 InstrumentPalette.Ink, TextAlignmentOptions.TopRight);
        }

        /// <summary>Play the reveal wipe from the bottom up.</summary>
        public void Show(bool immediate = false)
        {
            m_RevealTarget = 1f;
            if (immediate) SetReveal(1f);
        }

        public void Hide(bool immediate = false)
        {
            m_RevealTarget = 0f;
            if (immediate) SetReveal(0f);
        }

        void SetReveal(float v)
        {
            m_Reveal = v;
            if (Material != null) Material.SetFloat(InstrumentUI.RevealId, v);
        }

        void Update()
        {
            if (Mathf.Approximately(m_Reveal, m_RevealTarget)) return;

            float step = Time.deltaTime / Mathf.Max(RevealDuration, 1e-3f);
            SetReveal(Mathf.MoveTowards(m_Reveal, m_RevealTarget, step));
        }

        /// <summary>Strike the panel where a ray hit it, so touches make real waves.</summary>
        public void StrikeWorld(Vector3 worldPoint, float amplitude = 1f)
        {
            if (Ripple != null) Ripple.StrikeWorld(worldPoint, amplitude);
        }
    }
}
