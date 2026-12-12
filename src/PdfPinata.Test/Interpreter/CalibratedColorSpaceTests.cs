using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// CalGray and CalRGB colour as the sRGB that reaches the device. The expected bytes are what
/// Ghostscript 10.08 draws for each colour with no output intent.
/// </summary>
public class CalibratedColorSpaceTests
{
    private const string Fill = " 0 0 5 5 re f";

    private const string SrgbLike =
        "/WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505]";

    private const string D50Srgb =
        "/WhitePoint [0.9642 1 0.8249] /Gamma [1.8 1.8 1.8] /Matrix [0.4360747 0.2225045 0.0139322 0.3850649 0.7168786 0.0971045 0.1430804 0.0606169 0.7141733]";

    private static Drawn Page(string content, string space) =>
        Drawn.Saved(content, (document, resources) => Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", space));

    private static void ShouldBe(PagePaint paint, int red, int green, int blue, double tolerance)
    {
        (paint.Red * 255).Should().BeApproximately(red, tolerance);
        (paint.Green * 255).Should().BeApproximately(green, tolerance);
        (paint.Blue * 255).Should().BeApproximately(blue, tolerance);
    }

    [Test]
    [Arguments("1 1 1", 255, 255, 255)]
    [Arguments("0.5 0.5 0.5", 128, 129, 128)]
    [Arguments("1 0 0", 255, 0, 0)]
    [Arguments("0 0 1", 0, 0, 255)]
    [Arguments("0.2 0.6 0.8", 46, 154, 206)]
    [Arguments("0 0 0", 0, 0, 0)]
    public void ACalRgbColourWithSrgbPrimariesIsTheSrgbGhostscriptDraws(string colour, int red, int green, int blue)
    {
        var drawn = Page("/Cs1 cs " + colour + " sc" + Fill, "[/CalRGB << " + SrgbLike + " >>]");

        ShouldBe(drawn.Device.Fills.Single().Paint, red, green, blue, 2);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    [Arguments("1 1 1", 255, 255, 255)]
    [Arguments("0.5 0.5 0.5", 146, 146, 146)]
    [Arguments("1 0 0", 255, 0, 0)]
    [Arguments("0.2 0.6 0.8", 66, 170, 214)]
    [Arguments("0.8 0.3 0.4", 214, 95, 121)]
    public void ACalRgbColourUnderD50IsTheSrgbGhostscriptDraws(string colour, int red, int green, int blue)
    {
        var drawn = Page("/Cs1 cs " + colour + " sc" + Fill, "[/CalRGB << " + D50Srgb + " >>]");

        ShouldBe(drawn.Device.Fills.Single().Paint, red, green, blue, 1);
    }

    [Test]
    public void ACalRgbGammaOfOneAndNoMatrixIsTheDefaultGammaAndTheIdentity()
    {
        var linear = Page("/Cs1 cs 0.5 0.5 0.5 sc" + Fill,
            "[/CalRGB << /WhitePoint [0.9505 1 1.089] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505] >>]");

        ShouldBe(linear.Device.Fills.Single().Paint, 187, 188, 187, 1);
    }

    [Test]
    [Arguments("0", 0, 0, 0)]
    [Arguments("0.25", 61, 62, 61)]
    [Arguments("0.5", 128, 129, 128)]
    [Arguments("1", 255, 255, 255)]
    public void ACalGrayColourIsTheGreyGhostscriptDraws(string colour, int red, int green, int blue)
    {
        var drawn = Page("/Cs1 cs " + colour + " sc" + Fill, "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]");

        ShouldBe(drawn.Device.Fills.Single().Paint, red, green, blue, 1);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    [Arguments("0.25", 137)]
    [Arguments("0.5", 188)]
    public void ACalGrayOfGammaOneIsItsLuminanceThroughSrgbsCurve(string colour, int grey)
    {
        var drawn = Page("/Cs1 cs " + colour + " sc" + Fill, "[/CalGray << /WhitePoint [0.9642 1 0.8249] >>]");

        ShouldBe(drawn.Device.Fills.Single().Paint, grey, grey, grey, 1);
    }

    [Test]
    public void TheBlackPointIsNotApplied()
    {
        var withBlackPoint = Page("/Cs1 cs 0.25 sc" + Fill, "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 /BlackPoint [0.05 0.05 0.05] >>]");
        var without = Page("/Cs1 cs 0.25 sc" + Fill, "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]");

        withBlackPoint.Device.Fills.Single().Paint.Should().Be(without.Device.Fills.Single().Paint);
    }

    [Test]
    public void SelectingACalibratedSpaceSetsBlack()
    {
        var gray = Page("/Cs1 cs" + Fill, "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]");
        var rgb = Page("/Cs1 cs" + Fill, "[/CalRGB << " + SrgbLike + " >>]");

        gray.Device.Fills.Single().Paint.Should().Be(new PagePaint(0, 0, 0));
        rgb.Device.Fills.Single().Paint.Should().Be(new PagePaint(0, 0, 0));
    }

    [Test]
    public void AnIndexedTableOverACalibratedSpaceIsDrawnCalibrated()
    {
        var drawn = Page("/Cs1 cs 0 sc" + Fill, "[/Indexed [/CalRGB << " + SrgbLike + " >>] 0 <3399cc>]");

        ShouldBe(drawn.Device.Fills.Single().Paint, 46, 154, 206, 2);
    }

    [Test]
    [Arguments("[/CalRGB]", "/CalRGB")]
    [Arguments("[/CalRGB << /Gamma [2.2 2.2 2.2] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0.9505 1 1.089 1] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0.9505 0.5 1.089] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0 1 1.089] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0.9505 1 -1] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 0 2.2] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0.0001 1 5] >>]", "/CalRGB")]
    [Arguments("[/CalRGB << /WhitePoint [0.9505 1 1.089] /Matrix [1 0 0 0 1 0 0 0] >>]", "/CalRGB")]
    [Arguments("[/CalGray << /Gamma 2.2 >>]", "/CalGray")]
    [Arguments("[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 0 >>]", "/CalGray")]
    public void ADictionaryThatCannotBeReadIsReportedAndTheSpaceIsTheDeviceSpace(string space, string family)
    {
        var colour = family == "/CalGray" ? "0.25" : "0.1 0.2 0.3";
        var drawn = Page("/Cs1 cs " + colour + " sc" + Fill, space);

        var expected = family == "/CalGray" ? new PagePaint(0.25, 0.25, 0.25) : new PagePaint(0.1, 0.2, 0.3);
        drawn.Device.Fills.Single().Paint.Should().Be(expected);
        drawn.Problems.Should().Equal("InvalidValue " + family);
    }

    [Test]
    public void ACalRgbGammaOfOneNumberIsTheSameForEachComponent()
    {
        var number = Page("/Cs1 cs 0.2 0.6 0.8 sc" + Fill, "[/CalRGB << " + SrgbLike.Replace("[2.2 2.2 2.2]", "2.2") + " >>]");
        var array = Page("/Cs1 cs 0.2 0.6 0.8 sc" + Fill, "[/CalRGB << " + SrgbLike + " >>]");

        number.Device.Fills.Single().Paint.Should().Be(array.Device.Fills.Single().Paint);
        number.Problems.Should().BeEmpty();
    }

    // A space asked for many colours is answered from tables, which are within a level of the
    // powers a flat fill is worked out by.
    [Test]
    public void ACalRgbImageOfManyPixelsIsTheColourAFlatFillIs()
    {
        const int Pixels = 5000;
        var samples = Enumerable.Repeat(new byte[] { 51, 153, 204 }, Pixels).SelectMany(sample => sample).ToArray();

        var rgba = Image(samples, Pixels, "[/CalRGB << " + SrgbLike + " >>]").Device.Images.Single().Image.Data.ToArray();

        var fill = Page("/Cs1 cs 0.2 0.6 0.8 sc" + Fill, "[/CalRGB << " + SrgbLike + " >>]").Device.Fills.Single().Paint;
        foreach (var pixel in new[] { 0, Pixels - 1 })
        {
            ((double)rgba[pixel * 4]).Should().BeApproximately(fill.Red * 255, 1);
            ((double)rgba[pixel * 4 + 1]).Should().BeApproximately(fill.Green * 255, 1);
            ((double)rgba[pixel * 4 + 2]).Should().BeApproximately(fill.Blue * 255, 1);
        }
    }

    // A gamma below 1 is steep near zero, where a table would draw the same colour differently.
    [Test]
    public void ASpaceOfGammaBelowOneDrawsAColourTheSameAfterManyColours()
    {
        var content = "/Cs1 cs" + string.Concat(Enumerable.Repeat(" 0.00005 sc 0 0 5 5 re f", 2200));

        var drawn = Page(content, "[/CalGray << /WhitePoint [0.9642 1 0.8249] /Gamma 0.5 >>]");

        drawn.Device.Fills.Last().Paint.Should().Be(drawn.Device.Fills.First().Paint);
    }

    private static Drawn Image(byte[] samples, int width, string space)
    {
        var device = new RecordingDevice();
        var page = Saved.Reopened(Drawn.PageOf("q 10 0 0 10 0 0 cm /Im1 Do Q", (document, resources) =>
        {
            var image = Drawn.Stream(document, samples,
            [
                ("/Subtype", "/Image"), ("/Width", width.ToString()), ("/Height", "1"), ("/BitsPerComponent", "8")
            ]);
            image.Elements["/ColorSpace"] = new PdfLiteral(space);
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
        }).Owner).Pages[0];
        return new Drawn(PageRendering.Render(page, device), device);
    }

    [Test]
    public void ACalGrayImagesSamplesAreCalibrated()
    {
        var rgba = Image([0, 128, 255], 3, "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]")
            .Device.Images.Single().Image.Data.ToArray();

        rgba.Should().HaveCount(12);
        rgba[0].Should().Be(0);
        rgba[4].Should().BeInRange(127, 129);
        rgba[8].Should().Be(255);
    }

    [Test]
    public void ACalRgbImagesSamplesAreCalibrated()
    {
        var drawn = Image([51, 153, 204], 1, "[/CalRGB << " + SrgbLike + " >>]");
        var rgba = drawn.Device.Images.Single().Image.Data.ToArray();

        new[] { rgba[0], rgba[1], rgba[2] }.Zip(new[] { 46, 154, 206 }, (actual, wanted) => Math.Abs(actual - wanted))
            .Should().AllSatisfy(difference => difference.Should().BeLessThanOrEqualTo(2));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AJpegInACalRgbSpaceIsCalibratedFromWhatTheDeviceDecodes()
    {
        var device = new RecordingDevice { Jpeg = _ => PageImage.FromRgba32(1, 1, new byte[] { 51, 153, 204, 255 }) };
        var page = Saved.Reopened(Drawn.PageOf("q 10 0 0 10 0 0 cm /Im1 Do Q", (document, resources) =>
        {
            var image = Drawn.Stream(document, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 },
            [
                ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"), ("/BitsPerComponent", "8"), ("/Filter", "/DCTDecode")
            ]);
            image.Elements["/ColorSpace"] = new PdfLiteral("[/CalRGB << " + SrgbLike + " >>]");
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
        }).Owner).Pages[0];

        var rgba = new Drawn(PageRendering.Render(page, device), device).Device.Images.Single().Image.Data.ToArray();

        rgba[1].Should().BeInRange(152, 156);
        rgba[2].Should().BeInRange(204, 208);
    }
}
