using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// The geometry of a conic gradient: the turn cut into narrow wedges about the centre, and the
/// vertex data of the type 4 shading that draws one triangle for each.
/// </summary>
/// <remarks>
/// A position round the turn runs from 0, at the brush's start angle, to 1, one full turn clockwise
/// on the page.
/// </remarks>
internal static class ConicMesh
{
    /// <summary>The widest wedge: 10 degrees.</summary>
    private const double WidestWedge = 10.0 / 360;

    /// <summary>The most a component changes across one wedge.</summary>
    private const double LargestStep = 2.0 / 255;

    /// <summary>
    /// The number of wedges a turn is cut into at the finest. A colour that changes faster than
    /// that steps by more, and a gradient whose stops divide the turn into more stretches than this
    /// is painted in one colour. So the file holds at most some 40,000 wedges.
    /// </summary>
    internal const int Resolution = 20_000;

    /// <summary>Two positions this close are one: far below anything that can be seen.</summary>
    private const double Same = 1e-9;

    private readonly record struct Wedge(double From, double To, double[] FromColor, double[] ToColor);

    /// <summary>The vertex data of a mesh, and its <c>/Decode</c> array, which holds whole numbers.</summary>
    internal readonly record struct Mesh(byte[] Data, double[] Decode);

    /// <summary>
    /// Builds the mesh of a conic gradient.
    /// </summary>
    /// <param name="brush">The gradient.</param>
    /// <param name="brushToShading">
    /// The mapping from the space the brush's points are given in to the space the vertices are
    /// written in. Where it flattens the plane, the vertices are left in the brush's space.
    /// </param>
    /// <param name="seen">
    /// Areas in the space the vertices are written in. What is painted is inside every one of them.
    /// </param>
    /// <param name="colorMode">The colour mode the gradient is written in.</param>
    /// <param name="channel">Whether the mesh carries the colours or the alpha.</param>
    internal static Mesh Build(XConicGradientBrush brush, XMatrix brushToShading, IReadOnlyList<XPoint[]> seen,
        PdfColorMode colorMode, PdfShadingChannel channel)
    {
        var wedges = Wedges(brush, colorMode, channel);

        var flattened = !brushToShading.HasInverse;
        var radius = flattened ? 1 : Reach(brush.Center, brushToShading, seen);

        // The shading's own axes: where round the turn each of the four directions lies, and how
        // long a step along it is in the brush's space. PDFium leaves a row of pixels unpainted
        // where it passes through the centre inside a wedge, so each is the edge of a wedge.
        var axes = new List<(double Position, XVector Direction, double BrushLength)>(4);
        if (!flattened)
        {
            var shadingToBrush = brushToShading;
            shadingToBrush.Invert();
            foreach (var direction in new[] { new XVector(1, 0), new XVector(0, 1), new XVector(-1, 0), new XVector(0, -1) })
            {
                var inBrush = shadingToBrush.Transform(direction);
                var turns = (Math.Atan2(inBrush.Y, inBrush.X) * 180 / Math.PI - brush.StartAngle) / 360;
                axes.Add((turns - Math.Floor(turns), direction, inBrush.Length));
                CutAt(wedges, axes[^1].Position);
            }
        }

        var widest = 0.0;
        foreach (var wedge in wedges)
            widest = Math.Max(widest, wedge.To - wedge.From);

        // The chords at the rim must hold everything that is painted.
        var rim = 1.01 * radius / Math.Cos(widest * Math.PI);
        var center = flattened ? brush.Center : brushToShading.Transform(brush.Center);

        XPoint Rim(double position)
        {
            foreach (var axis in axes)
            {
                var apart = Math.Abs(position - axis.Position);
                if (apart <= Same || apart >= 1 - Same)
                {
                    // Along the axis itself, so that one coordinate is the centre's to the bit.
                    var length = rim / axis.BrushLength;
                    return new XPoint(center.X + length * axis.Direction.X, center.Y + length * axis.Direction.Y);
                }
            }

            // The first and last wedges meet at the start angle, at one and the same vertex.
            var angle = (brush.StartAngle + 360 * (position >= 1 - Same ? 0 : position)) * Math.PI / 180;
            var point = new XPoint(brush.Center.X + rim * Math.Cos(angle), brush.Center.Y + rim * Math.Sin(angle));
            return flattened ? point : brushToShading.Transform(point);
        }

        var vertices = new List<(XPoint At, double[] Color)>(3 * wedges.Count);
        foreach (var wedge in wedges)
        {
            var mean = new double[wedge.FromColor.Length];
            for (var index = 0; index < mean.Length; index++)
                mean[index] = (wedge.FromColor[index] + wedge.ToColor[index]) / 2;

            vertices.Add((center, mean));
            vertices.Add((Rim(wedge.From), wedge.FromColor));
            vertices.Add((Rim(wedge.To), wedge.ToColor));
        }

        return Pack(vertices);
    }

