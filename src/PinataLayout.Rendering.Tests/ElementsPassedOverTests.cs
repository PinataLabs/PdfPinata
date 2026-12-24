using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes.Charts;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A table without a cell (#645) and a bookmark that stands between paragraphs (#655) draw nothing, and
///   the elements either side of one are laid out and tagged as neighbours.
/// </summary>
public class ElementsPassedOverTests
{
    public enum Passed { TableWithNoRows, TableWithNoColumns, Bookmark, TwoBookmarks, BookmarkAndTable }

    public enum Place { Section, Cell, Header, TextFrame }

    [Test]
    [MatrixDataSource]
    public void TheSpaceAroundItIsThatBetweenNeighbours(
        [Matrix(Passed.TableWithNoRows, Passed.TableWithNoColumns, Passed.Bookmark, Passed.TwoBookmarks, Passed.BookmarkAndTable)] Passed passed,
        [Matrix(Place.Section, Place.Cell, Place.Header, Place.TextFrame)] Place place)
    {
        AssertSameAsWithout(passed, (section, add) =>
        {
            var elements = ElementsOf(section, place);
            elements.AddParagraph("Above").Format.SpaceAfter = 12;
            add(elements);
            elements.AddParagraph("Below").Format.SpaceBefore = 12;
            section.AddParagraph("After");
        });
    }

    [Test]
    [MatrixDataSource]
    public void ItCanStandAlone(
        [Matrix(Passed.TableWithNoRows, Passed.TableWithNoColumns, Passed.Bookmark)] Passed passed,
        [Matrix(Place.Section, Place.Cell, Place.Header, Place.TextFrame)] Place place)
    {
        AssertSameAsWithout(passed, (section, add) =>
        {
            add(ElementsOf(section, place));
            if (place != Place.Section)
                section.AddParagraph("After");
        });
    }

    [Test]
    [MatrixDataSource]
    public void ItDoesNotWidenAChartsTextArea(
        [Matrix(Passed.TableWithNoRows, Passed.TableWithNoColumns, Passed.Bookmark)] Passed passed,
        [Matrix(true, false)] bool alone)
    {
        var expected = Charted(null);

        Charted(passed).Should().Be(expected);

        string Charted(Passed? added)
        {
            var page = Rendered.FirstPageOf(Built((section, add) =>
            {
                var chart = section.AddChart(ChartType.Line);
                chart.Width = 250;
                chart.Height = 150;
                chart.SeriesCollection.AddSeries().Add(1, 2);
                if (!alone)
                    chart.LeftArea.AddParagraph("Left");
                add(chart.LeftArea.Elements);
            }, added));
            return string.Concat(page.Contents.Elements.Select((_, i) => page.Contents.Elements.GetDictionary(i)!.Stream.ToString()));
        }
    }

    [Test]
    [MatrixDataSource]
    public void AHeadingBeforeItStaysWithTheParagraphAfterIt(
        [Matrix(Passed.TableWithNoRows, Passed.TableWithNoColumns, Passed.Bookmark, Passed.TwoBookmarks, Passed.BookmarkAndTable)] Passed passed,
        [Matrix(true, false)] bool headingKeptTogether)
    {
        var pages = AssertSameAsWithout(passed, (section, add) =>
        {
            FillAllButTwoLines(section);
            var heading = section.AddParagraph("Heading");
            heading.Format.KeepWithNext = true;
            heading.Format.KeepTogether = headingKeptTogether;
            add(section.Elements);
            AddThreeLinesKeptTogether(section);
        });

        pages.Should().HaveCount(2);
        pages[1].Should().HaveCount(4, "the heading goes over with the three lines under it");
    }

    [Test]
    [Arguments(Passed.TableWithNoRows)]
    [Arguments(Passed.TableWithNoColumns)]
    [Arguments(Passed.Bookmark)]
    [Arguments(Passed.TwoBookmarks)]
    public void AHeadingBeforeItStaysWhereThereIsRoom(Passed passed)
    {
        foreach (var place in new[] { Place.Section, Place.Cell })
        {
            AssertSameAsWithout(passed, (section, add) =>
            {
                var elements = ElementsOf(section, place);
                elements.AddParagraph("First on the page");
                elements.AddParagraph("Heading").Format.KeepWithNext = true;
                add(elements);
                elements.AddParagraph("Under the heading");
            }).Should().HaveCount(1);
        }
    }

    [Test]
    [Arguments(Passed.TableWithNoRows)]
    [Arguments(Passed.TableWithNoColumns)]
    [Arguments(Passed.Bookmark)]
    public void ItCanBeTheLastElementAfterAHeading(Passed passed)
    {
        AssertSameAsWithout(passed, (section, add) =>
        {
            section.AddParagraph("First on the page");
            section.AddParagraph("Heading").Format.KeepWithNext = true;
            add(section.Elements);
        });
    }

    /// <summary>At most ten elements are kept together, and one that is passed over is not one of them.</summary>
    [Test]
    [Arguments(Passed.TableWithNoRows)]
    [Arguments(Passed.Bookmark)]
    public void ItDoesNotCountTowardsTheElementsKeptTogether(Passed passed)
    {
        AssertSameAsWithout(passed, (section, add) =>
        {
            for (var i = 0; i < 16; i++)
                section.AddParagraph("Line");
            for (var i = 0; i < 9; i++)
            {
                var kept = section.AddParagraph("Kept");
                kept.Format.KeepWithNext = true;
                kept.Format.KeepTogether = true;
                add(section.Elements);
            }

            AddThreeLinesKeptTogether(section);
        });
    }

    /// <summary>The body goes under a tall header where its first line fits, and that line may stand after it.</summary>
    [Test]
    [Arguments(Passed.TableWithNoRows)]
    [Arguments(Passed.TableWithNoColumns)]
    [Arguments(Passed.Bookmark)]
    public void TheBodyUnderATallHeaderStartsWhereItWouldWithoutIt(Passed passed)
    {
        foreach (var lines in new[] { 5, 20, 40 })
        {
            AssertSameAsWithout(passed, (section, add) =>
            {
                for (var i = 0; i < lines; i++)
                    section.Headers.Primary.AddParagraph("Header");
                add(section.Elements);
                section.AddParagraph("Body");
            });
        }
    }

    [Test]
    [Arguments(Passed.TableWithNoRows)]
    [Arguments(Passed.TableWithNoColumns)]
    public void AListItStandsInIsOneList(Passed passed)
    {
        var document = Built((section, add) =>
        {
            section.AddParagraph("One").Format.ListInfo.ListType = ListType.NumberList1;
            add(section.Elements);
            section.AddParagraph("Two").Format.ListInfo.ListType = ListType.NumberList1;
        }, passed);

        var root = Structure.Of(document);
        Tags(root).Should().NotContain("Table");
        Tags(root).Count(tag => tag == "L").Should().Be(1);
    }

    [Test]
    public void ALinkGoesToThePageOfABookmarkAfterAHeading()
    {
        var document = Built((section, add) =>
        {
            section.AddParagraph().AddHyperlink("mark0").AddText("Link");
            FillAllButTwoLines(section, taken: 1);
            section.AddParagraph("Heading").Format.KeepWithNext = true;
            add(section.Elements);
            AddThreeLinesKeptTogether(section);
        }, Passed.Bookmark);

        var rendered = Rendered.Of(document);

        rendered.PageCount.Should().Be(2);
        rendered.Pages[0].Annotations.Count.Should().Be(1);
        var link = rendered.Pages[0].Annotations[0];
        var destination = link.Elements.GetArray("/Dest") ?? link.Elements.GetDictionary("/A")?.Elements.GetArray("/D");
        destination.Should().NotBeNull();
        destination!.Elements.GetReference(0)!.ObjectID.Should().Be(rendered.Pages[1].Reference!.ObjectID);
    }

    /// <summary>
    ///   Asserts that the document is laid out and tagged as it is without the element, and answers the
    ///   text on each page.
    /// </summary>
    private static List<List<string>> AssertSameAsWithout(Passed passed, Action<Section, Action<DocumentElements>> fill)
    {
        var expected = Rendered.Of(Built(fill, null));
        var actual = Rendered.Of(Built(fill, passed));

        var pages = TextOn(actual);
        pages.Should().BeEquivalentTo(TextOn(expected), options => options.WithStrictOrdering());
        Tags(Structure.RootOf(actual)).Should().Equal(Tags(Structure.RootOf(expected)));
        return pages;
    }

    private static List<List<string>> TextOn(PdfDocument document) =>
        document.Pages.Cast<PdfPage>()
            .Select(page => Glyphs.PlacedOn(page).Select(run => $"{run.X:0.##} {run.Y:0.##} {string.Join(",", run.Run)}").ToList())
            .ToList();

    private static List<string> Tags(StructureNode node) =>
        node == null ? [] : [node.Tag, .. node.Children.SelectMany(Tags), "end"];

    private static Document Built(Action<Section, Action<DocumentElements>> fill, Passed? passed)
    {
        var document = new Document();
        document.Styles["Normal"]!.Font.Size = 10;
        var section = document.AddSection();
        var setup = section.PageSetup;
        setup.PageWidth = setup.PageHeight = 400;
        setup.LeftMargin = setup.RightMargin = setup.TopMargin = setup.BottomMargin = 50;

        var bookmarks = 0;
        fill(section, elements =>
        {
            switch (passed)
            {
                case Passed.TableWithNoRows:
                    elements.AddTable().AddColumn();
                    break;
                case Passed.TableWithNoColumns:
                    elements.AddTable().Rows.Add(new Row());
                    break;
                case Passed.Bookmark:
                    elements.AddBookmark("mark" + bookmarks++);
                    break;
                case Passed.TwoBookmarks:
                    elements.AddBookmark("mark" + bookmarks++);
                    elements.AddBookmark("mark" + bookmarks++);
                    break;
                case Passed.BookmarkAndTable:
                    elements.AddBookmark("mark" + bookmarks++);
                    elements.AddTable().AddColumn();
                    break;
            }
        });
        return document;
    }

    private static DocumentElements ElementsOf(Section section, Place place)
    {
        switch (place)
        {
            case Place.Cell:
                var table = section.AddTable();
                table.AddColumn();
                return table.AddRow().Cells[0].Elements;
            case Place.Header:
                return section.Headers.Primary.Elements;
            case Place.TextFrame:
                return section.AddTextFrame().Elements;
            default:
                return section.Elements;
        }
    }

    /// <summary>The page is 300 pt high inside its margins and holds 26 lines.</summary>
    private static void FillAllButTwoLines(Section section, int taken = 0)
    {
        for (var i = taken; i < 24; i++)
            section.AddParagraph("Line");
    }

    private static void AddThreeLinesKeptTogether(Section section)
    {
        var paragraph = section.AddParagraph("One");
        paragraph.AddLineBreak();
        paragraph.AddText("Two");
        paragraph.AddLineBreak();
        paragraph.AddText("Three");
        paragraph.Format.KeepTogether = true;
    }
}
