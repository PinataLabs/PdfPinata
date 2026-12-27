using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// A JPEG of four components drawn from the samples a device answers as they are stored
/// (<see cref="PageDevice.DecodeComponents"/>): that its <c>/Decode</c>, its colour key and its
/// colour space apply to them as to any image's, that a device answering none is drawn from its
/// RGB as before, and that an image whose RGB is exact is drawn from it and not asked for them.
/// A render's <see cref="PageJpegInkDecoder"/> answers them before the device is asked.
/// </summary>
public class JpegComponentTests
{
    private const string DrawIm1 = "q 10 0 0 10 0 0 cm /Im1 Do Q";

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xD9];

    // The marker says the inks are stored inverted, and with no /Decode to invert them back the
    // device's RGB of it is the inverse of what the file means.
    private static readonly byte[] AdobeJpeg =
        [0xFF, 0xD8, 0xFF, 0xEE, 0x00, 0x0E, .. "Adobe"u8, 0, 100, 0, 0, 0, 0, 2, 0xFF, 0xD9];

    private static Func<ReadOnlyMemory<byte>, PageImage> NotAsked => _ => throw new InvalidOperationException("Not to be asked.");

    /// <summary>A device that answers <paramref name="samples"/> for any JPEG, and is not to be asked for RGB.</summary>
    private static RecordingDevice Answering(int width, params byte[] samples) => new()
    {
        Jpeg = NotAsked,
        JpegComponents = _ => PageImageComponents.FromFourComponents(width, 1, samples)
    };

    /// <summary>A page drawing a JPEG in <paramref name="space"/>, saved and read back and drawn onto <paramref name="device"/>.</summary>
    private static Drawn DrawnJpeg(RecordingDevice device, string space = "/DeviceCMYK",
        PageColorManagement colorManagement = null, Action<PdfDocument, PdfDictionary> also = null,
        string content = DrawIm1, byte[] jpeg = null, PageJpegInkDecoder inks = null,
        params (string Key, object Value)[] more)
    {
        var page = Drawn.SavedPageOf(content, (document, resources) =>
        {
            var image = Drawn.Stream(document, jpeg ?? AdobeJpeg,
            [
                ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"), ("/BitsPerComponent", "8"),
                ("/Filter", "/DCTDecode"), ("/ColorSpace", space), .. more
            ]);
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
            also?.Invoke(document, resources);
        });
        return new Drawn(PageRendering.Render(page, device, colorManagement: colorManagement, jpegInkDecoder: inks), device);
    }

    private static byte[] PixelsOf(Drawn drawn) => drawn.Device.Images.Single().Image.Data.ToArray();

    [Test]
    public void TheStoredSamplesAreDrawnAsInksAndTheDeviceIsAskedForNoRgb()
    {
        var drawn = DrawnJpeg(Answering(2, 255, 0, 0, 0, 0, 0, 0, 255));

        PixelsOf(drawn).Should().Equal(0, 255, 255, 255, 0, 0, 0, 255);
        drawn.Device.Images.Single().Image.Width.Should().Be(2, "the size is the JPEG's own, not the dictionary's");
        drawn.Problems.Should().BeEmpty();
    }

    // With no Adobe marker the inks are stored as they are, and the device's RGB is of those.
    [Test]
    public void AnInvertingDecodeIsAppliedToTheStoredSamples()
    {
        var drawn = DrawnJpeg(Answering(1, 0, 255, 255, 255), jpeg: Jpeg, more: ("/Decode", "[1 0 1 0 1 0 1 0]"));

        PixelsOf(drawn).Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AnyOtherDecodeIsAppliedToo()
    {
        var drawn = DrawnJpeg(Answering(1, 255, 255, 0, 0), more: ("/Decode", "[0 0.2 1 0 0 1 0 1]"));

        PixelsOf(drawn).Should().Equal(204, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    // The key is of the samples as they are stored, before /Decode, as it is for any image.
    [Test]
    public void AColourKeyMakesTheSamplesInItsRangesTransparent()
    {
        var drawn = DrawnJpeg(Answering(2, 200, 50, 100, 20, 255, 0, 0, 0),
            more: [("/Mask", "[190 210 40 60 90 110 10 30]"), ("/Decode", "[1 0 1 0 1 0 1 0]")]);

        PixelsOf(drawn).Skip(3).Where((_, index) => index % 4 == 0).Should().Equal(0, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void UnderColourManagementTheStoredSamplesGoThroughTheDefaultCmykProfile()
    {
        var management = new FakeColorManagement { DefaultCmyk = FakeProfile.Of(FakeProfile.Cmyk, 9) };

        var drawn = DrawnJpeg(Answering(1, 51, 0, 0, 102), colorManagement: management);

        // The fake's red is a colour's last component and its green the first.
        PixelsOf(drawn).Take(2).Should().Equal(102, 51);
        management.Runs.Should().Equal(1);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void TheStoredSamplesGoThroughAProfileOfFourComponentsTheImageNames()
    {
        var management = new FakeColorManagement();

        var drawn = DrawnJpeg(Answering(1, 51, 0, 0, 102), "/Cs1", management, (document, resources) =>
            Drawn.Add(document, resources, "/ColorSpace", "/Cs1", new PdfArray(document, new PdfName("/ICCBased"),
                FakeProfile.Stream(document, FakeProfile.Bytes(FakeProfile.Cmyk)).Reference)));

        PixelsOf(drawn).Take(2).Should().Equal(102, 51);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AJpegOfFourColorantsIsItsStoredTintsThroughTheTintTransform()
    {
        var drawn = DrawnJpeg(Answering(2, 255, 0, 0, 0, 0, 0, 0, 255), "/Cs1", also: (document, resources) =>
        {
            var space = new PdfArray(document, new PdfLiteral("/DeviceN [/A /B /C /D] /DeviceGray"));
            space.Elements.Add(Drawn.Stream(document, "{ 4 1 roll pop pop pop }", ("/FunctionType", "4"),
                ("/Domain", "[0 1 0 1 0 1 0 1]"), ("/Range", "[0 1]")).Reference);
            Drawn.Add(document, resources, "/ColorSpace", "/Cs1", space);
        });

        PixelsOf(drawn).Should().Equal(0, 0, 0, 255, 255, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void SamplesInMemoryThatIsNotAWholeArrayAreDrawnTheSame()
    {
        var padded = new byte[] { 9, 9, 255, 0, 0, 0 };
        var device = new RecordingDevice
        {
            Jpeg = NotAsked,
            JpegComponents = _ => PageImageComponents.FromFourComponents(1, 1, padded.AsMemory(2))
        };

        PixelsOf(DrawnJpeg(device)).Should().Equal(0, 255, 255, 255);
    }

    [Test]
    public void AnImageInASpaceOfThreeComponentsIsNotAskedForItsStoredSamples()
    {
        var device = new RecordingDevice
        {
            Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 1, 2, 3, 255 }),
            JpegComponents = _ => throw new InvalidOperationException("Not to be asked.")
        };

        var drawn = DrawnJpeg(device, "/DeviceRGB");

        PixelsOf(drawn).Should().Equal(1, 2, 3, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void ASoftMaskThatIsAJpegIsNotAskedForItsStoredSamples()
    {
        var asked = 0;
        var device = new RecordingDevice
        {
            Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 128, 128, 128, 255 }),
            JpegComponents = _ =>
            {
                asked++;
                return PageImageComponents.FromFourComponents(1, 1, new byte[] { 255, 0, 0, 0 });
            }
        };

        var page = Drawn.SavedPageOf(DrawIm1, (document, resources) =>
        {
            var mask = Drawn.Stream(document, Jpeg, ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"),
                ("/BitsPerComponent", "8"), ("/Filter", "/DCTDecode"), ("/ColorSpace", "/DeviceGray"));
            var image = Drawn.Stream(document, AdobeJpeg, ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"),
                ("/BitsPerComponent", "8"), ("/Filter", "/DCTDecode"), ("/ColorSpace", "/DeviceCMYK"), ("/SMask", mask));
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
        });
        var result = PageRendering.Render(page, device);

        device.Images.Single().Image.Data.ToArray().Should().Equal(0, 255, 255, 128);
        asked.Should().Be(1, "the image is asked and its mask is not");
        result.Diagnostics.Should().BeEmpty();
    }

    // A device written before DecodeComponents overrides DecodeImage alone, and is drawn and
    // reported as it always was.
    [Test]
    public void ADeviceThatAnswersNoStoredSamplesIsDrawnFromItsRgb()
    {
        var device = new RgbOnlyDevice();
        var page = Drawn.SavedPageOf(DrawIm1, (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Im1", Drawn.Stream(document, Jpeg,
                ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"), ("/BitsPerComponent", "8"),
                ("/Filter", "/DCTDecode"), ("/ColorSpace", "/DeviceCMYK"), ("/Decode", "[0 0.5 0 1 0 1 0 1]"))));

        var result = PageRendering.Render(page, device);

        device.Drawn.Data.ToArray().Should().Equal(10, 20, 30, 255);
        result.Diagnostics.Select(d => d.Problem).Should().Equal(PageRenderProblem.UnsupportedFeature);
        result.Diagnostics.Single().Message.Should().Contain("/Decode");
    }

    [Test]
    public void ADeviceThatThrowsOverTheStoredSamplesIsReportedAndDrawnFromItsRgb()
    {
        var device = new RecordingDevice
        {
            Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }),
            JpegComponents = _ => throw new InvalidOperationException("No samples.")
        };

        var drawn = DrawnJpeg(device);

        PixelsOf(drawn).Should().Equal(10, 20, 30, 255);
        drawn.Result.Diagnostics.Select(d => d.Message).Should().Contain(message => message.Contains("No samples."))
            .And.Contain(message => message.Contains("Adobe marker"), "the RGB drawn in its place is reported as ever");
    }

    // The size is the JPEG's own and need not be the size the dictionary was checked by, so it is
    // checked again. The memory claims its length and holds nothing: it must not be read.
    [Test]
    public void StoredSamplesPastTheMostDrawnAreReportedAndNotDrawn()
    {
        const int Width = (1 << 14) + 1, Height = 1 << 14;
        var device = new RecordingDevice
        {
            Jpeg = NotAsked,
            JpegComponents = _ => PageImageComponents.FromFourComponents(Width, Height, new Unbacked().Claim(Width * Height * 4))
        };

        var drawn = DrawnJpeg(device);

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("LimitReached /Im1");
    }

    // A cell is recorded onto a device of the core's own, which has to pass the question on.
    [Test]
    public void AJpegInATilingCellIsAskedOfTheDeviceThePageIsDrawnOn()
    {
        var drawn = DrawnJpeg(Answering(1, 255, 0, 0, 0), content: "/Pattern cs /T0 scn 0 0 30 30 re f", also: (document, resources) =>
            Drawn.Add(document, resources, "/Pattern", "/T0",
                TilingPatternTests.Tiling(document, "q 8 0 0 8 0 0 cm /Im1 Do Q")));

        var cell = new RecordingDevice();
        drawn.Device.Fills.Single().ShaderAs<PageTiling>().Cell.Replay(cell, XMatrix.Identity).Should().BeTrue();
        cell.Images.Single().Image.Data.ToArray().Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    // The two files a device's RGB is exact for: Photoshop's, inverted and turned back by the
    // /Decode, and one that stores its inks as they are. Decoding the samples costs more.
    [Test]
    [Arguments(true, "[1 0 1 0 1 0 1 0]")]
    [Arguments(false, null)]
    [Arguments(false, "[0 1 0 1 0 1 0 1]")]
    public void AJpegWhoseRgbIsExactIsDrawnFromItAndNotAskedForItsStoredSamples(bool hasAdobeMarker, string decode)
    {
        var device = new RecordingDevice
        {
            Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }),
            JpegComponents = _ => throw new InvalidOperationException("Not to be asked.")
        };

        var drawn = decode == null
            ? DrawnJpeg(device, jpeg: hasAdobeMarker ? AdobeJpeg : Jpeg)
            : DrawnJpeg(device, jpeg: hasAdobeMarker ? AdobeJpeg : Jpeg, more: ("/Decode", decode));

        PixelsOf(drawn).Should().Equal(10, 20, 30, 255);
        drawn.Result.Diagnostics.Should().BeEmpty();
    }

    // With no colour management an ICCBased space of four components is drawn as DeviceCMYK.
    [Test]
    public void AProfileThatIsNotAppliedLeavesTheRgbExact()
    {
        var device = new RecordingDevice
        {
            Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }),
            JpegComponents = _ => throw new InvalidOperationException("Not to be asked.")
        };

        var drawn = DrawnJpeg(device, "/Cs1", also: (document, resources) =>
            Drawn.Add(document, resources, "/ColorSpace", "/Cs1", new PdfArray(document, new PdfName("/ICCBased"),
                FakeProfile.Stream(document, FakeProfile.Bytes(FakeProfile.Cmyk)).Reference)), jpeg: Jpeg);

        PixelsOf(drawn).Should().Equal(10, 20, 30, 255);
        drawn.Result.Diagnostics.Should().BeEmpty();
    }

    // libjpeg-turbo takes an Adobe marker of fewer than 12 bytes of data for none, and so does a
    // device built on it, so the inverting /Decode is said of inks stored as they are.
    [Test]
    public void AnAdobeMarkerTooShortToNameATransformIsNoMarker()
    {
        byte[] shortMarker = [0xFF, 0xD8, 0xFF, 0xEE, 0x00, 0x07, .. "Adobe"u8, 0xFF, 0xD9];

        var drawn = DrawnJpeg(Answering(1, 0, 255, 255, 255), jpeg: shortMarker, more: ("/Decode", "[1 0 1 0 1 0 1 0]"));

        PixelsOf(drawn).Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void TheSamplesOfTheRendersInkDecoderAreDrawnAndTheDeviceIsNotAsked()
    {
        var asked = new List<(byte[] Data, long MaximumSamples)>();
        var decoder = new FakeInkDecoder((data, maximumSamples) =>
        {
            asked.Add((data.ToArray(), maximumSamples));
            return PageImageComponents.FromFourComponents(2, 1, new byte[] { 255, 0, 0, 0, 0, 0, 0, 255 });
        });
        var device = new RecordingDevice
        {
            Jpeg = NotAsked,
            JpegComponents = _ => throw new InvalidOperationException("Not to be asked.")
        };

        var drawn = DrawnJpeg(device, inks: decoder);

        PixelsOf(drawn).Should().Equal(0, 255, 255, 255, 0, 0, 0, 255);
        var (data, maximum) = asked.Should().ContainSingle().Subject;
        data.Should().Equal(AdobeJpeg);
        maximum.Should().Be(1L << 28);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AnInkDecoderThatDeclinesLeavesTheSamplesToTheDevice()
    {
        var drawn = DrawnJpeg(Answering(1, 255, 0, 0, 0), inks: new FakeInkDecoder((_, _) => null));

        PixelsOf(drawn).Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AnInkDecoderThatThrowsIsReportedAndTheSamplesAreTheDevices()
    {
        var drawn = DrawnJpeg(Answering(1, 255, 0, 0, 0),
            inks: new FakeInkDecoder((_, _) => throw new InvalidOperationException("No inks.")));

        PixelsOf(drawn).Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("No inks.");
    }

    [Test]
    public void AnInkDecoderIsNotAskedForAJpegWhoseRgbIsExact()
    {
        var asked = 0;
        var device = new RecordingDevice { Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 }) };

        var drawn = DrawnJpeg(device, jpeg: Jpeg, inks: new FakeInkDecoder((_, _) =>
        {
            asked++;
            return null;
        }));

        PixelsOf(drawn).Should().Equal(10, 20, 30, 255);
        asked.Should().Be(0);
    }

    [Test]
    public void AnInkDecodersSamplesPastTheMostDrawnAreReportedAndNotDrawn()
    {
        const int Width = (1 << 14) + 1, Height = 1 << 14;
        var device = new RecordingDevice { Jpeg = NotAsked };

        var drawn = DrawnJpeg(device, inks: new FakeInkDecoder((_, _) =>
            PageImageComponents.FromFourComponents(Width, Height, new Unbacked().Claim(Width * Height * 4))));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("LimitReached /Im1");
    }

    [Test]
    public void AJpegInATilingCellIsAskedOfTheRendersInkDecoder()
    {
        var decoder = new FakeInkDecoder((_, _) => PageImageComponents.FromFourComponents(1, 1, new byte[] { 255, 0, 0, 0 }));

        var drawn = DrawnJpeg(new RecordingDevice { Jpeg = NotAsked }, inks: decoder,
            content: "/Pattern cs /T0 scn 0 0 30 30 re f", also: (document, resources) =>
                Drawn.Add(document, resources, "/Pattern", "/T0",
                    TilingPatternTests.Tiling(document, "q 8 0 0 8 0 0 cm /Im1 Do Q")));

        var cell = new RecordingDevice();
        drawn.Device.Fills.Single().ShaderAs<PageTiling>().Cell.Replay(cell, XMatrix.Identity).Should().BeTrue();
        cell.Images.Single().Image.Data.ToArray().Should().Equal(0, 255, 255, 255);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void StoredSamplesSayWhatTheyAreMadeOf()
    {
        var data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

        var samples = PageImageComponents.FromFourComponents(1, 2, data);

        samples.Width.Should().Be(1);
        samples.Height.Should().Be(2);
        samples.ComponentCount.Should().Be(4);
        samples.Data.ToArray().Should().Equal(data);
    }

    [Test]
    public void StoredSamplesOfNoSizeOrOfTheWrongLengthAreRefused()
    {
        ((Action)(() => PageImageComponents.FromFourComponents(0, 1, new byte[4]))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => PageImageComponents.FromFourComponents(1, 0, new byte[4]))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => PageImageComponents.FromFourComponents(1, 1, new byte[3]))).Should().Throw<ArgumentException>()
            .WithMessage("*takes 4 bytes, and 3 were given*");
    }

    /// <summary>A device as one was written before <see cref="PageDevice.DecodeComponents"/>: it does not override it.</summary>
    private sealed class RgbOnlyDevice : PageDevice
    {
        internal PageImage Drawn { get; private set; }

        public override void Save()
        {
        }

        public override void Restore()
        {
        }

        public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
        {
        }

        public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint)
        {
        }

        public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
        {
        }

        public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint) => Drawn = image;

        public override PageImage DecodeImage(PageImageCodec codec, ReadOnlyMemory<byte> data) =>
            PageImage.FromRgba32(1, 1, new byte[] { 10, 20, 30, 255 });
    }

    private sealed class FakeInkDecoder(Func<ReadOnlyMemory<byte>, long, PageImageComponents> decode) : PageJpegInkDecoder
    {
        public override PageImageComponents Decode(ReadOnlyMemory<byte> data, long maximumSamples) => decode(data, maximumSamples);
    }

    /// <summary>Memory of a length it has no bytes for.</summary>
    private sealed class Unbacked : MemoryManager<byte>
    {
        internal Memory<byte> Claim(int length) => CreateMemory(length);

        public override Span<byte> GetSpan() => throw new InvalidOperationException("Not to be read.");

        public override MemoryHandle Pin(int elementIndex = 0) => throw new InvalidOperationException("Not to be read.");

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}
