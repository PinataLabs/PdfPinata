using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   An edge two cells share is stroked once, by the cell drawn second, and an edge only one of
///   them draws on this page is still drawn.
/// </summary>
/// <remarks>
///   Each cell used to stroke all four of its edges, so every edge inside a table was stroked
///   twice, in the same place with the same pen - which a viewer blends twice along each side, and
///   so draws heavier than the edges round the outside. <c>TableSharedBorderRenderingTests</c>
///   measures that on the page; these say which strokes are left, and that leaving one out never
///   leaves a gap. See empira/PDFsharp#408.
/// </remarks>
public class TableSharedEdgeTests
{
    private const int Columns = 3;

    private static readonly Unit Margin = Unit.FromCentimeter(2);

    private static readonly Unit CellSize = Unit.FromCentimeter(3);

    [Test]
    public void EveryEdgeOfARuledGridIsStrokedOnce()
    {
        var page = Rendered.FirstPageOf(Grid(rows: 3));

        var segments = Segments(page);

        // Four rules across, three cells long, and four down, three cells tall.
        segments.Should().OnlyHaveUniqueItems();
        segments.Should().HaveCount(2 * (3 + 1) * Columns);
    }

    [Test]
    public void TheLastRowOnAPageKeepsItsFootWhenTheRowBelowItGoesOnToTheNextPage()
    {
        var document = Rendered.Of(Grid(rows: 80));
        document.PageCount.Should().BeGreaterThan(1);

        foreach (var page in document.Pages)
            ShouldBeFullyRuled(page);
    }

    [Test]
    public void AHeadingRowRepeatedOnTheNextPageSharesItsFootWithTheRowBelowItOnce()
    {
        var document = Rendered.Of(Grid(rows: 80, headingRows: 1));
        document.PageCount.Should().BeGreaterThan(1);

        // The second page starts with the heading row drawn again, and the row under it is not the
        // one under it in the table.
        ShouldBeFullyRuled(document.Pages[1]);
    }

    [Test]
    [Arguments(RoundedCorner.TopLeft)]
    [Arguments(RoundedCorner.TopRight)]
    public void ACellBelowWhoseTopIsRoundedLeavesTheEdgeToTheCellAboveIt(RoundedCorner corner)
    {
        // A rounded corner draws an arc in place of the two straight edges meeting there, so the
        // cell below draws no straight top for the cell above to leave its foot to.
        var document = Grid(rows: 2);
        var table = (Table)document.LastSection.Elements[0];
        table[1, 1].RoundedCorner = corner;

        var page = Rendered.FirstPageOf(document);
        var rules = Segments(page).Where(segment => segment.Horizontal).ToList();
        var between = rules.Select(rule => rule.Y).Distinct().OrderByDescending(y => y).ElementAt(1);

        rules.Where(rule => rule.Y == between).Should().HaveCount(Columns,
            "the cell above the rounded one still draws its foot");

        // And the arc takes the rounded cell's side as well, which the cell beside it keeps.
        Segments(page).Where(segment => !segment.Horizontal).GroupBy(segment => segment.X)
            .Should().AllSatisfy(rule => rule.Should().HaveCount(2, "every column edge is ruled down both rows"));
    }

    [Test]
    public void AnEdgeOnlyPartlySharedIsStrokedOnce()
    {
        // The first cell of the top row spans two columns, so its foot runs under two cells of the
        // row below, and neither of their tops is the same stroke as it.
        var document = Grid(rows: 2);
        var table = (Table)document.LastSection.Elements[0];
        table[0, 0].MergeRight = 1;

        var page = Rendered.FirstPageOf(document);
        var rules = Segments(page).Where(segment => segment.Horizontal).ToList();
        var between = rules.Select(rule => rule.Y).Distinct().OrderByDescending(y => y).ElementAt(1);

        rules.Where(rule => rule.Y == between).Should().HaveCount(Columns);
        ShouldStrokeNoPartTwice(page);
    }

