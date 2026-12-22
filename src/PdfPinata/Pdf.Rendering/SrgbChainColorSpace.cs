using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A space whose colours page rendering works out in sRGB itself, drawn to an output that is not
/// sRGB: each colour through the space, and its sRGB through the colour management's conversion
/// of sRGB.
/// </summary>
/// <remarks>
/// <para>
/// The second step is made under the relative colorimetric intent whatever intent the colour is
/// painted under, so the space is not intent sensitive. Where there is no conversion, the sRGB
/// numbers are drawn, and the render says so once.
/// </para>
/// <para>
/// A colour the inner space holds to sRGB is held before it reaches the output. A CalRGB or a Lab
/// colour outside sRGB is therefore drawn by <see cref="CieToOutputColorSpace"/>, and by this only
/// where the colour management cannot convert for that.
/// </para>
/// </remarks>
/// <param name="inner">The space that answers sRGB.</param>
/// <param name="srgb">sRGB as a profile.</param>
/// <param name="color">The render, which makes the conversion and reports where there is none.</param>
internal sealed class SrgbChainColorSpace(RenderColorSpace inner, ProfileConversions srgb, RenderColor color)
    : RenderColorSpace
{
    internal override int ComponentCount => inner.ComponentCount;

    internal override double[] InitialComponents => inner.InitialComponents;

    internal override bool PaintsNothing => inner.PaintsNothing;

    internal override bool IsColourOfItsDecodedJpeg => false;

    internal override (double Low, double High) RangeOf(int component) => inner.RangeOf(component);

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        var worked = inner.ToRgb(components, intent);
        if (color.ConversionOf(srgb, PageRenderingIntent.RelativeColorimetric) is { } conversion)
        {
            Span<double> rgb = stackalloc double[3] { worked.Red, worked.Green, worked.Blue };
            if (conversion.TryOne(rgb, out var converted))
                return converted;

            // It threw just now, which the render is told by asking again.
            color.ConversionOf(srgb, PageRenderingIntent.RelativeColorimetric);
        }

        return worked;
    }
}
