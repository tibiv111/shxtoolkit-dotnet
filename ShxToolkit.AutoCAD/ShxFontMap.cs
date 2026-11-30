// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ShxToolkit.AutoCAD
{
    /// <summary>
    /// Font substitutes by file name, like AutoCAD's font mapping file (the FONTMAP system variable, acad.fmp by
    /// default). Each line of such a file is <c>font;substitute</c>: the font's file name without path or
    /// extension, a semicolon, and the substitute's file name. AutoCAD then draws and measures text whose style
    /// names that font (by file name or by full path) with the substitute.
    /// </summary>
    public sealed class ShxFontMap
    {
        private readonly Dictionary<string, string> entries;

        private ShxFontMap(Dictionary<string, string> entries)
        {
            this.entries = entries;
        }

        /// <summary>A map without entries: every style keeps its font.</summary>
        public static ShxFontMap Empty { get; } = new ShxFontMap(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        /// <summary>The entries: font name (no path or extension) to substitute file name.</summary>
        public IReadOnlyDictionary<string, string> Entries => entries;

        /// <summary>A map from entries (font name to substitute). For a name given twice the first entry counts.</summary>
        public static ShxFontMap FromEntries(IEnumerable<KeyValuePair<string, string>> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> e in entries)
            {
                string name = Key(e.Key ?? "");
                string substitute = (e.Value ?? "").Trim();
                if (name.Length > 0 && substitute.Length > 0 && !map.ContainsKey(name)) map[name] = substitute;
            }
            return new ShxFontMap(map);
        }

        /// <summary>
        /// Reads a font mapping file (.fmp): as UTF-8 when it is valid UTF-8, otherwise in
        /// <paramref name="codePage"/> (AutoCAD writes it in the system's code page, SYSCODEPAGE). Lines without a
        /// font name and a substitute are skipped.
        /// </summary>
        /// <exception cref="IOException">The file cannot be read.</exception>
        /// <exception cref="NotSupportedException">The code page is not one of <see cref="CodePages.Supported"/>.</exception>
        public static ShxFontMap Load(string path, int codePage = 1252)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            byte[] data = File.ReadAllBytes(path);
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(data);
                if (text.Length > 0 && text[0] == (char)0xFEFF) text = text.Substring(1); // a byte-order mark
            }
            catch (DecoderFallbackException)
            {
                text = CodePages.Decode(codePage, data);
            }
            var pairs = new List<KeyValuePair<string, string>>();
            foreach (string line in text.Split('\n'))
            {
                int semicolon = line.IndexOf(';');
                if (semicolon > 0) pairs.Add(new KeyValuePair<string, string>(line.Substring(0, semicolon), line.Substring(semicolon + 1)));
            }
            return FromEntries(pairs);
        }

        /// <summary>The substitute for a style's font (a file name or a full path), or null when the map has none.</summary>
        public string? Substitute(string fontFile)
        {
            if (string.IsNullOrWhiteSpace(fontFile)) return null;
            return entries.TryGetValue(Key(fontFile), out string? substitute) ? substitute : null;
        }

        /// <summary>A font's map key: its file name without path or extension.</summary>
        private static string Key(string fontFile)
        {
            string name = fontFile.Trim();
            try
            {
                name = Path.GetFileNameWithoutExtension(name);
            }
            catch (ArgumentException)
            {
                // a name with characters a path cannot have: used as it is
            }
            return name.Trim();
        }

        /// <summary>The number of entries.</summary>
        public int Count => entries.Count;

        /// <inheritdoc />
        public override string ToString() => string.Join("; ", entries.Select(e => e.Key + "=" + e.Value));
    }
}
