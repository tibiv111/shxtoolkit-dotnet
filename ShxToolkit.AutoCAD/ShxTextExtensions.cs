// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ShxToolkit.AutoCAD
{
    /// <summary>
    /// Measuring single-line text entities (DBText, AttributeReference, AttributeDefinition) with their SHX
    /// fonts, the way AutoCAD does. The entity is only read (it may be open for read; it is never upgraded),
    /// so this works in the open drawing and in drawings read with ReadDwgFile.
    /// </summary>
    /// <remarks>
    /// Fonts are found like AutoCAD finds them (FindFile with the drawing; FONTALT when missing) and cached
    /// per file. Text in a TrueType style, and multi-line attributes, are not measured: the Try methods return
    /// false and the others null or an empty result.
    /// </remarks>
    public static class ShxTextExtensions
    {
        /// <summary>Measures the text with its SHX fonts. False (with a reason) for TrueType styles,
        /// multi-line attributes, texts without a database or fonts that cannot be found.</summary>
        public static bool TryMeasureShx(this DBText text, out ShxTextMeasurement? measurement, out string reason,
                                         ShxMeasureOptions? options = null)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            options ??= ShxMeasureOptions.Default;
            measurement = null;
            if (text is AttributeReference { IsMTextAttribute: true } || text is AttributeDefinition { IsMTextAttributeDefinition: true })
            {
                reason = "multi-line attributes are not measured";
                return false;
            }
            Database? db = text.Database;
            if (db == null)
            {
                reason = "the text is not in a database";
                return false;
            }
            return TryMeasure(text, db, options, out measurement, out reason);
        }

        /// <summary>Measures a DBText whose fonts are found as for <paramref name="findDb"/> (the user's drawing
        /// for the pieces of an MText exploded in a scratch database).</summary>
        internal static bool TryMeasure(DBText text, Database findDb, ShxMeasureOptions options,
                                        out ShxTextMeasurement? measurement, out string reason)
        {
            measurement = null;
            StyleFonts? fonts = FontResolver.Resolve(text.Database, text.TextStyleId, findDb, options, out reason);
            if (fonts == null) return false;

            // Without a big font, AutoCAD draws a literal \M+ code of the stored text as its characters. A \M+
            // code AutoCAD keeps as a session slot (U+E800-U+E8FF) is measured by its code again.
            string shown = GetDisplayText(text);
            if (fonts.BigFont == null) shown = SessionCodes.Literal(shown);
            bool unresolved = false;
            if (SessionCodes.Contains(shown))
            {
                shown = SessionCodes.Resolve(shown, options.ReadSessionCodes, out bool complete);
                unresolved = !complete;
            }
            TextMeasure measure;
            try
            {
                var style = new TextStyle(fonts.Font, fonts.BigFont, text.Height, text.WidthFactor,
                                          text.Oblique * 180.0 / Math.PI, text.IsMirroredInX, text.IsMirroredInY,
                                          FontResolver.CodePage(options));
                measure = style.Measure(shown);
            }
            catch (Exception e) when (e is NotSupportedException || e is System.IO.InvalidDataException)
            {
                reason = e.Message; // the code page is not supported, or its table is missing or damaged
                return false;
            }
            measurement = new ShxTextMeasurement(measure, shown, text.Position, text.Normal, text.Rotation,
                                                 fonts.FontPath, fonts.BigFontPath, fonts.Substituted, fonts.Mapped,
                                                 unresolved, fonts.BigFontMissing);
            reason = "";
            return true;
        }

        /// <summary>The measurement, or null when the text cannot be measured (see <see cref="TryMeasureShx"/>).</summary>
        public static ShxTextMeasurement? MeasureShx(this DBText text, ShxMeasureOptions? options = null) =>
            text.TryMeasureShx(out ShxTextMeasurement? m, out _, options) ? m : null;

        /// <summary>
        /// The box of the text in WCS. <see cref="TextBoxKind.Extents"/> (the default) is what
        /// DBText.GeometricExtents returns. Null when the text cannot be measured or draws nothing.
        /// </summary>
        public static Extents3d? TextExtents(this DBText text, TextBoxKind kind = TextBoxKind.Extents,
                                             ShxMeasureOptions? options = null) =>
            text.MeasureShx(options)?.Extents(kind);

        /// <summary>
        /// The four corners of the text's box in WCS, in the order bottom left, bottom right, top right, top
        /// left (in the text's own frame). With <paramref name="exactBounds"/> false, the four corners of the
        /// bottom face of the WCS box of those points instead (a 2D box at the box's lowest Z). Empty when the
        /// text cannot be measured or draws nothing.
        /// </summary>
        public static Point3dCollection TextBoundary(this DBText text, bool exactBounds = true,
                                                     TextBoxKind kind = TextBoxKind.Extents, ShxMeasureOptions? options = null)
        {
            var result = new Point3dCollection();
            ShxTextMeasurement? m = text.MeasureShx(options);
            if (m == null) return result;
            if (exactBounds)
            {
                Point3d[]? corners = m.Corners(kind);
                if (corners != null) foreach (Point3d p in corners) result.Add(p);
                return result;
            }
            Extents3d? e = m.Extents(kind);
            if (e == null) return result;
            Point3d a = e.Value.MinPoint, b = e.Value.MaxPoint;
            result.Add(a);
            result.Add(new Point3d(b.X, a.Y, a.Z));
            result.Add(new Point3d(b.X, b.Y, a.Z));
            result.Add(new Point3d(a.X, b.Y, a.Z));
            return result;
        }

        /// <summary>
        /// The text's width along its baseline, in drawing units. By default the justification box, which
        /// counts leading and trailing spaces, the width AutoCAD centers and right-aligns by. 0 when the text
        /// cannot be measured.
        /// </summary>
        public static double TextWidth(this DBText text, TextBoxKind kind = TextBoxKind.Justification,
                                       ShxMeasureOptions? options = null) =>
            text.MeasureShx(options)?.Width(kind) ?? 0.0;

        /// <summary>The text AutoCAD displays: an attribute definition's tag, otherwise TextString (fields are
        /// already evaluated there). Codes such as %%d stay as they are; the measurement interprets them.</summary>
        public static string GetDisplayText(this DBText text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return text is AttributeDefinition definition ? definition.Tag ?? "" : text.TextString ?? "";
        }

        /// <summary>The font metrics at the text's height, or null when the text cannot be measured.</summary>
        public static ShxFontMetrics? GetShxFontMetrics(this DBText text, ShxMeasureOptions? options = null)
        {
            ShxTextMeasurement? m = text.MeasureShx(options);
            if (m == null) return null;
            TextStyle st = m.Measure.Style;
            ShxFont descentFont = st.BigFont ?? st.Font;
            double descent = descentFont.Info.Below * st.Height / descentFont.ReferenceHeight;
            // "x" upright: neither slanted nor mirrored, so its top is the x-height whatever the text's settings
            Box? x = new TextStyle(st.Font, st.BigFont, st.Height, st.WidthFactor, 0.0, false, false, st.CodePage)
                .Measure("x").InkBox();
            double? xHeight = st.Font.Lookup('x') != null && x != null ? x.Value.MaxY : (double?)null;
            return new ShxFontMetrics(st.Height, descent, xHeight, m.FontPath, m.BigFontPath);
        }

        /// <summary>
        /// Where AutoCAD places the text for its justification and alignment point, computed from the
        /// measured text (AdjustAlignment is not needed, and works for "Middle" text, which the API cannot
        /// place). For aligned and fit text the insertion point stays and height or width factor and rotation
        /// follow from the two points. False when the text cannot be measured.
        /// </summary>
        public static bool TryGetJustifiedPlacement(this DBText text, out TextPlacement? placement,
                                                    ShxMeasureOptions? options = null)
        {
            placement = null;
            if (!text.TryMeasureShx(out ShxTextMeasurement? m, out _, options) || m == null) return false;
            HorizontalJustification h = Horizontal(text.HorizontalMode);
            VerticalJustification v = Vertical(text.VerticalMode);
            if (h == HorizontalJustification.Left && v == VerticalJustification.Baseline)
            {
                placement = new TextPlacement(text.Position, text.Height, text.WidthFactor, text.Rotation);
                return true;
            }
            Matrix3d toPlane = Matrix3d.WorldToPlane(text.Normal);
            Point3d first = text.Position.TransformBy(toPlane);
            Point3d alignment = text.AlignmentPoint.TransformBy(toPlane);
            TextStyle style = m.Measure.Style;
            if (h == HorizontalJustification.Aligned || h == HorizontalJustification.Fit)
            {
                TextStyle fitted = style.FitBetween(m.Text, new XY(first.X, first.Y), new XY(alignment.X, alignment.Y),
                                                    h, out double rotationDegrees);
                placement = new TextPlacement(text.Position, fitted.Height, fitted.WidthFactor,
                                              rotationDegrees * Math.PI / 180.0);
                return true;
            }
            XY at = m.Measure.InsertionPoint(new XY(alignment.X, alignment.Y), h, v, text.Rotation * 180.0 / Math.PI);
            Point3d position = new Point3d(at.X, at.Y, alignment.Z).TransformBy(Matrix3d.PlaneToWorld(text.Normal));
            placement = new TextPlacement(position, text.Height, text.WidthFactor, text.Rotation);
            return true;
        }

        /// <summary>Forgets the cached fonts (e.g. after font files changed on disk; changes are also noticed
        /// by file size and time), the cached font map and the cached table of \M+ session slots (read again
        /// through a temporary DXF file when next needed).</summary>
        public static void ClearFontCache()
        {
            FontResolver.Clear();
            SessionCodes.Clear();
        }

        /// <summary>The number of cached font files.</summary>
        public static int CachedFontCount => FontResolver.Count;

        private static HorizontalJustification Horizontal(TextHorizontalMode mode) => mode switch
        {
            TextHorizontalMode.TextCenter => HorizontalJustification.Center,
            TextHorizontalMode.TextRight => HorizontalJustification.Right,
            TextHorizontalMode.TextAlign => HorizontalJustification.Aligned,
            TextHorizontalMode.TextMid => HorizontalJustification.Middle,
            TextHorizontalMode.TextFit => HorizontalJustification.Fit,
            _ => HorizontalJustification.Left,
        };

        private static VerticalJustification Vertical(TextVerticalMode mode) => mode switch
        {
            TextVerticalMode.TextBottom => VerticalJustification.Bottom,
            TextVerticalMode.TextVerticalMid => VerticalJustification.Middle,
            TextVerticalMode.TextTop => VerticalJustification.Top,
            _ => VerticalJustification.Baseline,
        };
    }
}
