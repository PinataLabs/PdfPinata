"""Writes cid-keyed-sample.cff, the CID-keyed CFF font the page-rendering tests embed as /CIDFontType0C.

    python make_cid_keyed_cff.py

It reads Source Code Pro from the test assets and writes over the checked-in sample, both found
from where this script sits, so it takes no arguments.

Needs fontTools (4.68.0 wrote the file that is checked in). See README.md for what the font is for.
"""
from pathlib import Path

from fontTools import subset
from fontTools.cffLib import FDArrayIndex, FDSelect, FontDict
from fontTools.ttLib import TTFont
from fontTools.ttLib.scaleUpem import scale_upem

TEXT = "Hamburgefonstiv 0123456789 ÁÉ&@"
UNITS_PER_EM = 2048
FONT_NAME = "PinataCidKeyedSample"

REPOSITORY = Path(__file__).resolve().parents[2]
SOURCE = REPOSITORY / "src/PdfPinata.Test/Assets/Fonts/SourceCodePro-Regular.otf"
TARGET = REPOSITORY / "src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms/cid-keyed-sample.cff"


def main(source, target):
    font = TTFont(source)

    options = subset.Options()
    options.notdef_outline = True
    options.layout_features = []
    subsetter = subset.Subsetter(options)
    subsetter.populate(text=TEXT)
    subsetter.subset(font)

    # A FontMatrix other than a thousandth, so that a reader that assumes one draws the wrong size.
    scale_upem(font, UNITS_PER_EM)

    cff = font["CFF "].cff
    top = cff.topDictIndex[0]
    strings = top.CharStrings
    glyph_order = font.getGlyphOrder()
    character_of = {name: code for code, name in font.getBestCmap().items()}

    # The CID of each glyph is its character, so the CIDs are not the glyph IDs: only the charset
    # says that CID 72 is glyph 14.
    cid_names = [".notdef"] + ["cid%05d" % character_of[name] for name in glyph_order[1:]]
    renamed = dict(zip(glyph_order, cid_names))

    font_dict = FontDict()
    font_dict.setCFF2(False)
    font_dict.Private = top.Private
    fd_array = FDArrayIndex()
    fd_array.strings = None
    fd_array.append(font_dict)
    fd_select = FDSelect()
    fd_select.format = 3
    fd_select.gidArray = [0] * len(glyph_order)

    top.ROS = ("Adobe", "Identity", 0)
    top.CIDCount = max(character_of.values()) + 1
    top.FDArray = fd_array
    top.FDSelect = fd_select
    top.charset = cid_names
    for key in ("Private", "Encoding"):
        top.rawDict.pop(key, None)
        if hasattr(top, key):
            delattr(top, key)

    strings.charStrings = {renamed[name]: index for name, index in strings.charStrings.items()}
    strings.fdArray = fd_array
    strings.fdSelect = fd_select
    for index in range(len(strings.charStringsIndex)):
        strings.charStringsIndex[index].private = font_dict.Private

    # The OFL reserves the name "Source" to the original, so a changed font takes another.
    cff.fontNames = [FONT_NAME]
    top.FullName = FONT_NAME
    top.FamilyName = FONT_NAME
    top.order = [key for key in top.order if key not in ("Private", "Encoding")]
    if "ROS" in top.order:
        top.order.remove("ROS")
    top.order.insert(0, "ROS")

    font.setGlyphOrder(cid_names)
    with open(target, "wb") as output:
        cff.compile(output, font)


if __name__ == "__main__":
    main(SOURCE, TARGET)
