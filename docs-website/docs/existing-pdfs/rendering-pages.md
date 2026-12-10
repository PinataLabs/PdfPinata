---
title: Render a page to an image
description: Draw a page of an existing PDF onto an image with PdfPinata.Rendering.Skia, and read what the renderer left out.
demos: [RenderPage]
---

The `PdfPinata.Rendering.Skia` package draws a page of an existing PDF onto a SkiaSharp canvas,
picture or bitmap, or encodes it as PNG or JPEG. It is a pre-release, and its page rendering API is
experimental (`PPEXP001`). It needs no backend registered, but SkiaSharp is native code: reference
the `SkiaSharp.NativeAssets` package for your platform.

The picture at the top of the gallery entry for this demo is made this way. It is a PNG that the
renderer drew from the bytes of a PDF, then placed on a page.

## Draw one page

Open the file, then call `ToImage` on a page:

```csharp demo=RenderPage snippet=render
```

`PageRenderOptions` sets the scale (1 is 72 DPI), the page box (the crop box by default), a region
in points from the top left of the page as displayed, the background, whether annotations are drawn
and whether to anti-alias. `ToSKBitmap`, `ToSKPicture` and `Render(canvas)` take the same options.

Each method also exists on `PdfDocument` with a page index. Render one page of a document at a time.

## Read what was left out

The renderer does not draw every page in full. Whatever it cannot draw is skipped, and the returned
`PageRenderResult` lists it: `IsComplete` is true when nothing was left out, and `Diagnostics` says
what was skipped and why. Nothing about a damaged file throws. The
[FAQ](../reference/faq.md#can-it-render-a-pdf-page-to-an-image) lists what is not drawn yet.
