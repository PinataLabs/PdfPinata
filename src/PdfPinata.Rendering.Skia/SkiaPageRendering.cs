using System;
using System.IO;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using SkiaSharp;

namespace PdfPinata.Rendering.Skia;

/// <summary>
/// Draws the pages of an existing PDF onto SkiaSharp: a canvas, a picture, a bitmap or an encoded
/// image.
/// </summary>
/// <remarks>
/// <para>
/// <b>One page of a <see cref="PdfDocument"/> is rendered at a time.</b> The document reads its
/// objects as they are asked for and keeps the fonts rendering has read, and neither is safe from
/// two threads. Pages of different documents render side by side.
/// </para>
/// <para>
/// The caller owns every canvas, picture and bitmap: what these methods return is the caller's to
/// dispose.
/// </para>
/// <para>
/// Nothing about the file throws. Content that cannot be drawn is skipped and the rest of the page
/// is drawn. <see cref="Render(PdfPage, SKCanvas, PageRenderOptions)"/> and the <c>ToImage</c>
/// methods say what was skipped, in the <see cref="PageRenderResult"/> they return; the methods
/// that return a picture or a bitmap do not, and a caller who needs to know renders onto a canvas
/// of their own.
/// </para>
/// <para>
/// <b>The colours drawn are numbers of the colour management's output profile</b>, which is sRGB
/// unless <see cref="PageColorManagement.OutputProfile"/> says otherwise. The methods that make
/// a bitmap or an image tag it with that profile. The methods that draw onto a canvas or record
/// a picture paint the numbers and tag nothing, so with an output that is not sRGB, draw onto a
/// canvas that has no colour space and tag the pixels afterwards. A canvas that has one takes
/// every colour drawn onto it for sRGB and converts it again.
/// </para>
/// </remarks>
public static class SkiaPageRendering
{
    /// <summary>
    /// Draws a page onto a canvas, with the top left of the region at the canvas's origin.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="canvas">
    /// What to draw onto, under whatever matrix and clip it has. The region is painted with the
    /// background and the drawing is clipped to it. The canvas's matrix, clip and save stack are as
    /// they were when this returns.
    /// </param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <returns>What was left out of the page, and why.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> or <paramref name="canvas"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not a positive finite number, or the box is not a box.</exception>
    /// <exception cref="ArgumentException">
    /// The region has no area, or the colour management's output profile is not an RGB profile.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The page draws a font that has no font program and <c>GlobalFontSettings.FontResolver</c> is not set.
    /// </exception>
    public static PageRenderResult Render(this PdfPage page, SKCanvas canvas, PageRenderOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(canvas);
        var view = ViewOf(page, options);
        options ??= Defaults;
        return Render(page, canvas, view, options, options.Background, recording: false);
    }

    /// <summary>Draws a page of a document onto a canvas.</summary>
    /// <inheritdoc cref="Render(PdfPage, SKCanvas, PageRenderOptions)"/>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Which page, counting from 0.</param>
    /// <param name="canvas">What to draw onto.</param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> names no page of the document.</exception>
    public static PageRenderResult Render(this PdfDocument document, int pageIndex, SKCanvas canvas,
        PageRenderOptions options = null) =>
        PageOf(document, pageIndex).Render(canvas, options);

    /// <summary>
    /// Records a page as a picture, whose cull rectangle is the region in pixels.
    /// </summary>
    /// <remarks>
    /// A picture holds every path drawn into it, where a bitmap holds only pixels. Paths with the
    /// same points are recorded at most twice however often they are drawn, such as a form XObject
    /// repeated across the page or a glyph set many times. Distinct paths each cost the picture
    /// their points, a glyph outline included, so a page that sets many different glyphs of a
    /// large font may make a picture far larger than its bitmap. While recording, a path drawn
    /// more than once is also kept until the method returns.
    /// </remarks>
    /// <param name="page">The page.</param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <returns>The picture. The caller disposes it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The scale is not a positive finite number, or the box is not a box.</exception>
    /// <exception cref="ArgumentException">
    /// The region has no area, or the colour management's output profile is not an RGB profile.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The page draws a font that has no font program and <c>GlobalFontSettings.FontResolver</c> is not set.
    /// </exception>
    public static SKPicture ToSKPicture(this PdfPage page, PageRenderOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        var view = ViewOf(page, options);
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(SKRect.Create(view.PixelWidth, view.PixelHeight));
        options ??= Defaults;
        Render(page, canvas, view, options, options.Background, recording: true);
        return recorder.EndRecording();
    }

