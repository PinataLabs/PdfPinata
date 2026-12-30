using System;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel.Shapes;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That what is drawn in a blend mode comes out as ISO 32000-1 11.3.5 says, whatever kind of thing
///   is drawn.
/// </summary>
[Rasterizing]
public sealed class BlendModeRenderingTests : IDisposable
{
    private readonly Rasterizations _rasterized = new("Out/BlendMode");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XRect Backdrop = new(50, 50, 400, 300);
    private static readonly XRect Shape = new(100, 100, 200, 200);

    private static readonly XColor Beneath = XColor.FromArgb(200, 120, 40);
    private static readonly XColor Above = XColor.FromArgb(90, 160, 220);

    [Test, GoldenImage]
    [Arguments(XBlendMode.Normal)]
    [Arguments(XBlendMode.Multiply)]
    [Arguments(XBlendMode.Screen)]
    [Arguments(XBlendMode.Overlay)]
    [Arguments(XBlendMode.Darken)]
    [Arguments(XBlendMode.Lighten)]
    [Arguments(XBlendMode.ColorDodge)]
    [Arguments(XBlendMode.ColorBurn)]
    [Arguments(XBlendMode.HardLight)]
    [Arguments(XBlendMode.SoftLight)]
    [Arguments(XBlendMode.Difference)]
    [Arguments(XBlendMode.Exclusion)]
    [Arguments(XBlendMode.Hue)]
    [Arguments(XBlendMode.Saturation)]
    [Arguments(XBlendMode.Color)]
    [Arguments(XBlendMode.Luminosity)]
    public void TheOverlapIsWhatTheModesFormulaSays(XBlendMode mode)
    {
        var page = Rasterize("formula_" + mode, gfx =>
        {
            gfx.BlendMode = mode;
            gfx.DrawRectangle(new XSolidBrush(Above), Shape);
        });

        Expect(Within(page, Shape), Blend(mode, Beneath, Above));
    }

    [Test, GoldenImage]
    public void AStrokeIsBlended()
    {
        var page = Rasterize("stroke", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawLine(new XPen(Above, 40), 100, 200, 300, 200);
        });

