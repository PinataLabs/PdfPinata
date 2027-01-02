# Conic gradients (#672)

`XConicGradientBrush` is the counterpart of the CSS `conic-gradient` and
`repeating-conic-gradient`, drawn as vector content so that a caller, PdfPinata.Html first, does not
have to make an image.

## What is written

PDF has no conic shading. The brush is written as a shading pattern over a **type 4 shading**, a
free-form mesh of Gouraud triangles (ISO 32000-1 8.7.4.5.5), one triangle to each wedge of the
turn. Each triangle has the centre and two points on a rim. The rim has the gradient's colour at its
angle and the centre vertex has the mean of the two.

- No wedge is wider than 10 degrees, and no component changes by more than 2/255 across one.
- The turn is cut at every stop. Two stops at one offset give a hard edge: a wedge on each side and
  none of zero width.
- The rim is far enough out that its chords hold everything that can be painted: the bounds of the
  shape where the renderer knows them, and otherwise the page, form or soft mask.
- A translucent gradient has a second mesh in DeviceGray for its soft mask.
- The shading is a stream and an indirect object. Each drawing writes its own.

The finest cut is 1/20,000 of a turn, and a gradient whose stops cut the turn into more than 20,000
stretches is painted in one averaged colour, so a mesh holds at most some 40,000 wedges. A
repeating gradient with more than 1000 periods in the turn, or a period of no length, is averaged
too, as the other brushes average theirs.

### Edges along the axes

PDFium leaves a row of pixels unpainted where the row passes exactly through the centre vertex and
lies inside a wedge. A centre on a whole point rendered at a whole scale does that: 14 of 30
prototype files showed a white line. Letting wedges overlap did not remove it. **Ending a wedge
exactly along each of the four directions of the content stream's axes did.** So the vertices are
computed in the space of the content stream, not the brush's, and the pattern matrix is the
identity. The rim vertex of such an edge is placed along the axis itself, so that one of its
coordinates is the centre's to the bit.

## Why a mesh

Largest channel difference from the exact colours over a 600 x 600 render, mean / 99th percentile,
for a hue wheel of six stops with the centre excluded. These were measured on hand-written
prototype files.

| | PDFium 5 | Ghostscript | Poppler 24.02 | pdf.js 4 | pdf.js 6.5 | PdfPinata.Rendering.Skia |
|---|---|---|---|---|---|---|
| Type 1, calculator function (918 bytes) | 0.8/4 | 0.5/1 | 0.7/4 | not drawn | 2.0/12, 194 to 242 at worst, coarse at hard edges | 0.8/3, 101 to 137 at worst at hard edges |
| Type 4, chosen wedges (10,359 bytes) | 0.9/4 | 0.7/3 | 1.0/5 | 0.8/4 | 0.8/4 | 1.0/1 |
| Type 4, 1 degree | 1.1/4 | 1.0/4 | 1.4/5 | 0.9/4 | 0.9/4 | 1.2/2 |
| Type 4, 6 degrees | 4.6/11 | 4.5/11 | 4.6/12 | 4.3/11 | 4.3/11 | not measured |
| Type 6 Coons, 30 degrees | 0.9/3 | 2.5/18 (31 worst) | 0.7/4 | 1.1/7 | 1.1/7 | not measured |

A type 1 function is the smallest file and exact in principle, but one reader does not draw it and
two are coarse at hard edges. Narrow wedges with colours chosen by how fast they change are drawn
alike by all six.

The library's own files were then rendered in PDFium at scales 1, 2 and 3, sixteen centres each,
twelve of them random whole points and four chosen ones: a hue wheel, a pie, a pie turned off the
axes, a translucent gradient and a repeating one. No pixel was left unpainted. The largest
difference in flat areas was 6. The one departure from the exact colours was in the repeating
gradient, on the row half a pixel below a horizontal hard edge through the centre, within 12 points
of it: PDFium gives that row the colour from above the edge. The same files without the axis cuts
had thousands of unpainted pixels.

## What is left out

- **Premultiplied interpolation.** Colour and alpha are interpolated apart, as for the other brushes.
- **A centre stated relative to the shape, and the `from` and `at` syntax.** The caller works those
  out. CSS `from A` is a start angle of `A - 90`.
- **The axes are those of the content stream drawn in.** A gradient drawn in a form, a transparency
  group or a soft mask recording that is then placed turned by something other than a quarter has no
  edge along the page's axes, and PDFium may then skip a row through its centre.
- **Poppler** leaves part of the very top pixel row of a page unpainted where a mesh reaches it.
