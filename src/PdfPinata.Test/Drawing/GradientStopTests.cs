using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   Which stop lists a gradient brush takes, and what is written for the ones that say no more
///   than two colours do.
/// </summary>
public class GradientStopTests
{
    private static readonly XRect Box = new(20, 20, 200, 100);

    [Test]
    [Arguments(-0.001)]
    [Arguments(1.001)]
    [Arguments(double.NaN)]
    public void AnOffsetOutsideTheGradientIsRefused(double offset)
    {
        var make = () => new XGradientStop(XColors.Red, offset);

        make.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*outside 0..1*");
    }

    [Test]
    public void OffsetsThatGoBackwardsAreRefused()
    {
        ShouldBeRefused<ArgumentException>("*go backwards: stop 2 is at 0.25, after 0.5*",
            new(XColors.Red, 0), new(XColors.Lime, 0.5), new(XColors.Blue, 0.25));
    }

    [Test]
    public void FewerThanTwoStopsAreRefused()
    {
        ShouldBeRefused<ArgumentException>("*at least two stops, and the list has 0*");
        ShouldBeRefused<ArgumentException>("*at least two stops, and the list has 1*", new XGradientStop(XColors.Red, 0));
    }

    [Test]
    public void AListOfOpaqueStopsWritesNoSoftMask()
    {
        var written = Written(new XLinearGradientBrush(Box, (XGradientStop[])
            [new(XColors.Red, 0), new(XColors.Lime, 0.5), new(XColors.Blue, 1)], XLinearGradientMode.Horizontal));

        written.Should().NotContain("/SMask");
    }

    [Test]
    public void AListWithATranslucentStopBreaksPdfA1()
    {
        var document = new PdfDocument { Options = { Conformance = PdfAConformance.PdfA1B } };
        document.Info.Title = "Translucent stop";
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            gfx.DrawRectangle(new XLinearGradientBrush(Box, (XGradientStop[])
            [
                new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Lime), 0.5), new(XColors.Blue, 1)
            ], XLinearGradientMode.Horizontal), Box);
        }

        var saving = () => document.Save(new MemoryStream(), false);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-1*transparency*");
    }

    [Test]
    public void TheListIsCopied()
    {
        var stops = new List<XGradientStop> { new(XColors.Red, 0), new(XColors.Blue, 1) };
        var brush = new XLinearGradientBrush(Box, stops, XLinearGradientMode.Horizontal);
        var before = Written(brush);

        stops[0] = new XGradientStop(XColors.Lime, 0);

        Written(brush).Should().Be(before);
    }

    [Test]
    [Arguments(PdfColorMode.Rgb)]
    [Arguments(PdfColorMode.Cmyk)]
    public void TwoStopsAtTheEndsAreWrittenAsTwoColoursAre(PdfColorMode mode)
    {
        // Mixed spaces, and alpha, so that the conversion and the soft mask are compared too.
        var first = XColor.FromArgb(100, 200, 30, 40);
        var second = XColor.FromCmyk(0.1, 0.9, 0.2, 0.3);
        XGradientStop[] stops = [new(first, 0), new(second, 1)];
        var from = new XPoint(20, 20);
        var to = new XPoint(220, 120);

        Written(new XLinearGradientBrush(from, to, stops), mode)
            .Should().Be(Written(new XLinearGradientBrush(from, to, first, second), mode));
        Written(new XLinearGradientBrush(Box, stops, XLinearGradientMode.Vertical), mode)
            .Should().Be(Written(new XLinearGradientBrush(Box, first, second, XLinearGradientMode.Vertical), mode));
        Written(new XRadialGradientBrush(from, to, 1, 90, stops), mode)
            .Should().Be(Written(new XRadialGradientBrush(from, to, 1, 90, first, second), mode));
        Written(new XRadialGradientBrush(from, 1, 90, stops), mode)
            .Should().Be(Written(new XRadialGradientBrush(from, 1, 90, first, second), mode));
    }

    [Test]
    public void TheBoundsOfAStitchingFunctionIncreaseInsideItsDomain()
    {
        var bounds = BoundsOf(new XLinearGradientBrush(Box, (XGradientStop[])
        [
            new(XColors.Red, 0), new(XColors.Lime, 0), new(XColors.Blue, 0.5), new(XColors.Red, 0.5),
            new(XColors.Lime, 0.5), new(XColors.Blue, 1), new(XColors.Red, 1)
        ], XLinearGradientMode.Horizontal));

        bounds.Should().Equal(0.000005, 0.5, 0.999995);
    }

    private static double[] BoundsOf(XBrush brush)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            gfx.DrawRectangle(brush, Box);
        }

        using var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        var page = PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Modify).Pages[0];

        var bounds = page.Elements.GetDictionary("/Resources").Elements.GetDictionary("/Pattern")
            .Elements.GetDictionary("/Pa0").Elements.GetDictionary("/Shading")
            .Elements.GetDictionary("/Function").Elements.GetArray("/Bounds");
        return [..Enumerable.Range(0, bounds.Elements.Count).Select(bounds.Elements.GetReal)];
    }

    private static void ShouldBeRefused<T>(string message, params XGradientStop[] stops) where T : Exception
    {
        var from = new XPoint(0, 0);
        var to = new XPoint(100, 0);

        Func<XBrush>[] brushes =
        [
            () => new XLinearGradientBrush(from, to, stops),
            () => new XLinearGradientBrush(Box, stops, XLinearGradientMode.Horizontal),
            () => new XRadialGradientBrush(from, to, 0, 10, stops),
            () => new XRadialGradientBrush(from, 0, 10, stops)
        ];

        foreach (var brush in brushes)
            brush.Should().Throw<T>().WithMessage(message);
    }

    private static string Written(XBrush brush, PdfColorMode mode = PdfColorMode.Rgb)
    {
        var document = new PdfDocument();
        document.Options.ColorMode = mode;
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawRectangle(brush, Box);
        }

        return GradientOutput.Of(document);
    }
}
