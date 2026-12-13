using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Fields;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Widow control keeps a paragraph's first line from being left alone at the foot of a page and
///   its last line from going over alone.
/// </summary>
/// <remarks>
///   Three lines is the length that matters. Two of them fit at the foot of a page, which is
///   enough to start the paragraph there, and the one line left over is too few to end it, so a
///   line has to come back from the page before - and that leaves one line there too.
/// </remarks>
public class WidowControlTests
{
    private const double LineHeight = 11.5;

    /// <summary>The height of a page that holds this many lines and half of one more.</summary>
    private static double PageHolding(int lines) => (lines + 0.5) * LineHeight;

    private static Document OneLineThenThree(double pageHeight, bool widowControl = true, double spaceAfter = 0)
    {
        var document = ThreeLines(pageHeight, widowControl);
        PutFirstBefore(document).Format.SpaceAfter = Unit.FromPoint(spaceAfter);
        return document;
    }

    private static Paragraph PutFirstBefore(Document document)
    {
        var first = new Paragraph();
        first.AddText("First");
        document.LastSection.Elements.InsertObject(0, first);
        return first;
    }

    private static Document ThreeLines(double pageHeight, bool widowControl = true) =>
        Lines(3, pageHeight, widowControl);

    private static Document Lines(int count, double pageHeight, bool widowControl = true, double spaceBefore = 0,
        bool footnote = false)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;

        var section = document.AddSection();
        section.PageSetup.PageHeight = Unit.FromPoint(pageHeight);
        section.PageSetup.TopMargin = 0;
        section.PageSetup.BottomMargin = 0;

        var paragraph = section.AddParagraph();
        paragraph.Format.WidowControl = widowControl;
        paragraph.Format.SpaceBefore = Unit.FromPoint(spaceBefore);
        for (var line = 1; line <= count; line++)
        {
            if (line > 1)
                paragraph.AddLineBreak();
            paragraph.AddText($"Second {line}");
            if (footnote && line == 1)
                paragraph.AddFootnote("Note");
        }

