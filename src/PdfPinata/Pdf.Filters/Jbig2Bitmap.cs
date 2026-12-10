using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>How a region is combined with what is under it, ITU-T T.88 7.4.1.5.</summary>
internal enum Jbig2Combination
{
    Or = 0,
    And = 1,
    Xor = 2,
    Xnor = 3,
    Replace = 4,
}

/// <summary>
/// A bilevel bitmap as JBIG2 has it: 1 is black, rows of 1 bit a pixel, each padded to a whole
/// byte with zeros. A pixel outside it reads as 0, which is what every template in T.88 asks for.
/// </summary>
internal sealed class Jbig2Bitmap
{
    internal Jbig2Bitmap(int width, int height)
    {
        Width = width;
        Height = height;
        Stride = (width + 7) / 8;
        Data = new byte[(long)Stride * height];
    }

    internal int Width { get; }

    internal int Height { get; private set; }

    internal int Stride { get; }

    internal byte[] Data { get; private set; }

    internal long Pixels => (long)Width * Height;

    internal int GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return 0;
        return (Data[y * Stride + (x >> 3)] >> (7 - (x & 7))) & 1;
    }

    internal void SetPixel(int x, int y)
    {
        if ((uint)x < (uint)Width && (uint)y < (uint)Height)
            Data[y * Stride + (x >> 3)] |= (byte)(0x80 >> (x & 7));
    }

    internal Span<byte> Row(int y) => Data.AsSpan(y * Stride, Stride);

    internal void Fill(bool black)
    {
        if (!black)
        {
            Data.AsSpan().Clear();
            return;
        }

        Data.AsSpan().Fill(0xFF);
        ClearPadding(0);
    }

    /// <summary>
    /// Makes the bitmap <paramref name="height"/> rows high, the new ones filled with
    /// <paramref name="black"/> or white. The rows are given room to grow again, because a page of
    /// unknown height grows a stripe at a time.
    /// </summary>
    internal void Grow(int height, bool black)
    {
        var from = Stride * Height;
        var length = Stride * height;
        if (length > Data.Length)
        {
            var data = new byte[Math.Max(length, Math.Min(2L * Data.Length, Jbig2Budget.MaximumPixels / 8 + Stride))];
            Data.AsSpan(0, from).CopyTo(data);
            Data = data;
        }

        var added = Data.AsSpan(from, length - from);
        added.Fill(black ? (byte)0xFF : (byte)0);
        var first = Height;
        Height = height;
        if (black)
            ClearPadding(first);
    }

    /// <summary>The part of this bitmap <paramref name="width"/> by <paramref name="height"/> from (<paramref name="x"/>, <paramref name="y"/>), white where that is outside it.</summary>
    internal Jbig2Bitmap Extract(long x, long y, int width, int height)
    {
        var part = new Jbig2Bitmap(width, height);
        part.Combine(this, -x, -y, Jbig2Combination.Replace);
        return part;
    }

    /// <summary>
    /// Combines <paramref name="source"/> into this bitmap with its top left at
    /// (<paramref name="x"/>, <paramref name="y"/>). What falls outside this bitmap is dropped,
    /// and only the pixels the source covers change.
    /// </summary>
    internal void Combine(Jbig2Bitmap source, long x, long y, Jbig2Combination operation)
    {
        var left = Math.Max(x, 0);
        var right = Math.Min(x + source.Width, Width);
        var top = Math.Max(y, 0);
        var bottom = Math.Min(y + source.Height, Height);
        if (left >= right || top >= bottom)
            return;

        var firstByte = (int)(left >> 3);
        var lastByte = (int)((right - 1) >> 3);
        var firstMask = 0xFF >> (int)(left & 7);
        var lastMask = 0xFF << (int)(7 - ((right - 1) & 7)) & 0xFF;

        for (var row = top; row < bottom; row++)
        {
            var target = Data.AsSpan((int)row * Stride, Stride);
            var from = source.Data.AsSpan((int)(row - y) * source.Stride, source.Stride);
            for (var index = firstByte; index <= lastByte; index++)
            {
                var mask = 0xFF;
                if (index == firstByte)
                    mask &= firstMask;
                if (index == lastByte)
                    mask &= lastMask;

                var bits = Read8(from, index * 8L - x);
                var under = target[index];
                var combined = operation switch
                {
                    Jbig2Combination.Or => under | bits,
                    Jbig2Combination.And => under & bits,
                    Jbig2Combination.Xor => under ^ bits,
                    Jbig2Combination.Xnor => ~(under ^ bits),
                    Jbig2Combination.Replace => bits,
                    _ => throw new InvalidDataException("JBIG2 data names a combination operator that T.88 does not define."),
                };
                target[index] = (byte)((under & ~mask) | (combined & mask));
            }
        }
    }

    /// <summary>The 8 pixels of a row from <paramref name="bit"/>, which may be before its start or past its end.</summary>
    private static int Read8(ReadOnlySpan<byte> row, long bit)
    {
        var index = bit >> 3;
        var shift = (int)(bit & 7);
        var high = index >= 0 && index < row.Length ? row[(int)index] : 0;
        if (shift == 0)
            return high;
        var low = index + 1 >= 0 && index + 1 < row.Length ? row[(int)(index + 1)] : 0;
        return ((high << shift) | (low >> (8 - shift))) & 0xFF;
    }

    private void ClearPadding(int fromRow)
    {
        if ((Width & 7) == 0 || Stride == 0)
            return;
        var mask = (byte)(0xFF << (8 - (Width & 7)));
        for (var y = fromRow; y < Height; y++)
            Data[y * Stride + Stride - 1] &= mask;
    }
}
