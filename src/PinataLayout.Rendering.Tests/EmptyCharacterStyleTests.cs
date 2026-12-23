using System;
using System.Collections.Generic;
using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes.Charts;
using PinataLayout.DocumentObjectModel.Visitors;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A character style that sets nothing adds nothing, so whatever names one is drawn as if it
///   named Normal.
/// </summary>
public class EmptyCharacterStyleTests
{
    private const string Empty = "X";
    private const string BasedOnEmpty = "Y";

    public static IEnumerable<Func<(string what, Action<Section, string> add)>> Named()
    {
        yield return () => ("paragraph", (section, style) => section.AddParagraph("text", style));
        yield return () => ("table", (section, style) => AddTable(section).Style = style);
        yield return () => ("cell", (section, style) => AddTable(section)[0, 0].Style = style);
        yield return () => ("header", (section, style) =>
        {
            section.Headers.Primary.Style = style;
            section.Headers.Primary.AddParagraph("text").Style = style;
        });
        yield return () => ("footer", (section, style) =>
        {
            section.Footers.Primary.Style = style;
            section.Footers.Primary.AddParagraph("text").Style = style;
        });
        yield return () => ("formatted text", (section, style) => section.AddParagraph().AddFormattedText("text", style));
        yield return () => ("chart", (section, style) => AddChart(section).Style = style);
        yield return () => ("chart text area", (section, style) =>
        {
            var area = AddChart(section).HeaderArea;
            area.Style = style;
            area.AddParagraph("title");
        });
        yield return () => ("chart axis title", (section, style) =>
        {
            var title = AddChart(section).XAxis.Title;
            title.Caption = "title";
            title.Style = style;
        });
        yield return () => ("chart tick labels", (section, style) =>
        {
            var chart = AddChart(section);
            chart.YAxis.TickLabels.Style = style;
        });
        yield return () => ("chart legend", (section, style) => AddChart(section).RightArea.AddLegend().Style = style);
    }

    [Test]
    [MethodDataSource(nameof(Named))]
    public void ItIsDrawnAsNormalIs(string what, Action<Section, string> add)
    {
        var expected = ContentOf(add, "Normal", _ => { });

        foreach (var style in new[] { Empty, BasedOnEmpty, Style.DefaultParagraphFontName })
        {
            ContentOf(add, style, _ => { }).Should().Be(expected, "{0} names {1}", what, style);
            ContentOf(add, style, styles => _ = styles[style].Font).Should().Be(expected, "{0} names {1}, its Font read", what, style);
            ContentOf(add, style, styles => _ = styles[style].ParagraphFormat).Should().Be(expected, "{0} names {1}, its ParagraphFormat read", what, style);
        }
    }

    [Test]
    [Arguments("Header")]
    [Arguments("Footer")]
    [Arguments("Footnote")]
    public void OneInPlaceOfABuiltInStyleIsDrawnAsNormalWhereNothingNamesIt(string name)
    {
        ContentWith(name, (styles, style) => styles.Add(new Style(style, Style.DefaultParagraphFontName)))
            .Should().Be(ContentWith(name, (styles, style) => styles.Add(new Style(style, "Normal"))));
    }

    private static string ContentWith(string name, Action<Styles, string> replace)
    {
        var document = new Document();
        replace(document.Styles, name);
        var section = document.AddSection();
        var paragraph = section.AddParagraph("body");
        if (name == "Header")
            section.Headers.Primary.AddParagraph("text");
        else if (name == "Footer")
            section.Footers.Primary.AddParagraph("text");
        else
            paragraph.AddFootnote("text");
        return Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(document)));
    }

    [Test]
    public void AChartNamingNoExistingStyleIsDrawnInTheInvalidStyle()
    {
        static void Add(Section section, string style) => AddChart(section).Style = style;

        ContentOf(Add, "NoSuchStyle", _ => { }).Should().Be(ContentOf(Add, "InvalidStyleName", _ => { }));
    }

    [Test]
    public void FlatteningTwiceGivesTheSameAndWritesIntoNeitherStyle()
    {
        var document = DocumentWith((section, style) => section.AddParagraph("text", style), Empty, _ => { });
        var normalBefore = document.Styles.Normal.ParagraphFormat.Clone();
        var paragraph = document.LastSection.LastParagraph;

        new PdfFlattenVisitor().Visit(document);
        var once = paragraph.Format.Clone();
        new PdfFlattenVisitor().Visit(document);

        paragraph.Format.Should().BeEquivalentTo(once, Settings);
        document.Styles.Normal.ParagraphFormat.Should().BeEquivalentTo(normalBefore, Settings);
        document.Styles[Empty].IsNull("ParagraphFormat").Should().BeTrue();
        paragraph.Format.Font.Size = 40;
        document.Styles.Normal.Font.Size.Point.Should().Be(10);
    }

    private static AwesomeAssertions.Equivalency.EquivalencyOptions<ParagraphFormat> Settings(
        AwesomeAssertions.Equivalency.EquivalencyOptions<ParagraphFormat> options) => options
        .Including(format => format.Alignment)
        .Including(format => format.LineSpacing)
        .Including(format => format.SpaceBefore)
        .Including(format => format.LeftIndent)
        .Including(format => format.Font.Name)
        .Including(format => format.Font.Size)
        .Including(format => format.Font.Color);

    private static string ContentOf(Action<Section, string> add, string style, Action<Styles> read) =>
        Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(DocumentWith(add, style, read))));

    private static Document DocumentWith(Action<Section, string> add, string style, Action<Styles> read)
    {
        var document = new Document();
        document.AddStyle(Empty, Style.DefaultParagraphFontName);
        document.AddStyle(BasedOnEmpty, Empty);
        read(document.Styles);
        add(document.AddSection(), style);
        return document;
    }

    private static DocumentObjectModel.Tables.Table AddTable(Section section)
    {
        var table = section.AddTable();
        table.AddColumn("5cm");
        table.AddRow().Cells[0].AddParagraph("text");
        return table;
    }

    private static Chart AddChart(Section section)
    {
        var chart = section.AddChart(ChartType.Column2D);
        chart.Width = "10cm";
        chart.Height = "6cm";
        chart.SeriesCollection.AddSeries().Add(1, 2, 3);
        chart.XValues.AddXSeries().Add("a", "b", "c");
        return chart;
    }
}
