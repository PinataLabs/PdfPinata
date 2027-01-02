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
///   That a conic gradient is each stop's colour at the stop's angle, clockwise from the start
///   angle, and paints all of what it fills or strokes.
/// </summary>
[Rasterizing]
public sealed class ConicGradientRenderingTests : IDisposable
{
    private const string OutDir = "Out/ConicGradients";

    private readonly Rasterizations _rasterized = new(OutDir);

    public void Dispose() => _rasterized.Dispose();

    private static readonly XPoint Centre = new(300, 400);
    private static readonly XRect Square = new(150, 250, 300, 300);

    // Lime is the backdrop of the tests that look for what was left unpainted: no gradient here has it.
    private static readonly XColor Unpainted = XColors.Lime;

    private static readonly XGradientStop[] Wheel =
    [
        new(XColors.Red, 0), new(XColors.Yellow, 0.2), new(XColors.Blue, 0.45),
        new(XColors.White, 0.7), new(XColors.Black, 1)
    ];

    private static readonly XGradientStop[] Pie =
    [
        new(XColors.Red, 0), new(XColors.Red, 0.3), new(XColors.Yellow, 0.3), new(XColors.Yellow, 0.55),
        new(XColors.Blue, 0.55), new(XColors.Blue, 1)
    ];

    [Test, GoldenImage]
    [Arguments(0d)]
    [Arguments(-90d)]
    [Arguments(137d)]
    public void EachStopIsAtItsAngleClockwiseFromTheStartAngle(double start)
    {
        var page = Rasterize("wheel_" + start, gfx =>
            gfx.DrawRectangle(new XConicGradientBrush(Centre, start, Wheel), Square));

        ShouldFollow(page, Wheel, start);
    }

    [Test, GoldenImage]
    public void TwoColoursBlendOnceRoundTheTurnAndMeetAtTheStartAngle()
    {
        var page = Rasterize("seam", gfx =>
        {
            Backdrop(gfx);
            gfx.DrawRectangle(new XConicGradientBrush(Centre, 30, XColors.Black, XColors.White), Square);
        });

        ShouldBeNear(Rgb(Round(page, 31, 120)), (1, 1, 1));
        ShouldBeNear(Rgb(Round(page, 29, 120)), (254, 254, 254));
        ShouldBeNear(Rgb(Round(page, 210, 120)), (128, 128, 128));
        for (var radius = 3; radius < 140; radius += 2)
            Rgb(Round(page, 30, radius)).Should().NotBe(Rgb(Unpainted), $"the seam is painted at {radius}");
    }

    [Test, GoldenImage]
    public void TwoStopsAtOneOffsetDrawAHardEdge()
    {
        var page = Rasterize("pie", gfx => gfx.DrawRectangle(new XConicGradientBrush(Centre, -90, Pie), Square));

        foreach (var (offset, before, after) in new[]
                 {
                     (0.3, XColors.Red, XColors.Yellow), (0.55, XColors.Yellow, XColors.Blue), (0d, XColors.Blue, XColors.Red)
                 })
        {
            Rgb(Round(page, -90 + 360 * offset - 1, 120)).Should().Be(Rgb(before));
            Rgb(Round(page, -90 + 360 * offset + 1, 120)).Should().Be(Rgb(after));
        }
    }

    [Test, GoldenImage]
    public void TheEndColoursAreHeldWhereTheStopsDoNotReach()
    {
        XGradientStop[] stops = [new(XColors.Red, 0.25), new(XColors.Blue, 0.75)];
        var page = Rasterize("held", gfx => gfx.DrawRectangle(new XConicGradientBrush(Centre, 0, stops), Square));

        Rgb(Round(page, 5, 120)).Should().Be((255, 0, 0));
        Rgb(Round(page, 85, 120)).Should().Be((255, 0, 0));
        ShouldBeNear(Rgb(Round(page, 180, 120)), (128, 0, 128));
        Rgb(Round(page, 275, 120)).Should().Be((0, 0, 255));
        Rgb(Round(page, 355, 120)).Should().Be((0, 0, 255));
    }

    [Test, GoldenImage]
    public void ARepeatingGradientRepeatsRoundTheTurnBothWaysFromItsFirstStop()
    {
        XGradientStop[] stripes =
        [
            new(XColors.Red, 0.1), new(XColors.Red, 0.2), new(XColors.Blue, 0.2), new(XColors.Blue, 0.3)
        ];
        var page = Rasterize("repeat", gfx =>
            gfx.DrawRectangle(new XConicGradientBrush(Centre, 0, stripes) { Repeat = true }, Square));

        // Red for the first half of every fifth of a turn, counted from offset 0.1.
        for (var fifth = 0; fifth < 5; fifth++)
        {
            var from = 0.1 + fifth * 0.2;
            Rgb(Round(page, 360 * (from + 0.05), 120)).Should().Be((255, 0, 0));
            Rgb(Round(page, 360 * (from + 0.15), 120)).Should().Be((0, 0, 255));
        }
    }

