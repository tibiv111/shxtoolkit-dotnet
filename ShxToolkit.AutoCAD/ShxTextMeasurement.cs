// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ShxToolkit.AutoCAD
{
    /// <summary>Which box of a text to report.</summary>
    public enum TextBoxKind
    {
        /// <summary>AutoCAD's box: the corners of the unslanted text box, slanted, mirrored and rotated. As a
        /// box in WCS it is DBText.GeometricExtents.</summary>
        Extents,

        /// <summary>The tight box of the drawn lines and arcs, in the text's rotated frame.</summary>
        Ink,

        /// <summary>The box AutoCAD justifies the text by: the drawn glyphs plus the whole cells of blank
        /// glyphs (leading and trailing spaces count). Slanted, mirrored and rotated like Extents.</summary>
        Justification,
    }

    /// <summary>Options for measuring text entities.</summary>
    public sealed class ShxMeasureOptions
    {
        /// <summary>The options used when a method gets none (null): a new instance each time.</summary>
        internal static ShxMeasureOptions Default => new ShxMeasureOptions();

        /// <summary>The code page to measure with (e.g. 1252, 932; one of <see cref="CodePages.Supported"/>).
        /// Null: the one AutoCAD measures with, SYSCODEPAGE (the system's; also for drawings saved with another
        /// code page), or 1252 when that is not supported.</summary>
        public int? CodePage { get; set; }

        /// <summary>The font map: substitutes for fonts by file name. Null: AutoCAD's active font map (the file
        /// the FONTMAP system variable names, read again when it changes). <see cref="ShxFontMap.Empty"/>: none.</summary>
        public ShxFontMap? FontMap { get; set; }

        /// <summary>The font used when a style's font cannot be found. Null: the FONTALT system variable.
        /// An empty string: no substitute.</summary>
        public string? FontAlternate { get; set; }

        /// <summary>
        /// A style whose big font cannot be found or read: AutoCAD 2026 gives its texts no extents. False (the
        /// default): such a text is not measured (the Try methods return false with a reason). True: it is
        /// measured with the main font only, and <see cref="ShxTextMeasurement.BigFontMissing"/> is set.
        /// </summary>
        public bool IgnoreMissingBigFont { get; set; }

        /// <summary>
        /// AutoCAD keeps a \M+ code that is no character of its code page as a session slot (U+E800-U+E8FF).
        /// False (the default): nothing is looked up; the slot characters are measured as they are (usually as "?")
        /// and <see cref="ShxTextMeasurement.HasUnresolvedCodes"/> is set. True: such a code is found by writing a
        /// small DXF file to the temporary folder (deleted afterwards) and reading it back, with the working
        /// database switched for that moment; the text is then measured as AutoCAD draws it.
        /// </summary>
        public bool ReadSessionCodes { get; set; }
    }

    /// <summary>
    /// A text entity measured with its SHX fonts: the text as AutoCAD places it, and boxes in WCS.
    /// </summary>
    public sealed class ShxTextMeasurement
    {
        private readonly Matrix3d planeToWorld;
        private readonly Point3d originInPlane;

        internal ShxTextMeasurement(TextMeasure measure, string text, Point3d position, Vector3d normal, double rotation,
                                    string fontPath, string? bigFontPath, bool substituted, bool mapped,
                                    bool unresolved, bool bigFontMissing)
        {
            BigFontMissing = bigFontMissing;
            FontMapped = mapped;
            HasUnresolvedCodes = unresolved;
            Measure = measure;
            Text = text;
            Position = position;
            Normal = normal;
            Rotation = rotation;
            FontPath = fontPath;
            BigFontPath = bigFontPath;
            FontSubstituted = substituted;
            planeToWorld = Matrix3d.PlaneToWorld(normal);
            originInPlane = position.TransformBy(planeToWorld.Inverse());
        }

        /// <summary>The placed text in its own frame (drawing units, insertion point at the origin).</summary>
        public TextMeasure Measure { get; }

        /// <summary>Whether the style's big font could not be found or read and the text was measured without it
        /// (only with <see cref="ShxMeasureOptions.IgnoreMissingBigFont"/>).</summary>
        public bool BigFontMissing { get; }

        /// <summary>The text that was measured (an attribute definition's tag; a session slot as its \M+ code).</summary>
        public string Text { get; }

        /// <summary>The insertion point (WCS).</summary>
        public Point3d Position { get; }

        /// <summary>The text's plane normal.</summary>
        public Vector3d Normal { get; }

        /// <summary>Rotation in radians, in the text's plane.</summary>
        public double Rotation { get; }

        /// <summary>The main font file used.</summary>
        public string FontPath { get; }

        /// <summary>The big font file used, or null.</summary>
        public string? BigFontPath { get; }

        /// <summary>Whether the style's font was not found and the alternate font (FONTALT) was used.</summary>
        public bool FontSubstituted { get; }

        /// <summary>Whether the font map replaced the style's font or big font.</summary>
        public bool FontMapped { get; }

        /// <summary>
        /// Whether the text holds a private-use character U+E800-U+E8FF whose \M+ code could not be found. AutoCAD
        /// keeps a \M+ code that is no character of its code page as such a character, from a table of the
        /// session; the library reads that table back (through a temporary DXF file) and measures the code. When
        /// that fails (the temporary file cannot be written), the character is measured as "?". Also true for a
        /// slot that was free at the last reading less than a second ago (it is measured as free).
        /// </summary>
        public bool HasUnresolvedCodes { get; }

        /// <summary>Characters the fonts lack (drawn as "?").</summary>
        public IReadOnlyList<GlyphCode> Missing => Measure.Missing;

        /// <summary>The four corners of a box in WCS: bottom left, bottom right, top right, top left (in the
        /// text's own frame). Null for a text that draws nothing.</summary>
        public Point3d[]? Corners(TextBoxKind kind = TextBoxKind.Extents)
        {
            if (kind == TextBoxKind.Ink)
            {
                Box? ink = Measure.InkBox(); // already slanted and mirrored; only rotation and placement follow
                if (ink == null) return null;
                Box b = ink.Value;
                // Corner order in the text's own frame: a mirrored axis runs the other way.
                double left = Measure.Style.Backward ? b.MaxX : b.MinX, right = Measure.Style.Backward ? b.MinX : b.MaxX;
                double bottom = Measure.Style.UpsideDown ? b.MaxY : b.MinY, top = Measure.Style.UpsideDown ? b.MinY : b.MaxY;
                return new[] { World(left, bottom), World(right, bottom), World(right, top), World(left, top) };
            }
            Box? flat = kind == TextBoxKind.Justification ? Measure.JustificationBox() : Measure.TextBox();
            if (flat == null) return null;
            Box f = flat.Value;
            return new[]
            {
                Slanted(f.MinX, f.MinY), Slanted(f.MaxX, f.MinY), Slanted(f.MaxX, f.MaxY), Slanted(f.MinX, f.MaxY),
            };
        }

        /// <summary>The box in WCS (for <see cref="TextBoxKind.Extents"/>: DBText.GeometricExtents). Null for
        /// a text that draws nothing.</summary>
        public Extents3d? Extents(TextBoxKind kind = TextBoxKind.Extents)
        {
            Point3d[]? corners = Corners(kind);
            if (corners == null) return null;
            var extents = new Extents3d(corners[0], corners[0]);
            for (int i = 1; i < corners.Length; i++) extents.AddPoint(corners[i]);
            return extents;
        }

        /// <summary>The box's size along the text (drawing units).</summary>
        public double Width(TextBoxKind kind = TextBoxKind.Justification)
        {
            Box? box = FrameBox(kind);
            return box?.Width ?? 0.0;
        }

        /// <summary>The box's size across the text (drawing units).</summary>
        public double Height(TextBoxKind kind = TextBoxKind.Extents)
        {
            Box? box = FrameBox(kind);
            return box?.Height ?? 0.0;
        }

        /// <summary>A point given in the text's frame (before slant, mirroring and rotation) in WCS.</summary>
        public Point3d TextToWorld(double x, double y) => Slanted(x, y);

        private Box? FrameBox(TextBoxKind kind) => kind switch
        {
            TextBoxKind.Ink => Measure.InkBox(),
            TextBoxKind.Justification => Measure.JustificationBox(),
            _ => Measure.TextBox(),
        };

        /// <summary>Text frame (width factor applied, unslanted) to WCS: slant, mirror, rotate, place.</summary>
        private Point3d Slanted(double x, double y)
        {
            TextStyle st = Measure.Style;
            double k = Math.Tan(st.ObliqueDegrees * Math.PI / 180.0);
            double u = (st.Backward ? -1.0 : 1.0) * (x + k * y);
            double v = (st.UpsideDown ? -1.0 : 1.0) * y;
            return World(u, v);
        }

        /// <summary>The frame after slant and mirroring to WCS: rotate, place.</summary>
        private Point3d World(double u, double v)
        {
            double cr = Math.Cos(Rotation), sr = Math.Sin(Rotation);
            var inPlane = new Point3d(cr * u - sr * v + originInPlane.X, sr * u + cr * v + originInPlane.Y, originInPlane.Z);
            return inPlane.TransformBy(planeToWorld);
        }
    }

    /// <summary>Where AutoCAD places a justified text: its insertion point and, for aligned and fit text, the
    /// height or width factor it gets.</summary>
    public sealed class TextPlacement
    {
        internal TextPlacement(Point3d position, double height, double widthFactor, double rotation)
        {
            Position = position;
            Height = height;
            WidthFactor = widthFactor;
            Rotation = rotation;
        }

        /// <summary>The insertion point (DBText.Position), WCS.</summary>
        public Point3d Position { get; }

        /// <summary>The text height.</summary>
        public double Height { get; }

        /// <summary>The width factor.</summary>
        public double WidthFactor { get; }

        /// <summary>The rotation in radians.</summary>
        public double Rotation { get; }
    }

    /// <summary>The font metrics of a text at its height (drawing units).</summary>
    public sealed class ShxFontMetrics
    {
        internal ShxFontMetrics(double ascent, double descent, double? xHeight, string fontPath, string? bigFontPath)
        {
            Ascent = ascent;
            Descent = descent;
            XHeight = xHeight;
            FontPath = fontPath;
            BigFontPath = bigFontPath;
        }

        /// <summary>Above the baseline: the font's "above" value at the text height (the text height itself).</summary>
        public double Ascent { get; }

        /// <summary>Below the baseline: the font's "below" value at the text height (the big font's when the
        /// style has one, as AutoCAD uses it for bottom justification).</summary>
        public double Descent { get; }

        /// <summary>The top of the ink of "x", or null when the font has no "x".</summary>
        public double? XHeight { get; }

        /// <summary><see cref="Ascent"/> + <see cref="Descent"/>.</summary>
        public double TotalHeight => Ascent + Descent;

        /// <summary>The main font file.</summary>
        public string FontPath { get; }

        /// <summary>The big font file, or null.</summary>
        public string? BigFontPath { get; }
    }
}
