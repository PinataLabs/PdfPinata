using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   What a repeating gradient writes, where pixels cannot tell: how many periods, and that a
///   shape stated backwards is still drawn.
/// </summary>
public class GradientRepeatTests
{
    private static readonly XGradientStop[] TwoColours = [new(XColors.Red, 0), new(XColors.Blue, 1)];

    [Test]
    [Arguments(-7000d)]
    [Arguments(-9000d)]
    public void RingsAboutAFarCentreAreOnlyAsManyAsTheShapeNeeds(double centre)
    {
        var brush = new XRadialGradientBrush(new XPoint(centre, 400), 0, 8, TwoColours) { Repeat = true };

        // Rings 8 points wide across a shape 400 wide.
        PeriodsOf(gfx => gfx.DrawRectangle(brush, 100, 390, 400, 20)).Should().BeInRange(50, 52);
    }

    [Test]
    public void RingsAboutTheCornerOfThePageAreOnlyAsManyAsTheShapeNeeds()
    {
        var brush = new XRadialGradientBrush(new XPoint(0, 0), 0, 0.75, TwoColours) { Repeat = true };

        // From 920 to 998 points away.
        PeriodsOf(gfx => gfx.DrawRectangle(brush, 520, 760, 50, 50)).Should().BeInRange(94, 105);
    }

    [Test]
    public void APieWithANegativeWidthOrHeightIsStillDrawn()
    {
        Action draw = () => Drawn(gfx => gfx.DrawPie(XBrushes.Red, 200, 200, -100, -50, 0, 90));

        draw.Should().NotThrow();
    }

    [Test]
    public void AnArcWithANegativeWidthOrHeightIsStillDrawn()
    {
        Action draw = () => Drawn(gfx => gfx.DrawArc(XPens.Red, 200, 200, -100, -50, 0, 90));

        draw.Should().NotThrow();
    }

    [Test]
    public void CirclesThatAllButTouchHaveTheirPeriodsToo()
    {
        var brush = new XRadialGradientBrush(new XPoint(100, 400), new XPoint(120, 400), 0, 20 * (1 - 5e-10),
            TwoColours) { Repeat = true };

        PeriodsOf(gfx => gfx.DrawRectangle(brush, 130, 380, 60, 40)).Should().BeInRange(3, 4);
    }

    /// <summary>
    ///   Circles that touch from inside, stated in coordinates of one and two decimals, whose
    ///   differences a double does not hold exactly, painted over rectangles well clear of the line
    ///   they all touch. Every circle touches it at T and has its centre at T plus its radius along
    ///   the normal n, so the one through a point w from T has the radius |w|^2 / 2 (w . n).
    /// </summary>
    [Test]
    public void CirclesThatTouchHaveTheirPeriodsWhereTheShapeIsClearOfTheirTangent()
    {
        (double X, double Y)[] normals =
            [(1, 0), (-1, 0), (0, 1), (0, -1), (0.6, 0.8), (-0.8, 0.6), (0.8, -0.6), (-0.6, -0.8)];
        var random = new Random(665);
        var wrong = new List<string>();

        for (var index = 0; index < 400; index++)
        {
            var decimals = 1 + index % 2;
            var step = index % 2 == 0 ? 0.5 : 0.05;

            double Between(double low, double high) => low + random.NextDouble() * (high - low);
            double Exact(double value) => Math.Round(value, decimals);
            double Multiple(double low, double high) => Exact(Math.Round(Between(low, high) / step) * step);

            var n = normals[index % normals.Length];
            var t = new XPoint(Exact(Between(250, 350)), Exact(Between(370, 470)));
            var radius = index / 8 % 2 == 0 ? 0 : Multiple(1, 30);
            var growth = Multiple(10, 40);

            XPoint CentreOf(double r) => new(Exact(t.X + n.X * r), Exact(t.Y + n.Y * r));
            double Height(double x, double y) => (x - t.X) * n.X + (y - t.Y) * n.Y;

            double left, top, width, height;
            do
            {
                double away = Between(40, 90), along = Between(-40, 40);
                width = Exact(Between(10, 50));
                height = Exact(Between(10, 50));
                left = Exact(t.X + n.X * away - n.Y * along - width / 2);
                top = Exact(t.Y + n.Y * away + n.X * along - height / 2);
            } while (Math.Min(Math.Min(Height(left, top), Height(left + width, top)),
                         Math.Min(Height(left, top + height), Height(left + width, top + height))) < 10);

            var near = double.MaxValue;
            var far = double.MinValue;
            for (var i = 0; i <= 100; i++)
            for (var j = 0; j <= 100; j++)
            {
                double x = left + width * i / 100, y = top + height * j / 100;
                var through = ((x - t.X) * (x - t.X) + (y - t.Y) * (y - t.Y)) / (2 * Height(x, y));
                near = Math.Min(near, through);
                far = Math.Max(far, through);
            }

            var needed = (int)(Math.Ceiling((far - radius) / growth) - Math.Floor((near - radius) / growth));

            var outer = Exact(radius + growth);
            var shrinking = index / 16 % 2 == 1;
            var brush = shrinking
                ? new XRadialGradientBrush(CentreOf(outer), CentreOf(radius), outer, radius, TwoColours)
                : new XRadialGradientBrush(CentreOf(radius), CentreOf(outer), radius, outer, TwoColours);
            brush.Repeat = true;

            var periods = PeriodsOf(gfx => gfx.DrawRectangle(brush, left, top, width, height));
            if (Math.Abs(periods - needed) > 1)
                wrong.Add($"case {index}: {periods} periods, {needed} needed");
        }

        wrong.Should().BeEmpty();
    }

