# Font programs for the page-rendering tests

Font programs that the tests embed in hand-written font dictionaries, to draw text from a CFF,
Type 1 or OpenType font program and compare it with Ghostscript. `PdfPinata.Test` links this folder for its
interpreter tests. The OpenType CFF face the same tests use, Source Code Pro, is in
`src/PdfPinata.Test/Assets/Fonts`.

| file | what it is | licence |
|---|---|---|
| `cid-keyed-sample.cff` | A bare CID-keyed CFF font of 31 glyphs, as a `/FontFile3` of subtype `/CIDFontType0C` holds one | SIL Open Font License 1.1 |
| `stroked-sample.pfb` | Bitstream Charter Roman with `/PaintType 2` and `/StrokeWidth 40`, as a `/FontFile` holds a Type 1 font | Bitstream's own, in `bchr8a-LICENSE.txt` |
| `stroked-sample.cff` | A bare CFF font of 27 glyphs with PaintType 2 and StrokeWidth 40, as a `/FontFile3` of subtype `/Type1C` holds one | SIL Open Font License 1.1 |
| `truetype-outlines-sample.otf` | An OpenType font of 27 glyphs with TrueType outlines, as a `/FontFile3` of subtype `/OpenType` holds one | SIL Open Font License 1.1 |
| `bchr8a.pfb` | Bitstream Charter Roman, a Type 1 font of 229 glyphs, as CTAN's `fonts/charter` distributes it | Bitstream's own, in `bchr8a-LICENSE.txt` |

## `cid-keyed-sample.cff`

A changed version of Source Code Pro Regular, written by
`tools/FontProgramSamples/make_cid_keyed_cff.py`. The OFL reserves the name "Source" to the
original, so the font is named `PinataCidKeyedSample`. The licence text and the copyright notice
of Source Code Pro are in `src/PdfPinata.Test/Assets/Fonts/LICENSE.txt`.

Two things about it are what the tests need:

- **Its CIDs are not its glyph IDs.** The CID of each glyph is its Unicode character, so CID 72
  ("H") is glyph 2. Only the font's charset says so.
- **Its FontMatrix is not a thousandth.** The font has 2048 units to the em.

## `stroked-sample.pfb` and `stroked-sample.cff`

Fonts whose outlines are meant to be stroked rather than filled. Each keeps the closed contours of
the face it was made from, so a stroked letter is drawn as its outline and a filled one solid.
Ghostscript strokes the Type 1 font and fills the CFF one, and the tests hold page rendering to
both.

`stroked-sample.pfb` is `bchr8a.pfb` with `/PaintType 2 def` and `/StrokeWidth 40 def` in its clear
text and the font renamed `PinataStrokedType1Sample`, written by
`tools/FontProgramSamples/make_stroked_type1.py`. Its licence allows the change, and asks that its
notice go with every copy.

`stroked-sample.cff` is Source Code Pro Regular, subset and given PaintType 2 and StrokeWidth 40 in
its Top DICT by `tools/FontProgramSamples/make_stroked_cff.py`. The OFL reserves the name "Source"
to the original, so the font is named `PinataStrokedSample`.

## `truetype-outlines-sample.otf`

A changed version of Liberation Sans Regular, written by
`tools/FontProgramSamples/make_truetype_opentype.py`. The OFL reserves the name "Liberation" to
the original, so the font is named `PinataTrueTypeSample`. The licence text and the copyright
notice of Liberation Sans are in `src/PdfPinata.Test/Assets/Fonts/LICENSE.txt`.

**Its glyph names lie.** The `post` table gives the glyph names in reverse, so the glyph named
"H" is another letter. Only the `cmap` says which glyph each character is, so a reader that maps a
code by glyph name draws the wrong letters.

## `bchr8a.pfb`

The file is unchanged. Its licence allows any use, and asks that its notice go with every copy,
so `bchr8a-LICENSE.txt` stays beside it. 56 of its glyphs are `seac` composites, the accented
letters, which is why this font was chosen. A PDF holds a Type 1
font without the six-byte header of each PFB segment, so the tests strip those before they embed
it.
