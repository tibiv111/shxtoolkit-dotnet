// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;

namespace ShxToolkit
{
    /// <summary>A glyph code together with the font it belongs to.</summary>
    public readonly struct GlyphCode : IEquatable<GlyphCode>
    {
        /// <summary>Creates a glyph code.</summary>
        public GlyphCode(ShxFont font, int code)
        {
            Font = font ?? throw new ArgumentNullException(nameof(font));
            Code = code;
        }

        /// <summary>The font.</summary>
        public ShxFont Font { get; }

        /// <summary>The glyph code in that font (see <see cref="Glyph.Code"/>).</summary>
        public int Code { get; }

        /// <summary>
        /// For the "?" drawn in place of a character the style has no code for: that character's code (see
        /// <see cref="TextMeasure.Missing"/>). Not part of equality.
        /// </summary>
        internal int? Unconverted { get; }

        internal GlyphCode(ShxFont font, int code, int unconverted) : this(font, code)
        {
            Unconverted = unconverted;
        }

        /// <inheritdoc />
        public bool Equals(GlyphCode other) => ReferenceEquals(Font, other.Font) && Code == other.Code;

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is GlyphCode other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() =>
            (Font == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Font)) * 397 ^ Code;

        /// <inheritdoc />
        public override string ToString() => $"0x{(Font == null ? Code : Font.DisplayCode(Code)):X}";

        /// <summary>Same font object and code.</summary>
        public static bool operator ==(GlyphCode left, GlyphCode right) => left.Equals(right);

