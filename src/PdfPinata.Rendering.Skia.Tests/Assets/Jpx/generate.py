"""Writes the JPEG 2000 images the JPX fidelity tests draw.

Run with Python 3 and the imagecodecs and numpy packages, which bundle OpenJPEG:

    python -m pip install imagecodecs==2026.11.11 numpy
    python generate.py

Every image but rgb32.jp2 is 16 by 16, 8 bits a component, and lossless (the reversible 5/3 wavelet), so what a
decoder answers is exactly the samples below. Run it again and the files come out the same.
"""

import imagecodecs
import numpy as np

y, x = np.mgrid[0:16, 0:16]

# Red across, green down, blue falling across: every sample of every component differs.
rgb = np.stack([x * 17, y * 17, 255 - x * 17], axis=-1).astype(np.uint8)

# Cyan across, magenta down, yellow and black rising along the diagonals.
cmyk = np.stack([x * 17, y * 17, (15 - x) * 8, (x + y) * 4], axis=-1).astype(np.uint8)

# The colours above with an opacity rising across, from clear on the left to solid on the right.
rgba = np.concatenate([rgb, (x * 17).astype(np.uint8)[..., None]], axis=-1)


def write(name, data, **options):
    encoded = imagecodecs.jpeg2k_encode(data, level=0, **options)
    assert (imagecodecs.jpeg2k_decode(encoded) == data).all(), name
    with open(name, "wb") as file:
        file.write(encoded)


# A JP2 file whose colr box says sRGB.
write("rgb.jp2", rgb, codecformat="JP2", colorspace="srgb")

# A raw codestream: no boxes, so no colour of its own.
write("rgb.j2k", rgb, codecformat="J2K")

# A raw codestream of four components, which says nothing of what they are.
write("cmyk.j2k", cmyk, codecformat="J2K", extrasample="unspecified")

# A JP2 file whose colr box says CMYK.
write("cmyk.jp2", cmyk, codecformat="JP2", colorspace="cmyk", mct=False)

# A JP2 file of four components whose colr box says sRGB and whose cdef says the fourth is of no
# stated kind. The PDF's /ColorSpace /DeviceCMYK overrides that, and the four are read as inks.
write("cmyk-as-srgb.jp2", cmyk, codecformat="JP2", colorspace="srgb", extrasample="unspecified", mct=False)

# A JP2 file of sRGB and an opacity channel, which a cdef box marks as opacity.
write("rgba.jp2", rgba, codecformat="JP2", colorspace="srgb", extrasample="unassalpha")

# 32 by 32 in three resolutions, two decomposition levels, so a decode may halve it twice. OpenJPEG
# gives a 16 by 16 image one level whatever it is asked for.
y32, x32 = np.mgrid[0:32, 0:32]
rgb32 = np.stack([x32 * 8, y32 * 8, 255 - x32 * 8], axis=-1).astype(np.uint8)
write("rgb32.jp2", rgb32, codecformat="JP2", colorspace="srgb", resolutions=3)
