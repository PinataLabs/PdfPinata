using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   That a gradient is written in one colour space where <see cref="PdfColorMode.Undefined"/> leaves
///   it to the colours to say which: CMYK where every stop is, and otherwise RGB.
/// </summary>
public sealed class UndefinedModeGradientTests : IDisposable
{
    private readonly Rasterizations _rasterized = new("Out/UndefinedModeGradients");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XRect Area = new(0, 0, 120, 80);
    private static readonly XPoint Middle = new(60, 40);

    private static readonly XColor Ink = XColor.FromCmyk(0.9, 0.1, 0.2, 0.05);
    private static readonly XColor OtherInk = XColor.FromCmyk(0.05, 0.3, 0.8, 0.1);

    private static readonly Dictionary<string, Func<XGradientStop[], XBaseGradientBrush>> Kinds = new()
    {
        ["linear"] = stops => new XLinearGradientBrush(new XPoint(0, 0), new XPoint(120, 0), stops),
        ["radial"] = stops => new XRadialGradientBrush(Middle, 0, 75, stops),
        ["conic"] = stops => new XConicGradientBrush(Middle, 0, stops),
        ["linear repeated"] = stops =>
            new XLinearGradientBrush(new XPoint(0, 0), new XPoint(40, 0), stops) { Repeat = true },
        ["radial repeated"] = stops => new XRadialGradientBrush(Middle, 0, 25, stops) { Repeat = true },
        ["conic repeated"] = stops => new XConicGradientBrush(Middle, 0, Within(0.25, stops)) { Repeat = true },
        ["linear averaged"] = stops =>
            new XLinearGradientBrush(new XPoint(0, 0), new XPoint(0.01, 0), stops) { Repeat = true },
        ["radial averaged"] = stops => new XRadialGradientBrush(Middle, 0, 0.01, stops) { Repeat = true },
        ["conic averaged"] = stops => new XConicGradientBrush(Middle, 0, Within(1e-5, stops)) { Repeat = true }
    };

    private static XGradientStop[] Within(double period, XGradientStop[] stops) =>
        Array.ConvertAll(stops, stop => new XGradientStop(stop.Color, stop.Offset * period));

    private static readonly Dictionary<string, XColor[]> InksAlone = new()
    {
        ["two"] = [Ink, OtherInk],
        ["three"] = [Ink, XColor.FromCmyk(0, 0.9, 0.1, 0), OtherInk],
        ["translucent"] = [Ink, XColor.FromCmyk(0.3, 0.05, 0.3, 0.8, 0.1)]
    };

    private static readonly Dictionary<string, XColor[]> Mixtures = new()
    {
        ["ink first"] = [Ink, XColors.Blue],
        ["ink last"] = [XColors.Blue, Ink],
        ["ink between"] = [XColors.Red, Ink, XColors.Blue],
        ["ink and grey"] = [Ink, XColor.FromGrayScale(0.3)],
        ["translucent ink"] = [XColors.Blue, XColor.FromCmyk(0.3, 0.9, 0.1, 0.2, 0.05)],
        ["ink and translucent"] = [Ink, XColor.FromArgb(77, 0, 0, 255)]
    };

    private static readonly Dictionary<string, XColor[]> NoInk = new()
    {
        ["two"] = [XColors.Red, XColors.Blue],
        ["three"] = [XColors.Red, XColors.Lime, XColors.Blue],
        ["translucent"] = [XColors.Red, XColor.FromArgb(77, 0, 0, 255)],
        ["grey"] = [XColors.Red, XColor.FromGrayScale(0.3)]
    };

    public static IEnumerable<(string, string)> InkCases() => Cases(InksAlone);

    public static IEnumerable<(string, string)> MixedCases() => Cases(Mixtures);

    public static IEnumerable<(string, string)> CasesWithoutInk() => Cases(NoInk);

    private static IEnumerable<(string, string)> Cases(Dictionary<string, XColor[]> colours) =>
        Kinds.Keys.SelectMany(_ => colours.Keys, (kind, list) => (kind, list));

    [Test]
    [MethodDataSource(nameof(InkCases))]
    public void AGradientOfInksAloneIsWrittenAsACmykDocumentWritesIt(string kind, string list)
    {
        var written = Written(PdfColorMode.Undefined, kind, InksAlone[list]);

        ShouldBeWrittenIn("/DeviceCMYK", 4, written);
        written.Text.Should().Be(Written(PdfColorMode.Cmyk, kind, InksAlone[list]).Text);
    }

