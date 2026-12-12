using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// <c>[/CalGray dictionary]</c> and <c>[/CalRGB dictionary]</c> (ISO 32000-1 8.6.5.2 and
/// 8.6.5.3), drawn as sRGB: each component raised to its gamma, taken to XYZ under the file's
/// white point, adapted to D50 and then drawn as <see cref="XyzToSrgb"/> draws it.
/// </summary>
/// <remarks>
/// <para>
/// The white point is adapted to D50 by the Bradford transform, so the white a file names is
/// drawn white, as an ICC profile and Ghostscript draw it. The <c>/BlackPoint</c> is not read:
/// Ghostscript ignores it, and a calibrated colour is not rescaled by it here either.
/// </para>
/// <para>
/// CalGray is the one-component case: its gamma gives Y, and its colour is the white point
/// scaled by that Y.
/// </para>
/// </remarks>
internal sealed class CalibratedColorSpace : RenderColorSpace
{
    private static readonly double[] Bradford =
    [
        0.8951, 0.2664, -0.1614,
        -0.7502, 1.7135, 0.0367,
        0.0389, -0.0685, 1.0296
    ];

    private static readonly double[] BradfordInverse = Inverse(Bradford);

    private readonly double[] _gamma;

    // Linear sRGB of the three components once each is raised to its gamma, row by row.
    private readonly double[] _linear;

    /// <param name="componentCount">1 for CalGray and 3 for CalRGB.</param>
    /// <param name="whitePoint">The white point's X, Y and Z.</param>
    /// <param name="gamma">The gamma of each component: one for CalGray and three for CalRGB.</param>
    /// <param name="matrix">
    /// For CalRGB the nine numbers of <c>/Matrix</c>, which are the XYZ of A, B and C in turn.
    /// Ignored for CalGray.
    /// </param>
    internal CalibratedColorSpace(int componentCount, ReadOnlySpan<double> whitePoint, double[] gamma, double[] matrix)
    {
        ComponentCount = componentCount;
        _gamma = gamma;

        var xyz = new double[9];
        if (componentCount == 1)
        {
            xyz[0] = whitePoint[0];
            xyz[3] = whitePoint[1];
            xyz[6] = whitePoint[2];
        }
        else
        {
            for (var column = 0; column < 3; column++)
            {
                for (var row = 0; row < 3; row++)
                    xyz[row * 3 + column] = matrix[column * 3 + row];
            }
        }

        _linear = Multiply(XyzToSrgb.Matrix, Multiply(AdaptationTo(whitePoint), xyz));
    }

    internal override int ComponentCount { get; }

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        var a = Raised(components[0], _gamma[0]);
        var b = ComponentCount == 3 ? Raised(components[1], _gamma[1]) : 0;
        var c = ComponentCount == 3 ? Raised(components[2], _gamma[2]) : 0;

        return new PagePaint(
            XyzToSrgb.Encode(_linear[0] * a + _linear[1] * b + _linear[2] * c),
            XyzToSrgb.Encode(_linear[3] * a + _linear[4] * b + _linear[5] * c),
            XyzToSrgb.Encode(_linear[6] * a + _linear[7] * b + _linear[8] * c));
    }

    private static double Raised(double component, double gamma) =>
        Math.Pow(XyzToSrgb.Clip(component, 0, 1), gamma);

    /// <summary>The Bradford adaptation of XYZ under a white point to XYZ under D50.</summary>
    private static double[] AdaptationTo(ReadOnlySpan<double> white)
    {
        var source = Apply(Bradford, white[0], white[1], white[2]);
        var target = Apply(Bradford, XyzToSrgb.WhiteX, XyzToSrgb.WhiteY, XyzToSrgb.WhiteZ);
        var scale = new double[9];
        for (var index = 0; index < 3; index++)
            scale[index * 3 + index] = target[index] / source[index];

        return Multiply(BradfordInverse, Multiply(scale, Bradford));
    }

    private static double[] Apply(double[] matrix, double x, double y, double z) =>
    [
        matrix[0] * x + matrix[1] * y + matrix[2] * z,
        matrix[3] * x + matrix[4] * y + matrix[5] * z,
        matrix[6] * x + matrix[7] * y + matrix[8] * z
    ];

    private static double[] Multiply(double[] left, double[] right)
    {
        var product = new double[9];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                for (var k = 0; k < 3; k++)
                    product[row * 3 + column] += left[row * 3 + k] * right[k * 3 + column];
            }
        }

        return product;
    }

    private static double[] Inverse(double[] m)
    {
        var determinant = m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
        return
        [
            (m[4] * m[8] - m[5] * m[7]) / determinant, (m[2] * m[7] - m[1] * m[8]) / determinant, (m[1] * m[5] - m[2] * m[4]) / determinant,
            (m[5] * m[6] - m[3] * m[8]) / determinant, (m[0] * m[8] - m[2] * m[6]) / determinant, (m[2] * m[3] - m[0] * m[5]) / determinant,
            (m[3] * m[7] - m[4] * m[6]) / determinant, (m[1] * m[6] - m[0] * m[7]) / determinant, (m[0] * m[4] - m[1] * m[3]) / determinant
        ];
    }
}
