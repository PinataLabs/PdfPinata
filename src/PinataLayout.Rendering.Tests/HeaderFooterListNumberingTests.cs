using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class HeaderFooterListNumberingTests
{
    private static readonly Unit Margin = Unit.FromCentimeter(2.5);
    private static readonly string FourLines = string.Join(" ", Enumerable.Repeat("Item words", 40));

    private static Document KeptTogetherItems(Action<Section, bool> headersAndFooters, bool numbered, bool widowControl,
        int sections = 1, int items = 40)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal].Font.Name = "Arial";
        document.Styles[StyleNames.Normal].Font.Size = 11;
        for (var number = 0; number < sections; number++)
        {
            var section = document.AddSection();
            section.PageSetup.TopMargin = Margin;
            section.PageSetup.BottomMargin = Margin;
            section.PageSetup.HeaderDistance = "1.25cm";
            section.PageSetup.FooterDistance = "1.25cm";
            headersAndFooters(section, numbered);

            for (var index = 0; index < items; index++)
            {
                var item = section.AddParagraph(FourLines);
                item.Format.ListInfo.ListType = ListType.NumberList1;
                item.Format.KeepTogether = true;
                item.Format.WidowControl = widowControl;
            }
        }

        return document;
    }

    private static void Line(HeaderFooter headerFooter, string text, ListType listType, bool numbered)
    {
        var paragraph = headerFooter.AddParagraph(text);
        if (numbered)
            paragraph.Format.ListInfo.ListType = listType;
    }

    private static List<List<IReadOnlyList<int>>> BodyOf(PdfDocument pdf) =>
        RunsOnEachPage(pdf, (page, y) => y < page.Height.Point - Margin.Point && y > Margin.Point);

    private static List<List<IReadOnlyList<int>>> HeadersOf(PdfDocument pdf) =>
        RunsOnEachPage(pdf, (page, y) => y >= page.Height.Point - Margin.Point);

    private static List<List<IReadOnlyList<int>>> FootersOf(PdfDocument pdf) =>
        RunsOnEachPage(pdf, (_, y) => y <= Margin.Point);

    private static List<List<IReadOnlyList<int>>> RunsOnEachPage(PdfDocument pdf, Func<PdfPage, double, bool> where) =>
        pdf.Pages.Cast<PdfPage>()
            .Select(page => Glyphs.PlacedOn(page)
                .Where(placed => where(page, placed.Y))
                .Select(placed => placed.Run)
                .ToList())
            .ToList();

    private static void BodyShouldBeNumberedAsWithoutHeaderLists(Action<Section, bool> headersAndFooters, bool widowControl, int sections = 1)
    {
        var plain = Rendered.Of(KeptTogetherItems(headersAndFooters, numbered: false, widowControl, sections));
        var numbered = Rendered.Of(KeptTogetherItems(headersAndFooters, numbered: true, widowControl, sections));

        numbered.PageCount.Should().BeGreaterThan(2);
        BodyOf(numbered).Should().BeEquivalentTo(BodyOf(plain), options => options.WithStrictOrdering(),
            "a list in a header or footer is numbered on its own, so the body's items are numbered as they are without one");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AKeptTogetherItemMovingToAPageWithANumberedHeaderKeepsItsNumber(bool widowControl) =>
        BodyShouldBeNumberedAsWithoutHeaderLists(
            (section, numbered) => Line(section.Headers.Primary, "Head", ListType.NumberList2, numbered), widowControl);

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AHeaderListOfTheBodysOwnTypeDoesNotTakeTheBodysNumbers(bool widowControl) =>
        BodyShouldBeNumberedAsWithoutHeaderLists(
            (section, numbered) => Line(section.Headers.Primary, "Head", ListType.NumberList1, numbered), widowControl);

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AFooterListOfTheBodysOwnTypeDoesNotTakeTheBodysNumbers(bool widowControl) =>
        BodyShouldBeNumberedAsWithoutHeaderLists(
            (section, numbered) =>
            {
                Line(section.Footers.Primary, "Foot", ListType.NumberList1, numbered);
                Line(section.Footers.Primary, "Foot", ListType.NumberList1, numbered);
            }, widowControl);

    private static void FirstOddAndEvenLists(Section section, bool numbered)
    {
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        section.PageSetup.OddAndEvenPagesHeaderFooter = true;
        Line(section.Headers.FirstPage, "First", ListType.NumberList2, numbered);
        Line(section.Headers.Primary, "Odd", ListType.NumberList1, numbered);
        Line(section.Headers.EvenPage, "Even", ListType.NumberList3, numbered);
        Line(section.Footers.EvenPage, "Even foot", ListType.NumberList1, numbered);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void FirstOddAndEvenHeaderAndFooterListsLeaveTheBodysNumberingAlone(bool widowControl) =>
        BodyShouldBeNumberedAsWithoutHeaderLists(FirstOddAndEvenLists, widowControl);

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ListsInTheHeadersOfEverySectionLeaveTheBodysNumberingAlone(bool widowControl) =>
        BodyShouldBeNumberedAsWithoutHeaderLists(
            (section, numbered) => Line(section.Headers.Primary, "Head", ListType.NumberList1, numbered), widowControl, sections: 2);

    [Test]
    public void AHeaderListIsNumberedTheSameOnEveryPage()
    {
        var pdf = Rendered.Of(KeptTogetherItems(
            (section, numbered) => Line(section.Headers.Primary, "Head", ListType.NumberList2, numbered),
            numbered: true, widowControl: true, sections: 2));

        var headers = HeadersOf(pdf);
        headers.Count.Should().BeGreaterThan(6);
        headers.Should().AllBeEquivalentTo(headers[0], options => options.WithStrictOrdering(),
            "a header is laid out for each page it is printed on, so its list starts again on every page and in every section");
    }

    [Test]
    public void AFooterListIsNumberedTheSameOnEveryPage()
    {
        var pdf = Rendered.Of(KeptTogetherItems(
            (section, numbered) =>
            {
                Line(section.Headers.Primary, "Head", ListType.NumberList1, numbered);
                Line(section.Footers.Primary, "Foot", ListType.NumberList1, numbered);
            },
            numbered: true, widowControl: true));

        var footers = FootersOf(pdf);
        footers.Count.Should().BeGreaterThan(3);
        footers.Should().AllBeEquivalentTo(footers[0], options => options.WithStrictOrdering(),
            "a footer's list starts again on every page and does not carry on from the header's");
        HeadersOf(pdf)[0][0].Should().Equal(footers[0][0], "the header's list and the footer's both start at 1");
    }

    private static IReadOnlyList<int> FirstLabelOf(ListType listType)
    {
        var document = new Document();
        document.AddSection().AddParagraph("Item").Format.ListInfo.ListType = listType;
        return Glyphs.RunsOn(Rendered.Of(document).Pages[0])[0];
    }

    [Test]
    public void FirstOddAndEvenHeaderListsAreEachNumberedFromTheStart()
    {
        var pdf = Rendered.Of(KeptTogetherItems(FirstOddAndEvenLists, numbered: true, widowControl: true));

        var labels = HeadersOf(pdf).Select(header => header[0]).ToList();
        var footerLabels = FootersOf(pdf).Select(footer => footer.FirstOrDefault()).ToList();
        labels.Count.Should().BeGreaterThan(3);
        labels[0].Should().Equal(FirstLabelOf(ListType.NumberList2), "the first page's header starts its list at 1)");
        for (var page = 2; page <= labels.Count; page++)
        {
            labels[page - 1].Should().Equal(FirstLabelOf(page % 2 == 0 ? ListType.NumberList3 : ListType.NumberList1),
                "page {0}'s header starts its list afresh", page);
            if (page % 2 == 0)
                footerLabels[page - 1].Should().Equal(FirstLabelOf(ListType.NumberList1), "page {0}'s footer starts its list afresh", page);
        }
    }
}
