using System;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A section shows the previous section's header and footer unless it was given one of its own, and
///   reading the property does not give it one.
/// </summary>
public class ReadHeaderFooterRenderingTests
{
    [Test]
    [MatrixDataSource]
    public void ASectionWhoseHeaderOrFooterWasOnlyReadShowsThePreviousSections(
        [Matrix(true, false)] bool header, [Matrix] HeaderFooterIndex slot)
    {
        var document = ThreeSections(header, slot);

        _ = SlotOf(document.Sections[1], header, slot);

        PagesShowingHead(document).Should().Equal(PagesUsing(slot));
    }

    [Test]
    public void ReadingWhatIsInAHeaderDoesNotTakeItAway()
    {
        var document = ThreeSections(header: true, HeaderFooterIndex.Primary);

        var header = document.Sections[1].Headers.Primary;
        _ = header.Elements.Count;
        _ = header.Format.Font;

        PagesShowingHead(document).Should().Equal(1, 2, 3);
    }

    [Test]
    [MatrixDataSource]
    public void ASectionGivenAHeaderWithNothingToShowShowsNone(
        [Matrix("an empty one", "an empty paragraph", "a format", "a style")] string given,
        [Matrix(true, false)] bool header,
        [Matrix(true, false)] bool throughMdddl)
    {
        var document = ThreeSections(header, HeaderFooterIndex.Primary);
        var second = document.Sections[1];
        var slots = header ? second.Headers : second.Footers;

        switch (given)
        {
            case "an empty one": slots.Primary = new HeaderFooter(); break;
            case "an empty paragraph": slots.Primary.AddParagraph(); break;
            case "a format": slots.Primary.Format.SpaceBefore = Unit.FromPoint(6); break;
            case "a style": slots.Primary.Style = "Normal"; break;
            default: throw new ArgumentOutOfRangeException(nameof(given));
        }

        PagesShowingHead(throughMdddl ? Reread(document) : document).Should().Equal(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void AnEmptyHeaderBlockInMdddlGivesASectionNoHeader(bool writtenAgain)
    {
        var document = DdlReader.DocumentFromString(
            """
            \document { \section { \primaryheader { Head } \paragraph { x } }
                        \section { \primaryheader { } \paragraph { y } } }
            """);

        PagesShowingHead(writtenAgain ? Reread(document) : document).Should().Equal(1);
    }

    [Test]
    public void AHeaderThatWasFilledAndThenEmptiedGivesWayToThePreviousSections()
    {
        var document = ThreeSections(header: true, HeaderFooterIndex.Primary);
        var header = document.Sections[1].Headers.Primary;
        header.AddParagraph("Other");

        header.Elements.Clear();

        PagesShowingHead(document).Should().Equal(1, 2, 3);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ACopyOfADocumentShowsTheHeadersTheOriginalDoes(bool assigned)
    {
        var document = ThreeSections(header: true, HeaderFooterIndex.Primary);
        if (assigned)
            document.Sections[1].Headers.Primary = new HeaderFooter();
        else
            _ = document.Sections[1].Headers.Primary;

        var copy = PagesShowingHead(document.Clone());

        copy.Should().Equal(assigned ? [1] : [1, 2, 3]);
        PagesShowingHead(document).Should().Equal(copy);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ACopyOfASectionShowsTheHeaderTheOriginalDoes(bool assigned)
    {
        var document = ThreeSections(header: true, HeaderFooterIndex.Primary);
        var third = document.Sections[2];
        if (assigned)
            third.Headers.Primary = new HeaderFooter();
        else
            _ = third.Headers.Primary;

        document.Sections.Add(third.Clone());

        PagesShowingHead(document).Should().Equal(assigned ? [1, 2] : [1, 2, 3, 4]);
    }

    [Test]
    public void AFirstSectionWhoseHeaderWasOnlyReadShowsNone()
    {
        var document = new Document();
        var first = document.AddSection();
        first.AddParagraph("x");
        _ = first.Headers.Primary;
        document.AddSection().AddParagraph("y");

        PagesShowingHead(document).Should().BeEmpty();
    }

    /// <summary>
    ///   Three sections of a page each, the first of which says "Head" in one slot. The slot is made
    ///   to be used, and the other two say nothing.
    /// </summary>
    private static Document ThreeSections(bool header, HeaderFooterIndex slot)
    {
        var document = new Document();
        var first = document.AddSection();
        first.PageSetup.DifferentFirstPageHeaderFooter = slot == HeaderFooterIndex.FirstPage;
        first.PageSetup.OddAndEvenPagesHeaderFooter = slot == HeaderFooterIndex.EvenPage;
        SlotOf(first, header, slot).AddParagraph("Head");
        first.AddParagraph("x");
        document.AddSection().AddParagraph("y");
        document.AddSection().AddParagraph("z");
        return document;
    }

    private static int[] PagesUsing(HeaderFooterIndex slot) =>
        slot == HeaderFooterIndex.EvenPage ? [2] : [1, 2, 3];

    private static HeaderFooter SlotOf(Section section, bool header, HeaderFooterIndex slot)
    {
        var slots = header ? section.Headers : section.Footers;
        return slot switch
        {
            HeaderFooterIndex.Primary => slots.Primary,
            HeaderFooterIndex.FirstPage => slots.FirstPage,
            HeaderFooterIndex.EvenPage => slots.EvenPage,
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };
    }

    private static Document Reread(Document document) =>
        DdlReader.DocumentFromString(DdlWriter.WriteToString(document));

    private static int[] PagesShowingHead(Document document)
    {
        var glyphs = Glyphs.For("Head");
        var pages = Rendered.Of(document).Pages;
        return Enumerable.Range(1, pages.Count)
            .Where(page => Glyphs.PlacedOn(pages[page - 1]).Any(placed => placed.Run.SequenceEqual(glyphs)))
            .ToArray();
    }
}
