using System;
using System.Linq;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages that use transparency (blend modes, transparency groups and soft masks), rendered here
/// and by Ghostscript and compared.
/// </summary>
/// <remarks>
/// Every page paints over the same four stripes, red, green, blue and grey, so that a blend mode
/// has four different colours under it and a mask something to show through to. No page states a
/// page group, so both renderers blend in the RGB of the device. Each tolerance is set a little
/// above what the comparison measured when it was written.
/// </remarks>
[Rasterizing]
public class TransparencyFidelityTests
{
    private const string Stripes =
        "0.9 0.2 0.2 rg 0 0 50 150 re f 0.2 0.7 0.3 rg 50 0 50 150 re f " +
        "0.2 0.3 0.9 rg 100 0 50 150 re f 0.6 g 150 0 50 150 re f ";

    private const string Transparency = "<< /S /Transparency >>";
    private const string Isolated = "<< /S /Transparency /I true >>";

    private static PdfDocument Page(string content, System.Action<PdfDocument, PdfPage> resources) =>
        HandWritten.Page(Stripes + content, page: resources);

    private static void State(PdfDocument document, PdfPage page, string name, params (string Key, object Value)[] entries) =>
        HandWritten.Resource(document, page, "/ExtGState", name, HandWritten.Object(document, entries));

    /// <summary>A form XObject in a box of 200 by 150, which is the page.</summary>
    private static PdfDictionary Form(PdfDocument document, string content, params (string Key, object Value)[] entries) =>
        HandWritten.Stream(document, content,
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Form")])
                .Concat(entries.Any(entry => entry.Key == "/BBox") ? [] : [("/BBox", (object)"[0 0 200 150]")])
                .ToArray());

    private static void BandsOf(PdfDocument document, PdfPage page, string[] modes)
    {
        foreach (var mode in modes)
            State(document, page, "/" + mode, ("/BM", "/" + mode));
    }

    private static string Bands(string[] modes, string colour)
    {
        var height = 150.0 / modes.Length;
        return string.Concat(modes.Select((mode, index) =>
            FormattableString.Invariant($"/{mode} gs {colour} rg 5 {index * height + 1:0.##} 190 {height - 2:0.##} re f ")));
    }

    private static readonly string[] Separable =
    [
        "Multiply", "Screen", "Overlay", "Darken", "Lighten", "ColorDodge", "ColorBurn", "HardLight", "SoftLight",
        "Difference", "Exclusion"
    ];

    private static readonly string[] NonSeparable = ["Hue", "Saturation", "Color", "Luminosity"];

    [Test]
    public void TheSeparableBlendModes() =>
        Fidelity.Of(Page(Bands(Separable, "0.9 0.6 0.2"), (document, page) => BandsOf(document, page, Separable)),
                nameof(TheSeparableBlendModes), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.1, shareOverThreshold: 0.001);

