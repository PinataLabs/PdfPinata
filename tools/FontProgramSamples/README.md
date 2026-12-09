# Font program samples

`make_cid_keyed_cff.py` writes `cid-keyed-sample.cff`, one of the font programs that the
page-rendering tests embed. The file is checked in at
`src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms`, and the README there says what each font
program is and under what licence. Like the other tools here, this one is outside
`PdfPinata.slnx`, so the build and CI never run it.

Run it only to change the sample. It needs Python and fontTools, and takes no arguments: it reads
`src/PdfPinata.Test/Assets/Fonts/SourceCodePro-Regular.otf` and writes over the checked-in sample.

```
python tools/FontProgramSamples/make_cid_keyed_cff.py
```

The script subsets Source Code Pro to 31 glyphs, scales it to 2048 units to the em, and makes it
CID-keyed, with the CID of each glyph set to its Unicode character. The tests rely on both
properties: `EmbeddedCffTests` asserts that CID 72 draws the glyph for "H" at the size the font's
matrix gives. A change to the glyph set or the scale needs the same change in those tests and in
`FontProgramFidelityTests`.