    [Test]
    [Arguments(0, 1, 1)]
    [Arguments(0, 1, 0)]
    [Arguments(0, 0, 1)]
    [Arguments(1, 0, 1)]
    public void NoPartOfAnEdgeIsStrokedTwiceRoundACellMergedRightOrDown(int column, int mergeRight, int mergeDown)
    {
        var document = Grid(rows: 3);
        var table = (Table)document.LastSection.Elements[0];
        table[0, column].MergeRight = mergeRight;
        table[0, column].MergeDown = mergeDown;

        var page = Rendered.FirstPageOf(document);
        var segments = Segments(page);
        ShouldStrokeNoPartTwice(page);

        var horizontal = segments.Where(segment => segment.Horizontal).ToList();
        var vertical = segments.Where(segment => !segment.Horizontal).ToList();
        var height = horizontal.Max(rule => rule.Y) - horizontal.Min(rule => rule.Y);
        var width = vertical.Max(rule => rule.X) - vertical.Min(rule => rule.X);
        var rightSide = vertical.Select(rule => rule.X).Distinct().OrderBy(x => x).ElementAt(1 + column + mergeRight);
        var foot = horizontal.Select(rule => rule.Y).Distinct().OrderByDescending(y => y).ElementAt(1 + mergeDown);

        LengthCovered(vertical.Where(rule => rule.X == rightSide).Select(rule => (rule.Y, rule.Top)))
            .Should().BeApproximately(height, 1, "the rule down the span's right side has no gap");
        LengthCovered(horizontal.Where(rule => rule.Y == foot).Select(rule => (rule.X, rule.Right)))
            .Should().BeApproximately(width, 1, "the rule along the span's foot has no gap");
    }

