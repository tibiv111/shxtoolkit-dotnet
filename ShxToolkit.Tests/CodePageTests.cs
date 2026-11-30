// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;

namespace ShxToolkit.Tests
{
    /// <summary>Windows code pages: names, and conversions that are the same on every platform.</summary>
    public class CodePageTests
    {
        private static readonly GlyphDef A = G(65, "A", PenDown, Vec(10, 0), 0);
        private static readonly GlyphDef Q = G(63, "?", PenDown, Vec(4, 0), 0);
        private static ShxFont MainFont() => new ShxFont(Unifont(new[] { A, Q }, info: new[] { 10, 2, 0, 0, 0, 0 }));

        [Fact]
        public void NumbersAndNames()
        {
            foreach (string name in new[] { "932", "cp932", "CP932", "ANSI_932", " ansi_932 " })
            {
                Assert.Equal(932, CodePages.Parse(name));
            }
            Assert.Equal(1252, CodePages.Parse("windows-1252"));
        }

        [Fact]
        public void OtherCodePagesAreRefused()
        {
            Assert.Throws<NotSupportedException>(() => CodePages.Parse("437"));
            Assert.Throws<NotSupportedException>(() => CodePages.Parse("65001"));
            foreach (string name in new[] { "utf-8", "cp", "", (char)0xFF11 + "252" }) // a fullwidth digit
            {
                Assert.Throws<ArgumentException>(() => CodePages.Parse(name));
            }
            Assert.Throws<NotSupportedException>(() => new TextStyle(MainFont(), codePage: 437));
            Assert.Throws<NotSupportedException>(() => CodePages.Encode(65001, 'A'));
        }

        [Fact]
        public void TheFifteenWindowsAnsiCodePages()
        {
            Assert.Equal(new[] { 874, 932, 936, 949, 950, 1250, 1251, 1252, 1253, 1254, 1255, 1256, 1257, 1258, 1361 },
                         CodePages.Supported.OrderBy(n => n));
            foreach (int page in CodePages.Supported) Assert.Equal(new byte[] { 0x41 }, CodePages.Encode(page, 'A')); // every table loads
        }

        /// <summary>Facts of Windows' own tables, where converters elsewhere differ.</summary>
        [Fact]
        public void DoubleByteCodePages()
        {
            Assert.Equal(new byte[] { 0x82, 0xA0 }, CodePages.Encode(932, 0x3042));  // hiragana a
            Assert.Equal(0x2252, CodePages.DecodePair(932, 0x87, 0x90));             // NEC row 13: approximately equal
            Assert.Equal(0x7E8A, CodePages.DecodePair(932, 0xED, 0x40));             // NEC-selected IBM extension
            Assert.Equal(new byte[] { 0xFA, 0x40 }, CodePages.Encode(932, 0x2170));  // small roman one: the IBM code
            Assert.Null(CodePages.DecodePair(932, 0x41, 0x42));                      // two characters, not one
            Assert.Equal(new byte[] { 0x80 }, CodePages.Encode(936, 0x20AC));        // euro
            Assert.Equal(new byte[] { 0x88, 0x61 }, CodePages.Encode(1361, 0xAC00)); // Johab: hangul ga
            Assert.Equal(0xE000, CodePages.DecodePair(950, 0xFA, 0x40));             // user-defined areas
            Assert.Equal(0xE000, CodePages.DecodePair(949, 0xC9, 0xA1));
            Assert.Equal(0xE000, CodePages.DecodePair(936, 0xAA, 0xA1));
        }

        [Fact]
        public void SingleByteCodePages()
        {
            Assert.Equal(new byte[] { 0x80 }, CodePages.Encode(1252, 0x20AC));
            Assert.Equal(new byte[] { 0x81 }, CodePages.Encode(1252, 0x81));    // an undefined byte's stand-in
            Assert.Equal(new byte[] { 0xDE }, CodePages.Encode(874, 0xF8C4));   // private-use stand-in
            Assert.Equal(new byte[] { 0xCA }, CodePages.Encode(1255, 0x05BA));  // Hebrew point holam haser for vav
            Assert.Null(CodePages.Encode(1252, 0x0416));                        // Cyrillic: not in 1252
            Assert.Null(CodePages.DecodePair(1252, 0x81, 0x40));
        }

        [Fact]
        public void DecodingBytes()
        {
            string expected = "A" + (char)0x3042 + (char)0xFFFD; // a lone lead byte at the end is no character
            Assert.Equal(expected, CodePages.Decode(932, new byte[] { 0x41, 0x82, 0xA0, 0x82 }));
            Assert.Equal(((char)0x20AC).ToString(), CodePages.Decode(1252, new byte[] { 0x80 }));
        }

        [Fact]
        public void ACharacterOnlyWindowsDecodesIsACharacter()
        {
            // 932 0x8790 is a character in Windows' table, so the text holds it (the unifont's code), not the raw code
            var big = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0x90, 0x87 }, "raw", B(Sub, 65, 0)) },
                                          info: new[] { 20, 0, 2, 0 }, ranges: new[] { (0x81, 0x9F) }));
            var main = MainFont();
            Assert.Equal(new[] { new GlyphCode(main, 0x2252) }, new TextStyle(main, big).Encode("\\M+18790"));
        }
    }
}
