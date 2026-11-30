// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace ShxToolkit
{
    /// <summary>
    /// What a glyph draws, in font units: lines and arcs in drawing order, the points where the pen is put
    /// down, and the pen position at the end (where the next glyph starts). Immutable.
    /// </summary>
    /// <remarks>
    /// Two boxes:
    /// <list type="bullet">
    /// <item><see cref="Extents"/>: AutoCAD's box. Line end points and pen-down points count; an arc counts
    /// with the rectangle of its chord and sagitta (up to 180°) or its full circle's box (more than 180°).</item>
    /// <item><see cref="InkBox"/>: the tight box of the drawn lines and arcs (pen-down points are not ink).</item>
    /// </list>
    /// </remarks>
    public sealed class GlyphOutline
    {
        private XY[]? extentPoints;

        private GlyphOutline(int code, IReadOnlyList<Segment> segments, IReadOnlyList<XY> dots, XY end,
                             IReadOnlyList<string> problems)
        {
            Code = code;
            Segments = segments;
            Dots = dots;
            End = end;
            Problems = problems;
        }

        /// <summary>The glyph's code (see <see cref="Glyph.Code"/>).</summary>
        public int Code { get; }

        /// <summary>Drawn lines and arcs, in drawing order.</summary>
        public IReadOnlyList<Segment> Segments { get; }

        /// <summary>Points where the pen was put down.</summary>
        public IReadOnlyList<XY> Dots { get; }

        /// <summary>The pen position after the glyph: the next glyph of a text starts there.</summary>
        public XY End { get; }

        /// <summary>The horizontal advance (<see cref="End"/>.X).</summary>
        public double Advance => End.X;

        /// <summary>Problems found while interpreting the glyph (malformed data).</summary>
        public IReadOnlyList<string> Problems { get; }

        /// <summary>AutoCAD's box of the glyph in font units, or null when it draws nothing.</summary>
        public Box? Extents() => ShxMath.BoundingBox(ExtentPoints);

        /// <summary>Tight box of the drawn lines and arcs in font units, or null when nothing is drawn.</summary>
        public Box? InkBox()
        {
            var points = new List<XY>();
            ShxMath.AddInkPoints(Segments, Affine.Identity, points);
            return ShxMath.BoundingBox(points);
        }

        /// <summary>The drawn lines as polylines in font units; arcs become chords of at most
        /// <paramref name="maxAngleDegrees"/>.</summary>
        public IReadOnlyList<IReadOnlyList<XY>> Polylines(double maxAngleDegrees = 5.0) =>
            ShxMath.Polylines(Segments, Affine.Identity, maxAngleDegrees);

        /// <summary>Every point AutoCAD's box of the glyph is made of, in font units.</summary>
        internal XY[] ExtentPoints
        {
            get
            {
                XY[]? points = extentPoints;
                if (points == null)
                {
                    var list = new List<XY>(Dots);
                    foreach (Segment s in BoxedSegments(Segments))
                    {
                        if (s is LineSegment line)
                        {
                            list.Add(line.Start);
                            list.Add(line.End);
                        }
                        else
                        {
                            ShxMath.AddArcExtentPoints((ArcSegment)s, list);
                        }
                    }
                    points = list.ToArray();
                    extentPoints = points; // computed once; a race only computes the same array twice
                }
                return points;
            }
        }

        /// <summary>
        /// The segments as AutoCAD boxes them: an arc that turns back along the previous arc (same circle, the
        /// other direction, starting where that one ends) is joined to it, and the joined arc's sweep is the
        /// sum of both sweeps (two half circles make a full circle). A joined arc is not joined again.
        /// </summary>
        internal static List<Segment> BoxedSegments(IReadOnlyList<Segment> segments)
        {
            var result = new List<Segment>(segments.Count);
            bool joinable = false; // the last segment is an arc of the glyph, not a joined pair
            foreach (Segment s in segments)
            {
                if (joinable && s is ArcSegment arc && result[result.Count - 1] is ArcSegment prev
                    && prev.Clockwise != arc.Clockwise && Math.Abs(prev.CenterX - arc.CenterX) < 1e-9
                    && Math.Abs(prev.CenterY - arc.CenterY) < 1e-9 && Math.Abs(prev.Radius - arc.Radius) < 1e-9
                    && Math.Abs(Math.IEEERemainder(prev.EndAngle - arc.StartAngle, ShxMath.TwoPi)) < 1e-9)
                {
                    double total = Math.Min(prev.Sweep + arc.Sweep, ShxMath.TwoPi);
                    double end = prev.Clockwise ? prev.StartAngle - total : prev.StartAngle + total;
                    result[result.Count - 1] = new ArcSegment(prev.CenterX, prev.CenterY, prev.Radius, prev.StartAngle,
                                                              end, prev.Clockwise);
                    joinable = false;
                }
                else
                {
                    result.Add(s);
                    joinable = true;
                }
            }
            return result;
        }

        /// <summary>Interprets a glyph. <paramref name="mainFont"/>: for a big font, the text style's main font,
        /// which supplies subshapes the big font lacks, at the main font's size.</summary>
        internal static GlyphOutline Create(ShxFont font, Glyph glyph, ShxFont? mainFont)
        {
            double scale = mainFont != null ? font.ReferenceHeight / mainFont.ReferenceHeight : 1.0;
            var it = new ShapeInterpreter(font, mainFont, scale);
            it.Run(glyph.SpecBytes);
            return new GlyphOutline(glyph.Code, it.Segments.AsReadOnly(), it.Dots.AsReadOnly(), new XY(it.X, it.Y),
                                    it.Problems.AsReadOnly());
        }
    }
}
