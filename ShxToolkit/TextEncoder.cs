// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;

namespace ShxToolkit
{
    /// <summary>Turns DBText contents into glyph codes, the way AutoCAD picks them.</summary>
    internal static class TextEncoder
    {
        public const int Question = 0x3F;

        // %%d, %%p, %%c in a shapes font: the first of these codes the font has: 256-258; in version-1.0 fonts
        // then the DOS code page 437 codes (diameter: phi) and 127-129.
        private static readonly Dictionary<int, int[]> ShapesSymbolCodes = new Dictionary<int, int[]>
        {
            { 0xB0, new[] { 256, 0xF8, 127 } },   // degree
            { 0xB1, new[] { 257, 0xF1, 128 } },   // plus/minus
            { 0x2205, new[] { 258, 0xED, 129 } }, // diameter
        };

        // A character a shapes font lacks in the drawing's code page is looked up in these Windows code pages too.
        private static readonly int[] AnsiCodePages = { 1250, 1251, 1252, 1253, 1254, 1255, 1256, 1257, 1258, 874 };

        /// <summary>A line %%u, %%o or %%k draws: over the codes from <see cref="First"/> to <see cref="End"/>
        /// (exclusive); one the text does not switch off runs to its end.</summary>
        internal readonly struct LineRun
        {
            public LineRun(TextLineKind kind, int first, int end)
            {
                Kind = kind;
                First = first;
                End = end;
            }

            public TextLineKind Kind { get; }
            public int First { get; }
            public int End { get; }
        }

        public static List<GlyphCode> Encode(string text, TextStyle style) => Encode(text, style, null);

        /// <summary>The glyph codes; <paramref name="lines"/>, when given, receives the lines of %%u, %%o, %%k.</summary>
        public static List<GlyphCode> Encode(string text, TextStyle style, List<LineRun>? lines)
        {
            if (text == null) throw new System.ArgumentNullException(nameof(text));
            var codes = new List<GlyphCode>();
            var started = new Dictionary<TextLineKind, int>();
            int i = 0, n = text.Length;
            while (i < n)
            {
                if (text[i] == '%' && i + 2 < n && text[i + 1] == '%')
                {
                    char c = char.ToLowerInvariant(text[i + 2]);
                    int symbol = c == 'd' ? 0xB0 : c == 'p' ? 0xB1 : c == 'c' ? 0x2205 : c == '%' ? '%' : -1;
                    if (symbol >= 0)
                    {
                        codes.Add(ForChar(symbol, style));
                        i += 3;
                        continue;
                    }
                    if (c == 'u' || c == 'o' || c == 'k')
                    {
                        TextLineKind kind = c == 'u' ? TextLineKind.Underline : c == 'o' ? TextLineKind.Overline : TextLineKind.StrikeThrough;
                        if (started.TryGetValue(kind, out int first))
                        {
                            lines?.Add(new LineRun(kind, first, codes.Count));
                            started.Remove(kind);
                        }
                        else
                        {
                            started[kind] = codes.Count;
                        }
                        i += 3;
                        continue;
                    }
                    if (IsDigits(text, i + 2, 3))
                    {
                        codes.Add(new GlyphCode(style.Font, int.Parse(text.Substring(i + 2, 3))));
                        i += 5;
                        continue;
                    }
                }
                if (text[i] == '\\' && i + 2 < n && (text[i + 1] == 'U' || text[i + 1] == 'u') && text[i + 2] == '+'
                    && IsHex(text, i + 3, 4))
                {
                    codes.Add(ForChar(Hex(text, i + 3), style));
                    i += 7;
                    continue;
                }
                if (text[i] == '\\' && i + 2 < n && (text[i + 1] == 'M' || text[i + 1] == 'm') && text[i + 2] == '+'
                    && IsDigits(text, i + 3, 1) && IsHex(text, i + 4, 4))
                {
                    codes.Add(ForMultiByte(text[i + 3] - '0', Hex(text, i + 4), style));
                    i += 8;
                    continue;
                }
                if (char.IsHighSurrogate(text[i]) && i + 1 < n && char.IsLowSurrogate(text[i + 1]))
                {
                    codes.Add(ForChar(char.ConvertToUtf32(text[i], text[i + 1]), style));
                    i += 2;
                    continue;
                }
                codes.Add(ForChar(text[i], style));
                i += 1;
            }
            if (lines != null)
            {
                foreach (TextLineKind kind in new[] { TextLineKind.Underline, TextLineKind.Overline, TextLineKind.StrikeThrough })
                {
                    if (started.TryGetValue(kind, out int first)) lines.Add(new LineRun(kind, first, codes.Count));
                }
            }
            return codes;
        }

