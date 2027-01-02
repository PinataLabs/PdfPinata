# Spec — the page rendering interpreter and the device seam, issue #371

`page-rendering.md` is the design for drawing an existing page onto a SkiaSharp canvas (#370). This
note is the first part of it as built: the interpreter in the core, in `src/PdfPinata/Pdf.Rendering`,
and the public seam it draws onto. Colour spaces, glyph outlines, images and the Skia device are
separate issues, and each has one place here to plug into. The last section names them.

| item | what | status |
|---|---|---|
| 1 | The device seam: `PageDevice`, `PagePath`, `PagePaint`, `PageStroke`, `PageImage` | done |
| 2 | Graphics-state stack, CTM, paths, painting, clipping, `/ExtGState` line state and alpha | done |
| 3 | Form XObjects, with `/Matrix`, `/BBox`, their own resources and a guard against recursion | done |
| 4 | Text state, positioning by the PDF's widths, and all eight text render modes | done |
| 5 | Diagnostics on `PageRenderResult`, and one exception that escapes | done |
| 6 | Page geometry: `PageView` | done |
| 7 | DeviceGray, DeviceRGB and DeviceCMYK | done |
| 8 | Indexed and ICCBased colour (#372), CalGray and CalRGB as the device spaces (#372), computed since #482 | done |
| 9 | Glyph outlines from an embedded TrueType font program (#373); standard 14 fonts (#374) | done |
| 10 | Images (#375), CCITTFax and JBIG2 (#385), JPX (#469) | done; JPX is opt-in, through a `PageJpxDecoder` |
| 11 | `Identity-V` and vertical writing (#373); CMaps other than `Identity-H` and `Identity-V` | done; done (#491), for an embedded CMap and the predefined CMaps of ISO 32000-1 Table 118 |
| 12 | A limit on the operators of one page | deliberately not done |
| 13 | Type 3 fonts (#381): each glyph's `/CharProcs` stream run under `/FontMatrix`, `d0` and `d1` | done; `page-rendering.md` item 11 |
| 14 | Transparency groups, blend modes and soft masks (#383), knockout groups included | done |
| 15 | Optional content (#386) | done: hidden content is not drawn and not reported |
| 16 | Shadings and patterns (#382): `sh`, shading patterns, tiling patterns, PDF functions | done |
| 17 | Separation, DeviceN and Lab colour (#384) | done |
| 18 | ICC colour management (#472): the `PageColorManagement` seam, the rendering intent, what is kept | done; opt-in, and the engine is in `PdfPinata.Rendering.ImagePastel` |

---

## The device

`PageDevice` is an abstract class with six abstract members and six virtual ones. The three
shader members are set out under [Shadings and patterns](#shadings-and-patterns), and the two for
groups under [Transparency](#transparency):

```csharp
void Save();
void Restore();
void Clip(PagePath path, XMatrix transform, XFillMode fillMode);
void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint);
void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint);
void DrawImage(PageImage image, XMatrix transform, PagePaint paint);
virtual PageImage DecodeImage(PageImageCodec codec, ReadOnlyMemory<byte> data);   // null: cannot
virtual PageImageComponents DecodeComponents(PageImageCodec codec, ReadOnlyMemory<byte> data);   // null: cannot
virtual bool TryFill(PagePath path, XMatrix transform, XFillMode fillMode, PageShaderPaint paint);    // false: cannot
virtual bool TryStroke(PagePath path, XMatrix transform, PageStroke stroke, PageShaderPaint paint);
virtual bool TryDrawStencil(PageImage mask, XMatrix transform, PageShaderPaint paint);
virtual bool TryBeginGroup(PageGroup group);   // false: cannot, and nothing was begun
virtual void EndGroup();
```

**Every call carries its own transform, from the coordinates of what it is handed straight to
device space.** A device keeps no transform and composes none. Three things follow from that one
decision. A stroke is drawn under the matrix and not after it, so the pen under a transform that
scales x and y differently is the ellipse the content asked for. A glyph outline is built once, in
text space, and drawn at any size by the matrix. And an image's matrix already holds the unit
square and the row order, so a device turns nothing over.

**The only state a device keeps is its clip, and the groups it has begun.** `StateStack` is the one caller of `Save` and
`Restore`: every `q`, every form and the page itself push it, and it pops to nothing when the render
ends, whatever the content left saved and whatever was thrown. So a device may map the two onto a
canvas's own save stack.

**There is no member for a glyph.** The design said a device receives "a glyph, as an outline path,
never as text", and it does: as a `Fill`, a `Stroke` or part of a `Clip`. The interpreter splits the
text render mode into those, so the clip modes need nothing from a device that paths do not already
need. A glyph's `PagePath` is the same instance each time that glyph of that font is drawn, and says
so with `IsShared`, which is what a device caches its own path against. That holds for the first
18 MiB of outline a document's fonts keep, about a million points; a glyph past that is handed over
unshared, each time anew.

**It is a class and not an interface**, so that shadings, patterns, blend modes and transparency
groups can arrive as `virtual` members whose base body says the device cannot draw them.
`DecodeImage` was the first of that kind, the three `Try…` members for shadings and patterns
the next, then `TryBeginGroup` and `EndGroup`, and `DecodeComponents` the last so far. An interface could only do that with a default member, which
the netstandard2.1 runtime kept for Unity does not take.

The line cap, the line join and the fill rule are `XLineCap`, `XLineJoin` and `XFillMode`. They
already say exactly this, and three more enums saying it again would have been three more to keep
in step.

## What crosses the seam

- `PagePath` is immutable: `Verbs` and `Points` as spans, cubic curves only, `re` as four lines and
  a close. `PagePathBuilder` is public because a `PageGlyphSource` builds outlines with one. It is
  not `XGlyphOutline`, which promises points already scaled to a type size.
- `PagePaint` is red, green, blue and alpha, each from 0 to 1. The alpha is `/ca` for a fill, a
  filled glyph and an image, and `/CA` for a stroke.
- `PageStroke` is the line state, every length in the path's own coordinates. The dash pattern is
  always an even number of lengths: a pattern written with an odd number is handed over twice,
  which is what repeating it means, and one that is all zeros is a solid line.
- `PageImage` is finished samples: `Rgba32`, or `Alpha8` for a stencil mask that is painted in the
  paint's colour. **A device never draws encoded data.** It decodes a JPEG *for* the core, through
  `DecodeImage`, and the core applies the masks to what comes back. The other way round, a JPEG
  crossing the seam with its masks beside it, would have made every device compose a soft mask
  for that one case. What comes back is RGB and not the JPEG's own components, because a codec
  turns a CMYK JPEG to RGB itself. So the core applies a JPEG's `/Decode` array and colour key to
  that RGB only where the RGB is the image's own components: a JPEG of one component or of three.
- **A JPEG of four components is asked for its samples as they are stored** (#482), through
  `DecodeComponents`, which answers a `PageImageComponents`: four bytes a sample, after the
  transform out of YCCK and with an Adobe inversion left in, which is what a `/DCTDecode` filter
  puts out. It is asked only where the image's space has four components and the device's RGB
  would not be what the file means (`PageImages.NeedsStoredSamples`), and before `DecodeImage`.
  A DeviceCMYK JPEG with no colour management, no colour key and the `/Decode` its markers ask
  for is drawn from `DecodeImage` alone, because that RGB is exact and is one decode. The core
  then applies `/Decode`, the colour key and the colour space as to any image of 8 bits, so a
  profile, a DeviceN space and an inverting `/Decode` all mean what the file says. `PageImageComponents` is a type of its own and not a third `PageImageFormat`, because a
  `PageImage` is what `DrawImage` is handed and no device is ever to draw inks. `GuardedDevice`
  and the recorder of a pattern's cell pass the question on, as they do `DecodeImage`. `SKCodec`
  has no way to hand back the four inks, and the last paragraph of the next point says how
  `SkiaPageDevice` gets them. A render given a `PageJpegInkDecoder` asks it before the device (#495).
- **From a device that answers no stored samples, a JPEG's colours come back with any Adobe
  inversion undone.** That is the codec's convention, and `DecodeImage` states it. What follows
  is what the core does with a JPEG of four components where `DecodeComponents` answered null. A JPEG of four components with an Adobe `APP14` marker stores its
  inks inverted, as Photoshop writes them. A PDF reads the samples as they are stored, so a file
  embedding such a JPEG says `/Decode [1 0 1 0 1 0 1 0]` to invert them back, and SkiaSharp
  decodes a cyan one to `rgb(1,255,255)`, which is what Ghostscript draws for that file. The core
  therefore takes that `/Decode` as applied already. It reads the JPEG's markers up to its first
  scan, stepping over each by its length, and reports `UnsupportedFeature` where the two do not
  come together: the marker with the default `/Decode`, which Ghostscript draws near-black and the
  device cyan, or the inverting `/Decode` with no marker. Any other `/Decode`, and a colour key,
  on a JPEG of four components is reported and not applied.

  SkiaSharp inverts every JPEG of four components, marker or no marker, so for a file with no
  marker `SkiaPageDevice` undoes it (#413): it decodes two copies in which a quantisation table of
  zeros makes some components' samples 128, one without black and one without the other three.
  Skia's `R = c * k / 255` then gives each sample to within a level, and the device answers the
  RGB of the inks as they are stored. `DecodeComponents` answers the same samples with no RGB made
  of them, for a file with a marker too (#482). A marker that says YCCK changes one number: the
  three flattened components come out of the transform as 127. The zero table goes in just before the first
  scan under an identifier the file never defines, because a decoder takes a table as it stands
  when the scan starts and a later definition of the same identifier would overwrite it. The
  file's own decode is never made, as its size is in the header and a JPEG has no alpha. A file
  that defines or uses all four identifiers cannot be copied, and is declined and reported as an
  unsupported image.
- **The Skia device reads a JPEG's markers before the codec does** (#425). On Windows x64,
  SkiaSharp 4.x ends the process with an access violation whenever libjpeg-turbo raises a fatal
  error, and nothing catches it. mono/SkiaSharp#5854 fixed this in 4.156.4, 4.157.2, 4.158.1 and
  4.159.0. 4.156.0, 4.156.2, 4.157.0 and 4.159.0-rc.1 were checked and are affected, and 3.119
  never was. The package references 4.156.4 (#445). Linux x64 never crashed on
  the files `CorruptJpeg` makes. So `JpegStructure.IsWellFormed` repeats
  libjpeg-turbo 3.1's fatal checks, and the three in Skia's `SkJpegCodec` (a skipped segment
  longer than the file, a hundredth scan, and whatever libjpeg-turbo raises), and a file that
  fails one is never handed over. Each check is named by its `JERR_` code in the source. It is
  in the Skia package and not the core because the hazard is that codec's, and a device on
  another decoder has no use for libjpeg-turbo's rules. Damaged or short data is only a warning
  there and is still drawn. Four refusals are wider than the codec's own, each because the fatal
  case cannot be told apart without decoding: an arithmetic-coded frame (its decoder calls
  running out of data fatal), a lossless frame, a progressive scan of first DC bits whose table
  and size allow the running DC value to overflow an `int` (above about 67 million pixels with
  an encoder's usual table), and a file cut short inside a segment. A fifth is the coefficient
  memory of a frame read in more than one scan, which libjpeg-turbo keeps whole until the last
  scan, 128 bytes a block (#445). A progressive file of 132 bytes can declare 16384 by 16384 in
  three components, within `MaximumSamples`, and ask for 1.5 GiB. Under a 2 GiB limit a bare
  `SKCodec` decoding it ended the process on Windows with 4.156.0, answered `InvalidInput` with
  4.159.0, and was killed by the kernel on Linux with either, because Linux hands out the memory
  and kills the process when it is touched. So a frame whose coefficients would take more than 1
  GiB, the size of the largest buffer the device decodes into, is refused. That lowers the peak
  and does not remove the crash: any allocation can fail, and no SkiaSharp release helps on
  Linux. The checks came from reading the sources and were confirmed by decoding mutated files
  in child processes, never in the test host: the package now references a SkiaSharp
  that answers `InvalidInput` for the files `CorruptJpeg` makes, so the marker checks could go,
  with the wider refusals they bring; that is left for its own change. The coefficient cap
  cannot go, because Linux kills the process whatever SkiaSharp does.

## The interpreter

`ContentInterpreter` is one render of one page. `Execute` is the only place an operator is told from
another. A form XObject is drawn by the same instance, so there is one state stack and one place
problems are reported; what belongs to a content stream (its resources, the path being built, the
pending clip, the text object) is put aside while a form runs and put back after.

The CTM starts as `PageView.Transform`. There is no second matrix to remember to apply.

A path is painted in the user space of the transform in force at the painting operator, which is
the one the pen is measured in. A point is placed by the transform in force when it is added, so
where `cm` or `Q` changes the transform in the middle of a path, which is not allowed and is still
found in files, the points before the change stay where they were. `PathInProgress` keeps the
points in the user space the path began in: a point added under another transform is taken to that
space as it is added, and the whole path is taken to the painting operator's space once, when it
is painted. **Each point is mapped at most three times, however often the transform changes**:
as it is added, once if the path is re-based, and when it is painted. The first
version rewrote every point already in the path at each change, so 40,000 `q cm l Q` inside one
path, which is 2.5 KB compressed, took most of a minute. A path painted under the transform it
began under, which is every well-formed one, is handed over as the content wrote it.

A transform with no inverse, such as `1 0 0 0 0 0 cm`, has no user space to take a point back to.
A path begun under one keeps its points as written for as long as that transform stays, and when
a point is added under another they are **re-based once**: onto the new transform where it has an inverse,
and onto device space where it does not either. Either base has an inverse, so the path is never
re-based again and the cost stays linear. So `q 1 0 0 0 0 0 cm 0 0 m 10 10 l Q 20 20 l S` draws
the first two points flattened onto one line and the third where the restored transform puts it.
The first fix round kept the points as written for the whole path and then mapped every one of them
through the singular transform, which flattened the third point too (#400). A path painted under
a transform with no inverse is handed to the device in the space its points were placed in, with
the transform of that space, so `0 0 m 10 0 l 10 10 l h 1 0 0 0 0 0 cm f` fills the triangle its
points make rather than a line. **A stroke painted under such a transform paints nothing**, and
reports nothing: a pen is a width in user space and the transform leaves it none, which is what
Ghostscript and pdf.js draw, so `10 w 20 50 m 80 50 l 1 0 0 0 0 0 cm S` leaves the page blank.
The fill and clip of the same path stand, and `B` still fills. `PathInProgress.ToPath` changes nothing
and can be asked again. `W` and `W*`
are remembered and applied after the painting operator that follows, which is the order
ISO 32000-1 8.5.4 gives.

**Text is laid out here, not in a device and not in a font.** A shown string is split into codes,
one byte for a simple font and two for a composite one. Each code advances by the PDF's own width,
then character spacing, word spacing after the single byte 32 and nothing else, and horizontal
scaling. The widths are `/Widths` from `/FirstChar` with the descriptor's `/MissingWidth`, or the
descendant's `/W` and `/DW`. A font program's own advances are never read.

Those widths are thousandths of text space, with one exception. **A Type 3 font's `/Widths` are in
glyph space, and its `/FontMatrix` takes them to text space** (ISO 32000-1 9.6.5): 50 under a
matrix of a hundredth is half an em. A Type 3 glyph is drawn by running its `/CharProcs`
stream under the same matrix (#381), and `page-rendering.md`, item 11, has the rules.

A composite font whose CMap is `Identity-V` is set down the page (ISO 32000-1 9.7.4.3). Each glyph
is drawn with its position vector on the pen, and the pen then moves by the vertical advance plus
character spacing, with no horizontal scaling. `VerticalMetrics` reads both from the descendant's
`/W2` and `/DW2`; where they say nothing the advance is -1000 and the vector is half the CID's
horizontal width across and 880 up. A number in a `TJ` array moves the pen down rather than back.

The clip modes gather glyph outlines in device space and narrow the clip to them all when the text
object ends. **The clip is narrowed only where at least one glyph had an outline.** A text object
that set a clip mode and showed nothing, or whose font cannot be drawn, would otherwise clip away
the rest of the page.

A stroked glyph's line width is a length in user space and its outline is not, so one of the two
has to be taken to the other. Where the outline's space is user space scaled the same in every
direction, the line state goes to the outline: the width, the dashes and the phase are divided by
the scale, and the device is handed the glyph's own shared `PagePath` under the glyph's matrix, as
it is for a fill. That is all text not stretched by `Tz` or by a text matrix that scales x and y
differently. For such stretched text the pen is an ellipse in the outline's space, which a
`PageStroke` cannot say, so the outline is copied into user space and that path is not shared.

## Shadings and patterns

**A shading or a pattern is something to paint with, not something to draw.** It crosses the seam
as a `PageShader` inside a `PageShaderPaint`, and the three operations that take a paint each have
a twin that takes one: `TryFill`, `TryStroke` and `TryDrawStencil`. That covers every use. A path
filled or stroked in a pattern is the first two. A glyph is a path, so it is the same two, and its
outline is still the shared instance. A stencil mask painted in a pattern is the third. `sh` is a
fill of everything the interpreter draws into, under whatever the clip leaves, so it needs no
member of its own.

**The shader has its own transform, and it is not the path's.** `PageShaderPaint` holds the
shader, a transform from the shader's coordinates straight to device space, and the alpha. A
pattern's `/Matrix` is over the default space of the content stream that names it: the page's
space, or the space a form began in. It is not over what `cm` has made of that space since. So
the interpreter keeps the space each stream began in beside its resources, and a pattern's
transform is its matrix followed by that. For `sh` it is the transform in force. A device is
handed two transforms and has no rule to remember.

**The device learns no PDF.** These are all resolved in the core, and none reaches a device:
`/Function`, `/Domain`, `/ColorSpace`, `/BBox`, `/Background` as an entry, a pattern's `/Matrix`,
`/PaintType`, `/XStep`, `/YStep` and the shading type number.

| shader | what it is |
|---|---|
| `PageAxialShading` | Type 2. `Start`, `End`, `Stops`, `ExtendStart`, `ExtendEnd`, `Background`. |
| `PageRadialShading` | Type 3. Two centres and two radii, and the same four as an axial shading. |
| `PageMeshShading` | Types 1 and 4 to 7. `Points`, three a triangle. `Colors`, three bytes a point. `Bounds`, `Background`. |
| `PageTiling` | A tiling pattern. `Cell`, a `PagePicture`. `Tile`, the rectangle that repeats. |

The hierarchy is closed: the constructors are internal. `PageShader.IsShared` says the instance
is handed over each time the content paints with the same shading or pattern, as
`PagePath.IsShared` does for a glyph, and a device keeps what it builds from one.

**Stops.** A gradient's function, its `/Domain` and its colour space are in its stops. The first
is at 0 and the last at 1. There is a stop at each end, and one either side of every place the
function may jump or turn a corner: a stitching function's `/Bounds`, and the samples of a table.
Two stops at one offset are a hard edge. Between those, a stretch is halved wherever the colour
at its quarters and its middle is more than one part in 255 off the straight line, eight times
at most. So an exponential function of exponent 1 is two stops, and a stitching of three such that
each jump to the next is six.

**Long functions.** A function hands on at most 16,384 places it may jump, sixteen for each of the
thousand repeats the library's own writer puts in one shading, and a gradient has at most 32,770
stops, one either side of each of those and one at each end. A function with more is drawn from
32,770 colours evenly spaced over the whole domain, and `LimitReached` is reported, as it is where
the stretches that bend need more stops than are left. Following the first of the places, as was
done, drew the rest of the gradient in whatever colours it happened to be halved at. A sample
table of more than 16,384 samples is usually a smooth curve. Unless its samples say otherwise,
1,024 of them are handed on, the halving finds the rest, and nothing is reported. A gradient that
comes to more than 256 stops loses those that lie on the line between their neighbours to within
one part in 255, so that a smooth table of a thousand samples is a few stops, and a mesh, which is
cut along every stop, is cut no more than it has to be.

**Many stops on the Skia device.** Skia's rasterizer compares each pixel with every stop, unless
the stops are evenly spaced: 4,096 uneven stops took 310 ms over two million pixels, and even ones
12 ms. It also takes stops for evenly spaced where each step is within 1/4096 of the mean, which
every step of a few thousand stops is, and so draws them in the wrong places. So a gradient of
more than 512 stops is handed to Skia as a table of even ones, sixteen for each stop and at most
65,536. A hard edge is blurred over one step of the table. The price is that Skia copies the table for
each paint: about 2 ms for the longest, however small the area painted.

**Extension is per end.** `ExtendStart` and `ExtendEnd` are separate, and where an end is not
extended the shader is transparent beyond it. Skia extends both ends or neither, so the Skia
device gives an end that is not extended a second, transparent stop where its first is. A radial
shading needs more. Two circles of it may pass through one point, a PDF paints the later of them
that it paints at all, and Skia paints the later whether or not it lies past an end. So where an
end is not extended the Skia device lays the gradient over itself run backwards.

**`/BBox` and `/Background`.** The core lowers a shading's `/BBox` to a save, a clip and a restore
round the call. `/Background` is a property of the shader a pattern paints with, and null in the
shader `sh` paints with, which ignores it. It is on the shader and not painted first by the core,
because under an alpha below 1 a background painted on its own shows through the shading. The
Skia device composes the two into one shader, so the alpha applies once. Both are clipped to
`/BBox`, which is what Ghostscript does.

**Meshes.** A patch of type 6 or 7 is cut 8 by 8 and each cell into two triangles. A type 6
patch's four inner control points are worked out from its edges. A type 1 shading is its function
on a grid of 64 by 64 over `/Domain`, under `/Matrix`. A device blends colours across a triangle
in RGB, 8 bits a channel. Where a mesh has no `/Function`, a patch's grid is blended between its
corners in the colour space's components, as ISO 32000-1 8.7.4.5.5 and 8.7.4.5.7 blend in the
shading's colour space. An Indexed mesh's vertex is looked up as it is read and blended in the
base space, as Ghostscript does, because halfway between two indices is not a colour between
theirs. In DeviceGray and DeviceRGB, or an Indexed space over either, RGB across a triangle is
that blend, and a vertex keeps its colour alone. In any other space (a tint transform, Lab,
DeviceCMYK) a vertex keeps its components as well, and a side of a triangle whose colour halfway
along is more than one part in 255 from halfway between its ends is cut there, and the triangle
into two, three or four pieces. Each piece is cut again, at most `MaximumSplits` (5) times.
Whether a side is cut depends on its two ends alone, so the triangles either side of it cut it
alike. They can still disagree where one has reached `MaximumSplits` or the split budget, and a
colour that bends and comes back to halfway is not seen.

Cutting never takes the room of a triangle still to be read. Before a mesh is read, the most
triangles its data can hold is worked out from its length: one per vertex of type 4, two per
vertex of type 5, and 128 per patch of the shortest kind. What that leaves of `MaximumTriangles`
is what cutting may add, and each triangle read may take an even share of what is still left.
So a mesh that draws in full without cutting still draws in full, each part at least as close as
its corners blended in RGB. The pieces count against the render's shading work too, and each
colour of a Separation or DeviceN against its tint work. Where a
mesh has a `/Function`, a vertex carries the function's input. The input runs
in a straight line across a triangle, so the triangle is cut along the lines where the input is
that of one of the function's stops. A hard edge of the function is then a hard edge across the
triangle.

**Padding.** Each vertex of a triangle mesh, type 4 with its flag and type 5 without, is padded to
a whole byte, as ISO 32000-1 8.7.4.5.5 and 8.7.4.5.6 say and Ghostscript and PDFium read it. A
patch of type 6 or 7 is not padded. The standard says nothing of a patch, pdf.js and PDFium read
patches unpadded, and Ghostscript pads each one. This follows the two, and all three agree
wherever a patch's data ends on a byte.

**Functions are read once a render.** `RenderContext.Functions`, a `FunctionReader`, keeps each
function by the identity of its dictionary, so every shading and every stitching that names one
shares a single instance. A stitching whose 256 pieces each name the stitching below it, four
deep, is five objects to read and not four billion. A function that cannot be read is kept as
that too, with the problem and the reason it was reported with, so a stream that fails to decode
is decoded once however many shadings name it, and each shading that names it is reported with
that reason under its own name (#436). A stitching is the exception: it may fail for where it was named, too deep, and is read
again where it is named next, while what it is made of stays kept. Each function also finds its
breakpoints once, the inputs where it may jump that a gradient puts stops either side of, and a
stitching looks up only those of each piece's that land inside the piece, so the search is as
long as the functions are many and not as long as the paths through them. Each function knows its `Cost`, the most work
one evaluation can be: a step of a calculator program, a sample of a table or an output each count
one, and a stitching counts one for each halving of its pieces, which is how it finds the one to run. `RenderContext.ShadingWork` is charged that cost for every colour found through a function,
64 for every triangle of a mesh and 256 for every stop of a gradient, across every shading of the
render. The charge for a stop is for what it keeps: at the most, some 524,000 stops, and a device's
tables of them. A breakpoint costs 16 each time a stitching looks at it in a piece, and 16 more where
it is kept: none lands inside a piece of no length, but all of them are looked at. A tint transform's
evaluations are charged to `RenderContext.TintWork` instead, a budget as large, so that neither
spot colours nor shadings can spend what the other is drawn with. It also holds the bytes
the render decodes from the streams of functions and meshes, 128 MiB. Each stream is decoded only
as far as it can be read: a sampled function to its table's size, a calculator program to one
byte past 64 KiB, and a mesh to three whole vertices for each triangle it may be drawn as. Every
table a render keeps was charged against those bytes, so they bound what is held as well: a
table past them is not read again later but reported and skipped. The two budgets stop
different things (#436). Once the work is spent, the shading being read is not drawn, and no
shading is read after it. Once the bytes are spent, no stream is decoded, so a function or a mesh
not yet read is reported and not drawn; a shading that decodes nothing, such as one with an
exponential function or one whose function was read already, is still drawn. Neither budget
grows with the page: no real page has been seen to reach either, and both are far past one.

**A tiling cell is recorded by the core.** `ContentInterpreter.Record` runs a content stream
through an interpreter of its own onto an internal `PictureRecorder`, and answers a `PagePicture`:
device calls, kept, in the pattern's own coordinates. `PagePicture.Replay(device, transform)` makes
them again. The nested interpreter has its own device, state stack and surface, so `sh` in a cell
fills the cell. It shares a `RenderContext` with the render it is part of: the diagnostics, the
fonts, the limits on content that draws content, the content already parsed and the shaders
already read. Recording in the core means a device holds no handle the core has to manage, and a
test reads a cell with no imaging dependency. A soft mask's group (#383) is recorded by the same
function. A transparency group drawn by `Do` is not: see [Transparency](#transparency).

**A device repeats one rectangle.** `PageTiling.Tile` is the cell's `/BBox` corner with the steps
as its size. A negative step tiles as its size does. Where a step is shorter than the cell, the
neighbouring cells that reach into the tile are replayed into the picture, and the whole is
clipped to the tile. So a device needs no notion of overlap. The neighbours are replayed from
the one furthest back, and the tile's own cell last, so where overlapping cells paint different
colours, the tile's own cell is on top. ISO 32000-1 8.7.3.1 leaves that order undefined, and
Ghostscript stacks overlapping cells in a different order, so such a pattern draws differently
there (#436).

**An uncoloured pattern's colour is in the picture.** The cell is recorded from a graphics state
whose colours are the tint, and every operator that sets a colour is passed over. One recording
is kept for each colour a pattern is painted in.

**A pattern colour space** is `/Pattern` or `[/Pattern base]`, as a `PatternColorSpace`. Selecting
it sets the pattern that paints nothing, which is not reported. A pattern name the resources lack
paints nothing and is `MissingResource`.

### A device written before these

It overrides none of the three, and the base answers false. `PaintRouter`, which is the one place
a paint becomes a device call, then reports `UnsupportedFeature`, with the subject `sh` or
`/Pattern`, and calls the solid `Fill`, `Stroke` or `DrawImage` in one colour that stands for the
shader. For a gradient that is the mean of its stops. For a mesh it is the mean of its corners.
For an uncoloured tiling it is the tint, and for a coloured one the mean of the colours its cell
paints with. A device may also answer false for one kind of shader and true for the others.
`PagePicture.Replay` does the same for a shader call the device answers false to, and answers
false itself.

### Limits

Each is reported once, as `LimitReached` unless it says otherwise, and what could be read is
drawn.

| input | limit | past it |
|---|---|---|
| Sampled function table | 16 MiB by `/Size`, outputs and `/BitsPerSample`, asked before the stream is decoded. 8 inputs. | The function is not read. A stream shorter than its `/Size` is `InvalidValue`. |
| Function nesting | 8 deep, counted where a function is named, though it was read where it nests less. A function made of itself is caught by its reference. 32 inputs or outputs. | The function is not read. |
| Functions read | 4,096 dictionaries a render. One named again is not read again. | The function is not read. |
| Calculator program | 64 KiB, braces 32 deep, a stack of 100. | Not read. A program that runs off its stack, divides by zero, or takes the root or the logarithm of a number out of range answers zeros and is not reported. |
| Shading work | 2^27 for a render: a function's `Cost` for each colour, 64 for each triangle, 256 for each stop of a gradient, 16 for each place a function may jump. About a second of the longest calculator program, or two million triangles. | The shading being read, and every one after it, is not drawn. |
| Tint work | 2^27 for a render, apart from the shading work: a tint transform's `Cost` for each Separation or DeviceN colour worked out. | That colour, and every one after it in either family, is black and reported, `LimitReached` with the family as its subject. Shadings are still drawn. |
| Shading bytes | 128 MiB decoded for a render from the streams of functions and meshes, which bounds the sample tables kept: eight of the largest. Each stream is decoded no further than it can be read. | No stream is decoded: a function or mesh not yet read is not drawn. A shading that decodes nothing is still drawn. |
| Places a function may jump, and gradient stops | 16,384 and 32,770 | The gradient is drawn from 32,770 evenly spaced colours, or from the stops there were room for. |
| Pieces of stitching functions | 1,048,576 in a render, counted for each function that names them, since many may name one array. | The function is not read. |
| Mesh | 262,144 triangles | Reading stops and what was read is drawn. A lattice whose rows are longer than its data is `InvalidValue`. |
| Cells and forms | Counted together by `FormVisits`: once at a time, 32 deep, 4,096 in all. | The pattern paints nothing. This is what stops a cell that paints with its own pattern. |
| One picture | 65,536 device calls | The rest of the cell is not recorded, but for the restores that keep it in balance. |
| Overlapping cells | 16 copies in one tile | Each tile is drawn from one cell. |
| Tile size on the device | A step of a quarter of a pixel | The pattern is painted as one colour. Not asked inside a cell, whose size on the device is not known there. |
| `/XStep`, `/YStep`, `/BBox` | A step of zero, or a box with no area | `InvalidValue`. The pattern paints nothing. |
| Shader transform | Not finite, or with no area | `InvalidValue`. Nothing is painted. |
| Shaders kept | 1,024 shadings and 1,024 patterns, 32 colours of one uncoloured pattern | The shader is read again each time, and `IsShared` is false. Not reported. Reading it again draws on the shading work, so a shading past those kept and painted without end is bounded too. |

The calculator language has no loop and no procedure call. `if` and `ifelse` are compiled to
jumps forwards, so one evaluation runs each instruction at most once.

### What was left out

- **`/Order 3` in a sampled function** is read as 1, and reported as `UnsupportedFeature`, subject
  `/Order`. A cubic spline between samples is not computed.
- **The order overlapping cells stack in.** Where a step is shorter than the cell, each tile is
  drawn with the tile's own cell over the neighbours that reach into it. The standard does not say
  which of two overlapping cells is on top, and Ghostscript stacks them differently, so where cells
  overlap the two can disagree.
- **A shading pattern's `/ExtGState`** is not applied. It is reported, subject `/ExtGState`.
- **Exact patch colours.** A patch is a grid of flat triangles, so its colours are bilinear
  between its corners across each cell and not across the curved surface. The cut is always 8 by 8,
  whatever the patch's size on the device.
- **Colour interpolation in the shading's own space.** An axial or radial ramp's stops and a
  type 1 grid's colours are blended in RGB. A mesh with no function blends in its own space, as
  above, to within one part in 255 where its triangles to spare allow.
- **A tile-by-tile fallback** for a device that draws no shaders. Such a device paints a tiling
  pattern in one colour.
- **Public constructors for the shader types.** A device's own tests take a shader from a render.
- **A sharp tile under a turned matrix, in the Skia device.** Skia repeats a picture of one tile,
  drawn once at the device's resolution, and resamples it where the pattern's matrix turns it. Its
  edges are then soft. Drawing each tile as paths instead leaves seams between tiles that are
  meant to join, so it was not done.

## Transparency

Blend modes, transparency groups and soft masks (#383), which were reported and drawn as Normal,
piece by piece and unmasked.

### The seam

```csharp
virtual bool TryBeginGroup(PageGroup group);
virtual void EndGroup();
virtual bool TryDrawGroup(PageGroup group, PagePicture content, XMatrix transform);
```

Everything drawn between a `TryBeginGroup` that answered true and its `EndGroup` is drawn apart
from what is under it, and laid onto that once. `PageGroup` says how: `BlendMode`, one of the
sixteen of ISO 32000-1 11.3.5; `Alpha`; `IsIsolated`; `IsKnockout`; `SoftMask`, or null; and
`Bounds`, a rectangle of device space nothing in the group is drawn outside of, or null. The clip
in force bounds the group too. Saves inside a group are restored inside it, and groups nest.

`PageSoftMask` is a `PagePicture` and where it lies: `Group`, `Transform` to device space,
`Kind` (alpha or luminosity), the `Backdrop` colour a luminosity mask's group is drawn over, and
`Transfer`, the transfer function as a table of 256, empty for none. A device draws the picture
and takes the mask from it, so the core still holds no rasterizer.

**A device that answers false has begun nothing**, and `EndGroup` is not called for it. The base
answers false to every group. A device that throws from `TryBeginGroup` has declined the group
too, and what it threw is reported as `OperatorFailed`.

**`TryDrawGroup` hands over a group with everything it draws**, as a picture and the transform to
replay it under. It is for the groups a device cannot compose while their content is drawn
through it once, which the next section names. A device that answers true has drawn the group.
One that answers false has drawn nothing, and the group is begun and ended round its content
instead. The base answers false. A device that throws has its exception reported as
`OperatorFailed`, and the group is not drawn again.

### One mechanism for three features

**A blend mode and a soft mask belong to each object painted** (11.6.3), and a group of one object
laid down in a mode through a mask is that object painted in the mode through the mask. So
`PaintRouter`, which is the one place a paint becomes a device call, wraps the call in a group of
its own where the graphics state has either: isolated, at alpha 1, because the object's alpha is
in its paint, and bounded by what the call draws. A stroke's bounds reach out by its miter limit.
No paint site in the interpreter knows, and none can forget.

**A form with `/Group /S /Transparency` is a group of everything it draws** (11.6.6). It is laid
down at the nonstroking alpha, in the blend mode and through the soft mask in force at the `Do`,
and its content starts from both alphas at 1, Normal and no mask. Its bounds are the form's
`/BBox` in device space.

**A soft mask is read when `gs` sets it**, with the transform in force then, which is where it
stays whatever `cm` does afterwards. `/None` takes it off, and `Q` puts back the one before. Its
group is recorded once a render by `ContentInterpreter.Record`, as a tiling cell is, under the
form's `/Matrix` and clipped to its `/BBox`, and kept by the mask dictionary. `/BC` is read in the
group's `/CS`, or by its count of numbers where there is none, and is black where it is absent.
`/TR` is evaluated at 256 values.

### Which groups reach the device

**A group laid down opaque, as Normal and unmasked is not composed.** It is the same picture as
its content drawn straight onto the page, unless it knocks out, or is isolated and its content
paints in a blend mode, which would then have the page to blend with. Its stroking alpha is still
set to 1, because that is the page's and not the group's.

**`IsIsolated` is false only where it shows.** Isolation changes one thing: what a blend mode
inside the group blends with. The interpreter looks through the `/ExtGState` of the form's
resources, and of the forms those name, for a `/BM` that is not Normal. A group with none is
handed over as isolated whatever its `/I` says. The search errs towards finding one: a form with
no resources of its own is taken to blend, and so is one whose forms run past 256. It does not
look into Type 3 glyphs or pattern cells.

**The space a group is composed in is `PageGroup.BlendingSpace`** (#494): `Inherited`, or `Gray`
for an isolated group whose `/CS` names a space of one component, DeviceGray, CalGray or an
ICCBased one. Only an isolated group is composed in a space of its own. A group that is not
isolated is composed in the space it is laid down into whatever its `/CS` says (11.6.6), and
Ghostscript draws the same pixels with and without it. A gray group that would otherwise be
drawn straight is handed over as a group that is not isolated, whole, Normal and unmasked, for
which `PageGroup.IsOnlyItsBlendingSpace` is true: a device needs no layer for it, only to turn
the colours painted until `EndGroup` to gray. **A page's own `/Group` is read for its `/CS`**,
which holds whether or not it says `/I` (11.6.6). A gray one is begun as such a group round the
page's content and its annotations. A device that does not compose in a space declines the
group, in `TryBeginGroup` and in `TryDrawGroup`, and is asked for the same group in `Inherited`,
which is reported with the subject `/CS`. A group that was only its space is then drawn straight.

**A space is told by its family, not by how many components it has.** Gray is DeviceGray,
CalGray or an ICCBased space of one component, and RGB is DeviceRGB, CalRGB or an ICCBased space
of three, which is the device's own. An Indexed space has one component and is no gray. In an
output that is not sRGB, a space is resolved to one that converts it into the output, and
`RenderColorSpace.Named` answers the space inside (#622).

**Any other space is not composed in.** An isolated group that names DeviceCMYK, an ICCBased
space of four components, or a space no group may be composed in (Indexed, Separation, DeviceN,
Lab), is composed in the space it is laid down into and reported with the subject `/CS` where it
is composed at all. Drawn straight it is not reported. A page whose group names one is reported
once, from the first thing the page composes: a paint at an alpha, in a blend mode or under a
mask, or a group, the content of a pattern's cell and of a soft mask included, which the render
notes on its `RenderContext` because each is drawn by an interpreter of its own. A page that
composes nothing is the same picture in any space but for the gamut of its colours. "What was
left out" has why.

**A `/CS` that cannot be read is reported and named nothing.** A lazy reference can throw when
it is read. A form's group is read before the form is drawn straight, and a page's group is read
outside any operator, so neither may throw: the render reports `InvalidValue` with the subject
`/CS` (or `/Group` for a page whose `/Group` itself cannot be read), and the form or the page is
drawn as though it named no space, which is how both were drawn before the space was read.

**A device is asked three times at most** for a group in no space of its own. For the group as it is; then, if that is a knockout
group, for the same without knockout, reported as `UnsupportedFeature` with the subject `/K`; then
for an isolated group, reported with the subject `/Group`. Where all three are declined the
state is left as it was and the content is drawn piece by piece, each piece at the alpha, in the
mode and under the mask, and the render reports `UnsupportedFeature` with the subject `/Group`.
That last is what a device written before groups gets, and is what every device got before.

### A fill and a stroke of one operator

**What `B`, `B*`, `b`, `b*` and text rendering modes 2 and 6 paint is one object** (#678, ISO
32000-1 11.7.4.4). The standard puts the two in a group that is not isolated and knocks out, each
painted at its own alpha in the blend mode in force, and lays the group down opaque as Normal. So
the stroke replaces the fill under it, and each is blended with the backdrop once. A stroke at an
alpha of 0 takes the inner half of its width out of the fill. This holds whatever `/TK` says
(11.7.4.4, NOTE 1).

The interpreter asks for the same picture in a cheaper form: an isolated knockout group of the two
painted as Normal and unmasked, laid down in the blend mode and through the soft mask. Only one of
the two is left at any point, so blending it inside the group or with the group is the same. The
group is recorded, offered to `TryDrawGroup`, and bounded by the fill and by the farthest a miter of
the stroke may reach. **Under `/AIS true` the mode and the soft mask stay on each of the two**, because an
alpha is then shape, and says how much of the fill the stroke replaces: both may be left at a point,
and each is blended with the backdrop by itself. The group is not isolated then, unless the mode is
Normal.

**No group is asked for where the fill painted and then the stroke is the same picture:** where the
stroke is opaque, Normal and unmasked, whatever the alpha of the fill is; where one of the two
paints nothing; and directly in a knockout group, text that knocks out included, where each of the
two is an object that replaces what is under it. A stroke of a tiling pattern whose cell is partly
transparent is not opaque. So a page of opaque Normal paint makes the calls it always made.

The standard has a second case, for overprint with equal alphas, whose group paints both at 1 in
CompatibleOverprint and is laid down at the alpha. Overprint is not drawn here, and without it that
is the same picture.

A device that does not take the group is handed the two as they come, each in the mode and through
the mask, and the render reports `UnsupportedFeature` with the subject `/K`. The group holds two
paint calls and no group, so it is not counted towards the depth of groups, as the group of one
object is not. The draws it makes count towards what the Skia device draws inside such groups.

### Groups composed from their content

Two kinds of group cannot be composed from one pass over their content (#383).

- **A knockout group** (11.4.6.2). Each object is composed with what was under the group and
  replaces the objects before it, where a group that does not knock out composes each with what
  the group holds so far.
- **A group that is not isolated, laid down in a blend mode or through a soft mask** (11.4.8).
  It is drawn over a copy of what is under it, and what is laid down is its own colour with that
  copy taken out again. That takes the content drawn over the copy and drawn on nothing.

`PageGroup.IsComposedFromItsContent` is true for both. The interpreter records such a form with
a `PictureRecorder` of 262,144 calls in place of the device, the form's `/BBox` clip first, and
offers the picture to `TryDrawGroup`. The mask's work is spent as for any group. A device that
declines is asked the three times above, and the picture is replayed between the two calls. A
device that begins no group at all has the form run again piece by piece.

**An object of a knockout group is one paint call of its content, or one group it holds.**
Inside a knockout group every form that is a group stays one, even laid down opaque as Normal,
because drawn straight its pieces would each be an object and knock one another out.

**Shape and opacity cross the seam as three flags, and show only in a knockout group** (#493).
An object erases what a knockout group holds where it has shape, and by as much, and is then
added at its opacity (11.3.3). For most objects the shape is whole wherever the object paints.

- `PageImage.AlphaIsOpacity` is true for an image whose alpha came from a soft mask (`/SMask`,
  or a JPX file's opacity channel under `/SMaskInData`). Such an image has shape over its whole
  rectangle. A stencil's or a colour key's alpha is shape, and the flag is false.
- `PagePicture.IsOpaque` is false for a picture that paints anything at an alpha, through a
  mask, or from such an image. A device reads it of a tiling pattern's cell: the cell's shape
  is where it paints, and its alpha is opacity (11.6.7).
- `PageGroup.AlphaIsShape` is `/AIS true` (11.6.4.3). Inside a knockout group the interpreter
  hands an object painted at an alpha or under a mask with `/AIS true` to the device as a group
  of one object that carries the alpha, the mask and the flag, with the paint at alpha 1. A
  form that is a group carries the flag on its own group. Under `/AIS true` an image's
  `AlphaIsOpacity` is false as well. Outside a knockout group shape and opacity multiply into
  one alpha, so nothing changes there and no group is made.

**The glyphs of one text object knock one another out** (`/TK`, 11.7.4.2, true by default).
From the first glyph shown in a blend mode, at an alpha or through a soft mask, the interpreter records the text
object's glyphs with a `PictureRecorder` and tests each glyph's device bounds against the ones
before it. At `ET`, or at the first operator that saves, restores or paints anything else, the
picture is drawn. Where no two bounds overlapped it is replayed as it is, which is what the
glyphs would have been. Otherwise it is offered to `TryDrawGroup` as a knockout group, isolated
unless a glyph blends. A device that declines has the glyphs as they came and the render
reports `UnsupportedFeature` with the subject `/TK`. Opaque Normal text, invisible text
and `/TK false` are never recorded. A glyph filled and stroked (`Tr 2`) is two objects,
so its stroke replaces its fill under it.

**Each thing a Type 3 glyph paints is an object of that group** (#511), so two parts of one glyph
that overlap replace one another as two glyphs do, which is what Ghostscript draws for a glyph
that begins with `d0` and for one that begins with `d1`. A form that is a group is one object,
and so is a text object inside a glyph. A glyph is recorded whole or not at all: one that draws
more than the picture has room for is taken back out of it, the glyphs before it are drawn, and
it and those after it are drawn as they come. A glyph that sets an alpha or a mode of its own, in
text that is opaque and Normal, is not recorded, and Ghostscript does not knock it out either.

Recording begins at the first such glyph, so the
glyphs the text object painted before it are already on the page and cannot be replaced: while
text knocks out, the device bounds of each glyph painted outside a recording are kept as one
rectangle, and a recorded glyph that may lie over it is reported as `UnsupportedFeature`, subject
`/TK`. "What was left out" says why every text object is not recorded from `BT`. A recording that overflows the picture, which the limit
on glyphs below keeps from happening, is reported as `LimitReached`, subject `/TK`.

**A group inside a recorded one is not recorded apart.** The recorder keeps it as a call that
holds a picture of its own, which is how every picture keeps a group now, and `Replay` offers
it to `TryDrawGroup` first. So a knockout group inside a tiling cell or a soft mask reaches the
device whole as well.

**A group that draws more than the recorder keeps is run again** and composed as it is drawn,
which is what happened before, and the render reports `LimitReached` with the subject `/Group`.
A form that is run twice reports each of its own problems twice, counted on the one entry, and
the forms the first run entered are taken back off the count `FormVisits` keeps.

**The recorder decodes through the device the guard was sending calls to.** The render's decoder
is the interpreter's guard, which sends every call to the recorder while a group is recorded,
so a recorder that asked the guard to decode a JPEG would be asked itself, without end.

### A picture

`PictureRecorder` takes every group and keeps it as one call that holds the group's content as a
picture of its own. `PagePicture.Replay` draws it under the transform it is given, with the
group's bounds and its mask's transform taken through it: offered to `TryDrawGroup` first, and
otherwise begun, replayed and ended. A device is asked the same three times as by the
interpreter (`PageGroup.Draw` is both), and `Replay` answers false where it did not compose the
group as it was. A device that declines all three is handed the content ungrouped. So a tiling
cell and a soft mask may themselves hold groups and masks.

**What a picture loses on replay is counted on the device.** A device replays a cell or a mask
inside its own `TryFill` or `EndGroup`, whose answers say nothing of the picture. So `Replay`
counts each replay that left something out on the device it drew onto, as
`PageDevice.IncompleteReplays`, and the interpreter's guard reports `UnsupportedFeature` with the
subject `/Group` when a call it made raised that count. A device that replays a picture onto a
device of its own, as the Skia device records a cell, calls `NoteIncompleteReplay` when that
device's count has grown.

### The Skia device

A group is a layer: `SaveLayer`, with the alpha and the `SKBlendMode` in the paint the layer is
restored with. All sixteen modes are Skia's own, and its formulas are the standard's.

A group that is not isolated begins as a copy of what is under it (`InitializeWithPrevious`), and
is put back **in place of** that, not over it: the layer is restored with `Src`, or at an alpha
with an arithmetic blender that takes so much of the layer and the rest of what was there. Laid
over what it was copied from, the copy was counted twice wherever it was partly transparent,
inside an isolated group, and the result was too heavy (#481). A group that is not isolated and
is laid down through a soft mask is composed from its content, below, when it is offered whole,
and over its copy as before when it is not.

A soft mask is drawn into a second layer, restored onto the group's with `DstIn`, which keeps of
the group as much as the mask layer has alpha. For a luminosity mask the layer is first filled
with the backdrop, and a colour matrix turns what was drawn into alpha: 0.30 of red, 0.59 of
green and 0.11 of blue. The transfer table is a colour table on that alpha.

`TryBeginGroup` declines two groups: a knockout group, and one that is not isolated and is
itself laid down in a blend mode other than Normal. `TryDrawGroup` composes both.

**A group that is not isolated, laid down in a blend mode or through a mask**, takes four layers.
The outer begins as a copy of what is under the group and is restored in the blend mode, at the
alpha. Inside it a second copy is restored through a runtime blender, `Remove`, which leaves
`colour - copy x (1 - alpha)`: the group's own colour (11.4.8). Onto that second copy the content
is drawn, which gives the colour with the copy mixed in. Then the content is drawn once more on
an empty layer, restored through a second blender, `TakeAlpha`, which keeps the colour under it
and takes the layer's alpha: the alpha of the group alone. The mask multiplies the result. Both
blenders are SkSL, compiled once a process. Where SkiaSharp cannot compile them the group is
declined, and composed isolated and reported as before.

**A knockout group** replays its content in a pass that changes what each paint call does. An
object first erases what the group holds where the object has shape (`DstOut`, at alpha 1), and
is then added at its alpha (`Plus`), which leaves `(1 - shape) x before + shape x alpha x colour`
with the coverage of an anti-aliased edge counted in the shape. An object at alpha 1 is drawn
once. An object that is itself a group is replayed twice: opaque and unmasked into a `DstOut`
layer for its shape, and as it is into a `Plus` layer at its alpha. In the shape pass an image
whose alpha is opacity draws its rectangle, and a pattern whose cell is not opaque paints
through a second shader, built from the cell replayed in a shape pass of its own. A group whose
alpha is shape has its shape layer restored at that alpha and through its mask, so it erases
only so much. Where the knockout group is
not isolated, each object blends with what is under the group and not with the objects before
it, so the content is first replayed to see which blend modes its objects are painted in, and
then once for each mode on a layer of its own, where the objects of the other modes only erase.
Each layer is laid over the copy in its mode. What one mode's layer keeps lies where no other's
does, so the order of the layers does not show.

**A group that is not isolated, as an object of a knockout group that is not isolated either,**
blends with what is under the knockout group (11.4.6.2). The pass that surveys the blend modes
also numbers the objects and notes which are such groups. In the mode layers such a group only
erases. Afterwards each is composed apart: a layer begins as a copy of what is under the
knockout group, the content is replayed with every other object skipped and the group drawn
onto the copy, and a `DstIn` layer keeps the result where the clips that one group is drawn
under let it be. It used to keep it where the group has shape, which its own alpha already
holds, so a group whose alpha is shape was laid down at the square of it (#511). That is two
more replays of the knockout group's content for each such object.

**A gray group is a colour filter on every paint.** While a group whose space is `Gray` is
open, each fill, stroke, image and shader is painted through a filter that turns its colour to
gray before it is blended, so the blend modes inside the group work on grays, as they do in a
gray space. The gray is what Ghostscript makes of a colour painted into such a group, measured
by pixel: the luminance of the linear sRGB colour under D50, 0.2225 of red, 0.7169 of green and
0.0606 of blue, put back through the sRGB curve. Pure red is 130, green 220 and blue 70. In
another output the weights and the curve are that profile's own, and in a soft proof the gray then
goes through the press (#622), which is why `SkiaPageDevice` can be given the colour management. The
filter stays in force for everything inside, a group nested in the gray one included, and is
taken off while a soft mask's own group is replayed. A group that is only its space begins no
layer.

**The clip is narrowed to whole pixels round the group's bounds, with a hard edge**, before any
of those layers begins, and the `/BBox` clip is the first call of the picture. A layer restored
under an anti-aliased clip is mixed with what was there along the clip's edge, and that mixture
would be taken for the group's content.

`SKCanvasSaveLayerRec.Bounds` is not set. With SkiaSharp 4.156.4 a layer begun through
`SaveLayer(in SKCanvasSaveLayerRec)` with bounds drew nothing, so a bounded layer is begun through
`SaveLayer(SKRect, SKPaint)`, and the one layer that needs the record, the copy of what is under
it, has none.

### Limits

| input | limit | past it |
|---|---|---|
| Groups composed one inside another | 8, each soft mask being read counted as one | `LimitReached`, subject `/Group`: the group is drawn piece by piece. A mask is `LimitReached`, subject `/SMask`, and nothing is masked. The group of one object is not counted: it holds nothing. |
| Groups a mask's picture opens | 8, with the groups open where it is set: `PagePicture.Depth` counts the groups of the picture, one inside another, and those of the masks they are laid down through | `LimitReached`, subject `/SMask`, and nothing is masked. It is counted where the mask is set and not where it was read, because a mask kept from an earlier `gs` may be drawn through masks kept before it, and a chain of those would open a layer for every link. |
| A soft mask's group | A form: counted by `FormVisits`, and one picture of 65,536 calls | As a form or a cell past them. A mask whose group sets the mask itself is read once. |
| Soft masks kept | 1,024 dictionaries | Read again each time it is set. |
| Soft mask work | 2^24 calls a render: a mask's calls, and those of the masks its own groups are laid down through, each time something is painted under it | `LimitReached`, subject `/SMask`. What is painted under a mask from there on is drawn unmasked. |
| Forms looked through for a blend mode | 256 for one group | The group is taken to blend. |

| A group recorded to be composed from its content | 262,144 calls, those of the groups inside it counted | `LimitReached`, subject `/Group`: the form is run again and composed as it is drawn. A device that declines knockout then reports `/K` as well. |
| Groups the Skia device composes from their content, one inside another | 2 | The group is declined, composed plainer and reported with the subject `/K` or `/Group`. An object of a knockout group that is itself a group is not counted, only a group begun inside one. |
| Draws the Skia device makes inside groups composed from their content | 2^22 a render | As above, for every such group from there on. |
| Groups that are not isolated, composed apart as objects of one knockout group that is not isolated | 8 | The ninth is composed on nothing, as if isolated, and reported with the subject `/Group`. |
| Glyphs of one text object kept to knock one another out | 32,768, or for Type 3 glyphs as many as draw 262,144 calls | `LimitReached`, subject `/TK`: the glyphs kept are drawn as a group, and the rest of the text object as they come. |
| Glyph bounds of one text object compared | 1,024 | A text object of more glyphs is taken to overlap, and is drawn as a knockout group. |

A device draws each group on a layer the size of the clip, or of the group's bounds, so the
depth is what bounds the layers alive at once. A group composed from its content holds up to
four such layers and draws its content two or three times, and once more for each blend mode
its objects are painted in where it knocks out over a backdrop, which is what the last two rows
bound.

### What was left out

- **`/AIS` on a group composed apart, over an earlier object.** A group that is not isolated, in
  a knockout group that is not isolated either, is laid down at its alpha whether that is shape
  or opacity. Where the alpha is shape and the group lies over something the knockout group
  painted before it, the group ought to blend with what is under the knockout group and leave
  part of the earlier object. It blends with the two mixed, and some of what is under both shows
  through: blue multiplied at a half over green, on red, is (63, 63, 0) and ought to be
  (0, 127, 0). Every such group is reported as `UnsupportedFeature`, subject `/Group`, also one
  that lies over nothing, which is exact. To compose the others exactly, it takes what is under
  the knockout group once more after its other objects are drawn over it, and no layer still has
  that. Ghostscript 10.08 draws (127, 0, 0) whatever `/AIS` says.
- **`/AIS` in a blend mode, over an earlier object.** The objects of one blend mode share a layer in
  a knockout group that is not isolated. Where an alpha that is shape leaves part of the object under
  it, the two are mixed on that layer and then blended, where each ought to be blended by itself: a
  black fill under a white stroke at a half, in Difference over half gray, is black and ought to be
  half gray (#678). It takes a layer for each object. Every object painted so is reported as
  `UnsupportedFeature`, subject `/Group`, also one that lies over nothing, which is exact.
- **Glyphs painted before the first that knocks out.** An opaque glyph shown before the first
  translucent one in the same text object is drawn as it comes and is not replaced by a later
  glyph over it. ISO 32000-1 9.3.8 has it replaced. Reported, as above, and declined (#511),
  because no other renderer replaces it: blue at a half over an opaque red glyph is
  (127, 0, 128) here and in Ghostscript 10.08, and within 2 of that in PDFium 161 and MuPDF.
  Recording every text object would also cost a page of 5,800 glyphs 45 ms where it takes 21 ms.
  An opaque Type 3 glyph shown first is drawn the same way and is not reported, because where it
  painted is not kept.
- **Text knockout past what is kept.** A text object of more than 32,768 glyphs, or whose Type 3
  glyphs draw more than 262,144 calls, knocks out among those kept and is reported.
- **A `d1` glyph of several parts with `/TK false`.** Its parts are laid one over another at the
  alpha. Ghostscript paints such a glyph once, as a mask, so its overlaps are no darker than the
  rest of it. Not reported.
- **The `/K` of a soft mask's own group.** A mask's `/G` is recorded as its content is drawn,
  so two objects of it that overlap are composed one over the other whatever its `/K` says.
  Ghostscript does the same. A knockout group drawn inside the mask's group knocks out.
- **Two blend modes at one anti-aliased edge.** Where two objects of a knockout group that is
  not isolated are painted in different modes and share an edge, the pixels of that edge hold
  some of each, composed one after the other. Not reported, and declined (#493): a page of two
  such objects is 0.462 from Ghostscript with 0.0004 of its pixels over 64, inside the tolerance
  of every other knockout page, and exact edges would take a compositor that keeps coverage
  apart from alpha for every pixel, which a canvas does not.
- **An anti-aliased clip round a group composed from its content.** The group's own `/BBox`
  is inside the picture, but a clip path in force where the form is drawn, or the `/BBox` of a
  group nested in a recorded one, still mixes the layers with what was there along its edge. A
  group that is not isolated and is laid down in a blend mode shows a trace of that mode along
  such an edge. Not reported.
- **A CMYK blending colour space (#494).** A group or a page that names a space of four
  components is composed in RGB and reported. Composing in CMYK takes five channels, four inks
  and an alpha, where a canvas layer has four. It could be done as two layers, one of cyan,
  magenta and yellow and one of black, with every colour, image, shading and pattern handed over
  in inks and not in the RGB it is turned to now, and the two put together through the CMYK
  profile where the group ends. That is a second colour pipeline through the interpreter, the
  seam and the device, and the conversion at the end is a lookup in four dimensions for every
  pixel, which a canvas this device does not own cannot be read back for. What it would buy,
  measured against Ghostscript 10.08 under colour management on pages half covered by
  overlapping squares: inks at an alpha are 3.3 from Ghostscript's CMYK group where the same
  page in an RGB group is 0.4, and RGB colours in blend modes are 14.0, most of which is
  Ghostscript taking each colour into the gamut of the CMYK profile and back, which is not
  blending. Without colour management an RGB colour taken to CMYK and back is itself.
- **A group in a space of its own inside a gray group** is gray as well, and its colours are
  turned to gray before they are blended, not after. It shows only where that group paints in a
  blend mode.
- **An ink in a gray group under colour management** is turned to the gray of the sRGB colour
  it was converted to. Ghostscript takes it from CMYK to gray through the profile, which keeps
  what sRGB clips. A page of pure inks multiplied measured 1.59 from Ghostscript, where one of
  mixed inks is 0.32.
- **A soft mask's group that names gray** takes its luminosity from the colours as they are.
- **An annotation's `/BM`, `/CA` and `/ca`.** An annotation's `/CA` is reported, as it was.
- **A shading pattern's `/ExtGState`**, which is still reported.
- **A soft mask kept as pixels.** The Skia device draws the mask's picture again for each object
  painted under it. A paragraph under one mask draws it once a glyph, into a layer the size of
  the glyph.

## Annotations

After the page's content, and unless `PageRendering.Render` was told `annotations: false`, each
entry of `/Annots` that has an appearance is drawn through the Form XObject path (ISO 32000-1
12.5.5). They are drawn in the order listed, each from the graphics state the page began in and
under the clip of the page's box, whatever the content left set or clipped to: the page's save is undone and begun again, so a `W n` outside a `q` in the content does not cut the annotations. The appearance is `/AP /N`, or,
where that is a dictionary of states, the stream `/AS` names. A dictionary of states with no `/AS`
or one that names no state draws nothing. That follows Ghostscript and the PDF reference; pdf.js
instead draws a check box with no `/AS` from its field's value, and this does not. An `/AP`, `/N` or state entry that is present and is not a stream is reported as `InvalidValue`, and an absent one is not.

The box is mapped on to the rectangle by the algorithm of 12.5.5: `/BBox` is taken through
`/Matrix`, and the rectangle that encloses the result is scaled and moved on to `/Rect`. The
interpreter then draws the form with that map as the CTM, and `DrawForm` applies `/Matrix` and the
clip to `/BBox` as it does for a `Do`. A `/Rect` with no area draws nothing and is not reported. An
appearance whose box has no area once the matrix is applied, one with no `/BBox`, and a `/Rect`
that is not four finite numbers are reported as `InvalidValue`, as is a bad `/Matrix`. The form's
own resources are used, and the page's where it has none. An appearance that draws itself is
stopped by `FormVisits`, as any form is. The annotations have a `FormVisits` of their own, begun
when the content is done, so a page whose content entered 4096 forms still has its annotations
drawn. It has the content's limit of 4096 and no more: a page with more than that many
appearance-bearing annotations is outside real use, and the limit is what bounds the work a file
can ask for. Past it the rest are reported once as `LimitReached`.

**The no-zoom and no-rotate flags (bits 4 and 5) are not applied.** The appearance is drawn scaled and turned with the page, and where the view is not at 1 to 1 and upright an annotation carrying either is reported as `UnsupportedFeature`.

`/F` is read as an integer, and a real with no fractional part (`2.0`) is read as the integer it
equals, as viewers do, so a hidden annotation written that way is still hidden.

**`/NeedAppearances` is not applied.** Viewers disagree on a form that sets it: pdf.js makes the
appearances again, PDFium discards the stored ones, and Ghostscript draws them. The stored
appearance of a `/Widget` is drawn, and when the catalog's `/AcroForm /NeedAppearances` is true
and a widget is drawn the render is reported once as `UnsupportedFeature` on `/NeedAppearances`,
so its result is not complete.

**Not drawn:** a hidden annotation (`/F` bit 2), one with the no-view flag (bit 6), and a
`/Popup`. The invisible flag (bit 1) only matters for annotations of a type the viewer does not
know and that have no appearance, so it changes nothing here. The print flag is not read: this is
screen rendering, and a print mode that kept only annotations with bit 3 set was left out, because
no caller has asked for it. A widget with no `/AP` is not drawn. `/MK` is not consulted: a reader
shows an appearance in place of one built from it.

**Transparency is not applied to an annotation.** An annotation's `/CA` below 1 is reported as
`UnsupportedFeature` on `/CA`, and the appearance is drawn opaque. Blend modes are handled as for any form.

**Optional content applies to annotations.** An annotation whose `/OC`, or whose appearance stream's
`/OC`, is switched off is not drawn, as a `Do` of the same form would not be, and nothing is reported.

## Optional content

Content that belongs to a group the render's configuration switches off is not drawn, and is not
reported: a viewer does not report it either (#386).

**What is hidden.** Marked content opened by `/OC /Name BDC`, where `/Name` is in the resources'
`/Properties`; a form or image XObject with an `/OC` entry; and an annotation or its appearance
stream with one. The entry names a group, or a membership dictionary that makes one answer of
several, read as the rest of this section says.

**Hidden content still changes the graphics state** (ISO 32000-1 8.11.3.2). While a hidden sequence
is open the interpreter runs every operator as it always does, and `GuardedDevice.Hidden` turns
`Fill`, `Stroke` and `DrawImage` into nothing. So `q`, `Q`, `cm`, colours, line state, `gs`, text
state and the text matrix, which a show-text operator advances, all take effect, and so does a clip,
which still reaches the device. `Do` and inline images are skipped outright, because neither leaves
anything behind that a later operator could read: a form's state is its own.

**What hidden content still reports.** Anything that would only paint is not reported, because
nothing of it would be drawn: a shading (`sh`), an image, a form and an XObject that is neither. What
changes the graphics state is still reported, a `gs` with a soft mask that cannot be read, a missing
ExtGState or a bad operand, because hidden content changes the state a later visible operator
draws under. Text is reported as visible text is, since it advances the pen and a clipping render
mode needs its outlines.

**A stream of its own starts with nothing hidden.** `RunStream` gives each stream an empty
marked-content stack and zero hidden sequences, and puts the caller's back when it ends. A form
is not entered from hidden content at all, so the rule is reached by the streams that will be run
from a paint: pattern cells, soft masks and Type 3 glyphs. A cell is not part of the marked
content it is painted from. Whether the paint is drawn is decided where it is made, by `Hidden`
on the device, and the cell's own `/OC` sequences are its own.

**Marked content is a stack per content stream.** `BMC` and `BDC` push whether they are hidden,
`EMC` pops, and the device is hidden while any entry on the stack is. A sequence inside a hidden one
is hidden whatever it names, and a hidden one inside a visible one hides only itself.
Three cases a malformed file makes, all decided:

- An `EMC` with nothing open in its stream is reported as `OperatorOutOfPlace` on `EMC` and does
  nothing. In particular a form's `EMC` cannot end a sequence the page opened, because a form has a
  stack of its own.
- A `BDC` or `BMC` never ended is ended where its content stream ends, and reported as
  `OperatorOutOfPlace` on `BDC`. A hidden sequence left open on the page therefore cannot hide the
  annotations, and one left open in a form cannot hide what drew the form.
- An `/OC` that names nothing readable is visible and nothing is said: a name the properties do not
  hold, a property that is not a dictionary, a dictionary written in the content in place of a name,
  an `/OC` entry that is an integer or a name, or a dictionary whose `/Type` is not `/OCG` or
  `/OCMD`. Nothing throws.

**Choosing the configuration.** `PageRendering.Render(…, optionalContent)` takes a
`PageOptionalContent`, null for `/D`. `Configuration` names an entry of `/OCProperties /Configs` by
its `/Name`, the first where two have it. A named configuration is read as `/D` is, and does not
inherit from it: its own `/BaseState`, `/ON`, `/OFF` and `/Intent` apply. `/BaseState /Unchanged` starts from what
`/D` says, the groups' states at the start of a render, and then applies the configuration's own
`/ON` and `/OFF` (Table 101). A `/Configs` entry whose `/Name` is not a string is not a match. If the
properties cannot be read at all, nothing is hidden, one `InvalidValue` on `/OC` is reported and the
answer is kept. A name no entry has is
reported as `InvalidValue` on `/OC`, once, and `/D` is used. `On` and `Off` are group dictionaries,
by identity, switched over whichever configuration is chosen; a group in both is off. A group the
configuration's `/Intent` does not count has no effect on visibility whatever the caller says,
because that is a property of the group and not of its state. `/AS` auto states are not applied.

**How a membership is read.** A group counts only where one of its `/Intent`
names, `/View` where it has none, is among the configuration's `/Intent`, which is also `/View`
where `/D` has none and takes in every intent where it names `/All`. A group that does not count
has no effect on visibility (ISO 32000-1 8.11.2.3 and 8.11.4.3), so it is left out of `/OCGs` and
of a `/VE`, rather than read as on: read as on, `/AllOff`, `/AnyOff` or `/Not` over it would
turn it to hidden. A membership with no group left has no effect, as Table 99 says of one whose
`/OCGs` names none, and an `/And`, `/Or` or `/Not` none of whose operands has an effect has none
either. So a configuration `/Intent` of `[]` makes everything visible, which is what 8.11.2.3
asks. A dictionary whose `/Type` is neither `/OCG` nor absent is not a group, wherever it is
named: by `/OC`, in `/OCGs` or as a `/VE` operand, it makes the membership visible as a whole.
A `/VE` is read 32 deep and 1,024 operands long. An expression any part of which cannot be read, or lies
past either limit, is visible as a whole: a `/Not` over it does not turn it round, so
`[/Not [/Xor …]]` is visible. Every operand is read for that reason, rather than stopping at the
first that decides. `OptionalContent` answers once per membership for one render, keyed by
`ReferenceIdentity`, because a page may name one membership thousands of times and each answer
may cost the whole operand budget.

**Listing the layers** (#431). `OptionalContentLayers.Read(document)` reads `/OCProperties` into a
snapshot a layer panel is built from: `Groups` (each with `Name`, `Intents` and `Dictionary`), `Default`
(`/D`) and `Configurations` (`/Configs`), each configuration with `Name`, `Creator`, `BaseState`,
`Intents`, `IsOn(group)`, the `Order` tree and `RadioButtonGroups`. **A group's identity is its
`Dictionary`**, the object `On` and `Off` compare by `ReferenceIdentity`, and a configuration's is its
`Name`, so what a panel lists goes straight back in. A configuration's states come from `OptionalContent` itself,
through `OptionalContent.For` and `IsOn`, so `/BaseState`, `/Unchanged` over `/D`, `/ON` and `/OFF` mean
here what they mean to a render; `OptionalContentLayersTests` checks that each configuration draws what
its `IsOn` says. `IsOn` ignores `/Intent`, which `OptionalContent` applies on top; compare
`Intents` of the group and the configuration for that. `/Order` follows Table 101: an array after a group is
nested under it, and an array that starts with a string is a label over the rest. Reading is tolerant and
throws on nothing: no `/OCProperties` is an empty model with a default configuration that has every group
on; an entry that is not a dictionary, is not typed `/OCG`, or is named twice is dropped; a `/Configs`
entry that is not a dictionary is dropped; an `/Order` or `/RBGroups` entry naming no listed group is
dropped. An `/Order` array met again while it is being read is ignored, and one is read 32 deep and
10,000 entries long.

## Reading content that is broken

`ContentReader.ReadContent` throws at the first fault and loses every operator of the stream, those
before the fault included. `CParser.ReadContentPastFaults` reads on instead: the operands gathered
when the fault was met are dropped, one byte is skipped where the lexer stopped without moving, and
the reading carries on. The faults are handed back with the position each was met at, so the
interpreter reports each in the order of the content. After 64 faults the rest of the stream is
left unread, because each costs an exception.

A name that is no operator is one of those faults, and is not reported between `BX` and `EX`. It
is content written for a newer reader far more often than it is damage, so it does not count
towards the 64 and has an allowance sixteen times as large.

**Arrays may be written 32 deep inside one another and no deeper.** `CParser` reads each array by
a call inside the one that reads the array it is in, and a stack overflow cannot be caught: content
of nothing but opening brackets ended the process. The limit is in `ParseArray`, so it holds for
`ReadContent` as well, which now throws a `ContentReaderException` where it ran out of stack.

`CLexer.KeepStringBytes` keeps a string's bytes where the lexer would decode it as UTF-16. A string
shown by `Tj` is character codes, and a composite font whose first code is 0xFEFF opens with the
same two bytes as a byte order mark.

## Diagnostics

`PageRenderResult.Diagnostics` holds one entry for each different problem, keyed by its
`PageRenderProblem` and its subject. A problem met again raises `Occurrences`. At most 256 entries
are kept and the rest are counted in `OmittedDiagnostics`, so a page that repeats one bad operator a
million times costs one entry, and one that names a million missing resources costs 256 and a count.

Every operator is run inside a guard that records whatever it throws as `OperatorFailed`. **Two
things pass the guard**: being out of memory, and `UnsetSeamException`, which carries the exception
of a seam that is needed and unset. `PageRendering.Render` throws the seam's own exception in its
place.

What a device throws is caught nearer than that. The interpreter calls the caller's device through
`GuardedDevice`, which records the exception against the operator being drawn and goes no further,
so the clip to the page's box, the clip a text object ends with and the restores a render ends with
are covered as well as the operators are. It also remembers which saves the device made, and a
`Restore` reaches the device only where the `Save` it matches did.

**A page written as several streams is drawn from those that can be read.** One stream of a
`/Contents` array that cannot be decoded is left out and reported as `UnreadableContent`, with the
count, and the others are drawn. `PdfContentStreams.TryGetReadablePageContent` does this for
rendering alone: the text extractor and the image placement reader still give up the whole page
through `TryGetPageContent`, because a reader that answers half of what a page says has answered
wrongly without saying so.

**Transparency the device does not compose is reported and still drawn**, as `UnsupportedFeature`,
so that `IsComplete` is false for a page a viewer would show differently. The subject is `/BM`
for a blend mode drawn as Normal, `/SMask` for a mask not applied, `/K` for a knockout group
composed without knockout and for a stroke laid over the fill of its own operator, `/Group` for a group composed as isolated or drawn piece by piece,
and `/TK` for a text object whose glyphs were not knocked out of one another.
The Skia device composes both kinds, so it reports them only past the limits in
[Transparency](#transparency).
A group that is the same picture drawn straight is not reported, because a producer such as cairo
makes every form a group. [Transparency](#transparency) has the rules.

A page that ends with states still saved is not reported. Many real pages do, nothing was left out,
and the states are restored on the device all the same. A `Q` with nothing saved is reported.

Three limits keep a malformed page from running away, and each is reported as `LimitReached`: a form
is entered at most once at a time, 32 deep and 4096 times in all; `q` is only counted past 256 saved
states; and the 64 faults above. **A form's content is decoded and parsed once in a render**, the
first time it is drawn, and kept by the form's reference until the render ends: twelve forms that
each draw the next twice reach the last some two thousand times inside those limits, and reading
its stream again each time is what such a page cost. Its faults are still reported each time it
is drawn. A fourth is silent: a composite font's `/W` gives widths to four
times as many CIDs as there are and is then read no further, because a `/W` that gives the whole
range one width, run after run, took minutes to read.

## Page geometry

`PageView.Of(page, box, scale, region)` works out where a page lands: the box, `/Rotate`,
`/UserUnit`, the scale and the region, with y turned downwards. It gives the transform the
interpreter starts from and the size in pixels of a bitmap that holds the region. The interpreter
clips to the box before it draws anything. Clipping to the region is the device's caller's, because
a region is a rectangle of the device and a canvas already has one.

A page that states no box with any area is drawn as US Letter, which is what viewers take it to be,
and reported. A box that is asked for and has no area, such as a crop box that misses the media
box, is the media box.

## Images

`PageImages` turns an image XObject or an inline image into a `PageImage`, or reports why it
cannot and answers null. Both kinds take one path: an inline image's dictionary is read by the
document parser and every abbreviation in it, of a key, a device space, `/Indexed` or a filter, is
written out in full first, so the colour spaces never see one. An inline image may name a space of
the `/ColorSpace` resources, and so may an XObject.

**The samples are read where they lie.** `ImageSamples` reads one component at a time from the
unfiltered bytes: 1, 2, 4, 8 or 16 bits, high bits first, each row from a byte of its own. Each
sample goes through `/Decode` to the number it stands for and through the space's `ToRgb`. An
indexed image's default `/Decode` is 0 to 2^bits − 1, so the number an Indexed space is handed
is the index itself, and a Lab image's spreads a* and b* over the space's `/Range`. A space of
one component and up to 8 bits has at most 256 colours, kept in a table of that many by the
sample, and each is worked out once, when a sample first reaches it. Any other image in a
Separation or DeviceN space whose samples fit 64 bits together (components times bits per
component, so up to eight colorants of 8 bits or four of 16) keeps each colour by its samples,
up to `MaximumKnownColours`, worked out when a sample first reaches it and looked up when it
repeats, because each tint transform it saves is work the render is charged for. A tint that no
sample uses costs nothing, so an image of one tint drawn with little work left is not drawn black
for the 255 it does not use. A colour drawn in black because that work is spent is not
kept, so each sample drawn so is reported. A wider image keeps nothing and is charged a tint
transform for every sample, so a large one can spend the render's tint work and be drawn in black
from there on.

**Data that stops short is drawn as far as it goes**: a sample past the end reads as 0, and the
image is reported. Data of less than half the image is refused, so that a few bytes cannot stand
for an image of any size the limit allows.

An inline image's dictionary may nest arrays and dictionaries at most 32 deep. The document parser
reads a nested array by a nested call, so `Parser.ReadDictionary(string, int)` counts the depth
where it recurses and throws past it, and the image is reported. Counting the brackets in the text
instead would refuse a palette written as a binary literal string, whose bytes `0x5B` and `0x3C`
are ordinary colours, and a count that skipped strings could be fooled by text the lexer reads
another way. The bound is only on this path: a document is read as before. Data a filter fails on
is not drawn at all, because the filters throw rather than hand back what they had decoded.

**Each image XObject is decoded once a render.** The interpreter keeps what `PageImages` answers,
keyed by the XObject's reference through `ReferenceIdentity`, so a page that draws one image a
hundred times decodes it once. A failure is kept too, and reported the first time. A stencil
mask is kept like any other image, because what is decoded is its coverage and the fill colour
is applied at each draw. What is kept is bounded at 1 GiB of samples, one image of the largest
size; an image that does not fit is decoded at each draw, as before. An image of at most 1 MiB
is kept against a budget of its own, 64 MiB, so that large images that have spent the first do
not make a small tile decode at every draw (#413). Five draws of a 16 KB Flate
stream that inflates to a 1-bit image of 2^28 samples took 11.9 s and allocated 5.2 GiB in a
Release build, and take 2.5 s and 1 GiB now, which is one draw's. Inline images are not kept,
and nor is an image whose `/ColorSpace` names a space of the resources, because two forms can
draw it with different resources and so in different colours. The first filter is handed a copy
of the stream's bytes, because `/ASCII85Decode` compacts the array it is given in place and the
stream's own bytes are read again by the next render.
Drawing many distinct large images is still paid for once each. What bounds that is
`DecodeLimit` (#398): each filter of an image's chain stops near the samples its size declares, as
`page-rendering.md` sets out, so a stream that inflates to gigabytes costs the image's size and no more.

**An image is refused before anything is decoded when it has more than 2^28 samples.** Its RGBA is
then 1 GiB, which a page of A0 scanned at 400 dots to the inch stays under. A `/Width` and
`/Height` are a few bytes, and past this they ask for more memory than any page warrants, and
soon for more than one .NET array holds.

The masks:

- `/ImageMask` answers `Alpha8`, 255 where a sample decodes to 0, which the interpreter paints in
  the fill colour.
- A `/Mask` that is an image is the same stencil, multiplied into the image's alpha.
- A `/Mask` that is an array is a colour key, compared with each sample as it is written, before
  `/Decode`.
- An image drawn under a mask of another size is scaled to the larger width by the larger height,
  at most 2^28 samples and at most 64 times the larger of the two sample counts. The 64 bites only
  when the two cross, one wider and the other taller, because otherwise the drawn size is the
  mask's own count (a scan's fine text mask over a coarse image is never capped by it). Past
  either limit the mask is drawn at the image's size and `LimitReached` is reported (#413).
- An `/SMask` is the alpha itself and overrides a `/Mask`. Its `/Matte` is taken back out of the
  colours, in RGB: exact for a device space of one or three components, close for the rest.
- A mask finer than the image, in either direction, does not lose its detail: the image is scaled
  up to the mask's size by the nearest of its samples, and the mask is applied at its own size. A
  scan split into layers puts a coarse colour image under a fine mask of the text, and thinning
  the mask to the image would draw the text as blocks. A mask coarser than the image is stretched
  over it. Neither grows the image past 2^28 samples; past that the mask is made the image's
  size. A mask that cannot be read is reported, and the image is drawn without it.

**JBIG2 is a filter like any other too** (#385), `Jbig2Decode`, and `PageImages` has no code for
it: it goes through the path Flate takes, capped at the image's samples, and a damaged stream is
drawn as far as it decoded and reported as `InvalidValue`. `jbig2-decoding.md` has the decoder.

**CCITTFax is a filter like any other** (#385), `CcittFaxDecode` in `Pdf.Filters`, written from
ITU-T T.4 and T.6, so a stream decodes through `Filtering` and `TryUnfilter` as well as here.
`PageImages` calls the decoder underneath it, `CcittFaxDecoder.Decode`, for the one thing the
`Filter` signature cannot carry: what was wrong with the data. Damaged or short data is drawn as
far as it decodes, the image's `/Height` in rows with the rest white, and the damage is reported
as `InvalidValue`; it never reaches the half-the-data refusal above. `/BlackIs1` belongs to the
filter, which answers 1 for black when it is true. The image's `/Decode` then reads those samples
as it reads any others, so such a file says `/Decode [1 0]` to draw its black as black, and
Ghostscript draws one without it inverted too. The decoder's bounds: each row costs at least one
bit, a row is held as its changing elements, and the output is at most 256 MiB. Two conventions
are Ghostscript's, the only encoder whose output the tests were checked against. In Group 3 mixed
coding without end-of-line codes there is no tag bit, and every K-th row is one-dimensional. And
with `/EncodedByteAlign`, an end-of-line code ends on a byte, so it is looked for before the
padding only where `/EndOfLine` is true: four zeros of padding before a white run of 1792,
`00000001000`, look like one.

The first of those is a choice among viewers, not a rule of the standard. T.4 does not define a
tag bit without an end-of-line code and ISO 32000-1 7.4.6 does not either; Ghostscript reads none,
and MuPDF and PDFium read one before every row. Data written one way and declared the other
decodes wrongly in one of the two camps. Truncated data has no agreed drawing either: MuPDF and
PDFium draw the rows it does not hold black, Ghostscript leaves them unpainted, and this decoder
draws them white (and reports it).

**The output is sized by the data and the image, never by `/Columns` alone.** Rows are counted in
`long`: `/Columns` up to `int.MaxValue` is a row of 256 MiB, and every sum of run lengths is a
`long` too, so a column count above 2^30 cannot wrap into a negative changing element. Where
`/Rows` is absent the rows are counted in a first pass and the output allocated once at its final
size, so data that holds no rows allocates none and a 256 MiB result costs 256 MiB, not the
doubling's 504. Viewers decode by `/Columns` and not by `/Width`, so a mismatch is drawn as they
draw it, but `PageImages` refuses an image whose `/Columns` is more than twice its `/Width` and
over 65536, which is what stops 300 one pixel images naming 2 billion columns from allocating
76.8 GiB between them.

**DCT is the one filter the core does not undo.** The filters before it are undone, and the JPEG
that is left is handed to `PageDevice.DecodeImage`, or to `DecodeComponents` where the image is
in a space of four components; one followed by another filter is reported,
because what a JPEG decoder answers is not bytes a filter reads. The JPEG's own size is the image's
size. An image in a space this version cannot resolve is reported and not drawn, rather than drawn
as a block of fallback colour.

**JPX is not a filter either** (#469). A last `/JPXDecode` is handed, with the bytes the filters
before it left, to the render's `PageJpxDecoder`, which answers the codestream's components and the
JP2 file's boxes unapplied; one followed by another filter is reported, as for DCT. `PageImages.Jpx.cs`
applies ISO 32000-1 8.9.5 to that answer and writes the same neutral samples every other image
becomes, so the masks and the device are as for any image. With no decoder the image is reported.
The image cache above keeps, beside each JPX image, how many resolution levels it was decoded
without (`KeptImage.Reduction`), and a later draw that needs more of them decodes it
again and keeps that. `page-rendering.md`, item 15, has the rules and what the decoder is asked.

## Fonts are kept on the document

`PdfDocument.RenderFontCache` holds one `RenderFont` for each font dictionary, keyed by the
dictionary's reference, or by the dictionary itself where it is written in place. A `RenderFont`
holds the widths, the glyph source and the outline of each glyph asked for so far.

What a font cannot do is reported by each render that shows it, not once when it is read: the font
outlives the render, and the second page to use it has to say so as well.

Fonts made with a caller's own glyph sources are kept for that call only.

## Where the other issues plug in

None of these edits `ContentInterpreter`.

| issue | what it adds | where |
|---|---|---|
| #372 colour | Classes derived from `RenderColorSpace`: `ComponentCount`, `ToRgb`, and `InitialColor` where it is not all zeros | `ColorSpaces.Resolve`, the branch on an array's family |
| #373 TrueType | `EmbeddedTrueTypeGlyphSource`, for `/FontFile2`. Built: see the next section | The first branch of `BuiltInGlyphSources.Select` |
| #379 CFF, #380 Type 1 | `EmbeddedFontProgramGlyphSource`, for `/FontFile3` and `/FontFile`, over `PinataLabs.Typography`'s `FontProgram`. Built: `typography-font-programs.md` has the mapping rules | The second branch of `BuiltInGlyphSources.Select` |
| #374 standard 14 | `StandardFontGlyphSource`, which reads `RequiredSeams.FontResolver` only when a glyph is drawn, never for invisible text or extraction. AFM widths are `RenderFont`'s, from `Core14Metrics`, and not the source's. The resolver's face is read by `PinataLabs.Typography`'s `FontProgram`, and a code's glyph is found by name, then by the name's character through the face's `cmap`. Built: `page-rendering.md` item 5 | The last branch of `BuiltInGlyphSources.Select` |
| #491 composite, no program | `SubstituteCidGlyphSource`, which asks the resolver for the family `/BaseFont` names and `FontFallback` for a character that face lacks, and reads both only when a glyph is drawn. The character of a CID is `CompositeEncoding`'s: `/ToUnicode`, or Adobe's table for the ordering. A glyph is a number in the face it came from, so the source answers the face with it (`PageGlyphSource.Choose`). Built: `page-rendering.md` item 5 | The last branch of `BuiltInGlyphSources.Select`, where the font has a descendant |
| #375 images | The bodies of `PageImages.ReadXObject` and `ReadInline`, which answer a `PageImage` or report and answer null. Done: see Images | `PageImages.cs` |
| #376 Skia | `SkiaPageDevice`, derived from `PageDevice`; done | Its own package: `PageView.Of`, then `PageRendering.Render` |
| #383 groups | Done: a form drawn between `TryBeginGroup` and `EndGroup`, or recorded and handed to `TryDrawGroup` where it knocks out or has to be told apart from its backdrop, and a soft mask recorded apart. See Transparency | `ContentInterpreter.Transparency.cs`, `PaintRouter`, and three `virtual` members |

**The font rows hold for a font whose glyphs are outlines, set along x in codes of a fixed
length**: TrueType, CFF, Type 1, the standard 14 and a composite font with no font program. Three
kinds of font were not that when this was written, and each edited the interpreter as well as
adding a source:

- **Type 3.** A glyph is a content stream of `/CharProcs` with its own resources, drawn under
  `/FontMatrix`, that sets its own colour (`d0`) or takes the text's (`d1`). It is not an outline,
  so `DrawGlyph` runs it as it runs a form, under the same nesting limit (#381). `RenderFont`
  reads the font into `Type3Glyphs`, and `BuiltInGlyphSources.Select` never sees it.
- **A CMap other than `Identity-H`.** Its codespace ranges give codes of one to four bytes in one
  string. `ShowString` splits a string by `RenderFont.Codes` since #388, and since #491
  `RenderFont` maps each code to its CID through `CompositeEncoding` before it reads a width, a
  vertical metric or a glyph, so a source is asked for CIDs whatever the CMap. The word-spacing
  rule goes with it: `Tw` is added after a
  code that is the single byte 32 and after no longer code, which becomes a question about each
  code and not about the font.
- **Vertical writing.** A glyph advances down the page by `/W2` and `/DW2` and is placed by a
  position vector, so `FontWidths`, the advance in `ShowString` and the direction a `TJ`
  adjustment moves in all change.

A `PageGlyphSource` is asked for an outline by the character code of a simple font or the CID of a
composite one, and answers it in text space before the type size is applied, where a glyph one em
wide spans 0 to 1. Choosing the glyph, through `/Encoding`, the font program's `cmap` or
`/CIDToGIDMap`, is the source's work. It is public and experimental so that the tests here can set
text with no font file, and so that a caller can supply a kind of font this library does not read.

## Indexed and ICCBased colour

`ColorSpaces.Resolve` answers, for an array that opens with one of these families:

- **`/Indexed`** is an `IndexedColorSpace`: one component, an index rounded to the nearest whole
  number and held between 0 and the highest index. The highest index is held to 0 to 255. The
  lookup table is a string or a stream, and bytes it lacks are zero bytes, reported as `InvalidValue`
  `/Indexed`; spread over the range like any other, each is the low end of its component's range,
  which over Lab puts a\* and b\* at the bottom of `/Range` and not at 0. Each entry is `ComponentCount` bytes of the base, each spread over the base's
  `RangeOf` that component, 0 to 1 for all but Lab, through the base's own `ToRgb`. A base that is itself Indexed, or unsupported, makes the space unsupported
  and drawn in black. An unsupported base has been reported already, and is not reported twice.
- **`/ICCBased`** is an `IccBasedColorSpace` standing for another space. It is the `/Alternate`
  when there is one that is supported, is not Indexed and has as many components as `/N` where
  `/N` is 1, 3 or 4. Otherwise it is DeviceGray, DeviceRGB or DeviceCMYK by `/N`. An alternate
  that cannot stand in is reported, and `/N` is used. With neither, the space is reported as
  `InvalidValue` `/ICCBased` and drawn in black. It is its own class and not the device space,
  because every component of an ICCBased colour starts at zero and DeviceCMYK starts black.
  Everything else is the space it stands for: its `RangeOf`, and its `DrawnIn`, which is what an
  image reader asks when it chooses how to read samples. So a Lab image or JPEG in an ICCBased
  space with a Lab alternate is spread over the Lab `/Range` and drawn as Lab, as the same image
  in the Lab space is. The ICCBased stream's own `/Range` is not read. In a render given colour
  management the space it stands for is a `ManagedColorSpace` over its profile, with what is
  described here as the fallback; "Colour management" below has that.
- **A definition that names itself**, by a reference from its base or alternate back to it, or
  that nests more than eight deep, is reported as `InvalidValue` and drawn in black. The resolver
  keeps the arrays it is inside of and does not follow one into itself.

**How an image reads an Indexed space (#375).** An image's samples are integers, so they are not
passed through `ToRgb`, which takes the doubles an `sc` gives. Resolve the image's `/ColorSpace`
with `ColorSpaces.Resolve`, and when it is an `IndexedColorSpace`, call `Lookup(int index)` with the
sample. It holds an index outside the table to the ends, builds the whole palette on the first
call and answers from it after, so calling it for every pixel costs an array read. `HighValue`
is the highest index there is an entry for. The image's `/Decode` default for an Indexed space is
`[0 2^n-1]`, which makes the index the sample itself. For any other space, pass the samples
scaled by `/Decode` to `ToRgb` as before.

## Separation, DeviceN and Lab colour (#384)

Each was probed against Ghostscript 10.08 with no output intent, and drawn as it draws them
except where this says otherwise.

- **`/Separation` and `/DeviceN`** are a `TintTransformColorSpace`: the tints go through the tint
  transform, read by `RenderContext.Functions`, into the alternate, and every colorant starts at
  its full tint. The alternate is always what is drawn, because a device that draws RGB has no
  plate for any colorant: `/All` needs nothing of its own, and an `/NChannel` space's attributes
  are not read. Each evaluation is charged to `TintWork`, a budget of its own.
- **`/None`**, the colorant of a Separation, paints nothing: `PaintsNothing` on the space makes
  the interpreter's paint `RenderPaint.Nothing`, and an image, a stencil mask filled in it, a
  shading and an uncoloured pattern over it are not drawn. None of that is reported. A DeviceN
  whose colorants are all `/None` is still drawn through its tint transform, because Ghostscript
  draws it. Ghostscript paints a *shading* in `/None` black; ISO 32000-1 8.6.6.4 says nothing is
  painted, and nothing is.
- **A Separation or DeviceN that cannot be read** paints nothing and is reported: too few
  entries, more than 32 names, an alternate that is Indexed, a pattern, a Separation, a DeviceN
  or unsupported (ISO 32000-1 8.6.6.4 allows a device or CIE-based space alone), or a tint
  transform that cannot be read or does not take a tint of each colorant to a colour of the
  alternate. Ghostscript keeps the colour that was set before; this paints nothing, as a shading
  whose function cannot be read is not drawn.
- **`/Lab`** is a `LabColorSpace`: L\*a\*b\* to XYZ under D50, then the sRGB matrix adapted to
  D50 and sRGB's curve, each channel held to sRGB. The `/WhitePoint` is not read, because
  Ghostscript draws Lab relative to its white and the same numbers are one colour under any white
  point. L\* is held to 0 to 100 and a\* and b\* to `/Range`. Within one step in 255 of
  Ghostscript.
- **`/CalGray` and `/CalRGB`** are a `CalibratedColorSpace`: each component is raised to its
  `/Gamma` (default 1), taken to XYZ by `/Matrix` (default identity; for CalGray the white point
  scaled by Y), adapted from the `/WhitePoint` to D50 by the Bradford transform, and finished by
  the step Lab shares (`XyzToSrgb`). The Bradford choice was measured against Ghostscript 10.08:
  von Kries (HPE) and plain XYZ scaling were up to 40 levels off for a D65 file, and Bradford is
  within two. `/BlackPoint` is ignored, because Ghostscript draws a CalGray and a CalRGB the same
  with one. A colour outside sRGB is held to it a channel at a time, and Ghostscript's own
  clipping differs there: it draws the pure green of an sRGB-like CalRGB with red 19. A missing
  or unreadable `/WhitePoint` (X, Y and Z, with Y 1), a `/Gamma` that is not above zero or is not
  one number for CalGray and three for CalRGB, or a `/Matrix` that is not nine numbers is reported
  as `InvalidValue` with the family, and the space is the plain device space. Neither space is
  intent-sensitive and neither goes through a profile of the document's. Drawn into an output
  profile wider than sRGB, they and Lab are held to that and not to sRGB (`page-rendering.md`, item
  14, "CalGray, CalRGB and Lab in a wider output"). An image in one is coloured as a Lab
  image is: a one-component 8-bit image has a table of 256 colours, and a JPEG of one or three
  components is taken back from the device's RGB to its components first.
- **Where Lab bytes are spread** is the one place this follows the standard and not Ghostscript.
  An image's samples and an Indexed table's bytes are spread over `/Range` (ISO 32000-1 8.9.5.2
  and 8.6.6.3, and pdf.js). Ghostscript reads them as ICC's 8-bit Lab, -128 to 127, whatever
  `/Range` says. The two agree only where the range is -128 to 127, which is what the fidelity
  test draws.
- **A JPEG in one of these spaces** is taken back from the device's RGB to its components, one
  or three, and coloured as an image's samples are. Of four or more, the device has made RGB of
  the inks already, and the image is reported as `UnsupportedImage` and not drawn.

## Colour management (#472)

`page-rendering.md`, item 14, says what a caller sees and why the engine is a package of its own.
This is how the interpreter is put together for it.

**The seam.** `PageColorManagement.CreateConverter(PageColorProfile, PageRenderingIntent)`
answers a `PageColorConverter`, or null, or throws, and the last two mean the same.
`PageColorConverter.Convert(ReadOnlySpan<float> components, Span<float> rgb)` takes a run of
colours one after another, each as many numbers from 0 to 1 as the profile has components, and
writes three numbers for each. `PageColorManagement.DefaultCmykProfile` is a virtual that answers
null. `PageColorProfile.TryRead` checks a header and nothing else: 128 bytes at least, `acsp` at
36, a size that fits, a class that is not a device link or an abstract profile, and a data colour
space of `GRAY`, `RGB ` or `CMYK`. All four types are experimental. The management object is the
last optional argument of `PageRendering.Render`.

**The intent is an argument.** `RenderColorSpace.ToRgb(components, intent)` takes a
`PageRenderingIntent`, and every caller passes the one in force: `GraphicsState.Intent` for a
colour operator, the image's for its samples and its matte, the one a shading was read under for
its stops. A space says whether the intent matters with `IsIntentSensitive`, which is true of a
`ManagedColorSpace` and of an Indexed, Separation, DeviceN or ICCBased space over one. Only for
such a space does the graphics state keep the components of the colour that was set
(`FillComponents`, `StrokeComponents`), and `ri` or `/RI` converts them again. An uncoloured tiling
pattern over such a space is kept the same way, as a `TilingSelection` (`FillPattern`, `StrokePattern`)
holding the pattern, its tint and the resources it was selected under, and is painted again in the
converted tint. A shading pattern is not: Ghostscript draws one under no intent but the default. An
unknown intent name is relative colorimetric, as ISO 32000-1 8.6.5.8 says.

**Substitution, not branching.** `RenderContext.Color` is a `RenderColor`, made once for a
render. Its `DeviceGray`, `DeviceRgb` and `DeviceCmyk` are the plain spaces unless the document's
output intent or the default CMYK profile stands behind one, and then the property answers a
`ManagedColorSpace` in its place. `g`, `rg`, `k`, a named device space and the device space a
transparency group's `/BC` is read in all ask it. With no colour management `RenderColor.None`
answers the plain ones and reads nothing, so the path a DeviceRGB colour takes has no test for
colour management on it.

**Default colour spaces.** `ResourceScope` knows the scope that drew it, and its `Defaults` are
the three definitions it names, or else its parent's: a `DefaultSpaces` record, equal where the
definitions are the same objects, and `DefaultSpaces.None` for a page that names none.
`ColorSpaces.Device(name, resources, context)` is the one place a device name becomes a space
for painting. It answers `RenderColor`'s device space, or the space the scope's default for it
resolves to, read once a render into `RenderContext.DefaultSpaces`. The scope travels through a
resolution in `ColorSpaces.Nesting` beside the arrays already open, so an Indexed base, a
Separation alternate and a shading's or an image's space are substituted, and the resolution of
an ICCBased alternate drops it. `ColorSpaces.Resolve(definition, context)`, with no scope, is for a
transparency group's `/CS`, which is never substituted. Images, shadings and tiling patterns are
kept apart for each `DefaultSpaces` they are read under, and so are soft masks, so a page that
names no default keeps exactly what it kept before.

**`ManagedColorSpace`** holds a profile's conversions, the space it falls back to and the render.
`ToRgb` asks for the conversion of the intent and converts through it; where there is none, or it
throws, it answers the fallback's colour and the render has been told. `BatchFor(intent)` hands
the same conversion to a caller with many colours: `PageImages.Colourise` fills a pooled buffer
4096 samples at a time, and `IndexedColorSpace` converts its whole table in one call. Both fall
back to one colour at a time through `ToRgb` when the run fails, which then draws the fallback.

**A large image goes through a lattice.** `Colourise` hands its runs to
`ColorConversion.TryRunImage` with the image's number of samples. Where that is more than
`ColorLattice.PointsFor` the component count (33 cubed for three, 21 to the fourth for four), the
conversion samples a `ColorLattice` once, keeps it, and answers every later run of every image
from it by tetrahedral interpolation in linear light. A sampling that throws is the run failing,
so the image falls back whole. `RenderColorCache.LatticeBytes` counts what a document's lattices
keep, and a conversion that would take it past `MaximumLatticeBytes` (16 MB) converts exactly.
`page-rendering.md` item 14, "What it costs", has the measurements behind the grid.

**What is kept, and where.** `PdfDocument.RenderColorCacheFor(management)` answers the document's
`RenderColorCache`, replaced when another management object arrives. It reads each
`/OutputIntents` array once, the page's own where it names a profile or else the catalog's, which
`RenderColor` asks for the page it was made for, and each ICCBased stream once, keeps profiles of the same bytes as one, and keeps a
`ProfileConversions` for each: a converter for each of the four intents, made when first asked
for, and whether the profile is the output space. `ProfileConversions.For` is the one place
`CreateConverter` is called, inside a `catch` that lets through only what `Unrecoverable.Is`. A
failure is kept with the profile, so it is not tried again, and `RenderColor.ReportOnce` reports
it once in each render that meets it. `KeptByIntent<T>` is what a render keeps of images and
shadings: one entry where the intent does not matter, and one for each intent where it does.

**A JPEG** in a managed space of one or three components goes through `ReadJpegComponents`, as a
Separation's does, and is converted from the device's samples. Of four components it is
converted from the samples `DecodeComponents` answers, through `Colourise` as an image with no
filter is. Where the device answers none it is drawn as the device's RGB and reported as
`UnsupportedFeature`.

`ColorManagementTests` and `ColorManagementImageTests` pin all of it with `FakeColorManagement`,
which does no colour science: red is a colour's last component, green its first, and blue says
the intent. It counts every converter made and every run, which is how a test says that DeviceRGB
never reached it and that an image took three calls and not ten thousand.

## Embedded TrueType font programs (#373)

**The font program is decoded here, never handed to a platform's font engine.** DirectWrite and
FreeType draw a broken subset differently, and a page has to look the same everywhere. Nothing is
hinted: a glyph is its outline as designed.

### The decoder, for any TrueType face

`Fonts.OpenType/TrueTypeGlyphs` is internal and knows nothing of PDF, so #374 draws a face the font
resolver serves with it as well.

```csharp
static TrueTypeGlyphs Read(byte[] fontProgram);      // InvalidDataException: not TrueType, or no head, loca or glyf
int UnitsPerEm { get; }                               // from head; 16 to 16384, else 2048
int GlyphCount { get; }                               // maxp's count, or fewer where loca has room for fewer
TrueTypeOutline GetOutline(int glyph);                // null: no such glyph; Empty: no contours; throws InvalidDataException
TrueTypeCharacterMap CharacterMap(int platform, int encoding);   // formats 0, 4, 6 and 12, or null; the same instance each time
long HeldBytes { get; }                               // the most this can come to hold; it does not change
bool HasCharacterMaps { get; }
int GlyphNamed(string name);                          // from post formats 1 and 2, or -1
```

`OpenTypeFontface.Glyphs` reads one from a face's bytes on first asking. A `TrueTypeOutline` is the
font program's own shape: points in font units, y upwards, each on the curve or a quadratic control
point, and where each contour ends, with a composite's components already placed.
`Pdf.Rendering/TrueTypeOutlinePaths.ToPagePath(outline, unitsPerEm)` turns one into a `PagePath` in
ems: each contour closed, an on-curve point implied between two control points, a contour that
begins on a control point begun at its last point or halfway between the two, and each quadratic
curve the cubic that traces it.

It is not built on `OpenTypeFontface`'s own reading. That reads every table it knows when it is
made, through one shared cursor, and reads past the end of a truncated table; one broken `name` or
`OS/2` table in an embedded subset would cost every glyph. Here every read is checked against the end
of its table, a table that runs past the end of the data is kept as far as the data goes, and what
is malformed throws `InvalidDataException` for the glyph that meets it and no other.

A composite glyph's components are placed by an offset, by matched points, or by a scale, an x and y
scale or a 2 by 2 transform. An offset is scaled with the component only where the font sets
`SCALED_COMPONENT_OFFSET`; not scaling it is the OpenType default. **A glyph is held to eight
levels of composites, 1024 components and 65,536 points in all**: a glyph built of itself is
reported rather than followed forever, a few levels that each use the one below four times would
otherwise be tens of thousands of contours, and a thousand references to one glyph of 65,535 points,
a few hundred bytes of font, would otherwise be gigabytes of outline.

### Choosing the glyph

`EmbeddedTrueTypeGlyphSource` reads nothing when it is made. The font program is read when the first
outline is asked for, so a font used only for invisible text costs nothing, and one that cannot be
read is reported as `MissingGlyph` against each glyph shown in it, with the reason.

- **Composite fonts.** The source is asked for the CID, which `RenderFont` has mapped the code to
  by the font's CMap. `/CIDToGIDMap` is
  `/Identity`, which is also what no entry means, or a stream of two bytes for each CID. A CID past
  the end of the stream, or mapped to a glyph number the font has not, has no glyph.
- **Simple fonts.** A font with an `/Encoding` that is not symbolic is tried by name first, and a
  symbolic font, or a nonsymbolic one with no `/Encoding` at all, by code first. A font that names
  `/WinAnsiEncoding` or `/MacRomanEncoding` is tried by name first whatever its flags say, as
  ISO 32000-1 9.6.6.4 has it. The other way is tried after the first finds nothing, because real
  files often say a font is symbolic when it is not, or the reverse. A code that `/Differences`
  names `.notdef` has no glyph, and is not looked up another way.
  - *By name*: the code's glyph name from `/Differences`, or else its character from the base
    encoding, which is `/StandardEncoding` where a nonsymbolic font's `/Encoding` names none. A name
    becomes a character through `PinataLabs.Typography.Unicode`'s `AdobeGlyphList` (the Adobe Glyph
    List, `uniXXXX` and `uXXXX`), and a code of the base encoding through its `GlyphNameEncodings`. Then the
    (3,1) `cmap`, or (3,10), (0,3) or (0,4); then the character's MacRomanEncoding code in the (1,0)
    `cmap`; and only then the `post` table's names, the name `/Differences` gives, or for a code of
    the base encoding any name without a suffix that stands for its character. That is 9.6.6.4's order, and MuPDF's: `post`
    is for a name the `cmap` cannot map.
  - *By code*: the code as it is, in each `cmap`. For a symbolic font, the (3,0) `cmap` at the code,
    then at the code plus 0xF000, 0xF100 and 0xF200, then the (1,0) `cmap`, then the Unicode one. For
    a nonsymbolic font, the Unicode `cmap`, then the (1,0) one, then the (3,0) one.
  - **Where the name gave a character the font has no glyph for, the code is looked up in the (3,0)
    `cmap` alone.** In the Unicode or (1,0) `cmap` the code means another character: WinAnsi's 0x80
    is the euro, and a font without one has Adieresis at Mac 0x80. pdf.js and MuPDF draw nothing
    there, and so does this, with a `MissingGlyph`.
  - A font program with no `cmap` table at all is taken to number its glyphs by the codes. One whose
    `cmap` has only subtables this does not read, such as format 2, is not.
  - A subtable that is malformed for a code is passed over for the next. Only where none has a
    glyph is the fault the reason reported. A format 12 subtable whose groups are out of order is
    malformed for every code, and so is a format 4 subtable of more than 256 segments that are.

**A nonsymbolic font with no `/Encoding` is read by code, not in StandardEncoding.** ISO 32000-1
9.6.6.1 gives such a font StandardEncoding, which makes 0x27 quoteright and 0xE9 Oslash. pdf.js and
MuPDF look the code up in the font's `cmap` as it is, and draw the straight quote and e acute; users
judge a rendering against those viewers, so this follows them. An `/Encoding` dictionary with
`/Differences` and no `/BaseEncoding` is still StandardEncoding, as both viewers read it.

**Glyph 0, `.notdef`, is drawn only where a file asks for it.** A CID that `/CIDToGIDMap` or
`/Identity` sends to glyph 0 draws it, and so does code 0 of a simple font that nothing else maps,
where glyph 0 has contours. pdf.js does both, because some files keep a real glyph there (its issue
17333 is a check box). Any other code that comes to no glyph draws nothing and is reported.

Glyph names and the standard encodings come from `PinataLabs.Typography.Unicode` (#456), which
the core already takes through `PinataLabs.Typography`; `TrueTypeGlyphs.CharacterOf` is the core's
one map from a glyph name to a character. Only Apple's 258 standard `post` names, which the glyph
list does not hold, are kept here, in `TrueTypeGlyphs`.

### What is kept, and the bound on it

**The rule: whatever page rendering reads from a font and keeps is kept in the document's
`RenderFontCache`, under the PDF object it was read from, and charged in bytes to a budget for the
whole document.** A `RenderFont` and a glyph source keep references to the document's own objects
and a few numbers, and nothing that grows.

Three rounds of budgets, one for each cache that was known of, each left a structure that grew with
the number of font dictionaries and was charged to nothing: outlines for each code, then outlines
for each font, then `/W2` read into each font. A font dictionary costs about 150 bytes of file, so
whatever a font dictionary holds is multiplied by thousands in a file of kilobytes. The rule
removes the place such a structure could be, and `FontMemoryTests.AFontAndItsGlyphSourceKeepNothingThatGrows`
fails the build when a field of any other type is added to those classes.

The rule has two halves, and each does a different job:

- **Kept under the object it was read from.** Font dictionaries that share a `/FontFile2` stream, a
  descendant, a `/W` or `/W2` array or a `/CIDToGIDMap` stream share one copy of what was read from
  it, and a font program shared by 64 font dictionaries is decoded once.
- **Charged to the document's budget.** Sharing alone is no bound: a `/W` array of three numbers is
  20 bytes of file as an object of its own, and reads to half a megabyte, so a file of fonts that
  share nothing would still hold what its font dictionaries multiply. Everything read is charged,
  and what does not fit is let go of.

There are two budgets, because what is kept is of two kinds:

- **Data that can be read again, 144 MiB**: font programs, `/CIDToGIDMap` streams, widths, vertical
  metrics and a simple font's glyph choices. Past the budget the data least recently used is let
  go of, at any time, and read again if it is asked for. That changes nothing a device has been
  handed. It is room for two font programs of the largest size read, their names, and the widths
  and maps that go with them.
- **Glyph outlines, 18 MiB**: what 1,048,576 points cost, at sixteen bytes and a verb each. Each
  outline is charged 96 bytes for its entry as well as its points, so an empty glyph is not free.
  None is let go of during a page. A glyph past the budget is decoded each time it is drawn and
  handed over unshared, so a device does not keep it either: it costs time, about 7 ms for a glyph
  of 65,535 points, and not memory. Between pages, where outlines are over half the budget, those
  of the font programs least recently drawn from are forgotten.

They are not one budget. Outlines cannot be let go of during a page, so a page that filled a shared
budget with them would leave no room to hold a font program from one glyph to the next.

**Outlines are kept by glyph of the font program, not by code or by font dictionary.** A source
numbers the glyph of a code through the internal `PageGlyphSource.GlyphOf` and names what the glyph
is a glyph of through `OutlineOwner`, which for an embedded font is its `/FontFile2` stream. So the
CIDs a `/CIDToGIDMap` sends to one glyph share one path, and so do the font dictionaries over one
font program. A CFF or Type 1 program is owned the same way, by its `/FontFile3` or `/FontFile` stream. A source of the caller's own is its own owner and numbers each code as its own glyph.

**A font program of more than 64 MiB is not read, and not decoded past that.** A TrueType font has at most 65,535 glyphs.
The largest there are, CJK fonts embedded whole, run to 20 or 30 MB, and at the far end to about
50; the limit allows a kilobyte for every glyph a font can have. A stream that decodes to more is
reported as `MissingGlyph`, with the limit, against each glyph shown in it. The limit is under half
the data budget so that two of the largest can be held together.

**A page reads at most 1 GiB of font data.** Letting go of data and reading it again costs the
whole of reading it, so a page that selects three fonts of 63 MiB in turn decodes 63 MiB at each
selection, a fifth of a second for 15 bytes of content. A table costs the same way: a page that
selected 400 fonts in turn, each with a `/W` of its own, built a 0.5 MiB table at every selection,
and 200,000 selections took 126 s (405 s over `/W2`, 58 s over `/CIDToGIDMap`) when only font
programs were charged (#435). So `RenderFontCache.Data` charges every read, of any kind, to the
page: a font program or a `/CIDToGIDMap` what its stream decoded to, a `WidthTable` what it was
built in, which is room for every code there can be however few are given a number. That is about
2,000 `/W`, 700 `/W2` or 8,000 `/CIDToGIDMap` reads. Past the allowance data that would have to be
read is not. A glyph whose program, map or encoding is not read is not drawn, and a string whose
widths are not read is set no further, because where its codes advance to is not known. Both are
reported as `LimitReached`, not as `MissingGlyph`: the diagnostics merge by problem and font, so a
glyph the font genuinely lacks would otherwise hide every glyph the allowance dropped after it.
Fonts still held go on drawing. The next page has an allowance of its own, and nothing is kept of
the refusal.

**Widths are a table, not a dictionary.** `/Widths`, `/W` and `/W2` are each read into a
`WidthTable`, one array of doubles as long as the highest code given a number: at most 0.5 MiB for
a `/W` and 1.5 MiB for a `/W2`, however the array is written. `FontWidths` and `VerticalMetrics`
hold the default and the array, and ask the cache for the table at each code.

#### Every field, and what covers it

*(a)* means of a fixed size and held once for the object of the file it stands for. *(b)* means
charged to one of the two budgets.

| held by | field | what it is | covered by |
|---|---|---|---|
| `RenderFontCache` | `_fonts` | one `RenderFont` for each font dictionary selected | (a): each is of a fixed size, smaller than the dictionary it stands for. Past 4096 they are all forgotten as a page begins |
| | `_data`, `_recent` | the data kept and its order of use | (b): each entry charged what it holds and 192 bytes |
| | `_outlines` | the outlines kept, by owner and glyph | (b): each outline charged its points and 96 bytes, each owner 192 bytes |
| | `_dataBytes`, `_outlineBytes`, `_bytesRead`, `_clock` | four numbers | fixed |
| `RenderFont` | `_cache`, `Source` | the cache, and the glyph source | references |
| | `_widths`, `_vertical` | `FontWidths` and `VerticalMetrics`, below | (a) |
| | `IsComposite`, `UnsupportedReason`, `EncodingNote` | a flag and two messages | fixed |
| `FontWidths` | `_simpleFont`, `_w` | the font dictionary or the `/W` array, the document's own | references |
| | `_defaultWidth`, `_stated` | a number and a flag | fixed |
| `VerticalMetrics` | `_w2`, `_defaultY`, `_defaultAdvance` | the `/W2` array and two numbers | references, fixed |
| `EmbeddedTrueTypeGlyphSource` | `_cache`, `_font`, `_descendant`, `_fontFile` | the cache and the document's own dictionaries | references |
| data: `FontProgram` | `Glyphs`, `Unreadable` | the decoded program, or why it cannot be read | (b), under the `/FontFile2` stream |
| `EmbeddedFontProgramGlyphSource` | `_cache`, `_font`, `_descendant`, `_fontFile` | the cache and the document's own dictionaries | references |
| data: `OutlineProgram` | `Program`, `Unreadable` | a CFF or Type 1 program as Typography loaded it, or why it cannot be read | (b), under the `/FontFile3` or `/FontFile` stream: what the program says it retains, and 1024 bytes |
| data: `SimpleFontCodes` | `_differences`, `_chosen`, the base encoding | 256 names, 256 glyph numbers | (b), under the font dictionary. It holds no font program |
| data: `TrueTypeGlyphs` | `_data` | the font program's bytes | (b): `HeldBytes` |
| | `_tables` | the table directory | (b): 96 bytes a table in `HeldBytes` |
| | `_postNames` | the `post` names, read when a glyph is asked for by name | (b): counted in `HeldBytes` before they are read, as no more names than glyphs and no more characters than `post` has bytes |
| | `_characterMaps` | one `TrueTypeCharacterMap` for each of the seven subtables asked for | (b): counted in `HeldBytes`. A subtable holds four numbers and the program's own bytes |
| data: `CidToGidMap` | `_map` | the first 131,072 bytes of the stream, which is all a CID can reach | (b), under the stream |
| data: `WidthTable` | `_values` | the numbers of `/Widths`, `/W` or `/W2` | (b), under the font dictionary or the array |
| data: `SimpleFontGlyphs` | `_differences`, `_chosen`, the flags | 256 names, 256 glyph numbers | (b), under the font dictionary. It holds no font program: one is handed to it for each choice |

**So no structure that grows with the number of font dictionaries is uncharged.** What a font
dictionary adds to memory is its `RenderFont`, its source, its `FontWidths` and its
`VerticalMetrics`: about 300 bytes, all fields above, none a collection. Everything else is an
entry of `_data` or `_outlines`.

What the rule does not cover, because it is not kept for a font:

- **The decoding itself, which is capped where it is done.** `/FontFile2` is decoded under a
  `DecodeLimit` (#398) of 64 MiB and `/CIDToGIDMap` under one of 131,072 bytes, which is all a CID
  can reach, in `EmbeddedTrueTypeGlyphSource.TryRead`. A font program whose filters had more to
  give is declined whole and reported: no part of it is kept. A stream that inflates to 512 MiB
  or to 1900 MiB from a file of one or two megabytes peaks at 192 MiB while it is decoded, three
  times the limit, and holds nothing after. A stream with no filter is the file's own bytes,
  which the document already holds, and is measured as it is.
- **What one call uses and lets go of**: a table being read, a glyph being decoded, each bounded by
  the 65,536 CIDs or points there can be.
- **A caller's own `PageGlyphSource`**, which holds what its author makes it hold. Its outlines are
  charged like any other.

#### What was weighed

For outlines, **a total budget alone**, past which outlines are unshared, holds memory flat, but
once early pages fill it every later page draws every glyph unshared, decoding each one each time
it is drawn, for the rest of the document. **Eviction alone** keeps sharing, but an outline let go
of during a page is decoded again as a new shared path, and a device keeps one path of its own for
each shared one it is handed until the render ends: a page that cycled fonts past the budget would
grow the device without bound, and the Skia device keeps an `SKPath` for each. So each is used
where the other fails: the total within a page, where the device's cache lives, and eviction
between pages, where no device holds a path. The other way, to report a glyph past the budget and
skip it, would leave text out of a real font whose glyphs are many and large.

For a format 12 `cmap` subtable whose groups are out of order, **refusing it** against **sorting
the groups once**. Sorting builds twelve bytes for each group that would have to be charged and
kept in step with the program, for a subtable the format forbids and FreeType refuses. So it is
refused: the next subtable is tried, and where none has the glyph the reason is reported. A format
4 subtable out of order is one FreeType does read, in turn, so it is read in turn here where it
has at most 256 segments, and refused past that. Both formats are searched by halves where they
are in order, and whether they are is found once for a font program, in one pass.

**A text object clips to at most 4,194,304 points of glyph outline.** A glyph shown in a clip mode
is copied into the clip in device space, each time it is shown, so sharing the outline does not
bound the clip: 60,000 shows of one glyph of 65,535 points would be four billion points. Past the
limit a glyph is left out of the clip, and `LimitReached` is reported once for the text object.

## What was deliberately left out

**CMaps outside ISO 32000-1 Table 118.** A composite font's codes are mapped to CIDs by its CMap
since #491: an embedded stream's `cidchar` and `cidrange`, or a predefined CMap's data
(`page-rendering.md`, item 5). A CMap named in `/Encoding` that is not in Table 118, such as
`UniJIS-UTF8-H`, has no data: its codes are read as CIDs, as `Identity-H` says, and that is
reported. Its codes are still split by the `/ToUnicode` map's codespace ranges, and a name ending
in `-V` is still set vertically. `notdefrange` is not read either: a code a CMap does not map is
CID 0.

**Hinting, and a glyph source for TrueType collections.** A PDF may not embed a collection, and
`TrueTypeGlyphs.Read` refuses one.

**A true union of the glyphs a text object clips to.** The glyphs are one path clipped by nonzero
winding, which is their union where their contours wind the same way. Two glyphs that overlap and
wind opposite ways, as a glyph does over its own mirror image under a later `Tm`, cancel where they
overlap. A union needs path operations the core does not have and a device does, so it waits for a
page that needs it.

**A limit on the operators of a page.** Forms are bounded and the file's size bounds the rest, so a
page is slow before it is endless.

**The unset seam has no test here.** Nothing in this unit reads a seam, and a test cannot throw the
internal exception that carries one. The first glyph source that reads the font resolver (#374)
brings the test with it.

**Flate data with a missing or wrong Adler-32 is not drawn.** The inflater throws on the
checksum after it has inflated everything, and the image is reported and dropped whole. Drawing
what was inflated is #409.
`/Interpolate` is not applied.

**Moving the extraction walkers onto this interpreter** stays the follow-up `page-rendering.md` makes
it (item 18). `FormVisits` here repeats the limits of the text extractor's own until then.
