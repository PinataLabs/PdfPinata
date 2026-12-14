using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class NextPageProbeTests
{
    private const int Items = 40;
    private static readonly Unit TopMargin = Unit.FromCentimeter(2.5);
    private static readonly string FourLinesThatWidowControlMeasuresTheNextPageFor = string.Join(" ", Enumerable.Repeat("Item words", 40));

    private static Document NumberedItems(bool numberedHeader, bool widowControl = true)
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.TopMargin = TopMargin;
        section.PageSetup.HeaderDistance = "1.25cm";

        var head = section.Headers.Primary.AddParagraph("Head");
        if (numberedHeader)
            head.Format.ListInfo.ListType = ListType.NumberList2;

        for (var index = 0; index < Items; index++)
        {
            var item = section.AddParagraph(FourLinesThatWidowControlMeasuresTheNextPageFor);
            item.Format.ListInfo.ListType = ListType.NumberList1;
            item.Format.WidowControl = widowControl;
        }

        return document;
    }

    private static List<List<IReadOnlyList<int>>> BodyOf(PdfDocument pdf) =>
        RunsOnEachPage(pdf, (page, y) => y < page.Height.Point - TopMargin.Point);

    private static List<List<IReadOnlyList<int>>> HeadersOf(PdfDocument pdf) =>
        RunsOnEachPage(pdf, (page, y) => y >= page.Height.Point - TopMargin.Point);

    private static List<List<IReadOnlyList<int>>> RunsOnEachPage(PdfDocument pdf, Func<PdfPage, double, bool> where) =>
        pdf.Pages.Cast<PdfPage>()
            .Select(page => Glyphs.PlacedOn(page)
                .Where(placed => where(page, placed.Y))
                .Select(placed => placed.Run)
                .ToList())
            .ToList();

    [Test]
    public void ANumberedListInTheHeaderLeavesTheBodysNumberingAlone()
    {
        var plain = Rendered.Of(NumberedItems(numberedHeader: false));
        var numbered = Rendered.Of(NumberedItems(numberedHeader: true));

        numbered.PageCount.Should().BeGreaterThan(1);
        BodyOf(numbered).Should().BeEquivalentTo(BodyOf(plain), options => options.WithStrictOrdering(),
            "the header's list is numbered on its own, so the body's items are numbered 1 to {0} either way", Items);
    }

    [Test]
    public void ANumberedHeaderIsNumberedAsItIsWhenNothingIsMeasured()
    {
        var measured = Rendered.Of(NumberedItems(numberedHeader: true));
        var unmeasured = Rendered.Of(NumberedItems(numberedHeader: true, widowControl: false));

        measured.PageCount.Should().BeGreaterThan(2);
        HeadersOf(measured).Take(3).Should().BeEquivalentTo(HeadersOf(unmeasured).Take(3), options => options.WithStrictOrdering(),
            "each page's header is numbered when that page is laid out, whether or not it was measured before");
    }

    private static Document EvenHeaderAndFooterWithBookmarks(bool widowControl)
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.OddAndEvenPagesHeaderFooter = true;
        section.Headers.Primary.AddParagraph("Odd head");
        section.Headers.EvenPage.AddParagraph("Even head").AddBookmark("evenHead");
        section.Footers.EvenPage.AddParagraph("Even foot").AddBookmark("evenFoot");

        section.AddParagraph("Filler").Format.WidowControl = widowControl;
        for (var index = 0; index < 60; index++)
            section.AddParagraph(string.Join(" ", Enumerable.Repeat("Item words", 30))).Format.WidowControl = widowControl;

        var links = section.AddParagraph();
        links.AddHyperlink("evenHead").AddText("Head ");
        links.AddHyperlink("evenFoot").AddText("Foot");
        return document;
    }

    private static List<int> PagesLinkedTo(PdfDocument pdf)
    {
        var pages = pdf.Pages.Cast<PdfPage>().Select(page => page.Reference.ObjectNumber).ToList();
        return pdf.Pages.Cast<PdfPage>()
            .SelectMany(page => page.Annotations.OfType<PdfAnnotation>())
            .Select(link => pages.IndexOf(((PdfReference)link.Elements.GetArray("/Dest").Elements[0]).ObjectNumber) + 1)
            .ToList();
    }

    [Test]
    public void ABookmarkInTheEvenHeaderOrFooterIsOnAnEvenPage()
    {
        var measured = Rendered.Of(EvenHeaderAndFooterWithBookmarks(widowControl: true));
        var unmeasured = Rendered.Of(EvenHeaderAndFooterWithBookmarks(widowControl: false));

        PagesLinkedTo(unmeasured).Should().Equal(2, 2);
        PagesLinkedTo(measured).Should().Equal(PagesLinkedTo(unmeasured),
            "the even header and footer are first laid out on page 2, and measuring an odd page does not lay them out");
    }

    [Test]
    public void AnOddPageShowsTheOddHeaderAndFooterAfterAnEvenPageMeasuredIt()
    {
        var measured = Rendered.Of(EvenHeaderAndFooterWithBookmarks(widowControl: true));
        var unmeasured = Rendered.Of(EvenHeaderAndFooterWithBookmarks(widowControl: false));

        measured.PageCount.Should().BeGreaterThan(3);
        HeadersOf(measured).Should().BeEquivalentTo(HeadersOf(unmeasured), options => options.WithStrictOrdering(),
            "measuring page 3 from page 2 does not choose its header for it");
    }

    private static Document TwoSectionsWithBookmarksInEveryHeaderAndFooter(bool widowControl)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal].Font.Size = 11;
        var names = new List<string>();
        for (var number = 0; number < 2; number++)
        {
            var section = document.AddSection();
            section.PageSetup.OddAndEvenPagesHeaderFooter = true;
            var oddHead = section.Headers.Primary.AddParagraph("Odd head ");
            oddHead.AddPageField();
            oddHead.AddBookmark("oddHead" + number);
            var evenHead = section.Headers.EvenPage.AddParagraph("Even head ");
            evenHead.AddPageField();
            evenHead.AddBookmark("evenHead" + number);
            section.Footers.Primary.AddParagraph("Odd foot").AddBookmark("oddFoot" + number);
            section.Footers.EvenPage.AddParagraph("Even foot").AddBookmark("evenFoot" + number);
            names.AddRange(["oddHead" + number, "evenHead" + number, "oddFoot" + number, "evenFoot" + number]);

            if (number == 1)
                section.AddParagraph("Filler").Format.WidowControl = widowControl;
            for (var index = 0; index < 25; index++)
                section.AddParagraph(string.Join(" ", Enumerable.Repeat("Item words", 30))).Format.WidowControl = widowControl;
        }

        var links = document.LastSection.AddParagraph();
        foreach (var name in names)
            links.AddHyperlink(name).AddText(name + " ");
        return document;
    }

    [Test]
    public void MeasuringPastTheEndOfASectionRecordsNoBookmark()
    {
        var measured = Rendered.Of(TwoSectionsWithBookmarksInEveryHeaderAndFooter(widowControl: true));
        var unmeasured = Rendered.Of(TwoSectionsWithBookmarksInEveryHeaderAndFooter(widowControl: false));

        measured.PageCount.Should().Be(unmeasured.PageCount);
        PagesLinkedTo(measured).Should().Equal(PagesLinkedTo(unmeasured),
            "a header or footer records its bookmark only on a page it is printed on, never on one that was only measured");
    }
}
