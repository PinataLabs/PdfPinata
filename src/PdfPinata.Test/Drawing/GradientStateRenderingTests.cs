using System;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That a gradient and what is drawn round it do not take each other's transparency, which the
///   graphics state carries from one drawing to the next.
/// </summary>
[Rasterizing]
public sealed class GradientStateRenderingTests : IDisposable
{
    private readonly Rasterizations _rasterized = new("Out/GradientState");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XRect Before = new(50, 50, 100, 50);
    private static readonly XRect Band = new(50, 150, 400, 100);
    private static readonly XRect After = new(50, 300, 400, 100);

    private static readonly XSolidBrush FaintBlack = new(XColor.FromArgb(64, 0, 0, 0));

    // ----- the constant alpha a gradient is painted at --------------------------------------------

    [Test, GoldenImage]
    public void AnOpaqueGradientAfterATranslucentBrushIsOpaque()
    {
        var page = Rasterize("opaque_fill", gfx =>
        {
            gfx.DrawRectangle(FaintBlack, Before);
            gfx.DrawRectangle(Across(Band, XColors.Red, XColors.Red), Band);
        });

        Expect(Within(page, Band), 255, 0, 0);
    }

    [Test, GoldenImage]
    public void TextFilledWithAnOpaqueGradientAfterATranslucentBrushIsOpaque()
    {
        var page = Rasterize("opaque_text", gfx =>
        {
            gfx.DrawRectangle(FaintBlack, Before);
            gfx.DrawString("MASK", new XFont("Liberation Sans", 90, XFontStyle.Bold),
                Across(Band, XColors.Red, XColors.Red), new XPoint(60, 240));
        });

        Count(page, Band, c => c is { R: > 250, G: < 5, B: < 5 })
            .Should().BeGreaterThan(2000, "the inside of each letter is the gradient's own red");
    }

    [Test, GoldenImage]
    public void ATranslucentGradientAfterATranslucentBrushIsFadedByItsOwnAlphaAlone()
    {
        var halfRed = XColor.FromArgb(128, 255, 0, 0);
        var page = Rasterize("translucent_fill", gfx =>
        {
            gfx.DrawRectangle(FaintBlack, Before);
            gfx.DrawRectangle(Across(Band, halfRed, halfRed), Band);
        });

        Expect(Within(page, Band), 255, 127, 127);
    }

    [Test, GoldenImage]
    public void ATranslucentBrushAfterAGradientIsStillAtItsOwnAlpha()
    {
        var page = Rasterize("brush_after", gfx =>
        {
            gfx.DrawRectangle(FaintBlack, Before);
            gfx.DrawRectangle(Across(Band, XColors.Red, XColors.Red), Band);
            gfx.DrawRectangle(FaintBlack, After);
        });

        Expect(Within(page, Before), 191, 191, 191);
        Expect(Within(page, After), 191, 191, 191);
    }

    [Test, GoldenImage]
    public void AGradientPenBetweenTheTwoDoesNotHideTheAlphaFromTheGradientFill()
    {
        var page = Rasterize("pen_between", gfx =>
        {
            gfx.DrawRectangle(FaintBlack, Before);
            gfx.DrawLine(new XPen(Across(After, XColors.Blue, XColors.Blue), 20), 50, 350, 450, 350);
            gfx.DrawRectangle(Across(Band, XColors.Red, XColors.Red), Band);
        });

        Expect(Within(page, Band), 255, 0, 0);
    }

    [Test, GoldenImage]
    public void AGradientPenAfterATranslucentPenIsOpaque()
    {
        var page = Rasterize("pen_after_pen", gfx =>
        {
            gfx.DrawLine(new XPen(FaintBlack.Color, 20), 50, 75, 450, 75);
            gfx.DrawLine(new XPen(Across(Band, XColors.Red, XColors.Red), 20), 50, 200, 450, 200);
        });

        Expect(At(page, 250, 75), 191, 191, 191);
        Expect(Within(page, Band), 255, 0, 0);
    }

    // ----- drawing and reading pixels -------------------------------------------------------------

    private static XLinearGradientBrush Across(XRect area, XColor left, XColor right) =>
        new(area, left, right, XLinearGradientMode.Horizontal);

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);

        return _rasterized.FirstPageOf(document, name);
    }

    private static void Expect(IMagickColor<byte> actual, int red, int green, int blue, int within = 3)
    {
        ((int)actual.R).Should().BeCloseTo(red, (uint)within, "that is the red expected in {0}", actual);
        ((int)actual.G).Should().BeCloseTo(green, (uint)within, "that is the green expected in {0}", actual);
        ((int)actual.B).Should().BeCloseTo(blue, (uint)within, "that is the blue expected in {0}", actual);
    }
}
