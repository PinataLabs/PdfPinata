using System;
using System.Runtime.CompilerServices;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A converter sampled once on an even grid of colours, and answered between them by
/// tetrahedral interpolation: what makes a sample of an image of millions cost some tens of
/// nanoseconds in place of a converter's hundreds. Of three components and of four, and of no
/// other count.
/// </summary>
/// <remarks>
/// <para>
/// The grid is interpolated in linear light, not in the sRGB the converter answers. sRGB's curve
/// bends hardest near black, and a colour that a profile puts outside sRGB is answered on the
/// curve's straight foot continued below zero, so interpolating the answers as they are put
/// errors of twenty levels of 255 into dark and saturated colours where interpolating linear
/// light put four, both through FOGRA39 at 17 points a side.
/// </para>
/// <para>
/// Where the colour management names an output profile the answers are that output's numbers,
/// and they are still made linear by sRGB's curve. Display P3 has that curve. Adobe RGB has a
/// gamma of 2.2, and the lattice was measured against its converter rather than assumed to hold.
/// </para>
/// <para>
/// The grid is 33 points a side for three components, as Little CMS samples a transform, and
/// 21 for four, where Little CMS samples 17: through FOGRA39, an image Ghostscript draws 0.115 of
/// a level from the colours converted one at a time was 0.198 from them through 17 points a side,
/// 0.145 through 21 and 0.134 through 25, which takes twice the memory of 21.
/// </para>
/// <para>
/// Of four components the last, CMYK's black, is interpolated in a straight line between two
/// tetrahedral interpolations of the other three. Which of the four is taken that way was
/// measured, and black was the closest.
/// </para>
/// </remarks>
internal sealed class ColorLattice
{
    private const int LinearSteps = 4096;
    private const int RgbSide = 33;
    private const int CmykSide = 21;

    // sRGB's curve from linear light, at even steps from 0 to 1, to be interpolated between.
    private static readonly float[] Encoded = Encoding();

    private readonly int _componentCount;
    private readonly int _last;
    private readonly int _blackStride;

    // Three numbers of linear light for each point. The third component varies fastest, then the
    // second and the first, and of four, black slowest.
    private readonly float[] _linear;

    private ColorLattice(int componentCount, float[] linear)
    {
        _componentCount = componentCount;
        _last = SideOf(componentCount) - 1;
        _blackStride = (_last + 1) * (_last + 1) * (_last + 1) * 3;
        _linear = linear;
    }

    /// <summary>
    /// How many points the lattice of colours of so many components has, and so how many colours
    /// sampling it costs. 0 where there is no lattice for that many.
    /// </summary>
    internal static int PointsFor(int componentCount) => componentCount switch
    {
        3 => RgbSide * RgbSide * RgbSide,
        4 => CmykSide * CmykSide * CmykSide * CmykSide,
        _ => 0
    };

    /// <summary>What the lattice of colours of so many components keeps: three floats a point.</summary>
    internal static int BytesFor(int componentCount) => PointsFor(componentCount) * 3 * sizeof(float);

    private static int SideOf(int componentCount) => componentCount == 3 ? RgbSide : CmykSide;

    /// <summary>The lattice of a conversion, sampled now. Null where the conversion threw.</summary>
    internal static ColorLattice Sample(ColorConversion conversion)
    {
        var count = conversion.ComponentCount;
        var side = SideOf(count);
        var points = PointsFor(count);
        var linear = new float[points * 3];
        var components = new float[ColorConversion.BatchSize * count];
        for (var first = 0; first < points; first += ColorConversion.BatchSize)
        {
            var run = Math.Min(ColorConversion.BatchSize, points - first);
            for (var index = 0; index < run; index++)
            {
                var rest = first + index;
                for (var place = 0; place < count; place++, rest /= side)
                {
                    var component = place < 3 ? 2 - place : place;
                    components[index * count + component] = rest % side / (float)(side - 1);
                }
            }

            if (!conversion.TryRun(components.AsSpan(0, run * count), linear.AsSpan(first * 3, run * 3)))
                return null;
        }

        for (var at = 0; at < linear.Length; at++)
            linear[at] = ToLinear(linear[at]);
        return new ColorLattice(count, linear);
    }

