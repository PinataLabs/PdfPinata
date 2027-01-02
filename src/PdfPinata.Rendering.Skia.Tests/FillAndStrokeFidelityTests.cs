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
/// What one operator fills and strokes is one object, whose stroke replaces the fill under it
/// (ISO 32000-1 11.7.4.4): pages compared with Ghostscript's, and by pixel where Ghostscript does
/// not draw what the standard asks.
/// </summary>
/// <remarks>
/// Each page is also compared with Ghostscript's drawing of the same paint as two operators, which
/// do blend with one another. That has to be far outside the tolerance, which says the tolerance
/// tells the two apart.
/// </remarks>
[Rasterizing]
public class FillAndStrokeFidelityTests
{
    // (255, 255, 200), (100, 255, 200) and (200, 100, 255).
    private const string Backdrop = "1 1 0.78431 rg 0 0 200 150 re f ";
    private const string Colours = "0.39216 1 0.78431 rg 0.78431 0.39216 1 RG 20 w ";
    private const string Path = "50 40 100 70 re ";
    private const string Star = "30 20 m 100 130 l 170 20 l 30 95 l 170 95 l ";

    private const string AlphaIsShape = "/AIS true";
    private const string Masked = "masked";

    private static PdfDocument Page(string content, string state = "", string form = null, string band = "0.1 g 0 75 200 75 re f ") =>
        HandWritten.Page(Backdrop + content, page: (document, page) =>
        {
            var states = HandWritten.Object(document, ("/GS0", State(document, state)));
            var patterns = HandWritten.Object(document,
                ("/Across", "<< /PatternType 2 /Shading << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 200 0] " +
                    "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >> >>"),
                ("/Faint", HandWritten.Stream(document, "/Half gs 0 0 1 rg 0 0 20 20 re f",
                    ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 20 20]"),
                    ("/XStep", "20"), ("/YStep", "20"), ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>"))));
            var resources = page.Elements.GetDictionary("/Resources") ?? new PdfDictionary(document);
            page.Elements["/Resources"] = resources;
            resources.Elements["/ExtGState"] = states.Reference;
            resources.Elements["/Pattern"] = patterns.Reference;
            using (var stream = typeof(FillAndStrokeFidelityTests).Assembly.GetManifestResourceStream("Assets/bchr8a.pfb"))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                var font = FontProgramFonts.SimpleType1(document, FontProgramFonts.FontFileOf(copy.ToArray()), new PdfName("/WinAnsiEncoding"));
                document.Internals.AddObject(font);
                HandWritten.Resource(document, page, "/Font", "/F1", font);
            }

            if (form != null)
            {
                HandWritten.Resource(document, page, "/XObject", "/Fm0", HandWritten.Stream(document,
                    band + "/GS0 gs " + Colours + content[content.IndexOf('%')..].TrimStart('%'),
                    ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 200 150]"), ("/Group", form),
                    ("/Resources", HandWritten.Object(document, ("/ExtGState", states)))));
            }
        });

    private static PdfDictionary State(PdfDocument document, string entries)
    {
        var state = new PdfDictionary(document);
        document.Internals.AddObject(state);
        foreach (var entry in entries.Split(' ', StringSplitOptions.RemoveEmptyEntries).Chunk(2))
        {
            if (entry[0] != Masked)
            {
                state.Elements[entry[0]] = new PdfLiteral(entry[1]);
                continue;
            }

            var group = HandWritten.Stream(document, entry[1] + " g 0 0 200 150 re f", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 200 150]"), ("/Group", "<< /S /Transparency /CS /DeviceGray >>"), ("/Resources", "<< >>"));
            state.Elements["/SMask"] = HandWritten.Object(document, ("/S", "/Luminosity"), ("/G", group)).Reference;
        }

        return state;
    }

