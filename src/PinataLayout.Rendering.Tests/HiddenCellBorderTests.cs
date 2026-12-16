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
///   A border made invisible weighs nothing when two cells settle which of their facing borders
///   is drawn, so a visible border on the other side of the edge is drawn there.
/// </summary>
public class HiddenCellBorderTests
{
    private const string Blue = "0,0,1";
    private static readonly Unit ColumnWidth = Unit.FromCentimeter(3);

    [Test]
    [Arguments(null)]
    [Arguments(2.0)]
    public void AVisibleBorderBesideAHiddenOneIsDrawn(double? hiddenWidth)
    {
        var document = new Document();
        var table = ThreeByThree(document);
        table[1, 1].Borders.Right.Visible = false;
        if (hiddenWidth is { } width)
            table[1, 1].Borders.Right.Width = width;
        table[1, 2].Borders.Left.Width = 1;
        table[1, 2].Borders.Left.Color = Colors.Blue;

        var edge = VerticalEdgeInMiddleRow(StrokedLines.Of(Rendered.FirstPageOf(document)), gridline: 2);

        edge.Should().ContainSingle().Which.Colour.Should().Be(Blue,
            "the hidden border weighs nothing, whether or not it sets a width of its own");
    }

    [Test]
    public void AVisibleBorderBelowAHiddenOneIsDrawn()
    {
        var document = new Document();
        var table = ThreeByThree(document);
        table[0, 1].Borders.Bottom.Visible = false;
        table[1, 1].Borders.Top.Width = 1;
        table[1, 1].Borders.Top.Color = Colors.Blue;

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document));
        var rules = RuleHeights(lines);
        var left = TableLeft(lines);
        var edge = lines.Where(line => line.IsHorizontal
                                       && Math.Abs(line.Y1 - rules[1]) < 1
                                       && Math.Min(line.X1, line.X2) < left + 1.5 * ColumnWidth.Point
                                       && Math.Max(line.X1, line.X2) > left + 1.5 * ColumnWidth.Point);

        edge.Should().ContainSingle().Which.Colour.Should().Be(Blue);
    }

    [Test]
    public void HidingTheBorderOnBothSidesHidesTheEdge()
    {
        var document = new Document();
        var table = ThreeByThree(document);
        table[1, 1].Borders.Right.Visible = false;
        table[1, 2].Borders.Left.Visible = false;

        var edge = VerticalEdgeInMiddleRow(StrokedLines.Of(Rendered.FirstPageOf(document)), gridline: 2);

        edge.Should().BeEmpty();
    }

    [Test]
    public void AVisibleBorderBeyondAFarCellHidingItsBorderIsDrawn()
    {
        var document = new Document();
        var table = ThreeByThree(document);
        table[1, 0].MergeRight = 1;
        table[1, 1].Borders.Right.Visible = false;
        table[1, 2].Borders.Left.Width = 1;
        table[1, 2].Borders.Left.Color = Colors.Blue;

        var edge = VerticalEdgeInMiddleRow(StrokedLines.Of(Rendered.FirstPageOf(document)), gridline: 2);

        edge.Should().ContainSingle().Which.Colour.Should().Be(Blue,
            "the far cell's hidden border weighs nothing against the cell beyond, as between any two cells");
    }

    private static Table ThreeByThree(Document document)
    {
        var table = document.AddSection().AddTable();
        for (var column = 0; column < 3; column++)
            table.AddColumn(ColumnWidth);
        for (var row = 0; row < 3; row++)
            table.AddRow()[0].AddParagraph($"row {row}");
        table.Borders.Width = 1;
        return table;
    }

    private static double TableLeft(IReadOnlyList<StrokedLines.Line> lines) =>
        lines.Where(line => line.IsVertical).Min(line => line.X1);

    /// <summary>The heights of the four rules across the table, from the top down.</summary>
    private static List<double> RuleHeights(IReadOnlyList<StrokedLines.Line> lines) =>
        lines.Where(line => line.IsHorizontal).Select(line => Math.Round(line.Y1)).Distinct().OrderByDescending(y => y).ToList();

    private static List<StrokedLines.Line> VerticalEdgeInMiddleRow(IReadOnlyList<StrokedLines.Line> lines, int gridline)
    {
        var x = TableLeft(lines) + gridline * ColumnWidth.Point;
        var rules = RuleHeights(lines);
        var middle = (rules[1] + rules[2]) / 2;
        return lines.Where(line => line.IsVertical
                                   && Math.Abs(line.X1 - x) < 1
                                   && line.Bottom < middle
                                   && line.Top > middle).ToList();
    }
}
