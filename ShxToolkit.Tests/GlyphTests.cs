// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;

namespace ShxToolkit.Tests
{
    public class GlyphTests
    {
        private static readonly int[] Square = { PenDown, Vec(10, 0), Vec(10, 4), Vec(10, 8), Vec(10, 12) };

        private static GlyphOutline ShapesGlyph(params int[] spec) =>
            new ShxFont(Shapes(new[] { G(65, "A", spec) })).GetOutline(65)!;

        private static GlyphOutline UniGlyph(params int[] spec) =>
            new ShxFont(Unifont(new[] { G(65, "A", spec) })).GetOutline(65)!;

        internal static void AssertBox(Box? got, double minX, double minY, double maxX, double maxY, int places = 9)
        {
            Assert.NotNull(got);
            Box b = got!.Value;
            Assert.Equal(minX, b.MinX, places);
            Assert.Equal(minY, b.MinY, places);
            Assert.Equal(maxX, b.MaxX, places);
            Assert.Equal(maxY, b.MaxY, places);
        }

        [Fact]
        public void StartPointAfterAPenUpMoveCounts()
        {
            GlyphOutline g = ShapesGlyph(PenUp, Xy, -10, 5, PenDown, Xy, 15, 0, 0);
            Assert.Equal(new Box(-10, 5, 5, 5), g.Extents());
            var line = Assert.IsType<LineSegment>(Assert.Single(g.Segments));
            Assert.Equal((-10.0, 5.0, 5.0, 5.0), (line.X0, line.Y0, line.X1, line.Y1));
        }

        [Fact]
        public void OriginCounts() => Assert.Equal(new Box(0, 0, 4, 0), ShapesGlyph(Vec(4, 0), 0).Extents());

        [Fact]
        public void SquareAndEndPosition()
        {
            GlyphOutline g = ShapesGlyph(Square.Concat(new[] { PenUp, Vec(12, 0), 0 }).ToArray());
            Assert.Equal(new Box(0, 0, 10, 10), g.Extents());
            Assert.Equal(new XY(12, 0), g.End);
            Assert.Equal(12, g.Advance);
            var line = Assert.Single(g.Polylines());
            Assert.Equal(new[] { new XY(0, 0), new XY(10, 0), new XY(10, 10), new XY(0, 10), new XY(0, 0) }, line);
        }

        [Fact]
        public void PenDownMarksADot()
        {
            GlyphOutline g = ShapesGlyph(PenUp, Xy, 3, 4, PenDown, PenUp, Vec(5, 0), 0);
            Assert.Equal(new Box(3, 4, 3, 4), g.Extents());
            Assert.Null(g.InkBox()); // a dot is not ink
        }

        [Fact]
        public void PenDownMarksADotEvenWhenAlreadyDown() =>
            Assert.Equal(new Box(0, 0, 0, 0), ShapesGlyph(PenDown, PenUp, Xy, 5, 5, 0).Extents());

        [Fact]
        public void LeadingPushKeepsThePenDown() =>
            Assert.Equal(new Box(0, 0, 10, 0), ShapesGlyph(Push, Vec(10, 0), Pop, 0).Extents());

        [Fact]
        public void QuarterArcBoxIsTheChordSagittaRectangle()
        {
            GlyphOutline g = ShapesGlyph(PenDown, Oct, 8, 0x02, 0); // radius 8, from 0°, 2 octants ccw: centre (-8, 0)
            double s = 8 * (1 - Math.Cos(Math.PI / 4)) * Math.Cos(Math.PI / 4);
            AssertBox(g.Extents(), -8, 0, s, 8 + s);
            AssertBox(g.InkBox(), -8, 0, 0, 8); // the arc itself
        }

        [Fact]
        public void ArcOverHalfACircleCountsWithItsCircle()
        {
            GlyphOutline g = ShapesGlyph(PenDown, Oct, 5, 0x06, 0); // 6 octants: 270° around (-5, 0)
            AssertBox(g.Extents(), -10, -5, 0, 5);
            AssertBox(g.InkBox(), -10, -5, 0, 5);
        }

