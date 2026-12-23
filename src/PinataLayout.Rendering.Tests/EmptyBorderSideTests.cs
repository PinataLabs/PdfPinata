using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Reading a side of a <see cref="Borders"/> collection creates a <see cref="Border"/> that sets
///   nothing. Such a side is drawn as if it were not there, so reading it changes nothing on the page.
/// </summary>
public class EmptyBorderSideTests
{
    private static readonly Unit ColumnWidth = Unit.FromCentimeter(3);

    [Test]
    [Arguments(BorderType.Left)]
    [Arguments(BorderType.Right)]
    [Arguments(BorderType.Top)]
    [Arguments(BorderType.Bottom)]
    public void ReadingASideOfTheTablesBordersChangesNothingDrawn(BorderType side)
    {
        var untouched = LinesOf(Table(_ => { }));

        var read = LinesOf(Table(table => _ = SideOf(table.Borders, side)));

        read.Should().Equal(untouched);
    }

    [Test]
    public void ReadingSidesBesideACellMergedDownChangesNothingDrawn()
    {
        var untouched = LinesOf(Table(table => table[1, 2].MergeDown = 1));

        var read = LinesOf(Table(table =>
        {
            _ = table.Borders.Right;
            _ = table[1, 1].Borders;
            table[1, 2].MergeDown = 1;
        }));

        read.Should().Equal(untouched);
    }

    [Test]
    public void ReadingACellsSideThatWinsTheSharedEdgeChangesNothingDrawn()
    {
        var untouched = LinesOf(Table(table => table[1, 1].Borders.Color = Colors.Red));

        var read = LinesOf(Table(table =>
        {
            table[1, 1].Borders.Color = Colors.Red;
            _ = table[1, 1].Borders.Right;
        }));

        read.Should().Equal(untouched);
    }

    [Test]
    [Arguments(BorderType.Left)]
    [Arguments(BorderType.Right)]
    [Arguments(BorderType.Top)]
    [Arguments(BorderType.Bottom)]
    public void ReadingASideOfAParagraphsBordersChangesNothingDrawn(BorderType side)
    {
        var untouched = LinesOf(BorderedParagraph(_ => { }));

        var read = LinesOf(BorderedParagraph(borders => _ = SideOf(borders, side)));

        read.Should().Equal(untouched);
    }

    [Test]
    [Arguments(BorderType.Left)]
    [Arguments(BorderType.Right)]
    [Arguments(BorderType.Top)]
    [Arguments(BorderType.Bottom)]
    public void ReadingASideOfTheTablesBordersLeavesACellAbleToClearIt(BorderType side)
    {
        var uncleared = ContentOf(Table(_ => { }));
        var cleared = ContentOf(Table(table => SideOf(CellOnTheEdge(table, side).Borders, side).Clear()));

        var read = ContentOf(Table(table =>
        {
            _ = SideOf(table.Borders, side);
            SideOf(CellOnTheEdge(table, side).Borders, side).Clear();
        }));

        read.Should().Be(cleared).And.NotBe(uncleared);
    }

    [Test]
    [Arguments(BorderType.Right)]
    [Arguments(BorderType.Bottom)]
    public void ReadingASideOfTheTablesBordersLeavesACellAbleToHideIt(BorderType side)
    {
        var unhidden = ContentOf(Table(_ => { }));
        var hidden = ContentOf(Table(table => SideOf(table[1, 1].Borders, side).Visible = false));

        var read = ContentOf(Table(table =>
        {
            _ = SideOf(table.Borders, side);
            SideOf(table[1, 1].Borders, side).Visible = false;
        }));

        read.Should().Be(hidden).And.NotBe(unhidden);
    }

    [Test]
    public void ReadingASideOfARowOrAColumnLeavesACellAbleToClearIt()
    {
        var cleared = ContentOf(Table(Arrange));

        var rowRead = ContentOf(Table(table =>
        {
            Arrange(table);
            _ = table.Rows[1].Borders.Left;
        }));
        var columnRead = ContentOf(Table(table =>
        {
            Arrange(table);
            _ = table.Columns[0].Borders.Left;
        }));

        rowRead.Should().Be(cleared);
        columnRead.Should().Be(cleared);

        static void Arrange(Table table)
        {
            table.Rows[1].Borders.Width = 2;
            table.Columns[0].Borders.Width = 2;
            table[1, 0].Borders.Left.Clear();
        }
    }

    [Test]
    [Arguments(BorderType.Left)]
    [Arguments(BorderType.Right)]
    [Arguments(BorderType.Top)]
    [Arguments(BorderType.Bottom)]
    [Arguments(BorderType.DiagonalUp)]
    [Arguments(BorderType.DiagonalDown)]
    public void ReadingASideOfACellsBordersLeavesItTheTablesDiagonals(BorderType side)
    {
        var untouched = ContentOf(Table(Arrange));

        var read = ContentOf(Table(table =>
        {
            Arrange(table);
            _ = SideOf(table[1, 1].Borders, side);
        }));

        read.Should().Be(untouched).And.NotBe(ContentOf(Table(_ => { })));

        static void Arrange(Table table)
        {
            table.Borders.DiagonalUp.Width = 1;
            table.Borders.DiagonalDown.Color = Colors.Red;
        }
    }

