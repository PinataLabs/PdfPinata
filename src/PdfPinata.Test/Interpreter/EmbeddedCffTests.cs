using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Interpreter.EmbeddedFonts;
using static PdfPinata.Test.Interpreter.FontProgramFonts;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Text set in a CFF font program embedded as <c>/FontFile3</c>: which glyph each code or CID
/// draws, and the outline that arrives at the device for it.
/// </summary>
/// <remarks>
/// Source Code Pro has 1000 units to the em, so an outline of it arrives as its charstring's
/// coordinates over 1000. Its <c>CFF </c> table cut out bare is what a <c>/Type1C</c> stream
/// holds. The CID-keyed font is <c>cid-keyed-sample.cff</c>, whose README says how it was made:
/// the CID of each glyph is its character, and it has 2048 units to the em.
/// </remarks>
public class EmbeddedCffTests
{
    [Test]
    [Arguments("A", 32, 0, 568, 656, 2)]
    [Arguments("H", 79, 0, 521, 656, 1)]
    [Arguments("B", 99, 0, 547, 656, 3)]
    [Arguments("\u00C1", 32, 0, 568, 867, 3)]
    public void AGlyphOfABareCffProgramArrivesWithTheBoundsAndContoursItsCharstringGives(
        string text, int xMin, int yMin, int xMax, int yMax, int contours)
    {
        var drawn = Bare($"BT /F1 10 Tf ({text}) Tj ET", new PdfName("/WinAnsiEncoding"));

        var path = drawn.Device.Fills.Single().Path;
        Near(Bounds(path), new Box(xMin / 1000.0, yMin / 1000.0, xMax / 1000.0, yMax / 1000.0));
        Figures(path).Should().Be(contours);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void TheSameProgramInAnOpenTypeFileDrawsTheSameOutlines()
    {
        var bare = Bare("BT /F1 10 Tf (AH) Tj ET", new PdfName("/WinAnsiEncoding"));
        var whole = Simple("BT /F1 10 Tf (AH) Tj ET", SourceCodePro(), "/OpenType", new PdfName("/WinAnsiEncoding"));

        Outlines(whole).Should().Equal(Outlines(bare));
        whole.Problems.Should().BeEmpty();
    }

    [Test]
    public void GlyphsArePlacedByTheWidthsThePdfStates()
    {
        var drawn = Bare("BT /F1 10 Tf 10 20 Td (AHB) Tj ET", new PdfName("/WinAnsiEncoding"));

        drawn.Device.Fills.Select(fill => fill.Origin).Should().Equal(
            new XPoint(10, 80), new XPoint(16, 80), new XPoint(22, 80));
    }

    [Test]
    public void ASpaceDrawsNothingAndIsNotReported()
    {
        var drawn = Bare("BT /F1 10 Tf (A A) Tj ET", new PdfName("/WinAnsiEncoding"));

        drawn.Device.Fills.Should().HaveCount(2);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void TheSameCodeIsTheSameSharedPathEachTimeItIsDrawn()
    {
        var fills = Bare("BT /F1 10 Tf (AHA) Tj ET", new PdfName("/WinAnsiEncoding")).Device.Fills.ToArray();

        fills.Should().OnlyContain(fill => fill.Path.IsShared);
        fills[2].Path.Should().BeSameAs(fills[0].Path);
    }

    [Test]
    public void FontDictionariesOverOneProgramDrawOnePathForAGlyph()
    {
        var drawn = Drawn.Page("BT /F1 10 Tf (A) Tj /F2 10 Tf (B) Tj ET", (document, resources) =>
        {
            // Code 66 of the second font is the first font's A.
            var first = SimpleCff(document, BareSourceCodePro(), "/Type1C", new PdfName("/WinAnsiEncoding"));
            var second = SimpleCff(document, [0], "/Type1C", Differences(document, null, 66, "/A"));
            second.Elements["/FontDescriptor"] = first.Elements["/FontDescriptor"];
            Drawn.Add(document, resources, "/Font", "/F1", first);
            Drawn.Add(document, resources, "/Font", "/F2", second);
        });

        var fills = drawn.Device.Fills.ToArray();
        fills[1].Path.Should().BeSameAs(fills[0].Path);
    }

    [Test]
    public void DifferencesNameTheGlyphOfACode()
    {
        var drawn = Drawn.Page("BT /F1 10 Tf (ABH) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 65, "/H", "/Aacute"))));

        var expected = Bare("BT /F1 10 Tf (H\u00C1H) Tj ET", new PdfName("/WinAnsiEncoding"));
        Outlines(drawn).Should().Equal(Outlines(expected));
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void ANameTheProgramLacksFindsTheGlyphUnderAnotherNameOfItsCharacter()
    {
        // Source Code Pro calls the glyph A. uni0041 is the same character by the glyph list's rules.
        var drawn = Drawn.Page("BT /F1 10 Tf (B) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 66, "/uni0041"))));

        Outlines(drawn).Should().Equal(Outlines(Bare("BT /F1 10 Tf (A) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Device.Fills.Should().ContainSingle();
    }

    [Test]
    public void ANameThatIsNeitherTheProgramsNorTheGlyphListsPreferredOneFindsTheUniName()
    {
        // Source Code Pro calls U+015E uni015E, where the glyph list prefers Scedilla.
        var drawn = Drawn.Page("BT /F1 10 Tf (B) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 66, "/Scedilla"))));

        var expected = Drawn.Page("BT /F1 10 Tf (B) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 66, "/uni015E"))));
        Outlines(drawn).Should().Equal(Outlines(expected));
        drawn.Device.Fills.Should().ContainSingle();
    }

    [Test]
    public void MacRomanEncodingNamesTheGlyphOfACode()
    {
        // Aacute is 0xE7 in MacRomanEncoding and 0xC1 in WinAnsiEncoding.
        var drawn = Bare("BT /F1 10 Tf (ç) Tj ET", new PdfName("/MacRomanEncoding"));

        Outlines(drawn).Should().Equal(Outlines(Bare("BT /F1 10 Tf (Á) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Device.Fills.Should().ContainSingle();
    }

    [Test]
    public void StandardEncodingNamesTheGlyphOfACode()
    {
        // AE is 0xE1 in StandardEncoding and 0xC6 in WinAnsiEncoding.
        var drawn = Bare("BT /F1 10 Tf (á) Tj ET", new PdfName("/StandardEncoding"));

        Outlines(drawn).Should().Equal(Outlines(Bare("BT /F1 10 Tf (Æ) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Device.Fills.Should().ContainSingle();
    }

    [Test]
    public void AnEncodingNameThatIsNotAStandardOneIsReadAsNoEncoding()
    {
        var drawn = Bare("BT /F1 10 Tf (AÁ) Tj ET", new PdfName("/NoSuchEncoding"));

        Outlines(drawn).Should().Equal(Outlines(Bare("BT /F1 10 Tf (AÁ) Tj ET", encoding: null)));
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void ACodeNamedNotdefOrByANameTheProgramLacksIsReportedAndTheTextAdvancesPastIt()
    {
        var drawn = Drawn.Page("BT /F1 10 Tf 10 20 Td (ABH) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 65, "/.notdef", "/NoSuchGlyph"))));

        drawn.Device.Fills.Single().Origin.Should().Be(new XPoint(22, 80));
        drawn.Problems.Should().Equal("MissingGlyph /F1");
        drawn.Result.Diagnostics.Single().Occurrences.Should().Be(2);
    }

    [Test]
    public void AFontWithNoEncodingIsReadByTheEncodingItsProgramCarries()
    {
        // Source Code Pro's CFF table carries StandardEncoding, where 0xC1 is the grave accent
        // and WinAnsiEncoding's Aacute has no code at all.
        var builtIn = Bare("BT /F1 10 Tf (A\u00C1) Tj ET", encoding: null);

        var expected = Drawn.Page("BT /F1 10 Tf (AB) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 66, "/grave"))));
        Outlines(builtIn).Should().Equal(Outlines(expected));
        builtIn.Problems.Should().BeEmpty();
    }

    [Test]
    public void MacExpertEncodingNamesTheGlyphsOfAnExpertFont()
    {
        // 0x48 is onehalf in MacExpertEncoding and H in every other.
        var drawn = Bare("BT /F1 10 Tf (H) Tj ET", new PdfName("/MacExpertEncoding"));

        var expected = Drawn.Page("BT /F1 10 Tf (H) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, BareSourceCodePro(), "/Type1C",
                Differences(document, "/WinAnsiEncoding", 0x48, "/onehalf"))));
        Outlines(drawn).Should().Equal(Outlines(expected));
        Figures(drawn.Device.Fills.Single().Path).Should().Be(4);
    }

    [Test]
    public void ACidOfACidKeyedProgramIsFoundThroughItsCharsetAndDrawnThroughItsFontMatrix()
    {
        // CID 72 is glyph 2 of the font, and its H is Source Code Pro's at 2048 units to the em,
        // each coordinate rounded to a whole unit.
        var drawn = CidKeyed($"BT /F1 10 Tf <{Hex("H")}> Tj ET");

        Near(Bounds(drawn.Device.Fills.Single().Path), new Box(0.079, 0, 0.521, 0.656), 0.0005);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void ACidTheCharsetDoesNotHoldIsReportedAndTheTextAdvancesPastIt()
    {
        // The font has no A: glyph 65 would be out of range, and CID 65 is in no charset entry.
        var drawn = CidKeyed($"BT /F1 10 Tf 10 20 Td <{Hex("AH")}> Tj ET");

        drawn.Device.Fills.Single().Origin.Should().Be(new XPoint(16, 80));
        drawn.Problems.Should().Equal("MissingGlyph /F1");
    }

    [Test]
    public void ACidOfAProgramThatIsNotCidKeyedIsTheGlyphOfThatNumber()
    {
        // Glyphs 2 and 9 of Source Code Pro are A and H, which is how this library writes a
        // face with PostScript outlines: a CIDFontType0 over the OpenType file, by glyph ID.
        var drawn = Drawn.Page("BT /F1 10 Tf <00020009> Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", CompositeCff(document, SourceCodePro(), "/OpenType")));

        Outlines(drawn).Should().Equal(Outlines(Bare("BT /F1 10 Tf (AH) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AProgramThatCannotBeReadIsReportedAgainstEachGlyphAndNotWhereTheFontIsSelected()
    {
        var program = "This is not a font program."u8.ToArray();

        var invisible = Simple("BT /F1 10 Tf 3 Tr (AB) Tj ET 0 0 5 5 re f", program, "/Type1C", null);
        invisible.Problems.Should().BeEmpty();
        invisible.Device.Fills.Should().ContainSingle();

        var shown = Simple("BT /F1 10 Tf (AB) Tj (A) Tj ET 0 0 5 5 re f", program, "/Type1C", null);
        shown.Device.Fills.Should().ContainSingle();
        shown.Problems.Should().Equal("MissingGlyph /F1");
        shown.Result.Diagnostics.Single().Occurrences.Should().Be(3);
        shown.Result.Diagnostics.Single().Message.Should().Contain("cannot be read");
    }

    [Test]
    public void AStreamNamedAsBothATrueTypeAndACffProgramIsReadAsEach()
    {
        // One stream under /FontFile2 in one descriptor and /FontFile3 in another: each font
        // reads it its own way, and the one whose way is wrong reports its glyphs.
        var drawn = Drawn.Page("BT /F1 10 Tf (A) Tj /F2 10 Tf (A) Tj /F1 10 Tf (A) Tj ET", (document, resources) =>
        {
            var cff = SimpleCff(document, BareSourceCodePro(), "/Type1C", new PdfName("/WinAnsiEncoding"));
            var trueType = EmbeddedFonts.Simple(document, [0], 32, new PdfName("/WinAnsiEncoding"));
            trueType.Elements.GetDictionary("/FontDescriptor").Elements["/FontFile2"] =
                cff.Elements.GetDictionary("/FontDescriptor").Elements["/FontFile3"];
            Drawn.Add(document, resources, "/Font", "/F1", cff);
            Drawn.Add(document, resources, "/Font", "/F2", trueType);
        });

        drawn.Device.Fills.Should().HaveCount(2);
        drawn.Problems.Should().Equal("MissingGlyph /F2");
    }

    [Test, Timeout(120000)]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DamagedProgramsCostTheGlyphsTheyCannotGiveAndNothingElse(bool cidKeyed)
    {
        // 300 copies of each font, with one to twelve bytes overwritten and one in four cut
        // short, from one seed. Every code is shown in each, and nothing may be thrown or hang.
        var original = cidKeyed ? CidKeyedSample() : BareSourceCodePro();
        var content = cidKeyed
            ? $"BT /F1 10 Tf <{Hex("Hamburgefonstiv 0123456789 \u00C1\u00C9&@")}> Tj ET 0 0 5 5 re f"
            : "BT /F1 10 Tf (Hamburgefonstiv 0123456789 \u00C1\u00C9&@) Tj ET 0 0 5 5 re f";
        var random = new Random(379);

        var squares = await Interruptibly.Run(() =>
        {
            var drawn = 0;
            for (var copy = 0; copy < 300; copy++)
            {
                var program = Damaged(original, random);
                var page = cidKeyed
                    ? Composite(content, program, "/CIDFontType0C")
                    : Simple(content, program, "/Type1C", new PdfName("/WinAnsiEncoding"));
                page.Problems.Should().OnlyContain(problem => problem == "MissingGlyph /F1");
                drawn += page.Device.Fills.Count(fill => fill.Path.Verbs.Length == 5 && Bounds(fill.Path).Width == 5);
            }

            return drawn;
        });

        // The rectangle after the text is drawn whatever became of the font.
        squares.Should().Be(300);
    }

    /// <summary>
    /// Compares two boxes to a millionth of an em by default. The font program's matrix is of
    /// single-precision numbers, so a thousandth is not exactly one.
    /// </summary>
    internal static void Near(Box actual, Box expected, double within = 1e-6)
    {
        actual.Left.Should().BeApproximately(expected.Left, within);
        actual.Bottom.Should().BeApproximately(expected.Bottom, within);
        actual.Right.Should().BeApproximately(expected.Right, within);
        actual.Top.Should().BeApproximately(expected.Top, within);
    }

    /// <summary>A copy with some bytes overwritten, and sometimes its end cut off.</summary>
    internal static byte[] Damaged(byte[] original, Random random)
    {
        var copy = (byte[])original.Clone();
        for (var changes = random.Next(1, 13); changes > 0; changes--)
            copy[random.Next(copy.Length)] = (byte)random.Next(256);
        return random.Next(4) == 0 ? copy.AsSpan(0, random.Next(1, copy.Length)).ToArray() : copy;
    }

    /// <summary>Source Code Pro Regular, an OpenType file with a <c>CFF </c> table: 1000 units to the em.</summary>
    internal static byte[] SourceCodePro() =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("Fonts", "SourceCodePro-Regular.otf"));

    private static byte[] BareSourceCodePro() => CffTableOf(SourceCodePro());

    private static byte[] CidKeyedSample() =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("FontPrograms", "cid-keyed-sample.cff"));

    /// <summary>The verbs and points of each glyph drawn, in order, to compare what two pages drew.</summary>
    internal static string[] Outlines(Drawn drawn) =>
        drawn.Device.Fills.Select(fill =>
            string.Join(" ", fill.Path.Verbs.ToArray()) + " " + string.Join(" ", fill.Path.Points.ToArray())).ToArray();

    private static Drawn Bare(string content, PdfItem encoding) =>
        Simple(content, BareSourceCodePro(), "/Type1C", encoding);

    private static Drawn Simple(string content, byte[] program, string subtype, PdfItem encoding) =>
        Drawn.Page(content, (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleCff(document, program, subtype, encoding)));

    private static Drawn CidKeyed(string content) => Composite(content, CidKeyedSample(), "/CIDFontType0C");

    private static Drawn Composite(string content, byte[] program, string subtype) =>
        Drawn.Page(content, (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", CompositeCff(document, program, subtype)));
}
