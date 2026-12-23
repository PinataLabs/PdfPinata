using System;
using System.Globalization;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// A group or a page that names a gray blending space, drawn to an output that is not sRGB
/// (#622): it is composed in gray, and in a gray of that output.
/// </summary>
[Rasterizing]
public class GrayGroupInAnOutputTests
{
    public enum Output
    {
        None,
        Srgb,
        DisplayP3,
        AdobeRgb,
        ProofOnSrgb,
        ProofOnDisplayP3,
        ProofWithThePressesBlack
    }

    private const string DeviceGray = "/DeviceGray";
    private const string CalGray = "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]";
    private const string IccGray = "ICC gray";

    private static readonly string[] Lights =
    [
        "1 0 0", "0 1 0", "0 0 1", "1 1 0", "0 1 1", "1 0 1",
        "0.5 0.5 0.5", "0.2 0.4 0.6", "0.9 0.6 0.1", "0 0 0", "1 1 1", "0.3 0.7 0.2"
    ];

    private static PageRenderOptions OptionsOf(Output output)
    {
        var fogra = IccColorManagement.Fogra39Coated;
        return new PageRenderOptions
        {
            ColorManagement = output switch
            {
                Output.None => null,
                Output.Srgb => new IccColorManagement(fogra, PageColorProfile.Read(Profiles.Srgb)),
                Output.DisplayP3 => new IccColorManagement(fogra, IccColorManagement.DisplayP3),
                Output.AdobeRgb => new IccColorManagement(fogra, IccColorManagement.AdobeRgb),
                Output.ProofOnSrgb => new IccColorManagement(fogra, null, fogra),
                Output.ProofWithThePressesBlack => new IccColorManagement(fogra, null, fogra, blackPointCompensation: false),
                _ => new IccColorManagement(fogra, IccColorManagement.DisplayP3, fogra)
            }
        };
    }

    private static PdfItem SpaceOf(PdfDocument document, string space) =>
        space == IccGray ? Profiles.IccBased(document, Profiles.LinearGray, 1) : new PdfLiteral(space);

    private static PdfDictionary GroupOf(PdfDocument document, string space)
    {
        var group = HandWritten.Object(document, ("/S", "/Transparency"), ("/I", "true"));
        group.Elements["/CS"] = SpaceOf(document, space);
        return group;
    }

    /// <summary>A page whose content is composed in a space, by its own group or by a form's.</summary>
    private static PdfDocument Page(string content, string space, bool onThePage, int width = 20, int height = 20) =>
        HandWritten.Page(onThePage ? content : "/Fm0 Do", width, height, (document, page) =>
        {
            const string states = "<< /G << /BM /Multiply >> /Half << /ca 0.5 >> >>";
            if (onThePage)
            {
                HandWritten.Resource(document, page, "/ExtGState", "/G", HandWritten.Object(document, ("/BM", "/Multiply")));
                HandWritten.Resource(document, page, "/ExtGState", "/Half", HandWritten.Object(document, ("/ca", "0.5")));
                page.Elements["/Group"] = GroupOf(document, space);
                return;
            }

            HandWritten.Resource(document, page, "/XObject", "/Fm0", HandWritten.Stream(document, content,
                ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", $"[0 0 {width} {height}]"),
                ("/Group", GroupOf(document, space)), ("/Resources", $"<< /ExtGState {states} >>")));
        });

    private static (SKColor Middle, string[] Reported) Rendered(PdfDocument document, Output output)
    {
        var page = Saved.Open(Saved.Bytes(document)).Pages[0];
        var options = OptionsOf(output);
        using var bitmap = page.ToSKBitmap(options);
        using var canvas = new SKCanvas(new SKBitmap(20, 20));
        var reported = page.Render(canvas, options).Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject);