    /// <summary>Records a page of a document as a picture.</summary>
    /// <inheritdoc cref="ToSKPicture(PdfPage, PageRenderOptions)"/>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Which page, counting from 0.</param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> names no page of the document.</exception>
    public static SKPicture ToSKPicture(this PdfDocument document, int pageIndex, PageRenderOptions options = null) =>
        PageOf(document, pageIndex).ToSKPicture(options);

    /// <summary>
    /// Draws a page into a new bitmap that is just large enough to hold the region.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <returns>
    /// The bitmap, in the platform's colour type, its alpha premultiplied. Its colour space is that
    /// of the colour management's output profile, and it has none where that names none. The
    /// caller disposes it.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The scale is not a positive finite number, the box is not a box, or the bitmap would be too
    /// large to allocate.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The region has no area, or the colour management's output profile is not an RGB profile, or
    /// it is one SkiaSharp cannot describe as a colour space, which it does for a profile of three
    /// curves and a matrix. Render onto a canvas of your own for the numbers of such a profile.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The page draws a font that has no font program and <c>GlobalFontSettings.FontResolver</c> is not set.
    /// </exception>
    public static SKBitmap ToSKBitmap(this PdfPage page, PageRenderOptions options = null) =>
        ToSKBitmap(page, options, out _);

    /// <summary>Draws a page of a document into a new bitmap.</summary>
    /// <inheritdoc cref="ToSKBitmap(PdfPage, PageRenderOptions)"/>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Which page, counting from 0.</param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> names no page of the document.</exception>
    public static SKBitmap ToSKBitmap(this PdfDocument document, int pageIndex, PageRenderOptions options = null) =>
        PageOf(document, pageIndex).ToSKBitmap(options);