    // The centre and the corner are one point, reached by two calculations. Where rounding put the
    // centre outside the shape, the rings inside the first circle were left out.
    [Test]
    public void RingsCentredOnACornerOfATurnedOrScaledShapeGoInToTheirCentre()
    {
        var random = new Random(687);
        var wrong = new List<string>();

        for (var index = 0; index < 400; index++)
        {
            double Between(double low, double high) => Math.Round(low + random.NextDouble() * (high - low), 1);

            var shape = new XRect(Between(150, 250), Between(250, 350), Between(40, 120), Between(40, 120));
            var centre = (index % 4) switch
            {
                0 => shape.TopLeft,
                1 => shape.TopRight,
                2 => shape.BottomRight,
                _ => shape.BottomLeft
            };
            double inner = Between(1, 90), period = Between(10, 30), angle = Between(1, 359), scale = Between(0.5, 1.5);
            var brush = new XRadialGradientBrush(centre, inner, inner + period, TwoColours) { Repeat = true };

            var periods = PeriodsOf(gfx =>
            {
                gfx.RotateAtTransform(angle, new XPoint(250, 350));
                if (index / 4 % 2 == 1)
                    gfx.ScaleAtTransform(scale, scale, new XPoint(250, 350));
                gfx.DrawRectangle(brush, shape);
            });

            var far = Math.Sqrt(shape.Width * shape.Width + shape.Height * shape.Height);
            var needed = Math.Ceiling((far - inner) / period) - Math.Floor(-inner / period);
            if (Math.Abs(periods - needed) > 1e-9)
                wrong.Add($"case {index}: {periods} periods, {needed} needed");
        }

        wrong.Should().BeEmpty();
    }

    // A layout engine that draws a long document in one space moves it up for each page, so the
    // coordinates run into thousands and the rounding of the transform grows with them.
    [Test]
    public void RingsCentredOnACornerGoInToTheirCentreFarDownALongDocument()
    {
        const double period = 10.3;
        var wrong = new List<string>();

        foreach (var down in new[] { 3000, 5000, 10000 })
        foreach (var angle in new[] { 5, 10, 15, 30, 45, -20 })
        for (var x = 100; x < 500; x += 40)
        for (var y = 100; y < 400; y += 40)
        {
            var shape = new XRect(x, down + y + 0.4, 150, 100);
            var inner = 10.6 + (x + y) / 40 % 5 * 10;
            var brush = new XRadialGradientBrush(shape.TopRight, inner, inner + period, TwoColours) { Repeat = true };

            var periods = PeriodsOf(gfx =>
            {
                gfx.ScaleTransform(0.75);
                gfx.TranslateTransform(0, -down);
                gfx.RotateAtTransform(angle, new XPoint(x + 75, down + y + 50.5));
                gfx.DrawRectangle(brush, shape);
            });

            var far = Math.Sqrt(shape.Width * shape.Width + shape.Height * shape.Height);
            var needed = Math.Ceiling((far - inner) / period) - Math.Floor(-inner / period);
            if (Math.Abs(periods - needed) > 1e-9)
                wrong.Add($"down {down}, angle {angle}, at {x}, {y}: {periods} periods, {needed} needed");
        }

        wrong.Should().BeEmpty();
    }

