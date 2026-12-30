using System;
using System.Linq;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   Where the glyphs of a shaped run land on the page: the advances and offsets it names, and not the
///   widths the font would have used.
/// </summary>
[Rasterizing]
public class DrawShapedRunRenderingTests : IDisposable
{
    // Liberation Sans.
    private const ushort CapitalI = 44;
    private const int CapitalIAdvance = 569;
    private const double Size = 64;
    private const int Em = 2048;

    private readonly Rasterizations _rasterizations = new(PathHelper.GetInstance().GetAssetPath("DrawShapedRun"));

    public void Dispose() => _rasterizations.Dispose();

    private IMagickImage<byte> Drawn(string name, XFontStyle style, params ShapedGlyph[] glyphs)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = 595;
        page.Height = 200;

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawShapedRun(new ShapedRun(glyphs, Em), new string('I', glyphs.Length),
                new XFont("Arial", Size, style), XBrushes.Black, new XPoint(20, 100));
        }

        return _rasterizations.FirstPageOf(document, name);
    }

    private static int Ink(IMagickImage<byte> image, double left, double top, double width, double height) =>
        PageInk.Count(image, new XRect(left, top, width, height), colour => colour.R < 128);

    [Test, GoldenImage]
    public void TheSecondGlyphStartsWhereTheFirstOnesAdvanceEnds()
    {
        // Two ems, 128 points, where the glyph's own width is under 18.
        var page = Drawn("advance", XFontStyle.Regular,
            new ShapedGlyph(CapitalI, 0, 2 * Em), new ShapedGlyph(CapitalI, 1, CapitalIAdvance));

        Ink(page, 20, 50, 18, 55).Should().BeGreaterThan(0, "the first glyph is at the origin");
        Ink(page, 40, 50, 105, 55).Should().Be(0, "nothing is where the font's own width would put the second");
        Ink(page, 148, 50, 18, 55).Should().BeGreaterThan(0, "the second is two ems along");
    }

    [Test, GoldenImage]
    public void AnOffsetMovesOneGlyphAndNotTheNext()
    {
        // The first glyph is drawn an em to the right and half an em up.
        var page = Drawn("offset", XFontStyle.Regular,
            new ShapedGlyph(CapitalI, 0, 2 * Em, Em, Em / 2.0), new ShapedGlyph(CapitalI, 1, CapitalIAdvance));

        Ink(page, 20, 30, 18, 75).Should().Be(0, "the first glyph has left the pen position");
        Ink(page, 84, 20, 18, 45).Should().BeGreaterThan(0, "and is above and to the right of it");
        Ink(page, 148, 75, 18, 25).Should().BeGreaterThan(0, "the second is on the baseline, two ems along");
    }

    [Test, GoldenImage]
    public void TheUnderlineRunsAsFarAsTheAdvancesDo()
    {
        var page = Drawn("underline", XFontStyle.Underline,
            new ShapedGlyph(CapitalI, 0, 4 * Em), new ShapedGlyph(CapitalI, 1, CapitalIAdvance));

        Ink(page, 180, 101, 80, 15).Should().BeGreaterThan(0);
        Ink(page, 300, 101, 80, 15).Should().Be(0);
    }
}
