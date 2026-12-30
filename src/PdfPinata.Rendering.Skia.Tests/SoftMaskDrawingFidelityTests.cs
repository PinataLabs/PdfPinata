using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

[Rasterizing]
public class SoftMaskDrawingFidelityTests
{
    [Test]
    public void APageDrawnThroughRecordedMasksRendersAsGhostscriptDrawsIt()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(XBrushes.Firebrick, 0, 0, 100, 150);
            gfx.DrawRectangle(XBrushes.SeaGreen, 100, 0, 100, 150);

            var top = new XRect(10, 10, 180, 60);
            XSoftMask fade, shape;
            using (gfx.BeginSoftMask(top, XSoftMaskKind.Luminosity, out fade))
                gfx.DrawRectangle(new XLinearGradientBrush(top, XColors.White, XColors.Black,
                    XLinearGradientMode.Horizontal), top);

            var state = gfx.Save();
            gfx.TranslateTransform(100, 110);
            gfx.RotateTransform(20);
            using (gfx.BeginSoftMask(new XRect(-70, -25, 140, 50), XSoftMaskKind.Alpha, out shape))
                gfx.DrawEllipse(XBrushes.Black, -70, -25, 140, 50);
            gfx.Restore(state);

            using (gfx.ApplySoftMask(fade))
            {
                gfx.DrawRectangle(XBrushes.RoyalBlue, 10, 10, 120, 60);
                gfx.DrawRectangle(XBrushes.Gold, 70, 25, 120, 30);
            }

            gfx.ScaleTransform(0.5, 2);
            using (gfx.ApplySoftMask(shape, isolated: false))
            {
                gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(0, 0), new XPoint(400, 0),
                    XColor.FromArgb(0, 255, 255, 255), XColors.White), 0, 0, 400, 75);
                gfx.BlendMode = XBlendMode.Multiply;
                gfx.DrawRectangle(XBrushes.Orange, 120, 40, 160, 20);
            }

            gfx.DrawRectangle(XBrushes.Black, 370, 35, 20, 8);
        }

        Fidelity.Of(document, nameof(APageDrawnThroughRecordedMasksRendersAsGhostscriptDrawsIt), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.0, shareOverThreshold: 0.002);
    }
}
