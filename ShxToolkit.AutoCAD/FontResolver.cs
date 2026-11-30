// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using CoreApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace ShxToolkit.AutoCAD
{
    /// <summary>The SHX fonts of a text style, found the way AutoCAD finds them.</summary>
    internal sealed class StyleFonts
    {
        public StyleFonts(ShxFont font, string fontPath, ShxFont? bigFont, string? bigFontPath, bool substituted,
                          bool mapped, bool bigFontMissing)
        {
            BigFontMissing = bigFontMissing;
            Font = font;
            FontPath = fontPath;
            BigFont = bigFont;
            BigFontPath = bigFontPath;
            Substituted = substituted;
            Mapped = mapped;
        }

        public ShxFont Font { get; }
        public string FontPath { get; }
        public ShxFont? BigFont { get; }
        public string? BigFontPath { get; }
        public bool Substituted { get; }
        public bool Mapped { get; }
        public bool BigFontMissing { get; }
    }

    /// <summary>Finds and caches the fonts of text styles. Fonts are read once per file and version.</summary>
    internal static class FontResolver
    {
        private static readonly ConcurrentDictionary<string, CachedFont> Cache =
            new ConcurrentDictionary<string, CachedFont>(StringComparer.OrdinalIgnoreCase);
        private static readonly object FontMapLock = new object();
        private static (string Path, long Length, DateTime Written, ShxFontMap Map, DateTime Checked)? activeFontMap;
        private static readonly TimeSpan FontMapCheckInterval = TimeSpan.FromSeconds(1);
        private static int? systemCodePage;

        /// <summary>
        /// The fonts of the text style <paramref name="styleId"/>, or null with a reason when the style is not
        /// an SHX style (TrueType) or its main font cannot be found (and no alternate font either).
        /// </summary>
        public static StyleFonts? Resolve(Database db, ObjectId styleId, ShxMeasureOptions options, out string reason) =>
            Resolve(db, styleId, db, options, out reason);

        /// <summary>
        /// The fonts of the text style <paramref name="styleId"/> of <paramref name="styleDb"/>, found as for the
        /// drawing <paramref name="findDb"/> (its folder and search paths): for the pieces of an MText exploded in a
        /// scratch database, the user's drawing.
        /// </summary>
        public static StyleFonts? Resolve(Database styleDb, ObjectId styleId, Database findDb, ShxMeasureOptions options,
                                          out string reason)
        {
            Database db = styleDb;
            string fileName, bigFileName;
            bool shapeFile;
            try
            {
                using Transaction tr = db.TransactionManager.StartOpenCloseTransaction();
                if (!(tr.GetObject(styleId, OpenMode.ForRead) is TextStyleTableRecord style))
                {
                    reason = "the text has no text style";
                    return null;
                }
                fileName = style.FileName ?? "";
                bigFileName = style.BigFontFileName ?? "";
                shapeFile = style.IsShapeFile;
                // A TrueType style has a typeface (its file name may be empty, or a name without extension, as in the
                // styles MText.Explode makes for inline font changes).
                bool trueType = !string.IsNullOrEmpty(style.Font.TypeFace);
                tr.Commit();
                if (trueType || IsTrueType(fileName))
                {
                    reason = "the text style uses a TrueType font, not an SHX font";
                    return null;
                }
            }
            catch (Autodesk.AutoCAD.Runtime.Exception e)
            {
                reason = "the text style cannot be read: " + e.Message; // e.g. a null or erased style id
                return null;
            }

            // As in AutoCAD: the font map's substitute (FONTMAP) when it has one and it can be found; otherwise the
            // style's font; when that is missing or unreadable, the alternate font (FONTALT).
            ShxFontMap map = options.FontMap ?? ActiveFontMap();
            string? fontPath = null;
            ShxFont? font = null;
            bool mapped = false;
            string? mappedName = map.Substitute(fileName);
            if (mappedName != null)
            {
                if (IsTrueType(mappedName))
                {
                    reason = $"the font map replaces '{fileName}' with the TrueType font '{mappedName}', not an SHX font";
                    return null;
                }
                fontPath = Find(mappedName, findDb, shapeFile);
                font = fontPath != null ? Load(fontPath, out _) : null;
                mapped = font != null && !SamePath(fontPath, Find(fileName, findDb, shapeFile)); // not an identity line
            }
            reason = "";
            if (font == null)
            {
                fontPath = Find(fileName, findDb, shapeFile);
                // AutoCAD draws a font file it finds that is not an SHX font (a PostScript .pfb) as that font (measured)
                if (fontPath != null && Path.HasExtension(fontPath)
                    && !string.Equals(Path.GetExtension(fontPath), ".shx", StringComparison.OrdinalIgnoreCase))
                {
                    reason = $"the text style uses the font file '{fontPath}', which is not an SHX font";
                    return null;
                }
                font = fontPath != null ? Load(fontPath, out reason) : null;
            }
            bool substituted = false;
            if (font == null)
            {
                string alternate = options.FontAlternate ?? Sysvar("FONTALT") ?? "";
                string? alternatePath = alternate.Length > 0 ? Find(alternate, findDb, false) : null;
                ShxFont? substitute = alternatePath != null ? Load(alternatePath, out _) : null;
                if (substitute == null)
                {
                    reason = fontPath == null ? $"font '{fileName}' not found" : $"font '{fontPath}' cannot be read";
                    return null;
                }
                font = substitute;
                fontPath = alternatePath!;
                substituted = true;
            }

            // The big font: the font map's substitute when it has one and it can be found, otherwise the style's.
            // Big fonts are SHX fonts only, so a TrueType substitute is ignored (inferred, not measured).
            ShxFont? big = null;
            string? bigPath = null;
            bool hasBig = !string.IsNullOrWhiteSpace(bigFileName);
            string? mappedBig = hasBig ? map.Substitute(bigFileName) : null;
            if (mappedBig != null && !IsTrueType(mappedBig))
            {
                bigPath = Find(mappedBig, findDb, false);
                big = bigPath != null ? Load(bigPath, out _) : null;
                mapped |= big != null && !SamePath(bigPath, Find(bigFileName, findDb, false));
            }
            if (big == null && hasBig)
            {
                bigPath = Find(bigFileName, findDb, false);
                big = bigPath != null ? Load(bigPath, out _) : null;
            }
            // AutoCAD 2026 gives the texts of a style whose big font is missing no extents (measured)
            bool bigMissing = hasBig && big == null;
            if (bigMissing && !options.IgnoreMissingBigFont)
            {
                reason = $"the big font '{bigFileName}' is not found or cannot be read (AutoCAD gives the text no extents then)";
                return null;
            }
            reason = "";
            return new StyleFonts(font, fontPath!, big, big != null ? bigPath : null, substituted, mapped, bigMissing); // a font implies its path
        }

        /// <summary>
        /// The code page AutoCAD measures with: SYSCODEPAGE, the system's. It is the same for every drawing, also
        /// for one saved with another code page (DWGCODEPAGE then shows the system's too). 1252 when the
        /// system's code page is not one of <see cref="CodePages.Supported"/>.
        /// </summary>
        public static int CodePage(ShxMeasureOptions options)
        {
            if (options.CodePage.HasValue) return options.CodePage.Value;
            if (systemCodePage is int known) return known; // the system's code page does not change in a session
            string? value = Sysvar("SYSCODEPAGE");
            if (value == null) return 1252; // not read (e.g. off AutoCAD's main thread): not cached
            int number;
            try
            {
                number = CodePages.Parse(value);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
            {
                number = 1252;
            }
            systemCodePage = number;
            return number;
        }

        private static bool SamePath(string? a, string? b)
        {
            if (a == null || b == null) return false;
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// AutoCAD's active font map: the file FONTMAP names, read again when it changes (checked at most once a
        /// second; <see cref="Clear"/> forces a check). Empty when there is none or it cannot be read.
        /// </summary>
        private static ShxFontMap ActiveFontMap()
        {
            lock (FontMapLock)
            {
                if (activeFontMap is { } recent && DateTime.UtcNow - recent.Checked < FontMapCheckInterval) return recent.Map;
            }
            string? path;
            try
            {
                path = HostApplicationServices.Current.FontMapFileName;
            }
            catch (Exception)
            {
                return NoFontMap(); // no host services (outside AutoCAD) or no font map
            }
            if (string.IsNullOrEmpty(path)) return NoFontMap();
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return NoFontMap();
                lock (FontMapLock)
                {
                    if (activeFontMap is { } c && string.Equals(c.Path, info.FullName, StringComparison.OrdinalIgnoreCase)
                        && c.Length == info.Length && c.Written == info.LastWriteTimeUtc)
                    {
                        activeFontMap = (c.Path, c.Length, c.Written, c.Map, DateTime.UtcNow);
                        return c.Map;
                    }
                    ShxFontMap map = ShxFontMap.Load(info.FullName, CodePage(ShxMeasureOptions.Default));
                    activeFontMap = (info.FullName, info.Length, info.LastWriteTimeUtc, map, DateTime.UtcNow);
                    return map;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException
                                      || e is NotSupportedException || e is InvalidDataException)
            {
                return NoFontMap(); // InvalidDataException: the code page's table to decode the file is damaged
            }
        }

        /// <summary>No font map, remembered like a map (checked again after a second).</summary>
        private static ShxFontMap NoFontMap()
        {
            lock (FontMapLock) activeFontMap = ("", 0, DateTime.MinValue, ShxFontMap.Empty, DateTime.UtcNow);
            return ShxFontMap.Empty;
        }

        /// <summary>Forgets all cached fonts and the cached font map.</summary>
        public static void Clear()
        {
            Cache.Clear();
            lock (FontMapLock) activeFontMap = null;
        }

        public static int Count => Cache.Count;

        /// <summary>
        /// Whether the font name of an MText font change is an SHX font: it has the .shx extension, or it has none
        /// and the font search finds name.shx (with <paramref name="db"/>'s folder and AutoCAD's support paths).
        /// </summary>
        public static bool IsShxFontName(string name, Database db)
        {
            if (string.Equals(Path.GetExtension(name), ".shx", StringComparison.OrdinalIgnoreCase)) return true;
            if (Path.HasExtension(name)) return false; // a TrueType or other font file
            string? found = Find(name + ".shx", db, false);
            return found != null && string.Equals(Path.GetExtension(found), ".shx", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTrueType(string fileName)
        {
            string extension = Path.GetExtension(fileName).ToLowerInvariant();
            return extension == ".ttf" || extension == ".ttc" || extension == ".otf";
        }

        /// <summary>
        /// The font file AutoCAD finds for a name: the name itself (name.shx first when it has no extension); a
        /// missing name with another extension as name.shx (measured: "romans.v2" is drawn with romans.shx). A full
        /// path from another computer is also looked for by its file name on this one's search paths.
        /// </summary>
        private static string? Find(string name, Database db, bool shapeFile)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var candidates = new System.Collections.Generic.List<string>();
            void Add(string n)
            {
                if (!Path.HasExtension(n)) candidates.AddRange(new[] { n + ".shx", n });
                else if (string.Equals(Path.GetExtension(n), ".shx", StringComparison.OrdinalIgnoreCase)) candidates.Add(n);
                else candidates.AddRange(new[] { n, Path.ChangeExtension(n, ".shx") });
            }
            Add(name);
            string bare = Path.GetFileName(name);
            if (bare.Length > 0 && bare != name) Add(bare);
            foreach (string candidate in candidates)
            {
                try
                {
                    string found = HostApplicationServices.Current.FindFile(
                        candidate, db, shapeFile ? FindFileHint.CompiledShapeFile : FindFileHint.FontFile);
                    if (!string.IsNullOrEmpty(found) && File.Exists(found)) return found;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    // not found on AutoCAD's search paths
                }
            }
            return Path.IsPathFullyQualified(name) && File.Exists(name) ? Path.GetFullPath(name) : null; // never the current folder
        }

        private static ShxFont? Load(string path, out string reason)
        {
            try
            {
                var info = new FileInfo(path);
                CachedFont? cached = Cache.TryGetValue(path, out CachedFont? c) ? c : null;
                if (cached != null && cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)
                {
                    reason = "";
                    return cached.Font;
                }
                var font = ShxFont.Load(path);
                Cache[path] = new CachedFont(font, info.Length, info.LastWriteTimeUtc);
                reason = "";
                return font;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ShxFormatException)
            {
                reason = $"cannot read '{path}': {e.Message}";
                return null;
            }
        }

        private static string? Sysvar(string name)
        {
            try
            {
                return Convert.ToString(CoreApplication.GetSystemVariable(name), CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private sealed class CachedFont
        {
            public CachedFont(ShxFont font, long length, DateTime written)
            {
                Font = font;
                Length = length;
                Written = written;
            }

            public ShxFont Font { get; }
            public long Length { get; }
            public DateTime Written { get; }
        }
    }
}
