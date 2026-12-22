using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A cell merged right is drawn to the far side of the last cell it covers, and its own right
///   border is drawn there when that cell sets none.
/// </summary>
/// <remarks>
///   With a cell beyond the span, that cell's left edge takes the heavier border and draws it, so
///   the edge was only ever lost where the span reaches the side of the table.
/// </remarks>
public class MergedCellBorderTests
{
    private static readonly Unit ColumnWidth = Unit.FromCentimeter(3);

    [Test]
    [Arguments(2)]
    [Arguments(4)]
    public void TheRightEdgeOfACellMergedRightIsStrokedOnceWithItsOwnBorder(int columns)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        for (var column = 0; column < columns; column++)
            table.AddColumn(ColumnWidth);
        var row = table.AddRow();
        row[0].MergeRight = 1;
        row[0].Borders.Left.Width = 1;
        row[0].Borders.Right.Width = 2.25;
        row[0].AddParagraph("merged");

        var vertical = StrokedLines.Of(Rendered.FirstPageOf(document)).Where(line => line.IsVertical).ToList();

        var left = vertical.Should().ContainSingle(line => line.Width == 1).Subject;
        var right = vertical.Should().ContainSingle(line => line.Width == 2.25,
            "the merged cell's own right border is the right edge of the span").Subject;
        right.X1.Should().BeApproximately(left.X1 + 2 * ColumnWidth.Point, 2.25,
            "it is drawn two columns across, not between the cells merged together");
    }

    [Test]
    public void TheMergedCellsOwnRightWidthBeatsOneTheTableSetsForEveryCell()
    {
        var document = new Document();
        var table = MergedAcrossTwoColumns(document);
        table.Borders.Right.Width = 0.5;
        table[0, 0].Borders.Right.Width = 2;

        var right = RightEdgeOf(document);

        right.Width.Should().Be(2);
    }

    [Test]
    public void AFarCellSettingOnlyTheColourKeepsTheMergedCellsWidth()
    {
        var document = new Document();
        var table = MergedAcrossTwoColumns(document);
        table[0, 0].Borders.Right.Width = 2;
        table[0, 1].Borders.Right.Color = Colors.Red;

        var right = RightEdgeOf(document);

        right.Width.Should().Be(2, "the far cell set only the colour");
        right.Colour.Should().Be("1,0,0");
    }

    [Test]
    public void TheCellBeyondTheFarEdgeDrawsTheEdgeTheFarCellResolves()
    {
        var document = new Document();
        var table = ThreeByThree(document, mergeDown: 0);
        table[0, 0].Borders.Right.Width = 2;
        table[0, 1].Borders.Right.Color = Colors.Red;

        var edge = FarRightEdgeOf(StrokedLines.Of(Rendered.FirstPageOf(document)));

        edge.Should().NotBeEmpty().And.OnlyContain(line => line.Width == 2 && line.Colour == "1,0,0",
            "the far cell set only the colour, and the cell beyond the edge must not stroke the merged cell's own black over it");
    }

    [Test]
    public void AFarCellHidingItsBorderHidesTheEdgeWithACellBeyondIt()
    {
        var document = new Document();
        var table = ThreeByThree(document, mergeDown: 0);
        table[0, 0].Borders.Right.Width = 2;
        table[0, 1].Borders.Right.Visible = false;

        FarRightEdgeOf(StrokedLines.Of(Rendered.FirstPageOf(document))).Should().BeEmpty("the far cell hides the edge, and the cell beyond it sets no border of its own");
    }

    [Test]
    public void BothFarEdgesOfACellMergedRightAndDownAreDrawnAsTheFarCellsResolveThem()
    {
        var document = new Document();
        var table = ThreeByThree(document, mergeDown: 1);
        table[0, 0].Borders.Right.Width = 2;
        table[0, 0].Borders.Bottom.Width = 2;
        table[0, 1].Borders.Right.Color = Colors.Red;
        table[1, 0].Borders.Bottom.Color = Colors.Red;

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document));
        var right = FarRightEdgeOf(lines);
        var foot = lines.Where(line => line.IsHorizontal && line.Width != 1).ToList();

        right.Should().NotBeEmpty().And.OnlyContain(line => line.Width == 2 && line.Colour == "1,0,0");
        foot.Should().NotBeEmpty().And.OnlyContain(line => line.Width == 2 && line.Colour == "1,0,0");
        right.Sum(line => line.Top - line.Bottom).Should().BeApproximately(right.Max(line => line.Top) - right.Min(line => line.Bottom), 0.01,
            "the right edge is stroked once along its length");
        foot.Sum(line => Math.Abs(line.X2 - line.X1)).Should().BeApproximately(
            foot.Max(line => Math.Max(line.X1, line.X2)) - foot.Min(line => Math.Min(line.X1, line.X2)), 0.01,
            "the foot is stroked once along its length");
    }

    [Test]
    public void TheCellsBelowASpanDrawItsFootInTheColourTheMergedCellGivesIt()
    {
        var document = new Document();
        var table = ThreeByThree(document, mergeDown: 1);
        table[0, 0].Borders.Color = Colors.Lime;
        table[1, 0].Borders.Bottom.Width = 2;

        var foot = StrokedLines.Of(Rendered.FirstPageOf(document)).Where(line => line.IsHorizontal && line.Width == 2).ToList();

        foot.Should().NotBeEmpty().And.OnlyContain(line => line.Colour == "0,1,0",
            "the far cell leaves the colour to the merged cell, and the cells below draw the foot as the merged cell does");
    }

    [Test]
    public void AFarCellSettlesTheEdgeWhenTheMergedCellHasNoBordersOfItsOwn()
    {
        var document = new Document();
        var table = MergedWithNoBorders(document);
        table[0, 1].Borders.Right.Width = 2;
        table[0, 2].Borders.Left.Width = 1;
        table[0, 2].Borders.Left.Color = Colors.Red;

        var edge = StrokedLines.Of(Rendered.FirstPageOf(document)).Should().ContainSingle(
            "the far cell's side is the wider, so the cell beyond it draws that one and not its own").Subject;

        edge.Width.Should().Be(2);
        edge.Colour.Should().Be(StrokedLines.Black);
    }

    [Test]
    public void AMergedCellWithNoBordersLeavesAnEdgeItsFarCellSaysNothingOfToTheCellBeyondIt()
    {
        var document = new Document();
        var table = MergedWithNoBorders(document);
        table.AddRow();
        table[0, 1].Borders.Right.Width = 2;
        table[1, 0].Borders.Top.Color = Colors.Red;

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document)).Where(line => line.IsHorizontal);

        lines.Should().ContainSingle().Which.Colour.Should().Be("1,0,0");
    }

    private static Table MergedWithNoBorders(Document document)
    {
        var table = document.AddSection().AddTable();
        for (var column = 0; column < 3; column++)
            table.AddColumn(ColumnWidth);
        table.AddRow()[0].MergeRight = 1;
        return table;
    }

    private static Table ThreeByThree(Document document, int mergeDown)
    {
        var table = document.AddSection().AddTable();
        for (var column = 0; column < 3; column++)
            table.AddColumn(ColumnWidth);
        for (var row = 0; row < 3; row++)
            table.AddRow()[0].AddParagraph($"row {row}");
        table[0, 0].MergeRight = 1;
        table[0, 0].MergeDown = mergeDown;
        table[0, 0].Borders.Left.Width = 1;
        table[0, 0].Borders.Top.Width = 1;
        return table;
    }

    private static List<StrokedLines.Line> FarRightEdgeOf(IReadOnlyList<StrokedLines.Line> lines)
    {
        var vertical = lines.Where(line => line.IsVertical).ToList();
        var left = vertical.Should().ContainSingle(line => line.Width == 1).Subject;
        return vertical.Where(line => Math.Abs(line.X1 - (left.X1 + 2 * ColumnWidth.Point)) < 2.25).ToList();
    }

    private static Table MergedAcrossTwoColumns(Document document)
    {
        var table = document.AddSection().AddTable();
        table.AddColumn(ColumnWidth);
        table.AddColumn(ColumnWidth);
        var row = table.AddRow();
        row[0].MergeRight = 1;
        row[0].Borders.Left.Width = 1;
        row[0].AddParagraph("merged");
        return table;
    }

    private static StrokedLines.Line RightEdgeOf(Document document)
    {
        var vertical = StrokedLines.Of(Rendered.FirstPageOf(document)).Where(line => line.IsVertical).ToList();
        var left = vertical.Should().ContainSingle(line => line.Width == 1).Subject;
        return vertical.Should().ContainSingle(line => line.X1 > left.X1 + ColumnWidth.Point,
            "the span's right edge is stroked once, two columns across").Subject;
    }
}
