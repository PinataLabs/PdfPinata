using System;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel.Shapes;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That what is drawn inside a transparency group scope is composed as one thing and painted
///   once, where the caller drew it, and that the page is as it was once the scope has ended.
/// </summary>
[Rasterizing]
public sealed class TransparencyGroupRenderingTests : IDisposable
{
    private readonly Rasterizations _rasterized = new("Out/TransparencyGroup");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XRect Backdrop = new(50, 50, 400, 300);
    private static readonly XRect Bounds = new(80, 80, 340, 240);
    private static readonly XRect Left = new(100, 100, 150, 200);
    private static readonly XRect Right = new(200, 100, 150, 200);

    private static readonly XColor Beneath = XColor.FromArgb(200, 120, 40);
    private static readonly XColor Above = XColor.FromArgb(90, 160, 220);

    [Test, GoldenImage]
    public void TwoShapesInAGroupAtHalfOpacityShowNoDarkerOverlap()
    {
        var page = Rasterize("half_opacity", gfx =>
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                gfx.DrawRectangle(new XSolidBrush(Above), Left);
                gfx.DrawRectangle(new XSolidBrush(Above), Right);
            }
        });

        var faded = Mix(Beneath, Above, 0.5);
        Expect(At(page, 125, 200), faded);
        Expect(At(page, 225, 200), faded);
        Expect(At(page, 325, 200), faded);
    }

    [Test, GoldenImage]
    public void TwoShapesEachAtHalfOpacityDoShowADarkerOverlap()
    {
        var half = new XSolidBrush(XColor.FromArgb(128, Above.R, Above.G, Above.B));
        var page = Rasterize("per_object", gfx =>
        {
            gfx.DrawRectangle(half, Left);
            gfx.DrawRectangle(half, Right);
        });

        var once = Mix(Beneath, Above, 128 / 255.0);
        Expect(At(page, 125, 200), once);
        Expect(At(page, 225, 200), Mix(once, Above, 128 / 255.0));
    }

    [Test, GoldenImage]
    public void ABlendModeInsideAnIsolatedGroupDoesNotSeeTheBackdropAndInsideAnotherDoes()
    {
        var isolated = Rasterize("isolated", gfx => MultiplyInAGroup(gfx, isolated: true));
        var joined = Rasterize("not_isolated", gfx => MultiplyInAGroup(gfx, isolated: false));

        Expect(Within(isolated, Left), Above);
        Expect(Within(joined, Left), Multiply(Beneath, Above));

        static void MultiplyInAGroup(XGraphics gfx, bool isolated)
        {
            using (gfx.BeginTransparencyGroup(Bounds, 1, isolated))
            {
                gfx.BlendMode = XBlendMode.Multiply;
                gfx.DrawRectangle(new XSolidBrush(Above), Left);
            }
        }
    }

    [Test, GoldenImage]
    public void TheGroupIsPaintedInTheBlendModeInForceWhenItOpened()
    {
        var page = Rasterize("blended_group", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            using (gfx.BeginTransparencyGroup(Bounds))
                gfx.DrawRectangle(new XSolidBrush(Above), Left);

            gfx.DrawRectangle(new XSolidBrush(Above), new XRect(300, 100, 100, 200));
        });

        Expect(Within(page, Left), Multiply(Beneath, Above));
        Expect(At(page, 350, 200), Multiply(Beneath, Above));
    }

    [Test, GoldenImage]
    public void NeitherTheOpacityNorAnAlphaFromOutsideCrossesTheEdgeOfTheGroup()
    {
        var opaque = new XSolidBrush(Above);
        var half = new XSolidBrush(XColor.FromArgb(128, Above.R, Above.G, Above.B));
        var before = new XRect(60, 60, 60, 60);
        var inside = new XRect(140, 60, 60, 60);
        var after = new XRect(220, 60, 60, 60);
        var halfAfter = new XRect(300, 60, 60, 60);

        var page = Rasterize("no_leak", gfx =>
        {
            gfx.DrawRectangle(half, before);

            using (gfx.BeginTransparencyGroup(new XRect(130, 50, 80, 80)))
                gfx.DrawRectangle(opaque, inside);

            using (gfx.BeginTransparencyGroup(new XRect(0, 0, 10, 10), 0.25))
                gfx.DrawRectangle(opaque, 0, 0, 10, 10);

            gfx.DrawRectangle(opaque, after);
            gfx.DrawRectangle(half, halfAfter);
        });

        var once = Mix(Beneath, Above, 128 / 255.0);
        Expect(Within(page, before), once);
        Expect(Within(page, inside), Above);
        Expect(Within(page, after), Above);
        Expect(Within(page, halfAfter), once);
    }

    [Test, GoldenImage]
    public void AModeAndAnAlphaInForceOutsideAreSetAgainInside()
    {
        var half = new XSolidBrush(XColor.FromArgb(128, Above.R, Above.G, Above.B));
        var before = new XRect(60, 60, 60, 60);
        var inside = new XRect(140, 60, 60, 60);

        var page = Rasterize("set_again", gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawRectangle(half, before);

            // Asked for and not yet written: the page is still in Multiply where the group opens.
            gfx.BlendMode = XBlendMode.Normal;
            using (gfx.BeginTransparencyGroup(new XRect(130, 50, 80, 80), 1, isolated: false))
            {
                gfx.BlendMode = XBlendMode.Multiply;
                gfx.DrawRectangle(half, inside);
            }
        });

        var multipliedAtHalf = Mix(Beneath, Multiply(Beneath, Above), 128 / 255.0);
        Expect(Within(page, before), multipliedAtHalf);
        Expect(Within(page, inside), multipliedAtHalf);
    }

    [Test, GoldenImage]
    public void TheSoftMaskOfAGradientDrawnBeforeDoesNotMaskTheGroup()
    {
        var ramp = new XRect(60, 200, 100, 100);
        var page = Rasterize("mask_taken_off", gfx =>
        {
            // Its mask is still in force afterwards, and is black everywhere but along the ramp.
            gfx.DrawRectangle(new XLinearGradientBrush(ramp, XColor.FromArgb(0, 0, 0, 0), XColors.Black,
                XLinearGradientMode.Horizontal), ramp);

            using (gfx.BeginTransparencyGroup(Bounds))
                gfx.DrawRectangle(new XSolidBrush(Above), Left);
        });

        Expect(At(page, 225, 120), Above);
    }

    [Test, GoldenImage]
    public void GroupsNest()
    {
        var page = Rasterize("nested", gfx =>
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                gfx.DrawRectangle(new XSolidBrush(Above), Left);
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                    gfx.DrawRectangle(XBrushes.Black, new XRect(300, 100, 100, 200));
            }
        });

        Expect(At(page, 125, 200), Mix(Beneath, Above, 0.5));
        Expect(At(page, 350, 200), Mix(Beneath, XColors.Black, 0.25));
    }

    [Test, GoldenImage]
    public void WhatIsDrawnOutsideTheBoundsIsClippedAwayEvenUnderARotation()
    {
        var page = Rasterize("bounds", gfx =>
        {
            gfx.RotateAtTransform(90, new XPoint(250, 200));
            using (gfx.BeginTransparencyGroup(new XRect(200, 150, 100, 100)))
                gfx.DrawRectangle(XBrushes.Black, 100, 190, 300, 20);
        });

        Expect(At(page, 250, 200), XColors.Black);
        Expect(At(page, 250, 160), XColors.Black);
        Expect(At(page, 250, 130), Beneath);
        Expect(At(page, 250, 270), Beneath);
    }

    [Test, GoldenImage]
    public void ATransformSetInsideEndsWithTheGroup()
    {
        var after = new XRect(60, 60, 60, 60);
        var page = Rasterize("transform_ends", gfx =>
        {
            using (gfx.BeginTransparencyGroup(Bounds))
            {
                gfx.TranslateTransform(100, 100);
                gfx.IntersectClip(new XRect(0, 0, 50, 50));
                gfx.DrawRectangle(XBrushes.Black, 0, 0, 200, 200);
            }

            gfx.DrawRectangle(new XSolidBrush(Above), after);
        });

        Expect(At(page, 125, 125), XColors.Black);
        Expect(At(page, 175, 175), Beneath);
        Expect(Within(page, after), Above);
    }

    [Test, GoldenImage]
    public void AGroupDrawnOnAFormIsFadedWhereTheFormIsDrawn()
    {
        var page = Rasterize("on_a_form", (document, gfx) =>
        {
            var form = new XForm(document, XUnit.FromPoint(200), XUnit.FromPoint(200));
            using (var inside = XGraphics.FromForm(form))
            {
                using (inside.BeginTransparencyGroup(new XRect(0, 0, 200, 200), 0.5))
                {
                    inside.DrawRectangle(new XSolidBrush(Above), 0, 0, 150, 200);
                    inside.DrawRectangle(new XSolidBrush(Above), 50, 0, 150, 200);
                }
            }

            gfx.DrawImage(form, 100, 100);
        });

        var faded = Mix(Beneath, Above, 0.5);
        Expect(At(page, 125, 200), faded);
        Expect(At(page, 200, 200), faded);
    }

    [Test, GoldenImage]
    public void AGroupInsideAMarkedContentScopeIsDrawn()
    {
        var page = Rasterize("in_marked_content", gfx =>
        {
            using (gfx.BeginMarkedContent(PdfTag.P))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                gfx.DrawRectangle(new XSolidBrush(Above), Left);
                gfx.DrawRectangle(new XSolidBrush(Above), Right);
            }
        });

        Expect(At(page, 225, 200), Mix(Beneath, Above, 0.5));
    }

    [Test, GoldenImage]
    public void AGradientUnderARotatedAndScaledTransformIsWhereItIsWithoutTheGroup() =>
        ShouldBeTheSameGroupedOrNot("gradient", (_, gfx) =>
        {
            gfx.TranslateTransform(120, 40);
            gfx.RotateTransform(25);
            gfx.ScaleTransform(1.4, 0.7);
            return () =>
            {
                var area = new XRect(40, 60, 180, 220);
                gfx.DrawRectangle(new XLinearGradientBrush(area, XColors.Black, XColors.Yellow,
                    XLinearGradientMode.ForwardDiagonal), area);
                gfx.DrawEllipse(new XPen(new XLinearGradientBrush(new XPoint(40, 0), new XPoint(220, 0),
                    XColors.Red, XColors.Blue), 12), 60, 300, 140, 60);
            };
        });

    [Test, GoldenImage]
    public void ATranslucentGradientUnderATransformIsMaskedWhereItIsWithoutTheGroup() =>
        ShouldBeTheSameGroupedOrNot("masked_gradient", (_, gfx) =>
        {
            gfx.TranslateTransform(120, 40);
            gfx.RotateTransform(25);
            gfx.ScaleTransform(1.4, 0.7);
            return () =>
            {
                // Filled short of where the ramp ends. Where the two edges meet, which side of the
                // mask a pixel falls on is the rasterizer's choice, and it chooses differently in
                // a group's buffer.
                var ramp = new XRect(40, 60, 180, 220);
                gfx.DrawRectangle(new XLinearGradientBrush(ramp, XColor.FromArgb(0, 0, 0, 255),
                    XColors.Black, XLinearGradientMode.Horizontal), new XRect(50, 60, 160, 220));
                gfx.DrawRectangle(new XSolidBrush(Above), 40, 300, 180, 40);
            };
        });

    [Test, GoldenImage]
    public void ARadialGradientMovedInsideTheGroupIsWhereItIsWithoutTheGroup() =>
        ShouldBeTheSameGroupedOrNot("radial", (_, gfx) => () =>
        {
            gfx.TranslateTransform(150, 150);
            gfx.RotateTransform(-15);
            gfx.DrawEllipse(new XRadialGradientBrush(new XPoint(60, 60), new XPoint(60, 60), 5, 90,
                XColors.White, XColors.Black), -30, -30, 180, 180);
        });

    [Test, GoldenImage]
    public void TextIsDrawnAsItIsWithoutTheGroup() =>
        ShouldBeTheSameGroupedOrNot("text", (_, gfx) =>
        {
            var font = new XFont("Liberation Sans", 40, XFontStyle.Bold);

            gfx.ScaleTransform(0.9, 1.1);
            return () =>
            {
                gfx.DrawString("Grouped", font, XBrushes.Black, new XPoint(60, 120));
                gfx.DrawString("text", new XFont("Liberation Sans", 30), XBrushes.DarkRed, new XPoint(200, 220));
            };
        });

    // Held to its corners, where the other drawings are held to the pixel: Ghostscript 10.06
    // draws an image in a group one device pixel narrower and shorter than the same image on
    // the page, where 10.02 and 10.08 draw the two alike.
    [Test, GoldenImage]
    public void AnImageInAGroupIsWhereItIsWithoutTheGroup()
    {
        using var pixels = new MagickImage(new MagickColor(Above.R, Above.G, Above.B), 16, 16);
        var bytes = pixels.ToByteArray(MagickFormat.Png24);
        var image = XImage.FromImageSource(ImageSource.FromBinary("grouped", () => bytes));

        var page = Rasterize("image", gfx =>
        {
            gfx.ScaleTransform(0.9, 1.1);
            using (gfx.BeginTransparencyGroup(new XRect(0, 0, 1000, 1000)))
                gfx.DrawImage(image, new XRect(60, 150, 120, 80));
        });

        var drawn = new XRect(60 * 0.9, 150 * 1.1, 120 * 0.9, 80 * 1.1);
        foreach (var corner in new[] { drawn.TopLeft, drawn.TopRight, drawn.BottomLeft, drawn.BottomRight })
        {
            var inwards = new XVector(Math.Sign(drawn.Center.X - corner.X), Math.Sign(drawn.Center.Y - corner.Y));
            Expect(At(page, corner.X + inwards.X, corner.Y + inwards.Y), Above);
            Expect(At(page, corner.X - inwards.X, corner.Y - inwards.Y), Beneath);
        }
    }

    [Test, GoldenImage]
    public void TextStateAndAPenSetOutsideAreNotMistakenForTheirDefaultsInside() =>
        ShouldBeTheSameGroupedOrNot("inherited_state", (_, gfx) =>
        {
            var font = new XFont("Liberation Sans", 30);
            var pen = new XPen(XColors.Black, 9) { DashStyle = XDashStyle.Dash, LineCap = XLineCap.Round };

            gfx.DrawString("spaced out", font, XBrushes.Black, new XPoint(60, 90), new XStringFormat
            {
                CharacterSpacing = 12, HorizontalScaling = 60, TextRise = 10
            });
            gfx.DrawString("stroked", font, new XPen(XColors.Black, 1), null, new XPoint(60, 130), XStringFormats.Default);
            gfx.DrawLine(pen, 60, 150, 400, 150);

            // The first font named inside gets the name the page gave its own first font, and
            // is the same size: only the dictionary the name is looked up in tells them apart.
            var bold = new XFont("Liberation Sans", 30, XFontStyle.Bold);
            return () =>
            {
                gfx.DrawString("plain", bold, XBrushes.Black, new XPoint(60, 220));
                gfx.DrawLine(pen, 60, 250, 400, 250);
                gfx.DrawLine(new XPen(XColors.Black, 2), 60, 280, 400, 280);
            };
        });

    [Test, GoldenImage]
    public void AClipSetOutsideStillLimitsTheGroup() =>
        ShouldBeTheSameGroupedOrNot("outer_clip", (_, gfx) =>
        {
            gfx.IntersectClip(new XRect(150, 120, 120, 90));
            return () => gfx.DrawEllipse(XBrushes.Black, 100, 100, 300, 200);
        });

    [Test, GoldenImage]
    public void OnATurnedPageTheGroupIsWhereTheDrawingIsWithoutIt() =>
        ShouldBeTheSameGroupedOrNot("turned_page", (_, gfx) => () =>
        {
            gfx.DrawRectangle(XBrushes.Black, 100, 100, 200, 60);
            gfx.DrawString("turned", new XFont("Liberation Sans", 40), XBrushes.DarkRed, new XPoint(100, 240));
        }, rotate: 90);

    /// <summary>
    ///   Draws the same thing on two pages, on the second inside a group that changes nothing,
    ///   and holds the two to be one picture.
    /// </summary>
    /// <param name="name">What the pages are written out as.</param>
    /// <param name="prepare">
    ///   Sets the page up, outside the group, and answers what is drawn inside it.
    /// </param>
    /// <param name="rotate">The /Rotate of both pages.</param>
    private void ShouldBeTheSameGroupedOrNot(string name, Func<PdfDocument, XGraphics, Action> prepare, int rotate = 0)
    {
        var document = new PdfDocument();
        foreach (var grouped in new[] { false, true })
        {
            var page = APage(document);
            page.Rotate = rotate;
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);

            var draw = prepare(document, gfx);
            using (grouped ? gfx.BeginTransparencyGroup(new XRect(0, 0, 1000, 1000)) : null)
                draw();
        }

        var pages = _rasterized.Of(document, name);

        _rasterized.Compare(pages[0], pages[1], () =>
        {
            Count(pages[0], c => c is { R: < 60, G: < 60, B: < 60 }).Should().BeGreaterThan(500,
                "something has to be drawn over the backdrop, or two blank pages would agree");

            var furthestApart = pages[0].Compare(pages[1], ErrorMetric.PeakAbsolute) * 255;
            furthestApart.Should().BeLessThanOrEqualTo(2,
                "a group that changes nothing leaves every pixel as it was, but for the rounding of a colour that goes through the group's buffer");
        });
    }

    // Tagging ends and reopens sequences around the group and inside it, and marks what the group
    // had already drawn by writing in front of it. None of that is a graphics object.
    [Test, GoldenImage]
    public void TaggingWhatIsDrawnInAGroupMovesNoPixel()
    {
        var document = new PdfDocument();
        var font = new XFont("Liberation Sans", 40);
        foreach (var tagged in new[] { false, true })
        {
            using var gfx = XGraphics.FromPdfPage(document.AddPage());
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);

            using (tagged ? gfx.BeginMarkedContent(PdfTag.P) : null)
            {
                gfx.DrawString("before", font, XBrushes.Black, 90, 100);
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                {
                    gfx.Save();
                    gfx.TranslateTransform(20, 0);
                    gfx.DrawRectangle(new XSolidBrush(Above), Left);
                    using (tagged ? gfx.BeginArtifact() : null)
                        gfx.DrawLine(new XPen(XColors.Black, 4), 100, 310, 400, 310);
                    using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                    {
                        gfx.DrawString("deep", font, XBrushes.Black, 110, 160);
                        using (tagged ? gfx.BeginMarkedContent(PdfTag.Span) : null)
                            gfx.DrawString("span", font, XBrushes.Black, 110, 220);
                        gfx.DrawString("outro", font, XBrushes.Black, 110, 280);
                    }

                    gfx.DrawRectangle(new XSolidBrush(Above), Right);
                }

                gfx.DrawString("after", font, XBrushes.Black, 90, 340);
            }
        }

        var pages = _rasterized.Of(document, "tagged_or_not");

        _rasterized.Compare(pages[0], pages[1], () =>
        {
            Count(pages[0], c => c is { R: < 60, G: < 60, B: < 60 }).Should().BeGreaterThan(500,
                "the text has to be there, or two blank pages would agree");
            (pages[0].Compare(pages[1], ErrorMetric.PeakAbsolute) * 255).Should().Be(0);
        });
    }

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw) =>
        Rasterize(name, (_, gfx) => draw(gfx));

    private IMagickImage<byte> Rasterize(string name, Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = APage(document);
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);
            draw(document, gfx);
        }

        return _rasterized.FirstPageOf(document, name);
    }

    /// <summary>
    ///   A page of the size <see cref="PageInk"/> reads pixels on. A new page is A4 or Letter by the
    ///   region of the machine.
    /// </summary>
    private static PdfPage APage(PdfDocument document)
    {
        var page = document.AddPage();
        page.Size = PageSize.A4;
        return page;
    }

    private static void Expect(IMagickColor<byte> actual, XColor expected)
    {
        ((int)actual.R).Should().BeCloseTo(expected.R, 3, "red");
        ((int)actual.G).Should().BeCloseTo(expected.G, 3, "green");
        ((int)actual.B).Should().BeCloseTo(expected.B, 3, "blue");
    }

    private static XColor Mix(XColor beneath, XColor above, double alpha) => XColor.FromArgb(
        (int)Math.Round(beneath.R + alpha * (above.R - beneath.R)),
        (int)Math.Round(beneath.G + alpha * (above.G - beneath.G)),
        (int)Math.Round(beneath.B + alpha * (above.B - beneath.B)));

    private static XColor Multiply(XColor beneath, XColor above) => XColor.FromArgb(
        (int)Math.Round(beneath.R * above.R / 255.0),
        (int)Math.Round(beneath.G * above.G / 255.0),
        (int)Math.Round(beneath.B * above.B / 255.0));
}
