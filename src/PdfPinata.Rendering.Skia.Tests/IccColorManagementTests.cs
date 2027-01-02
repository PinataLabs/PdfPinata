using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using PinataLabs.ImagePastel.ColorManagement;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// The colour management PdfPinata.Rendering.ImagePastel supplies: the numbers its engine answers
/// for the profile it carries, and what a page drawn with it paints. Nothing here asks
/// Ghostscript; <see cref="ColorManagedFidelityTests"/> does.
/// </summary>
public class IccColorManagementTests
{
    private static float[] Converted(IccColorManagement management, PageColorProfile profile, PageRenderingIntent intent,
        params float[] components)
    {
        var rgb = new float[components.Length / profile.ComponentCount * 3];
        management.CreateConverter(profile, intent).Convert(components, rgb);
        return rgb;
    }

    private static int[] Bytes(float[] rgb) => rgb.Select(value => (int)Math.Round(Math.Clamp(value, 0, 1) * 255)).ToArray();

    private static SKColor Painted(string content, IccColorManagement management, Action<PdfDocument, PdfPage> page = null) =>
        Painted(content, management, out _, page);

    private static SKColor Painted(string content, IccColorManagement management, out PageRenderResult result,
        Action<PdfDocument, PdfPage> page = null)
    {
        var document = HandWritten.Page(content + " 0 0 20 20 re f", 20, 20, page);
        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        result = Saved.Reopened(document).Pages[0].Render(canvas, new PageRenderOptions { ColorManagement = management });
        return bitmap.GetPixel(10, 10);
    }

    [Test]
    public void APagesOwnOutputIntentDrawsItsDeviceCmykAndTheDocumentsDrawsTheOtherPages()
    {
        const string cyan = "1 0 0 0 k";
        var ofThePage = Profiles.Fogra39WithCyanInverted();
        var document = HandWritten.Page(cyan + " 0 0 20 20 re f", 20, 20, (added, page) =>
        {
            Profiles.SetCmykOutputIntent(added, Profiles.Fogra39);
            page.OutputIntent = new PdfOutputIntent(added, ofThePage, "Inverted");
        });
        var other = document.AddPage();
        other.MediaBox = document.Pages[0].MediaBox;
        other.Contents.AppendContent().CreateStream(Encoding.Latin1.GetBytes(cyan + " 0 0 20 20 re f"));

        var reopened = Saved.Reopened(document);
        var options = new PageRenderOptions { ColorManagement = new IccColorManagement(null) };
        var colours = Enumerable.Range(0, 2).Select(index =>
        {
            using var bitmap = new SKBitmap(20, 20);
            using var canvas = new SKCanvas(bitmap);
            reopened.Pages[index].Render(canvas, options);
            return bitmap.GetPixel(10, 10);
        }).ToArray();

        colours[0].Should().Be(Painted(cyan, new IccColorManagement(PageColorProfile.Read(ofThePage))));
        colours[1].Should().Be(Painted(cyan, new IccColorManagement(IccColorManagement.Fogra39Coated)));
        colours[0].Should().NotBe(colours[1]);
    }

    // ----- The profile it carries ---------------------------------------------------------------

    [Test]
    public void TheDefaultDrawsDeviceCmykThroughFogra39WithBlackPointCompensation()
    {
        var management = IccColorManagement.Default;

        management.DefaultCmykProfile.Should().BeSameAs(IccColorManagement.Fogra39Coated);
        management.BlackPointCompensation.Should().BeTrue();
        new IccColorManagement().DefaultCmykProfile.Should().BeSameAs(IccColorManagement.Fogra39Coated);
    }

    [Test]
    public void TheProfileItCarriesIsTheFileCtanPublishes()
    {
        var profile = IccColorManagement.Fogra39Coated;

        profile.ComponentCount.Should().Be(4);
        profile.Data.Length.Should().Be(121368);
        Convert.ToHexString(SHA256.HashData(profile.Data.Span)).Should()
            .BeEquivalentTo("b35713ef7eff09349d4c3249e5f377736d06d8a2671c54712971a3546bf17c57");
    }

