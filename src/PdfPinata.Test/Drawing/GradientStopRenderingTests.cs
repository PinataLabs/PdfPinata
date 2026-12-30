using System;
using System.Collections.Generic;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That a gradient through a list of stops is each stop's colour where the stop is, and the blend
///   of its neighbours between them.
/// </summary>
[Rasterizing]
public sealed class GradientStopRenderingTests : IDisposable
{
    private const string OutDir = "Out/GradientStops";

    private readonly Rasterizations _rasterized = new(OutDir);

    public void Dispose() => _rasterized.Dispose();

    // Primaries and their mixtures, so that what lies between two stops is told apart from both.
    private static readonly XGradientStop[] Three =
    [
        new(XColors.Red, 0), new(XColors.Lime, 0.5), new(XColors.Blue, 1)
    ];

    private static readonly XGradientStop[] Five =
    [
        new(XColors.Red, 0), new(XColors.Yellow, 0.2), new(XColors.Blue, 0.4),
        new(XColors.White, 0.8), new(XColors.Black, 1)
    ];

    private const double Left = 100;
    private const double Length = 400;
    private static readonly XRect Band = new(Left, 100, Length, 40);
    private static readonly XPoint Centre = new(300, 400);
    private const double Radius = 200;

    public static IEnumerable<Func<XGradientStop[]>> Lists() => [() => Three, () => Five];

    [Test, GoldenImage]
    [MethodDataSource(nameof(Lists))]
    public void ALinearGradientIsEachStopsColourAtTheStopAndABlendBetween(XGradientStop[] stops)
    {
        var page = Rasterize("linear_" + stops.Length, gfx => gfx.DrawRectangle(
            new XLinearGradientBrush(new XPoint(Left, 0), new XPoint(Left + Length, 0), stops), Band));

        ShouldFollow(stops, offset => At(page, Left + Math.Clamp(offset * Length, 1, Length - 1), Band.Y + 20));
    }

    [Test, GoldenImage]
    [MethodDataSource(nameof(Lists))]
    public void ARadialGradientIsEachStopsColourAtTheStopAndABlendBetween(XGradientStop[] stops)
    {
        var page = Rasterize("radial_" + stops.Length, gfx => gfx.DrawEllipse(
            new XRadialGradientBrush(Centre, 0, Radius, stops),
            Centre.X - Radius, Centre.Y - Radius, 2 * Radius, 2 * Radius));

        ShouldFollow(stops, offset => At(page, Centre.X + Math.Clamp(offset * Radius, 0, Radius - 1.5), Centre.Y));
    }

    [Test, GoldenImage]
    public void ARectangleModeGradientTakesAStopList()
    {
        var page = Rasterize("rect_mode", gfx => gfx.DrawRectangle(
            new XLinearGradientBrush(Band, Three, XLinearGradientMode.Horizontal), Band));

        ShouldFollow(Three, offset => At(page, Left + Math.Clamp(offset * Length, 1, Length - 1), Band.Y + 20));
    }

    [Test, GoldenImage]
    public void TwoStopsAtOneOffsetDrawAHardEdge()
    {
        var page = Rasterize("hard_edge", gfx => gfx.DrawRectangle(Along(
        [
            new(XColors.Red, 0), new(XColors.Red, 0.5), new(XColors.Blue, 0.5), new(XColors.Blue, 1)
        ]), Band));

        ColourAlong(page, 199).Should().Be((255, 0, 0));
        ColourAlong(page, 201).Should().Be((0, 0, 255));
    }

    [Test, GoldenImage]
    public void TheEndColoursAreHeldAcrossWhatTheStopsDoNotCover()
    {
        var page = Rasterize("held_ends", gfx =>
            gfx.DrawRectangle(Along([new(XColors.Red, 0.25), new(XColors.Blue, 0.75)]), Band));

        ColourAlong(page, 2).Should().Be((255, 0, 0));
        ColourAlong(page, 98).Should().Be((255, 0, 0));
        ColourAlong(page, 302).Should().Be((0, 0, 255));
        ColourAlong(page, 398).Should().Be((0, 0, 255));
        ShouldBeNear(ColourAlong(page, 200), (128, 0, 128));
    }

