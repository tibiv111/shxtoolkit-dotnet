// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ShxToolkit.Cli
{
    /// <summary>
    /// Console tool: glyph and text extents of an .shx file, the way AutoCAD 2026 measures them.
    /// </summary>
    public static class Program
    {
        public const string Usage =
            "usage: ShxToolkit.Cli FONT [--bigfont FILE] [--glyph G]... [--points]\n" +
            "                   [--text T] [--height H] [--width-factor W] [--oblique DEG] [--rotation DEG]\n" +
            "                   [--backward] [--upside-down] [--code-page N]\n" +
            "\n" +
            "  FONT             .shx file (the main font)\n" +
            "  --bigfont FILE   big font, as in a text style\n" +
            "  --glyph G        a glyph code in the main font (U+0041, 0x41, 65), or a single character,\n" +
            "                   encoded as in a text (it may go to the big font); repeatable.\n" +
            "                   Digits are codes: use U+0035 for the character 5\n" +
            "  --points         with --glyph: list the drawn lines, arcs and pen-down points\n" +
            "  --text T         text to measure (%%d, \\U+xxxx, \\M+nxxxx and so on are understood)\n" +
            "  --height H       text height (default 1)\n" +
            "  --width-factor W width factor (default 1)\n" +
            "  --oblique DEG    oblique angle in degrees\n" +
            "  --rotation DEG   rotation in degrees\n" +
            "  --code-page N    the Windows code page AutoCAD runs with: 1252 (default), 932, cp932, ANSI_932, ...\n" +
            "\n" +
            "examples:\n" +
            "  ShxToolkit.Cli txt.shx --glyph A --glyph 0x42 --points\n" +
            "  ShxToolkit.Cli txt.shx --text ABC --height 2.5 --width-factor 0.8 --rotation 30\n" +
            "  ShxToolkit.Cli txt.shx --bigfont bigfont.shx --code-page 932 --text \"\\M+18A9F\"\n";

        public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

        /// <summary>Runs the tool. Returns 0 on success, 1 when a font cannot be read, 2 on a usage error.</summary>
        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            Options options;
            try
            {
                options = Options.Parse(args);
            }
            catch (UsageException e)
            {
                if (e.Message.Length > 0) error.WriteLine($"error: {e.Message}");
                error.Write(Usage);
                return e.Message.Length > 0 ? 2 : 0;
            }

            ShxFont font;
            ShxFont? big;
            try
            {
                font = ShxFont.Load(options.File);
                big = options.BigFont != null ? ShxFont.Load(options.BigFont) : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ShxFormatException
                                      || e is ArgumentException || e is NotSupportedException)
            {
                error.WriteLine($"error: {e.Message}");
                return 1;
            }

            try
            {
                var style = new TextStyle(font, big, options.Height, options.WidthFactor, options.Oblique,
                                          options.Backward, options.UpsideDown, options.CodePage);
                Report(font, style, options, output);
                return 0;
            }
            catch (Exception e) when (e is UsageException || e is NotSupportedException)
            {
                error.WriteLine($"error: {e.Message}");
                return 2;
            }
        }

        private static void Report(ShxFont font, TextStyle style, Options options, TextWriter output)
        {
            FontInfo info = font.Info;
            output.WriteLine($"file:        {options.File}");
            output.WriteLine($"type:        {KindName(font.Kind)} {font.Version}");
            output.WriteLine($"name:        {(info.Name.Length > 0 ? Printable(info.Name) : "(none)")}");
            output.WriteLine($"glyphs:      {font.Glyphs.Count}");
            output.WriteLine($"font info:   above {info.Above}, below {info.Below}, modes {info.Modes}; " +
                             $"one text height = {Num(font.ReferenceHeight)} font units");
            foreach (string p in font.Problems) output.WriteLine($"problem:     {p}");

            foreach (string text in options.Glyphs)
            {
                GlyphCode gc = GlyphArgument(text, style);
                ShxFont owner = gc.Font;
                GlyphOutline? g = owner.GetOutline(gc.Code, ReferenceEquals(owner, font) ? null : font);
                string which = ReferenceEquals(owner, font) ? "" : " in the big font";
                output.WriteLine();
                if (!Number(text).HasValue && text != "?" && gc.Code == '?' && ReferenceEquals(owner, font))
                {
                    output.WriteLine($"glyph {Printable(text)}: not a character of code page {style.CodePage} (drawn as '?')");
                    continue;
                }
                if (g == null)
                {
                    output.WriteLine($"glyph {Printable(text)}: not in this font{which}");
                    continue;
                }
                output.WriteLine($"glyph {Printable(text)} (code {gc.Code}, shown as {owner.DisplayCode(gc.Code):X}){which}, font units:");
                output.WriteLine($"  extents:   {BoxText(g.Extents())}   (AutoCAD's box)");
                output.WriteLine($"  ink:       {BoxText(g.InkBox())}");
                output.WriteLine($"  end:       ({Num(g.End.X)}, {Num(g.End.Y)})   (where the next glyph starts)");
                foreach (string p in g.Problems) output.WriteLine($"  problem:   {p}");
                if (!options.Points) continue;
                foreach (Segment s in g.Segments)
                {
                    if (s is LineSegment l)
                    {
                        output.WriteLine($"    line ({Num(l.X0)}, {Num(l.Y0)}) -> ({Num(l.X1)}, {Num(l.Y1)})");
                    }
                    else
                    {
                        var a = (ArcSegment)s;
                        output.WriteLine($"    arc  centre ({Num(a.CenterX)}, {Num(a.CenterY)}) r {Num(a.Radius)}" +
                                         (a.Clockwise ? " clockwise" : ""));
                    }
                }
                foreach (XY d in g.Dots) output.WriteLine($"    dot  ({Num(d.X)}, {Num(d.Y)})");
            }

            if (options.Text != null)
            {
                TextMeasure m = style.Measure(options.Text);
                output.WriteLine();
                output.WriteLine($"text '{Printable(options.Text)}': height {Num(options.Height)}, width factor " +
                                 $"{Num(options.WidthFactor)}, oblique {Num(options.Oblique)}, rotation {Num(options.Rotation)}");
                output.WriteLine($"  extents:   {BoxText(m.Extents(options.Rotation))}   (AutoCAD's GeometricExtents)");
                output.WriteLine($"  ink:       {BoxText(m.InkBox(options.Rotation))}");
                output.WriteLine($"  line box:  {BoxText(m.LineBox(options.Rotation))}");
                output.WriteLine($"  advance:   {Num(m.Advance)}");
                if (m.Missing.Count > 0)
                {
                    var codes = new List<string>();
                    foreach (GlyphCode c in m.Missing) codes.Add($"0x{c.Font.DisplayCode(c.Code):X}");
                    output.WriteLine($"  missing:   {string.Join(", ", codes)} (drawn as '?')");
                }
            }
        }

        /// <summary>The font and code a --glyph argument names: a number in the main font, or one character
        /// encoded as in a text (it may go to the big font).</summary>
        private static GlyphCode GlyphArgument(string text, TextStyle style)
        {
            int? value = Number(text);
            if (value.HasValue)
            {
                int code = value.Value;
                if (style.Font.Kind == ShxFontKind.BigFont && code > 0xFF) code = ((code & 0xFF) << 8) | (code >> 8);
                return new GlyphCode(style.Font, code);
            }
            bool oneChar = text.Length == 1 || (text.Length == 2 && char.IsSurrogatePair(text[0], text[1]));
            if (oneChar) return style.Encode(text)[0];
            throw new UsageException($"--glyph '{Printable(text)}': use U+0041, 0x41, 65 or a single character");
        }

        /// <summary>U+0041, 0x41 or 65 as a 16-bit code; null otherwise.</summary>
        private static int? Number(string text)
        {
            string t = text.Trim();
            int value;
            if (t.StartsWith("U+", StringComparison.OrdinalIgnoreCase) || t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(t.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
                {
                    return null;
                }
            }
            else if (t.Length > 0 && IsAsciiDigits(t))
            {
                if (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value)) return null;
            }
            else
            {
                return null;
            }
            return value >= 0 && value <= 0xFFFF ? value : (int?)null;
        }

        private static bool IsAsciiDigits(string s)
        {
            foreach (char c in s)
            {
                if (c < '0' || c > '9') return false;
            }
            return true;
        }

        private static string KindName(ShxFontKind kind) =>
            kind == ShxFontKind.Shapes ? "shapes" : kind == ShxFontKind.Unifont ? "unifont" : "bigfont";

        private static string Num(double v) => v.ToString("G6", CultureInfo.InvariantCulture).Replace("E", "e");

        private static string BoxText(Box? box)
        {
            if (box == null) return "none (draws nothing)";
            Box b = box.Value;
            return $"x {Num(b.MinX)} .. {Num(b.MaxX)}, y {Num(b.MinY)} .. {Num(b.MaxY)}  " +
                   $"(width {Num(b.Width)}, height {Num(b.Height)})";
        }

        /// <summary>The text with characters outside printable ASCII written as \U+xxxx.</summary>
        private static string Printable(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in text)
            {
                if (c >= 0x20 && c < 0x7F) sb.Append(c);
                else sb.Append("\\U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private sealed class UsageException : Exception
        {
            public UsageException(string message) : base(message) { }
        }

        private sealed class Options
        {
            public string File = "";
            public string? BigFont;
            public readonly List<string> Glyphs = new List<string>();
            public bool Points;
            public string? Text;
            public double Height = 1.0;
            public double WidthFactor = 1.0;
            public double Oblique;
            public double Rotation;
            public bool Backward;
            public bool UpsideDown;
            public int CodePage = 1252;

            public static Options Parse(string[] args)
            {
                var o = new Options();
                string? file = null;
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    string Value()
                    {
                        if (i + 1 >= args.Length) throw new UsageException($"{a} needs a value");
                        return args[++i];
                    }
                    switch (a)
                    {
                        case "-h":
                        case "--help": throw new UsageException("");
                        case "--bigfont": o.BigFont = Value(); break;
                        case "--glyph": o.Glyphs.Add(Value()); break;
                        case "--points": o.Points = true; break;
                        case "--text": o.Text = Value(); break;
                        case "--height": o.Height = Double(a, Value()); break;
                        case "--width-factor": o.WidthFactor = Double(a, Value()); break;
                        case "--oblique": o.Oblique = Double(a, Value()); break;
                        case "--rotation": o.Rotation = Double(a, Value()); break;
                        case "--backward": o.Backward = true; break;
                        case "--upside-down": o.UpsideDown = true; break;
                        case "--code-page": o.CodePage = CodePageNumber(Value()); break;
                        default:
                            if (a.StartsWith("--", StringComparison.Ordinal)) throw new UsageException($"unknown option {a}");
                            if (file != null) throw new UsageException($"unexpected argument '{Printable(a)}'");
                            file = a;
                            break;
                    }
                }
                o.File = file ?? throw new UsageException("no font file given");
                return o;
            }

            private static double Double(string option, string text)
            {
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    && !double.IsNaN(v) && !double.IsInfinity(v))
                {
                    return v;
                }
                throw new UsageException($"{option}: '{Printable(text)}' is not a number");
            }

            private static int CodePageNumber(string text)
            {
                try
                {
                    return CodePages.Parse(text);
                }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
                {
                    throw new UsageException($"--code-page: {e.Message}");
                }
            }
        }
    }
}
