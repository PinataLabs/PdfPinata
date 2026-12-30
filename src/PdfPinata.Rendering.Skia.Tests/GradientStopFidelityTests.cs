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

    [Test]
    public void LinearAndRadialGradientsThroughAListOfStops() =>
        Fidelity.Of(Drawn(), nameof(LinearAndRadialGradientsThroughAListOfStops), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.003);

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