    [Test, GoldenImage]
    public void AHardEdgeAtEitherEndKeepsTheOuterColourForTheExtendedEnd()
    {
        var page = Rasterize("edge_at_ends", gfx =>
        {
            var brush = new XLinearGradientBrush(new XPoint(200, 0), new XPoint(400, 0),
                (XGradientStop[])
                [
                    new(XColors.Lime, 0), new(XColors.Red, 0), new(XColors.Blue, 1), new(XColors.Black, 1)
                ])
            {
                ExtendLeft = true,
                ExtendRight = true
            };
            gfx.DrawRectangle(brush, Band);
        });

        ColourAlong(page, 50).Should().Be((0, 255, 0), "before the start is the first stop's colour");
        ShouldBeNear(ColourAlong(page, 102), (252, 0, 3));
        ShouldBeNear(ColourAlong(page, 298), (3, 0, 252));
        ColourAlong(page, 350).Should().Be((0, 0, 0), "beyond the end is the last stop's colour");
    }

    [Test, GoldenImage]
    public void StopsCloserThanCanBeWrittenDrawAHardEdge()
    {
        var page = Rasterize("near_stops", gfx => gfx.DrawRectangle(Along(
        [
            new(XColors.Red, 0), new(XColors.Red, 0.5), new(XColors.Blue, 0.5000000001), new(XColors.Blue, 1)
        ]), Band));

        ColourAlong(page, 199).Should().Be((255, 0, 0));
        ColourAlong(page, 201).Should().Be((0, 0, 255));
    }

    [Test, GoldenImage]
    public void TwoTranslucentStopsAreMaskedWhereTheyAre()
    {
        var page = Rasterize("translucent_pair", gfx => gfx.DrawRectangle(Along(
        [
            new(XColor.FromArgb(0, XColors.Black), 0.25), new(XColors.Black, 0.75)
        ]), Band));

        ColourAlong(page, 50).Should().Be((255, 255, 255));
        ShouldBeNear(ColourAlong(page, 200), (128, 128, 128));
        ColourAlong(page, 350).Should().Be((0, 0, 0));
    }

