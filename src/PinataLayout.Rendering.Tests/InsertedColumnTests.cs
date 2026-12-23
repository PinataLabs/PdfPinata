using System;
using System.Collections;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.DocumentObjectModel.Visitors;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Inserting a column moves the cells from there on with their columns, so the table is drawn as one
///   built with an empty column in that place. Clearing or assigning the columns leaves the cells. (#627)
/// </summary>
/// <remarks>
///   Column n is n + 2 centimetres wide and its cells hold the row's letter and n. The column put in is
///   five centimetres wide and its cells are empty.
/// </remarks>
public class InsertedColumnTests
{
    private const int New = 3;

    public enum Way { InsertObject, ListInsert, CellsFirst }

    [Test]
    [MatrixDataSource]
    public void ATableIsDrawnAndWrittenAsOneBuiltWithTheColumn(
        [Matrix(0, 1, 2, 3)] int position, [Matrix] Way way, [Matrix(true, false)] bool indexesRead)
    {
        AssertSame(ColumnsWithANewOneAt(position), table =>
        {
            if (indexesRead)
                ReadEveryIndex(table);
            Insert(table, position, way);
        }, sameCells: position < 3 || way == Way.CellsFirst);
    }

    [Test]
    [Arguments(0, 1, 1, 2, Way.InsertObject)]
    [Arguments(0, 1, 2, 1, Way.InsertObject)]
    [Arguments(0, 2, 1, 3, Way.InsertObject)]
    [Arguments(0, 2, 2, 3, Way.InsertObject)]
    [Arguments(0, 2, 3, 2, Way.InsertObject)]
    [Arguments(1, 1, 0, 1, Way.InsertObject)]
    [Arguments(1, 1, 1, 1, Way.InsertObject)]
    [Arguments(1, 9, 2, 10, Way.InsertObject)]
    [Arguments(1, 9, 3, 9, Way.InsertObject)]
    [Arguments(0, 1, 1, 1, Way.CellsFirst)]
    public void AMergeSpansOneColumnMoreWhereItReachesPastTheNewOne(int cell, int merge, int position, int expected, Way way)
    {
        AssertSame(ColumnsWithANewOneAt(position), table =>
        {
            table[0, cell].MergeRight = merge;
            table[0, cell].MergeDown = 1;
            Insert(table, position, way);
        }, table =>
        {
            var moved = table[0, position <= cell ? cell + 1 : cell];
            moved.MergeRight = expected;
            moved.MergeDown = 1;
        }, sameCells: position < 3);
    }

