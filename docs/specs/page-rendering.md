# Spec — page rendering, issue #370

This library writes PDF and reads it back, but it cannot draw what it reads.
`docs-website/docs/reference/faq.md` sends anyone who wants a page as an image to Ghostscript or
PDFium. This note is the design for **page rendering**: interpreting an existing page's content and
drawing it onto a SkiaSharp canvas, in a new package, `PdfPinata.Rendering.Skia`.
[BobLd/PdfPig.Rendering.Skia](https://github.com/BobLd/PdfPig.Rendering.Skia) is the model for the
Skia surface. The rest of this note explains why ours is not as thin as that one.

The table was the plan, and is now the status. Every item is built.
Transparency (item 13, #383) is built, knockout groups included, and ICC colour management (item 14,
#472) and JPX images (item 15, #469) are built as things a caller asks for; "What is still open" at the end says what each
leaves.
`page-rendering-interpreter.md` sets the interpreter out as it was built: what crosses the seam, how
broken content is read, how a glyph is chosen and decoded, and where each item was added.

| item | what | status |
|---|---|---|
| 1 | Content-stream interpreter and device seam, in the core | done |
| 2 | Graphics state, paths, clipping, Form XObjects | done |
| 3 | DeviceGray, DeviceRGB, DeviceCMYK, Indexed, ICCBased by `/N` | done (#372) |
| 4 | Embedded TrueType font programs | done |
| 5 | Standard 14 fonts through `FontResolver`, with AFM widths | done (#374); a composite font with no font program is drawn the same way (#491), fitted to its widths, in its vertical forms and with a default CJK fallback (#498); Adobe-KR has its characters (#516) |
| 6 | Image XObjects and inline images, masks and soft masks, DCT through `SKCodec` | done (#375) |
| 7 | `PdfPinata.Rendering.Skia`: canvas, picture, bitmap, encoded image | done (#376) |
| 8 | Diagnostics instead of exceptions | done |
| 9 | `PdfPage.UserUnit` | done (#377) |
| 10 | CFF (`/FontFile3`) and Type 1 (`/FontFile`) font programs | done (#379, #380), through `PinataLabs.Typography` |
| 11 | Type 3 fonts | done (#381); see Item 11 below |
| 12 | Shadings (`sh`, shading patterns) and tiling patterns | done (#382); `page-rendering-interpreter.md` has the seam |
| 13 | Blend modes, transparency groups, soft-mask groups | done (#383), knockout groups included; see Item 13 below |
| 14 | Separation, DeviceN, Lab, and ICC colour management | Separation, DeviceN and Lab done (#384); ICC colour management done (#472), opt-in, through `PdfPinata.Rendering.ImagePastel`; see Item 14 below |
| 15 | CCITTFax, JBIG2 and JPX images | CCITTFax and JBIG2 done (#385, `jbig2-decoding.md`); JPX done (#469), opt-in, through `PdfPinata.Rendering.ImagePastel`; see Item 15 below |
| 16 | Optional content | done (#386): `/D`, a named `/Configs` entry, or groups switched by the caller; content of a group that is off is not drawn |
| 17 | Annotation appearances, and the option to draw them | done (#387) |
| 18 | `PdfTextExtractor` and `PdfImagePlacementReader` on the new interpreter | done (#388); see Item 18 below |
| 19 | A `RenderPage` demo in SampleApp and on the docs site | done (#389): the demo's output is a PDF holding the PNG this package drew from a page it read back, so the gallery's Ghostscript thumbnail shows our own render |
| 20 | Publish `PdfPinata.Rendering.Skia` (#378) | done as a pre-release; the fidelity bar below was waived for it, and items 10, 11, 13, 14 and JPX were listed as not drawn on the FAQ |

---

## The words

In this repository "render" already means *producing* PDF. `PdfDocumentRenderer`,
`XGraphicsPdfRenderer`, `PinataLayout.Rendering` and the charting renderers all write content
streams. `GLOSSARY.md` therefore separates **layout rendering** (that sense) from **page rendering**
(this one), and keeps **rasterize** for producing pixels. A Skia canvas can record an `SKPicture` or
write SVG as easily as fill a bitmap, so page rendering does not always rasterize. The package keeps
the name `PdfPinata.Rendering.Skia` to match PdfPig's.

## Why most of the work is in the core

PdfPig's renderer is thin because PdfPig already parses fonts, decodes images and models colour
spaces. This library does almost none of that on the read side. When this note was written, it had:

- a content-stream parser, `ContentReader` → `CSequence` of `COperator`, with every standard
  operator in `OpCodeName`;
- two walkers that each track part of the graphics state for their own purpose:
  `PdfTextExtractor.Walker` and `PdfImagePlacementReader`;
- decoding for Flate, LZW, ASCIIHex, ASCII85 and RunLength, with predictors. DCT, CCITTFax, JBIG2
  and JPX are recognised and not applied (`Filtering.IsRecognisedButNotImplemented`);
- `OpenTypeFontface`, which reads a table directory for subsetting and decodes no outlines;
- no parser for CFF or Type 1, no standard 14 metrics, no read-side colour-space, image-sample,
  shading or pattern model, and no `/UserUnit` accessor.

So **the interpreter goes in the core**, in a new `Pdf.Rendering` namespace, and the Skia package
is only a device. This follows the rule the rest of the library keeps: the core does the PDF work
and carries no imaging dependency, and backends sit behind seams. It also meant the two
walkers could move onto one interpreter (item 18, done in #388), and a device for another backend stays
possible. Putting the interpreter in the Skia package would have tied all of the PDF work to
SkiaSharp. A separate dependency-free `PdfPinata.Rendering` package was the other option. It was
rejected because the extraction walkers it would eventually absorb are already in the core.

## Item 1 — the device seam

The interpreter resolves everything that is PDF and hands the device only what is drawn:

- a path to fill (with its rule: nonzero or even-odd) or stroke (with width, caps, joins, miter
  limit and dash), in a colour and an alpha;
- a path to intersect the clip with;
- a glyph, **as an outline path**, never as text: the interpreter has already chosen the glyph,
  positioned it with the PDF's widths and applied the text render mode. So a glyph is a fill, a
  stroke or a clip like any other path, and the seam has no member for one. Its path is the same
  instance each time that glyph is drawn, up to a budget of points for the document's fonts
  together, which is what a device caches on;
- an image as decoded samples with a transform, every mask already applied to them;
- save and restore, of the clip, which is the only state a device keeps.

**Every call carries its own transform**, from the coordinates of what it is handed to device
space. A device that kept the CTM would have had to keep it the way the interpreter does, and two
devices would have come to disagree. Carrying it also lets a stroke be drawn under the matrix, so
a pen under a transform that scales x and y differently keeps its shape.

The seam is public, because this repository has no `InternalsVisibleTo` and the Skia package must
implement it. It is marked `[Experimental("PPEXP001")]`, because it grew when shadings and
patterns arrived (item 12) and again for transparency groups (item 13). It is an abstract class, `PageDevice`,
and not an interface, so that what is added later is a `virtual` member whose base body says the
device cannot draw it, and a device written before it still compiles. An interface could only do
that with a default member, which the netstandard2.1 runtime kept for Unity does not take. PolySharp supplies the attribute on netstandard2.1. The Skia package's own entry points
are not experimental.

## Items 2 and 3 — graphics state and colour

The interpreter keeps the graphics-state stack (`q`/`Q`), the CTM (`cm`), the path under
construction, the clip (`W`/`W*`), line state, colour and constant alpha from `/ExtGState` (`/CA`,
`/ca`). It follows Form XObjects with their `/Matrix` and `/BBox`.

Colour reaches the device as RGB. With no colour management, which is the default:

- DeviceCMYK goes to RGB by the simple complement-and-multiply formula. The same four CMYK numbers
  are a different colour on every press (see `PdfConformanceWriter.Enforce`), and a render that
  was given no profile does not choose one.
- ICCBased uses its `/Alternate`, or a device space chosen from `/N`. The profile is not applied.
- Indexed looks up its base space.
- CalGray and CalRGB are computed as Ghostscript draws them: each component raised to its gamma,
  taken to XYZ by the `/Matrix` (CalGray's by its white point alone), adapted from the file's
  `/WhitePoint` to D50 by the Bradford transform, and drawn as Lab is. The white a file names is
  drawn white. `/BlackPoint` is not applied, as in Ghostscript. A dictionary that cannot be read
  is reported as `InvalidValue` and the space is DeviceGray or DeviceRGB.
- Separation and DeviceN go through their tint transform into the alternate, and Lab to sRGB as
  Ghostscript draws it, with no colour management (#384). `page-rendering-interpreter.md` has the
  rules, and where they part from Ghostscript.

A render given colour management draws ICCBased colour, DeviceCMYK and the document's output
intent through their profiles. That is item 14, below.

## Item 14 — ICC colour management (#472)

A caller asks for it: `new PageRenderOptions { ColorManagement = IccColorManagement.Default }`,
or the `colorManagement` argument of `PageRendering.Render` for any other device. Left out, a
page is drawn byte for byte as it was before this existed, and no profile is read.

### Where the conversion lives, and why

Three places, each for a reason.

- **The policy is in the core**, in `Pdf.Rendering`: which profile a colour is in, which rendering
  intent governs it, what is kept, and what is drawn when a profile cannot be applied. It needs
  the document and the graphics state, and it is the same for every device and every engine.
- **The arithmetic is behind a seam**, `PageColorManagement`: `CreateConverter(profile, intent)`
  answers a `PageColorConverter`, whose one method turns a run of colours into RGB. The core has
  no engine of its own, because it takes no imaging dependency, and Skia has none for CMYK. The
  seam is an argument of `Render` and not a member of `PageDevice`, because what a colour means
  belongs to the document and not to the surface it is painted on. It is experimental
  (`PPEXP001`), as the device is.
- **The engine is a package of its own**, `PdfPinata.Rendering.ImagePastel`, whose
  `IccColorManagement` converts through `PinataLabs.ImagePastel`'s ICC engine. That engine is
  managed code, so the package needs no native library. `PdfPinata.Rendering.Skia` does not
  reference it: a consumer who wants no colour management pays for none, and one who has a CMS
  already derives from `PageColorManagement` and hands that over instead.

### Which profile a colour goes through

- **ICCBased** goes through its own profile. A profile that is sRGB, or a gray profile with
  sRGB's curve, is not converted through at all: see the fast path below.
- **`/DefaultGray`, `/DefaultRGB` and `/DefaultCMYK`** come first. Where the resources name one,
  colour painted in that device space is drawn in it instead (ISO 32000-1 8.6.5.6), with or
  without colour management: see "Default colour spaces" below. What follows is for a device
  space no default stands in for.
- **DeviceCMYK** goes through the first `/OutputIntents` entry that has a `/DestOutputProfile`,
  when that profile is CMYK. The entries are the page's own where one of them names a profile
  (ISO 32000-2 14.11.5), and the document's otherwise. Otherwise it goes through
  `PageColorManagement.DefaultCmykProfile`, and where that is null it is complement and multiply,
  as with no colour management.
- **DeviceRGB and DeviceGray** go through the output intent's profile when it has three
  components or one, and is not sRGB. Otherwise they are drawn as they are.
- **Indexed, Separation and DeviceN** over one of those go through it: a palette's entries and a
  tint transform's result are colours of the base or the alternate.
- **CalGray, CalRGB and Lab** are computed, not converted through a profile, with or without
  colour management. A calibrated space says what its colours are by itself, so an output intent
  does not apply to it.

The rendering intent is the graphics state's, set by `ri` and by `/RI` of an `/ExtGState`, saved
and restored by `q` and `Q`, and relative colorimetric at the start. An image's own `/Intent`
replaces it for that image, and for the `/Matte` of its soft mask. A colour set under one intent
and painted under another is converted under the one in force when it is painted, so a colour of
a profile's space keeps its components; a colour of any other space keeps nothing, as before. The
tint of an uncoloured tiling pattern is the same: the graphics state keeps what `scn` selected, the
pattern, its tint and the resources it was read under, and an `ri` paints the pattern again in the
tint converted under the new intent. The resources are kept because the form that held them may
have ended. Ghostscript converts the tint when it paints, which is how this was checked. It draws
a shading pattern's colours under no intent but the default, whichever `ri` precedes the paint,
so there is nothing to follow, and a shading pattern's colours are converted when it is selected.

### The fast path, and what is kept

A page with no profile in it must not slow down for the sake of one that has. So DeviceRGB and
DeviceGray are the same objects they were, chosen once for a render, and nothing on the way to
painting them asks whether colour management is on. A profile is asked once whether it is the
output space: 125 colours of an RGB profile, or 17 greys of a gray one, are converted under the
relative colorimetric intent, and if every one comes back within 1/255 of what went in, the
space is the plain device space from then on. That is one call for a document, not one for each
colour, and it is why a document full of sRGB images costs what it did.

`RenderColorCache` is kept on the document, beside `RenderFontCache`, for the one colour
management object it was made for. It holds each profile read from a stream, up to 32 profiles
and 16 MiB, the answer to the question above, and one converter for each profile and intent. A
profile past those bounds is read for the render and not kept, up to 32 more, and after that the
space is drawn in its alternate and the render reports `LimitReached`. A converter remembers the
last 4096 single colours it was asked for, because a page sets the same few over and over. An
image is converted 4096 samples at a time, an 8-bit image of one component as one run of its 256
levels, and a palette as one run of its entries. An image and a shading are kept once for each
intent they are drawn under, and only where their colours depend on it. They, tiling patterns and
soft masks are also kept apart for each set of default colour spaces they are drawn under.

### Default colour spaces

A resource dictionary's `/ColorSpace` may name `/DefaultGray`, `/DefaultRGB` and `/DefaultCMYK`.
Colour painted in that device space is then drawn in the space it names: what `g`, `rg` and `k`
set, `cs` of a device space, an image or an inline image in one, a shading's `/ColorSpace`, the
base of an Indexed space and the alternate of a Separation or a DeviceN space, even where the
default is a Separation or a DeviceN space itself. That is the list Ghostscript 10.08 substitutes
for, each measured with a `/DefaultCMYK` of FOGRA39 against
Ghostscript's own default CMYK profile.

- **The nearest resources that name a default win.** A form or a pattern cell with no
  `/Resources`, or with resources that name no default, is drawn in the default of whatever drew
  it; one whose resources name its own is drawn in that, and the page after it is not. The
  standard names the current resource dictionary alone. Ghostscript inherits outward, through
  forms, pattern cells and annotation appearances alike, and page rendering does as Ghostscript
  does.
- **What is not substituted.** The alternate of an ICCBased space is the fallback for its
  profile, and a device name inside a default is the device space itself, so a default never
  stands in for itself. A transparency group's `/CS` is the space it is composed in and not colour
  that is painted. A JPX image that names no `/ColorSpace` is coloured by its codestream, and one
  that names a device space is substituted as any image is. The initial colour of a page is
  DeviceGray's black.
- **A default that cannot stand in is passed over.** One with another number of components, or
  an Indexed or a Pattern space, or one that paints nothing, is reported as `InvalidValue` with the
  subject `/DefaultGray`, `/DefaultRGB` or `/DefaultCMYK`, and the device space is drawn.
  Ghostscript draws a gray profile named as `/DefaultCMYK` as DeviceCMYK too.
- **With no colour management**, a default of an ICCBased space is drawn in its alternate, as
  any ICCBased space is, so most pages look as they did. A default of a Separation or a DeviceN
  space changes colour either way.

### When a profile cannot be applied

Nothing throws. A stream that is not a profile, a profile whose colour space is not gray, RGB or
CMYK or does not have the components `/N` says, a device link, a `CreateConverter` that throws or
answers null, and a converter that throws part way through are all the same to a page: the colour
is drawn as it is with no colour management, and the render reports `UnsupportedColorProfile`
once, with the subject `/ICCBased`, `/OutputIntents` or `DefaultCmyk`. An image whose converter
throws part way is coloured whole the other way, so none is drawn half and half.

### The default CMYK profile

`IccColorManagement.Default` draws DeviceCMYK through **FOGRA39L coated** where a document has
no CMYK output intent, with black point compensation, which is how Acrobat and Ghostscript draw.
`new IccColorManagement(null)` has no default profile, and a caller with a press in mind passes
its profile instead.

The file is `FOGRA39L_coated.icc` from CTAN's `support/colorprofiles`, version 20181105: 121368
bytes, SHA-256 `b35713ef7eff09349d4c3249e5f377736d06d8a2671c54712971a3546bf17c57`, embedded in the
assembly unchanged. CTAN's README says it was made by colord's `cd-create-profile` from the
FOGRA39 characterisation data by Peter Selinger, who waived whatever rights he had in it, and
gives the data's licence as zlib/libpng, with Kai-Uwe Behrmann, Marti Maria, Photogamut, Graeme
Gill and ColorSolutions as copyright holders. The profile's own copyright tag reads "This profile
is free of known copyright restrictions". zlib/libpng allows redistribution inside an Apache-2.0
package and asks that its notice stay with the file, so the package carries
`THIRD-PARTY-NOTICES.md` with the provenance and the licence text, and a test pins the hash.

### Comparing CMYK with Ghostscript

The CMYK fidelity tests can compare against Ghostscript directly, once Ghostscript is given the
profile. Three things were measured to settle that.

- **Ghostscript's own default for DeviceCMYK is not FOGRA39.** It is a profile close to SWOP,
  and draws `1 0 0 0 k` as (0, 174, 239) where FOGRA39 gives (0, 159, 227). So a page rendered
  with `IccColorManagement.Default` is close to Ghostscript's default drawing and not equal to it.
- **Given `-sDefaultCMYKProfile=FOGRA39L_coated.icc`, Ghostscript draws what the engine does**
  under relative colorimetric with black point compensation: (0, 159, 227) for cyan, (228, 9, 22)
  for `0 1 1 0 k`. The tests hand it that option through `GS_OPTIONS`, which
  `Helpers/Ghostscript.Configure` sets through the C runtime (`_putenv_s` in `ucrtbase.dll` on
  Windows, `setenv` in libc elsewhere). `Environment.SetEnvironmentVariable` does not reach it:
  Ghostscript runs inside the test host on Windows and reads the variable with `getenv`.
- **Ghostscript does not draw DeviceCMYK through a document's output intent by default.** A page
  filling `1 0 0 0 k` in a document whose output intent is FOGRA39 came out (0, 174, 239), the
  same as with no intent, and (0, 159, 227) only with `-dUsePDFX3Profile`. Page rendering applies
  the intent whenever it is given colour management, so the output-intent test is rendered with
  no default profile and compared with a Ghostscript whose default is the same FOGRA39.

What `ColorManagedFidelityTests` measured when it was written, at 72 DPI on pages of flat colour
drawn on whole pixels. No pixel was over the threshold of 64 in any of them.

| test | mean channel difference | the same page with no colour management |
|---|---|---|
| twelve DeviceCMYK fills, default profile | 0.056 | 30.0 |
| the same under `/Perceptual`, `/Saturation`, `/AbsoluteColorimetric` | 0.000, 0.000, 0.028 | |
| the same through a CMYK output intent, no default profile | 0.056 | |
| the same in an ICCBased CMYK space, no default profile | 0.056 | |
| an ICCBased CMYK image | 0.115 | |
| a DeviceCMYK image | 0.115 | 19.6 |
| the same samples as a CMYK JPEG, four ways (#482) | 0.48 to 0.51 | 19.5 to 19.6 |
| an ICCBased image in Adobe RGB | 0.046 | 11.4 |
| an axial shading in DeviceCMYK | 1.125 | |
| an uncoloured tiling pattern's tint, selected before `/AbsoluteColorimetric ri` | 0.083 | |
| the DeviceCMYK image's colours in 448 by 448 samples, through the lattice | 0.145 | |
| the Adobe RGB image's colours in 208 by 208 samples, through the lattice | 0.092 | |
| twelve DeviceCMYK fills, `/DefaultCMYK` of FOGRA39, no default profile | 0.056 | 30.0 with the default not read |
| a DeviceCMYK image, the same | 0.115 | 19.6 with the default not read |
| twelve DeviceRGB fills, `/DefaultRGB` of Adobe RGB | 0.083 | 6.04 with the default not read |
| a DeviceRGB image, the same | 0.046 | 11.4 with the default not read |
| a form's own `/DefaultRGB`, and the page after it | 0.250 | 5.94 with no default read |
| twelve DeviceCMYK fills through the page's own output intent, no default profile | 0.056 | 30.0 with the page's intent not read |

The tint's page measured 13.167 before the pattern was painted again under the new intent.
The shading's 1.1 is faint bands along its whole length. Page rendering converts a shading's
colours at its stops and the device blends between them in RGB, where Ghostscript converts the
inks of each band it paints.

Setting `GS_OPTIONS` changes Ghostscript for every test of that project, so the CMYK JPEG
comparisons that were already there were measured again. They are rendered with no colour
management, so they measure the formula against the profile: the Adobe JPEG went from 27.3 to
19.3, and the four with no marker from 3.7, 2.7, 12.7 and 11.0 to 2.3, 12.7, 13.7 and 11.7. Their
limits were brought down to 21 and 16. They measure the same now that a CMYK JPEG is drawn from
its stored samples, below: with no colour management the inks were already the right ones for
those five files, and only their colour is the formula's.

### The inks of a CMYK JPEG (#482)

A JPEG is decoded by the device, and `DecodeImage` answers RGB. For a JPEG of four components
that RGB is the inks multiplied together, so nothing said of the inks could be applied: not a
profile, not a `/Decode` array, not a colour key, not a tint transform. Where one of those is
said of it, such a JPEG is now asked of `PageDevice.DecodeComponents` first, which answers the
samples as they are stored, and `PageImages` colours them as it does any image of 8 bits. Where a device answers null, which the
base class does, the image is drawn from `DecodeImage`'s RGB with the reports it always had.

- **As stored is what a `/DCTDecode` filter puts out**: after the transform out of YCCK, and with
  an Adobe inversion left in. Ghostscript's filter was measured to put out exactly that, and to
  apply `/Decode` and the colour key to it as to an image with no filter. A PDF that embeds
  Photoshop's inverted inks says `/Decode [1 0 1 0 1 0 1 0]`, and that array now does the
  inverting, where before the codec did it and the array was taken as applied.
- **It is asked only where the device's RGB is not what the file means**, and before
  `DecodeImage`, so no image is decoded twice. `PageImages.NeedsStoredSamples` is the one rule:
  the space is drawn as anything but DeviceCMYK with no colour management (a profile, colorants),
  or there is a colour key, or the `/Decode` is not the one the markers ask for, which is the
  inverse with an Adobe marker and the default without. Anything else is DeviceCMYK by complement
  and multiply, which is exactly the RGB the device answers, so it is drawn from `DecodeImage` as
  it was before #482: that is Photoshop's file with its inverting `/Decode`, and a file with no
  marker and no `/Decode`, drawn with no colour management. An Adobe marker counts only with the
  full 12 bytes of data libjpeg-turbo needs to take it for one, because the core and the codec
  have to agree on which files it inverts. A JPEG of one or three components is drawn as it was:
  the device's RGB is its components. A soft mask is not asked either.
- **SkiaSharp cannot answer the samples, so the device works them out** from two decodes.
  `SKCodec` answers `R = c * k / 255` for a JPEG of four components and nothing else. A copy of
  the file whose black has a quantisation table of zeros has a black of 128 in every sample, so
  its red, green and blue are the three colours, halved. A copy whose other three components are
  flattened gives black the same way. In a YCCK file the three flattened components come out of
  the transform as 127 and not 128, which the device allows for. This is what #413 did for a file
  with no marker, made general, and `DecodeImage` for such a file is now made of the same samples.
- **The zeros take an identifier no component left as it is uses (#495).** A decoder takes a
  component's table as it stands when the component's first scan starts, so the zero table goes
  in just before the first scan and every definition of the same identifier after it is made
  zeros as well. Three components use three identifiers at most, so one of the four is always
  left. Until #495 the copies took only an identifier the file neither used nor defined, so a file
  whose four components each had a table of their own was not drawn with no marker, and was drawn
  from its RGB with one.
- **Each sample is read to within one level of 255**, because the product with 128 halves what it
  multiplies. Measured on a picture of noise in each of the three kinds of file: at most 1 from
  libjpeg-turbo's own samples and 0.49 on average. It cannot be made exact through `SKCodec`
  (#495). Two products of one sample, with 128 and with 127, do tell every sample apart, which
  was checked for all 256. But only black can be had both ways: flattening the colours of a copy
  whose Adobe marker is set to YCCK makes them 127, where black passes through the transform
  untouched and stays 128 when flattened. The colours are multiplied by black alone, and to
  multiply one by 127 it would have to be moved to black's place in the frame header, which
  libjpeg-turbo refuses: `SKCodec.Create` answers null for a copy with cyan and black swapped
  there.
- **`/ColorTransform` in `/DecodeParms` is not applied, and is reported only where it says
  otherwise than the JPEG's markers (#495).** ISO 32000-1 Table 13 has an Adobe marker decide over
  it, and has it ignored for one component, so neither is reported now. Of three components with
  no marker, a value other than what libjpeg-turbo infers is still reported. Of four with no
  marker, the standard has a value of 1 take the samples out of YCCK, and that is the one case
  where applying it would change a page. It is deliberately not applied: only pdf.js applies it.
  Ghostscript 10.08's PDF interpreter reads the entry and never uses it, MuPDF only ever turns a
  transform off, and PDFium passes it to libjpeg for three components alone; Ghostscript, PDFium
  and MuPDF were each measured to draw such a page the same with the value 1, 0 and none, and
  Ghostscript and PDFium to draw it differently once the file has a YCCK marker. Applying it
  would make the page differ from every renderer this library is measured against and from
  Chrome's. Acrobat could not be run.
- **`JpegInkDecoder` reads the samples themselves, and is opt-in (#495).** `PageRenderOptions`
  and `PageRendering.Render` take a `PageJpegInkDecoder`, a seam like the JPX one.
  `PdfPinata.Rendering.ImagePastel` supplies `JpegInkDecoder`, over ImagePastel's
  `JpegRawDecoder`, which arrived in 3.1.0, so that package's range starts there. It is asked
  before the device, and only where `NeedsStoredSamples` says the device would be asked. Where it
  answers null the device is asked. Where it throws, that is reported as `UnsupportedImage` and
  the device is asked. An Adobe transform of 1 on four components is such a file: libjpeg-turbo
  takes it for YCCK and `JpegRawDecoder` refuses it.

  3.1.0 was measured against Ghostscript's `/DCTDecode` filter on files of 256 by 256, a smooth
  picture and one of noise, none subsampled:

  | samples from | equal to Ghostscript's | furthest | mean |
  |---|---|---|---|
  | the two flattened copies, not YCCK | 51.0 and 51.7% | 1 | 0.490 and 0.483 |
  | `JpegInkDecoder`, not YCCK | 97.9 and 98.0% | 1 | 0.021 and 0.020 |
  | the two flattened copies, YCCK | 50.7 and 51.5% | 2 | 0.493 and 0.485 |
  | `JpegInkDecoder`, YCCK | 96.5 and 97.2% | 3 | 0.041 and 0.030 |

  It is not always equal, because its inverse DCT is in floating point. On the 16 by 16 test
  files every sample of the four that are not YCCK is equal.
- **A subsampled file is smoothed, and Ghostscript does not smooth it.** libjpeg-turbo, which the
  device decodes with, interpolates a component stored at half size, and Ghostscript's filter
  repeats its samples. `JpegInkDecoder` sets `SmoothUpsampling`, so that asking for exact inks
  does not also change how these JPEGs look beside the page's others. The cost is distance from
  Ghostscript: on a YCCK file with its chroma halved both ways, 39.0% of the smooth picture's
  samples and 26.8% of the noise's are equal with smoothing, and 97.2 and 96.4% without it. With
  smoothing it is at most 4 levels from the device's reading, and without it up to 93.
- **A baseline file cut short is not an error to `JpegRawDecoder`**, so there is no report and the
  device is not asked. The samples that are missing come out as 128, where the device answered 0
  for the file tried, and the device reports nothing either.
- **An `APP14` segment of another vendor after the Adobe one hides the Adobe one** from
  `JpegRawDecoder` 3.1.0, so a YCCK file with both is read as CMYK and nothing is reported.
  libjpeg keeps the Adobe one. It is PinataLabs/ImagePastel#561, and no real file with both has
  been seen.

What `CmykJpegFidelityTests` measured, at 72 DPI, a sample to a pixel, against Ghostscript with
FOGRA39. The picture is the DeviceCMYK image's above, stored four ways: with an Adobe marker and
no transform, in YCCK, with no marker, and inverted in YCCK as Photoshop writes it. No pixel was
over the threshold in the right-hand column of numbers.

| page | from the device's RGB, as it was | from the stored samples |
|---|---|---|
| each file with the `/Decode` its inks ask for, default profile | 106.3, 106.2, 19.6, 19.6 | 0.514, 0.480, 0.514, 0.490 |
| each file with the other `/Decode`, default profile | 16.9, 16.9, 103.7, 104.4 | 0.402, 0.395, 0.402, 0.391 |
| a `/Decode` that is neither | 82.9 | 0.335 |
| a colour key | 49.7 | 0.345 |
| an ICCBased space of four components | 106.3 | 0.514 |
| a DeviceN space of four colorants | 136.6, not drawn | 0.483 |
| a table for each component, no marker and YCCK, baseline and progressive alike, default profile | 112.1 not drawn, 128.9 | 0.363, 0.309 |
| no marker, `/ColorTransform 1`, default profile | 0.514 | 0.514 |
| seven of the first eight with no colour management | 16.9 to 106.3 | 16.7 to 19.6 |

With `JpegInkDecoder` the first row's four files measure 0.135, 0.148, 0.135 and 0.150, and the
four with a table for each component 0.108 and 0.082. A colour key of `[238 255 0 255 0 255 0 255]`
on the file with no marker, whose fifteenth column stores a cyan of exactly 238, measures 11.579
from the device's reading, which has 237 there and paints the column, and 0.113 with the decoder.

The last row's three files whose `/Decode` the markers ask for are drawn from the device's RGB
again, and measure 16.908, 19.576 and 19.611, as they did before #482.

The 106 and the 104 are pictures drawn in their inverse inks, which were reported. The 0.4 to 0.5
that is left is the one level a sample is read to and the level or so by which Ghostscript's
decoder and libjpeg-turbo differ, against 0.115 for the same samples with no JPEG in the way.

Where the inks are needed it costs a second decode and the conversion every CMYK image costs.
A JPEG of twelve million samples, with an Adobe marker, drawn with no colour management, measured
169 ms with the `/Decode` its marker asks for, from the device's RGB, and 585 ms with none, from
its stored samples (median of 9 runs each, alternated, Release, one machine under load). The
device's one decode is 119 ms of the first and its two are 246 ms of the second; the rest of the
second is the per-sample conversion. Through FOGRA39 an earlier run measured about 3.9 seconds,
nearly all of it the conversion "What it costs" below puts a number to.

### What it costs

It is opt-in because it is not free. The engine converts about 200 ns a colour for FOGRA39 and
about 140 ns for Adobe RGB, in runs of 4096, and takes 20 to 30 ms to make a converter, the first
in a process the most. Converted exactly, a CMYK image of twelve million samples is about 2.4
seconds of that, some 90% of what the page took to render.

**An image of more samples than a lattice has points is answered from one.** `ColorLattice`
samples the conversion once on an even grid, 33 points a side for three components and 21 for
four, and answers between the points by tetrahedral interpolation, of four components between two
tetrahedral interpolations at the black levels either side. It is in the core, beside
`ColorConversion`, and samples whatever `PageColorConverter` it is handed, so a caller's own
colour management gets it too. Fills, palettes, shadings, images of one component (whose 256
colours are one run) and images of fewer samples are converted exactly.

- **It is interpolated in linear light.** Interpolating the sRGB the converter answers put errors
  of up to 24 levels of 255 into dark and out-of-gamut colours, because sRGB's curve bends hardest
  near black and a colour outside sRGB is answered on its straight foot continued below zero.
  Decoding each point to linear light first, by that same curve continued, brought FOGRA39 at 17
  points a side to 4 levels at most.
- **Black is the dimension taken in a straight line.** Each of the four was tried; black was the
  closest, then cyan.
- **21 points a side for CMYK, where Little CMS samples 17.** The grid was chosen by what
  Ghostscript makes of it. The DeviceCMYK image of `ColorManagedFidelityTests`, blown up past the
  lattice's points, measured 0.198 from Ghostscript through 17 points a side, 0.145 through 21 and
  0.134 through 25, where the same colours converted exactly measure 0.115. 21 is the smallest
  within 0.05 of exact, at half the memory of 25.
- **Against the converter itself**, over 512 by 512 colours picked at random, the lattice is at
  most 3 levels of 255 from it and 0.133 on average for FOGRA39, and at most 2 and 0.078 for Adobe
  RGB. `IccColorManagementTests` pins both. Neither reaches 1 level at most: halving the error of
  CMYK took 25 points a side, and it fell slowly with more. FOGRA39's own table is 9 points a
  side behind curves, and its creases falling between this grid's points is the likely reason,
  though that was not measured.
- **It is built where it pays.** Sampling FOGRA39's 194,481 points costs about 53 ms and keeps
  2.3 MB; Adobe RGB's 35,937 cost about 23 ms and keep 0.4 MB. Converting as many colours exactly
  costs about the same, so an image of more samples than the lattice has points is where it is
  built. It is kept with the conversion, so every later image of that profile and intent in the
  document uses it, and a document's lattices keep 16 MB at most, some seven of CMYK; an image
  past that is converted exactly.
- **A converter that throws while it is sampled** leaves the image coloured the other way whole,
  as one that throws on an image's run does.

Measured with a Release build on a 32-thread Windows machine that was busy with other work, the
two builds run alternately, five times each, the median given and the range after it. The page
is one image drawn on 400 by 300 points, rendered at 72 DPI, its samples a gradient with noise.

| page | before | after |
|---|---|---|
| 12 MP DeviceCMYK, first render in a process | 3,661 ms (3,567 to 3,693) | 1,471 ms (1,425 to 1,487) |
| the same, rendered again | 3,413 ms (3,386 to 3,708) | 1,028 ms (972 to 1,064) |
| 12 MP ICCBased Adobe RGB, rendered again | 2,346 ms (2,180 to 2,648) | 858 ms (805 to 941) |
| 1 MP DeviceCMYK, rendered again | 294 ms (286 to 322) | 163 ms (147 to 179) |
| 12 MP DeviceCMYK with no colour management | about 480 ms | about 480 ms |

What is left is work for each sample, on one thread: in a profile of the 12 MP page, 45% is the
interpolation and about a third is reading the samples and decoding them through `/Decode`, which
now goes through a table of each component's 256 values. Neither is threaded; a render draws a page
on the thread that called it.

### The output profile (#496)

`PageColorManagement.OutputProfile` names the RGB profile every converter answers in, and so what
the numbers a device paints mean. Null, which is what the base class answers, is sRGB, and then
nothing in this item changes: no profile is read for it and no converter is made.
`new IccColorManagement(defaultCmykProfile, outputProfile)` takes one, and
`IccColorManagement.DisplayP3` and `IccColorManagement.AdobeRgb` are two that ImagePastel writes.

- **It is a property of the colour management and not an option of a render.** The engine's
  destination and the Skia tag are then read from one object and cannot disagree, and the
  document's `RenderColorCache` is already made again for another colour management, so no
  converter or lattice of one output is used for another. An option beside the colour management
  would have needed a new argument on `CreateConverter`, and would have allowed an output with no
  engine to convert into it.
- **sRGB becomes a source like any other.** The core works colour out in sRGB itself in five
  places: DeviceRGB and DeviceGray with no profile behind them, DeviceCMYK by complement and
  multiply, CalGray, CalRGB and Lab, and the device space a JPX image's enumerated colour names.
  With an output profile, each but CalGray, CalRGB and Lab is converted from sRGB through the colour
  management's converter of the core's own `sRGB-v2-micro.icc`, so no number reaches the device as
  sRGB. Those three go by XYZ, as "CalGray, CalRGB and Lab in a wider output" says. DeviceRGB is a
  `ManagedColorSpace` over that profile, so an image in it is converted in runs and through the
  lattice, under the intent in force as any profile is. The others are an `SrgbChainColorSpace`:
  the space's sRGB, then the converter, always under the relative colorimetric intent, so that a
  shading or an image in one is not kept once for each intent. This is what Ghostscript does given
  `-sOutputICCProfile`: its DeviceRGB is sRGB and its DeviceCMYK the default CMYK profile, each
  converted into the output.
- **What converts to itself is still not converted.** The test the fast path above makes is made
  against the output: an ICCBased space or an output intent whose profile is the output's is drawn
  as the plain device space. An output profile that is sRGB itself is found to be so the same way,
  once for a document, and after that one converter costs what naming none does.
- **A profile that is not RGB is refused** with `ArgumentException` from the render, because a page
  is drawn in RGB. It is a mistake in what the caller passed, not in the file.
- **The Skia bitmap is tagged and drawn untagged.** `ToSKBitmap` and `ToImage` make the bitmap in
  `SKColorSpace.CreateIcc` of the profile, and draw the page through a surface over the same pixels
  with no colour space. Drawn onto the tagged bitmap, Skia would take every `SKColor`, image and
  vertex colour for sRGB and convert it again: it draws sRGB red onto a Display P3 bitmap as
  (234, 51, 35), which is exactly what Ghostscript makes of it. `SkiaPageDevice` is unchanged.
  Skia's PNG and JPEG encoders write the profile into the file. `Background`, an `SKColor` and so
  sRGB, is converted into the output by Skia before it is painted. A profile Skia cannot describe,
  one of tables rather than curves and a matrix, is refused with `ArgumentException` when a bitmap
  is asked for.
- **`Render(canvas)` and `ToSKPicture` paint the output's numbers and tag nothing.** On a canvas
  with no colour space they are what lands. A canvas with one takes them for sRGB and converts them
  again. Tagging each paint instead would have rewritten every colour of the device, and a mesh's
  vertex colours carry no colour space, so a shading would still have been converted twice.

What `OutputSpaceFidelityTests` measured, at 72 DPI, against Ghostscript 10.08 given the same
profile as `-sOutputICCProfile` and FOGRA39 as `-sDefaultCMYKProfile`. No pixel was over the
threshold in any of them.

| page | into Display P3 | into Adobe RGB |
|---|---|---|
| twelve DeviceRGB fills | 0.028 | 0.056 |
| twelve DeviceGray fills | 0.194 | |
| twelve DeviceCMYK fills, default profile | 0.028 | 0.056 |
| twelve Lab fills inside sRGB | 0.000 | |
| six Lab fills inside the output and outside sRGB | 0.000 | 0.000 |
| six CalRGB fills of Display P3's primaries, outside sRGB | 0.722 | |
| a CIELab JPX image, much of it outside sRGB | 0.001 | |
| an ICCBased Adobe RGB image | 0.027 | |
| the same in 208 by 208 samples, through the lattice | 0.081 | |
| a DeviceRGB image of 208 by 208 samples, through the lattice | 0.052 | |
| a DeviceCMYK image of 448 by 448 samples, through the lattice | 0.113 | 0.126 |

Drawn into one space and compared with Ghostscript's drawing into the other, the DeviceRGB fills
measured 19.9 (Display P3 against sRGB), 20.0 (sRGB against Display P3) and 9.4 (Adobe RGB against
Display P3), and the DeviceCMYK fills 6.6 (Display P3 against sRGB).

**The lattice of an output that is not sRGB differs in two ways (#512).** It was made linear by
sRGB's curve whatever the output, and FOGRA39 into Adobe RGB was up to 18 levels of 255 from the
converter. The cause was measured in a copy of the lattice, over 512 by 512 colours picked at random:

| FOGRA39 into Adobe RGB | most | mean |
|---|---|---|
| made linear by sRGB's curve, as it was | 18 | 0.155 |
| interpolated in the output's own encoding | 15 | 0.163 |
| made linear by the output's curve | 22 | 0.185 |
| the output's curve, from a converter that answers below 0 | 6 | 0.125 |
| sRGB's curve, the colours beside a held channel converted exactly | 3 | 0.106 |
| the output's curve, the same colours converted exactly | 2 | 0.109 |

- **The converter's clip was the error, and neither curve removes it.** Every colour more than 3
  levels out was in a tetrahedron with a channel at 0 at one corner and above it at another, 5.8% of
  the colours. Elsewhere the most was 3 by sRGB's curve and 2 by the output's.
- **ImagePastel's 0 is a clip and not a bug.** The inverse of a pure gamma has no value below 0, and
  Little CMS answers 0 there too (`DefaultEvalParametricFn`, case -1, in `cmsgamma.c`). A curve that
  is a table is held at 1 as well as at 0. sRGB's and Display P3's have a straight foot, which goes
  on below 0, so the converter does too.
- **A colour beside a held channel is converted exactly.** The lattice marks each cube of the grid
  in which a channel is held at some corners and not at others. It takes a channel to be held at 0
  where a point answers exactly 0 and no point answers less, and at 1 likewise. A true 0, such as
  black's, cannot be told from a held one, and costs time and not accuracy. A colour that is a point
  of the grid is not converted again.
- **The output's curves are measured.** `OutputCurves` converts 4,097 greys of sRGB through the
  converter every output already needs, and reads each channel's curve off the answers. Nothing
  parses the profile, `PageColorManagement` gains nothing, and a caller's own engine gets it too.
  Where the answers do not rise all the way, as for a printer's RGB profile of tables, sRGB's
  curve is used. One such profile, for an Epson photo paper, stayed 14 out.

Against the converter, before and after, most and mean:

| image | into Display P3 | into Adobe RGB | P3's primaries, gamma 1.8 | P3's primaries, linear | tabled curves |
|---|---|---|---|---|---|
| DeviceCMYK, FOGRA39 | 2, 0.129 → 2, 0.131 | 18, 0.155 → 2, 0.110 | 13, 0.150 → 1, 0.097 | 2, 0.121 → 1, 0.058 | 22, 0.174 → 2, 0.116 |
| DeviceRGB | 1, 0.059 → 1, 0.059 | 5, 0.085 → 1, 0.060 | 2, 0.072 → 1, 0.055 | 1, 0.119 → 1, 0.046 | 0 → 0 |
| ICCBased Adobe RGB | 1, 0.066 → 1, 0.066 | 0 → 0 | 13, 0.092 → 1, 0.055 | 1, 0.121 → 1, 0.042 | 26, 0.154 → 1, 0.070 |
| ICCBased Display P3 | 0 → 0 | 15, 0.104 → 1, 0.052 | 2, 0.125 → 1, 0.050 | 1, 0.113 → 1, 0.029 | 20, 0.133 → 1, 0.043 |
| ICCBased gray | 0 → 0 | 0 → 0 | 0 → 0 | 0 → 0 | 0 → 0 |

The tabled output is sRGB's own profile with its red and green primaries changed over. Gray goes
through no lattice. `IccColorManagementTests` pins these bounds. Into sRGB, where no output is named
or the one named has sRGB's parametric curve, every one of those images is byte for byte what it was.

**A named sRGB whose curves are tables is held as any other table is (#603).** #512 left it out, with
every other output that is sRGB, so the core's own `sRGB-v2-micro.icc` and HP's `sRGB Color Space
Profile.icm` were still up to 26 levels out. Two ways to take it in were measured over the same
colours. The numbers are the most out, for DeviceCMYK, ICCBased Adobe RGB and ICCBased Display P3:

| output named | before | A: the output's measured curves | B: sRGB's curve, colours beside a held channel exact |
|---|---|---|---|
| none | 3, 2, 1 | the same pixels | the same pixels |
| sRGB, parametric | 3, 1, 2 | 3, 1, 2, but not the same pixels | the same pixels |
| `sRGB-v2-micro.icc`, and HP's | 22, 26, 20 | 2, 1, 1 | 2, 1, 1 |

B was chosen: it is as near, and of the images measured it changes only those into the outputs that
were wrong. A converter into the parametric curve answers below 0 for a colour outside sRGB, so it
holds no channel there. The exception is a source whose colours never go below 0 in sRGB, as a
narrower RGB's do not: its black is taken for a held channel, as it is into any named output, and
the colours beside black are converted exactly.
`RenderColorCache.OutputCurves` answers `OutputCurves.OfSrgb` for a named sRGB, and null only where no
output is named, where the lattice looks for no held channels.

Against Ghostscript the CMYK image into Adobe RGB went from 0.096 to 0.126. Converted exactly, with
no lattice, it measures 0.105, so the 0.096 was not nearer the truth. That image holds 256
colours, and says little of a lattice's worst.

A document's lattices still keep 16 MB at most. The marked cubes take a lattice of CMYK from 2.3 MB
to 2.5 MB at most, so that is six of CMYK and not seven where an output is named.

What it costs into Adobe RGB, in milliseconds: a Release build, the two versions run in turn five times, each the
second render of a page of one 12 MP image at 72 DPI, the median given and the range after it, on
the same busy machine. In the dark and the light
images every sample is within 12 levels of black or of white. Nearly all of them are converted
exactly where black, or white, answers what a held channel does. Those are the worst found.

| 12 MP image, into Adobe RGB unless it says | before | after |
|---|---|---|
| DeviceCMYK, a gradient | 1,026 (947 to 1,294) | 1,542 (1,344 to 1,627) |
| DeviceRGB, a gradient | 892 (822 to 1,026) | 1,324 (1,244 to 1,611) |
| DeviceCMYK, all dark | 1,107 (1,088 to 1,145) | 4,254 (3,569 to 4,804) |
| DeviceRGB, all dark | 953 (943 to 1,020) | 2,050 (1,840 to 2,331) |
| DeviceCMYK, all light | 1,043 (1,003 to 1,078) | 1,475 (1,388 to 1,837) |
| DeviceCMYK, all light, into tabled curves | 1,054 (1,008 to 1,107) | 3,657 (3,516 to 4,024) |
| DeviceRGB, all light, into tabled curves | 896 (828 to 1,176) | 2,254 (2,109 to 2,261) |
| DeviceCMYK into sRGB, a gradient | 1,064 (942 to 1,216) | 1,021 (966 to 1,034) |

What #603 costs, measured the same way but with the two versions run in turn four times:

| 12 MP image | into `sRGB-v2-micro.icc`, before | after | no output named, before | after |
|---|---|---|---|---|
| DeviceCMYK, a gradient | 910 (887 to 993) | 1,378 (1,301 to 1,981) | 1,139 (927 to 2,079) | 1,259 (876 to 1,734) |
| DeviceCMYK, all dark | 855 (843 to 1,011) | 2,926 (2,677 to 3,142) | 858 (829 to 882) | 879 (765 to 1,174) |
| DeviceCMYK, all light | 987 (878 to 1,041) | 3,015 (2,843 to 3,538) | 936 (865 to 1,044) | 953 (857 to 1,097) |
| ICCBased Display P3, a gradient | 804 (683 to 870) | 1,070 (1,045 to 1,161) | 804 (741 to 1,050) | 767 (736 to 913) |
| ICCBased Display P3, all dark | 829 (802 to 1,060) | 1,817 (1,769 to 1,825) | 865 (807 to 1,001) | 815 (810 to 853) |
| ICCBased Display P3, all light | 750 (722 to 922) | 2,119 (2,032 to 2,260) | 871 (777 to 1,166) | 782 (765 to 839) |

With no output named the pixels are the same and the differences are the machine's.

What an output profile cost before that, measured with a Release build on a 32-thread Windows machine busy with other work,
the three ways run in turn five times, each the median of five renders after a first, the median of
the five given and the range after it. The page is one image drawn on 400 by 300 points at 72 DPI,
its samples a gradient with noise, or 20,000 small fills of random DeviceRGB colours.

| page | no colour management | `IccColorManagement.Default` (sRGB) | into Display P3 |
|---|---|---|---|
| 12 MP DeviceRGB image | 332 ms (328 to 351) | 344 ms (324 to 386) | 844 ms (794 to 1,022) |
| 12 MP DeviceCMYK image | 485 ms (425 to 553) | 1,055 ms (990 to 1,165) | 1,051 ms (1,031 to 1,400) |
| 20,000 DeviceRGB fills | 168 ms (149 to 225) | 191 ms (151 to 217) | 189 ms (177 to 219) |

A DeviceRGB image into Display P3 costs what a CMYK image costs into sRGB, and for the same
reason: every sample goes through the lattice. A CMYK image costs the same into either, because it
goes through a lattice either way. The fills measured no difference.

### CalGray, CalRGB and Lab in a wider output (#505)

Page rendering works these out as XYZ under D50, and used to turn that into sRGB, hold each channel
to 0..1 and convert the sRGB into the output. A Lab colour inside Display P3 or Adobe RGB and
outside sRGB was clipped on the way: Display P3's own green, given as Lab, came out as
(117, 251, 76).

- **The XYZ is converted, by the same engine.** A converter takes the colours of a Gray, an RGB or a
  CMYK profile, each component from 0 to 1, so the XYZ is handed over in `WideRgb`: a linear RGB
  space and a matrix profile of it, which the core writes. `PageColorManagement` gains no member.
  The engine alone knows what the output holds, and `CieToOutputColorSpace` holds each channel to it.
- **The primaries are wider than X, Y and Z.** With X, Y and Z themselves, scaled, a colour whose Z
  is below 0 is lost, and the red primary of Display P3 is one, at -0.00105. It would have had 4
  levels of blue. A component is (u + S) / 16 instead, where u is a share of the white's X, Y or Z
  and S the sum of the three shares.
- **There is room above white.** Lab (100, 0, -128) has 4.4 times the white's Z. Held at a smaller
  number it would have been given red it does not have, because a colour outside the output still
  says what its other channels are. ImagePastel multiplies the two matrices together and clips
  nothing between them, so none of this is lost in the profile connection space.
- **What it does not hold is no colour.** Lab with an L\* below 35 and an a\* or b\* near the end of
  its range has an X or a Z further below 0 than that. Lab (0, -100, 0) is drawn black, where
  Ghostscript draws it (0, 40, 0) into Display P3. No colour that an output of real primaries holds
  is among them. Sending these by way of sRGB would be nearer on average, and would put a step of
  some 16 levels where they begin, across a shading or an image that reaches them.
- **The white point is adapted as it was**: CalGray's and CalRGB's to D50 by Bradford, and Lab's is
  not read.
- **An engine with no conversion of that profile draws as before**, by way of sRGB, and nothing is
  reported, because an engine that converts only the profiles it knows met no such profile until
  now.
- **An image in one of these spaces does not go through the lattice**, and did not before. Each
  sample is converted exactly, so what #512 fixed cannot happen to it. A page of a 4 MP Lab image and
  2,500 fills into Display P3 took 1,380 ms before and 1,064 ms after, and one of CalRGB 1,318 ms and
  1,154 ms: the medians of three runs taken in turn, each the median of three renders after a first,
  of a Release build on a busy machine.
- **Into sRGB nothing changes.** Nine pages of 2,500 fills and an image each, in Lab, CalRGB, CalGray,
  a Separation over Lab and the device spaces, are byte for byte what they were with no colour
  management, with one that names no output and with one that names sRGB. Into the two wider outputs
  every colour that is inside sRGB is within one level of what it was.

`CieColourOutsideSrgbTests` works each expected colour out from the CIE's formula and the published
primaries and curves of Display P3 and Adobe RGB, and holds fills, spot colours, shadings and images
to one level of it, a shading to three. Ghostscript agrees to 0.000 for Lab. It draws a CalRGB colour
a little off that arithmetic, at most 21 levels in the twelve measured: that much red in Display
P3's green.

### A soft proof (#506)

`new IccColorManagement(defaultCmykProfile, outputProfile, proofProfile)` draws a page as a press
would print it, shown on a display: each colour is converted to `proofProfile`, a CMYK profile, and
from there to the output.

- **The colour's own intent governs the first step, and relative colorimetric the second.** So paper
  is white, and black point compensation applies to both steps where it is on. Off, the press's black
  is the dark grey that it prints. Ghostscript's `-sProofProfile` divides the intents the same way.
- **That holds for DeviceGray, CalGray, CalRGB and Lab too, in a proof alone.** With no press they
  are converted under relative colorimetric whatever `ri` says, as above, because an output of curves
  and a matrix draws the same under each intent. A press has a table for each. Kept to relative
  colorimetric, twelve grays under `/AbsoluteColorimetric ri` were 7.167 from Ghostscript's proof, and
  twelve Lab fills 6.583. `IsIntentSensitive` answers true for them where there is a press.
- **Every number is held between the steps** to no ink and full ink. CalGray, CalRGB and Lab arrive in
  `WideRgb`, far outside any press, and the press's own table brings them in.
- **A colour already in the press's profile is not separated again.** It is told by its bytes, whether
  an output intent, an ICCBased space or the default CMYK profile named it. It is shown the same
  under every intent, because the inks are the same.
- **With no output named, a proof names sRGB as its output.** The core paints DeviceRGB unconverted
  where no output is named, and it would not have been proofed. `IsOutputSpace` then asks the
  converter, which no longer answers sRGB's colours as themselves, so DeviceRGB is converted. The
  bitmap is tagged sRGB.
- **A press that cannot be converted to under every intent, and from, is refused** with
  `ArgumentException` when the object is made.
  The core reports a profile that has no converter against the source and draws the colour as it is,
  which would be a page with no proof.

**The core gained one member, `PageColorManagement.Unproofed`**: the colour management that converts
into the same output without the press. It answers itself unless it is overridden, and two things the
converters alone could not get right need it.

- **A soft mask's group is no colour that is printed.** The press's black is not 0 on the display, so
  what a luminosity mask hid showed through it: blue under a mask that is black everywhere tinted
  white paper to (235, 236, 244) with no black point compensation, and to (253, 253, 254) with it. Of
  the 19 press profiles measured, one for newsprint has a black of 25 levels with it. The group and
  its `/BC` are now converted by `Unproofed`, and what a render keeps of converted colour, images,
  shadings, tilings and default spaces, is kept apart for the two. So are the lattices, 16 MB at most
  for the page and as much again for its masks.
- **The press's greys are not the output's curves.** `OutputCurves` converts greys of sRGB, which a
  proof turns into the press's. Where they rose from end to end, the lattice was made linear by them.
  A CMYK image in the press's own profile was then 19 levels out through FOGRA39, and 36 through
  another profile, FOGRA28. It is 3 with no proof. The curves are now measured through `Unproofed`.

What `OutputSpaceFidelityTests` measured, at 72 DPI, against Ghostscript 10.08 given FOGRA39 as
`-sProofProfile` and the display as `-sOutputICCProfile`. No pixel was over the threshold.

| page | on sRGB | on Display P3 | on Adobe RGB |
|---|---|---|---|
| twelve DeviceRGB fills | 0.028 | 0.000 | 0.028 |
| twelve DeviceGray fills | 0.028 | 0.000 | 0.028 |
| twelve DeviceCMYK fills in another profile | 0.028 | 0.000 | 0.000 |
| twelve DeviceCMYK fills in the press's own | 0.306 | 0.278 | 0.333 |
| twelve Lab fills outside sRGB | 0.000 | 0.000 | 0.000 |
| six CalRGB fills outside sRGB | 0.361 | 0.278 | 0.306 |
| an ICCBased Adobe RGB page, absolute colorimetric | 0.167 | | |
| the same, perceptual or saturation | 0.000 | | |
| DeviceGray fills, absolute colorimetric | 0.167 | | |
| the same, perceptual or saturation | 0.028 | | |
| Lab fills inside sRGB, under each of the three | 0.083 | | |
| a DeviceRGB image, through the lattice | 0.115 | 0.085 | 0.079 |
| an ICCBased Adobe RGB image, through the lattice | 0.145 | 0.095 | 0.083 |
| a DeviceCMYK image in another profile, through the lattice | 0.182 | 0.132 | 0.141 |
| two CMYK JPEGs in another profile | 0.518, 0.458 | | |

The DeviceRGB fills drawn with no proof are 30.75 from Ghostscript's proof. Ghostscript 10.02.1, which
CI has, gave the same numbers for every page but the Lab fills: 0.861, 0.472 and 0.250 outside sRGB, and
0.278 inside it. "Another
profile" is FOGRA39 with its name changed in its description.

Ghostscript differs in three ways, and was not followed.

- Given the press's own profile, it separates the first colour of a page twice and no other. The
  0.306 is that one fill, and it moves when the fills are given in the opposite order.
- It draws a colour in the press's own profile under the absolute colorimetric intent on the tint of
  the paper, 8 to 10 levels from this. Given the same press in another file it agrees with this.
- It does not proof a page that has transparency. 10.08 drew a blue under a soft mask as the display's
  own blue.

**A proofed image in the press's profile is as near its converter as one with no proof. An image that
is separated here is as near on average and farther at worst.** Interpolation cannot follow the edge
of what the press prints, and the lattice does not know where it is. Against the converter, over
512 by 512 colours picked at random, most and mean:

| image | on sRGB, no proof | on sRGB, proof | on Adobe RGB, no proof | on Adobe RGB, proof |
|---|---|---|---|---|
| DeviceCMYK, the press's profile | 3, 0.133 | 3, 0.133 | 2, 0.110 | 2, 0.110 |
| DeviceCMYK, another profile | 3, 0.133 | 10, 0.234 | 2, 0.110 | 10, 0.200 |
| DeviceRGB | 0 | 15, 0.141 | 1, 0.060 | 9, 0.112 |
| ICCBased Adobe RGB | 2, 0.078 | 15, 0.143 | 0 | 18, 0.130 |
| ICCBased Display P3 | 1, 0.056 | 19, 0.144 | 1, 0.052 | 9, 0.122 |

At most 0.07% of the channels of the RGB images are more than 3 levels out, and 0.17% of the CMYK
image in another profile. Fills, shadings and images of fewer samples than the lattice has points are
converted exactly.

What it costs, for one 12 MP image drawn on 400 by 300 points at 72 DPI: a Release build on a busy
machine, the median of nine renders and the range.

| image | sRGB, no proof | sRGB, proof | Display P3, no proof | Display P3, proof |
|---|---|---|---|---|
| DeviceRGB | 280 ms (252 to 330) | 844 ms (826 to 890) | 1,118 ms (1,097 to 1,160) | 956 ms (942 to 967) |
| DeviceCMYK, the press's profile | 1,129 ms (1,088 to 1,416) | 1,107 ms (1,081 to 1,135) | 1,244 ms (1,192 to 1,698) | 1,601 ms (1,263 to 2,422) |

A proof on sRGB costs a DeviceRGB image what an output that is not sRGB costs it. Making the colour
management took some 7 ms, because it reads the press's profile to refuse one it cannot use.

**What is printed of a gray group is its grays** (#622). The colours painted into a group or a page
that is composed in gray are converted by `Unproofed`, and the gray that each becomes is what goes
through the press. Proofed first and turned to gray after, pure green came out at 161 where the press
prints its gray at 220, and pure red at 118 and not 130. A colour set before a gray group and used in
it is selected again as the group begins, and so is the black that a page starts in. Ghostscript is no
reference here, because it does not proof such a page.

The gray goes through the press under the rendering intent in force where the group is painted, and a
page's own group under the default one, whatever `ri` its content sets (ISO 32000-1 11.7.5.3).
`PageGroup.Intent` carries it to the device. Of gray groups one inside another, the outermost one's
counts.

The device proofs the grays, and `PageDevice.ProofsGrays` says whether it can. A device that answers
false, as the base class does, is handed colours that are proofed already, and makes those gray. So a
proof is less exact there and is never missing. `SkiaPageDevice` answers false where it was not told of
the colour management, or where that does not convert its own `OutputProfile`.

The cell of an uncoloured pattern, and a Type 3 glyph that is a shape, paint in one colour whatever
they set, and a gray group in either is composed from that colour unproofed too (#631). A cell is
given its colour converted both ways, as a `LockedColor`, and is kept under both, because colours
that a press prints alike may have different grays. A glyph's is the text's fill colour, which the
state holds the selection of, so it is selected again, under the intent the glyph was begun under.
The group in a cell goes through the press under the cell's own intent, which is the default one
unless the cell sets another. A cell is recorded from the initial state, and takes nothing from the
state in force where it is painted (ISO 32000-1 8.7.3.1).

### What was left out

- **The inks of a CMYK JPEG from a device that answers RGB alone.** `SkiaPageDevice` answers
  them. A device that does not override `DecodeComponents` draws such a JPEG as it was, and in a
  managed space the render reports `UnsupportedFeature`.
- **A sample of a CMYK JPEG exact to the level, with no `JpegInkDecoder`.** It is within one or
  two, so a colour key whose edge is a sample's own value can fall either side of it. `SKCodec`
  cannot be made to give the colours exactly ("The inks of a CMYK JPEG" says why). With the
  decoder most samples of a file that is not subsampled are exact, and the furthest measured is
  3 levels out, in a YCCK file. A subsampled component is interpolated.
- **`/ColorTransform 1` on a JPEG of four components with no Adobe marker.** It is not applied,
  as Ghostscript, MuPDF and PDFium do not apply it, and is reported.
- **A large image into an output of tables whose greys do not rise all the way**, a printer's RGB
  profile. It is interpolated by sRGB's curve, and measured 14 levels out.
- **An output profile that is not RGB**, and a bitmap of more than 8 bits a channel.
- **Blending as a press blends.** A soft proof converts each colour as it is painted, so a blend
  mode and an alpha mix what the display shows. Two colours multiplied can come out past what the
  press prints.
- **A soft proof on paper that is not white.** The press is shown under the relative colorimetric
  intent, so its paper is the display's white.
- **A soft proof for an RGB printer.** The proof profile is a CMYK one, and any other is refused.
- **A CMYK blending colour space.** A group that asks for DeviceCMYK is still composed in RGB
  and reported with the subject `/CS`, as item 13 says. Colour management changes what colours
  go into the group, not what space they are blended in. A gray group is composed in gray (#494).

## Item 4 — embedded TrueType

**This library parses font programs itself rather than handing the bytes to Skia.**
`SKTypeface.FromData` with `GetGlyphPath` would have been far less code. But on Windows Skia goes
through DirectWrite, which refuses bare CFF and Type 1 and treats a broken subset differently from
FreeType on Linux. The same page would then draw differently on different machines, and the
fidelity tests run on both.

v1 reads `glyf` and `loca` outlines (simple and composite glyphs) in `Fonts.OpenType`, beside
`OpenTypeFontface`, and chooses each glyph by the PDF's rules rather than the font's alone:

- simple fonts: `/Encoding`, including `/Differences`, then the font's (3,1) or (1,0) `cmap`, then
  its `post` names; a nonsymbolic font with no `/Encoding` by its codes, as pdf.js and MuPDF read it;
- symbolic fonts: the (3,0) `cmap`, trying the code and the code plus `0xF000`;
- composite fonts: the CMap, then `/CIDToGIDMap` (`/Identity` or a stream).

Glyphs are positioned by the PDF's `/Widths` or `/W`, never by the font's own advances, because the
PDF's numbers are the ones its producer laid the text out with. A Type 3 font's `/Widths` are in
glyph space and go through its `/FontMatrix`; every other font's are thousandths of text space.

Since item 18 the text extractor reads a font through `RenderFont` as well, so it takes `/Encoding`
into account: `PinataLabs.Typography.Unicode`'s `AdobeGlyphList` turns a glyph name into a
character, and `GlyphNameEncodings` names the codes of WinAnsiEncoding, MacRomanEncoding and
StandardEncoding.

Parsed font programs are cached **per document**, keyed by the `/FontFile2` stream, and held with
everything else read from a font to one budget for the document:
`page-rendering-interpreter.md` has the rule.

### Embedded CFF and Type 1 (item 10)

**The one exception to parsing font programs here.** A CFF or Type 1 program is read by
`PinataLabs.Typography`'s `FontProgram`, which the core has referenced since it began to subset
CFF fonts (#453). It is managed code, so the reason above for not handing bytes to Skia does not
apply: the same page draws the same on every machine. `EmbeddedFontProgramGlyphSource` adapts it,
and keeps the PDF's side: which glyph a code or a CID means, and whether a glyph is stroked. A
`/FontFile3` whose outlines are TrueType is handed on to the TrueType source.
`typography-font-programs.md` has the decision, the mapping rules and what is left.

## Item 11 — Type 3 fonts (#381)

A Type 3 glyph is a content stream of the font's `/CharProcs`, not an outline, so it has no
`PageGlyphSource`. `RenderFont` reads a Type 3 font into `Type3Glyphs`: the `/CharProcs`
dictionary and the `/FontMatrix`. `BuiltInGlyphSources.Select` never sees one. A caller's own
glyph source is still asked first and wins. `DrawGlyph` hands each glyph of such a font to
`ContentInterpreter.DrawType3Glyph`, which runs it as `DrawForm` runs a form:

- **Which glyph.** The code's glyph name comes from `/Encoding` and its `/Differences`, as for any
  simple font. The stream is the `/CharProcs` entry of that name. A code with no such entry is
  reported as `MissingGlyph`, and the text still advances by its width.
- **Where.** The glyph runs under `/FontMatrix` × the type size, horizontal scaling and rise × the
  text matrix × the CTM (ISO 32000-1 9.4.4 and 9.6.5). A matrix that is not six numbers is read as
  a thousandth, which is how `FontWidths` reads the widths, so a glyph is drawn the size it
  advances by. A singular matrix makes the font one that cannot be drawn (`UnsupportedFont`). A
  glyph whose transform is too large for a double is reported as `InvalidValue` and is not drawn.
- **With what resources.** The font's `/Resources`, or those of the stream that shows the text
  where it has none, as ISO 32000-1 9.6.5 allows. That is `ResourceScope.ForForm`.
- **`d0` and `d1`.** A glyph whose first operator is `d1` is a shape painted in one colour. Its
  colour operators are passed over, as in an uncoloured tiling pattern's cell, and its stroke
  colour is made its fill colour. So the whole glyph is the text's fill colour, in every render
  mode, mode 1 included. That is what Ghostscript paints. A glyph that
  begins with `d0`, or with neither, paints in the colours it sets. The bounding box `d1` gives is
  not clipped to. It is a promise made so that a reader can cache the glyph. pdf.js does clip to
  it.
- **Render modes.** Modes 0 to 2 run the glyph as written. The glyph's own operators say whether it
  fills or strokes, which is how pdf.js draws it. Mode 3 runs nothing. **A Type 3 glyph is not
  added to the clip.** It can paint images and shadings as well as paths, and has no outline to
  clip to. So modes 4 to 6 draw what modes 0 to 2 draw, and mode 7 draws nothing. Both report
  `UnsupportedFeature`. The text object then has no glyph outlines to clip to, so it clips
  nothing, as `EndText` already does for a font with no outlines.
- **Hidden content.** A glyph is not run while optional content hides it. Its stream would start
  with nothing hidden, as every stream of its own does.

**What bounds it.** A glyph runs inside the same `FormVisits` as forms. No glyph is entered inside
itself, and glyphs and forms nest at most 32 deep together. So a glyph that shows itself, or draws
a form that shows it, draws once and reports `LimitReached`. A glyph is not counted against the
4,096 forms a page may enter, because a page of text reaches that. The render counts the content
the glyphs run instead: each glyph is charged the length of its decoded stream plus one, before it
runs, against `ContentInterpreter.MaximumGlyphContentBytes` (64 MiB). Bytes rather than operators,
because one `Tj` can carry a million codes and one `BI` an image, and an operator count charges
either as one. That bounds a few bytes of text that show a
long glyph thousands of times, and glyphs that each show the next twice. Past the budget, glyphs
are not drawn and the font is reported as `LimitReached`. A glyph's stream is decoded and parsed
once per render, with the forms' content, against `MaximumContentLength`.

**Per-glyph caching was measured and not added.** A page of 5,000 glyphs drawn at twice the size
took about 35 ms in Release when each glyph was a filled path, and about 200 ms when each was a
16-by-16 inline image mask. Most of that is decoding the inline image and drawing it, for each
glyph. A cache of each glyph as a picture would mostly save that decoding. It is worth adding if a
real document shows the cost, not before.

**Text extraction is unchanged.** An observer never draws, so it never runs a glyph. Text shown
inside a glyph is not read, and the code shown is read once, by its `/ToUnicode` or its glyph name.

## Item 5 — standard 14 fonts

A standard 14 font has no font program, so its outlines come through
`GlobalFontSettings.FontResolver`, just as an `IGlyphOutlineProvider` takes its bytes. The point is
that one seam decides which face a family means. The resolver is read **only when such a font is
drawn**, so a document whose fonts are all embedded renders with no resolver registered. One that
needs it and finds it unset throws the seam's own descriptive `InvalidOperationException`. That is
the one exception page rendering lets through (item 8).

Helvetica, Times and Courier map to the faces with their metrics. The resolver is asked for the
family a platform installs in their place, then for the standard name: Arial, then Helvetica;
Times New Roman, then Times; Courier New, then Courier, each with the bold and italic the font
names. The substitute comes first because `FontResolverBase` answers a family it does not have
with some face of its own unless told to answer null, and Windows installs no Helvetica.
`DefaultAppearanceFont` asks in the same order for a form field's `/DA` font. Symbol and
ZapfDingbats have no free equivalent; the clones are GPL or AGPL. They are therefore asked of the
resolver by name and nothing is bundled. Where the resolver serves no face, their glyphs are
skipped and reported as `MissingGlyph`, with the reason.

What was built is `StandardFontGlyphSource`, the last branch of `BuiltInGlyphSources.Select`:

- **The face is read through `PinataLabs.Typography`'s `FontProgram`**, so a resolver may serve
  TrueType or OpenType CFF outlines. It is kept by the document's `RenderFontCache` under the
  request, one for each of the 14, so every font dictionary drawn in one face shares the face and
  its outlines. A face over `RenderFontCache.ProgramByteLimit`, or one that cannot be read, is
  reported against each glyph as an unserved one is.
- **A glyph is chosen by name.** The code's name comes from `/Differences`, the named base
  encoding, or the standard 14 font's built-in encoding. The glyph is that name in the face's
  `post` table or CFF charset, or else the name's character through the face's Unicode `cmap`.
  For Symbol and ZapfDingbats a symbol `cmap` is also tried by the code, from U+F000 as Windows'
  Symbol maps it.
- **Widths are the font's.** Widths are `/Widths`, or Adobe's, so text is placed as its producer
  laid it out whichever face draws it. A font that is not one of the 14 by name has each glyph
  fitted to its width (#498), as described under "A glyph fitted to its width" below.
- **A bold or italic the resolver says to simulate** is drawn by stroking the glyph in its fill
  colour at the resolver's `XBoldSimulation.StrokeWidth`, or slanting it by sin 20°, as this
  library writes a simulated style (#498).
- **A simple font with no program that is not one of the 14** is drawn in the nearest of
  Helvetica, Times and Courier, chosen by its descriptor's flags as pdf.js and MuPDF choose one: Courier where its descriptor says
  fixed pitch, Times where it says serif, Helvetica otherwise; bold for force bold, a
  `/FontWeight` of 600 or more, or "bold" in its name; italic for the italic flag or "italic" or
  "oblique" in its name. Its widths are its own `/Widths`. A symbolic font is substituted the
  same way, and a glyph the face lacks is a `MissingGlyph`.
- **Left out:** the face is kept by request, not by resolver, so a resolver replaced between
  renders of one document is not asked again.

The tests reach the resolver two ways. `PdfPinata.Test` draws through
`PinnedFontResolver`, which serves Liberation Sans for Arial, Source Code Pro (CFF) for Times New
Roman and Courier New, and nothing for ZapfDingbats. `PdfPinata.Rendering.Skia.Tests` sets no
resolver, which is what its tests of the unset seam need, and compares with Ghostscript through a
second copy of the library loaded beside the first (`WithFontResolver`) whose resolver serves
Liberation Sans as Arial. Ghostscript draws Helvetica in URW Nimbus Sans, so the tolerances are
the difference between two designs, about 3 mean and 0.02 share over the threshold, where a wrong
glyph is about 11 and 0.054. The italics are not compared: the two designs differ by as much as a
wrong glyph does.

Widths come from `/Widths` when the font has them. When it does not, they come from Adobe's Core14
AFM files, which Adobe allows to be redistributed. A generator under `tools/` turns those into a
checked-in C# table. Like `tools/UnicodeTableGenerator`, it is outside `PdfPinata.slnx` and run by
hand.

### A composite font with no font program (#491)

A Type 0 font whose descendant has no `/FontFile2` or `/FontFile3` was reported as
`UnsupportedFont`. It is the same case as a simple font with no program, with two steps before a
face can be asked for a glyph: a code is not a CID, and a CID is not a character.

**Code to CID.** `CompositeEncoding` reads the font's `/Encoding`. `Identity-H` and `Identity-V`
say the code is the CID. A CMap stream is read for its `cidchar` and `cidrange` entries, over
those of the CMap it names by `usecmap` or `/UseCMap` (`CidMap`). Where that is an Identity CMap,
or one there is no data for, which is reported, a code the stream does not map is its own CID. A predefined CMap of ISO 32000-1
Table 118 is known by name (`PredefinedCidMaps`). A code nothing else maps is the CID a
`notdefchar` or `notdefrange` names, and CID 0 where none does. **This applies to every composite font, with a
font program or without**: before it, any CMap but the two Identity ones was reported and its
codes read as CIDs, so an embedded font written with `90ms-RKSJ-H` drew the wrong glyphs at the
wrong widths. A name outside Table 118 is still read that way and reported.

**CID to character.** `/ToUnicode` first, by the code as shown, where it gives one character.
Otherwise the character Adobe gives the CID in the font's ordering, for Adobe-Japan1, Adobe-GB1,
Adobe-CNS1, Adobe-Korea1 and Adobe-KR. A predefined CMap's CIDs are of its own ordering whatever the font's
`/CIDSystemInfo` says. Text extraction reads a code with no `/ToUnicode` the same way, where it
read nothing.

**The data, and why it is in the core.** The files that need this carry none of it. pdf.js keeps
five regression files of unembedded CID fonts (`noembed-*.pdf`): their encodings are
`90ms-RKSJ-H`, `EUC-H`, `H` and `Identity-H` with Adobe-Japan1 twice, not one has a `/ToUnicode`,
and their `/W` is keyed by Adobe-Japan1 CID. `/ToUnicode` and the Unicode-named CMaps alone would
draw none of the five. With the data all five draw. So the core embeds `cid-maps.bin`, 125 KB,
written by `tools/CidMapGenerator` from Adobe's cmap-resources and mapping-resources-pdf, both
BSD 3-Clause (`THIRD-PARTY-NOTICES.md`). It holds the 59 CMaps of Table 118 and the five
orderings. Adobe's files for the same are 3.2 MB, and the CMaps alone, each deflated as it stands, are
311 KB. Three things make it small:

- a CMap is runs of consecutive codes mapped to consecutive CIDs, delta-coded and deflated;
- a `Uni*` CMap is written as what it adds to the inverse of its ordering's characters, each
  character's code to the lowest CID that stands for it;
- a `-V` CMap is written over its `-H` twin, and a near copy such as `GBKp-EUC-H` over the CMap
  it copies.

When it was added, with four orderings, it put 130 KB on each of the package's four assemblies, 8.4% of the net10.0 one, with the code.
Each CMap and ordering is inflated when first asked for and kept for the process. The read is
exact: `PredefinedCidMapsTests` holds every entry to a checksum the generator computes from
Adobe's files, and all 883,304 mappings and 90,599 characters were compared one by one when the
data was written. A `Uni*` CMap also maps a character Adobe's CMap leaves out, where the ordering
has a CID for it.

**The face.** `SubstituteCidGlyphSource` asks the resolver for the family `/BaseFont` names, less
a subset tag and a style after a comma, with its hyphens as spaces and then as written: that is
how `MS-Mincho` finds MS Mincho. The spaced name is asked first because `FontResolverBase`
answers any family, so a second name is asked only of a resolver that answers null. Bold and italic are read as for a simple font. `FontResolverBase`
answers a family it does not have with a face of its own, which has no glyph for the text of a
CJK font. So each character the face lacks is asked of `GlobalFontSettings.FontFallback`, and the
first family it names whose face has the glyph draws it. With no fallback set, or none that has
it, the character is reported as `MissingGlyph` and not drawn. A CID that nothing gives a
character is reported the same way. Faces and outlines are kept by request (`FaceRequest`, one for a family and style in each
document's `RenderFontCache`), so every font drawn in one face shares them, and a glyph's outline is kept under the face it came
from.

**Widths** are `/W` and `/DW` by CID, and in vertical writing `/W2` and `/DW2`, so the text is
placed as its producer laid it out.

**What #498 added.**

- **A glyph fitted to its width.** A glyph of the face that is wider than the width the font
  gives its code is squeezed across to it, and a narrower one is centred in it, never stretched.
  That is what pdf.js (`canvas.js`, `showText`, "remeasure") and PDFium (`charposlist.cpp`) do,
  and it applies to a simple font with no program as well, except one of the 14 by name, whose
  installed faces have its widths, as both viewers assume. MuPDF stretches both ways and never
  fits a CJK substitute; Ghostscript shrinks a whole simple font by one factor taken from its
  lowercase widths, and fits nothing of a CID font. Vertical writing is not fitted, as PDFium
  does not fit it. The fit is a matrix on the glyph (`GlyphFit`), so the outline a device
  caches is still the face's.
- **Simulated bold and italic**, from the `FontResolverInfo` the face was served with, for both
  kinds of font: see item 5's simple fonts.
- **Vertical forms.** In vertical writing a character is drawn in the glyph the face's `vert`
  or `vrt2` substitutes, as PDFium draws it (`cpdf_cidfont.cpp`, `GetVerticalGlyph`). pdf.js and
  MuPDF keep tables of presentation forms instead. `PinataLabs.Typography` runs the face's `GSUB`:
  `VerticalForms` shapes the character alone with the two features on and with them as the
  script plans, and takes the first where the two differ. The face comes from the resolver, so
  Typography#209 is no way in for a file.
- **A `/BaseFont` in a legacy code page** is decoded by the predefined CMap of the ordering's
  code page and the ordering's characters (`LegacyFontNames`): `90ms-RKSJ-H`, `GBK-EUC-H`,
  `ETenms-B5-H` and `KSCms-UHC-H`. The localized names of the families Windows installs for the
  four languages are asked for by their English names, which is how `FontResolverBase` knows
  them; PDFium and pdf.js match the Japanese and Chinese ones by their bytes. No viewer decodes
  the name in general.
- **A default family list per ordering** (`DefaultCjkFamilies`), asked for a character the face
  lacks where `GlobalFontSettings.FontFallback` is null: the families Windows, macOS and Linux
  distributions install for the language, serif ones first for a font whose flags say serif.
  pdf.js and PDFium keep lists like it. Only page rendering reads it, so a null fallback still
  means nothing about coverage is looked at when text is written or measured. Of the list, only
  the families the resolver serves a face of their own for are read (`DistinctFaces`), so
  `FontResolverBase`, which answers every family it lacks with one face, reads that face once.
- **A code `/ToUnicode` gives several characters** is drawn as the one character they compose to
  by normalization form C, as a kana and a separate voiced sound mark do. Otherwise the ordering
  is asked, and where it gives nothing the first character is drawn, as pdf.js and PDFium draw a
  ligature that no font program has.
- **`notdefchar` and `notdefrange`** are read (ISO 32000-1 9.7.6.3): a code no `cidchar` or
  `cidrange` maps is the CID they name, every code of a range to the one CID. Adobe's CMaps name a
  space for the control codes 00 to 1F, CID 231 in `90ms-RKSJ-H`, so such a code advances by a
  space's width and not by CID 0's. The generator writes those codes into `cid-maps.bin` as
  mappings under every other, which grew it by 203 bytes. pdf.js, PDFium and MuPDF ignore the
  entries; Ghostscript, whose CMaps are PostScript, does not.

**Adobe-KR (#516).** The 2018 Korean ordering has its 22,897 characters, for 8.5 KB. Table 118 has
no CMap for it, so a font of it is written with `Identity-H`. It has the default families of
Adobe-Korea1, and a `/BaseFont` in the Korean code page is decoded for it through Adobe-Korea1's
characters, which are the ones `KSCms-UHC-H` maps to. pdf.js, PDFium, MuPDF and Ghostscript carry
no data for it, and no file that uses it without embedding its font is known, so it is tested on
fonts the tests build and compared with no other renderer.

**Left out.**

- The CMaps of Adobe-KR, `UniAKR-UTF16-H` and its siblings. ISO 32000-1 Table 118 does not name
  them, so a file may not either, and one that does is reported and read as `Identity-H`.
- A CID that stands for a sequence of characters is its first. In Adobe-KR 161 CIDs are syllables
  of old Hangul with no character of their own, so each is drawn as its leading consonant.
- An ordering that names no language, such as Adobe-Identity, has no default families.
- Vertical forms and the default families are not compared with Ghostscript, which draws such a
  font in a face of its own build's choosing; `PdfPinata.Test` checks both by the outline drawn.

**Tests.** `PdfPinata.Test/Interpreter/CompositeFontWithoutProgramTests` draws through
`PinnedFontResolver`, whose Liberation Sans has Latin, Greek and Cyrillic and no kanji, so it
shows the CIDs Adobe's orderings give those letters and compares the outlines with Helvetica's.
`TextTests` covers the CMaps through a caller's glyph source, which is asked for CIDs.
`PdfPinata.Rendering.Skia.Tests/CompositeFontWithoutProgramTests` compares with Ghostscript.
What Ghostscript draws such a font in depends on the build: the Windows package carries Droid Sans
Fallback, Ubuntu's draws something else (the first version of this test measured 4.69 against the
one and 9.60 against the other), and with `-sCIDFSubstFont` Ghostscript 10.08 stops reading the
font as a CID font and sets the string's bytes in Helvetica. So Ghostscript is not asked to draw
the font. It draws a page of the same characters in the same places from Liberation Sans embedded
whole, which is the face the test's resolver serves, each glyph placed by a matrix of its own
where the font's width and the fit put it. That holds the rendering to the right characters, in
the resolver's face, at the font's `/W`: 1.16 mean and 0.0068 over the threshold, against 1.5 and
0.009 allowed. Three tests show the tolerance tells a wrong page from a right one. The same text
with every glyph an em apart measures 8.57, one line of two in the wrong letters 5.69, and the
glyphs drawn at the face's own widths and not fitted 10.22.

## Item 6 — images

The core decodes an image XObject or inline image into one neutral sample buffer:

- every filter it already implements;
- `/BitsPerComponent` 1, 2, 4, 8 and 16;
- `/Decode` arrays;
- `/ImageMask` stencils, painted in the current fill colour;
- `/Mask`, as a stencil or a colour-key array, and `/SMask`.

DCT is the one filter decoded outside the core, by `SKCodec` in the Skia package, because the core
carries no imaging dependency. The device decodes it *for* the core, through
`PageDevice.DecodeImage`, and hands the samples back, so the `/Decode` array and the masks are
applied in one place and a device draws only finished samples. A JPEG of four components is asked
of `PageDevice.DecodeComponents` first, which answers its inks and not RGB (item 14, "The inks of
a CMYK JPEG"). CCITTFax and JBIG2 are decoded in
the core, by the `CCITTFaxDecode` and `JBIG2Decode` filters (#385); JPX by a decoder the caller gives (item 15). An image the
renderer cannot
decode is skipped and reported. `page-rendering-interpreter.md` says how it was built (#375).

**An image is inflated to a cap, because Flate does not say how big it will be.** A few kilobytes
can expand to gigabytes, and bounding the image by its `/Width` and `/Height` before decoding does
nothing if the filter has already inflated the whole stream. `DecodeLimit` (#398) is the cap: a
filter handed one stops at `MaximumLength` bytes and sets `Truncated` if the stream had more, and
one handed none behaves as it always did. Every filter that expands honours it, Flate, LZW,
RunLength, ASCII85 and ASCIIHex, because a chain such as `[/FlateDecode /RunLengthDecode]` is
only as bounded as its last filter: RunLength turns two bytes into 128. `Filtering.Decode` also
cuts what any one filter returns to the cap, so the bound does not rest on each filter keeping to
it. For an image the cap is the sample bytes the dictionary
declares, `ceil(Width * Components * BitsPerComponent / 8) * Height`. The cap counts what Flate or
LZW itself produces, before a predictor is undone, so with a PNG predictor it includes the one
filter-type byte in front of each row. Cut-short data is read as far as it goes: a PNG or TIFF
predictor drops a final part row rather than returning pixels it could not undo, and a Flate or
ASCII85 filter that is handed the cut-short output of an earlier one returns what it could decode
rather than throwing. ASCII85 drops a final part group only when the cut came before its `~>`
marker; one after it, or between its two characters, left the whole stream. With the cap set to an image's sample bytes, `Truncated` means the stream had
*more* than the image needs, and an image that is short shows as output shorter than its sample
bytes with `Truncated` false.

**A damaged Flate image is drawn as far as it inflated** (#409). Real files are often cut short
in the Adler-32 checksum at the end of a Flate stream, or carry a wrong one, after every sample
has inflated, and pdf.js and MuPDF draw them. `PageImages` sets `DecodeLimit.TolerateDamage`, so
`FlateDecode` returns what it inflated before the damage instead of throwing, and sets `Damaged`,
which is reported as `InvalidValue`. What it returns is then held to the same rules as short data,
below: padded with zeros, or refused under half. A stream from which nothing inflates still throws
and is reported as undecodable.

**So is a damaged content stream** (#440). The page's content streams and those of the forms and
tiling patterns it draws are read through `PdfContentStreams.TryGetContent` with `tolerateDamage`
set, so what inflated before the damage is parsed and drawn, and the page or the form is reported
as `InvalidValue`. A content stream cut mid-operator ends there, as one cut by the cap does. Font
programs and shading streams do not tolerate damage, and neither does anything that reads content
rather than drawing it, such as `PdfPageWalk` and `PdfImagePlacementReader`: a reader answering
what a page says must not answer half of it. Every such caller gets the exception, as it always did.

`PageImages` holds each filter of an image's chain to a limit of its own. The filter that produces
the samples stops at the sample bytes, plus each row's tag byte under a PNG predictor, counted in
the predictor's own rows and never less than one whole row, since a predictor drops a part row and a
row declared wider than the image would otherwise leave nothing; what a stream holds past that is not
drawn, as viewers do not draw it, and is not reported. That row is held to the allowance of a filter
before the last, below, so a large `/Columns` cannot lift the cap. Only Flate and LZW undo a
predictor, and a `/DecodeParms` value of the wrong type is read as its default for the cap and left
for the filter to refuse. Short data is #375's case: it is padded with zeros and reported, and less than half
is refused. A filter before the last produces encoded data, which can be longer than what it decodes
to: RunLength spends a byte for every 128 and two for one at worst, and a JPEG of a few samples is
mostly headers and profiles. So each of those, and every filter before `/DCTDecode`, may produce
twice the sample bytes and 16 MiB more; one that would produce more is reported as `LimitReached`
and the image is not drawn. A limit shared by the whole chain would cut an incompressible RunLength
image short. A JPEG's own size says nothing about its samples, so `/DCTDecode` is held only by
`MaximumSamples`, after the device has decoded it.

**Content streams have a cap too**, `ContentInterpreter.MaximumContentLength`, 128 MiB of inflated
content shared by the page's streams and every form drawn in a render. Flate squeezes operators
about ten to one, so a legitimate page reaches it only with over ten megabytes of compressed
content, and the largest maps and drawings seen are a few tens of megabytes inflated. The cost per
byte is what sets it low: parsing 128 MiB of operators already builds a graph several times that
size, so a higher cap would only move the exhaustion from the inflater to the parser. A stream cut by
it is drawn as far as it goes and reported as `UnreadableContent`. A stream filtered through
ASCIIHex, ASCII85 or RunLength is held to the same cap, so that no chain of filters gets past it.

## Item 15 — JPX images (#469)

A `/JPXDecode` image is drawn when the render is given a JPX decoder, and is skipped and reported
as `UnsupportedImage` when it is not. `PageRendering.Render` takes a `PageJpxDecoder`, and
`PageRenderOptions.JpxDecoder` hands one to the Skia entry points. `PdfPinata.Rendering.ImagePastel`
supplies `JpxDecoder`, over `PinataLabs.ImagePastel`'s managed decoder, `Jpeg2000RawDecoder`
(ImagePastel #395, in 3.0.0). The core and `PdfPinata.Rendering.Skia` reference no decoder.

### Where the line is drawn, and why

**The decoder answers raw components, and the core does all of ISO 32000-1 8.9.5.** The seam is one
method, `Decode(data, request)`, and its answer, `PageJpxImage`, carries what the file says without
applying any of it: each component's samples, size, sampling, depth and sign; the image's origin on
the reference grid; and, for a JP2 file, its colour boxes (`colr`), palette (`pclr`), component
mapping (`cmap`) and channel definitions (`cdef`). Every decision about what those mean in a PDF is
in `PageImages.Jpx.cs`. Two designs were drawn up and compared:

| | raw components through a mirrored type (built) | the core reads the JP2 boxes, the seam decodes a codestream |
|---|---|---|
| where 8.9.5 lives | the core, tested with a fake decoder | the core |
| a parser of hostile box data in the core | none | one, beside the decoder's own |
| public types | eight small ones | two |
| a decoder written for another codec | answers the same type | has to cut the codestream out of the file first |

The first won because the core then holds no second parser of untrusted box structure, and the
whole policy is unit-tested against a decoder that answers whatever a test says
(`PdfPinata.Test/Interpreter/JpxImageTests.cs`, 52 tests), with no codec in the test.

**It is a seam of its own and not a member of `PageColorManagement`.** The two are separate costs a
caller chooses separately: colour management slows every CMYK and ICC colour of a page, and a JPX
decoder costs nothing until a page has a JPX image. One object would make a caller who wants JPX
images take colour conversion too, or make the package's one class answer "no" to half of
itself. They meet in one place: a JP2 file's embedded ICC profile goes through the render's
colour management where it has one (`RenderColor.JpxProfile`), kept like any other profile.
Without it, the image is drawn by its number of components.

### How 8.9.5 is applied

- **The image's `/ColorSpace` overrides the file's colour**, Indexed included. The file's palette
  is then not applied: its components are read as they are, in the order they are encoded
  whatever `cdef` says of them, and an Indexed space indexes them.
- **With no `/ColorSpace`**, the file's palette and component mapping are applied, and the colour
  boxes are tried in descending precedence, the first of equal ones first: an ICC profile through
  colour management, then the enumerated sRGB (16), greyscale (17), sYCC (18, turned to RGB by
  BT.601), CMYK (12) and CIELab (14). A box of another kind, a vendor's included, is passed over and
  reported, a vendor's by its UUID. Only its vendor defines a vendor's colour space, so no
  reading of one is tried, and the boxes' precedence is what lets a reader fall back to the next. Where a `cdef` box
  says which channels are colours, a box must name that many; where none does, a box may name
  fewer, and the channels past them are not drawn, so grey with an unmarked opacity is grey. With
  no box that can be used, one component is grey, three are RGB and four are CMYK, through the
  render's device spaces, and an ICC profile colour management cannot apply is drawn so too.
- **`/SMaskInData` 1 or 2** makes the opacity channel the image's soft mask. Where the `cdef` box or
  `/SMaskInData` 2 says the colours are stored multiplied by it, they are divided by it first, or a
  half-clear red would be drawn dark. An `/SMask` dictionary wins over `/SMaskInData`, as 8.9.5.2
  says, and having both is reported. With no `/SMaskInData` the opacity channel is not applied, as
  the standard says and Ghostscript does.
- **An `/SMask` or `/Mask` applies as to any image**, and an `/SMask` that is itself JPX is decoded
  for its first component, losing as many levels as the image it masks. A colour-key `/Mask` is
  compared with each colour at its own depth, before it is scaled: a key of 0 to 1000 on 12-bit
  grey covers the samples up to 1000 of 4095, as Ghostscript keys them.
- **`/Decode` is ignored**, as 8.9.5.2 says, and so is `/BitsPerComponent`. Each component is
  scaled from its own depth; a component of more than eight bits is kept at 16.
- **Signed components and signed palette columns are offset** to be unsigned, by 2^(depth-1), and
  **sub-sampled components** are read at the image's full size by the reference-grid arithmetic of
  ITU-T T.800 B.2. The decoder answers a signed column's entries as signed, which the seam's
  `PageJpxPalette.IsSigned` says.
- **CIELab (14) is drawn as a PDF Lab space.** The box's parameters (T.801 M.11.7.4, passed through
  as `PageJpxColorSpecification.EnumeratedParameters`) give a range and an offset for each of L*,
  a* and b*, and a sample s of n bits stands for (s - offset) x range / (2^n - 1). With none, T.801's
  defaults apply: L* over 100 from 0, a* over 170 offset by 2^(n-1), and b* over 200 offset by
  2^(n-2) + 2^(n-3), which at 8 bits is L* 0 to 100, a* -85.3 to 84.7 and b* -75.3 to 124.7. The
  illuminant is not read: `LabColorSpace` draws the white a Lab space names as white whatever its
  `/WhitePoint`, as Ghostscript does, and a JPX file's Lab is drawn the same way. Parameters that
  are not seven numbers of four bytes are reported and the defaults drawn.

### Bounds

- **The image-sample limit is the decoder's.** `PageJpxRequest.MaximumSamples` is the render's limit
  on the samples of one image, counted over every component, and an answer that has more is
  refused. `JpxDecoder` also caps what ImagePastel allocates at 1 GiB, which its constructor can
  change. The filtered data is itself bounded before it is decoded, as for any image.
- **An image is decoded no larger than it is drawn.** `PageImages.JpxReductionFor` takes the
  device size the current transform gives the image and asks for the most resolution levels that
  can be discarded with each side still at least that size. The render's image cache keeps the
  level an image was decoded at, so a later draw of the same image at a larger size decodes it
  again, and a smaller one uses what is kept. What is kept is the level the decoder answered, which
  may be fewer than it was allowed, and it is kept with the samples, so an image kept for two
  rendering intents keeps one for each. A larger draw that cannot be decoded draws the smaller
  image kept, keeps it, and is not tried again at that size or larger. A tiling cell is recorded once and drawn at sizes the
  recording does not know, so an image in one is decoded at full size.
- **The decoder clamps the reduction** to the fewest levels any component of any tile has
  (`CodestreamLevels`), because ImagePastel refuses a request for more. It reads the COD and COC
  markers of the main header and of every tile-part header, and steps from one tile-part to the next
  by its length, reading no packet. A tile's COC wins over its COD, that over the main header's COC,
  and that over its COD (T.800 A.6). `JpxResolutionLevelTests` has the precedence, and
  `fewer-levels-in-tile.j2k` is a file whose tile-part gives one level where the main header gives
  two. Reading the levels of 65,025 empty tiles takes about 2 ms, of about 140 ms for the decode.
- **Where the tile-parts cannot be read, the main header's fewest is asked for.** ImagePastel may
  then throw `InvalidImageContentException` ("Cannot discard 2 resolution levels. A JPEG 2000
  tile-component has 1 decomposition levels."), and the decode is tried once more at full size. A
  JP2 file whose codestream has no EOC and is followed by another box is one ImagePastel decodes and
  `CodestreamLevels` does not read to its end.
- **Hostile data is reported and never ends the render.** What the decoder throws, a null answer
  and an answer that breaks the seam's own rules are each reported as `UnsupportedImage`, and the
  rest of the page is drawn. `JpxFidelityTests.ADamagedImageIsReportedAndTheRestOfThePageDrawn`
  runs five damaged files on a thread of their own (`Interruptibly`), so one that made the decoder
  loop would fail the test rather than hang the run.

### Comparing with Ghostscript

Ghostscript 10.08 differs from 8.9.5, and from ITU-T T.800 and T.801, in six ways the tests go
around rather than copy:

- It reads a JPX image that has a `/ColorSpace` but no `/BitsPerComponent` as one bit a sample. The
  test files say `/BitsPerComponent 8`, which 8.9.5 says to ignore.
- It does not let a `/ColorSpace` override a JP2 file's colour box. So the override test draws a
  file whose box says sRGB under `/DeviceCMYK`, and compares its pixels with the same inks drawn
  from a raw codestream, which Ghostscript does draw right.
- It does not draw a raw codestream with no `/ColorSpace`, which the standard allows.
- It spreads a Lab image's a* and b* from -128 to 127 whatever its `/Range` says, a PDF Lab image
  and a CIELab JPX image alike, so it ignores T.801's default offsets. Drawn so, a CIELab file with
  no parameters differs from page rendering by a mean of 26.650, where a file whose parameters
  say -128 to 127 differs by 0.007. The test of the defaults compares with OpenJPEG's own reading
  of the file instead, turned to sRGB by LittleCMS, which `generate.py` writes as a PNG: the
  largest channel difference is 1, where the samples drawn as RGB differ by up to 255.
- It draws nothing of a JPX file whose colour box of the highest precedence is a vendor's, though
  the next says sRGB. The test has it draw the same file under `/DeviceRGB` instead.
- It draws enumerated greyscale (17) through a tone curve, so grey 17 of 255 is drawn 21 and 136
  is 154, where T.800 says greyscale is coded with sRGB's own curve, which page rendering draws as
  it is. No test draws such a file against Ghostscript.

What the comparison measured, at 72 DPI, each 16 by 16 image drawn a sample to a pixel, so that
nothing is resampled (`JpxFidelityTests`). No pixel was over the threshold in any of them.

| test | mean channel difference |
|---|---|
| a JP2 file in sRGB | 0.000 |
| a raw codestream under `/DeviceRGB` | 0.000 |
| four components under `/DeviceCMYK`, with colour management | 0.115 |
| a JP2 file whose box says CMYK, with colour management | 0.115 |
| `/DeviceCMYK` over a box that says sRGB, against the same inks raw | 0.115 |
| `/SMaskInData 1` | 0.000 |
| a CIELab file whose parameters put a* and b* from -128 to 127 | 0.007 |
| a vendor colour box before one of sRGB, against the file under `/DeviceRGB` | 0.000 |
| a palette of signed columns | 0.000 |
| a colour key on 12-bit grey, with `/BitsPerComponent 16` for Ghostscript | 0.000 |

Each of the last four fails without the change it tests: the CIELab file is drawn as RGB, 96.251
from Ghostscript; the signed palette reads every entry below 0 as 0, 62.500; `JpxDecoder` dropped
the vendor's box without a report; and the colour key compared at 16 bits covers the first column
alone.

The CMYK rows are what `ColorManagedFidelityTests` measures for an ICCBased CMYK image of the same
inks: two FOGRA39 transforms, ImagePastel's and Ghostscript's, rounding differently.

**The test images are made by `Assets/Jpx/generate.py`**, with Python's `imagecodecs` 2026.11.11,
which bundles OpenJPEG, and `numpy`. Each is lossless, so a decoder answers exactly the samples the
script wrote, and the script checks that by decoding each file it writes. Running it again writes
the same bytes. ImageMagick was tried first and cannot write a four-component JP2 file. OpenJPEG
gives a 16 by 16 image one decomposition level whatever it is asked, which is why the test of the
reduction has a 32 by 32 image of its own, with two. OpenJPEG writes no CIELab or vendor colour
box and no palette, so the script puts those files' boxes together itself around a codestream
OpenJPEG wrote. OpenJPEG turns CIELab to RGB as it decodes it, so the two CIELab files are checked
by their codestream alone. Nor does it write a tile-part header of its own coding style: the script takes the
main header of a codestream of two levels and the tile-part of one of one level, with that one's
COD and QCD moved into the tile-part header, and OpenJPEG decodes the result to the same samples.

### What was left out

- A colour box with a vendor method, or an enumerated space other than the five above, is reported,
  and the next box or the fallback by component count is used.
- A CIELab file's illuminant is not applied, as a PDF Lab space's `/WhitePoint` is not.

## Item 7 — the Skia surface

The primitive draws a page onto a canvas the caller owns:

```csharp
PageRenderResult Render(this PdfPage page, SKCanvas canvas, PageRenderOptions? options = null);
```

It is itself thin: `PageView.Of`, in the core, works out where the page lands from the box,
`/Rotate`, `/UserUnit`, the scale and the region, and `PageRendering.Render` draws it onto the
package's `PageDevice`.

Everything else is a thin layer over it: `ToSKPicture`, `ToSKBitmap`, and `ToImage(stream, format)`
for PNG or JPEG. Each has a `PdfDocument` overload taking a page index. The caller owns the lifetime
of every canvas, bitmap and picture.

| option | default | meaning |
|---|---|---|
| `Scale` | 1 | 1 is 72 DPI |
| `Box` | effective crop box | which page box is drawn: crop, media, bleed, trim or art |
| `Region` | the whole box | the rectangle to draw |
| `Background` | white | painted before the page |
| `Annotations` | on | draw each annotation's normal appearance over the page |
| `OptionalContent` | the default configuration | which layers are drawn, see below |
| `AntiAlias` | on | |

**A region is in points from the top-left of the page as displayed**, after the box, `/Rotate` and
`/UserUnit` are applied. That is the space a caller cutting tiles or zooming thinks in, and the same
top-left space `XGraphics` draws in. Output always comes out the way the page is displayed. A
default-user-space region would have been closer to the PDF, but every caller would then have had
to work out the rotation themselves.

**Annotations are drawn by default** (#387), because a viewer shows them and the page is not what a
reader sees without them. `Annotations = false` draws the content alone, and the core's
`PageRendering.Render` takes the same choice as its `annotations` argument. The rules are in
`page-rendering-interpreter.md`, "Annotations".

**Optional content follows the default configuration** (#386), as a viewer opens the file.
`OptionalContent` is a `PageOptionalContent`, and `PageRendering.Render` takes the same type as its
`optionalContent` argument: `Configuration` names an entry of `/OCProperties /Configs` by its
`/Name` to use in place of `/D`, and `On` and `Off` are group dictionaries switched whatever the
configuration says, which is what a layer panel hands over. A group in both lists is off, and a name
no configuration has is reported and `/D` is used. The rules are in `page-rendering-interpreter.md`,
"Optional content".

The package references the core and `SkiaSharp` alone. It does not reference `PdfPinata.Skia`, which
is the *writing* backend, and rendering needs no backend registered. It targets
`netstandard2.1;net8.0;net10.0;net11.0`, like every shipped package, and is `IsTrimmable` and
`IsAotCompatible`. The core interpreter uses no reflection. The Blazor trim check does **not**
prove that, because ILLink analyses only the code the sample reaches and the sample renders
nothing. The proof is the core's `EnableTrimAnalyzer`, which checks every member at build time, and
the same analyzers that `IsAotCompatible` turns on in the Skia package.

### As built (#376)

`SkiaPageDevice` is the `PageDevice`. It is public and experimental, as the seam is, so that a
caller can pass it to `PageRendering.Render` with glyph sources of their own; the entry points above
are not experimental. Five decisions are worth knowing.

- **Each call's transform is put on the canvas after the matrix the canvas had when the device was
  made.** A caller who translated or scaled their canvas finds the page drawn under that. `Render`
  puts the canvas's matrix, clip and save stack back as it found them.
- **The background and the clip are whole pixels**: `PageView.PixelWidth` by `PixelHeight`, not the
  region's exact size times the scale. Otherwise the last column and row of a bitmap would be half
  painted and blend with whatever the canvas held.
- **A glyph's `SKPath` is kept for the device's life**, which is one render, keyed by the shared
  `PagePath` instance. Any other path is built for the call that draws it and freed after it.
- **Images are sampled linearly with mipmaps when anti-aliasing is on**, and by nearest sample when
  it is off. `/Interpolate` is not read yet.
- **`ToSKPicture` and `ToSKBitmap` return no `PageRenderResult`.** `ToImage` returns one, because it
  has nothing else to return. A caller who needs the diagnostics of a picture or a bitmap renders
  onto a canvas of their own with `Render`.

What the comparison with Ghostscript measured when it was written, at 144 DPI unless the test
says otherwise:

| test | mean channel difference | share of pixels over 64 |
|---|---|---|
| fills in DeviceRGB and DeviceGray | 0.267 | 0 |
| caps, joins and a hairline | 1.088 | 0.0055 |
| dashes | 0.867 | 0.0119 |
| curves under an uneven scale | 0.364 | 0.0020 |
| nonzero and even-odd fills | 0.157 | 0 |
| nested and restored clips | 0.488 | 0.0040 |
| constant alpha | 0.095 | 0 |
| `/Rotate` 90, 180 and 270 | 0.293, 0.209, 0.298 | 0.0003, 0, 0.0004 |
| a region at 216 DPI | 0.305 | 0.0004 |

What is left is almost all anti-aliasing, with two exceptions. A hairline that lies on a boundary
between two rows of pixels is one light row to Ghostscript and two middle-grey rows to Skia. A dash
of no length that falls exactly on the end of a path is a dot to Ghostscript and nothing to Skia.
DeviceCMYK was not compared at all when this was written: Ghostscript converts it through an ICC
profile and a render with no colour management does not, so a test checks the colours it paints
instead. Since #472 `ColorManagedFidelityTests` compares it, rendered with colour management and
with Ghostscript given the same profile (item 14 has the numbers). Text and images join the
comparison when their issues (#373, #374, #375) land.

## Item 8 — diagnostics, not exceptions

Real files are often slightly broken, and a renderer that throws on the first bad operator is no
use for drawing them. So an operator with the wrong operands, an unreadable font program or an
undecodable image is **skipped**, and the reason is recorded on `PageRenderResult`. That follows
the same reasoning as `DocumentRenderer.ImageFailed` in `image-failure-reporting.md`: carry on, but
do not lose the reason. The one exception is an unset seam that is needed (item 5). That is a
configuration error rather than a defect in the file, and it should not be hidden in a list.

`PageRenderResult` is in the core and is not experimental, because the Skia package's own entry
points return it. It holds one entry for each different problem and counts the times it was met,
and keeps at most 256 entries, so a hostile page costs a bounded amount of memory to describe.

## Item 9 — `/UserUnit`

`PdfPage.Keys.UserUnit` exists and nothing reads it. v1 adds `PdfPage.UserUnit`, which is 1 when
absent, and page rendering scales by it.

## Item 18 — extraction and image placement on the interpreter (#388)

`PdfTextExtractor` and `PdfImagePlacementReader` each had a walker of their own, each keeping part
of the graphics state. Both now read a page through `ContentInterpreter`, so there is one reader of
content streams. Their public API is unchanged: `PdfTextExtractor.ExtractRuns` and `ExtractText`,
`PdfTextRun`, `PdfPage.GetImagePlacements` and `PdfImagePlacement`.

**The seam is an observer, not a device.** A `PageDevice` is handed geometry with every PDF
question already answered, so it never sees a character code, a resource name or a marked-content
tag, and those are what extraction reports. So the interpreter takes an internal
`ContentObserver` beside its device:

```csharp
internal abstract class ContentObserver
{
    // One Tj, TJ, ' or ": the codes it shows, and where the pen was and how far it moved.
    internal virtual void ShowText(ShownText shown) { }
    // A Do of an image XObject: its resource name, its dictionary, and the CTM it is drawn under.
    internal virtual void DrawImage(string name, PdfDictionary image, XMatrix transform) { }
    // BMC or BDC, with the /ActualText and /MCID of its property list, named or inline.
    internal virtual void BeginMarkedContent(string tag, string actualText, int? mcid) { }
    internal virtual void EndMarkedContent() { }
}

internal readonly struct ShownText   // Font, FontName, FontSize, Rise, RenderMode,
{                                     // TextToUser (Tm x CTM where it began), Advance, Codes
}
```

`PageRendering.Read(page, observer)` runs the page under that observer. The transform starts at the
identity, so what an observer is handed is in user space, as both readers always reported. The
device is one that draws nothing.

**Reading declines the work only drawing needs.** While an observer reads, the interpreter asks
for no glyph outline, decodes no image, reads no shading, records no tiling pattern's cell and
draws no annotation. Everything else runs as it does for a render: the graphics state, the text
state, forms and their limits, and the tolerant parsing of damaged content. Optional content is
not consulted, so hidden content is read as both walkers always read it.

**What a code says is the font's to answer**, through `RenderFont.TextOf`. It mirrors how the
renderer chooses a glyph: `/ToUnicode` first; then the glyph name the encoding gives the code
(`/Differences`, then the named base encoding, then for a standard 14 font its own encoding),
through the Adobe Glyph List; then the font program's own name for the glyph the renderer would
draw, for CFF and Type 1 through `PinataLabs.Typography`. A single-byte code still unnamed is read
as Latin-1, as before, and a two-byte one is dropped. The `/ToUnicode` map is kept by the
`RenderFontCache` under its stream, like every other piece of font data.

**No two reads at once share a `RenderFontCache`**, and neither uses the document's. The document's
cache is not synchronised, and the old walkers kept their fonts per call, so
`Parallel.ForEach(document.Pages, page => PdfTextExtractor.ExtractText(page))` worked and has to
keep working. `ParallelTextExtractionTests` pins it. A read takes a cache from a pool the document
keeps, `PdfDocument.ReadFontCaches`, and puts it back when it is done. Reads one after another take
the same cache, so a font is read once however many pages and calls read it, as rendering reads it;
reads at the same time take one each. Giving each call a new cache, the first fix, read every font
again on each of `ExtractRuns`, `ExtractText` and `GetImagePlacements` on every page: on a 39-file
corpus that cost about a sixth of the time extraction took and 40% more allocation. The pool,
`RenderFontCachePool`, keeps at most four caches between reads, because each may come to hold
about 160 MB under its two budgets. A burst of reads at once builds a cache for each, and a cache
given back to a full pool is let go of. `PdfDocument.Dispose` empties the pool, and a cache a read
still holds then is let go of when the read ends. A read that runs out of memory drops its cache
rather than give it back.

**What moved and what was deleted.** `PdfTextExtractor.Walker`, its `FormVisits` and the
extraction-only `FontInfo` are deleted, and so is the walk inside `PdfImagePlacementReader`, which
is now an observer. `ToUnicodeCMap` and `InlineMarkedContentProperties` stay, read by the font and
by the interpreter. Widths come from the renderer's `FontWidths`, which reads `/DW`, `/MissingWidth`
and a Type 3 `/FontMatrix`; a standard 14 font with no `/Widths` takes its widths from
`Core14Metrics`, where the old walker guessed half an em for every code. A code that nothing gives
a width is still half an em to a read, for the run and for the pen, as it was to the old walker.
A render advances it by nothing. `RenderFont.TryGetWidth` tells the two cases apart.

**What changes for a caller.** Text set in a font with no `/ToUnicode` reads through its encoding
and font program, where it used to read as Latin-1 or as nothing. A Type 0 font's codes are
split by its CMap's codespace ranges (ISO 32000-1 9.7.6.2), one to four bytes each and of mixed
lengths in one string: an embedded `/Encoding` CMap's own; two bytes for `Identity-H` and
`Identity-V`; for the other predefined CMaps of ISO 32000-1 Table 118, the ranges Adobe's CMap
resources state for each (`CodeSpace.OfPredefined`, copied from adobe-type-tools/cmap-resources);
and for a predefined CMap outside that table, the `/ToUnicode` map's codespace, or two bytes where
there is none. A `/ToUnicode` map is often written with one range of `<0000> <FFFF>`, which is why
it is not asked first: it would cut a Shift-JIS string into pairs. The old walker took one fixed
length from the first range of the `/ToUnicode` codespace, and the renderer took two bytes for
every Type 0 font, so this changes how rendering splits too. `CodeSpace` reads the ranges, and the
font cache keeps them under the stream they were read from. It reads 256 ranges of a CMap at
most, and showing text in a font whose CMap states more reports `LimitReached`. A code is carried
as its 32 bits in an `int`, as `ToUnicodeCMap` keys it, so a four-byte code whose first byte is
`80` or more, a UTF-16 surrogate pair or a GB 18030 code, is negative: it still reads as the text
`/ToUnicode` gives it. Since #491 a code is mapped to its CID by the CMap, an embedded one's
`cidrange` and `cidchar` or a predefined one's data, and a code with no `/ToUnicode` reads as the
character Adobe gives that CID (item 5). Image
placements after an inline image are reported: the interpreter reads past one, and stopping there
is a guard the old walker needed and the renderer does not. A form whose `/Matrix` is not six
numbers is skipped by both readers now, where placement used the identity.

## Item 13 — transparency (#383)

Blend modes, transparency groups and soft masks are drawn. `page-rendering-interpreter.md`,
"Transparency", has the seam and the rules. These are the decisions a reader of the plan would
ask about.

- **The seam grew by two members and not by a blend mode on every paint.** `TryBeginGroup` and
  `EndGroup` bracket whatever is drawn apart and laid down once. An object painted in a blend
  mode or under a soft mask is a group of that one object, which ISO 32000-1 11.6.3 says is the
  same thing. So a device has one thing to compose, and a device written before groups still
  compiles and draws.
- **A group is drawn through, not recorded, unless it has to be drawn more than once.** The plan
  was to record a form as a tiling cell is recorded and lay the picture down. A group's content
  can be a whole page, and a picture keeps 65,536 calls, so the content is drawn straight onto
  the device between the two calls. A soft mask is recorded, because it is drawn again for
  everything painted under it, and so are the two kinds of group below.
- **Most groups cost nothing.** A group laid down opaque, as Normal and unmasked, is the same
  picture as its content drawn straight onto the page, and is drawn so. cairo makes every form a
  group, so this is the common case.
- **Isolation is asked for only where it shows**, which is where the group's own content paints
  in a blend mode. The interpreter looks through the group's resources for one. A group that has
  none is handed over as isolated whatever it says, because Skia composes that exactly.
- **A knockout group, and a group that is not isolated and is laid down in a blend mode or
  through a mask, are recorded and handed to the device whole**, through a third member,
  `TryDrawGroup(group, content, transform)`. Neither can be composed from one pass over its
  content: Skia has no layer whose every draw replaces the last, and no way to take a copied
  backdrop back out of a layer. The device replays the picture as often as it needs. The
  alternatives were a pair of calls round every object of a knockout group, which every device
  would have had to pair up and which says nothing of the second kind, and recording inside the
  Skia device, which would have left the core's pictures (a tiling cell, a soft mask) without
  knockout. A group of more than 262,144 calls is composed as before and reported.
- **A group that is not isolated is put back in place of what it copied, not over it** (#481).
  Laid over, the copy was counted twice wherever it was partly transparent.
- **Colours are blended in RGB, or in gray where an isolated group or the page asks for it**
  (#494). An isolated group whose `/CS` is gray, and a page whose `/Group` names gray, is gray
  whatever is painted into it: each colour is turned to gray before it is blended. That holds
  whatever the output (#622): the space is told by what the file names, not by what converts it
  into the output, and the gray is the output's own. A group that
  is not isolated is composed in the space it is laid down into, as 11.6.6 says and as
  Ghostscript does. A group or a page that asks for DeviceCMYK is blended in the RGB its
  colours were turned to, and reported as `UnsupportedFeature` with the subject `/CS`. That
  holds with colour management too (#472): the `/BC` goes through the profile of the group's
  space, and the blending is still in RGB.

What the comparison with Ghostscript measured when it was written, at 144 DPI
(`TransparencyFidelityTests`). No share of pixels over 64 was above 0.0009.
`GroupCompositionFidelityTests` has the groups composed from their content, in the second table.

| test | mean channel difference |
|---|---|
| the eleven separable blend modes | 0.862 |
| the four non-separable blend modes | 0.287 |
| a blend mode at an alpha on a fill, a stroke, an image and a shading | 1.498 |
| a group at an alpha, isolated and not | 0.271 |
| a blend mode inside an isolated group and inside one that is not | 0.226 |
| a group laid down in a blend mode | 0.367 |
| a luminosity mask from a shading | 0.452 |
| a luminosity mask with `/BC` | 0.306 |
| an alpha mask | 0.421 |
| a luminosity mask through `/TR` | 0.488 |
| a mask set under one transform and painted under another, then `/None` | 0.274 |
| a group under a mask beside a form that is no group | 0.296 |
| groups nested with a mask and a blend mode | 0.264 |
| Type 3 glyphs multiplied under a mask | 0.273 |
| a tiling pattern multiplied, and one whose cell holds a group | 0.219 |
| a highlight annotation whose appearance multiplies | 0.212 |

| test (`GroupCompositionFidelityTests`) | mean channel difference |
|---|---|
| an isolated knockout group whose objects overlap at an alpha | 0.615 |
| an isolated knockout group whose objects name blend modes | 0.444 |
| a knockout group that is not isolated, whose objects blend | 0.296 |
| a knockout group that is not isolated, laid down in a blend mode at an alpha | 0.460 |
| a knockout group at an alpha beside one that does not knock out | 0.640 |
| a knockout group whose objects are a group, a shading, an image and a stencil | 0.219 |
| a knockout group in a tiling pattern's cell | 0.201 |
| a knockout group inside the group a soft mask is drawn from | 0.642 |
| a group that is not isolated laid down in Screen, Multiply, Difference and Luminosity | 0.276, 0.421, 0.533, 0.388 |
| a group that is not isolated laid down through a soft mask | 0.400 |
| a group that is not isolated over a partly transparent backdrop inside an isolated group (#481) | 0.287 |

The three that stroke across a knockout group have 0.0021 to 0.0030 of their pixels over 64, all
along the stroke's anti-aliased edge, and the others none.

What remains is anti-aliasing, and in the third row the image, which Ghostscript does not
smooth. **One case is left out of the comparison**: a tiling pattern whose cell holds
transparency, painted in a blend mode. Ghostscript lays such a pattern down as Normal, and this
multiplies it, which is what 11.6.7 asks for.

**Shape apart from opacity (#493).** In a knockout group an object erases what is under it where
it has shape and is added at its opacity. Each case below was measured against Ghostscript
10.08 before it was built, and each test also compares Ghostscript's drawing of a page that
shows what the old behaviour drew, so the tolerance is known to tell the two apart.

| test (`ShapeAndOpacityFidelityTests`) | mean channel difference | before | the wrong page |
|---|---|---|---|
| an image under a soft mask in a knockout group | 0.142 | 10.598 | 10.570 |
| a group of such images in a knockout group | 0.198 | 10.503 | 11.698 |
| a tiling pattern whose cell is partly transparent | 0.068 | 4.109 | 4.129 |
| a group that is not isolated in a knockout group that is not isolated, in Normal and in Multiply | 0.866, 0.816 | 15.614, 7.151 | 15.917, 7.503 |
| overlapping glyphs of one text object at an alpha, and in Multiply | 0.502, 0.700 | not measured | 1.565, 1.680 |
| overlapping glyphs with `/TK false` | 0.346 | 0.346 | 1.718 |
| overlapping glyphs under a soft mask | 0.441 | 1.659 | 1.659 |
| glyphs filled and stroked at an alpha (`Tr 2`) | 1.011 | 2.944 | 2.944 |
| overlapping Type 3 glyphs at an alpha, and in Multiply (#511) | 0.518, 0.838 | 6.098, 6.878 | 5.302, 6.325 |
| a group composed apart at an alpha that is shape, over nothing the knockout group painted (#511) | 0.364 | 7.018 | 5.137 |
| two objects of a knockout group in different blend modes that share an edge | 0.462 | 0.462 | 28.444 |

- **An image's soft mask is opacity and a pattern cell's alpha is opacity.** Both were taken for
  shape, so a faint image let what was under it in the group show through. Ghostscript skips an
  image whose mask is zero everywhere, which the standard does not, so the test images are not.
- **Text knockout (`/TK`) is honoured.** Ghostscript strokes a whole string after filling it
  where this strokes glyph by glyph, so the `Tr 2` page is set with its letters apart, and the
  text rows are the closest the two come: the glyph edges are all the page has.
- **A soft mask is opacity for text knockout, as an alpha is.** Ghostscript lays a text object
  painted under a soft mask down through the mask at once, and draws the same pixels whatever
  `/TK` says, so the wrong page for that row is this renderer's own drawing with `/TK false`,
  each glyph through the mask in turn; it is also what this drew before a soft mask counted.
- **What a Type 3 glyph paints knocks out as glyphs do (#511).** Ghostscript replaces each thing
  one paints by what the text object paints over it later, in the same glyph or in another.
  Most of the difference in the Multiply row is the edge of a stencil, which is blended here and
  stepped by Ghostscript.
- **`/AIS` is applied as ISO 32000-1 11.6.4.3 says, and cannot be judged against Ghostscript.**
  Ghostscript 10.08 draws the same pixels for `/AIS true` and `/AIS false`, on a constant alpha
  and on a soft mask, with anti-aliasing and without. A red square at `ca 0.5` with `/AIS true`
  over green in a knockout group is half red and half green by the standard, and Ghostscript
  draws half red over nothing. `SkiaPageDeviceTransparencyTests` checks the standard's
  arithmetic by pixel.
- **A group that is not isolated, in a knockout group that is not isolated either, blends with
  what is under both.** It was composed isolated and reported.
- **Two blend modes at one anti-aliased edge are left as they are.** The last row is unchanged
  by this work and already inside the tolerance of the other knockout pages, with 0.0004 of its
  pixels over 64. `page-rendering-interpreter.md`, "What was left out", says what exact edges
  would take.

**A fill and a stroke of one operator (#678).** The stroke was blended with its own fill. Each row
is also compared with Ghostscript's drawing of the same paint as two operators, which do blend.

| test (`FillAndStrokeFidelityTests`) | mean channel difference | two operators |
|---|---|---|
| a rectangle in Multiply, and in Difference | 0.227, 0.452 | 5.599, 9.062 |
| at a half, in Normal and in Multiply | 0.112, 0.115 | 1.330, 3.085 |
| filled at 0.7 and stroked at 0.3, in Normal and in Multiply | 0.384, 0.321 | 2.846, 4.595 |
| filled at 0.3 and stroked at 0.7 | 0.382 | 0.825 |
| opaque, and stroked at a half; stroked at 0 | 0.168, 0.112 | 2.637, 5.167 |
| under a soft mask, in Normal and in Multiply | 0.341, 0.353 | 1.568, 3.223 |
| a star with sharp miters, in Multiply at 0.8 and 0.6 | 0.417 | 3.957 |
| a gradient as the stroke, and as the fill in Multiply | 0.272, 0.311 | 2.791, 13.124 |
| a glyph in `Tr 2` in Multiply at 0.7 and 0.3, with `/TK` true and false | 0.518 | 6.379 |
| at 0.7 and 0.3 in a knockout group, and in one that does not knock out | 0.853, 0.738 | not measured |

Ghostscript 10.08 differs from the standard in three places, and this follows the standard. Each is
checked by pixel or against a page Ghostscript does draw as it should.

- Under a soft mask it strokes at the fill's alpha where the two differ. PDFium and MuPDF stroke at
  the stroke's own.
- It draws the two one over the other where both alphas are 1 and the mode is Normal, also where the
  stroke is a tiling pattern whose cell is partly transparent. At an alpha of 0.996 it makes the group.
- It ignores `/AIS`, as above.

PDFium and MuPDF leave the fill whole under a stroke at an alpha of 0, where Ghostscript and the
standard take it out.

A render makes one layer for each such path, where it made none for paint at an alpha and two for
paint in a blend mode. Measured once, on a busy machine: 20,000 small rectangles at a half took
0.9 s where they took 0.2 s, and 5,000 large ones 0.6 s where they took 0.1 s. In Multiply the
small ones took 0.5 s and 0.4 s, and the large ones 0.3 s and 0.7 s.

**The blending colour space (#494).** Ghostscript 10.08 was measured first. An isolated group
that names DeviceGray or CalGray is gray, a page whose group names gray is gray whether or not
it says `/I`, and a group that is not isolated draws the same pixels whatever `/CS` it names.
Each test also compares with Ghostscript's drawing of the same content in an RGB group, or for
the last row in an isolated one.

| test (`GroupBlendingSpaceFidelityTests`) | mean channel difference | the wrong page |
|---|---|---|
| an isolated gray group of colours, whole and at an alpha | 0.398, 0.400 | 16.447, 13.262 |
| a gray group that is drawn straight | 0.180 | 33.573 |
| a gray group whose colours are blended, DeviceGray and CalGray | 0.469, 0.378 | 32.209 |
| an image and a shading in a gray group | 0.755 | 19.722 |
| a gray knockout group, and a gray group in a knockout group | 0.387, 0.452 | 13.662, 13.346 |
| a page whose group names gray, with `/I` and without | 0.060 | 70.142 |
| inks in a gray group under colour management, at an alpha and multiplied | 0.513, 0.318 | 7.178, 17.998 |
| a group that is not isolated and names gray, or CMYK | 0.282 | 33.476, 19.933 |

**In an output that is not sRGB (#622)** the gray is the luminance that the output's own primaries
give a colour, put back through the output's own curve. Twelve colours multiplied into a gray group
and a blue laid over half of them at an alpha, against Ghostscript 10.08 given the same output
profile (`GrayGroupInAnOutputTests`), on a page's group and on a form's alike:

| `/CS` | Display P3 | Adobe RGB |
|---|---|---|
| DeviceGray | 0.333 | 0.500 |
| CalGray | 0.708 | 0.125 |

Before that change these pages were composed in colour, 47 to 50 from Ghostscript. An output profile
that Skia cannot describe as three curves and a matrix is taken for sRGB here.

Before #494, a gray group was drawn in colour: the first row measured 16.44 and 13.25 from
Ghostscript, and the pages of the last row were as they are now. A group or a page
that names CMYK is still composed in RGB and reported. Under colour management a group of inks
at an alpha is 3.324 from Ghostscript's CMYK group, and one of RGB colours in blend modes is
14.016, where the same pages in an RGB group are 0.404 and 0.347.
`AnIsolatedGroupThatNamesCmykIsComposedInRgbAndReported` holds both numbers, and
`page-rendering-interpreter.md`, "What was left out", says what composing in CMYK would take.

**A gray page greys opaque colour too, and PDFium does not.** ISO 32000-1 11.6.6 makes the
page group's space the one everything on the page is composed in, so a page whose group names
DeviceGray is gray even where nothing on it is transparent. That was checked against two more
renderers on the page `APageWhoseGroupNamesGrayIsGray` draws, with a group that names DeviceGray,
with `/I true` as well, and with none, and on the same page painted with an alpha in place of the
blend modes and painted wholly opaque. The share of pixels in colour, rendered at 72 dpi:

| content | group | PDFium 159.0.8149 (pypdfium2 5.15.2) | MuPDF 1.28.6 (PyMuPDF) | Ghostscript 10.08 |
|---|---|---|---|---|
| blend modes | gray, and gray with `/I` | 0.960 | 0.000 | 0.000 |
| an alpha | gray, and gray with `/I` | 1.000 | 0.000 | 0.000 |
| opaque | gray, and gray with `/I` | 1.000 | 0.000 | 0.000 |
| blend modes, an alpha, opaque | none | 0.960, 1.000, 1.000 | 0.960, 1.000, 1.000 | 0.960, 1.000, 1.000 |

MuPDF and Ghostscript grey the page whatever is on it, transparency or none, and PDFium ignores
the page group's space altogether. This follows the two that agree with the standard.

It costs nothing where no group is gray: the fifty transparency pages take 54.2 ms against
54.1 ms (7 alternated runs of 40 renders, spread 50.7 to 59.2 ms), and a page of opaque text
31.0 ms against 31.5 ms. A gray group costs what the same group cost in RGB, except an image
or a shading painted through the gray filter: that page takes 0.71 ms against 0.53 ms.

**What it costs.** Measured on the fifty pages of the three transparency fidelity classes,
rendered at 200 by 150 points from a Release build, the median of 40 renders in each of 7
alternated runs against main. The 35 pages whose pixels did not change take 34.3 ms together
against 34.7 ms, inside the spread of either (31.3 to 41.6 ms), and a page of opaque text takes
33.4 ms against 33.6 ms. A page that now composes more takes longer for it: overlapping
transparent text 1.09 ms against 0.44 ms, a group composed apart 2.0 ms against 0.88 ms, and a
partly transparent pattern cell 1.15 ms against 0.68 ms. Text whose glyphs do not overlap, and
`/TK false`, cost what they did.

## Concurrency

**One render at a time per `PdfDocument`.** Lazy reading and the object model are not thread-safe,
and the font cache is per document. Separate documents render in parallel. Rendering is still
single-threaded per document. Text extraction and image placement are not bound by this: each call
reads with a font cache no other call holds while it reads, taken from a pool the document keeps
(item 18), so the pages of one document may be read on several threads at once, as they could
before #388. The XML comment on
`Render` says so. Tests that render one shared document from several tests need a
`[NotInParallel]` key (see CLAUDE.md, "Tests in one class run at the same time").

## How fidelity is judged

`PdfPinata.Rendering.Skia.Tests` compares each rendered page with **Ghostscript's** rasterization of
the same page, through the Magick.NET path the existing tests use. Every comparison has a
tolerance, a mean channel difference or a share of pixels over a threshold, because anti-aliasing
never matches byte for byte. These tests are `[Rasterizing]`. The inputs are:

- the SampleApp demos;
- `ConformanceCorpus`;
- small hand-written PDFs that each test one feature: a clip, a dash, a composite glyph, a
  `/Differences` entry, a 1-bit image with `/Decode [1 0]`, and so on.

A checked-in golden PNG is used only where Ghostscript itself draws a feature wrongly. The note
that adds one must say why.

**The package is in `PACKAGES`** in `release.yml` and `release-prerelease.yml` (#378). The fidelity bar
above was waived for the first release: it ships as a pre-release, with the gaps in the table above
named in the FAQ, and its API is experimental.

**`PdfPinata.Rendering.ImagePastel` is in both lists too** (#472). It depends on
`PinataLabs.ImagePastel` `[3.1.0,4.0.0)`: one major, as the ImageSharp backends bind theirs, so a new
major is never taken by a routine update. MinVer versions every package here in lockstep, and a
stable package may not depend on a pre-release, so the work was built against the pre-release
2.2.0-alpha.100 and joined the lists when 3.0.0 shipped stable. The ICC API it calls,
`IccColorTransform`, `IccColorTransformOptions` and `IccProfile`, did not change between the two.

## What is still open

Items 10 to 17 were kept out of v1 as separate issues, each a large piece of work on its own. All
have since been done, some of them in part. What is left is tracked by an issue each:

- **A CMYK blending colour space (#494).** A gray group and a gray page are composed in gray
  (item 13). An isolated group or a page whose `/CS` is DeviceCMYK is composed in RGB and
  reported with the subject `/CS`. `page-rendering-interpreter.md`, "What was left out" under
  Transparency, has what it would take and what it was measured to buy.
- **An output space other than sRGB (#496).** Colour management converts to sRGB, and the device
  paints it (item 14, "What was left out").
- **The rest of JPX (#497).** It is built and opt-in (item 15). What it leaves: CIELab and vendor
  colour boxes, signed palette columns, and a colour key compared at the component's own depth.

The FAQ lists the same gaps, under "Can it render a PDF page to an image?".

Moving the extraction walkers onto the interpreter (item 18) was kept out of v1, so that v1 did
not also make the renderer depend on extraction behaving the same. It was done in #388.
