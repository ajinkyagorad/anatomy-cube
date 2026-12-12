using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// A glass panel plus layout helpers. Coordinates passed to the helpers are in
    /// metres relative to the panel centre, so a module can compose a realistic
    /// dashboard in a handful of lines.
    /// </summary>
    public class HoloPanel : MonoBehaviour
    {
        public Material GlassMaterial { get; private set; }
        public Vector2 Size { get; private set; }
        public HoloPalette Palette { get; private set; }

        public float HalfWidth => Size.x * 0.5f;
        public float HalfHeight => Size.y * 0.5f;
        public float Padding = 0.035f;

        readonly List<TMP_Text> m_Texts = new List<TMP_Text>();
        public IReadOnlyList<TMP_Text> Texts => m_Texts;

        internal void Init(Material mat, Vector2 size, HoloPalette palette)
        {
            GlassMaterial = mat;
            Size = size;
            Palette = palette;
        }

        /// <summary>Top-left heading, returns the y baseline just below it for stacking.</summary>
        public TextMeshPro Title(string text, float size = 0.038f)
        {
            var t = HoloFactory.Label(transform, text,
                new Vector3(-HalfWidth + Padding, HalfHeight - Padding, -0.002f),
                size, Palette.Edge, TextAlignmentOptions.TopLeft,
                new Vector2(Size.x - Padding * 2f, size * 2f));
            m_Texts.Add(t);
            return t;
        }

        /// <summary>Free-positioned text. <paramref name="pos"/> is metres from the panel centre.</summary>
        public TextMeshPro Text(string text, Vector2 pos, float size = 0.026f, Color? color = null,
                                TextAlignmentOptions align = TextAlignmentOptions.TopLeft, float width = 0f)
        {
            var t = HoloFactory.Label(transform, text, new Vector3(pos.x, pos.y, -0.002f),
                size, color ?? new Color(0.85f, 0.95f, 1f, 1f), align,
                new Vector2(width > 0f ? width : Size.x - Padding * 2f, size * 6f));
            m_Texts.Add(t);
            return t;
        }

        /// <summary>Thin glowing rule across the panel.</summary>
        public LineRenderer Divider(float y, float inset = 0f)
        {
            float x = HalfWidth - Padding - inset;
            var lr = HoloFactory.Line(transform, "Divider", Palette.Edge, 0.0022f, 0.9f, 0.4f);
            lr.positionCount = 2;
            lr.SetPosition(0, new Vector3(-x, y, -0.002f));
            lr.SetPosition(1, new Vector3(x, y, -0.002f));
            return lr;
        }

        /// <summary>Small nested panel — list rows, tiles, chips, buttons.</summary>
        public HoloPanel Chip(string name, Vector2 pos, Vector2 size, float fillAlpha = 0.30f,
                              HoloPalette? palette = null)
        {
            var p = HoloFactory.Panel(transform, name, new Vector3(pos.x, pos.y, -0.004f), size,
                palette ?? Palette, 0.28f, fillAlpha);
            p.Padding = 0.018f;
            return p;
        }

        /// <summary>Horizontal progress/level bar. Returns the fill so it can be animated.</summary>
        public Transform Bar(Vector2 pos, float width, float height, float value01, Color? color = null)
        {
            var track = HoloFactory.Panel(transform, "BarTrack", new Vector3(pos.x, pos.y, -0.004f),
                new Vector2(width, height), Palette, 0.5f, 0.12f);

            var c = color ?? Palette.Accent;
            var fillPalette = new HoloPalette(c, c * 0.4f, c, c);
            var fill = HoloFactory.Panel(track.transform, "BarFill",
                new Vector3(-width * 0.5f, 0f, -0.002f), new Vector2(width, height), fillPalette, 0.5f, 0.85f);

            // Pivot the fill from its left edge so scaling x reads as "filling up".
            fill.transform.localPosition = new Vector3(-width * 0.5f, 0f, -0.002f);
            var glass = fill.transform.GetChild(0);
            glass.localPosition = new Vector3(width * 0.5f, 0f, 0f);
            fill.transform.localScale = new Vector3(Mathf.Clamp01(value01), 1f, 1f);
            return fill.transform;
        }

        /// <summary>Polyline chart from normalised 0..1 samples.</summary>
        public LineRenderer Sparkline(Vector2 pos, float width, float height, float[] values, Color? color = null)
        {
            var lr = HoloFactory.Line(transform, "Sparkline", color ?? Palette.Accent, 0.004f, 1.8f, 2.5f);
            lr.positionCount = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                float t = values.Length > 1 ? i / (float)(values.Length - 1) : 0f;
                lr.SetPosition(i, new Vector3(
                    pos.x - width * 0.5f + t * width,
                    pos.y - height * 0.5f + Mathf.Clamp01(values[i]) * height,
                    -0.004f));
            }
            return lr;
        }

        /// <summary>Rectangular outline, used for selection/focus states.</summary>
        public LineRenderer Outline(Vector2 pos, Vector2 size, Color? color = null, float width = 0.003f)
        {
            var lr = HoloFactory.Line(transform, "Outline", color ?? Palette.Accent, width, 2.2f, 3f);
            float hx = size.x * 0.5f, hy = size.y * 0.5f;
            lr.loop = true;
            lr.positionCount = 4;
            lr.SetPosition(0, new Vector3(pos.x - hx, pos.y - hy, -0.006f));
            lr.SetPosition(1, new Vector3(pos.x + hx, pos.y - hy, -0.006f));
            lr.SetPosition(2, new Vector3(pos.x + hx, pos.y + hy, -0.006f));
            lr.SetPosition(3, new Vector3(pos.x - hx, pos.y + hy, -0.006f));
            return lr;
        }

        /// <summary>Convenience for list-style content: evenly spaced rows from the top.</summary>
        public float RowY(int index, float rowHeight, float topOffset = 0.075f)
        {
            return HalfHeight - topOffset - rowHeight * (index + 0.5f);
        }
    }
}
