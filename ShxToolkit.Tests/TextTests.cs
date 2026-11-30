// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;
using static ShxToolkit.Tests.GlyphTests;

namespace ShxToolkit.Tests
{
    public class TextTests
    {
        private static readonly int[] Square10 = { PenDown, Vec(10, 0), Vec(10, 4), Vec(10, 8), Vec(10, 12) };
        private static readonly GlyphDef A = G(65, "A", Square10.Concat(new[] { PenUp, Vec(12, 0), 0 }).ToArray()); // 10 x 10, advance 12
        private static readonly GlyphDef Bg = G(66, "B", PenDown, Vec(10, 4), PenUp, Xy, 6, -8, 0);             // stem 0..10, ends at (6, 2)
        private static readonly GlyphDef D = G(68, "D", PenDown, Xy, 10, 10, PenUp, Xy, 2, -10, 0);             // diagonal, ends at (12, 0)
        private static readonly GlyphDef Q = G(63, "?", PenDown, Vec(4, 0), PenUp, Vec(2, 0), 0);               // stands in for missing characters
        private static readonly int[] Info = { 10, 2, 0, 0 }; // above 10, below 2

        private static ShxFont Font(string version = "1.0", params GlyphDef[] extra) =>
            new ShxFont(Shapes(new[] { A, Bg, D, Q }.Concat(extra), info: Info, version: version));

        private static int[] Codes(string text, TextStyle style) => style.Encode(text).Select(c => c.Code).ToArray();

        // ------------------------------------------------------------------ placement
        [Fact]
        public void HeightScalesByAbove()
        {
            TextMeasure m = new TextStyle(Font(), height: 2.5).Measure("A");
            AssertBox(m.Extents(), 0, 0, 2.5, 2.5);
            Assert.Equal(3.0, m.Advance, 12);
        }

        [Fact]
        public void NextGlyphStartsWhereThePenStopped() // x and y carry over
        {
            TextMeasure m = new TextStyle(Font()).Measure("BA");
            AssertBox(m.Extents(), 0, 0, 1.6, 1.2);
            Assert.Equal(new[] { new XY(0, 0), new XY(0.6000000000000001, 0.2) }, m.Glyphs.Select(g => g.Origin));
        }

        [Fact]
        public void MissingCharacterIsDrawnAsQuestionMark()
        {
            TextMeasure m = new TextStyle(Font()).Measure("Z");
            Assert.Equal(new[] { 0x5A }, m.Missing.Select(c => c.Code));
            AssertBox(m.Extents(), 0, 0, 0.4, 0);
        }

        [Fact]
        public void LineBox() => AssertBox(new TextStyle(Font(), height: 2).Measure("A").LineBox(), 0, -0.4, 2.4, 2);

        [Fact]
        public void Lines()
        {
            var lines = new TextStyle(Font()).Measure("A").Lines();
            Assert.Single(lines);
            Assert.Equal(1, lines[0][2].X, 9);
            Assert.Equal(1, lines[0][2].Y, 9);
        }

        [Fact]
        public void EmptyTextDrawsNothing()
        {
            TextMeasure m = new TextStyle(Font()).Measure("");
            Assert.Null(m.Extents());
            Assert.Null(m.InkBox());
            Assert.Equal(0, m.Advance);
        }

        // ------------------------------------------------------------------ transformations
        private static (Box? Extents, Box? Ink) MeasureStyled(string text = "A", double rotation = 0.0, XY position = default,
                                                               double widthFactor = 1.0, double oblique = 0.0,
                                                               bool backward = false, bool upsideDown = false)
        {
            TextMeasure m = new TextStyle(Font(), widthFactor: widthFactor, obliqueDegrees: oblique, backward: backward,
                                          upsideDown: upsideDown).Measure(text);
            return (m.Extents(rotation, position), m.InkBox(rotation, position));
        }

        [Fact]
        public void WidthFactor() => AssertBox(MeasureStyled(widthFactor: 0.5).Extents, 0, 0, 0.5, 1);

        [Fact]
        public void ObliqueIsATanShear()
        {
            var (extents, ink) = MeasureStyled(oblique: 45);
            AssertBox(extents, 0, 0, 2, 1); // sin would give 1.707
            AssertBox(ink, 0, 0, 2, 1);
        }

        [Fact]
        public void BackwardAndUpsideDownMirrorAtTheInsertionPoint()
        {
            AssertBox(MeasureStyled(backward: true).Extents, -1, 0, 0, 1);
            AssertBox(MeasureStyled(upsideDown: true).Extents, 0, -1, 1, 0);
        }

