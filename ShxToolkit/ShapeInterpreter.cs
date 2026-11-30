// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace ShxToolkit
{
    /// <summary>
    /// Runs one glyph's specification bytes and records what it draws: lines and arcs, the points where the
    /// pen is put down, and the pen position at the end. Malformed data never throws; problems are recorded.
    /// </summary>
    /// <remarks>
    /// Rules: a vector or offset draws when the pen is down; arcs are drawn whatever the pen state; code 1
    /// marks a dot (right after a pop: where the pen was before the pop); an octant arc with a count of 0 is a
    /// full circle, or nothing when the text style's main font is a shapes font; fractional-arc offsets are
    /// rounded to whole degrees; code 14 skips the next command; a subshape starts with the pen down and keeps
    /// the current scale.
    /// </remarks>
    internal sealed class ShapeInterpreter
    {
        // Vector directions 0..15 (dx, dy)
        private static readonly double[] DirX =
            { 1.0, 1.0, 1.0, 0.5, 0.0, -0.5, -1.0, -1.0, -1.0, -1.0, -1.0, -0.5, 0.0, 0.5, 1.0, 1.0 };
        private static readonly double[] DirY =
            { 0.0, 0.5, 1.0, 1.0, 1.0, 1.0, 1.0, 0.5, 0.0, -0.5, -1.0, -1.0, -1.0, -1.0, -1.0, -0.5 };

        private const double BulgeFactor = 0.003937007874015748; // 1/254: a bulge of 127 is a half circle
        private const int StackWarningDepth = 9;
        private const int MaxSubshapeDepth = 32;
        private const int MaxSubshapeCalls = 4096; // per glyph: a damaged font whose glyphs call each other repeatedly is stopped

        private readonly ShxFont? fallback;
        private readonly double fallbackScale;
        private readonly ShxFontKind styleKind; // the text style's main font kind: it decides arcs of count 0
        private readonly List<XY> stack = new List<XY>();
        private readonly HashSet<string> problemSet = new HashSet<string>();
        private ShxFont font;
        private double sx = 1.0, sy = 1.0;
        private bool pen = true;
        private bool skip;
        private int depth;
        private int subshapeCalls;
        private XY? prePop; // where the pen was before a pop (code 6), until the pen moves again

        /// <param name="font">The glyph's font.</param>
        /// <param name="fallback">Font that supplies subshapes the glyph's font lacks (a big font's main font).</param>
        /// <param name="fallbackScale">Size of the fallback font's units in the glyph font's units.</param>
        public ShapeInterpreter(ShxFont font, ShxFont? fallback = null, double fallbackScale = 1.0)
        {
            this.font = font;
            this.fallback = fallback;
            this.fallbackScale = fallbackScale;
            styleKind = (fallback ?? font).Kind;
        }

        public double X { get; private set; }
        public double Y { get; private set; }
        public List<Segment> Segments { get; } = new List<Segment>();
        public List<XY> Dots { get; } = new List<XY>();
        public List<string> Problems { get; } = new List<string>();

        private void Problem(string text)
        {
            if (problemSet.Add(text)) Problems.Add(text);
        }

        private int At(byte[] spec, int i)
        {
            if (i < spec.Length) return spec[i];
            Problem("specification has no terminating 0 inside its record");
            return 0;
        }

        private static int S8(int b) => b > 127 ? b - 256 : b;

        private void MoveTo(double x, double y, bool draw)
        {
            prePop = null;
            if (draw) Segments.Add(new LineSegment(X, Y, x, y));
            X = x;
            Y = y;
        }

        private void Push(double a, double b)
        {
            if (stack.Count >= StackWarningDepth) Problem("position stack deeper than 9 entries");
            stack.Add(new XY(a, b));
        }

        private XY Pop()
        {
            if (stack.Count == 0)
            {
                Problem("pop on an empty position stack");
                return new XY(0.0, 0.0);
            }
            XY top = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            return top;
        }

        public void Run(byte[] spec)
        {
            int i = 0;
            int b = At(spec, 0);
            while (b != 0)
            {
                int length = (b >> 4) & 0xF, op = b & 0xF;
                int last = i; // index of the last byte this command uses
                if (length != 0)
                {
                    if (skip) skip = false;
                    else MoveTo(DirX[op] * sx * length + X, DirY[op] * sy * length + Y, pen);
                }
                else
                {
                    switch (op)
                    {
                        case 1:
                        case 2:
                        case 5:
                        case 6:
                            if (skip) skip = false;
                            else if (op == 1)
                            {
                                pen = true;
                                // right after a pop, the point marked is where the pen was before the pop
                                Dots.Add(prePop ?? new XY(X, Y));
                            }
                            else if (op == 2) pen = false;
                            else if (op == 5) Push(X, Y);
                            else
                            {
                                var before = new XY(X, Y);
                                XY p = Pop();
                                MoveTo(p.X, p.Y, false);
                                prePop = before;
                            }
                            break;
                        case 3:
                        case 4:
                            last = i + 1;
                            if (skip) skip = false;
                            else
                            {
                                double n = At(spec, i + 1);
                                if (op == 3)
                                {
                                    if (n == 0) Problem("code 3 divides the scale by 0");
                                    sx /= n;
                                    sy /= n;
                                }
                                else
                                {
                                    sx = n * sx;
                                    sy = n * sy;
                                }
                            }
                            break;
                        case 7:
                            last = Subshape(spec, i);
                            break;
                        case 8:
                            last = i + 2;
                            if (skip) skip = false;
                            else MoveTo(S8(At(spec, i + 1)) * sx + X, S8(At(spec, i + 2)) * sy + Y, pen);
                            break;
                        case 9:
                        {
                            int p = i;
                            while (true)
                            {
                                int dx = S8(At(spec, p + 1)), dy = S8(At(spec, p + 2));
                                p += 2;
                                if (dx == 0 && dy == 0) break;
                                if (!skip) MoveTo(dx * sx + X, dy * sy + Y, pen);
                            }
                            last = p;
                            skip = false;
                            break;
                        }
                        case 10:
                            last = i + 2;
                            if (skip) skip = false;
                            else OctantArc(At(spec, i + 1), At(spec, i + 2));
                            break;
                        case 11:
                            last = i + 5;
                            if (skip) skip = false;
                            else
                            {
                                FractionalArc(At(spec, i + 1), At(spec, i + 2), At(spec, i + 3), At(spec, i + 4),
                                              At(spec, i + 5));
                            }
                            break;
                        case 12:
                            last = i + 3;
                            if (skip) skip = false;
                            else Bulge(S8(At(spec, i + 1)), S8(At(spec, i + 2)), S8(At(spec, i + 3)));
                            break;
                        case 13:
                        {
                            int p = i;
                            while (true)
                            {
                                int dx = S8(At(spec, p + 1)), dy = S8(At(spec, p + 2));
                                if (dx == 0 && dy == 0)
                                {
                                    p += 2;
                                    break;
                                }
                                p += 3;
                                if (!skip) Bulge(dx, dy, S8(At(spec, p)));
                            }
                            last = p;
                            skip = false;
                            break;
                        }
                        case 14:
                            skip = true;
                            break;
                        // 15: no meaning; one byte, the skip flag is left as it is
                    }
                }
                i = last + 1;
                b = At(spec, i);
            }
        }

        private int Subshape(byte[] spec, int i)
        {
            ShxFontKind kind = font.Kind;
            bool extended = kind == ShxFontKind.BigFont && At(spec, i + 1) == 0;
            int last = kind == ShxFontKind.Unifont ? i + 2 : extended ? i + 7 : i + 1;
            if (skip)
            {
                skip = false;
                return last;
            }
            int code;
            (double X, double Y, double Sx, double Sy) outer = default;
            if (kind == ShxFontKind.Unifont)
            {
                code = (At(spec, i + 1) << 8) | At(spec, i + 2);
            }
            else if (extended)
            {
                // 7, 0, code (2 bytes, low first), x, y, width, height: drawn at (x, y), scaled by its own
                // size relative to the font's nominal size; position and scale are restored afterwards.
                code = At(spec, i + 2) | (At(spec, i + 3) << 8);
                FontInfo info = font.Info;
                if (info.NominalWidth == 0 || info.NominalHeight == 0)
                {
                    Problem("extended subshape in a font without a nominal size (ignored)");
                    return last;
                }
                outer = (X, Y, sx, sy);
                X = S8(At(spec, i + 4));
                Y = S8(At(spec, i + 5));
                prePop = null;
                sx = S8(At(spec, i + 6)) / info.NominalWidth * sx;
                sy = S8(At(spec, i + 7)) / info.NominalHeight * sy;
            }
            else
            {
                code = At(spec, i + 1);
            }

            Glyph? glyph = font.Lookup(code);
            ShxFont owner = font;
            double k = 1.0;
            if (glyph == null && fallback != null && !ReferenceEquals(fallback, font))
            {
                glyph = fallback.Lookup(code);
                owner = fallback;
                k = fallbackScale;
            }
            if (glyph == null)
            {
                Problem($"subshape {code} not found (ignored)");
            }
            else if (depth >= MaxSubshapeDepth)
            {
                Problem("subshape nesting too deep (stopped)");
            }
            else if (subshapeCalls >= MaxSubshapeCalls)
            {
                Problem($"more than {MaxSubshapeCalls} subshape calls (stopped)");
            }
            else
            {
                subshapeCalls++;
                pen = true;
                depth++;
                ShxFont saved = font;
                font = owner; // the subshape's own commands follow its font's layout
                sx *= k;
                sy *= k;
                Run(glyph.SpecBytes);
                sx /= k;
                sy /= k;
                font = saved;
                depth--;
            }
            if (extended)
            {
                // restored from its own copy: a subshape that pops more than it pushes cannot reach it
                (X, Y, sx, sy) = outer;
                prePop = null;
            }
            return last;
        }

        /// <summary>Adds an arc and moves the pen to its end. A degenerate arc (a bulge arc of zero length, or an
        /// infinite scale) is ignored and the pen stays where it is.</summary>
        private void Arc(double cx, double cy, double r, double a0, double a1, bool clockwise)
        {
            if (!(ShxMath.IsFinite(cx) && ShxMath.IsFinite(cy) && ShxMath.IsFinite(r) && ShxMath.IsFinite(a0)
                  && ShxMath.IsFinite(a1)))
            {
                Problem("degenerate arc ignored (zero length or infinite scale)");
                return;
            }
            Segments.Add(new ArcSegment(cx, cy, r, a0, a1, clockwise));
            prePop = null;
            X = Math.Cos(a1) * r + cx;
            Y = Math.Sin(a1) * r + cy;
        }

        private void OctantArc(int radius, int octant)
        {
            // a count of 0 draws nothing when the style's main font is a shapes font (a full circle otherwise)
            if ((octant & 7) == 0 && styleKind == ShxFontKind.Shapes) return;
            double r = radius * sy;
            int count = (octant & 7) == 0 ? 8 : octant & 7;
            double a0 = ((octant >> 4) & 7) * ShxMath.QuarterPi;
            bool clockwise = octant > 0x7F;
            double a1 = clockwise ? a0 - count * ShxMath.QuarterPi : count * ShxMath.QuarterPi + a0;
            double cx = X - Math.Cos(a0) * r;
            double cy = Y - Math.Sin(a0) * r;
            Arc(cx, cy, r, a0, a1, clockwise);
        }

        private void FractionalArc(int startOffset, int endOffset, int radiusHigh, int radiusLow, int octant)
        {
            double r = (radiusHigh * 256.0 + radiusLow) * sy;
            int count = octant & 7, start = (octant >> 4) & 7;
            if (octant == 0) count = 8;
            bool clockwise = octant >= 0x80;
            // Offsets are 1/256 of an octant, rounded to whole degrees.
            double so = Math.Floor(startOffset * 45 / 256.0 + 0.5);
            double eo = Math.Floor(endOffset * 45 / 256.0 + 0.5);
            double d0, d1;
            if (!clockwise)
            {
                d0 = start * 45 + so;
                d1 = endOffset == 0 ? (count + start) * 45 : ((count - 1) + start) * 45 + eo;
            }
            else
            {
                d0 = start * 45 - so;
                d1 = endOffset == 0 ? (start - count) * 45 : ((start - count) + 1) * 45 - eo;
            }
            double a0 = ShxMath.Radians(d0), a1 = ShxMath.Radians(d1);
            double cx = X - Math.Cos(a0) * r;
            double cy = Y - Math.Sin(a0) * r;
            Arc(cx, cy, r, a0, a1, clockwise);
        }

        private void Bulge(int dx, int dy, int bulge)
        {
            if (bulge == 0)
            {
                MoveTo(dx * sx + X, dy * sy + Y, pen);
                return;
            }
            double sdy = dy * sy;
            double sdx = dx * sx;
            BulgeArc(sdx, sdy, bulge, out double cx, out double cy, out double r, out double a0, out double a1,
                     out bool clockwise);
            Arc(cx + X, cy + Y, r, a0, a1, clockwise);
        }

        /// <summary>Centre, radius and angles of a bulge arc from (0, 0) to (dx, dy).</summary>
        private static void BulgeArc(double dx, double dy, double bulge, out double cx, out double cy, out double r,
                                     out double a0, out double a1, out bool clockwise)
        {
            double d1 = dy * dy + dx * dx;
            clockwise = bulge < 0.0;
            double c = Math.Sqrt(d1);
            double h = Math.Abs(bulge) * c * BulgeFactor;
            r = h * 0.5 + c * c / (h * 8.0);
            if (dx == 0.0)
            {
                cy = dy * 0.5;
                double t = Math.Sqrt(Math.Max(r * r - cy * cy, 0.0)); // a half circle may round below 0
                if (clockwise) cx = dy < 0.0 ? -t : t;
                else cx = dy >= 0.0 ? -t : t;
            }
            else
            {
                double q = d1 / (dx + dx);
                double m = dy / dx;
                double a = m * m + 1.0;
                double b = m * q * -2.0;
                double d = b * b - (q * q - r * r) * a * 4.0;
                double root;
                // a half circle, recognised relative to the arc's size (small arcs after a scale-down keep their centre)
                if (d <= 1e-9 * (b * b + Math.Abs((q * q - r * r) * a * 4.0)))
                {
                    root = 0.0;
                }
                else
                {
                    double s = Math.Sqrt(d);
                    bool positive = dx < 0.0 ? clockwise : !clockwise;
                    root = positive ? s : -s;
                }
                cy = (root - b) / (a + a);
                cx = q - cy * m;
            }
            a0 = AngleOf(cx, cy, 0.0, 0.0);
            a1 = AngleOf(cx, cy, dx, dy);
        }

        /// <summary>Angle of point P around centre C, in [0, 2π).</summary>
        private static double AngleOf(double cx, double cy, double px, double py)
        {
            double dy = py - cy;
            double dx = cx - px;
            double r = Math.Sqrt(dx * dx + dy * dy);
            double v = Asin(dy / r);
            if (dy < 0 || double.IsNaN(dy)) return dx < 0 || double.IsNaN(dx) ? v + ShxMath.TwoPi : Math.PI - v;
            return dx <= 0 || double.IsNaN(dx) ? v : Math.PI - v;
        }

        /// <summary>asin computed as atan2(v, sqrt((1 - v)(1 + v))); NaN outside [-1, 1].</summary>
        private static double Asin(double v)
        {
            if (double.IsNaN(v) || Math.Abs(v) > 1.0) return double.NaN;
            return Math.Atan2(v, Math.Sqrt((1.0 - v) * (1.0 + v)));
        }
    }
}
