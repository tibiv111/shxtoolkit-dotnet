// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace ShxToolkit.Tests
{
    /// <summary>A glyph for a generated font: code, name and specification bytes (including the final 0).</summary>
    internal sealed record GlyphDef(int Code, string Name, byte[] Spec);

    /// <summary>A big-font glyph: the two stored code bytes, name and specification bytes.</summary>
    internal sealed record BigGlyphDef(byte[] CodeBytes, string Name, byte[] Spec);

    /// <summary>Builds small .shx files in memory for the tests.</summary>
    internal static class FontBuilder
    {
        public const int PenDown = 1, PenUp = 2, Div = 3, Mul = 4, Push = 5, Pop = 6, Sub = 7, Xy = 8, Xys = 9,
                         Oct = 10, Frac = 11, Bulge = 12, Bulges = 13, Skip = 14;

        public static int Vec(int length, int direction) => (length << 4) | direction;

        /// <summary>Specification bytes; negative values are stored as signed bytes.</summary>
        public static byte[] B(params int[] values) => values.Select(v => (byte)(v & 0xFF)).ToArray();

        public static GlyphDef G(int code, string name, params int[] spec) => new GlyphDef(code, name, B(spec));

        private static byte[] Latin1(string s) => s.Select(c => (byte)c).ToArray();

        private static byte[] Body(string name, byte[] spec) => Latin1(name).Concat(new byte[] { 0 }).Concat(spec).ToArray();

        /// <summary>A shapes file; info (above, below, modes, 0) becomes glyph 0 unless null.</summary>
        public static byte[] Shapes(IEnumerable<GlyphDef> glyphs, int[]? info = null, bool noInfo = false,
                                    string name = "TEST", string version = "1.0", int? first = null)
        {
            info ??= new[] { 10, 2, 0, 0 };
            var records = new List<GlyphDef>();
            if (!noInfo) records.Add(new GlyphDef(0, name, B(info)));
            records.AddRange(glyphs);
            var bodies = records.Select(r => (r.Code, Body: Body(r.Name, r.Spec))).ToList();
            using var out_ = new MemoryStream();
            var w = new BinaryWriter(out_);
            w.Write(Latin1($"AutoCAD-86 shapes {version}\r\n\x1a"));
            w.Write((short)(first ?? bodies.Min(b => b.Code)));
            w.Write((short)bodies.Max(b => b.Code));
            w.Write((short)bodies.Count);
            foreach (var (code, body) in bodies)
            {
                w.Write((short)code);
                w.Write((short)body.Length);
            }
            foreach (var (_, body) in bodies) w.Write(body);
            w.Flush();
            return out_.ToArray();
        }

        /// <summary>A unifont: uint32 count (including the info record), uint16 info length, info, then records.</summary>
        public static byte[] Unifont(IEnumerable<GlyphDef> glyphs, int[]? info = null, string name = "UTEST")
        {
            info ??= new[] { 10, 2, 0, 0, 0, 0 };
            var list = glyphs.ToList();
            byte[] infoBody = Body(name, B(info));
            using var out_ = new MemoryStream();
            var w = new BinaryWriter(out_);
            w.Write(Latin1("AutoCAD-86 unifont 1.0\r\n\x1a"));
            w.Write((uint)(list.Count + 1));
            w.Write((ushort)infoBody.Length);
            w.Write(infoBody);
            foreach (GlyphDef g in list)
            {
                byte[] body = Body(g.Name, g.Spec);
                w.Write((ushort)g.Code);
                w.Write((ushort)body.Length);
                w.Write(body);
            }
            w.Flush();
            return out_.ToArray();
        }

        /// <summary>A big font. Glyph codes are given as the two stored bytes, e.g. {0xBF, 0x85} or {'A', 0}.</summary>
        public static byte[] BigFont(IEnumerable<BigGlyphDef> glyphs, int[]? info = null,
                                     (int First, int Last)[]? ranges = null, string name = "BTEST", int emptySlots = 0)
        {
            info ??= new[] { 10, 2, 0, 0 };
            ranges ??= new[] { (0x81, 0x9F) };
            var entries = new List<BigGlyphDef> { new BigGlyphDef(new byte[] { 0, 0 }, name, B(info)) };
            entries.AddRange(glyphs);
            int n = entries.Count + emptySlots;
            using var head = new MemoryStream();
            var w = new BinaryWriter(head);
            w.Write(Latin1("AutoCAD-86 bigfont 1.0\r\n\x1a"));
            w.Write((short)8);
            w.Write((short)n);
            w.Write((short)ranges.Length);
            foreach (var (a, b) in ranges)
            {
                w.Write((short)a);
                w.Write((short)b);
            }
            w.Flush();
            int dataStart = (int)head.Length + 8 * n;
            var index = new MemoryStream();
            var data = new MemoryStream();
            var iw = new BinaryWriter(index);
            foreach (BigGlyphDef e in entries)
            {
                byte[] body = Body(e.Name, e.Spec);
                iw.Write(e.CodeBytes);
                iw.Write((short)body.Length);
                iw.Write(dataStart + (int)data.Length);
                data.Write(body, 0, body.Length);
            }
            iw.Write(new byte[8 * emptySlots]);
            iw.Flush();
            return head.ToArray().Concat(index.ToArray()).Concat(data.ToArray()).ToArray();
        }

    }
}
