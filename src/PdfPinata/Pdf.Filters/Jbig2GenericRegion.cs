using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// The generic region decoding procedure of ITU-T T.88 6.2: a bitmap coded a pixel at a time, each
/// in the context of the pixels above and before it, or as ITU-T T.6 facsimile data (MMR).
/// </summary>
internal static class Jbig2GenericRegion
{
    /// <summary>
    /// How far left or right of the pixel being decoded an adaptive template pixel may be: 6.2.5.4
    /// allows 128, and a pattern dictionary (6.7.5) puts one a pattern's width, up to 255, to the left.
    /// </summary>
    private const int Margin = 256;

    /// <summary>
    /// The fixed pixels of a template: how many of the row being decoded, of the row above and of
    /// the row above that, how far right of the pixel the last two reach, and where each of the
    /// three groups and each adaptive pixel sits in the context. The layout is that of Figures 3
    /// to 6, numbered as Figures 8 to 11 number it.
    /// </summary>
    private readonly record struct Template(
        int Current, int Above, int AboveAhead, int AboveShift, int Top, int TopAhead, int TopShift, int[] Adaptive, int SameAsAbove);

    private static readonly Template[] Templates =
    [
        new(4, 5, 2, 5, 3, 1, 12, [4, 10, 11, 15], 0x9B25),
        new(3, 5, 2, 4, 4, 2, 9, [3], 0x0795),
        new(2, 4, 1, 3, 3, 1, 7, [2], 0x00E5),
        new(4, 5, 1, 5, 0, 0, 0, [4], 0x0195),
    ];

    /// <summary>The contexts a template has.</summary>
    internal static int ContextCount(int template) => template switch
    {
        0 => 1 << 16,
        1 => 1 << 13,
        _ => 1 << 10,
    };

    /// <summary>How many adaptive pixels a template has, each an x and a y.</summary>
    internal static int AdaptivePixelCount(int template) => template == 0 ? 4 : 1;

    /// <summary>
    /// Decodes <paramref name="bitmap"/> with the arithmetic coder. <paramref name="adaptive"/>
    /// is the adaptive template pixels, x then y for each, and <paramref name="skip"/>, where it
    /// is not null, the pixels not coded at all, which stay white: 6.2.5.7.
    /// </summary>
    internal static void Decode(Jbig2ArithmeticDecoder decoder, byte[] contexts, Jbig2Bitmap bitmap, int templateIndex,
        bool typicalPrediction, ReadOnlySpan<int> adaptive, Jbig2Bitmap skip = null)
    {
        var template = Templates[templateIndex];
        var count = template.Adaptive.Length;
        Span<int> adaptiveX = stackalloc int[count];
        Span<int> adaptiveY = stackalloc int[count];
        for (var index = 0; index < count; index++)
        {
            adaptiveX[index] = adaptive[index * 2];
            adaptiveY[index] = adaptive[index * 2 + 1];
            if (adaptiveY[index] > 0 || (adaptiveY[index] == 0 && adaptiveX[index] >= 0))
                throw new InvalidDataException("A JBIG2 adaptive template pixel is not before the pixel it helps to decode.");
        }

        var width = bitmap.Width;
        var aboveAhead = template.AboveAhead;
        var aboveShift = template.AboveShift;
        var topAhead = template.TopAhead;
        var topShift = template.TopShift;
        var adaptiveShift = template.Adaptive;
        var currentMask = (1 << template.Current) - 1;
        var aboveMask = (1 << template.Above) - 1;
        var topMask = (1 << template.Top) - 1;

        var current = NewPaddedRow(width);
        var above = NewPaddedRow(width);
        var top = NewPaddedRow(width);
        var isSameAsAbove = false;

        for (var y = 0; y < bitmap.Height; y++)
        {
            (top, above, current) = (above, current, top);

            // Only the row's own pixels: nothing writes the margins, which stay white.
            current.AsSpan(Margin, width).Clear();

            if (typicalPrediction)
            {
                isSameAsAbove ^= decoder.Decode(contexts, template.SameAsAbove) == 1;
                if (isSameAsAbove)
                {
                    above.AsSpan(Margin, width).CopyTo(current.AsSpan(Margin));
                    if (y > 0)
                        bitmap.Row(y - 1).CopyTo(bitmap.Row(y));
                    continue;
                }
            }

            var currentWindow = 0;
            var aboveWindow = 0;
            var topWindow = 0;
            for (var ahead = 0; ahead < aboveAhead; ahead++)
                aboveWindow = (aboveWindow << 1) | above[Margin + ahead];
            for (var ahead = 0; ahead < topAhead; ahead++)
                topWindow = (topWindow << 1) | top[Margin + ahead];

            var row = bitmap.Row(y);
            for (var x = 0; x < width; x++)
            {
                aboveWindow = ((aboveWindow << 1) | above[Margin + x + aboveAhead]) & aboveMask;
                topWindow = ((topWindow << 1) | top[Margin + x + topAhead]) & topMask;

                var pixel = 0;
                if (skip == null || skip.GetPixel(x, y) == 0)
                {
                    var context = currentWindow | (aboveWindow << aboveShift) | (topWindow << topShift);
                    for (var index = 0; index < count; index++)
                    {
                        var at = x + adaptiveX[index];
                        var value = adaptiveY[index] switch
                        {
                            0 => current[Margin + at],
                            -1 => above[Margin + at],
                            -2 => top[Margin + at],
                            var dy => bitmap.GetPixel(at, y + dy),
                        };
                        context |= value << adaptiveShift[index];
                    }

                    pixel = decoder.Decode(contexts, context);
                }

                if (pixel != 0)
                {
                    current[Margin + x] = 1;
                    row[x >> 3] |= (byte)(0x80 >> (x & 7));
                }

                currentWindow = ((currentWindow << 1) | pixel) & currentMask;
            }
        }
    }

