# Font program samples

Each script here writes one of the font programs that the page-rendering tests embed. The files
are checked in at `src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms`, and the README there
says what each font program is and under what licence. Like the other tools here, these are
outside `PdfPinata.slnx`, so the build and CI never run them.

Run a script only to change its sample. Each takes no arguments, reads its source font from the
test assets and writes over the checked-in sample, and writes the same bytes every time it runs.
All but `make_stroked_type1.py` need fontTools.

| script | writes | from |
|---|---|---|
| `make_cid_keyed_cff.py` | `cid-keyed-sample.cff` | `src/PdfPinata.Test/Assets/Fonts/SourceCodePro-Regular.otf` |
| `make_stroked_type1.py` | `stroked-sample.pfb` | `src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms/bchr8a.pfb` |
| `make_stroked_cff.py` | `stroked-sample.cff` | `src/PdfPinata.Test/Assets/Fonts/SourceCodePro-Regular.otf` |
| `make_truetype_opentype.py` | `truetype-outlines-sample.otf` | `src/PdfPinata.Test/Assets/Fonts/LiberationSans-Regular.ttf` |

```
python tools/FontProgramSamples/make_cid_keyed_cff.py
```

## `make_cid_keyed_cff.py`

The script subsets Source Code Pro to 31 glyphs, scales it to 2048 units to the em, and makes it
CID-keyed, with the CID of each glyph set to its Unicode character. The tests rely on both
properties: `EmbeddedCffTests` asserts that CID 72 draws the glyph for "H" at the size the font's
matrix gives. A change to the glyph set or the scale needs the same change in those tests and in
`FontProgramFidelityTests`.

## `make_truetype_opentype.py`

The script subsets Liberation Sans to the characters `FontProgramFidelityTests` shows, drops its
hinting, and writes the glyph names of its `post` table in reverse, so that a code mapped by glyph
name draws another letter than one mapped through the `cmap`. The test relies on that.

## `make_stroked_type1.py` and `make_stroked_cff.py`

Both set the font program's PaintType to 2 and its StrokeWidth to 40 units, and rename the font.
The Type 1 script edits the clear text of Bitstream Charter and fixes the length of its first PFB
segment. The CFF script subsets Source Code Pro to the characters `FontProgramFidelityTests` shows
and sets both in its Top DICT.
