using System;
using System.IO;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// JPEGs of four components, compared with Ghostscript's rasterization of the same bytes: that
/// each is drawn from the samples it stores, so that its <c>/Decode</c>, its colour key and its
/// colour space mean what they mean to Ghostscript.
/// </summary>
/// <remarks>
/// <para>
/// The files are under <c>Assets/Jpeg</c>, and <c>generate.py</c> there says how each was made.
/// All four hold one picture of 16 by 16 samples: cyan across, magenta down, yellow and black
/// rising along the diagonals. Three store those inks as they are, each under a different one of
/// the ways a JPEG says what its components are, and the fourth stores them inverted, as
/// Photoshop does. A sample is drawn on a pixel, so nothing is resampled.
/// </para>
/// <para>
/// Ghostscript is given the FOGRA39 profile for DeviceCMYK by <see cref="Ghostscript.Configure"/>,
/// which is what <see cref="IccColorManagement.Default"/> draws DeviceCMYK through. What is left
/// between the two is the samples themselves: the device reads each to within one level of 255,
/// and Ghostscript's decoder and SkiaSharp's differ by a level here and there.
/// </para>
/// </remarks>
[Rasterizing]
public class CmykJpegFidelityTests
{
    private const string Inverting = "[1 0 1 0 1 0 1 0]";

    private static readonly PageRenderOptions Managed = new() { ColorManagement = IccColorManagement.Default };

    private static readonly PageRenderOptions ManagedWithExactInks = new()
    {
        ColorManagement = IccColorManagement.Default, JpegInkDecoder = JpegInkDecoder.Default
    };

    private static readonly PageRenderOptions WithNoDefaultCmyk = new() { ColorManagement = new IccColorManagement(null) };

    private static PdfDocument Page(string jpeg, string decode = null, Func<PdfDocument, PdfItem> space = null,
        string colourKey = null, string decodeParms = null, Func<byte[], byte[]> edit = null) =>
        HandWritten.Page("q 16 0 0 16 0 0 cm /Im1 Do Q", 16, 16, (document, page) =>
            HandWritten.Image(document, page, "/Im1", (edit ?? (bytes => bytes))(Asset(jpeg + ".jpg")), image =>
            {
                image.Elements.SetInteger("/Width", 16);
                image.Elements.SetInteger("/Height", 16);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements.SetName("/Filter", "/DCTDecode");
                image.Elements["/ColorSpace"] = space == null ? new PdfName("/DeviceCMYK") : space(document);
                if (decode != null)
                    image.Elements["/Decode"] = new PdfLiteral(decode);
                if (colourKey != null)
                    image.Elements["/Mask"] = new PdfLiteral(colourKey);
                if (decodeParms != null)
                    image.Elements["/DecodeParms"] = new PdfLiteral(decodeParms);
            }));

