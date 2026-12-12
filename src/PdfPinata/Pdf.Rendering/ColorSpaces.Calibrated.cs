using System;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

internal static partial class ColorSpaces
{
    /// <summary>
    /// <c>[/CalGray dictionary]</c> or <c>[/CalRGB dictionary]</c>. A dictionary that cannot be
    /// read is reported and the space is the device space of the same number of components.
    /// </summary>
    private static RenderColorSpace ResolveCalibrated(string family, PdfArray array, RenderContext context)
    {
        var count = family == "/CalGray" ? 1 : 3;
        var dictionary = array.Elements.Count > 1 ? PdfReference.Dereference(array.Elements[1]) as PdfDictionary : null;
        RenderColorSpace space = null;
        var problem = dictionary == null
            ? "A calibrated space is [" + family + " dictionary]. This one has no dictionary."
            : ReadCalibration(dictionary, count, out space);

        if (problem == null)
            return space;

        Invalid(context, family, problem + " It is drawn as the device space.");
        return RenderColor.Plain(count);
    }

    private static string ReadCalibration(PdfDictionary dictionary, int count, out RenderColorSpace space)
    {
        space = null;
        var white = PdfFunction.Numbers(dictionary.Elements["/WhitePoint"]);
        if (white is not { Length: 3 } || white[0] <= 0 || white[2] <= 0 || Math.Abs(white[1] - 1) > 0.001)
            return "The /WhitePoint is required, and is the X, Y and Z of a white whose Y is 1.";

        var gamma = new double[count];
        Array.Fill(gamma, 1.0);
        var item = dictionary.Elements["/Gamma"];
        if (!PdfItemValues.IsNull(item))
        {
            var read = count == 1 && PdfItemValues.TryGetNumber(item, out var one) ? [one] : PdfFunction.Numbers(item);
            if (read == null || read.Length != count || Array.Exists(read, g => !(g > 0)))
                return count == 1 ? "The /Gamma of a CalGray space is one number above zero." : "The /Gamma of a CalRGB space is three numbers above zero.";
            gamma = read;
        }

        double[] matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        item = dictionary.Elements["/Matrix"];
        if (count == 3 && !PdfItemValues.IsNull(item))
        {
            matrix = PdfFunction.Numbers(item);
            if (matrix is not { Length: 9 })
                return "The /Matrix of a CalRGB space is nine numbers.";
        }

        space = new CalibratedColorSpace(count, white, gamma, matrix);
        return null;
    }
}