    [Test, GoldenImage]
    public void ARepeatingGradientTooFineToDrawIsItsAverage()
    {
        XGradientStop[] fine = [new(XColors.Red, 0), new(XColors.Blue, 0.0001)];
        var page = Rasterize("repeat_average", gfx =>
            gfx.DrawRectangle(new XConicGradientBrush(Centre, 0, fine) { Repeat = true }, Square));

        foreach (var angle in new[] { 10, 100, 190, 280 })
            ShouldBeNear(Rgb(Round(page, angle, 120)), (128, 0, 128));
    }

    [Test, GoldenImage]
    public void TranslucentStopsLetWhatIsUnderThemThroughByTheAngle()
    {
        XGradientStop[] fading = [new(XColor.FromArgb(0, XColors.Blue), 0), new(XColors.Blue, 1)];
        var page = Rasterize("alpha", gfx =>
        {
            gfx.DrawRectangle(XBrushes.Yellow, 0, 0, 595, 842);
            gfx.DrawRectangle(new XConicGradientBrush(Centre, 0, fading), Square);
        });

        ShouldBeNear(Rgb(Round(page, 90, 120)), (191, 191, 64));
        ShouldBeNear(Rgb(Round(page, 180, 120)), (128, 128, 128));
        ShouldBeNear(Rgb(Round(page, 270, 120)), (64, 64, 191));
        Rgb(At(page, 100, 100)).Should().Be((255, 255, 0));
    }

    [Test, GoldenImage]
    public void ACmykDocumentBlendsTheInks()
    {
        var page = Rasterize("cmyk", gfx => gfx.DrawRectangle(new XConicGradientBrush(Centre, 0,
            XColor.FromCmyk(1, 0, 0, 0), XColor.FromCmyk(0, 0, 1, 0)), Square), PdfColorMode.Cmyk);

        // A CMYK page is rasterized in CMYK, so the channels are the cyan, magenta and yellow inks.
        page.ColorSpace.Should().Be(ColorSpace.CMYK);
        ShouldBeNear(Rgb(Round(page, 1, 120)), (254, 0, 1));
        ShouldBeNear(Rgb(Round(page, 180, 120)), (128, 0, 128));
        ShouldBeNear(Rgb(Round(page, 359, 120)), (1, 0, 254));
    }

    [Test, GoldenImage]
    public void ABrushTransformStretchesTheAnglesWithIt()
    {
        var page = Rasterize("stretched", gfx =>
        {
            var brush = new XConicGradientBrush(new XPoint(0, 0), 0, Wheel)
            {
                Transform = new XMatrix(2.5, 0, 0, 1, Centre.X, Centre.Y)
            };
            gfx.DrawRectangle(brush, Square);
        });

        foreach (var offset in new[] { 0.1, 0.2, 0.3, 0.45, 0.6, 0.7, 0.85 })
        {
            var angle = 2 * Math.PI * offset;
            var direction = new XPoint(2.5 * Math.Cos(angle), Math.Sin(angle));
            var length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
            ShouldBeNear(Rgb(At(page, Centre.X + 100 * direction.X / length, Centre.Y + 100 * direction.Y / length)),
                ColourAt(Wheel, offset));
        }
    }

    [Test, GoldenImage]
    public void TheGraphicsTransformTurnsTheGradientWithTheShape()
    {
        var page = Rasterize("turned", gfx =>
        {
            gfx.RotateAtTransform(50, Centre);
            gfx.DrawEllipse(new XConicGradientBrush(Centre, 10, Wheel), Square);
        });

        ShouldFollow(page, Wheel, 60);
    }

    [Test, GoldenImage]
    [Arguments(90)]
    [Arguments(180)]
    [Arguments(270)]
    public void ATurnedPageShowsTheGradientWhereItWasDrawn(int turn)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        page.Rotate = turn;
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawRectangle(new XConicGradientBrush(Centre, 20, Wheel), Square);

        var image = _rasterized.FirstPageOf(document, "rotated_" + turn);
        var scale = image.Width / page.Width.Point;