    [Test]
    public void TheNonSeparableBlendModes() =>
        Fidelity.Of(Page(Bands(NonSeparable, "0.9 0.6 0.2"), (document, page) => BandsOf(document, page, NonSeparable)),
                nameof(TheNonSeparableBlendModes), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    // A mode with an alpha, on a fill, a stroke, an image and a shading, each of which is painted
    // through a group of its own. What differs is the image: four samples drawn large are blended
    // here and stepped by Ghostscript, as any image is.
    [Test]
    public void ABlendModeAtAnAlphaOnAFillAStrokeAnImageAndAShading() =>
        Fidelity.Of(Page(
                "/Mul gs 1 0.8 0.1 rg 10 10 110 50 re f " +
                "0.1 0.7 0.9 RG 12 w 20 140 m 180 80 l S " +
                "q 60 0 0 40 130 10 cm BI /W 2 /H 2 /CS /RGB /BPC 8 ID ÿ\u0000\u0000\u0000ÿ\u0000\u0000\u0000ÿÿÿ\u0000 EI Q " +
                "q 20 70 80 30 re W n /Sh0 sh Q",
                (document, page) =>
                {
                    State(document, page, "/Mul", ("/BM", "/Multiply"), ("/ca", "0.6"), ("/CA", "0.6"));
                    HandWritten.Resource(document, page, "/Shading", "/Sh0", HandWritten.Object(document,
                        ("/ShadingType", "2"), ("/ColorSpace", "/DeviceRGB"), ("/Coords", "[20 0 100 0]"),
                        ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [0.2 0.2 0.2] /N 1 >>")));
                }),
                nameof(ABlendModeAtAnAlphaOnAFillAStrokeAnImageAndAShading), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.9, shareOverThreshold: 0.002);

    [Test]
    public void AGroupLaidDownAtAnAlpha() =>
        Fidelity.Of(Page(
                "/Half gs /Fm0 Do 1 0 0 1 100 0 cm /Fm1 Do",
                (document, page) =>
                {
                    State(document, page, "/Half", ("/ca", "0.5"));
                    const string squares = "1 0.9 0 rg 10 20 50 70 re f 0 0.2 0.4 rg 35 60 50 70 re f";
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document, squares, ("/Group", Isolated)));
                    HandWritten.Resource(document, page, "/XObject", "/Fm1", Form(document, squares, ("/Group", Transparency)));
                }),
                nameof(AGroupLaidDownAtAnAlpha), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    [Test]
    public void ABlendModeInsideAnIsolatedGroupAndInsideOneThatIsNot() =>
        Fidelity.Of(Page(
                "q 1 0 0 1 0 75 cm /Fm0 Do 1 0 0 1 100 0 cm /Fm1 Do Q /Most gs /Fm0 Do 1 0 0 1 100 0 cm /Fm1 Do",
                (document, page) =>
                {
                    State(document, page, "/Most", ("/ca", "0.6"));
                    const string square = "/Mul gs 1 0.8 0.3 rg 10 10 80 55 re f";
                    const string resources = "<< /ExtGState << /Mul << /BM /Multiply >> >> >>";
                    HandWritten.Resource(document, page, "/XObject", "/Fm0",
                        Form(document, square, ("/Group", Isolated), ("/Resources", resources)));
                    HandWritten.Resource(document, page, "/XObject", "/Fm1",
                        Form(document, square, ("/Group", Transparency), ("/Resources", resources)));
                }),
                nameof(ABlendModeInsideAnIsolatedGroupAndInsideOneThatIsNot), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.3, shareOverThreshold: 0.001);

    [Test]
    public void AGroupLaidDownInABlendMode() =>
        Fidelity.Of(Page(
                "/Screen gs /Fm0 Do",
                (document, page) =>
                {
                    State(document, page, "/Screen", ("/BM", "/Screen"), ("/ca", "0.8"));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                        "0.6 0.1 0.5 rg 20 20 110 70 re f 0.1 0.5 0.2 rg 70 55 110 70 re f", ("/Group", Transparency)));
                }),
                nameof(AGroupLaidDownInABlendMode), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.5, shareOverThreshold: 0.001);

    private static PdfDictionary Ramp(PdfDocument document, string content, string group = "<< /S /Transparency /CS /DeviceRGB >>",
        string box = "[0 0 200 150]") =>
        Form(document, content, ("/Group", group), ("/BBox", box),
            ("/Resources", HandWritten.Object(document, ("/Shading", HandWritten.Object(document,
                ("/Sh0", HandWritten.Object(document,
                    ("/ShadingType", "2"), ("/ColorSpace", "/DeviceGray"), ("/Coords", "[20 0 180 0]"),
                    ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>"),
                    ("/Extend", "[true true]"))))))));

    private static void Mask(PdfDocument document, PdfPage page, string name, params (string Key, object Value)[] entries) =>
        State(document, page, name, ("/SMask", HandWritten.Object(document, entries)));

    [Test]
    public void ALuminosityMaskFromAShading() =>
        Fidelity.Of(Page(
                "/Fade gs 1 0.9 0.1 rg 10 10 180 130 re f",
                (document, page) => Mask(document, page, "/Fade", ("/S", "/Luminosity"), ("/G", Ramp(document, "/Sh0 sh")))),
                nameof(ALuminosityMaskFromAShading), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.6, shareOverThreshold: 0.001);

