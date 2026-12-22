using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Which profile each colour is drawn through when a render is given colour management, under
/// which rendering intent, and what is drawn where a profile cannot be applied. The colour
/// management is <see cref="FakeColorManagement"/>, so these say what page rendering decides and
/// nothing about any engine's arithmetic.
/// </summary>
public class ColorManagementTests
{
    private const string Fill = " 0 0 5 5 re f";
    private const double Default = 0.25;

    private static readonly byte[] CmykProfile = FakeProfile.Bytes(FakeProfile.Cmyk);
    private static readonly byte[] RgbProfile = FakeProfile.Bytes(FakeProfile.Rgb);
    private static readonly byte[] GrayProfile = FakeProfile.Bytes(FakeProfile.Gray);

    private static FakeColorManagement WithDefaultCmyk() => new() { DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9) };

    private static void IsColour(PagePaint paint, double red, double green, double blue)
    {
        paint.Red.Should().BeApproximately(red, 1e-6);
        paint.Green.Should().BeApproximately(green, 1e-6);
        paint.Blue.Should().BeApproximately(blue, 1e-6);
    }

    private static PagePaint Filled(Drawn drawn) => drawn.Device.Fills.Single().Paint;

    private static PagePaint[] Fills(Drawn drawn) => drawn.Device.Fills.Select(fill => fill.Paint).ToArray();

    // ----- The device spaces --------------------------------------------------------------------

    [Test]
    public void DeviceRgbAndDeviceGrayNeverReachTheColourManagementOfADocumentWithNoOutputIntent()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved("0.2 0.4 0.6 rg" + Fill + " 0.5 g" + Fill + " 0.1 0.2 0.3 RG 0.7 G 0 0 m 5 5 l S"
                               + " /DeviceRGB cs 1 0 0 sc" + Fill + " /DeviceGray cs 0.25 sc" + Fill,
            colorManagement: management);

        management.Created.Should().BeEmpty();
        management.Runs.Should().BeEmpty();
        Fills(drawn).Should().Equal(new PagePaint(0.2, 0.4, 0.6), new PagePaint(0.5, 0.5, 0.5),
            new PagePaint(1, 0, 0), new PagePaint(0.25, 0.25, 0.25));
        drawn.Device.Strokes.Single().Paint.Should().Be(new PagePaint(0.7, 0.7, 0.7));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ARenderGivenNoColourManagementReadsNoProfileAndDrawsDeviceCmykByComplementAndMultiply()
    {
        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill + " /Cs1 cs 1 0 0 0 sc" + Fill, (document, resources) =>
        {
            FakeProfile.SetOutputIntent(document, CmykProfile);
            FakeProfile.AddSpace(document, resources, [1, 2, 3], n: 4);
        });

        var fills = Fills(drawn);
        IsColour(fills[0], 0.9 * 0.6, 0.8 * 0.6, 0.7 * 0.6);
        IsColour(fills[1], 0, 1, 1);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void DeviceCmykIsDrawnThroughTheOutputIntentWhenThatIsACmykProfile()
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill, (document, _) => FakeProfile.SetOutputIntent(document, CmykProfile),
            colorManagement: management);

        var (profile, intent) = management.Created.Should().ContainSingle().Subject;
        profile.Data.ToArray().Should().Equal(CmykProfile);
        intent.Should().Be(PageRenderingIntent.RelativeColorimetric);
        IsColour(Filled(drawn), 0.4, 0.1, Default);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void DeviceCmykIsDrawnThroughTheDefaultCmykProfileWhereTheOutputIntentIsNotCmyk()
    {
        var management = new FakeColorManagement
        {
            DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9),
            IsIdentity = profile => profile.ComponentCount == 3
        };

        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill + " /DeviceCMYK cs 0.5 0 0 0.75 sc" + Fill,
            (document, _) => FakeProfile.SetOutputIntent(document, RgbProfile), colorManagement: management);

        var fills = Fills(drawn);
        IsColour(fills[0], 0.4, 0.1, Default);
        IsColour(fills[1], 0.75, 0.5, Default);
        management.Created.Should().ContainSingle().Which.Profile.Data.Span[128].Should().Be(9);
    }

    [Test]
    public void DeviceCmykIsComplementAndMultiplyWhereThereIsNeitherAnOutputIntentNorADefaultCmykProfile()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill, colorManagement: management);

        IsColour(Filled(drawn), 0.9 * 0.6, 0.8 * 0.6, 0.7 * 0.6);
        management.Created.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void SelectingManagedDeviceCmykStartsAtTheProfilesBlack()
    {
        var drawn = Drawn.Saved("/DeviceCMYK cs" + Fill, colorManagement: WithDefaultCmyk());

        // 0 0 0 1 through the fake, whose red is the last component.
        IsColour(Filled(drawn), 1, 0, Default);
    }

    [Test]
    public void DeviceRgbIsDrawnThroughAnRgbOutputIntentThatIsNotTheOutputSpace()
    {
        var drawn = Drawn.Saved("0.2 0.4 0.6 rg" + Fill + " 0.5 g" + Fill,
            (document, _) => FakeProfile.SetOutputIntent(document, RgbProfile), colorManagement: new FakeColorManagement());

        var fills = Fills(drawn);
        IsColour(fills[0], 0.6, 0.2, Default);
        fills[1].Should().Be(new PagePaint(0.5, 0.5, 0.5), "a gray is not a colour of an RGB profile");
    }

    [Test]
    public void AnOutputIntentThatIsTheOutputSpaceCostsOneProbeAndThenNothing()
    {
        var management = new FakeColorManagement { IsIdentity = _ => true };

        var drawn = Drawn.Saved("0.2 0.4 0.6 rg" + Fill + " 0.1 0.2 0.3 rg" + Fill + " 1 0 0 RG 0 0 m 5 5 l S",
            (document, _) => FakeProfile.SetOutputIntent(document, RgbProfile), colorManagement: management);

        management.Created.Should().ContainSingle();
        management.Runs.Should().Equal(125);
        Fills(drawn).Should().Equal(new PagePaint(0.2, 0.4, 0.6), new PagePaint(0.1, 0.2, 0.3));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void TheInitialColourOfAPageIsTheBlackOfAGrayOutputIntent()
    {
        var drawn = Drawn.Saved("0 0 5 5 re f 0.5 g" + Fill, (document, _) => FakeProfile.SetOutputIntent(document, GrayProfile),
            colorManagement: new FakeColorManagement());

        var fills = Fills(drawn);
        IsColour(fills[0], 0, 0, Default);
        IsColour(fills[1], 0.5, 0.5, Default);
    }

    [Test]
    public void AGrayOutputIntentOfSrgbsCurveLeavesDeviceGrayPlain()
    {
        var management = new FakeColorManagement { IsIdentity = _ => true };

        var drawn = Drawn.Saved("0.5 g" + Fill, (document, _) => FakeProfile.SetOutputIntent(document, GrayProfile),
            colorManagement: management);

        Filled(drawn).Should().Be(new PagePaint(0.5, 0.5, 0.5));
        management.Runs.Should().Equal(17);
    }

    [Test]
    public void AnOutputIntentThatIsNoProfileIsReportedOnceAndTheDefaultCmykProfileStandsIn()
    {
        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill + " 0.5 g" + Fill + " 1 0 0 rg" + Fill,
            (document, _) => FakeProfile.SetOutputIntent(document, [1, 2, 3]), colorManagement: WithDefaultCmyk());

        IsColour(Fills(drawn)[0], 0.4, 0.1, Default);
        drawn.Problems.Should().Equal("UnsupportedColorProfile /OutputIntents");
        drawn.Result.Diagnostics.Single().Occurrences.Should().Be(1);
    }

    [Test]
    public void AnOutputIntentsEntryWithNoProfileIsPassedOverForTheNextThatHasOne()
    {
        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill, (document, _) =>
        {
            var bare = Drawn.Object(document, ("/Type", "/OutputIntent"), ("/S", "/GTS_PDFA1"));
            var full = Drawn.Object(document, ("/Type", "/OutputIntent"), ("/S", "/GTS_PDFX"),
                ("/DestOutputProfile", FakeProfile.Stream(document, CmykProfile)));
            document.Internals.Catalog.Elements["/OutputIntents"] = new PdfArray(document, bare.Reference, full.Reference);
        }, colorManagement: new FakeColorManagement());

        IsColour(Filled(drawn), 0.4, 0.1, Default);
    }

    [Test]
    public void ADefaultCmykProfileThatIsNotCmykIsReportedAndNotUsed()
    {
        var management = new FakeColorManagement { DefaultCmyk = FakeProfile.Of(FakeProfile.Rgb) };

        var drawn = Drawn.Saved("0 1 0 0 k" + Fill + " 0 1 0 0 k" + Fill, colorManagement: management);

        Fills(drawn).Should().Equal(new PagePaint(1, 0, 1), new PagePaint(1, 0, 1));
        drawn.Problems.Should().Equal("UnsupportedColorProfile DefaultCmyk");
        management.Created.Should().BeEmpty();
    }

    [Test]
    public void AColourManagementThatThrowsWhenAskedForItsDefaultCmykProfileIsReportedAndTheRenderGoesOn()
    {
        var management = new FakeColorManagement { AskedForDefaultCmyk = () => throw new InvalidOperationException("No profile today.") };

        var drawn = Drawn.Saved("0 1 0 0 k" + Fill, colorManagement: management);

        Filled(drawn).Should().Be(new PagePaint(1, 0, 1));
        drawn.Result.Diagnostics.Single().Message.Should().Contain("No profile today.");
    }

    // ----- ICCBased -----------------------------------------------------------------------------

    [Test]
    [Arguments(FakeProfile.Gray, "0.5 sc", 0.5, 0.5)]
    [Arguments(FakeProfile.Rgb, "0.2 0.4 0.6 sc", 0.6, 0.2)]
    [Arguments(FakeProfile.Cmyk, "0.1 0.2 0.3 0.4 sc", 0.4, 0.1)]
    public void AnIccBasedColourIsDrawnThroughItsOwnProfile(string space, string color, double red, double green)
    {
        var management = WithDefaultCmyk();
        var bytes = FakeProfile.Bytes(space, marker: 7);

        var drawn = Drawn.Saved("/Cs1 cs " + color + Fill, (document, resources) => FakeProfile.AddSpace(document, resources, bytes),
            colorManagement: management);

        management.Created.Should().ContainSingle().Which.Profile.Data.ToArray().Should().Equal(bytes);
        IsColour(Filled(drawn), red, green, Default);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void SelectingAnIccBasedCmykSpaceStartsAtNoInkAndNotAtBlack()
    {
        var drawn = Drawn.Saved("/Cs1 cs" + Fill, (document, resources) => FakeProfile.AddSpace(document, resources, CmykProfile),
            colorManagement: new FakeColorManagement());

        IsColour(Filled(drawn), 0, 0, Default);
    }

    [Test]
    public void AnIccBasedProfileThatIsTheOutputSpaceIsNeverConvertedThroughAfterItsProbe()
    {
        var management = new FakeColorManagement { IsIdentity = _ => true };

        var drawn = Drawn.Saved("/Cs1 cs 0.2 0.4 0.6 sc" + Fill + " /Cs1 cs 0.1 0.2 0.3 sc" + Fill + " /Cs1 CS 1 0 0 SC 0 0 m 5 5 l S",
            (document, resources) => FakeProfile.AddSpace(document, resources, RgbProfile), colorManagement: management);

        management.Created.Should().ContainSingle();
        management.Runs.Should().Equal(125);
        Fills(drawn).Should().Equal(new PagePaint(0.2, 0.4, 0.6), new PagePaint(0.1, 0.2, 0.3));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnSrgbIccBasedSpaceIsPlainEvenWhereDeviceRgbIsTheOutputIntents()
    {
        var srgb = FakeProfile.Bytes(FakeProfile.Rgb, marker: 1);
        var management = new FakeColorManagement { IsIdentity = profile => profile.Data.Span[128] == 1 };

        var drawn = Drawn.Saved("/Cs1 cs 0.2 0.4 0.6 sc" + Fill + " 0.2 0.4 0.6 rg" + Fill, (document, resources) =>
        {
            FakeProfile.SetOutputIntent(document, RgbProfile);
            FakeProfile.AddSpace(document, resources, srgb);
        }, colorManagement: management);

        var fills = Fills(drawn);
        fills[0].Should().Be(new PagePaint(0.2, 0.4, 0.6));
        IsColour(fills[1], 0.6, 0.2, Default);
    }

    [Test]
    public void AColourSetTwiceIsConvertedOnce()
    {
        var management = new FakeColorManagement();

        Drawn.Saved("/Cs1 cs 0.1 0.2 0.3 0.4 sc" + Fill + " 0.1 0.2 0.3 0.4 sc" + Fill + " 0.4 0.3 0.2 0.1 sc" + Fill
                   + " 0.1 0.2 0.3 0.4 sc" + Fill,
            (document, resources) => FakeProfile.AddSpace(document, resources, CmykProfile), colorManagement: management);

        // The space's initial colour, and each of the two colours once.
        management.Runs.Should().Equal(1, 1, 1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AProfileTheColourManagementCannotConvertIsDrawnInItsAlternateWithOneDiagnostic(bool throws)
    {
        var management = new FakeColorManagement
        {
            Create = _ => throws ? throw new NotSupportedException("A device link.") : null
        };

        var drawn = Drawn.Saved("/Cs1 cs 0.2 0.4 0.6 sc" + Fill + " /Cs1 cs 0.1 0.2 0.3 sc" + Fill,
            (document, resources) => FakeProfile.AddSpace(document, resources, RgbProfile), colorManagement: management);

        Fills(drawn).Should().Equal(new PagePaint(0.2, 0.4, 0.6), new PagePaint(0.1, 0.2, 0.3));
        drawn.Problems.Should().Equal("UnsupportedColorProfile /ICCBased");
        var diagnostic = drawn.Result.Diagnostics.Single();
        diagnostic.Occurrences.Should().Be(1);
        if (throws)
            diagnostic.Message.Should().Contain("A device link.");

        // Asked once, for the probe, and the answer is remembered.
        management.Created.Should().ContainSingle();
    }

    [Test]
    public void AConverterThatThrowsPartWayIsNotAskedAgainAndTheAlternateIsDrawnFromThenOn()
    {
        var management = new FakeColorManagement { ThrowsAfterRuns = 2 };

        var drawn = Drawn.Saved("/Cs1 cs 0.1 0.2 0.3 0.4 sc" + Fill + " 1 0 0 0 sc" + Fill + " 0 1 0 0 sc" + Fill,
            (document, resources) => FakeProfile.AddSpace(document, resources, CmykProfile, alternate: "/DeviceCMYK"),
            colorManagement: management);

        var fills = Fills(drawn);
        IsColour(fills[0], 0.4, 0.1, Default);
        fills[1].Should().Be(new PagePaint(0, 1, 1));
        fills[2].Should().Be(new PagePaint(1, 0, 1));
        drawn.Problems.Should().Equal("UnsupportedColorProfile /ICCBased");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("The fake converts no more.");
        management.Runs.Should().HaveCount(2);
    }

    [Test]
    public void AStreamThatIsNoProfileIsDrawnInItsAlternateWithOneDiagnostic()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved("/Cs1 cs 0.2 0.4 0.6 sc" + Fill + " /Cs1 cs 0.2 0.4 0.6 sc" + Fill,
            (document, resources) => FakeProfile.AddSpace(document, resources, [0, 1, 2], n: 3), colorManagement: management);

        Fills(drawn).Should().Equal(new PagePaint(0.2, 0.4, 0.6), new PagePaint(0.2, 0.4, 0.6));
        drawn.Problems.Should().Equal("UnsupportedColorProfile /ICCBased");
        drawn.Result.Diagnostics.Single().Occurrences.Should().Be(1);
        management.Created.Should().BeEmpty();
    }

    [Test]
    public void AProfileWhoseColoursAreNotAsManyAsTheSpaceSaysIsNotApplied()
    {
        var management = new FakeColorManagement();

        var drawn = Drawn.Saved("/Cs1 cs 0.2 0.4 0.6 sc" + Fill,
            (document, resources) => FakeProfile.AddSpace(document, resources, CmykProfile, n: 3), colorManagement: management);

        Filled(drawn).Should().Be(new PagePaint(0.2, 0.4, 0.6));
        drawn.Result.Diagnostics.Single().Message.Should().Contain("4 components").And.Contain("the colour space 3");
        management.Created.Should().BeEmpty();
    }

    [Test]
    public void TwoStreamsOfTheSameProfileShareOneConverter()
    {
        var management = new FakeColorManagement();

        Drawn.Saved("/Cs1 cs 0.1 0.2 0.3 0.4 sc" + Fill + " /Cs2 cs 0.1 0.2 0.3 0.4 sc" + Fill, (document, resources) =>
        {
            FakeProfile.AddSpace(document, resources, CmykProfile);
            FakeProfile.AddSpace(document, resources, (byte[])CmykProfile.Clone(), name: "/Cs2");
        }, colorManagement: management);

        management.Created.Should().ContainSingle();
    }

    [Test]
    public void APageOfMoreProfilesThanARenderAppliesDrawsTheRestInTheirAlternates()
    {
        // A document keeps 32 profiles and a render as many again.
        const int count = 65;
        var content = string.Concat(Enumerable.Range(0, count).Select(index => $"/Cs{index} cs 0.2 0.4 0.6 sc{Fill} "));

        var drawn = Drawn.Saved(content, (document, resources) =>
        {
            for (var index = 0; index < count; index++)
                FakeProfile.AddSpace(document, resources, FakeProfile.Bytes(FakeProfile.Rgb, (byte)(index + 1)), name: "/Cs" + index);
        }, colorManagement: new FakeColorManagement());

        var fills = Fills(drawn);
        IsColour(fills[count - 2], 0.6, 0.2, Default);
        fills[count - 1].Should().Be(new PagePaint(0.2, 0.4, 0.6));
        drawn.Problems.Should().Equal("LimitReached /ICCBased");
    }

    // ----- The rendering intent -----------------------------------------------------------------

    [Test]
    [Arguments("/Perceptual", PageRenderingIntent.Perceptual)]
    [Arguments("/Saturation", PageRenderingIntent.Saturation)]
    [Arguments("/AbsoluteColorimetric", PageRenderingIntent.AbsoluteColorimetric)]
    [Arguments("/RelativeColorimetric", PageRenderingIntent.RelativeColorimetric)]
    [Arguments("/NoSuchIntent", PageRenderingIntent.RelativeColorimetric)]
    public void TheIntentRiNamesIsTheOneAColourIsConvertedUnder(string name, PageRenderingIntent intent)
    {
        var management = WithDefaultCmyk();

        var drawn = Drawn.Saved(name + " ri 0.1 0.2 0.3 0.4 k" + Fill, colorManagement: management);

        management.Created.Should().ContainSingle().Which.Intent.Should().Be(intent);
        IsColour(Filled(drawn), 0.4, 0.1, FakeColorManagement.BlueOf(intent));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void TheIntentOfAGraphicsStateDictionaryIsTheOneAColourIsConvertedUnder()
    {
        var drawn = Drawn.Saved("/Gs1 gs 0.1 0.2 0.3 0.4 k" + Fill,
            (document, resources) => Drawn.AddText(document, resources, "/ExtGState", "/Gs1", "<< /RI /Saturation >>"),
            colorManagement: WithDefaultCmyk());

        IsColour(Filled(drawn), 0.4, 0.1, FakeColorManagement.BlueOf(PageRenderingIntent.Saturation));
    }

    [Test]
    public void AColourSetBeforeTheIntentChangesIsPaintedUnderTheIntentInForceWhenItIsPainted()
    {
        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k 0.4 0.3 0.2 0.1 K /Perceptual ri" + Fill + " 0 0 m 5 5 l S",
            colorManagement: WithDefaultCmyk());

        IsColour(Filled(drawn), 0.4, 0.1, FakeColorManagement.BlueOf(PageRenderingIntent.Perceptual));
        IsColour(drawn.Device.Strokes.Single().Paint, 0.1, 0.4, FakeColorManagement.BlueOf(PageRenderingIntent.Perceptual));
    }

    [Test]
    public void TheIntentIsSavedAndRestoredWithTheGraphicsState()
    {
        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k q /Perceptual ri" + Fill + " Q" + Fill, colorManagement: WithDefaultCmyk());

        var fills = Fills(drawn);
        IsColour(fills[0], 0.4, 0.1, FakeColorManagement.BlueOf(PageRenderingIntent.Perceptual));
        IsColour(fills[1], 0.4, 0.1, Default);
    }

    [Test]
    public void AnRiWithNoNameIsReportedAndLeavesTheIntentAsItWas()
    {
        var drawn = Drawn.Saved("/Perceptual ri 1 ri 0.1 0.2 0.3 0.4 k" + Fill, colorManagement: WithDefaultCmyk());

        IsColour(Filled(drawn), 0.4, 0.1, FakeColorManagement.BlueOf(PageRenderingIntent.Perceptual));
        drawn.Problems.Should().Equal("WrongOperands ri");
    }

    [Test]
    public void TheIntentChangesNothingOfARenderWithNoColourManagement()
    {
        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k /Perceptual ri" + Fill + " /Saturation ri 1 0 0 rg" + Fill);

        var fills = Fills(drawn);
        IsColour(fills[0], 0.9 * 0.6, 0.8 * 0.6, 0.7 * 0.6);
        fills[1].Should().Be(new PagePaint(1, 0, 0));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    // ----- Spaces over a managed space ----------------------------------------------------------

    [Test]
    public void AnIndexedSpaceOverManagedDeviceCmykIsConvertedForEachIntentItIsPaintedUnder()
    {
        var drawn = Drawn.Saved("/Cs1 cs 1 sc" + Fill + " /Perceptual ri" + Fill, (document, resources) =>
                Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/Indexed /DeviceCMYK 1 <00000000 FF0000FF>]"),
            colorManagement: WithDefaultCmyk());

        var fills = Fills(drawn);
        IsColour(fills[0], 1, 1, Default);
        IsColour(fills[1], 1, 1, FakeColorManagement.BlueOf(PageRenderingIntent.Perceptual));
    }

    [Test]
    public void ASeparationWhoseAlternateIsDeviceCmykIsDrawnThroughTheCmykProfile()
    {
        var drawn = Drawn.Saved("/Cs1 cs 1 sc" + Fill + " /Saturation ri" + Fill, (document, resources) =>
                Drawn.AddText(document, resources, "/ColorSpace", "/Cs1",
                    "[/Separation /Spot /DeviceCMYK << /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0.5 0 0 0.25] /N 1 >>]"),
            colorManagement: WithDefaultCmyk());

        var fills = Fills(drawn);
        IsColour(fills[0], 0.25, 0.5, Default);
        IsColour(fills[1], 0.25, 0.5, FakeColorManagement.BlueOf(PageRenderingIntent.Saturation));
    }

    [Test]
    public void ACalibratedRgbSpaceIsDrawnByItsOwnCalibrationAndNotTheOutputIntents()
    {
        var drawn = Drawn.Saved("/Cs1 cs 0.2 0.4 0.6 sc" + Fill, (document, resources) =>
        {
            FakeProfile.SetOutputIntent(document, RgbProfile);
            Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505] >>]");
        }, colorManagement: new FakeColorManagement());

        var paint = Filled(drawn);
        (paint.Red * 255).Should().BeApproximately(46, 2);
        (paint.Green * 255).Should().BeApproximately(102, 2);
        (paint.Blue * 255).Should().BeApproximately(155, 2);
    }

    [Test]
    public void AnUncolouredPatternsCellKeepsItsOneColourWhenItSetsAnIntent()
    {
        var drawn = Drawn.Saved("/Cs1 cs 0.1 0.2 0.3 0.4 /P1 scn 0 0 50 50 re f", (document, resources) =>
        {
            Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/Pattern /DeviceCMYK]");
            var cell = Drawn.Stream(document, "/Perceptual ri 0 0 5 5 re f", ("/PatternType", "1"), ("/PaintType", "2"),
                ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"), ("/XStep", "10"), ("/YStep", "10"));
            Drawn.Add(document, resources, "/Pattern", "/P1", cell);
        }, colorManagement: WithDefaultCmyk());

        var cell = new RecordingDevice();
        drawn.Device.Fills.Single().ShaderAs<PageTiling>().Cell.Replay(cell, XMatrix.Identity).Should().BeTrue();
        IsColour(Filled(new Drawn(drawn.Result, cell)), 0.4, 0.1, Default);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    private static void AddTintedPattern(PdfDocument document, PdfDictionary resources)
    {
        Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/Pattern /DeviceCMYK]");
        var cell = Drawn.Stream(document, "0 0 5 5 re f", ("/PatternType", "1"), ("/PaintType", "2"),
            ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"), ("/XStep", "10"), ("/YStep", "10"));
        Drawn.Add(document, resources, "/Pattern", "/P1", cell);
    }

    private static PagePaint TintOfCell(Drawn drawn, int fill)
    {
        var cell = new RecordingDevice();
        drawn.Device.Fills.ElementAt(fill).ShaderAs<PageTiling>().Cell.Replay(cell, XMatrix.Identity).Should().BeTrue();
        return Filled(new Drawn(drawn.Result, cell));
    }

    [Test]
    public void AnUncolouredPatternIsPaintedInItsTintUnderTheIntentInForceWhenItIsPainted()
    {
        var drawn = Drawn.Saved(
            "/Cs1 cs 0.1 0.2 0.3 0.4 /P1 scn 0 0 50 50 re f /Saturation ri 0 0 50 50 re f " +
            "/Cs1 CS 0.4 0.3 0.2 0.1 /P1 SCN /Perceptual ri 0 0 m 5 5 l S",
            AddTintedPattern, colorManagement: WithDefaultCmyk());

        IsColour(TintOfCell(drawn, 0), 0.4, 0.1, Default);
        IsColour(TintOfCell(drawn, 1), 0.4, 0.1, FakeColorManagement.BlueOf(PageRenderingIntent.Saturation));
        var stroke = new RecordingDevice();
        drawn.Device.Strokes.Single().ShaderAs<PageTiling>().Cell.Replay(stroke, XMatrix.Identity).Should().BeTrue();
        IsColour(Filled(new Drawn(drawn.Result, stroke)), 0.1, 0.4, FakeColorManagement.BlueOf(PageRenderingIntent.Perceptual));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnUncolouredPatternSelectedOutsideAFormIsRepaintedWhereTheFormChangesTheIntent()
    {
        var drawn = Drawn.Saved("/Cs1 cs 0.1 0.2 0.3 0.4 /P1 scn /F1 Do", (document, resources) =>
        {
            AddTintedPattern(document, resources);
            var form = Drawn.Form(document, "/AbsoluteColorimetric ri 0 0 50 50 re f");
            form.Elements["/Resources"] = new PdfLiteral("<< >>");
            Drawn.Add(document, resources, "/XObject", "/F1", form);
        }, colorManagement: WithDefaultCmyk());

        IsColour(TintOfCell(drawn, 0), 0.4, 0.1, FakeColorManagement.BlueOf(PageRenderingIntent.AbsoluteColorimetric));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnUncolouredPatternInAnUnmanagedSpaceKeepsNoSelectionAndIsNotPaintedAgain()
    {
        var drawn = Drawn.Saved("/Cs1 cs 0.1 0.2 0.3 /P1 scn /Saturation ri 0 0 50 50 re f", (document, resources) =>
        {
            AddTintedPattern(document, resources);
            Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/Pattern /DeviceRGB]");
        }, colorManagement: WithDefaultCmyk());

        IsColour(TintOfCell(drawn, 0), 0.1, 0.2, 0.3);
    }

    // ----- What a document keeps ----------------------------------------------------------------

    [Test]
    public void ASecondRenderOfADocumentUsesTheConvertersTheFirstMade()
    {
        var management = WithDefaultCmyk();
        var page = Drawn.SavedPageOf("0.1 0.2 0.3 0.4 k" + Fill);

        PageRendering.Render(page, new RecordingDevice(), colorManagement: management);
        PageRendering.Render(page, new RecordingDevice(), colorManagement: management);

        management.Created.Should().ContainSingle();
        management.Runs.Should().Equal(1);
    }

    [Test]
    public void AProfileThatCannotBeAppliedIsReportedByEveryRenderAndForEveryColourManagement()
    {
        var page = Drawn.SavedPageOf("/Cs1 cs 0.2 0.4 0.6 sc" + Fill,
            (document, resources) => FakeProfile.AddSpace(document, resources, [0, 1, 2], n: 3));
        var first = new FakeColorManagement();
        var second = new FakeColorManagement();

        var results = new[] { first, first, second }
            .Select(management => PageRendering.Render(page, new RecordingDevice(), colorManagement: management)).ToArray();

        results.Should().AllSatisfy(result =>
            result.Diagnostics.Should().ContainSingle().Which.Problem.Should().Be(PageRenderProblem.UnsupportedColorProfile));
    }

    [Test]
    public void AnotherColourManagementMakesItsOwnConverters()
    {
        var page = Drawn.SavedPageOf("0.1 0.2 0.3 0.4 k" + Fill);
        var first = WithDefaultCmyk();
        var second = WithDefaultCmyk();

        PageRendering.Render(page, new RecordingDevice(), colorManagement: first);
        PageRendering.Render(page, new RecordingDevice(), colorManagement: second);

        first.Created.Should().ContainSingle();
        second.Created.Should().ContainSingle();
    }

    // ----- The profile as it is read ------------------------------------------------------------

    [Test]
    [Arguments(FakeProfile.Gray, 1)]
    [Arguments(FakeProfile.Rgb, 3)]
    [Arguments(FakeProfile.Cmyk, 4)]
    public void AProfileSaysHowManyComponentsItsColoursHave(string space, int components)
    {
        var bytes = FakeProfile.Bytes(space);

        var profile = PageColorProfile.Read(bytes);

        profile.ComponentCount.Should().Be(components);
        profile.Data.ToArray().Should().Equal(bytes);
    }

    [Test]
    public void BytesThatAreNotAProfilePageRenderingDrawsThroughAreRefusedWithTheReason()
    {
        var truncated = FakeProfile.Bytes(FakeProfile.Rgb);
        truncated[3] = 200;
        var unsigned = FakeProfile.Bytes(FakeProfile.Rgb);
        unsigned[36] = (byte)'x';

        Why(new byte[20]).Should().Contain("not an ICC profile");
        Why(unsigned).Should().Contain("not an ICC profile");
        Why(truncated).Should().Contain("200 bytes long");
        Why(FakeProfile.Bytes("Lab ")).Should().Contain("neither Gray, RGB nor CMYK");
        Why(FakeProfile.Bytes(FakeProfile.Cmyk, profileClass: "link")).Should().Contain("device link");
        Why(FakeProfile.Bytes(FakeProfile.Rgb, profileClass: "abst")).Should().Contain("abstract");

        var read = () => PageColorProfile.Read(new byte[20]);
        read.Should().Throw<ArgumentException>().WithMessage("*not an ICC profile*");

        static string Why(byte[] bytes)
        {
            PageColorProfile.TryRead(bytes, out var profile, out var whyNot).Should().BeFalse();
            profile.Should().BeNull();
            return whyNot;
        }
    }

    [Test]
    public void AColourManagementWhoseUnproofedAnswersInNoRgbIsRefusedBeforeAnythingIsDrawn()
    {
        var management = new FakeColorManagement
        {
            Output = FakeProfile.Of(FakeProfile.Rgb),
            WithoutPress = new FakeColorManagement { Output = FakeProfile.Of(FakeProfile.Cmyk) }
        };

        var act = () => Drawn.Saved("0.5 g" + Fill, colorManagement: management);

        act.Should().Throw<ArgumentException>().WithParameterName("colorManagement");
    }

    [Test]
    public void AColourManagementHasNoDefaultCmykProfileUnlessItSaysSo()
    {
        new Bare().DefaultCmykProfile.Should().BeNull();
    }

    private sealed class Bare : PageColorManagement
    {
        public override PageColorConverter CreateConverter(PageColorProfile source, PageRenderingIntent intent) => null;
    }
}
