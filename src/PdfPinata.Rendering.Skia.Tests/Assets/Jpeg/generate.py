"""Writes the JPEGs of four components the fidelity tests draw, and the samples each one stores.

Run with Python 3, the numpy package, Ghostscript on the path as gswin64c or gs, and
libjpeg-turbo's jpegtran:

    python generate.py

Ghostscript's own /DCTEncode filter writes each file, because it can write all three kinds a PDF
may hold: with an Adobe marker and no transform, with an Adobe marker and the samples in YCCK, and
with no marker at all. Its /DCTDecode filter then reads each one back into a .cmyk file beside it,
four bytes a sample, which is what a PDF's image is made of: the samples after the transform out
of YCCK, with nothing inverted. Run it again and the files come out the same.

Ghostscript writes at most two quantisation tables, so the files whose four components each have
a table of their own are made from two of its files here: each component is pointed at a table of
its own, every one a different multiple of the file's, and Ghostscript reads the result back.

It writes no progressive file either, so jpegtran rearranges the coefficients of those two into
progressive scans. That loses nothing, so each stores the samples of the file it is made from.
"""

import shutil
import subprocess

import numpy as np

y, x = np.mgrid[0:16, 0:16]

# Cyan across, magenta down, yellow and black rising along the diagonals.
inks = np.stack([x * 17, y * 17, (15 - x) * 8, (x + y) * 4], axis=-1).astype(np.uint8)

ghostscript = shutil.which("gswin64c") or shutil.which("gs")


def run(program):
    subprocess.run([ghostscript, "-q", "-dNOSAFER", "-dBATCH", "-dNOPAUSE", "-dNODISPLAY", "-"],
                   input=program.encode(), check=True)


def write(name, samples, options):
    samples.tofile("samples.raw")
    run(f"""
/source (samples.raw) (r) file def
/target ({name}.jpg) (w) file def
/encoder target << /Columns 16 /Rows 16 /Colors 4 /QFactor 0.25 {options} >> /DCTEncode filter def
encoder source 1024 string readstring pop writestring
encoder closefile target closefile
quit
""")
    read(name)


def read(name):
    run(f"""
/decoder ({name}.jpg) (r) file /DCTDecode filter def
/target ({name}.cmyk) (w) file def
target decoder 1024 string readstring pop writestring
target closefile
quit
""")


def with_four_tables(name, source):
    """Writes source with a table of its own for each component, the kth k + 1 times table 0."""
    jpeg = bytearray(open(source + ".jpg", "rb").read())
    at = 2
    while jpeg[at + 1] not in (0xC0, 0xC1, 0xC2):
        at += 2 + (jpeg[at + 2] << 8 | jpeg[at + 3])
    frame = at
    at = 2
    while not (jpeg[at + 1] == 0xDB and jpeg[at + 4] == 0):
        at += 2 + (jpeg[at + 2] << 8 | jpeg[at + 3])
    zero = jpeg[at + 5:at + 69]
    tables = bytearray([0xFF, 0xDB]) + (2 + 4 * 65).to_bytes(2, "big")
    for k in range(4):
        tables += bytes([k]) + bytes(min(255, value * (k + 1)) for value in zero)
        jpeg[frame + 10 + 3 * k + 2] = k
    open(name + ".jpg", "wb").write(jpeg[:frame] + tables + jpeg[frame:])
    read(name)


def progressive(name, source, keep_marker):
    """Writes source in progressive scans, without the Adobe marker jpegtran adds unless it is kept."""
    subprocess.run(["jpegtran", "-progressive", "-copy", "none", "-outfile", name + ".jpg", source + ".jpg"], check=True)
    jpeg = open(name + ".jpg", "rb").read()
    marker = jpeg.index(b"\xff\xee\x00\x0eAdobe")
    if not keep_marker:
        open(name + ".jpg", "wb").write(jpeg[:marker] + jpeg[marker + 16:])
    read(name)


# The inks as they are, under each of the three ways a JPEG may say what its components are.
write("cmyk-inks-adobe", inks, "/ColorTransform 0")
write("cmyk-inks-ycck", inks, "/ColorTransform 1")
write("cmyk-inks-nomarker", inks, "/ColorTransform 0 /NoMarker true")

# What Photoshop writes: every ink inverted, in YCCK. A PDF draws it with /Decode [1 0 1 0 1 0 1 0].
write("cmyk-inverted-ycck", 255 - inks, "/ColorTransform 1")

# The two chroma components at half the width and half the height, which a decoder has to bring
# back up to size.
write("cmyk-inks-subsampled-ycck", inks, "/ColorTransform 1 /HSamples [2 1 1 2] /VSamples [2 1 1 2]")

# Each component under a quantisation table of its own, so that the four identifiers a JPEG has
# are all taken: with no marker, and in YCCK.
with_four_tables("cmyk-fourtables-nomarker", "cmyk-inks-nomarker")
with_four_tables("cmyk-fourtables-ycck", "cmyk-inks-ycck")

# The same two in progressive scans: the two of DC coefficients are of all four components, and
# the others are of one each.
progressive("cmyk-fourtables-progressive-nomarker", "cmyk-fourtables-nomarker", keep_marker=False)
progressive("cmyk-fourtables-progressive-ycck", "cmyk-fourtables-ycck", keep_marker=True)
