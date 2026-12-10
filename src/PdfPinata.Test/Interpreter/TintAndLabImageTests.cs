using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Images and shadings in Separation, DeviceN and Lab spaces: the samples that reach the device
/// and the stops of the gradient it is handed.
/// </summary>
public class TintAndLabImageTests
{
    private const string WhiteToRed = "/Separation /Spot /DeviceRGB << /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [1 0 0] /N 1 >>";
    private const string None = "/Separation /None /DeviceRGB << /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [1 0 0] /N 1 >>";

    private const string DrawIm1 = "q 10 0 0 10 0 0 cm /Im1 Do Q";

    /// <summary>
    /// A page drawing an image of one row in <paramref name="spaceEntries"/>, which the resources also
    /// name <c>/Cs1</c>, saved and read back and drawn onto <paramref name="device"/>.
    /// </summary>
    private static Drawn DrawnImage(byte[] samples, int width, string spaceEntries,
        (string Program, string Domain, string Range)? calculator = null, RecordingDevice device = null,
        string content = DrawIm1, string profileAlternate = null, params (string Key, object Value)[] more)
    {
        device ??= new RecordingDevice();
        var page = Saved.Reopened(Drawn.PageOf(content, (document, resources) =>
        {
            var array = new PdfArray(document, new PdfLiteral(spaceEntries));
            if (calculator is var (program, domain, range))
            {
                array.Elements.Add(Drawn.Stream(document, program, ("/FunctionType", "4"), ("/Domain", domain),
                    ("/Range", range)).Reference);
            }

            if (profileAlternate != null)
                array.Elements.Add(Drawn.Stream(document, "", ("/N", "3"), ("/Alternate", profileAlternate)).Reference);

            Drawn.Add(document, resources, "/ColorSpace", "/Cs1", array);
            var image = Drawn.Stream(document, samples,
            [
                ("/Subtype", "/Image"), ("/Width", width.ToString()), ("/Height", "1"), ("/BitsPerComponent", "8"), .. more
            ]);
            image.Elements["/ColorSpace"] = array.Reference;
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
        }).Owner).Pages[0];
        return new Drawn(PageRendering.Render(page, device), device);
    }

    private static byte[] Samples(Drawn drawn) => drawn.Device.Images.Single().Image.Data.ToArray();

