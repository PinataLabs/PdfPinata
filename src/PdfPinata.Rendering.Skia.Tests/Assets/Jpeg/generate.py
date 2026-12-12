"""Writes the JPEGs of four components the fidelity tests draw, and the samples each one stores.

Run with Python 3, the numpy package, and Ghostscript on the path as gswin64c or gs:

    python generate.py

Ghostscript's own /DCTEncode filter writes each file, because it can write all three kinds a PDF
may hold: with an Adobe marker and no transform, with an Adobe marker and the samples in YCCK, and
with no marker at all. Its /DCTDecode filter then reads each one back into a .cmyk file beside it,
four bytes a sample, which is what a PDF's image is made of: the samples after the transform out
of YCCK, with nothing inverted. Run it again and the files come out the same.
"""

import shutil
import subprocess

import numpy as np

y, x = np.mgrid[0:16, 0:16]

# Cyan across, magenta down, yellow and black rising along the diagonals.
inks = np.stack([x * 17, y * 17, (15 - x) * 8, (x + y) * 4], axis=-1).astype(np.uint8)

ghostscript = shutil.which("gswin64c") or shutil.which("gs")


def write(name, samples, options):
    samples.tofile("samples.raw")
    program = f"""
/source (samples.raw) (r) file def
/target ({name}.jpg) (w) file def
/encoder target << /Columns 16 /Rows 16 /Colors 4 /QFactor 0.25 {options} >> /DCTEncode filter def
encoder source 1024 string readstring pop writestring
encoder closefile target closefile
/decoder ({name}.jpg) (r) file /DCTDecode filter def
/target ({name}.cmyk) (w) file def
target decoder 1024 string readstring pop writestring
target closefile
quit
"""
    subprocess.run([ghostscript, "-q", "-dNOSAFER", "-dBATCH", "-dNOPAUSE", "-dNODISPLAY", "-"],
                   input=program.encode(), check=True)


# The inks as they are, under each of the three ways a JPEG may say what its components are.
write("cmyk-inks-adobe", inks, "/ColorTransform 0")
write("cmyk-inks-ycck", inks, "/ColorTransform 1")
write("cmyk-inks-nomarker", inks, "/ColorTransform 0 /NoMarker true")

# What Photoshop writes: every ink inverted, in YCCK. A PDF draws it with /Decode [1 0 1 0 1 0 1 0].
write("cmyk-inverted-ycck", 255 - inks, "/ColorTransform 1")
