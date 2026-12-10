"""Writes stroked-sample.pfb, the Type 1 font of PaintType 2 the page-rendering tests embed as /FontFile.

    python make_stroked_type1.py

It reads Bitstream Charter from the test assets and writes over the checked-in sample, both found
from where this script sits, so it takes no arguments. It needs nothing but Python. See README.md
for what the font is for.
"""
import struct
from pathlib import Path

STROKE_WIDTH = 40
FONT_NAME = b"PinataStrokedType1Sample"

ASSETS = Path(__file__).resolve().parents[2] / "src/PdfPinata.Rendering.Skia.Tests/Assets/FontPrograms"
SOURCE = ASSETS / "bchr8a.pfb"
TARGET = ASSETS / "stroked-sample.pfb"


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f"{old!r} is not in the clear text exactly once")
    return text.replace(old, new)


def main(source, target):
    pfb = source.read_bytes()

    # The first segment of a PFB file is the clear text, after a header of six bytes that ends
    # with its length. PaintType and StrokeWidth are both in it, outside the encrypted part.
    if pfb[0:2] != b"\x80\x01":
        raise ValueError("The file does not begin with a clear text segment")
    length = struct.unpack("<I", pfb[2:6])[0]
    clear = pfb[6:6 + length]

    clear = replace_once(clear, b"/PaintType 0 def\r", b"/PaintType 2 def\r/StrokeWidth %d def\r" % STROKE_WIDTH)

    clear = replace_once(clear, b"/FontName /CharterBT-Roman def", b"/FontName /" + FONT_NAME + b" def")

    target.write_bytes(pfb[0:2] + struct.pack("<I", len(clear)) + clear + pfb[6 + length:])


if __name__ == "__main__":
    main(SOURCE, TARGET)
