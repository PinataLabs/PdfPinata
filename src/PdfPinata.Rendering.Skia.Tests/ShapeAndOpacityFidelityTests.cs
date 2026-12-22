using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Interpreter;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages where an object's shape is not its opacity (ISO 32000-1 11.3.3), which shows in a
/// knockout group, rendered here and by Ghostscript and compared (#493).
/// </summary>
/// <remarks>
/// <para>
/// Every page paints over the same four stripes as <see cref="GroupCompositionFidelityTests"/>
/// and states no page group. Each is also rendered once more to see that nothing of it is
/// reported as left out, and is compared a second time with Ghostscript's drawing of a page that
/// differs in the one thing the test is about, which has to be far outside the tolerance: that is
/// what says the tolerance tells a right page from a wrong one.
/// </para>
/// <para>
/// <c>/AIS</c> is not here. Ghostscript 10 reads it and draws the same page whatever it says, so
/// <see cref="SkiaPageDeviceTransparencyTests"/> has it by pixel, against the standard.
/// </para>
/// </remarks>
[Rasterizing]
public class ShapeAndOpacityFidelityTests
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
        "/Scr << /BM /Screen >> /Diff << /BM /Difference /ca 0.6 >> " +
        "/HalfApart << /ca 0.5 /CA 0.5 /TK false >> /MulApart << /BM /Multiply /ca 0.7 /TK false >> >>";

    private const string Blending =
        "/Half gs 1 0.9 0 rg 20 30 90 90 re f /Mul gs 0.3 0.8 0.9 rg 60 15 90 90 re f " +
        "/Scr gs 0.5 0.2 0.1 rg 95 50 85 85 re f /Diff gs 0.9 0.9 0.2 rg 40 70 120 30 re f";

    private const string Dark = "0.2 0.2 0.2 rg 10 10 180 130 re f ";

    // Two images, one over each half of the dark square.
    private const string Images = "q 70 0 0 50 20 20 cm /Im0 Do Q q 70 0 0 50 110 80 cm /Im1 Do Q";

    private static PdfDocument Page(string content, Action<PdfDocument, PdfPage> resources) =>
        HandWritten.Page(Stripes + content, page: resources);

    /// <summary>A page that draws one form, which is all of what it draws over the stripes.</summary>
    private static PdfDocument PageOf(Func<PdfDocument, PdfDictionary> form) =>
        Page("/Fm0 Do", (document, page) => HandWritten.Resource(document, page, "/XObject", "/Fm0", form(document)));

    /// <summary>A form XObject in a box of 200 by 150, which is the page.</summary>
    private static PdfDictionary Form(PdfDocument document, string content, string group, PdfDictionary resources = null) =>
        HandWritten.Stream(document, content,
            ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 200 150]"), ("/Group", group),
            ("/Resources", resources ?? (object)("<< /ExtGState " + States + " >>")));

    private static PdfDictionary Resources(PdfDocument document, params (string Key, object Value)[] xObjects) =>
        HandWritten.Object(document, ("/ExtGState", States), ("/XObject", HandWritten.Object(document, xObjects)));

    /// <summary>
    /// An image of two samples by two, of one colour, under a soft mask of one value. Not 0:
    /// Ghostscript passes over an image that is transparent everywhere, which leaves what is
    /// under it in a knockout group.
    /// </summary>
    private static PdfDictionary Image(PdfDocument document, byte alpha)
    {
        var mask = HandWritten.Stream(document, new string((char)alpha, 4),
            ("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "2"), ("/Height", "2"),
            ("/ColorSpace", "/DeviceGray"), ("/BitsPerComponent", "8"));
        return HandWritten.Stream(document, string.Concat(Enumerable.Repeat("\u001A\u0099\u00E6", 4)),
            ("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "2"), ("/Height", "2"),
            ("/ColorSpace", "/DeviceRGB"), ("/BitsPerComponent", "8"), ("/SMask", mask));
    }

    private static PdfDictionary TwoImages(PdfDocument document) =>
        Resources(document, ("/Im0", Image(document, 26)), ("/Im1", Image(document, 128)));

    /// <summary>
    /// Within the tolerance of Ghostscript's drawing of the same page, with nothing reported, and
    /// further than <paramref name="apart"/> from its drawing of <paramref name="wrong"/>.
    /// </summary>
    private static void ShouldBeWithinAndTellApart(PdfDocument document, PdfDocument wrong, string name,
        double meanChannelDifference, double apart, double shareOverThreshold = 0.001)
    {
        var bytes = Saved.Bytes(document);
        var options = new PageRenderOptions { Scale = 2 };
        var control = Fidelity.Of(Saved.Open(bytes), name + "Control", options, ghostscriptDraws: wrong);
        Console.WriteLine($"{name}: mean channel difference from the wrong page {control.MeanChannelDifference:0.000} (more than {apart})");
        Fidelity.Of(Saved.Open(bytes), name, options).ShouldBeWithin(meanChannelDifference, shareOverThreshold);
        control.MeanChannelDifference.Should().BeGreaterThan(apart);

        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        var result = Saved.Open(bytes).Pages[0].Render(canvas);
        result.Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().BeEmpty();
    }

    // Each image covers its whole rectangle, at a tenth and at a half, so the dark square is
    // gone from under both and the stripes show through. Where the group does not knock out,
    // the dark square shows through them.
    [Test]
    public void AnImageUnderASoftMaskReplacesWhatIsUnderItInAKnockoutGroup() =>
        ShouldBeWithinAndTellApart(
            PageOf(document => Form(document, Dark + Images, IsolatedKnockout, TwoImages(document))),
            PageOf(document => Form(document, Dark + Images, Isolated, TwoImages(document))),
            nameof(AnImageUnderASoftMaskReplacesWhatIsUnderItInAKnockoutGroup), 0.5, 5);

    // The images are in a group of their own, which is the object of the knockout group, so its
    // shape is theirs.
    [Test]
    public void AGroupOfImagesUnderSoftMasksReplacesWhatIsUnderItInAKnockoutGroup() =>
        ShouldBeWithinAndTellApart(
            PageOf(document => Form(document, Dark + "/Most gs /Inner Do", IsolatedKnockout,
                Resources(document, ("/Inner", Form(document, Images, Isolated, TwoImages(document)))))),
            PageOf(document => Form(document, Dark + "/Most gs /Inner Do", Isolated,
                Resources(document, ("/Inner", Form(document, Images, Isolated, TwoImages(document)))))),
            nameof(AGroupOfImagesUnderSoftMasksReplacesWhatIsUnderItInAKnockoutGroup), 0.5, 5);

    private static PdfDictionary PatternFilled(PdfDocument document, string group)
    {
        var pattern = HandWritten.Stream(document, "/Half gs 1 0.6 0 rg 2 2 24 24 re f",
            ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 40 40]"),
            ("/XStep", "40"), ("/YStep", "40"), ("/Resources", "<< /ExtGState " + States + " >>"));
        return Form(document, Dark + "/Pattern cs /T0 scn 30 30 140 90 re f", group,
            HandWritten.Object(document, ("/ExtGState", States), ("/Pattern", HandWritten.Object(document, ("/T0", pattern)))));
    }

    // The cell paints a square at half and nothing round it. The dark square is gone from under
    // each square and is whole between them.
    [Test]
    public void ATilingPatternWhoseCellIsPartlyTransparentReplacesWhatIsUnderItWhereItPaints() =>
        ShouldBeWithinAndTellApart(
            PageOf(document => PatternFilled(document, IsolatedKnockout)),
            PageOf(document => PatternFilled(document, Isolated)),
            nameof(ATilingPatternWhoseCellIsPartlyTransparentReplacesWhatIsUnderItWhereItPaints), 0.5, 2);

    // The inner group multiplies, screens and takes the difference with the stripes under the
    // knockout group, and not with the dark bar the knockout group painted first, which it
    // replaces. Ghostscript draws the inner group up to 30 levels lighter in green and blue where
    // the bar was under it and the stripe is green, and nowhere else: the standard has no such
    // term, and the mean is that much higher than the other tests'.
    [Test]
    [Arguments("Most")]
    [Arguments("Mul")]
    public void AGroupThatIsNotIsolatedInAKnockoutGroupThatIsNotIsolatedBlendsWithWhatIsUnderBoth(string state)
    {
        PdfDocument Drawn(string inner) => PageOf(document => Form(document,
            "0.2 0.2 0.2 rg 10 10 60 130 re f /" + state + " gs /Inner Do", Knockout,
            Resources(document, ("/Inner", Form(document, Blending, inner)))));

        ShouldBeWithinAndTellApart(Drawn(Transparency), Drawn(Isolated),
            nameof(AGroupThatIsNotIsolatedInAKnockoutGroupThatIsNotIsolatedBlendsWithWhatIsUnderBoth) + state, 1.2, 5);
    }

    // A triangle multiplied and a triangle screened that share the diagonal of the page. The
    // pixels of that edge hold some of each, composed one after the other, which is not what
    // the standard asks and is within the tolerance of every other page here.
    [Test]
    public void TwoObjectsOfAKnockoutGroupInDifferentBlendModesThatShareAnEdge() =>
        ShouldBeWithinAndTellApart(
            PageOf(document => Form(document,
                "/Mul gs 0.3 0.8 0.9 rg 20 20 m 180 20 l 20 130 l f /Scr gs 0.5 0.2 0.1 rg 180 20 m 180 130 l 20 130 l f", Knockout)),
            PageOf(document => Form(document,
                "/Mul gs 0.3 0.8 0.9 rg 20 20 m 180 20 l 20 130 l f /Mul gs 0.5 0.2 0.1 rg 180 20 m 180 130 l 20 130 l f", Knockout)),
            nameof(TwoObjectsOfAKnockoutGroupInDifferentBlendModesThatShareAnEdge), 0.7, 5);

    // Bitstream Charter, set so close that every letter lies over half of the one before it.
    private const string Crowded = "/F1 72 Tf -30 Tc 10 85 Td (HHHHH) Tj 0 -70 Td (mmmmm) Tj";

    private static PdfDocument Text(string state, string mode, string shown = Crowded, bool masked = false) =>
        Page($"/{state} gs 0 0 0.6 rg 1 0.5 0 RG 3 w BT {mode} Tr {shown} ET",
            (document, page) =>
            {
                using var stream = typeof(ShapeAndOpacityFidelityTests).Assembly.GetManifestResourceStream("Assets/bchr8a.pfb");
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                var font = FontProgramFonts.SimpleType1(document, FontProgramFonts.FontFileOf(copy.ToArray()), new PdfName("/WinAnsiEncoding"));
                document.Internals.AddObject(font);
                HandWritten.Resource(document, page, "/Font", "/F1", font);
                page.Elements.GetDictionary("/Resources").Elements["/ExtGState"] = new PdfLiteral(States);
                if (masked)
                    MaskTheText(document, page);
            });

    // A soft mask of half everywhere, under which text is painted as it is at an alpha of a half.
    private static void MaskTheText(PdfDocument document, PdfPage page)
    {
        var mask = HandWritten.Stream(document, "0.5 g 0 0 200 150 re f",
            ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 200 150]"),
            ("/Group", "<< /S /Transparency /CS /DeviceGray >>"), ("/Resources", "<< >>"));
        PdfDictionary Masked(bool knocksOut) => HandWritten.Object(document,
            ("/SMask", HandWritten.Object(document, ("/S", "/Luminosity"), ("/G", mask))), ("/TK", knocksOut ? "true" : "false"));
        page.Elements.GetDictionary("/Resources").Elements["/ExtGState"] =
            HandWritten.Object(document, ("/Masked", Masked(true)), ("/MaskedApart", Masked(false)));
    }

    // The glyphs of one text object replace one another where they overlap, which /TK asks for
    // unless it is false. Laid one over another, each overlap is darker than the letters.
    [Test]
    [Arguments("Half", 0.7, 1.4)]
    [Arguments("Mul", 0.9, 1.4)]
    public void TheGlyphsOfATextObjectKnockOneAnotherOut(string state, double within, double apart) =>
        ShouldBeWithinAndTellApart(Text(state, "0"), Text(state + "Apart", "0"),
            nameof(TheGlyphsOfATextObjectKnockOneAnotherOut) + state, within, apart, 0.002);

    // A soft mask is how opaque the glyphs are, as an alpha is, so they knock one another out
    // where they overlap. Ghostscript lays the whole text object down through the mask at once,
    // which is the same picture, and draws the same whatever /TK says; so the page far from its
    // drawing is this one drawn here with text knockout off, each glyph through the mask in turn.
    [Test]
    public void TheGlyphsOfATextObjectUnderASoftMaskKnockOneAnotherOut()
    {
        const string name = nameof(TheGlyphsOfATextObjectUnderASoftMaskKnockOneAnotherOut);
        var options = new PageRenderOptions { Scale = 2 };

        var laidOver = Fidelity.Of(Text("MaskedApart", "0", masked: true), name + "Control", options,
            ghostscriptDraws: Text("Masked", "0", masked: true));
        Console.WriteLine($"{name}: mean channel difference with text knockout off {laidOver.MeanChannelDifference:0.000}");
        Fidelity.Of(Text("Masked", "0", masked: true), name, options).ShouldBeWithin(0.7, 0.002);
        laidOver.MeanChannelDifference.Should().BeGreaterThan(1.4);
    }

    [Test]
    public void TheGlyphsOfATextObjectAreLaidOverOneAnotherWhereTextKnockoutIsOff() =>
        ShouldBeWithinAndTellApart(Text("HalfApart", "0"), Text("Half", "0"),
            nameof(TheGlyphsOfATextObjectAreLaidOverOneAnotherWhereTextKnockoutIsOff), 0.6, 1.4, 0.002);

    // Filled and stroked, the stroke of each glyph replaces the half of it that lies over the
    // fill. The letters are set apart, because Ghostscript strokes a whole string after it has
    // filled it, so that a later letter's fill does not replace an earlier one's stroke, where
    // here each glyph is filled and stroked in its turn. The page that is far from Ghostscript's
    // is this one drawn with text knockout off: Ghostscript's own is the same either way, because
    // it fills and strokes as one object whatever /TK says.
    [Test]
    public void TheStrokeOfAGlyphReplacesItsFillWhereTextKnocksOut()
    {
        const string apart = "/F1 60 Tf 6 Tc 8 85 Td (Hamb) Tj 0 -65 Td (urge) Tj";
        const string name = nameof(TheStrokeOfAGlyphReplacesItsFillWhereTextKnocksOut);
        var options = new PageRenderOptions { Scale = 2 };

        var laidOver = Fidelity.Of(Text("HalfApart", "2", apart), name + "Control", options, ghostscriptDraws: Text("Half", "2", apart));
        Console.WriteLine($"{name}: mean channel difference with text knockout off {laidOver.MeanChannelDifference:0.000}");
        Fidelity.Of(Text("Half", "2", apart), name, options).ShouldBeWithin(1.3, 0.008);
        laidOver.MeanChannelDifference.Should().BeGreaterThan(2.5);
    }

    // Glyphs that are 60 points wide and advance by 40. The first is a shape in the text's
    // colour, of two bars that cross; the second paints in two colours of its own; the third is
    // a stencil of eight samples by eight.
    private static PdfDocument Type3Text(string state) =>
        Page($"/{state} gs 0 0 0.6 rg BT /T3 60 Tf 15 80 Td (abca) Tj 0 -65 Td (cbab) Tj ET", (document, page) =>
        {
            var glyphs = HandWritten.Object(document,
                ("/a", HandWritten.Stream(document, "667 0 0 0 1000 1000 d1 0 300 1000 300 re f 350 0 300 900 re f")),
                ("/b", HandWritten.Stream(document, "667 0 d0 0.9 0.1 0.1 rg 0 0 700 700 re f 1 0.8 0 rg 300 200 700 700 re f")),
                ("/c", HandWritten.Stream(document, "667 0 0 0 1000 1000 d1 q 1000 0 0 900 0 0 cm BI /W 8 /H 8 /IM true /BPC 1 /D [1 0] ID " +
                                                    "\u00F0\u00F0\u00F0\u00F0\u00FF\u00FF\u00FF\u00FF EI Q")));
            HandWritten.Resource(document, page, "/Font", "/T3", HandWritten.Object(document,
                ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 1000 1000]"), ("/FontMatrix", "[0.001 0 0 0.001 0 0]"),
                ("/CharProcs", glyphs), ("/Encoding", "<< /Type /Encoding /Differences [97 /a /b /c] >>"),
                ("/FirstChar", "97"), ("/LastChar", "99"), ("/Widths", "[667 667 667]"), ("/Resources", "<< >>")));
            page.Elements.GetDictionary("/Resources").Elements["/ExtGState"] = new PdfLiteral(States);
        });

    // Each thing a Type 3 glyph paints replaces what the text object painted under it, in the
    // same glyph and in the glyphs before it. Most of what differs is the inner edge of the
    // stencil, whose samples are blended here and stepped by Ghostscript.
    [Test]
    [Arguments("Half")]
    [Arguments("Mul")]
    public void Type3GlyphsKnockOneAnotherOut(string state) =>
        ShouldBeWithinAndTellApart(Type3Text(state), Type3Text(state + "Apart"),
            nameof(Type3GlyphsKnockOneAnotherOut) + state, 1, 4, 0.002);

    // Ghostscript passes over /AIS, so what is compared is that the group is painted at its alpha
    // and not at less. Where it lies over nothing the knockout group painted, as here, the
    // standard asks for the same page. The render says that the alpha is taken for opacity.
    [Test]
    public void AGroupComposedApartWhoseAlphaIsShapeIsPaintedAtThatAlpha()
    {
        const string name = nameof(AGroupComposedApartWhoseAlphaIsShapeIsPaintedAtThatAlpha);
        static PdfDocument Drawn(string alpha) => PageOf(document => Form(document,
            "0.2 0.2 0.2 rg 5 5 10 10 re f /State gs /Inner Do", Knockout, HandWritten.Object(document,
                ("/ExtGState", "<< /State << /ca " + alpha + " /AIS true >> >>"),
                ("/XObject", HandWritten.Object(document, ("/Inner", Form(document, Blending, Transparency)))))));
        var options = new PageRenderOptions { Scale = 2 };

        var atLess = Fidelity.Of(Drawn("0.6"), name + "Control", options, ghostscriptDraws: Drawn("0.36"));
        Console.WriteLine($"{name}: mean channel difference from the page at the square of the alpha {atLess.MeanChannelDifference:0.000}");
        Fidelity.Of(Drawn("0.6"), name, options).ShouldBeWithin(0.8, 0.001);
        atLess.MeanChannelDifference.Should().BeGreaterThan(4);

        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        Saved.Open(Saved.Bytes(Drawn("0.6"))).Pages[0].Render(canvas).Diagnostics
            .Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().Equal("UnsupportedFeature /Group");
    }
}
