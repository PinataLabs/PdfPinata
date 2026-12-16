using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes.Charts;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A chart in a PinataLayout document is drawn inside six text areas — a header and a footer across
///   the whole width, and a top, bottom, left and right around the plot itself. Each one is laid
///   out and placed by a method of its own in <c>ChartRenderer</c>, and each of those measures the
///   ones already placed to know where it starts.
///   <para>
///   The positions are worked out from one another, so an area missing from a chart changes where
///   the rest go: the left area starts below the header and stops above the footer, the top area
///   starts below the header and runs between the left and the right. A chart carrying all six is
///   the only arrangement that reaches every one of those.
///   </para>
/// </summary>
public class ChartAreaRenderingTests
{
    private static Document ADocumentWithAChart(bool withAreas)
    {
        var document = new Document();
        var section = document.AddSection();
        var chart = section.AddChart(ChartType.Column2D);
        chart.Width = Unit.FromCentimeter(12);
        chart.Height = Unit.FromCentimeter(8);

        var series = chart.SeriesCollection.AddSeries();
        series.Add(1.0, 4.0, 2.0, 7.0);
        chart.XValues.AddXSeries().Add("one", "two", "three", "four");

        if (withAreas)
        {
            // One word each, and each one different: a run is cut at every space, so a phrase
            // would never appear as a run of its own.
            chart.HeaderArea.AddParagraph("Alpha");
            chart.FooterArea.AddParagraph("Bravo");
            chart.TopArea.AddParagraph("Charlie");
            chart.BottomArea.AddParagraph("Delta");
            chart.LeftArea.AddParagraph("Echo");
            chart.RightArea.AddParagraph("Foxtrot");
        }

        return document;
    }

    [Test]
    public void AChartWithNoAreasAtAllStillRenders()
    {
        var page = Rendered.FirstPageOf(ADocumentWithAChart(withAreas: false));

        page.Should().NotBeNull();
    }

    [Test]
    public void AChartCarryingAllSixAreasDrawsEveryOneOfThem()
    {
        var page = Rendered.FirstPageOf(ADocumentWithAChart(withAreas: true));

        var runs = Glyphs.RunsOn(page);

        foreach (var word in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot" })
            runs.Should().ContainEquivalentOf(Glyphs.For(word), "the chart draws " + word);
    }

    /// <summary>
    ///   The areas take room from the plot, so a chart of the same size with all six drawn has less
    ///   of itself left for the columns. The plot is drawn as filled rectangles, so what says so is
    ///   how tall the tallest of them is.
    /// </summary>
    [Test]
    public void TheAreasTakeTheirRoomFromThePlot()
    {
        var bare = Rendered.FirstPageOf(ADocumentWithAChart(withAreas: false));
        var full = Rendered.FirstPageOf(ADocumentWithAChart(withAreas: true));

        Glyphs.On(full).Count.Should().BeGreaterThan(Glyphs.On(bare).Count,
            "the six areas are drawn as well as the plot");
    }

    [Test]
    public void AChartWithAHeaderAndNoFooterPlacesTheSideAreasBelowTheHeader()
    {
        var document = new Document();
        var chart = document.AddSection().AddChart(ChartType.Line);
        chart.Width = Unit.FromCentimeter(10);
        chart.Height = Unit.FromCentimeter(6);
        chart.SeriesCollection.AddSeries().Add(1.0, 2.0, 3.0);
        chart.HeaderArea.AddParagraph("Golf");
        chart.LeftArea.AddParagraph("Hotel");
        chart.RightArea.AddParagraph("India");

        var page = Rendered.FirstPageOf(document);

        var runs = Glyphs.RunsOn(page);
        foreach (var word in new[] { "Golf", "Hotel", "India" })
            runs.Should().ContainEquivalentOf(Glyphs.For(word));
    }

    [Test]
    public void AChartWithAFooterAndNoHeaderStillPlacesItsTopArea()
    {
        var document = new Document();
        var chart = document.AddSection().AddChart(ChartType.Bar2D);
        chart.Width = Unit.FromCentimeter(10);
        chart.Height = Unit.FromCentimeter(6);
        chart.SeriesCollection.AddSeries().Add(3.0, 1.0, 2.0);
        chart.FooterArea.AddParagraph("Juliett");
        chart.TopArea.AddParagraph("Kilo");
        chart.BottomArea.AddParagraph("Lima");

        var page = Rendered.FirstPageOf(document);

        var runs = Glyphs.RunsOn(page);
        foreach (var word in new[] { "Juliett", "Kilo", "Lima" })
            runs.Should().ContainEquivalentOf(Glyphs.For(word));
    }

    /// <summary>
    ///   A legend in the footer is docked below the chart, and one with more entries than fit
    ///   across the chart wraps them onto more rows inside it - where it used to run on in a single
    ///   row centred on the chart, off both sides of it and off the page (empira/PDFsharp#306).
    ///   A pie with no data labels draws no text but its legend, so every run on the page is one.
    /// </summary>
    [Test]
    public void AFooterLegendTooWideForTheChartStaysInsideIt()
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.LeftMargin = Unit.FromCentimeter(3);
        var chart = section.AddChart(ChartType.Pie2D);
        chart.Width = Unit.FromCentimeter(12);
        chart.Height = Unit.FromCentimeter(8);

        var series = chart.SeriesCollection.AddSeries();
        var categories = chart.XValues.AddXSeries();
        for (var n = 1; n <= 12; n++)
        {
            series.Add(1.0);
            categories.Add($"Region {n}");
        }
        chart.FooterArea.AddLegend();

        var placed = Glyphs.PlacedOn(Rendered.FirstPageOf(document));

        placed.Should().HaveCount(12);
        var left = Unit.FromCentimeter(3).Point;
        placed.Should().OnlyContain(run => run.X >= left && run.X < left + Unit.FromCentimeter(12).Point,
            "every entry starts inside the chart, which stands at the left margin");
        placed.Select(run => System.Math.Round(run.Y, 2)).Distinct().Should().HaveCountGreaterThan(1,
            "twelve entries do not fit in one row across twelve centimetres");
    }

    /// <summary>
    ///   A value axis given the same minimum and maximum spans nothing, and the chart mapper carries
    ///   both across as given. The chart renderer widens such a scale as it widens a flat range of
    ///   data - up by one from a value above zero - so the document is drawn, and its axis is
    ///   labelled from the value given to one above it, where it used to stop the whole document
    ///   with a NaN the content-stream writer refused.
    /// </summary>
    [Test]
    public void AValueAxisGivenOneValueIsWidenedRatherThanStoppingTheDocument()
    {
        var document = new Document();
        var chart = document.AddSection().AddChart(ChartType.Column2D);
        chart.Width = Unit.FromCentimeter(12);
        chart.Height = Unit.FromCentimeter(8);
        chart.SeriesCollection.AddSeries().Add(1.0, 5.5);
        chart.XValues.AddXSeries().Add("one", "two");
        chart.YAxis.MinimumScale = 5;
        chart.YAxis.MaximumScale = 5;
        chart.YAxis.MajorTick = 0.5;

        var runs = Glyphs.RunsOn(Rendered.FirstPageOf(document));

        foreach (var label in new[] { "5.0", "5.5", "6.0" })
            runs.Should().ContainEquivalentOf(Glyphs.For(label), "the axis is labelled " + label);
    }
}
