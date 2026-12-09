using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Interpreter.EmbeddedCffTests;
using static PdfPinata.Test.Interpreter.EmbeddedFonts;
using static PdfPinata.Test.Interpreter.FontProgramFonts;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Text set in a Type 1 font program embedded as <c>/FontFile</c>: which glyph each code draws,
/// and the outline that arrives at the device for it.
/// </summary>
/// <remarks>
/// The font is Bitstream Charter, <c>bchr8a.pfb</c>, with 1000 units to the em. Its accented
/// letters are <c>seac</c> composites: a base letter and an accent, each a glyph of
/// StandardEncoding, with the accent moved into place.
/// </remarks>
public class EmbeddedType1Tests
{
    [Test]
    [Arguments("A", -8, 0, 650, 679, 2)]
    [Arguments("H", 33, 0, 705, 671, 1)]
    [Arguments("B", 33, 0, 558, 671, 3)]
    public void AGlyphOfAType1ProgramArrivesWithTheBoundsAndContoursItsCharstringGives(
        string text, int xMin, int yMin, int xMax, int yMax, int contours)
    {
        var drawn = Charter($"BT /F1 10 Tf ({text}) Tj ET", new PdfName("/WinAnsiEncoding"));

        var path = drawn.Device.Fills.Single().Path;
        Near(Bounds(path), new Box(xMin / 1000.0, yMin / 1000.0, xMax / 1000.0, yMax / 1000.0));
        Figures(path).Should().Be(contours);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void ASeacCompositeIsItsBaseLetterWithItsAccentAboveIt()
    {
        var drawn = Charter("BT /F1 10 Tf (A\u00C1) Tj ET", new PdfName("/WinAnsiEncoding"));

        var fills = drawn.Device.Fills.ToArray();
        var letter = fills[0].Path;
        var accented = fills[1].Path;
        Figures(accented).Should().Be(3);
        Near(Bounds(accented), new Box(-0.008, 0, 0.650, 0.933));
        accented.Points.ToArray().Should().Contain(letter.Points.ToArray());
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void DifferencesNameTheGlyphOfACodeAndANameTheProgramLacksIsReported()
    {
        var drawn = Drawn.Page("BT /F1 10 Tf (ABH) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleType1(document, FontFileOf(CharterPfb()),
                Differences(document, "/WinAnsiEncoding", 65, "/H", "/NoSuchGlyph"))));

        EmbeddedCffTests.Outlines(drawn).Should().Equal(EmbeddedCffTests.Outlines(Charter("BT /F1 10 Tf (HH) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Problems.Should().Equal("MissingGlyph /F1");
    }

    [Test]
    public void AFontWithNoEncodingIsReadByTheEncodingItsProgramCarries()
    {
        // The program's own /Encoding, in its clear text, is rewritten to give code 65 the glyph
        // B and every other code none. StandardEncoding and WinAnsiEncoding both give it A.
        var (program, _, length2, length3) = FontFileOf(CharterPfb());
        var text = Encoding.Latin1.GetString(program);
        const string standard = "/Encoding StandardEncoding def";
        text.Should().Contain(standard);
        var custom = Encoding.Latin1.GetBytes(text.Replace(standard,
            "/Encoding 256 array\r0 1 255 {1 index exch /.notdef put} for\rdup 65 /B put\rreadonly def"));
        var length1 = custom.Length - length2 - length3;

        var drawn = Drawn.Page("BT /F1 10 Tf (AH) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1",
                SimpleType1(document, (custom, length1, length2, length3), encoding: null, flags: 4)));

        EmbeddedCffTests.Outlines(drawn).Should().Equal(EmbeddedCffTests.Outlines(Charter("BT /F1 10 Tf (B) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Problems.Should().Equal("MissingGlyph /F1");
    }

    [Test]
    public void APfbFileEmbeddedWithItsSegmentHeadersIsStillRead()
    {
        // A /FontFile stream should hold the segments without their headers. Some files hold the PFB as it is.
        var pfb = CharterPfb();
        var drawn = Drawn.Page("BT /F1 10 Tf (AH) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1",
                SimpleType1(document, (pfb, pfb.Length, 0, 0), new PdfName("/WinAnsiEncoding"))));

        EmbeddedCffTests.Outlines(drawn).Should().Equal(EmbeddedCffTests.Outlines(Charter("BT /F1 10 Tf (AH) Tj ET", new PdfName("/WinAnsiEncoding"))));
        drawn.Device.Fills.Should().HaveCount(2);
    }

    [Test]
    public void AProgramThatCannotBeReadIsReportedAgainstEachGlyphAndNotWhereTheFontIsSelected()
    {
        var program = Encoding.Latin1.GetBytes("%!PS-AdobeFont-1.0: Broken\r/FontName /Broken def\rcurrentfile eexec\r");

        var invisible = Type1("BT /F1 10 Tf 3 Tr (AB) Tj ET 0 0 5 5 re f", (program, program.Length, 0, 0));
        invisible.Problems.Should().BeEmpty();
        invisible.Device.Fills.Should().ContainSingle();

        var shown = Type1("BT /F1 10 Tf (AB) Tj (A) Tj ET 0 0 5 5 re f", (program, program.Length, 0, 0));
        shown.Device.Fills.Should().ContainSingle();
        shown.Problems.Should().Equal("MissingGlyph /F1");
        shown.Result.Diagnostics.Single().Occurrences.Should().Be(3);
        shown.Result.Diagnostics.Single().Message.Should().Contain("cannot be read");
    }

    [Test, Timeout(120000)]
    public async Task DamagedProgramsCostTheGlyphsTheyCannotGiveAndNothingElse()
    {
        // 300 copies, with one to twelve bytes overwritten and one in four cut short, from one
        // seed. Accented letters are shown too, so that seac is followed into damaged glyphs.
        var original = FontFileOf(CharterPfb());
        const string content = "BT /F1 10 Tf (Hamburgefonstiv 0123456789 \u00C1\u00C9\u00E7\u00F1\u00FC) Tj ET 0 0 5 5 re f";
        var random = new Random(380);

        var squares = await Interruptibly.Run(() =>
        {
            var drawn = 0;
            for (var copy = 0; copy < 300; copy++)
            {
                var program = Damaged(original.Program, random);
                var page = Type1(content, (program, original.Length1, original.Length2, original.Length3));
                page.Problems.Should().OnlyContain(problem => problem == "MissingGlyph /F1");
                drawn += page.Device.Fills.Count(fill => fill.Path.Verbs.Length == 5 && Bounds(fill.Path).Width == 5);
            }

            return drawn;
        });

        squares.Should().Be(300);
    }

    [Test]
    public void AProgramOfPaintType2IsStrokedWithItsStrokeWidthInTheFillColourWhereTextIsOnlyFilled()
    {
        const double strokeWidthInEms = 40 / 1000.0;
        var stroked = File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("FontPrograms", "stroked-sample.pfb"));
        var drawn = Drawn.Page("1 0 0 rg 0 0 1 RG 3 w BT /F1 10 Tf (H) Tj 4 Tr (H) Tj 2 Tr (H) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleType1(document, FontFileOf(stroked), new PdfName("/WinAnsiEncoding"))));

        var red = new PagePaint(1, 0, 0);
        var blue = new PagePaint(0, 0, 1);
        var calls = drawn.Device.Calls.Where(call => call.Kind is "fill" or "stroke").ToArray();
        calls.Select(call => call.Kind).Should().Equal("stroke", "stroke", "fill", "stroke");
        calls[0].Paint.Should().Be(red);
        calls[0].Stroke.Width.Should().BeApproximately(strokeWidthInEms, 1e-6);
        calls[1].Paint.Should().Be(red);
        calls[1].Stroke.Width.Should().BeApproximately(strokeWidthInEms, 1e-6);
        calls[2].Paint.Should().Be(red);
        calls[3].Paint.Should().Be(blue);
        calls[3].Stroke.Width.Should().BeApproximately(0.3, 1e-9);
        drawn.Problems.Should().BeEmpty();
    }

    /// <summary>Bitstream Charter Roman, as a PFB file.</summary>
    private static byte[] CharterPfb() =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("FontPrograms", "bchr8a.pfb"));

    private static Drawn Charter(string content, PdfItem encoding) =>
        Drawn.Page(content, (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleType1(document, FontFileOf(CharterPfb()), encoding)));

    private static Drawn Type1(string content, (byte[] Program, int Length1, int Length2, int Length3) fontFile) =>
        Drawn.Page(content, (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", SimpleType1(document, fontFile, new PdfName("/WinAnsiEncoding"))));
}
