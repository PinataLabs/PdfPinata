"""Writes truetype-outlines-sample.otf, the OpenType font with TrueType outlines the page-rendering
tests embed as a /FontFile3 of subtype /OpenType.

    python make_truetype_opentype.py

It reads Liberation Sans from the test assets and writes over the checked-in sample, both found
from where this script sits, so it takes no arguments.

Needs fontTools (4.68.0 wrote the file that is checked in). See README.md for what the font is for.
"""
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont

TEXT = "Hamburgefonstiv 0123456789"
FONT_NAME = "PinataTrueTypeSample"

REPOSITORY = Path(__file__).resolve().parents[2]
SOURCE = REPOSITORY / "src/PdfPinata.Test/Assets/Fonts/LiberationSans-Regular.ttf"
TARGET = REPOSITORY / "src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms/truetype-outlines-sample.otf"


def main(source, target):
    # The modified time in 'head' is kept as the original's, so that every run writes the same bytes.
    font = TTFont(source, recalcTimestamp=False)

    options = subset.Options()
    options.notdef_outline = True
    options.layout_features = []
    options.glyph_names = True
    options.hinting = False
    options.drop_tables += ["FFTM", "GDEF", "GPOS", "GSUB", "gasp"]
    options.name_IDs = []
    subsetter = subset.Subsetter(options)
    subsetter.populate(text=TEXT)
    subsetter.subset(font)

    # The glyph names in 'post' are given in reverse, so that "H" names the glyph of another
    # letter. A reader that takes a code's glyph by name draws the wrong letters, and only one
    # that goes through the 'cmap', as ISO 32000-1 9.6.6.4 has it, draws the right ones.
    order = font.getGlyphOrder()
    letters = order[1:]
    font["post"].formatType = 2.0
    font["post"].extraNames = []
    font["post"].mapping = dict(zip(letters, reversed(letters)))

    # The OFL reserves the name "Liberation" to the original, so a changed font takes another.
    font["name"].names = []
    font["name"].setName(FONT_NAME, 1, 3, 1, 0x409)
    font["name"].setName("Regular", 2, 3, 1, 0x409)
    font["name"].setName(FONT_NAME, 4, 3, 1, 0x409)
    font["name"].setName(FONT_NAME, 6, 3, 1, 0x409)

    font.save(target)


if __name__ == "__main__":
    main(SOURCE, TARGET)
