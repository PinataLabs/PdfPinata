using System;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Gradients through a list of stops, which are stitching functions in the file, rendered here and
/// by Ghostscript and compared.
/// </summary>
[Rasterizing]
public class GradientStopFidelityTests
{
    private static readonly XGradientStop[] Stops =
    [
        new(XColors.Red, 0.1), new(XColors.Yellow, 0.3), new(XColors.Blue, 0.3),
        new(XColors.White, 0.7), new(XColors.Black, 0.9)
    ];

    private static readonly XGradientStop[] EdgesAtTheEnds =
    [
        new(XColors.Lime, 0), new(XColors.Red, 0), new(XColors.Blue, 1), new(XColors.Black, 1)
    ];

    private static readonly XGradientStop[] Fading =
    [
        new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Lime), 0.3), new(XColors.Blue, 0.6),
        new(XColor.FromArgb(64, XColors.Black), 1)
    ];

    [Test]
    public void GradientsThroughStopsOfDifferentAlpha() =>
        Fidelity.Of(Faded(), nameof(GradientsThroughStopsOfDifferentAlpha), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.003);

    private static PdfDocument Faded()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 100;
        using var gfx = XGraphics.FromPdfPage(page);

        gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 200, 100);
        var band = new XRect(10, 10, 180, 30);
        gfx.DrawRectangle(new XLinearGradientBrush(band, Fading, XLinearGradientMode.Horizontal), band);
        gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(100, 70), 0, 25, Fading), 75, 45, 50, 50);
        return document;
    }

    [Test]
    public void LinearAndRadialGradientsThroughAListOfStops() =>
        Fidelity.Of(Drawn(), nameof(LinearAndRadialGradientsThroughAListOfStops), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.003);

    [Test]
    public void RepeatingGradients() =>
        Fidelity.Of(Repeated(), nameof(RepeatingGradients), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.75, shareOverThreshold: 0.005);

    // Every period starts with a hard edge, where the two rasterizers put a row of pixels on
    // different sides, hence the larger share than the tests above allow.
    private static PdfDocument Repeated()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;
        using var gfx = XGraphics.FromPdfPage(page);

        gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 200, 150);
        gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(10, 0), new XPoint(70, 20), Fading) { Repeat = true },
            10, 10, 180, 40);
        gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(100, 105), 5, 20, Stops) { Repeat = true },
            60, 65, 80, 80);
        return document;
    }

    [Test]
    [Arguments(80, false, false)]
    [Arguments(80, true, false)]
    [Arguments(200, false, false)]
    [Arguments(200, true, false)]
    [Arguments(258, false, false)]
    [Arguments(258, true, false)]
    [Arguments(400, false, false)]
    [Arguments(400, true, false)]
    [Arguments(80, false, true)]
    [Arguments(80, true, true)]
    [Arguments(200, false, true)]
    [Arguments(200, true, true)]
    [Arguments(258, false, true)]
    [Arguments(258, true, true)]
    [Arguments(400, false, true)]
    [Arguments(400, true, true)]
    public void AGradientOfManyStops(int count, bool hard, bool radial) =>
        ShouldMatch(OnAStrip(4000, strip => radial
                ? new XRadialGradientBrush(new XPoint(0, 10), 0, strip, ManyStops(count, hard))
                : new XLinearGradientBrush(new XPoint(0, 0), new XPoint(strip, 0), ManyStops(count, hard))),
            $"{nameof(AGradientOfManyStops)}-{count}-{hard}-{radial}", 1, 0.002);

    // The device draws a thousand periods from a table of 65,536 colours, which blurs a hard edge
    // over a sixty-fifth of a period. Ghostscript draws a radial shading in rings, each up to a
    // pixel out: measured against the colours worked out by hand, it is the further off of the two.
    [Test]
    [Arguments(100, false, 0.5, 0.002)]
    [Arguments(100, true, 0.5, 0.002)]
    [Arguments(995, false, 3, 0.02)]
    [Arguments(995, true, 5.5, 0.03)]
    public void AGradientOfManyRepeats(int periods, bool radial, double meanChannelDifference, double shareOverThreshold)
    {
        XGradientStop[] period = [new(XColors.Red, 0), new(XColors.Yellow, 0.5), new(XColors.Blue, 0.5), new(XColors.White, 1)];
        ShouldMatch(OnAStrip(7000, strip => radial
                ? new XRadialGradientBrush(new XPoint(0, 10), 0, strip / periods, period) { Repeat = true }
                : new XLinearGradientBrush(new XPoint(0, 0), new XPoint(strip / periods, 0), period) { Repeat = true }),
            $"{nameof(AGradientOfManyRepeats)}-{periods}-{radial}", meanChannelDifference, shareOverThreshold);
    }

    private static void ShouldMatch(PdfDocument document, string name, double meanChannelDifference, double shareOverThreshold)
    {
        using (var bitmap = new SKBitmap(8, 8))
        using (var canvas = new SKCanvas(bitmap))
            Saved.Open(Saved.Bytes(document)).Pages[0].Render(canvas).Diagnostics.Should().BeEmpty();

        Fidelity.Of(document, name, new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference, shareOverThreshold);
    }

    // Colours far from their neighbours, so that a stop that is lost or moved shows.
    private static XGradientStop[] ManyStops(int count, bool hard)
    {
        XColor[] colors = [XColors.Red, XColors.Yellow, XColors.Blue, XColors.White, XColors.Green, XColors.Black];
        var stops = new XGradientStop[count];
        for (var index = 0; index < count; index++)
        {
            stops[index] = hard
                ? new XGradientStop(colors[index / 2 % colors.Length], (double)((index + 1) / 2) / (count / 2))
                : new XGradientStop(colors[index % colors.Length], (double)index / (count - 1));
        }

        return stops;
    }

    // A page as long as the gradient, so that each stripe is a few pixels wide, and no higher than
    // it has to be.
    private static PdfDocument OnAStrip(double length, Func<double, XBrush> brush)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = length;
        page.Height = 20;
        using var gfx = XGraphics.FromPdfPage(page);
        gfx.DrawRectangle(brush(length), 0, 0, length, 20);
        return document;
    }

    private static PdfDocument Drawn()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 150;
        using var gfx = XGraphics.FromPdfPage(page);

        var band = new XRect(10, 10, 180, 30);
        gfx.DrawRectangle(new XLinearGradientBrush(band, Stops, XLinearGradientMode.Horizontal), band);

        gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(60, 0), new XPoint(140, 0), EdgesAtTheEnds)
        {
            ExtendLeft = true,
            ExtendRight = true
        }, 10, 50, 180, 30);

        gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(100, 115), 0, 30, Stops), 70, 85, 60, 60);
        return document;
    }
}
