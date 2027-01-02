using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Conic gradients, which are meshes of triangles in the file, rendered here and by Ghostscript and
/// compared.
/// </summary>
[Rasterizing]
public class ConicGradientFidelityTests
{
    private static readonly XGradientStop[] Wheel =
    [
        new(XColors.Red, 0), new(XColors.Yellow, 0.25), new(XColors.Blue, 0.5), new(XColors.Lime, 0.75),
        new(XColors.Red, 1)
    ];

    private static readonly XGradientStop[] Fading =
    [
        new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Lime), 0.4), new(XColor.FromArgb(128, XColors.Blue), 0.7),
        new(XColors.Red, 1)
    ];

    [Test]
    public void ConicGradientsOpaqueAndTranslucent() =>
        Fidelity.Of(Blended(), nameof(ConicGradientsOpaqueAndTranslucent), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.003);

    // A hard edge is anti-aliased here and not by Ghostscript, so each pixel along one differs,
    // hence the larger shares than the test above allows.
    [Test]
    public void AConicGradientRepeatingWithHardEdges() =>
        Fidelity.Of(Striped(), nameof(AConicGradientRepeatingWithHardEdges), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.5, shareOverThreshold: 0.008);

    // The centres are off whole points, so that no edge runs exactly along a row of pixels.
    private static PdfDocument Blended()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 100;
        using var gfx = XGraphics.FromPdfPage(page);

        gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 200, 100);
        gfx.DrawRectangle(new XConicGradientBrush(new XPoint(55.3, 50.3), -90, Wheel), 10, 10, 90, 80);
        gfx.DrawRectangle(new XConicGradientBrush(new XPoint(145.3, 50.3), 20, Fading), 100, 10, 90, 80);
        return document;
    }

    private static PdfDocument Striped()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 100;
        using var gfx = XGraphics.FromPdfPage(page);

        XGradientStop[] stripes =
        [
            new(XColors.Navy, 0), new(XColors.Navy, 0.125), new(XColors.White, 0.125), new(XColors.White, 0.25)
        ];
        gfx.DrawRectangle(new XConicGradientBrush(new XPoint(100.3, 50.3), 11, stripes) { Repeat = true },
            10, 10, 180, 80);
        return document;
    }
}
