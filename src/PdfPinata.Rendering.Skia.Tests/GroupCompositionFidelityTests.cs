using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages whose groups are composed from their content drawn more than once (knockout groups, and
/// groups that are not isolated and are laid down in a blend mode or through a soft mask), and
/// groups that are not isolated over a backdrop that is partly transparent, rendered here and by
/// Ghostscript and compared.
/// </summary>
/// <remarks>
/// Every page paints over the same four stripes as <see cref="TransparencyFidelityTests"/> and
/// states no page group, so both renderers blend in the RGB of the device. Each page is also
/// rendered once more to see that nothing of it is reported as left out. Each tolerance is set a
/// little above what the comparison measured when it was written.
/// </remarks>
[Rasterizing]
public class GroupCompositionFidelityTests
{
    private const string Stripes =
        "0.9 0.2 0.2 rg 0 0 50 150 re f 0.2 0.7 0.3 rg 50 0 50 150 re f " +
        "0.2 0.3 0.9 rg 100 0 50 150 re f 0.6 g 150 0 50 150 re f ";

    private const string Transparency = "<< /S /Transparency >>";
    private const string Isolated = "<< /S /Transparency /I true >>";
    private const string Knockout = "<< /S /Transparency /K true >>";
    private const string IsolatedKnockout = "<< /S /Transparency /I true /K true >>";

    private const string States =
        "<< /Half << /ca 0.5 /CA 0.5 >> /Most << /ca 0.8 /CA 0.8 >> /Mul << /BM /Multiply /ca 0.7 >> " +
        "/Scr << /BM /Screen >> /Diff << /BM /Difference /ca 0.6 >> /Whole << /ca 1 /CA 1 /BM /Normal >> >>";

    private const string Resources = "<< /ExtGState " + States + " >>";

    // Three squares, each over the last and each at an alpha, and a stroke across them.
    private const string Overlapping =
        "/Half gs 1 0.9 0 rg 20 30 90 90 re f 0 0.3 0.6 rg 60 15 90 90 re f " +
        "/Most gs 0.9 0.1 0.5 rg 95 50 85 85 re f /Half gs 0 0 0 RG 10 w 10 20 m 190 130 l S";

    // The same squares and a bar across them in place of the stroke, each painted in a blend mode of its own.
    private const string Blending =
        "/Half gs 1 0.9 0 rg 20 30 90 90 re f /Mul gs 0.3 0.8 0.9 rg 60 15 90 90 re f " +
        "/Scr gs 0.5 0.2 0.1 rg 95 50 85 85 re f /Diff gs 0.9 0.9 0.2 rg 40 70 120 30 re f";

    private static PdfDocument Page(string content, Action<PdfDocument, PdfPage> resources) =>
        HandWritten.Page(Stripes + content, page: resources);

    private static void State(PdfDocument document, PdfPage page, string name, params (string Key, object Value)[] entries) =>
        HandWritten.Resource(document, page, "/ExtGState", name, HandWritten.Object(document, entries));

    /// <summary>A form XObject in a box of 200 by 150, which is the page, unless it states one.</summary>
    private static PdfDictionary Form(PdfDocument document, string content, params (string Key, object Value)[] entries) =>
        HandWritten.Stream(document, content,
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Form")])
                .Concat(entries.Any(entry => entry.Key == "/BBox") ? [] : [("/BBox", (object)"[0 0 200 150]")])
                .Concat(entries.Any(entry => entry.Key == "/Resources") ? [] : [("/Resources", (object)Resources)])
                .ToArray());

    private static void ShouldBeWithinAndComplete(PdfDocument document, string name, double meanChannelDifference,
        double shareOverThreshold = 0.001)
    {
        var bytes = Saved.Bytes(document);
        Fidelity.Of(Saved.Open(bytes), name, new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference, shareOverThreshold);

        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        var result = Saved.Open(bytes).Pages[0].Render(canvas);
        result.Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().BeEmpty();
    }

    [Test]
    public void AnIsolatedKnockoutGroupWhoseObjectsOverlapAtAnAlpha() =>
        ShouldBeWithinAndComplete(Page("/Fm0 Do",
                (document, page) => HandWritten.Resource(document, page, "/XObject", "/Fm0",
                    Form(document, Overlapping, ("/Group", IsolatedKnockout)))),
            nameof(AnIsolatedKnockoutGroupWhoseObjectsOverlapAtAnAlpha), 1.0, 0.006);

    // On the left the group that knocks out and on the right the same content in one that does
    // not, both laid down at an alpha, so that the page shows what knocking out changes.
    [Test]
    public void AKnockoutGroupLaidDownAtAnAlphaBesideOneThatDoesNotKnockOut() =>
        ShouldBeWithinAndComplete(Page("/Most gs q 0.5 0 0 1 0 0 cm /Fm0 Do Q q 0.5 0 0 1 100 0 cm /Fm1 Do Q",
                (document, page) =>
                {
                    State(document, page, "/Most", ("/ca", "0.8"));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document, Overlapping, ("/Group", Knockout)));
                    HandWritten.Resource(document, page, "/XObject", "/Fm1", Form(document, Overlapping, ("/Group", Transparency)));
                }),
            nameof(AKnockoutGroupLaidDownAtAnAlphaBesideOneThatDoesNotKnockOut), 1.0, 0.006);

    [Test]
    public void AKnockoutGroupThatIsNotIsolatedWhoseObjectsBlendWithWhatIsUnderIt() =>
        ShouldBeWithinAndComplete(Page("/Fm0 Do",
                (document, page) => HandWritten.Resource(document, page, "/XObject", "/Fm0",
                    Form(document, Blending, ("/Group", Knockout)))),
            nameof(AKnockoutGroupThatIsNotIsolatedWhoseObjectsBlendWithWhatIsUnderIt), 1.0);

    [Test]
    public void AnIsolatedKnockoutGroupWhoseObjectsNameBlendModes() =>
        ShouldBeWithinAndComplete(Page("/Fm0 Do",
                (document, page) => HandWritten.Resource(document, page, "/XObject", "/Fm0",
                    Form(document, Blending, ("/Group", IsolatedKnockout)))),
            nameof(AnIsolatedKnockoutGroupWhoseObjectsNameBlendModes), 1.0);

    [Test]
    public void AKnockoutGroupThatIsNotIsolatedLaidDownInABlendModeAtAnAlpha() =>
        ShouldBeWithinAndComplete(Page("/Lay gs /Fm0 Do",
                (document, page) =>
                {
                    State(document, page, "/Lay", ("/BM", "/HardLight"), ("/ca", "0.8"));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document, Blending, ("/Group", Knockout)));
                }),
            nameof(AKnockoutGroupThatIsNotIsolatedLaidDownInABlendModeAtAnAlpha), 1.0);

    // The objects of the knockout group: a group at an alpha whose own squares overlap, a
    // shading, an image and a stencil mask, each over part of the one before. The image and the
    // mask are each of one colour, because samples drawn large are blended here and stepped by
    // Ghostscript. The inner group is isolated, because Ghostscript draws one that is not
    // differently inside an isolated knockout group, where ISO 32000-1 11.4.6.2 leaves it nothing
    // to blend with. SkiaPageDeviceTransparencyTests has that the two are drawn the same here.
    [Test]
    public void AKnockoutGroupWhoseObjectsAreAGroupAShadingAnImageAndAStencil() =>
        ShouldBeWithinAndComplete(Page("/Fm0 Do",
                (document, page) =>
                {
                    var inner = Form(document, "/Half gs 1 0.9 0 rg 20 30 70 70 re f 0 0.3 0.6 rg 50 50 70 70 re f",
                        ("/Group", Isolated));
                    var shading = HandWritten.Object(document,
                        ("/ShadingType", "2"), ("/ColorSpace", "/DeviceRGB"), ("/Coords", "[60 0 180 0]"),
                        ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [0.1 0.1 0.4] /N 1 >>"),
                        ("/Extend", "[true true]"));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document,
                        "0.2 0.2 0.2 rg 10 10 180 130 re f /Most gs /Inner Do " +
                        "/Half gs q 60 80 120 50 re W n /Sh0 sh Q " +
                        "/Most gs q 70 0 0 50 100 20 cm BI /W 2 /H 2 /CS /RGB /BPC 8 ID ÿ\u0000\u0000ÿ\u0000\u0000ÿ\u0000\u0000ÿ\u0000\u0000 EI Q " +
                        "/Half gs 0.9 0.5 0.1 rg q 60 0 0 60 30 5 cm BI /W 2 /H 2 /IM true /BPC 1 /D [1 0] ID \u00C0\u00C0 EI Q",
                        ("/Group", IsolatedKnockout),
                        ("/Resources", HandWritten.Object(document,
                            ("/ExtGState", States), ("/XObject", HandWritten.Object(document, ("/Inner", inner))),
                            ("/Shading", HandWritten.Object(document, ("/Sh0", shading)))))));
                }),
            nameof(AKnockoutGroupWhoseObjectsAreAGroupAShadingAnImageAndAStencil), 1.0);

    [Test]
    public void AKnockoutGroupInATilingPatternsCell() =>
        ShouldBeWithinAndComplete(Page("/Pattern cs /T0 scn 10 10 180 130 re f",
                (document, page) =>
                {
                    var group = Form(document,
                        "/Half gs 1 0.6 0 rg 2 2 24 24 re f 0 0.5 1 rg 14 14 24 24 re f",
                        ("/Group", IsolatedKnockout), ("/BBox", "[0 0 40 40]"));
                    HandWritten.Resource(document, page, "/Pattern", "/T0", HandWritten.Stream(document, "/Fm0 Do",
                        ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 40 40]"),
                        ("/XStep", "40"), ("/YStep", "40"),
                        ("/Resources", HandWritten.Object(document, ("/XObject", HandWritten.Object(document, ("/Fm0", group)))))));
                }),
            nameof(AKnockoutGroupInATilingPatternsCell), 1.0);

    [Test]
    public void AKnockoutGroupInTheGroupASoftMaskIsDrawnFrom() =>
        ShouldBeWithinAndComplete(Page("/Cut gs 1 0.9 0.1 rg 0 0 200 150 re f",
                (document, page) => State(document, page, "/Cut", ("/SMask", HandWritten.Object(document,
                    ("/S", "/Alpha"), ("/G", Form(document, "/Inner Do", ("/Group", Transparency),
                        ("/Resources", HandWritten.Object(document, ("/XObject", HandWritten.Object(document,
                            ("/Inner", Form(document, Overlapping, ("/Group", IsolatedKnockout))))))))))))),
            nameof(AKnockoutGroupInTheGroupASoftMaskIsDrawnFrom), 1.0, 0.006);

    // The group multiplies and screens against the stripes inside itself, and is then laid onto
    // them in a mode of its own, so its colour has to be told apart from theirs first.
    [Test]
    [Arguments("Screen")]
    [Arguments("Multiply")]
    [Arguments("Difference")]
    [Arguments("Luminosity")]
    public void AGroupThatIsNotIsolatedLaidDownInABlendMode(string mode) =>
        ShouldBeWithinAndComplete(Page("/Lay gs /Fm0 Do",
                (document, page) =>
                {
                    State(document, page, "/Lay", ("/BM", "/" + mode), ("/ca", "0.8"));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document, Blending, ("/Group", Transparency)));
                }),
            nameof(AGroupThatIsNotIsolatedLaidDownInABlendMode) + mode, 1.0);

    [Test]
    public void AGroupThatIsNotIsolatedLaidDownThroughASoftMask() =>
        ShouldBeWithinAndComplete(Page("/Fade gs /Fm0 Do",
                (document, page) =>
                {
                    var ramp = Form(document, "/Sh0 sh", ("/Group", "<< /S /Transparency /CS /DeviceRGB >>"),
                        ("/Resources", HandWritten.Object(document, ("/Shading", HandWritten.Object(document,
                            ("/Sh0", HandWritten.Object(document,
                                ("/ShadingType", "2"), ("/ColorSpace", "/DeviceGray"), ("/Coords", "[20 0 180 0]"),
                                ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>"),
                                ("/Extend", "[true true]"))))))));
                    State(document, page, "/Fade", ("/SMask", HandWritten.Object(document, ("/S", "/Luminosity"), ("/G", ramp))));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", Form(document, Blending, ("/Group", Transparency)));
                }),
            nameof(AGroupThatIsNotIsolatedLaidDownThroughASoftMask), 1.0);

    // #481. The isolated group holds a fill at an alpha under half of the group that is not
    // isolated and nothing under the other half, and is itself laid down at an alpha, so what is
    // under the inner group is partly transparent everywhere.
    [Test]
    public void AGroupThatIsNotIsolatedOverAPartlyTransparentBackdropInsideAnIsolatedGroup() =>
        ShouldBeWithinAndComplete(Page("/Most gs /Outer Do",
                (document, page) =>
                {
                    State(document, page, "/Most", ("/ca", "0.8"));
                    var inner = Form(document,
                        "/Whole gs 1 0.9 0 rg 20 30 90 90 re f /Mul gs 0.3 0.8 0.9 rg 60 15 90 90 re f " +
                        "/Half gs 0.9 0.1 0.5 rg 95 50 85 85 re f", ("/Group", Transparency));
                    HandWritten.Resource(document, page, "/XObject", "/Outer", Form(document,
                        "/Half gs 0.1 0.6 0.9 rg 0 0 100 150 re f /Whole gs /Inner Do q /Half gs 1 0 0 1 0 0 cm /Inner Do Q",
                        ("/Group", Isolated),
                        ("/Resources", HandWritten.Object(document,
                            ("/ExtGState", States), ("/XObject", HandWritten.Object(document, ("/Inner", inner)))))));
                }),
            nameof(AGroupThatIsNotIsolatedOverAPartlyTransparentBackdropInsideAnIsolatedGroup), 1.0);
}
