using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// The generic refinement region decoding procedure of ITU-T T.88 6.3: a bitmap coded as a
/// correction of a reference bitmap, each pixel in the context of its decoded neighbours and of
/// the reference's pixels around the same place.
/// </summary>
internal static class Jbig2RefinementRegion
{
    /// <summary>The contexts a template has.</summary>
    internal static int ContextCount(int template) => template == 0 ? 1 << 13 : 1 << 10;

    /// <summary>
    /// Decodes <paramref name="bitmap"/>, whose pixel (x, y) corrects the reference's pixel
    /// (x - <paramref name="offsetX"/>, y - <paramref name="offsetY"/>). For template 0,
    /// <paramref name="adaptive"/> is the two adaptive pixels, x then y: the first in the bitmap
    /// being decoded and the second in the reference.
    /// </summary>
    internal static void Decode(Jbig2ArithmeticDecoder decoder, byte[] contexts, Jbig2Bitmap bitmap, int template,
        Jbig2Bitmap reference, int offsetX, int offsetY, bool typicalPrediction, ReadOnlySpan<sbyte> adaptive)
    {
        if (template == 0 && (adaptive[1] > 0 || (adaptive[1] == 0 && adaptive[0] >= 0)))
            throw new InvalidDataException("A JBIG2 adaptive template pixel is not before the pixel it helps to decode.");

        // The context in which "this row is typical" is coded: the reference pixel at the same
        // place alone set, Figures 14 and 15.
        var typicalContext = template == 0 ? 1 << 8 : 1 << 7;
        var isTypical = false;

        for (var y = 0; y < bitmap.Height; y++)
        {
            if (typicalPrediction)
                isTypical ^= decoder.Decode(contexts, typicalContext) == 1;

            var referenceY = y - offsetY;
            for (var x = 0; x < bitmap.Width; x++)
            {
                var referenceX = x - offsetX;
                if (isTypical && Uniform(reference, referenceX, referenceY) is { } predicted)
                {
                    if (predicted != 0)
                        bitmap.SetPixel(x, y);
                    continue;
                }

                var context = bitmap.GetPixel(x - 1, y)
                              | bitmap.GetPixel(x + 1, y - 1) << 1
                              | bitmap.GetPixel(x, y - 1) << 2;
                if (template == 0)
                {
                    context |= bitmap.GetPixel(x + adaptive[0], y + adaptive[1]) << 3
                               | reference.GetPixel(referenceX + 1, referenceY + 1) << 4
                               | reference.GetPixel(referenceX, referenceY + 1) << 5
                               | reference.GetPixel(referenceX - 1, referenceY + 1) << 6
                               | reference.GetPixel(referenceX + 1, referenceY) << 7
                               | reference.GetPixel(referenceX, referenceY) << 8
                               | reference.GetPixel(referenceX - 1, referenceY) << 9
                               | reference.GetPixel(referenceX + 1, referenceY - 1) << 10
                               | reference.GetPixel(referenceX, referenceY - 1) << 11
                               | reference.GetPixel(referenceX + adaptive[2], referenceY + adaptive[3]) << 12;
                }
                else
                {
                    context |= bitmap.GetPixel(x - 1, y - 1) << 3
                               | reference.GetPixel(referenceX + 1, referenceY + 1) << 4
                               | reference.GetPixel(referenceX, referenceY + 1) << 5
                               | reference.GetPixel(referenceX + 1, referenceY) << 6
                               | reference.GetPixel(referenceX, referenceY) << 7
                               | reference.GetPixel(referenceX - 1, referenceY) << 8
                               | reference.GetPixel(referenceX, referenceY - 1) << 9;
                }

                if (decoder.Decode(contexts, context) != 0)
                    bitmap.SetPixel(x, y);
            }
        }
    }

    /// <summary>
    /// The value of the nine reference pixels around a place where they are all the same, which
    /// a typical row's pixel then takes uncoded; or null where they differ: 6.3.5.6.
    /// </summary>
    private static int? Uniform(Jbig2Bitmap reference, int x, int y)
    {
        var value = reference.GetPixel(x, y);
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                if (reference.GetPixel(x + dx, y + dy) != value)
                    return null;
            }
        }

        return value;
    }
}