        /// <summary>Different font object or code.</summary>
        public static bool operator !=(GlyphCode left, GlyphCode right) => !left.Equals(right);
    }

    /// <summary>
    /// A text style: the fonts and the settings that shape a line of single-line text (DBText).
    /// Immutable.
    /// </summary>
    /// <example>
    /// <code>
    /// var style = new TextStyle(ShxFont.Load("txt.shx"), height: 2.5, widthFactor: 0.8);
    /// TextMeasure m = style.Measure("ABC");
    /// Box? extents = m.Extents(rotationDegrees: 30, position: new XY(10, 20));
    /// </code>
    /// </example>
    public sealed class TextStyle
    {
        /// <summary>Creates a text style.</summary>
        /// <param name="font">The main font (a shapes font or a unifont).</param>
        /// <param name="bigFont">The big font for double-byte characters, or null.</param>
        /// <param name="height">Text height in drawing units.</param>
        /// <param name="widthFactor">Width factor.</param>
        /// <param name="obliqueDegrees">Oblique angle in degrees.</param>
        /// <param name="backward">Mirrored in x at the insertion point.</param>
        /// <param name="upsideDown">Mirrored in y at the baseline.</param>
        /// <param name="codePage">The Windows code page AutoCAD runs with (SYSCODEPAGE; DWGCODEPAGE shows the
        /// same): 1252 for ANSI_1252, 932 for ANSI_932 and so on; one of <see cref="CodePages.Supported"/>
        /// (<see cref="CodePages.Parse"/> reads names). It converts exactly as Windows does, on every platform.</param>
        /// <exception cref="NotSupportedException">The code page is not one of <see cref="CodePages.Supported"/>.</exception>
        public TextStyle(ShxFont font, ShxFont? bigFont = null, double height = 1.0, double widthFactor = 1.0,
                         double obliqueDegrees = 0.0, bool backward = false, bool upsideDown = false,
                         int codePage = 1252)
        {
            Font = font ?? throw new ArgumentNullException(nameof(font));
            BigFont = bigFont;
            Height = height;
            WidthFactor = widthFactor;
            ObliqueDegrees = obliqueDegrees;
            Backward = backward;
            UpsideDown = upsideDown;
            CodePage = codePage;
            Table = WindowsCodePage.Get(codePage);
        }

        /// <summary>The main font.</summary>
        public ShxFont Font { get; }

        /// <summary>The big font, or null.</summary>
        public ShxFont? BigFont { get; }

        /// <summary>Text height in drawing units.</summary>
        public double Height { get; }

        /// <summary>Width factor.</summary>
        public double WidthFactor { get; }

        /// <summary>Oblique angle in degrees.</summary>
        public double ObliqueDegrees { get; }

        /// <summary>Mirrored in x at the insertion point.</summary>
        public bool Backward { get; }

        /// <summary>Mirrored in y at the baseline.</summary>
        public bool UpsideDown { get; }

        /// <summary>The code page number.</summary>
        public int CodePage { get; }

        internal WindowsCodePage Table { get; }

        /// <summary>
        /// The glyph code of every character AutoCAD draws, in order. Handles %%d %%p %%c %%% %%nnn, \U+xxxx
        /// and \M+nxxxx. %%u, %%o and %%k (underline, overline, strike-through) switch a line on and off;
        /// <see cref="Measure(string)"/> draws them (<see cref="TextMeasure.Decorations"/>).
        /// </summary>
        public IReadOnlyList<GlyphCode> Encode(string text) => TextEncoder.Encode(text, this).AsReadOnly();

        /// <summary>Places a string with AutoCAD's rules, with the lines of %%u, %%o and %%k.</summary>
        public TextMeasure Measure(string text)
        {
            var lines = new List<TextEncoder.LineRun>();
            List<GlyphCode> codes = TextEncoder.Encode(text, this, lines);
            return TextMeasure.Place(this, codes, lines);
        }

        /// <summary>Places glyphs given by code (e.g. from <see cref="Encode"/>). A code its font lacks is drawn
        /// with the main font's "?" (or dropped when there is none) and listed in
        /// <see cref="TextMeasure.Missing"/>.</summary>
        public TextMeasure Measure(IEnumerable<GlyphCode> codes) =>
            TextMeasure.Place(this, codes ?? throw new ArgumentNullException(nameof(codes)));

        /// <summary>This style with another text height.</summary>
        public TextStyle WithHeight(double height) =>
            new TextStyle(Font, BigFont, height, WidthFactor, ObliqueDegrees, Backward, UpsideDown, CodePage);

        /// <summary>This style with another width factor.</summary>
        public TextStyle WithWidthFactor(double widthFactor) =>
            new TextStyle(Font, BigFont, Height, widthFactor, ObliqueDegrees, Backward, UpsideDown, CodePage);

        /// <summary>
        /// Aligned and fit text: the style AutoCAD gives <paramref name="text"/> when it runs from
        /// <paramref name="first"/> to <paramref name="second"/>, and its rotation in degrees.
        /// <see cref="HorizontalJustification.Aligned"/> scales the height (the width factor stays),
        /// <see cref="HorizontalJustification.Fit"/> the width factor (the height stays); the text starts at
        /// <paramref name="first"/>. Backward text runs the other way, so its rotation is turned by 180°. The
        /// rotation is in [0, 360). The scale is the distance over the right edge of the justification box; when
        /// that edge lies left of the start (a text that is only a line), over its distance from the start. The
        /// style is returned unchanged when the edge is at the start.
        /// </summary>
        public TextStyle FitBetween(string text, XY first, XY second, HorizontalJustification justification,
                                    out double rotationDegrees)
        {
            if (justification != HorizontalJustification.Aligned && justification != HorizontalJustification.Fit)
            {
                throw new ArgumentException("FitBetween needs Aligned or Fit justification.", nameof(justification));
            }
            double dx = second.X - first.X, dy = second.Y - first.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            // in [0, 360), as AutoCAD stores rotations
            rotationDegrees = ShxMath.FloorMod(Math.Atan2(dy, dx) * (180.0 / Math.PI) + (Backward ? 180.0 : 0.0), 360.0);
            bool aligned = justification == HorizontalJustification.Aligned;
            TextStyle unit = aligned ? WithHeight(1.0) : WithWidthFactor(1.0);
            Box? box = unit.Measure(text).JustificationBox();
            if (box == null || box.Value.MaxX == 0) return this;
            double edge = Math.Abs(box.Value.MaxX); // left of the start only for a text that is just a line
            return aligned ? WithHeight(distance / edge) : WithWidthFactor(distance / edge);
        }
    }
}