    [Test]
    public void AMergeGrowsInARowThatHasNoCellAtTheNewColumn()
    {
        var table = Build(new Document(), [0, 1, 2]);
        table[0, 0].MergeRight = 2;
        table.Rows[0].Cells.RemoveObjectAt(2);
        table.Rows[0].Cells.RemoveObjectAt(1);

        table.Columns.InsertObject(1, new Column());

        table.Rows[0].Cells.Count.Should().Be(1);
        table[0, 0].MergeRight.Should().Be(3);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    public void EachCellKnowsItsColumn(int position)
    {
        var table = Build(new Document(), [0, 1, 2]);
        ReadEveryIndex(table);

        table.Columns.InsertObject(position, new Column());

        foreach (Row row in table.Rows)
        {
            row.Cells.Count.Should().Be(4);
            row[position].Elements.Count.Should().Be(0);
            for (var index = 0; index < 4; index++)
            {
                row[index].Column.Should().BeSameAs(table.Columns[index]);
                row[index].Column.Index.Should().Be(index);
            }
        }
    }

    [Test]
    public void AColumnIsInsertedWhereThereAreNoRowsOrNoTable()
    {
        var table = new Table();
        table.AddColumn();
        var columns = new Columns("1cm", "2cm");

        table.Columns.InsertObject(0, new Column());
        columns.InsertObject(0, new Column());

        table.Columns.Count.Should().Be(2);
        table.Rows.Count.Should().Be(0);
        columns.Count.Should().Be(3);
    }

    [Test]
    public void ColumnsATableNoLongerHasDoNotMoveItsCells()
    {
        var table = Build(new Document(), [0, 1, 2]);
        var replaced = table.Columns;
        table.Columns = new Columns("1cm", "2cm", "3cm", "4cm");

        replaced.InsertObject(0, new Column());
        replaced.RemoveObjectAt(1);

        table.Rows.Cast<Row>().Should().AllSatisfy(row => row.Cells.Count.Should().Be(3));
        table[0, 0].Elements.Count.Should().Be(1);
    }

    [Test]
    [MatrixDataSource]
    public void TheCellsStayWhenTheColumnsAreClearedOrAssigned([Matrix(3, 4)] int count, [Matrix(true, false)] bool assign)
    {
        AssertSame([.. Enumerable.Range(0, count)], table =>
        {
            ReadEveryIndex(table);
            GiveOtherColumns(table, count, assign);
        }, sameCells: count == 3);
    }

    [Test]
    [MatrixDataSource]
    public void ContentPastTheLastColumnIsRefused([Matrix(0, 1, 2)] int count, [Matrix(true, false)] bool assign)
    {
        Document Edited() => Document([0, 1, 2], table =>
        {
            foreach (Cell cell in table.Rows[0].Cells)
                cell.Elements.Clear();
            GiveOtherColumns(table, count, assign);
        });

        foreach (var use in new Action<Document>[]
                 {
                     document => Rendered.Of(document),
                     document => DdlWriter.WriteToString(document)
                 })
        {
            use.Invoking(it => it(Edited())).Should().Throw<InvalidOperationException>()
                .WithMessage($"*row at index 1 has 3 cells*table has {count} columns*");
        }
    }

    [Test]
    [MatrixDataSource]
    public void EmptyCellsPastTheLastColumnAreIgnored([Matrix(1, 2)] int count, [Matrix(true, false)] bool assign)
    {
        AssertSame([.. Enumerable.Range(0, count)], table =>
        {
            foreach (Row row in table.Rows)
            {
                for (var index = count; index < 3; index++)
                {
                    row[index].Elements.Clear();
                    row[index].Shading.Color = Colors.Red;
                }
            }
            GiveOtherColumns(table, count, assign);
        });
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void RowsOfEmptyCellsAreFlattenedAndWrittenWhenNoColumnIsLeft(bool assign)
    {
        var document = Document([0, 1, 2], table =>
        {
            foreach (Row row in table.Rows)
            {
                foreach (Cell cell in row.Cells)
                {
                    cell.Elements.Clear();
                    cell.MergeRight = 1;
                    cell.Borders.Right.Width = 1;
                }
            }
            GiveOtherColumns(table, 0, assign);
        });

        document.Invoking(DdlWriter.WriteToString).Should().NotThrow();
        document.Invoking(new PdfFlattenVisitor().Visit).Should().NotThrow();
    }

    [Test]
    public void AMergeAsLongAsCanBeStaysSo()
    {
        var table = Build(new Document(), [0, 1, 2]);
        table[0, 0].MergeRight = int.MaxValue;

        table.Columns.InsertObject(1, new Column());

        table[0, 0].MergeRight.Should().Be(int.MaxValue);
    }

    private static int[] ColumnsWithANewOneAt(int position) =>
        [.. Enumerable.Range(0, position), New, .. Enumerable.Range(position, 3 - position)];

    private static void GiveOtherColumns(Table table, int count, bool assign)
    {
        var columns = Enumerable.Range(0, count).Select(index => new Column { Width = Unit.FromCentimeter(index + 2) });
        if (assign)
            table.Columns = new Columns();
        else
            table.Columns.Clear();
        foreach (var column in columns)
            table.Columns.Add(column);
    }

    private static void Insert(Table table, int position, Way way)
    {
        var column = new Column { Width = Unit.FromCentimeter(New + 2) };
        switch (way)
        {
            case Way.InsertObject:
                table.Columns.InsertObject(position, column);
                break;
            case Way.ListInsert:
                ((IList)table.Columns).Insert(position, column);
                break;
            case Way.CellsFirst:
                foreach (Row row in table.Rows)
                    row.Cells.InsertObject(position, new Cell());
                table.Columns.InsertObject(position, column);
                break;
        }
    }

    /// <param name="sameCells">
    ///   False where a column was put at the end, which gives a row no cell for it: MDDDL then says one
    ///   empty cell fewer.
    /// </param>
    private static void AssertSame(int[] columns, Action<Table> edit, Action<Table> arrange = null, bool sameCells = true)
    {
        var edited = Document([0, 1, 2], edit);
        var built = Document(columns, arrange ?? (_ => { }));

        var ddl = DdlWriter.WriteToString(edited);
        if (sameCells)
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
            {
                if (columns[index] != New)
                    row[index].AddParagraph($"{letter}{columns[index]}");
            }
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