    [Test]
    public void ReadingASideOfAParagraphsBordersLeavesItTheSidesItsStyleDraws()
    {
        var untouched = ContentOf(StyledParagraph(_ => { }));

        var read = ContentOf(StyledParagraph(paragraph => _ = paragraph.Format.Borders.Top));

        read.Should().Be(untouched);
    }

    [Test]
    public void ReadingASideOfAStylesBordersLeavesAParagraphAbleToClearIt()
    {
        var cleared = ContentOf(StyledParagraph(Arrange));

        var read = ContentOf(StyledParagraph(paragraph =>
        {
            Arrange(paragraph);
            _ = paragraph.Document.Styles["Boxed"].ParagraphFormat.Borders.Right;
        }));

        read.Should().Be(cleared);

        static void Arrange(Paragraph paragraph)
        {
            paragraph.Format.Borders.Visible = true;
            paragraph.Format.Borders.Right.Clear();
        }
    }

    [Test]
    public void ClearingTheBottomOfACellMergedDownDrawsWhatClearingItOnAnUnmergedCellDraws()
    {
        var bordered = BottomEdgesOf(Table(_ => { }));
        var unmerged = BottomEdgesOf(Table(table => Arrange(table, table[2, 2])));

        var merged = BottomEdgesOf(Table(table =>
        {
            table[1, 2].MergeDown = 1;
            Arrange(table, table[1, 2]);
        }));

        merged.Should().Be(unmerged).And.Be(bordered - 3);

        // The bottom edge of a table that draws no line there has only the ends of the lines above it.
        static int BottomEdgesOf(Document document)
        {
            var lines = StrokedLines.Of(Rendered.FirstPageOf(document)).ToList();
            var bottom = lines.Where(line => line.IsVertical).Min(line => Math.Min(line.Y1, line.Y2));
            return lines.Count(line => line.IsHorizontal && Math.Abs(line.Y1 - bottom) < 2);
        }

        static void Arrange(Table table, Cell cell)
        {
            table.Borders.Bottom.Clear();
            cell.Borders.Bottom.Clear();
        }
    }

    [Test]
    public void ClearingTheBottomOfACellMergedDownLeavesItTheSideItsRowSets()
    {
        var unmerged = LowestLineSpansOf(Table(table => Arrange(table, table[2, 2])));

        var merged = LowestLineSpansOf(Table(table =>
        {
            table[1, 2].MergeDown = 1;
            Arrange(table, table[1, 2]);
        }));

        merged.Should().Equal(unmerged);

        static void Arrange(Table table, Cell cell)
        {
            table.Borders.Visible = false;
            cell.Row.Borders.Bottom.Width = 2;
            table[cell.Row.Index, 0].Borders.Bottom.Visible = false;
            table[cell.Row.Index, 1].Borders.Bottom.Visible = false;
            cell.Borders.Bottom.Clear();
        }
    }

    [Test]
    public void ATableWithAnEmptySideDrawsTheSameAfterARoundTripThroughDdl()
    {
        var document = Table(table => _ = table.Borders.Right);
        var ddl = DdlWriter.WriteToString(document);

        var before = LinesOf(document);
        var after = LinesOf(DdlReader.DocumentFromString(ddl));

        after.Should().Equal(before);
    }

    [Test]
    public void HidingTheTablesRightSideStillRemovesTheOuterRightEdge()
    {
        var untouched = LinesOf(Table(_ => { }));

        var hidden = LinesOf(Table(table => table.Borders.Right.Visible = false));

        hidden.Should().HaveCountLessThan(untouched.Count, "a hidden side is not an empty one");
    }

    public enum Hiding
    {
        CellRight,
        CellBottom,
        RowBottom,
        ColumnRight,
        CellLeftAndTheFacingRight,
        CellLeftOnTheOuterEdge,
        CellLeft,
        CellTop,
        CellRightGivenAWidth
    }

    [Test]
    [Arguments(Hiding.CellRight, true)]
    [Arguments(Hiding.CellBottom, true)]
    [Arguments(Hiding.RowBottom, true)]
    [Arguments(Hiding.ColumnRight, true)]
    [Arguments(Hiding.CellLeftAndTheFacingRight, true)]
    [Arguments(Hiding.CellLeftOnTheOuterEdge, true)]
    [Arguments(Hiding.CellLeft, false)]
    [Arguments(Hiding.CellTop, false)]
    [Arguments(Hiding.CellRightGivenAWidth, false)]
    public void HidingASideRemovesTheLineWhereTheDocumentationSaysItDoes(Hiding hiding, bool removed)
    {
        var untouched = LinesOf(Table(_ => { })).Distinct().Order().ToList();

        var hidden = LinesOf(Table(table => Hide(table, hiding))).Distinct().Order().ToList();

        if (removed)
            hidden.Should().HaveCountLessThan(untouched.Count, "one stretch of rule is left out, and the rules meeting it may start a little further along");
        else
            hidden.Should().Equal(untouched);
    }

