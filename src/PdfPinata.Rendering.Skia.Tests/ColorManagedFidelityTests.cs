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

    private static readonly string[] Lights =
    [
        "1 0 0", "0 1 0", "0 0 1", "1 1 0", "0 1 1", "1 0 1",
        "0.5 0.5 0.5", "0.2 0.4 0.6", "0.9 0.6 0.1", "0 0 0", "1 1 1", "0.3 0.7 0.2"
    ];

    private static readonly string[] LightsAdobeRgbDoesNotClipToSrgbs = Lights[6..];

    private static string Squares(string setColour) => Squares(Inks, setColour);

    private static string Squares(string[] colours, string setColour) => string.Join(" ", colours.Select((colour, index) =>
        $"{colour} {setColour} {index % 6 * 20} {index / 6 * 20} 20 20 re f"));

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

    // Measured mean 0.083 and share 0, against 13.167 before the pattern was painted again. The
    // tint is selected under the default intent and the page then asks for absolute colorimetric,
    // which Ghostscript draws it under: it converts an uncoloured pattern's colour when it paints.
    // Four of the twelve inks of the fills above.
    [Test]
    public void AnUncolouredTilingPatternSelectedBeforeTheIntentChanges()
    {
        var document = HandWritten.Page(
            string.Join(" ", new[] { "1 0 0 0", "0 1 1 0", "1 1 1 1", "0.2 0.1 0.6 0" }.Select((ink, index) =>
                $"/Cs1 cs {ink} /P1 scn /AbsoluteColorimetric ri {index * 20} 0 20 20 re f /RelativeColorimetric ri")),
            80, 20, (document, page) =>
            {
                HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", new PdfLiteral("[/Pattern /DeviceCMYK]"));
                HandWritten.Resource(document, page, "/Pattern", "/P1", HandWritten.Stream(document, "0 0 20 20 re f",
                    ("/PatternType", "1"), ("/PaintType", "2"), ("/TilingType", "1"), ("/BBox", "[0 0 20 20]"),
                    ("/XStep", "20"), ("/YStep", "20"), ("/Resources", "<< >>")));
            });

        Fidelity.Of(document, nameof(AnUncolouredTilingPatternSelectedBeforeTheIntentChanges), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    private static void SetDefault(PdfDocument document, PdfPage page, string name, byte[] profile, int components) =>
        HandWritten.Resource(document, page, "/ColorSpace", name, Profiles.IccBased(document, profile, components));

    // Measured 0.056 and 0, and 30.0 with the default not read. With no default CMYK profile only
    // /DefaultCMYK can have drawn these colours; Ghostscript draws DeviceCMYK through FOGRA39
    // whether it reads the default or not, and does read it.
    [Test]
    public void DeviceCmykFillsThroughTheDefaultCmykSpace()
    {
        var document = HandWritten.Page(Squares("k"), 120, 40, (document, page) =>
            SetDefault(document, page, "/DefaultCMYK", Profiles.Fogra39, 4));

        Fidelity.Of(document, nameof(DeviceCmykFillsThroughTheDefaultCmykSpace), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.115 and 0, and 19.6 with the default not read.
    [Test]
    public void ADeviceCmykImageThroughTheDefaultCmykSpace()
    {
        var document = ImagePage(CmykSamples(), _ => new PdfName("/DeviceCMYK"));
        SetDefault(document, document.Pages[0], "/DefaultCMYK", Profiles.Fogra39, 4);

        Fidelity.Of(document, nameof(ADeviceCmykImageThroughTheDefaultCmykSpace), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.083 and 0, and 6.04 with the default not read.
    [Test]
    public void DeviceRgbFillsThroughTheDefaultRgbSpace()
    {
        var document = HandWritten.Page(Squares(Lights, "rg") + " /DeviceRGB cs 0.8 0.2 0.4 sc 0 0 10 10 re f", 120, 40,
            (document, page) => SetDefault(document, page, "/DefaultRGB", Profiles.AdobeRgb, 3));

        Fidelity.Of(document, nameof(DeviceRgbFillsThroughTheDefaultRgbSpace), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.046 and 0, as the same samples measure in an ICCBased space of the same profile,
    // and 11.4 with the default not read.
    [Test]
    public void ADeviceRgbImageThroughTheDefaultRgbSpace()
    {
        var document = ImagePage(RgbSamples(), _ => new PdfName("/DeviceRGB"));
        SetDefault(document, document.Pages[0], "/DefaultRGB", Profiles.AdobeRgb, 3);

        Fidelity.Of(document, nameof(ADeviceRgbImageThroughTheDefaultRgbSpace), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.250 and 0, and 5.94 with no default read. The form's squares are drawn through
    // Adobe RGB and the page's after the form as they are, which is what Ghostscript draws: the
    // form's default is the form's alone.
    [Test]
    public void AFormsOwnDefaultRgbSpaceIsDrawnInTheFormAlone()
    {
        var row = Squares(LightsAdobeRgbDoesNotClipToSrgbs, "rg");
        var document = HandWritten.Page("/Fm1 Do 1 0 0 1 0 20 cm " + row, 120, 40, (document, page) =>
        {
            var form = HandWritten.Stream(document, row,
                ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 120 40]"));
            var colorSpaces = new PdfDictionary(document);
            colorSpaces.Elements["/DefaultRGB"] = Profiles.IccBased(document, Profiles.AdobeRgb, 3);
            var resources = new PdfDictionary(document);
            resources.Elements["/ColorSpace"] = colorSpaces;
            form.Elements["/Resources"] = resources;
            HandWritten.Resource(document, page, "/XObject", "/Fm1", form);
        });

        Fidelity.Of(document, nameof(AFormsOwnDefaultRgbSpaceIsDrawnInTheFormAlone), Managed)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.056 and 0, and 30.0 with the page's intent not read. Ghostscript does not read a
    // page's output intent, and is compared with because it draws DeviceCMYK through the profile
    // the page's intent names; with no default CMYK profile, only that intent can have drawn these.
    [Test]
    public void DeviceCmykFillsThroughThePagesOwnOutputIntent()
    {
        var document = HandWritten.Page(Squares("k"), 120, 40, (document, page) =>
        {
            Profiles.SetCmykOutputIntent(document, Profiles.Fogra39);
            page.Elements["/OutputIntents"] = document.Internals.Catalog.Elements["/OutputIntents"];
            document.Internals.Catalog.Elements.Remove("/OutputIntents");
        });

        Fidelity.Of(document, nameof(DeviceCmykFillsThroughThePagesOwnOutputIntent), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }
}
