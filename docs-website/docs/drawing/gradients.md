---
title: Gradients
description: Fill shapes with linear, radial and conic gradients through two or more colours, extend them past their ends or repeat them, and move or stretch them with a transform of their own.
demos: [Gradients]
---

A gradient brush blends between colours. `XLinearGradientBrush` blends along a line,
`XRadialGradientBrush` blends outwards from one circle to another, and `XConicGradientBrush` blends
round a centre. Use a gradient brush anywhere a brush goes: to fill a shape, a path or text, or as
the brush of an `XPen`. All three are in the core `PdfPinata` package and need no backend.

A gradient is written into the PDF as a shading pattern: type 2 (axial) for a linear gradient and
type 3 (radial) for a radial one. A conic gradient is a shading of type 4, a mesh of thin triangles.
A reader draws the blend itself, so it stays smooth at every zoom.

## Radial gradients

`XRadialGradientBrush` takes a centre, two radii and two colours. The first colour is on the circle
with the first radius, and the second colour is on the circle with the second radius. With a first
radius of 0, the first colour is a point at the centre:

```csharp demo=Gradients snippet=radial
```

The first radius can be larger than the second. The blend then runs inwards.

### Two centres

The other constructor takes a separate centre for each circle. Put the first circle, a point, off
the centre of the second to make a highlight, as on a lit sphere:

```csharp demo=Gradients snippet=two-centres
```

Keep the first circle inside the second. If it is not, the shape of the blend becomes a cone, which
is correct PDF but seldom what you want.

## Colour stops

To go through more than two colours, give either brush a list of `XGradientStop` in place of the two
colours. Each stop is a colour and an offset from 0, the start of the gradient, to 1, its end:

```csharp demo=Gradients snippet=stops
```

A list has two or more stops, in the order of their offsets. The brush copies the list. An offset
outside 0 to 1, an offset less than the one before it, and a list of one stop are refused with an
exception.

Two stops at one offset make a hard edge:

```csharp demo=Gradients snippet=hard-edge
```

If the first offset is more than 0, the first colour is held from the start of the gradient to that
offset. If the last offset is less than 1, the last colour is held to the end. CSS does the same:

```csharp demo=Gradients snippet=stop-gap
```

A list of two stops at offsets 0 and 1 writes what the two colours write. Offsets are rounded to
five decimal places, and two stops that round to the same value make a hard edge.

## Extending past the ends

A gradient paints nothing before its start or after its end. For a radial gradient, the start is the
first circle and the end is the second circle. So a radial gradient that fills a rectangle leaves the
corners outside its outer circle unpainted. Set `ExtendRight` to paint them in the second colour:

```csharp demo=Gradients snippet=extend-right
```

`ExtendLeft` does the same at the start. A first radius above 0 leaves a hole inside the first
circle, and `ExtendLeft` fills it with the first colour:

```csharp demo=Gradients snippet=extend-left
```

Both properties are on `XLinearGradientBrush` too. There, the start is the first point and the end is
the second point:

```csharp demo=Gradients snippet=linear-extend
```

Both properties are `false` by default, and they have the same names as in PDFsharp.

## Repeating

Set `Repeat` to draw the list of stops over and over, as the CSS functions
`repeating-linear-gradient` and `repeating-radial-gradient` do:

```csharp demo=Gradients snippet=repeat-linear
```

```csharp demo=Gradients snippet=repeat-radial
```

One period runs from the first stop's offset to the last stop's offset, not from 0 to 1. It repeats
in both directions, so the gradient covers all of what it fills or strokes. `ExtendLeft` and
`ExtendRight` then have no effect. A radial gradient repeats inwards until its radius is 0. If one
of its circles is not inside the other, the circles cover only a cone or a strip, and nothing is
painted outside it. A first colour that differs from the last colour makes a hard edge between two
periods.

