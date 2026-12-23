using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A table cell inherits a diagonal as it does a side, whatever else it, its row or its column says
///   of its borders, unless one of them clears or hides the diagonal. (#612)
/// </summary>
public class InheritedDiagonalTests
{
    private const string Red = "1,0,0";

    private static readonly string[] EveryCell = ["0,0", "0,1", "1,0", "1,1"];

    public enum Setting
    {
        CellSideWidth, CellColor, CellOtherDiagonal, CellEdge, RowBottom, ColumnRight, RowAndColumn, Nothing
    }

    private static void Apply(Setting setting, Table table, BorderType diagonal)
    {
        switch (setting)
        {
            case Setting.CellSideWidth: table[0, 0].Borders.Left.Width = 1; break;
            case Setting.CellColor: table[0, 0].Borders.Color = Colors.Blue; break;
            case Setting.CellOtherDiagonal: DiagonalOf(table[0, 0].Borders, Other(diagonal)).Color = Colors.Blue; break;
            case Setting.CellEdge: table.SetEdge(0, 0, 1, 1, Edge.Box, BorderStyle.Single, 1); break;
            case Setting.RowBottom: table.Rows[0].Borders.Bottom.Width = 1; break;
            case Setting.ColumnRight: table.Columns[0].Borders.Right.Width = 1; break;
            case Setting.RowAndColumn:
                table.Rows[0].Borders.Bottom.Width = 1;
                table.Columns[0].Borders.Right.Width = 1;
                break;
        }
    }

    [Test]
    [MatrixDataSource]
    public void ACellKeepsTheDiagonalOfTheTableTheRowOrTheColumn(
        [Matrix] Setting setting,
        [Matrix("table", "row", "column")] string from,
        [Matrix(BorderType.DiagonalUp, BorderType.DiagonalDown)] BorderType diagonal)
    {
        var drawn = DiagonalsOf(table =>
        {
            DiagonalOf(BordersOf(table, from), diagonal).Color = Colors.Red;
            Apply(setting, table, diagonal);
        });

        drawn.Where(line => line.Type == diagonal && line.Colour == Red).Select(line => line.Cell).Should().BeEquivalentTo(
            from switch { "row" => ["0,0", "0,1"], "column" => ["0,0", "1,0"], _ => EveryCell });
    }

    [Test]
    [MatrixDataSource]
    public void ADiagonalThatIsClearedIsNotDrawnFromTheWidthOfTheBorders(
        [Matrix("table", "row", "column")] string cleared, [Matrix(true, false)] bool clearAll)
    {
        DiagonalsOf(table =>
        {
            table.Borders.Width = 1;
            table.Borders.Color = Colors.Red;
            Clear(BordersOf(table, cleared), clearAll);
            table[0, 0].Borders.Left.Width = 2;
        }).Should().BeEmpty();
    }

    // Clear() keeps the values that were set before it.
    [Test]
    [MatrixDataSource]
    public void ADiagonalThatIsClearedAfterItWasSetIsNotDrawnInACellThatSetsABorder(
        [Matrix("table", "row", "column")] string cleared, [Matrix(true, false)] bool clearAll)
    {
        DiagonalsOf(table =>
        {
            var borders = BordersOf(table, cleared);
            borders.DiagonalUp.Width = 1;
            borders.DiagonalDown.Color = Colors.Red;
            Clear(borders, clearAll);
            table[0, 0].Borders.Left.Width = 1;
        }).Select(line => line.Cell).Should().NotContain("0,0");
    }

    [Test]
    [MatrixDataSource]
    public void ADiagonalARowOrAColumnSetsIsDrawnThoughTheTableClearsIt(
        [Matrix("row", "column")] string setting, [Matrix(true, false)] bool clearAll, [Matrix(true, false)] bool cellSetsASide)
    {
        DiagonalsOf(table =>
        {
            Clear(table.Borders, clearAll);
            BordersOf(table, setting).DiagonalUp.Color = Colors.Red;
            if (cellSetsASide)
                table[0, 0].Borders.Left.Width = 1;
        }).Select(line => line.Cell).Should().BeEquivalentTo(setting == "row" ? ["0,0", "0,1"] : new[] { "0,0", "1,0" });
    }

    [Test]
    [Arguments("clear")]
    [Arguments("clear all")]
    [Arguments("hide diagonal")]
    [Arguments("hide all")]
    public void ACellCanRefuseTheDiagonal(string way)
    {
        DiagonalsOf(table =>
        {
            table.Borders.DiagonalUp.Color = Colors.Red;
            var borders = table[0, 0].Borders;
            borders.Left.Width = 1;
            switch (way)
            {
                case "clear": borders.DiagonalUp.Clear(); break;
                case "clear all": borders.ClearAll(); break;
                case "hide diagonal": borders.DiagonalUp.Visible = false; break;
                case "hide all": borders.Visible = false; break;
            }
        }).Select(line => line.Cell).Should().BeEquivalentTo("0,1", "1,0", "1,1");
    }

    [Test]
    [MatrixDataSource]
    public void ARowOrColumnThatClearsTheDiagonalKeepsItFromItsCells(
        [Matrix("row", "column")] string clearing, [Matrix(true, false)] bool clearAll, [Matrix(true, false)] bool cellSetsASide)
    {
        DiagonalsOf(table =>
        {
            table.Borders.DiagonalUp.Color = Colors.Red;
            Clear(BordersOf(table, clearing), clearAll);
            if (cellSetsASide)
                table[0, 0].Borders.Left.Width = 1;
        }).Select(line => line.Cell).Should().BeEquivalentTo(clearing == "row" ? ["1,0", "1,1"] : new[] { "0,1", "1,1" });
    }

