using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages rendered into an output profile that is not sRGB, or as a press prints them, compared with Ghostscript rasterizing
/// the same bytes with that profile as its <c>-sOutputICCProfile</c>.
/// </summary>
/// <remarks>
/// Every page is of flat colour on whole pixels, or an image a sample to a pixel, so there is no
/// anti-aliasing to allow for. Ghostscript draws DeviceRGB and DeviceGray as sRGB and DeviceCMYK
/// through FOGRA39, as <see cref="IccColorManagement.Default"/> does, and converts each into the
/// output profile. A page drawn as a press prints it is compared with Ghostscript given that press
/// as its <c>-sProofProfile</c> as well.
/// </remarks>
[Rasterizing]
public class OutputSpaceFidelityTests
{
    private static readonly PageRenderOptions DisplayP3 = new()
    {
        ColorManagement = new IccColorManagement(IccColorManagement.Fogra39Coated, IccColorManagement.DisplayP3)
    };

    private static readonly PageRenderOptions AdobeRgb = new()
    {
        ColorManagement = new IccColorManagement(IccColorManagement.Fogra39Coated, IccColorManagement.AdobeRgb)
    };

    private static readonly PageRenderOptions Srgb = new() { ColorManagement = IccColorManagement.Default };

    private static readonly string[] Lights =
    [
        "1 0 0", "0 1 0", "0 0 1", "1 1 0", "0 1 1", "1 0 1",
        "0.5 0.5 0.5", "0.2 0.4 0.6", "0.9 0.6 0.1", "0 0 0", "1 1 1", "0.3 0.7 0.2"
    ];

    private static readonly string[] Inks =
    [
        "1 0 0 0", "0 1 0 0", "0 0 1 0", "0 0 0 1", "1 1 0 0", "0 1 1 0",
        "1 0 1 0", "0.5 0.5 0.5 0.5", "0.2 0.1 0.6 0", "0 0 0 0.5", "1 1 1 1", "0.75 0.68 0.67 0.9"
    ];

    private static readonly string[] Greys = ["0", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "0.95", "1"];

    private static readonly string[] LabColoursInsideSrgb =
    [
        "50 20 -30", "70 -20 40", "30 10 10", "90 0 5", "60 40 20", "40 -10 -30",
        "80 -30 10", "20 5 -15", "55 0 0", "65 25 -10", "45 -25 25", "75 10 30"
    ];

    private static readonly string[] LabColoursPastSrgbInDisplayP3 =
    [
        "56 88 78", "80 -86 63", "68 35 78", "50 78 45", "68 -52 -8", "80 17 90"
    ];

    private static readonly string[] LabColoursPastSrgbInAdobeRgb =
    [
        "80 -100 60", "78 -58 -14", "58 -62 42", "70 -75 25", "40 -45 25", "50 -60 35"
    ];

    // Short of the corners of Display P3, where Ghostscript's arithmetic for a CalRGB space is up to
    // 21 levels off. CieColourOutsideSrgbTests pins those.
    private static readonly string[] CalRgbColoursPastSrgb =
    [
        "0.95 0.2 0.3", "0.3 0.9 0.3", "0.9 0.9 0.2", "0.2 0.85 0.8", "1 0.3 0.7", "0.9 0.15 0.3"
    ];

    // Display P3's primaries, so that each colour of the space is inside that output.
    private const string CalRgbOfP3 =
        "[/CalRGB << /WhitePoint [0.95046 1 1.08906] /Gamma [2.2 2.2 2.2] /Matrix [0.48657 0.22897 0 0.26567 0.69174 0.04511 0.19822 0.07929 1.04394] >>]";

    private const string Lab = "[/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-128 127 -128 127] >>]";

    private static PdfDocument Fills(string[] colours, PdfItem space) =>
        HandWritten.Page("/L cs " + Squares(colours, "sc"), 120, 40, (document, page) =>
            HandWritten.Resource(document, page, "/ColorSpace", "/L", space));

    private static string Squares(string[] colours, string setColour) => string.Join(" ", colours.Select((colour, index) =>
        $"{colour} {setColour} {index % 6 * 20} {index / 6 * 20} 20 20 re f"));

    private static PdfDocument Fills(string[] colours, string setColour) => HandWritten.Page(Squares(colours, setColour), 120, 40);

    private static byte[] CmykSamples() =>
        Enumerable.Range(0, 256).SelectMany(pixel =>
        {
            var x = pixel % 16;
            var y = pixel / 16;
            return new[] { (byte)(x * 17), (byte)(y * 17), (byte)((15 - x) * 8), (byte)((x + y) * 4) };
        }).ToArray();

