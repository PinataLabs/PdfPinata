using System;
using System.Buffers.Binary;
using System.Collections.Generic;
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
///   What a conic gradient writes, where pixels cannot tell: the wedges of its mesh.
/// </summary>
public class ConicGradientTests
{
    private static readonly XGradientStop[] TwoColours = [new(XColors.Red, 0), new(XColors.Blue, 1)];

    private static readonly XPoint Centre = new(200, 300);

    [Test]
    public void NoWedgeIsWiderThanTenDegreesOrChangesByMoreThanTwoSteps()
    {
        // Half a turn with no change at all, and half a turn from black to white.
        var wedges = WedgesOf(new XConicGradientBrush(Centre, 0, (XGradientStop[])
            [new(XColors.Black, 0), new(XColors.Black, 0.5), new(XColors.White, 1)]));

        wedges.Should().OnlyContain(wedge => wedge.Width <= 10 + 1e-6);
        wedges.Should().OnlyContain(wedge => Math.Abs(wedge.To[0] - wedge.From[0]) <= 2.0 / 255 + 1e-4);
        wedges.Sum(wedge => wedge.Width).Should().BeApproximately(360, 1e-4);
        wedges.Count.Should().BeInRange(18 + 128, 18 + 128 + 4);
    }

    [Test]
    [Arguments(0d)]
    [Arguments(17.3)]
    [Arguments(-90d)]
    public void AWedgeEndsAlongEachAxisOfThePageExactly(double start)
    {
        var wedges = WedgesOf(new XConicGradientBrush(new XPoint(123.4, 321.7), start, TwoColours));

        var edges = wedges.SelectMany(wedge => new[] { wedge.Start, wedge.End }).ToList();
        edges.Should().Contain(edge => edge.Y == 0 && edge.X > 0);
        edges.Should().Contain(edge => edge.Y == 0 && edge.X < 0);
        edges.Should().Contain(edge => edge.X == 0 && edge.Y > 0);
        edges.Should().Contain(edge => edge.X == 0 && edge.Y < 0);

        // And none reaches across an axis.
        wedges.Should().OnlyContain(wedge => wedge.Start.X * wedge.End.X >= 0 && wedge.Start.Y * wedge.End.Y >= 0);
    }

    [Test]
    public void TheAxesAreThePagesThoughTheGradientIsTurnedAndStretched()
    {
        var brush = new XConicGradientBrush(new XPoint(0, 0), 5, TwoColours)
        {
            Transform = new XMatrix(2, 0.7, -0.3, 1, 200, 300)
        };

        var wedges = WedgesOf(brush, gfx => gfx.RotateAtTransform(33, new XPoint(200, 300)));

        var edges = wedges.SelectMany(wedge => new[] { wedge.Start, wedge.End }).ToList();
        edges.Should().Contain(edge => edge.Y == 0 && edge.X > 0);
        edges.Should().Contain(edge => edge.Y == 0 && edge.X < 0);
        edges.Should().Contain(edge => edge.X == 0 && edge.Y > 0);
        edges.Should().Contain(edge => edge.X == 0 && edge.Y < 0);
    }

    [Test]
    public void TheMeshIsAnIndirectStreamPaintedByAPatternWithNoMatrixOfItsOwn()
    {
        var document = Drawn(gfx => gfx.DrawRectangle(new XConicGradientBrush(Centre, 0, TwoColours), 10, 10, 100, 100));
        var saved = Reopened(document);

        var pattern = OnlyPattern(saved);
        pattern.Elements.GetMatrix("/Matrix").Should().Be(XMatrix.Identity);
        pattern.Elements["/Shading"].Should().BeOfType<PdfReference>();

        var shading = pattern.Elements.GetDictionary("/Shading");
        shading.Elements.GetInteger("/ShadingType").Should().Be(4);
        shading.Elements.GetName("/ColorSpace").Should().Be("/DeviceRGB");
        shading.Stream.UnfilteredValue.Length.Should().BeGreaterThan(0);
        (shading.Stream.UnfilteredValue.Length % (3 * 15)).Should().Be(0);
    }

