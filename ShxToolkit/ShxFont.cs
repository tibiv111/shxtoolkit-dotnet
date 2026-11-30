// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace ShxToolkit
{
    /// <summary>The kinds of .shx file, named after the word in their header line.</summary>
    public enum ShxFontKind
    {
        /// <summary>"AutoCAD-86 shapes": shape fonts and shape files, one-byte codes.</summary>
        Shapes,

        /// <summary>"AutoCAD-86 unifont": Unicode fonts with 16-bit codes.</summary>
        Unifont,

        /// <summary>"AutoCAD-86 bigfont": double-byte fonts, including extended big fonts.</summary>
        BigFont,
    }

    /// <summary>The data is not an .shx file.</summary>
    public sealed class ShxFormatException : FormatException
    {
        /// <summary>Creates the exception.</summary>
        public ShxFormatException(string message) : base(message) { }
    }

    /// <summary>A range of lead bytes that start a double-byte character in a big font.</summary>
    public readonly struct LeadByteRange
    {
        /// <summary>Creates a range.</summary>
        public LeadByteRange(int first, int last)
        {
            First = first;
            Last = last;
        }

        /// <summary>First lead byte of the range.</summary>
        public int First { get; }

        /// <summary>Last lead byte of the range (inclusive).</summary>
        public int Last { get; }

        /// <summary>Whether the byte lies in the range.</summary>
        public bool Contains(int value) => First <= value && value <= Last;

        /// <inheritdoc />
        public override string ToString() => $"0x{First:X2}..0x{Last:X2}";
    }

    /// <summary>One shape record: a name and the shape's specification bytes.</summary>
    public sealed class Glyph
    {
        private readonly byte[] spec;

        internal Glyph(int code, string name, byte[] spec, int dataOffset, int recordLength)
        {
            Code = code;
            Name = name;
            this.spec = spec;
            Spec = Array.AsReadOnly(spec);
            DataOffset = dataOffset;
            RecordLength = recordLength;
        }

        /// <summary>
        /// The glyph's code. Shapes fonts and unifonts: the shape number. Big fonts: the two stored code bytes
        /// read first byte high, which for a double-byte character is its code with the bytes swapped
        /// (see <see cref="ShxFont.DisplayCode"/>).
        /// </summary>
        public int Code { get; }

        /// <summary>The shape's name (Latin-1).</summary>
        public string Name { get; }

        /// <summary>The specification bytes, as stored, bounded by the record length.</summary>
        public IReadOnlyList<byte> Spec { get; }

        /// <summary>File offset of the first specification byte.</summary>
        public int DataOffset { get; }

        /// <summary>The stored record length (name, its NUL and the specification).</summary>
        public int RecordLength { get; }

        internal byte[] SpecBytes => spec;
    }

    /// <summary>The font-information record (code 0) of a font.</summary>
    public sealed class FontInfo
    {
        internal FontInfo(bool present, string name, int above, int below, int modes,
                          double nominalWidth, double nominalHeight, bool extended)
        {
            Present = present;
            Name = name;
            Above = above;
            Below = below;
            Modes = modes;
            NominalWidth = nominalWidth;
            NominalHeight = nominalHeight;
            Extended = extended;
        }

        internal static FontInfo Missing { get; } =
            new FontInfo(false, "", 0, 0, 0, ShxFont.DefaultNominalSize, ShxFont.DefaultNominalSize, false);

        /// <summary>Whether the font has a font-information record.</summary>
        public bool Present { get; }

        /// <summary>The font's name (the record's name).</summary>
        public string Name { get; }

        /// <summary>Font units above the baseline (the height of a capital letter).</summary>
        public int Above { get; }

        /// <summary>Font units below the baseline.</summary>
        public int Below { get; }

        /// <summary>Modes byte: 0 horizontal, 2 horizontal and vertical.</summary>
        public int Modes { get; }

        /// <summary>
        /// Width that an extended subshape's own width is relative to: the extended record's width field,
        /// otherwise the same as <see cref="NominalHeight"/>.
        /// </summary>
        public double NominalWidth { get; }

        /// <summary>
        /// Height that an extended subshape's own height is relative to: <see cref="Above"/>; the second byte
        /// when the record starts with 0; the height field of an extended big font; 16 without a record.
        /// </summary>
        public double NominalHeight { get; }

        /// <summary>Whether this is the 5-byte record of an extended big font (height, 0, modes, width, 0).</summary>
        public bool Extended { get; }
    }

    /// <summary>
    /// An .shx font: shapes (versions 1.0 and 1.1), unifont, big font or extended big font.
    /// Malformed data never throws once the signature is found; problems are listed in <see cref="Problems"/>.
    /// Instances are immutable and safe to share between threads.
    /// </summary>
    public sealed class ShxFont
    {
        /// <summary>Nominal width and height of a font without a font-information record.</summary>
        public const double DefaultNominalSize = 16.0;

        private readonly List<Entry> entries = new List<Entry>();
        private readonly Dictionary<int, Glyph?> firstByCode = new Dictionary<int, Glyph?>();
        private readonly List<Glyph> listed = new List<Glyph>();
        private readonly List<LeadByteRange> ranges = new List<LeadByteRange>();
        private readonly List<string> problems = new List<string>();
        private readonly HashSet<string> problemSet = new HashSet<string>();
        private readonly ConcurrentDictionary<int, GlyphOutline?> outlines = new ConcurrentDictionary<int, GlyphOutline?>();

        // Outlines drawn with a main font (big fonts), per main font. Weak keys: the main font can be collected.
        private readonly ConditionalWeakTable<ShxFont, ConcurrentDictionary<int, GlyphOutline?>> outlinesWithMain =
            new ConditionalWeakTable<ShxFont, ConcurrentDictionary<int, GlyphOutline?>>();
        private readonly byte[] data; // only while loading

        /// <summary>Reads a font from its file contents.</summary>
        /// <exception cref="ShxFormatException">The data has no .shx signature.</exception>
        public ShxFont(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            Kind = DetectKind(data)
                ?? throw new ShxFormatException("not an SHX file (no 'AutoCAD-86 shapes/unifont/bigfont' signature)");
            this.data = data;
            Version = ReadVersion(data);
            switch (Kind)
            {
                case ShxFontKind.Shapes: ParseShapes(); break;
                case ShxFontKind.Unifont: ParseUnifont(); break;
                default: ParseBigFont(); break;
            }
            BuildGlyphs();
            Info = Kind != ShxFontKind.Shapes || FirstNumber == 0 ? ReadFontInfo() : FontInfo.Missing;
            ReferenceHeight = ComputeReferenceHeight();
            this.data = Array.Empty<byte>();
            // read-only views: a font is shared between threads and callers
            Problems = problems.AsReadOnly();
            Ranges = ranges.AsReadOnly();
            Glyphs = listed.AsReadOnly();
        }

        /// <summary>Reads a font file.</summary>
        public static ShxFont Load(string path) => new ShxFont(File.ReadAllBytes(path));

        /// <summary>The kind named by the header line, or null when the data is not an .shx file.
        /// The comparison ignores letter case.</summary>
        public static ShxFontKind? DetectKind(byte[] data)
        {
            if (data == null || data.Length < 11 || !AsciiEqualsIgnoreCase(data, 0, "autocad-86 ")) return null;
            if (data.Length >= 17 && AsciiEqualsIgnoreCase(data, 11, "shapes")) return ShxFontKind.Shapes;
            if (data.Length >= 18)
            {
                if (AsciiEqualsIgnoreCase(data, 11, "unifont")) return ShxFontKind.Unifont;
                if (AsciiEqualsIgnoreCase(data, 11, "bigfont")) return ShxFontKind.BigFont;
            }
            return null;
        }

        /// <summary>The kind of font.</summary>
        public ShxFontKind Kind { get; }

        /// <summary>The version text of the header line, e.g. "1.0" in "AutoCAD-86 shapes 1.0".</summary>
        public string Version { get; }

        /// <summary>The font-information record.</summary>
        public FontInfo Info { get; }

        /// <summary>Problems found while reading (malformed or truncated data).</summary>
        public IReadOnlyList<string> Problems { get; }

        /// <summary>Shapes fonts: the first shape number of the header.</summary>
        public int FirstNumber { get; private set; }

        /// <summary>Shapes fonts: the last shape number of the header.</summary>
        public int LastNumber { get; private set; }

        /// <summary>The record count of the header (unifonts: including the font-information record).</summary>
        public long DeclaredCount { get; private set; }

        /// <summary>Big fonts: the lead-byte ranges of double-byte characters.</summary>
        public IReadOnlyList<LeadByteRange> Ranges { get; }

        /// <summary>All glyphs in file order, without the font-information record and unreadable records.
        /// A code that appears twice is listed twice; <see cref="Lookup"/> finds the first.</summary>
        public IReadOnlyList<Glyph> Glyphs { get; }

        /// <summary>
        /// Font units that make up one unit of text height: <see cref="FontInfo.Above"/>; the height field
        /// of an extended big font; 8 for a big font whose record starts with 0; 1 without font information.
        /// </summary>
        public double ReferenceHeight { get; }

        /// <summary>The glyph for a code (the first record with that code), or null when the font has none
        /// or that record is unreadable.</summary>
        public Glyph? Lookup(int code) => firstByCode.TryGetValue(code & 0xFFFF, out Glyph? g) ? g : null;

        /// <summary>The code in its usual written form: big fonts swap two-byte codes back to lead byte first.</summary>
        public int DisplayCode(int code)
        {
            if (Kind == ShxFontKind.BigFont && code > 0xFF) return ((code & 0xFF) << 8) | (code >> 8);
            return code;
        }

        /// <summary>
        /// What the glyph for a code draws, or null when the font has no such glyph. For a big font, pass the
        /// text style's main font: subshapes the big font lacks are taken from it, at the main font's size.
        /// Outlines are cached; the cache does not keep main fonts alive.
        /// </summary>
        public GlyphOutline? GetOutline(int code, ShxFont? mainFont = null)
        {
            if (ReferenceEquals(mainFont, this)) mainFont = null;
            ConcurrentDictionary<int, GlyphOutline?> cache = mainFont == null
                ? outlines
                : outlinesWithMain.GetValue(mainFont, _ => new ConcurrentDictionary<int, GlyphOutline?>());
            return cache.GetOrAdd(code & 0xFFFF, c =>
            {
                Glyph? glyph = Lookup(c);
                return glyph == null ? null : GlyphOutline.Create(this, glyph, mainFont);
            });
        }

        /// <summary>What a glyph of this font draws (see <see cref="GetOutline(int, ShxFont?)"/>).</summary>
        public GlyphOutline GetOutline(Glyph glyph, ShxFont? mainFont = null)
        {
            if (glyph == null) throw new ArgumentNullException(nameof(glyph));
            return GlyphOutline.Create(this, glyph, ReferenceEquals(mainFont, this) ? null : mainFont);
        }

        internal bool IsLeadByte(int value)
        {
            foreach (LeadByteRange r in ranges)
            {
                if (r.Contains(value)) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ reading helpers
        private void Problem(string text)
        {
            if (problemSet.Add(text)) problems.Add(text);
        }

        private int I16(long offset)
        {
            if (offset < 0 || offset + 2 > data.Length)
            {
                Problem($"header field at 0x{offset:x} lies past the end of the file");
                return 0;
            }
            return (short)(data[offset] | (data[offset + 1] << 8));
        }

        private int U16(long offset) => I16(offset) & 0xFFFF;

        private int I32(long offset)
        {
            if (offset < 0 || offset + 4 > data.Length)
            {
                Problem($"header field at 0x{offset:x} lies past the end of the file");
                return 0;
            }
            return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
        }

        private bool InFile(long offset, long length) => offset >= 0 && length >= 0 && offset + length <= data.Length;

        private static bool AsciiEqualsIgnoreCase(byte[] data, int offset, string word)
        {
            for (int k = 0; k < word.Length; k++)
            {
                int b = data[offset + k];
                if (b >= 'A' && b <= 'Z') b += 32;
                if (b != word[k]) return false;
            }
            return true;
        }

        private static string Latin1(byte[] bytes, int start, int count)
        {
            var sb = new StringBuilder(count);
            for (int k = 0; k < count; k++) sb.Append((char)bytes[start + k]);
            return sb.ToString();
        }

        private static string ReadVersion(byte[] data)
        {
            // The header line ends at CR or LF (within the first 40 bytes); its third word is the version.
            int end = Math.Min(data.Length, 40);
            for (int k = 0; k < end; k++)
            {
                if (data[k] == '\r' || data[k] == '\n')
                {
                    end = k;
                    break;
                }
            }
            var words = new List<string>();
            int i = 0;
            while (i < end)
            {
                while (i < end && IsAsciiSpace(data[i])) i++;
                int start = i;
                while (i < end && !IsAsciiSpace(data[i])) i++;
                if (i > start) words.Add(Latin1(data, start, i - start));
            }
            return words.Count > 2 ? words[2] : "";
        }

        private static bool IsAsciiSpace(byte b) => b == ' ' || (b >= 9 && b <= 13);

        // ------------------------------------------------------------------ layouts
        private void ParseShapes()
        {
            FirstNumber = I16(0x18);
            LastNumber = I16(0x1A);
            int n = I16(0x1C);
            DeclaredCount = n;
            long offset = 0x1E + 4L * Math.Max(n, 0);
            for (int i = 0; i < n; i++)
            {
                if (0x1E + 4L * i + 4 > data.Length)
                {
                    Problem("shapes: index ends before the declared count");
                    break;
                }
                int code = U16(0x1E + 4L * i);
                int length = I16(0x20 + 4L * i);
                bool valid = InFile(offset, length);
                if (!valid) Problem($"shape {code}: record lies outside the file");
                entries.Add(new Entry(code, offset, length, valid));
                offset += length; // lengths are summed as stored, even negative ones
            }
        }

        private void ParseUnifont()
        {
            // A 32-bit record count, the font-information record included. The first record has no code
            // field: its 2-byte length follows the count directly.
            long n = (uint)I32(0x19);
            DeclaredCount = n;
            long p = 0x1B;
            for (long i = 0; i < n; i++)
            {
                if (p + 4 > data.Length)
                {
                    Problem("unifont: record stream ends before the declared count");
                    break;
                }
                int code = i == 0 ? 0 : U16(p);
                int length = I16(p + 2);
                if (!InFile(p + 4, length))
                {
                    Problem($"unifont glyph {code}: record lies outside the file");
                    entries.Add(new Entry(code, p + 4, Math.Max(length, 0), false));
                    break; // the next record's position is unknown
                }
                entries.Add(new Entry(code, p + 4, length, true));
                p += 4 + length;
            }
        }

        private void ParseBigFont()
        {
            int n = I16(0x1B);
            DeclaredCount = n;
            int rangeCount = I16(0x1D);
            for (int i = 0; i < rangeCount; i++)
            {
                if (0x1F + 4L * i + 4 > data.Length)
                {
                    Problem("big font: range table ends before the declared count");
                    break;
                }
                ranges.Add(new LeadByteRange(I16(0x1F + 4L * i), I16(0x21 + 4L * i)));
            }
            long index = 0x1F + 4L * Math.Max(rangeCount, 0);
            for (int i = 0; i < n; i++)
            {
                long p = index + 8L * i;
                if (p + 8 > data.Length)
                {
                    Problem("big font: index ends before the declared count");
                    break;
                }
                int b0 = data[p], b1 = data[p + 1];
                int code = b1 == 0 ? b0 : (b0 << 8) | b1;
                int length = I16(p + 2);
                int offset = I32(p + 4);
                bool valid = (((long)length + offset) & 0xFFFFFFFFL) <= data.Length && InFile(offset, length);
                if (!valid) Problem($"big font glyph {code}: record lies outside the file");
                entries.Add(new Entry(code, offset, length, valid));
            }
        }

        private void BuildGlyphs()
        {
            foreach (Entry e in entries)
            {
                Glyph? glyph = e.Valid ? ReadGlyph(e) : null;
                if (!firstByCode.ContainsKey(e.Code)) firstByCode.Add(e.Code, glyph);
                if (glyph != null && e.Code != 0) listed.Add(glyph);
            }
        }

        private Glyph ReadGlyph(Entry e)
        {
            int start = (int)e.RecordOffset;
            int end = start + e.RecordLength;
            int nul = Array.IndexOf(data, (byte)0, start, end - start);
            if (nul < 0)
            {
                Problem($"glyph {e.Code}: name has no NUL inside its record");
                nul = end;
            }
            int specStart = Math.Min(nul + 1, end);
            var spec = new byte[end - specStart];
            Array.Copy(data, specStart, spec, 0, spec.Length);
            return new Glyph(e.Code, Latin1(data, start, nul - start), spec, specStart, e.RecordLength);
        }

        private FontInfo ReadFontInfo()
        {
            Glyph? glyph = Lookup(0);
            if (glyph == null)
            {
                Problem("no font-information record (code 0)");
                return FontInfo.Missing;
            }
            // Four bytes are read from the record's specification, even past its end.
            int p = glyph.DataOffset;
            int At(int k) => p + k < data.Length ? data[p + k] : 0;
            int b0 = At(0), b1 = At(1), b2 = At(2), b3 = At(3);
            int length = glyph.SpecBytes.Length;
            if (length < 4) Problem("font-information record is shorter than 4 bytes");
            if (length == 5) // extended big font: height, 0, modes, width, 0
            {
                return new FontInfo(true, glyph.Name, 0, 0, b2, (sbyte)b3, (sbyte)b0, true);
            }
            // A record that starts with 0 reads as above 0, below b1 (the descent of bottom-justified text).
            if (b0 == 0) return new FontInfo(true, glyph.Name, 0, b1, 0, b1, b1, false);
            return new FontInfo(true, glyph.Name, b0, b1, b2, b0, b0, false);
        }

        private double ComputeReferenceHeight()
        {
            if (Info.Above > 0) return Info.Above;
            if (Info.Extended && Info.NominalHeight > 0) return Info.NominalHeight;
            if (Kind == ShxFontKind.BigFont && Info.Present) return 8.0;
            return 1.0;
        }

        private readonly struct Entry
        {
            public Entry(int code, long recordOffset, int recordLength, bool valid)
            {
                Code = code;
                RecordOffset = recordOffset;
                RecordLength = recordLength;
                Valid = valid;
            }

            public int Code { get; }
            public long RecordOffset { get; }
            public int RecordLength { get; }
            public bool Valid { get; }
        }
    }
}
