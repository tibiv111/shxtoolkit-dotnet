// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace ShxToolkit
{
    /// <summary>One glyph of a measured text and where it was placed.</summary>
    public sealed class PlacedGlyph
    {
        internal PlacedGlyph(ShxFont font, int code, GlyphOutline outline, XY origin, double scale)
        {
            Font = font;
            Code = code;
            Outline = outline;
            Origin = origin;
            Scale = scale;
        }

        /// <summary>The font the glyph was drawn with.</summary>
        public ShxFont Font { get; }

        /// <summary>The code of the glyph drawn ("?" for a missing character).</summary>
        public int Code { get; }

        /// <summary>What the glyph draws, in font units.</summary>
        public GlyphOutline Outline { get; }

        /// <summary>Pen position where the glyph starts, in drawing units, before width factor and slant.</summary>
        public XY Origin { get; }

        /// <summary>Drawing units per font unit.</summary>
        public double Scale { get; }
    }

    /// <summary>The kind of a line %%u, %%o or %%k draws.</summary>
    public enum TextLineKind
    {
        /// <summary>%%u: 0.2 text heights below the baseline.</summary>
        Underline,

        /// <summary>%%o: 1.2 text heights above the baseline.</summary>
        Overline,

        /// <summary>%%k: half a text height above the baseline.</summary>
        StrikeThrough,
    }

    /// <summary>
    /// A line %%u, %%o or %%k draws: a polyline through the pen positions of the characters it runs over, 0.15
    /// text heights to the left of them, at its height above each pen position (drawing units, before width
    /// factor and slant). A line over no character is a single point.
    /// </summary>
    public sealed class TextDecoration
    {
        internal TextDecoration(TextLineKind kind, IReadOnlyList<XY> points)
        {
            Kind = kind;
            Points = points;
        }

        /// <summary>Underline, overline or strike-through.</summary>
        public TextLineKind Kind { get; }

        /// <summary>The line's points, in the text frame before width factor and slant.</summary>
        public IReadOnlyList<XY> Points { get; }
    }

    /// <summary>
    /// A placed line of text. Each glyph is scaled by text height / its font's
    /// <see cref="ShxFont.ReferenceHeight"/> and starts where the previous glyph left the pen, in x and y.
    /// The width factor scales x, the oblique angle shears by its tangent, backward mirrors x at the
    /// insertion point, upside down mirrors y at the baseline; rotation and position place the result.
    /// Immutable.
    /// </summary>
    public sealed class TextMeasure
    {
        /// <summary>How far left of the pen positions the lines of %%u, %%o and %%k run, in text heights.</summary>
        internal const double LineShift = 0.15;

        private TextMeasure(TextStyle style, IReadOnlyList<PlacedGlyph> glyphs, XY end, IReadOnlyList<GlyphCode> missing,
                            IReadOnlyList<TextDecoration> decorations)
        {
            Style = style;
            Glyphs = glyphs;
            End = end;
            Missing = missing;
            Decorations = decorations;
        }

        /// <summary>The style the text was placed with.</summary>
        public TextStyle Style { get; }

        /// <summary>The drawn glyphs in order.</summary>
        public IReadOnlyList<PlacedGlyph> Glyphs { get; }

        /// <summary>Pen position after the text, in drawing units, before the width factor.</summary>
        public XY End { get; }

        /// <summary>Codes their font lacks. Each was drawn with the main font's "?" (or dropped when the main
        /// font has no "?"). A character the style has no code for (not in the code page, beyond U+FFFF in a
        /// unifont, a user-defined character) is listed with the main font and its Unicode code point; a \M+ code
        /// that is no character, in a style without a big font, with its four hex digits.</summary>
        public IReadOnlyList<GlyphCode> Missing { get; }

        /// <summary>The lines of %%u, %%o and %%k (empty for a text without them).</summary>
        public IReadOnlyList<TextDecoration> Decorations { get; }

        /// <summary>Distance from the insertion point to where the next character would start
        /// (width factor applied).</summary>
        public double Advance => End.X * Style.WidthFactor;

        /// <summary>
        /// AutoCAD's box of the text (DBText.GeometricExtents with the insertion point at
        /// <paramref name="position"/>): the box of the unslanted text, its four corners slanted, mirrored
        /// and rotated, then boxed again. Looser than the ink when slanted or rotated. Null when nothing is drawn.
        /// </summary>
        public Box? Extents(double rotationDegrees = 0.0, XY position = default) =>
            CornerBox(TextBox(), rotationDegrees, position);

        /// <summary>
        /// The box of the unslanted text in drawing units, width factor applied, before slant, mirroring and
        /// rotation: the box <see cref="Extents"/> starts from. Null when nothing is drawn. With a line (%%u, %%o,
        /// %%k) it holds the line, and a glyph of a unifont that draws nothing (such as a space) counts with its cell.
        /// </summary>
        public Box? TextBox()
        {
            double w = Style.WidthFactor;
            var points = new List<XY>();
            foreach (PlacedGlyph g in Glyphs)
            {
                XY[] own = g.Outline.ExtentPoints;
                if (own.Length == 0 && Decorations.Count > 0 && g.Font.Kind == ShxFontKind.Unifont)
                {
                    own = new[] { new XY(0.0, 0.0), g.Outline.End }; // the whole cell
                }
                foreach (XY p in own) points.Add(new XY(w * (g.Origin.X + g.Scale * p.X), g.Origin.Y + g.Scale * p.Y));
            }
            foreach (TextDecoration line in Decorations)
            {
                foreach (XY p in line.Points) points.Add(new XY(w * p.X, p.Y));
            }
            return ShxMath.BoundingBox(points);
        }

        /// <summary>Tight box of the drawn lines and arcs after every transformation (pen-down points are
        /// not ink), or null when nothing is drawn.</summary>
        public Box? InkBox(double rotationDegrees = 0.0, XY position = default)
        {
            var points = new List<XY>();
            foreach (PlacedGlyph g in Glyphs)
            {
                ShxMath.AddInkPoints(g.Outline.Segments, GlyphMap(g, rotationDegrees, position), points);
            }
            foreach (IReadOnlyList<XY> line in DecorationLines(rotationDegrees, position)) points.AddRange(line);
            return ShxMath.BoundingBox(points);
        }

        /// <summary>The line cell: 0 .. advance, from the main font's -below to +above (= height),
        /// transformed like <see cref="Extents"/>.</summary>
        public Box LineBox(double rotationDegrees = 0.0, XY position = default)
        {
            FontInfo info = Style.Font.Info;
            double s = Style.Height / Style.Font.ReferenceHeight;
            double advance = Advance;
            var box = new Box(advance < 0.0 ? advance : 0.0, -info.Below * s, advance > 0.0 ? advance : 0.0,
                              info.Above * s);
            return CornerBox(box, rotationDegrees, position)!.Value;
        }

        /// <summary>The drawn text as polylines in drawing units; arcs become chords of at most
        /// <paramref name="maxAngleDegrees"/>.</summary>
        public IReadOnlyList<IReadOnlyList<XY>> Lines(double rotationDegrees = 0.0, XY position = default,
                                                      double maxAngleDegrees = 5.0)
        {
            var lines = new List<IReadOnlyList<XY>>();
            foreach (PlacedGlyph g in Glyphs)
            {
                lines.AddRange(ShxMath.Polylines(g.Outline.Segments, GlyphMap(g, rotationDegrees, position),
                                                 maxAngleDegrees));
            }
            lines.AddRange(DecorationLines(rotationDegrees, position));
            return lines.AsReadOnly();
        }

        private List<IReadOnlyList<XY>> DecorationLines(double rotationDegrees, XY position)
        {
            Linear(rotationDegrees, Style.WidthFactor, out double a, out double b, out double c, out double d);
            var lines = new List<IReadOnlyList<XY>>();
            foreach (TextDecoration line in Decorations)
            {
                if (line.Points.Count < 2) continue; // a line over no character is a point: in AutoCAD's box only
                var mapped = new List<XY>(line.Points.Count);
                foreach (XY p in line.Points) mapped.Add(new XY(a * p.X + b * p.Y + position.X, c * p.X + d * p.Y + position.Y));
                lines.Add(mapped.AsReadOnly());
            }
            return lines;
        }

        // ------------------------------------------------------------------ justification
        /// <summary>
        /// The box AutoCAD justifies the text by, in drawing units before slant, mirroring and rotation: the
        /// extent points of the glyphs that draw something, the pen positions where glyphs that draw nothing
        /// (such as spaces) start and end, and the points of the %%u, %%o and %%k lines. Null for an empty text.
        /// </summary>
        public Box? JustificationBox()
        {
            double w = Style.WidthFactor;
            var points = new List<XY>();
            foreach (PlacedGlyph g in Glyphs)
            {
                XY[] own = g.Outline.ExtentPoints;
                if (own.Length == 0) own = new[] { new XY(0.0, 0.0), g.Outline.End }; // the whole cell
                foreach (XY p in own) points.Add(new XY(w * (g.Origin.X + g.Scale * p.X), g.Origin.Y + g.Scale * p.Y));
            }
            foreach (TextDecoration line in Decorations)
                foreach (XY p in line.Points) points.Add(new XY(w * p.X, p.Y));
            return ShxMath.BoundingBox(points);
        }

        /// <summary>
        /// Where AutoCAD puts the alignment point relative to the insertion point, in drawing units before
        /// rotation. For <see cref="HorizontalJustification.Middle"/> the vertical mode is ignored; for aligned
        /// and fit text the insertion point is the first point, so the offset is 0. Mirroring reverses it.
        /// </summary>
        public XY AlignmentOffset(HorizontalJustification horizontal,
                                  VerticalJustification vertical = VerticalJustification.Baseline)
        {
            Box box = JustificationBox() ?? new Box(0, 0, 0, 0);
            double dx = horizontal switch
            {
                HorizontalJustification.Center => (box.MinX + box.MaxX) / 2,
                HorizontalJustification.Middle => (box.MinX + box.MaxX) / 2,
                HorizontalJustification.Right => box.MaxX,
                _ => 0.0,
            };
            double dy;
            if (horizontal == HorizontalJustification.Middle)
            {
                dy = (box.MinY + box.MaxY) / 2;
            }
            else if (horizontal == HorizontalJustification.Aligned || horizontal == HorizontalJustification.Fit
                     || vertical == VerticalJustification.Baseline)
            {
                dy = 0.0;
            }
            else if (vertical == VerticalJustification.Bottom)
            {
                ShxFont descent = Style.BigFont ?? Style.Font; // the big font's descent when the style has one
                dy = -descent.Info.Below * Style.Height / descent.ReferenceHeight;
            }
            else
            {
                dy = vertical == VerticalJustification.Middle ? Style.Height / 2 : Style.Height;
            }
            return new XY(Style.Backward ? -dx : dx, Style.UpsideDown ? -dy : dy);
        }

        /// <summary>
        /// The insertion point (DBText.Position) AutoCAD gives the text justified at
        /// <paramref name="alignmentPoint"/>. For aligned and fit text it is the first point; use
        /// <see cref="TextStyle.FitBetween"/> for their size.
        /// </summary>
        public XY InsertionPoint(XY alignmentPoint, HorizontalJustification horizontal,
                                 VerticalJustification vertical = VerticalJustification.Baseline,
                                 double rotationDegrees = 0.0)
        {
            XY d = AlignmentOffset(horizontal, vertical);
            double r = ShxMath.Radians(rotationDegrees);
            double cr = Math.Cos(r), sr = Math.Sin(r);
            return new XY(alignmentPoint.X - (cr * d.X - sr * d.Y), alignmentPoint.Y - (sr * d.X + cr * d.Y));
        }

        internal static TextMeasure Place(TextStyle style, IEnumerable<GlyphCode> codes,
                                          IReadOnlyList<TextEncoder.LineRun>? lines = null)
        {
            var placed = new List<PlacedGlyph>();
            var missing = new List<GlyphCode>();
            var pens = new List<XY>(); // the pen position before each code, then after the last
            double x = 0.0, y = 0.0;
            foreach (GlyphCode gc in codes)
            {
                pens.Add(new XY(x, y));
                ShxFont font = gc.Font ?? throw new ArgumentException("a glyph code has no font", nameof(codes));
                // a character without a code: drawn as "?", listed by its own code
                if (gc.Unconverted is int character) missing.Add(new GlyphCode(style.Font, character));
                GlyphOutline? outline = font.GetOutline(gc.Code, style.Font);
                if (outline == null)
                {
                    if (gc.Unconverted == null) missing.Add(gc); // an unconverted character is listed above
                    font = style.Font;
                    outline = font.GetOutline(TextEncoder.Question);
                    if (outline == null) continue;
                }
                double s = style.Height / font.ReferenceHeight;
                placed.Add(new PlacedGlyph(font, outline.Code, outline, new XY(x, y), s));
                x += s * outline.End.X;
                y += s * outline.End.Y;
            }
            pens.Add(new XY(x, y));
            // A line runs through the pen positions of its characters, shifted left, at its height above the pen;
            // a line over no character is a point.
            var decorations = new List<TextDecoration>();
            double h = style.Height;
            foreach (TextEncoder.LineRun run in lines ?? Array.Empty<TextEncoder.LineRun>())
            {
                double above = run.Kind switch
                {
                    TextLineKind.Underline => -0.2,
                    TextLineKind.Overline => 1.2,
                    _ => 0.5,
                };
                var points = new List<XY>();
                for (int k = run.First; k <= run.End && k < pens.Count; k++)
                {
                    points.Add(new XY(pens[k].X - LineShift * h, pens[k].Y + above * h));
                }
                decorations.Add(new TextDecoration(run.Kind, points.AsReadOnly()));
            }
            return new TextMeasure(style, placed.AsReadOnly(), new XY(x, y), missing.AsReadOnly(), decorations.AsReadOnly());
        }

        // ------------------------------------------------------------------ transformations
        /// <summary>2×2 map of text-space (x, y) after the width factor <paramref name="width"/>:
        /// slant, mirror, rotate.</summary>
        private void Linear(double rotationDegrees, double width, out double a, out double b, out double c, out double d)
        {
            double k = Math.Tan(ShxMath.Radians(Style.ObliqueDegrees));
            double mx = Style.Backward ? -1.0 : 1.0;
            double my = Style.UpsideDown ? -1.0 : 1.0;
            double cr = Math.Cos(ShxMath.Radians(rotationDegrees)), sr = Math.Sin(ShxMath.Radians(rotationDegrees));
            // [[mx, 0], [0, my]] · [[width, k], [0, 1]] = [[mx·width, mx·k], [0, my]], then the rotation
            double a0 = mx * width, b0 = mx * k, c0 = 0.0, d0 = my;
            a = cr * a0 - sr * c0;
            b = cr * b0 - sr * d0;
            c = sr * a0 + cr * c0;
            d = sr * b0 + cr * d0;
        }

        private Affine GlyphMap(PlacedGlyph g, double rotationDegrees, XY position)
        {
            Linear(rotationDegrees, Style.WidthFactor, out double a, out double b, out double c, out double d);
            double ox = g.Origin.X, oy = g.Origin.Y;
            return new Affine(a * g.Scale, b * g.Scale, c * g.Scale, d * g.Scale,
                              a * ox + b * oy + position.X, c * ox + d * oy + position.Y);
        }

        private Box? CornerBox(Box? box, double rotationDegrees, XY position)
        {
            if (box == null) return null;
            Box bx = box.Value;
            Linear(rotationDegrees, 1.0, out double a, out double b, out double c, out double d); // already in width-factor space
            var corners = new[]
            {
                new XY(bx.MinX, bx.MinY), new XY(bx.MaxX, bx.MinY), new XY(bx.MaxX, bx.MaxY), new XY(bx.MinX, bx.MaxY),
            };
            var mapped = new List<XY>(4);
            foreach (XY p in corners) mapped.Add(new XY(a * p.X + b * p.Y + position.X, c * p.X + d * p.Y + position.Y));
            return ShxMath.BoundingBox(mapped);
        }
    }
}
