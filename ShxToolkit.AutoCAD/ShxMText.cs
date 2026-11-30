// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace ShxToolkit.AutoCAD
{
    /// <summary>A text piece of an MText that is not measured with SHX fonts (for example TrueType).</summary>
    public sealed class ShxMTextOtherPiece
    {
        internal ShxMTextOtherPiece(string text, string reason, Extents3d? autoCadExtents, Point3d[]? corners = null)
        {
            Text = text;
            Reason = reason;
            AutoCadExtents = autoCadExtents;
            Corners = corners;
        }

        /// <summary>The corners of AutoCAD's box of the piece in the piece's own (rotated) frame, in WCS.</summary>
        internal Point3d[]? Corners { get; }

        /// <summary>The piece's text.</summary>
        public string Text { get; }

        /// <summary>Why it is not measured.</summary>
        public string Reason { get; }

        /// <summary>AutoCAD's own box of the piece (its GeometricExtents), or null.</summary>
        public Extents3d? AutoCadExtents { get; }
    }

    /// <summary>
    /// An MText measured with its SHX fonts. AutoCAD lays the MText out (lines, wrapping, inline formats, stacks,
    /// columns); every text piece of that layout is measured like a DBText.
    /// </summary>
    public sealed class ShxMTextMeasurement
    {
        private readonly Point3d origin;
        private readonly Vector3d xAxis, yAxis;
        private readonly Point3d[]? frame;

        internal ShxMTextMeasurement(string text, Point3d origin, Vector3d xAxis, Vector3d yAxis, Point3d[]? frame,
                                     IReadOnlyList<ShxTextMeasurement> pieces, IReadOnlyList<ShxMTextOtherPiece> others,
                                     IReadOnlyList<LineSegment3d> strokes)
        {
            Text = text;
            this.origin = origin;
            this.xAxis = xAxis;
            this.yAxis = yAxis;
            this.frame = frame;
            Pieces = pieces;
            OtherPieces = others;
            Strokes = strokes;
        }

        /// <summary>The MText's text without format codes.</summary>
        public string Text { get; }

        /// <summary>The text pieces measured with their SHX fonts: one per line and per run of one format.</summary>
        public IReadOnlyList<ShxTextMeasurement> Pieces { get; }

        /// <summary>The text pieces that are not measured (TrueType), with AutoCAD's own box of each.</summary>
        public IReadOnlyList<ShxMTextOtherPiece> OtherPieces { get; }

        /// <summary>The bars of stacked fractions.</summary>
        public IReadOnlyList<LineSegment3d> Strokes { get; }

        /// <summary>Whether every text piece was measured with SHX fonts.</summary>
        public bool IsShx => OtherPieces.Count == 0;

        /// <summary>Characters the fonts lack (drawn as "?").</summary>
        public IReadOnlyList<GlyphCode> Missing => Pieces.SelectMany(p => p.Missing).ToList().AsReadOnly();

        /// <summary>
        /// The four corners of a box in WCS: bottom left, bottom right, top right, top left (in the MText's own
        /// frame). <see cref="TextBoxKind.Extents"/>: AutoCAD's frame of the MText (its GeometricExtents is the box
        /// of these corners): the width (the set width, otherwise the actual width) by the height (the column height
        /// with columns, otherwise the actual height), placed by the attachment point.
        /// <see cref="TextBoxKind.Ink"/> and <see cref="TextBoxKind.Justification"/>: the rectangle, in the MText's
        /// frame, around the pieces' boxes of that kind, the stack bars and the other pieces. Null when there is none.
        /// </summary>
        public Point3d[]? Corners(TextBoxKind kind = TextBoxKind.Extents)
        {
            if (kind == TextBoxKind.Extents) return frame == null ? null : (Point3d[])frame.Clone();
            var points = new List<Point3d>();
            foreach (ShxTextMeasurement p in Pieces)
            {
                Point3d[]? c = p.Corners(kind);
                if (c != null) points.AddRange(c);
            }
            foreach (LineSegment3d s in Strokes)
            {
                points.Add(s.StartPoint);
                points.Add(s.EndPoint);
            }
            foreach (ShxMTextOtherPiece o in OtherPieces)
            {
                if (o.Corners != null)
                {
                    points.AddRange(o.Corners);
                }
                else if (o.AutoCadExtents is Extents3d e)
                {
                    // all eight corners: in a tilted MText any of them can be the farthest along its axes
                    foreach (double x in new[] { e.MinPoint.X, e.MaxPoint.X })
                        foreach (double y in new[] { e.MinPoint.Y, e.MaxPoint.Y })
                            foreach (double z in new[] { e.MinPoint.Z, e.MaxPoint.Z })
                                points.Add(new Point3d(x, y, z));
                }
            }
            if (points.Count == 0) return null;
            double u0 = double.MaxValue, v0 = double.MaxValue, u1 = double.MinValue, v1 = double.MinValue;
            foreach (Point3d p in points)
            {
                Vector3d d = p - origin;
                double u = d.DotProduct(xAxis), v = d.DotProduct(yAxis);
                u0 = Math.Min(u0, u);
                v0 = Math.Min(v0, v);
                u1 = Math.Max(u1, u);
                v1 = Math.Max(v1, v);
            }
            return new[] { At(u0, v0), At(u1, v0), At(u1, v1), At(u0, v1) };
        }

        /// <summary>The box in WCS (for <see cref="TextBoxKind.Extents"/>: MText.GeometricExtents). Null when there is
        /// none.</summary>
        public Extents3d? Extents(TextBoxKind kind = TextBoxKind.Extents)
        {
            Point3d[]? corners = Corners(kind);
            if (corners == null) return null;
            var extents = new Extents3d(corners[0], corners[0]);
            for (int i = 1; i < corners.Length; i++) extents.AddPoint(corners[i]);
            return extents;
        }

        /// <summary>The box's size along the MText's direction (drawing units).</summary>
        public double Width(TextBoxKind kind = TextBoxKind.Extents)
        {
            Point3d[]? c = Corners(kind);
            return c == null ? 0.0 : (c[1] - c[0]).DotProduct(xAxis);
        }

        /// <summary>The box's size across the MText's direction (drawing units).</summary>
        public double Height(TextBoxKind kind = TextBoxKind.Extents)
        {
            Point3d[]? c = Corners(kind);
            return c == null ? 0.0 : (c[3] - c[0]).DotProduct(yAxis);
        }

        private Point3d At(double u, double v) => origin + xAxis * u + yAxis * v;
    }

    /// <summary>
    /// Measuring MText with its SHX fonts. The MText is only read: a copy is laid out (exploded) in a scratch
    /// database, because exploding adds text styles to a drawing. Works in the open drawing and in drawings read
    /// with ReadDwgFile, on AutoCAD's main thread.
    /// </summary>
    public static class ShxMTextExtensions
    {
        private const int MaxDepth = 3; // MText in MText: columns

        /// <summary>
        /// Measures the MText. False (with a reason) for an MText that is not in a database or cannot be laid out.
        /// Pieces in TrueType fonts are reported in <see cref="ShxMTextMeasurement.OtherPieces"/>.
        /// </summary>
        public static bool TryMeasureShx(this MText mtext, out ShxMTextMeasurement? measurement, out string reason,
                                         ShxMeasureOptions? options = null)
        {
            if (mtext == null) throw new ArgumentNullException(nameof(mtext));
            options ??= ShxMeasureOptions.Default;
            measurement = null;
            Database? db = mtext.Database;
            if (db == null || mtext.ObjectId.IsNull)
            {
                reason = "the MText is not in a database";
                return false;
            }

            var pieces = new List<ShxTextMeasurement>();
            var others = new List<ShxMTextOtherPiece>();
            var strokes = new List<LineSegment3d>();
            try
            {
                using var scratch = new Database(true, true);
                var mapping = new IdMapping();
                db.WblockCloneObjects(new ObjectIdCollection { mtext.ObjectId }, SymbolUtilityServices.GetBlockModelSpaceId(scratch),
                                      mapping, DuplicateRecordCloning.Replace, false);
                if (!mapping.Contains(mtext.ObjectId))
                {
                    reason = "the MText could not be copied for its layout";
                    return false;
                }
                ObjectId copyId = mapping[mtext.ObjectId].Value;
                string contents = mtext.Contents ?? "";
                List<FontCode> codes = FontCodes(contents).ToList();
                Database? entry = HostApplicationServices.WorkingDatabase;
                if (entry != null) HostApplicationServices.WorkingDatabase = scratch;
                try
                {
                    AddTrueTypeStyles(scratch, codes, db); // with the scratch database as the working one
                    using Transaction tr = scratch.TransactionManager.StartTransaction();
                    var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(scratch), OpenMode.ForWrite);
                    var copy = (MText)tr.GetObject(copyId, OpenMode.ForWrite);
                    // Explode keeps the MText's own font for a \f font change; \F is laid out the same and kept.
                    if (codes.Any(c => c.Letter == 'f')) copy.Contents = WithUpperFontCodes(contents, codes);
                    Collect(copy, space, tr, db, options, pieces, others, strokes, 0);
                    tr.Commit();
                }
                finally
                {
                    if (entry != null) HostApplicationServices.WorkingDatabase = entry; // before the scratch database goes
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception e)
            {
                reason = "the MText cannot be laid out: " + e.Message;
                return false;
            }

            Vector3d z = mtext.Normal.GetNormal();
            Vector3d x = mtext.Direction.GetNormal();
            Vector3d y = z.CrossProduct(x).GetNormal();
            Point3d location = mtext.Location;
            measurement = new ShxMTextMeasurement(mtext.Text ?? "", location, x, y, Frame(mtext, location, x, y),
                                                  pieces.AsReadOnly(), others.AsReadOnly(), strokes.AsReadOnly());
            reason = "";
            return true;
        }

        /// <summary>The measurement, or null when the MText cannot be measured (see <see cref="TryMeasureShx"/>).</summary>
        public static ShxMTextMeasurement? MeasureShx(this MText mtext, ShxMeasureOptions? options = null) =>
            mtext.TryMeasureShx(out ShxMTextMeasurement? m, out _, options) ? m : null;

        /// <summary>The box of the MText in WCS. <see cref="TextBoxKind.Extents"/> (the default) is what
        /// MText.GeometricExtents returns; <see cref="TextBoxKind.Ink"/> is the tight box of what is drawn.</summary>
        public static Extents3d? TextExtents(this MText mtext, TextBoxKind kind = TextBoxKind.Extents,
                                             ShxMeasureOptions? options = null) =>
            mtext.MeasureShx(options)?.Extents(kind);

        /// <summary>The four corners of the MText's box in WCS (bottom left, bottom right, top right, top left in
        /// its own frame). Empty when it cannot be measured or there is no box.</summary>
        public static Point3dCollection TextBoundary(this MText mtext, TextBoxKind kind = TextBoxKind.Extents,
                                                     ShxMeasureOptions? options = null)
        {
            var result = new Point3dCollection();
            Point3d[]? corners = mtext.MeasureShx(options)?.Corners(kind);
            if (corners != null) foreach (Point3d p in corners) result.Add(p);
            return result;
        }

        /// <summary>An inline font change of MText contents: \F or \f at <c>Start</c>, a font name, |b, |i, |c, |p
        /// fields, then a semicolon.</summary>
        private readonly struct FontCode
        {
            public FontCode(int start, char letter, string name, string fields)
            {
                Start = start;
                Letter = letter;
                Name = name;
                Fields = fields;
            }

            public int Start { get; }
            public char Letter { get; }
            public string Name { get; }
            public string Fields { get; }
        }

        /// <summary>The font changes of MText contents. A doubled backslash is a literal backslash, not a code.</summary>
        private static IEnumerable<FontCode> FontCodes(string contents)
        {
            for (int i = 0; i + 1 < contents.Length; i++)
            {
                if (contents[i] != '\\') continue;
                char letter = contents[i + 1];
                if (letter != 'F' && letter != 'f')
                {
                    i++; // an escaped character or another code's letter
                    continue;
                }
                int end = contents.IndexOf(';', i + 2);
                if (end < 0) yield break;
                string body = contents.Substring(i + 2, end - i - 2);
                int bar = body.IndexOf('|');
                yield return new FontCode(i, letter, (bar < 0 ? body : body.Substring(0, bar)).Trim(), bar < 0 ? "" : body.Substring(bar));
                i = end;
            }
        }

        private static string WithUpperFontCodes(string contents, IEnumerable<FontCode> codes)
        {
            char[] chars = contents.ToCharArray();
            foreach (FontCode code in codes) chars[code.Start + 1] = 'F';
            return new string(chars);
        }

        /// <summary>
        /// For every inline font change to a font that is not an SHX font (see
        /// <see cref="FontResolver.IsShxFontName"/>, searched with the user's drawing), a TrueType text style with
        /// that typeface in the scratch database. Explode takes an SHX font it finds, then an existing style with
        /// the typeface; without one it makes an SHX style named after the font (for example arial.shx), which
        /// would hide that the piece is TrueType.
        /// </summary>
        private static void AddTrueTypeStyles(Database scratch, IEnumerable<FontCode> codes, Database findDb)
        {
            var seen = new HashSet<string>();
            using Transaction tr = scratch.TransactionManager.StartTransaction();
            var table = (TextStyleTable)tr.GetObject(scratch.TextStyleTableId, OpenMode.ForWrite);
            foreach (FontCode code in codes)
            {
                string face = code.Name;
                if (face.Length == 0 || FontResolver.IsShxFontName(face, findDb)) continue;
                bool bold = false, italic = false;
                int charset = 0, pitch = 0;
                foreach (string field in code.Fields.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string value = field.Length > 1 ? field.Substring(1) : "";
                    switch (char.ToLowerInvariant(field[0]))
                    {
                        case 'b': bold = value == "1"; break;
                        case 'i': italic = value == "1"; break;
                        case 'c': int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out charset); break;
                        case 'p': int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out pitch); break;
                    }
                }
                string key = $"{face}|{bold}|{italic}|{charset}|{pitch}".ToLowerInvariant();
                if (!seen.Add(key)) continue;
                var style = new TextStyleTableRecord
                {
                    Name = "ShxToolkit_TrueType_" + seen.Count.ToString(CultureInfo.InvariantCulture),
                    Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor(face, bold, italic, charset, pitch),
                };
                table.Add(style);
                tr.AddNewlyCreatedDBObject(style, true);
            }
            tr.Commit();
        }

        /// <summary>AutoCAD's frame: width × height placed by the attachment point at the location.</summary>
        private static Point3d[]? Frame(MText mtext, Point3d location, Vector3d x, Vector3d y)
        {
            bool columns;
            try
            {
                columns = mtext.ColumnType != ColumnType.NoColumns;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                columns = false;
            }
            double w = mtext.Width > 0 ? mtext.Width : mtext.ActualWidth;
            double h = columns ? mtext.Height : mtext.ActualHeight;
            if (w <= 0 && h <= 0) return null;
            string name = mtext.Attachment.ToString();
            double fx = name.EndsWith("Center", StringComparison.Ordinal) ? -w / 2 : name.EndsWith("Right", StringComparison.Ordinal) ? -w : 0.0;
            double fy = name.StartsWith("Top", StringComparison.Ordinal) ? -h : name.StartsWith("Middle", StringComparison.Ordinal) ? -h / 2 : 0.0;
            Point3d At(double u, double v) => location + x * u + y * v;
            return new[] { At(fx, fy), At(fx + w, fy), At(fx + w, fy + h), At(fx, fy + h) };
        }

        /// <summary>
        /// Explodes an entity of the scratch database and measures what comes out. Exploded objects become part of
        /// the scratch database or are disposed, also when measuring fails half way.
        /// </summary>
        private static void Collect(Entity entity, BlockTableRecord space, Transaction tr, Database findDb, ShxMeasureOptions options,
                                    List<ShxTextMeasurement> pieces, List<ShxMTextOtherPiece> others, List<LineSegment3d> strokes,
                                    int depth)
        {
            var parts = new DBObjectCollection();
            entity.Explode(parts);
            var pending = new Queue<DBObject>(parts.Cast<DBObject>());
            try
            {
                while (pending.Count > 0)
                {
                    DBObject part = pending.Peek();
                    switch (part)
                    {
                        case MText column:
                            Append(column, space, tr, pending);
                            if (depth < MaxDepth) Collect(column, space, tr, findDb, options, pieces, others, strokes, depth + 1);
                            else others.Add(new ShxMTextOtherPiece(column.Text ?? "", "the MText is nested too deeply", Box(column)));
                            break;
                        case DBText text:
                            Append(text, space, tr, pending);
                            if (ShxTextExtensions.TryMeasure(text, findDb, options, out ShxTextMeasurement? m, out string why)) pieces.Add(m!);
                            else others.Add(new ShxMTextOtherPiece(text.TextString ?? "", why, Box(text), OwnFrameCorners(text)));
                            break;
                        case Line line:
                            pending.Dequeue();
                            strokes.Add(new LineSegment3d(line.StartPoint, line.EndPoint));
                            line.Dispose();
                            break;
                        default:
                            pending.Dequeue();
                            part.Dispose();
                            break;
                    }
                }
            }
            finally
            {
                while (pending.Count > 0) pending.Dequeue().Dispose(); // not added to the database
            }
        }

        private static void Append(Entity part, BlockTableRecord space, Transaction tr, Queue<DBObject> pending)
        {
            space.AppendEntity(part);
            tr.AddNewlyCreatedDBObject(part, true);
            pending.Dequeue(); // the database owns it now
        }

        /// <summary>
        /// AutoCAD's box of a text piece of the scratch database in its own frame: the piece is turned into the
        /// world's XY plane for GeometricExtents and back. Its corners in WCS; null when it draws nothing or cannot
        /// be turned (its WCS box is used then).
        /// </summary>
        private static Point3d[]? OwnFrameCorners(DBText text)
        {
            Matrix3d toWorld;
            Extents3d? flat;
            bool turned = false;
            try
            {
                Vector3d z = text.Normal.GetNormal();
                Vector3d x = Vector3d.XAxis.TransformBy(Matrix3d.PlaneToWorld(z)).RotateBy(text.Rotation, z);
                Vector3d y = z.CrossProduct(x);
                toWorld = Matrix3d.AlignCoordinateSystem(Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis,
                                                         text.Position, x, y, z);
                text.TransformBy(toWorld.Inverse());
                turned = true;
                flat = Box(text);
                text.TransformBy(toWorld);
                turned = false;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                return null; // the piece is a scratch copy: left as it is
            }
            if (flat is not Extents3d e || turned) return null;
            Point3d Corner(double u, double v) => new Point3d(u, v, 0.0).TransformBy(toWorld);
            return new[] { Corner(e.MinPoint.X, e.MinPoint.Y), Corner(e.MaxPoint.X, e.MinPoint.Y),
                           Corner(e.MaxPoint.X, e.MaxPoint.Y), Corner(e.MinPoint.X, e.MaxPoint.Y) };
        }

        private static Extents3d? Box(Entity entity)
        {
            try
            {
                return entity.GeometricExtents;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                return null; // nothing drawn
            }
        }
    }
}
