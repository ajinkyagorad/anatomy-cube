using System.Text;
using TMPro;

namespace Anatomy
{
    /// <summary>
    /// LiberationSans SDF has no superscript or subscript digits, no arrows and no maths signs, and TMP draws a box for each
    /// (NADP⁺ came out as "NADP□" in 0.2.54's callouts). Every label made by the factories passes through this: those
    /// characters become rich-text sup/sub of glyphs the font has, or a plain ASCII spelling. Runs only when a text changes.
    /// </summary>
    public sealed class TextGlyphs : ITextPreprocessor
    {
        public static readonly TextGlyphs Instance = new TextGlyphs();
        readonly StringBuilder m_Sb = new StringBuilder(256);

        public string PreprocessText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            bool any = false;
            foreach (char c in text) if (c > 0x2000) { any = true; break; }
            if (!any) return text;
            var b = m_Sb; b.Clear();
            foreach (char c in text) Map(b, c);
            return b.ToString();
        }

        /// <summary>One character as the font can draw it (rich-text sup/sub, or an ASCII spelling).</summary>
        static void Map(StringBuilder b, char c)
        {
            switch (c)
            {
                case '⁰': Sup(b, "0"); break; case '⁴': Sup(b, "4"); break; case '⁵': Sup(b, "5"); break; case '⁶': Sup(b, "6"); break;
                case '⁷': Sup(b, "7"); break; case '⁸': Sup(b, "8"); break; case '⁹': Sup(b, "9"); break;
                case '⁺': Sup(b, "+"); break; case '⁻': Sup(b, "-"); break;
                case '₀': Sub(b, "0"); break; case '₁': Sub(b, "1"); break; case '₂': Sub(b, "2"); break; case '₃': Sub(b, "3"); break;
                case '₄': Sub(b, "4"); break; case '₅': Sub(b, "5"); break; case '₆': Sub(b, "6"); break; case '₇': Sub(b, "7"); break;
                case '₈': Sub(b, "8"); break; case '₉': Sub(b, "9"); break; case '₊': Sub(b, "+"); break; case '₋': Sub(b, "-"); break;
                case '→': b.Append("->"); break; case '←': b.Append("<-"); break; case '⇌': b.Append("<=>"); break; case '↔': b.Append("<->"); break;
                case '−': b.Append('-'); break; case '≈': b.Append('~'); break; case '≤': b.Append("<="); break; case '≥': b.Append(">="); break;
                case '√': b.Append("sqrt "); break; case '⚠': b.Append('!'); break;
                case '✅': case '️': break;
                default: b.Append(c); break;
            }
        }

        /// <summary>For text given to TMP as a StringBuilder (SetText(StringBuilder) does not run the preprocessor): dst becomes
        /// src with the same mapping, no string made. False (dst untouched) when src needs none.</summary>
        public static bool MapInto(StringBuilder src, StringBuilder dst)
        {
            bool any = false;
            for (int i = 0; i < src.Length; i++) if (src[i] > 0x2000) { any = true; break; }
            if (!any) return false;
            dst.Clear(); for (int i = 0; i < src.Length; i++) Map(dst, src[i]);
            return true;
        }

        static void Sup(StringBuilder b, string s) => b.Append("<sup>").Append(s).Append("</sup>");
        static void Sub(StringBuilder b, string s) => b.Append("<sub>").Append(s).Append("</sub>");
    }
}
