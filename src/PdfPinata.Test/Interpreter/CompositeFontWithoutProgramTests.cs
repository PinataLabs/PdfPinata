using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Composite fonts with no font program, drawn in the face the font resolver serves for their
/// <c>/BaseFont</c>: here <see cref="PinnedFontResolver"/>, which serves Liberation Sans for every
/// family it does not know. Liberation Sans has Latin, Greek and Cyrillic and no kanji, so the
/// CIDs these tests show are the ones Adobe's orderings give those letters.
/// </summary>
/// <remarks>
/// The tests that set <c>GlobalFontSettings.FontFallback</c> name a family for one character no
/// other test draws, so they share the key the other tests of that seam run under.
/// </remarks>
[TextShaperSensitive]
public class CompositeFontWithoutProgramTests
{
    private const string At = "BT /F1 10 Tf 20 50 Td ";

    /// <summary>How far Liberation Sans advances its A, in ems: 1366 of 2048.</summary>
    private const double LiberationSansA = 1366.0 / 2048;

    private static Func<PdfDocument, PdfDictionary> Font(string baseFont, string encoding, string ordering,
        string toUnicode = null, string cmap = null, params object[] w) => document =>
    {
        var font = TestFonts.Composite(document, encoding, 1000, w);
        var descendant = (PdfDictionary)((PdfReference)font.Elements.GetArray("/DescendantFonts").Elements[0]).Value;
        descendant.Elements.SetName("/BaseFont", baseFont);
        var system = new PdfDictionary(document);
        system.Elements.SetString("/Registry", "Adobe");
        system.Elements.SetString("/Ordering", ordering);
        system.Elements.SetInteger("/Supplement", 0);
        descendant.Elements["/CIDSystemInfo"] = system;
        if (toUnicode != null)
            font.Elements["/ToUnicode"] = Drawn.Stream(document, toUnicode).Reference;
        if (cmap != null)
            font.Elements["/Encoding"] = Drawn.Stream(document, cmap).Reference;
        return font;
    };

    private static Func<PdfDocument, PdfDictionary> Standard(string baseFont) => document =>
    {
        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", "/Type1");
        font.Elements.SetName("/BaseFont", baseFont);
        return font;
    };

    private static Drawn Shown(string content, Func<PdfDocument, PdfDictionary> font) =>
        Drawn.Page(content, (document, resources) => Drawn.Add(document, resources, "/Font", "/F1", font(document)));

    /// <summary>What the device was handed for the page: each fill, with its outline and where it is.</summary>
    private static string[] Drawing(Drawn drawn) => drawn.Device.Body.ToArray();

    [Test]
    public void ACidOfAnAdobeOrderingIsDrawnAsTheCharacterAdobeGivesIt()
    {
        // CIDs 34 and 35 of Adobe-Japan1 are A and B. The face is the one Arial is, so they are
        // the outlines Helvetica's A and B are drawn with.
        var composite = Shown(At + "<00220023> Tj ET", Font("/MS-Mincho", "/Identity-H", "Japan1", w: [34, 35, 667]));
        var helvetica = Shown(At + "(AB) Tj ET", Standard("/Helvetica"));

        composite.Problems.Should().BeEmpty();
        Drawing(composite).Should().HaveCount(2).And.Equal(Drawing(helvetica));
    }

