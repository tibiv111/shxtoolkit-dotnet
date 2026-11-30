# ShxToolkit for .NET

[![CI](https://github.com/tibiv111/shxtoolkit-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/tibiv111/shxtoolkit-dotnet/actions/workflows/ci.yml)

**Measure AutoCAD SHX text without AutoCAD.** ShxToolkit reads AutoCAD `.shx` fonts and computes the extents and placement of glyphs and single-line text the way AutoCAD 2026 does, to within 1e-6 of the text height.

The SHX toolkit comes in two packages with the same rules and identical results: **ShxToolkit** for .NET (this one) and [**shxtoolkit**](https://github.com/tibiv111/shxtoolkit-python) for Python.

- **`ShxToolkit`:**
  - netstandard2.0 with no dependencies: runs in .NET Framework 4.8 and .NET 8 (AutoCAD plugins of both generations, services, tools);
  - reads every SHX kind: shapes fonts (1.0 and 1.1), unifonts, big fonts and extended big fonts;
  - gives AutoCAD's box (`DBText.GeometricExtents`), the tight ink box, the line box, the advance and the drawn polylines, for any height, width factor, oblique angle, rotation and mirroring, with the lines of underline, overline and strike-through;
  - places justified text as AutoCAD does: left, center, right and middle at any vertical position, plus aligned and fit;
  - understands AutoCAD's text codes (`%%d %%p %%c %%% %%nnn`, `\U+xxxx`, `\M+nxxxx`), big fonts and the Windows code pages, with Windows' own tables built in (the same results on every platform);
  - never throws on damaged font data (problems are reported); immutable, thread-safe types; glyph outlines are cached.
- **`ShxToolkit.AutoCAD`:** extension methods that measure AutoCAD's `DBText`, `AttributeReference`, `AttributeDefinition` and `MText` entities with this library (AutoCAD 2025 and later). They work in the open drawing and in drawings read with `ReadDwgFile`, and only read the entities.

## Contents

- [Installation](#installation)
- [Quick start](#quick-start)
- [In AutoCAD](#in-autocad)
- [Concepts](#concepts)
- [API overview](#api-overview)
- [Command-line tool](#command-line-tool)
- [How AutoCAD measures SHX text](#how-autocad-measures-shx-text)
- [How AutoCAD measures MText](#how-autocad-measures-mtext)
- [Accuracy and limits](#accuracy-and-limits)
- [Fonts](#fonts)
- [Building and testing](#building-and-testing)
- [License](#license)

## Installation

```text
dotnet add package ShxToolkit
dotnet add package ShxToolkit.AutoCAD   # in an AutoCAD 2025+ plugin
```

Or reference the projects, or their DLLs, directly. `ShxToolkit` has no dependencies. `ShxToolkit.AutoCAD` uses AutoCAD's own `acdbmgd` and `accoremgd`, referenced from the AutoCAD installation and never copied.

A plugin that AutoCAD loads with NETLOAD needs `ShxToolkit.dll` and `ShxToolkit.AutoCAD.dll` next to its own DLL. A class library does not copy package DLLs to its output by default, so set this in the plugin's project file:

```xml
<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
```

## Quick start

```csharp
using ShxToolkit;

ShxFont font = ShxFont.Load(@"C:\Program Files\Autodesk\AutoCAD 2026\Fonts\romans.shx");

// A text as AutoCAD would place it
var style = new TextStyle(font, height: 2.5, widthFactor: 0.8, obliqueDegrees: 15);
TextMeasure text = style.Measure("Ø25 %%p0.1");

Box? extents = text.Extents(rotationDegrees: 30, position: new XY(100, 50)); // as DBText.GeometricExtents
Box? ink     = text.InkBox(30, new XY(100, 50));  // tighter: only what is drawn
double advance = text.Advance;                    // where the next character would start
foreach (GlyphCode missing in text.Missing) { }   // characters the font lacks (drawn as "?")

// Justified text: where AutoCAD puts the insertion point for a centred text at (100, 50)
XY position = text.InsertionPoint(new XY(100, 50), HorizontalJustification.Center,
                                  VerticalJustification.Middle, rotationDegrees: 30);

// Fit text between two points: the width factor AutoCAD gives it
TextStyle fitted = style.FitBetween("Ø25 %%p0.1", new XY(0, 0), new XY(40, 0),
                                    HorizontalJustification.Fit, out double rotation);

// One glyph, in font units
GlyphOutline? a = font.GetOutline('A');
Box? box = a?.Extents();
```

A style with a big font, on a system whose code page is 932 (ANSI_932):

```csharp
var style = new TextStyle(ShxFont.Load("txt.shx"), ShxFont.Load("bigfont.shx"), height: 3, codePage: 932);
TextMeasure m = style.Measure("図面 \\M+18A9F");
```

**Code pages:** AutoCAD converts characters with the code page of the system it runs on (SYSCODEPAGE; DWGCODEPAGE shows the same, for every drawing). `CodePages.Supported` lists the 15 Windows ANSI code pages; `CodePages.Parse("ANSI_932")` reads a name. Their tables are built into the library and convert exactly as Windows does (no best fit), so the results do not depend on the platform or the runtime. A table is read the first time its code page is used.

## In AutoCAD

```csharp
using ShxToolkit.AutoCAD;

// dbText: a DBText, AttributeReference or AttributeDefinition, open for read
Extents3d? box = dbText.TextExtents();                    // = GeometricExtents, without the display system
Point3dCollection corners = dbText.TextBoundary();        // 4 corners in the text's own frame (WCS)
double width = dbText.TextWidth();                        // the width AutoCAD centres and right-aligns by
ShxFontMetrics? metrics = dbText.GetShxFontMetrics();     // ascent, descent, x-height at the text height

// Re-centre a justified text after changing its contents (works for "Middle" text too)
if (dbText.TryGetJustifiedPlacement(out TextPlacement? place))
{
    dbText.UpgradeOpen();
    dbText.Position = place!.Position;   // aligned/fit text: Height, WidthFactor, Rotation as well
}

// Everything at once, with reasons when a text cannot be measured
if (dbText.TryMeasureShx(out ShxTextMeasurement? m, out string reason))
{
    Point3d[]? ink = m!.Corners(TextBoxKind.Ink);
}
```

### MText

```csharp
// mtext: an MText, open for read
Extents3d? box = mtext.TextExtents();                      // = GeometricExtents: AutoCAD's frame of the MText
Extents3d? ink = mtext.TextExtents(TextBoxKind.Ink);       // the tight box of what is drawn
Point3dCollection frame = mtext.TextBoundary();            // its 4 corners in the MText's own frame (WCS)

if (mtext.TryMeasureShx(out ShxMTextMeasurement? m, out string reason))
{
    foreach (ShxTextMeasurement piece in m!.Pieces) { }    // one per line and per run of one format
    foreach (ShxMTextOtherPiece other in m.OtherPieces) { } // TrueType runs, with AutoCAD's own box
    double width = m.Width(TextBoxKind.Ink);               // along the MText's direction
}
```

- **Layout:** AutoCAD lays the MText out: wrapping, paragraphs, inline formats, stacks and columns. The layer explodes a copy of the MText in a scratch database and measures every text piece like a DBText. The stack bars of fractions are `Strokes`.
- **The user's drawing is not changed.** Exploding an MText adds text styles to its database, even in a transaction that is aborted, so the layer never explodes the user's MText.
- **Boxes:**
  - `Extents`: the MText's frame, which is what `GeometricExtents` returns: the set width (else the actual width) by the column height with columns (else the actual height), placed by the attachment point.
  - `Ink` and `Justification`: the rectangle, in the MText's own frame, around the pieces' boxes of that kind, the stack bars and the other pieces.
- **TrueType:** runs in TrueType fonts are listed in `OtherPieces` with AutoCAD's own box, and `IsShx` is false. They come from a TrueType style, or from an inline font change (`\f` or `\F`) to a font that is not an SHX font. An SHX font has the `.shx` extension, or the drawing's font search finds it as `name.shx`.

### Fonts, entities and options

- **Fonts:** found as AutoCAD finds them:
  - the font map's substitute first (the file the `FONTMAP` system variable names, `acad.fmp` by default), for the style's font and its big font;
  - then `FindFile` with the drawing (support paths, the drawing's folder); a missing font file with another extension is looked for as `name.shx`;
  - then the `FONTALT` font when a style's font is missing.

  They are cached per file and reloaded when the file changes. `ShxTextMeasurement.FontMapped` and `FontSubstituted` tell whether a substitute was used.
- **Entities:**
  - an attribute definition is measured with its tag, which is what it shows;
  - field text is measured with its evaluated text;
  - text in a tilted plane gets its extents in WCS;
  - annotative text is measured from its current properties. In the editor, AutoCAD keeps them at the current annotation scale. In a side database (`ReadDwgFile`), nothing updates them, and AutoCAD's own extents stay at the stored scale too.
- **Not measured** (the `Try` methods return false with a reason; the others return null or an empty result):
  - DBText and attributes in styles with TrueType fonts, or with another font file AutoCAD finds that is not an SHX font (a PostScript `.pfb`, which AutoCAD draws as that font); a missing one is drawn with FONTALT, as AutoCAD does;
  - texts of a style whose big font cannot be found or read: AutoCAD 2026 gives them no extents (`IgnoreMissingBigFont` measures them with the main font only);
  - multi-line attributes.
- **Options** (`ShxMeasureOptions`, the last argument of every method):

  | Option | Default | Other values |
  | --- | --- | --- |
  | `CodePage` | AutoCAD's: SYSCODEPAGE, the system's, for every drawing (1252 when it is not one of `CodePages.Supported`) | any of `CodePages.Supported` |
  | `FontMap` | AutoCAD's active font map, read again when the file changes (checked at most once a second; `ClearFontCache()` forces a check) | `ShxFontMap.Empty` (none), `ShxFontMap.Load(path, codePage)`, `ShxFontMap.FromEntries(...)` |
  | `FontAlternate` | the `FONTALT` system variable | a font file name; `""` for none |
  | `IgnoreMissingBigFont` | `false`: a text whose style's big font is missing is not measured, as AutoCAD gives it no extents | `true`: measured with the main font only; `ShxTextMeasurement.BigFontMissing` is set |
  | `ReadSessionCodes` | `false`: `\M+` session slots are not looked up; their characters are measured as they are (usually "?") and `HasUnresolvedCodes` is set | `true`: looked up through a small temporary DXF file (deleted afterwards), with the working database switched for that moment; measured as AutoCAD draws them |

  Every method takes the options as its last argument; null gives the defaults above.

  ```csharp
  var options = new ShxMeasureOptions { FontMap = ShxFontMap.Empty, CodePage = 1250 };
  Extents3d? box = dbText.TextExtents(options: options);
  ```

## Concepts

- **Font units:** glyph coordinates as stored in the font. One unit of text height is `ShxFont.ReferenceHeight` font units, usually the font's *above* value.
- **Drawing units:** `TextMeasure` results, with the insertion point at the origin unless you pass a position. Angles are in degrees, except `ArcSegment` angles, which are in radians.
- **The boxes of a text:**

  | Box | What it is | Use it for |
  | --- | --- | --- |
  | `Extents()` | AutoCAD's box: what `DBText.GeometricExtents` returns. It is looser than the ink for arcs and for slanted or rotated text. | Matching AutoCAD: zoom extents, selection, clash checks against AutoCAD's numbers |
  | `TextBox()` | The unslanted box `Extents()` starts from | The text's own frame |
  | `InkBox()` | The tight box of the drawn lines and arcs, after every transformation | Layout, labels and collisions where the visible ink matters |
  | `JustificationBox()` | The box AutoCAD justifies by. Leading and trailing spaces count. | Centring, right-aligning, measuring widths as AutoCAD does |
  | `LineBox()` | The line cell: from the insertion point to the advance, and from −below to +above | Line spacing |

- **Missing characters:** a character the font lacks is drawn with the font's "?", as AutoCAD does. It is listed in `TextMeasure.Missing`. A character the style has no code for (not in the code page, beyond U+FFFF in a unifont, a user-defined character) is listed with the main font and its Unicode code point; a `\M+` code that is no character, in a style without a big font, with its four hex digits.
- **Problems:** damaged data is reported in `ShxFont.Problems` and `GlyphOutline.Problems`. The only exception is `ShxFormatException`, for data that is not an `.shx` file at all.

## API overview

| Type | Members |
| --- | --- |
| `ShxFont` | `Load(path)`, `new ShxFont(bytes)`, `DetectKind(bytes)`; `Kind`, `Version`, `Info`, `Glyphs`, `Lookup(code)`, `GetOutline(code, mainFont)`, `ReferenceHeight`, `Ranges`, `DisplayCode(code)`, `Problems` |
| `FontInfo` | `Name`, `Above`, `Below`, `Modes`, `Extended`, `NominalWidth`, `NominalHeight` |
| `GlyphOutline` | `Segments` (`LineSegment`, `ArcSegment`), `Dots` (pen-down points), `End`, `Advance`, `Extents()`, `InkBox()`, `Polylines(maxAngleDegrees)`, `Problems` |
| `CodePages` | `Supported`, `IsSupported(codePage)`, `Parse(name)`, `Encode(codePage, codePoint)`, `DecodePair(codePage, lead, trail)` |
| `TextStyle` | `new TextStyle(font, bigFont, height, widthFactor, obliqueDegrees, backward, upsideDown, codePage)`; `Encode(text)`, `Measure(text)`, `FitBetween(text, first, second, justification, out rotation)`, `WithHeight`, `WithWidthFactor` |
| `TextMeasure` | `Glyphs` (each a `PlacedGlyph` with origin and scale), `End`, `Advance`, `Missing`, `Decorations`; `Extents`, `InkBox`, `LineBox`, `Lines` (each taking rotation and position); `TextBox`, `JustificationBox`, `AlignmentOffset(h, v)`, `InsertionPoint(alignmentPoint, h, v, rotation)` |
| `TextDecoration`, `TextLineKind` | A line of `%%u`, `%%o` or `%%k`: `Kind` (Underline, Overline, StrikeThrough) and `Points`, in the text frame before width factor and slant |
| `HorizontalJustification`, `VerticalJustification` | Left, Center, Right, Aligned, Middle, Fit; Baseline, Bottom, Middle, Top |
| `Box`, `XY` | Axis-aligned box (`MinX`, `MinY`, `MaxX`, `MaxY`, `Width`, `Height`) and point |
| `ShxTextExtensions` (AutoCAD) | `TryMeasureShx`, `MeasureShx`, `TextExtents`, `TextBoundary`, `TextWidth`, `GetDisplayText`, `GetShxFontMetrics`, `TryGetJustifiedPlacement`, `ClearFontCache` |
| `ShxTextMeasurement` (AutoCAD) | `Measure`, `Text`, `Corners(kind)`, `Extents(kind)`, `Width(kind)`, `Height(kind)`, `TextToWorld(x, y)`, `FontPath`, `BigFontPath`, `FontMapped`, `FontSubstituted`, `BigFontMissing`, `HasUnresolvedCodes`, `Missing` |
| `ShxMTextExtensions` (AutoCAD) | `TryMeasureShx`, `MeasureShx`, `TextExtents`, `TextBoundary` for `MText` |
| `ShxMTextMeasurement` (AutoCAD) | `Text`, `Pieces`, `OtherPieces` (`ShxMTextOtherPiece`: `Text`, `Reason`, `AutoCadExtents`), `Strokes`, `IsShx`, `Missing`, `Corners(kind)`, `Extents(kind)`, `Width(kind)`, `Height(kind)` |
| `ShxMeasureOptions`, `ShxFontMap` (AutoCAD) | `CodePage`, `FontMap`, `FontAlternate`, `IgnoreMissingBigFont`, `ReadSessionCodes`; `Empty`, `Load(path, codePage)`, `FromEntries(...)`, `Substitute(fontFile)`, `Entries` |

Glyph codes of big fonts are the two stored code bytes read first byte high, which is the character code with its bytes swapped. `DisplayCode` turns a code into its usual written form.

## Command-line tool

`ShxToolkit.Cli` prints glyph and text measurements for a font file. It is not published as a package; run it from the repository with `dotnet run --project ShxToolkit.Cli -- ARGUMENTS`:

```text
ShxToolkit.Cli FONT [--bigfont FILE] [--glyph G]... [--points]
                    [--text T] [--height H] [--width-factor W] [--oblique DEG] [--rotation DEG]
                    [--backward] [--upside-down] [--code-page N]
```

```text
ShxToolkit.Cli romans.shx --glyph A --glyph 0x42 --points
ShxToolkit.Cli romans.shx --text "ABC" --height 2.5 --width-factor 0.8 --rotation 30
ShxToolkit.Cli txt.shx --bigfont bigfont.shx --code-page 932 --text "\M+18A9F"
```

## How AutoCAD measures SHX text

- **Scale:**
  - one text height is the font's *above* value in font units;
  - an extended big font uses its height field;
  - a big font whose information record starts with 0 uses 8.
- **Placement:** each glyph starts where the previous one left the pen, in x and in y.
- **What counts in the box:**
  - both ends of every drawn line;
  - every point where the pen is put down; right after a pop, the point where the pen was before the pop;
  - an arc up to 180° counts with the rectangle of its chord and sagitta, a longer arc with its circle's box;
  - an arc that turns back along the previous arc (same circle, other direction) is boxed together with it, as one arc of both sweeps; a joined pair is not joined again.
- **Arcs:**
  - drawn whatever the pen state;
  - an octant arc with a count of 0 is a full circle, or nothing when the style's main font is a shapes font;
  - fractional-arc offsets are rounded to whole degrees.
- **Transformations:**
  - the width factor scales x;
  - the oblique angle shears by its tangent;
  - backward mirrors x at the insertion point;
  - upside down mirrors y at the baseline;
  - rotation and position place the result.
- **Extents:** AutoCAD boxes the unslanted text, transforms the box's four corners and boxes them again. In a tilted plane it boxes those corners in 3D.
- **Justification:**
  - **The justification box** spans the drawn glyphs, plus the whole cell (pen start to pen end) of glyphs that draw nothing, such as spaces, plus the lines of `%%u`, `%%o`, `%%k`.
  - **Horizontal:** Center and Middle use the middle of that box, Right its right edge.
  - **Vertical:**
    - Bottom is the descent (the font's *below*; the big font's when the style has one);
    - Middle is half the height, Top the height;
    - Middle text (`TextMid`) uses the middle of the box.
  - **Mirroring** reverses the offsets; they are not slanted.
  - **Aligned** scales the height and **Fit** the width factor, so the box's right edge reaches the second point. For a text that is only a line, whose box ends left of the start, the scale is the distance over that edge's distance from the start. Backward text turns by 180°.
- **Special characters:**
  - `%%d`, `%%p`, `%%c` are ° ± ∅. Shapes fonts use codes 256–258 for them; version-1.0 shapes fonts then try the DOS codes 0xF8, 0xF1, 0xED, then 127–129.
  - `%%nnn` is code nnn of the main font.
  - `%%u`, `%%o`, `%%k` switch underline, overline and strike-through on and off; a line the text does not switch off runs to the end.
- **The lines of `%%u`, `%%o`, `%%k`:**
  - **Path:** a line runs through the pen position of every character it covers, from where it starts to where it ends, each at its own pen height, 0.15 text heights to the left:
    - underline: 0.2 text heights below the pen;
    - overline: 1.2 above;
    - strike-through: 0.5 above.
  - **Width factor:** it scales the line, shift included.
  - **Empty line:** a line over no character is a point.
  - **Blank characters:** with a line in the text, a unifont glyph that draws nothing (a space) counts in the box with its cell; in shapes fonts it does not.
  - **Boxing:** the lines are boxed with the text and transformed like it.
- **Code pages** are Windows' own tables, without best fit, for every drawing the system's (SYSCODEPAGE). They include the characters Windows gives the bytes a code page leaves undefined (C1 controls, private-use characters).
- **Characters in a shapes font**, in this order:
  1. the drawing's code page; a C1 control character (U+0080–U+009F) is the byte of the same value;
  2. the big font, for a code the main font lacks (codes below 0x80 and 0xA1–0xDF);
  3. the other Windows code pages (1250–1258, 874): the first code the font has;
  4. otherwise the main font's "?".
- **Missing characters** are drawn with the main font's "?".
- **Big fonts:**
  - a character goes to the big font when it is two bytes in the drawing's code page and the first byte is in the big font's ranges;
  - in a unifont style, a character below 0x80 that the big font has (such as its space) comes from the big font;
  - subshapes the big font lacks come from the main font, at the main font's size.
- **`\M+nXXXX`:**
  - n is the code page: 1 = 932, 2 = 950, 3 = 949, 4 = 1361, 5 = 936;
  - when the two bytes are one character there, the text holds that character; a user-defined character is drawn as "?";
  - otherwise the raw code goes to the big font.

## How AutoCAD measures MText

- **`GeometricExtents` is the frame**, not the ink: width × height, placed by the attachment point at `Location`, along `Direction` in the MText's plane.
  - **Width:** `Width` when it is set (a wrapping width; with columns, all columns and gutters), otherwise `ActualWidth`.
  - **Height:** the column height with columns, even when a column of manual height is taller; otherwise `ActualHeight`.
- **Consequences:**
  - leading spaces count, and trailing spaces do not;
  - a set width is the box's width, even when a long word runs past it;
  - a rotated MText gets the box of its rotated frame.
- **Layout:** AutoCAD's layout of an MText is a set of single-line texts, one per line and per run of one format, plus the bars of stacked fractions. Each measures exactly like a DBText; underline, overline and strike-through become `%%u`, `%%o`, `%%k` lines.

## Accuracy and limits

**Checked against AutoCAD 2026:**

- **13,686 extents reported by AutoCAD:** every glyph of 63 fonts, strings in every font, 112 combinations of height, width factor, slant, rotation and mirroring, and 400+ big-font texts. **All match within 1e-6 × text height.**
- **1,844 entities AutoCAD created and placed:**
  - all 15 justifications with mirroring and rotation, also for texts with underline, overline and strike-through, also in big-font styles;
  - text in tilted planes;
  - attribute references of rotated, scaled, mirrored and tilted blocks, and attribute definitions;
  - fields;
  - a drawing read back with `ReadDwgFile`;
  - styles with each big font.

  Extents and placement match within 1e-6 × text height. Inside AutoCAD, `ShxToolkit.AutoCAD` gives the same numbers as AutoCAD on all of them.
- **436 texts with underline, overline and strike-through** in 11 fonts: lines that start or end mid-text, spaces, descenders, empty lines, with heights, width factor, slant, rotation and mirroring. Every box matches.
- **51 MTexts** inside AutoCAD:
  - plain text, spaces, paragraphs, wrapping;
  - inline height, width, slant and tracking, and SHX and TrueType font changes in the forms AutoCAD writes, also to fonts no style names and to fonts that do not exist;
  - stacks, underline and the other lines, line spacing;
  - all 9 attachments, rotation, a tilted plane;
  - static and dynamic columns, a big-font style, TrueType styles (also rotated), annotative MText.

  `ShxToolkit.AutoCAD`'s frame is `GeometricExtents` on all 51, and its pieces have the same box as AutoCAD's on all 51.
- **6 texts in styles whose font file is not an SHX file:** AutoCAD's PostScript font (not measured, as AutoCAD draws it as that font), a missing `.pfb` (FONTALT) and a missing `romans.v2` (`romans.shx`): as AutoCAD on all 6.
- **12 texts in a style whose big font is missing:** AutoCAD gives them no extents, and `ShxToolkit.AutoCAD` does not measure them (unless `IgnoreMissingBigFont` is set).
- **2,248 single characters in 8 shapes fonts**, covering Latin-1, DOS code page 437, Greek, Cyrillic, Hebrew, Arabic, Baltic, Turkish, Vietnamese, Thai, C1 controls and the characters Windows gives undefined bytes: every one draws the same glyph as in AutoCAD.

There are no known differences in the measured cases.

Not modelled:

- vertical text;
- the layout of MText without AutoCAD: the layer uses AutoCAD's own layout, so measuring MText needs AutoCAD.

Measured on an ANSI_1252 system. For other systems the library follows the same rules with that system's code page, which converts exactly as Windows does.

`ShxToolkit.AutoCAD` and `\M+` codes:

- **How AutoCAD stores them:** AutoCAD keeps a `\M+nXXXX` code that is not a character of its code page as a private-use character (U+E800–U+E8FF) in `TextString`, from a table that belongs to the AutoCAD session.
- **By default** the layer does not look such a character up: it is measured as it is (usually "?"), and `ShxTextMeasurement.HasUnresolvedCodes` is set.
- **With `ShxMeasureOptions.ReadSessionCodes`:** the layer reads the session's table back through AutoCAD's DXF output (a small temporary file, deleted afterwards) and measures the code as AutoCAD draws it. If the table cannot be read (the temporary file cannot be written), `HasUnresolvedCodes` is set as well.
- **Literal codes:** in a style without a big font, AutoCAD draws a literal `\M+` code of the stored text as its characters, and so does the layer.
- **Threads:** like the AutoCAD API itself, the layer is meant for AutoCAD's main thread.

## Fonts

No fonts are included. Use the `.shx` files of your AutoCAD installation (for example `C:\Program Files\Autodesk\AutoCAD 2026\Fonts`) or your own; their licences apply.

## Building and testing

```text
dotnet build ShxToolkit.sln
dotnet test ShxToolkit.sln
```

`ShxToolkit.AutoCAD` builds against an installed AutoCAD 2025 or later; set `AcadDir` if it is not in `C:\Program Files\Autodesk\AutoCAD 2026` (for example `dotnet build -p:AcadDir="C:\Program Files\Autodesk\AutoCAD 2025"`). Without AutoCAD, build and test the library and the command-line tool on their own, as CI does:

```text
dotnet test ShxToolkit.Tests
```

The tests build small fonts in memory, so they need no font files and no AutoCAD.

## License

Copyright (c) 2026 Tibor Váncza. ShxToolkit and ShxToolkit.AutoCAD are licensed under the [Mozilla Public License 2.0](https://mozilla.org/MPL/2.0/) (MPL-2.0); the full text is in `LICENSE`.

- You may use them in any project, open or closed source, commercial or not, for example in your own AutoCAD plugin.
- If you share a changed version of the toolkit's own files, those files stay under the MPL-2.0 and their source must be made available.
- Bug reports and pull requests are welcome.

AutoCAD is a registered trademark of Autodesk, Inc. The SHX toolkit is not affiliated with or endorsed by Autodesk.
