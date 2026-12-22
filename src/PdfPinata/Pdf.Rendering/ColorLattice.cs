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
/// and they are made linear by its <see cref="OutputCurves"/>. A converter into an output whose
/// curve is a gamma or a table holds a channel at 0, or at 1, where the colour is outside the
/// output, as Little CMS does. No interpolation follows the corner that puts in the channel: across
/// it FOGRA39 into Adobe RGB was 22 levels of 255 out, where it is 2 out elsewhere. So a colour in
/// a cube of the grid with such a corner in it is converted exactly.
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

    // Null where the output is sRGB.
    private readonly OutputCurves _curves;

    // Which cubes of the grid a channel is held in at some corners and not at others, in the order
    // of the points. Null where it is in none.
    private readonly bool[] _isHeldInPart;
    private readonly ColorConversion _conversion;

    private ColorLattice(ColorConversion conversion, float[] linear, OutputCurves curves, bool[] isHeldInPart)
    {
        var componentCount = conversion.ComponentCount;
        _conversion = conversion;
        _curves = curves;
        _isHeldInPart = isHeldInPart;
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

    /// <summary>
    /// The most the lattice of colours of so many components keeps: three floats a point, and for
    /// an output that is not sRGB a flag a cube, which there are fewer of than points.
    /// </summary>
    internal static int BytesFor(int componentCount, bool isOutputSrgb) =>
        PointsFor(componentCount) * (3 * sizeof(float) + (isOutputSrgb ? 0 : sizeof(bool)));

    private static int SideOf(int componentCount) => componentCount == 3 ? RgbSide : CmykSide;

    /// <summary>The lattice of a conversion, sampled now. Null where the conversion threw.</summary>
    /// <param name="conversion">What is sampled, and asked for the colours the lattice cannot answer.</param>
    /// <param name="curves">The curves of the output the conversion answers in, or null where that is sRGB.</param>
    internal static ColorLattice Sample(ColorConversion conversion, OutputCurves curves)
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

        var isHeldInPart = curves == null ? null : HeldInPart(linear, count);
        for (var at = 0; at < linear.Length; at++)
            linear[at] = curves == null ? ToLinear(linear[at]) : curves.ToLinear(linear[at], at % 3);
        return new ColorLattice(conversion, linear, curves, isHeldInPart);
    }

    /// <summary>
    /// The cubes of the grid with a channel held at 0 or 1 at some of their corners and not at
    /// others. A channel is held at 0 where a point answers exactly that and no point answers
    /// less, and at 1 likewise. Null where there is no such cube.
    /// </summary>
    private static bool[] HeldInPart(float[] encoded, int componentCount)
    {
        Span<float> least = stackalloc float[3];
        Span<float> most = stackalloc float[3];
        least.Fill(float.MaxValue);
        most.Fill(float.MinValue);
        for (var at = 0; at < encoded.Length; at++)
        {
            least[at % 3] = Math.Min(least[at % 3], encoded[at]);
            most[at % 3] = Math.Max(most[at % 3], encoded[at]);
        }

        // A bit for each channel at each end.
        var held = new byte[encoded.Length / 3];
        for (var at = 0; at < encoded.Length; at++)
        {
            var channel = at % 3;
            if (encoded[at] == 0 && least[channel] == 0)
                held[at / 3] |= (byte)(1 << channel);
            else if (encoded[at] == 1 && most[channel] == 1)
                held[at / 3] |= (byte)(8 << channel);
        }

        var side = SideOf(componentCount);
        var last = side - 1;
        var blacks = componentCount == 4 ? last : 1;
        var corners = componentCount == 4 ? 16 : 8;
        var cubes = new bool[blacks * last * last * last];
        var isAny = false;
        for (var cube = 0; cube < cubes.Length; cube++)
        {
            int z = cube % last, y = cube / last % last, x = cube / (last * last) % last, black = cube / (last * last * last);
            int some = 0, all = 0xFF;
            for (var corner = 0; corner < corners; corner++)
            {
                var point = held[(((black + (corner >> 3)) * side + x + (corner >> 2 & 1)) * side + y + (corner >> 1 & 1)) * side + z + (corner & 1)];
                some |= point;
                all &= point;
            }

            cubes[cube] = some != all;
            isAny |= cubes[cube];
        }

        return isAny ? cubes : null;
    }

    /// <summary>A run of colours, each from 0 to 1, as <see cref="ColorConversion.TryRun"/> takes them.</summary>
    /// <returns>False where the conversion was asked for some of them and threw.</returns>
    internal bool Run(ReadOnlySpan<float> components, Span<float> rgb)
    {
        var nodes = _linear;
        for (int from = 0, to = 0; from + _componentCount <= components.Length; from += _componentCount, to += 3)
        {
            var corners = Tetrahedron(components[from], components[from + 1], components[from + 2]);
            if (_componentCount == 3)
            {
                for (var channel = 0; channel < 3; channel++)
                    rgb[to + channel] = Encode(corners.Weigh(nodes, corners.Origin + channel), channel);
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
                rgb[to + channel] = Encode(low + share * (corners.Weigh(nodes, upper + channel) - low), channel);
            }
        }

        return _isHeldInPart == null || ConvertHeldInPart(components, rgb);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float Encode(float linear, int channel) => _curves == null ? ToSrgb(linear) : _curves.FromLinear(linear, channel);

    /// <summary>Converts the colours of a run whose cube has a channel held in part of it, over what was interpolated.</summary>
    private bool ConvertHeldInPart(ReadOnlySpan<float> components, Span<float> rgb)
    {
        const int chunk = 256;
        Span<int> places = stackalloc int[chunk];
        Span<float> colors = stackalloc float[chunk * 4];
        Span<float> converted = stackalloc float[chunk * 3];
        var count = components.Length / _componentCount;
        var waiting = 0;
        for (var index = 0; index < count; index++)
        {
            var color = components.Slice(index * _componentCount, _componentCount);
            if (IsHeldInPart(color))
            {
                color.CopyTo(colors.Slice(waiting * _componentCount));
                places[waiting++] = index;
            }

            if (waiting == 0 || waiting < chunk && index < count - 1)
                continue;

            if (!_conversion.TryRun(colors.Slice(0, waiting * _componentCount), converted.Slice(0, waiting * 3)))
                return false;

            for (var at = 0; at < waiting; at++)
                converted.Slice(at * 3, 3).CopyTo(rgb.Slice(places[at] * 3, 3));
            waiting = 0;
        }

        return true;
    }

    // A colour that is one of the grid's own points, as white, black and a solid ink are, was not interpolated.
    private bool IsHeldInPart(ReadOnlySpan<float> color)
    {
        var cube = 0;
        var isPoint = true;
        for (var place = 0; place < _componentCount; place++)
        {
            var at = color[_componentCount == 4 ? (place + 3) % 4 : place] * _last;
            var below = Math.Min((int)at, _last - 1);
            cube = cube * _last + below;
            isPoint &= at == below || at == _last;
        }

        return !isPoint && _isHeldInPart[cube];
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
    internal static float ToLinear(float encoded) =>
        encoded <= 0.04045f ? encoded / 12.92f : (float)Math.Pow((encoded + 0.055) / 1.055, 2.4);

    private static float ToSrgbExactly(float linear) =>
        linear <= 0.0031308f ? linear * 12.92f : (float)(1.055 * Math.Pow(linear, 1 / 2.4) - 0.055);

    internal static float ToSrgb(float linear)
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
