using System;
using System.Collections;
using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A row that replaces another is drawn as the same row added in order is.
/// </summary>
public class ReplacedRowTests
{
    [Test]
    public void BordersAndShadingSetOnEveryCellOfAReplacedRowAreDrawn()
    {
        static void Decorate(Row row)
        {
            foreach (Cell cell in row.Cells)
            {
                cell.Borders.Width = 2;
                cell.Shading.Color = Colors.Yellow;
            }
        }

        var replaced = ContentOf(TableWithAReplacedMiddleRow(new Row(), Decorate));

        replaced.Should().Be(ContentOf(TableWithAnAddedMiddleRow(new Row(), Decorate)));
        replaced.Should().NotBe(ContentOf(TableWithAnAddedMiddleRow(new Row(), _ => { })));
    }

    [Test]
    public void BordersAndShadingSetOnAReplacedRowItselfAreDrawn()
    {
        static void Decorate(Row row)
        {
            row.Borders.Width = 2;
            row.Shading.Color = Colors.Yellow;
        }

        var replaced = ContentOf(TableWithAReplacedMiddleRow(new Row(), Decorate));

        replaced.Should().Be(ContentOf(TableWithAnAddedMiddleRow(new Row(), Decorate)));
    }

    [Test]
    public void AReplacementThatBringsACellOfItsOwnIsDrawnAsAnAddedOneIs()
    {
        var replaced = ContentOf(TableWithAReplacedMiddleRow(ARowWithOneCell(), _ => { }));

        replaced.Should().Be(ContentOf(TableWithAnAddedMiddleRow(ARowWithOneCell(), _ => { })));
    }

    private static Row ARowWithOneCell()
    {
        var cell = new Cell();
        cell.AddParagraph("brought");
        cell.Shading.Color = Colors.Red;
        var row = new Row();
        row.Cells.Add(cell);
        return row;
    }

    private static Document TableWithAReplacedMiddleRow(Row row, Action<Row> decorate)
    {
        var table = ATable();
        table.AddRow();
        table.AddRow();
        table.AddRow();
        ((IList)table.Rows)[1] = row;
        decorate(row);
        return table.Document;
    }

    private static Document TableWithAnAddedMiddleRow(Row row, Action<Row> decorate)
    {
        var table = ATable();
        table.AddRow();
        table.Rows.Add(row);
        table.AddRow();
        decorate(row);
        return table.Document;
    }

    private static Table ATable()
    {
        var table = new Document().AddSection().AddTable();
        table.Borders.Width = 0.5;
        for (var column = 0; column < 3; column++)
            table.AddColumn(Unit.FromCentimeter(3));
        return table;
    }

    private static string ContentOf(Document document)
    {
        var page = Rendered.FirstPageOf(document);
        return Encoding.Latin1.GetString(page.Contents.CreateSingleContent().Stream.UnfilteredValue);
    }
}
