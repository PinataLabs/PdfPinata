using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Gradients through a list of stops, which are stitching functions in the file, rendered here and
/// by Ghostscript and compared.
/// </summary>
[Rasterizing]
public class GradientStopFidelityTests
{
    private static readonly XGradientStop[] Stops =
    [
        new(XColors.Red, 0.1), new(XColors.Yellow, 0.3), new(XColors.Blue, 0.3),
        new(XColors.White, 0.7), new(XColors.Black, 0.9)
    ];

    private static readonly XGradientStop[] EdgesAtTheEnds =
    [
        new(XColors.Lime, 0), new(XColors.Red, 0), new(XColors.Blue, 1), new(XColors.Black, 1)
    ];

    private static readonly XGradientStop[] Fading =
    [
        new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Lime), 0.3), new(XColors.Blue, 0.6),
        new(XColor.FromArgb(64, XColors.Black), 1)
    ];

    [Test]
    public void GradientsThroughStopsOfDifferentAlpha() =>
        Fidelity.Of(Faded(), nameof(GradientsThroughStopsOfDifferentAlpha), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.003);

    private static PdfDocument Faded()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 100;
        using var gfx = XGraphics.FromPdfPage(page);

        gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 200, 100);
        var band = new XRect(10, 10, 180, 30);
        gfx.DrawRectangle(new XLinearGradientBrush(band, Fading, XLinearGradientMode.Horizontal), band);
        gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(100, 70), 0, 25, Fading), 75, 45, 50, 50);
        return document;
    }

    [Test]
    public void LinearAndRadialGradientsThroughAListOfStops() =>
        Fidelity.Of(Drawn(), nameof(LinearAndRadialGradientsThroughAListOfStops), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.003);

    [Test]
    public void RepeatingGradients() =>
        Fidelity.Of(Repeated(), nameof(RepeatingGradients), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.005);

    // Few periods across each shape: this renderer keeps a limited number of a function's
    // breakpoints (#677). Every period starts with a hard edge, where the two rasterizers put a
    // row of pixels on different sides, hence the larger share than the tests above allow.
    private static PdfDocument Repeated()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;
        using var gfx = XGraphics.FromPdfPage(page);

        gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 200, 150);
        gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(10, 0), new XPoint(70, 20), Fading) { Repeat = true },
            10, 10, 180, 40);
        gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(100, 105), 5, 20, Stops) { Repeat = true },
            60, 65, 80, 80);
        return document;
    }

    private static PdfDocument Drawn()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;
        using var gfx = XGraphics.FromPdfPage(page);

        var band = new XRect(10, 10, 180, 30);
        gfx.DrawRectangle(new XLinearGradientBrush(band, Stops, XLinearGradientMode.Horizontal), band);

        gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(60, 0), new XPoint(140, 0), EdgesAtTheEnds)
        {
            ExtendLeft = true,
            ExtendRight = true
        }, 10, 50, 180, 30);

        gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(100, 115), 0, 30, Stops), 70, 85, 60, 60);
        return document;
    }
}