    // The circles reach the shape in one point, so the stretch of their axis that paints it has no
    // length but its rounding, and PDFium fills the shape from an axis that short.
    [Test]
    [Arguments("corner", 0.3)]
    [Arguments("side", 0.3)]
    [Arguments("corner", 1d)]
    public void CirclesThatOpenAwayFromTheShapeAreWrittenForAWholePeriod(string place, double slope)
    {
        const double distance = 50;
        var wrong = new List<string>();

        for (var angle = 0; angle < 360; angle += 7)
        foreach (var shrinking in new[] { false, true })
        {
            var brush = ConeAt(place, slope, distance, shrinking);
            var coords = CoordsOf(gfx =>
            {
                gfx.RotateAtTransform(angle, new XPoint(250, 350));
                gfx.DrawRectangle(brush, ConeShape);
            });

            var apart = Math.Sqrt(Math.Pow(coords[3] - coords[0], 2) + Math.Pow(coords[4] - coords[1], 2));
            if (apart < distance - 1e-5 || Math.Abs(coords[5] - coords[2]) < slope * distance - 1e-5)
                wrong.Add($"angle {angle}, shrinking {shrinking}: {string.Join(" ", coords)} is not a period");
            if (coords[2] < 0 || coords[5] < 0)
                wrong.Add($"angle {angle}, shrinking {shrinking}: {string.Join(" ", coords)} has a negative radius");
            // Circles that touch exactly may be written as their average, which starts anywhere.
            if (slope < 1 && Math.Min(coords[2], coords[5]) > 1e-5)
                wrong.Add($"angle {angle}, shrinking {shrinking}: {string.Join(" ", coords)} misses the apex");
        }

        wrong.Should().BeEmpty();
    }

    private static PdfDocument Drawn(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);
        return document;
    }

    internal static readonly XRect ConeShape = new(200.3, 300.7, 80.1, 60.9);

    /// <summary>
    ///   Circles that grow from nothing at a point of <see cref="ConeShape"/>, its top left corner
    ///   or a point of its top side, going up and away from it. At a slope of 1 they all touch there.
    /// </summary>
    internal static XRadialGradientBrush ConeAt(string place, double slope, double distance, bool shrinking)
    {
        var apex = place == "corner" ? ConeShape.TopLeft : new XPoint(ConeShape.X + 33.3, ConeShape.Y);
        var (dx, dy) = place == "corner" ? (-0.6, -0.8) : (-0.28, -0.96);

        XPoint CentreOf(double s) => new(apex.X + s * distance * dx, apex.Y + s * distance * dy);

        // The period starts away from the apex, which is then no number of the brush's own.
        double near = 0.4, far = 1.4;
        if (shrinking)
            (near, far) = (far, near);
        return new XRadialGradientBrush(CentreOf(near), CentreOf(far), near * slope * distance,
            far * slope * distance, TwoColours) { Repeat = true };
    }

    private static int PeriodsOf(Action<XGraphics> draw) =>
        ShadingOf(draw).Elements.GetDictionary("/Function").Elements.GetArray("/Functions")?.Elements.Count ?? 0;

    private static double[] CoordsOf(Action<XGraphics> draw)
    {
        var coords = ShadingOf(draw).Elements.GetArray("/Coords");
        return [..Enumerable.Range(0, coords.Elements.Count).Select(coords.Elements.GetReal)];
    }

    private static PdfDictionary ShadingOf(Action<XGraphics> draw)
    {
        using var stream = new MemoryStream();
        Drawn(draw).Save(stream, false);
        stream.Position = 0;
        var saved = PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Modify);
        var patterns = saved.Pages[0].Elements.GetDictionary("/Resources").Elements.GetDictionary("/Pattern");
        var pattern = patterns.Elements.GetDictionary(patterns.Elements.KeyNames.Single().Value);
        return pattern.Elements.GetDictionary("/Shading");
    }
}