    [Test]
    [MethodDataSource(nameof(MixedCases))]
    public void AGradientOfInksAndOtherColoursIsWrittenAsAnRgbDocumentWritesIt(string kind, string list)
    {
        var written = Written(PdfColorMode.Undefined, kind, Mixtures[list]);

        ShouldBeWrittenIn("/DeviceRGB", 3, written);
        written.Text.Should().Be(Written(PdfColorMode.Rgb, kind, Mixtures[list]).Text);
    }

    [Test]
    [MethodDataSource(nameof(CasesWithoutInk))]
    public void AGradientWithNoInkInItIsWrittenAsAnRgbDocumentWritesIt(string kind, string list)
    {
        var written = Written(PdfColorMode.Undefined, kind, NoInk[list]);

        ShouldBeWrittenIn("/DeviceRGB", 3, written);
        written.Text.Should().Be(Written(PdfColorMode.Rgb, kind, NoInk[list]).Text);
    }

    [Test]
    public void TheInksAreTheOnesGiven()
    {
        Written(PdfColorMode.Undefined, "linear", InksAlone["two"]).Text.Should()
            .Contain("/C0[ 0.9 0.1 0.2 0.05 ]").And.Contain("/C1[ 0.05 0.3 0.8 0.1 ]");
    }

    [Test]
    public void AGreyKeepsTheAlphaItWasGiven()
    {
        var grey = XColor.FromGrayScale(0.3);
        grey.A = 0.5;

        Written(PdfColorMode.Undefined, "linear", [XColors.Red, grey]).Text.Should().Contain("/C1[ 0.5 ]");
    }

    [Test, GoldenImage, Rasterizing]
    [Arguments(PdfColorMode.Cmyk)]
    [Arguments(PdfColorMode.Rgb)]
    public void EveryKindOfGradientIsDrawn(PdfColorMode same)
    {
        var lists = same == PdfColorMode.Cmyk ? InksAlone : Mixtures;
        var drawn = _rasterized.FirstPageOf(AllKinds(PdfColorMode.Undefined, lists), $"undefined_as_{same}");
        var expected = _rasterized.FirstPageOf(AllKinds(same, lists), $"{same}");

        _rasterized.ShouldBeOnePicture(expected, drawn);
        foreach (var (row, column, _, _) in Cells(lists))
            At(drawn, Left(column) + 20, Top(row) + 20).Should().NotBe(At(drawn, 2, 2), $"cell {row}, {column} has paint on it");
    }

    [Test, GoldenImage, Rasterizing]
    public void TheColoursDrawnAreTheStops()
    {
        var cyan = XColor.FromCmyk(1, 0, 0, 0);
        var yellow = XColor.FromCmyk(0, 0, 1, 0);

        var (left, right) = EndsOf(cyan, yellow, "inks");
        left.Should().Match<IMagickColor<byte>>(c => c.R < 60 && c.B > 200);
        right.Should().Match<IMagickColor<byte>>(c => c.R > 240 && c.B < 60);

        (left, right) = EndsOf(yellow, XColors.Blue, "ink_first");
        left.Should().Match<IMagickColor<byte>>(c => c.R > 245 && c.G > 245 && c.B < 10);
        right.Should().Match<IMagickColor<byte>>(c => c.R < 10 && c.G < 10 && c.B > 245);

        (left, right) = EndsOf(XColors.Blue, yellow, "ink_last");
        left.Should().Match<IMagickColor<byte>>(c => c.R < 10 && c.G < 10 && c.B > 245);
        right.Should().Match<IMagickColor<byte>>(c => c.R > 245 && c.G > 245 && c.B < 10);
    }

    private (IMagickColor<byte> Left, IMagickColor<byte> Right) EndsOf(XColor from, XColor to, string name)
    {
        var document = new PdfDocument();
        document.Options.ColorMode = PdfColorMode.Undefined;
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawRectangle(new XLinearGradientBrush(new XPoint(100, 0), new XPoint(500, 0), from, to), 100, 100, 400, 50);

        // A page that paints in CMYK comes back as a CMYK raster, whose channels would read here as R, G and B.
        var drawn = _rasterized.FirstPageOf(document, name);
        if (drawn.ColorSpace != ColorSpace.sRGB)
            drawn.ColorSpace = ColorSpace.sRGB;
        return (At(drawn, 103, 125), At(drawn, 497, 125));
    }

