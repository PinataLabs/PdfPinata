using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages whose transparency groups name the colour space they are composed in (ISO 32000-1
/// 11.6.6, <c>/CS</c>), rendered here and by Ghostscript and compared (#494).
/// </summary>
/// <remarks>
/// Each page is compared a second time with Ghostscript's drawing of the same content in a group
/// that names DeviceRGB, or that differs in the one thing the test is about. That has to be far
/// outside the tolerance, which is what says the tolerance tells a group composed in its space
/// from one that is not. Every fill is on whole pixels, so there is no anti-aliasing to allow for.
/// </remarks>
[Rasterizing]
public class GroupBlendingSpaceFidelityTests
{
    private const string States =
        "<< /Half << /ca 0.5 >> /Most << /ca 0.8 >> /Mul << /BM /Multiply >> /Scr << /BM /Screen >> " +
        "/Dark << /BM /Darken >> /Lum << /BM /Luminosity >> >>";

    private const string Backdrop = "0.9 0.2 0.2 rg 0 0 100 150 re f 0.2 0.3 0.9 rg 100 0 100 150 re f ";

    // Four squares, each over part of the one before, the later ones at half.
    private const string Lights =
        "0 0 0 rg 10 10 80 60 re f /Half gs 0 1 1 rg 40 30 80 60 re f 1 0.5 0 rg 80 50 80 60 re f 0.2 0.8 0.3 rg 100 80 80 60 re f";

    private const string LightsMultiplied =
        "0 1 1 rg 10 10 80 60 re f /Mul gs 1 0.5 0 rg 40 30 80 60 re f /Scr gs 0.9 0.9 0.2 rg 80 50 80 60 re f " +
        "/Dark gs 0.2 0.8 0.3 rg 100 80 80 60 re f";

    private const string Inks =
        "0 0 0 1 k 10 10 80 60 re f /Half gs 0.6 0 0.2 0 k 40 30 80 60 re f 0 1 0 0.5 k 80 50 80 60 re f 0.2 0.1 0.9 0.3 k 100 80 80 60 re f";

    private const string InksMultiplied =
        "0.6 0 0.2 0 k 10 10 80 60 re f /Mul gs 0 1 0 0 k 40 30 80 60 re f 0 0 1 0.5 k 80 50 80 60 re f 0.2 0.1 0.9 0.3 k 100 80 80 60 re f";

    private static readonly PageRenderOptions Managed = new() { ColorManagement = IccColorManagement.Default };

    private static string Group(string attributes) => "<< /S /Transparency " + attributes + " >>";

    private static PdfDictionary Form(PdfDocument document, string content, string group, PdfDictionary resources = null) =>
        HandWritten.Stream(document, content,
            ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 200 150]"), ("/Group", group),
            ("/Resources", resources ?? (object)("<< /ExtGState " + States + " >>")));

    /// <summary>A page that lays one form over two stripes, at an alpha or whole.</summary>
    private static PdfDocument PageOf(string laidDown, Func<PdfDocument, PdfDictionary> form) =>
        HandWritten.Page(Backdrop + laidDown + " /Fm0 Do", page: (document, page) =>
        {
            HandWritten.Resource(document, page, "/ExtGState", "/Most", HandWritten.Object(document, ("/ca", "0.8")));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", form(document));
        });

    private static PdfDocument PageOf(string laidDown, string content, string attributes) =>
        PageOf(laidDown, document => Form(document, content, Group(attributes)));

    private static void ShouldBeWithinAndTellApart(PdfDocument document, PdfDocument wrong, string name,
        double meanChannelDifference, double apart, PageRenderOptions options = null, string reported = null)
    {
        var bytes = Saved.Bytes(document);
        var control = Fidelity.Of(Saved.Open(bytes), name + "Control", options, ghostscriptDraws: wrong);
        Console.WriteLine($"{name}: mean channel difference from the wrong page {control.MeanChannelDifference:0.000} (more than {apart})");
        Fidelity.Of(Saved.Open(bytes), name, options).ShouldBeWithin(meanChannelDifference, 0.001);
        control.MeanChannelDifference.Should().BeGreaterThan(apart);

        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        var result = Saved.Open(bytes).Pages[0].Render(canvas, options);
        result.Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should()
            .Equal(reported == null ? [] : [reported]);
    }

    [Test]
    [Arguments("", "Whole")]
    [Arguments("/Most gs", "AtAnAlpha")]
    public void AnIsolatedGroupThatNamesGrayIsGrayWhateverIsPaintedIntoIt(string laidDown, string name) =>
        ShouldBeWithinAndTellApart(
            PageOf(laidDown, Lights, "/I true /CS /DeviceGray"),
            PageOf(laidDown, Lights, "/I true /CS /DeviceRGB"),
            nameof(AnIsolatedGroupThatNamesGrayIsGrayWhateverIsPaintedIntoIt) + name, 0.8, 8);

    // A group with no alpha, blend mode or mask anywhere is drawn straight, and is still gray.
    [Test]
    public void AGrayGroupThatIsDrawnStraightIsGray() =>
        ShouldBeWithinAndTellApart(
            PageOf("", Lights.Replace("/Half gs ", ""), "/I true /CS /DeviceGray"),
            PageOf("", Lights.Replace("/Half gs ", ""), "/I true /CS /DeviceRGB"),
            nameof(AGrayGroupThatIsDrawnStraightIsGray), 0.8, 8);

    // The colours are turned to gray before they are blended, and not the blended colours after.
    [Test]
    [Arguments("/I true /CS /DeviceGray", "Device")]
    [Arguments("/I true /CS [/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]", "Cal")]
    public void TheColoursOfAGrayGroupAreBlendedAsGrays(string attributes, string name) =>
        ShouldBeWithinAndTellApart(
            PageOf("/Most gs", LightsMultiplied, attributes),
            PageOf("/Most gs", LightsMultiplied, "/I true /CS /DeviceRGB"),
            nameof(TheColoursOfAGrayGroupAreBlendedAsGrays) + name, 0.8, 8);

    // The image is of one colour, because samples drawn large are blended here and stepped by
    // Ghostscript.
    [Test]
    public void AnImageAndAShadingInAGrayGroupAreGray()
    {
        PdfDocument Page(string attributes) => PageOf("/Most gs", document => Form(document,
            "q 20 20 160 50 re W n /Sh0 sh Q " +
            "/Half gs q 90 0 0 60 60 60 cm BI /W 2 /H 2 /CS /RGB /BPC 8 ID ÿ\u0080\u0000ÿ\u0080\u0000ÿ\u0080\u0000ÿ\u0080\u0000 EI Q",
            Group(attributes),
            HandWritten.Object(document, ("/ExtGState", States), ("/Shading", HandWritten.Object(document, ("/Sh0",
                HandWritten.Object(document,
                    ("/ShadingType", "2"), ("/ColorSpace", "/DeviceRGB"), ("/Coords", "[20 0 180 0]"),
                    ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [1 0.1 0.1] /C1 [0.1 0.9 0.4] /N 1 >>"))))))));

        ShouldBeWithinAndTellApart(Page("/I true /CS /DeviceGray"), Page("/I true /CS /DeviceRGB"),
            nameof(AnImageAndAShadingInAGrayGroupAreGray), 1.0, 8);
    }

    [Test]
    public void AKnockoutGroupThatNamesGrayIsGray() =>
        ShouldBeWithinAndTellApart(
            PageOf("/Most gs", Lights, "/I true /K true /CS /DeviceGray"),
            PageOf("/Most gs", Lights, "/I true /K true /CS /DeviceRGB"),
            nameof(AKnockoutGroupThatNamesGrayIsGray), 0.8, 8);

    [Test]
    public void AGrayGroupThatIsAnObjectOfAKnockoutGroupIsGray()
    {
        PdfDocument Page(string attributes) => PageOf("", document => Form(document,
            "0.9 0.8 0.1 rg 20 20 160 110 re f /Most gs /Inner Do", Group("/I true /K true"),
            HandWritten.Object(document, ("/ExtGState", States),
                ("/XObject", HandWritten.Object(document, ("/Inner", Form(document, Lights, Group(attributes))))))));

        ShouldBeWithinAndTellApart(Page("/I true /CS /DeviceGray"), Page("/I true /CS /DeviceRGB"),
            nameof(AGrayGroupThatIsAnObjectOfAKnockoutGroupIsGray), 0.8, 8);
    }

    // Only an isolated group is composed in a space of its own: one that is not is composed in
    // the space it is laid down into, whatever it names.
    [Test]
    [Arguments("/CS /DeviceGray", "Gray")]
    [Arguments("/CS /DeviceCMYK", "Cmyk")]
    public void AGroupThatIsNotIsolatedIsComposedInTheSpaceItIsLaidDownInto(string attributes, string name) =>
        ShouldBeWithinAndTellApart(
            PageOf("/Most gs", LightsMultiplied, attributes),
            PageOf("/Most gs", LightsMultiplied, "/I true " + attributes),
            nameof(AGroupThatIsNotIsolatedIsComposedInTheSpaceItIsLaidDownInto) + name, 0.8, 8);

    private static PdfDocument PageInAGroup(string content, string group) =>
        HandWritten.Page(Backdrop + content, page: (document, page) =>
        {
            foreach (var state in new[] { "Half", "Mul", "Scr", "Dark" })
            {
                HandWritten.Resource(document, page, "/ExtGState", "/" + state, HandWritten.Object(document,
                    state == "Half" ? ("/ca", "0.5") : ("/BM", state switch { "Mul" => "/Multiply", "Scr" => "/Screen", _ => "/Darken" })));
            }

            if (group != null)
                page.Elements["/Group"] = new PdfLiteral(group);
        });

    // A page's group is composed in the space it names whether or not it says it is isolated.
    [Test]
    [Arguments("/CS /DeviceGray", "")]
    [Arguments("/I true /CS /DeviceGray", "Isolated")]
    public void APageWhoseGroupNamesGrayIsGray(string attributes, string name) =>
        ShouldBeWithinAndTellApart(
            PageInAGroup(LightsMultiplied, Group(attributes)),
            PageInAGroup(LightsMultiplied, null),
            nameof(APageWhoseGroupNamesGrayIsGray) + name, 0.8, 8);

    // An ink is turned to the gray of the colour it is drawn in. Ghostscript takes it there
    // through the profile, which keeps what sRGB clips, so an ink outside sRGB is a few levels off.
    [Test]
    [Arguments(Inks, "", 5)]
    [Arguments(InksMultiplied, "Multiplied", 8)]
    public void TheInksOfAGrayGroupAreGrayUnderColourManagement(string content, string name, double apart) =>
        ShouldBeWithinAndTellApart(
            PageOf("/Most gs", content, "/I true /CS /DeviceGray"),
            PageOf("/Most gs", content, "/I true /CS /DeviceRGB"),
            nameof(TheInksOfAGrayGroupAreGrayUnderColourManagement) + name, 1.0, apart, Managed);

    // Not composed in CMYK: the group is blended in RGB and the render says so. The limits are
    // what that costs on these pages, and the comparison with the same group in RGB says that
    // Ghostscript does compose it in CMYK.
    [Test]
    [Arguments(Inks, "Inks", 4.5, 3.0)]
    [Arguments(LightsMultiplied, "Lights", 16.0, 10.0)]
    public void AnIsolatedGroupThatNamesCmykIsComposedInRgbAndReported(string content, string name, double tolerance, double apart)
    {
        var document = PageOf("/Most gs", content, "/I true /CS /DeviceCMYK");
        var inRgb = PageOf("/Most gs", content, "/I true /CS /DeviceRGB");
        var bytes = Saved.Bytes(document);

        var here = Fidelity.Of(Saved.Open(bytes), nameof(AnIsolatedGroupThatNamesCmykIsComposedInRgbAndReported) + name, Managed);
        var rgb = Fidelity.Of(inRgb, nameof(AnIsolatedGroupThatNamesCmykIsComposedInRgbAndReported) + name + "InRgb", Managed);
        Console.WriteLine($"{name}: composed in RGB {here.MeanChannelDifference:0.000} from Ghostscript's CMYK group, and {rgb.MeanChannelDifference:0.000} from its RGB group");
        here.MeanChannelDifference.Should().BeInRange(apart, tolerance);
        rgb.MeanChannelDifference.Should().BeLessThan(0.8);

        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        Saved.Open(bytes).Pages[0].Render(canvas, Managed).Diagnostics
            .Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().Equal("UnsupportedFeature /CS");
    }
}
