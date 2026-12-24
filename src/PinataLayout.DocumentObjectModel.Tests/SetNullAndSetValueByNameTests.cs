using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Shapes.Charts;
using PinataLayout.DocumentObjectModel.Tables;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   <c>SetNull</c> empties a collection, and an object set by a name with dots belongs to the object that
///   holds it. (#650)
/// </summary>
public class SetNullAndSetValueByNameTests
{
    public static IEnumerable<Func<(string name, Func<DocumentObject> holder)>> Collections()
    {
        yield return () => ("Elements", () => ASection());
        yield return () => ("Elements", () => ASection().LastParagraph);
        yield return () => ("Elements", () => ATable()[0, 0]);
        yield return () => ("Rows", ATable);
        yield return () => ("Cells", () => ATable().Rows[0]);
        yield return () => ("Sections", () => ASection().Document);
        yield return () => ("SeriesCollection", () => AChart());
        yield return () => ("XValues", () => AChart());
        yield return () => ("TabStops", () =>
        {
            var format = new ParagraphFormat();
            format.TabStops.AddTabStop(20);
            return format;
        });
        yield return () => ("Columns", () =>
        {
            var table = new Table();
            table.AddColumn();
            return table;
        });
    }

    [Test]
    [MethodDataSource(nameof(Collections))]
    public void SetNullEmptiesACollection(string name, Func<DocumentObject> holder)
    {
        var owner = holder();
        var collection = (DocumentObjectCollection)owner.GetValue(name);
        collection.Count.Should().BePositive();

        owner.SetNull(name);

        collection.Count.Should().Be(0);
        owner.IsNull(name).Should().BeTrue();
        owner.GetValue(name).Should().BeSameAs(collection);
    }

    [Test]
    [Arguments("Primary")]
    [Arguments("EvenPage")]
    [Arguments("FirstPage")]
    public void AHeaderSetToNullIsNotWritten(string slot)
    {
        var section = ASection();
        ((HeaderFooter)section.Headers.GetValue(slot)).AddParagraph("in the header");
        DdlWriter.WriteToString(section.Document).Should().Contain("in the header");

        section.Headers.SetNull(slot);

        section.Headers.IsNull(slot).Should().BeTrue();
        DdlWriter.WriteToString(section.Document).Should().NotContain("in the header");
    }

    [Test]
    public void SetNullOnTheHolderEmptiesWhatItHolds()
    {
        var section = ASection();
        section.Headers.Primary.AddParagraph("in the header");

        section.SetNull();

        section.IsNull().Should().BeTrue();
        section.Elements.Count.Should().Be(0);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void StylesGoBackToTheBuiltInOnes(bool wholeDocument)
    {
        var document = ASection().Document;
        document.Styles["Heading1"]!.Font.Size = 40;
        document.Styles.Normal.Font.Size = 7;
        document.AddStyle("Mine", "Normal");
        document.Styles.Comment = "comment";

        if (wholeDocument)
            document.SetNull();
        else
            document.SetNull("Styles");

        var fresh = new Document();
        document.Styles.Cast<Style>().Select(style => style.Name).Should().Equal(fresh.Styles.Cast<Style>().Select(style => style.Name));
        document.Styles.Normal.Font.Size.Point.Should().Be(10);
        document.Styles["Heading1"]!.IsNull("Font.Size").Should().BeTrue();
        document.Styles["Heading1"]!.Document.Should().BeSameAs(document);
        document.Styles.Comment.Should().BeEmpty();
        document.AddStyle("Mine", "Heading1").Type.Should().Be(StyleType.Paragraph);
    }

    [Test]
    public void SetNullOnTheColumnsOfAFilledTableDoesWhatClearDoes()
    {
        static string After(Action<Table> empty)
        {
            var table = ATable();
            var outcome = Record(() => empty(table));
            return $"{outcome} columns={table.Columns.Count} rows={table.Rows.Count} written={Record(() => DdlWriter.WriteToString(table.Document))}";
        }

        After(table => table.SetNull("Columns")).Should().Be(After(table => table.Columns.Clear()));
    }

    private static string Record(Action action)
    {
        try
        {
            action();
            return "done";
        }
        catch (Exception exception)
        {
            return exception.GetType().Name + ": " + exception.Message;
        }
    }

    [Test]
    [Arguments("Headers")]
    [Arguments("Footers")]
    public void AHeaderSetByANameWithDotsIsAsOneAssigned(string which)
    {
        foreach (var slot in new[] { "Primary", "EvenPage", "FirstPage" })
        {
            var assigned = ASection();
            assigned.GetValue(which).As<HeadersFooters>().SetValue(slot, AHeader());
            var section = ASection();
            var header = AHeader();

            section.SetValue(which + "." + slot, header);

            DocumentRelations.GetParent(header).Should().BeSameAs(section.GetValue(which));
            DdlWriter.WriteToString(section.Document).Should().Be(DdlWriter.WriteToString(assigned.Document));
        }
    }

    [Test]
    public void AnEmptyHeaderSetByANameWithDotsReplacesTheInheritedOne()
    {
        var section = ASection();
        section.SetValue("Headers.Primary", new HeaderFooter());

        section.Headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeTrue();
    }

    [Test]
    public void AnObjectSetByANameWithDotsBelongsToTheObjectThatHoldsIt()
    {
        var section = ASection();
        var paragraph = section.LastParagraph;
        var font = new Font("Arial", 20);
        var borders = new Borders { Width = 2 };
        var format = new ParagraphFormat { KeepTogether = true };

        paragraph.SetValue("Format.Font", font);
        paragraph.SetValue("Format.Borders", borders);
        section.SetValue("Headers.Primary.Format", format);

        DocumentRelations.GetParent(font).Should().BeSameAs(paragraph.Format);
        DocumentRelations.GetParent(borders).Should().BeSameAs(paragraph.Format);
        DocumentRelations.GetParent(format).Should().BeSameAs(section.Headers.Primary);
        DdlWriter.WriteToString(section.Document).Should().Contain("Size = 20").And.Contain("Width = 2").And.Contain("KeepTogether = true");
    }

    [Test]
    public void AnObjectSetByAPlainNameBelongsToTheObjectItIsSetOn()
    {
        var paragraph = ASection().LastParagraph;
        var format = new ParagraphFormat();

        paragraph.SetValue("Format", format);

        DocumentRelations.GetParent(format).Should().BeSameAs(paragraph);
    }

    private static Section ASection()
    {
        var section = new Document().AddSection();
        section.AddParagraph("in the body");
        return section;
    }

    private static Table ATable()
    {
        var table = ASection().AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddRow().Cells[0].AddParagraph("in a cell");
        return table;
    }

    private static Chart AChart()
    {
        var chart = ASection().AddChart(ChartType.Line);
        chart.SeriesCollection.AddSeries().Add(1, 2);
        chart.XValues.AddXSeries().Add("one", "two");
        return chart;
    }

    private static HeaderFooter AHeader()
    {
        var header = new HeaderFooter();
        header.AddParagraph("in the header");
        return header;
    }
}
