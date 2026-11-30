// Copyright (c) 2026 Tibor Váncza
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using Xunit;
using static ShxToolkit.Tests.FontBuilder;

namespace ShxToolkit.Tests
{
    public class CliTests
    {
        private static (int Code, string Out, string Err) Run(params string[] args)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            int code = ShxToolkit.Cli.Program.Run(args, output, error);
            return (code, output.ToString(), error.ToString());
        }

        private static string TempFont(byte[] data)
        {
            string path = Path.Combine(Path.GetTempPath(), $"shxtoolkit-test-{System.Guid.NewGuid():N}.shx");
            File.WriteAllBytes(path, data);
            return path;
        }

        [Fact]
        public void GlyphAndText()
        {
            string path = TempFont(Shapes(new[] { G(65, "A", PenDown, Vec(10, 0), Vec(10, 4), PenUp, Vec(2, 0), 0) }));
            try
            {
                var (code, output, error) = Run(path, "--glyph", "A", "--points", "--text", "AA", "--height", "2.5");
                Assert.Equal(0, code);
                Assert.Equal("", error);
                Assert.Contains("type:        shapes 1.0", output);
                Assert.Contains("extents:   x 0 .. 10, y 0 .. 10", output);
                Assert.Contains("line (0, 0) -> (10, 0)", output);
                Assert.Contains("advance:   6", output);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void UsageErrors()
        {
            Assert.Equal(2, Run().Code);
            Assert.Equal(2, Run("font.shx", "--height", "abc").Code);
            Assert.Equal(2, Run("font.shx", "--nonsense").Code);
            Assert.Equal(0, Run("--help").Code);
        }

        [Fact]
        public void UnreadableFont()
        {
            string path = TempFont(new byte[] { 1, 2, 3 });
            try
            {
                var (code, _, error) = Run(path);
                Assert.Equal(1, code);
                Assert.Contains("not an SHX file", error);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void EmptyFontPath() => Assert.Equal(1, Run("").Code);

        [Fact]
        public void GlyphNotInTheCodePage()
        {
            string path = TempFont(Shapes(new[] { G(65, "A", Vec(1, 0), 0), G(63, "?", Vec(1, 0), 0) }));
            try
            {
                var (code, output, _) = Run(path, "--glyph", "Ж");
                Assert.Equal(0, code);
                Assert.Contains("not a character of code page 1252", output);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void BadGlyphArgument()
        {
            string path = TempFont(Shapes(new[] { G(65, "A", Vec(1, 0), 0) }));
            try
            {
                var (code, _, error) = Run(path, "--glyph", "AB");
                Assert.Equal(2, code);
                Assert.Contains("single character", error);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
