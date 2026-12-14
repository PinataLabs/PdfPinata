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
