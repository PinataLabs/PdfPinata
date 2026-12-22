using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// <c>[/CalGray dictionary]</c> and <c>[/CalRGB dictionary]</c> (ISO 32000-1 8.6.5.2 and
/// 8.6.5.3), drawn as sRGB: each component raised to its gamma, taken to XYZ under the file's
/// white point, adapted to D50 and then drawn as <see cref="XyzToSrgb"/> draws it.
/// </summary>
/// <remarks>
/// The white point is adapted to D50 by the Bradford transform, so the white a file names is
/// drawn white, as an ICC profile and Ghostscript draw it. The <c>/BlackPoint</c> is not read:
/// Ghostscript ignores it, and a calibrated colour is not rescaled by it here either.
/// </remarks>
internal sealed class CalibratedColorSpace : CieColorSpace
{
    private static readonly double[] Bradford =
    [
        0.8951, 0.2664, -0.1614,
        -0.7502, 1.7135, 0.0367,
        0.0389, -0.0685, 1.0296
    ];

    private static readonly double[] BradfordInverse = Inverse(Bradford);

    private readonly double[] _gamma;

    // What the raised components are multiplied by: into XYZ under D50, and on into sRGB's light.
    private readonly double[] _toXyz;
    private readonly double[] _linear;

    // An image asks for a colour per pixel, and each would cost six powers. A space asked this
    // often is answered from tables instead; a flat fill never reaches it. A gamma below 1 is
    // too steep near zero for a table to follow, so a space with one keeps its powers.
    private const int UsesBeforeTables = 2048;
    private const int TableSteps = 1024;
    private readonly bool _canTabulate;
    private int _uses;
    private double[][] _tables;

    // For CalRGB, matrix is the nine numbers of /Matrix: the XYZ of A, B and C in turn. CalGray ignores it.
    internal CalibratedColorSpace(int componentCount, ReadOnlySpan<double> whitePoint, double[] gamma, double[] matrix)
    {
        ComponentCount = componentCount;
        _gamma = gamma;
        _canTabulate = Array.TrueForAll(gamma, g => g >= 1);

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

        _toXyz = Multiply(AdaptationTo(whitePoint), xyz);
        _linear = Multiply(XyzToSrgb.Matrix, _toXyz);
    }

    internal override int ComponentCount { get; }

    /// <summary>
    /// Whether a white point can be adapted to D50: the Bradford response of each of its cones is
    /// above zero, which a white with a very small X or Z is not.
    /// </summary>
    internal static bool CanAdapt(ReadOnlySpan<double> white)
    {
        var response = Apply(Bradford, white[0], white[1], white[2]);
        return response[0] > 0 && response[1] > 0 && response[2] > 0;
    }

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        var (a, b, c) = Raised(components);
        var encode = _tables == null ? XyzToSrgb.Encode : (Func<double, double>)XyzToSrgb.EncodeFromTable;

        return new PagePaint(
            encode(_linear[0] * a + _linear[1] * b + _linear[2] * c),
            encode(_linear[3] * a + _linear[4] * b + _linear[5] * c),
            encode(_linear[6] * a + _linear[7] * b + _linear[8] * c));
    }

    internal override (double X, double Y, double Z) ToXyz(ReadOnlySpan<double> components)
    {
        var (a, b, c) = Raised(components);
        return (_toXyz[0] * a + _toXyz[1] * b + _toXyz[2] * c,
            _toXyz[3] * a + _toXyz[4] * b + _toXyz[5] * c,
            _toXyz[6] * a + _toXyz[7] * b + _toXyz[8] * c);
    }

    private (double A, double B, double C) Raised(ReadOnlySpan<double> components)
    {
        if (_tables == null && _canTabulate && ++_uses > UsesBeforeTables)
            _tables = BuildTables();

        return (Raised(components[0], 0, _tables),
            ComponentCount == 3 ? Raised(components[1], 1, _tables) : 0,
            ComponentCount == 3 ? Raised(components[2], 2, _tables) : 0);
    }

    private double Raised(double component, int index, double[][] tables)
    {
        component = XyzToSrgb.Clip(component, 0, 1);
        if (tables == null)
            return Math.Pow(component, _gamma[index]);

        var position = component * TableSteps;
        var step = Math.Min((int)position, TableSteps - 1);
        var table = tables[index];
        return table[step] + (table[step + 1] - table[step]) * (position - step);
    }

    private double[][] BuildTables()
    {
        var tables = new double[ComponentCount][];
        for (var index = 0; index < tables.Length; index++)
        {
            tables[index] = new double[TableSteps + 1];
            for (var step = 0; step <= TableSteps; step++)
                tables[index][step] = Math.Pow((double)step / TableSteps, _gamma[index]);
        }

        return tables;
    }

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