    /// <summary>
    /// A row of <paramref name="width"/> pixels, a byte each, with a margin either side that stays
    /// white, so that no template pixel needs its position checked: pixel x is at
    /// <see cref="Margin"/> + x.
    /// </summary>
    private static byte[] NewPaddedRow(int width) => new byte[width + 2 * Margin];

    /// <summary>
    /// Decodes a bitmap coded as T.6 facsimile data (6.2.6) from <paramref name="start"/>, and
    /// answers the index of the byte after the data: after the end-of-block code if there is one,
    /// which a bitmap that is followed by another needs stepped over.
    /// </summary>
    internal static int DecodeMmr(byte[] data, int start, int end, Jbig2Bitmap bitmap, Action<string> note)
    {
        if (bitmap.Width == 0 || bitmap.Height == 0)
            return start;

        var parameters = new CcittFaxParameters { K = -1, Columns = bitmap.Width, BlackIs1 = true };
        var result = CcittFaxDecoder.Decode(data[start..end], parameters, bitmap.Height);
        result.Data.CopyTo(bitmap.Data, 0);
        if (result.Problem != null)
            note("An MMR coded bitmap in JBIG2 data " + result.Problem);

        // The end-of-block code is two end-of-line codes, 24 bits, and the data ends on a byte.
        var position = start * 8L + result.BitsRead;
        if (end * 8L - position >= 24 && Bits24(data, position) == 0x001001)
            position += 24;
        return (int)Math.Min((position + 7) / 8, end);
    }

    private static int Bits24(byte[] data, long position)
    {
        var index = (int)(position >> 3);
        var bits = (long)data[index] << 24 | (long)data[index + 1] << 16 | (long)data[index + 2] << 8
                   | (index + 3 < data.Length ? data[index + 3] : 0L);
        return (int)((bits >> (8 - (int)(position & 7))) & 0xFFFFFF);
    }

    /// <summary>Reads a bitmap stored uncoded, each row padded to a byte: 6.5.9.</summary>
    internal static void ReadUncompressed(Jbig2BitReader reader, Jbig2Bitmap bitmap)
    {
        var length = (long)bitmap.Stride * bitmap.Height;
        var start = reader.Position;
        reader.Skip(length);
        Array.Copy(reader.Data, start, bitmap.Data, 0, length);
        for (var y = 0; y < bitmap.Height && (bitmap.Width & 7) != 0; y++)
            bitmap.Row(y)[^1] &= (byte)(0xFF << (8 - (bitmap.Width & 7)));
    }
}