    /// <summary>A run of colours, each from 0 to 1, as <see cref="ColorConversion.TryRun"/> takes them.</summary>
    internal void Run(ReadOnlySpan<float> components, Span<float> rgb)
    {
        var nodes = _linear;
        for (int from = 0, to = 0; from + _componentCount <= components.Length; from += _componentCount, to += 3)
        {
            var corners = Tetrahedron(components[from], components[from + 1], components[from + 2]);
            if (_componentCount == 3)
            {
                for (var channel = 0; channel < 3; channel++)
                    rgb[to + channel] = ToSrgb(corners.Weigh(nodes, corners.Origin + channel));
                continue;
            }

            var black = components[from + 3] * _last;
            var below = Math.Min((int)black, _last - 1);
            var share = black - below;
            var lower = corners.Origin + below * _blackStride;
            var upper = lower + _blackStride;
            for (var channel = 0; channel < 3; channel++)
            {
                var low = corners.Weigh(nodes, lower + channel);
                rgb[to + channel] = ToSrgb(low + share * (corners.Weigh(nodes, upper + channel) - low));
            }
        }
    }

    // The cube of the grid a colour falls in is cut into six tetrahedra along its diagonal from
    // the corner nearest 0 to the one nearest 1, and the colour is weighed between the four
    // corners of the one it falls in (Sakamoto's method, as Little CMS has it).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Corners Tetrahedron(float x, float y, float z)
    {
        var side = _last + 1;
        int strideX = side * side * 3, strideY = side * 3;
        const int strideZ = 3;

        x *= _last;
        y *= _last;
        z *= _last;
        var cellX = Math.Min((int)x, _last - 1);
        var cellY = Math.Min((int)y, _last - 1);
        var cellZ = Math.Min((int)z, _last - 1);
        x -= cellX;
        y -= cellY;
        z -= cellZ;

        var origin = cellX * strideX + cellY * strideY + cellZ * strideZ;
        var far = strideX + strideY + strideZ;
        if (x >= y)
        {
            if (y >= z)
                return new Corners(origin, strideX, strideX + strideY, far, x, y, z);
            if (x >= z)
                return new Corners(origin, strideX, strideX + strideZ, far, x, z, y);
            return new Corners(origin, strideZ, strideX + strideZ, far, z, x, y);
        }

        if (z >= y)
            return new Corners(origin, strideZ, strideY + strideZ, far, z, y, x);
        if (z >= x)
            return new Corners(origin, strideY, strideY + strideZ, far, y, z, x);
        return new Corners(origin, strideY, strideX + strideY, far, y, x, z);
    }

    /// <summary>
    /// The tetrahedron a colour falls in: where its first corner is, how far past it the other
    /// three are, and how far along each edge between them the colour is.
    /// </summary>
    private readonly struct Corners(int origin, int second, int third, int fourth, float along1, float along2, float along3)
    {
        public int Origin { get; } = origin;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Weigh(float[] nodes, int at)
        {
            var first = nodes[at];
            var next = nodes[at + second];
            var then = nodes[at + third];
            return first + along1 * (next - first) + along2 * (then - next) + along3 * (nodes[at + fourth] - then);
        }
    }

    // sRGB's curve both ways, its straight foot continued below 0 and its power above 1, because
    // a converter answers a colour outside sRGB that way and the caller is the one to hold it.
    private static float ToLinear(float encoded) =>
        encoded <= 0.04045f ? encoded / 12.92f : (float)Math.Pow((encoded + 0.055) / 1.055, 2.4);

    private static float ToSrgbExactly(float linear) =>
        linear <= 0.0031308f ? linear * 12.92f : (float)(1.055 * Math.Pow(linear, 1 / 2.4) - 0.055);

    private static float ToSrgb(float linear)
    {
        if (!(linear > 0.0031308f) || linear >= 1)
            return ToSrgbExactly(linear);

        var at = linear * LinearSteps;
        var below = (int)at;
        var share = at - below;
        return Encoded[below] + share * (Encoded[below + 1] - Encoded[below]);
    }

    private static float[] Encoding()
    {
        var table = new float[LinearSteps + 1];
        for (var step = 0; step <= LinearSteps; step++)
            table[step] = ToSrgbExactly(step / (float)LinearSteps);
        return table;
    }
}
