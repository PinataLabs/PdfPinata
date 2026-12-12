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

    private static (SKColor Pixel, PageRenderResult Result) Drawn(PdfPage page, PageRenderOptions options = null, (int X, int Y)? at = null)
    {
        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        var result = page.Render(canvas, options);
        var (x, y) = at ?? (100, 75);
        return (bitmap.GetPixel(x, y), result);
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

    private const string Knockout = "<< /S /Transparency /K true >>";
    private const string HalfAndMultiply = "<< /ExtGState << /Half << /ca 0.5 >> /Mul << /BM /Multiply >> >> >>";

    // Green and then blue, each at half, over the same rectangle.
    private const string GreenThenBlue = "/Half gs 0 1 0 rg 50 50 100 50 re f 0 0 1 rg 50 50 100 50 re f";

    [Test]
    [Arguments("<< /S /Transparency /K true >>")]
    [Arguments("<< /S /Transparency /I true /K true >>")]
    public void TheLastObjectOfAKnockoutGroupReplacesTheOnesBeforeIt(string group)
    {
        var (pixel, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                GreenThenBlue, ("/Group", group), ("/Resources", HalfAndMultiply)))));

        ShouldBe(pixel, 128, 0, 128);
        result.Diagnostics.Should().BeEmpty();
    }

    [Test]
    public void AKnockoutGroupLaidDownAtAnAlphaIsThatMuchOfItsLastObject()
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                GreenThenBlue, ("/Group", Knockout), ("/Resources", HalfAndMultiply)));
        }));

        ShouldBe(pixel, 191, 0, 64);
        result.Diagnostics.Should().BeEmpty();
    }

    // Each object multiplies with the red under the group, and not with the object before it.
    [Test]
    public void AnObjectOfAKnockoutGroupThatIsNotIsolatedBlendsWithWhatIsUnderTheGroup()
    {
        var (pixel, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 0 1 rg 50 50 100 50 re f /Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f",
                ("/Group", Knockout), ("/Resources", HalfAndMultiply)))));

        ShouldBe(pixel, 204, 0, 0);
        result.Diagnostics.Should().BeEmpty();
    }

    // Under an isolated knockout group there is nothing, so a group inside it has nothing to
    // blend with whether it is isolated or not.
    [Test]
    public void AGroupThatIsAnObjectOfAnIsolatedKnockoutGroupIsDrawnTheSameIsolatedOrNot()
    {
        SKColor Of(string inner) => Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 0 0 200 150 re f /Half gs /Inner Do", ("/Group", "<< /S /Transparency /I true /K true >>"),
                ("/Resources", HandWritten.Object(document,
                    ("/ExtGState", "<< /Half << /ca 0.5 >> >>"),
                    ("/XObject", HandWritten.Object(document, ("/Inner", Form(document,
                        "/Half gs 0 0 1 rg 50 50 100 50 re f 1 1 0 rg 50 50 100 50 re f",
                        ("/Group", inner), ("/Resources", HalfAndMultiply))))))))))).Pixel;

        var isolated = Of("<< /S /Transparency /I true >>");

        // The inner group is three quarters opaque, laid down at half, which leaves five eighths
        // of the red page showing through a quarter of yellow and an eighth of blue.
        ShouldBe(isolated, 223, 64, 32);
        Of(Group).Should().Be(isolated);
    }

    // Multiplied with the red inside the group the fill is dark red, and screened onto the red
    // the group leaves it red. Composed isolated, the fill would be screened as its own orange.
    [Test]
    public void AGroupThatIsNotIsolatedAndIsLaidDownInABlendModeIsToldApartFromWhatIsUnderIt()
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/BM", "/Screen"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "/Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", HalfAndMultiply)));
        }));

        ShouldBe(pixel, 255, 0, 0);
        result.Diagnostics.Should().BeEmpty();
    }

    // #481. Half green over half blue is three quarters opaque, and the page shows through the
    // rest. Laid over the blue it was drawn over, the blue was counted twice.
    [Test]
    public void AGroupThatIsNotIsolatedOverAPartlyTransparentBackdropCountsTheBackdropOnce()
    {
        const string states = "<< /ExtGState << /Half << /ca 0.5 >> /Whole << /ca 1 >> >> >>";
        var (pixel, result) = Drawn(Page(Red + "/Outer Do", (document, page) =>
        {
            var inner = Form(document, "/Half gs 0 1 0 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", states));
            HandWritten.Resource(document, page, "/XObject", "/Outer", Form(document,
                "/Half gs 0 0 1 rg 50 50 100 50 re f /Whole gs /Inner Do", ("/Group", "<< /S /Transparency /I true >>"),
                ("/Resources", HandWritten.Object(document,
                    ("/ExtGState", "<< /Half << /ca 0.5 >> /Whole << /ca 1 >> >>"),
                    ("/XObject", HandWritten.Object(document, ("/Inner", inner)))))));
        }));

        ShouldBe(pixel, 64, 128, 64);
        result.Diagnostics.Should().BeEmpty();
    }

    // Where the two halves of the knockout group overlap, the mask is half opaque. Drawn as the
    // mask's own content, with the /K on the mask's group, they make three quarters, because
    // Ghostscript does not knock out there and this follows it.
    [Test]
    [Arguments("/Inner Do", "<< /S /Transparency >>", 128, 0, 128)]
    [Arguments(GreenThenBlue, "<< /S /Transparency /I true /K true >>", 64, 0, 191)]
    public void AKnockoutGroupInsideASoftMaskKnocksOutAndTheMasksOwnGroupDoesNot(string content, string group, int red, int green, int blue)
    {
        var (pixel, result) = Drawn(Page(Red + "/GS1 gs 0 0 1 rg 50 50 100 50 re f", (document, page) =>
        {
            var inner = Form(document, GreenThenBlue, ("/Group", "<< /S /Transparency /I true /K true >>"), ("/Resources", HalfAndMultiply));
            State(document, page, "/GS1", ("/SMask", HandWritten.Object(document,
                ("/S", "/Alpha"), ("/G", Form(document, content, ("/Group", group),
                    ("/Resources", HandWritten.Object(document,
                        ("/ExtGState", "<< /Half << /ca 0.5 >> >>"),
                        ("/XObject", HandWritten.Object(document, ("/Inner", inner))))))))));
        }));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Should().BeEmpty();
    }

    // The image is decoded by the device while the group it is in is being recorded.
    [Test]
    public void AJpegInAKnockoutGroupIsDecodedAndDrawn()
    {
        using var source = new SKBitmap(16, 8);
        source.Erase(new SKColor(0, 0, 255));
        using var jpeg = source.Encode(SKEncodedImageFormat.Jpeg, 100);

        var (pixel, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
        {
            HandWritten.Image(document, page, "/Im1", jpeg.ToArray(), image =>
            {
                image.Elements.SetInteger("/Width", 16);
                image.Elements.SetInteger("/Height", 8);
                image.Elements.SetName("/ColorSpace", "/DeviceRGB");
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements.SetName("/Filter", "/DCTDecode");
            });
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 50 50 100 50 re f q 100 0 0 50 50 50 cm /Im1 Do Q", ("/Group", Knockout)));
        }));

        ShouldBe(pixel, 0, 0, 254);
        result.Diagnostics.Should().BeEmpty();
    }

    [Test]
    public void AKnockoutGroupInAPatternCellKnocksOut()
    {
        var (pixel, result) = Drawn(Page(Red + "/Pattern cs /T0 scn 0 0 200 150 re f", (document, page) =>
        {
            var group = Form(document, "/Half gs 0 1 0 rg 0 0 10 10 re f 0 0 1 rg 0 0 10 10 re f", ("/Group", Knockout),
                ("/BBox", "[0 0 10 10]"), ("/Resources", HalfAndMultiply));
            HandWritten.Resource(document, page, "/Pattern", "/T0", HandWritten.Stream(document, "/Fm0 Do",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"),
                ("/XStep", "10"), ("/YStep", "10"),
                ("/Resources", HandWritten.Object(document, ("/XObject", HandWritten.Object(document, ("/Fm0", group)))))));
        }));

        ShouldBe(pixel, 128, 0, 128);
        result.Diagnostics.Should().BeEmpty();
    }

    // A knockout group, a plain one at an alpha inside it, and so on down: the device composes
    // two knockout groups one inside another from their content and declines the third.
    [Test]
    public void AKnockoutGroupNestedDeeperThanTheDeviceComposesIsComposedWithoutKnockoutAndReported()
    {
        var (_, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
        {
            var form = Form(document, GreenThenBlue, ("/Group", Knockout), ("/Resources", HalfAndMultiply));
            for (var depth = 0; depth < 4; depth++)
            {
                form = Form(document, "/Half gs 1 1 0 rg 0 0 60 60 re f /Fm0 Do",
                    ("/Group", depth % 2 == 0 ? "<< /S /Transparency /I true >>" : Knockout),
                    ("/Resources", HandWritten.Object(document,
                        ("/ExtGState", "<< /Half << /ca 0.5 >> >>"),
                        ("/XObject", HandWritten.Object(document, ("/Fm0", form))))));
            }

            HandWritten.Resource(document, page, "/XObject", "/Fm0", form);
        }));

        result.IsComplete.Should().BeFalse();
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should().Equal("UnsupportedFeature /Group");
    }

    [Test]
    public void APictureComposesAKnockoutGroupAsABitmapDoes()
    {
        var page = Page(Red + "/GS1 gs /Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/BM", "/Screen"), ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                GreenThenBlue + " /Mul gs 0.8 0.5 0.2 rg 0 0 200 20 re f", ("/Group", Knockout), ("/Resources", HalfAndMultiply)));
        });

        using var picture = page.ToSKPicture();
        using var bitmap = new SKBitmap(200, 150);
        using (var canvas = new SKCanvas(bitmap))
            canvas.DrawPicture(picture);

        bitmap.GetPixel(100, 75).Should().Be(Drawn(page).Pixel);
        bitmap.GetPixel(100, 140).Should().Be(Drawn(page, at: (100, 140)).Pixel);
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
