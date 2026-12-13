using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Widow control keeps a paragraph's first line from being left alone at the foot of a page and
///   its last line from going over alone. Each test sets a one-line paragraph and a three-line one
///   on pages a few lines tall, and counts the lines drawn on each page.
/// </summary>
/// <remarks>
///   Three lines is the length that matters. Two of them fit under the first paragraph, which is
///   enough to start the paragraph there, and the one line left over is too few to end it, so a
///   line has to come back from the page before - and that leaves one line there too.
/// </remarks>
public class WidowControlTests
{
    /// <summary>
    ///   A one-line paragraph and then a three-line one, on pages of the given height with no
    ///   margins. A line of this text is about 11.5 points tall.
    /// </summary>
    private static Document Arranged(double pageHeight, bool widowControl, double spaceAfter = 0, bool leading = true)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;

        var section = document.AddSection();
        section.PageSetup.PageHeight = Unit.FromPoint(pageHeight);
        section.PageSetup.TopMargin = 0;
        section.PageSetup.BottomMargin = 0;

        if (leading)
            section.AddParagraph("First").Format.SpaceAfter = Unit.FromPoint(spaceAfter);

        var paragraph = section.AddParagraph();
        paragraph.Format.WidowControl = widowControl;
        paragraph.AddText("Second one");
        paragraph.AddLineBreak();
        paragraph.AddText("Second two");
        paragraph.AddLineBreak();
        paragraph.AddText("Second three");

        return document;
    }

    /// <summary>How many lines of text each page carries, in page order.</summary>
    private static int[] LinesOnEachPageOf(Document document)
    {
        var pdf = Rendered.Of(document);
        return [.. Enumerable.Range(0, pdf.PageCount).Select(idx => TextBaselines.LinesOf(pdf.Pages[idx]).Count)];
    }

    /// <summary>
    ///   Two lines fit under the first paragraph and its space after, and the third does not. The
    ///   paragraph fits on a page of its own, so it goes over whole.
    /// </summary>
    [Test]
    [Arguments(0)]
    [Arguments(6)]
    [Arguments(12)]
    public void AParagraphWhoseFirstLineWouldStandAloneGoesOverWhole(double spaceAfter)
    {
        var lines = LinesOnEachPageOf(Arranged(pageHeight: 40 + spaceAfter, widowControl: true, spaceAfter));

        lines.Should().Equal([1, 3], "no line of the second paragraph is left alone at the foot of the first page");
    }

    /// <summary>
    ///   A heading kept with the paragraph goes over with it. Two lines of the paragraph fit under
    ///   the heading, which used to be enough to leave the heading where it was.
    /// </summary>
    [Test]
    public void AHeadingKeptWithTheParagraphGoesOverWithIt()
    {
        var document = Arranged(pageHeight: 52, widowControl: true);
        var section = document.LastSection;
        var heading = new Paragraph();
        heading.AddText("Heading");
        heading.Format.KeepWithNext = true;
        section.Elements.InsertObject(1, heading);

        LinesOnEachPageOf(document).Should().Equal([1, 4]);
    }

    /// <summary>
    ///   A page holds two lines, so the paragraph fits on none and has to split. Every line is
    ///   still drawn and no page is left empty.
    /// </summary>
    [Test]
    public void AParagraphTallerThanAPageStillSplits()
    {
        var lines = LinesOnEachPageOf(Arranged(pageHeight: 26, widowControl: true, leading: false));

        lines.Should().Equal([1, 2]);
    }

    /// <summary>
    ///   The same paragraph after another one. It cannot start under the first paragraph, where
    ///   one line fits, and it splits over the two pages after.
    /// </summary>
    [Test]
    public void AParagraphTallerThanAPageStillSplitsAfterAnotherParagraph()
    {
        var lines = LinesOnEachPageOf(Arranged(pageHeight: 26, widowControl: true));

        lines.Should().Equal([1, 1, 2]);
    }

    /// <summary>
    ///   Without widow control the paragraph breaks where the page ends, and its last line goes
    ///   over alone.
    /// </summary>
    [Test]
    public void WithoutWidowControlAParagraphBreaksWhereThePageEnds()
    {
        var lines = LinesOnEachPageOf(Arranged(pageHeight: 40, widowControl: false));

        lines.Should().Equal([3, 1]);
    }
}
