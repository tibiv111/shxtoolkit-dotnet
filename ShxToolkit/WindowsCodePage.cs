// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace ShxToolkit
{
    /// <summary>
    /// A Windows ANSI code page, converting exactly as Windows does (no best fit). The tables are embedded in the
    /// assembly (CodePages/cpNNN.bin), so the results are the same on every platform and runtime. A table is
    /// read the first time its code page is used.
    /// </summary>
    /// <remarks>
    /// Table format (little-endian, the whole file compressed with raw DEFLATE):
    /// "SHXCP1", u16 code page, u8 kind (1 = single-byte, 2 = double-byte), u8 0;
    /// u16[256]: the character of each single byte (0xFFFF: none; 0xFFFE: a lead byte);
    /// for each lead byte, ascending: u16[256], the character of (lead, trail) (0xFFFF: none);
    /// u32 n, then n × (u16 character, u16 bytes): where encoding differs from the first byte sequence that
    /// decodes to the character; bytes is a single byte (&lt; 0x100), lead &lt;&lt; 8 | trail, or 0xFFFF for none.
    /// </remarks>
    internal sealed class WindowsCodePage
    {
        private const ushort NoChar = 0xFFFF, LeadByte = 0xFFFE;
        private static readonly ConcurrentDictionary<int, Lazy<WindowsCodePage>> Cache =
            new ConcurrentDictionary<int, Lazy<WindowsCodePage>>();

        private readonly ushort[] single;
        private readonly ushort[]?[] pairs = new ushort[256][];
        private readonly Dictionary<int, ushort> encoding = new Dictionary<int, ushort>();

        private WindowsCodePage(int number, byte[] data)
        {
            if (data.Length < 10 + 512 + 4 || data[0] != 'S' || data[1] != 'H' || data[2] != 'X' || data[3] != 'C'
                || data[4] != 'P' || data[5] != '1' || U16(data, 6) != number)
            {
                throw new InvalidDataException($"The table of code page {number} is damaged.");
            }
            Number = number;
            IsDoubleByte = data[8] == 2;
            int pos = 10;
            single = Row(data, ref pos);
            for (int lead = 0; lead < 256; lead++)
            {
                if (single[lead] == LeadByte) pairs[lead] = Row(data, ref pos);
            }
            // every character to the first byte sequence (in byte order) that decodes to it, then the exceptions
            for (int lead = 255; lead >= 0; lead--)
            {
                ushort[]? row = pairs[lead];
                if (row == null) continue;
                for (int trail = 255; trail >= 0; trail--)
                {
                    if (row[trail] != NoChar) encoding[row[trail]] = (ushort)(lead << 8 | trail);
                }
            }
            for (int b = 255; b >= 0; b--)
            {
                if (single[b] != NoChar && single[b] != LeadByte) encoding[single[b]] = (ushort)b;
            }
            int count = (int)(U16(data, pos) | (uint)U16(data, pos + 2) << 16);
            pos += 4;
            for (int k = 0; k < count; k++, pos += 4)
            {
                ushort c = U16(data, pos), value = U16(data, pos + 2);
                if (value == NoChar) encoding.Remove(c);
                else encoding[c] = value;
            }
        }

        /// <summary>The code page number.</summary>
        public int Number { get; }

        /// <summary>Whether characters can take two bytes.</summary>
        public bool IsDoubleByte { get; }

        /// <summary>The code page with this number.</summary>
        /// <exception cref="NotSupportedException">The code page is not one of <see cref="CodePages.Supported"/>.</exception>
        public static WindowsCodePage Get(int number)
        {
            if (!CodePages.IsSupported(number))
            {
                throw new NotSupportedException(
                    $"Code page {number} is not supported; supported: {string.Join(", ", CodePages.Supported)}.");
            }
            return Cache.GetOrAdd(number, n => new Lazy<WindowsCodePage>(() => Load(n))).Value;
        }

        /// <summary>The bytes of one character (a Unicode code point), or null when the code page has no exact
        /// equivalent.</summary>
        public byte[]? Encode(int codePoint)
        {
            if (codePoint < 0 || codePoint > 0xFFFF || !encoding.TryGetValue(codePoint, out ushort v)) return null;
            return v < 0x100 ? new[] { (byte)v } : new[] { (byte)(v >> 8), (byte)v };
        }

        /// <summary>The one character two bytes stand for (a code point), or null when they are not one character.</summary>
        public int? DecodePair(byte lead, byte trail)
        {
            ushort[]? row = pairs[lead];
            if (row == null || row[trail] == NoChar) return null;
            return row[trail];
        }

        /// <summary>Text from bytes; a byte or byte pair that is no character becomes U+FFFD.</summary>
        public string Decode(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            var text = new System.Text.StringBuilder(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                ushort c = single[bytes[i]];
                ushort[]? row = pairs[bytes[i]];
                if (c == LeadByte && row != null && i + 1 < bytes.Length && row[bytes[i + 1]] != NoChar)
                {
                    text.Append((char)row[bytes[++i]]);
                }
                else
                {
                    text.Append(c == NoChar || c == LeadByte ? (char)0xFFFD : (char)c);
                }
            }
            return text.ToString();
        }

        private static WindowsCodePage Load(int number)
        {
            string name = $"ShxToolkit.CodePages.cp{number}.bin";
            using Stream raw = typeof(WindowsCodePage).Assembly.GetManifestResourceStream(name)
                               ?? throw new InvalidDataException($"The table of code page {number} is missing.");
            using var inflate = new DeflateStream(raw, CompressionMode.Decompress);
            using var buffer = new MemoryStream();
            inflate.CopyTo(buffer);
            return new WindowsCodePage(number, buffer.ToArray());
        }

        private static ushort[] Row(byte[] data, ref int pos)
        {
            if (pos + 512 > data.Length) throw new InvalidDataException("A code-page table is truncated.");
            var row = new ushort[256];
            for (int k = 0; k < 256; k++, pos += 2) row[k] = U16(data, pos);
            return row;
        }

        private static ushort U16(byte[] data, int pos)
        {
            if (pos + 2 > data.Length) throw new InvalidDataException("A code-page table is truncated.");
            return (ushort)(data[pos] | data[pos + 1] << 8);
        }
    }
}
