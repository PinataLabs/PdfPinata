using System;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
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

    // ----- the soft mask of a translucent gradient ------------------------------------------------

    /// <summary>
    ///   Gone by the right of the page's drawing, so what is masked by it cannot be seen there.
    /// </summary>
    private static XLinearGradientBrush FadingOut() => Across(Band, XColors.Red, XColor.FromArgb(0, 255, 0, 0));

    private static readonly XColor Green = XColor.FromArgb(0, 128, 0);

    [Test, GoldenImage]
    [Arguments("form")]
    [Arguments("image")]
    [Arguments("part of an image")]
    [Arguments("line")]
    [Arguments("curve")]
    [Arguments("outline")]
    public void WhatIsDrawnAfterATranslucentGradientIsNotMaskedByIt(string kind)
    {
        var page = Rasterize("after_" + kind.Replace(' ', '_'), (document, gfx) =>
        {
            gfx.DrawRectangle(FadingOut(), Band);
            DrawGreen(document, gfx, kind);
        });

        ExpectGreen(Within(page, After, 0.05));
        ExpectGreen(Within(page, After, 0.95));
    }

    private static void DrawGreen(PdfDocument document, XGraphics gfx, string kind)
    {
        var pen = new XPen(Green, 30);
        switch (kind)
        {
            case "form":
                var form = new XForm(document, After.Size);
                using (var inForm = XGraphics.FromForm(form))
                    inForm.DrawRectangle(new XSolidBrush(Green), 0, 0, After.Width, After.Height);
                gfx.DrawImage(form, After);
                break;
            case "image":
                gfx.DrawImage(GreenImage(), After);
                break;
            case "part of an image":
                gfx.DrawImage(GreenImage(), After, new XRect(1, 1, 4, 4), XGraphicsUnit.Point);
                break;
            case "line":
                gfx.DrawLine(pen, After.Left, 350, After.Right, 350);
                break;
            case "curve":
                gfx.DrawBezier(pen, After.Left, 350, 150, 350, 350, 350, After.Right, 350);
                break;
            case "outline":
                gfx.DrawRectangle(pen, After.X, 350, After.Width, 60);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static XImage GreenImage()
    {
        using var picture = new MagickImage(new MagickColor(0, 128, 0), 8, 8) { Format = MagickFormat.Png };
        var png = picture.ToByteArray();
        return XImage.FromStream(() => new System.IO.MemoryStream(png));
    }

    [Test, GoldenImage]
    [Arguments("rectangle")]
    [Arguments("rounded rectangle")]
    [Arguments("ellipse")]
    [Arguments("polygon")]
    [Arguments("pie")]
    [Arguments("closed curve")]
    [Arguments("path")]
    public void ASolidOutlineRoundATranslucentGradientIsNotMaskedByIt(string shape)
    {
        var page = Rasterize("outline_" + shape.Replace(' ', '_'), gfx =>
            DrawShape(gfx, shape, new XPen(Green, 20), FadingOut()));

        // The right edge at the middle is on the outline of every one of the shapes.
        ExpectGreen(At(page, Band.Right, 200));
        ExpectGreen(At(page, Band.Right - 7, 200), "the outline covers the fill on its inner half");

        var faded = At(page, 400, 200);
        ((int)faded.G).Should().BeInRange(200, 240, "the fill is still faded by its own mask");
        ((int)faded.R).Should().BeGreaterThan(250);
    }

    [Test, GoldenImage]
    public void AFillInsideATranslucentGradientPenIsNotMaskedByIt()
    {
        var page = Rasterize("gradient_pen", gfx =>
            gfx.DrawRectangle(new XPen(FadingOut(), 20), new XSolidBrush(Green), Band));

        ExpectGreen(At(page, 400, 200));
        Expect(At(page, Band.Left, 200), 255, 0, 0, within: 6);

        var faded = At(page, 400, Band.Top - 5);
        ((int)faded.G).Should().BeInRange(200, 240, "the stroke is still faded by its own mask");
        ((int)faded.R).Should().BeGreaterThan(250);
    }

    [Test, GoldenImage]
    public void TwoTranslucentGradientsInOneCallAreEachFadedByTheirOwnMask()
    {
        var fadingIn = Across(Band, XColor.FromArgb(0, 0, 0, 255), XColors.Blue);
        var page = Rasterize("two_gradients", gfx => gfx.DrawRectangle(new XPen(fadingIn, 20), FadingOut(), Band));

        Expect(At(page, 70, 200), 255, 13, 13, within: 6);
        Expect(At(page, 430, 200), 255, 242, 242, within: 6);
        Expect(At(page, 70, Band.Top - 5), 242, 242, 255, within: 6);
        Expect(At(page, 430, Band.Top - 5), 13, 13, 255, within: 6);
    }

    [Test, GoldenImage]
    [Arguments(XFontStyle.Regular)]
    [Arguments(XFontStyle.Bold)]
    public void TextInsideATranslucentGradientPenIsNotMaskedByIt(XFontStyle style)
    {
        var font = new XFont("Liberation Sans", 90, style);
        var at = new XPoint(300, 240);

        var plain = Rasterize("text_plain", gfx => gfx.DrawString("MH", font, new XSolidBrush(Green), at));
        var stroked = Rasterize("text_gradient_pen", gfx =>
            gfx.DrawString("MH", font, new XPen(FadingOut(), 1), new XSolidBrush(Green), at));

        var whole = Count(plain, IsGreen);
        whole.Should().BeGreaterThan(2000);
        Count(stroked, IsGreen).Should().BeGreaterThan((int)(whole * 0.7), "only the edge of each letter is under the pen");
    }

    [Test]
    public void TextPaintedTwiceIsReadOnce()
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            gfx.DrawString("once", new XFont("Liberation Sans", 40), new XPen(FadingOut(), 1), XBrushes.Green, 60, 200);
            gfx.DrawString("more", new XFont("Liberation Sans", 40), XBrushes.Green, 60, 260);
        }

        PdfTextExtractor.ExtractText(document.Reopened().Pages[0]).Should().Be("once\nmore");
    }

    [Test, GoldenImage]
    public void InsideACallersSoftMaskTheSameDrawingsAreStillMasked()
    {
        var page = Rasterize("callers_mask", (document, gfx) =>
        {
            XSoftMask mask;
            using (gfx.BeginSoftMask(new XRect(0, 0, 595, 842), XSoftMaskKind.Luminosity, out mask))
                gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(128, 128, 128)), 0, 0, 595, 842);

            using (gfx.ApplySoftMask(mask))
            {
                gfx.DrawRectangle(new XPen(Green, 20), FadingOut(), Band);
                DrawGreen(document, gfx, "form");
                gfx.DrawLine(new XPen(Green, 20), 50, 450, 450, 450);
            }
        });

        foreach (var at in new[] { At(page, Band.Right, 200), Within(page, After, 0.95), At(page, 430, 450) })
            Expect(at, 127, 191, 127, within: 6);
    }

    private static void DrawShape(XGraphics gfx, string shape, XPen pen, XBrush brush)
    {
        XPoint[] diamond = [new(50, 200), new(250, 150), new(450, 130), new(450, 270), new(250, 250)];
        switch (shape)
        {
            case "rectangle":
                gfx.DrawRectangle(pen, brush, Band);
                break;
            case "rounded rectangle":
                gfx.DrawRoundedRectangle(pen, brush, Band, new XSize(20, 20));
                break;
            case "ellipse":
                gfx.DrawEllipse(pen, brush, Band);
                break;
            case "polygon":
                gfx.DrawPolygon(pen, brush, diamond, XFillMode.Winding);
                break;
            case "pie":
                gfx.DrawPie(pen, brush, Band, -170, 340);
                break;
            case "closed curve":
                gfx.DrawClosedCurve(pen, brush, diamond, XFillMode.Winding, 0);
                break;
            case "path":
                var path = new XGraphicsPath();
                path.AddRectangle(Band);
                gfx.DrawPath(pen, brush, path);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }
    }

    private static bool IsGreen(IMagickColor<byte> c) => c is { R: < 10, G: > 118 and < 138, B: < 10 };

    private static void ExpectGreen(IMagickColor<byte> actual, string because = "it is opaque") =>
        IsGreen(actual).Should().BeTrue("{0}, and this is {1}", because, actual);

    // ----- drawing and reading pixels -------------------------------------------------------------

    private static XLinearGradientBrush Across(XRect area, XColor left, XColor right) =>
        new(area, left, right, XLinearGradientMode.Horizontal);

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw) =>
        Rasterize(name, (_, gfx) => draw(gfx));

    private IMagickImage<byte> Rasterize(string name, Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(document, gfx);

        return _rasterized.FirstPageOf(document, name);
    }

    private static void Expect(IMagickColor<byte> actual, int red, int green, int blue, int within = 3)
    {
        ((int)actual.R).Should().BeCloseTo(red, (uint)within, "that is the red expected in {0}", actual);
        ((int)actual.G).Should().BeCloseTo(green, (uint)within, "that is the green expected in {0}", actual);
        ((int)actual.B).Should().BeCloseTo(blue, (uint)within, "that is the blue expected in {0}", actual);
    }
}
