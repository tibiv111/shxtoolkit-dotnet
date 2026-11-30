// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;

namespace ShxToolkit.Tests
{
    /// <summary>Corrupted fonts are read, interpreted and measured without exceptions.</summary>
    public class RobustnessTests
    {
        private static readonly GlyphDef[] Glyphs =
        {
            G(65, "A", PenDown, Vec(10, 0), Oct, 5, 0x12, Frac, 10, 20, 0, 5, 0x23, Bulges, 4, 4, 50, 2, -3, -90, 0, 0, 0),
            G(66, "B", Push, Sub, 65, Pop, Mul, 3, Xys, 1, 2, -3, 4, 0, 0, Div, 3, Skip, Vec(3, 2), 0),
            G(63, "?", PenDown, Bulge, 5, 5, 127, Vec(2, 0), 0),
        };

        [Theory]
        [InlineData("shapes")]
        [InlineData("unifont")]
        [InlineData("bigfont")]
        public void RandomBytesNeverThrow(string kind)
        {
            byte[] clean = kind == "shapes" ? Shapes(Glyphs)
                : kind == "unifont" ? Unifont(Glyphs)
                : BigFont(Glyphs.Select(g => new BigGlyphDef(new[] { (byte)g.Code, (byte)0 }, g.Name, g.Spec)),
                          info: new[] { 15, 0, 2, 14, 0 });
            var random = new Random(1234);
            for (int run = 0; run < 300; run++)
            {
                byte[] data = (byte[])clean.Clone();
                int changes = 1 + random.Next(8);
                for (int k = 0; k < changes; k++)
                {
                    int at = 25 + random.Next(data.Length - 25); // keep the signature
                    data[at] = (byte)random.Next(256);
                }
                if (random.Next(4) == 0) data = data.Take(25 + random.Next(data.Length - 25)).ToArray();

                var font = new ShxFont(data);
                foreach (Glyph g in font.Glyphs)
                {
                    GlyphOutline o = font.GetOutline(g);
                    o.Extents();
                    o.InkBox();
                    o.Polylines();
                }
                var style = new TextStyle(font, height: 2.5, widthFactor: 0.8, obliqueDegrees: 15);
                TextMeasure m = style.Measure("AB?%%d\\U+0041\\M+18140");
                m.Extents(30, new XY(1, 2));
                m.InkBox(30);
                m.LineBox(30);
                m.Lines(30);
            }
        }
    }
}