        /// <summary>The font and code for one character (a Unicode code point).</summary>
        private static GlyphCode ForChar(int codePoint, TextStyle style)
        {
            ShxFont main = style.Font;
            ShxFont? big = style.BigFont;
            if (big != null)
            {
                byte[]? raw = DrawingBytes(codePoint, style);
                if (raw != null && raw.Length == 2 && big.IsLeadByte(raw[0]))
                {
                    return new GlyphCode(big, (raw[1] << 8) | raw[0]); // the big font's code: bytes swapped
                }
                // A unifont style takes a character below 0x80 from the big font when the big font has it.
                if (main.Kind == ShxFontKind.Unifont && raw != null && raw.Length == 1 && raw[0] < 0x80
                    && big.Lookup(raw[0]) != null)
                {
                    return new GlyphCode(big, raw[0]);
                }
            }
            if (main.Kind == ShxFontKind.Unifont)
            {
                return codePoint <= 0xFFFF ? new GlyphCode(main, codePoint) : new GlyphCode(main, Question, codePoint);
            }
            if (ShapesSymbolCodes.TryGetValue(codePoint, out int[]? candidates))
            {
                int count = main.Version == "1.0" ? candidates.Length : 1;
                for (int k = 0; k < count; k++)
                {
                    if (main.Lookup(candidates[k]) != null) return new GlyphCode(main, candidates[k]);
                }
            }
            byte[]? bytes = DrawingBytes(codePoint, style);
            bool single = bytes != null && bytes.Length == 1;
            if (single)
            {
                if (main.Lookup(bytes![0]) != null) return new GlyphCode(main, bytes[0]);
                // a code the shapes font lacks comes from the big font when that has it and the code is a
                // single-byte code of a double-byte code page (below 0x80, or 0xA1-0xDF)
                if (big != null && (bytes[0] < 0x80 || (bytes[0] >= 0xA1 && bytes[0] <= 0xDF)) && big.Lookup(bytes[0]) != null)
                {
                    return new GlyphCode(big, bytes[0]);
                }
            }
            // then the other Windows code pages: the first code the shapes font has
            foreach (int page in AnsiCodePages)
            {
                if (page == style.CodePage) continue;
                byte[]? other = WindowsCodePage.Get(page).Encode(codePoint);
                if (other != null && other.Length == 1 && main.Lookup(other[0]) != null) return new GlyphCode(main, other[0]);
            }
            return single ? new GlyphCode(main, bytes![0]) : new GlyphCode(main, Question, codePoint); // missing: drawn as "?"
        }

        /// <summary>
        /// The character's bytes in the drawing's code page. A C1 control character (U+0080-U+009F) stands for
        /// the byte of the same value, even where the code page has another character there.
        /// </summary>
        private static byte[]? DrawingBytes(int codePoint, TextStyle style) =>
            codePoint >= 0x80 && codePoint <= 0x9F ? new[] { (byte)codePoint } : style.Table.Encode(codePoint);

        /// <summary>
        /// \M+nXXXX: when the two bytes are one character in code page n (1 = 932, 2 = 950, 3 = 949,
        /// 4 = 1361, 5 = 936; any other n: the drawing's code page), the text holds that character.
        /// A user-defined (private-use) character is drawn as "?". Otherwise the raw code goes to the big font.
        /// </summary>
        private static GlyphCode ForMultiByte(int n, int value, TextStyle style)
        {
            int lead = value >> 8, trail = value & 0xFF;
            int number;
            switch (n)
            {
                case 1: number = 932; break;
                case 2: number = 950; break;
                case 3: number = 949; break;
                case 4: number = 1361; break;
                case 5: number = 936; break;
                default: number = style.CodePage; break;
            }
            int? codePoint = WindowsCodePage.Get(number).DecodePair((byte)lead, (byte)trail);
            if (codePoint >= 0xE000 && codePoint <= 0xF8FF) return new GlyphCode(style.Font, Question, codePoint.Value);
            if (codePoint != null) return ForChar(codePoint.Value, style);
            if (style.BigFont != null) return new GlyphCode(style.BigFont, (trail << 8) | lead);
            return new GlyphCode(style.Font, Question, value);
        }

        private static bool IsDigits(string text, int start, int count)
        {
            if (start + count > text.Length) return false;
            for (int k = start; k < start + count; k++)
            {
                if (text[k] < '0' || text[k] > '9') return false;
            }
            return true;
        }

        private static bool IsHex(string text, int start, int count)
        {
            if (start + count > text.Length) return false;
            for (int k = start; k < start + count; k++)
            {
                char c = text[k];
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f') && !(c >= 'A' && c <= 'F')) return false;
            }
            return true;
        }

        private static int Hex(string text, int start) =>
            int.Parse(text.Substring(start, 4), System.Globalization.NumberStyles.HexNumber,
                      System.Globalization.CultureInfo.InvariantCulture);
    }
}
