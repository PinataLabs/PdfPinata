using System;
using System.Collections.Generic;
using System.Linq;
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
        var untouched = LinesOf(Table(table => table[1, 2].Borders.Color = Colors.Red));

        var read = LinesOf(Table(table =>
        {
            table[1, 2].Borders.Color = Colors.Red;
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

    private static Border SideOf(Borders borders, BorderType side) => side switch
    {
        BorderType.Left => borders.Left,
        BorderType.Right => borders.Right,
        BorderType.Top => borders.Top,
        BorderType.Bottom => borders.Bottom,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    private static List<string> LinesOf(Document document) =>
        StrokedLines.Of(Rendered.FirstPageOf(document)).Select(line => line.ToString()).ToList();
}
