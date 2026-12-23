using System;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A table with rows and no columns is laid out as one with columns and no rows: it has no height and
///   draws nothing. (#637)
/// </summary>
public class TableWithoutColumnsTests
{
    public enum Place { Body, Header, TextFrame, Cell }

    [Test]
    [MatrixDataSource]
    public void ItIsLaidOutAsATableWithNoRows(
        [Matrix(Place.Body, Place.Header, Place.TextFrame, Place.Cell)] Place place,
        [Matrix("one row", "three rows", "tall row", "heading row", "second row heading", "kept with", "bordered", "row added to no columns")] string rows,
        [Matrix(true, false)] bool tagged)
    {
        var expected = Drawn(place, tagged, table => table.AddColumn());
        expected.Should().Contain("BT", "the text around the table is drawn");

        Drawn(place, tagged, table => Fill(table, rows)).Should().Be(expected);
    }

    private static void Fill(Table table, string rows)
    {
        if (rows == "row added to no columns")
        {
            table.Rows.Add(new Row());
            return;
        }

        table.AddColumn();
        for (var i = 0; i < (rows == "one row" ? 1 : 3); i++)
            table.AddRow().Cells[0].AddParagraph("Cell");

        switch (rows)
        {
            case "tall row":
                table.Rows[0].Height = Unit.FromCentimeter(5);
                break;
            case "heading row":
                table.Rows[0].HeadingFormat = true;
                break;
            case "second row heading":
                table.Rows[1].HeadingFormat = true;
                break;
            case "kept with":
                table.Rows[0].KeepWith = 2;
                break;
            case "bordered":
                table.Borders.Width = 3;
                table.Shading.Color = Colors.Red;
                break;
        }

        table.Columns.RemoveObjectAt(0);
    }

    /// <summary>The content streams of the page, which hold everything drawn on it and where.</summary>
    private static string Drawn(Place place, bool tagged, Action<Table> fill)
    {
        var document = new Document();
        var section = document.AddSection();
        section.AddParagraph("Before");
        var elements = place switch
        {
            Place.Header => section.Headers.Primary.Elements,
            Place.TextFrame => section.AddTextFrame().Elements,
            Place.Cell => ACellOf(section).Elements,
            _ => section.Elements
        };
        elements.AddParagraph("Above").Format.SpaceAfter = 12;
        fill(elements.AddTable());
        elements.AddParagraph("Below").Format.SpaceBefore = 8;
        section.AddParagraph("After");

        var renderer = new PdfDocumentRenderer { Document = document, TagContent = tagged };
        renderer.RenderDocument();
        renderer.PdfDocument.PageCount.Should().Be(1);
        var page = renderer.PdfDocument.Pages[0];
        return string.Concat(page.Contents.Elements.Select((_, i) => page.Contents.Elements.GetDictionary(i)!.Stream.ToString()));
    }

    private static Cell ACellOf(Section section)
    {
        var table = section.AddTable();
        table.AddColumn();
        return table.AddRow().Cells[0];
    }
}