    // Each file with the /Decode its inks ask for. Measured 0.514, 0.480, 0.514 and 0.490, and
    // nothing over the threshold. Drawn from the device's RGB, the two with an Adobe marker and
    // no /Decode measured 106.3 and 106.2 with every pixel over it, because a codec inverts them,
    // and the other two 19.6, the formula in place of the profile. The two files whose four
    // components each have a quantisation table of their own measured 0.363 and 0.309, and so did
    // the same two in progressive scans. When the copies the samples are read from needed an
    // identifier the file left free, those with no marker were not drawn, 112.1, and the YCCK ones
    // were drawn from their RGB in inverse inks, 128.9.
    [Test]
    [Arguments("cmyk-inks-adobe", null)]
    [Arguments("cmyk-inks-ycck", null)]
    [Arguments("cmyk-inks-nomarker", null)]
    [Arguments("cmyk-inverted-ycck", Inverting)]
    [Arguments("cmyk-fourtables-nomarker", null)]
    [Arguments("cmyk-fourtables-ycck", null)]
    [Arguments("cmyk-fourtables-progressive-nomarker", null)]
    [Arguments("cmyk-fourtables-progressive-ycck", null)]
    public void TheInksGoThroughTheDefaultCmykProfile(string jpeg, string decode)
    {
        Fidelity.Of(Page(jpeg, decode), nameof(TheInksGoThroughTheDefaultCmykProfile) + "-" + jpeg, Managed)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // The same files from the inks the decoder answers. Measured 0.135, 0.148, 0.135, 0.150, 0.108,
    // 0.082, 0.108 and 0.082, and nothing over the threshold. From the device's reading every one of
    // the eight is past this tolerance, from 0.309 to 0.514.
    [Test]
    [Arguments("cmyk-inks-adobe", null)]
    [Arguments("cmyk-inks-ycck", null)]
    [Arguments("cmyk-inks-nomarker", null)]
    [Arguments("cmyk-inverted-ycck", Inverting)]
    [Arguments("cmyk-fourtables-nomarker", null)]
    [Arguments("cmyk-fourtables-ycck", null)]
    [Arguments("cmyk-fourtables-progressive-nomarker", null)]
    [Arguments("cmyk-fourtables-progressive-ycck", null)]
    public void TheDecodersInksGoThroughTheDefaultCmykProfile(string jpeg, string decode)
    {
        Fidelity.Of(Page(jpeg, decode), nameof(TheDecodersInksGoThroughTheDefaultCmykProfile) + "-" + jpeg, ManagedWithExactInks)
            .ShouldBeWithin(meanChannelDifference: 0.25, shareOverThreshold: 0);
    }

    // As a press prints them, that press being FOGRA39 in a file of other bytes. Measured 0.518 and 0.458.
    [Test]
    [Arguments("cmyk-inks-adobe", null)]
    [Arguments("cmyk-inverted-ycck", Inverting)]
    public void TheInksAreSeparatedForThePressProofed(string jpeg, string decode)
    {
        var proof = new PageRenderOptions
        {
            ColorManagement = new IccColorManagement(IccColorManagement.Fogra39Coated, null, PageColorProfile.Read(Profiles.Fogra39ByAnotherName()))
        };

        Fidelity.Of(Page(jpeg, decode), nameof(TheInksAreSeparatedForThePressProofed) + "-" + jpeg, proof)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // Each file with the other /Decode, which draws the picture in its inverse inks. Ghostscript
    // draws what the file says and so does this. Measured 0.402, 0.395, 0.402 and 0.391. From the
    // device's RGB the file with no marker measured 103.7 and the inverted one 104.4.
    [Test]
    [Arguments("cmyk-inks-adobe", Inverting)]
    [Arguments("cmyk-inks-ycck", Inverting)]
    [Arguments("cmyk-inks-nomarker", Inverting)]
    [Arguments("cmyk-inverted-ycck", null)]
    public void ADecodeTheMarkersDoNotAskForIsStillWhatIsDrawn(string jpeg, string decode)
    {
        Fidelity.Of(Page(jpeg, decode), nameof(ADecodeTheMarkersDoNotAskForIsStillWhatIsDrawn) + "-" + jpeg, Managed)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // With no colour management DeviceCMYK is a formula, which is 19.6 from Ghostscript's profile
    // for these samples held in an image with no filter. Measured between 16.7 and 19.6 for all
    // seven, and nothing over the threshold: the inks are the right ones, and only their colour
    // is the formula's. The three whose /Decode is the one their markers ask for are drawn from
    // the device's RGB, which is exact for them and costs one decode: 16.908, 19.576 and 19.611.
    // The other four are drawn from their stored samples, and from the RGB measured over 103.
    [Test]
    [Arguments("cmyk-inks-adobe", null)]
    [Arguments("cmyk-inks-ycck", null)]
    [Arguments("cmyk-inks-nomarker", null)]
    [Arguments("cmyk-inverted-ycck", Inverting)]
    [Arguments("cmyk-inks-adobe", Inverting)]
    [Arguments("cmyk-inks-nomarker", Inverting)]
    [Arguments("cmyk-inverted-ycck", null)]
    public void WithNoColourManagementTheInksAreStillTheOnesTheFileMeans(string jpeg, string decode)
    {
        var name = nameof(WithNoColourManagementTheInksAreStillTheOnesTheFileMeans) + "-" + jpeg + (decode == null ? "" : "-inverting");
        Fidelity.Of(Page(jpeg, decode), name)
            .ShouldBeWithin(meanChannelDifference: 21, shareOverThreshold: 0);
    }

    // Measured 0.335. From the device's RGB, to which no such /Decode can be applied, 82.9.
    [Test]
    public void ADecodeThatIsNeitherTheDefaultNorItsInverse()
    {
        Fidelity.Of(Page("cmyk-inks-ycck", "[0 0.5 0 1 1 0 0.2 0.8]"), nameof(ADecodeThatIsNeitherTheDefaultNorItsInverse), Managed)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // Cyan steps by 17 a column, so a key of 0 to 76 is the five columns on the left, and no
    // sample is within eight levels of its edge. Measured 0.345, and 49.7 with the key not applied.
    [Test]
    public void AColourKeyLeavesThePageShowingThroughTheSamplesInIt()
    {
        Fidelity.Of(Page("cmyk-inks-nomarker", colourKey: "[0 76 0 255 0 255 0 255]"),
                nameof(AColourKeyLeavesThePageShowingThroughTheSamplesInIt), Managed)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // Cyan is 238 in the fifteenth column, the edge of this key, and the device reads it there as
    // 237, so it paints a column Ghostscript leaves open: measured 11.579, a sixteenth of
    // the pixels over the threshold. With the decoder's inks, 0.113 and none.
    [Test]
    public void AColourKeyWhoseEdgeIsASamplesOwnValueNeedsTheDecodersInks()
    {
        const string key = "[238 255 0 255 0 255 0 255]";
        var name = nameof(AColourKeyWhoseEdgeIsASamplesOwnValueNeedsTheDecodersInks);

        var fromTheDevice = Fidelity.Of(Page("cmyk-inks-nomarker", colourKey: key), name + "-device", Managed);
        var fromTheDecoder = Fidelity.Of(Page("cmyk-inks-nomarker", colourKey: key), name, ManagedWithExactInks);

        fromTheDevice.ShareOverThreshold.Should().BeGreaterThan(0.05);
        fromTheDecoder.ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // Measured 0.514, as the default profile measures: it is the same profile.
    [Test]
    public void TheInksGoThroughAProfileTheImageNames()
    {
        var document = Page("cmyk-inks-adobe", space: document => Profiles.IccBased(document, Profiles.Fogra39, 4));

        Fidelity.Of(document, nameof(TheInksGoThroughAProfileTheImageNames), WithNoDefaultCmyk)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // Measured 0.483. A device that answers RGB alone leaves such an image undrawn, which is 136.6.
    [Test]
    public void AJpegOfFourColorantsIsDrawnThroughItsTintTransform()
    {
        var document = Page("cmyk-inks-ycck", space: document => new PdfArray(document,
            new PdfName("/DeviceN"), new PdfLiteral("[/Cyan /Magenta /Yellow /Black]"), new PdfName("/DeviceCMYK"),
            HandWritten.Stream(document, "{ }", ("/FunctionType", "4"), ("/Domain", "[0 1 0 1 0 1 0 1]"),
                ("/Range", "[0 1 0 1 0 1 0 1]")).Reference));

        Fidelity.Of(document, nameof(AJpegOfFourColorantsIsDrawnThroughItsTintTransform), Managed)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // ISO 32000-1 says a /ColorTransform of 1 takes a JPEG of four components with no Adobe marker
    // out of YCCK. Ghostscript, MuPDF and PDFium all read it as CMYK, as libjpeg does with no
    // marker, and so does this, so the page is Ghostscript's. Measured 0.514, the file's own.
    [Test]
    public void AColorTransformOf1OnAJpegOfFourComponentsWithNoMarkerIsNotApplied()
    {
        Fidelity.Of(Page("cmyk-inks-nomarker", decodeParms: "<< /ColorTransform 1 >>"),
                nameof(AColorTransformOf1OnAJpegOfFourComponentsWithNoMarkerIsNotApplied), Managed)
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }

    // The control: the same samples taken out of YCCK, which is what applying it would draw, are
    // a different page, so the test above tells the two apart. Measured 73.1, with 89% of the
    // pixels over the threshold.
    [Test]
    public void AppliedTheColorTransformWouldDrawADifferentPage()
    {
        var fidelity = Fidelity.Of(Page("cmyk-inks-nomarker", decodeParms: "<< /ColorTransform 1 >>"),
            nameof(AppliedTheColorTransformWouldDrawADifferentPage), Managed,
            ghostscriptDraws: Page("cmyk-inks-nomarker", edit: WithYcckMarker));

        fidelity.MeanChannelDifference.Should().BeGreaterThan(20);
        fidelity.ShareOverThreshold.Should().BeGreaterThan(0.5);
    }

    // A device that answers RGB alone has each of these reported: a profile not gone through, a
    // /Decode and a colour key not applied, and an Adobe marker with no /Decode to invert it.
    [Test]
    public void NothingIsReportedOfAJpegDrawnFromItsStoredSamples()
    {
        var document = Page("cmyk-inks-adobe", "[0 0.5 0 1 1 0 0.2 0.8]", colourKey: "[0 76 0 255 0 255 0 255]");
        using var bitmap = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(bitmap);

        var result = Saved.Reopened(document).Pages[0].Render(canvas, Managed);

        result.Diagnostics.Should().BeEmpty();
    }

    // An Adobe transform of 1, YCbCr, says nothing of four components: the decoder refuses the
    // file, and it is drawn as with no decoder.
    [Test]
    public void AJpegTheInkDecoderRefusesIsDrawnAsWithNone()
    {
        var document = Page("cmyk-inks-nomarker", edit: WithYCbCrMarker);
        var bytes = Saved.Bytes(document);
        using var without = new SKBitmap(16, 16);
        using var with = new SKBitmap(16, 16);
        using var withoutCanvas = new SKCanvas(without);
        using var withCanvas = new SKCanvas(with);

        var baseline = Saved.Open(bytes).Pages[0].Render(withoutCanvas, Managed);
        var result = Saved.Open(bytes).Pages[0].Render(withCanvas, ManagedWithExactInks);

        with.Bytes.Should().Equal(without.Bytes);
        baseline.Diagnostics.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle()
            .Which.Problem.Should().Be(PageRenderProblem.UnsupportedImage);
    }

    private static byte[] WithYCbCrMarker(byte[] jpeg)
    {
        var marked = WithYcckMarker(jpeg);
        marked[17] = 1;
        return marked;
    }

    // The file with an Adobe marker saying its samples are in YCCK, put straight after its start.
    private static byte[] WithYcckMarker(byte[] jpeg) =>
        [.. jpeg.AsSpan(0, 2), 0xFF, 0xEE, 0x00, 0x0E, .. "Adobe"u8, 0, 100, 0, 0, 0, 0, 2, .. jpeg.AsSpan(2)];

    private static byte[] Asset(string name)
    {
        using var stream = typeof(CmykJpegFidelityTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No embedded asset " + name + ".");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
