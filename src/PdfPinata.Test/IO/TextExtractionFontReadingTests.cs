using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Test.Interpreter;
using TUnit.Core;
using static PdfPinata.Test.Interpreter.FontProgramFonts;
using TypographyFontProgram = PinataLabs.Typography.FontProgram;

namespace PdfPinata.Test.IO;

/// <summary>
///   What text extraction reads a code as when the font has no <c>/ToUnicode</c> map, and the text
///   state it reads under. Extraction reads a page through the interpreter page rendering draws it
///   with (#388), so it reads a font the way the renderer chooses a glyph: the encoding's glyph name
///   first, then the font program's own name for the glyph.
/// </summary>
public class TextExtractionFontReadingTests
{
    [Test]
    public void ACodeNamedByDifferencesReadsAsTheCharacterOfThatName()
    {
        var page = Page("BT /F1 10 Tf 10 50 Td (A) Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1",
                Helvetica(document, "<< /Type /Encoding /Differences [65 /eacute] >>")));

        PdfTextExtractor.ExtractText(page).Should().Be("é", "code 65 draws the glyph /Differences names, not an A");
    }

    [Test]
    public void ACodeOfTheBaseEncodingReadsAsTheCharacterThatEncodingNames()
    {
        var page = Page("BT /F1 10 Tf 10 50 Td <80> Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1",
                Helvetica(document, "/WinAnsiEncoding")));

        PdfTextExtractor.ExtractText(page).Should().Be("€", "WinAnsiEncoding names code 128 Euro, where Latin-1 has a control character");
    }

    [Test]
    public void ACodeOfAFontWithNoEncodingReadsThroughItsProgramsOwnEncoding()
    {
        // A CFF program carries an encoding of its own, StandardEncoding here, which names code 39
        // quoteright. Read as Latin-1 it would be an apostrophe.
        var page = Page("BT /F1 10 Tf 10 50 Td <27> Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1",
                SimpleCff(document, CffTableOf(EmbeddedCffTests.SourceCodePro()), "/Type1C", null)));

        PdfTextExtractor.ExtractText(page).Should().Be("’");
    }

    [Test]
    public void ACidOfAFontWithNoMapReadsAsTheNameItsProgramGivesTheGlyph()
    {
        var program = EmbeddedCffTests.SourceCodePro();
        TypographyFontProgram.Load(program).TryGetGlyphId("Q".AsSpan(), out var glyph).Should().BeTrue();
        var page = Page($"BT /F1 10 Tf 10 50 Td <{glyph:X4}> Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1",
                CompositeCff(document, program, "/OpenType")));

        PdfTextExtractor.ExtractText(page).Should().Be("Q", "a two-byte code with no map used to read as nothing");
    }

    [Test]
    public void AStandardFontWithNoWidthsIsMeasuredByAdobesMetrics()
    {
        var page = Page("BT /F1 10 Tf 10 50 Td (Hello) Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1", Helvetica(document, "/WinAnsiEncoding")));

        // H e l l o in Helvetica: 722 556 222 222 556 thousandths.
        PdfTextExtractor.ExtractRuns(page).Single().Width.Should().BeApproximately(22.78, 0.001);
    }

    [Test]
    public void AFontThatGivesNoWidthIsMeasuredAtHalfAnEmACode()
    {
        // No /Widths, no font program and not one of the standard 14: nothing says how wide a
        // code is, and extraction estimates half an em, as it did before #388, rather than nothing.
        var page = Page("BT /F1 10 Tf 10 50 Td (Hello) Tj (World) Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1", Unmeasured(document)));

        var runs = PdfTextExtractor.ExtractRuns(page);

        runs.Select(run => run.Width).Should().Equal(25, 25);
        runs[1].Origin.X.Should().Be(35, "the pen moves by the estimate too");
    }

    [Test]
    public void TwoRunsInAFontThatGivesNoWidthAreJoinedWhereTheEstimateSaysTheyMeet()
    {
        // "Hel" is estimated 15 wide, so "lo" set 15 along starts where it ends. Measured at
        // nothing, "Hel" would end where it starts, and a space would be put in the word.
        var page = Page("BT /F1 10 Tf 10 50 Td (Hel) Tj 15 0 Td (lo) Tj 60 0 Td (World) Tj ET",
            (document, resources) => Drawn.Add(document, resources, "/Font", "/F1", Unmeasured(document)));

        PdfTextExtractor.ExtractText(page).Should().Be("Hello World");
    }

    [Test]
    public void RestoringTheGraphicsStateRestoresTheFontTextIsShownIn()
    {
        // The font and its size are graphics state, so a Tf inside q and Q ends at the Q.
        var page = Page("BT /F1 10 Tf ET q BT /F2 20 Tf ET Q BT 10 50 Td (A) Tj ET",
            (document, resources) =>
            {
                Drawn.Add(document, resources, "/Font", "/F1", Helvetica(document, "/WinAnsiEncoding"));
                Drawn.Add(document, resources, "/Font", "/F2", Helvetica(document, "/WinAnsiEncoding"));
            });

        var run = PdfTextExtractor.ExtractRuns(page).Single();

        run.FontName.Should().Be("/F1");
        run.FontSize.Should().Be(10);
    }

    /// <summary>A page drawing <paramref name="content"/>, saved and reopened, so that what <see cref="Drawn.Object"/> writes as PDF text is read.</summary>
    private static PdfPage Page(string content, Action<PdfDocument, PdfDictionary> resources) =>
        Helpers.Saved.Reopened(Drawn.PageOf(content, resources).Owner).Pages[0];

    private static PdfDictionary Unmeasured(PdfDocument document) =>
        Drawn.Object(document, ("/Type", "/Font"), ("/Subtype", "/Type1"), ("/BaseFont", "/NoSuchFont"), ("/Encoding", "/WinAnsiEncoding"));

    private static PdfDictionary Helvetica(PdfDocument document, string encoding) =>
        Drawn.Object(document, ("/Type", "/Font"), ("/Subtype", "/Type1"), ("/BaseFont", "/Helvetica"), ("/Encoding", encoding));
}