    [Test]
    public void ACmykDocumentHasFourComponentsAVertex()
    {
        var document = new PdfDocument();
        document.Options.ColorMode = PdfColorMode.Cmyk;
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            gfx.DrawRectangle(new XConicGradientBrush(Centre, 0, TwoColours), 10, 10, 100, 100);

        var shading = OnlyPattern(Reopened(document)).Elements.GetDictionary("/Shading");
        shading.Elements.GetName("/ColorSpace").Should().Be("/DeviceCMYK");
        shading.Elements.GetArray("/Decode").Elements.Count.Should().Be(12);
        (shading.Stream.UnfilteredValue.Length % (3 * 17)).Should().Be(0);
    }

    [Test]
    public void ARepeatingGradientOfManyStopsAndShortPeriodsIsStillASmallFile()
    {
        var stops = Enumerable.Range(0, 5000)
            .Select(index => new XGradientStop(index % 2 == 0 ? XColors.Black : XColors.White, index / 5_000_000.0))
            .ToArray();

        var wedges = WedgesOf(new XConicGradientBrush(Centre, 0, stops) { Repeat = true });

        wedges.Count.Should().BeLessThan(50);
    }

    [Test]
    public void AThousandPeriodsOfAHardChangeAreWrittenAndOneMoreIsAveraged()
    {
        XGradientStop[] Stripes(double period) =>
        [
            new(XColors.Black, 0), new(XColors.Black, period / 2), new(XColors.White, period / 2),
            new(XColors.White, period)
        ];

        WedgesOf(new XConicGradientBrush(Centre, 0, Stripes(0.001)) { Repeat = true })
            .Count.Should().BeInRange(2000, 2010);
        WedgesOf(new XConicGradientBrush(Centre, 0, Stripes(1.0 / 1001.5)) { Repeat = true })
            .Count.Should().BeLessThan(50);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void HardEdgesDoNotCountTowardsTheWedgesARepeatingListMayHave(bool repeat)
    {
        const int sectors = 10_001;
        var stops = Enumerable.Range(0, sectors).SelectMany(sector =>
        {
            var color = sector % 2 == 0 ? XColors.Black : XColors.White;
            return new XGradientStop[]
            {
                new(color, sector / (double)sectors), new(color, (sector + 1) / (double)sectors)
            };
        }).ToArray();

        WedgesOf(new XConicGradientBrush(Centre, 0, stops) { Repeat = repeat })
            .Count.Should().BeInRange(sectors, sectors + 10);
    }

    [Test]
    public void ColoursThatChangeFasterThanAWedgeCanBeAreCutNoFinerThanTheCeiling()
    {
        var stops = Enumerable.Range(0, 1001)
            .Select(index => new XGradientStop(index % 2 == 0 ? XColors.Black : XColors.White, index / 1000.0))
            .ToArray();

        WedgesOf(new XConicGradientBrush(Centre, 0, stops))
            .Count.Should().BeLessThanOrEqualTo(20_004);
    }

    [Test]
    public void AListThatCutsTheTurnFinerThanTheCeilingIsOneColour()
    {
        var stops = Enumerable.Range(0, 30_001)
            .Select(index => new XGradientStop(index % 2 == 0 ? XColors.Black : XColors.White, index / 30_000.0))
            .ToArray();

        var wedges = WedgesOf(new XConicGradientBrush(Centre, 0, stops));

        wedges.Count.Should().BeLessThan(50);
        wedges.Should().OnlyContain(wedge => Math.Abs(wedge.From[0] - 0.5) < 0.01);
    }

    [Test]
    [Arguments(double.NaN, 0d, 0d)]
    [Arguments(0d, double.PositiveInfinity, 0d)]
    [Arguments(0d, 0d, double.NaN)]
    [Arguments(0d, 0d, double.NegativeInfinity)]
    public void ACentreOrAngleThatIsNotANumberIsRefused(double x, double y, double angle)
    {
        Action colours = () => _ = new XConicGradientBrush(new XPoint(x, y), angle, XColors.Red, XColors.Blue);
        Action list = () => _ = new XConicGradientBrush(new XPoint(x, y), angle, TwoColours);

        colours.Should().Throw<ArgumentException>();
        list.Should().Throw<ArgumentException>();
    }

    [Test]
    public void ABadListOfStopsIsRefused()
    {
        Action one = () => _ = new XConicGradientBrush(Centre, 0, (XGradientStop[])[new(XColors.Red, 0)]);
        Action backwards = () => _ = new XConicGradientBrush(Centre, 0, (XGradientStop[])
            [new(XColors.Red, 0.5), new(XColors.Blue, 0.4)]);
        Action none = () => _ = new XConicGradientBrush(Centre, 0, (IEnumerable<XGradientStop>)null);

        one.Should().Throw<ArgumentException>();
        backwards.Should().Throw<ArgumentException>();
        none.Should().Throw<ArgumentNullException>();
    }

    [Test]
    public void ATransformThatFlattensThePlaneIsWrittenWithoutFailing()
    {
        var brush = new XConicGradientBrush(Centre, 0, TwoColours) { Transform = new XMatrix(0, 0, 0, 1, 0, 0) };

        Action draw = () => Reopened(Drawn(gfx => gfx.DrawRectangle(brush, 10, 10, 100, 100)));

        draw.Should().NotThrow();
    }

    private sealed record Wedge(XVector Start, XVector End, double[] From, double[] To)
    {
        /// <summary>In degrees, measured about the centre in the space of the content stream.</summary>
        public double Width
        {
            get
            {
                var turn = Math.Atan2(Start.X * End.Y - Start.Y * End.X, Start.X * End.X + Start.Y * End.Y);
                return Math.Abs(turn) * 180 / Math.PI;
            }
        }
    }

    /// <summary>The triangles of the only gradient on a page, each by its two edges from the centre.</summary>
    private static List<Wedge> WedgesOf(XConicGradientBrush brush, Action<XGraphics> before = null)
    {
        var document = Drawn(gfx =>
        {
            before?.Invoke(gfx);
            gfx.DrawRectangle(brush, 10, 10, 400, 500);
        });
        var shading = OnlyPattern(Reopened(document)).Elements.GetDictionary("/Shading");
        var decode = shading.Elements.GetArray("/Decode");
        var bytes = shading.Stream.UnfilteredValue;

        const int vertex = 15;
        var wedges = new List<Wedge>();
        for (var at = 0; at < bytes.Length; at += 3 * vertex)
        {
            (uint X, uint Y, double[] Colour) Read(int index)
            {
                var from = bytes.AsSpan(at + index * vertex, vertex);
                from[0].Should().Be(0);
                return (BinaryPrimitives.ReadUInt32BigEndian(from[1..]), BinaryPrimitives.ReadUInt32BigEndian(from[5..]),
                    [
                        BinaryPrimitives.ReadUInt16BigEndian(from[9..]) / 65535.0,
                        BinaryPrimitives.ReadUInt16BigEndian(from[11..]) / 65535.0,
                        BinaryPrimitives.ReadUInt16BigEndian(from[13..]) / 65535.0
                    ]);
            }

            var centre = Read(0);
            var first = Read(1);
            var second = Read(2);

            // Taken as the whole numbers a reader decodes, so that an edge along an axis is nothing
            // at all in the other direction.
            var across = (decode.Elements.GetReal(1) - decode.Elements.GetReal(0)) / uint.MaxValue;
            var up = (decode.Elements.GetReal(3) - decode.Elements.GetReal(2)) / uint.MaxValue;
            XVector From((uint X, uint Y, double[] Colour) rim) =>
                new(((double)rim.X - centre.X) * across, ((double)rim.Y - centre.Y) * up);

            wedges.Add(new Wedge(From(first), From(second), first.Colour, second.Colour));
        }

        return wedges;
    }

    private static PdfDocument Drawn(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            draw(gfx);
        return document;
    }

    private static PdfDocument Reopened(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        return PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Modify);
    }

    private static PdfDictionary OnlyPattern(PdfDocument document)
    {
        var patterns = document.Pages[0].Elements.GetDictionary("/Resources").Elements.GetDictionary("/Pattern");
        return patterns.Elements.GetDictionary(patterns.Elements.KeyNames.Single().Value);
    }
}
