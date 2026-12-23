using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A side that a table, a column, a row or a style clears stays cleared in what inherits it, until
///   that sets something on the side or on all of them. (#626)
/// </summary>
public class ClearedSideTests
{
    private const string Red = "1,0,0";

    /// <summary>What says something of borders, but not of the cleared side.</summary>
    public enum Elsewhere
    {
        Nothing, CellSide, RowSide, ColumnSide, CellEdge, CellReadsTheSide, CellDistance
    }

    private static void Apply(Elsewhere setting, Table table, Cell cell, BorderType cleared)
    {
        var other = Opposite(cleared);
        switch (setting)
        {
            case Elsewhere.CellSide: SideOf(cell.Borders, other).Width = 2; break;
            case Elsewhere.RowSide: SideOf(cell.Row.Borders, other).Width = 2; break;
            case Elsewhere.ColumnSide: SideOf(cell.Column.Borders, other).Width = 2; break;
            case Elsewhere.CellEdge:
                table.SetEdge(cell.Column.Index, cell.Row.Index, 1, 1, Enum.Parse<Edge>(other.ToString()), BorderStyle.Single, 2);
                break;
            case Elsewhere.CellReadsTheSide:
                SideOf(cell.Borders, other).Width = 2;
                _ = SideOf(cell.Borders, cleared);
                break;
            case Elsewhere.CellDistance: cell.Borders.Distance = 3; break;
        }
    }

    [Test]
    [MatrixDataSource]
    public void ASideThatIsClearedIsNotDrawnInACellBecauseSomethingElseIsSet(
        [Matrix] Elsewhere setting,
        [Matrix("table", "row", "column")] string clearing,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        var width = EdgeOf(side, (table, cell) =>
        {
            SideOf(BordersOf(table, cell, clearing), side).Clear();
            Apply(setting, table, cell, side);
        }).Width;

        width.Should().Be(0);
    }

    [Test]
    [MatrixDataSource]
    public void TheOtherSidesAreDrawnAsBefore(
        [Matrix] Elsewhere setting,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        foreach (var other in Enum.GetValues<BorderType>().Where(type => type is >= BorderType.Top and <= BorderType.Right && type != side))
        {
            LineOn(other, true).Should().Be(LineOn(other, false), other.ToString());
        }

        (double, string) LineOn(BorderType looked, bool clears) => EdgeOf(looked, (table, cell) =>
        {
            if (clears)
                SideOf(table.Borders, side).Clear();
            Apply(setting, table, cell, side);
        });
    }

    [Test]
    [MatrixDataSource]
    public void ACellThatSetsTheSideOrEverySideDrawsIt(
        [Matrix("table", "row", "column")] string clearing,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        Drawn(cell => cell.Borders.Width = 3).Should().Be((3, "0,0,0"));
        Drawn(cell => cell.Borders.Color = Colors.Red).Should().Be((1, Red));
        Drawn(cell => cell.Borders.Visible = true).Should().Be((1, "0,0,0"));
        Drawn(cell => cell.Borders.Style = BorderStyle.Single).Should().Be((1, "0,0,0"));
        Drawn(cell => SideOf(cell.Borders, side).Color = Colors.Red).Should().Be((1, Red));

        (double, string) Drawn(Action<Cell> set) => EdgeOf(side, (table, cell) =>
        {
            SideOf(BordersOf(table, cell, clearing), side).Clear();
            set(cell);
        });
    }

    [Test]
    [MatrixDataSource]
    public void ARowOrColumnThatSetsEverySideDrawsTheOneTheTableClears(
        [Matrix("row", "column")] string setting, [Matrix(true, false)] bool cellSetsAnother,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        EdgeOf(side, (table, cell) =>
        {
            SideOf(table.Borders, side).Clear();
            BordersOf(table, cell, setting).Width = 3;
            if (cellSetsAnother)
                SideOf(cell.Borders, Opposite(side)).Width = 2;
        }).Width.Should().Be(3);
    }

    [Test]
    [MatrixDataSource]
    public void ARowOrColumnThatClearsASideTheTableSetsKeepsItFromItsCells(
        [Matrix("row", "column")] string clearing, [Matrix(true, false)] bool cellSetsAnother,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        EdgeOf(side, (table, cell) =>
        {
            SideOf(table.Borders, side).Width = 2;
            SideOf(BordersOf(table, cell, clearing), side).Clear();
            if (cellSetsAnother)
                SideOf(cell.Borders, Opposite(side)).Width = 2;
        }).Width.Should().Be(0);
    }

