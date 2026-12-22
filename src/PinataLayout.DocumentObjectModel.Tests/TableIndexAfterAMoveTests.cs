using System.Collections;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.Tables;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   A row, a column and a cell each remember where they stand in their table. Whatever moves one
///   of them has to make it forget.
/// </summary>
public class TableIndexAfterAMoveTests
{
    /// <summary>A three by three table in which every position has been read once.</summary>
    private static Table AReadTable()
    {
        var table = new Table();
        for (var column = 0; column < 3; column++)
            table.AddColumn(Unit.FromCentimeter(column + 1));
        for (var row = 0; row < 3; row++)
            table.AddRow();
        ShouldAnswerWhereEverythingStands(table);
        return table;
    }

    private static void ShouldAnswerWhereEverythingStands(Table table)
    {
        table.Rows.Cast<Row>().Select(row => row.Index).Should().Equal(Enumerable.Range(0, table.Rows.Count));
        table.Columns.Cast<Column>().Select(column => column.Index).Should().Equal(Enumerable.Range(0, table.Columns.Count));
        for (var row = 0; row < table.Rows.Count; row++)
        {
            for (var column = 0; column < table.Columns.Count; column++)
            {
                table[row, column].Column.Should().BeSameAs(table.Columns[column], $"cell {row},{column} is in that column");
                table[row, column].Row.Should().BeSameAs(table.Rows[row]);
            }
        }
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(3)]
    public void InsertingARowMovesTheOnesAfterIt(int index)
    {
        var table = AReadTable();

        table.Rows.InsertObject(index, new Row());

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void InsertingACopyOfARowPlacesTheCopyWhereItWasInserted()
    {
        var table = AReadTable();

        table.Rows.InsertObject(0, table.Rows[2].Clone());

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void ReplacingARowPlacesTheNewOneWhereTheOldOneStood()
    {
        var table = AReadTable();

        ((IList)table.Rows)[2] = table.Rows[0].Clone();

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public void RemovingARowMovesTheOnesAfterIt(int index)
    {
        var table = AReadTable();

        table.Rows.RemoveObjectAt(index);

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void RowsAddedAfterAClearAreCountedFromTheFirst()
    {
        var table = AReadTable();

        table.Rows.Clear();
        table.AddRow();
        table.AddRow();

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(3)]
    public void InsertingAColumnMovesTheOnesAfterItAndTheCellsAnswerTheColumnTheyAreIn(int index)
    {
        var table = AReadTable();

        table.Columns.InsertObject(index, new Column());

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public void RemovingAColumnMovesTheOnesAfterItAndTheCellsAnswerTheColumnTheyAreIn(int index)
    {
        var table = AReadTable();

        table.Columns.RemoveObjectAt(index);

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void ReplacingAColumnPutsItsCellsInTheNewOne()
    {
        var table = AReadTable();

        ((IList)table.Columns)[1] = new Column();

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void ColumnsAddedAfterAClearTakeTheCellsThatWereThere()
    {
        var table = AReadTable();

        table.Columns.Clear();
        table.Columns.Add(new Column());
        table.Columns.Add(new Column());

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void GivingATableOtherColumnsPutsItsCellsInThem()
    {
        var table = AReadTable();

        table.Columns = new Columns(Unit.FromCentimeter(4), Unit.FromCentimeter(5), Unit.FromCentimeter(6));

        ShouldAnswerWhereEverythingStands(table);
    }

    [Test]
    public void AMergedCellReachesFromWhereItStandsAfterRowsAndColumnsAreInserted()
    {
        var table = AReadTable();
        table[0, 0].MergeDown = 1;
        table[0, 1].MergeRight = 1;
        table.Rows.InsertObject(0, new Row());
        table.Columns.InsertObject(0, new Column());

        table[1, 0].MergedBottomRowIndex.Should().Be(2);
        table[1, 1].MergedRightColumnIndex.Should().Be(2);
    }

    [Test]
    public void AColumnAnswersItsOwnCellsWhetherOrNotItsIndexWasRead()
    {
        var table = new Table();
        table.AddColumn();
        table.AddColumn();
        table.AddRow();

        table.Columns[1][0].Should().BeSameAs(table[0, 1]);
    }

    [Test]
    public void AColumnThatMovedAnswersTheCellsWhereItStandsNow()
    {
        var table = AReadTable();

        table.Columns.InsertObject(0, new Column());

        table.Columns[2][0].Should().BeSameAs(table[0, 2]);
    }
}