    /// <summary>
    /// Draws a page and writes it to a stream as an encoded image, PNG or JPEG.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="stream">Where to write the image. It is written to and left open.</param>
    /// <param name="format">The format to encode in.</param>
    /// <param name="quality">
    /// From 0 to 100, for a format that loses detail, such as JPEG. A lossless format ignores it.
    /// </param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <returns>What was left out of the page, and why.</returns>
    /// <remarks>
    /// Where the colour management names an output profile, the image carries it, so a viewer
    /// that reads profiles shows the colours the page has.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> or <paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The quality is not from 0 to 100, the scale is not a positive finite number, the box is not
    /// a box, or the bitmap would be too large to allocate.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The region has no area, or the colour management's output profile is not an RGB profile or
    /// is one SkiaSharp cannot describe as a colour space.
    /// </exception>
    /// <exception cref="NotSupportedException">SkiaSharp cannot encode <paramref name="format"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The page draws a font that has no font program and <c>GlobalFontSettings.FontResolver</c> is not set.
    /// </exception>
    public static PageRenderResult ToImage(this PdfPage page, Stream stream, SKEncodedImageFormat format,
        int quality = 100, PageRenderOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, 100);
        using var bitmap = ToSKBitmap(page, options, out var result);
        if (!bitmap.Encode(stream, format, quality))
            throw new NotSupportedException($"SkiaSharp cannot encode an image as {format}.");
        return result;
    }

    /// <summary>Draws a page of a document and writes it to a stream as an encoded image.</summary>
    /// <inheritdoc cref="ToImage(PdfPage, Stream, SKEncodedImageFormat, int, PageRenderOptions)"/>
    /// <param name="document">The document.</param>
    /// <param name="pageIndex">Which page, counting from 0.</param>
    /// <param name="stream">Where to write the image.</param>
    /// <param name="format">The format to encode in.</param>
    /// <param name="quality">From 0 to 100, for a format that loses detail.</param>
    /// <param name="options">How to render it, or null for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="pageIndex"/> names no page of the document, or the quality is not from 0 to 100.
    /// </exception>
    public static PageRenderResult ToImage(this PdfDocument document, int pageIndex, Stream stream,
        SKEncodedImageFormat format, int quality = 100, PageRenderOptions options = null) =>
        PageOf(document, pageIndex).ToImage(stream, format, quality, options);

    private static readonly PageRenderOptions Defaults = new();

    private static PageView ViewOf(PdfPage page, PageRenderOptions options)
    {
        options ??= Defaults;
        return PageView.Of(page, options.Box, options.Scale, options.Region);
    }

    private static PageRenderResult Render(PdfPage page, SKCanvas canvas, PageView view, PageRenderOptions options,
        SKColor background, bool recording)
    {
        // Whole pixels, so that the last column and row are painted and clipped all the way across
        // rather than blended into whatever the canvas held.
        var region = SKRect.Create(view.PixelWidth, view.PixelHeight);
        var saved = canvas.Save();
        try
        {
            using (var paint = new SKPaint { Color = background, Style = SKPaintStyle.Fill })
                canvas.DrawRect(region, paint);
            canvas.ClipRect(region, SKClipOperation.Intersect, antialias: false);

            using var device = new SkiaPageDevice(canvas, options.AntiAlias, recording);
            return PageRendering.Render(page, device, view, annotations: options.Annotations,
                optionalContent: options.OptionalContent, colorManagement: options.ColorManagement,
                jpxDecoder: options.JpxDecoder);
        }
        finally
        {
            canvas.RestoreToCount(saved);
        }
    }

    private static SKBitmap ToSKBitmap(PdfPage page, PageRenderOptions options, out PageRenderResult result)
    {
        ArgumentNullException.ThrowIfNull(page);
        options ??= Defaults;
        var view = ViewOf(page, options);
        using var output = OutputSpaceOf(options);
        var info = new SKImageInfo(view.PixelWidth, view.PixelHeight, SKImageInfo.PlatformColorType, SKAlphaType.Premul, output);
        var bitmap = new SKBitmap();
        // SKImageInfo works a row's bytes out in checked int arithmetic, so a row too long for an
        // int throws OverflowException from inside TryAllocPixels rather than failing it.
        if ((long)info.Width * info.BytesPerPixel > int.MaxValue || !bitmap.TryAllocPixels(info))
        {
            bitmap.Dispose();
            throw new ArgumentOutOfRangeException(nameof(options),
                $"A bitmap of {view.PixelWidth} by {view.PixelHeight} pixels could not be allocated. Draw a smaller region or at a smaller scale.");
        }

        try
        {
            bitmap.Erase(SKColors.Transparent);
            if (output == null)
            {
                using var canvas = new SKCanvas(bitmap);
                result = Render(page, canvas, view, options, options.Background, recording: false);
            }
            else
            {
                // The page's colours are the output's numbers already. Drawn onto the tagged
                // bitmap, Skia would take them for sRGB and convert them a second time.
                using var surface = SKSurface.Create(info.WithColorSpace(null), bitmap.GetPixels(), bitmap.RowBytes);
                result = Render(page, surface.Canvas, view, options, In(output, options.Background), recording: false);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The colour space of the colour management's output profile, or null where it names none.
    /// A profile that is not RGB answers null too, and the render is what refuses it.
    /// </summary>
    private static SKColorSpace OutputSpaceOf(PageRenderOptions options)
    {
        if (options.ColorManagement?.OutputProfile is not { ComponentCount: 3 } profile)
            return null;

        // Skia reads a profile it cannot describe as no profile at all, or as one it makes no colour space of.
        using var icc = SKColorSpaceIccProfile.Create(profile.Data.Span);
        return (icc == null ? null : SKColorSpace.CreateIcc(icc))
               ?? throw new ArgumentException(
                   "SkiaSharp cannot describe the colour management's output profile, which it does for a profile of three curves and a matrix, so a bitmap cannot be tagged with it. Render onto a canvas of your own instead.",
                   nameof(options));
    }

    /// <summary>An sRGB colour as the numbers of another colour space.</summary>
    private static SKColor In(SKColorSpace space, SKColor srgb)
    {
        using var pixel = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Unpremul, space));
        pixel.Erase(srgb);
        var rgba = pixel.GetPixelSpan();
        return new SKColor(rgba[0], rgba[1], rgba[2], rgba[3]);
    }

    private static PdfPage PageOf(PdfDocument document, int pageIndex)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (pageIndex < 0 || pageIndex >= document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex,
                $"The document has {document.PageCount} pages, counted from 0.");
        }

        return document.Pages[pageIndex];
    }
}