    [Test]
    public void ASeparationImageIsItsTintsThroughTheTintTransform()
    {
        var drawn = DrawnImage([0, 51, 255], 3, WhiteToRed);

        Samples(drawn).Should().Equal(255, 255, 255, 255, 255, 204, 204, 255, 255, 0, 0, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ASeparationImagesDecodeIsAppliedBeforeTheTintTransform()
    {
        var drawn = DrawnImage([0, 255], 2, WhiteToRed, more: ("/Decode", "[1 0]"));

        Samples(drawn).Should().Equal(255, 0, 0, 255, 255, 255, 255, 255);
    }

    [Test]
    public void AnIndexedImageOverASeparationLooksUpTints()
    {
        var drawn = DrawnImage([1, 0], 2, "/Indexed [" + WhiteToRed + "] 1 <00ff>");

        Samples(drawn).Should().Equal(255, 0, 0, 255, 255, 255, 255, 255);
    }

    [Test]
    public void ADeviceNImageMapsEachSamplesTintsTogether()
    {
        var drawn = DrawnImage([255, 0, 0, 255], 2, "/DeviceN [/A /B] /DeviceRGB",
            ("{ 1 exch sub exch 0 }", "[0 1 0 1]", "[0 1 0 1 0 1]"));

        Samples(drawn).Should().Equal(255, 255, 0, 255, 0, 0, 0, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test, Timeout(60_000)]
    public async Task AColourAnImageRepeatsCostsTheRenderOneTintTransform()
    {
        const int Pixels = (int)(TintTransformColorSpaceTests.RenderWork / TintTransformColorSpaceTests.StepsPerColour) + 1_600;
        var program = new StringBuilder("{");
        for (var step = 0; step < TintTransformColorSpaceTests.StepsPerColour / 2; step++)
            program.Append(" dup pop");
        program.Append(" 1 exch sub exch 0 }");
        var samples = Enumerable.Repeat(new byte[] { 255, 0 }, Pixels).SelectMany(sample => sample).ToArray();

        var drawn = await Interruptibly.Run(() => DrawnImage(samples, Pixels, "/DeviceN [/A /B] /DeviceRGB",
            (program.ToString(), "[0 1 0 1]", "[0 1 0 1 0 1]")));

        Samples(drawn).Chunk(4).Should().AllSatisfy(pixel => pixel.Should().Equal(255, 255, 0, 255));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test, Timeout(60_000)]
    public async Task AColourDrawnInBlackPastWhatTheRenderSpendsIsNotKeptButReportedForEachSample()
    {
        const int Pixels = 50;
        var spend = new StringBuilder("/Cs1 cs");
        for (var colour = 0; colour < TintTransformColorSpaceTests.RenderWork / 10_000 + 600; colour++)
            spend.Append(" 0.5 0.5 sc");
        var calculator = (ShadingLimitTests.LongProgram(1 << 16), "[0 1 0 1]", "[0 1 0 1 0 1]");
        var samples = Enumerable.Repeat(new byte[] { 255, 0 }, Pixels).SelectMany(sample => sample).ToArray();

        var spent = await Interruptibly.Run(() => DrawnImage(samples, Pixels, "/DeviceN [/A /B] /DeviceRGB",
            calculator, content: spend.ToString()));
        var drawn = await Interruptibly.Run(() => DrawnImage(samples, Pixels, "/DeviceN [/A /B] /DeviceRGB",
            calculator, content: spend + " " + DrawIm1));

        Samples(drawn).Chunk(4).Should().AllSatisfy(pixel => pixel.Should().Equal(0, 0, 0, 255));
        drawn.Result.Diagnostics.Single().Occurrences
            .Should().Be(spent.Result.Diagnostics.Single().Occurrences + Pixels);
    }

    // About twenty evaluations of the tint transform are left when the image is drawn: enough for
    // the one tint its samples use, and not for every tint eight bits could hold.
    [Test, Timeout(60_000)]
    public async Task AnImageOfOneColorantSpendsTheRenderOnlyTheTintsItUses()
    {
        var program = new StringBuilder("{");
        for (var step = 0; step < TintTransformColorSpaceTests.StepsPerColour / 2; step++)
            program.Append(" dup pop");
        program.Append(" dup 1 exch sub 0 }");
        var spend = new StringBuilder("/Cs1 cs");
        for (var colour = 0; colour < TintTransformColorSpaceTests.RenderWork / TintTransformColorSpaceTests.StepsPerColour - 20; colour++)
            spend.Append(" 0.5 sc");

        var drawn = await Interruptibly.Run(() => DrawnImage([255, 255, 255], 3, "/Separation /Spot /DeviceRGB",
            (program.ToString(), "[0 1]", "[0 1 0 1 0 1]"), content: spend + " " + DrawIm1));

        Samples(drawn).Chunk(4).Should().AllSatisfy(pixel => pixel.Should().Equal(255, 0, 0, 255));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    // Ghostscript reads a Lab image's a* and b* as ICC's 8-bit Lab, -128 to 127, whatever the
    // /Range; ISO 32000-1 8.9.5.2 spreads the samples over the /Range. The first image is of the
    // range where the two agree, and the second is held to the narrow range it names.
    [Test]
    [Arguments("[-128 127 -128 127]", new byte[] { 0x80, 0xCC, 0x66 }, 218, 25, 166)]
    [Arguments("[-20 20 -20 20]", new byte[] { 0x80, 0xFF, 0x00 }, 141, 108, 154)]
    public void ALabImagesSamplesAreSpreadOverItsRange(string range, byte[] sample, int red, int green, int blue)
    {
        var drawn = DrawnImage(sample, 1, "/Lab << /WhitePoint [0.9505 1 1.089] /Range " + range + " >>");

        var rgba = Samples(drawn);
        new[] { rgba[0], rgba[1], rgba[2] }.Zip(new[] { red, green, blue }, (actual, wanted) => Math.Abs(actual - wanted))
            .Should().AllSatisfy(difference => difference.Should().BeLessThanOrEqualTo(1));
    }

    // The profile is not applied, so an ICCBased space with a Lab alternate is drawn as that Lab
    // space is, its samples spread over the same /Range, whether the device decodes them or not.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ALabImageInAnIccBasedSpaceIsDrawnAsItsLabAlternate(bool isJpeg)
    {
        const string Lab = "/Lab << /WhitePoint [0.9505 1 1.089] /Range [-128 127 -128 127] >>";
        byte[] sample = [0x80, 0xCC, 0x66];
        var data = isJpeg ? new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 } : sample;
        (string, object)[] filter = isJpeg ? [("/Filter", "/DCTDecode")] : [];
        RecordingDevice Device() => new() { Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 0x80, 0xCC, 0x66, 255 }) };

        var lab = DrawnImage(data, 1, Lab, device: Device(), more: filter);
        var wrapped = DrawnImage(data, 1, "/ICCBased", device: Device(), profileAlternate: "[" + Lab + "]", more: filter);

        Samples(wrapped).Should().Equal(Samples(lab));
        Samples(wrapped).Should().NotEqual(sample.Append((byte)255));
        wrapped.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnImageInTheColorantNoneIsNotDrawnAndNotReported()
    {
        var drawn = DrawnImage([0, 255], 2, None);

        drawn.Device.Images.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AStencilMaskFilledInTheColorantNoneIsNotDrawn()
    {
        var drawn = DrawnImage([0], 1, None, content: "/Cs1 cs 1 sc " + DrawIm1, more: [("/ImageMask", "true"), ("/BitsPerComponent", "1")]);

        drawn.Device.Images.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AJpegInASeparationIsTheDevicesGreyThroughTheTintTransform()
    {
        var device = new RecordingDevice { Jpeg = _ => PageImage.FromRgba32(2, 1, new byte[] { 0, 0, 0, 255, 255, 255, 255, 255 }) };

        var drawn = DrawnImage([0xFF, 0xD8, 0xFF, 0xD9], 2, WhiteToRed, device: device, more: ("/Filter", "/DCTDecode"));

        Samples(drawn).Should().Equal(255, 255, 255, 255, 255, 0, 0, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AJpegOfFourColorantsIsReportedAndNotDrawn()
    {
        var device = new RecordingDevice { Jpeg = _ => throw new InvalidOperationException("Not to be asked.") };

        var drawn = DrawnImage([0xFF, 0xD8, 0xFF, 0xD9], 1, "/DeviceN [/A /B /C /D] /DeviceGray",
            ("{ pop pop pop }", "[0 1 0 1 0 1 0 1]", "[0 1]"), device, more: ("/Filter", "/DCTDecode"));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Contain("UnsupportedImage /Im1");
    }

    [Test]
    public void AShadingInASeparationSpaceIsItsTintsThroughTheTintTransform()
    {
        var drawn = Drawn.Saved("/Sh0 sh", (document, resources) =>
            Drawn.Add(document, resources, "/Shading", "/Sh0", Drawn.Object(document, ("/ShadingType", "2"),
                ("/ColorSpace", "[" + WhiteToRed + "]"), ("/Coords", "[0 0 100 0]"),
                ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>"))));

        drawn.Device.Fills.Single().Stops.Should().Equal("0 rgb(1,1,1)", "1 rgb(1,0,0)");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AShadingInTheColorantNoneIsNotDrawnAndNotReported()
    {
        var drawn = Drawn.Saved("/Sh0 sh", (document, resources) =>
            Drawn.Add(document, resources, "/Shading", "/Sh0", Drawn.Object(document, ("/ShadingType", "2"),
                ("/ColorSpace", "[" + None + "]"), ("/Coords", "[0 0 100 0]"),
                ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>"))));

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }
}