    [Test]
    public void ACallerCanSayThereIsNoDefaultCmykProfile()
    {
        var management = new IccColorManagement(null, blackPointCompensation: false);

        management.DefaultCmykProfile.Should().BeNull();
        management.BlackPointCompensation.Should().BeFalse();
    }

    [Test]
    public void ADefaultCmykProfileThatIsNotCmykIsRefused()
    {
        var act = () => new IccColorManagement(PageColorProfile.Read(Profiles.AdobeRgb));

        act.Should().Throw<ArgumentException>().WithMessage("*3 components*");
    }

    // ----- The engine's numbers -----------------------------------------------------------------

    // What Ghostscript draws given the same profile, measured when this was written.
    [Test]
    [Arguments(1f, 0f, 0f, 0f, 0, 159, 227)]
    [Arguments(0f, 1f, 1f, 0f, 228, 9, 22)]
    [Arguments(0f, 0f, 0f, 0f, 255, 255, 255)]
    public void Fogra39InksAreTheRgbGhostscriptMakesOfThem(float cyan, float magenta, float yellow, float black,
        int red, int green, int blue)
    {
        var rgb = Bytes(Converted(IccColorManagement.Default, IccColorManagement.Fogra39Coated,
            PageRenderingIntent.RelativeColorimetric, cyan, magenta, yellow, black));

        rgb[0].Should().BeCloseTo(red, 1);
        rgb[1].Should().BeCloseTo(green, 1);
        rgb[2].Should().BeCloseTo(blue, 1);
    }

    [Test]
    public void BlackPointCompensationDrawsThePressesBlackAsTheDarkestTheScreenHas()
    {
        var profile = IccColorManagement.Fogra39Coated;

        var with = Converted(new IccColorManagement(profile), profile, PageRenderingIntent.RelativeColorimetric, 1, 1, 1, 1);
        var without = Converted(new IccColorManagement(profile, blackPointCompensation: false), profile,
            PageRenderingIntent.RelativeColorimetric, 1, 1, 1, 1);

        Bytes(with).Should().OnlyContain(value => value <= 5);
        Bytes(without).Max().Should().BeGreaterThan(Bytes(with).Max(), "ink on paper is not as dark as a screen switched off");
    }

    [Test]
    [Arguments(PageRenderingIntent.RelativeColorimetric)]
    [Arguments(PageRenderingIntent.AbsoluteColorimetric)]
    [Arguments(PageRenderingIntent.Perceptual)]
    [Arguments(PageRenderingIntent.Saturation)]
    public void EveryIntentHasAConverter(PageRenderingIntent intent)
    {
        var rgb = Bytes(Converted(IccColorManagement.Default, IccColorManagement.Fogra39Coated, intent, 1, 0, 0, 0));

        // Cyan, whichever table it is read from.
        rgb[0].Should().BeLessThan(60);
        rgb[2].Should().BeGreaterThan(180);
    }

    [Test]
    public void AbsoluteColorimetricDrawsThePaperAndRelativeDrawsWhite()
    {
        var profile = IccColorManagement.Fogra39Coated;

        var relative = Bytes(Converted(IccColorManagement.Default, profile, PageRenderingIntent.RelativeColorimetric, 0, 0, 0, 0));
        var absolute = Bytes(Converted(IccColorManagement.Default, profile, PageRenderingIntent.AbsoluteColorimetric, 0, 0, 0, 0));

        relative.Should().Equal(255, 255, 255);
        absolute.Should().NotEqual(relative);
    }

