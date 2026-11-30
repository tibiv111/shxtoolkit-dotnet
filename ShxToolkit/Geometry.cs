// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace ShxToolkit
{
    /// <summary>A point or vector.</summary>
    public readonly struct XY : IEquatable<XY>
    {
        /// <summary>Creates a point.</summary>
        public XY(double x, double y)
        {
            X = x;
            Y = y;
        }

        /// <summary>X coordinate.</summary>
        public double X { get; }

        /// <summary>Y coordinate.</summary>
        public double Y { get; }

        /// <inheritdoc />
        public bool Equals(XY other) => X.Equals(other.X) && Y.Equals(other.Y);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is XY other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => X.GetHashCode() * 397 ^ Y.GetHashCode();

        /// <inheritdoc />
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "({0:R}, {1:R})", X, Y);

        /// <summary>Equality of both coordinates.</summary>
        public static bool operator ==(XY left, XY right) => left.Equals(right);

        /// <summary>Inequality of either coordinate.</summary>
        public static bool operator !=(XY left, XY right) => !left.Equals(right);
    }

    /// <summary>An axis-aligned box.</summary>
    public readonly struct Box : IEquatable<Box>
    {
        /// <summary>Creates a box from its corners.</summary>
        public Box(double minX, double minY, double maxX, double maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        /// <summary>Smallest x.</summary>
        public double MinX { get; }

        /// <summary>Smallest y.</summary>
        public double MinY { get; }

        /// <summary>Largest x.</summary>
        public double MaxX { get; }

        /// <summary>Largest y.</summary>
        public double MaxY { get; }

        /// <summary>MaxX - MinX.</summary>
        public double Width => MaxX - MinX;

        /// <summary>MaxY - MinY.</summary>
        public double Height => MaxY - MinY;

        /// <summary>The lower-left corner.</summary>
        public XY Min => new XY(MinX, MinY);

        /// <summary>The upper-right corner.</summary>
        public XY Max => new XY(MaxX, MaxY);

        /// <inheritdoc />
        public bool Equals(Box other) =>
            MinX.Equals(other.MinX) && MinY.Equals(other.MinY) && MaxX.Equals(other.MaxX) && MaxY.Equals(other.MaxY);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is Box other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() =>
            ((MinX.GetHashCode() * 397 ^ MinY.GetHashCode()) * 397 ^ MaxX.GetHashCode()) * 397 ^ MaxY.GetHashCode();

        /// <inheritdoc />
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "x {0:R} .. {2:R}, y {1:R} .. {3:R}", MinX, MinY, MaxX, MaxY);

        /// <summary>Equality of all four values.</summary>
        public static bool operator ==(Box left, Box right) => left.Equals(right);

        /// <summary>Inequality of any value.</summary>
        public static bool operator !=(Box left, Box right) => !left.Equals(right);
    }

    /// <summary>A drawn line or arc of a glyph.</summary>
    public abstract class Segment
    {
        private protected Segment() { }
    }

    /// <summary>A drawn straight segment.</summary>
    public sealed class LineSegment : Segment
    {
        /// <summary>Creates a line from (x0, y0) to (x1, y1).</summary>
        public LineSegment(double x0, double y0, double x1, double y1)
        {
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
        }

        /// <summary>Start x.</summary>
        public double X0 { get; }

        /// <summary>Start y.</summary>
        public double Y0 { get; }

        /// <summary>End x.</summary>
        public double X1 { get; }

        /// <summary>End y.</summary>
        public double Y1 { get; }

        /// <summary>The start point.</summary>
        public XY Start => new XY(X0, Y0);

        /// <summary>The end point.</summary>
        public XY End => new XY(X1, Y1);

        /// <inheritdoc />
        public override string ToString() => $"line {Start} -> {End}";
    }

    /// <summary>A drawn circular arc from <see cref="StartAngle"/> to <see cref="EndAngle"/> (radians).</summary>
    public sealed class ArcSegment : Segment
    {
        /// <summary>Creates an arc.</summary>
        public ArcSegment(double centerX, double centerY, double radius, double startAngle, double endAngle, bool clockwise)
        {
            CenterX = centerX;
            CenterY = centerY;
            Radius = radius;
            StartAngle = startAngle;
            EndAngle = endAngle;
            Clockwise = clockwise;
            double a0 = clockwise ? endAngle : startAngle;
            double a1 = clockwise ? startAngle : endAngle;
            double raw = a1 - a0;
            CounterClockwiseStart = a0;
            // A full circle is kept whole: its remainder alone could round down to almost nothing.
            Sweep = raw >= ShxMath.TwoPi - 1e-9 ? ShxMath.TwoPi : ShxMath.FloorMod(raw, ShxMath.TwoPi);
        }

        /// <summary>Centre x.</summary>
        public double CenterX { get; }

        /// <summary>Centre y.</summary>
        public double CenterY { get; }

        /// <summary>Radius.</summary>
        public double Radius { get; }

        /// <summary>Angle where the arc starts, in drawing order (radians).</summary>
        public double StartAngle { get; }

        /// <summary>Angle where the arc ends, in drawing order (radians).</summary>
        public double EndAngle { get; }

        /// <summary>Whether the arc is drawn clockwise.</summary>
        public bool Clockwise { get; }

        /// <summary>The angle where the arc starts when it is traced counter-clockwise.</summary>
        public double CounterClockwiseStart { get; }

        /// <summary>The arc's angle, positive, up to 2π.</summary>
        public double Sweep { get; }

        /// <summary>The point at an angle on the arc's circle.</summary>
        public XY PointAt(double angle) =>
            new XY(CenterX + Radius * Math.Cos(angle), CenterY + Radius * Math.Sin(angle));

        /// <summary>Whether an angle lies on the arc.</summary>
        public bool Contains(double angle) =>
            ShxMath.FloorMod(angle - CounterClockwiseStart, ShxMath.TwoPi) <= Sweep + 1e-12;

        /// <inheritdoc />
        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "arc centre ({0:R}, {1:R}) r {2:R}{3}",
                          CenterX, CenterY, Radius, Clockwise ? " clockwise" : "");
    }

    /// <summary>x' = A·x + B·y + E,  y' = C·x + D·y + F</summary>
    internal readonly struct Affine
    {
        public static readonly Affine Identity = new Affine(1, 0, 0, 1, 0, 0);

        public Affine(double a, double b, double c, double d, double e, double f)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            E = e;
            F = f;
        }

        public double A { get; }
        public double B { get; }
        public double C { get; }
        public double D { get; }
        public double E { get; }
        public double F { get; }

        public XY Apply(double x, double y) => new XY(A * x + B * y + E, C * x + D * y + F);

        public XY Apply(XY p) => Apply(p.X, p.Y);
    }

    /// <summary>Numeric helpers shared by the interpreter and the measuring code.</summary>
    internal static class ShxMath
    {
        public const double TwoPi = 6.283185307179586;
        public const double QuarterPi = 0.7853981633974483;

        public static double Radians(double degrees) => degrees * (Math.PI / 180.0);

        public static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Remainder with the sign of the divisor (floored division).</summary>
        public static double FloorMod(double a, double b)
        {
            double mod = a % b;
            if (mod != 0.0)
            {
                if (b < 0.0 != mod < 0.0) mod += b;
            }
            else
            {
                mod = b < 0.0 ? -0.0 : 0.0;
            }
            return mod;
        }

        /// <summary>Equal within a relative or absolute tolerance of 1e-9.</summary>
        public static bool IsClose(double a, double b)
        {
            if (a == b) return true;
            if (double.IsInfinity(a) || double.IsInfinity(b)) return false;
            double diff = Math.Abs(b - a);
            return diff <= Math.Abs(1e-9 * b) || diff <= Math.Abs(1e-9 * a) || diff <= 1e-9;
        }

        /// <summary>The min/max box of the points, or null for none. A value replaces the current
        /// minimum only when it is smaller (and the maximum only when larger), so NaN never wins
        /// unless it comes first.</summary>
        public static Box? BoundingBox(IEnumerable<XY> points)
        {
            bool any = false;
            double minX = 0, minY = 0, maxX = 0, maxY = 0;
            foreach (XY p in points)
            {
                if (!any)
                {
                    minX = maxX = p.X;
                    minY = maxY = p.Y;
                    any = true;
                    continue;
                }
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
            return any ? new Box(minX, minY, maxX, maxY) : (Box?)null;
        }

        /// <summary>The points of the box the measuring rules give an arc: up to half a circle, the
        /// rectangle of its chord and sagitta; beyond that, its circle's box.</summary>
        public static void AddArcExtentPoints(ArcSegment arc, List<XY> points)
        {
            double start = arc.CounterClockwiseStart, sweep = arc.Sweep;
            if (sweep > Math.PI + 1e-9)
            {
                points.Add(new XY(arc.CenterX - arc.Radius, arc.CenterY - arc.Radius));
                points.Add(new XY(arc.CenterX + arc.Radius, arc.CenterY + arc.Radius));
                return;
            }
            double mid = start + sweep / 2;
            double h = arc.Radius * (1 - Math.Cos(sweep / 2)); // sagitta
            double sx = h * Math.Cos(mid), sy = h * Math.Sin(mid);
            foreach (double angle in new[] { start, start + sweep })
            {
                XY p = arc.PointAt(angle);
                points.Add(p);
                points.Add(new XY(p.X + sx, p.Y + sy));
            }
        }

        /// <summary>Points whose box is the exact box of the segments after the map m.</summary>
        public static void AddInkPoints(IEnumerable<Segment> segments, Affine m, List<XY> points)
        {
            foreach (Segment s in segments)
            {
                if (s is LineSegment line)
                {
                    points.Add(m.Apply(line.X0, line.Y0));
                    points.Add(m.Apply(line.X1, line.Y1));
                    continue;
                }
                var arc = (ArcSegment)s;
                double start = arc.CounterClockwiseStart;
                var angles = new List<double> { start, start + arc.Sweep };
                // x'(t) = A·r·cos t + B·r·sin t + ...: extremes where tan t = B / A (and D / C for y')
                foreach (double t in new[] { Math.Atan2(m.B, m.A), Math.Atan2(m.D, m.C) })
                {
                    foreach (double candidate in new[] { t, t + Math.PI })
                    {
                        if (arc.Contains(candidate)) angles.Add(candidate);
                    }
                }
                foreach (double a in angles) points.Add(m.Apply(arc.PointAt(a)));
            }
        }

        /// <summary>Chains the segments into polylines (a new one wherever they do not connect), mapped by m.
        /// Arcs become chords of at most maxAngleDegrees.</summary>
        public static IReadOnlyList<IReadOnlyList<XY>> Polylines(IEnumerable<Segment> segments, Affine m,
                                                                 double maxAngleDegrees)
        {
            if (double.IsNaN(maxAngleDegrees)) throw new ArgumentOutOfRangeException(nameof(maxAngleDegrees));
            double step = Radians(Math.Max(maxAngleDegrees, 0.01));
            var lines = new List<List<XY>>();
            var current = new List<XY>();
            foreach (Segment s in segments)
            {
                var pts = new List<XY>();
                if (s is LineSegment line)
                {
                    pts.Add(line.Start);
                    pts.Add(line.End);
                }
                else
                {
                    var arc = (ArcSegment)s;
                    double start = arc.CounterClockwiseStart, sweep = arc.Sweep;
                    int n = Math.Max(1, (int)Math.Ceiling(sweep / step - 1e-9));
                    for (int k = 0; k <= n; k++) pts.Add(arc.PointAt(start + sweep * k / n));
                    if (arc.Clockwise) pts.Reverse();
                }
                if (current.Count > 0 && IsClose(current[current.Count - 1].X, pts[0].X)
                                      && IsClose(current[current.Count - 1].Y, pts[0].Y))
                {
                    current.AddRange(pts.GetRange(1, pts.Count - 1));
                }
                else
                {
                    if (current.Count > 1) lines.Add(current);
                    current = pts;
                }
            }
            if (current.Count > 1) lines.Add(current);
            var result = new List<IReadOnlyList<XY>>(lines.Count);
            foreach (List<XY> l in lines) result.Add(l.ConvertAll(m.Apply).AsReadOnly());
            return result.AsReadOnly();
        }
    }
}
