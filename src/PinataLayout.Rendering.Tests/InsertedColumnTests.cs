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
///   Inserting a column gives every row an empty cell for it and widens the merges that reach across
///   it, so the table is drawn as one built with an empty column there. (#627)
/// </summary>
/// <remarks>Column n is n + 2 centimetres wide and its cells hold the row's letter and n.</remarks>
public class InsertedColumnTests
{
    public enum Way { InsertObject, ListInsert, CellsFirst }

    [Test]
    [MatrixDataSource]
    public void ATableIsDrawnAndWrittenAsOneBuiltWithAnEmptyColumnThere(
        [Matrix(0, 1, 2)] int column, [Matrix] Way way, [Matrix(true, false)] bool indexesRead)
    {
        AssertSame(column, table =>
        {
            if (indexesRead)
                ReadEveryIndex(table);
            Insert(table, column, way);
        });
    }

    [Test]
    [Arguments(0, 1, 1, 2)]
    [Arguments(0, 1, 2, 1)]
    [Arguments(0, 2, 2, 3)]
    [Arguments(1, 1, 1, 1)]
    [Arguments(1, 1, 0, 1)]
    [Arguments(0, 0, 1, 0)]
    public void AMergeSpansOneColumnMoreWhereItReachesAcrossTheNewOne(int cell, int merge, int inserted, int expected)
    {
        AssertSame(inserted, table =>
        {
            table[0, cell].MergeRight = merge;
            Insert(table, inserted, Way.InsertObject);
        }, table => table[0, inserted <= cell ? cell + 1 : cell].MergeRight = expected);
    }

    [Test]
    public void ACallerWhoInsertsTheCellsFirstKeepsTheMergesTheySet()
    {
        var table = Build(new Document(), 2, empty: -1);
        table[0, 0].MergeRight = 1;

        Insert(table, 1, Way.CellsFirst);

        table[0, 0].MergeRight.Should().Be(1);
        table.Rows.Cast<Row>().Should().AllSatisfy(row => row.Cells.Count.Should().Be(3));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void EachCellKnowsItsColumn(bool indexesRead)
    {
        var table = Build(new Document(), 3, empty: -1);
        if (indexesRead)
            ReadEveryIndex(table);

        table.Columns.InsertObject(1, new Column());

        foreach (Row row in table.Rows)
        {
            row.Cells.Count.Should().Be(4);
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
        var columns = new Columns("1cm");

        table.Columns.InsertObject(0, new Column());
        columns.InsertObject(0, new Column());

        table.Columns.Count.Should().Be(2);
        columns.Count.Should().Be(2);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AColumnPutAtTheEndChangesNoCell(bool inserted)
    {
        var table = Build(new Document(), 2, empty: -1);
        table[0, 1].MergeRight = 1;
        var cells = table.Rows.Cast<Row>().SelectMany(row => row.Cells.Cast<Cell>()).ToList();

        if (inserted)
            table.Columns.InsertObject(2, new Column());
        else
            table.Columns.Add(new Column());

        table.Rows.Cast<Row>().SelectMany(row => row.Cells.Cast<Cell>()).Should().Equal(cells);
        table[0, 1].MergeRight.Should().Be(1);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ColumnsPutBackOrAssignedTakeTheCellsThatWereThere(bool assigned)
    {
        var expected = new Document();
        Build(expected, 3, empty: -1);
        var document = new Document();
        var table = Build(document, 3, empty: -1);

        if (assigned)
        {
            table.Columns = new Columns(Width(0), Width(1), Width(2));
        }
        else
        {
            table.Columns.Clear();
            foreach (var index in new[] { 2, 1, 0 })
                table.Columns.InsertObject(0, new Column { Width = Width(index) });
        }

        ContentOf(document).Should().Be(ContentOf(expected));
    }

    [Test]
    [MatrixDataSource]
    public void ContentPastTheLastColumnIsRefusedByName([Matrix(true, false)] bool written, [Matrix(0, 2)] int columns)
    {
        var document = new Document();
        Build(document, 3, empty: -1).Columns = new Columns([.. Enumerable.Range(0, columns).Select(Width)]);

        Action act = written ? () => DdlWriter.WriteToString(document) : () => ContentOf(document);

        act.Should().Throw<InvalidOperationException>().WithMessage($"Row 0 *3 cells*{columns} columns*");
    }

    [Test]
    public void AnEmptyCellPastTheLastColumnIsPassedOver()
    {
        var expected = new Document();
        Build(expected, 2, empty: -1);
        var document = new Document();
        Build(document, 3, empty: 2).Columns = new Columns(Width(0), Width(1));

        var ddl = DdlWriter.WriteToString(document);
        var content = ContentOf(expected);
        ContentOf(document).Should().Be(content);
        ContentOf(DdlReader.DocumentFromString(ddl)).Should().Be(content);
    }

    [Test]
    public void AMergeAsLongAsCanBeStaysSo()
    {
        var table = Build(new Document(), 3, -1);
        table[0, 0].MergeRight = int.MaxValue;

        table.Columns.InsertObject(1, new Column());

        table[0, 0].MergeRight.Should().Be(int.MaxValue);
    }

    [Test]
    public void ColumnsATableNoLongerHasDoNotMoveItsCells()
    {
        var table = Build(new Document(), 3, -1);
        var replaced = table.Columns;
        table.Columns = new Columns("1cm", "2cm", "3cm", "4cm");

        replaced.InsertObject(0, new Column());
        replaced.RemoveObjectAt(1);

        table.Rows.Cast<Row>().Should().AllSatisfy(row => row.Cells.Count.Should().Be(3));
        table[0, 0].Elements.Count.Should().Be(1);
    }

    private static void Insert(Table table, int index, Way way)
    {
        var column = new Column { Width = Width(index) };
        if (way == Way.CellsFirst)
        {
            foreach (Row row in table.Rows)
                row.Cells.InsertObject(index, new Cell());
        }

        if (way == Way.ListInsert)
            ((IList)table.Columns).Insert(index, column);
        else
            table.Columns.InsertObject(index, column);
    }

    private static void AssertSame(int inserted, Action<Table> edit, Action<Table> arrange = null)
    {
        var edited = new Document();
        var table = Build(edited, 4, empty: inserted, leftOut: true);
        edit(table);
        var built = new Document();
        var whole = Build(built, 4, empty: inserted);
        arrange?.Invoke(whole);

        var ddl = DdlWriter.WriteToString(edited);
        ddl.Should().Be(DdlWriter.WriteToString(built));
        var expected = ContentOf(built);
        ContentOf(edited).Should().Be(expected);
        ContentOf(DdlReader.DocumentFromString(ddl)).Should().Be(expected);
    }

    private static Unit Width(int column) => Unit.FromCentimeter(column + 2);

    /// <param name="document">The document to put the table in.</param>
    /// <param name="columns">How many columns there are.</param>
    /// <param name="empty">The column whose cells hold nothing, or -1.</param>
    /// <param name="leftOut">Whether that column is left out instead.</param>
    private static Table Build(Document document, int columns, int empty, bool leftOut = false)
    {
        var table = document.AddSection().AddTable();
        table.Borders.Width = 0.5;
        var present = Enumerable.Range(0, columns).Where(column => !leftOut || column != empty).ToList();
        foreach (var column in present)
            table.AddColumn(Width(column));
        foreach (var letter in "ab")
        {
            var row = table.AddRow();
            for (var index = 0; index < present.Count; index++)
            {
                if (present[index] != empty)
                    row[index].AddParagraph($"{letter}{present[index]}");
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
