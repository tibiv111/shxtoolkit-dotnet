// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ShxToolkit
{
    /// <summary>
    /// The Windows code pages a <see cref="TextStyle"/> can use: the ANSI code pages Windows (and so AutoCAD) runs
    /// with. They convert exactly as Windows does, with tables built into the library, so the results do not
    /// depend on the platform or runtime.
    /// </summary>
    public static class CodePages
    {
        /// <summary>
        /// Thai 874, Japanese 932, Simplified Chinese 936, Korean 949, Traditional Chinese 950, Central European
        /// 1250, Cyrillic 1251, Western 1252, Greek 1253, Turkish 1254, Hebrew 1255, Arabic 1256, Baltic 1257,
        /// Vietnamese 1258 and Korean (Johab) 1361.
        /// </summary>
        public static IReadOnlyList<int> Supported { get; } =
            Array.AsReadOnly(new[] { 874, 932, 936, 949, 950, 1250, 1251, 1252, 1253, 1254, 1255, 1256, 1257, 1258, 1361 });

        /// <summary>Whether the code page is one of <see cref="Supported"/>.</summary>
        public static bool IsSupported(int codePage) => Supported.Contains(codePage);

        /// <summary>The bytes of one character (a Unicode code point) in the code page, or null when it has no
        /// exact equivalent there.</summary>
        /// <exception cref="NotSupportedException">The code page is not one of <see cref="Supported"/>.</exception>
        public static byte[]? Encode(int codePage, int codePoint) => WindowsCodePage.Get(codePage).Encode(codePoint);

        /// <summary>Text from bytes in the code page; a byte or byte pair that is no character becomes U+FFFD.</summary>
        /// <exception cref="NotSupportedException">The code page is not one of <see cref="Supported"/>.</exception>
        public static string Decode(int codePage, byte[] bytes) => WindowsCodePage.Get(codePage).Decode(bytes);

        /// <summary>The one character (a code point) two bytes stand for in the code page, or null when they are
        /// not one character.</summary>
        /// <exception cref="NotSupportedException">The code page is not one of <see cref="Supported"/>.</exception>
        public static int? DecodePair(int codePage, byte lead, byte trail) =>
            WindowsCodePage.Get(codePage).DecodePair(lead, trail);

        /// <summary>
        /// The number of a code page given as a number or a name: "932", "cp932", "ANSI_932" (AutoCAD's
        /// SYSCODEPAGE and DWGCODEPAGE form), "windows-1252".
        /// </summary>
        /// <exception cref="ArgumentException">Not a code page name.</exception>
        /// <exception cref="NotSupportedException">Not one of <see cref="Supported"/>.</exception>
        public static int Parse(string name)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            string text = name.Trim().ToLowerInvariant();
            foreach (string prefix in new[] { "ansi_", "windows-", "cp" })
            {
                if (text.StartsWith(prefix, StringComparison.Ordinal))
                {
                    text = text.Substring(prefix.Length);
                    break;
                }
            }
            if (text.Length == 0 || text.Length > 6 || !text.All(c => c >= '0' && c <= '9'))
            {
                throw new ArgumentException($"Not a code page: '{name}'.", nameof(name));
            }
            int number = int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
            if (!IsSupported(number))
            {
                throw new NotSupportedException($"Code page {number} is not supported; supported: {string.Join(", ", Supported)}.");
            }
            return number;
        }
    }
}
