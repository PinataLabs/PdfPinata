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

[Rasterizing]
public sealed class SoftMaskRenderingTests : IDisposable
{
    private readonly Rasterizations _rasterized = new("Out/SoftMask");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XRect Backdrop = new(50, 50, 400, 300);
    private static readonly XRect Area = new(100, 100, 300, 200);
    private static readonly XRect Everywhere = new(-2000, -2000, 4000, 4000);

    private static readonly XColor Beneath = XColor.FromArgb(200, 120, 40);
    private static readonly XColor Above = XColor.FromArgb(90, 160, 220);
    private static readonly XSolidBrush Paint = new(Above);

    [Test, GoldenImage]
    public void ARectangleMaskedByAGradientFadesAcrossItAndIsHiddenOutsideTheMask()
    {
        var page = Rasterize("gradient", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () =>
                gfx.DrawRectangle(new XLinearGradientBrush(Area, XColors.White, XColors.Black,
                    XLinearGradientMode.Horizontal), Area));

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, Area, across: 0.01), Mix(Beneath, Above, 0.99), within: 6);
        Expect(Within(page, Area, across: 0.99), Mix(Beneath, Above, 0.01), within: 6);

        var halfway = Within(page, Area);
        ((int)halfway.R).Should().BeInRange(Above.R + 30, Beneath.R - 30, "the middle of the ramp shows some of both");
        ((int)halfway.B).Should().BeInRange(Beneath.B + 30, Above.B - 30);

        Expect(At(page, 75, 200), Beneath);
        Expect(At(page, 425, 200), Beneath);
        Expect(At(page, 250, 75), Beneath);
        Expect(At(page, 250, 325), Beneath);
    }

    [Test, GoldenImage]
    [Arguments(XSoftMaskKind.Alpha)]
    [Arguments(XSoftMaskKind.Luminosity)]
    public void ARectangleMaskedByTextIsTheTextInTheColourOfTheRectangle(XSoftMaskKind kind)
    {
        var font = new XFont("Liberation Sans", 90, XFontStyle.Bold);
        var baseline = new XPoint(110, 230);

        var document = new PdfDocument();
        using (var gfx = OnANewPage(document))
            gfx.DrawString("MASK", font, Paint, baseline);

        using (var gfx = OnANewPage(document))
        {
            var mask = Record(gfx, Area, kind, () => gfx.DrawString("MASK", font, XBrushes.White, baseline));
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        }

        var pages = _rasterized.Of(document, "text_" + kind);

        Count(pages[0], Area, IsAbove).Should().BeGreaterThan(2000, "the word has to be drawn, or two bare pages would agree");
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    [Test, GoldenImage]
    public void AnAlphaMaskShowsContentWhereSomethingWasDrawnWhateverItsColour()
    {
        var black = new XRect(120, 120, 100, 160);
        var faint = new XRect(280, 120, 100, 160);
        var page = Rasterize("alpha", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Alpha, () =>
            {
                gfx.DrawRectangle(XBrushes.Black, black);
                gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(64, 255, 255, 255)), faint);
            });

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, black), Above);
        Expect(Within(page, faint), Mix(Beneath, Above, 64 / 255.0));
        Expect(At(page, 250, 200), Beneath, "nothing was recorded between the two");
        Expect(At(page, 75, 200), Beneath, "outside the bounds of the mask");
    }

    [Test, GoldenImage]
    public void ALuminosityMaskShowsContentByHowLightWhatWasDrawnIs()
    {
        var white = new XRect(110, 120, 80, 160);
        var grey = new XRect(210, 120, 80, 160);
        var black = new XRect(310, 120, 80, 160);
        var page = Rasterize("luminosity", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () =>
            {
                gfx.DrawRectangle(XBrushes.White, white);
                gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(128, 128, 128)), grey);
                gfx.DrawRectangle(XBrushes.Black, black);
            });

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, white), Above);
        Expect(Within(page, grey), Mix(Beneath, Above, 128 / 255.0), within: 6);
        Expect(Within(page, black), Beneath);
        Expect(At(page, 200, 200), Beneath, "nothing was recorded between them, and the mask starts black");
        Expect(At(page, 75, 200), Beneath, "outside the bounds of the mask");
    }

    [Test, GoldenImage]
    [Arguments(XSoftMaskKind.Luminosity, true, false)]
    [Arguments(XSoftMaskKind.Luminosity, false, true)]
    [Arguments(XSoftMaskKind.Luminosity, true, true)]
    [Arguments(XSoftMaskKind.Alpha, true, false)]
    [Arguments(XSoftMaskKind.Alpha, false, true)]
    [Arguments(XSoftMaskKind.Alpha, true, true)]
    public void TheMaskIsWhereItWasRecordedWhateverTheTransformIsWhereItIsApplied(XSoftMaskKind kind,
        bool turnedWhenRecorded, bool turnedWhenApplied)
    {
        var shape = new XRect(120, 90, 200, 110);

        var document = new PdfDocument();
        using (var gfx = OnANewPage(document))
        {
            if (turnedWhenRecorded)
                TurnAndStretch(gfx);
            gfx.DrawEllipse(Paint, shape);
        }

        using (var gfx = OnANewPage(document))
        {
            var outside = gfx.Save();
            if (turnedWhenRecorded)
                TurnAndStretch(gfx);
            var mask = Record(gfx, shape, kind, () => gfx.DrawEllipse(XBrushes.White, shape));
            gfx.Restore(outside);

            if (turnedWhenApplied)
            {
                gfx.TranslateTransform(300, 20);
                gfx.RotateTransform(-40);
                gfx.ScaleTransform(0.6, 1.7);
            }

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Everywhere);
        }

        var pages = _rasterized.Of(document, $"placed_{kind}_{turnedWhenRecorded}_{turnedWhenApplied}");

        Count(pages[0], IsAbove).Should().BeGreaterThan(5000);
        ShouldBeOnePicture(pages[0], pages[1]);

        static void TurnAndStretch(XGraphics gfx)
        {
            gfx.TranslateTransform(60, 120);
            gfx.RotateTransform(25);
            gfx.ScaleTransform(1.3, 0.8);
        }
    }

    [Test, GoldenImage]
    [Arguments(XSoftMaskKind.Luminosity)]
    [Arguments(XSoftMaskKind.Alpha)]
    public void WhatIsDrawnOutsideTheBoundsOfAMaskRecordedUnderATurnIsNotRecorded(XSoftMaskKind kind)
    {
        var bounds = new XRect(150, 100, 100, 100);

        var page = Rasterize("turned_bounds_" + kind, gfx =>
        {
            var upright = gfx.Save();
            gfx.RotateAtTransform(45, bounds.Center);
            var mask = Record(gfx, bounds, kind, () => gfx.DrawRectangle(XBrushes.White, Everywhere));
            gfx.Restore(upright);

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(At(page, 200, 150), Above);
        Expect(At(page, 200, 215), Above, "inside the turned bounds");
        Expect(At(page, 145, 95), Beneath, "outside the turned bounds, inside the upright box round them");
        Expect(At(page, 255, 205), Beneath, "outside the turned bounds, inside the upright box round them");
    }

    [Test, GoldenImage]
    public void NothingDrawnAfterTheScopeIsMaskedEvenInsideASaveAndRestoreThatStraddlesIt()
    {
        var shown = new XRect(100, 100, 100, 100);
        var afterInsideTheSave = new XRect(220, 100, 60, 60);
        var afterTheRestore = new XRect(300, 100, 60, 60);
        var line = new XPoint(100, 260);

        using var pixels = new MagickImage(new MagickColor(Above.R, Above.G, Above.B), 8, 8);
        var bytes = pixels.ToByteArray(MagickFormat.Png24);
        var image = XImage.FromImageSource(ImageSource.FromBinary("after_a_mask", () => bytes));
        var imageAt = new XRect(300, 200, 60, 60);

        var page = Rasterize("ends_with_the_scope", gfx =>
        {
            var mask = Record(gfx, shown, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, shown));

            var straddling = gfx.Save();
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);

            gfx.DrawRectangle(Paint, afterInsideTheSave);
            gfx.Restore(straddling);

            gfx.DrawRectangle(Paint, afterTheRestore);
            gfx.DrawLine(new XPen(Above, 10), line, new XPoint(line.X + 180, line.Y));
            gfx.DrawImage(image, imageAt);
        });

        Expect(Within(page, shown), Above);
        Expect(At(page, 210, 150), Beneath, "the masked rectangle covers the backdrop and shows only in the mask");
        Expect(Within(page, afterInsideTheSave), Above);
        Expect(Within(page, afterTheRestore), Above);
        Expect(At(page, line.X + 90, line.Y), Above);
        Expect(Within(page, imageAt), Above);
    }

    [Test, GoldenImage]
    public void AGradientBetweenTranslucentColoursIsDrawnInsideAMaskAsItIsOutsideOne()
    {
        var ramp = new XRect(100, 100, 300, 90);
        var solid = new XRect(100, 210, 300, 60);
        var after = new XRect(100, 290, 300, 40);
        var fade = new XLinearGradientBrush(ramp, XColor.FromArgb(0, 0, 0, 255), XColors.Black,
            XLinearGradientMode.Horizontal);

        var document = new PdfDocument();
        foreach (var masked in new[] { false, true })
        {
            using var gfx = OnANewPage(document);
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, Area));

            using (masked ? gfx.ApplySoftMask(mask) : gfx.BeginTransparencyGroup(Area))
            {
                gfx.DrawRectangle(fade, ramp);
                gfx.DrawRectangle(Paint, solid);
            }

            gfx.DrawRectangle(Paint, after);
        }

        var pages = _rasterized.Of(document, "translucent_gradient");

        Expect(Within(pages[1], ramp, across: 0.03), Beneath, within: 12);
        Expect(Within(pages[1], ramp, across: 0.97), XColors.Black, within: 12);
        Expect(Within(pages[1], solid), Above);
        Expect(At(pages[1], 250, 310), Above, "the gradient's own mask and the caller's are both off after the scope");
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    [Test, GoldenImage]
    public void ContentInsideTwoMasksShowsOnlyWhereBothLetIt()
    {
        var left = new XRect(100, 100, 200, 200);
        var right = new XRect(200, 100, 200, 200);
        var page = Rasterize("nested", gfx =>
        {
            var first = Record(gfx, left, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, left));
            var second = Record(gfx, right, XSoftMaskKind.Alpha, () => gfx.DrawRectangle(XBrushes.Black, right));

            using (gfx.ApplySoftMask(first))
            using (gfx.ApplySoftMask(second))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(At(page, 150, 200), Beneath);
        Expect(At(page, 250, 200), Above);
        Expect(At(page, 350, 200), Beneath);
    }

    [Test, GoldenImage]
    public void AMaskRecordedWhileAnotherIsAppliedIsNotMaskedByIt()
    {
        var narrow = new XRect(100, 100, 50, 200);
        var wide = new XRect(100, 100, 300, 200);
        var page = Rasterize("recorded_while_applied", gfx =>
        {
            var outer = Record(gfx, narrow, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, narrow));

            XSoftMask inner;
            using (gfx.ApplySoftMask(outer))
                inner = Record(gfx, wide, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, wide));

            using (gfx.ApplySoftMask(inner))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(At(page, 125, 200), Above);
        Expect(At(page, 350, 200), Above, "the mask holds what was drawn in it, not what the outer mask would have shown of it");
        Expect(At(page, 425, 200), Beneath);
    }

    [Test, GoldenImage]
    public void AMaskIsRecordedAndAppliedInsideGroupsOpenedUnderATransform()
    {
        var shape = new XRect(40, 30, 180, 120);

        var document = new PdfDocument();
        using (var gfx = OnANewPage(document))
        {
            gfx.TranslateTransform(120, 60);
            gfx.RotateTransform(15);
            gfx.DrawEllipse(Paint, shape);
        }

        using (var gfx = OnANewPage(document))
        {
            XSoftMask mask;
            gfx.TranslateTransform(120, 60);
            using (gfx.BeginTransparencyGroup(Everywhere))
            {
                gfx.RotateTransform(15);
                mask = Record(gfx, shape, XSoftMaskKind.Luminosity, () => gfx.DrawEllipse(XBrushes.White, shape));
            }

            gfx.ScaleTransform(0.5, 1.5);
            using (gfx.BeginTransparencyGroup(Everywhere))
            {
                gfx.RotateTransform(-70);
                using (gfx.ApplySoftMask(mask))
                    gfx.DrawRectangle(Paint, Everywhere);
            }
        }

        var pages = _rasterized.Of(document, "in_groups");

        Count(pages[0], IsAbove).Should().BeGreaterThan(5000);
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    [Test, GoldenImage]
    public void OneMaskAppliedTwiceOnAPageAndOnOtherPagesIsInTheSamePlaceEachTime()
    {
        var shape = new XRect(120, 90, 200, 110);

        var document = new PdfDocument();
        using (var gfx = OnANewPage(document))
            gfx.DrawEllipse(Paint, shape);

        XSoftMask mask;
        using (var gfx = OnANewPage(document))
        {
            mask = Record(gfx, shape, XSoftMaskKind.Luminosity, () => gfx.DrawEllipse(XBrushes.White, shape));

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, new XRect(0, 0, 220, 1000));

            gfx.TranslateTransform(500, 400);
            gfx.RotateTransform(180);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, new XRect(-1000, -1000, 1280, 2000));
        }

        // Shorter than the page the mask was recorded on, so the same place measured from the
        // top is a different one measured from the bottom, where PDF measures from.
        var shorter = APage(document);
        shorter.Height = XUnit.FromPoint(500);
        using (var gfx = XGraphics.FromPdfPage(shorter))
        {
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Everywhere);
        }

        const double millimetres = 25.4 / 72;
        using (var gfx = XGraphics.FromPdfPage(APage(document), XGraphicsUnit.Millimeter))
        {
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop.X * millimetres, Backdrop.Y * millimetres,
                Backdrop.Width * millimetres, Backdrop.Height * millimetres);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Everywhere);
        }

        var pages = _rasterized.Of(document, "twice_and_elsewhere");

        ShouldBeOnePicture(pages[0], pages[1]);
        ShouldBeOnePicture(pages[0], pages[3]);
        Expect(Within(pages[2], shape), Above);
        Expect(At(pages[2], shape.X + 3, shape.Y + 3), Beneath, "the corner of the bounds is outside the ellipse");
        Expect(At(pages[2], shape.X + shape.Width / 2, shape.Bottom + 12), Beneath);
        Expect(At(pages[2], shape.X + shape.Width / 2, shape.Y - 12), Beneath);
    }

    [Test, GoldenImage]
    public void ABlendModeInsideAnIsolatedMaskDoesNotSeeTheBackdropAndInsideAnotherDoes()
    {
        var isolated = Rasterize("isolated", gfx => MultiplyUnderAMask(gfx, isolated: true));
        var joined = Rasterize("not_isolated", gfx => MultiplyUnderAMask(gfx, isolated: false));

        Expect(Within(isolated, Area), Above);
        Expect(Within(joined, Area), Multiply(Beneath, Above));
        Expect(At(joined, 75, 200), Beneath);

        static void MultiplyUnderAMask(XGraphics gfx, bool isolated)
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, Area));
            using (gfx.ApplySoftMask(mask, isolated))
            {
                gfx.BlendMode = XBlendMode.Multiply;
                gfx.DrawRectangle(Paint, Backdrop);
            }
        }
    }

    [Test, GoldenImage]
    public void TheMaskedContentIsPaintedInTheBlendModeInForceWhenTheScopeOpened()
    {
        var page = Rasterize("blended", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, Area));
            gfx.BlendMode = XBlendMode.Multiply;
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, Area), Multiply(Beneath, Above));
        Expect(At(page, 75, 200), Beneath);
    }

    [Test, GoldenImage]
    public void TwoOverlappingShapesUnderAHalfGreyMaskShowNoDarkerOverlap()
    {
        var left = new XRect(100, 100, 200, 200);
        var right = new XRect(200, 100, 200, 200);
        var page = Rasterize("composed_first", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Alpha, () =>
                gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(128, 0, 0, 0)), Area));

            using (gfx.ApplySoftMask(mask))
            {
                gfx.DrawRectangle(Paint, left);
                gfx.DrawRectangle(Paint, right);
            }
        });

        var faded = Mix(Beneath, Above, 128 / 255.0);
        Expect(At(page, 150, 200), faded);
        Expect(At(page, 250, 200), faded);
        Expect(At(page, 350, 200), faded);
    }

    [Test, GoldenImage]
    public void WhatWasRecordedDoesNotDependOnTheStateInForceWhereTheMaskIsApplied()
    {
        var wide = new XPen(XColors.White, 60);
        var font = new XFont("Liberation Sans", 60, XFontStyle.Bold);
        var word = new XPoint(110, 280);

        var page = Rasterize("own_state", gfx =>
        {
            gfx.DrawLine(wide, 60, 20, 400, 20);
            gfx.DrawString("xx", font, XBrushes.White, new XPoint(60, 45));

            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () =>
            {
                gfx.DrawLine(wide, 100, 150, 400, 150);
                gfx.DrawString("MMMM", font, XBrushes.White, word);
            });

            gfx.DrawLine(new XPen(XColors.Black, 1), 60, 30, 400, 30);
            gfx.DrawString("xx", font, new XPen(XColors.Black, 1), null, new XPoint(60, 45),
                new XStringFormat { CharacterSpacing = 40, HorizontalScaling = 40, TextRise = 30 });

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(At(page, 250, 125), Above, "the line is sixty points wide");
        Expect(At(page, 250, 175), Above);
        Count(page, new XRect(word.X, word.Y - 44, 200, 44), IsAbove).Should().BeGreaterThan(
            Count(page, new XRect(word.X + 200, word.Y - 44, 90, 44), IsAbove) * 20,
            "four letters set solid end two hundred points along, and letters spaced out or squeezed would not");
    }

    [Test, GoldenImage]
    public void ABlackLineRecordedInAMaskIsBlackWhateverWasStrokedLastWhereTheMaskIsApplied()
    {
        var page = Rasterize("black_stroke", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () =>
            {
                gfx.DrawRectangle(XBrushes.White, Area);
                gfx.DrawLine(new XPen(XColors.Black, 60), 100, 200, 400, 200);
            });

            gfx.DrawLine(new XPen(XColors.White, 1), 60, 30, 400, 30);

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(At(page, 250, 200), Beneath, "the line hides what is under it");
        Expect(At(page, 250, 130), Above);
    }

    [Test, GoldenImage]
    public void InADocumentOfAVersionBeforeTransparencyTheContentIsDrawnUnmaskedInsideTheBoundsOfTheMask()
    {
        var page = Rasterize("version_13", (document, gfx) =>
        {
            document.Version = 13;
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.Black, Area));

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, Area), Above);
        Expect(At(page, 75, 75), Beneath, "outside the bounds of the mask");
    }

    [Test, GoldenImage]
    public void AnImageAndAStrokeAreRecordedAsAMask()
    {
        using var pixels = new MagickImage(MagickColors.White, 8, 8);
        var bytes = pixels.ToByteArray(MagickFormat.Png24);
        var image = XImage.FromImageSource(ImageSource.FromBinary("white_mask", () => bytes));
        var imageAt = new XRect(110, 110, 100, 100);

        var page = Rasterize("image", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () =>
            {
                gfx.DrawImage(image, imageAt);
                gfx.DrawEllipse(new XPen(XColors.White, 20), 260, 130, 100, 100);
            });

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, imageAt), Above);
        Expect(At(page, 260, 180), Above, "on the ring");
        Expect(At(page, 310, 180), Beneath, "inside the ring");
    }

    [Test, GoldenImage]
    public void AMaskRecordedAndAppliedOnAFormIsWhereTheFormIsDrawn()
    {
        var page = Rasterize("on_a_form", (document, gfx) =>
        {
            var form = new XForm(document, XUnit.FromPoint(200), XUnit.FromPoint(200));
            using (var inside = XGraphics.FromForm(form))
            {
                var shape = new XRect(20, 20, 100, 160);
                var mask = Record(inside, shape, XSoftMaskKind.Luminosity, () => inside.DrawRectangle(XBrushes.White, shape));

                inside.TranslateTransform(30, 0);
                using (inside.ApplySoftMask(mask))
                    inside.DrawRectangle(Paint, -30, 0, 230, 200);
            }

            gfx.DrawImage(form, 100, 100);
        });

        Expect(At(page, 125, 200), Above);
        Expect(At(page, 215, 200), Above);
        Expect(At(page, 235, 200), Beneath, "the mask did not move with the transform it was applied under");
        Expect(At(page, 110, 200), Beneath);
    }

    [Test, GoldenImage]
    public void OnATurnedPageTheMaskIsWhereItWasRecorded()
    {
        var shape = new XRect(100, 100, 200, 60);

        var document = new PdfDocument();
        foreach (var masked in new[] { false, true })
        {
            var page = APage(document);
            page.Rotate = 90;
            using var gfx = XGraphics.FromPdfPage(page);
            gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);

            if (!masked)
            {
                gfx.DrawRectangle(Paint, shape);
                continue;
            }

            var mask = Record(gfx, shape, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, shape));
            gfx.RotateTransform(10);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Everywhere);
        }

        var pages = _rasterized.Of(document, "turned_page");

        Count(pages[0], IsAbove).Should().BeGreaterThan(5000);
        ShouldBeOnePicture(pages[0], pages[1]);
    }

    [Test, GoldenImage]
    public void InADocumentThatWritesCmykALuminosityMaskStillReadsWhiteAndBlack()
    {
        var white = new XRect(110, 120, 130, 160);
        var black = new XRect(260, 120, 130, 160);

        var document = new PdfDocument();
        document.Options.ColorMode = PdfColorMode.Cmyk;
        using (var gfx = XGraphics.FromPdfPage(APage(document)))
        {
            gfx.DrawRectangle(XBrushes.White, Backdrop);
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () =>
            {
                gfx.DrawRectangle(XBrushes.White, white);
                gfx.DrawRectangle(XBrushes.Black, black);
            });

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Black, Backdrop);
        }

        // Handed back as a CMYK raster, whose channels would read here as cyan, magenta and yellow.
        var page = _rasterized.FirstPageOf(document, "cmyk");
        page.ColorSpace = ColorSpace.sRGB;

        ((int)Within(page, white).G).Should().BeLessThan(60, "black shows through the white of the mask");
        ((int)Within(page, black).G).Should().BeGreaterThan(240, "and not through its black");
        ((int)At(page, 75, 200).G).Should().BeGreaterThan(240, "nor outside its bounds");
    }

    [Test, GoldenImage]
    public void AMaskedScopeInsideAMarkedContentScopeIsDrawn()
    {
        var page = Rasterize("in_marked_content", gfx =>
        {
            var mask = Record(gfx, Area, XSoftMaskKind.Luminosity, () => gfx.DrawRectangle(XBrushes.White, Area));
            using (gfx.BeginMarkedContent(PdfTag.P))
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Backdrop);
        });

        Expect(Within(page, Area), Above);
        Expect(At(page, 75, 200), Beneath);
    }

    // The transform that puts such a mask in place is too small for the seven decimals of a number, and
    // in the second case too small to be inverted.
    [Test, GoldenImage]
    [Arguments(1e-4, 300)]
    [Arguments(1e-4, 30000)]
    public void AMaskRecordedFarReducedAndAppliedFarEnlargedIsWhereItWasRecorded(double recorded, double applied)
    {
        static XRect Under(double scale, XRect rect) =>
            new(rect.X / scale, rect.Y / scale, rect.Width / scale, rect.Height / scale);

        var pages = new[] { (Recorded: 1d, Applied: 1d), (Recorded: recorded, Applied: applied) };
        var shown = Array.ConvertAll(pages, scales => Rasterize($"far_{scales.Recorded}_{scales.Applied}", gfx =>
        {
            var outside = gfx.Save();
            gfx.ScaleTransform(scales.Recorded);
            var mask = Record(gfx, Under(scales.Recorded, Backdrop), XSoftMaskKind.Alpha, () =>
                gfx.DrawEllipse(XBrushes.Black, Under(scales.Recorded, Area)));
            gfx.Restore(outside);

            gfx.ScaleTransform(scales.Applied);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(Paint, Under(scales.Applied, Everywhere));
        }));

        Expect(Within(shown[0], Area), Above);
        ShouldBeOnePicture(shown[0], shown[1]);
    }

    private static XSoftMask Record(XGraphics gfx, XRect bounds, XSoftMaskKind kind, Action draw)
    {
        using (gfx.BeginSoftMask(bounds, kind, out var mask))
        {
            draw();
            return mask;
        }
    }

    private static XGraphics OnANewPage(PdfDocument document)
    {
        var gfx = XGraphics.FromPdfPage(APage(document));
        gfx.DrawRectangle(new XSolidBrush(Beneath), Backdrop);
        return gfx;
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

    private IMagickImage<byte> Rasterize(string name, Action<XGraphics> draw) =>
        Rasterize(name, (_, gfx) => draw(gfx));

    private IMagickImage<byte> Rasterize(string name, Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        using (var gfx = OnANewPage(document))
            draw(document, gfx);

        return _rasterized.FirstPageOf(document, name);
    }

    /// <summary>
    ///   Holds two pages to be one picture, but for the pixels along an edge, which a rasterizer
    ///   shades one way when it fills a shape and another when it fills through a mask of it.
    /// </summary>
    private void ShouldBeOnePicture(IMagickImage<byte> expected, IMagickImage<byte> actual)
    {
        using var difference = expected.Clone();
        difference.Composite(actual, CompositeOperator.Difference);

        var apart = Count(difference, c => c.R > 40 || c.G > 40 || c.B > 40);
        var share = apart / (double)(difference.Width * difference.Height);
        _rasterized.Compare(expected, actual, () =>
            share.Should().BeLessThan(0.0005, "the two pages show the same thing in the same place"));
    }

    private static bool IsAbove(IMagickColor<byte> colour) =>
        Math.Abs(colour.R - Above.R) < 12 && Math.Abs(colour.G - Above.G) < 12 && Math.Abs(colour.B - Above.B) < 12;

    private static void Expect(IMagickColor<byte> actual, XColor expected, string because = "", int within = 3)
    {
        ((int)actual.R).Should().BeCloseTo(expected.R, (uint)within, "red: " + because);
        ((int)actual.G).Should().BeCloseTo(expected.G, (uint)within, "green: " + because);
        ((int)actual.B).Should().BeCloseTo(expected.B, (uint)within, "blue: " + because);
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