        // The bytes and not GetPixel, which converts a tagged bitmap's pixel to sRGB.
        var pixel = bitmap.GetPixelSpan().Slice(bitmap.RowBytes * 10 + 10 * 4, 4);
        return (bitmap.ColorType == SKColorType.Bgra8888 ? new SKColor(pixel[2], pixel[1], pixel[0]) : new SKColor(pixel[0], pixel[1], pixel[2]),
            [.. reported]);
    }

    [Test]
    [MatrixDataSource]
    public void RedIsTheGrayOfItsLuminanceInAnyOutput(
        [Matrix(Output.None, Output.Srgb, Output.DisplayP3, Output.AdobeRgb, Output.ProofOnSrgb, Output.ProofOnDisplayP3)] Output output,
        [Matrix(DeviceGray, CalGray, IccGray)] string space,
        [Matrix(true, false)] bool onThePage)
    {
        var (pixel, reported) = Rendered(Page("/G gs 1 0 0 rg 0 0 20 20 re f", space, onThePage), output);

        Console.WriteLine($"{output}, {space}, on the page {onThePage}: {pixel}");
        pixel.Green.Should().Be(pixel.Red);
        pixel.Blue.Should().Be(pixel.Red);
        pixel.Red.Should().Be(output switch
        {
            Output.AdobeRgb => 129,
            _ => 130
        });
        reported.Should().BeEmpty();
    }

    [Test]
    [Arguments("/DeviceRGB", false)]
    [Arguments("[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] >>]", false)]
    [Arguments("/DeviceCMYK", true)]
    [Arguments("[/Lab << /WhitePoint [0.9642 1 0.8249] >>]", true)]
    public void OnlyASpaceThatIsNotComposedInIsReported(string space, bool isReported)
    {
        foreach (var output in Enum.GetValues<Output>())
        {
            var (pixel, reported) = Rendered(Page("/G gs 1 0 0 rg 0 0 20 20 re f", space, true), output);

            reported.Should().Equal(isReported ? ["UnsupportedFeature /CS"] : [], "{0}", output);
            pixel.Red.Should().BeGreaterThan(pixel.Green, "{0}", output);
        }
    }

    // What is printed is the gray. Proofed first and turned to gray after, pure green is 161 and not 220.
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AProofPrintsTheGrayAndNotTheColourItWasMadeOf(bool onThePage)
    {
        foreach (var light in Lights)
        {
            var gray = Rendered(Page(light + " rg 0 0 20 20 re f", DeviceGray, onThePage), Output.None).Middle.Red;
            var level = (gray / 255.0).ToString("0.00000", CultureInfo.InvariantCulture);
            var printed = Rendered(HandWritten.Page(level + " g 0 0 20 20 re f", 20, 20), Output.ProofOnSrgb).Middle;

            var pixel = Rendered(Page(light + " rg 0 0 20 20 re f", DeviceGray, onThePage), Output.ProofOnSrgb).Middle;

            Console.WriteLine($"{light}: {pixel}, and the gray printed {printed}");
            ((int)pixel.Red).Should().BeCloseTo(printed.Red, 1, light);
            ((int)pixel.Green).Should().BeCloseTo(printed.Green, 1, light);
            ((int)pixel.Blue).Should().BeCloseTo(printed.Blue, 1, light);
        }
    }

    private const string Cell = "0 0.8 0.2 rg 0 0 5 5 re f";

    private static readonly (string What, string Before, string Inside)[] SetBeforeTheGroup =
    [
        ("nothing", "", "0 0 20 20 re f"),
        ("a device colour", "0 0.8 0.2 rg", "0 0 20 20 re f"),
        ("a stroking colour", "0 0.8 0.2 RG 20 w", "0 10 m 20 10 l S"),
        ("a space, and a colour of it inside", "/Cal cs", "0 0.8 0.2 sc 0 0 20 20 re f"),
        ("a coloured pattern", "/Pattern cs /Coloured scn", "0 0 20 20 re f"),
        ("an uncoloured pattern", "/Over cs 0 0.8 0.2 /Uncoloured scn", "0 0 20 20 re f"),
        ("a shading pattern", "/Pattern cs /Shaded scn", "0 0 20 20 re f")
    ];

    /// <summary>A gray form drawn after <paramref name="before"/>, with what the resources need for it.</summary>
    private static PdfDocument AfterSetting(string before, string inside) =>
        HandWritten.Page(before + " /Fm0 Do", 20, 20, (document, page) =>
        {
            const string cal = "[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] >>]";
            HandWritten.Resource(document, page, "/ColorSpace", "/Cal", new PdfLiteral(cal));
            HandWritten.Resource(document, page, "/ColorSpace", "/Over", new PdfLiteral("[/Pattern /DeviceRGB]"));
            HandWritten.Resource(document, page, "/Pattern", "/Coloured", Tiling(document, Cell, 1));
            HandWritten.Resource(document, page, "/Pattern", "/Uncoloured", Tiling(document, "0 0 5 5 re f", 2));
            HandWritten.Resource(document, page, "/Pattern", "/Shaded", HandWritten.Object(document, ("/PatternType", "2"),
                ("/Shading", "<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 20 0] /Extend [true true] /Function << /FunctionType 2 /Domain [0 1] /N 1 /C0 [0 0.8 0.2] /C1 [0 0.8 0.2] >> >>")));
            HandWritten.Resource(document, page, "/XObject", "/Fm0", HandWritten.Stream(document, inside,
                ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 20 20]"), ("/Group", GroupOf(document, DeviceGray))));
        });

    private static PdfDictionary Tiling(PdfDocument document, string cell, int paintType, params (string, object)[] more) =>
        HandWritten.Stream(document, cell,
            [("/PatternType", "1"), ("/PaintType", paintType.ToString(CultureInfo.InvariantCulture)), ("/TilingType", "1"),
                ("/BBox", "[0 0 5 5]"), ("/XStep", "5"), ("/YStep", "5"), .. more]);

    private static void ShouldPrintTheGrayOf(SKColor pixel, SKColor gray, string what, Output proof = Output.ProofOnSrgb)
    {
        var level = (gray.Red / 255.0).ToString("0.00000", CultureInfo.InvariantCulture);
        var printed = Rendered(HandWritten.Page(level + " g 0 0 20 20 re f", 20, 20), proof).Middle;

        Console.WriteLine($"{what}: {pixel}, and the gray {gray} printed {printed}");
        ((int)pixel.Red).Should().BeCloseTo(printed.Red, 1, what);
        ((int)pixel.Green).Should().BeCloseTo(printed.Green, 1, what);
        ((int)pixel.Blue).Should().BeCloseTo(printed.Blue, 1, what);
    }

    [Test]
    public void AProofPrintsTheGrayOfAColourSetBeforeTheGroup()
    {
        foreach (var (what, before, inside) in SetBeforeTheGroup)
        {
            var document = AfterSetting(before, inside);
            var gray = Rendered(document, Output.None).Middle;

            ShouldPrintTheGrayOf(Rendered(AfterSetting(before, inside), Output.ProofOnSrgb).Middle, gray, what);
        }
    }

    [Test]
    public void AProofPrintsTheBlackAGrayPageStartsIn()
    {
        var pixel = Rendered(Page("0 0 20 20 re f", DeviceGray, true), Output.ProofWithThePressesBlack).Middle;

        ShouldPrintTheGrayOf(pixel, SKColors.Black, "a page", Output.ProofWithThePressesBlack);
        pixel.Red.Should().BeGreaterThan(20);
    }

    // ISO 32000-1 11.7.5.3: a group is converted under the intent in force where it is painted.
    [Test]
    [Arguments("RelativeColorimetric")]
    [Arguments("AbsoluteColorimetric")]
    [Arguments("Perceptual")]
    [Arguments("Saturation")]
    public void AProofPrintsAGrayGroupUnderTheIntentItIsPaintedUnder(string intent)
    {
        foreach (var level in new[] { "0", "0.25", "0.5", "0.75", "1" })
        {
            var fill = level + " g 0 0 20 20 re f";
            var printed = Rendered(HandWritten.Page($"/{intent} ri {fill}", 20, 20), Output.ProofWithThePressesBlack).Middle;

            foreach (var inside in new[] { fill, "/RelativeColorimetric ri " + fill, "/Perceptual ri /Fm0 Do" })
            {
                var pixel = Rendered(HandWritten.Page($"/{intent} ri /Fm0 Do", 20, 20, (document, page) =>
                {
                    var form = Gray(document, inside);
                    if (inside.EndsWith("Do", StringComparison.Ordinal))
                        form.Elements["/Resources"] = HandWritten.Object(document, ("/XObject", HandWritten.Object(document, ("/Fm0", Gray(document, fill)))));
                    HandWritten.Resource(document, page, "/XObject", "/Fm0", form);
                }), Output.ProofWithThePressesBlack).Middle;

                Console.WriteLine($"{intent}, {inside}: {pixel}, printed {printed}");
                ((int)pixel.Red).Should().BeCloseTo(printed.Red, 1, inside);
                ((int)pixel.Green).Should().BeCloseTo(printed.Green, 1, inside);
                ((int)pixel.Blue).Should().BeCloseTo(printed.Blue, 1, inside);
            }
        }

        static PdfDictionary Gray(PdfDocument document, string content) => HandWritten.Stream(document, content,
            ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 20 20]"), ("/Group", GroupOf(document, DeviceGray)));
    }

    // The page's own group is converted under the default intent, whatever its content sets.
    [Test]
    public void AProofPrintsAGrayPageUnderTheDefaultIntent()
    {
        var printed = Rendered(HandWritten.Page("1 g 0 0 20 20 re f", 20, 20), Output.ProofOnSrgb).Middle;

        Rendered(Page("/AbsoluteColorimetric ri 1 g 0 0 20 20 re f", DeviceGray, true), Output.ProofOnSrgb).Middle.Should().Be(printed);
    }

    [Test]
    public void WhatFollowsTheGroupIsProofedAsBeforeIt()
    {
        static PdfDocument Document(string between) => HandWritten.Page("0 0.8 0.2 rg " + between + " 0 0 20 20 re f", 20, 20,
            (document, page) => HandWritten.Resource(document, page, "/XObject", "/Fm0", HandWritten.Stream(document, "1 0 0 rg 0 0 5 5 re f",
                ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 20 20]"), ("/Group", GroupOf(document, DeviceGray)))));

        Rendered(Document("/Fm0 Do"), Output.ProofOnSrgb).Middle.Should().Be(Rendered(Document(""), Output.ProofOnSrgb).Middle);
    }

    [Test]
    public void AGrayGroupInACellPaintedInAGrayGroupIsProofedOnce()
    {
        static PdfDocument Document() => Page("/Pattern cs /P scn 0 0 20 20 re f", DeviceGray, true);
        static PdfDocument WithPattern()
        {
            var document = Document();
            var page = document.Pages[0];
            var inner = HandWritten.Stream(document, "0 g 0 0 5 5 re f", ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 5 5]"),
                ("/Group", GroupOf(document, DeviceGray)));
            HandWritten.Resource(document, page, "/Pattern", "/P", Tiling(document, "/In Do", 1,
                ("/Resources", HandWritten.Object(document, ("/XObject", HandWritten.Object(document, ("/In", inner)))))));
            return document;
        }

        ShouldPrintTheGrayOf(Rendered(WithPattern(), Output.ProofWithThePressesBlack).Middle, SKColors.Black, "a cell",
            Output.ProofWithThePressesBlack);
    }

    private static readonly string[] Pure = ["0 1 0", "1 0 0", "0 0 1", "0.5 0.5 0.5", "0 0 0"];

    /// <summary>
    /// A gray group that paints in the colour it is given, on the page, in an uncoloured pattern's
    /// cell, in a Type 3 glyph that is a shape, or in such a glyph of such a cell.
    /// </summary>
    private static PdfDocument GrayGroupIn(string place, string setting, string inGroup = "0 0 20 20 re f", string after = "",
        string intent = "", string afterGroup = "")
    {
        var content = place switch
        {
            "a cell" or "a glyph in a cell" => $"/Over cs {setting.Replace("rg", "/P scn")} 0 0 20 20 re f",
            "a glyph" => setting + " BT /T3 20 Tf (a) Tj ET",
            _ => setting + " /In Do"
        };
        return HandWritten.Page(content + after, 20, 20, (document, page) =>
        {
            var groups = HandWritten.Object(document, ("/In", HandWritten.Stream(document, inGroup, ("/Type", "/XObject"),
                ("/Subtype", "/Form"), ("/BBox", "[0 0 20 20]"), ("/Group", GroupOf(document, DeviceGray)))));
            var glyph = HandWritten.Stream(document, $"1000 0 0 0 1000 1000 d1 {intent} 50 0 0 50 0 0 cm /In Do{afterGroup}");
            var font = HandWritten.Object(document,
                ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 1000 1000]"), ("/FontMatrix", "[0.001 0 0 0.001 0 0]"),
                ("/CharProcs", HandWritten.Object(document, ("/a", glyph))), ("/Encoding", "<< /Type /Encoding /Differences [97 /a] >>"),
                ("/FirstChar", "97"), ("/LastChar", "97"), ("/Widths", "[1000]"),
                ("/Resources", HandWritten.Object(document, ("/XObject", groups))));
            var cell = HandWritten.Stream(document, place == "a cell" ? "/In Do" + afterGroup : "BT /T3 20 Tf (a) Tj ET",
                ("/PatternType", "1"), ("/PaintType", "2"), ("/TilingType", "1"), ("/BBox", "[0 0 20 20]"), ("/XStep", "20"), ("/YStep", "20"),
                ("/Resources", HandWritten.Object(document, ("/XObject", groups),
                    ("/Font", HandWritten.Object(document, ("/T3", font))))));
            HandWritten.Resource(document, page, "/XObject", "/In", groups.Elements["/In"]);
            HandWritten.Resource(document, page, "/Font", "/T3", font);
            HandWritten.Resource(document, page, "/ColorSpace", "/Over", new PdfLiteral("[/Pattern /DeviceRGB]"));
            HandWritten.Resource(document, page, "/Pattern", "/P", cell);
            HandWritten.Resource(document, page, "/Pattern", "/Uncoloured", Tiling(document, "0 0 5 5 re f", 2));
        });
    }

    // #631: a cell and a glyph that paint in one colour, whatever they set, kept it proofed in a gray group.
    [Test]
    [MatrixDataSource]
    public void AProofPrintsTheGrayOfTheOneColourACellOrAGlyphPaintsIn(
        [Matrix("a cell", "a glyph", "a glyph in a cell")] string place,
        [Matrix(Output.ProofOnSrgb, Output.ProofOnDisplayP3, Output.ProofWithThePressesBlack)] Output output)
    {
        foreach (var colour in Pure)
        {
            var onThePage = Rendered(GrayGroupIn("the page", colour + " rg"), output).Middle;

            var (pixel, reported) = Rendered(GrayGroupIn(place, colour + " rg"), output);

            Console.WriteLine($"{colour}: {pixel}, and {onThePage} on the page");
            ((int)pixel.Red).Should().BeCloseTo(onThePage.Red, 1, colour);
            ((int)pixel.Green).Should().BeCloseTo(onThePage.Green, 1, colour);
            ((int)pixel.Blue).Should().BeCloseTo(onThePage.Blue, 1, colour);
            reported.Should().BeEmpty();
        }
    }

    // Its stroke is that colour too.
    [Test]
    [Arguments("a cell")]
    [Arguments("a glyph")]
    public void AStrokeInTheGroupIsTheGrayOfTheOneColour(string place) =>
        Rendered(GrayGroupIn(place, "0 1 0 rg", "20 w 0 10 m 20 10 l S"), Output.ProofOnSrgb).Middle
            .Should().Be(Rendered(GrayGroupIn("the page", "0 1 0 rg"), Output.ProofOnSrgb).Middle);

    [Test]
    public void AGlyphPaintedInAnUncolouredPatternIsTheGrayOfThePatternsColour()
    {
        const string setting = "/Over cs 0 1 0 /Uncoloured scn";

        Rendered(GrayGroupIn("a glyph", setting), Output.ProofOnSrgb).Middle
            .Should().Be(Rendered(GrayGroupIn("the page", "0 1 0 rg"), Output.ProofOnSrgb).Middle);
    }

    // The text's colour was converted under the intent the text is shown under, which a glyph that
    // is a shape does not change. What it changes is the intent its group is printed under.
    [Test]
    public void AGlyphsOwnIntentDoesNotConvertTheTextsColourAgain()
    {
        const string absolute = "/AbsoluteColorimetric ri", ink = " 0 0 0 1 k";
        var gray = Rendered(GrayGroupIn("the page", ink), Output.Srgb).Middle.Red / 255.0;

        var pixel = Rendered(GrayGroupIn("a glyph", ink, intent: absolute), Output.ProofOnSrgb).Middle;

        pixel.Should().Be(Rendered(GrayGroupIn("the page", FormattableString.Invariant($"{absolute} {gray:0.00000} g")), Output.ProofOnSrgb).Middle);
        pixel.Should().NotBe(Rendered(GrayGroupIn("the page", absolute + ink), Output.ProofOnSrgb).Middle);
    }

    // The cell is recorded once for each colour, and what is printed of two colours alike is not always one gray.
    [Test]
    public void TwoColoursThatPrintAlikeAreEachTheirOwnGrayInACell()
    {
        foreach (var colour in new[] { "0 1 0", "0 0.98 0", "0.02 1 0", "0 1 0.02", "0 0.96 0" })
        {
            var twice = Rendered(GrayGroupIn("a cell", "0 0.99 0 rg", after: $" {colour} /P scn 0 0 20 20 re f"), Output.ProofOnSrgb).Middle;

            twice.Should().Be(Rendered(GrayGroupIn("a cell", colour + " rg"), Output.ProofOnSrgb).Middle, colour);
        }
    }

    [Test]
    [Arguments("a cell")]
    [Arguments("a glyph")]
    [Arguments("a glyph in a cell")]
    public void WhatFollowsACellOrAGlyphWithAGrayGroupIsProofedAsBefore(string place)
    {
        foreach (var colour in Pure)
        {
            foreach (var after in new[] { " 0 0 20 20 re f", " /Over cs " + colour + " /Uncoloured scn 0 0 20 20 re f" })
            {
                var setting = place == "a glyph" ? "" : " " + colour + " rg";
                var pixel = Rendered(GrayGroupIn(place, colour + " rg", after: setting + after), Output.ProofOnSrgb).Middle;

                pixel.Should().Be(Rendered(HandWritten.Page(colour + " rg 0 0 20 20 re f", 20, 20), Output.ProofOnSrgb).Middle, colour + after);
            }
        }
    }

    [Test]
    [Arguments("a cell")]
    [Arguments("a glyph")]
    public void WhatACellOrAGlyphPaintsAfterItsGrayGroupIsProofedAsBefore(string place)
    {
        foreach (var colour in Pure)
        {
            foreach (var paint in new[] { " 0 0 20 20 re f", " 20 w 0 10 m 20 10 l S" })
            {
                var pixel = Rendered(GrayGroupIn(place, colour + " rg", afterGroup: paint), Output.ProofOnSrgb).Middle;

                pixel.Should().Be(Rendered(HandWritten.Page(colour + " rg 0 0 20 20 re f", 20, 20), Output.ProofOnSrgb).Middle, colour + paint);
            }
        }
    }

    // A device that cannot proof the grays leaves the colours to be proofed before it makes them gray.
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ADeviceThatCannotProofTheGraysStillShowsAProof(bool toldOfTheManagement)
    {
        var proof = new WithoutItsOwnProfile(OptionsOf(Output.ProofOnSrgb).ColorManagement);
        var page = Saved.Open(Saved.Bytes(Page("0 1 0 rg 0 0 20 20 re f", DeviceGray, true))).Pages[0];
        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        using var device = toldOfTheManagement ? new SkiaPageDevice(canvas, proof) : new SkiaPageDevice(canvas);

        PageRendering.Render(page, device, colorManagement: toldOfTheManagement ? proof : OptionsOf(Output.ProofOnSrgb).ColorManagement);

        device.ProofsGrays.Should().BeFalse();
        ((int)bitmap.GetPixel(10, 10).Green).Should().BeCloseTo(161, 1, "the gray of the light itself is 220");
    }

    // The colours are proofed already where the device says it proofs no grays, under any intent.
    [Test]
    public void AGrayGroupIsProofedOnceWhereOnlyItsOwnIntentConvertsTheOutput()
    {
        var proof = OptionsOf(Output.ProofWithThePressesBlack).ColorManagement;

        Drawn(new WithoutItsOwnProfile(proof, PageRenderingIntent.RelativeColorimetric))
            .Should().Be(Drawn(new WithoutItsOwnProfile(proof)));

        static SKColor Drawn(PageColorManagement management)
        {
            var document = HandWritten.Page("/AbsoluteColorimetric ri /Fm0 Do", 20, 20, (document, page) =>
                HandWritten.Resource(document, page, "/XObject", "/Fm0", HandWritten.Stream(document, "0 g 0 0 20 20 re f",
                    ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 20 20]"), ("/Group", GroupOf(document, DeviceGray)))));
            using var bitmap = Saved.Open(Saved.Bytes(document)).Pages[0].ToSKBitmap(new PageRenderOptions { ColorManagement = management });
            return bitmap.GetPixel(10, 10);
        }
    }

    /// <summary>A proof that has no conversion of its output's own profile, under one intent or under any.</summary>
    private sealed class WithoutItsOwnProfile(PageColorManagement proof, PageRenderingIntent? under = null) : PageColorManagement
    {
        public override PageColorProfile DefaultCmykProfile => proof.DefaultCmykProfile;

        public override PageColorProfile OutputProfile => proof.OutputProfile;

        public override PageColorManagement Unproofed => proof.Unproofed;

        public override PageColorConverter CreateConverter(PageColorProfile source, PageRenderingIntent intent) =>
            ReferenceEquals(source, OutputProfile) && intent == (under ?? intent) ? null : proof.CreateConverter(source, intent);
    }

    // A mask is not printed, so a press whose black is a dark gray does not let what it hides show.
    [Test]
    public void AGrayGroupInASoftMaskIsNotProofed()
    {
        var fogra = IccColorManagement.Fogra39Coated;
        var document = HandWritten.Page("/M gs 0 0 1 rg 0 0 20 20 re f", 20, 20, (document, page) =>
        {
            var inner = HandWritten.Stream(document, "0 g 0 0 20 20 re f", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 20 20]"), ("/Group", GroupOf(document, DeviceGray)));
            var mask = HandWritten.Stream(document, "/In Do", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 20 20]"), ("/Group", "<< /S /Transparency /CS /DeviceRGB >>"),
                ("/Resources", HandWritten.Object(document, ("/XObject", HandWritten.Object(document, ("/In", inner))))));
            HandWritten.Resource(document, page, "/ExtGState", "/M", HandWritten.Object(document,
                ("/SMask", HandWritten.Object(document, ("/S", "/Luminosity"), ("/G", mask)))));
        });
        var options = new PageRenderOptions
        {
            ColorManagement = new IccColorManagement(fogra, null, fogra, blackPointCompensation: false)
        };

        using var bitmap = Saved.Open(Saved.Bytes(document)).Pages[0].ToSKBitmap(options);

        bitmap.GetPixelSpan().Slice(bitmap.RowBytes * 10 + 40, 4).ToArray().Should().Equal(255, 255, 255, 255);
    }

    // A caller with a canvas and a device of its own names the colour management twice.
    [Test]
    public void ADeviceOfTheCallersOwnIsToldTheColourManagement()
    {
        var management = OptionsOf(Output.AdobeRgb).ColorManagement;
        var page = Saved.Open(Saved.Bytes(Page("1 0 0 rg 0 0 20 20 re f", DeviceGray, true))).Pages[0];
        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        using var device = new SkiaPageDevice(canvas, management);

        PageRendering.Render(page, device, colorManagement: management);

        bitmap.GetPixel(10, 10).Should().Be(new SKColor(129, 129, 129));
    }

    private static string Fills(string state) => string.Join(" ", Lights.Select((colour, index) =>
        $"{state} {colour} rg {index % 6 * 20} {index / 6 * 20} 20 20 re f"));

    [Test]
    [MatrixDataSource]
    public void TheGraysAreGhostscripts(
        [Matrix(Output.DisplayP3, Output.AdobeRgb)] Output output,
        [Matrix(DeviceGray, CalGray)] string space,
        [Matrix(true, false)] bool onThePage)
    {
        var content = Fills("/G gs") + " /Half gs 0.1 0.2 0.8 rg 0 10 120 20 re f";
        var name = nameof(TheGraysAreGhostscripts) + output + (space == DeviceGray ? "Device" : "Cal") + (onThePage ? "Page" : "Form");

        var here = Fidelity.Of(Page(content, space, onThePage, 120, 40), name, OptionsOf(output));

        Console.WriteLine($"{name}: {here.MeanChannelDifference:0.000}");
        here.ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0);
    }
}
