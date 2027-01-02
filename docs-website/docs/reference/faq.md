---
title: FAQ
description: Short answers to the questions people ask most about PdfPinata, with links to the pages that go into detail.
---

Short answers, each with a link to the page that explains more. If your question is about an error
message, look in [Troubleshooting](./troubleshooting.md) first.

## General

### What is PdfPinata?

A .NET library that creates PDF files, draws on their pages, and reads and changes existing PDF
files. It has two layers. `PdfPinata` is the low-level layer: you place text, lines, shapes and
images at coordinates you choose. `PinataLayout` is the high-level layer: you build a document of
sections, paragraphs and tables, and it breaks the content into pages for you. See the
[Overview](../overview.md).

### How does it relate to PDFsharp, PdfSharpCore and MigraDoc?

PdfPinata is a fork of PdfSharpCore, which is a port of PDFsharp. PinataLayout is the fork's name for
MigraDoc. Most of the API is the same, but the namespaces are different and fonts and images come
from a backend package that you register. See [Migrating](./migrating.md).

### What licence does it use?

MIT. The backends bring in packages with their own licences. `PdfPinata.ImageSharp4` depends on
SixLabors.ImageSharp 4 and SixLabors.Fonts 3, which are under the Six Labors Split License; an
application that uses them only through PdfPinata needs no Six Labors licence. `PdfPinata.ImagePastel`
depends on PinataLabs.ImagePastel, Pinata Labs' fork of ImageSharp 2.1, and on SixLabors.Fonts 1.0.1,
all Apache-2.0. See
[Licensing](./licensing.md).

### Is it free for commercial use?

Yes. The MIT licence allows commercial use. Check the licence of each backend you install; the
[Licensing](./licensing.md) page lists them.

## Setup

### Which backend do I choose?

