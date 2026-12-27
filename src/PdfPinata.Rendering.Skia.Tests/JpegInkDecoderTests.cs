using System;
using System.IO;
using AwesomeAssertions;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PinataLabs.ImagePastel.Memory;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// The inks <see cref="JpegInkDecoder"/> answers for a CMYK JPEG, against the samples
/// Ghostscript's <c>/DCTDecode</c> filter put out for the same file.
/// </summary>
public class JpegInkDecoderTests
{
    private const long Samples = 16 * 16;

    [Test]
    [Arguments("cmyk-inks-adobe")]
    [Arguments("cmyk-inks-nomarker")]
    [Arguments("cmyk-fourtables-nomarker")]
    [Arguments("cmyk-fourtables-progressive-nomarker")]
    public void TheInksOfAFileThatStoresThemAsTheyAreAreExact(string name)
    {
        var inks = JpegInkDecoder.Default.Decode(Asset(name + ".jpg"), Samples);

        inks.Width.Should().Be(16);
        inks.Height.Should().Be(16);
        inks.ComponentCount.Should().Be(4);
        inks.Data.ToArray().Should().Equal(Asset(name + ".cmyk"));
    }

    // The transform out of YCCK rounds differently here and there.
    [Test]
    [Arguments("cmyk-inks-ycck")]
    [Arguments("cmyk-inverted-ycck")]
    [Arguments("cmyk-fourtables-ycck")]
    [Arguments("cmyk-fourtables-progressive-ycck")]
    public void TheInksOfAYcckFileAreWithinALevel(string name)
    {
        var inks = JpegInkDecoder.Default.Decode(Asset(name + ".jpg"), Samples);

        FurthestApart(inks.Data.Span, Asset(name + ".cmyk")).Should().BeLessThanOrEqualTo(1);
    }

    // Measured 3 from what the device reads, which libjpeg-turbo smooths. Repeating the samples
    // of a subsampled component in place of interpolating them measured 15.
    [Test]
    public void ASubsampledFileIsSmoothedAsTheDeviceSmoothsIt()
    {
        var jpeg = Asset("cmyk-inks-subsampled-ycck.jpg");
        using var bitmap = new SKBitmap(1, 1);
        using var canvas = new SKCanvas(bitmap);
        using var device = new SkiaPageDevice(canvas);

        var inks = JpegInkDecoder.Default.Decode(jpeg, Samples);

        FurthestApart(inks.Data.Span, device.DecodeComponents(PageImageCodec.Jpeg, jpeg).Data.Span)
            .Should().BeLessThanOrEqualTo(4);
    }

    [Test]
    public void AJpegOfThreeComponentsIsDeclined()
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(new SKColor(200, 30, 60));
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);

        JpegInkDecoder.Default.Decode(jpeg.ToArray(), Samples).Should().BeNull();
    }

    [Test]
    public void AJpegOfMoreSamplesThanAskedForIsNotDecoded()
    {
        var jpeg = Asset("cmyk-inks-adobe.jpg");

        ((Action)(() => JpegInkDecoder.Default.Decode(jpeg, Samples - 1))).Should().Throw<InvalidMemoryOperationException>();
    }

    private static int FurthestApart(ReadOnlySpan<byte> samples, ReadOnlySpan<byte> expected)
    {
        samples.Length.Should().Be(expected.Length);
        var furthest = 0;
        for (var at = 0; at < expected.Length; at++)
            furthest = Math.Max(furthest, Math.Abs(samples[at] - expected[at]));
        return furthest;
    }

    private static byte[] Asset(string name)
    {
        using var stream = typeof(JpegInkDecoderTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No embedded asset " + name + ".");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