    private static double Left(int column) => 20 + column * 90;

    private static double Top(int row) => 20 + row * 85;

    private static IEnumerable<(int Row, int Column, string Kind, XColor[] Colours)> Cells(
        Dictionary<string, XColor[]> lists) =>
        Kinds.Keys.SelectMany((kind, row) => lists.Values.Select((colours, column) => (row, column, kind, colours)));

    private static PdfDocument AllKinds(PdfColorMode mode, Dictionary<string, XColor[]> lists)
    {
        var document = new PdfDocument();
        document.Options.ColorMode = mode;
        var page = document.AddPage();
        page.Size = PageSize.A4;
        using var gfx = XGraphics.FromPdfPage(page);
        foreach (var (row, column, kind, colours) in Cells(lists))
        {
            var state = gfx.Save();
            gfx.TranslateTransform(Left(column), Top(row));
            gfx.DrawRectangle(Kinds[kind](Evenly(colours)), 0, 0, 80, 75);
            gfx.Restore(state);
        }

        return document;
    }

    private static XGradientStop[] Evenly(XColor[] colours) =>
        [.. colours.Select((colour, index) => new XGradientStop(colour, (double)index / (colours.Length - 1)))];

    private static void ShouldBeWrittenIn(string colorSpace, int components, Output written)
    {
        var inColour = written.Shadings.Where(shading => shading.ColorSpace != "/DeviceGray").ToList();
        inColour.Should().ContainSingle().Which.ColorSpace.Should().Be(colorSpace);
        written.Shadings.Should().OnlyContain(shading =>
            shading.Widths.Count > 0 &&
            shading.Widths.All(width => width == (shading.ColorSpace == "/DeviceGray" ? 1 : components)));
    }

    private sealed record Output(string Text, List<(string ColorSpace, List<int> Widths)> Shadings);

    /// <summary>
    ///   Everything the patterns and graphics states of a page hold once it is saved and read back,
    ///   and of each shading among them its colour space and how many components every colour in it has.
    /// </summary>
    private static Output Written(PdfColorMode mode, string kind, XColor[] colours)
    {
        var document = new PdfDocument();
        document.Options.ColorMode = mode;
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            gfx.DrawRectangle(Kinds[kind](Evenly(colours)), Area);

        using var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        var resources = PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Modify).Pages[0]
            .Elements.GetDictionary("/Resources");

        var output = new Output("", []);
        var text = new StringBuilder();
        foreach (var key in new[] { "/Pattern", "/ExtGState" })
            Read(resources.Elements[key], text, output.Shadings);
        return output with { Text = text.ToString() };
    }

    private static void Read(PdfItem item, StringBuilder text, List<(string ColorSpace, List<int> Widths)> shadings)
    {
        if (item is PdfReference reference)
            item = reference.Value;

        switch (item)
        {
            case PdfDictionary dictionary:
                if (dictionary.Elements.ContainsKey("/ShadingType"))
                    shadings.Add((dictionary.Elements.GetName("/ColorSpace"), []));
                foreach (var end in new[] { "/C0", "/C1" })
                    if (dictionary.Elements.GetArray(end) is { } color)
                        shadings[^1].Widths.Add(color.Elements.Count);
                if (dictionary.Elements.GetInteger("/ShadingType") == 4)
                    shadings[^1].Widths.Add((dictionary.Elements.GetArray("/Decode").Elements.Count - 4) / 2);

                text.Append("<<");
                foreach (var key in dictionary.Elements.KeyNames.Select(name => name.Value).Order(StringComparer.Ordinal))
                {
                    text.Append(key);
                    Read(dictionary.Elements[key], text, shadings);
                }

                text.Append(">>");
                if (dictionary.Stream != null)
                    text.Append(Convert.ToHexString(dictionary.Stream.UnfilteredValue));
                break;

            case PdfArray array:
                text.Append("[ ");
                foreach (var element in array.Elements)
                {
                    Read(element, text, shadings);
                    text.Append(' ');
                }

                text.Append(']');
                break;

            case PdfReal real:
                text.Append(real.Value.ToString(CultureInfo.InvariantCulture));
                break;

            default:
                text.Append(item);
                break;
        }
    }
}
