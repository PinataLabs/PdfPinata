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
internal sealed class LabColorSpace(double aLow, double aHigh, double bLow, double bHigh) : RenderColorSpace
{
    private const double WhiteX = 0.9642;
    private const double WhiteZ = 0.8249;

    internal override int ComponentCount => 3;

    internal override (double Low, double High) RangeOf(int component) => component switch
    {
        0 => (0, 100),
        1 => (aLow, aHigh),
        _ => (bLow, bHigh)
    };

    internal override PagePaint ToRgb(ReadOnlySpan<double> components)
    {
        var l = Clip(components[0], 0, 100);
        var fy = (l + 16) / 116;
        var x = WhiteX * Inverse(fy + Clip(components[1], aLow, aHigh) / 500);
        var y = Inverse(fy);
        var z = WhiteZ * Inverse(fy - Clip(components[2], bLow, bHigh) / 200);

        return new PagePaint(
            Encode(3.1338561 * x - 1.6168667 * y - 0.4906146 * z),
            Encode(-0.9787684 * x + 1.9161415 * y + 0.0334540 * z),
            Encode(0.0719453 * x - 0.2289914 * y + 1.4052427 * z));
    }

    // CIE 1976: the inverse of f, which is a cube above 6/29 and a line below it.
    private static double Inverse(double t) => t > 6.0 / 29 ? t * t * t : 3 * (6.0 / 29) * (6.0 / 29) * (t - 4.0 / 29);

    private static double Encode(double linear)
    {
        linear = Clip(linear, 0, 1);
        return linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
    }

    // Written so that NaN, which compares false with everything, falls to the low end.
    private static double Clip(double value, double low, double high) => value > low ? Math.Min(value, high) : low;
}