    /// <summary>
    /// The farthest from the centre, in the brush's space, that anything painted can be.
    /// </summary>
    private static double Reach(XPoint center, XMatrix brushToShading, IReadOnlyList<XPoint[]> seen)
    {
        var shadingToBrush = brushToShading;
        shadingToBrush.Invert();

        // What is painted is inside each area, so the nearest of their farthest corners holds it.
        var reach = double.PositiveInfinity;
        foreach (var area in seen)
        {
            var farthest = 0.0;
            foreach (var corner in area)
                farthest = Math.Max(farthest, GradientRepeat.Distance(center, shadingToBrush.Transform(corner)));

            reach = Math.Min(reach, farthest);
        }

        return Math.Max(1, reach);
    }

    /// <summary>
    /// The wedges of one turn, each of one blend from one colour to another, none wider than
    /// <see cref="WidestWedge"/> and none changing by more than <see cref="LargestStep"/> where that
    /// can be done within <see cref="Resolution"/>.
    /// </summary>
    private static List<Wedge> Wedges(XConicGradientBrush brush, PdfColorMode colorMode, PdfShadingChannel channel)
    {
        var wedges = new List<Wedge>();
        foreach (var stretch in Stretches(brush, colorMode, channel))
        {
            var length = stretch.To - stretch.From;
            var change = 0.0;
            for (var index = 0; index < stretch.FromColor.Length; index++)
                change = Math.Max(change, Math.Abs(stretch.ToColor[index] - stretch.FromColor[index]));

            var finest = (int)(length * Resolution);
            var count = Math.Max((int)Math.Ceiling(length / WidestWedge - Same),
                Math.Min((int)Math.Ceiling(change / LargestStep - Same), finest));
            count = Math.Max(1, count);

            var previous = stretch;
            for (var step = count - 1; step > 0; step--)
            {
                var (first, after) = Cut(previous, previous.From + (previous.To - previous.From) / (step + 1));
                wedges.Add(first);
                previous = after;
            }

            wedges.Add(previous);
        }

        return wedges;
    }

    /// <summary>
    /// The stretches of the turn the stops divide it into, each one blend from one colour to
    /// another, with the end colours held, a repeating list written out, and stretches of no length
    /// left out.
    /// </summary>
    private static List<Wedge> Stretches(XConicGradientBrush brush, PdfColorMode colorMode,
        PdfShadingChannel channel)
    {
        var stops = brush.Stops;
        var colors = Array.ConvertAll(stops, stop => Components(stop.Color, colorMode, channel));
        var stretches = new List<Wedge>();

        static void Add(List<Wedge> into, double from, double to, double[] fromColor, double[] toColor)
        {
            var stretch = new Wedge(from, to, fromColor, toColor);
            if (to <= 0 || from >= 1)
                return;
            if (from < 0)
                stretch = Cut(stretch, 0).After;
            if (to > 1)
                stretch = Cut(stretch, 1).First;
            if (stretch.To - stretch.From > Same)
                into.Add(stretch);
        }

        List<Wedge> Averaged(XGradientStop[] over, bool evenly)
        {
            var average = Components(GradientRepeat.Average(over, evenly, colorMode), colorMode, channel);
            return [new Wedge(0, 1, average, average)];
        }

        var first = stops[0].Offset;
        var period = stops[^1].Offset - first;

        if (brush.Repeat)
        {
            var blends = Enumerable.Range(1, stops.Length - 1)
                .Count(index => stops[index].Offset > stops[index - 1].Offset);
            if (!(period * GradientRepeat.MaximumPeriods >= 1) || Math.Ceiling(1 / period) * blends > Resolution)
                return Averaged(stops, period == 0);

            // From the repeat that starts at or before the start of the turn.
            for (var repeat = Math.Floor(-first / period); first + repeat * period < 1; repeat++)
            {
                var shift = repeat * period;
                for (var index = 1; index < stops.Length; index++)
                    Add(stretches, stops[index - 1].Offset + shift, stops[index].Offset + shift, colors[index - 1],
                        colors[index]);
            }

            return stretches;
        }

        Add(stretches, 0, first, colors[0], colors[0]);
        for (var index = 1; index < stops.Length; index++)
            Add(stretches, stops[index - 1].Offset, stops[index].Offset, colors[index - 1], colors[index]);
        Add(stretches, stops[^1].Offset, 1, colors[^1], colors[^1]);

        return stretches.Count <= Resolution
            ? stretches
            : Averaged([new(stops[0].Color, 0), .. stops, new(stops[^1].Color, 1)], false);
    }

