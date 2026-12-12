using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The last step of every CIE-based space this core computes: XYZ under the D50 white to sRGB,
/// by the sRGB matrix adapted to D50 and then sRGB's transfer curve.
/// </summary>
internal static class XyzToSrgb
{
    internal const double WhiteX = 0.9642;
    internal const double WhiteY = 1;
    internal const double WhiteZ = 0.8249;

    internal static readonly double[] Matrix =
    [
        3.1338561, -1.6168667, -0.4906146,
        -0.9787684, 1.9161415, 0.0334540,
        0.0719453, -0.2289914, 1.4052427
    ];

    internal static PagePaint ToPaint(double x, double y, double z) => new(
        Encode(Matrix[0] * x + Matrix[1] * y + Matrix[2] * z),
        Encode(Matrix[3] * x + Matrix[4] * y + Matrix[5] * z),
        Encode(Matrix[6] * x + Matrix[7] * y + Matrix[8] * z));

    private const int EncodeSteps = 4096;

    private static readonly Lazy<double[]> EncodeTable = new(() =>
    {
        var table = new double[EncodeSteps + 1];
        for (var step = 0; step <= EncodeSteps; step++)
            table[step] = Encode((double)step / EncodeSteps);
        return table;
    });

    /// <summary>
    /// <see cref="Encode"/> read from a table of 4096 steps and interpolated, which is within a
    /// thousandth of a level of it and is what a run of colours is encoded by.
    /// </summary>
    internal static double EncodeFromTable(double linear)
    {
        var table = EncodeTable.Value;
        var position = Clip(linear, 0, 1) * EncodeSteps;
        var step = Math.Min((int)position, EncodeSteps - 1);
        return table[step] + (table[step + 1] - table[step]) * (position - step);
    }

    internal static double Encode(double linear)
    {
        linear = Clip(linear, 0, 1);
        return linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
    }

    internal static double Clip(double value, double low, double high) =>
        double.IsNaN(value) ? low : Math.Clamp(value, low, high);
}
