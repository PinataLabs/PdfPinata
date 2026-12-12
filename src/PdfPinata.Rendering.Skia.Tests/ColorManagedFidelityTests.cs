using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages rendered with <see cref="IccColorManagement"/>, compared with Ghostscript's rasterization
/// of the same bytes: the colours a profile makes of CMYK and of an RGB that is not sRGB, which a
/// render with no colour management cannot match.
/// </summary>
/// <remarks>
/// <para>
/// Ghostscript is given the FOGRA39 profile for DeviceCMYK by <see cref="Ghostscript.Configure"/>,
/// and with it draws what the engine draws under the relative colorimetric intent with black point
/// compensation, which is <see cref="IccColorManagement.Default"/>. Every page is of flat colour
/// drawn on whole pixels, so there is no anti-aliasing to allow for, and each limit is a rounding
/// of a channel or two above what was measured.
/// </para>
/// <para>
/// Ghostscript does not draw DeviceCMYK through a document's output intent unless it is asked to.
/// The page with one is still compared with it, because the intent names the profile Ghostscript
/// has been given: the test is that page rendering reads the intent, and it is rendered with no
/// default CMYK profile so that nothing else could have drawn those colours.
/// </para>
/// </remarks>
[Rasterizing]
public class ColorManagedFidelityTests
{
    private static readonly PageRenderOptions Managed = new() { ColorManagement = IccColorManagement.Default };

    private static readonly PageRenderOptions WithNoDefaultCmyk = new() { ColorManagement = new IccColorManagement(null) };

    // Twelve squares of 20 points: the inks alone, their overprints, tints, and black with and
    // without the others under it.
    private static readonly string[] Inks =
    [
        "1 0 0 0", "0 1 0 0", "0 0 1 0", "0 0 0 1", "1 1 0 0", "0 1 1 0",
        "1 0 1 0", "0.5 0.5 0.5 0.5", "0.2 0.1 0.6 0", "0 0 0 0.5", "1 1 1 1", "0.75 0.68 0.67 0.9"
    ];

    private static string Squares(string setColour) => string.Join(" ", Inks.Select((ink, index) =>
        $"{ink} {setColour} {index % 6 * 20} {index / 6 * 20} 20 20 re f"));

    // 16 by 16 samples: cyan across, magenta down, yellow and black rising along the diagonals.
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

    private static PdfDocument ImagePage(byte[] samples, System.Func<PdfDocument, PdfItem> space) =>
        HandWritten.Page("q 16 0 0 16 0 0 cm /Im1 Do Q", 16, 16, (document, page) =>
            HandWritten.Image(document, page, "/Im1", samples, image =>
            {
                image.Elements.SetInteger("/Width", 16);
                image.Elements.SetInteger("/Height", 16);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements["/ColorSpace"] = space(document);
            }));

    // The 16 by 16 samples each drawn as a block of `block` by `block`, so that the image has more
    // samples than a lattice has points and the same colours in the same shares as the image above.
    private static PdfDocument LargeImagePage(byte[] samples, int components, int block, System.Func<PdfDocument, PdfItem> space)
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

    // What the comparisons below are worth: rendered with no colour management, the same pages
    // measured 30.0 for the fills, 19.6 for the CMYK image and 11.4 for the RGB one.
    [Test]
    public void WithNoColourManagementTheSamePagesAreFarFromGhostscripts()
    {
        var fills = Fidelity.Of(HandWritten.Page(Squares("k"), 120, 40), "DeviceCmykFillsUnmanaged");
        var cmyk = Fidelity.Of(ImagePage(CmykSamples(), _ => new PdfName("/DeviceCMYK")), "ADeviceCmykImageUnmanaged");
        var rgb = Fidelity.Of(ImagePage(RgbSamples(), document => Profiles.IccBased(document, Profiles.AdobeRgb, 3)),
            "AnIccBasedRgbImageUnmanaged");

        fills.MeanChannelDifference.Should().BeGreaterThan(20);
        cmyk.MeanChannelDifference.Should().BeGreaterThan(12);
        rgb.MeanChannelDifference.Should().BeGreaterThan(7);
    }

