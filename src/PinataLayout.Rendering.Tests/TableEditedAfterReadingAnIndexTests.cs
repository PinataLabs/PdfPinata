using System;
using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A table edited after a position in it was read draws as the same table built in order does.
/// </summary>
public class TableEditedAfterReadingAnIndexTests
{
    private static string ContentOf(Action<Table> build)
    {
        var document = new Document();
        build(document.AddSection().AddTable());
        return Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(document)));
    }

    private static void AddColumns(Table table, params double[] centimetres)
    {
        foreach (var width in centimetres)
            table.AddColumn(Unit.FromCentimeter(width));
    }

    private static void Fill(Row row, string text)
    {
        row.Borders.Bottom.Width = 0.5;
        for (var column = 0; column < row.Table.Columns.Count; column++)
            row[column].AddParagraph($"{text}{column}");
    }

    private static void ReadEveryPosition(Table table)
    {
        foreach (Row row in table.Rows)
        {
            _ = row.Index;
            foreach (Cell cell in row.Cells)
                _ = cell.Column.Index;
        }
    }

    [Test]
    public void ARowInsertedAtTheTop()
    {
        var inOrder = ContentOf(table =>
        {
            AddColumns(table, 2, 3);
            Fill(table.AddRow(), "new");
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
            table[1, 0].MergeDown = 1;
            table[1, 0].Borders.Bottom.Width = 2;
        });

        var edited = ContentOf(table =>
        {
            AddColumns(table, 2, 3);
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
            table[0, 0].MergeDown = 1;
            table[0, 0].Borders.Bottom.Width = 2;
            ReadEveryPosition(table);
            var row = new Row();
            table.Rows.InsertObject(0, row);
            Fill(row, "new");
        });

        edited.Should().Be(inOrder);
    }

    [Test]
    public void ARowRemovedFromTheTop()
    {
        var inOrder = ContentOf(table =>
        {
            AddColumns(table, 2, 3);
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
        });

        var edited = ContentOf(table =>
        {
            AddColumns(table, 2, 3);
            Fill(table.AddRow(), "gone");
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
            ReadEveryPosition(table);
            table.Rows.RemoveObjectAt(0);
        });

        edited.Should().Be(inOrder);
    }

    [Test]
    public void AColumnInsertedAtTheLeft()
    {
        var inOrder = ContentOf(table =>
        {
            AddColumns(table, 4, 2, 3);
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
        });

        var edited = ContentOf(table =>
        {
            AddColumns(table, 2, 3);
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
            ReadEveryPosition(table);
            table.Columns.InsertObject(0, new Column { Width = Unit.FromCentimeter(4) });
            table[0, 2].AddParagraph("a2");
            table[1, 2].AddParagraph("b2");
        });

        edited.Should().Be(inOrder);
    }

    [Test]
    public void AColumnAndItsCellsRemovedFromTheLeft()
    {
        var inOrder = ContentOf(table =>
        {
            AddColumns(table, 2, 3);
            Fill(table.AddRow(), "a");
            Fill(table.AddRow(), "b");
        });

        var edited = ContentOf(table =>
        {
            AddColumns(table, 4, 2, 3);
            for (var index = 0; index < 2; index++)
            {
                var row = table.AddRow();
                row.Borders.Bottom.Width = 0.5;
                row[1].AddParagraph(index == 0 ? "a0" : "b0");
                row[2].AddParagraph(index == 0 ? "a1" : "b1");
            }
            ReadEveryPosition(table);
            foreach (Row row in table.Rows)
                row.Cells.RemoveObjectAt(0);
            table.Columns.RemoveObjectAt(0);
        });

        edited.Should().Be(inOrder);
    }
}