    private static SKColor[] Pixels(PdfDocument document, params (int X, int Y)[] at)
    {
        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);
        var result = document.Reopened().Pages[0].Render(canvas);
        result.Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().BeEmpty();
        return at.Select(point => bitmap.GetPixel(point.X, point.Y)).ToArray();
    }

    private static void ShouldBe(SKColor pixel, int red, int green, int blue, string where) =>
        new[] { Math.Abs(pixel.Red - red), Math.Abs(pixel.Green - green), Math.Abs(pixel.Blue - blue) }.Max()
            .Should().BeLessThanOrEqualTo(2, $"{where} is {pixel} and ought to be ({red}, {green}, {blue})");

    private static void ShouldBeWithinAndTellApart(PdfDocument document, PdfDocument twoOperators, string name, double apart,
        double meanChannelDifference = 0.6, double shareOverThreshold = 0.003)
    {
        var bytes = Saved.Bytes(document);
        var options = new PageRenderOptions { Scale = 2 };
        var control = Fidelity.Of(Saved.Open(bytes), name + "Control", options, ghostscriptDraws: twoOperators);
        Console.WriteLine($"{name}: mean channel difference from two operators {control.MeanChannelDifference:0.000} (more than {apart})");
        Fidelity.Of(Saved.Open(bytes), name, options).ShouldBeWithin(meanChannelDifference, shareOverThreshold);
        control.MeanChannelDifference.Should().BeGreaterThan(apart);
        Pixels(Saved.Open(bytes));
    }

    [Test]
    [Arguments("Multiply", "/BM /Multiply", 200, 100, 200, 100, 255, 157)]
    [Arguments("Half", "/ca 0.5 /CA 0.5", 227, 177, 227, 177, 255, 200)]
    [Arguments("MultiplyHalf", "/BM /Multiply /ca 0.5 /CA 0.5", 227, 177, 200, 177, 255, 178)]
    [Arguments("FaintStroke", "/ca 0.7 /CA 0.3", 238, 208, 217, 146, 255, 200)]
    [Arguments("FaintFill", "/ca 0.3 /CA 0.7", 216, 146, 239, 208, 255, 200)]
    [Arguments("MultiplyFaintStroke", "/BM /Multiply /ca 0.7 /CA 0.3", 238, 208, 200, 146, 255, 170)]
    [Arguments("Difference", "/BM /Difference", 55, 155, 55, 155, 0, 0)]
    [Arguments("OpaqueFill", "/CA 0.5", 227, 177, 227, 100, 255, 200)]
    [Arguments("InvisibleStroke", "/CA 0", 255, 255, 200, 100, 255, 200)]
    [Arguments("Masked", "masked 0.5", 228, 178, 227, 178, 255, 200)]
    [Arguments("MaskedMultiply", "masked 0.5 /BM /Multiply", 228, 178, 200, 178, 255, 178)]
    public void TheStrokeOfAPathReplacesItsFill(string name, string state, int red, int green, int blue,
        int fillRed, int fillGreen, int fillBlue)
    {
        var document = Page("/GS0 gs " + Colours + Path + "B", state);

        var pixels = Pixels(document, (45, 75), (55, 75), (100, 75));
        ShouldBe(pixels[0], red, green, blue, "the outer half of the stroke");
        ShouldBe(pixels[1], red, green, blue, "the inner half, over the fill,");
        ShouldBe(pixels[2], fillRed, fillGreen, fillBlue, "the fill");
        ShouldBeWithinAndTellApart(Page("/GS0 gs " + Colours + Path + "B", state), Page("/GS0 gs " + Colours + Path + "f " + Path + "S", state),
            nameof(TheStrokeOfAPathReplacesItsFill) + name, 0.75, 0.5);
    }

    // Sharp corners, whose miters are the farthest a stroke reaches, filled by the other rule and closed.
    [Test]
    public void TheMitersOfAStarAreWhole() =>
        ShouldBeWithinAndTellApart(Page("/GS0 gs " + Colours + "8 w " + Star + "b*", "/BM /Multiply /ca 0.8 /CA 0.6"),
            Page("/GS0 gs " + Colours + "8 w " + Star + "h f* " + Star + "s", "/BM /Multiply /ca 0.8 /CA 0.6"),
            nameof(TheMitersOfAStarAreWhole), 1.5, shareOverThreshold: 0.006);

    [Test]
    [Arguments("GradientStroke", "/Pattern CS /Across SCN ", "/CA 0.5")]
    [Arguments("GradientFill", "/Pattern cs /Across scn ", "/CA 0.5 /BM /Multiply")]
    public void APatternPaintsTheSameWay(string name, string pattern, string state) =>
        ShouldBeWithinAndTellApart(Page("/GS0 gs " + Colours + pattern + Path + "B", state),
            Page("/GS0 gs " + Colours + pattern + Path + "f " + Path + "S", state),
            nameof(APatternPaintsTheSameWay) + name, 1.5);

    // The alpha of a pattern's cell is how opaque the stroke is, as the graphics state's is.
    // Ghostscript makes no group where both alphas are 1 and the mode is Normal, without a look at
    // the cell, so it is compared with its drawing at an alpha a shade below.
    [Test]
    public void AStrokeOfAPatternWhoseCellIsNotOpaqueReplacesTheFill()
    {
        const string content = "/GS0 gs " + Colours + "/Pattern CS /Faint SCN " + Path + "B";
        Fidelity.Of(Page(content), nameof(AStrokeOfAPatternWhoseCellIsNotOpaqueReplacesTheFill), new PageRenderOptions { Scale = 2 },
            ghostscriptDraws: Page(content, "/ca 0.996 /CA 0.996")).ShouldBeWithin(0.5, 0.003);
    }

    // The dark band in the form is under the upper half of the path: gone from under it where the
    // form knocks out, and blended with where it does not.
    [Test]
    [Arguments("Knockout", "<< /S /Transparency /K true >>", "")]
    [Arguments("IsolatedKnockout", "<< /S /Transparency /I true /K true >>", "")]
    [Arguments("Group", "<< /S /Transparency >>", "")]
    [Arguments("KnockoutMultiply", "<< /S /Transparency /K true >>", "/BM /Multiply")]
    [Arguments("GroupMultiply", "<< /S /Transparency >>", "/BM /Multiply")]
    public void ThePathInsideAGroup(string name, string group, string mode)
    {
        var document = Page("/Fm0 Do %" + Path + "B", "/ca 0.7 /CA 0.3 " + mode, group);
        var outer = Pixels(document, (45, 110), (55, 110), (45, 50), (55, 50));
        outer[1].Should().Be(outer[0]);
        outer[3].Should().Be(outer[2]);

        Fidelity.Of(Page("/Fm0 Do %" + Path + "B", "/ca 0.7 /CA 0.3 " + mode, group), nameof(ThePathInsideAGroup) + name,
            new PageRenderOptions { Scale = 2 }).ShouldBeWithin(1, 0.003);
    }

    // Ghostscript draws the stroke at the fill's alpha under a soft mask, a half of 0.7 and not of 0.3.
    [Test]
    public void UnderASoftMaskTheStrokeKeepsItsOwnAlpha()
    {
        var pixels = Pixels(Page("/GS0 gs " + Colours + Path + "B", "masked 0.5 /ca 0.7 /CA 0.3"), (45, 75), (55, 75), (100, 75));

        ShouldBe(pixels[0], 247, 232, 208, "the outer half of the stroke");
        ShouldBe(pixels[1], 247, 232, 208, "the inner half, over the fill,");
        ShouldBe(pixels[2], 201, 255, 200, "the fill");
    }

    // An alpha that is shape replaces only so much of the fill (11.6.4.3). Ghostscript ignores /AIS.
    [Test]
    [Arguments(AlphaIsShape + " /ca 1 /CA 0.5")]
    [Arguments(AlphaIsShape + " masked 0.5")]
    public void AStrokeWhoseAlphaIsShapeReplacesOnlySoMuchOfTheFill(string state)
    {
        var masked = state.Contains(Masked);
        var pixels = Pixels(Page("/GS0 gs " + Colours + Path + "B", state), (45, 75), (55, 75));

        ShouldBe(pixels[0], 228, 178, 228, "the outer half of the stroke");
        ShouldBe(pixels[1], masked ? 189 : 150, 178, 228, "the inner half, over the fill,");
    }

    // What such a stroke leaves of the fill ought to be blended with the page by itself. The device
    // mixes the two first, and says so.
    [Test]
    [Arguments("/ca 1 /CA 0.5")]
    [Arguments("masked 0.5")]
    public void AStrokeWhoseAlphaIsShapeInABlendModeIsReported(string state)
    {
        using var bitmap = new SKBitmap(200, 150);
        using var canvas = new SKCanvas(bitmap);

        var result = Page("/GS0 gs " + Colours + Path + "B", "/BM /Difference " + AlphaIsShape + " " + state).Reopened().Pages[0].Render(canvas);

        result.Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().Equal("UnsupportedFeature /Group");
    }

    // The fill and stroke of a glyph are one object whatever /TK says, as in Ghostscript.
    [Test]
    [Arguments("Knockout", "/TK true")]
    [Arguments("Apart", "/TK false")]
    public void TheStrokeOfAGlyphReplacesItsFill(string name, string knockout)
    {
        var state = "/BM /Multiply /ca 0.7 /CA 0.3 " + knockout;
        const string letter = "/GS0 gs " + Colours + "10 w BT /F1 190 Tf 50 10 Td ";

        ShouldBeWithinAndTellApart(Page(letter + "2 Tr (H) Tj ET", state), Page(letter + "0 Tr (H) Tj ET BT /F1 190 Tf 50 10 Td 1 Tr (H) Tj ET", state),
            nameof(TheStrokeOfAGlyphReplacesItsFill) + name, 2, 1, 0.01);
    }

    // A line of no width is a pixel wide at any scale, and the group it is drawn in has to hold it.
    // In a knockout group as large as the page there is no such group round the two.
    [Test]
    [Arguments(1)]
    [Arguments(0.25)]
    [Arguments(0.1)]
    public void AHairlineIsWholeAtAnyScale(double scale)
    {
        const string line = "0 w 0 0 0 RG ";
        var options = new PageRenderOptions { Scale = scale };
        for (var offset = 0; offset < 10; offset++)
        {
            var path = FormattableString.Invariant($"{50 + offset} {40 + offset} {100 + offset * 0.5} 70 re B");
            using var one = Page("/GS0 gs " + Colours + line + path, "/ca 0.5 /CA 0.5").Reopened().Pages[0].ToSKBitmap(options);
            using var inPage = Page("/Fm0 Do %" + line + path, "/ca 0.5 /CA 0.5", "<< /S /Transparency /K true >>", band: "")
                .Reopened().Pages[0].ToSKBitmap(options);

            one.Pixels.Zip(inPage.Pixels, (a, b) => Math.Abs(a.Red - b.Red)).Max().Should().BeLessThanOrEqualTo(2, path);
        }
    }
}