    private static byte[] RgbSamples() =>
        Enumerable.Range(0, 256).SelectMany(pixel =>
        {
            var x = pixel % 16;
            var y = pixel / 16;
            return new[] { (byte)(x * 17), (byte)(y * 17), (byte)(255 - x * 17) };
        }).ToArray();

    // The 16 by 16 samples each drawn as a block of `block` by `block`, so that at 13 the image
    // has more samples than an RGB lattice has points.
    private static PdfDocument ImagePage(int block, System.Func<PdfDocument, PdfItem> space) => ImagePage(RgbSamples(), 3, block, space);

    private static PdfDocument ImagePage(byte[] samples, int components, int block, System.Func<PdfDocument, PdfItem> space)
    {
        var side = 16 * block;
        var large = Enumerable.Range(0, side * side).SelectMany(pixel =>
            samples.Skip((pixel / side / block * 16 + pixel % side / block) * components).Take(components)).ToArray();
        return HandWritten.Page($"q {side} 0 0 {side} 0 0 cm /Im1 Do Q", side, side, (document, page) =>
            HandWritten.Image(document, page, "/Im1", large, image =>
            {
                image.Elements.SetInteger("/Width", side);
                image.Elements.SetInteger("/Height", side);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements["/ColorSpace"] = space(document);
            }));
    }

    private static PdfArray AdobeRgbSpace(PdfDocument document) => Profiles.IccBased(document, Profiles.AdobeRgb, 3);

