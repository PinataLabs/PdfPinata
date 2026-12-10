#!/bin/sh
# Writes the JBIG2 test vectors from the two bitmaps under ../Ccitt, each made by jbig2enc rather
# than by anything in this repository, and what jbig2dec decodes the lossy ones to. Needs jbig2
# (jbig2enc 0.29) and jbig2dec (0.20) on the path: `apt install jbig2 jbig2dec` on Debian or Ubuntu.
set -e
cd "$(dirname "$0")"

# -p writes the stream a PDF embeds, with no file header. -d is typical prediction (TPGDON).
jbig2 -p ../Ccitt/scan.pbm > generic.jb2
jbig2 -p -d ../Ccitt/scan.pbm > generic-tpgd.jb2
