using System;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A tab stop cancelled with <see cref="TabStops.RemoveTabStop"/> stays in its collection, marked,
///   so that it can block an inherited one. It is never a stop that text is set to. (#634)
/// </summary>
public class CancelledTabStopTests
{
    private const double DefaultStop = 1.25;

    [Test]
    [Arguments("", "-4", DefaultStop)]
    [Arguments("4", "-4", DefaultStop)]
    [Arguments("4 6", "-4 -6", DefaultStop)]
    [Arguments("2 4 6", "-2 -4", 6)]
    [Arguments("", "4 -4", DefaultStop)]
    [Arguments("4", "-4 4", 4)]
    [Arguments("", "-4 4", 4)]
    [Arguments("4 6", "-4", 6)]
    [Arguments("4", "", 4)]
    [Arguments("", "", DefaultStop)]
    public void TextIsSetToTheStopsThatAreNotCancelled(string styleStops, string paragraphStops, double expected)
    {
        TabWidthOf(Document()).Should().BeApproximately(expected, 0.01);
        TabWidthOf(DdlReader.DocumentFromString(DdlWriter.WriteToString(Document())))
            .Should().BeApproximately(expected, 0.01, "MDDDL says the same");

        Document Document()
        {
            var document = new Document();
            Set(document.Styles.AddStyle("Tabbed", "Normal").ParagraphFormat, styleStops);
            Set(document.AddSection().AddParagraph("a\tb", "Tabbed").Format, paragraphStops);
            return document;
        }
    }

    [Test]
    [Arguments("Tabbed")]
    [Arguments("Derived")]
    public void AStopCancelledByAStyleIsNoStopInItsParagraphs(string style)
    {
        var document = new Document();
        document.Styles.AddStyle("Tabbed", "Normal").ParagraphFormat.TabStops.RemoveTabStop("4cm");
        document.Styles.AddStyle("Derived", "Tabbed");
        document.AddSection().AddParagraph("a\tb", style);

        TabWidthOf(document).Should().BeApproximately(DefaultStop, 0.01);
    }

    [Test]
    [Arguments("table")]
    [Arguments("column")]
    [Arguments("row")]
    [Arguments("cell")]
    public void AStopCancelledInATableIsNoStopInItsCells(string where)
    {
        TabWidthOf(TableDocument(table => FormatOf(table, where).TabStops.RemoveTabStop("4cm")))
            .Should().BeApproximately(DefaultStop, 0.01);
    }

    [Test]
    [Arguments("cell", "table")]
    [Arguments("cell", "column")]
    [Arguments("cell", "row")]
    [Arguments("column", "table")]
    [Arguments("cell", "style")]
    [Arguments("table", "style")]
    public void ACancelledStopBlocksTheOneInheritedByACell(string cancelling, string setting)
    {
        TabWidthOf(TableDocument(table =>
        {
            FormatOf(table, setting).TabStops.AddTabStop("4cm");
            FormatOf(table, cancelling).TabStops.RemoveTabStop("4cm");
        })).Should().BeApproximately(DefaultStop, 0.01);
    }

    private static ParagraphFormat FormatOf(Table table, string where)
    {
        switch (where)
        {
            case "table": return table.Format;
            case "column": return table.Columns[0].Format;
            case "row": return table.Rows[0].Format;
            case "cell": return table[0, 0].Format;
            case "style":
                table.Style = "Tabbed";
                return table.Document.Styles["Tabbed"].ParagraphFormat;
            default: throw new ArgumentOutOfRangeException(nameof(where));
        }
    }

    private static Document TableDocument(Action<Table> arrange)
    {
        var document = new Document();
        document.Styles.AddStyle("Tabbed", "Normal");
        var table = document.AddSection().AddTable();
        table.AddColumn("10cm");
        table.AddRow()[0].AddParagraph("a\tb");
        arrange(table);
        return document;
    }

    /// <summary>Each number is a stop at that many centimetres; one with a minus cancels it.</summary>
    private static void Set(ParagraphFormat format, string stops)
    {
        foreach (var stop in stops.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (stop[0] == '-')
                format.TabStops.RemoveTabStop(stop[1..] + "cm");
            else
                format.TabStops.AddTabStop(stop + "cm");
        }
    }

    /// <summary>The distance from the start of "a" to the start of "b", in centimetres.</summary>
    private static double TabWidthOf(Document document)
    {
        var placed = Glyphs.PlacedOn(Rendered.FirstPageOf(document));
        placed.Should().HaveCount(2);
        placed.Select(run => run.Y).Distinct().Should().ContainSingle();
        return Unit.FromPoint(placed[1].X - placed[0].X).Centimeter;
    }
}
