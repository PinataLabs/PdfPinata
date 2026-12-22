using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Marking a column with <c>HeadingFormat</c> leaves the heading rows as the rows themselves say.
/// </summary>
public class HeadingColumnTests
{
    [Test]
    [Arguments(1, true)]
    [Arguments(2, true)]
    [Arguments(3, true)]
    [Arguments(2, false)]
    public void ATableOfOneRowIsDrawn(int headingColumns, bool horizontalPageBreak)
    {
        var rendered = Rendered.Of(ATable(rows: 1, headingRows: 0, headingColumns, horizontalPageBreak));

        RowsOnEachPageOf(rendered).Should().ContainSingle().Which.Should().Equal("row0");
    }

    [Test]
    [Arguments(1, true)]
    [Arguments(2, true)]
    [Arguments(2, false)]
    public void NoRowIsRepeatedOnALaterPageWhenNoneIsMarked(int headingColumns, bool horizontalPageBreak)
    {
        var rendered = Rendered.Of(ATable(rows: 100, headingRows: 0, headingColumns, horizontalPageBreak));

        var pages = RowsOnEachPageOf(rendered);
        pages.Count.Should().BeGreaterThan(1);
        pages.SelectMany(rows => rows).Should().Equal(RowNames(0, 100));
    }

    [Test]
    [Arguments(1, 2, true)]
    [Arguments(2, 1, true)]
    [Arguments(1, 2, false)]
    public void TheMarkedRowsAndNoOthersAreRepeatedOnEachLaterPage(
        int headingRows, int headingColumns, bool horizontalPageBreak)
    {
        var rendered = Rendered.Of(ATable(rows: 100, headingRows, headingColumns, horizontalPageBreak));

        var pages = RowsOnEachPageOf(rendered);
        pages.Count.Should().BeGreaterThan(1);
        pages.Should().AllSatisfy(rows => rows.Take(headingRows).Should().Equal(RowNames(0, headingRows)));
        pages.SelectMany(rows => rows.Skip(headingRows))
            .Should().Equal(RowNames(headingRows, 100 - headingRows));
    }

    [Test]
    [Arguments(0, 1, true)]
    [Arguments(0, 2, true)]
    [Arguments(1, 2, true)]
    [Arguments(2, 1, true)]
    [Arguments(1, 2, false)]
    public void OnlyTheCellsOfAMarkedRowAreTaggedAsHeadings(
        int headingRows, int headingColumns, bool horizontalPageBreak)
    {
        var table = Structure.Of(ATable(rows: 6, headingRows, headingColumns, horizontalPageBreak)).Single("Table");

        table.Children.Select(row => string.Join(" ", row.ChildTags())).Should().Equal(
            Enumerable.Repeat("TH TH TH", headingRows).Concat(Enumerable.Repeat("TD TD TD", 6 - headingRows)));
    }

    private static Document ATable(int rows, int headingRows, int headingColumns, bool horizontalPageBreak)
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.HorizontalPageBreak = horizontalPageBreak;
        var table = section.AddTable();
        for (var index = 0; index < 3; index++)
            table.AddColumn("4cm").HeadingFormat = index < headingColumns;

        for (var index = 0; index < rows; index++)
        {
            var row = table.AddRow();
            if (index < headingRows)
                row.HeadingFormat = true;
            row.Cells[0].AddParagraph($"row{index}");
        }

        return document;
    }

    private static IEnumerable<string> RowNames(int first, int count) =>
        Enumerable.Range(first, count).Select(index => $"row{index}");

    private static List<string[]> RowsOnEachPageOf(PdfDocument document) =>
        [..document.Pages.Cast<PdfPage>().Select(page => PdfTextExtractor.ExtractText(page)
            .Split((char[])null, StringSplitOptions.RemoveEmptyEntries))];
}