        [Fact]
        public void CountZeroIsACircleInUnifontsOnly()
        {
            int[] spec = { PenUp, Xy, 0, 5, PenDown, Oct, 5, 0x40, 0 }; // start 180°, count 0, around (5, 5)
            AssertBox(UniGlyph(spec).Extents(), 0, 0, 10, 10);
            Assert.Equal(new Box(0, 5, 0, 5), ShapesGlyph(spec).Extents()); // shapes font: only the dot
        }

        [Fact]
        public void FullCircleFromEveryStartOctant() // 2π must not round down to a point
        {
            for (int start = 0; start < 8; start++)
            {
                GlyphOutline g = UniGlyph(PenDown, Oct, 5, start << 4, 0);
                Assert.Equal(10, g.Extents()!.Value.Width, 9);
                Assert.Equal(10, g.InkBox()!.Value.Height, 9);
                Assert.True(g.Polylines()[0].Count > 60);
            }
        }

        [Fact]
        public void ArcsAreDrawnWithThePenUp()
        {
            GlyphOutline g = ShapesGlyph(PenUp, Oct, 4, 0x04, 0);
            Assert.IsType<ArcSegment>(Assert.Single(g.Segments));
        }

        [Fact]
        public void FractionalOffsetsAreWholeDegrees()
        {
            GlyphOutline g = ShapesGlyph(PenDown, Frac, 108, 0, 0, 18, 0x62, 0); // 108/256 of an octant after 270°
            var arc = (ArcSegment)g.Segments[0];
            Assert.Equal(289, arc.StartAngle * 180 / Math.PI, 9); // 270 + round(18.98)
            Assert.Equal(360, arc.EndAngle * 180 / Math.PI, 9);
        }

        [Fact]
        public void PolylineFollowsAClockwiseArcFromItsStart()
        {
            GlyphOutline g = ShapesGlyph(PenDown, Oct, 4, 0x82, 0); // radius 4, from 0°, 2 octants clockwise
            var line = g.Polylines(maxAngleDegrees: 45)[0];
            Assert.Equal(3, line.Count);
            Assert.Equal(0, line[0].X, 9);
            Assert.Equal(0, line[0].Y, 9);
            Assert.Equal(-4, line[2].X, 9);
            Assert.Equal(-4, line[2].Y, 9);
        }

        [Fact]
        public void SubshapeIsDrawnInPlace()
        {
            var font = new ShxFont(Shapes(new[] { G(66, "B", Vec(5, 0), 0), G(65, "A", Sub, 66, Vec(5, 4), 0) }));
            Assert.Equal(new Box(0, 0, 5, 5), font.GetOutline(65)!.Extents());
        }

        [Fact]
        public void GlyphsCallingEachOtherRepeatedlyAreStopped() // without a limit: 2^32 runs
        {
            var font = new ShxFont(Shapes(new[] { G(65, "A", Sub, 65, Sub, 65, Vec(1, 0), 0) }));
            Assert.Contains(font.GetOutline(65)!.Problems, p => p.Contains("subshape calls"));
        }

        // Extended big font: info height 8, width 8; subshape S (code 0x41) and glyph G (code 0x42).
        private static GlyphOutline Extended(int[] sub, int[] glyph, int[]? info = null) =>
            new ShxFont(BigFont(new[] { new BigGlyphDef(new byte[] { 0x41, 0 }, "S", B(sub)),
                                        new BigGlyphDef(new byte[] { 0x42, 0 }, "G", B(glyph)) },
                                info: info ?? new[] { 8, 0, 0, 8, 0 })).GetOutline(0x42)!;

        private static readonly int[] ExtS = { Sub, 0, 0x41, 0, 2, 3, 8, 8 }; // S at (2, 3), at the font's own size

