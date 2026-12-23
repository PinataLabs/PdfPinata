using System;
using System.Collections;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Removing a column removes its cell from every row and shortens the merges that covered it, so the
///   table is drawn as one built without the column. (#593)
/// </summary>
/// <remarks>Column n is n + 2 centimetres wide and its cells hold the row's letter and n.</remarks>
public class RemovedColumnTests
{
    public enum Way { RemoveObjectAt, ListRemoveAt, ListRemove, CellsFirst }

    [Test]
    [MatrixDataSource]
    public void ATableIsDrawnAndWrittenAsOneBuiltWithoutTheColumn(
        [Matrix(0, 1, 3)] int column, [Matrix] Way way, [Matrix(true, false)] bool indexesRead)
    {
        AssertSame([.. Enumerable.Range(0, 4).Where(index => index != column)], table =>
        {
            if (indexesRead)
                ReadEveryIndex(table);
            Remove(table, column, way);
        });
    }

    [Test]
    public void TwoColumnsCanBeRemovedOneAfterTheOther()
    {
        AssertSame([1, 3], table =>
        {
            ReadEveryIndex(table);
            Remove(table, 2, Way.RemoveObjectAt);
            Remove(table, 0, Way.RemoveObjectAt);
        });
    }

    [Test]
    [Arguments(0, 2, 1, 1, Way.RemoveObjectAt)]
    [Arguments(0, 2, 2, 1, Way.RemoveObjectAt)]
    [Arguments(0, 2, 3, 2, Way.RemoveObjectAt)]
    [Arguments(0, 1, 1, 0, Way.RemoveObjectAt)]
    [Arguments(1, 1, 0, 1, Way.RemoveObjectAt)]
    [Arguments(1, 9, 2, 8, Way.RemoveObjectAt)]
    [Arguments(0, 2, 1, 1, Way.CellsFirst)]
    [Arguments(1, 1, 0, 1, Way.CellsFirst)]
    [Arguments(0, 2, 3, 2, Way.CellsFirst)]
    public void AMergeSpansOneColumnFewerWhereItCoveredTheOneRemoved(int cell, int merge, int removed, int expected, Way way)
    {
        AssertSame([.. Enumerable.Range(0, 4).Where(index => index != removed)], table =>
        {
            table[0, cell].MergeRight = merge;
            Remove(table, removed, way);
        }, table =>
        {
            if (expected > 0)
                table[0, removed < cell ? cell - 1 : cell].MergeRight = expected;
        }, compareDdl: expected > 0);
    }

    [Test]
    [Arguments(Way.RemoveObjectAt)]
    [Arguments(Way.CellsFirst)]
    public void TheCellsAMergedCellCoveredAreDrawnAgainWhenItsOwnColumnGoes(Way way)
    {
        AssertSame([1, 2, 3], table =>
        {
            table[0, 0].MergeRight = 2;
            table[0, 0].MergeDown = 1;
            Remove(table, 0, way);
        });
    }

    [Test]
    public void EachRemainingCellKnowsItsColumn()
    {
        var table = Build(new Document(), [0, 1, 2, 3]);
        ReadEveryIndex(table);

        table.Columns.RemoveObjectAt(1);

        foreach (Row row in table.Rows)
        {
            row.Cells.Count.Should().Be(3);
            for (var index = 0; index < 3; index++)
            {
                row[index].Column.Should().BeSameAs(table.Columns[index]);
                row[index].Column.Index.Should().Be(index);
            }
        }
    }

    [Test]
    public void AColumnIsRemovedWhereThereAreNoRowsOrNoTable()
    {
        var table = new Table();
        table.AddColumn();
        table.AddColumn();
        var columns = new Columns("1cm", "2cm");

        table.Columns.RemoveObjectAt(0);
        columns.RemoveObjectAt(0);

        table.Columns.Count.Should().Be(1);
        columns.Count.Should().Be(1);
    }

    [Test]
    public void RemovingTheLastColumnLeftLeavesTheRowsNoCells()
    {
        var table = Build(new Document(), [0]);

        table.Columns.RemoveObjectAt(0);

        table.Rows.Cast<Row>().Should().AllSatisfy(row => row.Cells.Count.Should().Be(0));
    }

    private static void Remove(Table table, int column, Way way)
    {
        switch (way)
        {
            case Way.RemoveObjectAt:
                table.Columns.RemoveObjectAt(column);
                break;
            case Way.ListRemoveAt:
                ((IList)table.Columns).RemoveAt(column);
                break;
            case Way.ListRemove:
                ((IList)table.Columns).Remove(table.Columns[column]);
                break;
            case Way.CellsFirst:
                foreach (Row row in table.Rows)
                    row.Cells.RemoveObjectAt(column);
                table.Columns.RemoveObjectAt(column);
                break;
        }
    }

    private static void AssertSame(int[] columns, Action<Table> edit, Action<Table> arrange = null, bool compareDdl = true)
    {
        var edited = Document([0, 1, 2, 3], edit);
        var built = Document(columns, arrange ?? (_ => { }));

        var ddl = DdlWriter.WriteToString(edited);
        if (compareDdl)
            ddl.Should().Be(DdlWriter.WriteToString(built));
        var expected = ContentOf(built);
        ContentOf(DdlReader.DocumentFromString(ddl)).Should().Be(expected);
        ContentOf(edited).Should().Be(expected);
    }

    private static Document Document(int[] columns, Action<Table> arrange)
    {
        var document = new Document();
        arrange(Build(document, columns));
        return document;
    }

    private static Table Build(Document document, int[] columns)
    {
        var table = document.AddSection().AddTable();
        table.Borders.Width = 0.5;
        foreach (var column in columns)
            table.AddColumn(Unit.FromCentimeter(column + 2));
        foreach (var letter in "ab")
        {
            var row = table.AddRow();
            for (var index = 0; index < columns.Length; index++)
                row[index].AddParagraph($"{letter}{columns[index]}");
        }
        return table;
    }

    private static void ReadEveryIndex(Table table)
    {
        foreach (Row row in table.Rows)
        {
            foreach (Cell cell in row.Cells)
                _ = cell.Column.Index;
        }
    }

    private static string ContentOf(Document document) =>
        Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(document)));
}