    // Measured 0.056 and 0: a channel of two of the twelve squares is one level apart.
    [Test]
    public void DeviceCmykFillsThroughTheDefaultCmykProfile()
    {
        var document = HandWritten.Page(Squares("k"), 120, 40);

        Fidelity.Of(document, nameof(DeviceCmykFillsThroughTheDefaultCmykProfile), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.000 for perceptual and for saturation, and 0.028 for absolute colorimetric.
    [Test]
    [Arguments("Perceptual")]
    [Arguments("Saturation")]
    [Arguments("AbsoluteColorimetric")]
    public void DeviceCmykFillsUnderAnIntentTheContentNames(string intent)
    {
        var document = HandWritten.Page("/" + intent + " ri " + Squares("k"), 120, 40);

        Fidelity.Of(document, nameof(DeviceCmykFillsUnderAnIntentTheContentNames) + "-" + intent, Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.056 and 0, as the default profile measures: it is the same profile.
    [Test]
    public void DeviceCmykFillsThroughTheDocumentsOutputIntent()
    {
        var document = HandWritten.Page(Squares("k"), 120, 40, (document, _) =>
            Profiles.SetCmykOutputIntent(document, Profiles.Fogra39));

        Fidelity.Of(document, nameof(DeviceCmykFillsThroughTheDocumentsOutputIntent), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.056 and 0.
    [Test]
    public void IccBasedCmykFillsThroughTheirOwnProfile()
    {
        var document = HandWritten.Page("/Cs1 cs " + Squares("sc"), 120, 40, (document, page) =>
            HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", Profiles.IccBased(document, Profiles.Fogra39, 4)));

        Fidelity.Of(document, nameof(IccBasedCmykFillsThroughTheirOwnProfile), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.115 and 0. A sample is a pixel, so nothing is resampled.
    [Test]
    public void AnIccBasedCmykImage()
    {
        var document = ImagePage(CmykSamples(), document => Profiles.IccBased(document, Profiles.Fogra39, 4));

        Fidelity.Of(document, nameof(AnIccBasedCmykImage), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.115 and 0.
    [Test]
    public void ADeviceCmykImage()
    {
        var document = ImagePage(CmykSamples(), _ => new PdfName("/DeviceCMYK"));

        Fidelity.Of(document, nameof(ADeviceCmykImage), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.046 and 0.
    [Test]
    public void AnIccBasedImageInAnRgbThatIsNotSrgb()
    {
        var document = ImagePage(RgbSamples(), document => Profiles.IccBased(document, Profiles.AdobeRgb, 3));

        Fidelity.Of(document, nameof(AnIccBasedImageInAnRgbThatIsNotSrgb), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // 448 by 448 samples, past the 21 to the fourth points of a CMYK lattice. Measured 0.145 and
    // 0, where the same colours converted one at a time measure 0.115, which is the limit's base.
    [Test]
    public void ADeviceCmykImageOfMoreSamplesThanTheLatticeHasPoints()
    {
        var document = LargeImagePage(CmykSamples(), 4, 28, _ => new PdfName("/DeviceCMYK"));

        Fidelity.Of(document, nameof(ADeviceCmykImageOfMoreSamplesThanTheLatticeHasPoints), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.115 + 0.05, shareOverThreshold: 0);
    }

    // 208 by 208 samples, past the 33 cubed points of an RGB lattice. Measured 0.092 and 0, where
    // the same colours converted one at a time measure 0.046, which is the limit's base.
    [Test]
    public void AnIccBasedImageInAnRgbThatIsNotSrgbOfMoreSamplesThanTheLatticeHasPoints()
    {
        var document = LargeImagePage(RgbSamples(), 3, 13, document => Profiles.IccBased(document, Profiles.AdobeRgb, 3));

        Fidelity.Of(document, nameof(AnIccBasedImageInAnRgbThatIsNotSrgbOfMoreSamplesThanTheLatticeHasPoints), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.046 + 0.05, shareOverThreshold: 0);
    }

    // Measured 1.125 and 0. The difference is faint vertical bands the whole way along: page
    // rendering converts the shading's colours at its stops and the device blends between them in
    // RGB, where Ghostscript converts the inks of each band it paints.
    [Test]
    public void AnAxialShadingInDeviceCmyk()
    {
        var document = HandWritten.Page("/Sh1 sh", 120, 40, (document, page) =>
            HandWritten.Resource(document, page, "/Shading", "/Sh1", HandWritten.Object(document,
                ("/ShadingType", "2"), ("/ColorSpace", "/DeviceCMYK"), ("/Coords", "[0 0 120 0]"),
                ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [1 0 0 0] /C1 [0 1 1 0.2] /N 1 >>"))));

        Fidelity.Of(document, nameof(AnAxialShadingInDeviceCmyk), Managed)
            .ShouldBeWithin(meanChannelDifference: 1.5, shareOverThreshold: 0);
    }
}
