using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That a repeating gradient goes through the stretch between its first and last stop over and
///   over, in both directions and wherever it is painted.
/// </summary>
[Rasterizing]
public sealed class GradientRepeatRenderingTests : IDisposable
{
    private const string OutDir = "Out/GradientRepeat";

    private readonly Rasterizations _rasterized = new(OutDir);

    public void Dispose() => _rasterized.Dispose();

    // Comes back to its first colour, so that a seam between two periods would show.
    private static readonly XGradientStop[] Smooth =
    [
        new(XColors.Red, 0), new(XColors.Blue, 0.5), new(XColors.Red, 1)
    ];

    private static readonly XGradientStop[] TwoColours = [new(XColors.Red, 0), new(XColors.Blue, 1)];

    private static readonly XColor Faded = XColor.FromArgb(0, XColors.Blue);

    private static readonly XRect Band = new(50, 100, 500, 40);
    private static readonly XPoint Centre = new(300, 400);

    [Test, GoldenImage]
    public void ALinearGradientRepeatsBeforeAndAfterItsAxis()
    {
        var page = Rasterize("linear", gfx => gfx.DrawRectangle(Along(Smooth, 250, 350), Band));

        // The periods run from 50 to 150, then on to 550; the axis itself is the third of them.
        foreach (var start in new[] { 50, 250, 450 })
        {
            ShouldBeNear(Across(page, start + 1), (250, 0, 5));
            ShouldBeNear(Across(page, start + 25), (128, 0, 128));
            ShouldBeNear(Across(page, start + 50), (0, 0, 255));
            ShouldBeNear(Across(page, start + 75), (128, 0, 128));
            ShouldBeNear(Across(page, start + 98), (250, 0, 5));
        }
    }

    [Test, GoldenImage]
    public void ThereIsNoSeamWhereOnePeriodMeetsTheNext()
    {
        var page = Rasterize("seamless", gfx => gfx.DrawRectangle(Along(Smooth, 250, 350), Band));

        var last = Across(page, 51);
        for (var x = 52; x < 549; x++)
        {
            var colour = Across(page, x);
            Math.Abs(colour.R - last.R).Should().BeLessThan(12, "nothing jumps at {0}", x);
            colour.G.Should().BeLessThan(12, "and nothing is left unpainted at {0}", x);
            last = colour;
        }
    }

    [Test, GoldenImage]
    public void ThePeriodRunsFromTheFirstStopToTheLastNotFromNoughtToOne()
    {
        // Stops at a quarter and three quarters of a 200 point axis: a period of 100 from 150.
        var page = Rasterize("inner_period", gfx => gfx.DrawRectangle(
            Along([new(XColors.Red, 0.25), new(XColors.Blue, 0.75)], 100, 300), Band));

        foreach (var start in new[] { 50, 250, 450 })
        {
            ShouldBeNear(Across(page, start + 2), (250, 0, 5));
            ShouldBeNear(Across(page, start + 50), (128, 0, 128));
            ShouldBeNear(Across(page, start + 97), (5, 0, 250));
        }
    }

    [Test, GoldenImage]
    public void AListOfManyStopsRepeatsWhole()
    {
        var stops = new XGradientStop[40];
        for (var stripe = 0; stripe < 20; stripe++)
        {
            var colour = stripe % 2 == 0 ? XColors.Lime : XColors.Blue;
            stops[2 * stripe] = new XGradientStop(colour, stripe / 20.0);
            stops[2 * stripe + 1] = new XGradientStop(colour, (stripe + 1) / 20.0);
        }

        // Stripes of 5 points, a period of 100.
        var page = Rasterize("stripes", gfx => gfx.DrawRectangle(Along(stops, 250, 350), Band));

        for (var x = 52; x < 548; x += 5)
            Across(page, x).Should().Be((x - 50) / 5 % 2 == 0 ? (0, 255, 0) : (0, 0, 255), "at {0}", x);
    }

    [Test, GoldenImage]
    public void ARadialGradientRepeatsOutToTheCorners()
    {
        var page = Rasterize("radial", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(Centre, 0, 40, Smooth) { Repeat = true }, 0, 200, 595, 400));

