// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;

namespace ShxToolkit.Tests
{
    public class JustificationTests
    {
        private static readonly GlyphDef A = G(65, "A", PenDown, Vec(10, 0), Vec(10, 4), Vec(10, 8), Vec(10, 12), PenUp, Vec(12, 0), 0);
        private static readonly GlyphDef Q = G(63, "?", PenDown, Vec(4, 0), PenUp, Vec(2, 0), 0);
        private static readonly GlyphDef Space = G(32, "space", PenUp, Vec(4, 0), 0); // draws nothing, advances 4

        private static ShxFont Font() => new ShxFont(Shapes(new[] { A, Q, Space }, info: new[] { 10, 2, 0, 0 }));

        private static void AssertPoint(XY got, double x, double y)
        {
            Assert.Equal(x, got.X, 9);
            Assert.Equal(y, got.Y, 9);
        }

        [Fact]
        public void BoxCountsTheCellsOfBlankGlyphs()
        {
            Box box = new TextStyle(Font()).Measure(" A ").JustificationBox()!.Value; // 0..0.4, A 0.4..1.4, 1.6..2.0
            Assert.Equal(0.0, box.MinX, 9);
            Assert.Equal(2.0, box.MaxX, 9);
        }

        [Fact]
        public void Offsets()
        {
            TextMeasure m = new TextStyle(Font(), height: 2).Measure("A"); // ink 0..2 x 0..2; below 2/10
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Center), 1, 0);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Right, VerticalJustification.Top), 2, 2);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Left, VerticalJustification.Bottom), 0, -0.4);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Center, VerticalJustification.Middle), 1, 1);
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Middle), 1, 1); // the middle of the box
        }

        [Fact]
        public void MirroringReversesTheOffset()
        {
            TextMeasure m = new TextStyle(Font(), height: 2, backward: true, upsideDown: true).Measure("A");
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Right, VerticalJustification.Top), -2, -2);
        }

        [Fact]
        public void InsertionPointIsRotated()
        {
            TextMeasure m = new TextStyle(Font(), height: 2).Measure("A");
            AssertPoint(m.InsertionPoint(new XY(10, 10), HorizontalJustification.Right, rotationDegrees: 90), 10, 8);
        }

        [Fact]
        public void BottomUsesTheBigFontDescent()
        {
            var big = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0xA0, 0x82 }, "a", B(Vec(1, 0), 0)) },
                                          info: new[] { 20, 5, 0, 0 }));
            TextMeasure m = new TextStyle(Font(), big, height: 2).Measure("A");
            AssertPoint(m.AlignmentOffset(HorizontalJustification.Left, VerticalJustification.Bottom), 0, -0.5);
        }

        [Fact]
        public void FitAndAligned()
        {
            var style = new TextStyle(Font(), height: 1, widthFactor: 0.5);
            TextStyle fitted = style.FitBetween("A", new XY(0, 0), new XY(0, 3), HorizontalJustification.Fit, out double rotation);
            Assert.Equal(3.0, fitted.WidthFactor, 9); // "A" is 1 wide at width factor 1
            Assert.Equal(90.0, rotation, 9);
            TextStyle aligned = style.FitBetween("A", new XY(0, 0), new XY(3, 0), HorizontalJustification.Aligned, out _);
            Assert.Equal(6.0, aligned.Height, 9); // 0.5 wide at height 1 with width factor 0.5
            Assert.Equal(0.5, aligned.WidthFactor, 9);
            var backward = new TextStyle(Font(), backward: true);
            backward.FitBetween("A", new XY(0, 0), new XY(3, 0), HorizontalJustification.Fit, out double back);
            Assert.Equal(180.0, back, 9); // backward text runs the other way
            style.FitBetween("A", new XY(0, 0), new XY(-3, -3), HorizontalJustification.Fit, out double down);
            Assert.Equal(225.0, down, 9); // in [0, 360), as AutoCAD stores rotations
            Assert.Throws<ArgumentException>(() => style.FitBetween("A", new XY(0, 0), new XY(1, 0), HorizontalJustification.Center, out _));
        }

        [Fact]
        public void UnifontStyleTakesAsciiTheBigFontHasFromIt()
        {
            var main = new ShxFont(Unifont(new[] { A, Q, Space }));
            var big = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0x20, 0 }, "space", B(PenUp, Vec(2, 0), 0)) },
                                          info: new[] { 20, 0, 0, 0 }));
            var style = new TextStyle(main, big);
            Assert.Equal(new[] { new GlyphCode(big, 0x20) }, style.Encode(" "));
            Assert.Equal(new[] { new GlyphCode(main, 0xC4) }, style.Encode("Ä")); // >= 0x80: main font
        }

        [Fact]
        public void ShapesStyleTakesAMissingCodeFromTheBigFont()
        {
            var big = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0xC0, 0 }, "A grave", B(Vec(1, 0), 0)) },
                                          info: new[] { 20, 0, 0, 0 }));
            var style = new TextStyle(Font(), big);
            Assert.Equal(new[] { new GlyphCode(big, 0xC0) }, style.Encode("À"));        // the shapes font lacks 0xC0
            Assert.Equal(new[] { new GlyphCode(style.Font, 0x20) }, style.Encode(" ")); // it has its space
        }

        [Fact]
        public void RecordStartingWithZeroReadsItsSecondByteAsBelow()
        {
            var gb = new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { (byte)'A', 0 }, "A", B(Vec(1, 0), 0)) },
                                         info: new[] { 0, 64, 2, 0 }));
            Assert.Equal(64, gb.Info.Below);
            Assert.Equal(0, gb.Info.Above);
            Assert.Equal(8.0, gb.ReferenceHeight);
        }
    }
}
