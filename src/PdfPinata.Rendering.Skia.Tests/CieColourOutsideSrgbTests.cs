using System;
using System.Globalization;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// CalRGB and Lab colour that sRGB cannot hold, drawn into an output profile that can. What is
/// expected is worked out here from the CIE's Lab formula and the published D50 primaries and curve
/// of the output, and not by the library or the engine.
/// </summary>
public class CieColourOutsideSrgbTests
{
    private const string LabSpace = "[/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-128 127 -128 127] >>]";

    // Display P3's own primaries under its own D65 white, so that a component is a P3 component.
    private const string P3Primaries =
        "[/CalRGB << /WhitePoint [0.95046 1 1.08906] /Gamma [2.2 2.2 2.2] /Matrix [0.48657 0.22897 0 0.26567 0.69174 0.04511 0.19822 0.07929 1.04394] >>]";

    private static readonly double[] D50 = [0.9642, 1, 0.8249];

    public enum Output
    {
        DisplayP3,
        AdobeRgb
    }

    private static IccColorManagement Management(Output output) => new(IccColorManagement.Fogra39Coated,
        output == Output.DisplayP3 ? IccColorManagement.DisplayP3 : IccColorManagement.AdobeRgb);

    // The colorants of Apple's Display P3.icc and Adobe's AdobeRGB1998.icc, red, green and blue in turn.
    private static double[][] PrimariesOf(Output output) => output == Output.DisplayP3
        ? [[0.51512, 0.2412, -0.00105], [0.29198, 0.69225, 0.04189], [0.1571, 0.06657, 0.78407]]
        : [[0.60974, 0.31111, 0.01947], [0.20528, 0.62567, 0.06087], [0.14919, 0.06322, 0.74457]];

