using System;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Charting.Tests.Helpers;

/// <summary>
///   A rectangle drawn under a rotation is reported as the box enclosing all four of its corners,
///   the same box <see cref="PaintedPaths"/> reports for a path (#577).
/// </summary>
public class PaintedRectanglesTests
{
    private const double Width = 40;
    private const double Height = 20;
    private const double Centre = 100;

    [Test]
    [Arguments(0.0)]
    [Arguments(30.0)]
    [Arguments(90.0)]
    [Arguments(135.0)]
    public void ARotatedRectangleIsReportedByTheBoxAroundAllFourCorners(double angle)
    {
        var radians = angle * Math.PI / 180;
        var expectedWidth = Math.Abs(Width * Math.Cos(radians)) + Math.Abs(Height * Math.Sin(radians));
        var expectedHeight = Math.Abs(Width * Math.Sin(radians)) + Math.Abs(Height * Math.Cos(radians));

        var painted = PaintedRectangles.FilledOn(PageWithRectangleTurnedBy(angle));

        painted.Should().ContainSingle();
        painted[0].Width.Should().BeApproximately(expectedWidth, 1e-3);
        painted[0].Height.Should().BeApproximately(expectedHeight, 1e-3);
        painted[0].CentreX.Should().BeApproximately(Centre, 1e-3);
        painted[0].CentreY.Should().BeApproximately(Centre, 1e-3);
    }

    private static PdfPage PageWithRectangleTurnedBy(double angle)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 2 * Centre;
        page.Height = 2 * Centre;

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.RotateAtTransform(angle, new XPoint(Centre, Centre));
            gfx.DrawRectangle(XBrushes.Black, Centre - Width / 2, Centre - Height / 2, Width, Height);
        }

        return document.Reopened().Pages[0];
    }
}