    [Test]
    public void ARunLongerThanTheConvertersOwnChunksIsConvertedWhole()
    {
        var components = Enumerable.Range(0, 1000).SelectMany(_ => new[] { 1f, 0f, 0f, 0f }).ToArray();

        var rgb = Bytes(Converted(IccColorManagement.Default, IccColorManagement.Fogra39Coated,
            PageRenderingIntent.RelativeColorimetric, components));

        rgb.Should().HaveCount(3000);
        rgb.Take(3).Should().Equal(rgb.Skip(2997));
        rgb.Skip(255 * 3).Take(6).Should().Equal(rgb.Take(3).Concat(rgb.Take(3)), "the colours either side of a chunk's end are the same colour");
    }

    [Test]
    public void AGrayProfilesColourIsOneNumber()
    {
        var rgb = Bytes(Converted(IccColorManagement.Default, PageColorProfile.Read(Profiles.LinearGray),
            PageRenderingIntent.RelativeColorimetric, 0f, 0.5f, 1f));

        // Half the light is sRGB's 188, not its 128.
        rgb.Should().HaveCount(9);
        rgb.Take(3).Should().OnlyContain(value => value <= 1);
        rgb.Skip(3).Take(3).Should().OnlyContain(value => value >= 186 && value <= 190);
        rgb.Skip(6).Should().OnlyContain(value => value >= 254);
    }

    [Test]
    public void AnRgbProfilesColourOutsideSrgbIsAnsweredOutsideZeroToOne()
    {
        var rgb = Converted(IccColorManagement.Default, PageColorProfile.Read(Profiles.AdobeRgb),
            PageRenderingIntent.RelativeColorimetric, 0f, 1f, 0f);

        rgb[0].Should().BeLessThan(0, "Adobe RGB's green is greener than any sRGB has, and holding it to the range is the caller's");
        rgb[1].Should().BeApproximately(1, 0.01f);
    }

    [Test]
    public void AConverterIsNotMadeOfNoProfile()
    {
        var act = () => IccColorManagement.Default.CreateConverter(null, PageRenderingIntent.Perceptual);

        act.Should().Throw<ArgumentNullException>();
    }

    // ----- A page drawn with it -----------------------------------------------------------------

    [Test]
    [Arguments("1 0 0 0 k", 0, 159, 227)]
    [Arguments("0 1 1 0 k", 228, 9, 22)]
    public void ADeviceCmykFillIsPaintedThroughFogra39(string colour, int red, int green, int blue)
    {
        var painted = Painted(colour, IccColorManagement.Default);

        ((int)painted.Red).Should().BeCloseTo(red, 1);
        ((int)painted.Green).Should().BeCloseTo(green, 1);
        ((int)painted.Blue).Should().BeCloseTo(blue, 1);
    }

    [Test]
    public void WithNoDefaultCmykProfileADeviceCmykFillIsPaintedAsItIsWithNoColourManagement()
    {
        Painted("1 0 0 0 k", new IccColorManagement(null)).Should().Be(new SKColor(0, 255, 255));
    }

    [Test]
    public void ADeviceRgbFillIsPaintedAsItIsWithNoColourManagement()
    {
        Painted("0.2 0.4 0.6 rg", IccColorManagement.Default).Should().Be(new SKColor(51, 102, 153));
    }