        [Fact]
        public void RotationAndPosition() => AssertBox(MeasureStyled(rotation: 90, position: new XY(5, 5)).Extents, 4, 5, 5, 6);

        [Fact]
        public void ExtentsBoxTheRotatedCornersInkBoxIsTight()
        {
            var (extents, ink) = MeasureStyled("D", rotation: 45);
            double r = Math.Sqrt(0.5);
            AssertBox(extents, -r, 0, r, 2 * r);
            AssertBox(ink, 0, 0, 0, 2 * r);
        }

        // ------------------------------------------------------------------ encoding
        [Fact]
        public void UnifontCodes()
        {
            var st = new TextStyle(new ShxFont(Unifont(new[] { A, Q })));
            Assert.Equal(new[] { 0xB0, 0xB1, 0x2205 }, Codes("%%d%%P%%c", st));
            Assert.Equal(new[] { 0x25, 65, 65 }, Codes("%%%%%065%%uA", st)); // %%u is a toggle
            Assert.Equal(new[] { 0xC4, 0xB0 }, Codes("\\U+00C4°", st));
            Assert.Equal(new[] { 0x3F }, Codes("\U0001F600", st)); // beyond 16 bits: "?"
        }

        [Fact]
        public void ShapesSymbolsUse256To258Then127To129InVersion1_0()
        {
            var with256 = Font("1.0", G(256, "deg", Vec(1, 0), 0), G(127, "old", Vec(1, 0), 0));
            var only127 = Font("1.0", G(127, "old", Vec(1, 0), 0));
            var only127V11 = Font("1.1", G(127, "old", Vec(1, 0), 0));
            Assert.Equal(new[] { 256, 256 }, Codes("%%d°", new TextStyle(with256)));
            Assert.Equal(new[] { 127 }, Codes("%%d", new TextStyle(only127)));
            Assert.Equal(new[] { 0xB0 }, Codes("%%d", new TextStyle(only127V11))); // then missing: drawn as "?"
        }

        [Fact]
        public void ShapesFontsUseTheDrawingCodePage()
        {
            var st = new TextStyle(Font());
            Assert.Equal(new[] { 0x80, 0x3F }, Codes("€Ж", st)); // Cyrillic is not in code page 1252
            Assert.Equal(new[] { 0x81, 0x9D }, Codes("\u0081\u009D", st)); // C1 controls: their own bytes (missing here)
        }

        [Fact]
        public void UnavailableCodePageIsReported() =>
            Assert.Throws<NotSupportedException>(() => new TextStyle(Font(), codePage: 99999));

        // ------------------------------------------------------------------ big fonts
        private static readonly ShxFont Main = new ShxFont(Unifont(new[] { A, Q }, info: new[] { 10, 2, 0, 0, 0, 0 }));

        private static readonly ShxFont Big = new ShxFont(BigFont(new[]
        {
            new BigGlyphDef(new byte[] { 0xA0, 0x82 }, "a", B(PenDown, Xy, 20, 0, Xy, 0, 20, Xy, -20, 0, Xy, 0, -20, 0)), // cp932 0x82A0
            new BigGlyphDef(new byte[] { 0x82, 0xA0 }, "raw", B(Sub, 65, 0)), // subshape from the main font
        }, info: new[] { 20, 0, 2, 0 }, ranges: new[] { (0x81, 0x9F) }));

        [Fact]
        public void DoubleByteCharacterInTheDrawingCodePage()
        {
            var st = new TextStyle(Main, Big, codePage: 932);
            GlyphCode gc = Assert.Single(st.Encode("あ"));
            Assert.Same(Big, gc.Font);
            Assert.Equal(0xA082, gc.Code);
            Assert.Equal(new Box(0, 0, 1, 1), st.Measure("あ").Extents()); // scaled by the big font's above
        }

        [Fact]
        public void CjkTextInCodePage1252IsDrawnAsQuestionMark()
        {
            TextMeasure m = new TextStyle(Main, Big).Measure("あ");
            Assert.Equal(new[] { new GlyphCode(Main, 0x3042) }, m.Missing);
        }

        [Fact]
        public void MEscapeHoldsACharacterWhenTheBytesAreOne()
        {
            var st = new TextStyle(Main, Big);
            Assert.Equal(new[] { new GlyphCode(Main, 0x3042) }, st.Encode("\\M+182A0")); // 'あ': main font, then "?"
            Assert.Equal(new[] { new GlyphCode(Main, 0x3042) }, st.Measure("\\M+182A0").Missing);
            var st932 = new TextStyle(Main, Big, codePage: 932);
            Assert.Equal(new[] { new GlyphCode(Big, 0xA082) }, st932.Encode("\\M+182A0"));
        }

