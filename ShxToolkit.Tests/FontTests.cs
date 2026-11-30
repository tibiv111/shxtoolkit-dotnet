// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using System.Text;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;

namespace ShxToolkit.Tests
{
    public class FontTests
    {
        private static readonly byte[] Square = B(PenDown, Vec(10, 0), Vec(10, 4), Vec(10, 8), Vec(10, 12), 0);

        private static GlyphDef A => new GlyphDef(65, "A", Square);

        [Fact]
        public void Kinds()
        {
            Assert.Equal(ShxFontKind.Shapes, ShxFont.DetectKind(Shapes(new[] { A })));
            Assert.Equal(ShxFontKind.Unifont, ShxFont.DetectKind(Unifont(new[] { A })));
            Assert.Equal(ShxFontKind.BigFont,
                         ShxFont.DetectKind(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) })));
        }

        [Fact]
        public void SignatureIgnoresCaseAndVersion()
        {
            byte[] data = Encoding.ASCII.GetBytes("autocad-86 SHAPES 9.9\r\n\x1a").Concat(new byte[8]).ToArray();
            Assert.Equal(ShxFontKind.Shapes, ShxFont.DetectKind(data));
        }

        [Fact]
        public void VersionText()
        {
            Assert.Equal("1.1", new ShxFont(Shapes(new[] { A }, version: "1.1")).Version);
            Assert.Equal("1.0", new ShxFont(Unifont(new[] { A })).Version);
        }

        [Fact]
        public void RejectsOtherFiles()
        {
            Assert.Null(ShxFont.DetectKind(Encoding.ASCII.GetBytes("AutoCAD-87 shapes 1.0")));
            Assert.Null(ShxFont.DetectKind(Encoding.ASCII.GetBytes("AutoCAD-86 fonts")));
            Assert.Throws<ShxFormatException>(() => new ShxFont(Encoding.ASCII.GetBytes("hello")));
        }

        [Fact]
        public void ShapesLayoutAndLookup()
        {
            var font = new ShxFont(Shapes(new[] { A, G(66, "B", Vec(5, 0), 0) }, version: "1.1"));
            Assert.Equal(3, font.DeclaredCount);
            Assert.Equal(new[] { 65, 66 }, font.Glyphs.Select(g => g.Code)); // code 0 is not listed
            Glyph a = font.Lookup(65)!;
            Assert.Equal("A", a.Name);
            Assert.Equal(Square, a.Spec);
            Assert.Null(font.Lookup(67));
        }

        [Fact]
        public void FirstMatchWins()
        {
            var font = new ShxFont(Shapes(new[] { G(65, "first", Vec(1, 0), 0), G(65, "second", Vec(2, 0), 0) }));
            Assert.Equal("first", font.Lookup(65)!.Name);
            Assert.Equal(new[] { "first", "second" }, font.Glyphs.Select(g => g.Name)); // the list shows both
        }

        [Fact]
        public void FontInfoOnlyWhenFirstNumberIsZero()
        {
            var font = new ShxFont(Shapes(new[] { G(130, "dash", Vec(4, 0), 0) }, noInfo: true));
            Assert.False(font.Info.Present);
            Assert.Equal(ShxFont.DefaultNominalSize, font.Info.NominalWidth);
            Assert.Equal(ShxFont.DefaultNominalSize, font.Info.NominalHeight);
            Assert.Empty(font.Problems);
            Assert.Equal(1.0, font.ReferenceHeight);
        }

        [Fact]
        public void FontInfoValues()
        {
            var info = new ShxFont(Shapes(new[] { A }, info: new[] { 18, 6, 2, 0 }, name: "ISO-like")).Info;
            Assert.Equal(("ISO-like", 18, 6, 2), (info.Name, info.Above, info.Below, info.Modes));
            Assert.Equal((18.0, 18.0), (info.NominalWidth, info.NominalHeight));
        }

        [Fact]
        public void MissingFontInfoIsReported()
        {
            var font = new ShxFont(Shapes(new[] { A }, noInfo: true, first: 0));
            Assert.Contains(font.Problems, p => p.Contains("font-information"));
            Assert.False(font.Info.Present);
        }

        [Fact]
        public void UnifontPseudoRecordAndCount()
        {
            var font = new ShxFont(Unifont(new[] { A, G(0x2205, "dia", Vec(3, 0), 0) }, info: new[] { 6, 2, 2, 0, 0, 0 },
                                           name: "TXT"));
            Assert.Equal(3, font.DeclaredCount); // the count includes the font-information record
            Assert.Equal(new[] { 0x41, 0x2205 }, font.Glyphs.Select(g => g.Code));
            Assert.Equal(("TXT", 6, 2), (font.Info.Name, font.Info.Above, font.Info.Below));
        }

        [Fact]
        public void UnifontWithMoreThan32767Glyphs() // the record count is 32-bit
        {
            var glyphs = Enumerable.Range(0, 33000).Select(i => G(0x100 + i, "", Vec(1, 0), 0));
            var font = new ShxFont(Unifont(glyphs, info: new[] { 6, 2, 2, 0, 0, 0 }, name: "BIG"));
            Assert.Equal(33000, font.Glyphs.Count);
            Assert.Equal(6, font.Info.Above);
            Assert.NotNull(font.Lookup(0x100 + 32999));
        }

        [Fact]
        public void BigFontCodesAreByteSwapped()
        {
            var font = new ShxFont(BigFont(new[]
            {
                new BigGlyphDef(new byte[] { 0xBF, 0x85 }, "kanji", Square),
                new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square),
            }));
            Assert.Equal(new[] { 0xBF85, 0x41 }, font.Glyphs.Select(g => g.Code));
            Assert.Equal(0x85BF, font.DisplayCode(0xBF85)); // lead byte first
            Assert.Equal((0x81, 0x9F), (font.Ranges[0].First, font.Ranges[0].Last));
        }

        [Fact]
        public void BigFontEmptySlotsAndCount()
        {
            var font = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) }, emptySlots: 3));
            Assert.Equal(5, font.DeclaredCount);
            Assert.Single(font.Glyphs);
        }

        [Fact]
        public void BigFontEntryPastEndOfFileIsNotFound()
        {
            byte[] data = BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) });
            int index = 0x1F + 4 * 1 + 8; // entry 1 (the glyph)
            System.BitConverter.GetBytes(data.Length + 100).CopyTo(data, index + 4);
            var font = new ShxFont(data);
            Assert.Null(font.Lookup(0x41));
            Assert.Empty(font.Glyphs);
            Assert.Contains("big font glyph 65: record lies outside the file", font.Problems);
        }

        [Fact]
        public void ARangeTableLongerThanTheFileIsReadAsFarAsItGoes()
        {
            byte[] data = BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) });
            System.BitConverter.GetBytes((short)0x7FFF).CopyTo(data, 0x1D); // range count
            var font = new ShxFont(data.Take(0x40).ToArray());
            Assert.True(font.Ranges.Count < 10);
            Assert.Contains("big font: range table ends before the declared count", font.Problems);
        }

        [Fact]
        public void AShapesIndexLongerThanTheFileIsReportedOnce()
        {
            byte[] data = Shapes(new[] { A });
            System.BitConverter.GetBytes((short)0x7FFF).CopyTo(data, 0x1C); // declared count
            var font = new ShxFont(data);
            Assert.Contains("shapes: index ends before the declared count", font.Problems);
            Assert.True(font.Problems.Count < 10);
        }

        [Fact]
        public void TheFontsListsCannotBeChanged() // a font is shared between threads and callers
        {
            var font = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) }));
            Assert.False(font.Glyphs is System.Collections.Generic.List<Glyph>);
            Assert.False(font.Problems is System.Collections.Generic.List<string>);
            Assert.False(font.Ranges is System.Collections.Generic.List<LeadByteRange>);
        }

        [Fact]
        public void ExtendedFontInfo() // 5 bytes: height, 0, modes, width, 0
        {
            var font = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) },
                                           info: new[] { 15, 0, 2, 14, 0 }));
            Assert.Equal((15.0, 14.0, 2), (font.Info.NominalHeight, font.Info.NominalWidth, font.Info.Modes));
            Assert.Equal((0, true), (font.Info.Above, font.Info.Extended));
        }

        [Fact]
        public void FontInfoFirstByteZero() // e.g. 0, 64, 2, 0
        {
            var font = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", Square) },
                                           info: new[] { 0, 64, 2, 0 }));
            Assert.Equal((64.0, 64.0, 0), (font.Info.NominalWidth, font.Info.NominalHeight, font.Info.Above));
        }

        [Fact]
        public void TruncatedFontsNeverThrow()
        {
            byte[] full = Unifont(new[] { A, G(0x42, "B", Vec(5, 0), 0) });
            for (int n = 25; n < full.Length; n++)
            {
                var font = new ShxFont(full.Take(n).ToArray());
                foreach (Glyph g in font.Glyphs) Assert.NotNull(font.GetOutline(g));
            }
        }
    }
}