        [Fact]
        public void ExtendedSubshapeRestoresPositionAndScaleEvenAfterExtraPops()
        {
            GlyphOutline g = Extended(new[] { PenDown, Vec(4, 0), Pop, Pop, 0 },
                                      new[] { PenUp, Vec(5, 0), PenDown }.Concat(ExtS).Concat(new[] { Vec(1, 0), 0 }).ToArray());
            Assert.Contains(g.Segments, s => s is LineSegment l && l.X0 == 5 && l.Y0 == 0 && l.X1 == 6 && l.Y1 == 0);
            Assert.Equal(new XY(6, 0), g.End);
        }

        [Fact]
        public void ExtendedSubshapeInAFontWithoutANominalSizeIsIgnored() // would scale by infinity
        {
            GlyphOutline g = Extended(new[] { PenDown, Vec(4, 0), 0 },
                                      new[] { PenDown }.Concat(ExtS).Concat(new[] { Vec(1, 0), 0 }).ToArray(),
                                      new[] { 8, 0, 0, 0, 0 });
            var line = Assert.IsType<LineSegment>(Assert.Single(g.Segments));
            Assert.Equal(1, line.X1);
            Assert.Contains(g.Problems, p => p.Contains("nominal size"));
        }

        [Fact]
        public void PenDownAfterAnExtendedSubshapeMarksTheCurrentPoint() // not the point before an earlier pop
        {
            GlyphOutline g = Extended(new[] { 0 },
                                      new[] { PenUp, Push, Xy, 5, -6, Pop }.Concat(ExtS).Concat(new[] { PenDown, 0 }).ToArray());
            Assert.Equal(new Box(0, 0, 0, 0), g.Extents());
        }

        [Fact]
        public void AScaledDownBulgeKeepsItsCentre()
        {
            Box full = ShapesGlyph(PenDown, Bulge, 100, 0, 64, 0).Extents()!.Value;
            Box small = ShapesGlyph(Div, 100, Div, 100, PenDown, Bulge, 100, 0, 64, 0).Extents()!.Value; // a chord of 0.01
            AssertBox(small, full.MinX / 10000, full.MinY / 10000, full.MaxX / 10000, full.MaxY / 10000, 12);
        }

        [Fact]
        public void SkipIgnoresTheNextCommand()
        {
            GlyphOutline g = ShapesGlyph(PenDown, Skip, Vec(9, 0), Vec(2, 4), 0);
            Assert.Equal(new Box(0, 0, 0, 2), g.Extents());
        }

        [Fact]
        public void ScaleCommandsAndBulgeArc()
        {
            // scale x2, then a half-circle bulge (127) to (4, 0): radius 4 around (4, 0) after scaling
            GlyphOutline g = ShapesGlyph(PenDown, Mul, 2, Bulge, 4, 0, 127, Div, 2, 0);
            var arc = Assert.IsType<ArcSegment>(Assert.Single(g.Segments));
            Assert.Equal(4, arc.Radius, 2);
            Assert.Equal(8, g.End.X, 9);
        }

        [Fact]
        public void MalformedDataIsReportedNotThrown()
        {
            GlyphOutline g = ShapesGlyph(PenDown, Pop, Div, 0, Sub, 99, Vec(1, 0)); // no final 0
            Assert.Contains(g.Problems, p => p.Contains("empty position stack"));
            Assert.Contains(g.Problems, p => p.Contains("divides the scale by 0"));
            Assert.Contains(g.Problems, p => p.Contains("subshape 99"));
            Assert.Contains(g.Problems, p => p.Contains("no terminating 0"));
        }

