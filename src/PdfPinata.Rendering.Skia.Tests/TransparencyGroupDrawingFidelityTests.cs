using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

[Rasterizing]
public class TransparencyGroupDrawingFidelityTests
{
    [Test]
    public void APageDrawnInGroupsRendersAsGhostscriptDrawsIt()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(XBrushes.Firebrick, 0, 0, 100, 150);
            gfx.DrawRectangle(XBrushes.SeaGreen, 100, 0, 100, 150);

            foreach (var (top, opacity, isolated) in new[] { (5, 0.5, true), (40, 0.5, false), (75, 1.0, true), (110, 1.0, false) })
            {
                using (gfx.BeginTransparencyGroup(new XRect(10, top, 180, 30), opacity, isolated))
                {
                    gfx.BlendMode = XBlendMode.Multiply;
                    gfx.DrawEllipse(XBrushes.Orange, 20, top + 2, 60, 26);
                    gfx.BlendMode = XBlendMode.Normal;
                    gfx.DrawRectangle(XBrushes.RoyalBlue, 90, top + 5, 40, 20);
                    gfx.DrawRectangle(new XLinearGradientBrush(new XRect(140, top, 40, 30), XColors.Black,
                        XColors.White, XLinearGradientMode.Horizontal), 140, top + 5, 40, 20);
                }
            }
        }

        Fidelity.Of(document, nameof(APageDrawnInGroupsRendersAsGhostscriptDrawsIt), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.0, shareOverThreshold: 0.002);
    }
}