Choose `PdfPinata.Skia` unless you have a reason not to. It is the recommended backend, and it works
next to any version of ImageSharp that your application already uses. Choose an ImageSharp-based backend
if you cannot ship native libraries: both are fully managed code. Of the two, choose
`PdfPinata.ImagePastel`: it is Apache-2.0, needs no licence key, has the ImageSharp 2.1 advisories
fixed, and has a Unity build. Choose `PdfPinata.ImageSharp4` instead if you want the ImageSharp line
that Six Labors supports, which has no Unity build. See
[Choose an ImageSharp package](../installation.md#choose-an-imagesharp-package).

### Why must I register a backend at all?

The core package has no font or image code of its own. The backend reads font files and decodes
images. Register it once when your application starts, before you create a font or load an image.
If you forget, the first font or image operation throws an `InvalidOperationException` that names
the property to set.

### Do I need fonts installed on the machine?

The resolvers in the two backend packages look for font files in the operating system's font
folders. A server or container with no fonts installed has nothing for them to find. You can install
fonts in the image, give the resolver your own font files, or write your own `IFontResolver` that
serves fonts from your application. Every font that a document uses is embedded in the PDF, so the
reader of the PDF does not need the font. See [Fonts](../fonts-and-text/fonts.md).

### Does it run on Linux, macOS and Docker?

Yes. On Linux and in containers, install the SkiaSharp native assets package for Linux if you use
the Skia backend, and make sure the container has fonts or your resolver serves its own. See
[Platforms and deployment](./platforms-and-deployment.md).

### Does it run in Unity?

Every package except `PdfPinata.Signing` and `PdfPinata.ImageSharp4` targets `netstandard2.1` as
well as `net8.0`, `net10.0` and `net11.0`. The `netstandard2.1` build is there for Unity, which cannot load
`net8.0` assemblies. Those two packages need .NET 8 or later, so they are not available in Unity. In
Unity, the ImageSharp-based backend is `PdfPinata.ImagePastel`. See
[Platforms and deployment](./platforms-and-deployment.md).

### Does it run on .NET Framework?

No. The lowest target is .NET Standard 2.1, which .NET Framework 4.x does not implement.

## What it can do

### Can it create PDF/A files?

Yes: PDF/A-1, PDF/A-2 and PDF/A-3, at levels A and B. PDF/A-4 is not supported. Call
`PdfDocument.ClaimConformance`. The library checks the rules it can check and throws on `Save` if
the document breaks one. See
[PDF/A](../standards/pdf-a.md).

### Can it create accessible (tagged) PDFs?

Yes. PinataLayout tags what it renders by default, and you can claim PDF/UA-1. See
[Accessibility](../standards/accessibility.md).

### Can it fill in and create forms?

Yes. You can create text fields, check boxes, radio buttons, combo boxes, list boxes and push
buttons, and set the values of fields in an existing form. It can flatten a filled form into page
content, except in a tagged document. See [Forms](../interactive/forms.md).

### Can it extract text from a PDF?

Yes. `PdfTextExtractor.ExtractText` returns the text of a page, and `ExtractRuns` returns each run
of text with its position. The runs come back in the order the file draws them. The library does not
work out columns or reading order. See [Text extraction](../existing-pdfs/text-extraction.md).

### Can it sign and encrypt PDFs?

Yes. The `PdfPinata.Signing` package signs documents with a certificate and can add a trusted
timestamp. The core package encrypts documents with a password, using AES-256 or RC4. It opens
documents encrypted with either, or with AES-128. See
[Digital signatures](../standards/digital-signatures.md) and [Encryption](../standards/encryption.md).

### Can it merge and split PDFs?

Yes. Open the source with `PdfDocumentOpenMode.Import` and add its pages to another document. See
[Merge, split and assemble](../existing-pdfs/merge-split-and-assemble.md).

### Does it handle Arabic, Hebrew and other right-to-left text?

Yes. Right-to-left text comes out in the correct order with the core package alone. To join Arabic
letters, or to shape scripts such as Devanagari, also install `PdfPinata.HarfBuzz`. See
[International text](../fonts-and-text/international-text.md).

### Can it make bold or italic text when the font has no bold or italic face?

Yes. It draws the regular face with a thicker stroke or a slant. A real bold or italic face looks
better, so ship one if typography matters. See [Fonts](../fonts-and-text/fonts.md).

### Can it use OpenType fonts with PostScript (CFF) outlines?

Yes. TrueType fonts are subset, so the PDF holds only the glyphs it uses. Fonts with PostScript
outlines are embedded whole, which can add several megabytes for a large CJK font.

### Which PDF versions does it write?

PDF 1.4 by default. You can set `PdfDocument.Version` to a value from 12 to 17 (PDF 1.2 to 1.7) or
20 (PDF 2.0). Some features raise the version on their own. AES-256, an output intent on a page and a
PDF/UA-2 claim raise it to PDF 2.0. See [PDF 2.0](../standards/pdf-2-0.md).

### What unit are coordinates in? How do I set the DPI?

Coordinates are in points, 72 to the inch. `XUnit` converts from millimetres, centimetres and
inches. A PDF is a vector format and has no DPI of its own. A raster image has an effective
resolution that depends on the size you draw it at.

## What it cannot do

### Can it edit the existing text in a PDF?

No. A PDF page stores positioned glyphs, not editable paragraphs, and PdfPinata has no API to find
and replace text. You can draw new content over or under an existing page, add annotations and form
fields, and move, resize or delete whole pages. See
[Opening documents](../existing-pdfs/opening-documents.md) and
[Reading content streams](../existing-pdfs/reading-content-streams.md).

### Can it convert HTML to PDF?

No. There is no HTML or CSS engine. Build the document with [PinataLayout](../layout/documents-sections-and-styles.md)
instead, or use a separate HTML renderer.

### Can it convert a PDF to Word or HTML?

No. PdfPinata writes PDF files; it does not convert them to Word or HTML. The library cannot print
or display a PDF either.

### Can it render a PDF page to an image?

Yes, in a pre-release. The `PdfPinata.Rendering.Skia` package draws an existing page onto a
SkiaSharp canvas, picture or bitmap, or encodes it as PNG or JPEG: `page.ToSKBitmap()` or
`page.ToImage(stream, SKEncodedImageFormat.Png)`. It is published as a pre-release first, and its
API is marked experimental (`PPEXP001`) and will change. It draws text, paths, images,
shadings, patterns, transparency and annotations, but not yet all of everything. What is not drawn
as the file says:

- JPEG 2000 (JPX) images, unless a JPX decoder is given (see below). With one, a
  vendor-specific colour box is not read, and the next box in the file is used.
- A transparency group or a page that asks to be blended in CMYK is blended in RGB.
- A CMYK JPEG with no Adobe marker is read as CMYK even where its `/ColorTransform` is 1, as
  Ghostscript, MuPDF and PDFium read it.
- A CMYK JPEG's samples are read to within one or two levels, so a colour key whose edge is a
  sample's own value can fall either side of it, unless a JPEG ink decoder is given (see below).

Each of these is tracked as an issue on GitHub.

ICC colour management is opt-in. By default an ICCBased colour is drawn in its alternate space and
DeviceCMYK by a simple formula, which is fast and is not what a press prints. The
`PdfPinata.Rendering.ImagePastel` package draws ICCBased colour, DeviceCMYK and the document's
output intent through their profiles:
`page.ToSKBitmap(new PageRenderOptions { ColorManagement = IccColorManagement.Default })`. It
carries the FOGRA39 coated profile for DeviceCMYK where a document does not say, and costs time on
CMYK images. A CMYK JPEG goes through the profile too.

The same colour management chooses the output space. It is sRGB unless you name another RGB
profile: `new IccColorManagement(IccColorManagement.Fogra39Coated, IccColorManagement.DisplayP3)`
renders into Display P3, and `IccColorManagement.AdobeRgb` into Adobe RGB. `ToSKBitmap` and
`ToImage` tag the bitmap with that profile, so a PNG or JPEG carries it. `Render(canvas)` paints
the profile's numbers and tags nothing, so draw onto a canvas that has no colour space of its own.

To see on a display what a press would print, name the press as the third profile:
`new IccColorManagement(IccColorManagement.Fogra39Coated, null, IccColorManagement.Fogra39Coated)`
draws the page as offset printing on coated paper shows it, on an sRGB display. For another press,
pass its CMYK profile, read with `PageColorProfile.Read`. Name the display in place of `null` where it
is not sRGB. The first profile still says what DeviceCMYK means in a document that does not say. Paper
is drawn white, and colours that blend are blended as the display shows them, not as inks.

JPEG 2000 (JPX) images are opt-in in the same way, because the decoder is not part of the core
package. The same `PdfPinata.Rendering.ImagePastel` package supplies one:
`page.ToSKBitmap(new PageRenderOptions { JpxDecoder = JpxDecoder.Default })`. It is a separate
option from colour management, so a page can have its JPX images without having its colours
converted, or both.

That package can also read the inks of a CMYK JPEG as the file stores them, where a render would
otherwise work them out from RGB:
`page.ToSKBitmap(new PageRenderOptions { JpegInkDecoder = JpegInkDecoder.Default })`. Most samples
are then exact, unless the file stores some inks at a lower resolution, when those are
interpolated. It is asked only where the inks are needed, such as for a colour profile or a colour
key.

A font the file does not embed is drawn in the face `GlobalFontSettings.FontResolver` serves for
it: Arial for Helvetica, Times New Roman for Times, Courier New for Courier, and Symbol and
ZapfDingbats by name. Its widths come from the file or from Adobe's metrics, so the text stays where
it was laid out. A glyph of the face that is wider than the width the file gives it is squeezed to
fit, and a narrower one is centred, as pdf.js and PDFium draw it. A bold or italic that the resolver
says to simulate is drawn by stroking or slanting the glyph. A page that draws such a font with no resolver set throws the resolver's own
`InvalidOperationException`; a page whose fonts are all embedded needs none.

A composite (Type 0) font the file does not embed, as Chinese, Japanese and Korean text is often
written, is drawn in the face the resolver serves for its name: MS Mincho for `MS-Mincho`, and for a name
written in Shift-JIS or another legacy code page, the family that name decodes to. The resolver of
a backend answers a family it does not have with some other face, which has no glyph for such text.
So a character the face lacks is asked of the families that Windows, macOS and Linux install for
the font's language, such as Yu Gothic, MS Gothic, Hiragino Sans and Noto Sans CJK JP for Japanese.
Set `GlobalFontSettings.FontFallback` to choose the families yourself, for example
`new FontFallbackList("MS Gothic", "Noto Sans CJK JP")`. In vertical text the face's vertical forms
are drawn. A character that no face has is skipped and listed. The predefined CMaps of ISO 32000-1 and the characters of
Adobe-Japan1, Adobe-GB1, Adobe-CNS1, Adobe-Korea1 and Adobe-KR are in the core package, so such a file needs
neither a CMap nor a `/ToUnicode` map of its own.

What it cannot draw is skipped and listed in the `PageRenderResult`. If you need a complete
rasterization today, use a rasterizer such as Ghostscript or PDFium.

### Does it keep bookmarks when I import pages?

No. Bookmarks belong to the source document, not to its pages, so importing pages leaves them
behind. Add them again in the new document. See
[Bookmarks and outlines](../interactive/bookmarks-and-outlines.md).

## Running it in production

### Is it thread-safe?

Use one document per thread. The backend, shaper and fallback settings on `GlobalFontSettings`, and
`ImageSource.ImageSourceImpl`, apply to the whole process, and the font caches behind them take a
lock. A single `PdfDocument`, `XGraphics` or PinataLayout `Document` has no locking, so do not use
one from two threads at the same time.

Set the global properties once, at startup. `GlobalFontSettings.FontResolver` refuses a new resolver
after a font has been created. Setting the same instance again is allowed, which helps in web
applications where startup code can run more than once.

### Does shaping change my layout?

Yes. Registering `PdfPinata.HarfBuzz` changes the width of measured text, so lines can wrap in
different places. Register it at startup, before you lay out anything, and keep it registered.

### Where do I report a bug?

Open an issue on [GitHub](https://github.com/PinataLabs/PdfPinata/issues). A short program or a
sample PDF that shows the problem makes it much faster to fix. See [Contributing](./contributing.md).
