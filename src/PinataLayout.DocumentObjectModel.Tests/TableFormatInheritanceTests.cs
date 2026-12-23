using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.DocumentObjectModel.Visitors;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   What a table's cells inherit of the tab stops and the paragraph shading of their row, column and
///   table, and that reading either property, which creates an empty object, changes none of it. (#610)
/// </summary>
public class TableFormatInheritanceTests
{
    [Test]
    [Arguments("4", "", "", "", "4")]
    [Arguments("4", "", "2", "", "2 4")]
    [Arguments("4 6", "", "-4", "", "6")]
    [Arguments("4", "", "clear", "", "")]
    [Arguments("4", "", "clear 2", "", "2")]
    [Arguments("4", "3", "2", "1", "1 2 3 4")]
    [Arguments("4", "-4", "2", "", "2")]
    [Arguments("4", "", "2", "-2", "4")]
    [Arguments("4", "", "-4", "4", "4")]
    [Arguments("4", "", "2", "clear", "")]
    [Arguments("4", "3", "clear 2", "1", "1 2")]
    [Arguments("", "", "-4", "", "")]
    public void ACellsTabStopsAddUpFromItsRowItsColumnAndTheTable(
        string table, string column, string row, string cell, string expected)
    {
        var document = OneCellDocument(out var theTable);
        Set(theTable.Format, table);
        Set(theTable.Columns[0].Format, column);
        Set(theTable.Rows[0].Format, row);
        Set(theTable[0, 0].Format, cell);

        TabStopsIn(Flattened(document)).Should().Be(expected);
    }

    [Test]
    [Arguments("cell", TabAlignment.Right)]
    [Arguments("row", TabAlignment.Center)]
    [Arguments("column", TabAlignment.Decimal)]
    public void TheNearestObjectWinsWhereSeveralSetAStopAtOnePosition(string nearest, TabAlignment expected)
    {
        var document = OneCellDocument(out var table);
        table.Format.TabStops.AddTabStop("4cm", TabAlignment.Left);
        table.Columns[0].Format.TabStops.AddTabStop("4cm", TabAlignment.Decimal);
        if (nearest is "row" or "cell")
            table.Rows[0].Format.TabStops.AddTabStop("4cm", TabAlignment.Center);
        if (nearest is "cell")
            table[0, 0].Format.TabStops.AddTabStop("4cm", TabAlignment.Right);

        var tabStops = Flattened(document)[0].TabStops;

        tabStops.Count.Should().Be(1);
        tabStops[0].Alignment.Should().Be(expected);
    }

    [Test]
    public void ARowWithAStyleAddsItsStopsToThoseOfTheStyle()
    {
        var document = OneCellDocument(out var table);
        Set(document.Styles.AddStyle("Tabbed", "Normal").ParagraphFormat, "4");
        table.Rows[0].Style = "Tabbed";
        Set(table.Rows[0].Format, "2");

        TabStopsIn(Flattened(document)).Should().Be("2 4");
    }

    [Test]
    public void ACellWithAStyleTakesItsStopsFromTheStyleAlone()
    {
        var document = OneCellDocument(out var table);
        Set(document.Styles.AddStyle("Tabbed", "Normal").ParagraphFormat, "4");
        table[0, 0].Style = "Tabbed";
        Set(table.Rows[0].Format, "2");
        Set(table.Format, "3");

        TabStopsIn(Flattened(document)).Should().Be("4");
    }

    [Test]
    public void ARowsStopIsNotSharedBetweenItsCells()
    {
        var document = OneCellDocument(out var table);
        Set(table.Rows[0].Format, "2");

        Flattened(document);

        table[0, 0].Format.TabStops[0].Should().NotBeSameAs(table.Rows[0].Format.TabStops[0]);
        table.Rows[0].Format.TabStops.Count.Should().Be(1);
    }

    [Test]
    [Arguments("cell", "cell")]
    [Arguments("cell", "style")]
    [Arguments("column", "style")]
    [Arguments("column", "column")]
    [Arguments("row", "style")]
    [Arguments("row", "row")]
    [Arguments(null, "row")]
    [Arguments(null, "column")]
    [Arguments(null, "cell")]
    public void ReadingAShadingLeavesACellTheTablesParagraphShading(string styled, string read)
    {
        var document = OneCellDocument(out var table);
        table.Format.Shading.Color = Colors.Red;
        document.Styles.AddStyle("A", "Normal");
        switch (styled)
        {
            case "cell": table[0, 0].Style = "A"; break;
            case "column": table.Columns[0].Style = "A"; break;
            case "row": table.Rows[0].Style = "A"; break;
        }

        _ = (read == "style" ? document.Styles["A"].ParagraphFormat : FormatOf(table, read)).Shading;

        Flattened(document)[0].Shading.Color.Should().Be(Colors.Red);
    }