    // The mask's group draws only in the middle of the page. Round it the mask is the luminosity
    // of the backdrop, a mid grey, where with none it would be black and nothing would show.
    [Test]
    public void ALuminosityMaskWithABackdropColour() =>
        Fidelity.Of(Page(
                "/Fade gs 1 0.9 0.1 rg 10 10 180 130 re f",
                (document, page) => Mask(document, page, "/Fade", ("/S", "/Luminosity"), ("/BC", "[0.5 0.5 0.5]"),
                    ("/G", Ramp(document, "/Sh0 sh", box: "[40 40 160 110]")))),
                nameof(ALuminosityMaskWithABackdropColour), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    [Test]
    public void AnAlphaMask() =>
        Fidelity.Of(Page(
                "/Cut gs 1 0.9 0.1 rg 0 0 200 150 re f",
                (document, page) => Mask(document, page, "/Cut", ("/S", "/Alpha"), ("/G", Form(document,
                    "1 0 0 rg 20 20 70 110 re f /Third gs 0 1 0 rg 110 20 70 110 re f",
                    ("/Group", Transparency), ("/Resources", "<< /ExtGState << /Third << /ca 0.33 >> >> >>"))))),
                nameof(AnAlphaMask), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.6, shareOverThreshold: 0.001);

    [Test]
    public void ALuminosityMaskThroughATransferFunction() =>
        Fidelity.Of(Page(
                "/Fade gs 1 0.9 0.1 rg 10 10 180 130 re f",
                (document, page) => Mask(document, page, "/Fade", ("/S", "/Luminosity"), ("/G", Ramp(document, "/Sh0 sh")),
                    ("/TR", HandWritten.Stream(document, "{ 1 exch sub }",
                        ("/FunctionType", "4"), ("/Domain", "[0 1]"), ("/Range", "[0 1]"))))),
                nameof(ALuminosityMaskThroughATransferFunction), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.7, shareOverThreshold: 0.001);

    [Test]
    public void ASoftMaskStaysWhereItWasSetAndIsTakenOffByNone() =>
        Fidelity.Of(Page(
                "q 0.5 0 0 0.5 0 0 cm /Fade gs 2 0 0 2 0 0 cm 1 0 0 1 40 30 cm 1 0.9 0.1 rg 0 0 150 110 re f " +
                "/Off gs 0.1 0.1 0.1 rg 0 0 20 20 re f Q",
                (document, page) =>
                {
                    Mask(document, page, "/Fade", ("/S", "/Luminosity"), ("/G", Ramp(document, "/Sh0 sh")));
                    State(document, page, "/Off", ("/SMask", "/None"));
                }),
                nameof(ASoftMaskStaysWhereItWasSetAndIsTakenOffByNone), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    [Test]
    public void AGroupUnderASoftMaskAndAFormThatIsNoGroup() =>
        Fidelity.Of(Page(
                "/Half gs /Fm0 Do 1 0 0 1 100 0 cm /Fm1 Do",
                (document, page) =>
                {
                    Mask(document, page, "/Half", ("/S", "/Luminosity"),
                        ("/G", Form(document, "0.5 g 0 0 200 150 re f", ("/Group", "<< /S /Transparency /CS /DeviceGray >>"))));
                    const string squares = "1 0.9 0 rg 10 20 50 70 re f 1 0.9 0 rg 35 60 50 70 re f";
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document, squares, ("/Group", Transparency)));
                    HandWritten.Resource(document, page, "/XObject", "/Fm1", Form(document, squares));
                }),
                nameof(AGroupUnderASoftMaskAndAFormThatIsNoGroup), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    [Test]
    public void GroupsNestedWithAMaskAndABlendMode() =>
        Fidelity.Of(Page(
                "/Most gs /Outer Do",
                (document, page) =>
                {
                    State(document, page, "/Most", ("/ca", "0.8"));
                    var inner = Form(document, "1 0.5 0 rg 30 30 100 80 re f /Half gs 0 0.4 1 rg 80 50 90 80 re f",
                        ("/Group", Isolated), ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>"));
                    var mask = HandWritten.Object(document, ("/S", "/Luminosity"), ("/G", Ramp(document, "/Sh0 sh")));
                    var outer = Form(document, "1 1 1 rg 10 10 60 130 re f /Masked gs /Inner Do", ("/Group", Isolated),
                        ("/Resources", HandWritten.Object(document,
                            ("/XObject", HandWritten.Object(document, ("/Inner", inner))),
                            ("/ExtGState", HandWritten.Object(document, ("/Masked",
                                HandWritten.Object(document, ("/BM", "/Multiply"), ("/SMask", mask))))))));
                    HandWritten.Resource(document, page, "/XObject", "/Outer", outer);
                }),
                nameof(GroupsNestedWithAMaskAndABlendMode), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    [Test]
    public void Type3GlyphsInABlendModeUnderAMask() =>
        Fidelity.Of(Page(
                "/Fade gs 1 0.8 0.2 rg BT /T3 60 Tf 15 50 Td (aba) Tj ET",
                (document, page) =>
                {
                    State(document, page, "/Fade", ("/BM", "/Multiply"), ("/SMask", HandWritten.Object(document,
                        ("/S", "/Luminosity"), ("/G", Ramp(document, "/Sh0 sh")))));
                    var charProcs = HandWritten.Object(document,
                        ("/a", HandWritten.Stream(document, "1000 0 0 0 1000 1000 d1 100 0 800 800 re f")),
                        ("/b", HandWritten.Stream(document, "1000 0 0 0 1000 1000 d1 100 0 m 900 0 l 500 800 l f")));
                    HandWritten.Resource(document, page, "/Font", "/T3", HandWritten.Object(document,
                        ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 0 0]"),
                        ("/FontMatrix", "[0.001 0 0 0.001 0 0]"), ("/CharProcs", charProcs),
                        ("/Encoding", "<< /Type /Encoding /Differences [97 /a /b] >>"), ("/FirstChar", "97"),
                        ("/LastChar", "98"), ("/Widths", "[1000 1000]"), ("/Resources", "<< >>")));
                }),
                nameof(Type3GlyphsInABlendModeUnderAMask), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.4, shareOverThreshold: 0.001);

    // On the left a tiling pattern multiplied onto the stripes, and on the right one whose cell
    // holds a group at an alpha. The two are not put together: Ghostscript lays a pattern whose
    // cell is transparent down as Normal whatever mode it is painted in, and this multiplies it.
    [Test]
    public void ATilingPatternInABlendModeAndOneWhoseCellHoldsAGroup() =>
        Fidelity.Of(Page(
                "q /Mul gs /Pattern cs /T0 scn 10 10 85 130 re f Q /Pattern cs /T1 scn 105 10 85 130 re f",
                (document, page) =>
                {
                    State(document, page, "/Mul", ("/BM", "/Multiply"));
                    const string squares = "1 0.6 0 rg 2 2 20 20 re f 0 0.5 1 rg 12 12 20 20 re f";
                    (string, object)[] tiling =
                    [
                        ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 40 40]"),
                        ("/XStep", "40"), ("/YStep", "40")
                    ];
                    HandWritten.Resource(document, page, "/Pattern", "/T0",
                        HandWritten.Stream(document, squares, [.. tiling, ("/Resources", "<< >>")]));
                    var group = Form(document, squares, ("/Group", Transparency), ("/BBox", "[0 0 40 40]"));
                    HandWritten.Resource(document, page, "/Pattern", "/T1", HandWritten.Stream(document, "/Half gs /Fm0 Do",
                    [
                        .. tiling,
                        ("/Resources", HandWritten.Object(document,
                            ("/XObject", HandWritten.Object(document, ("/Fm0", group))),
                            ("/ExtGState", "<< /Half << /ca 0.5 >> >>")))
                    ]));
                }),
                nameof(ATilingPatternInABlendModeAndOneWhoseCellHoldsAGroup), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.3, shareOverThreshold: 0.001);

    [Test]
    public void AnAnnotationAppearanceThatMultiplies() =>
        Fidelity.Of(Page(
                "0 g 20 60 160 6 re f 20 80 160 6 re f",
                (document, page) =>
                {
                    var appearance = Form(document, "/Mul gs 1 1 0 rg 0 0 140 50 re f", ("/BBox", "[0 0 140 50]"),
                        ("/Group", Transparency), ("/Resources", "<< /ExtGState << /Mul << /BM /Multiply >> >> >>"));
                    var annotation = HandWritten.Object(document, ("/Type", "/Annot"), ("/Subtype", "/Highlight"),
                        ("/Rect", "[30 50 170 100]"), ("/F", "4"),
                        ("/AP", HandWritten.Object(document, ("/N", appearance))));
                    var annotations = new PdfArray(document);
                    annotations.Elements.Add(annotation.Reference);
                    page.Elements["/Annots"] = annotations;
                }),
                nameof(AnAnnotationAppearanceThatMultiplies), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.3, shareOverThreshold: 0.001);
}