    [Test]
    public void AnIccBasedSpaceOfAWiderGamutIsNotPaintedAsDeviceRgb()
    {
        var painted = Painted("/Cs1 cs 0.2 0.6 0.4 sc", IccColorManagement.Default, out var result, (document, page) =>
            HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", Profiles.IccBased(document, Profiles.AdobeRgb, 3)));

        // The same numbers mean a more saturated green in Adobe RGB, so less red in sRGB.
        ((int)painted.Red).Should().BeLessThan(40);
        ((int)painted.Green).Should().BeCloseTo(153, 3);
        result.IsComplete.Should().BeTrue();
    }

    // Both are sRGB, so page rendering finds that converting through them changes nothing and
    // draws the numbers as they are: the fast path a document full of sRGB images stays on.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void AnIccBasedSpaceOfAnSrgbProfileIsPaintedAsDeviceRgbIs(bool micro)
    {
        var profile = micro ? Profiles.SrgbMicro() : Profiles.Srgb;

        var painted = Painted("/Cs1 cs 0.2 0.4 0.6 sc", IccColorManagement.Default, out var result, (document, page) =>
            HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", Profiles.IccBased(document, profile, 3)));

        painted.Should().Be(new SKColor(51, 102, 153));
        result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AProfileTheEngineCannotReadIsDrawnInItsAlternateAndSaidOnce()
    {
        // A header that says CMYK and nothing after it that is a profile.
        var broken = Profiles.Fogra39.Take(600).ToArray();
        broken[0] = 0;
        broken[1] = 0;
        broken[2] = 2;
        broken[3] = 0x58;

        var painted = Painted("/Cs1 cs 1 0 0 0 sc 0 0 10 10 re f 0 1 0 0 sc 0 0 10 10 re f 1 0 0 0 sc",
            new IccColorManagement(null), out var result, (document, page) =>
                HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", Profiles.IccBased(document, broken, 4)));

        painted.Should().Be(new SKColor(0, 255, 255));
        var diagnostic = result.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.Problem.Should().Be(PageRenderProblem.UnsupportedColorProfile);
        diagnostic.Occurrences.Should().Be(1);
    }

    // ----- An image of more samples than a lattice has points ----------------------------------

    /// <summary>
    /// An image of <paramref name="side"/> by <paramref name="side"/> samples of colours picked at
    /// random, drawn a sample to a pixel, and how far each channel of each pixel is from what the
    /// engine makes of the same colour converted alone: the most, and the mean, in levels of 255.
    /// </summary>
    private static (int Most, double Mean) DistanceFromTheConverter(PdfItem space, PageColorProfile profile, int side,
        Func<PdfDocument, PdfItem> spaceOf = null, IccColorManagement management = null)
    {
        management ??= IccColorManagement.Default;
        var components = profile.ComponentCount;
        var random = new Random(482);
        var samples = new byte[side * side * components];
        random.NextBytes(samples);

        var document = HandWritten.Page($"q {side} 0 0 {side} 0 0 cm /Im1 Do Q", side, side, (document, page) =>
            HandWritten.Image(document, page, "/Im1", samples, image =>
            {
                image.Elements.SetInteger("/Width", side);
                image.Elements.SetInteger("/Height", side);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements["/ColorSpace"] = spaceOf?.Invoke(document) ?? space;
            }));
        using var bitmap = new SKBitmap(side, side);
        using var canvas = new SKCanvas(bitmap);
        Saved.Reopened(document).Pages[0].Render(canvas, new PageRenderOptions { ColorManagement = management })
            .IsComplete.Should().BeTrue();

        var exact = Converted(management, profile, PageRenderingIntent.RelativeColorimetric,
            samples.Select(sample => sample / 255f).ToArray());
        var expected = Bytes(exact);
        var most = 0;
        long sum = 0;
        for (var pixel = 0; pixel < side * side; pixel++)
        {
            var painted = bitmap.GetPixel(pixel % side, pixel / side);
            int[] channels = [painted.Red, painted.Green, painted.Blue];
            for (var channel = 0; channel < 3; channel++)
            {
                var distance = Math.Abs(channels[channel] - expected[pixel * 3 + channel]);
                most = Math.Max(most, distance);
                sum += distance;
            }
        }

        return (most, (double)sum / (side * side * 3));
    }

    // Through a lattice of 21 points a side. Measured 3 and 0.133.
    [Test]
    public void ALargeDeviceCmykImageIsWithinThreeLevelsOfTheConverter()
    {
        var (most, mean) = DistanceFromTheConverter(new PdfName("/DeviceCMYK"), IccColorManagement.Fogra39Coated, 512);

        most.Should().BeLessThanOrEqualTo(3);
        mean.Should().BeLessThanOrEqualTo(0.14);
    }

    // Through a lattice of 33 points a side. Measured 2 and 0.078.
    [Test]
    public void ALargeImageInAnRgbThatIsNotSrgbIsWithinTwoLevelsOfTheConverter()
    {
        var profile = PageColorProfile.Read(Profiles.AdobeRgb);

        var (most, mean) = DistanceFromTheConverter(null, profile, 512, document => Profiles.IccBased(document, Profiles.AdobeRgb, 3));

        most.Should().BeLessThanOrEqualTo(2);
        mean.Should().BeLessThanOrEqualTo(0.08);
    }

    [Test]
    public void AnOutputProfileThatIsNotRgbIsRefused()
    {
        var act = () => new IccColorManagement(null, IccColorManagement.Fogra39Coated);

        act.Should().Throw<ArgumentException>().WithMessage("*4 components*");
    }

    [Test]
    public void TheOutputIsSrgbUnlessACallerNamesAnother()
    {
        IccColorManagement.Default.OutputProfile.Should().BeNull();
        new IccColorManagement(null, IccColorManagement.AdobeRgb).OutputProfile.Should().BeSameAs(IccColorManagement.AdobeRgb);
    }

    [Test]
    public void SrgbRedIsInsideDisplayP3()
    {
        var management = new IccColorManagement(null, IccColorManagement.DisplayP3);

        var rgb = Converted(management, PageColorProfile.Read(Profiles.Srgb), PageRenderingIntent.RelativeColorimetric, 1, 0, 0);

        rgb[0].Should().BeApproximately(0.917f, 1f / 255);
        rgb[1].Should().BeApproximately(0.200f, 1f / 255);
        rgb[2].Should().BeApproximately(0.139f, 1f / 255);
    }

    /// <summary>What a DeviceCMYK image of 512 by 512 samples is drawn as, its colours the ones given over and over.</summary>
    private static byte[] LargeImageDrawn(IccColorManagement management, byte[] samples)
    {
        const int side = 512;
        var data = new byte[side * side * 4];
        for (var at = 0; at < data.Length; at++)
            data[at] = samples[at % samples.Length];

        var document = HandWritten.Page($"q {side} 0 0 {side} 0 0 cm /Im1 Do Q", side, side, (added, page) =>
            HandWritten.Image(added, page, "/Im1", data, image =>
            {
                image.Elements.SetInteger("/Width", side);
                image.Elements.SetInteger("/Height", side);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements.SetName("/ColorSpace", "/DeviceCMYK");
            }));
        using var bitmap = new SKBitmap(new SKImageInfo(side, side, SKColorType.Rgba8888));
        using var canvas = new SKCanvas(bitmap);
        Saved.Reopened(document).Pages[0].Render(canvas, new PageRenderOptions { ColorManagement = management })
            .IsComplete.Should().BeTrue();
        return bitmap.GetPixelSpan().ToArray();
    }

    // Colours the lattice is a level out in, at 0.25 of a level or less from a whole one, so that
    // a change to how sRGB is interpolated shows and rounding does not. The converter's answers
    // are (63, 50, 58), (19, 22, 18), (56, 56, 41) and (21, 25, 14).
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ALargeImageDrawnToSrgbIsInterpolatedAsItWasBeforeAnOutputCouldBeNamed(bool isNamed)
    {
        var output = isNamed ? PageColorProfile.Read(Profiles.Srgb) : null;
        var pixels = LargeImageDrawn(new IccColorManagement(IccColorManagement.Fogra39Coated, output),
            [38, 97, 9, 226, 122, 90, 115, 249, 70, 52, 124, 225, 85, 49, 127, 250]);

        pixels.Take(16).Should().Equal(62, 49, 57, 255, 20, 23, 19, 255, 55, 55, 40, 255, 22, 26, 15, 255);
    }

    /// <summary>The colour spaces a large image of these tests is in: DeviceCMYK through FOGRA39, or an RGB.</summary>
    public enum LargeImage
    {
        DeviceCmyk,
        DeviceRgb,
        AdobeRgb,
        DisplayP3
    }

    private static (int Most, double Mean) DistanceIntoAnOutput(LargeImage image, PageColorProfile output, PageColorProfile press = null)
    {
        var management = new IccColorManagement(IccColorManagement.Fogra39Coated, output, press);
        return image switch
        {
            LargeImage.DeviceCmyk => DistanceFromTheConverter(new PdfName("/DeviceCMYK"), IccColorManagement.Fogra39Coated, 512, management: management),
            LargeImage.DeviceRgb => DistanceFromTheConverter(new PdfName("/DeviceRGB"), PageColorProfile.Read(Profiles.SrgbMicro()), 512, management: management),
            LargeImage.AdobeRgb => IccBased(Profiles.AdobeRgb),
            _ => IccBased(IccColorManagement.DisplayP3.Data.ToArray())
        };

        (int, double) IccBased(byte[] profile) => DistanceFromTheConverter(null, PageColorProfile.Read(profile), 512,
            document => Profiles.IccBased(document, profile, 3), management);
    }

    // Display P3's converter answers below nothing for a colour outside it, as sRGB's does.
    [Test]
    [Arguments(LargeImage.DeviceCmyk, 2, 0.135)]
    [Arguments(LargeImage.DeviceRgb, 1, 0.065)]
    [Arguments(LargeImage.AdobeRgb, 1, 0.07)]
    public void ALargeImageDrawnToDisplayP3IsWithinTwoLevelsOfTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, IccColorManagement.DisplayP3), within, mean);

    // Adobe RGB's curve is a gamma with no straight foot, so its converter holds at nothing a
    // channel that sRGB's answers below it.
    [Test]
    [Arguments(LargeImage.DeviceCmyk, 2, 0.115)]
    [Arguments(LargeImage.DeviceRgb, 1, 0.07)]
    [Arguments(LargeImage.DisplayP3, 1, 0.06)]
    public void ALargeImageDrawnToAdobeRgbIsWithinTwoLevelsOfTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, IccColorManagement.AdobeRgb), within, mean);

