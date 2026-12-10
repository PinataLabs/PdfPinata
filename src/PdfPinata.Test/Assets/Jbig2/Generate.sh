#!/bin/sh
# Writes the JBIG2 test vectors from the two bitmaps under ../Ccitt, each made by jbig2enc rather
# than by anything in this repository, and what jbig2dec decodes the lossy ones to. Needs jbig2
# (jbig2enc 0.29) and jbig2dec (0.20) on the path: `apt install jbig2 jbig2dec` on Debian or Ubuntu.
#
# annex-h.jbig2 is not made here. It is the test sequence printed in ITU-T T.88 Annex H, as
# jbig2dec's repository carries it, and the three annex-h.*.pbm are what jbig2dec decodes its
# pages to: `jbig2dec -t pbm -o all.pbm annex-h.jbig2` writes the three one after another.
set -e
cd "$(dirname "$0")"

# -p writes the stream a PDF embeds, with no file header. -d is typical prediction (TPGDON).
jbig2 -p ../Ccitt/scan.pbm > generic.jb2
jbig2 -p -d ../Ccitt/scan.pbm > generic-tpgd.jb2

# -s is symbol coding: the symbol dictionary in a stream of global segments, and a text region.
jbig2 -s -p -b symbol ../Ccitt/scan.pbm
mv symbol.sym symbol.globals.jb2
mv symbol.0000 symbol.page.jb2
jbig2dec -e -t pbm -o symbol.pbm symbol.globals.jb2 symbol.page.jb2

# Two pages sharing one stream of global segments.
jbig2 -s -p -b pages ../Ccitt/text.pbm ../Ccitt/scan.pbm
mv pages.sym pages.globals.jb2
mv pages.0000 pages.1.jb2
mv pages.0001 pages.2.jb2
jbig2dec -e -t pbm -o pages.1.pbm pages.globals.jb2 pages.1.jb2
jbig2dec -e -t pbm -o pages.2.pbm pages.globals.jb2 pages.2.jb2
