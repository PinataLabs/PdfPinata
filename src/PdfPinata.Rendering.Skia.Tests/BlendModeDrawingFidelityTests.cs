using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

[Rasterizing]
public class BlendModeDrawingFidelityTests
{
    [Test]
    public void APageDrawnInBlendModesRendersAsGhostscriptDrawsIt()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;

        var form = new XForm(document, XUnit.FromPoint(80), XUnit.FromPoint(60));
        using (var inside = XGraphics.FromForm(form))
            inside.DrawRectangle(XBrushes.Orange, 0, 0, 80, 60);

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(XBrushes.Firebrick, 0, 0, 100, 150);
            gfx.DrawRectangle(XBrushes.SeaGreen, 100, 0, 100, 150);

            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawEllipse(XBrushes.Orange, 20, 10, 160, 50);
            gfx.BlendMode = XBlendMode.Screen;
            gfx.DrawLine(new XPen(XColors.RoyalBlue, 20), 10, 80, 190, 80);
            gfx.BlendMode = XBlendMode.Difference;
            gfx.DrawImage(form, 60, 85);
            gfx.BlendMode = XBlendMode.Luminosity;
            var band = new XRect(10, 120, 180, 20);
            gfx.DrawRectangle(new XLinearGradientBrush(band, XColors.Black, XColors.White,
                XLinearGradientMode.Horizontal), band);
        }

        Fidelity.Of(document, nameof(APageDrawnInBlendModesRendersAsGhostscriptDrawsIt), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.0, shareOverThreshold: 0.002);
    }
}
