using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// A document this library writes, saved and read back, drawn onto a device: the content is
/// compressed, and it is what <see cref="XGraphics"/> wrote rather than what a test did.
/// </summary>
/// <remarks>
/// <see cref="XGraphics"/> draws in points from the top left of the page, which is the space a
/// device is drawn in at a scale of 1. So what was drawn is where it was drawn.
/// </remarks>
public class WrittenDocumentTests
{
    [Test]
    public void WhatXGraphicsDrewIsHandedToTheDeviceWhereItWasDrawn()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(XBrushes.Red, 10, 20, 30, 40);
            gfx.DrawLine(new XPen(XColors.Blue, 3) { DashStyle = XDashStyle.Dash }, 50, 60, 150, 60);
        }

        var device = new RecordingDevice();
        var result = PageRendering.Render(document.Reopened().Pages[0], device);

        var fill = device.Fills.Single();
        fill.Paint.Should().Be(new PagePaint(1, 0, 0));
        Corners(fill).Should().BeEquivalentTo([new XPoint(10, 20), new XPoint(40, 20), new XPoint(40, 60), new XPoint(10, 60)]);

        var stroke = device.Strokes.Single();
        stroke.Paint.Should().Be(new PagePaint(0, 0, 1));
        stroke.Stroke.Width.Should().Be(3);
        stroke.Stroke.DashPattern.Should().NotBeEmpty();
        Corners(stroke).Should().Equal(new XPoint(50, 60), new XPoint(150, 60));

        result.IsComplete.Should().BeTrue();
        device.Calls.Count(call => call.Kind == "save").Should().Be(device.Calls.Count(call => call.Kind == "restore"));
    }

    [Test]
    public void AGradientBrushXGraphicsFilledWithIsHandedOverAsAnAxialShadingWhereItWasDrawn()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var brush = new XLinearGradientBrush(new XPoint(10, 20), new XPoint(110, 20), XColors.Red, XColors.Blue);
            gfx.DrawRectangle(brush, 10, 20, 100, 40);
        }

        var device = new RecordingDevice();
        var result = PageRendering.Render(document.Reopened().Pages[0], device);

        var fill = device.Fills.Single();
        fill.Stops.Should().Equal("0 rgb(1,0,0)", "1 rgb(0,0,1)");

        // The gradient's ends, through the shader's own transform, are where the brush put them.
        var axial = fill.ShaderAs<PageAxialShading>();
        var toDevice = fill.Shader!.Value.Transform;
        var start = toDevice.Transform(axial.Start);
        var end = toDevice.Transform(axial.End);
        (start.X, start.Y).Should().Be((10, 20));
        (end.X, end.Y).Should().Be((110, 20));
        result.IsComplete.Should().BeTrue();
    }

    // A face with PostScript outlines is embedded as /FontFile3 /OpenType, a subset that keeps
    // its glyph IDs: under a CIDFontType0 shown by glyph ID, or under a simple font whose codes
    // WinAnsiEncoding names.
    [Test]
    [Arguments(PdfFontEncoding.Unicode)]
    [Arguments(PdfFontEncoding.WinAnsi)]
    public void TextXGraphicsDrewInAFaceWithPostScriptOutlinesIsDrawnFromTheCffProgramItEmbedded(PdfFontEncoding encoding)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var font = new XFont(PinnedFontResolver.CffFamilyName, 20, XFontStyle.Regular, new XPdfFontOptions(encoding));
            gfx.DrawString("AH", font, XBrushes.Black, 10, 50);
        }

        var device = new RecordingDevice();
        var result = PageRendering.Render(document.Reopened().Pages[0], device);

        // Source Code Pro's A and H, in ems: its charstrings' coordinates over 1000.
        var fills = device.Fills.ToArray();
        fills.Should().HaveCount(2);
        EmbeddedCffTests.Near(EmbeddedFonts.Bounds(fills[0].Path), new Box(0.032, 0, 0.568, 0.656));
        EmbeddedCffTests.Near(EmbeddedFonts.Bounds(fills[1].Path), new Box(0.079, 0, 0.521, 0.656));
        result.Diagnostics.Should().BeEmpty();
    }

    private static XPoint[] Corners(RecordingDevice.Call call)
    {
        var points = call.Path.Points.ToArray();
        return points.Select(point =>
        {
            var mapped = call.Transform.Transform(point);
            return new XPoint(System.Math.Round(mapped.X, 6), System.Math.Round(mapped.Y, 6));
        }).ToArray();
    }
}
