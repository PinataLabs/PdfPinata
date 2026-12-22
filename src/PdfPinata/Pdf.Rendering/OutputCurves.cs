using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// How the numbers of an output profile stand for light, a curve for each of its channels: what a
/// <see cref="ColorLattice"/> of colours in that output is made linear by.
/// </summary>
/// <remarks>
/// The curves are measured and not read off the profile, so they are the engine's own and nothing
/// new is asked of it: a ramp of greys is converted from sRGB, and a grey of sRGB is as much of
/// each channel's light in any RGB output, because white is white in both.
/// </remarks>
internal sealed class OutputCurves
{
    private const int Steps = 4096;

    // The output's three numbers for each grey of sRGB, at even steps from 0 to 1. Null is sRGB's own curve.
    private readonly float[] _ramp;

    private OutputCurves(float[] ramp) => _ramp = ramp;

    /// <summary>
    /// The curves of the output a conversion of sRGB answers in. sRGB's own where there is no such
    /// conversion, where it throws, or where what it answers does not rise from black to white,
    /// as an output of tables may not.
    /// </summary>
    internal static OutputCurves Of(ColorConversion fromSrgb)
    {
        if (fromSrgb == null)
            return new OutputCurves(null);

        var ramp = new float[(Steps + 1) * 3];
        for (var step = 0; step <= Steps; step++)
            ramp.AsSpan(step * 3, 3).Fill(step / (float)Steps);

        var greys = ramp.AsSpan().ToArray();
        for (var first = 0; first < ramp.Length; first += ColorConversion.BatchSize * 3)
        {
            var length = Math.Min(ColorConversion.BatchSize * 3, ramp.Length - first);
            if (!fromSrgb.TryRun(greys.AsSpan(first, length), ramp.AsSpan(first, length)))
                return new OutputCurves(null);
        }

        return new OutputCurves(Rises(ramp) ? ramp : null);
    }

    /// <summary>The light a number of a channel stands for, 1 for white's. Outside the output the curve's ends go on as they were going.</summary>
    internal float ToLinear(float encoded, int channel)
    {
        if (_ramp == null)
            return ColorLattice.ToLinear(encoded);

        int below = 0, above = Steps;
        while (above - below > 1)
        {
            var middle = (below + above) >> 1;
            if (_ramp[middle * 3 + channel] <= encoded)
                below = middle;
            else
                above = middle;
        }

        var from = _ramp[below * 3 + channel];
        return ColorLattice.ToLinear((below + (encoded - from) / (_ramp[below * 3 + 3 + channel] - from)) / Steps);
    }

    /// <summary>The number of a channel that stands for so much light: <see cref="ToLinear"/> undone.</summary>
    internal float FromLinear(float linear, int channel)
    {
        var grey = ColorLattice.ToSrgb(linear);
        if (_ramp == null)
            return grey;

        var at = grey * Steps;
        var below = Math.Clamp((int)at, 0, Steps - 1);
        var from = _ramp[below * 3 + channel];
        return from + (at - below) * (_ramp[below * 3 + 3 + channel] - from);
    }

    // The two end steps have to rise and not only not fall, because the curve goes on from them.
    private static bool Rises(float[] ramp)
    {
        for (var at = 3; at < ramp.Length; at++)
        {
            if (!(ramp[at] >= ramp[at - 3]))
                return false;
        }

        for (var channel = 0; channel < 3; channel++)
        {
            if (!(ramp[3 + channel] > ramp[channel]) || !(ramp[Steps * 3 + channel] > ramp[Steps * 3 - 3 + channel]))
                return false;
        }

        return true;
    }
}
