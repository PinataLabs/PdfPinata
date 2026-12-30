using System;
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

    private static PdfDocument Drawn(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);
        return document;
    }

    private static int PeriodsOf(Action<XGraphics> draw)
    {
        using var stream = new MemoryStream();
        Drawn(draw).Save(stream, false);
        stream.Position = 0;
        var saved = PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Modify);
        var patterns = saved.Pages[0].Elements.GetDictionary("/Resources").Elements.GetDictionary("/Pattern");
        var pattern = patterns.Elements.GetDictionary(patterns.Elements.KeyNames.Single().Value);
        var function = pattern.Elements.GetDictionary("/Shading").Elements.GetDictionary("/Function");
        return function.Elements.GetArray("/Functions").Elements.Count;
    }
}
