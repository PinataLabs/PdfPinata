using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That a gradient drawn on a page with a /Rotate entry is placed where the same gradient is on
///   a page of the size the reader sees and no such entry.
/// </summary>
[Rasterizing]
public sealed class GradientOnARotatedPageTests : IDisposable
{
    private const double Width = 500;
    private const double Height = 700;

    private static readonly int[] Rotations = [0, 90, 180, 270, -90];

    private readonly Rasterizations _rasterized = new("Out/GradientOnARotatedPage");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XGradientStop[] Opaque =
    [
        new(XColors.Red, 0), new(XColors.Gold, 0.3), new(XColors.Blue, 1)
    ];

    private static readonly XGradientStop[] Translucent =
    [
        new(XColor.FromArgb(0, XColors.Red), 0), new(XColors.Blue, 1)
    ];

    private static readonly XRect Shape = new(60, 90, 300, 180);

    private static readonly (string Name, Action<XGraphics> Draw)[] Drawings =
    [
        ("linear", gfx => gfx.DrawRectangle(Linear(Opaque), Shape)),
        ("linear_translucent", gfx => gfx.DrawRectangle(Linear(Translucent), Shape)),
        ("rectangle", gfx => gfx.DrawRectangle(new XLinearGradientBrush(Shape, XColors.Red, XColors.Blue,
            XLinearGradientMode.ForwardDiagonal), Shape)),
        ("radial", gfx => gfx.DrawRectangle(Radial(Opaque), Shape)),
        ("radial_translucent", gfx => gfx.DrawRectangle(Radial(Translucent), Shape)),
        ("pen", gfx => gfx.DrawEllipse(new XPen(Linear(Opaque), 30), Shape)),
        ("transformed", gfx =>
        {
            Turn(gfx);
            gfx.DrawRectangle(Linear(Opaque), Shape);
        }),
        ("transformed_translucent", gfx =>
        {
            Turn(gfx);
            gfx.DrawRectangle(Radial(Translucent), Shape);
        }),
        ("brush_transform", gfx =>
        {
            var brush = Radial(Translucent);
            brush.ScaleTransform(1.3, 0.6);
            gfx.DrawRectangle(brush, Shape);
        }),
        ("repeat", gfx => gfx.DrawRectangle(Repeating(Opaque), Shape)),
        ("repeat_translucent", gfx =>
        {
            Turn(gfx);
            gfx.DrawRectangle(Repeating(Translucent), Shape);
        }),
        // A spline states no bounds, so that only the page says how many periods there are.
        ("repeat_without_bounds", gfx => gfx.DrawClosedCurve(Repeating(Opaque),
            [new(10, 10), new(480, 20), new(470, 690), new(20, 680)]))
    ];

    public static IEnumerable<string> Names => Drawings.Select(drawing => drawing.Name);

    [Test, GoldenImage]
    [MethodDataSource(nameof(Names))]
    public void AGradientIsWhereItIsOnAPageThatIsNotRotated(string name)
    {
        var draw = Array.Find(Drawings, drawing => drawing.Name == name).Draw;

        ShouldBeOnePicture(name, XGraphicsUnit.Point, draw);
    }

    [Test, GoldenImage]
    public void SoIsOneDrawnInMillimetres() =>
        ShouldBeOnePicture("millimetres", XGraphicsUnit.Millimeter, gfx =>
            gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(20, 30), new XPoint(120, 60), Translucent),
                20, 30, 100, 60));

    // A group's gradient is placed in the group's own space, which the page then turns as a whole.
    [Test, GoldenImage]
    public void OnATrimmedPageItIsWhereItIsInsideAGroup()
    {
        var document = new PdfDocument();
        foreach (var grouped in new[] { false, true })
        {
            var page = document.AddPage();
            page.Rotate = 90;
            page.Width = Width;
            page.Height = Height;
            page.TrimMargins.All = XUnit.FromPoint(40);
            using var gfx = XGraphics.FromPdfPage(page);
            using (grouped ? gfx.BeginTransparencyGroup(new XRect(-100, -100, 1000, 1000)) : null)
                gfx.DrawRectangle(Repeating(Translucent), -60, -60, 800, 900);
        }

        var pages = _rasterized.Of(document, "trimmed");

        ShouldShowTheSame(pages[0], pages[1], "a group that changes nothing moves nothing");
    }

    private void ShouldBeOnePicture(string name, XGraphicsUnit unit, Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        foreach (var turn in Rotations)
        {
            var page = document.AddPage();
            page.Rotate = turn;
            page.Width = Width;
            page.Height = Height;
            using var gfx = XGraphics.FromPdfPage(page, unit);
            draw(gfx);
        }

        var pages = _rasterized.Of(document, name);

        for (var index = 1; index < Rotations.Length; index++)
            ShouldShowTheSame(pages[0], pages[index], $"a /Rotate of {Rotations[index]} moves nothing");
    }

    private static void ShouldShowTheSame(IMagickImage<byte> expected, IMagickImage<byte> actual, string because)
    {
        Count(expected, c => c is { R: < 245 } or { G: < 245 } or { B: < 245 }).Should().BeGreaterThan(5000,
            "two blank pages would agree");
        (expected.Compare(actual, ErrorMetric.MeanAbsolute) * 255).Should().BeLessThan(0.1, because);
    }

    private static XLinearGradientBrush Linear(XGradientStop[] stops) =>
        new(new XPoint(60, 90), new XPoint(360, 180), stops);

    private static XRadialGradientBrush Radial(XGradientStop[] stops) =>
        new(new XPoint(150, 150), new XPoint(190, 170), 10, 200, stops) { ExtendLeft = true, ExtendRight = true };

    private static XLinearGradientBrush Repeating(XGradientStop[] stops) =>
        new(new XPoint(60, 90), new XPoint(130, 120), stops) { Repeat = true };

    private static void Turn(XGraphics gfx)
    {
        gfx.TranslateTransform(80, 40);
        gfx.RotateTransform(20);
        gfx.ScaleTransform(0.8, 0.6);
    }
}
