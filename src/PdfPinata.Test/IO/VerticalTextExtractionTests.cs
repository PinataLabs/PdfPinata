using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Test.Interpreter;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   Text in vertical writing, set down the page. A run's <see cref="PdfTextRun.Width"/> is how far
///   it runs down the page, and <see cref="PdfTextExtractor.ExtractText"/> reads a column as a line.
/// </summary>
/// <remarks>
///   The font's codes 1 to 4 map to A to D. Its descendant states a width of half an em, which is
///   not what the pen moves down by: with no <c>/W2</c> or <c>/DW2</c>, that is one em a code.
/// </remarks>
public class VerticalTextExtractionTests
{
    [Test]
    public void AVerticalRunIsAsLongAsThePenMovedDownThePage()
    {
        var run = PdfTextExtractor.ExtractRuns(Page("BT /F1 10 Tf 50 80 Td <00010002> Tj ET")).Single();

        run.Text.Should().Be("AB");
        run.Origin.Should().Be(new XPoint(50, 80));
        run.Width.Should().Be(20, "two codes of one em each, at 10 points, down the page and not across it");
    }

    [Test]
    public void RunsDownOneColumnReadAsOneLineWithASpaceWhereThereIsAGap()
    {
        var page = Page("BT /F1 10 Tf 50 80 Td <00010002> Tj <00030004> Tj 0 -50 Td <0001> Tj ET");

        // AB runs from 80 down to 60 and CD from 60 to 40. A is set from 30, ten below CD's end.
        PdfTextExtractor.ExtractText(page).Should().Be("ABCD A");
    }

    [Test]
    public void APredefinedCMapWhoseNameEndsInVSetsTextDownThePage()
    {
        var runs = PdfTextExtractor.ExtractRuns(Page("BT /F1 10 Tf 50 80 Td <0001> Tj <0002> Tj ET", "/UniJIS-UCS2-V"));

        runs.Select(run => run.Origin).Should().Equal(new XPoint(50, 80), new XPoint(50, 70));
        runs.Select(run => run.Width).Should().Equal(10, 10);
    }

    [Test]
    public void ThePredefinedCMapNamedVSetsTextDownThePage()
    {
        // /V is JIS X 0208 by row and cell, two bytes each from <2121>: its name has no "-V" in it.
        var runs = PdfTextExtractor.ExtractRuns(Page("BT /F1 10 Tf 50 80 Td <2121> Tj <2122> Tj ET", "/V"));

        runs.Select(run => run.Text).Should().Equal("A", "B");
        runs.Select(run => run.Origin).Should().Equal(new XPoint(50, 80), new XPoint(50, 70));
    }

    [Test]
    public void AnEmbeddedCMapOfWritingMode1SetsTextDownThePage()
    {
        var runs = PdfTextExtractor.ExtractRuns(Page("BT /F1 10 Tf 50 80 Td <0001> Tj <0002> Tj ET", null));

        runs.Select(run => run.Origin).Should().Equal(new XPoint(50, 80), new XPoint(50, 70));
    }

    /// <param name="content">The operators.</param>
    /// <param name="encoding">The font's CMap by name, or null for an embedded one of writing mode 1.</param>
    private static PdfPage Page(string content, string encoding = "/Identity-V") =>
        Helpers.Saved.Reopened(Drawn.PageOf(content, (document, resources) =>
        {
            var font = TestFonts.Composite(document, encoding ?? "/Identity-H", 500);
            if (encoding == null)
            {
                font.Elements["/Encoding"] = Drawn.Stream(document,
                    "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /WMode 1 def\n" +
                    "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
                    "1 begincidrange <0000> <FFFF> 0 endcidrange\nendcmap CMapName currentdict /CMap defineresource pop end end",
                    ("/Type", "/CMap"), ("/CMapName", "/Vertical"), ("/WMode", "1")).Reference;
            }

            font.Elements["/ToUnicode"] = Drawn.Stream(document,
                "/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n" +
                "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
                "2 beginbfrange <0001> <0004> <0041> <2121> <2124> <0041> endbfrange\nendcmap CMapName currentdict /CMap defineresource pop end end").Reference;
            Drawn.Add(document, resources, "/Font", "/F1", font);
        }).Owner).Pages[0];
}