        foreach (var offset in new[] { 0.1, 0.3, 0.6, 0.85 })
        {
            var angle = (20 + 360 * offset) * Math.PI / 180;
            using var pixels = image.GetPixels();
            var pixel = pixels.GetPixel((int)((Centre.X + 100 * Math.Cos(angle)) * scale),
                (int)((Centre.Y + 100 * Math.Sin(angle)) * scale)).ToColor();
            ShouldBeNear(Rgb(pixel), ColourAt(Wheel, offset));
        }
    }

    [Test, GoldenImage]
    public void AGradientDrawnOnAFormGoesWithTheForm()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        var form = new XForm(document, XUnit.FromPoint(300), XUnit.FromPoint(300));
        using (var inner = XGraphics.FromForm(form))
            inner.DrawRectangle(new XConicGradientBrush(new XPoint(150, 150), 0, Wheel), 0, 0, 300, 300);
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawImage(form, Square.X, Square.Y, Square.Width, Square.Height);

        ShouldFollow(_rasterized.FirstPageOf(document, "form"), Wheel, 0);
    }

    [Test, GoldenImage]
    public void TextIsFilledWithTheGradient()
    {
        XGradientStop[] halves =
        [
            new(XColors.Red, 0), new(XColors.Red, 0.5), new(XColors.Blue, 0.5), new(XColors.Blue, 1)
        ];
        var page = Rasterize("text", gfx => gfx.DrawString("HHHHHHHH",
            new XFont("Arial", 80, XFontStyle.Bold),
            new XConicGradientBrush(Centre, -90, halves), Square, XStringFormats.Center));

        Count(page, new XRect(160, 360, 130, 80), c => Rgb(c) == (0, 0, 255)).Should().BeGreaterThan(500);
        Count(page, new XRect(160, 360, 130, 80), c => Rgb(c) == (255, 0, 0)).Should().Be(0);
        Count(page, new XRect(310, 360, 130, 80), c => Rgb(c) == (255, 0, 0)).Should().BeGreaterThan(500);
        Count(page, new XRect(310, 360, 130, 80), c => Rgb(c) == (0, 0, 255)).Should().Be(0);
    }

    [Test, GoldenImage]
    public void APenStrokesInTheGradient()
    {
        var page = Rasterize("pen", gfx =>
            gfx.DrawRectangle(new XPen(new XConicGradientBrush(Centre, -45, Pie), 40), Square));

        Rgb(At(page, Square.Right, Centre.Y)).Should().Be((255, 0, 0));
        Rgb(At(page, Centre.X, Square.Bottom + 15)).Should().Be((255, 255, 0));
        Rgb(At(page, Square.X - 15, Centre.Y)).Should().Be((0, 0, 255));
        Rgb(At(page, Centre.X, Centre.Y)).Should().Be((255, 255, 255));
    }

    [Test, GoldenImage]
    [Arguments(30d, 40d)]
    [Arguments(-900d, 200d)]
    [Arguments(2000d, 2500d)]
    public void AllOfAShapeIsPaintedWhereverTheCentreIs(double x, double y)
    {
        var shape = new XRect(20, 30, 555, 780);
        var page = Rasterize($"covers_{x}_{y}", gfx =>
        {
            Backdrop(gfx);
            gfx.DrawRectangle(new XConicGradientBrush(new XPoint(x, y), 15, XColors.Red, XColors.Blue), shape);
        });

        var inside = shape;
        inside.Inflate(-2, -2);
        Count(page, inside, c => Rgb(c) == Rgb(Unpainted)).Should().Be(0);
    }

    private static void Backdrop(XGraphics gfx) => gfx.DrawRectangle(new XSolidBrush(Unpainted), 0, 0, 595, 842);

    private static void ShouldFollow(IMagickImage<byte> page, XGradientStop[] stops, double start)
    {
        for (var index = 0; index < 40; index++)
        {
            var offset = (index + 0.5) / 40;
            ShouldBeNear(Rgb(Round(page, start + 360 * offset, 100)), ColourAt(stops, offset));
        }
    }

    private static (int R, int G, int B) ColourAt(XGradientStop[] stops, double offset)
    {
        var next = 1;
        while (next < stops.Length - 1 && stops[next].Offset < offset)
            next++;

        XGradientStop a = stops[next - 1], b = stops[next];
        var at = Math.Clamp((offset - a.Offset) / (b.Offset - a.Offset), 0, 1);
        int Mix(int from, int to) => (int)Math.Round(from + (to - from) * at);
        return (Mix(a.Color.R, b.Color.R), Mix(a.Color.G, b.Color.G), Mix(a.Color.B, b.Color.B));
    }

    /// <summary>The pixel at an angle clockwise from the positive x axis and a distance from the centre.</summary>
    private static IMagickColor<byte> Round(IMagickImage<byte> page, double degrees, double radius) =>
        At(page, Centre.X + radius * Math.Cos(degrees * Math.PI / 180),
            Centre.Y + radius * Math.Sin(degrees * Math.PI / 180));

    private static void ShouldBeNear((int R, int G, int B) actual, (int R, int G, int B) expected)
    {
        const int slack = 8;
        actual.R.Should().BeInRange(expected.R - slack, expected.R + slack, $"of {actual}, expecting {expected}");
        actual.G.Should().BeInRange(expected.G - slack, expected.G + slack, $"of {actual}, expecting {expected}");
        actual.B.Should().BeInRange(expected.B - slack, expected.B + slack, $"of {actual}, expecting {expected}");
    }

    private static (int R, int G, int B) Rgb(IMagickColor<byte> colour) => (colour.R, colour.G, colour.B);

    private static (int R, int G, int B) Rgb(XColor colour) => (colour.R, colour.G, colour.B);

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw, PdfColorMode? mode = null)
    {
        var document = new PdfDocument();
        if (mode is { } colorMode)
            document.Options.ColorMode = colorMode;
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);
        return _rasterized.FirstPageOf(document, name);
    }
}