    [Test]
    public void ACellThatSetsOnlyTheColourOfItsDiagonalTakesTheInheritedWidth()
    {
        var drawn = DiagonalsOf(table =>
        {
            table.Borders.DiagonalUp.Width = 3;
            table[0, 0].Borders.DiagonalUp.Color = Colors.Red;
        });

        drawn.Should().HaveCount(4).And.OnlyContain(line => Math.Abs(line.Width - 3) < 0.001);
        drawn.Single(line => line.Colour == Red).Cell.Should().Be("0,0");
    }

    [Test]
    [Arguments(false, 0)]
    [Arguments(true, 1)]
    public void ADiagonalTheTableHidesIsDrawnInACellOnlyWhereTheCellShowsIt(bool shows, int drawn)
    {
        // As it is with a side: Visible is one more value the cell leaves unset.
        LinesOf(Arrange(borders => borders.DiagonalUp)).Should().HaveCount(drawn);
        LinesOf(Arrange(borders => borders.Left)).Should().HaveCount(drawn);

        Action<Table> Arrange(Func<Borders, Border> side) => table =>
        {
            side(table.Borders).Visible = false;
            side(table[0, 0].Borders).Color = Colors.Red;
            if (shows)
                side(table[0, 0].Borders).Visible = true;
        };
    }

    [Test]
    public void ADiagonalIsDrawnInACellWhoseTableHidesTheOtherBorders()
    {
        DiagonalsOf(table =>
        {
            table.Borders.Visible = false;
            table.Borders.DiagonalUp.Color = Colors.Red;
            table[0, 0].Borders.Left.Width = 1;
        }).Select(line => line.Cell).Should().BeEquivalentTo(EveryCell);
    }

    [Test]
    public void TheWidthOfTheBordersAloneDrawsNoDiagonal()
    {
        DiagonalsOf(table =>
        {
            table.Borders.Width = 1;
            table[0, 0].Borders.Left.Width = 2;
        }).Should().BeEmpty();
    }

    [Test]
    [MatrixDataSource]
    public void TheSidesAreDrawnAsWithoutADiagonal([Matrix] Setting setting)
    {
        SidesOf(true).Should().Equal(SidesOf(false));

        List<string> SidesOf(bool withDiagonal) => LinesOf(table =>
        {
            table.Borders.Width = 0.5;
            if (withDiagonal)
                table.Borders.DiagonalUp.Color = Colors.Red;
            Apply(setting, table, BorderType.DiagonalUp);
        }).Where(line => line.IsVertical || line.IsHorizontal).Select(line => line.ToString()).ToList();
    }

    private static void Clear(Borders borders, bool all)
    {
        if (all)
        {
            borders.ClearAll();
            return;
        }
        borders.DiagonalUp.Clear();
        borders.DiagonalDown.Clear();
    }

    private static Borders BordersOf(Table table, string where) => where switch
    {
        "table" => table.Borders,
        "row" => table.Rows[0].Borders,
        "column" => table.Columns[0].Borders,
        _ => throw new ArgumentOutOfRangeException(nameof(where))
    };

    private static Border DiagonalOf(Borders borders, BorderType diagonal) =>
        diagonal == BorderType.DiagonalUp ? borders.DiagonalUp : borders.DiagonalDown;

    private static BorderType Other(BorderType diagonal) =>
        diagonal == BorderType.DiagonalUp ? BorderType.DiagonalDown : BorderType.DiagonalUp;

    private static IReadOnlyList<StrokedLines.Line> LinesOf(Action<Table> arrange)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        table.AddColumn("3cm");
        table.AddColumn("3cm");
        for (var i = 0; i < 2; i++)
        {
            var row = table.AddRow();
            row.HeightRule = RowHeightRule.Exactly;
            row.Height = "1cm";
        }
        arrange(table);
        return StrokedLines.Of(Rendered.FirstPageOf(document));
    }

    /// <summary>The diagonals drawn, each with the "row,column" of the cell it is in.</summary>
    private static List<(string Cell, BorderType Type, string Colour, double Width)> DiagonalsOf(Action<Table> arrange)
    {
        var lines = LinesOf(arrange).Where(line => !line.IsVertical && !line.IsHorizontal).ToList();
        if (lines.Count == 0)
            return [];

        // The table stands at the page's margins, 2.5 cm from the left and the top of an A4 page.
        var left = Unit.FromCentimeter(2.5).Point;
        var top = Unit.FromCentimeter(29.7 - 2.5).Point;
        return lines.Select(line =>
        {
            var column = (int)(((line.X1 + line.X2) / 2 - left) / Unit.FromCentimeter(3).Point);
            var row = (int)((top - (line.Y1 + line.Y2) / 2) / Unit.FromCentimeter(1).Point);
            var rises = (line.X2 - line.X1) * (line.Y2 - line.Y1) > 0;
            return ($"{row},{column}", rises ? BorderType.DiagonalUp : BorderType.DiagonalDown, line.Colour, line.Width);
        }).ToList();
    }
}
