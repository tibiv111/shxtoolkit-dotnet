// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace ShxToolkit
{
    /// <summary>Horizontal justification of single-line text (AutoCAD's TextHorizontalMode).</summary>
    public enum HorizontalJustification
    {
        /// <summary>Starts at the alignment point (the insertion point).</summary>
        Left,

        /// <summary>Centered on the alignment point.</summary>
        Center,

        /// <summary>Ends at the alignment point.</summary>
        Right,

        /// <summary>Runs between two points; the height is scaled, the width factor kept.</summary>
        Aligned,

        /// <summary>Centered horizontally and vertically (the middle of the text's box) on the alignment point.</summary>
        Middle,

        /// <summary>Runs between two points; the width factor is scaled, the height kept.</summary>
        Fit,
    }

    /// <summary>Vertical justification of single-line text (AutoCAD's TextVerticalMode).</summary>
    public enum VerticalJustification
    {
        /// <summary>The baseline.</summary>
        Baseline,

        /// <summary>The descender line: the font's descent (the big font's when the style has one).</summary>
        Bottom,

        /// <summary>Half the text height.</summary>
        Middle,

        /// <summary>The text height.</summary>
        Top,
    }
}
