using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// The colours <see cref="SkiaPageDevice"/> comes to for blend modes, groups and soft masks, by
/// pixel, and what a render says of the groups it would not compose as asked.
/// </summary>
/// <remarks>
/// Every page is 200 by 150 points, drawn at 72 to the inch with a pixel read from the middle of
/// what it paints, and saved and read back first. <see cref="TransparencyFidelityTests"/> compares
/// whole pages with Ghostscript's.
/// </remarks>
public class SkiaPageDeviceTransparencyTests
{
    private const string Red = "1 0 0 rg 0 0 200 150 re f ";
    private const string Group = "<< /S /Transparency >>";

    private static PdfPage Page(string content, Action<PdfDocument, PdfPage> resources) =>
        HandWritten.Page(content, page: resources).Reopened().Pages[0];

    private static void State(PdfDocument document, PdfPage page, string name, params (string Key, object Value)[] entries) =>
        HandWritten.Resource(document, page, "/ExtGState", name, HandWritten.Object(document, entries));

    private static PdfDictionary Form(PdfDocument document, string content, params (string Key, object Value)[] entries) =>
        HandWritten.Stream(document, content,
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", (object)"[0 0 200 150]")]).ToArray());

    private static (SKColor Pixel, PageRenderResult Result) Drawn(PdfPage page, PageRenderOptions options = null)
    {
        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        var result = page.Render(canvas, options);
        return (bitmap.GetPixel(100, 75), result);
    }

    private static void ShouldBe(SKColor pixel, int red, int green, int blue)
    {
        ((int)pixel.Red).Should().BeCloseTo(red, 2);
        ((int)pixel.Green).Should().BeCloseTo(green, 2);
        ((int)pixel.Blue).Should().BeCloseTo(blue, 2);
    }

    [Test]
    [Arguments("Multiply", 204, 0, 0)]
    [Arguments("Screen", 255, 128, 51)]
    [Arguments("Darken", 204, 0, 0)]
    [Arguments("Lighten", 255, 128, 51)]
    [Arguments("Difference", 51, 128, 51)]
    public void AFillIsBlendedWithWhatIsUnderIt(string mode, int red, int green, int blue)
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs 0.8 0.5 0.2 rg 50 50 100 50 re f",
            (document, page) => State(document, page, "/GS1", ("/BM", "/" + mode))));

        ShouldBe(pixel, red, green, blue);
        result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AGroupAtAnAlphaShowsWhatIsUnderItAndNotItsOwnLowerPieces()
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 0 1 rg 0 0 200 150 re f 0 1 0 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", "<< >>")));
        }));

        ShouldBe(pixel, 128, 128, 0);
        result.IsComplete.Should().BeTrue();
    }

    [Test]
    [Arguments(false, 204, 0, 0)]
    [Arguments(true, 204, 128, 51)]
    public void ABlendModeInAGroupBlendsWithThePageUnlessTheGroupIsIsolated(bool isolated, int red, int green, int blue)
    {
        var (pixel, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "/Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f",
                ("/Group", isolated ? "<< /S /Transparency /I true >>" : Group),
                ("/Resources", "<< /ExtGState << /Mul << /BM /Multiply >> >> >>")))));

        ShouldBe(pixel, red, green, blue);
        result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AGroupThatIsNotIsolatedBlendsWithThePageAtItsAlphaToo()
    {
        var (pixel, _) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "/Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f", ("/Group", Group),
                ("/Resources", "<< /ExtGState << /Mul << /BM /Multiply >> >> >>")));
        }));

        ShouldBe(pixel, 230, 0, 0);
    }

    private static void Mask(PdfDocument document, PdfPage page, string kind, string content, params (string Key, object Value)[] more) =>
        State(document, page, "/GS1", ("/SMask", HandWritten.Object(document, more.Concat(
        [
            ("/S", kind), ("/G", (object)Form(document, content, ("/Group", "<< /S /Transparency /CS /DeviceRGB >>"),
                ("/Resources", "<< /ExtGState << /Faint << /ca 0.25 >> >> >>")))
        ]).ToArray())));

    [Test]
    public void AnAlphaMaskKeepsAsMuchAsItsGroupIsOpaque()
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs 0 0 1 rg 50 50 100 50 re f",
            (document, page) => Mask(document, page, "/Alpha", "/Faint gs 0 0 200 150 re f")));

        ShouldBe(pixel, 191, 0, 64);
        result.IsComplete.Should().BeTrue();
    }

    [Test]
    [Arguments("1 1 1 rg 0 0 200 150 re f", 0, 0, 255)]
    [Arguments("1 0 0 rg 0 0 200 150 re f", 179, 0, 77)]
    [Arguments("0 1 0 rg 0 0 200 150 re f", 105, 0, 150)]
    [Arguments("0 0 1 rg 0 0 200 150 re f", 227, 0, 28)]
    public void ALuminosityMaskKeepsAsMuchAsItsGroupIsLight(string group, int red, int green, int blue)
    {
        var (pixel, _) = Drawn(Page(Red + "/GS1 gs 0 0 1 rg 50 50 100 50 re f",
            (document, page) => Mask(document, page, "/Luminosity", group)));

        ShouldBe(pixel, red, green, blue);
    }

    [Test]
    public void ALuminosityMaskIsItsBackdropWhereItsGroupDrawsNothing()
    {
        var (pixel, _) = Drawn(Page(Red + "/GS1 gs 0 0 1 rg 50 50 100 50 re f",
            (document, page) => Mask(document, page, "/Luminosity", "", ("/BC", "[0.5 0.5 0.5]"))));

        ShouldBe(pixel, 128, 0, 128);
    }

    [Test]
    public void ATransferFunctionTurnsTheMaskRound()
    {
        var (pixel, _) = Drawn(Page(Red + "/GS1 gs 0 0 1 rg 50 50 100 50 re f",
            (document, page) => Mask(document, page, "/Luminosity", "1 g 0 0 200 150 re f",
                ("/TR", HandWritten.Stream(document, "{ 1 exch sub }", ("/FunctionType", "4"), ("/Domain", "[0 1]"), ("/Range", "[0 1]"))))));

        ShouldBe(pixel, 255, 0, 0);
    }

    [Test]
    public void AKnockoutGroupIsComposedAsAGroupThatDoesNotKnockOutAndReported()
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 50 50 100 50 re f", ("/Group", "<< /S /Transparency /K true >>"), ("/Resources", "<< >>")));
        }));

        ShouldBe(pixel, 128, 128, 0);
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should().Equal("UnsupportedFeature /K");
    }

    [Test]
    public void AGroupThatIsNotIsolatedAndIsLaidDownInABlendModeIsComposedIsolatedAndReported()
    {
        var (_, result) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/BM", "/Screen"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "/Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f", ("/Group", Group),
                ("/Resources", "<< /ExtGState << /Mul << /BM /Multiply >> >> >>")));
        }));

        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should().Equal("UnsupportedFeature /Group");
    }

    [Test]
    public void AKnockoutGroupInAPatternCellIsComposedWithoutKnockoutAndReported()
    {
        var (pixel, result) = Drawn(Page(Red + "/Pattern cs /T0 scn 0 0 200 150 re f", (document, page) =>
        {
            var group = Form(document, "0 1 0 rg 0 0 10 10 re f", ("/Group", "<< /S /Transparency /K true >>"),
                ("/BBox", "[0 0 10 10]"), ("/Resources", "<< >>"));
            HandWritten.Resource(document, page, "/Pattern", "/T0", HandWritten.Stream(document, "/Half gs /Fm0 Do",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"),
                ("/XStep", "10"), ("/YStep", "10"),
                ("/Resources", HandWritten.Object(document,
                    ("/XObject", HandWritten.Object(document, ("/Fm0", group))),
                    ("/ExtGState", "<< /Half << /ca 0.5 >> >>")))));
        }));

        ShouldBe(pixel, 128, 128, 0);
        result.IsComplete.Should().BeFalse();
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should().Equal("UnsupportedFeature /Group");
    }

    [Test]
    [Arguments("/DeviceRGB", true)]
    [Arguments("/DeviceCMYK", false)]
    [Arguments("/DeviceGray", false)]
    public void AGroupIsComposedInRgbAndReportedWhereItsBlendingSpaceIsAnother(string space, bool complete)
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 50 50 100 50 re f", ("/Group", "<< /S /Transparency /CS " + space + " >>"), ("/Resources", "<< >>")));
        }));

        ShouldBe(pixel, 128, 128, 0);
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should()
            .Equal(complete ? [] : ["UnsupportedFeature /CS"]);
    }

    [Test]
    public void APictureComposesWhatABitmapDoes()
    {
        var page = Page(Red + "/GS1 gs /Mul gs 0 0.5 1 rg 50 50 100 50 re f", (document, page) =>
        {
            Mask(document, page, "/Alpha", "/Faint gs 0 0 200 150 re f");
            State(document, page, "/Mul", ("/BM", "/Multiply"));
        });

        using var picture = page.ToSKPicture();
        using var bitmap = new SKBitmap(200, 150);
        using (var canvas = new SKCanvas(bitmap))
            canvas.DrawPicture(picture);

        ShouldBe(bitmap.GetPixel(100, 75), 191, 0, 0);
    }
}