    [Test]
    [Arguments("GB1", "<00220023>")]
    [Arguments("CNS1", "<00220023>")]
    [Arguments("Korea1", "<00220023>")]
    [Arguments("KR", "<00220023>")]
    public void EachOfAdobesOrderingsHasItsCharacters(string ordering, string shown)
    {
        var composite = Shown(At + shown + " Tj ET", Font("/SimSun", "/Identity-H", ordering, w: [34, 35, 667]));
        var helvetica = Shown(At + "(AB) Tj ET", Standard("/Helvetica"));

        Drawing(composite).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ACodeOfAPredefinedCMapIsDrawnAsItsCharacterAndPlacedByTheWidthOfItsCid()
    {
        // Shift-JIS 41 is a half-width A, CID 264, which /W makes half an em; 839F is a Greek
        // capital alpha, CID 1011, an em wide by /DW.
        var drawn = Shown(At + "<41839F42> Tj ET", Font("/MS-Mincho", "/90ms-RKSJ-H", "Japan1", w: [231, 632, 500]));

        // The face's A is wider than half an em, so it is squeezed to it.
        var helvetica = Shown(FormattableString.Invariant($"BT /F1 1 Tf {10 * 0.5 / LiberationSansA} 0 0 10 20 50 Tm (A) Tj ET"), Standard("/Helvetica"));

        drawn.Problems.Should().BeEmpty();
        // The alpha's glyph is narrower than its em, so it is centred in it.
        drawn.Device.Fills.Select(fill => fill.Origin).Should().Equal(new XPoint(20, 50), new XPoint(26.6650390625, 50), new XPoint(35, 50));
        Drawing(drawn)[0].Should().Be(Drawing(helvetica).Single());
    }

    [Test]
    public void ACharacterOfAUnicodeCMapIsDrawnWhateverTheFontSaysItsOrderingIs()
    {
        // The CIDs of UniGB-UCS2-H are Adobe-GB1's, and the font's own /CIDSystemInfo is not asked.
        var drawn = Shown(At + "<00410042> Tj ET", Font("/STSong-Light", "/UniGB-UCS2-H", "Identity", w: [34, 35, 667]));
        var helvetica = Shown(At + "(AB) Tj ET", Standard("/Helvetica"));

        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ToUnicodeSaysWhatACidIsWhereItsOrderingIsNotOneOfAdobes()
    {
        var drawn = Shown(At + "<00050006> Tj ET", Font("/SomeFace", "/Identity-H", "Identity",
            "1 beginbfrange <0005> <0006> <0041> endbfrange", w: [5, 6, 667]));
        var helvetica = Shown(At + "(AB) Tj ET", Standard("/Helvetica"));

        drawn.Problems.Should().BeEmpty();
        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ToUnicodeIsReadByTheCodeShownAndTheWidthByItsCid()
    {
        // The CMap makes the code 41 CID 7, which /W gives 667. /ToUnicode says the code 41 is a
        // B, and says nothing of 7.
        var drawn = Shown(At + "<4141> Tj ET", Font("/SomeFace", "/Identity-H", "Identity",
            "1 beginbfchar <41> <0042> endbfchar",
            "begincmap 1 begincodespacerange <00> <FF> endcodespacerange 1 begincidchar <41> 7 endcidchar endcmap", 7, new[] { 667.0 }));
        var helvetica = Shown(At + "(BB) Tj ET", Standard("/Helvetica"));

        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ToUnicodeIsReadBeforeTheOrdering()
    {
        // CID 34 of Adobe-Japan1 is A, and this file says its code is a B.
        var drawn = Shown(At + "<0022> Tj ET", Font("/MS-Mincho", "/Identity-H", "Japan1", "1 beginbfchar <0022> <0042> endbfchar", w: [34, 34, 667]));
        var helvetica = Shown(At + "(B) Tj ET", Standard("/Helvetica"));

        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ACodeToUnicodeGivesSeveralCharactersIsDrawnByItsOrdering()
    {
        // One glyph cannot be two characters, so the ordering is asked, and it says A.
        var drawn = Shown(At + "<0022> Tj ET", Font("/MS-Mincho", "/Identity-H", "Japan1", "1 beginbfchar <0022> <00660069> endbfchar", w: [34, 34, 667]));
        var helvetica = Shown(At + "(A) Tj ET", Standard("/Helvetica"));

        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ACodeToUnicodeGivesALetterAndACombiningMarkIsDrawnAsTheLetterTheyCompose()
    {
        var drawn = Shown(At + "<0005> Tj ET", Font("/SomeFace", "/Identity-H", "Identity",
            "1 beginbfchar <0005> <00650301> endbfchar", w: [5, 5, 556]));
        var helvetica = Shown(At + "<E9> Tj ET", document =>
        {
            var font = Standard("/Helvetica")(document);
            font.Elements.SetName("/Encoding", "/WinAnsiEncoding");
            return font;
        });

        drawn.Problems.Should().BeEmpty();
        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ACodeToUnicodeGivesSeveralCharactersAndNoOrderingDoesIsDrawnAsTheFirst()
    {
        // As pdf.js and PDFium draw a ligature no font program has.
        var drawn = Shown(At + "<0005> Tj ET", Font("/SomeFace", "/Identity-H", "Identity",
            "1 beginbfchar <0005> <00660069> endbfchar", w: [5, 5, 278]));
        var helvetica = Shown(At + "(f) Tj ET", Standard("/Helvetica"));

        drawn.Problems.Should().BeEmpty();
        Drawing(drawn).Should().Equal(Drawing(helvetica));
    }

    [Test]
    public void ACidNothingGivesACharacterIsReportedAndTheTextGoesOnPastIt()
    {
        var drawn = Shown(At + "<00050022> Tj ET", Font("/SomeFace", "/Identity-H", "Identity",
            "1 beginbfchar <0022> <0041> endbfchar", w: [5, 5, 300]));

        drawn.Problems.Should().Equal("MissingGlyph /F1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("what character");
        // A at /DW, an em, where its glyph is two thirds of one: centred, a sixth of an em in.
        drawn.Device.Fills.Single().Origin.Should().Be(new XPoint(23 + 1.6650390625, 50));
    }

    [Test]
    public void ABlankTheFaceHasNoGlyphForIsDrawnAsNothingAndIsNoProblem()
    {
        // CID 633 of Adobe-Japan1 is the ideographic space, which Liberation Sans does not have.
        var drawn = Shown(At + "<027900220279> Tj ET", Font("/MS-Mincho", "/Identity-H", "Japan1"));

        drawn.Problems.Should().BeEmpty();
        drawn.Device.Fills.Single().Origin.Should().Be(new XPoint(30 + 1.6650390625, 50));
    }

    [Test]
    public void BoldIsReadFromTheNameAndAskedOfTheResolverWithoutTheStyle()
    {
        var bold = Shown(At + "<0022> Tj ET", Font("/MS-Gothic,Bold", "/Identity-H", "Japan1", w: [34, 34, 722]));
        var helveticaBold = Shown(At + "(A) Tj ET", Standard("/Helvetica-Bold"));

        Drawing(bold).Should().Equal(Drawing(helveticaBold));
    }

    [Test]
    public void ItalicIsSimulatedBySlantingTheGlyphWhereTheResolverSaysTheFaceHasNoItalic()
    {
        // The test resolver serves Source Code Pro in its regular face alone, and says to simulate
        // a style. The library slants a simulated italic by sin 20 degrees when it writes one.
        var italic = Shown(At + "<0022> Tj ET", Font("/Source-Code-Pro,Italic", "/Identity-H", "Japan1", w: [34, 34, 600])).Device;
        var regular = Shown(At + "<0022> Tj ET", Font("/Source-Code-Pro", "/Identity-H", "Japan1", w: [34, 34, 600])).Device;

        italic.Strokes.Should().BeEmpty();
        var (slanted, upright) = (italic.Fills.Single().Transform, regular.Fills.Single().Transform);
        slanted.Should().Be(new XMatrix(upright.M11, upright.M12, upright.M21 + 10 * Math.Sin(Math.PI / 9), upright.M22, upright.OffsetX, upright.OffsetY));
    }

    [Test]
    public void BoldIsSimulatedByStrokingTheGlyphInItsFillColourWhereTheResolverSaysTheFaceHasNoBold()
    {
        var bold = Shown("BT 1 0 0 rg /F1 10 Tf 20 50 Td <0022> Tj ET", Font("/Source-Code-Pro,Bold", "/Identity-H", "Japan1", w: [34, 34, 600])).Device;
        var regular = Shown(At + "<0022> Tj ET", Font("/Source-Code-Pro", "/Identity-H", "Japan1", w: [34, 34, 600])).Device;

        var stroke = bold.Strokes.Single();
        stroke.Path.Should().BeSameAs(bold.Fills.Single().Path);
        stroke.Transform.Should().Be(bold.Fills.Single().Transform);
        stroke.Stroke.Width.Should().Be(XBoldSimulation.Default.StrokeWidth);
        stroke.Paint.Should().Be(new PagePaint(1, 0, 0));
        regular.Strokes.Should().BeEmpty();
    }

    [Test]
    [Arguments("9FE096BE92A9", "Yu Mincho")]
    [Arguments("83658358836796BE92A9", "\u30C6\u30B9\u30C8\u660E\u671D")]
    public void AFamilyNamedInShiftJisIsAskedOfTheResolverDecodedAndByItsEnglishNameWhereItHasOne(string shiftJis, string family)
    {
        // The test resolver serves every family it does not know in Liberation Sans, and the one
        // registered here in Liberation Sans Bold: 游明朝 is Yu Mincho, and テスト明朝 has no English name.
        PinnedFontResolver.Register(family, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "LiberationSans-Bold.ttf")));
        var name = "/" + string.Concat(Convert.FromHexString(shiftJis).Select(b => (char)b));

        var drawn = Shown(At + "<0022> Tj ET", Font(name, "/Identity-H", "Japan1", w: [34, 34, 722]));
        var helveticaBold = Shown(At + "(A) Tj ET", Standard("/Helvetica-Bold"));

        Drawing(drawn).Should().Equal(Drawing(helveticaBold));
    }

    [Test]
    [Arguments("Korea1")]
    [Arguments("KR")]
    public void AFamilyNamedInTheKoreanCodePageIsDecodedForBothKoreanOrderings(string ordering)
    {
        // 테스트굴림, which has no English name.
        PinnedFontResolver.Register("\uD14C\uC2A4\uD2B8\uAD74\uB9BC", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "LiberationSans-Bold.ttf")));
        var name = "/" + string.Concat(Convert.FromHexString("C5D7BDBAC6AEB1BCB8B2").Select(b => (char)b));

        var drawn = Shown(At + "<0022> Tj ET", Font(name, "/Identity-H", ordering, w: [34, 34, 722]));
        var helveticaBold = Shown(At + "(A) Tj ET", Standard("/Helvetica-Bold"));

        Drawing(drawn).Should().Equal(Drawing(helveticaBold));
    }

    [Test]
    public void ANameThatIsNotWholeInTheOrderingsCodePageIsAskedForAsItIsWritten()
    {
        // 80 is no byte of Shift-JIS, though 8365 after it would be テ.
        const string written = "\u0080\u0083e";
        PinnedFontResolver.Register(written, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "LiberationSans-Bold.ttf")));

        var drawn = Shown(At + "<0022> Tj ET", Font("/" + written, "/Identity-H", "Japan1", w: [34, 34, 722]));
        var helveticaBold = Shown(At + "(A) Tj ET", Standard("/Helvetica-Bold"));

        Drawing(drawn).Should().Equal(Drawing(helveticaBold));
    }

    [Test]
    public void TwoFontsOfOneFamilyShareTheFaceAndItsOutlines()
    {
        var drawn = Drawn.Page("BT /F1 10 Tf <0022> Tj /F2 10 Tf <0041> Tj ET", (document, resources) =>
        {
            Drawn.Add(document, resources, "/Font", "/F1", Font("/SharedFace-Test", "/Identity-H", "Japan1")(document));
            Drawn.Add(document, resources, "/Font", "/F2", Font("/SharedFace-Test", "/UniJIS-UCS2-H", "Japan1")(document));
        });

        var fills = drawn.Device.Fills.ToArray();
        fills.Should().HaveCount(2);
        fills[0].Path.Should().BeSameAs(fills[1].Path);
    }

    [Test]
    public void AFamilyTheResolverDoesNotServeIsReportedWithItsNameAndNotItsSubsetTag()
    {
        // An ordering of no language, or the families installed for it would draw the A.
        var drawn = Shown(At + "<0022> Tj ET", Font("/ABCDEF+" + PinnedFontResolver.UnservedFamilyName, "/Identity-H", "Identity",
            "1 beginbfchar <0022> <0041> endbfchar"));

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("MissingGlyph /F1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("serves no face for " + PinnedFontResolver.UnservedFamilyName);
    }

    [Test]
    public void ACharacterTheFaceLacksIsDrawnInAFamilyTheFontFallbackNames()
    {
        // U+0915, a Devanagari letter no other test asks a fallback for. Liberation Sans lacks it.
        var font = Font("/MS-Mincho", "/Identity-H", "Identity", "1 beginbfchar <0005> <0915> endbfchar");

        var without = Shown(At + "<0005> Tj ET", font);
        without.Device.Fills.Should().BeEmpty();
        without.Problems.Should().Equal("MissingGlyph /F1");
        without.Result.Diagnostics.Single().Message.Should().Contain("no font fallback");

        using (SeamScope.FontFallback(new OnlyFor(0x0915, PinnedFontResolver.DevanagariFamilyName)))
        {
            var with = Shown(At + "<0005> Tj ET", font);
            with.Problems.Should().BeEmpty();
            with.Device.Fills.Should().ContainSingle();
        }
    }

    [Test]
    public void AFontWhoseFamilyIsNotServedIsStillDrawnThroughTheFontFallback()
    {
        var font = Font("/" + PinnedFontResolver.UnservedFamilyName, "/Identity-H", "Identity", "1 beginbfchar <0005> <0916> endbfchar");

        using (SeamScope.FontFallback(new OnlyFor(0x0916, PinnedFontResolver.DevanagariFamilyName)))
        {
            var drawn = Shown(At + "<0005> Tj ET", font);
            drawn.Problems.Should().BeEmpty();
            drawn.Device.Fills.Should().ContainSingle();
        }
    }

    [Test]
    public void WithNoFontFallbackACharacterTheFaceLacksIsAskedOfTheFamiliesInstalledForTheOrderingsLanguage()
    {
        // IPAexGothic is on the list for Adobe-Japan1. The test resolver serves it here in a
        // Devanagari face, so that it has a character Liberation Sans, which every other family
        // on the list is served in, does not. U+0917 is one no other test asks a fallback for.
        PinnedFontResolver.Register("IPAexGothic", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "NotoSansDevanagari-Regular.ttf")));
        var toUnicode = "1 beginbfchar <0005> <0917> endbfchar";

        var japanese = Shown(At + "<0005> Tj ET", Font("/HeiseiKakuGo-W5", "/Identity-H", "Japan1", toUnicode));
        var identity = Shown(At + "<0005> Tj ET", Font("/HeiseiKakuGo-W5", "/Identity-H", "Identity", toUnicode));

        japanese.Problems.Should().BeEmpty();
        japanese.Device.Fills.Should().ContainSingle();
        identity.Problems.Should().Equal(["MissingGlyph /F1"], "an ordering that says no language has no families");
    }

    [Test]
    [Arguments("Korea1")]
    [Arguments("KR")]
    public void BothKoreanOrderingsAskTheFamiliesInstalledForKorean(string ordering)
    {
        // UnDotum is on the list for Korean, and is served here as IPAexGothic is above.
        PinnedFontResolver.Register("UnDotum", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "NotoSansDevanagari-Regular.ttf")));