        Expect(At(page, 200, 200), Blend(XBlendMode.Multiply, Beneath, Above));
    }

    [Test, GoldenImage]
    public void TextIsBlendedAndOneStringBlendsWithTheStringBeforeIt()
    {
        var block = new XFont("Liberation Sans", 150);
        var page = Rasterize("text", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawString("\u2588", block, new XSolidBrush(Above), new XPoint(100, 220));
            gfx.DrawString("\u2588", block, new XSolidBrush(Above), new XPoint(150, 220));
        });

        var once = Blend(XBlendMode.Multiply, Beneath, Above);
        Expect(At(page, 120, 160), once);
        Expect(At(page, 180, 160), Blend(XBlendMode.Multiply, once, Above));
    }

    [Test, GoldenImage]
    public void AnImageIsBlended()
    {
        using var pixels = new MagickImage(new MagickColor((byte)90, (byte)160, (byte)220), 16, 16);
        var bytes = pixels.ToByteArray(MagickFormat.Png24);
        using var image = XImage.FromImageSource(ImageSource.FromBinary("blend", () => bytes));

        var page = Rasterize("image", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawImage(image, Shape);
        });

        Expect(Within(page, Shape), Blend(XBlendMode.Multiply, Beneath, Above));
    }

    [Test, GoldenImage]
    public void AFormDrawnInAModeIsBlended()
    {
        var page = Rasterize("form", (document, gfx) =>
        {
            var form = new XForm(document, XUnit.FromPoint(200), XUnit.FromPoint(200));
            using (var inside = XGraphics.FromForm(form))
                inside.DrawRectangle(new XSolidBrush(Above), 0, 0, 200, 200);

            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawImage(form, Shape.X, Shape.Y);
        });

        Expect(Within(page, Shape), Blend(XBlendMode.Multiply, Beneath, Above));
    }

    [Test, GoldenImage]
    public void AModeSetInsideAFormAppliesToWhatTheFormDraws()
    {
        var page = Rasterize("inside_form", (document, gfx) =>
        {
            var form = new XForm(document, XUnit.FromPoint(200), XUnit.FromPoint(200));
            using (var inside = XGraphics.FromForm(form))
            {
                inside.BlendMode = XBlendMode.Multiply;
                inside.DrawRectangle(new XSolidBrush(Above), 0, 0, 200, 200);
            }

            gfx.DrawImage(form, Shape.X, Shape.Y);
        });

        Expect(Within(page, Shape), Blend(XBlendMode.Multiply, Beneath, Above));
    }

    [Test, GoldenImage]
    public void NormalAskedForInsideAFormOverridesTheModeTheFormIsDrawnIn()
    {
        var page = Rasterize("normal_inside_form", (document, gfx) =>
        {
            var form = new XForm(document, XUnit.FromPoint(200), XUnit.FromPoint(200));
            using (var inside = XGraphics.FromForm(form))
            {
                inside.BlendMode = XBlendMode.Normal;
                inside.DrawRectangle(new XSolidBrush(Above), 0, 0, 200, 200);
            }

            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawImage(form, Shape.X, Shape.Y);
        });

        Expect(Within(page, Shape), Above);
    }

    [Test, GoldenImage]
    public void AGradientIsBlended()
    {
        var page = Rasterize("gradient", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawRectangle(new XLinearGradientBrush(Shape, Above, Above, XLinearGradientMode.Horizontal), Shape);
        });

        Expect(Within(page, Shape), Blend(XBlendMode.Multiply, Beneath, Above));
    }

    [Test, GoldenImage]
    public void ATranslucentGradientIsBlendedThroughItsMask()
    {
        var half = XColor.FromArgb(128, Above.R, Above.G, Above.B);
        var page = Rasterize("masked_gradient", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawRectangle(new XLinearGradientBrush(Shape, half, half, XLinearGradientMode.Horizontal), Shape);
        });

        var full = Blend(XBlendMode.Multiply, Beneath, Above);
        var alpha = 128 / 255.0;
        Expect(Within(page, Shape), XColor.FromArgb(
            (int)Math.Round(Beneath.R + alpha * (full.R - Beneath.R)),
            (int)Math.Round(Beneath.G + alpha * (full.G - Beneath.G)),
            (int)Math.Round(Beneath.B + alpha * (full.B - Beneath.B))));
    }

    [Test, GoldenImage]
    public void RestoreAndEndContainerPutTheModeBackOnThePage()
    {
        var first = new XRect(60, 100, 80, 200);
        var second = new XRect(160, 100, 80, 200);
        var third = new XRect(260, 100, 80, 200);

        var page = Rasterize("restore", gfx =>
        {
            var brush = new XSolidBrush(Above);
            gfx.BlendMode = XBlendMode.Multiply;

            var state = gfx.Save();
            gfx.BlendMode = XBlendMode.Screen;
            gfx.DrawRectangle(brush, first);
            gfx.Restore(state);
            gfx.DrawRectangle(brush, second);

            var container = gfx.BeginContainer();
            gfx.BlendMode = XBlendMode.Normal;
            gfx.DrawRectangle(brush, 360, 100, 40, 200);
            gfx.EndContainer(container);
            gfx.DrawRectangle(brush, third);
        });

        Expect(Within(page, first), Blend(XBlendMode.Screen, Beneath, Above));
        Expect(Within(page, second), Blend(XBlendMode.Multiply, Beneath, Above));
        Expect(Within(page, third), Blend(XBlendMode.Multiply, Beneath, Above));
        Expect(At(page, 380, 200), Above);
    }

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw) =>
        Rasterize(name, (_, gfx) => draw(gfx));

    private IMagickImage<byte> Rasterize(string name, Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);
            draw(document, gfx);
        }

        return _rasterized.FirstPageOf(document, name);
    }

    private static void Expect(IMagickColor<byte> actual, XColor expected)
    {
        ((int)actual.R).Should().BeCloseTo(expected.R, 3, "red");
        ((int)actual.G).Should().BeCloseTo(expected.G, 3, "green");
        ((int)actual.B).Should().BeCloseTo(expected.B, 3, "blue");
    }

    private static XColor Blend(XBlendMode mode, XColor backdrop, XColor source)
    {
        double[] b = [backdrop.R / 255.0, backdrop.G / 255.0, backdrop.B / 255.0];
        double[] s = [source.R / 255.0, source.G / 255.0, source.B / 255.0];

        var result = mode switch
        {
            XBlendMode.Hue => SetLum(SetSat(s, Sat(b)), Lum(b)),
            XBlendMode.Saturation => SetLum(SetSat(b, Sat(s)), Lum(b)),
            XBlendMode.Color => SetLum(s, Lum(b)),
            XBlendMode.Luminosity => SetLum(b, Lum(s)),
            _ => [Separable(mode, b[0], s[0]), Separable(mode, b[1], s[1]), Separable(mode, b[2], s[2])]
        };

        return XColor.FromArgb((int)Math.Round(result[0] * 255), (int)Math.Round(result[1] * 255),
            (int)Math.Round(result[2] * 255));
    }

    private static double Separable(XBlendMode mode, double b, double s) => mode switch
    {
        XBlendMode.Normal => s,
        XBlendMode.Multiply => b * s,
        XBlendMode.Screen => b + s - b * s,
        XBlendMode.Overlay => Separable(XBlendMode.HardLight, s, b),
        XBlendMode.Darken => Math.Min(b, s),
        XBlendMode.Lighten => Math.Max(b, s),
        XBlendMode.ColorDodge => s < 1 ? Math.Min(1, b / (1 - s)) : 1,
        XBlendMode.ColorBurn => s > 0 ? 1 - Math.Min(1, (1 - b) / s) : 0,
        XBlendMode.HardLight => s <= 0.5 ? b * 2 * s : b + (2 * s - 1) - b * (2 * s - 1),
        XBlendMode.SoftLight => s <= 0.5
            ? b - (1 - 2 * s) * b * (1 - b)
            : b + (2 * s - 1) * ((b <= 0.25 ? ((16 * b - 12) * b + 4) * b : Math.Sqrt(b)) - b),
        XBlendMode.Difference => Math.Abs(b - s),
        XBlendMode.Exclusion => b + s - 2 * b * s,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static double Lum(double[] c) => 0.3 * c[0] + 0.59 * c[1] + 0.11 * c[2];

    private static double Sat(double[] c) => Math.Max(c[0], Math.Max(c[1], c[2])) - Math.Min(c[0], Math.Min(c[1], c[2]));

    private static double[] SetLum(double[] c, double lum)
    {
        var shift = lum - Lum(c);
        double[] r = [c[0] + shift, c[1] + shift, c[2] + shift];
        var l = Lum(r);
        var min = Math.Min(r[0], Math.Min(r[1], r[2]));
        var max = Math.Max(r[0], Math.Max(r[1], r[2]));

        for (var i = 0; i < 3; i++)
        {
            if (min < 0)
                r[i] = l + (r[i] - l) * l / (l - min);
            if (max > 1)
                r[i] = l + (r[i] - l) * (1 - l) / (max - l);
        }

        return r;
    }

    private static double[] SetSat(double[] c, double sat)
    {
        var min = Math.Min(c[0], Math.Min(c[1], c[2]));
        var max = Math.Max(c[0], Math.Max(c[1], c[2]));
        double[] r = [0, 0, 0];
        if (max > min)
        {
            for (var i = 0; i < 3; i++)
                r[i] = (c[i] - min) * sat / (max - min);
        }

        return r;
    }
}
