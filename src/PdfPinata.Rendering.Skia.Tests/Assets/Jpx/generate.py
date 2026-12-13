"""Writes the JPEG 2000 images the JPX fidelity tests draw.

Run with Python 3 and the imagecodecs and numpy packages, which bundle OpenJPEG:

    python -m pip install imagecodecs==2026.11.11 numpy
    python generate.py

Every image is lossless (the reversible 5/3 wavelet), so what a decoder answers is exactly the samples below, and
every one is 16 by 16 of 8 bits a component but rgb32.jp2 and fewer-levels-in-tile.j2k, 32 by 32, and gray12.j2k, of
12 bits. Run it again and the files come out the same.
"""

import struct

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


# ----- Files OpenJPEG does not write: their boxes are put together here around its codestream -----


def box(kind, payload):
    return struct.pack(">I", 8 + len(payload)) + kind + payload


def colr_enumerated(space, parameters=b"", precedence=0):
    return box(b"colr", struct.pack(">BbBI", 1, precedence, 0, space) + parameters)


def colr_vendor(uuid, data, precedence):
    return box(b"colr", struct.pack(">BbB", 4, precedence, 0) + uuid + data)


def jp2_file(name, codestream, data, header, brand=b"jp2 ", decoded=None):
    """
    A JP2 (or JPX) file of the codestream, its header boxes after the image header box. It is checked
    by decoding it to `decoded`, or to `data` where that is None; False skips the check.
    """
    height, width = data.shape[:2]
    components = 1 if data.ndim == 2 else data.shape[2]
    depth = codestream[42] & 0x7F  # the first component's Ssiz in the codestream's SIZ
    ihdr = box(b"ihdr", struct.pack(">IIHBBBB", height, width, components, depth, 7, 0, 0))
    encoded = (
        box(b"jP  ", b"\r\n\x87\n")
        + box(b"ftyp", brand + struct.pack(">I", 0) + (brand + b"jp2 " if brand != b"jp2 " else brand))
        + box(b"jp2h", ihdr + header)
        + box(b"jp2c", codestream)
    )
    if decoded is not False:
        expected = data if decoded is None else decoded
        assert (imagecodecs.jpeg2k_decode(encoded) == expected).all(), name
    with open(name, "wb") as file:
        file.write(encoded)


def codestream(data, **options):
    encoded = imagecodecs.jpeg2k_encode(data, level=0, codecformat="J2K", **options)
    assert (imagecodecs.jpeg2k_decode(encoded) == data).all()
    return encoded


# CIELab, the enumerated colour space 14 of ITU-T T.801 M.11.7.4: L* rising across, a* down and b*
# along the diagonal, each over the whole of its 8 bits.
lab = np.stack([x * 17, y * 17, (x + y) * 8], axis=-1).astype(np.uint8)
lab_codestream = codestream(lab, mct=False)

# OpenJPEG's decoder turns CIELab into RGB of its own, so those two files are not decoded to check
# them: the codestream in them is the one checked above.
# With no parameters, which T.801 then gives as L* 0 to 100, a* over 170 from -85.3 and b* over 200
# from -75.3, under D50.
jp2_file("cielab.jpx", lab_codestream, lab, colr_enumerated(14), brand=b"jpx ", decoded=False)

# With parameters: a range and an offset for each of L*, a* and b*, then the illuminant, D65. L*
# from 0 to 100, and a* and b* from -128 to 127.
lab_parameters = struct.pack(">IIIIIII", 100, 0, 255, 128, 255, 128, 0x00443635)
jp2_file("cielab-ranges.jpx", lab_codestream, lab, colr_enumerated(14, lab_parameters), brand=b"jpx ",
         decoded=False)

# OpenJPEG's own reading of each, turned to sRGB by LittleCMS: what page rendering's is compared with,
# because Ghostscript spreads a* and b* from -128 to 127 whatever the file says.
for name in ("cielab.jpx", "cielab-ranges.jpx"):
    with open(name, "rb") as file:
        reading = imagecodecs.jpeg2k_decode(file.read())
    rounded = np.round(reading / 257).astype(np.uint8) if reading.dtype == np.uint16 else reading
    with open(name.replace(".jpx", "-openjpeg.png"), "wb") as file:
        file.write(imagecodecs.png_encode(rounded))

# A vendor colour box of the higher precedence, which nothing can read, before one saying sRGB.
vendor = colr_vendor(bytes(range(0x10, 0x20)), b"vendor", precedence=1) + colr_enumerated(16, precedence=0)
jp2_file("vendor.jpx", codestream(rgb), rgb, vendor, brand=b"jpx ")


def pclr(entries, depth, signed):
    """A palette box of 8-bit columns; a signed column's entries are written in two's complement."""
    rows, columns = entries.shape
    bits = (depth - 1) | (0x80 if signed else 0)
    payload = struct.pack(">HB", rows, columns) + bytes([bits] * columns)
    return box(b"pclr", payload + entries.astype(np.int8 if signed else np.uint8).tobytes())


def cmap(columns):
    return box(b"cmap", b"".join(struct.pack(">HBB", 0, 1, column) for column in range(columns)))


# Sixteen indices, one a column, through a palette of three signed columns, from -128 to 127: the
# colours of the first row of rgb, less 128.
indices = x.astype(np.uint8)
palette = rgb[0].astype(np.int16) - 128
jp2_file("palette-signed.jp2", codestream(indices), indices,
         pclr(palette, 8, signed=True) + cmap(3) + colr_enumerated(16), decoded=palette[indices].astype(np.int8))

# A raw codestream of grey of 12 bits, rising across from 0 to 4095 in steps of 273, for a colour
# key read at that depth.
gray12 = (x * 273).astype(np.uint16)
with open("gray12.j2k", "wb") as file:
    file.write(codestream(gray12, bitspersample=12))


def segments(stream):
    """The codestream's main header markers, each as its bytes, up to the first tile-part's SOT."""
    found, at = [], 2
    while True:
        marker = stream[at] << 8 | stream[at + 1]
        if marker == 0xFF90:
            return found, at
        length = stream[at + 2] << 8 | stream[at + 3]
        found.append((marker, stream[at:at + 2 + length]))
        at += 2 + length


# 32 by 32 whose main header says two decomposition levels and whose one tile-part header says one,
# with its own COD and QCD: the tile-part is cut from a codestream encoded with one level. A decode
# asked to discard two levels cannot, and is tried again at full size.
two, _ = segments(codestream(rgb32, resolutions=3))
one_stream = codestream(rgb32, resolutions=2)
one, sot_at = segments(one_stream)
tile_markers = b"".join(bytes(segment) for marker, segment in one if marker in (0xFF52, 0xFF5C))
sot = one_stream[sot_at:sot_at + 12]
psot = struct.unpack(">I", sot[6:10])[0]
tile = one_stream[sot_at + 12:sot_at + psot]
sot = sot[:6] + struct.pack(">I", psot + len(tile_markers)) + sot[10:]
fewer = b"\xff\x4f" + b"".join(bytes(segment) for _, segment in two) + sot + tile_markers + tile + b"\xff\xd9"
assert one_stream[sot_at + psot:] == b"\xff\xd9"
assert (imagecodecs.jpeg2k_decode(fewer) == rgb32).all()
with open("fewer-levels-in-tile.j2k", "wb") as file:
    file.write(fewer)
