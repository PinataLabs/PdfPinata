using System;
using System.Collections.Generic;
using System.IO;
using PdfPinata;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Rendering.Skia;
using SampleApp.Infrastructure;
using SkiaSharp;

namespace SampleApp.Demos;

/// <summary>
///   Draws a page of an existing PDF with this library's own page renderer, and puts the picture on
///   a page of its own.
///   <para>
///     Page one of the output is not a PDF page drawn by Ghostscript or a browser: it is a PNG that
///     <c>PdfPinata.Rendering.Skia</c> made from the bytes of a PDF this demo wrote and read back.
///   </para>
/// </summary>
internal sealed class RenderPageDemo : PdfDemo
{
    public RenderPageDemo() : base() { }

    public override string Name => "RenderPage";

    public override string Summary => "Drawing a page of an existing PDF onto an image with PdfPinata.Rendering.Skia.";

    public override IReadOnlyList<string> Shows => [
        "A PDF written, saved to bytes and opened again, so the page being drawn is an existing one",
        "page.ToImage(stream, SKEncodedImageFormat.Png, options) at twice the size, cropped to a region",
        "Text in an embedded font, a gradient, vector shapes and a photograph, all drawn by the library",
        "The PageRenderResult, which lists whatever the renderer left out"
    ];

    public override int PageCount => 1;

    protected override PdfDocument Build(DemoContext context)
    {
        #region example
        var heading = new XFont("Liberation Sans", 22, XFontStyle.Bold);
        var body = new XFont("Liberation Sans", 11);
        var small = new XFont("Liberation Sans", 9);

        // The page to be drawn: written here only so that the demo has a PDF to read. Any file
        // opened with PdfReader would do.
        byte[] pdfBytes;
        using (var source = new PdfDocument())
        {
            var page = source.AddPage();
            page.Size = PageSize.A5;
            using (var gfx = XGraphics.FromPdfPage(page))
            {
                var banner = new XRect(0, 0, page.Width.Point, 90);
                gfx.DrawRectangle(
                    new XLinearGradientBrush(new XPoint(0, 0), new XPoint(banner.Width, 0),
                        XColors.Teal, XColors.Coral),
                    banner);
                gfx.DrawString("Rendered by PdfPinata", heading, XBrushes.White, banner, XStringFormats.Center);

                gfx.DrawString("This page was read back from a PDF and drawn by the library.",
                    body, XBrushes.Black, new XPoint(36, 130));

                using var photograph = XImage.FromStream(
                    () => Assets.Open(Assets.ImagePrefix + "pdf-pinata.jpg"));
                gfx.DrawImage(photograph, new XRect(36, 150, 170, 170));

                gfx.DrawEllipse(new XPen(XColors.Navy, 2), XBrushes.LightSkyBlue, new XRect(226, 150, 140, 80));
                gfx.DrawPolygon(XBrushes.Gold,
                    [new XPoint(296, 250), new XPoint(366, 320), new XPoint(226, 320)], XFillMode.Winding);
                gfx.DrawString("Vector shapes and a JPEG", small, XBrushes.DimGray, new XPoint(36, 340));
            }

            using var saved = new MemoryStream();
            source.Save(saved, false);
            pdfBytes = saved.ToArray();
        }

        // docs:begin render
        using var existing = PdfReader.Open(new MemoryStream(pdfBytes), PdfDocumentOpenMode.Import);

        // Scale 1 is 72 DPI; 2 gives a picture twice the page's size in points. The region, in
        // points from the top left, leaves out the empty foot of the page.
        using var picture = new MemoryStream();
        var drawn = existing.Pages[0];
        var options = new PageRenderOptions { Scale = 2, Region = new XRect(0, 0, drawn.Width.Point, 360) };
        var result = drawn.ToImage(picture, SKEncodedImageFormat.Png, options: options);

        // Whatever the renderer cannot draw is skipped and listed rather than thrown.
        var left = result.IsComplete ? "nothing" : $"{result.Diagnostics.Count} thing(s)";
        // docs:end render

        // The gallery shows this picture as the library's own drawing, so it must be all of it.
        if (!result.IsComplete)
            throw new InvalidOperationException($"The renderer left out {result.Diagnostics.Count} thing(s) of the page.");

        var document = new PdfDocument();
        var output = document.AddPage();
        output.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(output))
        {
            gfx.DrawString("A page drawn by PdfPinata.Rendering.Skia", heading, XBrushes.Black,
                new XPoint(48, 64));
            gfx.DrawString($"Rendered at twice the size as a PNG. Left out: {left}.",
                small, XBrushes.DimGray, new XPoint(48, 84));

            picture.Position = 0;
            using var image = XImage.FromStream(() => new MemoryStream(picture.ToArray()));
            var frame = new XRect(48, 104, 500, 500.0 * image.PixelHeight / image.PixelWidth);
            gfx.DrawImage(image, frame);
            gfx.DrawRectangle(new XPen(XColors.LightGray, 0.75), frame);
        }
        #endregion

        return document;
    }
}