        return document;
    }

    private static void PutHeadingBeforeTheLast(Document document)
    {
        var heading = new Paragraph();
        heading.AddText("Heading");
        heading.Format.KeepWithNext = true;
        var elements = document.LastSection.Elements;
        elements.InsertObject(elements.Count - 1, heading);
    }

    private static int[] LinesOnEachPageOf(Document document)
    {
        var pdf = Rendered.Of(document);
        return [.. Enumerable.Range(0, pdf.PageCount).Select(idx => TextBaselines.LinesOf(pdf.Pages[idx]).Count)];
    }

    [Test]
    [Arguments(0)]
    [Arguments(6)]
    [Arguments(12)]
    public void AParagraphWhoseFirstLineWouldStandAloneGoesOverWhole(double spaceAfter)
    {
        var document = OneLineThenThree(PageHolding(lines: 3) + spaceAfter, spaceAfter: spaceAfter);

        LinesOnEachPageOf(document).Should().Equal([1, 3],
            "no line of the second paragraph is left alone at the foot of the first page");
    }

    [Test]
    public void AHeadingKeptWithTheParagraphGoesOverWithIt()
    {
        var document = OneLineThenThree(PageHolding(lines: 4));
        PutHeadingBeforeTheLast(document);

        LinesOnEachPageOf(document).Should().Equal([1, 4]);
    }

    [Test]
    public void AHeadingGoesOverWithAParagraphThatHasSpaceBeforeIt()
    {
        const double spaceBefore = 12;
        var document = Lines(3, PageHolding(lines: 4) + spaceBefore, spaceBefore: spaceBefore);
        PutFirstBefore(document);
        PutHeadingBeforeTheLast(document);

        LinesOnEachPageOf(document).Should().Equal([1, 4]);
    }

    [Test]
    public void AHeadingIsNotLeftBehindWhereThePageDoesNotHoldItAndTheParagraph()
    {
        var document = OneLineThenThree(PageHolding(lines: 3));
        PutHeadingBeforeTheLast(document);

        LinesOnEachPageOf(document).Should().Equal([1, 2, 2],
            "the heading goes over for want of room, and one line of the paragraph stays under it");
    }

    [Test]
    public void AHeadingStaysWhereTheNextPageDoesNotHoldItAndTheParagraph()
    {
        var document = ThreeLines(PageHolding(lines: 3));
        PutFirstBefore(document).Format.Font.Size = 2;
        PutHeadingBeforeTheLast(document);

        LinesOnEachPageOf(document).Should().Equal([3, 2]);
    }

    [Test]
    public void AHeadingIsNotLeftBehindByTheHeadingKeptWithItAndTheParagraph()
    {
        // Two headings, six points and a line fill the page, and five lines do not fit on one.
        var document = OneLineThenThree(pageHeight: 52);
        PutHeadingBeforeTheLast(document);
        PutHeadingBeforeTheLast(document);
        var elements = document.LastSection.Elements;
        ((Paragraph)elements[elements.Count - 2]).Format.SpaceBefore = Unit.FromPoint(6);

        LinesOnEachPageOf(document).Should().Equal([1, 3, 2],
            "the second heading stays under the first, and the paragraph splits under both");
    }

    [Test]
    public void AParagraphTallerThanAPageStillSplits()
    {
        var document = ThreeLines(PageHolding(lines: 2));

        LinesOnEachPageOf(document).Should().Equal([1, 2]);
    }

    [Test]
    public void AParagraphTallerThanAPageStillSplitsAfterAnotherParagraph()
    {
        var document = OneLineThenThree(PageHolding(lines: 2));

        LinesOnEachPageOf(document).Should().Equal([1, 1, 2]);
    }

    [Test]
    public void AParagraphWithSpaceBeforeItGoesOverWholeWhereTheNextPageHoldsBoth()
    {
        const double spaceBefore = 12;
        var document = Lines(3, PageHolding(lines: 3) + spaceBefore, spaceBefore: spaceBefore);
        PutFirstBefore(document);

        LinesOnEachPageOf(document).Should().Equal([1, 3]);
    }

    [Test]
    public void AParagraphTheNextPageHoldsOnlyWithoutItsSpaceBeforeStillSplits()
    {
        // The space before a paragraph is kept at the top of a page, so three lines under twelve
        // points need 46.5 and fit on no page of 40. Sent over, it would leave one line alone a
        // page later, and take a page more.
        var document = Lines(3, pageHeight: 40, spaceBefore: 12);
        PutFirstBefore(document).Format.Font.Size = 2;

        LinesOnEachPageOf(document).Should().Equal([2, 2]);
    }

    [Test]
    [Arguments(58, new[] { 1, 6 })]
    [Arguments(56, new[] { 3, 4 })]
    public void AParagraphWithAFootnoteGoesOverWholeOnlyWhereTheNextPageHoldsTheNoteToo(
        double pageHeight, int[] expected)
    {
        var document = Lines(3, pageHeight, footnote: true);
        PutFirstBefore(document).Format.Font.Size = 2;

        LinesOnEachPageOf(document).Should().Equal(expected);
    }

    [Test]
    public void AParagraphStillSplitsWhereATallFooterLeavesTheNextPageTooShortForIt()
    {
        // The first page has no footer and holds three lines. Every later page has a footer of
        // one line over a bottom margin of none, which leaves its body two.
        var document = OneLineThenThree(PageHolding(lines: 3));
        var setup = document.LastSection.PageSetup;
        setup.DifferentFirstPageHeaderFooter = true;
        setup.FooterDistance = 0;
        document.LastSection.Footers.Primary.AddParagraph("Zulu");

        var pdf = Rendered.Of(document);
        var second = Glyphs.For("Second");
        var linesOfTheParagraph = Enumerable.Range(0, pdf.PageCount)
            .Select(idx => Glyphs.PlacedOn(pdf.Pages[idx]).Count(placed => placed.Run.SequenceEqual(second)));

        linesOfTheParagraph.Should().Equal([1, 2],
            "the next page does not hold the paragraph whole, so it splits where it stands");
    }

    [Test]
    public void AParagraphOfFourLinesLeavesTwoOnEachPage()
    {
        var document = Lines(4, PageHolding(lines: 3));
        PutFirstBefore(document);

        LinesOnEachPageOf(document).Should().Equal([3, 2]);
    }

    [Test]
    public void ABookmarkInAParagraphThatStaysIsWhereTheParagraphIs()
    {
        const double pageHeight = 40;
        var document = Lines(4, pageHeight);
        ((Paragraph)document.LastSection.Elements[0]).Elements.InsertObject(0, new BookmarkField("mark"));
        PutFirstBefore(document);
        document.LastSection.AddParagraph().AddHyperlink("mark").AddText("Link");

        var pdf = Rendered.Of(document);
        var link = pdf.Pages[1].Annotations.OfType<PdfAnnotation>().Single();
        var destination = (PdfArray)(link.Elements["/Dest"] ?? ((PdfDictionary)link.Elements["/A"]).Elements["/D"]);

        destination.Elements.GetReal(3).Should().BeApproximately(pageHeight - LineHeight, 0.01,
            "the paragraph starts under the first line of the first page, and the link goes there");
    }

    [Test]
    public void WithoutWidowControlAParagraphBreaksWhereThePageEnds()
    {
        var document = OneLineThenThree(PageHolding(lines: 3), widowControl: false);

        LinesOnEachPageOf(document).Should().Equal([3, 1]);
    }
}