    private static readonly XGradientStop[] Fading =
    [
        new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Lime), 0.3), new(XColors.Blue, 0.6),
        new(XColor.FromArgb(64, XColors.Black), 1)
    ];

    private static readonly XColor Backdrop = XColors.Yellow;

    [Test, GoldenImage]
    public void ALinearGradientIsAsOpaqueAsItsStopsSayOverWhatIsUnderIt()
    {
        var page = RasterizeOverBackdrop("fading_linear", gfx => gfx.DrawRectangle(Along(Fading), Band));

        ShouldMatchStopsOverBackdrop(Fading, offset => At(page, Left + Math.Clamp(offset * Length, 1, Length - 1), Band.Y + 20));
    }

    [Test, GoldenImage]
    public void ARadialGradientIsAsOpaqueAsItsStopsSayOverWhatIsUnderIt()
    {
        var page = RasterizeOverBackdrop("fading_radial", gfx => gfx.DrawEllipse(
            new XRadialGradientBrush(Centre, 0, Radius, Fading),
            Centre.X - Radius, Centre.Y - Radius, 2 * Radius, 2 * Radius));

        ShouldMatchStopsOverBackdrop(Fading, offset => At(page, Centre.X + Math.Clamp(offset * Radius, 0, Radius - 1.5), Centre.Y));
    }

    [Test, GoldenImage]
    public void TwoStopsAtOneOffsetDrawAHardEdgeInTheAlphaAlone()
    {
        var page = RasterizeOverBackdrop("fading_hard_edge", gfx => gfx.DrawRectangle(Along(
        [
            new(XColors.Blue, 0), new(XColors.Blue, 0.5),
            new(XColor.FromArgb(0, XColors.Blue), 0.5), new(XColor.FromArgb(0, XColors.Blue), 1)
        ]), Band));

        ColourAlong(page, 199).Should().Be((0, 0, 255));
        ColourAlong(page, 201).Should().Be((255, 255, 0));
    }

    [Test, GoldenImage]
    public void TheEndAlphasAreHeldAcrossWhatTheStopsDoNotCover()
    {
        var page = RasterizeOverBackdrop("fading_held_ends", gfx => gfx.DrawRectangle(Along(
        [
            new(XColor.FromArgb(0, XColors.Blue), 0.25), new(XColors.Blue, 0.5),
            new(XColor.FromArgb(128, XColors.Blue), 0.75)
        ]), Band));

        ColourAlong(page, 2).Should().Be((255, 255, 0));
        ColourAlong(page, 98).Should().Be((255, 255, 0));
        ShouldBeNear(ColourAlong(page, 200), (0, 0, 255));
        ShouldBeNear(ColourAlong(page, 302), (127, 127, 128));
        ShouldBeNear(ColourAlong(page, 398), (127, 127, 128));
    }

    [Test, GoldenImage]
    public void AHardEdgeAtEitherEndKeepsTheOuterAlphaForTheExtendedEnd()
    {
        var page = RasterizeOverBackdrop("fading_edge_at_ends", gfx => gfx.DrawRectangle(
            new XLinearGradientBrush(new XPoint(200, 0), new XPoint(400, 0), (XGradientStop[])
            [
                new(XColor.FromArgb(0, XColors.Blue), 0), new(XColors.Blue, 0), new(XColors.Blue, 1),
                new(XColor.FromArgb(128, XColors.Blue), 1)
            ])
            {
                ExtendLeft = true,
                ExtendRight = true
            }, Band));

        ColourAlong(page, 50).Should().Be((255, 255, 0), "before the start is the first stop's alpha");
        ShouldBeNear(ColourAlong(page, 102), (0, 0, 255));
        ShouldBeNear(ColourAlong(page, 298), (0, 0, 255));
        ShouldBeNear(ColourAlong(page, 350), (127, 127, 128));
    }

    [Test, GoldenImage]
    public void ATransparentStopKeepsItsColourOnTheWayToIt()
    {
        var page = Rasterize("toward_transparent_black", gfx => gfx.DrawRectangle(Along(
        [
            new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Black), 1)
        ]), Band));

        ShouldBeNear(ColourAlong(page, 200), (191, 128, 128));
    }

    private static void ShouldMatchStopsOverBackdrop(XGradientStop[] stops, Func<double, IMagickColor<byte>> at)
    {
        for (var index = 0; index < stops.Length; index++)
        {
            ShouldBeNear(Rgb(at(stops[index].Offset)), Over(stops[index].Color, stops[index].Color, 0));
            if (index > 0)
                ShouldBeNear(Rgb(at((stops[index - 1].Offset + stops[index].Offset) / 2)),
                    Over(stops[index - 1].Color, stops[index].Color, 0.5));
        }
    }

    private static (int R, int G, int B) Over(XColor from, XColor to, double t)
    {
        double Mix(double a, double b) => a + (b - a) * t;
        var alpha = Mix(from.A, to.A);
        int Channel(int a, int b, int under) => (int)Math.Round(alpha * Mix(a, b) + (1 - alpha) * under);

        return (Channel(from.R, to.R, Backdrop.R), Channel(from.G, to.G, Backdrop.G),
            Channel(from.B, to.B, Backdrop.B));
    }

    private IMagickImage<byte> RasterizeOverBackdrop(string name, Action<XGraphics> draw) =>
        Rasterize(name, gfx =>
        {
            gfx.DrawRectangle(new XSolidBrush(Backdrop), 0, 0, 595, 842);
            draw(gfx);
        });

    private static XLinearGradientBrush Along(XGradientStop[] stops) =>
        new(new XPoint(Left, 0), new XPoint(Left + Length, 0), stops);

    private static void ShouldFollow(XGradientStop[] stops, Func<double, IMagickColor<byte>> at)
    {
        for (var index = 0; index < stops.Length; index++)
        {
            ShouldBeNear(Rgb(at(stops[index].Offset)), Rgb(stops[index].Color));
            if (index == 0)
                continue;

            var from = Rgb(stops[index - 1].Color);
            var to = Rgb(stops[index].Color);
            ShouldBeNear(Rgb(at((stops[index - 1].Offset + stops[index].Offset) / 2)),
                ((from.R + to.R) / 2, (from.G + to.G) / 2, (from.B + to.B) / 2));
        }
    }

    private static void ShouldBeNear((int R, int G, int B) actual, (int R, int G, int B) expected)
    {
        const int slack = 12;
        actual.R.Should().BeInRange(expected.R - slack, expected.R + slack, $"of {actual}, expecting {expected}");
        actual.G.Should().BeInRange(expected.G - slack, expected.G + slack, $"of {actual}, expecting {expected}");
        actual.B.Should().BeInRange(expected.B - slack, expected.B + slack, $"of {actual}, expecting {expected}");
    }

    private static (int R, int G, int B) Rgb(IMagickColor<byte> colour) => (colour.R, colour.G, colour.B);

    private static (int R, int G, int B) Rgb(XColor colour) => (colour.R, colour.G, colour.B);

    private static (int R, int G, int B) ColourAlong(IMagickImage<byte> page, double along) =>
        Rgb(At(page, Left + along, Band.Y + 20));

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            draw(gfx);
        }

        return _rasterized.Of(document, name)[0];
    }
}