The library writes the repeats as far as the bounds of the shape. For text and for `DrawCurve` and
`DrawClosedCurve` it writes them as far as the edges of the page or form. A mask can be applied on a
page of another size, so while you record one, the bounds you gave to `BeginSoftMask` take the place
of the page. Keep those bounds close to what you draw. Each repeat adds some 25 bytes to the file. At
most 1000 repeats are written.

A gradient is painted in one colour, the average of what a period would paint, in these cases:

- It needs more than 1000 repeats.
- Its first and last stops are at one offset.
- Its two points, or its two circles, are one.
- One of its circles touches the other from inside, and the bounds of the shape reach the line that touches both
  circles at that point. The repeats get thinner without end towards that line.

CSS also uses the average, but of premultiplied colours, so the two differ where stops differ in
alpha.

Chrome and Edge sample a gradient at 256 points along all that it covers. A short period over a long
shape, such as 10 points over a whole page, shows there with uneven stripes.

## Transforms

The gradient's points and radii are in the same coordinates as the shape you fill. The transform of
the `XGraphics` applies to the brush in the same way as to the shape, so a gradient drawn under a
`ScaleTransform` or a `RotateTransform` scales and turns with its shape.

A gradient brush also has a transform of its own. Set `Transform`, or call `TranslateTransform`,
`ScaleTransform`, `RotateTransform` or `MultiplyTransform` on the brush. This transform applies to
the brush alone, before the transform of the `XGraphics`. Use it to stretch the circles of a radial
gradient into ellipses:

```csharp demo=Gradients snippet=radial-transform
```

or to turn a linear gradient without calculating new end points:

```csharp demo=Gradients snippet=linear-transform
```

A brush's rotation turns about the origin, not about the shape. To turn a brush about a point, move
that point to the origin first and back afterwards, as the example does.

## Conic gradients

`XConicGradientBrush` takes a centre, a start angle and the colours. The offsets of its stops are
fractions of one full turn, clockwise on the page. The start angle is in degrees, clockwise from the
positive x axis, as `DrawPie` takes it. CSS counts from straight up, so the CSS `from 30deg` is a
start angle of `30 - 90`:

```csharp demo=Gradients snippet=conic-wheel
```

Two stops at one offset make a hard edge, which draws a pie:

```csharp demo=Gradients snippet=conic-pie
```

With `Repeat` set, the period from the first stop to the last goes round the turn again and again:

```csharp demo=Gradients snippet=conic-repeat
```

A conic gradient has no radius: it paints everything you fill or stroke with it. Its end colours
hold before the first stop and after the last, so `ExtendLeft` and `ExtendRight` have no effect.

## Transparency

Any colour of a gradient can have an alpha, of the two colours or of every stop in a list. The
gradient then blends from one transparency to the next, as well as from one colour to the next:

```csharp demo=Gradients snippet=radial-fade
```

```csharp demo=Gradients snippet=stop-fade
```

The colour and the alpha are each interpolated on their own, not premultiplied as CSS does it, so a
fade to transparent black darkens on the way. Give a transparent stop the colour of its neighbour to
fade without that.

A gradient with transparency is drawn through a soft mask, which PDF/A-1 does not allow. See
[PDF/A](../standards/pdf-a.md).

## Things to know

- **Unpainted means unpainted.** Without `ExtendLeft` or `ExtendRight`, the parts of the shape past
  the gradient's ends show what was on the page before, not white.
- **The same brush can fill many shapes.** The gradient's coordinates are the coordinates you draw
  in, not coordinates relative to the shape. Two rectangles filled with the same brush show two parts
  of one gradient.

## See it in action

[The Gradients demo](../demos.mdx#gradients) draws every gradient on this page side by side, with
and without extension. [Shapes, pens and brushes](shapes-pens-and-brushes.md) covers the other
brushes and the shapes they fill.

<details>
<summary>The full Gradients demo</summary>

```csharp demo=Gradients
```

</details>
