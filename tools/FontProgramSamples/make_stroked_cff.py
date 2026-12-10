"""Writes stroked-sample.cff, the bare CFF font of PaintType 2 the page-rendering tests embed as /Type1C.

    python make_stroked_cff.py

It reads Source Code Pro from the test assets and writes over the checked-in sample, both found
from where this script sits, so it takes no arguments.

Needs fontTools (4.68.0 wrote the file that is checked in). See README.md for what the font is for.
"""
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont

TEXT = "Hamburgefonstiv 0123456789"
STROKE_WIDTH = 40
FONT_NAME = "PinataStrokedSample"

REPOSITORY = Path(__file__).resolve().parents[2]
SOURCE = REPOSITORY / "src/PdfPinata.Test/Assets/Fonts/SourceCodePro-Regular.otf"
TARGET = REPOSITORY / "src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms/stroked-sample.cff"


def main(source, target):
    font = TTFont(source)

    options = subset.Options()
    options.notdef_outline = True
    options.layout_features = []
    subsetter = subset.Subsetter(options)
    subsetter.populate(text=TEXT)
    subsetter.subset(font)

    cff = font["CFF "].cff
    top = cff.topDictIndex[0]

    top.PaintType = 2
    top.StrokeWidth = STROKE_WIDTH

    # The OFL reserves the name "Source" to the original, so a changed font takes another.
    cff.fontNames = [FONT_NAME]
    top.FullName = FONT_NAME
    top.FamilyName = FONT_NAME

    with open(target, "wb") as output:
        cff.compile(output, font)


if __name__ == "__main__":
    main(SOURCE, TARGET)