        // The first, a middle and a last ring, as far out as the page goes to the side.
        foreach (var start in new[] { 0, 120, 240 })
        {
            ShouldBeNear(Rgb(At(page, Centre.X + start + 10, Centre.Y)), (128, 0, 128));
            ShouldBeNear(Rgb(At(page, Centre.X + start + 20, Centre.Y)), (0, 0, 255));
        }

        At(page, 2, 202).G.Should().BeLessThan(12, "the corner is painted");
        At(page, 592, 597).G.Should().BeLessThan(12, "and so is the opposite one");
    }

    [Test, GoldenImage]
    public void ARingGradientRepeatsInwardsAsFarAsItsCentre()
    {
        // A period of 40 starting at a radius of 50: the centre is three quarters into one.
        var page = Rasterize("radial_inwards", gfx => gfx.DrawEllipse(
            new XRadialGradientBrush(Centre, 50, 90, Smooth) { Repeat = true },
            Centre.X - 150, Centre.Y - 150, 300, 300));

        ShouldBeNear(Rgb(At(page, Centre.X, Centre.Y)), (128, 0, 128));
        ShouldBeNear(Rgb(At(page, Centre.X + 10, Centre.Y)), (250, 0, 5));
        ShouldBeNear(Rgb(At(page, Centre.X + 30, Centre.Y)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, Centre.X + 50, Centre.Y)), (250, 0, 5));
        ShouldBeNear(Rgb(At(page, Centre.X + 110, Centre.Y)), (0, 0, 255));
    }

    [Test, GoldenImage]
    public void ARadialGradientWithTwoCentresRepeatsItsNestedCircles()
    {
        // Circle s has its centre at 260 + 30s and radius 60s.
        var page = Rasterize("radial_two_centres", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(260, 400), new XPoint(290, 400), 0, 60, Smooth) { Repeat = true },
            0, 200, 595, 400));

        // To the right a period is 90 points long, to the left 30.
        ShouldBeNear(Rgb(At(page, 260 + 45, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 260 + 225, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 260 - 75, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 260 - 225, 400)), (0, 0, 255));
    }

    [Test, GoldenImage]
    public void CirclesThatDoNotNestRepeatAlongTheirConeAndPaintNothingOutsideIt()
    {
        // Circle s has its centre at 100 + 40s and radius 10 + 10s: the cone opens to the right
        // from x 60. A point on its axis is on two circles, and the later one, whose left edge
        // it is, paints it: s = (x - 90) / 30.
        var page = Rasterize("cone", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(100, 400), new XPoint(140, 400), 10, 20, Smooth) { Repeat = true },
            0, 200, 595, 400));

        ShouldBeNear(Rgb(At(page, 105, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 405, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 555, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 100, 300)), (255, 255, 255));
    }

    [Test, GoldenImage]
    [Arguments("corner", 0.3)]
    [Arguments("side", 0.3)]
    [Arguments("corner", 1d)]
    public void CirclesThatOpenAwayFromTheShapeLeaveItBlank(string place, double slope)
    {
        var document = new PdfDocument();
        for (var angle = 0; angle < 360; angle += 23)
        {
            using var gfx = XGraphics.FromPdfPage(APage(document));
            gfx.RotateAtTransform(angle, new XPoint(250, 350));
            gfx.DrawRectangle(GradientRepeatTests.ConeAt(place, slope, 50, shrinking: angle % 2 == 1),
                GradientRepeatTests.ConeShape);
        }

        // The apex is a point of the shape, so the pixels it is on may be painted.
        var painted = _rasterized.Of(document, $"away_{place}_{slope}")
            .Select(page => Count(page, c => c is not { R: 255, G: 255, B: 255 })).ToArray();
        painted.Should().OnlyContain(pixels => pixels <= 4);
    }

    [Test, GoldenImage]
    public void AConeThatOpensIntoTheShapeFromItsCornerIsPaintedUpToItsApex()
    {
        // Circle s has its centre 400 s along the diagonal and radius 200 s, so a point of the
        // diagonal is painted by the circle whose near side it is on, and the shape is well within
        // the first period.
        var along = Math.Sqrt(0.5);
        var page = Rasterize("into_corner", gfx => gfx.DrawRectangle(new XRadialGradientBrush(new XPoint(200, 300),
            new XPoint(200 + 400 * along, 300 + 400 * along), 0, 200, TwoColours) { Repeat = true }, 200, 300, 80, 80));

        foreach (var (distance, red) in new[] { (4, 250), (50, 191), (100, 128) })
            ShouldBeNear(Rgb(At(page, 200 + distance * along, 300 + distance * along)), (red, 0, 255 - red));
        ShouldBeNear(Rgb(At(page, 278, 302)), (255, 255, 255));
    }

    [Test, GoldenImage]
    public void RingsAboutAFarCentreAreCountedOnlyWhereTheShapeIs()
    {
        // Some 2,000 periods of 10 points from the centre, and two across the square.
        var page = Rasterize("far_centre", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(-20000, 420), 0, 10, Smooth) { Repeat = true },
            100, 410, 20, 20));

        ShouldBeNear(Rgb(At(page, 105, 420)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 110, 420)), (250, 0, 5));
    }

    [Test, GoldenImage]
    public void CirclesThatTouchAreTheAverageWhereTheShapeReachesTheirCommonTangent()
    {
        // Every circle touches x = 100 at y 400, so the periods get thinner without end towards it.
        var page = Rasterize("touching", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(100, 400), new XPoint(110, 400), 0, 10, Smooth) { Repeat = true },
            90, 410, 20, 10));

        ShouldBeNear(Rgb(At(page, 101, 415)), (128, 0, 128));
        ShouldBeNear(Rgb(At(page, 108, 415)), (128, 0, 128));
        ShouldBeNear(Rgb(At(page, 95, 415)), (255, 255, 255));
    }

    [Test, GoldenImage]
    public void CirclesThatTouchRepeatWhereTheShapeKeepsAwayFromTheirCommonTangent()
    {
        // On the axis circle s reaches x = 100 + 20s.
        var page = Rasterize("touching_away", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(100, 400), new XPoint(110, 400), 0, 10, Smooth) { Repeat = true },
            150, 380, 60, 40));

        ShouldBeNear(Rgb(At(page, 170, 400)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 190, 400)), (0, 0, 255));
    }

    [Test, GoldenImage]
    public void ACornerOnThePointWhereCirclesTouchStillHasItsRepeats()
    {
        // Every circle passes through (100, 400), the corner of the square. On the diagonal from
        // there, circle s reaches 20 s along each axis.
        var page = Rasterize("touching_corner", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(100, 400), new XPoint(110, 410), 0, Math.Sqrt(200), Smooth)
                { Repeat = true },
            100, 400, 100, 100));

        ShouldBeNear(Rgb(At(page, 110, 410)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 120, 420)), (250, 0, 5));
        ShouldBeNear(Rgb(At(page, 190, 490)), (0, 0, 255));
    }

    [Test, GoldenImage]
    public void CirclesThatTouchRepeatWhenTheirNumbersAreNotExactInBinary()
    {
        // 120.3 - 100.1 is not quite 20.2. On the axis circle s reaches 100.1 + 40.4 s.
        var page = Rasterize("touching_decimal", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(100.1, 400), new XPoint(120.3, 400), 0, 20.2, TwoColours)
                { Repeat = true },
            130, 380, 60, 40));

        ShouldBeNear(Rgb(At(page, 150.6, 400)), (191, 0, 64));
        ShouldBeNear(Rgb(At(page, 170.8, 400)), (64, 0, 191));
    }

    [Test, GoldenImage]
    [Arguments("points", 0.00001, 0)]
    [Arguments("radii_in_binary", 0.3, 0.1 + 0.2)]
    [Arguments("radii_close", 20, 20.001)]
    public void NearlyEqualPointsOrCirclesPaintTheAverageEverywhere(string kind, double first, double second)
    {
        XBaseGradientBrush brush = kind == "points"
            ? new XLinearGradientBrush(new XPoint(300, 400), new XPoint(300 + first, 400), TwoColours)
            : new XRadialGradientBrush(Centre, Centre, first, second, TwoColours);
        brush.Repeat = true;

        var page = Rasterize("nearly_" + kind, gfx => gfx.DrawRectangle(brush, 50, 300, 500, 200));

        foreach (var (x, y) in new[] { (60, 310), (300, 400), (310, 400), (540, 490), (450, 350) })
            ShouldBeNear(Rgb(At(page, x, y)), (128, 0, 128));
    }

    [Test, GoldenImage]
    public void EqualCirclesOnNearlyOneCentrePaintOnlyTheirStrip()
    {
        // The circles slide along y = 400, so they cover the strip from 380 to 420 and no more.
        var page = Rasterize("nearly_strip", gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(Centre, new XPoint(300.00001, 400), 20, 20, TwoColours) { Repeat = true },
            50, 300, 500, 200));

        ShouldBeNear(Rgb(At(page, 60, 400)), (128, 0, 128));
        ShouldBeNear(Rgb(At(page, 540, 390)), (128, 0, 128));
        ShouldBeNear(Rgb(At(page, 300, 330)), (255, 255, 255));
        ShouldBeNear(Rgb(At(page, 300, 470)), (255, 255, 255));
    }

    [Test, GoldenImage]
    public void ShortStripesDoNotDriftAlongALongAxis()
    {
        // CSS "red 0 1.5px, blue 1.5px 3px" down the page: a period of 3 points on an axis of 842.
        var period = 3.0 / 842;
        var page = Rasterize("drift", gfx => gfx.DrawRectangle(new XLinearGradientBrush(
            new XPoint(0, 0), new XPoint(0, 842), (XGradientStop[])
            [
                new(XColors.Red, 0), new(XColors.Red, period / 2),
                new(XColors.Blue, period / 2), new(XColors.Blue, period)
            ]) { Repeat = true }, 0, 0, 595, 842));

        // The middle of every stripe in the last quarter of the page.
        using var pixels = page.GetPixels();
        for (var y = 632.75; y < 840; y += 1.5)
        {
            var at = (int)(y * page.Height / 842.0);
            ShouldBeNear(Rgb(pixels.GetPixel(100, at).ToColor()), y % 3 < 1.5 ? (255, 0, 0) : (0, 0, 255));
        }
    }

    [Test, GoldenImage]
    [Arguments(false)]
    [Arguments(true)]
    public void TwoPointsInOnePlaceAreTheAverageWhetherExtendedOrNot(bool extend)
    {
        var point = new XPoint(200, 0);
        var page = Rasterize("one_point_" + extend, gfx => gfx.DrawRectangle(
            new XLinearGradientBrush(point, point, TwoColours) { Repeat = true, ExtendRight = extend }, Band));

        foreach (var x in new[] { 52, 300, 548 })
            ShouldBeNear(Across(page, x), (128, 0, 128));
    }

    [Test, GoldenImage]
    [Arguments(false)]
    [Arguments(true)]
    public void TwoCirclesThatAreOneAreTheAverageWhetherExtendedOrNot(bool extend)
    {
        var page = Rasterize("one_circle_" + extend, gfx => gfx.DrawRectangle(
            new XRadialGradientBrush(new XPoint(300, 120), 20, 20, TwoColours)
                { Repeat = true, ExtendRight = extend }, Band));

        foreach (var x in new[] { 52, 300, 548 })
            ShouldBeNear(Across(page, x), (128, 0, 128));
    }

    [Test, GoldenImage]
    public void ADrawThatFailsLeavesNothingOfItsShapeBehind()
    {
        var page = Rasterize("failed_draw", gfx =>
        {
            try
            {
                gfx.DrawRectangle(new XPen(XColors.Red, 2) { DashPattern = [double.NaN, 1] }, 0, 0, 10, 10);
            }
            catch (InvalidOperationException)
            {
                // The pen is refused part of the way through being realized.
            }

            gfx.DrawString("IIII", new XFont("Liberation Sans", 100, XFontStyle.Bold), Along(Smooth, 0, 40),
                300, 300);
        });

        Count(page, new XRect(300, 220, 120, 90), c => c.B > 200 && c.R < 60).Should().BeGreaterThan(200);
    }

    [Test, GoldenImage]
    public void APenAndTextArePaintedFarFromTheAxis()
    {
        var brush = Along([new(XColors.Red, 0), new(XColors.Red, 1)], 10, 20);
        var page = Rasterize("pen_and_text", gfx =>
        {
            gfx.DrawLine(new XPen(brush, 30), 400, 700, 580, 700);
            gfx.DrawString("IIII", new XFont("Liberation Sans", 100, XFontStyle.Bold), brush, 400, 300);
        });

        ShouldBeNear(Rgb(At(page, 578, 712)), (255, 0, 0));
        Count(page, new XRect(400, 220, 120, 90), c => c.R > 200 && c.G < 60 && c.B < 60).Should().BeGreaterThan(1000);
    }

    [Test, GoldenImage]
    public void TheWholeOfAFormIsCoveredAtWhateverSizeItIsDrawn()
    {
        var page = Rasterize("form", gfx =>
        {
            var form = new XForm(gfx.PdfPage.Owner, new XSize(100, 20));
            using (var inner = XGraphics.FromForm(form))
                inner.DrawRectangle(Along(Smooth, 0, 20), 0, 0, 100, 20);
            gfx.DrawImage(form, 50, 100, 500, 100);
        });

        // Five periods of the form, each drawn five times its size.
        foreach (var start in new[] { 50, 250, 450 })
            ShouldBeNear(Rgb(At(page, start + 50, 190)), (0, 0, 255));
    }

    [Test, GoldenImage]
    public void TheTransformOfTheGraphicsAndOfTheBrushAreAllowedForInWhatIsCovered()
    {
        var page = Rasterize("transformed", gfx =>
        {
            gfx.RotateAtTransform(30, Centre);
            gfx.ScaleAtTransform(0.5, 0.5, Centre);
            var brush = Along(Smooth, 0, 20);
            brush.ScaleTransform(2, 1);
            gfx.DrawRectangle(brush, -1000, -1000, 3000, 3000);
        });

        foreach (var (x, y) in new[] { (2, 2), (592, 2), (2, 839), (592, 839), (297, 420) })
            At(page, x, y).G.Should().BeLessThan(12, "({0}, {1}) is painted", x, y);
    }

    [Test, GoldenImage]
    public void TheBleedOfATrimmedPageIsCovered()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        page.TrimMargins.All = XUnit.FromPoint(20);
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawRectangle(Along(Smooth, 0, 40), -20, -20, 635, 882);

        var image = _rasterized.FirstPageOf(document, "bleed");

        // Marks of 5 mm, 14.17 points, then the 20 of bleed: the sheet is 663.35 by 910.35.
        using var pixels = image.GetPixels();
        foreach (var (x, y) in new[] { (639.0, 455.0), (332.0, 886.0), (24.0, 455.0), (332.0, 24.0) })
        {
            var at = (int)(x * image.Width / 663.35);
            var down = (int)(y * image.Height / 910.35);
            pixels.GetPixel(at, down).ToColor().G.Should().BeLessThan(12, "({0}, {1}) is painted", x, y);
        }
    }

    [Test, GoldenImage]
    public void TheAlphaRepeatsWithTheColour()
    {
        var page = Rasterize("alpha", gfx =>
        {
            gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 595, 842);
            gfx.DrawRectangle(Along([new(XColors.Blue, 0), new(Faded, 1)], 250, 350), Band);
        });

        foreach (var start in new[] { 50, 250, 450 })
        {
            ShouldBeNear(Across(page, start + 1), (4, 4, 251));
            ShouldBeNear(Across(page, start + 50), (128, 128, 128));
            ShouldBeNear(Across(page, start + 98), (251, 251, 4));
        }
    }

    [Test, GoldenImage]
    public void APeriodOfNoLengthIsTheAverageOfTheColours()
    {
        var page = Rasterize("no_period", gfx => gfx.DrawRectangle(
            Along([new(XColors.Red, 0.5), new(XColors.Blue, 0.5)], 250, 350), Band));

        foreach (var x in new[] { 52, 300, 548 })
            ShouldBeNear(Across(page, x), (128, 0, 128));
    }

    [Test, GoldenImage]
    public void AnAverageCountsAColourForAsMuchAsItShows()
    {
        var page = Rasterize("average_alpha", gfx =>
        {
            gfx.DrawRectangle(XBrushes.White, 0, 0, 595, 842);
            gfx.DrawRectangle(Along([new(XColors.Red, 0), new(Faded, 0)], 250, 350), Band);
        });

        // Half as opaque on average. More of the red shows than of the blue it turns into as it
        // fades: two thirds to one, over white.
        ShouldBeNear(Across(page, 300), (213, 128, 170));
    }

    [Test, GoldenImage]
    public void APeriodTooShortToWriteIsTheAverageOfTheColours()
    {
        var document = Document(gfx => gfx.DrawRectangle(Along(
            [new(XColors.Red, 0), new(XColors.Blue, 1)], 250, 250.001), Band));

        ShouldBeSmall(document);
        var page = _rasterized.FirstPageOf(document, "too_short");

        foreach (var x in new[] { 52, 300, 548 })
            ShouldBeNear(Across(page, x), (128, 0, 128));
    }

    [Test, GoldenImage]
    public void TheShortestPeriodsThatFitAreStillDrawn()
    {
        // 0.6 points along a band 500 long: some 830 periods.
        var document = Document(gfx => gfx.DrawRectangle(Along(
            [new(XColors.Red, 0), new(XColors.Red, 1)], 250, 250.6), Band));

        var length = Size(document);
        length.Should().BeGreaterThan(10000).And.BeLessThan(40000, "each repeat costs a few bytes");
        var page = _rasterized.FirstPageOf(document, "many");

        ShouldBeNear(Across(page, 52), (255, 0, 0));
        ShouldBeNear(Across(page, 548), (255, 0, 0));
    }

    [Test, GoldenImage]
    public void OnlyWhatTheShapeNeedsIsWritten()
    {
        // 2 points a period: some 25 across the square, and 300 across the page.
        var document = Document(gfx => gfx.DrawRectangle(Along(Smooth, 0, 2), 100, 100, 50, 50));

        Size(document).Should().BeLessThan(3500);
    }

    [Test, GoldenImage]
    public void TheRepeatsReachAsFarAsAWideStrokeDoes()
    {
        var page = Rasterize("wide_stroke", gfx => gfx.DrawLines(
            new XPen(Along(Smooth, 0, 40), 100), (XPoint[])[new(300, 600), new(310, 700)]));

        ShouldBeNear(Rgb(At(page, 260, 640)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 340, 660)), (0, 0, 255));
    }

    [Test, GoldenImage]
    public void TheRepeatsReachEveryShapeAPathHolds()
    {
        var page = Rasterize("path", gfx =>
        {
            var path = new XGraphicsPath();
            path.AddRectangle(100, 400, 60, 60);
            path.AddEllipse(440, 400, 60, 60);
            gfx.DrawPath(Along(Smooth, 0, 40), path);
        });

        ShouldBeNear(Rgb(At(page, 140, 430)), (0, 0, 255));
        ShouldBeNear(Rgb(At(page, 460, 430)), (0, 0, 255));
    }

    [Test, GoldenImage]
    [Arguments("group", true)]
    [Arguments("nested", false)]
    [Arguments("mask", true)]
    [Arguments("form", false)]
    public void ARepeatInAScopeIsDrawnAsItIsOutsideOne(string scope, bool translucent)
    {
        var document = new PdfDocument();
        foreach (var scoped in new[] { false, true })
        {
            var form = new XForm(document, new XSize(595, 842));
            var page = APage(document);
            using (var gfx = scope == "form" ? XGraphics.FromForm(form) : XGraphics.FromPdfPage(page))
            {
                Turn(gfx);
                if (!scoped)
                    DrawRipple(gfx, translucent);
                else if (scope == "mask")
                {
                    XSoftMask mask;
                    using (gfx.BeginSoftMask(Everywhere, XSoftMaskKind.Alpha, out mask))
                        gfx.DrawRectangle(XBrushes.Black, Everywhere);
                    using (gfx.ApplySoftMask(mask))
                        DrawRipple(gfx, translucent);
                }
                else
                {
                    using (gfx.BeginTransparencyGroup(Everywhere))
                    {
                        if (scope == "nested")
                        {
                            gfx.RotateTransform(33);
                            using (gfx.BeginTransparencyGroup(Everywhere))
                            {
                                gfx.RotateTransform(-33);
                                DrawRipple(gfx, translucent);
                            }
                        }
                        else
                            DrawRipple(gfx, translucent);
                    }
                }
            }

            if (scope == "form")
            {
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawImage(form, 0, 0, 595, 842);
            }
        }

        var pages = _rasterized.Of(document, $"scope_{scope}_{translucent}");
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    [Test, GoldenImage]
    public void ARepeatInAMaskRecordedOnASmallPageFillsALargerOne()
    {
        var document = new PdfDocument();
        foreach (var small in new[] { false, true })
        {
            var recordedOn = APage(document);
            if (small)
            {
                recordedOn.Width = 200;
                recordedOn.Height = 150;
            }

            XSoftMask mask;
            using (var gfx = XGraphics.FromPdfPage(recordedOn))
            {
                Turn(gfx);
                using (gfx.BeginSoftMask(Everywhere, XSoftMaskKind.Luminosity, out mask))
                    DrawRipple(gfx, translucent: true);
            }

            using (var gfx = XGraphics.FromPdfPage(APage(document)))
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Black, 0, 0, 595, 842);
        }

        var pages = _rasterized.Of(document, "larger_page");
        ShouldBeOnePicture(pages[1], pages[3]);
    }

    [Test, GoldenImage]
    public void ARepeatInAGroupOnATurnedPageIsDrawnAsOnOneThatIsNotTurned()
    {
        var document = new PdfDocument();
        foreach (var turned in new[] { false, true })
        {
            var page = document.AddPage();
            page.Width = turned ? 595 : 842;
            page.Height = turned ? 842 : 595;
            page.Rotate = turned ? 90 : 0;
            using var gfx = XGraphics.FromPdfPage(page);
            Turn(gfx);
            using (gfx.BeginTransparencyGroup(Everywhere))
                DrawRipple(gfx, translucent: true);
        }

        var pages = _rasterized.Of(document, "turned_page");
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    // The matrix of a scope opened under such a scale is too small to be inverted.
    [Test, GoldenImage]
    [Arguments("group", 3e7)]
    [Arguments("group", 1e8)]
    [Arguments("mask", 3e7)]
    [Arguments("mask", 1e8)]
    public void ARepeatInNestedScopesUnderAnExtremeScaleIsDrawnAsItIsOutsideThem(string scope, double scale)
    {
        // A box is written to three decimals, so nothing smaller than this is left of it.
        var everywhere = new XRect(-1, -1, 2, 2);
        var brush = new XLinearGradientBrush(new XPoint(100 / scale, 0), new XPoint(200 / scale, 0), Smooth)
            { Repeat = true };

        var document = new PdfDocument();
        foreach (var scoped in new[] { false, true })
        {
            using var gfx = XGraphics.FromPdfPage(APage(document));
            gfx.ScaleTransform(scale);
            if (!scoped)
            {
                gfx.DrawRectangle(brush, everywhere);
                continue;
            }

            XSoftMask mask = null;
            if (scope == "mask")
            {
                using (gfx.BeginSoftMask(everywhere, XSoftMaskKind.Alpha, out mask))
                    gfx.DrawRectangle(XBrushes.Black, everywhere);
            }

            using (mask == null ? gfx.BeginTransparencyGroup(everywhere) : gfx.ApplySoftMask(mask))
            {
                gfx.RotateTransform(33);
                using (gfx.BeginTransparencyGroup(everywhere))
                {
                    gfx.RotateTransform(-33);
                    gfx.DrawRectangle(brush, everywhere);
                }
            }
        }

        var pages = _rasterized.Of(document, $"extreme_{scope}_{scale}");
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    [Test]
    [Arguments(1d)]
    [Arguments(3e7)]
    public void ARepeatInAMaskIsNotNarrowedToThePageItIsRecordedOnWhateverTheScale(double scale)
    {
        var document = new PdfDocument();
        var small = document.AddPage();
        small.Width = 200;
        small.Height = 150;

        var box = new XRect(0, 0, 500 / scale, 500 / scale);
        XPoint At(double x, double y) => new(x / scale, y / scale);
        XSoftMask mask;
        using (var gfx = XGraphics.FromPdfPage(small))
        {
            gfx.ScaleTransform(scale);
            using (gfx.BeginSoftMask(new XRect(-1000 / scale, -1000 / scale, 3000 / scale, 3000 / scale),
                       XSoftMaskKind.Luminosity, out mask))
            {
                gfx.RotateTransform(33);
                using (gfx.BeginTransparencyGroup(box))
                {
                    // A spline states no bounds of its own.
                    gfx.DrawClosedCurve(new XLinearGradientBrush(At(100, 0), At(150, 0), Smooth) { Repeat = true },
                        [At(0, 0), At(500, 0), At(500, 500), At(0, 500)]);
                }
            }
        }

        using (var gfx = XGraphics.FromPdfPage(APage(document)))
        using (gfx.ApplySoftMask(mask))
            gfx.DrawRectangle(XBrushes.Black, 0, 0, 595, 842);

        var pattern = document.Internals.GetAllObjects().OfType<PdfShadingPattern>().Single();
        pattern.Elements.GetDictionary("/Shading").Elements.GetDictionary("/Function").Elements.GetArray("/Functions")
            .Elements.Count.Should().Be(10, "the box of the group is 500 points wide, and a period is 50");
    }

    [Test, GoldenImage]
    public void ATranslucentRepeatCoversTheSheetOfATrimmedPage()
    {
        var document = new PdfDocument();
        foreach (var translucent in new[] { false, true })
        {
            var page = document.AddPage();
            page.Size = PageSize.A5;
            page.TrimMargins.All = XUnit.FromPoint(40);
            using var gfx = XGraphics.FromPdfPage(page);

            // Near enough to opaque to look it, and yet drawn through a mask.
            var end = XColors.Red;
            if (translucent)
                end.A = 0.9999;
            gfx.DrawRectangle(Along([new(end, 0), new(XColors.Blue, 0.5), new(end, 1)], 0, 40), -60, -60, 800, 900);
        }

        var pages = _rasterized.Of(document, "translucent_bleed");
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    private static readonly XRect Everywhere = new(-3000, -3000, 9000, 9000);

    private static PdfPage APage(PdfDocument document)
    {
        var page = document.AddPage();
        page.Size = PageSize.A4;
        return page;
    }

    private static void Turn(XGraphics gfx)
    {
        gfx.TranslateTransform(60, 60);
        gfx.RotateTransform(20);
        gfx.ScaleTransform(0.8, 0.6);
    }

    /// <summary>
    ///   Draws a spline, which states no bounds, so that only what can be seen says how many
    ///   periods there are.
    /// </summary>
    private static void DrawRipple(XGraphics gfx, bool translucent)
    {
        XGradientStop[] stops =
        [
            new(XColors.DarkRed, 0), new(translucent ? Faded : XColors.Gold, 0.5), new(XColors.DarkRed, 1)
        ];
        gfx.DrawClosedCurve(new XLinearGradientBrush(new XPoint(10, 10), new XPoint(40, 25), stops) { Repeat = true },
            [new(5, 5), new(700, 20), new(470, 400), new(20, 340)]);
    }

    private void ShouldBeOnePicture(IMagickImage<byte> expected, IMagickImage<byte> actual) =>
        _rasterized.ShouldBeOnePicture(expected, actual);

    private static void ShouldBeSmall(PdfDocument document) => Size(document).Should().BeLessThan(5000);

    private static long Size(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return stream.Length;
    }

    private static XLinearGradientBrush Along(XGradientStop[] stops, double from, double to) =>
        new(new XPoint(from, 0), new XPoint(to, 0), stops) { Repeat = true };

    private static (int R, int G, int B) Across(IMagickImage<byte> page, double x) =>
        Rgb(At(page, x, Band.Y + 20));

    private static (int R, int G, int B) Rgb(IMagickColor<byte> colour) => (colour.R, colour.G, colour.B);

    private static void ShouldBeNear((int R, int G, int B) actual, (int R, int G, int B) expected)
    {
        const int slack = 12;
        actual.R.Should().BeInRange(expected.R - slack, expected.R + slack, $"of {actual}, expecting {expected}");
        actual.G.Should().BeInRange(expected.G - slack, expected.G + slack, $"of {actual}, expecting {expected}");
        actual.B.Should().BeInRange(expected.B - slack, expected.B + slack, $"of {actual}, expecting {expected}");
    }

    private static PdfDocument Document(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            draw(gfx);
        }

        return document;
    }

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw) =>
        _rasterized.FirstPageOf(Document(draw), name);
}