        [Fact]
        public void MEscapeGoesRawToTheBigFontOtherwise() =>
            Assert.Equal(new[] { new GlyphCode(Big, 0x82A0) }, new TextStyle(Main, Big).Encode("\\M+1A082"));

        [Fact]
        public void MEscapeOfAUserDefinedCharacterIsAQuestionMark()
        {
            var st = new TextStyle(Main, Big, codePage: 950);
            string text = "\\M+1F040\\M+2FA40\\M+3C9A1\\M+5AAA1"; // Japanese, Traditional Chinese, Korean, Simplified Chinese
            Assert.Equal(Enumerable.Repeat(new GlyphCode(Main, 0x3F), 4), st.Encode(text));
        }

        [Fact]
        public void MissingSubshapeComesFromTheMainFontAtItsSize() =>
            Assert.Equal(new Box(0, 0, 1, 1), new TextStyle(Main, Big).Measure("\\M+1A082").Extents()); // main 'A': one text height

        [Fact]
        public void ReferenceHeights()
        {
            Assert.Equal(10, Font().ReferenceHeight);
            var ext = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", B(Vec(1, 0), 0)) },
                                          info: new[] { 15, 0, 2, 14, 0 }));
            Assert.Equal(15, ext.ReferenceHeight); // extended big font: its height field
            var gb = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", B(Vec(1, 0), 0)) },
                                         info: new[] { 0, 64, 2, 0 }));
            Assert.Equal(8, gb.ReferenceHeight); // a big font whose record starts with 0
        }

        // ------------------------------------------------------------------ shapes fonts: which code a character takes
        [Fact]
        public void Version10SymbolsTryTheDosCodesBefore127To129()
        {
            GlyphDef[] glyphs = { G(0xED, "phi", Vec(2, 4), 0), G(129, "old dia", Vec(1, 0), 0) };
            Assert.Equal(new[] { 0xED }, Codes("%%c", new TextStyle(Font("1.0", glyphs))));
            Assert.Equal(new[] { 0xED }, Codes("∅", new TextStyle(Font("1.0", glyphs))));
            Assert.Equal(new[] { 0x3F }, Codes("%%c", new TextStyle(Font("1.1", glyphs)))); // 1.1: only 258
        }

        [Fact]
        public void AMissingCodeIsLookedUpInTheOtherWindowsCodePages()
        {
            var greek = new TextStyle(Font("1.0", G(0xE1, "alpha", Vec(1, 0), 0)));   // alpha in code page 1253
            var baltic = new TextStyle(Font("1.0", G(0xA8, "O slash", Vec(1, 0), 0))); // O-slash in code page 1257
            Assert.Equal(new[] { 0xE1 }, Codes("α", greek));
            Assert.Equal(new[] { 0xA8 }, Codes("Ø", baltic)); // 1252's 0xD8 is missing
            Assert.Equal(new[] { 0x3F }, Codes("Ж", greek));  // nowhere: "?"
        }

        [Fact]
        public void C1ControlsAreTheirOwnBytes()
        {
            // U+0080 is the byte 0x80, although code page 1252 has the euro sign there
            ShxFont font = Font("1.0", G(0x80, "C cedilla", Vec(1, 0), 0), G(0x81, "u umlaut", Vec(1, 0), 0));
            Assert.Equal(new[] { 0x80, 0x81, 0x80 }, Codes("\u0080\u0081€", new TextStyle(font)));
        }

        [Fact]
        public void WindowsStandInsForUndefinedBytesAreFound()
        {
            // Windows gives bytes a code page leaves undefined private-use stand-ins: U+F8C4 is 874's 0xDE and U+F8FC
            // 1257's 0xA1. U+05BA (a Hebrew point) is 1255's 0xCA.
            ShxFont font = Font("1.0", G(0xDE, "a", Vec(1, 0), 0), G(0xA1, "b", Vec(1, 0), 0), G(0xCA, "c", Vec(1, 0), 0));
            Assert.Equal(new[] { 0xDE, 0xA1, 0xCA }, Codes("\uF8C4\uF8FC\u05BA", new TextStyle(font)));
        }

        [Fact]
        public void OnlySingleByteCodesOfADoubleByteCodePageComeFromTheBigFont()
        {
            var big = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0xFE, 0 }, "thorn", B(Vec(1, 0), 0)) },
                                          info: new[] { 20, 0, 0, 0 }));
            var style = new TextStyle(Font(), big);
            Assert.Equal(new[] { new GlyphCode(style.Font, 0xFE) }, style.Encode("þ")); // not taken: drawn as "?"
            Assert.Equal(new[] { 0xFE }, style.Measure("þ").Missing.Select(c => c.Code));
        }

        [Fact]
        public void CountZeroArcsFollowTheStyleMainFont()
        {
            // a big-font glyph with an octant arc of count 0: a circle in a unifont style, nothing in a shapes style
            var big = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0xA1, 0 }, "ring", B(PenDown, Oct, 4, 0x00, 0)) },
                                          info: new[] { 10, 2, 0, 0 }));
            ShxFont unifontMain = new ShxFont(Unifont(new[] { A, Q }));
            ShxFont shapesMain = Font();
            Assert.Equal(8.0, big.GetOutline(0xA1, unifontMain)!.Extents()!.Value.Width, 9);
            Assert.Equal(0.0, big.GetOutline(0xA1, shapesMain)!.Extents()!.Value.Width, 9);
            Assert.Equal(0.0, new TextStyle(shapesMain, big).Measure("¡").Extents()!.Value.Width, 9); // the pen-down point
        }

        // ------------------------------------------------------------------ %%u, %%o, %%k lines
        // A is 1 wide with advance 1.2; every line runs through the pen positions it covers, 0.15 heights left.
        private static readonly GlyphDef WideSpace = G(32, "space", PenUp, Vec(10, 0), 0); // draws nothing, advance 10

        private static void AssertPoint(XY got, double x, double y)
        {
            Assert.Equal(x, got.X, 9);
            Assert.Equal(y, got.Y, 9);
        }

        [Fact]
        public void UnderlineRunsThroughThePenPositions()
        {
            TextMeasure m = new TextStyle(Font("1.0", WideSpace)).Measure("%%uAA");
            TextDecoration line = Assert.Single(m.Decorations);
            Assert.Equal(TextLineKind.Underline, line.Kind);
            Assert.Equal(3, line.Points.Count);
            AssertPoint(line.Points[0], -0.15, -0.2);
            AssertPoint(line.Points[1], 1.05, -0.2);
            AssertPoint(line.Points[2], 2.25, -0.2);
            AssertBox(m.Extents(), -0.15, -0.2, 2.25, 1.0);
        }

        [Fact]
        public void OverlineAndStrikeThroughHeightsAndRuns()
        {
            TextMeasure m = new TextStyle(Font("1.0", WideSpace), height: 2.0).Measure("%%oA%%o%%kA");
            TextDecoration over = m.Decorations.Single(d => d.Kind == TextLineKind.Overline);
            TextDecoration strike = m.Decorations.Single(d => d.Kind == TextLineKind.StrikeThrough);
            AssertPoint(over.Points.First(), -0.3, 2.4); // over the first A, 1.2 heights up
            AssertPoint(over.Points.Last(), 2.1, 2.4);
            AssertPoint(strike.Points.First(), 2.1, 1.0); // over the second, half a height up
            AssertPoint(strike.Points.Last(), 4.5, 1.0);
        }

        [Fact]
        public void LinesLeftOnAreListedUnderlineOverlineStrikeThrough() =>
            Assert.Equal(new[] { TextLineKind.Underline, TextLineKind.Overline, TextLineKind.StrikeThrough },
                         new TextStyle(Font("1.0", WideSpace)).Measure("%%k%%o%%uA").Decorations.Select(d => d.Kind));

        [Fact]
        public void ALineOverNothingIsAPoint() =>
            AssertBox(new TextStyle(Font("1.0", WideSpace)).Measure("%%u").Extents(), -0.15, -0.2, -0.15, -0.2);

        [Fact]
        public void SpacesCountWithTheirCellsUnderALineInUnifontsOnly()
        {
            var uni = new ShxFont(Unifont(new[] { A, Q, WideSpace }, info: new[] { 10, 2, 0, 0, 0, 0 }));
            AssertBox(new TextStyle(uni).Measure("%%uA ").Extents(), -0.15, -0.2, 2.2, 1.0);
            AssertBox(new TextStyle(Font("1.0", WideSpace)).Measure("%%uA ").Extents(), -0.15, -0.2, 2.05, 1.0);
            AssertBox(new TextStyle(uni).Measure("A ").Extents(), 0, 0, 1, 1); // without a line: the ink only
        }

        [Fact]
        public void TheWidthFactorScalesTheWholeLine() =>
            AssertBox(new TextStyle(Font("1.0", WideSpace), widthFactor: 0.5).Measure("%%uA").Extents(), -0.075, -0.2, 0.525, 1.0);

        [Fact]
        public void LinesCountInTheJustificationBox()
        {
            TextMeasure m = new TextStyle(Font("1.0", WideSpace)).Measure("%%uA"); // ink 0..1 x 0..1, line -0.15..1.05 at -0.2
            AssertBox(m.JustificationBox(), -0.15, -0.2, 1.05, 1.0);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Center), 0.45, 0.0);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Right), 1.05, 0.0);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Middle), 0.45, 0.4);
            AssertPoint(new TextStyle(Font("1.0", WideSpace)).Measure("%%u").AlignmentOffset(HorizontalJustification.Middle), -0.15, -0.2);
            TextStyle fitted = new TextStyle(Font("1.0", WideSpace)).FitBetween("%%oAA", new XY(0, 0), new XY(12, 0),
                                                                               HorizontalJustification.Fit, out _);
            Assert.Equal(12 / 2.25, fitted.WidthFactor, 9); // the overline ends at 2.25, the ink at 2.2
            TextStyle aligned = new TextStyle(Font("1.0", WideSpace)).FitBetween("%%u", new XY(0, 0), new XY(12, 0),
                                                                                HorizontalJustification.Aligned, out _);
            Assert.Equal(80.0, aligned.Height, 9); // the box ends at -0.15
        }

        [Fact]
        public void ALineOverNoCharacterCountsInTheBoxButIsNotDrawn()
        {
            var style = new TextStyle(Font("1.0", WideSpace));
            TextMeasure withLine = style.Measure("A%%u"), plain = style.Measure("A");
            AssertBox(withLine.Extents(), 0, -0.2, 1.05, 1.0); // the point at the end: (1.2 - 0.15, -0.2)
            Assert.Equal(plain.InkBox(), withLine.InkBox());
            Assert.Equal(plain.Lines().Count, withLine.Lines().Count);
        }

        // ------------------------------------------------------------------ characters without a code
        [Fact]
        public void ACharacterNotInTheCodePageIsListedAsMissing()
        {
            var style = new TextStyle(Font());
            TextMeasure m = style.Measure("\u4E2D");
            Assert.Equal(new[] { new GlyphCode(style.Font, 0x4E2D) }, m.Missing);
            Assert.Equal(new[] { 0x3F }, m.Glyphs.Select(g => g.Code));
            Assert.Equal(new[] { new GlyphCode(style.Font, 0x3F) }, style.Encode("\u4E2D"));
        }

        [Fact]
        public void ACharacterBeyondUffffInAUnifontIsListedAsMissing()
        {
            var style = new TextStyle(new ShxFont(Unifont(new[] { A, Q })));
            Assert.Equal(new[] { new GlyphCode(style.Font, 0x1F600) }, style.Measure(char.ConvertFromUtf32(0x1F600)).Missing);
        }

        [Fact]
        public void ACharacterWithoutACodeIsListedOnceWhenTheFontHasNoQuestionMark()
        {
            var style = new TextStyle(new ShxFont(Shapes(new[] { A }, info: Info)));
            TextMeasure m = style.Measure("中");
            Assert.Equal(new[] { new GlyphCode(style.Font, 0x4E2D) }, m.Missing);
            Assert.Empty(m.Glyphs);
        }

        [Fact]
        public void UserDefinedAndUnknownMCodesAreListedAsMissing()
        {
            var style = new TextStyle(Font(), codePage: 932);
            Assert.Equal(new[] { new GlyphCode(style.Font, 0xE000) }, style.Measure("\\M+1F040").Missing); // user-defined
            Assert.Equal(new[] { new GlyphCode(style.Font, 0xA082) }, style.Measure("\\M+1A082").Missing); // no character, no big font
        }

        [Fact]
        public void LinesAreDrawnAndInTheInk()
        {
            TextMeasure m = new TextStyle(Font("1.0", WideSpace)).Measure("%%uA");
            Assert.Contains(m.Lines(), l => l.Count == 2 && Math.Abs(l[0].X + 0.15) < 1e-9 && Math.Abs(l[0].Y + 0.2) < 1e-9
                                            && Math.Abs(l[1].X - 1.05) < 1e-9 && Math.Abs(l[1].Y + 0.2) < 1e-9);
            AssertBox(m.InkBox(), -0.15, -0.2, 1.05, 1.0);
        }
    }
}
