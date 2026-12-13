using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// JPEG 2000 (<c>/JPXDecode</c>) images decoded by <see cref="JpxDecoder"/>, compared with
/// Ghostscript's rasterization of the same bytes.
/// </summary>
/// <remarks>
/// <para>
/// The images are <c>Assets/Jpx</c>, written by its <c>generate.py</c>: 16 by 16 samples of 8 bits,
/// lossless, drawn a sample to a pixel so that nothing is resampled. Over each image's square the
/// page is yellow first, which an image with an opacity channel lets through.
/// </para>
/// <para>
/// Every image that names a <c>/ColorSpace</c> also says <c>/BitsPerComponent 8</c>. ISO 32000-1
/// says a JPX image's <c>/BitsPerComponent</c> is ignored, and page rendering ignores it; Ghostscript
/// 10.08 reads such an image's samples as single bits without it, and draws noise.
/// </para>
/// </remarks>
[Rasterizing]
public class JpxFidelityTests
{
    private static readonly PageRenderOptions Decoding = new() { JpxDecoder = JpxDecoder.Default };

    // Ghostscript is given FOGRA39 for DeviceCMYK by Ghostscript.Configure, which IccColorManagement.Default draws through.
    private static readonly PageRenderOptions DecodingManaged = new()
    {
        JpxDecoder = JpxDecoder.Default, ColorManagement = IccColorManagement.Default
    };

    private const string OverYellow = "1 1 0 rg 0 0 16 16 re f q 16 0 0 16 0 0 cm /Im1 Do Q";

