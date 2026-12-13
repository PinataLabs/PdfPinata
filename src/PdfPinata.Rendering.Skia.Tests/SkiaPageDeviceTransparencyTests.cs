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

    private const string IsolatedKnockout = "<< /S /Transparency /I true /K true >>";
    private const string Green = "0 1 0 rg 0 0 200 150 re f ";

    private static PdfDictionary Resources(PdfDocument document, string states, params (string Key, object Value)[] xObjects) =>
        HandWritten.Object(document, ("/ExtGState", states), ("/XObject", HandWritten.Object(document, xObjects)));

    // An image of two samples by two, all blue, under a soft mask that is half everywhere.
    private static PdfDictionary HalfBlueImage(PdfDocument document)
    {
        var mask = HandWritten.Stream(document, "\u0080\u0080\u0080\u0080",
            ("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "2"), ("/Height", "2"),
            ("/ColorSpace", "/DeviceGray"), ("/BitsPerComponent", "8"));
        return HandWritten.Stream(document, string.Concat(Enumerable.Repeat("\u0000\u0000\u00FF", 4)),
            ("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "2"), ("/Height", "2"),
            ("/ColorSpace", "/DeviceRGB"), ("/BitsPerComponent", "8"), ("/SMask", mask));
    }

    private static (SKColor Pixel, PageRenderResult Result) KnockingOut(string content,
        Func<PdfDocument, PdfDictionary> resources) =>
        Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                Green + content, ("/Group", IsolatedKnockout), ("/Resources", resources(document))))));

    // #493. Blue at half replaces the green under it in a knockout group. Where the half is how
    // opaque the blue is, the green is gone and the red page shows through. Where it is the
    // blue's shape (/AIS), half of the green is left, as if the blue were painted over it.
    // Ghostscript 10 reads /AIS and draws the first of these either way, so this is by pixel.
    [Test]
    [Arguments("false", 128, 0, 128)]
    [Arguments("true", 0, 128, 128)]
    public void AnAlphaThatIsShapeReplacesOnlyThatMuchInAKnockoutGroup(string alphaIsShape, int red, int green, int blue)
    {
        var (pixel, result) = KnockingOut("/Half gs 0 0 1 rg 50 50 100 50 re f",
            document => Resources(document, "<< /Half << /ca 0.5 /AIS " + alphaIsShape + " >> >>"));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Should().BeEmpty();
    }

    [Test]
    [Arguments("false", 128, 0, 128)]
    [Arguments("true", 0, 128, 128)]
    public void ASoftMaskThatIsShapeReplacesOnlyThatMuchInAKnockoutGroup(string alphaIsShape, int red, int green, int blue)
    {
        var (pixel, result) = KnockingOut("/Masked gs 0 0 1 rg 50 50 100 50 re f", document =>
        {
            var mask = HandWritten.Object(document, ("/S", "/Luminosity"),
                ("/G", Form(document, "0.5 g 0 0 200 150 re f", ("/Group", "<< /S /Transparency /CS /DeviceGray >>"), ("/Resources", "<< >>"))));
            return HandWritten.Object(document, ("/ExtGState", HandWritten.Object(document,
                ("/Masked", HandWritten.Object(document, ("/AIS", alphaIsShape), ("/SMask", mask))))));
        });

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Should().BeEmpty();
    }

    // The image's own soft mask is its opacity, so it replaces the green under its whole
    // rectangle, and is its shape where the alpha is shape.
    [Test]
    [Arguments("false", 127, 0, 128)]
    [Arguments("true", 0, 127, 128)]
    public void AnImagesSoftMaskIsItsOpacityUnlessAlphaIsShape(string alphaIsShape, int red, int green, int blue)
    {
        var (pixel, result) = KnockingOut("/State gs q 100 0 0 50 50 50 cm /Im0 Do Q",
            document => Resources(document, "<< /State << /AIS " + alphaIsShape + " >> >>", ("/Im0", HalfBlueImage(document))));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Should().BeEmpty();
    }

    // The same for a group laid down at half, and for an object at half inside a group that is
    // itself the object of the knockout group, whose shape is then half there.
    [Test]
    [Arguments("/Half gs /Inner Do", "false", 128, 0, 128)]
    [Arguments("/Half gs /Inner Do", "true", 0, 128, 128)]
    [Arguments("/Outer Do", "false", 128, 0, 128)]
    [Arguments("/Outer Do", "true", 0, 128, 128)]
    public void AGroupWhoseAlphaIsShapeReplacesOnlyThatMuchInAKnockoutGroup(string content, string alphaIsShape, int red, int green, int blue)
    {
        var states = "<< /Half << /ca 0.5 /AIS " + alphaIsShape + " >> >>";
        var (pixel, result) = KnockingOut(content, document => Resources(document, states,
            ("/Inner", Form(document, "0 0 1 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", "<< >>"))),
            ("/Outer", Form(document, "/Half gs 0 0 1 rg 50 50 100 50 re f", ("/Group", "<< /S /Transparency /I true >>"),
                ("/Resources", "<< /ExtGState " + states + " >>")))));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Should().BeEmpty();
    }

    // Outside a knockout group an alpha that is shape is drawn as any alpha is.
    [Test]
    public void AnAlphaThatIsShapeIsDrawnAsOpacityOutsideAKnockoutGroup()
    {
        var (pixel, result) = Drawn(Page(Red + "/Half gs 0 0 1 rg 50 50 100 50 re f",
            (document, page) => State(document, page, "/Half", ("/ca", "0.5"), ("/AIS", "true"))));

        ShouldBe(pixel, 128, 0, 128);
        result.Diagnostics.Should().BeEmpty();
    }

    // #493. A pattern's cell painted at half replaces the green wherever it paints, and the
    // image under a soft mask does so in a group that is the object of the knockout group.
    [Test]
    public void APatternCellAtAnAlphaReplacesWhatIsUnderItInAKnockoutGroup()
    {
        var (pixel, result) = KnockingOut("/Pattern cs /T0 scn 50 50 100 50 re f", document =>
            HandWritten.Object(document, ("/Pattern", HandWritten.Object(document, ("/T0", HandWritten.Stream(document,
                "/Half gs 0 0 1 rg 0 0 40 40 re f",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 40 40]"),
                ("/XStep", "40"), ("/YStep", "40"), ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>")))))));

        ShouldBe(pixel, 128, 0, 128);
        result.Diagnostics.Should().BeEmpty();
    }

    // #493. The inner group multiplies with the red under the knockout group and not with the
    // green the knockout group painted first, which it replaces: orange on red is a darker red.
    // Composed on nothing, as it was, the orange would be laid down as it is.
    [Test]
    public void AGroupThatIsNotIsolatedInAKnockoutGroupThatIsNotIsolatedBlendsWithWhatIsUnderBoth()
    {
        var (pixel, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                Green + "/Inner Do", ("/Group", Knockout),
                ("/Resources", Resources(document, "<< >>", ("/Inner", Form(document,
                    "/Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", HalfAndMultiply)))))))));

        ShouldBe(pixel, 204, 0, 0);
        result.Diagnostics.Should().BeEmpty();
    }

    // A knockout group composes eight such objects apart. The ninth is composed on nothing,
    // where Multiply leaves its own colour, and the render says a group was not drawn as asked.
    [Test]
    [Arguments(8, 204, 0, 0, false)]
    [Arguments(9, 204, 128, 51, true)]
    public void AKnockoutGroupComposesSoManyOfItsGroupsApartAndTheRenderSaysSoPastThat(
        int groups, int red, int green, int blue, bool reported)
    {
        var (pixel, result) = Drawn(Page(Red + "/Fm0 Do", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                Green + string.Concat(Enumerable.Repeat("/Inner Do ", groups)), ("/Group", Knockout),
                ("/Resources", Resources(document, "<< >>", ("/Inner", Form(document,
                    "/Mul gs 0.8 0.5 0.2 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", HalfAndMultiply)))))))));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should()
            .Equal(reported ? ["UnsupportedFeature /Group"] : []);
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

    // Green is 220 as gray, and red 130. An isolated group is composed in the space it names: in
    // gray it is gray whatever is painted into it, and in CMYK it is composed as it was and the
    // render says so. A group that is not isolated is composed in the space it is laid down
    // into, whatever it names (ISO 32000-1 11.6.6).
    [Test]
    [Arguments("/I true /CS /DeviceRGB", "/GS1 gs ", 128, 128, 0, null)]
    [Arguments("/I true /CS /DeviceGray", "/GS1 gs ", 238, 110, 110, null)]
    [Arguments("/I true /CS /DeviceGray", "", 220, 220, 220, null)]
    [Arguments("/I true /CS [/CalGray << /WhitePoint [0.9505 1 1.089] >>]", "", 220, 220, 220, null)]
    [Arguments("/I true /CS /DeviceCMYK", "/GS1 gs ", 128, 128, 0, "UnsupportedFeature /CS")]
    [Arguments("/CS /DeviceGray", "/GS1 gs ", 128, 128, 0, null)]
    [Arguments("/CS /DeviceCMYK", "/GS1 gs ", 128, 128, 0, null)]
    public void AnIsolatedGroupIsComposedInTheGrayItNamesAndReportedWhereItNamesCmyk(
        string attributes, string laidDown, int red, int green, int blue, string reported)
    {
        var (pixel, result) = Drawn(Page(Red + laidDown + "/Fm0 Do", (document, page) =>
        {
            State(document, page, "/GS1", ("/ca", "0.5"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 50 50 100 50 re f", ("/Group", "<< /S /Transparency " + attributes + " >>"), ("/Resources", "<< >>")));
        }));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should().Equal(reported == null ? [] : [reported]);
    }

    // What follows a gray group is in colour again, and so is what a group inside it that is
    // not gray would have been: everything inside a gray group is gray.
    [Test]
    public void AGrayGroupEndsWhereItsFormDoes()
    {
        var page = Page(Red + "/Fm0 Do 0 1 0 rg 0 0 40 40 re f", (document, page) =>
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 50 50 100 50 re f /Half gs /Inner Do", ("/Group", "<< /S /Transparency /I true /CS /DeviceGray >>"),
                ("/Resources", Resources(document, "<< /Half << /ca 0.5 >> >>", ("/Inner", Form(document,
                    "0 0 1 rg 0 100 200 50 re f", ("/Group", "<< /S /Transparency /I true /CS /DeviceRGB >>"), ("/Resources", "<< >>"))))))));

        ShouldBe(Drawn(page).Pixel, 220, 220, 220);
        ShouldBe(Drawn(page, at: (20, 130)).Pixel, 0, 255, 0);
        ShouldBe(Drawn(page, at: (100, 25)).Pixel, 163, 35, 35);
    }

    // The mask's group is composed in its own space: half of green's luminosity in RGB is 0.295.
    [Test]
    public void AGrayGroupIsLaidDownThroughAMaskThatIsNotGray()
    {
        var (pixel, result) = Drawn(Page("1 1 1 rg 0 0 200 150 re f /GS1 gs /Fm0 Do", (document, page) =>
        {
            var mask = Form(document, "0 0.5 0 rg 0 0 200 150 re f", ("/Group", "<< /S /Transparency /CS /DeviceRGB >>"), ("/Resources", "<< >>"));
            State(document, page, "/GS1", ("/SMask", HandWritten.Object(document, ("/S", "/Luminosity"), ("/G", mask))));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 0 0 rg 0 0 200 150 re f", ("/Group", "<< /S /Transparency /I true /CS /DeviceGray >>"), ("/Resources", "<< >>")));
        }));

        ShouldBe(pixel, 180, 180, 180);
        result.Diagnostics.Should().BeEmpty();
    }

    private static PdfPage PageInAGroup(string group, string content, Action<PdfDocument, PdfPage> resources = null) =>
        Page(content, (document, page) =>
        {
            page.Elements["/Group"] = new PdfLiteral("<< /S /Transparency " + group + " >>");
            resources?.Invoke(document, page);
        });

    // A page's own group is composed in the space it names whether it says it is isolated or not.
    [Test]
    [Arguments("/CS /DeviceGray")]
    [Arguments("/I true /CS /DeviceGray")]
    public void APageIsComposedInTheGrayItsGroupNames(string group)
    {
        var page = PageInAGroup(group, Red + "/Half gs 0 1 0 rg 50 50 100 50 re f",
            (document, page) => State(document, page, "/Half", ("/ca", "0.5")));

        var (pixel, result) = Drawn(page);
        ShouldBe(pixel, 175, 175, 175);
        ShouldBe(Drawn(page, at: (10, 10)).Pixel, 130, 130, 130);
        result.Diagnostics.Should().BeEmpty();
    }

    // A page that composes nothing is the same picture in any space, so a CMYK page group is
    // reported from the first thing the page composes, once.
    [Test]
    [Arguments("0 1 0 rg 50 50 100 50 re f", 0, 255, 0, false)]
    [Arguments("/Half gs 0 1 0 rg 50 50 100 50 re f 60 60 10 10 re f", 128, 128, 0, true)]
    [Arguments("/Mul gs 0 1 0 rg 50 50 100 50 re f", 0, 0, 0, true)]
    [Arguments("/Half gs /Fm0 Do", 128, 128, 0, true)]
    public void APageWhoseGroupNamesCmykIsComposedInRgbAndReportedWhereItComposesAnything(
        string content, int red, int green, int blue, bool reported)
    {
        var (pixel, result) = Drawn(PageInAGroup("/CS /DeviceCMYK", Red + content, (document, page) =>
        {
            State(document, page, "/Half", ("/ca", "0.5"));
            State(document, page, "/Mul", ("/BM", "/Multiply"));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                "0 1 0 rg 50 50 100 50 re f", ("/Group", Group), ("/Resources", "<< >>")));
        }));

        ShouldBe(pixel, red, green, blue);
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject + " x" + d.Occurrences).Should()
            .Equal(reported ? ["UnsupportedFeature /CS x1"] : []);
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
