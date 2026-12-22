using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A space whose colours page rendering works out in sRGB itself, drawn to an output that is not
/// sRGB: each colour through the space, and its sRGB through the colour management's conversion
/// of sRGB.
/// </summary>
/// <remarks>
/// <para>
/// The second step is made under <see cref="RenderColor.IntentToOutput"/>: relative colorimetric
/// whatever intent the colour is painted under, except where a press is proofed. Where there is no
/// conversion, the sRGB numbers are drawn, and the render says so once.
/// </para>
/// <para>
/// A colour the inner space holds to sRGB is held before it reaches the output, so CalGray, CalRGB
/// and Lab are drawn by this only where <see cref="CieToOutputColorSpace"/> has no conversion.
/// </para>
/// </remarks>
/// <param name="inner">The space that answers sRGB.</param>
/// <param name="srgb">sRGB as a profile.</param>
/// <param name="color">The render, which makes the conversion and reports where there is none.</param>
internal sealed class SrgbChainColorSpace(RenderColorSpace inner, ProfileConversions srgb, RenderColor color)
    : RenderColorSpace
{
    internal override int ComponentCount => inner.ComponentCount;

    internal override RenderColorSpace Named => inner;

    internal override double[] InitialComponents => inner.InitialComponents;

    internal override bool PaintsNothing => inner.PaintsNothing;

    internal override bool IsIntentSensitive => color.IsProofed;

    internal override bool IsColourOfItsDecodedJpeg => false;

    internal override (double Low, double High) RangeOf(int component) => inner.RangeOf(component);

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        var worked = inner.ToRgb(components, intent);
        var toOutput = color.IntentToOutput(intent);
        if (color.ConversionOf(srgb, toOutput) is { } conversion)
        {
            Span<double> rgb = stackalloc double[3] { worked.Red, worked.Green, worked.Blue };
            if (conversion.TryOne(rgb, out var converted))
                return converted;

            // It threw just now, which the render is told by asking again.
            color.ConversionOf(srgb, toOutput);
        }

        return worked;
    }
}