    [Test]
    [MatrixDataSource]
    public void ASideClearedOnTheCellTakesWhatIsSetForThatSide(
        [Matrix("table", "row", "column")] string setting,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        EdgeOf(side, (table, cell) =>
        {
            SideOf(BordersOf(table, cell, setting), side).Width = 2;
            SideOf(cell.Borders, side).Clear();
        }).Width.Should().Be(2);
    }

    [Test]
    [MatrixDataSource]
    public void ASideAStyleClearsStaysClearedInAParagraphThatSetsAnother(
        [Matrix("another side", "every side", "that side")] string setting,
        [Matrix(BorderType.Left, BorderType.Right, BorderType.Top, BorderType.Bottom)] BorderType side)
    {
        var document = new Document();
        var borders = document.Styles.AddStyle("Boxed", "Normal").ParagraphFormat.Borders;
        borders.Width = 1;
        SideOf(borders, side).Clear();
        var paragraph = document.AddSection().AddParagraph("x");
        paragraph.Style = "Boxed";
        switch (setting)
        {
            case "another side": SideOf(paragraph.Format.Borders, Opposite(side)).Width = 2; break;
            case "every side": paragraph.Format.Borders.Color = Colors.Red; break;
            case "that side": SideOf(paragraph.Format.Borders, side).Width = 2; break;
        }

        StrokedLines.Of(Rendered.FirstPageOf(document)).Should().HaveCount(setting == "another side" ? 3 : 4);
    }

    [Test]
    [MatrixDataSource]
    public void ASideARowOrColumnClearsForItsParagraphsStaysCleared(
        [Matrix(true, false)] bool byRow, [Matrix(true, false)] bool cellSetsAnother)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        table.AddColumn();
        var cell = table.AddRow()[0];
        table.Format.Borders.Right.Width = 2;
        (byRow ? cell.Row.Format : cell.Column.Format).Borders.Right.Clear();
        if (cellSetsAnother)
            cell.Format.Borders.Left.Width = 1;
        cell.AddParagraph("text");

        StrokedLines.Of(Rendered.FirstPageOf(document)).Should().NotContain(line => line.Width == 2);
    }

    private static Borders BordersOf(Table table, Cell cell, string where) => where switch
    {
        "row" => cell.Row.Borders,
        "column" => cell.Column.Borders,
        _ => table.Borders
    };

    private static Border SideOf(Borders borders, BorderType side) => side switch
    {
        BorderType.Left => borders.Left,
        BorderType.Right => borders.Right,
        BorderType.Top => borders.Top,
        _ => borders.Bottom
    };

    private static BorderType Opposite(BorderType side) => side switch
    {
        BorderType.Left => BorderType.Right,
        BorderType.Right => BorderType.Left,
        BorderType.Top => BorderType.Bottom,
        _ => BorderType.Top
    };

    /// <summary>
    ///   The line on one side of a corner cell that has that side on the table's edge, in a table of
    ///   three rows and columns whose borders are 1 pt wide. No line has no width.
    /// </summary>
    private static (double Width, string Colour) EdgeOf(BorderType side, Action<Table, Cell> arrange)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        table.Borders.Width = 1;
        for (var i = 0; i < 3; i++)
            table.AddColumn("3cm");
        for (var i = 0; i < 3; i++)
            table.AddRow().Height = "1cm";
        var last = side is BorderType.Right or BorderType.Bottom;
        arrange(table, last ? table[2, 2] : table[0, 0]);

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document)).Where(line => side is BorderType.Left or BorderType.Right
            ? line.IsVertical && Math.Abs(line.X1 - Unit.FromCentimeter(last ? 11.5 : 2.5).Point) < 12
            : line.IsHorizontal && Math.Abs(Unit.FromCentimeter(27.2).Point - line.Y1 - Unit.FromCentimeter(last ? 3 : 0).Point) < 14).ToList();
        var across = Unit.FromCentimeter(last ? 10 : 4).Point;
        var down = Unit.FromCentimeter(last ? 24.7 : 26.7).Point;
        var line = lines.SingleOrDefault(line => line.IsVertical
            ? Math.Min(line.Y1, line.Y2) < down && Math.Max(line.Y1, line.Y2) > down
            : Math.Min(line.X1, line.X2) < across && Math.Max(line.X1, line.X2) > across);
        return line.Colour == null ? (0, "") : (Math.Round(line.Width, 2), line.Colour);
    }
}