    [Test]
    [Arguments(LargeImage.DeviceCmyk, 1, 0.1)]
    [Arguments(LargeImage.DeviceRgb, 1, 0.06)]
    [Arguments(LargeImage.AdobeRgb, 1, 0.06)]
    public void ALargeImageDrawnToAnRgbOfGamma18IsWithinOneLevelOfTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, Profiles.WideRgb(IccToneCurve.Gamma(1.8f))), within, mean);

    [Test]
    [Arguments(LargeImage.DeviceCmyk, 1, 0.065)]
    [Arguments(LargeImage.DeviceRgb, 1, 0.055)]
    [Arguments(LargeImage.AdobeRgb, 1, 0.055)]
    public void ALargeImageDrawnToALinearRgbIsWithinOneLevelOfTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, Profiles.WideRgb(IccToneCurve.Linear)), within, mean);

    // A profile whose curve is a table is held at both ends, at nothing and at one.
    [Test]
    [Arguments(LargeImage.DeviceCmyk, 2, 0.125)]
    [Arguments(LargeImage.AdobeRgb, 1, 0.08)]
    [Arguments(LargeImage.DisplayP3, 1, 0.055)]
    public void ALargeImageDrawnToAnRgbOfTabledCurvesIsWithinTwoLevelsOfTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, Profiles.TabledRgb()), within, mean);

    // sRGB in a table is held as any other table is. Interpolated across, it was 22, 26 and 20 out.
    [Test]
    [Arguments(LargeImage.DeviceCmyk, 2, 0.125)]
    [Arguments(LargeImage.AdobeRgb, 1, 0.08)]
    [Arguments(LargeImage.DisplayP3, 1, 0.055)]
    public void ALargeImageDrawnToAnSrgbOfTabledCurvesIsWithinTwoLevelsOfTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, PageColorProfile.Read(Profiles.SrgbMicro())), within, mean);

    // ----- A press proofed ----------------------------------------------------------------------

    private static IccColorManagement Fogra39Proof(bool blackPointCompensation = true) =>
        new(IccColorManagement.Fogra39Coated, null, IccColorManagement.Fogra39Coated, blackPointCompensation);

    [Test]
    public void NothingIsProofedUnlessACallerNamesAPress()
    {
        IccColorManagement.Default.ProofProfile.Should().BeNull();
        IccColorManagement.Default.Unproofed.Should().BeSameAs(IccColorManagement.Default);
        Fogra39Proof().ProofProfile.Should().BeSameAs(IccColorManagement.Fogra39Coated);
    }

    // sRGB's red, green and blue, and a black, as offset on coated paper prints them, which is what
    // Ghostscript draws given the same press as its -sProofProfile.
    [Test]
    [Arguments("1 0 0 rg", 228, 28, 24)]
    [Arguments("0 1 0 rg", 103, 179, 56)]
    [Arguments("0 0 1 rg", 53, 61, 144)]
    [Arguments("0 g", 4, 3, 4)]
    [Arguments("1 g", 255, 255, 255)]
    public void AColourIsShownOnAnSrgbDisplayAsThePressPrintsItWhereNoOutputIsNamed(string colour, int red, int green, int blue)
    {
        var painted = Painted(colour, Fogra39Proof());

        painted.Should().Be(new SKColor((byte)red, (byte)green, (byte)blue));
    }

    [Test]
    public void WithoutBlackPointCompensationAProofsBlackIsTheGreyThePressPrints()
    {
        var black = Painted("0 g", Fogra39Proof(blackPointCompensation: false));

        black.Red.Should().BeInRange(20, 60);
        Painted("1 g", Fogra39Proof(blackPointCompensation: false)).Should().Be(SKColors.White);
    }

    [Test]
    [Arguments("1 0 0 0", false)]
    [Arguments("0 1 1 0", false)]
    [Arguments("0.75 0.68 0.67 0.9", false)]
    [Arguments("1 0 0 0", true)]
    [Arguments("0.75 0.68 0.67 0.9", true)]
    public void InksOfThePresssOwnProfileAreShownAsTheyAreWithNoProof(string inks, bool isOutputIntent)
    {
        void Page(PdfDocument document, PdfPage page)
        {
            if (isOutputIntent)
                Profiles.SetCmykOutputIntent(document, Profiles.Fogra39);
        }

        Painted(inks + " k", Fogra39Proof(), Page).Should().Be(Painted(inks + " k", IccColorManagement.Default, Page));
    }

    [Test]
    public void InksOfThePresssOwnProfileAreShownTheSameUnderEveryIntent()
    {
        const string yellow = "0 0 1 0 k";

        Painted("/AbsoluteColorimetric ri " + yellow, Fogra39Proof()).Should().Be(Painted(yellow, Fogra39Proof()));
    }

    [Test]
    public void AProofProfileThatIsNotCmykIsRefused()
    {
        var act = () => new IccColorManagement(null, null, IccColorManagement.AdobeRgb);

        act.Should().Throw<ArgumentException>().WithParameterName("proofProfile").WithMessage("*3 components*");
    }

    [Test]
    public void APressThatCanOnlyBeConvertedFromIsRefused()
    {
        var bytes = Profiles.Fogra39.ToArray();
        for (var at = bytes.AsSpan().IndexOf("B2A"u8); at >= 0; at = bytes.AsSpan().IndexOf("B2A"u8))
            bytes[at] = (byte)'x';

        var act = () => new IccColorManagement(null, null, PageColorProfile.Read(bytes));

        act.Should().Throw<ArgumentException>().WithParameterName("proofProfile");
    }

    [Test]
    public void APressThatCannotBeConvertedToUnderOneIntentIsRefused()
    {
        var bytes = (byte[])Profiles.Fogra39.Clone();
        "B2D0"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("cprt"u8)));

        var act = () => new IccColorManagement(null, null, PageColorProfile.Read(bytes));

        act.Should().Throw<ArgumentException>().WithParameterName("proofProfile");
    }

    // Set before the intent is, a colour is painted under the one in force when it is painted.
    [Test]
    public void AGrayPaintedUnderAnotherIntentIsSeparatedAgain()
    {
        var expected = Painted("/AbsoluteColorimetric ri 0.5 g", Fogra39Proof());

        expected.Should().NotBe(Painted("0.5 g", Fogra39Proof()));
        Painted("0.5 g /AbsoluteColorimetric ri", Fogra39Proof()).Should().Be(expected);
    }

    [Test]
    public void AProofOnADisplayWhoseProfileTheEngineCannotReadNamesTheDisplayAsAtFault()
    {
        var bytes = (byte[])Profiles.AdobeRgb.Clone();
        bytes[bytes.AsSpan().IndexOf("rXYZ"u8)] = (byte)'x';
        var broken = PageColorProfile.Read(bytes);

        var act = () => new IccColorManagement(null, broken, IccColorManagement.Fogra39Coated);

        act.Should().Throw<ArgumentException>().WithParameterName("outputProfile");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ALuminosityMaskHidesWhatItHidesWithNoProof(bool blackPointCompensation)
    {
        var document = HandWritten.Page("/M gs 0 0 1 rg 0 0 20 20 re f", 20, 20, (added, page) =>
        {
            var group = HandWritten.Stream(added, "0 g 0 0 20 20 re f", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 20 20]"), ("/Group", "<< /S /Transparency /CS /DeviceGray >>"));
            HandWritten.Resource(added, page, "/ExtGState", "/M", HandWritten.Object(added,
                ("/SMask", HandWritten.Object(added, ("/S", "/Luminosity"), ("/G", group)))));
        });

        using var bitmap = Saved.Reopened(document).Pages[0]
            .ToSKBitmap(new PageRenderOptions { ColorManagement = Fogra39Proof(blackPointCompensation) });

        bitmap.GetPixel(10, 10).Should().Be(SKColors.White);
    }

    // The press's own inks are as near the converter as with no proof. A colour separated here is
    // as near on average, and farther at the edge of what the press prints, which the lattice
    // cannot see: 0.07% of the channels of these are more than 3 levels out.
    [Test]
    [Arguments(LargeImage.DeviceCmyk, 3, 0.135)]
    [Arguments(LargeImage.DeviceRgb, 15, 0.145)]
    [Arguments(LargeImage.AdobeRgb, 15, 0.145)]
    [Arguments(LargeImage.DisplayP3, 19, 0.145)]
    public void ALargeImageProofedOnAnSrgbDisplayIsNearTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, null, IccColorManagement.Fogra39Coated), within, mean);

    [Test]
    [Arguments(LargeImage.DeviceCmyk, 2, 0.115)]
    [Arguments(LargeImage.DeviceRgb, 9, 0.115)]
    [Arguments(LargeImage.AdobeRgb, 18, 0.135)]
    [Arguments(LargeImage.DisplayP3, 9, 0.125)]
    public void ALargeImageProofedInAdobeRgbIsNearTheConverter(LargeImage image, int within, double mean) =>
        ShouldBeWithin(DistanceIntoAnOutput(image, IccColorManagement.AdobeRgb, IccColorManagement.Fogra39Coated), within, mean);

    private static void ShouldBeWithin((int Most, double Mean) distance, int within, double mean)
    {
        distance.Most.Should().BeLessThanOrEqualTo(within);
        distance.Mean.Should().BeLessThanOrEqualTo(mean);
    }
}