    /// <summary>A wedge cut in two at a position inside it, each half with its own part of the blend.</summary>
    private static (Wedge First, Wedge After) Cut(Wedge wedge, double position)
    {
        var color = Between(wedge.FromColor, wedge.ToColor, (position - wedge.From) / (wedge.To - wedge.From));
        return (wedge with { To = position, ToColor = color }, wedge with { From = position, FromColor = color });
    }

    /// <summary>Cuts the wedge a position falls inside in two.</summary>
    private static void CutAt(List<Wedge> wedges, double position)
    {
        var index = wedges.FindIndex(wedge => position > wedge.From + Same && position < wedge.To - Same);
        if (index < 0)
            return;

        (wedges[index], var after) = Cut(wedges[index], position);
        wedges.Insert(index + 1, after);
    }

    private static double[] Between(double[] from, double[] to, double at)
    {
        var between = new double[from.Length];
        for (var index = 0; index < from.Length; index++)
            between[index] = from[index] + (to[index] - from[index]) * at;
        return between;
    }

    private static double[] Components(XColor color, PdfColorMode colorMode, PdfShadingChannel channel)
    {
        color = ColorSpaceHelper.EnsureColorMode(colorMode, color);
        if (channel == PdfShadingChannel.Alpha)
            return [color.A];

        return colorMode == PdfColorMode.Cmyk
            ? [color.C, color.M, color.Y, color.K]
            : [color.R / 255.0, color.G / 255.0, color.B / 255.0];
    }

    /// <summary>
    /// Packs the vertices as ISO 32000-1 8.7.4.5.5 lays them out with 8 bits a flag, 32 a
    /// coordinate and 16 a component. Every flag is 0: each three vertices are a triangle.
    /// </summary>
    private static Mesh Pack(List<(XPoint At, double[] Color)> vertices)
    {
        double left = double.MaxValue, right = double.MinValue, bottom = double.MaxValue, top = double.MinValue;
        foreach (var (at, _) in vertices)
        {
            left = Math.Min(left, at.X);
            right = Math.Max(right, at.X);
            bottom = Math.Min(bottom, at.Y);
            top = Math.Max(top, at.Y);
        }

        left = Math.Floor(left);
        right = Math.Ceiling(right) + 1;
        bottom = Math.Floor(bottom);
        top = Math.Ceiling(top) + 1;

        var components = vertices[0].Color.Length;
        var size = 1 + 4 + 4 + 2 * components;
        var data = new byte[size * vertices.Count];
        var offset = 0;

        static uint Coordinate(double value, double from, double to) =>
            (uint)Math.Round((value - from) / (to - from) * uint.MaxValue);

        foreach (var (at, color) in vertices)
        {
            var vertex = data.AsSpan(offset, size);
            BinaryPrimitives.WriteUInt32BigEndian(vertex[1..], Coordinate(at.X, left, right));
            BinaryPrimitives.WriteUInt32BigEndian(vertex[5..], Coordinate(at.Y, bottom, top));
            for (var index = 0; index < components; index++)
                BinaryPrimitives.WriteUInt16BigEndian(vertex[(9 + 2 * index)..],
                    (ushort)Math.Round(Math.Clamp(color[index], 0, 1) * ushort.MaxValue));
            offset += size;
        }

        var decode = new double[4 + 2 * components];
        (decode[0], decode[1], decode[2], decode[3]) = (left, right, bottom, top);
        for (var index = 0; index < components; index++)
            decode[5 + 2 * index] = 1;

        return new Mesh(data, decode);
    }
}