    // Measured 0.028, and 0.
    [Test]
    public void DeviceRgbFills() =>
        Fidelity.Of(Fills(Lights, "rg"), nameof(DeviceRgbFills), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.194, and 0.
    [Test]
    public void DeviceGrayFills() =>
        Fidelity.Of(Fills(Greys, "g"), nameof(DeviceGrayFills), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.028, and 0.
    [Test]
    public void DeviceCmykFillsThroughTheDefaultCmykProfile() =>
        Fidelity.Of(Fills(Inks, "k"), nameof(DeviceCmykFillsThroughTheDefaultCmykProfile), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.000, and 0.
    [Test]
    public void LabFills() =>
        Fidelity.Of(HandWritten.Page("/L cs " + Squares(LabColoursInsideSrgb, "sc"), 120, 40, (document, page) =>
                HandWritten.Resource(document, page, "/ColorSpace", "/L",
                    new PdfLiteral("[/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-100 100 -100 100] >>]"))),
                nameof(LabFills), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.000, and 0. Held to sRGB on the way, as it once was, 3.917.
    [Test]
    public void LabFillsOutsideSrgb() =>
        Fidelity.Of(Fills(LabColoursPastSrgbInDisplayP3, new PdfLiteral(Lab)), nameof(LabFillsOutsideSrgb), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.000, and 0. Held to sRGB on the way, 4.361.
    [Test]
    public void LabFillsOutsideSrgbIntoAdobeRgb() =>
        Fidelity.Of(Fills(LabColoursPastSrgbInAdobeRgb, new PdfLiteral(Lab)), nameof(LabFillsOutsideSrgbIntoAdobeRgb), AdobeRgb)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.722, and 0. Held to sRGB on the way, 5.139.
    [Test]
    public void CalRgbFillsOutsideSrgb() =>
        Fidelity.Of(Fills(CalRgbColoursPastSrgb, new PdfLiteral(CalRgbOfP3)), nameof(CalRgbFillsOutsideSrgb), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 2, shareOverThreshold: 0);

    // Measured 0.027, and 0.
    [Test]
    public void AnIccBasedImageInAdobeRgb() =>
        Fidelity.Of(ImagePage(1, AdobeRgbSpace), nameof(AnIccBasedImageInAdobeRgb), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.081, through the lattice, and 0.
    [Test]
    public void AnIccBasedImageInAdobeRgbOfMoreSamplesThanTheLatticeHasPoints() =>
        Fidelity.Of(ImagePage(13, AdobeRgbSpace), nameof(AnIccBasedImageInAdobeRgbOfMoreSamplesThanTheLatticeHasPoints), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.052, through the lattice, and 0.
    [Test]
    public void ADeviceRgbImageOfMoreSamplesThanTheLatticeHasPoints() =>
        Fidelity.Of(ImagePage(13, _ => new PdfName("/DeviceRGB")), nameof(ADeviceRgbImageOfMoreSamplesThanTheLatticeHasPoints), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.056, and 0.
    [Test]
    public void DeviceRgbFillsIntoAdobeRgb() =>
        Fidelity.Of(Fills(Lights, "rg"), nameof(DeviceRgbFillsIntoAdobeRgb), AdobeRgb)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.056, and 0.
    [Test]
    public void DeviceCmykFillsIntoAdobeRgb() =>
        Fidelity.Of(Fills(Inks, "k"), nameof(DeviceCmykFillsIntoAdobeRgb), AdobeRgb)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.126, through the lattice, and 0. Converted exactly it measured 0.105.
    [Test]
    public void ADeviceCmykImageOfMoreSamplesThanTheLatticeHasPointsIntoAdobeRgb() =>
        Fidelity.Of(ImagePage(CmykSamples(), 4, 28, _ => new PdfName("/DeviceCMYK")),
                nameof(ADeviceCmykImageOfMoreSamplesThanTheLatticeHasPointsIntoAdobeRgb), AdobeRgb)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // Measured 0.113, through the lattice, and 0.
    [Test]
    public void ADeviceCmykImageOfMoreSamplesThanTheLatticeHasPoints() =>
        Fidelity.Of(ImagePage(CmykSamples(), 4, 28, _ => new PdfName("/DeviceCMYK")),
                nameof(ADeviceCmykImageOfMoreSamplesThanTheLatticeHasPoints), DisplayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

    // ----- As a press prints it -----------------------------------------------------------------

    public enum Display
    {
        Srgb,
        DisplayP3,
        AdobeRgb
    }

    // The same press in a file of other bytes. Handed the very profile a page's inks are in,
    // Ghostscript 10.08 separates the first colour of the page a second time and no other.
    private static readonly PageColorProfile Press = PageColorProfile.Read(Profiles.Fogra39ByAnotherName());

    private static PageRenderOptions Proof(Display display) => Proof(display, Press);

    private static PageRenderOptions Proof(Display display, PageColorProfile press) => new()
    {
        ColorManagement = new IccColorManagement(IccColorManagement.Fogra39Coated, display switch
        {
            Display.DisplayP3 => IccColorManagement.DisplayP3,
            Display.AdobeRgb => IccColorManagement.AdobeRgb,
            _ => null
        }, press)
    };

    private static void ShouldProof(PdfDocument document, Display display, string name, double meanChannelDifference = 0.5) =>
        Fidelity.Of(document, name + "On" + display, Proof(display)).ShouldBeWithin(meanChannelDifference, shareOverThreshold: 0);

    // Measured 0.028, 0.000 and 0.028.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void DeviceRgbFillsAsAPressPrintsThem(Display display) =>
        ShouldProof(Fills(Lights, "rg"), display, nameof(DeviceRgbFillsAsAPressPrintsThem));

    // Measured 0.028, 0.000 and 0.028.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void DeviceGrayFillsAsAPressPrintsThem(Display display) =>
        ShouldProof(Fills(Greys, "g"), display, nameof(DeviceGrayFillsAsAPressPrintsThem));

    // Measured 0.028, 0.000 and 0.000.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void InksOfAnotherProfileAsAPressPrintsThem(Display display) =>
        ShouldProof(Fills(Inks, "k"), display, nameof(InksOfAnotherProfileAsAPressPrintsThem));

    // Measured 0.306, 0.278 and 0.333, all of it in the one fill Ghostscript separates twice. Were
    // it to separate all of them, 3.0.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void InksOfThePresssOwnProfile(Display display) =>
        Fidelity.Of(Fills(Inks, "k"), nameof(InksOfThePresssOwnProfile) + "On" + display, Proof(display, IccColorManagement.Fogra39Coated))
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);

    // Measured 0.000 on each, and 0.861, 0.472 and 0.250 from Ghostscript 10.02.1, which CI has.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void LabFillsAsAPressPrintsThem(Display display) =>
        ShouldProof(Fills([.. LabColoursPastSrgbInDisplayP3, .. LabColoursPastSrgbInAdobeRgb], new PdfLiteral(Lab)), display,
            nameof(LabFillsAsAPressPrintsThem), 1.5);

    // Measured 0.361, 0.278 and 0.306.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void CalRgbFillsAsAPressPrintsThem(Display display) =>
        ShouldProof(Fills(CalRgbColoursPastSrgb, new PdfLiteral(CalRgbOfP3)), display, nameof(CalRgbFillsAsAPressPrintsThem), 1);

    // Measured 0.000 on each but the last, which is 0.167.
    [Test]
    [Arguments("Perceptual")]
    [Arguments("Saturation")]
    [Arguments("AbsoluteColorimetric")]
    public void AnIccBasedColourIsSeparatedUnderTheIntentInForce(string intent) =>
        ShouldProof(HandWritten.Page($"/{intent} ri /L cs " + Squares(Lights, "sc"), 120, 40, (document, page) =>
                HandWritten.Resource(document, page, "/ColorSpace", "/L", AdobeRgbSpace(document))), Display.Srgb,
            nameof(AnIccBasedColourIsSeparatedUnderTheIntentInForce) + intent);

    // Measured 0.028, 0.028 and 0.167. Kept to relative colorimetric, 0.917, 0.917 and 7.167.
    [Test]
    [Arguments("Perceptual")]
    [Arguments("Saturation")]
    [Arguments("AbsoluteColorimetric")]
    public void AGrayIsSeparatedUnderTheIntentInForce(string intent) =>
        ShouldProof(HandWritten.Page($"/{intent} ri " + Squares(Greys, "g"), 120, 40), Display.Srgb,
            nameof(AGrayIsSeparatedUnderTheIntentInForce) + intent);

    // Measured 0.083 on each, and 0.278 from Ghostscript 10.02.1. Kept to relative colorimetric,
    // 0.889, 0.889 and 6.583.
    [Test]
    [Arguments("Perceptual")]
    [Arguments("Saturation")]
    [Arguments("AbsoluteColorimetric")]
    public void ALabColourIsSeparatedUnderTheIntentInForce(string intent) =>
        ShouldProof(HandWritten.Page($"/{intent} ri /L cs " + Squares(LabColoursInsideSrgb, "sc"), 120, 40, (document, page) =>
                HandWritten.Resource(document, page, "/ColorSpace", "/L", new PdfLiteral(Lab))), Display.Srgb,
            nameof(ALabColourIsSeparatedUnderTheIntentInForce) + intent);

    // Measured 0.115, 0.085 and 0.079.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void ALargeDeviceRgbImageAsAPressPrintsIt(Display display) =>
        ShouldProof(ImagePage(13, _ => new PdfName("/DeviceRGB")), display, nameof(ALargeDeviceRgbImageAsAPressPrintsIt));

    // Measured 0.145, 0.095 and 0.083.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void ALargeIccBasedImageAsAPressPrintsIt(Display display) =>
        ShouldProof(ImagePage(13, AdobeRgbSpace), display, nameof(ALargeIccBasedImageAsAPressPrintsIt));

    // Measured 0.182, 0.132 and 0.141.
    [Test]
    [Arguments(Display.Srgb)]
    [Arguments(Display.DisplayP3)]
    [Arguments(Display.AdobeRgb)]
    public void ALargeDeviceCmykImageAsAPressPrintsIt(Display display) =>
        ShouldProof(ImagePage(CmykSamples(), 4, 28, _ => new PdfName("/DeviceCMYK")), display,
            nameof(ALargeDeviceCmykImageAsAPressPrintsIt));

    // What those are worth: the page drawn with no press, against Ghostscript's proof. Measured 30.750.
    [Test]
    public void APageThatIsNotProofedIsFarFromGhostscriptsProof() =>
        Fidelity.Of(Fills(Lights, "rg"), nameof(APageThatIsNotProofedIsFarFromGhostscriptsProof), Srgb, ghostscriptProof: Press)
            .MeanChannelDifference.Should().BeGreaterThan(5);

    // What the comparisons above are worth: each page drawn into one space and compared with
    // Ghostscript's drawing into the other. Measured 19.9, 20.0, 6.6 and 9.4.
    [Test]
    public void APageDrawnIntoOneSpaceIsFarFromGhostscriptsDrawingIntoTheOther()
    {
        var p3AgainstSrgb = Fidelity.Of(Fills(Lights, "rg"), "DeviceRgbFillsP3AgainstSrgb", DisplayP3,
            ghostscriptOutput: PageColorProfile.Read(Profiles.Srgb));
        var srgbAgainstP3 = Fidelity.Of(Fills(Lights, "rg"), "DeviceRgbFillsSrgbAgainstP3", Srgb,
            ghostscriptOutput: IccColorManagement.DisplayP3);
        var cmykAgainstSrgb = Fidelity.Of(Fills(Inks, "k"), "DeviceCmykFillsP3AgainstSrgb", DisplayP3,
            ghostscriptOutput: PageColorProfile.Read(Profiles.Srgb));
        var adobeAgainstP3 = Fidelity.Of(Fills(Lights, "rg"), "DeviceRgbFillsAdobeRgbAgainstP3", AdobeRgb,
            ghostscriptOutput: IccColorManagement.DisplayP3);

        p3AgainstSrgb.MeanChannelDifference.Should().BeGreaterThan(5);
        srgbAgainstP3.MeanChannelDifference.Should().BeGreaterThan(5);
        cmykAgainstSrgb.MeanChannelDifference.Should().BeGreaterThan(5);
        adobeAgainstP3.MeanChannelDifference.Should().BeGreaterThan(5);
    }
}
