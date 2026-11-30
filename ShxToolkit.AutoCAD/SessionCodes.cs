// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;

namespace ShxToolkit.AutoCAD
{
    /// <summary>
    /// AutoCAD keeps a \M+nXXXX code that is no character of its code page as a private-use character
    /// (U+E800–U+E8FF) in a text's <c>TextString</c>, from a table that belongs to the AutoCAD session: the first
    /// 256 such codes the session meets, in order of first use. AutoCAD writes such a character back as its
    /// \M+ code when it writes DXF; that is how the table is read here. A slot no code uses is written (and drawn)
    /// as \M+00000; it may be taken later in the session, so it is read again when met (at most once a second).
    /// </summary>
    internal static class SessionCodes
    {
        private const int First = 0xE800, Count = 256;
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);
        private static readonly object Lock = new object();
        private const string FreeSlot = "\\M+00000"; // how AutoCAD writes a slot no code uses (it draws nothing)
        private static readonly string?[] Codes = new string?[Count]; // slot → its \M+ code, or null
        private static readonly bool[] Free = new bool[Count]; // slots the last reading found unused
        private static DateTime lastRead = DateTime.MinValue;

        /// <summary>Whether the text holds a slot character.</summary>
        public static bool Contains(string text)
        {
            foreach (char c in text)
            {
                if (c >= First && c < First + Count) return true;
            }
            return false;
        }

        /// <summary>
        /// The text with each slot character replaced by its \M+ code. The table is read when the text holds a slot
        /// it does not know or found free (at most once a second). <paramref name="complete"/> is false when a slot's
        /// code could not be found (the character is left as it is), or when a free slot could not be checked again
        /// because the table was read less than a second ago (it is measured as free).
        /// </summary>
        public static string Resolve(string text, bool read, out bool complete)
        {
            if (!read)
            {
                complete = !Contains(text); // nothing looked up: the slot characters stay as they are
                return text;
            }
            lock (Lock)
            {
                bool fresh = false;
                if (Unknown(text) && DateTime.UtcNow - lastRead >= RefreshInterval) fresh = Read();
                var resolved = new StringBuilder(text.Length + 16);
                complete = true;
                foreach (char c in text)
                {
                    if (c < First || c >= First + Count)
                    {
                        resolved.Append(c);
                        continue;
                    }
                    string? code = Codes[c - First];
                    if (code == null && Free[c - First])
                    {
                        code = FreeSlot;
                        if (!fresh) complete = false; // possibly taken since the last reading
                    }
                    if (code == null) complete = false;
                    resolved.Append(code ?? c.ToString());
                }
                return resolved.ToString();
            }
        }

        /// <summary>Forgets the table (it is read again when next needed).</summary>
        public static void Clear()
        {
            lock (Lock)
            {
                Array.Clear(Codes, 0, Count);
                Array.Clear(Free, 0, Count);
                lastRead = DateTime.MinValue;
            }
        }

        private static bool Unknown(string text)
        {
            foreach (char c in text)
            {
                if (c >= First && c < First + Count && Codes[c - First] == null) return true;
            }
            return false;
        }

        /// <summary>
        /// Reads the session's table: a side database with one text per slot ("000" + the slot character, ...),
        /// written as DXF to a temporary file and read back. Typing a slot character does not take a slot. When the
        /// DXF cannot be written, the table stays as it was. Like the rest of the layer, this runs on AutoCAD's main
        /// thread. True when the table was read.
        /// </summary>
        private static bool Read()
        {
            lastRead = DateTime.UtcNow;
            string path = Path.Combine(Path.GetTempPath(), "ShxToolkit-" + Guid.NewGuid().ToString("N") + ".dxf");
            try
            {
                using (var db = new Database(true, true))
                {
                    // The side database is the working database only while it is filled and written, and never
                    // when it is disposed. Without a working database (no drawing open) nothing is swapped.
                    Database? entry = HostApplicationServices.WorkingDatabase;
                    if (entry != null) HostApplicationServices.WorkingDatabase = db;
                    try
                    {
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                            for (int k = 0; k < Count; k++)
                            {
                                var text = new DBText
                                {
                                    Height = 1.0,
                                    TextString = k.ToString("000", CultureInfo.InvariantCulture) + (char)(First + k),
                                };
                                space.AppendEntity(text);
                                tr.AddNewlyCreatedDBObject(text, true);
                            }
                            tr.Commit();
                        }
                        db.DxfOut(path, 16, DwgVersion.Current);
                    }
                    finally
                    {
                        if (entry != null) HostApplicationServices.WorkingDatabase = entry;
                    }
                }
                Parse(File.ReadAllLines(path, Encoding.UTF8));
                return true;
            }
            catch (Exception e) when (e is Autodesk.AutoCAD.Runtime.Exception || e is IOException
                                      || e is UnauthorizedAccessException || e is InvalidOperationException
                                      || e is ArgumentException)
            {
                return false; // the table stays as it was; such slots are measured as they are and reported
            }
            finally
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // a temporary file
                }
            }
        }

        /// <summary>
        /// A text's literal \M+nXXXX codes with their backslash written as \U+005C, so they are measured as the
        /// characters they are. AutoCAD measures a literal \M+ code in a text's stored string so when the style has
        /// no big font (with a big font it measures the code).
        /// </summary>
        public static string Literal(string text)
        {
            if (text.IndexOf("\\M+", StringComparison.OrdinalIgnoreCase) < 0) return text;
            var result = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                bool code = text[i] == '\\' && i + 2 < text.Length && (text[i + 1] == 'M' || text[i + 1] == 'm') && text[i + 2] == '+';
                result.Append(code ? "\\U+005C" : text[i].ToString());
            }
            return result.ToString();
        }

        /// <summary>The TEXT strings of the DXF: "kkk" + "\M+nXXXX" for a slot in use, "kkk\M+00000" for a free one.</summary>
        private static void Parse(string[] dxf)
        {
            Array.Clear(Free, 0, Count);
            for (int i = 0; i + 1 < dxf.Length; i += 2)
            {
                if (dxf[i].Trim() != "1") continue;
                string value = dxf[i + 1];
                if (value.Length != 11 || value[3] != '\\' || value[4] != 'M' || value[5] != '+') continue;
                if (!int.TryParse(value.Substring(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int k)
                    || k >= Count || value[6] < '0' || value[6] > '9') continue;
                if (!int.TryParse(value.Substring(7, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) continue;
                string code = value.Substring(3); // "\M+nXXXX"
                if (code == FreeSlot)
                {
                    Codes[k] = null;
                    Free[k] = true;
                }
                else
                {
                    Codes[k] = code;
                }
            }
        }
    }
}
