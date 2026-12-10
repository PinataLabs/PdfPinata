using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Pattern dictionaries and halftone regions, ITU-T T.88 6.6 and 6.7: a grid of grey values, each
/// drawn as the pattern of that number.
/// </summary>
internal static class Jbig2Halftone
{
    /// <summary>Decodes the patterns a pattern dictionary segment holds: 7.4.4.</summary>
    internal static Jbig2Bitmap[] DecodePatterns(byte[] data, int start, int end, Jbig2Budget budget)
    {
        if (end - start < 7)
            throw new InvalidDataException("A JBIG2 pattern dictionary segment is too short.");

        var flags = data[start];
        var isMmr = (flags & 1) != 0;
        var template = (flags >> 1) & 3;
        int width = data[start + 1];
        int height = data[start + 2];
        var count = Jbig2Decoder.ReadUInt32(data, start + 3) + 1L;
        if (width == 0 || height == 0 || count > Jbig2Budget.MaximumSymbols)
            throw new InvalidDataException($"A JBIG2 pattern dictionary has {count} patterns of {width} by {height}.");

        // 6.7.5: the patterns side by side in one bitmap.
        var collective = budget.NewBitmap(count * width, height);
        if (isMmr)
        {
            Jbig2GenericRegion.DecodeMmr(data, start + 7, end, collective, budget.Note);
        }
        else
        {
            ReadOnlySpan<int> adaptive = [-width, 0, -3, -1, 2, -2, -2, -2];
            Jbig2GenericRegion.Decode(new Jbig2ArithmeticDecoder(data, start + 7, end),
                budget.NewContexts(Jbig2GenericRegion.ContextCount(template)), collective, template, false, adaptive);
        }

        budget.Charge(count * (Jbig2Budget.SymbolCost + width * height));
        var patterns = new Jbig2Bitmap[count];
        for (var index = 0; index < patterns.Length; index++)
            patterns[index] = collective.Extract(index * width, 0, width, height);
        return patterns;
    }

    /// <summary>
    /// Decodes the halftone region a segment's data holds, after its region information, into
    /// <paramref name="region"/>: 7.4.5 and 6.6.
    /// </summary>
    internal static void DecodeRegion(byte[] data, int start, int end, Jbig2Bitmap region, Jbig2Bitmap[] patterns, Jbig2Budget budget)
    {
        if (end - start < 21)
            throw new InvalidDataException("A JBIG2 halftone region segment is too short.");
        if (patterns.Length == 0)
            throw new InvalidDataException("A JBIG2 halftone region refers to no patterns.");

        var flags = data[start];
        var isMmr = (flags & 1) != 0;
        var template = (flags >> 1) & 3;
        var enableSkip = (flags & 8) != 0;
        var combination = (Jbig2Combination)((flags >> 4) & 7);
        long gridWidth = Jbig2Decoder.ReadUInt32(data, start + 1);
        long gridHeight = Jbig2Decoder.ReadUInt32(data, start + 5);
        long gridX = (int)Jbig2Decoder.ReadUInt32(data, start + 9);
        long gridY = (int)Jbig2Decoder.ReadUInt32(data, start + 13);
        long stepX = data[start + 17] << 8 | data[start + 18];
        long stepY = data[start + 19] << 8 | data[start + 20];
        start += 21;

        region.Fill((flags & 0x80) != 0);

        if (gridWidth > Jbig2Budget.MaximumPixels || gridHeight > Jbig2Budget.MaximumPixels
            || gridWidth * gridHeight > Jbig2Budget.MaximumPixels)
            throw new InvalidDataException($"A JBIG2 halftone region's grid is {gridWidth} by {gridHeight}.");

        var patternWidth = patterns[0].Width;
        var patternHeight = patterns[0].Height;
        budget.Charge(gridHeight * Jbig2Budget.RowCost + gridWidth * gridHeight * (Jbig2Budget.PlacementCost + (long)patternWidth * patternHeight));

        Jbig2Bitmap skip = null;
        if (enableSkip)
        {
            // 6.6.5.1: a cell whose pattern would fall wholly outside the region is not coded.
            skip = budget.NewBitmap(gridWidth, gridHeight);
            for (var m = 0; m < gridHeight; m++)
            {
                for (var n = 0; n < gridWidth; n++)
                {
                    var (x, y) = Cell(m, n);
                    if (x + patternWidth <= 0 || x >= region.Width || y + patternHeight <= 0 || y >= region.Height)
                        skip.SetPixel(n, m);
                }
            }
        }

        // Annex C: the grey values a bit plane at a time, the most significant first, Gray coded.
        var planeCount = 0;
        while ((1L << planeCount) < patterns.Length)
            planeCount++;
        var planes = new Jbig2Bitmap[planeCount];
        var decoder = isMmr ? null : new Jbig2ArithmeticDecoder(data, start, end);
        var contexts = isMmr ? null : budget.NewContexts(Jbig2GenericRegion.ContextCount(template));
        ReadOnlySpan<int> adaptive = [template <= 1 ? 3 : 2, -1, -3, -1, 2, -2, -2, -2];
        for (var plane = planeCount - 1; plane >= 0; plane--)
        {
            planes[plane] = budget.NewBitmap(gridWidth, gridHeight);
            if (isMmr)
                start = Jbig2GenericRegion.DecodeMmr(data, start, end, planes[plane], budget.Note);
            else
                Jbig2GenericRegion.Decode(decoder, contexts, planes[plane], template, false, adaptive, skip);

            if (plane < planeCount - 1)
                planes[plane].Combine(planes[plane + 1], 0, 0, Jbig2Combination.Xor);
        }

        var isDamaged = false;
        for (var m = 0; m < gridHeight; m++)
        {
            for (var n = 0; n < gridWidth; n++)
            {
                var value = 0;
                for (var plane = 0; plane < planeCount; plane++)
                    value |= planes[plane].GetPixel(n, m) << plane;
                if (value >= patterns.Length)
                {
                    isDamaged = true;
                    value = patterns.Length - 1;
                }

                var (x, y) = Cell(m, n);
                region.Combine(patterns[value], x, y, combination);
            }
        }

        if (isDamaged)
            budget.Note($"A JBIG2 halftone region uses a pattern past the {patterns.Length} it has, and is drawn with the last where it does.");

        // 6.6.5.2: where cell (m, n) of the grid is, in 256ths of a pixel.
        (long X, long Y) Cell(long m, long n) =>
            ((gridX + m * stepY + n * stepX) >> 8, (gridY + m * stepX - n * stepY) >> 8);
    }
}