    [Test]
    public void ASideMergedDownBesideSeveralCellsIsDrawnWithThePenEachOfThemSettles()
    {
        var document = RuledByCellsOnly(rows: 3);
        var table = (Table)document.LastSection.Elements[0];
        table[0, 1].MergeDown = 2;
        table[0, 1].Borders.Left.Width = 1;
        table[2, 0].Borders.Right.Width = 1;
        table[2, 0].Borders.Right.Color = Colors.Blue;

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document));
        ShouldStrokeNoStretchInTwoPens(lines);

        var side = lines.Where(line => line.IsVertical && line.Width == 1).ToList();
        var lowest = side.Should().ContainSingle(line => line.Colour == "0,0,1",
            "the cell beside the lowest row wins the tie with the span").Subject;
        var upper = side.Where(line => line.Colour == StrokedLines.Black).ToList();
        LengthCovered(upper.Select(line => (line.Bottom, line.Top))).Should().BeApproximately(2 * Unit.FromCentimeter(1).Point, 0.01,
            "the cells beside the two upper rows set nothing, so the span's own border runs down both");
        upper.Min(line => line.Bottom).Should().BeApproximately(lowest.Top, 0.01, "the two stretches meet");
    }

    [Test]
    public void ASideMergedDownBesideACellMergedRightIsDrawnWithThePenThatCellSettles()
    {
        var document = RuledByCellsOnly(rows: 3);
        var table = (Table)document.LastSection.Elements[0];
        table[0, 2].MergeDown = 2;
        table[0, 2].Borders.Left.Width = 1;
        table[2, 0].MergeRight = 1;
        table[2, 0].Borders.Right.Width = 1;
        table[2, 0].Borders.Right.Color = Colors.Blue;

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document));
        ShouldStrokeNoStretchInTwoPens(lines);

        lines.Where(line => line.IsVertical && line.Colour == "0,0,1").Should().ContainSingle(
            "the span on the left wins the tie along the lowest row, and nobody strokes black over it");
    }

    [Test]
    public void ATopMergedRightUnderSeveralCellsIsDrawnWithThePenEachOfThemSettles()
    {
        var document = RuledByCellsOnly(rows: 3);
        var table = (Table)document.LastSection.Elements[0];
        table.Borders.Width = 1;
        table[0, 0].MergeDown = 1;
        table[0, 0].Borders.Bottom.Width = 1.5;
        table[2, 0].MergeRight = 2;

        var lines = StrokedLines.Of(Rendered.FirstPageOf(document));
        ShouldStrokeNoStretchInTwoPens(lines);

        var heavy = lines.Where(line => line.IsHorizontal && line.Width == 1.5).ToList();
        heavy.Should().ContainSingle("only the first column's foot is heavier");
        Math.Abs(heavy[0].X2 - heavy[0].X1).Should().BeLessThan(Columns * 0.5 * Unit.FromCentimeter(3).Point,
            "the heavier foot stops where the merged cell above it does");
    }

    [Test, MatrixDataSource]
    public void TheEdgeBetweenTwoCellsIsStrokedOnceWhenTheHeavierSideLeavesItsPenToItsCell(bool across, bool firstWins)
    {
        var document = TwoCellsMeeting(across, firstWins, out var winner, out var winning, out _, out _);
        winner.Borders.Color = Colors.Blue;
        winner.Borders.Style = BorderStyle.DashDot;
        winning.Width = 2;

        var edge = TheLineBetweenTheCellsOf(document, across);

        edge.Width.Should().Be(2);
        edge.Colour.Should().Be("0,0,1");
        edge.IsDashed.Should().BeTrue("the cell whose side wins draws its borders dash-dot");
    }

    [Test, MatrixDataSource]
    public void TheEdgeBetweenTwoCellsTakesNoPenFromTheCellWhoseSideLoses(bool across, bool firstWins)
    {
        var document = TwoCellsMeeting(across, firstWins, out _, out var winning, out var loser, out _);
        loser.Borders.Color = Colors.Red;
        loser.Borders.Style = BorderStyle.Dot;
        winning.Width = 2;

        var edge = TheLineBetweenTheCellsOf(document, across);

        edge.Width.Should().Be(2);
        edge.Colour.Should().Be(StrokedLines.Black, "neither the winning side nor its cell names a colour");
        edge.IsDashed.Should().BeFalse("neither the winning side nor its cell names a style");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ASideThatWinsATieIsNotDrawnAsWideAsTheOtherCellsBorders(bool across)
    {
        var document = TwoCellsMeeting(across, firstWins: true, out _, out var winning, out var loser, out var losing);
        winning.Color = Colors.Blue;
        loser.Borders.Width = 3;
        losing.Width = 0;

        var edge = TheLineBetweenTheCellsOf(document, across);

        edge.Width.Should().Be(0.5, "neither the winning side nor its cell says how wide it is");
        edge.Colour.Should().Be("0,0,1");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AHiddenSideStaysHiddenBesideACellThatDrawsNothingThere(bool across)
    {
        var document = TwoCellsMeeting(across, firstWins: true, out var first, out _, out var second, out var hidden);
        first.Borders.DiagonalDown.Width = 1;
        second.Borders.Width = 1;
        hidden.Width = 1;
        hidden.Visible = false;

        LinesBetweenTheCellsOf(document, across).Should().BeEmpty("one cell hides the edge and the other draws nothing there");
    }

    [Test, MatrixDataSource]
    public void ASideThatSetsOnlyAColourIsDrawnBesideACellThatDrawsNothingThere(bool across, bool firstWins)
    {
        var document = TwoCellsMeeting(across, firstWins, out _, out var winning, out _, out var losing);
        winning.Color = Colors.Red;
        losing.Width = 0;

        var edge = TheLineBetweenTheCellsOf(document, across);

        edge.Width.Should().Be(0.5);
        edge.Colour.Should().Be("1,0,0");
    }

    [Test, MatrixDataSource]
    public void ASideThatSetsOnlyAStyleIsWeighedAtTheWidthItIsDrawnAt(bool across, bool firstWins)
    {
        var document = TwoCellsMeeting(across, firstWins, out _, out var winning, out _, out var losing);
        winning.Style = BorderStyle.Dot;
        losing.Width = 0.25;

        var edge = TheLineBetweenTheCellsOf(document, across);

        edge.Width.Should().Be(0.5);
        edge.IsDashed.Should().BeTrue("the dotted side is the wider");
    }

    [Test, MatrixDataSource]
    public void ASideThatSetsOnlyAColourIsDrawnThoughItsCellHidesItsBorders(bool across, bool firstWins)
    {
        var document = TwoCellsMeeting(across, firstWins, out var winner, out var winning, out _, out var losing);
        winner.Borders.Visible = false;
        winning.Color = Colors.Red;
        losing.Width = 0.25;

        var edge = TheLineBetweenTheCellsOf(document, across);

        edge.Width.Should().Be(0.5);
        edge.Colour.Should().Be("1,0,0");
    }

    /// <summary>
    ///   A table of two cells, one above the other or side by side, and the two sides that meet
    ///   between them: the one the test means to win the edge and the one it means to lose.
    /// </summary>
    private static Document TwoCellsMeeting(bool across, bool firstWins,
        out Cell winner, out Border winning, out Cell loser, out Border losing)
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.TopMargin = Margin;
        section.PageSetup.LeftMargin = Margin;
        var table = section.AddTable();
        table.LeftPadding = 0;
        table.Rows.Height = CellSize;
        table.Rows.HeightRule = RowHeightRule.Exactly;
        table.AddColumn(CellSize);
        if (!across)
            table.AddColumn(CellSize);
        table.AddRow();
        if (across)
            table.AddRow();

        var first = table[0, 0];
        var second = across ? table[1, 0] : table[0, 1];
        var firstSide = across ? first.Borders.Bottom : first.Borders.Right;
        var secondSide = across ? second.Borders.Top : second.Borders.Left;
        (winner, winning, loser, losing) = firstWins
            ? (first, firstSide, second, secondSide)
            : (second, secondSide, first, firstSide);
        return document;
    }

    private static StrokedLines.Line TheLineBetweenTheCellsOf(Document document, bool across) =>
        LinesBetweenTheCellsOf(document, across)
            .Should().ContainSingle("the two cells draw the edge between them with one pen").Subject;

    /// <summary>The lines stroked between the two cells, leaving out those round the outside.</summary>
    private static List<StrokedLines.Line> LinesBetweenTheCellsOf(Document document, bool across)
    {
        var page = Rendered.FirstPageOf(document);
        var between = across ? page.Height.Point - Margin.Point - CellSize.Point : Margin.Point + CellSize.Point;

        return StrokedLines.Of(page)
            .Where(line => line.IsHorizontal == across && Math.Abs((across ? line.Y1 : line.X1) - between) < 5)
            .ToList();
    }

    private static void ShouldStrokeNoStretchInTwoPens(IReadOnlyList<StrokedLines.Line> lines)
    {
        static (double Across, double From, double To) Extent(StrokedLines.Line line) => line.IsVertical
            ? (line.X1, line.Bottom, line.Top)
            : (line.Y1, Math.Min(line.X1, line.X2), Math.Max(line.X1, line.X2));

        var twice =
            from first in lines.Select((line, index) => (Line: line, Index: index))
            from second in lines.Select((line, index) => (Line: line, Index: index))
            where first.Index < second.Index && first.Line.IsVertical == second.Line.IsVertical
            let a = Extent(first.Line)
            let b = Extent(second.Line)
            where Math.Abs(a.Across - b.Across) < Math.Max(first.Line.Width, second.Line.Width)
            where Math.Min(a.To, b.To) - Math.Max(a.From, b.From) > 1
            select $"{first.Line} and {second.Line}";

        twice.Should().BeEmpty("every stretch of an edge is stroked once, with the pen the cells either side of it settle");
    }

    private static Document RuledByCellsOnly(int rows)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        for (var column = 0; column < Columns; column++)
            table.AddColumn(Unit.FromCentimeter(3));

        for (var r = 0; r < rows; r++)
        {
            var row = table.AddRow();
            row.Height = Unit.FromCentimeter(1);
            row.HeightRule = RowHeightRule.Exactly;
        }

        return document;
    }

    private static double LengthCovered(IEnumerable<(double From, double To)> spans)
    {
        var covered = 0.0;
        var reached = double.MinValue;
        foreach (var (from, to) in spans.OrderBy(span => span.From))
        {
            covered += Math.Max(0, to - Math.Max(from, reached));
            reached = Math.Max(reached, to);
        }

        return covered;
    }

    private static void ShouldStrokeNoPartTwice(PdfPage page)
    {
        var overlapping =
            from line in Segments(page).GroupBy(segment => (segment.Horizontal, Across: segment.Horizontal ? segment.Y : segment.X))
            let spans = line.Select(segment => line.Key.Horizontal ? (From: segment.X, To: segment.Right) : (From: segment.Y, To: segment.Top))
                .OrderBy(span => span.From).ToList()
            from pair in spans.Zip(spans.Skip(1))
            where pair.Second.From < pair.First.To - 1
            select (line.Key, pair.First, pair.Second);

        overlapping.Should().BeEmpty("no part of an edge is stroked twice");
    }

    /// <summary>
    ///   That the page strokes each edge it draws once and leaves none out: every rule across the
    ///   table is <see cref="Columns"/> segments long, with one more rule than there are rows.
    /// </summary>
    private static void ShouldBeFullyRuled(PdfPage page)
    {
        var segments = Segments(page);
        segments.Should().OnlyHaveUniqueItems();

        var rows = TextOperators.ShownStrings(page).Count / Columns;
        var rules = segments.Where(segment => segment.Horizontal).GroupBy(segment => segment.Y).ToList();

        rules.Should().HaveCount(rows + 1);
        rules.Should().AllSatisfy(rule => rule.Should().HaveCount(Columns));
    }

    /// <summary>A table ruled round every cell, one word in each, and the first rows headings if asked.</summary>
    private static Document Grid(int rows, int headingRows = 0)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        table.Borders.Visible = true;

        for (var column = 0; column < Columns; column++)
            table.AddColumn(Unit.FromCentimeter(3));

        for (var r = 0; r < rows; r++)
        {
            var row = table.AddRow();
            row.HeadingFormat = r < headingRows;
            for (var column = 0; column < Columns; column++)
                row[column].AddParagraph("r" + r + "c" + column);
        }

        return document;
    }

    /// <summary>
    ///   Every straight segment the page strokes, rounded to a hundredth of a point and with its
    ///   ends in a fixed order, so that two strokes of the one edge compare equal.
    /// </summary>
    private static List<Segment> Segments(PdfPage page) =>
    [
        ..StrokedLines.Of(page).Select(line => new Segment(
            line.IsHorizontal,
            Math.Round(Math.Min(line.X1, line.X2), 2),
            Math.Round(Math.Min(line.Y1, line.Y2), 2),
            Math.Round(Math.Max(line.X1, line.X2), 2),
            Math.Round(Math.Max(line.Y1, line.Y2), 2)))
    ];

    private readonly record struct Segment(bool Horizontal, double X, double Y, double Right, double Top);
}
