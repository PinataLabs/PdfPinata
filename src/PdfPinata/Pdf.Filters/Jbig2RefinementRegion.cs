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

        var width = bitmap.Width;
        var above = new byte[width + 2 * Margin];
        var current = new byte[width + 2 * Margin];
        var referenceAbove = new byte[width + 2 * Margin];
        var referenceAt = new byte[width + 2 * Margin];
        var referenceBelow = new byte[width + 2 * Margin];
        Unpack(reference, -1L - offsetY, offsetX, referenceAt);
        Unpack(reference, -offsetY, offsetX, referenceBelow);

        for (var y = 0; y < bitmap.Height; y++)
        {
            if (typicalPrediction)
                isTypical ^= decoder.Decode(contexts, typicalContext) == 1;

            (above, current) = (current, above);
            current.AsSpan().Clear();
            (referenceAbove, referenceAt, referenceBelow) = (referenceAt, referenceBelow, referenceAbove);
            var referenceY = (long)y - offsetY;
            Unpack(reference, referenceY + 1, offsetX, referenceBelow);

            var row = bitmap.Row(y);
            for (var x = 0; x < width; x++)
            {
                var at = Margin + x;
                int pixel;
                if (isTypical && Uniform(referenceAbove, referenceAt, referenceBelow, at) is { } predicted)
                {
                    pixel = predicted;
                }
                else
                {
                    var context = current[at - 1] | above[at + 1] << 1 | above[at] << 2;
                    if (template == 0)
                    {
                        context |= Pixel(bitmap, current, above, x + adaptive[0], y, adaptive[1]) << 3
                                   | referenceBelow[at + 1] << 4
                                   | referenceBelow[at] << 5
                                   | referenceBelow[at - 1] << 6
                                   | referenceAt[at + 1] << 7
                                   | referenceAt[at] << 8
                                   | referenceAt[at - 1] << 9
                                   | referenceAbove[at + 1] << 10
                                   | referenceAbove[at] << 11
                                   | ReferencePixel(reference, referenceAbove, referenceAt, referenceBelow, x, adaptive[2], referenceY, adaptive[3], offsetX) << 12;
                    }
                    else
                    {
                        context |= above[at - 1] << 3
                                   | referenceBelow[at + 1] << 4
                                   | referenceBelow[at] << 5
                                   | referenceAt[at + 1] << 6
                                   | referenceAt[at] << 7
                                   | referenceAt[at - 1] << 8
                                   | referenceAbove[at] << 9;
                    }

                    pixel = decoder.Decode(contexts, context);
                }

                if (pixel != 0)
                {
                    current[at] = 1;
                    row[x >> 3] |= (byte)(0x80 >> (x & 7));
                }
            }
        }
    }

    /// <summary>
    /// How far left or right of the bitmap the rows reach: as far as every template pixel but the
    /// adaptive ones, which are read outside the rows where they fall outside them.
    /// </summary>
    private const int Margin = 1;

    /// <summary>
    /// Fills <paramref name="into"/>, a row of a byte a pixel with <see cref="Margin"/> either side,
    /// with the reference's row <paramref name="y"/> as the bitmap being decoded sees it: its pixel
    /// x - <paramref name="offsetX"/> at <see cref="Margin"/> + x, and 0 outside the reference.
    /// </summary>
    private static void Unpack(Jbig2Bitmap reference, long y, int offsetX, byte[] into)
    {
        into.AsSpan().Clear();
        if (y < 0 || y >= reference.Height)
            return;

        var first = (long)-Margin - offsetX;
        var from = Math.Max(0, -first);
        var to = Math.Min(into.Length, reference.Width - first);
        var data = reference.Data;
        var rowStart = (int)y * reference.Stride;
        for (var index = from; index < to; index++)
        {
            var x = (int)(first + index);
            into[index] = (byte)((data[rowStart + (x >> 3)] >> (7 - (x & 7))) & 1);
        }
    }

    /// <summary>The adaptive pixel in the bitmap being decoded, <paramref name="dy"/> rows up, which is no lower than the row being decoded.</summary>
    private static int Pixel(Jbig2Bitmap bitmap, byte[] current, byte[] above, int x, int y, int dy) => dy switch
    {
        _ when (uint)x >= (uint)bitmap.Width => 0,
        0 => current[Margin + x],
        -1 => above[Margin + x],
        _ => bitmap.GetPixel(x, y + dy),
    };

    /// <summary>The adaptive pixel in the reference, which may be in any row.</summary>
    private static int ReferencePixel(Jbig2Bitmap reference, byte[] referenceAbove, byte[] referenceAt, byte[] referenceBelow,
        int x, int dx, long referenceY, int dy, int offsetX)
    {
        var index = Margin + x + dx;
        if ((uint)index < (uint)referenceAt.Length && dy is >= -1 and <= 1)
            return (dy < 0 ? referenceAbove : dy == 0 ? referenceAt : referenceBelow)[index];
        return reference.GetPixel((int)Math.Clamp((long)x + dx - offsetX, -1, reference.Width),
            (int)Math.Clamp(referenceY + dy, -1, reference.Height));
    }

    /// <summary>
    /// The value of the nine reference pixels around a place where they are all the same, which
    /// a typical row's pixel then takes uncoded; or null where they differ: 6.3.5.6.
    /// </summary>
    private static int? Uniform(byte[] above, byte[] at, byte[] below, int index)
    {
        var value = at[index];
        for (var dx = -1; dx <= 1; dx++)
        {
            if (above[index + dx] != value || at[index + dx] != value || below[index + dx] != value)
                return null;
        }

        return value;
    }
}