    [Test]
    [Arguments("cell")]
    [Arguments("row")]
    public void AShadingClearedInAStyledCellOrRowStillHidesTheTables(string cleared)
    {
        var document = OneCellDocument(out var table);
        table.Format.Shading.Color = Colors.Red;
        document.Styles.AddStyle("A", "Normal");
        if (cleared == "cell")
            table[0, 0].Style = "A";
        else
            table.Rows[0].Style = "A";
        FormatOf(table, cleared).Shading.Clear();

        var shading = Flattened(document)[0].Shading;

        shading.IsCleared.Should().BeTrue();
        shading.Color.IsEmpty.Should().BeTrue();
    }

    [Test]
    public void ReadingTabStopsOrShadingInAGeneratedTableChangesNothingItsParagraphsInherit()
    {
        for (var seed = 0; seed < 1500; seed++)
        {
            var untouched = Described(Flattened(GeneratedTable(seed, false)));
            var read = Described(Flattened(GeneratedTable(seed, true)));

            read.Should().Equal(untouched, "seed {0}", seed);
        }
    }

    private static Document GeneratedTable(int seed, bool reads)
    {
        var random = new Random(seed);
        // Asked separately, so that reading takes no number from what builds the table.
        var reading = new Random(seed);
        var document = new Document();
        var formats = new List<ParagraphFormat>();
        foreach (var name in new[] { "A", "B" })
            Vary(document.Styles.AddStyle(name, name == "B" && random.Next(2) == 0 ? "A" : "Normal").ParagraphFormat);

        var table = document.AddSection().AddTable();
        table.Style = StyleName();
        Vary(table.Format);
        for (var i = 0; i < 2; i++)
        {
            var column = table.AddColumn();
            column.Style = StyleName();
            if (random.Next(2) == 0)
                Vary(column.Format);
        }
        for (var i = 0; i < 2; i++)
        {
            var row = table.AddRow();
            row.Style = StyleName();
            if (random.Next(2) == 0)
                Vary(row.Format);
            foreach (var cell in new[] { row[0], row[1] })
            {
                cell.Style = StyleName();
                if (random.Next(2) == 0)
                    Vary(cell.Format);
                cell.AddParagraph("a\tb");
            }
        }

        foreach (var format in formats.Where(_ => reads))
        {
            if (reading.Next(2) == 0)
                _ = format.TabStops;
            if (reading.Next(2) == 0)
                _ = format.Shading;
        }
        return document;

        string StyleName() => random.Next(6) switch { 0 => "A", 1 => "B", _ => null };

        void Vary(ParagraphFormat format)
        {
            formats.Add(format);
            if (random.Next(4) == 0)
                format.TabStops.ClearAll();
            for (var i = random.Next(8) - 4; i > 0; i--)
            {
                var position = Unit.FromCentimeter(random.Next(1, 5));
                if (random.Next(3) == 0)
                    format.TabStops.RemoveTabStop(position);
                else
                    format.TabStops.AddTabStop(position, (TabAlignment)random.Next(4));
            }
            switch (random.Next(8))
            {
                case 0: format.Shading.Color = new Color((uint)random.Next() | 0xFF000000); break;
                case 1: format.Shading.Clear(); break;
                case 2: format.Shading.Visible = false; break;
            }
        }
    }

    private static List<string> Described(List<ParagraphFormat> formats) =>
        formats.Select(format =>
            string.Join(" ", format.TabStops.Cast<TabStop>().Select(stop => $"{stop.Position.Centimeter:0.##}{stop.Alignment}"))
            + $" | {format.Shading.IsCleared} {format.Shading.Visible} {format.Shading.IsNull("Visible")} {format.Shading.Color}").ToList();

    private static ParagraphFormat FormatOf(Table table, string where) => where switch
    {
        "column" => table.Columns[0].Format,
        "row" => table.Rows[0].Format,
        "cell" => table[0, 0].Format,
        _ => throw new ArgumentOutOfRangeException(nameof(where))
    };

    private static Document OneCellDocument(out Table table)
    {
        var document = new Document();
        table = document.AddSection().AddTable();
        table.AddColumn();
        table.AddRow()[0].AddParagraph("a\tb");
        return document;
    }

    /// <summary>The formats of the paragraphs in the table, flattened.</summary>
    private static List<ParagraphFormat> Flattened(Document document)
    {
        new PdfFlattenVisitor().Visit(document);
        var table = document.LastSection.LastTable;
        return table.Rows.Cast<Row>().SelectMany(row => row.Cells.Cast<Cell>())
            .Select(cell => ((Paragraph)cell.Elements[0]).Format).ToList();
    }

    /// <summary>
    ///   Each number is a stop at that many centimetres, one with a minus cancels it, and "clear"
    ///   refuses every inherited stop.
    /// </summary>
    private static void Set(ParagraphFormat format, string stops)
    {
        foreach (var stop in stops.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (stop == "clear")
                format.TabStops.ClearAll();
            else if (stop[0] == '-')
                format.TabStops.RemoveTabStop(stop[1..] + "cm");
            else
                format.TabStops.AddTabStop(stop + "cm");
        }
    }

    private static string TabStopsIn(List<ParagraphFormat> formats) =>
        string.Join(" ", formats.Single().TabStops.Cast<TabStop>().Select(stop => $"{stop.Position.Centimeter:0.##}"));
}