    [Test]
    [Arguments(BorderType.Left)]
    [Arguments(BorderType.Right)]
    [Arguments(BorderType.Top)]
    [Arguments(BorderType.Bottom)]
    public void ClearingASideLeavesTheLineToTheCellBesideIt(BorderType side)
    {
        var untouched = LinesOf(Table(_ => { })).Distinct().Order().ToList();

        var cleared = LinesOf(Table(table => SideOf(table[1, 1].Borders, side).Clear())).Distinct().Order().ToList();

        cleared.Should().Equal(untouched);
    }

    [Test]
    public void ClearingBothFacingSidesRemovesTheLine()
    {
        var untouched = LinesOf(Table(_ => { })).Distinct().ToList();

        var cleared = LinesOf(Table(table =>
        {
            table[1, 1].Borders.Right.Clear();
            table[1, 2].Borders.Left.Clear();
        })).Distinct().ToList();

        cleared.Should().HaveCountLessThan(untouched.Count);
    }

    [Test]
    public void ClearingASideOnTheOuterEdgeRemovesTheLine()
    {
        var untouched = LinesOf(Table(_ => { })).Distinct().ToList();

        var cleared = LinesOf(Table(table => table[1, 0].Borders.Left.Clear())).Distinct().ToList();

        cleared.Should().HaveCountLessThan(untouched.Count);
    }

    private static void Hide(Table table, Hiding hiding)
    {
        switch (hiding)
        {
            case Hiding.CellRight:
                table[1, 1].Borders.Right.Visible = false;
                break;
            case Hiding.CellBottom:
                table[1, 1].Borders.Bottom.Visible = false;
                break;
            case Hiding.RowBottom:
                table.Rows[1].Borders.Bottom.Visible = false;
                break;
            case Hiding.ColumnRight:
                table.Columns[1].Borders.Right.Visible = false;
                break;
            case Hiding.CellLeftAndTheFacingRight:
                table[1, 2].Borders.Left.Visible = false;
                table[1, 1].Borders.Right.Visible = false;
                break;
            case Hiding.CellLeftOnTheOuterEdge:
                table[1, 0].Borders.Left.Visible = false;
                break;
            case Hiding.CellLeft:
                table[1, 2].Borders.Left.Visible = false;
                break;
            case Hiding.CellTop:
                table[2, 1].Borders.Top.Visible = false;
                break;
            case Hiding.CellRightGivenAWidth:
                table[1, 1].Borders.Right.Visible = false;
                table[1, 1].Borders.Right.Width = 1;
                break;
        }
    }

    private static Document Table(Action<Table> arrange)
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        table.Borders.Width = 1;
        for (var column = 0; column < 3; column++)
            table.AddColumn(ColumnWidth);
        for (var row = 0; row < 3; row++)
            table.AddRow();
        arrange(table);
        return document;
    }

    private static Document BorderedParagraph(Action<Borders> arrange)
    {
        var document = new Document();
        var paragraph = document.AddSection().AddParagraph("bordered");
        paragraph.Format.Borders.Width = 1;
        arrange(paragraph.Format.Borders);
        return document;
    }

    private static Document StyledParagraph(Action<Paragraph> arrange)
    {
        var document = new Document();
        var style = document.Styles.AddStyle("Boxed", "Normal");
        style.ParagraphFormat.Borders.Visible = false;
        style.ParagraphFormat.Borders.Width = 1;
        style.ParagraphFormat.Borders.Left.Width = 1;
        var paragraph = document.AddSection().AddParagraph("bordered", "Boxed");
        arrange(paragraph);
        return document;
    }

    private static Cell CellOnTheEdge(Table table, BorderType side) => side switch
    {
        BorderType.Left => table[1, 0],
        BorderType.Right => table[1, 2],
        BorderType.Top => table[0, 1],
        BorderType.Bottom => table[2, 1],
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    private static Border SideOf(Borders borders, BorderType side) => side switch
    {
        BorderType.Left => borders.Left,
        BorderType.Right => borders.Right,
        BorderType.Top => borders.Top,
        BorderType.Bottom => borders.Bottom,
        BorderType.DiagonalUp => borders.DiagonalUp,
        BorderType.DiagonalDown => borders.DiagonalDown,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    private static List<string> LinesOf(Document document) =>
        StrokedLines.Of(Rendered.FirstPageOf(document)).Select(line => line.ToString()).ToList();

    /// <summary>Spans without heights, because merging two rows makes this table a point shorter.</summary>
    private static List<(double From, double To)> LowestLineSpansOf(Document document)
    {
        var lines = StrokedLines.Of(Rendered.FirstPageOf(document)).Where(line => !line.IsVertical).ToList();
        var lowest = lines.Min(line => line.Y1);
        return lines.Where(line => Math.Abs(line.Y1 - lowest) < 0.01).Select(line => (Math.Round(line.X1, 2), Math.Round(line.X2, 2))).ToList();
    }

    private static string ContentOf(Document document) =>
        Encoding.Latin1.GetString(Rendered.FirstPageOf(document).Contents.CreateSingleContent().Stream.UnfilteredValue);
}
