# Spec — the JBIG2Decode filter, issue #385

[#385](https://github.com/PinataLabs/PdfPinata/issues/385). A scanned document very often stores
each page as one JBIG2 image. The filter was recognised and answered null, so page rendering
skipped the image and reported it, and `PdfStream.TryUnfilter` left the stream encoded. This note
records the decoder that replaced that: what it reads, what it leaves out, and the limits it
decodes within. JPX is #469 and is not part of it.

| item | what | status |
|---|---|---|
| 1 | The MQ arithmetic decoder and integer decoding (ITU-T T.88 Annexes A and E) | done |
| 2 | Generic regions: templates 0 to 3, adaptive pixels, typical prediction, MMR | done |
| 3 | Generic refinement regions, of a region and of the page | done |
| 4 | Symbol dictionaries and text regions, arithmetic and Huffman coded | done |
| 5 | The standard Huffman tables B.1 to B.15 and code table segments | done |
| 6 | Pattern dictionaries and halftone regions | done |
| 7 | Pages, stripes, intermediate regions and the combination operators | done |
| 8 | `/JBIG2Globals`, `Filtering`, `TryUnfilter` and page rendering | done |
| 9 | The generic template of twelve adaptive pixels (T.88 Amendment 2) | deliberately not done; such a region ends decoding as damage |
| 10 | Colour (T.88 Amendment 3) | deliberately not done; the segments are ignored |
| 11 | A JBIG2 file header, or the random-access organisation, in a PDF stream | deliberately not done |
| 12 | Encoding | deliberately not done |

---

## What PDF embeds

ISO 32000-1 7.4.7 and T.88 Annex D.3. A JBIG2 image in a PDF is not a JBIG2 file. It is the
segments of one page, each a header and its data, with no file header in front and no end-of-file
segment needed after. The segments that several images share, almost always the symbol dictionary
of a document coded as text, are kept in one more stream that `/DecodeParms /JBIG2Globals` names.
They are read first, as if they stood in front of the image's own.

`Jbig2Decoder.Decode(data, globals, maximumLength, width)` reads both and answers the page. The public
filter over it is `Filtering.Jbig2Decode`, and `Filtering.GetFilter("JBIG2Decode")` answers it, so
`Filtering.Decode`, `PdfStream.UnfilteredValue` and `PdfStream.TryUnfilter` decode such a stream
as they decode a CCITTFax one. `Encode` throws `NotSupportedException`.

**The output is 1 bit a pixel with black as 0.** T.88 has 1 for black. ISO 32000-1 7.4.7 has the
filter invert that, so an image of `/DeviceGray` with no `/Decode` draws black as black. This is
the same as `CCITTFaxDecode` without `/BlackIs1`. Each row is padded to a whole byte.

## How it is laid out

All of it is in `src/PdfPinata/Pdf.Filters`, internal but for the filter.

| file | what |
|---|---|
| `Jbig2Decode.cs` | The public filter. Reads `/JBIG2Globals` through that stream's own filters, at most 64 MiB. Global segments coded with JBIG2Decode themselves, or with a filter that is not decoded, are refused: the first could name itself and recurse without end. |
| `Jbig2Decoder.cs` | Segment headers, the page, stripes, composition, and the segments of each kind. `Jbig2Budget` is here. |
| `Jbig2Bitmap.cs` | A packed bitmap and the five combination operators. |
| `Jbig2ArithmeticDecoder.cs` | The MQ decoder, the integer procedure of A.2 and the symbol ID procedure of A.3. |
| `Jbig2BitReader.cs` | Bits read most significant first, for headers and Huffman coded data. Reading past the end is damage. |
| `Jbig2Huffman.cs` | The fifteen standard tables, code table segments and canonical decoding. |
| `Jbig2GenericRegion.cs` | The four templates, typical prediction, a skip mask, MMR and uncoded bitmaps. |
| `Jbig2RefinementRegion.cs` | The two refinement templates and typical prediction. |
| `Jbig2SymbolDictionary.cs` | Height classes, aggregate symbols, the shared bitmap of a Huffman coded class, export flags, kept contexts. |
| `Jbig2TextRegion.cs` | Strips, the four reference corners, transposition and refined instances. |
| `Jbig2Halftone.cs` | Pattern dictionaries, the Gray coded bit planes and the grid. |

Four things about it are worth knowing before changing it.

**MMR is CCITT Group 4.** A generic region, a pattern dictionary, a halftone bit plane or a
Huffman coded height class with MMR set is T.6 data, and `Jbig2GenericRegion.DecodeMmr` hands it
to `CcittFaxDecoder`, the decoder `CCITTFaxDecode` uses, with `/K -1` and `/BlackIs1 true`.
`CcittFaxResult.BitsRead` was added for it: the bit planes of a halftone follow one another in one
stretch of data, so the caller has to know where each ended, and steps over the end-of-block code
if there is one.

**A context is numbered as T.88's figures number it.** Any numbering decodes the same data,
because every context starts in the same state. The standard's is used so that the context in
which typical prediction is coded, which T.88 gives as a number for each template, is that number.

**The arithmetic decoder never runs out of data.** Past the end it reads the 1 bits that a marker
stands for (E.3.4). So no loop that decodes with it may be bounded by the data. Each is bounded
by a count from the data that was checked against a limit, and by the budget below. The loops
that needed a bound of their own are the height classes of a symbol dictionary, which may be
empty, and the runs of export flags, which may be zero long.

**A region is decoded whole and then combined.** An immediate region is not decoded onto the page
in place. The one saving is that an immediate generic region is decoded only as far down as the
page reaches, because no row depends on a row below it.

## Damage

The filter follows `CCITTFaxDecode`: damaged data decodes as far as it goes and is not an
exception. A segment that cannot be decoded ends decoding. The page as the earlier segments left
it is the result, and `DecodeLimit.Damaged` is set where a limit was given. Data in which no page
information segment could be read throws `InvalidDataException`, because there is no page to
answer. Nothing else is thrown for any data. `Jbig2RobustnessTests` holds the decoder to that.

Three things are decoded past and noted instead of ending decoding: an MMR bitmap that
`CcittFaxDecoder` found short or damaged, a symbol dictionary that exports a different number of
symbols than it says, and a halftone value past the last pattern, which is drawn as the last
pattern. Data that ends inside a segment is decoded with what is there. For a scan coded as one
generic region, that draws the rows the data reached, and what the decoder makes of the missing
rest below them.

Page rendering takes the filter through the same path as Flate. It draws what was decoded and
reports `InvalidValue` with "data is damaged". Data with no page is reported as
`UnsupportedImage` and not drawn.

## Limits

| limit | value | why |
|---|---|---|
| Pixels in a page, a region or a symbol | 2^28 | 32 MiB of bitmap. Page rendering draws no image of more samples. |
| Symbols in a dictionary or a text region | 2^20 | A symbol ID context array of 1 MiB. |
| Global segments | 64 MiB | After their own filters. |
| Work for one image | 2^30 units | A unit is a pixel decoded or drawn. A bitmap is charged its rows in whole bytes, a byte more a row for the work every decoder does to start one, and 40 a pixel of its width, for the five rows of a byte a pixel the refinement decoder works in (the generic decoder uses three), so one row of 2^28 pixels or one column of them costs what it allocates, and 2^28 rows of no width cost what looping over them does. A halftone grid is charged the same byte a row. A symbol costs 64 more and a symbol or pattern drawn 16 more. Context arrays are charged 8 a byte, a line of a code table 384, and each segment kept for later segments 1024 beyond what it holds. |
| Work where the output is capped below 2 MiB | 2^24 and 512 a byte of the cap | So an image a few pixels in size cannot ask for the work of a page. |
| Rows of the page | what `DecodeLimit.MaximumLength` holds | `Truncated` is set where rows were left out. |

**Page rendering cuts or pads the page to the image's `/Width`.** The filter answers the page at
its own width, which is all it knows. `PageImages` decodes a last `/JBIG2Decode` itself, through
`Jbig2Decoder.Decode`'s `width`, so a page of another width is drawn row for row, cut or padded
with white, and reported, rather than its rows running into one another.

The budget is in `Jbig2Budget`. It is spent by `NewBitmap`, which every bitmap is made through,
by `NewContexts`, which every context array is made through, by each line of a code table, by
each segment `Jbig2Decoder.Keep` stores, and by each symbol and pattern drawn. Nothing is given
back, so what the segments keep is bounded too: a symbol dictionary of no symbols still keeps
72 KiB of template 0 contexts, and a code table segment may hold a line for every two bits of its
data. Running out ends decoding as damage does. The largest page needs three quarters of it: the page, a region its size, and the combining.

A rough measure of speed, one run each on the development machine: a page of 4960 by 7016
pixels, A4 at 600 dots to the inch, coded by jbig2enc as one generic region, decoded in 0.3
seconds with typical prediction and 0.5 without, timed inside a Release build and including its
start-up compilation. The jbig2dec process took 0.11 and 0.14 seconds of wall clock on the same
data. Neither number was repeated, and the difference was not looked into.

## What was left out

- **The template of twelve adaptive pixels** (`EXTTEMPLATE`, T.88 Amendment 2). A generic region
  that sets it ends decoding as damage. No encoder met while writing this sets it.
- **Colour** (T.88 Amendment 3). The colour extension flag of a region is not read and colour
  palette segments are ignored, so such a region is decoded as the bilevel bitmap it also is.
- **A file header.** A stream that begins with the JBIG2 file signature is not a PDF image's data,
  and is refused as having no page. The random-access organisation, headers first and data after,
  cannot occur without one.
- **More than one page.** A second page information segment ends decoding, with a note. An image
  is one page.
- **Retention flags.** Every segment is kept until the image is decoded. The budget bounds what
  that can hold.
- **The page's default combination operator.** Each region is combined by its own operator, which
  T.88 requires to be the page's unless the page says regions may override it.
- **Sharing decoded global segments between images.** Page rendering decodes them again for each
  image. A cache would have to be keyed and bounded, and drawing a page did not need one.
- **Profiles, comments and extensions.** Segment types 52 and 62, and any type not listed in
  T.88, are stepped over.

## Tests and their data

`src/PdfPinata.Test/Assets/Jbig2` holds the data, none of it written by this library.

- `generic.jb2`, `generic-tpgd.jb2`, `symbol.*.jb2` and `pages.*.jb2` are jbig2enc 0.29's
  encodings of the two bitmaps under `Assets/Ccitt`. Generic coding is lossless and is compared
  with the bitmap. Symbol coding is lossy, so each `.pbm` beside it is what jbig2dec 0.20 decodes
  the same data to. `Generate.sh` makes them again, byte for byte.
- `annex-h.jbig2` is the test sequence printed in T.88 Annex H, 860 bytes, as jbig2dec's
  repository carries it. Its three pages are compared with what jbig2dec decodes them to.
- `serenity/` is 115 files from SerenityOS, BSD 2-Clause, each coding one bitmap with a different
  part of T.88. Its README has the source commit and the licence. `Jbig2CorpusTests` decodes
  every one to that bitmap.

`Jbig2DecodeTests` also writes segments by hand, in `Helpers/Jbig2Data`, for what the encoders do
not produce: an MMR region around the Group 4 data under `Assets/Ccitt`, a region placed off the
page's corner, a page of unknown height in stripes, and sizes past the limits.

`Jbig2RobustnessTests` cuts the Annex H pages short at every byte and changes every stream a few
bytes at a time, under `Interruptibly` and a timeout, because a mistake in a decoder like this is
a decode that never ends. While it was written, 35,400 such changes were run against a Release
build with nothing thrown but `InvalidDataException`.

`GhostscriptFidelityTests` draws a generic coded scan, a symbol coded scan with its global
segments, and a symbol coded stencil mask painted in red, and compares each with Ghostscript,
which decodes with jbig2dec. All three are held to a difference of 0.
