using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// <c>[/Lab dictionary]</c> (ISO 32000-1 8.6.5.4), drawn as sRGB: L*, a* and b* to XYZ under the
/// D50 white, then by the sRGB matrix adapted to D50 and sRGB's transfer curve. A colour outside
/// sRGB is held to it a channel at a time.
/// </summary>
/// <remarks>
/// The <c>/WhitePoint</c> is not read. Ghostscript draws Lab relative to its own white, as an ICC
/// profile does, so the white a file names is drawn white and the same three numbers are the
/// same colour under any white point; this draws them as it does. L* is held to 0 to 100 and a*
/// and b* to the <c>/Range</c>, which is also what an image's samples and an Indexed table's
/// bytes are spread over.
/// </remarks>
internal sealed class LabColorSpace(double aLow, double aHigh, double bLow, double bHigh) : CieColorSpace
{
    internal override int ComponentCount => 3;

    internal override (double Low, double High) RangeOf(int component) => component switch
    {
        0 => (0, 100),
        1 => (aLow, aHigh),
        _ => (bLow, bHigh)
    };

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        var (x, y, z) = ToXyz(components);
        return XyzToSrgb.ToPaint(x, y, z);
    }

    internal override (double X, double Y, double Z) ToXyz(ReadOnlySpan<double> components)
    {
        var l = Clip(components[0], 0, 100);
        var fy = (l + 16) / 116;
        return (XyzToSrgb.WhiteX * InverseOfCieF(fy + Clip(components[1], aLow, aHigh) / 500),
            InverseOfCieF(fy),
            XyzToSrgb.WhiteZ * InverseOfCieF(fy - Clip(components[2], bLow, bHigh) / 200));
    }

    private static double InverseOfCieF(double t) => t > 6.0 / 29 ? t * t * t : 3 * (6.0 / 29) * (6.0 / 29) * (t - 4.0 / 29);

    private static double Clip(double value, double low, double high) => XyzToSrgb.Clip(value, low, high);
}