    private static double Decode(Output output, double value) => output == Output.AdobeRgb ? Math.Pow(value, 563 / 256.0)
        : value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);

    private static double Encode(Output output, double linear)
    {
        linear = Math.Clamp(linear, 0, 1);
        return output == Output.AdobeRgb ? Math.Pow(linear, 256 / 563.0)
            : linear <= 0.0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
    }

    private static double[] LabOf(Output output, int red, int green, int blue)
    {
        var linear = new[] { red, green, blue }.Select(level => Decode(output, level / 255.0)).ToArray();
        var primaries = PrimariesOf(output);
        var f = Enumerable.Range(0, 3).Select(axis =>
        {
            var ratio = Enumerable.Range(0, 3).Sum(channel => linear[channel] * primaries[channel][axis]) / D50[axis];
            return ratio > 216 / 24389.0 ? Math.Cbrt(ratio) : (24389 / 27.0 * ratio + 16) / 116;
        }).ToArray();
        return [116 * f[1] - 16, 500 * (f[0] - f[1]), 200 * (f[1] - f[2])];
    }

    /// <summary>What the output holds of a Lab colour, each channel held to it, in levels of 255.</summary>
    private static double[] LevelsOf(Output output, double l, double a, double b)
    {
        var fy = (l + 16) / 116;
        var xyz = new[] { fy + a / 500, fy, fy - b / 200 }
            .Select((f, axis) => D50[axis] * (f > 6 / 29.0 ? f * f * f : (116 * f - 16) * 27 / 24389)).ToArray();
        var p = PrimariesOf(output);

        // Cramer's rule: how much of each primary makes the colour.
        var whole = Determinant(p[0], p[1], p[2]);
        return new[] { Determinant(xyz, p[1], p[2]), Determinant(p[0], xyz, p[2]), Determinant(p[0], p[1], xyz) }
            .Select(part => Encode(output, part / whole) * 255).ToArray();
    }

    private static double Determinant(double[] a, double[] b, double[] c) =>
        a[0] * (b[1] * c[2] - b[2] * c[1]) - b[0] * (a[1] * c[2] - a[2] * c[1]) + c[0] * (a[1] * b[2] - a[2] * b[1]);

    private static string Text(params double[] numbers) =>
        string.Join(" ", numbers.Select(number => number.ToString("0.#####", CultureInfo.InvariantCulture)));

    private static SKBitmap Rendered(Output output, string content, double width, double height, Action<PdfDocument, PdfPage> page)
    {
        var read = Saved.Reopened(HandWritten.Page(content, width, height, page)).Pages[0];
        return read.ToSKBitmap(new PageRenderOptions { ColorManagement = Management(output) });
    }

    private static double[] Held(SKBitmap bitmap, int x, int y)
    {
        var pixel = bitmap.GetPixelSpan().Slice(y * bitmap.RowBytes + x * 4, 4);
        return bitmap.ColorType == SKColorType.Bgra8888 ? [pixel[2], pixel[1], pixel[0]] : [pixel[0], pixel[1], pixel[2]];
    }

    private static double[] HeldByAFill(Output output, string space, string colour)
    {
        using var bitmap = Rendered(output, $"/Cs1 cs {colour} sc 0 0 10 10 re f", 10, 10, (document, page) =>
            HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", new PdfLiteral(space)));
        return Held(bitmap, 5, 5);
    }

    private static void ShouldBeWithin(double levels, double[] held, params double[] expected)
    {
        held.Zip(expected, (drawn, wanted) => Math.Abs(drawn - wanted)).Max().Should()
            .BeLessThanOrEqualTo(levels, "{0} was drawn where {1} was expected", Text(held), Text(expected));
    }

    // Each is a colour of the output, given as the Lab it is, and most are outside sRGB.
    [Test]
    [Arguments(Output.DisplayP3, 255, 0, 0)]
    [Arguments(Output.DisplayP3, 0, 255, 0)]
    [Arguments(Output.DisplayP3, 0, 0, 255)]
    [Arguments(Output.DisplayP3, 255, 128, 0)]
    [Arguments(Output.DisplayP3, 30, 200, 60)]
    [Arguments(Output.DisplayP3, 60, 10, 5)]
    [Arguments(Output.DisplayP3, 120, 130, 140)]
    [Arguments(Output.DisplayP3, 255, 255, 255)]
    [Arguments(Output.DisplayP3, 0, 0, 0)]
    [Arguments(Output.AdobeRgb, 20, 255, 30)]
    [Arguments(Output.AdobeRgb, 40, 220, 230)]
    [Arguments(Output.AdobeRgb, 60, 160, 70)]
    [Arguments(Output.AdobeRgb, 120, 130, 140)]
    [Arguments(Output.AdobeRgb, 255, 255, 255)]
    public void ALabColourTheOutputCanHoldIsDrawnAsThatColour(Output output, int red, int green, int blue) =>
        ShouldBeWithin(1, HeldByAFill(output, LabSpace, Text(LabOf(output, red, green, blue))), red, green, blue);

    [Test]
    [Arguments("1 0 0", 255, 0, 0)]
    [Arguments("0 1 0", 0, 255, 0)]
    [Arguments("0 0 1", 0, 0, 255)]
    [Arguments("1 1 0", 255, 255, 0)]
    [Arguments("1 1 1", 255, 255, 255)]
    public void ACalRgbSpaceOfTheOutputsPrimariesReachesTheOutputsCorners(string colour, int red, int green, int blue) =>
        ShouldBeWithin(1, HeldByAFill(Output.DisplayP3, P3Primaries, colour), red, green, blue);

    // Outside the output too, so each channel is held to the output and not to sRGB. The corners of
    // Lab are the farthest from white a colour can be given.
    [Test]
    [Arguments(Output.DisplayP3, 100, 0, -128)]
    [Arguments(Output.DisplayP3, 100, 127, -128)]
    [Arguments(Output.DisplayP3, 100, -128, 127)]
    [Arguments(Output.DisplayP3, 60, 127, 127)]
    [Arguments(Output.DisplayP3, 50, -128, 0)]
    [Arguments(Output.DisplayP3, 20, 60, -100)]
    [Arguments(Output.AdobeRgb, 100, 0, -128)]
    [Arguments(Output.AdobeRgb, 60, 127, 127)]
    [Arguments(Output.AdobeRgb, 50, -128, 0)]
    public void ALabColourOutsideTheOutputIsHeldToItAChannelAtATime(Output output, double l, double a, double b) =>
        ShouldBeWithin(1, HeldByAFill(output, LabSpace, Text(l, a, b)), LevelsOf(output, l, a, b));

    [Test]
    [Arguments("/Separation", "/Spot", "{ pop LAB }", "[0 1]", "1")]
    [Arguments("/DeviceN", "[/Spot /Other]", "{ pop pop LAB }", "[0 1 0 1]", "1 0")]
    public void ASpotColourWhoseAlternateIsLabIsDrawnAsThatColour(string family, string names, string program, string domain, string tint)
    {
        var lab = Text(LabOf(Output.DisplayP3, 250, 60, 20));
        using var bitmap = Rendered(Output.DisplayP3, $"/Cs1 cs {tint} sc 0 0 10 10 re f", 10, 10, (document, page) =>
        {
            var transform = HandWritten.Stream(document, program.Replace("LAB", lab), ("/FunctionType", "4"),
                ("/Domain", domain), ("/Range", "[0 100 -128 127 -128 127]"));
            HandWritten.Resource(document, page, "/ColorSpace", "/Cs1", new PdfArray(document, new PdfName(family),
                new PdfLiteral(names), new PdfLiteral(LabSpace), transform.Reference));
        });

        ShouldBeWithin(1, Held(bitmap, 5, 5), 250, 60, 20);
    }

    [Test]
    public void AnAxialShadingInLabIsTheLabBetweenItsEnds()
    {
        var from = LabOf(Output.DisplayP3, 250, 60, 20);
        var to = LabOf(Output.DisplayP3, 30, 230, 60);
        using var bitmap = Rendered(Output.DisplayP3, "/Sh1 sh", 100, 10, (document, page) =>
            HandWritten.Resource(document, page, "/Shading", "/Sh1", HandWritten.Object(document, ("/ShadingType", "2"),
                ("/ColorSpace", LabSpace), ("/Coords", "[0 0 100 0]"),
                ("/Function", $"<< /FunctionType 2 /Domain [0 1] /C0 [{Text(from)}] /C1 [{Text(to)}] /N 1 >>"))));

        foreach (var x in new[] { 0, 25, 50, 75, 99 })
        {
            var lab = from.Zip(to, (first, last) => first + (x + 0.5) / 100 * (last - first)).ToArray();
            ShouldBeWithin(3, Held(bitmap, x, 5), LevelsOf(Output.DisplayP3, lab[0], lab[1], lab[2]));
        }
    }

    // Of 4096 samples, and of 40,000, which is more than the colour lattice of a profile has points.
    [Test]
    [Arguments(Output.DisplayP3, 64)]
    [Arguments(Output.DisplayP3, 200)]
    [Arguments(Output.AdobeRgb, 200)]
    public void ALabImageHoldsWhatEachOfItsSamplesIsInTheOutput(Output output, int side)
    {
        var samples = Samples(side);

        // A dark colour of much chroma is no real one, and is not held as it is given.
        for (var at = 0; at < samples.Length; at += 3)
        {
            if (samples[at] >= 90)
                continue;
            samples[at] = Math.Max(samples[at], (byte)8);
            samples[at + 1] = (byte)(120 + samples[at + 1] / 16);
            samples[at + 2] = (byte)(120 + samples[at + 2] / 16);
        }

        using var bitmap = RenderedImage(output, side, samples, LabSpace);

        ShouldAllBeWithinOne(bitmap, side, samples, sample =>
            LevelsOf(output, sample[0] * 100 / 255.0, sample[1] - 128, sample[2] - 128));
    }

    [Test]
    [Arguments(64)]
    [Arguments(200)]
    public void ACalRgbImageOfTheOutputsPrimariesHoldsItsOwnSamples(int side)
    {
        var samples = Samples(side);
        using var bitmap = RenderedImage(Output.DisplayP3, side, samples, P3Primaries);

        ShouldAllBeWithinOne(bitmap, side, samples, sample =>
            sample.Select(level => Encode(Output.DisplayP3, Math.Pow(level / 255.0, 2.2)) * 255).ToArray());
    }

    [Test]
    public void AnIndexedLabImageHoldsItsPalettesColours()
    {
        byte[] entry = [150, 60, 200];
        using var bitmap = RenderedImage(Output.DisplayP3, 8, Enumerable.Repeat((byte)1, 64).ToArray(),
            $"[/Indexed {LabSpace} 1 <FF8080{Convert.ToHexString(entry)}>]");

        ShouldBeWithin(1, Held(bitmap, 4, 4), LevelsOf(Output.DisplayP3, entry[0] * 100 / 255.0, entry[1] - 128, entry[2] - 128));
    }

    private static byte[] Samples(int side)
    {
        var samples = new byte[side * side * 3];
        new Random(505).NextBytes(samples);
        return samples;
    }

    private static SKBitmap RenderedImage(Output output, int side, byte[] samples, string space) =>
        Rendered(output, $"q {side} 0 0 {side} 0 0 cm /Im1 Do Q", side, side, (document, page) =>
            HandWritten.Image(document, page, "/Im1", samples, image =>
            {
                image.Elements.SetInteger("/Width", side);
                image.Elements.SetInteger("/Height", side);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements["/ColorSpace"] = new PdfLiteral(space);
            }));

    private static void ShouldAllBeWithinOne(SKBitmap bitmap, int side, byte[] samples, Func<byte[], double[]> expected)
    {
        for (var at = 0; at < side * side; at++)
            ShouldBeWithin(1, Held(bitmap, at % side, at / side), expected(samples.AsSpan(at * 3, 3).ToArray()));
    }
}
