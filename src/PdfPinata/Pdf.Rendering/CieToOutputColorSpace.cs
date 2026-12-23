using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A CalGray, CalRGB or Lab space drawn to an output that is not sRGB: each colour's XYZ through
/// the colour management's conversion of <see cref="WideRgb"/>, so that the output's gamut and not
/// sRGB's is what holds it.
/// </summary>
/// <remarks>
/// The conversion is made under <see cref="RenderColor.IntentToOutput"/>: relative colorimetric
/// whatever intent the colour is painted under, except where a press is proofed. Colour management
/// that has no conversion of the profile is not reported: the colour goes by way of sRGB, which is
/// right for every colour sRGB can hold.
/// </remarks>
/// <param name="inner">The space that answers XYZ.</param>
/// <param name="bySrgb">The same space by way of sRGB.</param>
/// <param name="color">The render, which makes the conversion.</param>
internal sealed class CieToOutputColorSpace(CieColorSpace inner, RenderColorSpace bySrgb, RenderColor color)
    : RenderColorSpace
{
    internal override int ComponentCount => inner.ComponentCount;

    internal override RenderColorSpace Named => inner;

    internal override bool IsIntentSensitive => color.IsProofed;

    internal override bool IsColourOfItsDecodedJpeg => false;

    internal override (double Low, double High) RangeOf(int component) => inner.RangeOf(component);

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        if (color.WideRgbConversion(intent) is { } conversion)
        {
            var (x, y, z) = inner.ToXyz(components);
            Span<double> rgb = stackalloc double[3];
            WideRgb.FromXyz(x, y, z, rgb);
            if (conversion.TryOne(rgb, out var converted))
                return converted;
        }

        return bySrgb.ToRgb(components, intent);
    }
}