        [Fact]
        public void ZeroLengthBulgeArcIsIgnoredAndThePenStays()
        {
            var font = new ShxFont(Shapes(new[] { G(65, "A", PenDown, Bulge, 0, 0, 40, Vec(1, 0), 0) }));
            GlyphOutline g = font.GetOutline(65)!;
            Assert.Equal(new XY(1, 0), g.End);
            Assert.Equal(new Box(0, 0, 1, 0), g.Extents());
            Assert.Contains(g.Problems, p => p.Contains("degenerate arc"));
            TextMeasure m = new TextStyle(font).Measure("AA"); // the following glyph is placed normally
            Assert.Equal(0.2, m.Advance, 12);
            Assert.Equal(new Box(0, 0, 0.2, 0), m.Extents());
        }

        [Fact]
        public void AnArcTurningBackIsBoxedWithTheOneBefore()
        {
            // half circle counter-clockwise from 90° to 270°, then back clockwise: both drawn on the left, but
            // AutoCAD boxes the pair as one 360° arc, so the box takes the whole circle
            GlyphOutline g = UniGlyph(PenDown, Oct, 4, 0x24, Oct, 4, 0xE4, 0);
            AssertBox(g.Extents(), -4, -8, 4, 0);
            AssertBox(g.InkBox(), -4, -8, 0, 0); // the ink stays on the left
        }

        [Fact]
        public void ArcsTurningTheSameWayAreNotJoined()
        {
            // two quarter circles counter-clockwise (90° to 180°, then 180° to 270°), boxed one by one: each
            // chord-sagitta rectangle reaches past the circle. Joined, they would box as the half circle (-4, -8, 0, 0).
            GlyphOutline g = UniGlyph(PenDown, Oct, 4, 0x22, Oct, 4, 0x42, 0);
            double k = 2 * Math.Sqrt(2) - 2; // the x and y parts of a quarter circle's sagitta, 4 (1 - cos 45°) / √2
            AssertBox(g.Extents(), -4 - k, -8 - k, 0, k);
        }

        [Fact]
        public void ArcsAtAnInfiniteScaleAreIgnoredAndThePenStays()
        {
            // dividing the scale by 0 makes the following arcs infinite: they are skipped and the pen stays put
            foreach (int[] arc in new[] { new[] { Oct, 1, 0x12 }, new[] { Frac, 0, 0, 0, 1, 0x12 } })
            {
                var spec = new List<int> { PenDown, Vec(2, 0), Div, 0 };
                spec.AddRange(arc);
                spec.AddRange(new[] { PenDown, 0 });
                GlyphOutline g = ShapesGlyph(spec.ToArray());
                Assert.Equal(new XY(2, 0), g.End);
                Assert.Equal(new Box(0, 0, 2, 0), g.Extents());
                Assert.Contains(g.Problems, p => p.Contains("degenerate arc"));
            }
        }

        [Fact]
        public void PenDownRightAfterAPopMarksWhereThePenWas()
        {
            // push at (0,0), pen-up move to (5,-6), pop back to (0,0), pen down: the point counts at (5,-6)
            GlyphOutline g = ShapesGlyph(PenUp, Push, Xy, 5, -6, Pop, PenDown, Vec(2, 0), 0);
            AssertBox(g.Extents(), 0, -6, 5, 0);
            var line = Assert.IsType<LineSegment>(Assert.Single(g.Segments));
            Assert.Equal((0.0, 0.0, 2.0, 0.0), (line.X0, line.Y0, line.X1, line.Y1));
            // a move in between cancels it
            AssertBox(ShapesGlyph(PenUp, Push, Xy, 5, -6, Pop, Xy, 1, 0, PenDown, Vec(2, 0), 0).Extents(), 1, 0, 3, 0);
        }

        [Fact]
        public void OutlinesAreCached()
        {
            var font = new ShxFont(Shapes(new[] { G(65, "A", Vec(1, 0), 0) }));
            Assert.Same(font.GetOutline(65), font.GetOutline(65));
            Assert.Same(font.GetOutline(65), font.GetOutline(65, font)); // the font as its own main font
            Assert.Null(font.GetOutline(66));
        }
    }
}