    // Measured 0.000 and 0: a lossless image of sRGB drawn a sample to a pixel.
    [Test]
    public void AJp2ImageIsDrawnInTheColourItsColrBoxNames()
    {
        var document = Page("rgb.jp2");

        Fidelity.Of(document, nameof(AJp2ImageIsDrawnInTheColourItsColrBoxNames), Decoding)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.000 and 0.
    [Test]
    public void ARawCodestreamIsDrawnInTheImagesColourSpace()
    {
        var document = Page("rgb.j2k", ("/ColorSpace", "/DeviceRGB"), ("/BitsPerComponent", 8));

        Fidelity.Of(document, nameof(ARawCodestreamIsDrawnInTheImagesColourSpace), Decoding)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.115 and 0, as AnIccBasedCmykImage in ColorManagedFidelityTests measures: the same inks.
    [Test]
    public void FourComponentsAreReadAsInksWhereTheColourSpaceIsDeviceCmyk()
    {
        var document = Page("cmyk.j2k", ("/ColorSpace", "/DeviceCMYK"), ("/BitsPerComponent", 8));

        Fidelity.Of(document, nameof(FourComponentsAreReadAsInksWhereTheColourSpaceIsDeviceCmyk), DecodingManaged)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.115 and 0.
    [Test]
    public void AJp2ImageWhoseColrBoxSaysCmykIsDrawnAsDeviceCmyk()
    {
        var document = Page("cmyk.jp2");

        Fidelity.Of(document, nameof(AJp2ImageWhoseColrBoxSaysCmykIsDrawnAsDeviceCmyk), DecodingManaged)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Ghostscript draws this file in its colr box's sRGB, three of its four components, and warns
    // that it ignores the fourth: it does not let /ColorSpace override the file. ISO 32000-1 8.9.5
    // says the /ColorSpace does, so the page is compared with the same inks in a raw codestream,
    // which Ghostscript does draw as inks.
    [Test]
    public void ADeviceCmykColourSpaceOverridesTheSrgbOfTheColrBox()
    {
        var overridden = Page("cmyk-as-srgb.jp2", ("/ColorSpace", "/DeviceCMYK"), ("/BitsPerComponent", 8));
        var plain = Page("cmyk.j2k", ("/ColorSpace", "/DeviceCMYK"), ("/BitsPerComponent", 8));

        using var actual = Saved.Open(Saved.Bytes(overridden)).Pages[0].ToSKBitmap(DecodingManaged);
        using var expected = Saved.Open(Saved.Bytes(plain)).Pages[0].ToSKBitmap(DecodingManaged);

        Raster.Of(actual).Rgb.Should().Equal(Raster.Of(expected).Rgb);
        Fidelity.Of(plain, nameof(ADeviceCmykColourSpaceOverridesTheSrgbOfTheColrBox), DecodingManaged)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.000 and 0: the opacity rises across the image, and the yellow shows through it.
    [Test]
    public void TheOpacityChannelIsTheSoftMaskWhereSMaskInDataIsOne()
    {
        var document = Page("rgba.jp2", ("/SMaskInData", 1));

        Fidelity.Of(document, nameof(TheOpacityChannelIsTheSoftMaskWhereSMaskInDataIsOne), Decoding)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    [Test]
    public void WithNoSMaskInDataTheOpacityChannelIsNotApplied()
    {
        using var bitmap = Saved.Open(Saved.Bytes(Page("rgba.jp2"))).Pages[0].ToSKBitmap(Decoding);

        // The left column is clear in the opacity channel and is drawn as the colour stored there.
        bitmap.GetPixel(0, 0).Should().Be(new SkiaSharp.SKColor(0, 0, 255));
    }

    // Ghostscript 10.08 spreads a CIELab image's a* and b* from -128 to 127 whatever the file
    // says, as it does a PDF Lab image's whatever its /Range says, so each file is compared with
    // OpenJPEG's own reading of it, turned to sRGB by LittleCMS, which generate.py writes. Measured
    // a largest channel difference of 1, where the same samples drawn as RGB differ by up to 255.
    [Test]
    [Arguments("cielab.jpx")]
    [Arguments("cielab-ranges.jpx")]
    public void ACielabColrBoxIsDrawnAsTheLabItsParametersGive(string asset)
    {
        using var bitmap = Saved.Open(Saved.Bytes(Page(asset))).Pages[0].ToSKBitmap(Decoding);
        using var reference = SkiaSharp.SKBitmap.Decode(Asset(asset.Replace(".jpx", "-openjpeg.png")));

        var actual = Raster.Of(bitmap).Rgb;
        var expected = Raster.Of(reference).Rgb;
        actual.Zip(expected, (a, b) => Math.Abs(a - b)).Max().Should().BeLessThanOrEqualTo(1);
    }

    // Measured 0.007 and 0: where the parameters put a* and b* from -128 to 127, Ghostscript draws them so too.
    [Test]
    public void ACielabColrBoxWhoseParametersSpreadItsSamplesAsGhostscriptDoesMatchesGhostscript()
    {
        Fidelity.Of(Page("cielab-ranges.jpx"), nameof(ACielabColrBoxWhoseParametersSpreadItsSamplesAsGhostscriptDoesMatchesGhostscript), Decoding)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Rendered into Display P3, a CIELab image goes through the output profile as every other Lab
    // colour does, and Ghostscript draws the same page into the same profile. Only the five by four samples
    // inside sRGB are drawn, as in OutputSpaceFidelityTests.LabFills: the others are clipped to sRGB on
    // the way here and not by Ghostscript, and differ by up to 117 levels. Measured 0.000 and 0;
    // against Ghostscript's drawing into sRGB, which is what an image left out of the profile would
    // be, 4.050.
    [Test]
    public void ACielabImageIsConvertedIntoTheOutputProfile()
    {
        var displayP3 = new PageRenderOptions
        {
            JpxDecoder = JpxDecoder.Default,
            ColorManagement = new IccColorManagement(IccColorManagement.Fogra39Coated, IccColorManagement.DisplayP3)
        };
        var document = HandWritten.Page("q 16 0 0 16 -6 -5 cm /Im1 Do Q", 5, 4,
            (document, page) => HandWritten.Image(document, page, "/Im1", Asset("cielab-ranges.jpx"), Entries()));

        Fidelity.Of(document, nameof(ACielabImageIsConvertedIntoTheOutputProfile), displayP3)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);

        var control = Fidelity.Of(document, nameof(ACielabImageIsConvertedIntoTheOutputProfile) + "Control", displayP3,
            ghostscriptOutput: PageColorProfile.Read(Profiles.Srgb));
        control.MeanChannelDifference.Should().BeGreaterThan(2);
    }

    // Ghostscript draws nothing of this file with no /ColorSpace, so it draws it under /DeviceRGB,
    // which is what the sRGB of the box after the vendor's is. Measured 0.000 and 0.
    [Test]
    public void AVendorColrBoxIsReportedAndTheNextBoxUsed()
    {
        var document = Page("vendor.jpx");
        using var bitmap = Rendered(Saved.Open(Saved.Bytes(document)).Pages[0], Decoding, out var result);

        result.Diagnostics.Select(d => d.Problem).Should().Equal(PageRenderProblem.UnsupportedFeature);
        result.Diagnostics[0].Message.Should().Contain("10111213-1415-1617-1819-1a1b1c1d1e1f");
        Fidelity.Of(document, nameof(AVendorColrBoxIsReportedAndTheNextBoxUsed), Decoding,
                ghostscriptDraws: Page("vendor.jpx", ("/ColorSpace", "/DeviceRGB"), ("/BitsPerComponent", 8)))
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Measured 0.000 and 0. Read as unsigned, every entry below 0 would be 0.
    [Test]
    public void ASignedPaletteColumnIsMovedUpToStartAtZero()
    {
        Fidelity.Of(Page("palette-signed.jp2"), nameof(ASignedPaletteColumnIsMovedUpToStartAtZero), Decoding)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // Grey of 12 bits rising across in steps of 273, keyed from 0 to 1000: the first four columns.
    // Ghostscript reads the samples right only with /BitsPerComponent 16, which page rendering
    // ignores. Measured 0.000 and 0; compared at 16 bits, only the first column would be keyed.
    [Test]
    public void AColourKeyIsComparedWithTheSamplesAtTheirOwnDepth()
    {
        var document = Page("gray12.j2k", ("/ColorSpace", "/DeviceGray"), ("/BitsPerComponent", 16), ("/Mask", new[] { 0, 1000 }));
        using var bitmap = Saved.Open(Saved.Bytes(document)).Pages[0].ToSKBitmap(Decoding);

        bitmap.GetPixel(3, 0).Should().Be(new SkiaSharp.SKColor(255, 255, 0));
        bitmap.GetPixel(4, 0).Should().Be(new SkiaSharp.SKColor(68, 68, 68));
        Fidelity.Of(document, nameof(AColourKeyIsComparedWithTheSamplesAtTheirOwnDepth), Decoding)
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0);
    }

    // The main header says two decomposition levels and the one tile-part header says one. Asked
    // to discard two, ImagePastel refuses, and the decode is tried again at full size; one it can.
    [Test]
    [Arguments("8 0 0 8 0 0 cm", 2, 32)]
    [Arguments("16 0 0 16 0 0 cm", 1, 16)]
    public void ATilePartOfFewerLevelsThanTheMainHeaderIsDecodedAgainAtFullSize(string drawn, int reduction, int width)
    {
        var decoder = new Recording();
        var page = Saved.Open(Saved.Bytes(HandWritten.Page($"q {drawn} /Im1 Do Q", 32, 32,
            (document, page) => HandWritten.Image(document, page, "/Im1", Asset("fewer-levels-in-tile.j2k"),
                Entries(32, ("/ColorSpace", "/DeviceRGB")))))).Pages[0];

        using var bitmap = Rendered(page, new PageRenderOptions { JpxDecoder = decoder }, out var result);

        result.Diagnostics.Should().BeEmpty();
        decoder.Requests.Should().Equal(reduction);
        decoder.Widths.Should().Equal(width);
        bitmap.GetPixel(0, 31).Red.Should().BeLessThan(16, "the image's left column is drawn, where the page is white");
    }

    [Test]
    public void WithNoDecoderTheImageIsReportedAndTheRestOfThePageDrawn()
    {
        var page = Saved.Open(Saved.Bytes(Page("rgb.jp2"))).Pages[0];

        using var bitmap = Rendered(page, new PageRenderOptions(), out var result);

        bitmap.GetPixel(0, 0).Should().Be(new SkiaSharp.SKColor(255, 255, 0));
        result.Diagnostics.Select(d => d.Problem).Should().Equal(PageRenderProblem.UnsupportedImage);
        result.Diagnostics[0].Message.Should().Contain("no JPX decoder");
    }

    // The image is 32 by 32 with two decomposition levels. Drawn 8 pixels wide it can lose both,
    // and a later draw 32 wide needs them back, so it is decoded again. Drawn large first, what is
    // kept serves the smaller draw after it.
    [Test]
    [Arguments("8 0 0 8 0 0 cm", "32 0 0 32 0 0 cm", new[] { 2, 0 }, new[] { 8, 32 })]
    [Arguments("32 0 0 32 0 0 cm", "8 0 0 8 0 0 cm", new[] { 0 }, new[] { 32 })]
    [Arguments("16 0 0 8 0 0 cm", "8 0 0 8 0 0 cm", new[] { 1 }, new[] { 16 })]
    public void AnImageIsDecodedNoLargerThanItIsDrawn(string first, string second, int[] reductions, int[] widths)
    {
        var decoder = new Recording();
        var page = Saved.Open(Saved.Bytes(HandWritten.Page($"q {first} /Im1 Do Q q {second} /Im1 Do Q", 32, 32,
            (document, page) => HandWritten.Image(document, page, "/Im1", Asset("rgb32.jp2"), Entries(32))))).Pages[0];

        using var bitmap = Rendered(page, new PageRenderOptions { JpxDecoder = decoder }, out var result);

        result.Diagnostics.Should().BeEmpty();
        decoder.Requests.Should().Equal(reductions);
        decoder.Widths.Should().Equal(widths);
    }

    // Damaged data is reported, never thrown, and never hangs the render: each is a codestream or
    // a JP2 file cut short, or with its packets overwritten.
    [Test, Timeout(60_000)]
    [Arguments("rgb.jp2", 40)]
    [Arguments("rgb.jp2", 120)]
    [Arguments("rgb.j2k", 20)]
    [Arguments("rgb.j2k", 200)]
    [Arguments("rgba.jp2", -1)]
    public async Task ADamagedImageIsReportedAndTheRestOfThePageDrawn(string asset, int cutAt)
    {
        var data = Asset(asset);
        if (cutAt > 0)
        {
            data = data[..cutAt];
        }
        else
        {
            for (var at = data.Length / 2; at < data.Length; at++)
                data[at] = (byte)(at * 151);
        }

        var bytes = Saved.Bytes(HandWritten.Page(OverYellow, 16, 16,
            (document, page) => HandWritten.Image(document, page, "/Im1", data, Entries(("/ColorSpace", "/DeviceRGB")))));

        var result = await Interruptibly.Run(() =>
        {
            using var bitmap = Rendered(Saved.Open(bytes).Pages[0], Decoding, out var rendered);
            return rendered;
        });

        result.Diagnostics.Should().OnlyContain(d => d.Problem == PageRenderProblem.UnsupportedImage
                                                     || d.Problem == PageRenderProblem.InvalidValue);
        if (cutAt > 0 && cutAt < 100)
            result.Diagnostics.Should().ContainSingle(d => d.Problem == PageRenderProblem.UnsupportedImage);
    }

    private static PdfDocument Page(string asset, params (string Key, object Value)[] entries) =>
        HandWritten.Page(OverYellow, 16, 16,
            (document, page) => HandWritten.Image(document, page, "/Im1", Asset(asset), Entries(entries)));

    private static Action<PdfDictionary> Entries(params (string Key, object Value)[] entries) => Entries(16, entries);

    private static Action<PdfDictionary> Entries(int size, params (string Key, object Value)[] entries) => image =>
    {
        image.Elements.SetInteger("/Width", size);
        image.Elements.SetInteger("/Height", size);
        image.Elements.SetName("/Filter", "/JPXDecode");
        foreach (var (key, value) in entries)
        {
            if (value is int number)
                image.Elements.SetInteger(key, number);
            else if (value is int[] numbers)
                image.Elements[key] = new PdfLiteral("[" + string.Join(" ", numbers) + "]");
            else if (value is PdfItem item)
                image.Elements[key] = item;
            else
                image.Elements.SetName(key, (string)value);
        }
    };

    /// <summary>The page drawn into a bitmap of its size at 72 to the inch, and what was left out of it.</summary>
    private static SkiaSharp.SKBitmap Rendered(PdfPage page, PageRenderOptions options, out PageRenderResult result)
    {
        var bitmap = new SkiaSharp.SKBitmap((int)page.Width.Point, (int)page.Height.Point);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        result = page.Render(canvas, options);
        return bitmap;
    }

    private static byte[] Asset(string name)
    {
        using var stream = typeof(JpxFidelityTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No asset " + name);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>The decoder, recording what each decode was asked and what it answered.</summary>
    private sealed class Recording : PageJpxDecoder
    {
        public System.Collections.Generic.List<int> Requests { get; } = [];

        public System.Collections.Generic.List<int> Widths { get; } = [];

        public override PageJpxImage Decode(ReadOnlyMemory<byte> data, PageJpxRequest request)
        {
            Requests.Add(request.MaximumReduction);
            var image = JpxDecoder.Default.Decode(data, request);
            Widths.Add(image.Width);
            return image;
        }
    }
}