        var drawn = Shown(At + "<0005> Tj ET", Font("/SomeKoreanFace", "/Identity-H", ordering, "1 beginbfchar <0005> <0917> endbfchar"));

        drawn.Problems.Should().BeEmpty();
        drawn.Device.Fills.Should().ContainSingle();
    }

    [Test]
    public void AFontFallbackThatIsSetIsAskedInsteadOfTheFamiliesInstalledForTheOrderingsLanguage()
    {
        PinnedFontResolver.Register("IPAexGothic", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "NotoSansDevanagari-Regular.ttf")));

        using (SeamScope.FontFallback(new OnlyFor(0x0917, PinnedFontResolver.UnservedFamilyName)))
        {
            var drawn = Shown(At + "<0005> Tj ET", Font("/HeiseiKakuGo-W5", "/Identity-H", "Japan1", "1 beginbfchar <0005> <0917> endbfchar"));
            drawn.Problems.Should().Equal("MissingGlyph /F1");
        }
    }

    [Test]
    public void VerticalWritingDrawsACharacterInTheFacesVerticalFormOfIt()
    {
        // VerticalForms.ttf draws U+3001 as a box low on the left, and its vertical form high on
        // the right; U+30FC as a bar across, and down. U+3042 it does not have at all.
        PinnedFontResolver.Register("Vertical Forms Test", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "VerticalForms.ttf")));
        var font = (string encoding) => Font("/Vertical-Forms-Test", encoding, "Japan1");

        var across = Shown("BT /F1 10 Tf 50 50 Td <300130FC> Tj ET", font("/UniJIS-UCS2-H")).Device.Fills.Select(Box).ToArray();
        var down = Shown("BT /F1 10 Tf 50 50 Td <300130FC> Tj ET", font("/UniJIS-UCS2-V")).Device.Fills.Select(Box).ToArray();

        across.Should().Equal((1, 2, 2), (1, 8, 1));
        down.Should().Equal((7, 2, 2), (4.5, 1, 8));
    }

    /// <summary>Where a glyph's outline starts across from its origin, and how wide and high it is, at 10 points.</summary>
    private static (double Left, double Width, double Height) Box(RecordingDevice.Call fill)
    {
        var points = fill.Path.Points.ToArray().Select(point => fill.Transform.Transform(point)).ToArray();
        var (left, top) = (points.Min(point => point.X), points.Min(point => point.Y));
        return (Math.Round(left - fill.Transform.OffsetX, 6), Math.Round(points.Max(point => point.X) - left, 6), Math.Round(points.Max(point => point.Y) - top, 6));
    }

    [Test]
    public void VerticalWritingPlacesEachGlyphByItsPositionVectorAndMovesDown()
    {
        var drawn = Shown("BT /F1 10 Tf 50 50 Td <00410042> Tj ET", Font("/MS-Mincho", "/UniJIS-UCS2-V", "Japan1"));

        drawn.Problems.Should().BeEmpty();
        drawn.Device.Fills.Select(fill => fill.Origin).Should().Equal(new XPoint(45, 58.8), new XPoint(45, 68.8));
    }

    [Test]
    public void TextExtractionReadsACodeWithNoToUnicodeAsTheCharacterOfItsCid()
    {
        var page = Drawn.SavedPageOf(At + "<41839F42> Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", Font("/MS-Mincho", "/90ms-RKSJ-H", "Japan1", w: [231, 632, 500])(document)));

        PdfTextExtractor.ExtractText(page).Should().Be("A\u0391B");
    }

    [Test]
    [Arguments("Korea1", "<043E>")]
    [Arguments("KR", "<00DD>")]
    public void TheTwoKoreanOrderingsGiveOneSyllableToDifferentCids(string ordering, string shown)
    {
        var page = Drawn.SavedPageOf(At + shown + " Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/F1", Font("/Batang", "/Identity-H", ordering)(document)));

        PdfTextExtractor.ExtractText(page).Should().Be("\uAC00");
    }

    /// <summary>A fallback that names one family for one character, and nothing for any other.</summary>
    private sealed class OnlyFor(int character, string family) : IFontFallback
    {
        public System.Collections.Generic.IEnumerable<string> FamiliesFor(int codePoint, bool isBold, bool isItalic) =>
            codePoint == character ? [family] : [];
    }
}
