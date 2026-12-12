using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// CalGray and CalRGB pages rendered here with no colour management, compared with Ghostscript's
/// rasterization of the same bytes. Ghostscript draws a calibrated space by its white point, gamma
/// and matrix, and so does page rendering. Drawn as DeviceRGB and DeviceGray, which is how they were
/// drawn before, the CalRGB fills measured 5.7 from it, the CalGray fills 12.6 and the images 0.94.
/// </summary>
/// <remarks>
/// Every colour is inside sRGB. Outside it Ghostscript's own clipping decides the colour, and
/// 10.02.1, which CI installs, and 10.08 do not agree.
/// </remarks>
[Rasterizing]
public class CalibratedFidelityTests
{
    private const string SrgbLike =
        "/WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505]";

    private const string D50Srgb =
        "/WhitePoint [0.9642 1 0.8249] /Gamma [1.8 1.8 1.8] /Matrix [0.4360747 0.2225045 0.0139322 0.3850649 0.7168786 0.0971045 0.1430804 0.0606169 0.7141733]";

    private static PdfDocument PageWith(string content, params (string Name, string Space)[] spaces) =>
        HandWritten.Page(content, page: (document, page) =>
        {
            foreach (var (name, space) in spaces)
                HandWritten.Resource(document, page, "/ColorSpace", name, new PdfLiteral(space));
        });

    [Test]
    public void CalRgbFills() =>
        Fidelity.Of(PageWith(
                "/Srgb cs 0.2 0.6 0.8 sc 10 10 55 60 re f 0.8 0.3 0.4 sc 72 10 55 60 re f 0.5 0.5 0.5 sc 135 10 55 60 re f " +
                "/D50 cs 0.2 0.6 0.8 sc 10 80 55 60 re f 0.8 0.3 0.4 sc 72 80 55 60 re f 0.5 0.5 0.5 sc 135 80 55 60 re f",
                ("/Srgb", "[/CalRGB << " + SrgbLike + " >>]"),
                ("/D50", "[/CalRGB << " + D50Srgb + " >>]")),
            nameof(CalRgbFills), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.3, shareOverThreshold: 0.001);

    [Test]
    public void CalGrayFills() =>
        Fidelity.Of(PageWith(
                "/G22 cs 0.25 sc 10 10 55 60 re f 0.5 sc 72 10 55 60 re f 0.75 sc 135 10 55 60 re f " +
                "/G1 cs 0.25 sc 10 80 40 60 re f 0.5 sc 55 80 40 60 re f /D50 cs 0.5 sc 100 80 40 60 re f /Black cs 0.5 sc 145 80 45 60 re f",
                ("/G22", "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]"),
                ("/G1", "[/CalGray << /WhitePoint [0.9505 1 1.089] >>]"),
                ("/D50", "[/CalGray << /WhitePoint [0.9642 1 0.8249] /Gamma 1.8 >>]"),
                ("/Black", "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 /BlackPoint [0.05 0.05 0.05] >>]")),
            nameof(CalGrayFills), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.25, shareOverThreshold: 0.001);

    // A CalRGB image of 4 by 2 samples and a CalGray image of 8 by 1, with no anti-aliasing, as
    // Ghostscript draws an image, so each sample is a block of one colour.
    [Test]
    public void ACalRgbImageAndACalGrayImage() =>
        Fidelity.Of(HandWritten.Page("q 120 0 0 60 10 80 cm /Rgb Do Q q 120 0 0 60 10 10 cm /Gray Do Q", page: (document, page) =>
            {
                HandWritten.Image(document, page, "/Rgb",
                    [51, 153, 204, 204, 77, 102, 128, 128, 128, 230, 200, 40, 60, 120, 90, 20, 180, 150, 100, 60, 200, 160, 160, 60],
                    image =>
                    {
                        image.Elements["/Width"] = new PdfInteger(4);
                        image.Elements["/Height"] = new PdfInteger(2);
                        image.Elements["/BitsPerComponent"] = new PdfInteger(8);
                        image.Elements["/ColorSpace"] = new PdfLiteral("[/CalRGB << " + SrgbLike + " >>]");
                    });
                HandWritten.Image(document, page, "/Gray", [0, 36, 73, 109, 146, 182, 219, 255], image =>
                {
                    image.Elements["/Width"] = new PdfInteger(8);
                    image.Elements["/Height"] = new PdfInteger(1);
                    image.Elements["/BitsPerComponent"] = new PdfInteger(8);
                    image.Elements["/ColorSpace"] = new PdfLiteral("[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]");
                });
            }),
            nameof(ACalRgbImageAndACalGrayImage), new PageRenderOptions { Scale = 2, AntiAlias = false })
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0.001);
}
