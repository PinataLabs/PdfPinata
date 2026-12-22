using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Images, palettes, shadings and soft-mask backdrops of a render given colour management: that
/// each goes through its profile under the right rendering intent, and in how few calls. The
/// colour management is <see cref="FakeColorManagement"/>, whose red is a colour's last
/// component, whose green is its first and whose blue says the intent.
/// </summary>
public class ColorManagementImageTests
{
    private const string DrawIm1 = "q 10 0 0 10 0 0 cm /Im1 Do Q";

    // 0.25 and what the fake answers for Perceptual and Saturation, as bytes.
    private const byte DefaultBlue = 64;
    private const byte PerceptualBlue = 128;
    private const byte SaturationBlue = 159;

    private static readonly byte[] CmykProfile = FakeProfile.Bytes(FakeProfile.Cmyk);
    private static readonly byte[] RgbProfile = FakeProfile.Bytes(FakeProfile.Rgb);
    private static readonly byte[] GrayProfile = FakeProfile.Bytes(FakeProfile.Gray);

    private static FakeColorManagement WithDefaultCmyk() => new() { DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9) };

    /// <summary>The resources' <c>/Im1</c>: an image of 8 bits a component unless the entries say otherwise.</summary>
    private static Action<PdfDocument, PdfDictionary> Image(byte[] data, int width, int height,
        Func<PdfDocument, PdfItem> space, params (string Key, object Value)[] more) =>
        (document, resources) =>
        {
            (string, object)[] entries =
                [("/Subtype", "/Image"), ("/Width", width.ToString()), ("/Height", height.ToString()), .. more];
            if (more.All(entry => entry.Key != "/BitsPerComponent"))
                entries = [.. entries, ("/BitsPerComponent", "8")];
            var image = Drawn.Stream(document, data, entries);
            image.Elements["/ColorSpace"] = space(document);
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
        };

    private static Func<PdfDocument, PdfItem> Named(string space) => _ => new PdfLiteral(space);

    private static Func<PdfDocument, PdfItem> IccBased(byte[] profile) => document =>
        new PdfArray(document, new PdfName("/ICCBased"), FakeProfile.Stream(document, profile).Reference);

    private static byte[] Repeated(byte[] pixel, int count) =>
        Enumerable.Range(0, count).SelectMany(_ => pixel).ToArray();

    private static byte[] PixelsOf(Drawn drawn) => drawn.Device.Images.Single().Image.Data.ToArray();

    // ----- Images -------------------------------------------------------------------------------

    [Test]
    public void AnImageIsConvertedInRunsOf4096SamplesAndNotOneAtATime()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1, Image(Repeated([10, 20, 30, 200], 100 * 100), 100, 100, Named("/DeviceCMYK")),
            colorManagement: management);

        management.Runs.Should().Equal(4096, 4096, 10000 - 2 * 4096);
        var pixels = PixelsOf(drawn);
        pixels.Should().HaveCount(100 * 100 * 4);
        pixels.Take(4).Should().Equal(200, 10, DefaultBlue, 255);
        pixels.Skip(pixels.Length - 4).Should().Equal(200, 10, DefaultBlue, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnImagesDecodeIsAppliedBeforeItsProfile()
    {
        var drawn = Drawn.Saved(DrawIm1,
            Image([0, 0, 0, 255], 1, 1, Named("/DeviceCMYK"), ("/Decode", "[1 0 0 1 0 1 1 0]")),
            colorManagement: WithDefaultCmyk());

        // 1 0 0 0 once decoded: no black, all of the first ink.
        PixelsOf(drawn).Should().Equal(0, 255, DefaultBlue, 255);
    }

    [Test]
    public void AnEightBitGrayImageIsOneRunOfItsLevelsHoweverManySamplesItHas()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved(DrawIm1, Image(Repeated([0, 51, 255], 3000), 9000, 1, IccBased(GrayProfile)),
            colorManagement: management);

        // The probe that says whether the profile is the output space, and then the image.
        management.Runs.Should().Equal(17, 256);
        PixelsOf(drawn).Take(12).Should().Equal(0, 0, DefaultBlue, 255, 51, 51, DefaultBlue, 255, 255, 255, DefaultBlue, 255);
    }

    [Test]
    public void ASixteenBitGrayImageIsConvertedSampleBySampleInRuns()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved(DrawIm1,
            Image([0x00, 0x00, 0xFF, 0xFF], 2, 1, IccBased(GrayProfile), ("/BitsPerComponent", "16")),
            colorManagement: management);

        management.Runs.Should().Equal(17, 2);
        PixelsOf(drawn).Should().Equal(0, 0, DefaultBlue, 255, 255, 255, DefaultBlue, 255);
    }

    [Test]
    public void AColourKeyIsReadOffTheSamplesAndNotOffWhatTheProfileMadeOfThem()
    {
        var drawn = Drawn.Saved(DrawIm1,
            Image([10, 20, 30, 40, 50, 60, 70, 80], 2, 1, Named("/DeviceCMYK"), ("/Mask", "[10 10 20 20 30 30 40 40]")),
            colorManagement: WithDefaultCmyk());

        PixelsOf(drawn).Should().Equal(40, 10, DefaultBlue, 0, 80, 50, DefaultBlue, 255);
    }

    [Test]
    public void AnImagesOwnIntentIsTheOneItIsConvertedUnder()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved("/Perceptual ri " + DrawIm1,
            Image([10, 20, 30, 200], 1, 1, Named("/DeviceCMYK"), ("/Intent", "/Saturation")), colorManagement: management);

        management.Created.Should().ContainSingle().Which.Intent.Should().Be(PageRenderingIntent.Saturation);
        PixelsOf(drawn).Should().Equal(200, 10, SaturationBlue, 255);
    }

    [Test]
    public void AnImageWithNoIntentOfItsOwnIsConvertedAgainForEachIntentItIsDrawnUnder()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1 + " " + DrawIm1 + " /Perceptual ri " + DrawIm1,
            Image([10, 20, 30, 200], 1, 1, Named("/DeviceCMYK")), colorManagement: management);

        var images = drawn.Device.Images.Select(call => call.Image).ToArray();
        images[1].Should().BeSameAs(images[0], "an image is read once for an intent");
        images[0].Data.ToArray().Should().Equal(200, 10, DefaultBlue, 255);
        images[2].Data.ToArray().Should().Equal(200, 10, PerceptualBlue, 255);
        management.Runs.Should().Equal(1, 1);
    }

    [Test]
    public void AnImageWithAnIntentOfItsOwnIsReadOnceWhateverTheGraphicsStateSays()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1 + " /Perceptual ri " + DrawIm1,
            Image([10, 20, 30, 200], 1, 1, Named("/DeviceCMYK"), ("/Intent", "/Saturation")), colorManagement: management);

        var images = drawn.Device.Images.Select(call => call.Image).ToArray();
        images[1].Should().BeSameAs(images[0]);
        management.Runs.Should().Equal(1);
    }

    [Test]
    public void ADeviceRgbOrDeviceGrayImageNeverReachesTheColourManagementAndIsReadOnceForEveryIntent()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1 + " /Perceptual ri " + DrawIm1 + " /Im2 Do", (document, resources) =>
        {
            Image([10, 20, 30], 1, 1, Named("/DeviceRGB"))(document, resources);
            Drawn.Add(document, resources, "/XObject", "/Im2", Drawn.Stream(document, [77], ("/Subtype", "/Image"),
                ("/Width", "1"), ("/Height", "1"), ("/ColorSpace", "/DeviceGray"), ("/BitsPerComponent", "8")));
        }, colorManagement: management);

        var images = drawn.Device.Images.Select(call => call.Image).ToArray();
        images[0].Data.ToArray().Should().Equal(10, 20, 30, 255);
        images[1].Should().BeSameAs(images[0]);
        images[2].Data.ToArray().Should().Equal(77, 77, 77, 255);
        management.Created.Should().BeEmpty();
        management.Runs.Should().BeEmpty();
    }

    [Test]
    public void AnInlineImageIsConvertedUnderTheIntentInForce()
    {
        var drawn = Drawn.Saved("/Perceptual ri q 10 0 0 10 0 0 cm BI /W 1 /H 1 /CS /CMYK /BPC 8 /F /AHx ID 0A141EC8> EI Q",
            colorManagement: WithDefaultCmyk());

        PixelsOf(drawn).Should().Equal(200, 10, PerceptualBlue, 255);
    }

    [Test]
    public void AnImageWhoseConverterThrowsPartWayIsDrawnWholeAsItIsWithNoColourManagement()
    {
        var management = new FakeColorManagement { DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9), ThrowsAfterRuns = 1 };

        var drawn = Drawn.Saved(DrawIm1, Image(Repeated([255, 0, 0, 0], 5000), 5000, 1, Named("/DeviceCMYK")),
            colorManagement: management);

        var pixels = PixelsOf(drawn);
        pixels.Take(4).Should().Equal(0, 255, 255, 255);
        pixels.Skip(pixels.Length - 4).Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().Equal("UnsupportedColorProfile DefaultCmyk");
        management.Runs.Should().Equal(4096);
    }

    // ----- Images of more samples than a lattice has points --------------------------------------

    private const int CmykLatticePoints = 21 * 21 * 21 * 21;

    // 450 by 450 samples, past the 21 to the fourth a CMYK lattice has: cyan and black by turns.
    private static Action<PdfDocument, PdfDictionary> LargeCmykImage(string name = "/Im1", Func<PdfDocument, PdfItem> space = null,
        byte[] twoSamples = null) =>
        (document, resources) =>
        {
            var image = Drawn.Stream(document, Repeated(twoSamples ?? [255, 0, 0, 0, 0, 0, 0, 255], 450 * 450 / 2),
                ("/Subtype", "/Image"), ("/Width", "450"), ("/Height", "450"), ("/BitsPerComponent", "8"));
            image.Elements["/ColorSpace"] = (space ?? Named("/DeviceCMYK"))(document);
            Drawn.Add(document, resources, "/XObject", name, image);
        };

    [Test]
    public void ACmykImageOfMoreSamplesThanTheLatticeHasPointsCostsTheConverterTheLatticeAndNoMore()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1, LargeCmykImage(), colorManagement: management);

        management.Runs.Sum().Should().Be(CmykLatticePoints);
        management.Runs.Should().OnlyContain(run => run <= 4096);
        PixelsOf(drawn).Take(8).Should().Equal(0, 255, DefaultBlue, 255, 255, 0, DefaultBlue, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ASecondLargeImageOfTheSameProfileIsAnsweredFromTheLatticeTheFirstSampled()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1 + " /Im2 Do", (document, resources) =>
        {
            LargeCmykImage()(document, resources);
            LargeCmykImage("/Im2")(document, resources);
        }, colorManagement: management);

        management.Runs.Sum().Should().Be(CmykLatticePoints);
        drawn.Device.Images.Should().HaveCount(2);
    }

    [Test]
    public void ALargeImageWhoseLatticeWouldTakeTheDocumentsLatticesPastTheirMemoryIsConvertedExactly()
    {
        var management = new FakeColorManagement();

        // Eight images in eight profiles, where the lattices of seven are all a document keeps.
        var drawn = Drawn.Saved(string.Concat(Enumerable.Range(0, 8).Select(index => $"/Im{index} Do ")), (document, resources) =>
        {
            for (var index = 0; index < 8; index++)
                LargeCmykImage("/Im" + index, IccBased(FakeProfile.Bytes(FakeProfile.Cmyk, (byte)index)))(document, resources);
        }, colorManagement: management);

        management.Runs.Sum().Should().Be(7 * CmykLatticePoints + 450 * 450);
        drawn.Device.Images.Select(call => call.Image.Data.ToArray().Take(8)).Should()
            .AllSatisfy(pixels => pixels.Should().Equal(0, 255, DefaultBlue, 255, 255, 0, DefaultBlue, 255));
    }

    [Test]
    public void AnRgbImageOfMoreSamplesThanTheLatticeHasPointsCostsTheConverterTheLatticeAndNoMore()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved(DrawIm1, Image(Repeated([255, 0, 0, 0, 0, 255], 200 * 200 / 2), 200, 200, IccBased(RgbProfile)),
            colorManagement: management);

        // The probe that says whether the profile is the output space, and then the lattice.
        management.Runs.Sum().Should().Be(125 + 33 * 33 * 33);
        PixelsOf(drawn).Take(8).Should().Equal(0, 255, DefaultBlue, 255, 255, 0, DefaultBlue, 255);
    }

    private const int IsItTheOutput = 125;
    private const int ThePagesFirstBlack = 1;
    private const int TheOutputsCurve = 4097;
    private const int OutputProbes = IsItTheOutput + ThePagesFirstBlack + TheOutputsCurve;

    private static FakeColorManagement WithAnOutput(int? throwsAfterRuns = null) => new()
    {
        DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9),
        Output = FakeProfile.Of(FakeProfile.Rgb, 7),
        ThrowsAfterRuns = throwsAfterRuns
    };

    // The fake answers no channel below 0, so 0 is where it may be holding one. The first of the
    // two samples is between a point that answers 0 and one that does not, and the second is not.
    private static readonly byte[] AtTheEdgeAndInside = [3, 0, 0, 5, 128, 0, 0, 128];

    [Test]
    public void ASampleBesideAChannelHeldAtTheEdgeOfTheOutputIsConvertedExactly()
    {
        var management = WithAnOutput();

        var drawn = Drawn.Saved(DrawIm1, LargeCmykImage(twoSamples: AtTheEdgeAndInside), colorManagement: management);

        management.Runs.Sum().Should().Be(OutputProbes + CmykLatticePoints + 450 * 450 / 2);
        PixelsOf(drawn).Take(8).Should().Equal(5, 3, DefaultBlue, 255, 128, 128, DefaultBlue, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void TheSameSampleIsInterpolatedWhereTheOutputIsSrgb()
    {
        var management = WithDefaultCmyk();

        Drawn.Saved(DrawIm1, LargeCmykImage(twoSamples: AtTheEdgeAndInside), colorManagement: management);

        management.Runs.Sum().Should().Be(CmykLatticePoints);
    }

    [Test]
    public void ASampleThatIsAPointOfTheLatticeIsNotConvertedAgain()
    {
        var management = WithAnOutput();

        Drawn.Saved(DrawIm1, LargeCmykImage(), colorManagement: management);

        management.Runs.Sum().Should().Be(OutputProbes + CmykLatticePoints);
    }

    [Test]
    public void ALargeImageWhoseConverterThrowsAfterTheLatticeIsSampledIsDrawnWholeWithNoColourManagement()
    {
        const int probeRuns = 1 + 1 + 2;
        const int latticeRuns = CmykLatticePoints / 4096 + 1;
        var management = WithAnOutput(throwsAfterRuns: probeRuns + latticeRuns);

        var drawn = Drawn.Saved(DrawIm1, LargeCmykImage(twoSamples: [255, 0, 0, 0, 3, 0, 0, 5]), colorManagement: management);

        management.Runs.Sum().Should().Be(OutputProbes + CmykLatticePoints);
        drawn.Problems.Should().Contain("UnsupportedColorProfile DefaultCmyk");
        var pixels = PixelsOf(drawn);
        pixels.Take(4).Should().Equal(pixels.Skip(pixels.Length - 8).Take(4));
    }

    [Test]
    public void ALargeImageInAProfileTheDocumentKeepsForOneRenderIsConvertedExactly()
    {
        var management = new FakeColorManagement();

        // A fill in each of the 32 profiles a document keeps, then an image in one more.
        var drawn = Drawn.Saved(string.Concat(Enumerable.Range(0, 32).Select(index => $"/Cs{index} cs 0 0 0 0 sc 0 0 1 1 re f ")) + DrawIm1,
            (document, resources) =>
            {
                for (var index = 0; index < 32; index++)
                    FakeProfile.AddSpace(document, resources, FakeProfile.Bytes(FakeProfile.Cmyk, (byte)(index + 1)), name: "/Cs" + index);
                LargeCmykImage(space: IccBased(FakeProfile.Bytes(FakeProfile.Cmyk, 200)))(document, resources);
            }, colorManagement: management);

        management.Runs.Sum().Should().Be(32 + 450 * 450);
        PixelsOf(drawn).Take(8).Should().Equal(0, 255, DefaultBlue, 255, 255, 0, DefaultBlue, 255);
    }

    [Test]
    public void ALargeImageWhoseConverterThrowsWhileTheLatticeIsSampledIsDrawnWholeWithNoColourManagement()
    {
        var management = new FakeColorManagement { DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9), ThrowsAfterRuns = 1 };

        var drawn = Drawn.Saved(DrawIm1, LargeCmykImage(), colorManagement: management);

        var pixels = PixelsOf(drawn);
        pixels.Take(8).Should().Equal(0, 255, 255, 255, 0, 0, 0, 255);
        pixels.Skip(pixels.Length - 4).Should().Equal(0, 0, 0, 255);
        drawn.Problems.Should().Equal("UnsupportedColorProfile DefaultCmyk");
        management.Runs.Should().Equal(4096);
    }

    [Test]
    public void TheMatteOfASoftMaskIsConvertedUnderTheImagesIntent()
    {
        // The matte is the sample's own colour, so taking it back out leaves the sample as it
        // was, and only if the two were converted under one intent.
        var drawn = Drawn.Saved(DrawIm1, (document, resources) =>
        {
            var mask = Drawn.Stream(document, [128], ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"),
                ("/ColorSpace", "/DeviceGray"), ("/BitsPerComponent", "8"), ("/Matte", "[0.2 0 0 0.4]"));
            Image([51, 0, 0, 102], 1, 1, Named("/DeviceCMYK"), ("/Intent", "/Saturation"), ("/SMask", mask))(document, resources);
        }, colorManagement: WithDefaultCmyk());

        PixelsOf(drawn).Should().Equal(102, 51, SaturationBlue, 128);
        drawn.Problems.Should().BeEmpty();
    }

    // ----- JPEG ---------------------------------------------------------------------------------

    [Test]
    public void AJpegOfThreeComponentsInAProfilesSpaceIsTheDevicesSamplesThroughTheProfile()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved(DrawIm1,
            Image([0xFF, 0xD8, 0xFF, 0xD9], 1, 1, IccBased(RgbProfile), ("/Filter", "/DCTDecode")),
            colorManagement: management, jpeg: _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }));

        PixelsOf(drawn).Should().Equal(30, 10, DefaultBlue, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AJpegOfOneComponentInAProfilesSpaceIsTheDevicesGreyThroughTheProfile()
    {
        var drawn = Drawn.Saved(DrawIm1,
            Image([0xFF, 0xD8, 0xFF, 0xD9], 1, 1, IccBased(GrayProfile), ("/Filter", "/DCTDecode")),
            colorManagement: new FakeColorManagement(), jpeg: _ => PageImage.FromRgba32(1, 1, new byte[] { 51, 51, 51, 255 }));

        PixelsOf(drawn).Should().Equal(51, 51, DefaultBlue, 255);
    }

    [Test]
    public void AJpegOfFourComponentsIsDrawnAsTheDeviceAnswersItAndSaidNotToHaveGoneThroughItsProfile()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1,
            Image([0xFF, 0xD8, 0xFF, 0xD9], 1, 1, Named("/DeviceCMYK"), ("/Filter", "/DCTDecode")),
            colorManagement: management, jpeg: _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }));

        PixelsOf(drawn).Should().Equal(10, 20, 30, 255);
        drawn.Problems.Should().Equal("UnsupportedFeature /Im1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("colour profile");
        management.Runs.Should().BeEmpty();
    }

    [Test]
    public void AJpegOfFourComponentsIsNotReportedByARenderWithNoColourManagement()
    {
        var drawn = Drawn.Saved(DrawIm1,
            Image([0xFF, 0xD8, 0xFF, 0xD9], 1, 1, Named("/DeviceCMYK"), ("/Filter", "/DCTDecode")),
            jpeg: _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }));

        PixelsOf(drawn).Should().Equal(10, 20, 30, 255);
        drawn.Problems.Should().BeEmpty();
    }

    // ----- Palettes -----------------------------------------------------------------------------

    [Test]
    public void APaletteIsConvertedInOneRunAndItsImageInNone()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(DrawIm1,
            Image(Repeated([0, 1, 2], 2000), 6000, 1, Named("[/Indexed /DeviceCMYK 2 <00000000 FF000080 000000FF>]")),
            colorManagement: management);

        management.Runs.Should().Equal(3);
        PixelsOf(drawn).Take(12).Should().Equal(0, 0, DefaultBlue, 255, 128, 255, DefaultBlue, 255, 255, 0, DefaultBlue, 255);
    }

    [Test]
    public void APaletteWhoseConverterThrowsIsDrawnAsItIsWithNoColourManagement()
    {
        var management = new FakeColorManagement { DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9), ThrowsAfterRuns = 0 };

        var drawn = Drawn.Saved(DrawIm1, Image([0, 1], 2, 1, Named("[/Indexed /DeviceCMYK 1 <00000000 FF000000>]")),
            colorManagement: management);

        PixelsOf(drawn).Should().Equal(255, 255, 255, 255, 0, 255, 255, 255);
        drawn.Problems.Should().Equal("UnsupportedColorProfile DefaultCmyk");
    }

    // ----- Shadings -----------------------------------------------------------------------------

    private static Action<PdfDocument, PdfDictionary> AxialInDeviceCmyk() => (document, resources) =>
        Drawn.Add(document, resources, "/Shading", "/Sh0", Drawn.Object(document, ("/ShadingType", "2"),
            ("/ColorSpace", "/DeviceCMYK"), ("/Coords", "[0 0 100 0]"),
            ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [0.5 0 0 0] /C1 [1 0 0 1] /N 1 >>")));

    [Test]
    public void AShadingsColoursGoThroughTheProfile()
    {
        var drawn = Drawn.Saved("/Sh0 sh", AxialInDeviceCmyk(), colorManagement: WithDefaultCmyk());

        var stops = drawn.Device.Fills.Single().Stops;
        stops.First().Should().Be("0 rgb(0,0.5,0.25)");
        stops.Last().Should().Be("1 rgb(1,1,0.25)");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AShadingIsReadAgainForEachIntentItIsPaintedUnder()
    {
        var drawn = Drawn.Saved("/Sh0 sh /Sh0 sh /Perceptual ri /Sh0 sh", AxialInDeviceCmyk(), colorManagement: WithDefaultCmyk());

        var fills = drawn.Device.Fills.ToArray();
        fills[1].ShaderAs<PageGradient>().Should().BeSameAs(fills[0].ShaderAs<PageGradient>());
        fills[0].Stops.Last().Should().Be("1 rgb(1,1,0.25)");
        fills[2].Stops.Last().Should().Be("1 rgb(1,1,0.5)");
    }

    [Test]
    public void AShadingOfARenderWithNoColourManagementIsReadOnceWhateverTheIntent()
    {
        var drawn = Drawn.Saved("/Sh0 sh /Perceptual ri /Sh0 sh", AxialInDeviceCmyk());

        var fills = drawn.Device.Fills.ToArray();
        fills[1].ShaderAs<PageGradient>().Should().BeSameAs(fills[0].ShaderAs<PageGradient>());
    }

    // ----- Soft masks ---------------------------------------------------------------------------

    // The same fill and image on the page and in the mask, so that what is kept for one is not drawn
    // in the other. The mask's colours come back as they went in.
    [Test]
    public void ALuminosityMasksGroupIsConvertedWithoutThePressAndThePageWithIt()
    {
        const string Painting = "0.1 0.2 0.3 0.4 k 0 0 5 5 re f /Im1 Do";
        var cmyk = FakeProfile.Of(FakeProfile.Cmyk);
        var management = new FakeColorManagement
        {
            DefaultCmyk = cmyk,
            WithoutPress = new FakeColorManagement { DefaultCmyk = cmyk, IsIdentity = _ => true }
        };

        var drawn = Drawn.Saved(Painting + " /GS1 gs " + Painting, (document, resources) =>
        {
            var image = Drawn.Stream(document, new byte[] { 51, 102, 153, 204 }, ("/Type", "/XObject"), ("/Subtype", "/Image"),
                ("/Width", "1"), ("/Height", "1"), ("/BitsPerComponent", "8"), ("/ColorSpace", "/DeviceCMYK"));
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
            var form = Drawn.Stream(document, Painting, ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 10 10]"),
                ("/Group", "<< /S /Transparency /CS /DeviceCMYK >>"));
            Drawn.Add(document, form, "/Resources", "/XObject", Drawn.Object(document, ("/Im1", image)));
            Drawn.Add(document, resources, "/ExtGState", "/GS1", Drawn.Object(document,
                ("/SMask", Drawn.Object(document, ("/S", "/Luminosity"), ("/BC", "[0.5 0 0 0]"), ("/G", form)))));
        }, composes: _ => true, colorManagement: management);

        var masked = drawn.Device.Groups.First().SoftMask;
        var mask = new RecordingDevice();
        masked.Group.Replay(mask, XMatrix.Identity);
        mask.Fills.Single().Paint.Green.Should().BeApproximately(0.2, 1e-6);
        mask.Images.Single().Image.Data.ToArray().Take(3).Should().Equal(51, 102, 153);
        masked.Backdrop.Red.Should().BeApproximately(0.5, 1e-6);

        drawn.Device.Fills.Select(fill => Math.Round(fill.Paint.Red, 6)).Should().Equal(0.4, 0.4);
        drawn.Device.Images.Select(call => call.Image.Data.Span[0]).Should().Equal(204, 204);
    }

    [Test]
    public void TheBackdropOfALuminosityMaskGoesThroughTheProfileOfItsGroupsSpace()
    {
        var drawn = Drawn.Saved("/GS1 gs 0 0 5 5 re f", (document, resources) =>
        {
            var form = Drawn.Stream(document, "0 0 5 5 re f", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 100 100]"), ("/Group", "<< /S /Transparency /CS /DeviceCMYK >>"));
            Drawn.Add(document, resources, "/ExtGState", "/GS1", Drawn.Object(document,
                ("/SMask", Drawn.Object(document, ("/S", "/Luminosity"), ("/BC", "[0.1 0 0 0.4]"), ("/G", form)))));
        }, composes: _ => true, colorManagement: WithDefaultCmyk());

        var backdrop = drawn.Device.Groups.Single().SoftMask.Backdrop;
        backdrop.Red.Should().BeApproximately(0.4, 1e-6);
        backdrop.Green.Should().BeApproximately(0.1, 1e-6);
        backdrop.Blue.Should().BeApproximately(0.25, 1e-6);
        drawn.Problems.Should().BeEmpty();
    }
}
