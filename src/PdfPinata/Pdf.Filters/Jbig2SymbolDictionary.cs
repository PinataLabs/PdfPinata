using System;
using System.Collections.Generic;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// A symbol dictionary, ITU-T T.88 6.5 and 7.4.2: the bitmaps a text region draws, coded by height
/// class, each a generic region of its own, a correction of symbols already there, or part of one
/// bitmap shared by its height class.
/// </summary>
internal sealed class Jbig2SymbolDictionary
{
    private Jbig2SymbolDictionary()
    {
    }

    /// <summary>The symbols a segment referring to this one is given.</summary>
    internal Jbig2Bitmap[] Exported { get; private set; }

    /// <summary>
    /// What the arithmetic coder had learnt by the end of a dictionary, and the templates it
    /// learnt it for, which a later dictionary may go on from: 7.4.2.1.1.
    /// </summary>
    private sealed record KeptContexts(int Template, int RefinementTemplate, byte[] Generic, byte[] Refinement);

    private KeptContexts _kept;

    /// <summary>
    /// Decodes the dictionary a segment's data holds. <paramref name="input"/> is the symbols of
    /// the dictionaries the segment refers to, in order, <paramref name="last"/> the last of those
    /// dictionaries, whose contexts it may go on from, and <paramref name="tables"/> the code
    /// tables it refers to, in order.
    /// </summary>
    internal static Jbig2SymbolDictionary Decode(byte[] data, int start, int end, Jbig2Bitmap[] input,
        Jbig2SymbolDictionary last, IReadOnlyList<Jbig2HuffmanTable> tables, Jbig2Budget budget)
    {
        var header = new Jbig2BitReader(data, start, end);
        var flags = (int)header.ReadBits(16);
        var isHuffman = (flags & 1) != 0;
        var isAggregate = (flags & 2) != 0;
        var usesContexts = (flags & 0x100) != 0;
        var retainsContexts = (flags & 0x200) != 0;
        var template = (flags >> 10) & 3;
        var refinementTemplate = (flags >> 12) & 1;

        var adaptive = new int[8];
        if (!isHuffman)
        {
            for (var index = 0; index < Jbig2GenericRegion.AdaptivePixelCount(template) * 2; index++)
                adaptive[index] = (sbyte)header.ReadBits(8);
        }

        var refinementAdaptive = new sbyte[4];
        if (isAggregate && refinementTemplate == 0)
        {
            for (var index = 0; index < 4; index++)
                refinementAdaptive[index] = (sbyte)header.ReadBits(8);
        }

        long exportedCount = header.ReadBits(32);
        long newCount = header.ReadBits(32);
        var total = input.Length + newCount;
        if (total > Jbig2Budget.MaximumSymbols || exportedCount > total)
            throw new InvalidDataException($"A JBIG2 symbol dictionary of {total} symbols exporting {exportedCount} is past the {Jbig2Budget.MaximumSymbols} decoded.");
        budget.Charge(total * Jbig2Budget.SymbolCost);

        var nextTable = 0;
        Jbig2HuffmanTable deltaHeightTable = null, deltaWidthTable = null, sizeTable = null, aggregateTable = null;
        if (isHuffman)
        {
            deltaHeightTable = Select((flags >> 2) & 3, 4, 5);
            deltaWidthTable = Select((flags >> 4) & 3, 2, 3);
            sizeTable = (flags & 0x40) != 0 ? Select(3, 0, 0) : Jbig2HuffmanTable.Standard(1);
            aggregateTable = (flags & 0x80) != 0 ? Select(3, 0, 0) : Jbig2HuffmanTable.Standard(1);
        }

        var dictionary = new Jbig2SymbolDictionary();
        var genericContexts = budget.NewContexts(Jbig2GenericRegion.ContextCount(template));
        var refinementContexts = budget.NewContexts(Jbig2RefinementRegion.ContextCount(refinementTemplate));
        if (usesContexts)
        {
            if (last?._kept is not { } kept || kept.Template != template || kept.RefinementTemplate != refinementTemplate)
                throw new InvalidDataException("A JBIG2 symbol dictionary goes on from the contexts of one that kept none it can use.");
            kept.Generic.CopyTo(genericContexts, 0);
            kept.Refinement.CopyTo(refinementContexts, 0);
        }

        var codeLength = 0;
        while ((1L << codeLength) < total)
            codeLength++;
        if (isHuffman)
            codeLength = Math.Max(codeLength, 1);

        var reader = isHuffman ? new Jbig2BitReader(data, header.Position, end) : null;
        var arithmetic = isHuffman ? null : new Jbig2ArithmeticDecoder(data, header.Position, end);
        var deltaHeightContexts = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        var deltaWidthContexts = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        var exportContexts = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        var aggregateContexts = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        var textContexts = isAggregate ? new Jbig2TextContexts(isHuffman ? 0 : codeLength, refinementContexts, budget) : null;
        var symbolCodes = isHuffman && isAggregate ? Jbig2HuffmanTable.FixedLength(codeLength, 1 << codeLength) : null;

        var symbols = new Jbig2Bitmap[total];
        input.CopyTo(symbols, 0);
        var decoded = 0;
        var classHeight = 0L;
        var widths = isHuffman && !isAggregate ? new int[newCount] : null;

        // An empty height class is allowed, but no encoder writes one after another without end,
        // and the arithmetic coder would: it never runs out of data.
        for (var classes = 0L; decoded < newCount; classes++)
        {
            if (classes > 2 * newCount + 64)
                throw new InvalidDataException("A JBIG2 symbol dictionary has more height classes than symbols to put in them.");

            classHeight += isHuffman ? deltaHeightTable.DecodeValue(reader) : arithmetic.DecodeValue(deltaHeightContexts);
            if (classHeight < 0 || classHeight > Jbig2Budget.MaximumPixels)
                throw new InvalidDataException($"A JBIG2 symbol is {classHeight} pixels high.");

            var width = 0L;
            var totalWidth = 0L;
            var firstOfClass = decoded;
            while ((isHuffman ? deltaWidthTable.Decode(reader) : arithmetic.DecodeInteger(deltaWidthContexts)) is { } deltaWidth)
            {
                if (decoded >= newCount)
                    throw new InvalidDataException("A JBIG2 symbol dictionary holds more symbols than it says it does.");

                width += deltaWidth;
                totalWidth += width;
                if (width < 0 || width > Jbig2Budget.MaximumPixels)
                    throw new InvalidDataException($"A JBIG2 symbol is {width} pixels wide.");

                if (widths != null)
                {
                    widths[decoded] = (int)width;
                }
                else if (!isAggregate)
                {
                    var symbol = budget.NewBitmap(width, classHeight);
                    Jbig2GenericRegion.Decode(arithmetic, genericContexts, symbol, template, false, adaptive);
                    symbols[input.Length + decoded] = symbol;
                }
                else
                {
                    symbols[input.Length + decoded] = Aggregate(width, classHeight);
                }

                decoded++;
            }

            if (widths == null)
                continue;

            // 6.5.9: the symbols of the class side by side in one bitmap, stored uncoded or as MMR.
            var size = sizeTable.DecodeValue(reader);
            reader.AlignToByte();
            var collective = budget.NewBitmap(totalWidth, classHeight);
            if (size == 0)
            {
                Jbig2GenericRegion.ReadUncompressed(reader, collective);
            }
            else
            {
                var from = reader.Position;
                reader.Skip(size);
                Jbig2GenericRegion.DecodeMmr(data, from, from + size, collective, budget.Note);
            }

            var x = 0;
            for (var index = firstOfClass; index < decoded; index++)
            {
                budget.Charge(Jbig2Budget.SymbolCost + (long)widths[index] * classHeight);
                symbols[input.Length + index] = collective.Extract(x, 0, widths[index], (int)classHeight);
                x += widths[index];
            }
        }

        // 6.5.10: runs of symbols, by turns not exported and exported.
        var exported = new List<Jbig2Bitmap>((int)exportedCount);
        var isExported = false;
        var emptyRuns = 0;
        for (var index = 0L; index < total; isExported = !isExported)
        {
            long run = isHuffman ? Jbig2HuffmanTable.Standard(1).DecodeValue(reader) : arithmetic.DecodeValue(exportContexts);
            emptyRuns = run == 0 ? emptyRuns + 1 : 0;
            if (run < 0 || run > total - index || emptyRuns > 2)
                throw new InvalidDataException("A JBIG2 symbol dictionary's list of the symbols it exports does not match the symbols it has.");

            for (var runEnd = index + run; index < runEnd; index++)
            {
                if (isExported)
                    exported.Add(symbols[index]);
            }
        }

        if (exported.Count != exportedCount)
            budget.Note($"A JBIG2 symbol dictionary says it exports {exportedCount} symbols and exports {exported.Count}.");

        dictionary.Exported = [.. exported];
        if (retainsContexts)
            dictionary._kept = new KeptContexts(template, refinementTemplate, genericContexts, refinementContexts);

        return dictionary;

        Jbig2HuffmanTable Select(int selection, int first, int second) => selection switch
        {
            0 => Jbig2HuffmanTable.Standard(first),
            1 => Jbig2HuffmanTable.Standard(second),
            3 when nextTable < tables.Count => tables[nextTable++],
            _ => throw new InvalidDataException("A JBIG2 symbol dictionary uses a code table that it does not refer to."),
        };

        // 6.5.8.2: a symbol made of symbols already in the dictionary, corrected.
        Jbig2Bitmap Aggregate(long width, long height)
        {
            var instances = isHuffman ? aggregateTable.DecodeValue(reader) : arithmetic.DecodeValue(aggregateContexts);
            var known = input.Length + decoded;
            var symbol = budget.NewBitmap(width, height);
            if (instances != 1)
            {
                new Jbig2TextRegion
                {
                    Symbols = symbols,
                    SymbolCodeLength = codeLength,
                    Instances = instances,
                    Refine = true,
                    Corner = Jbig2Corner.TopLeft,
                    Combination = Jbig2Combination.Or,
                    RefinementTemplate = refinementTemplate,
                    RefinementAdaptive = refinementAdaptive,
                    Arithmetic = arithmetic,
                    Contexts = textContexts,
                    Reader = reader,
                    Tables = isHuffman
                        ? new Jbig2TextTables
                        {
                            FirstS = Jbig2HuffmanTable.Standard(6),
                            DeltaS = Jbig2HuffmanTable.Standard(8),
                            DeltaT = Jbig2HuffmanTable.Standard(11),
                            RefinementWidth = Jbig2HuffmanTable.Standard(15),
                            RefinementHeight = Jbig2HuffmanTable.Standard(15),
                            RefinementX = Jbig2HuffmanTable.Standard(15),
                            RefinementY = Jbig2HuffmanTable.Standard(15),
                            RefinementSize = Jbig2HuffmanTable.Standard(1),
                            SymbolCodes = symbolCodes,
                        }
                        : null,
                }.Decode(symbol, budget);
                return symbol;
            }

            int id, deltaX, deltaY;
            var size = 0;
            var decoder = arithmetic;
            if (isHuffman)
            {
                id = (int)reader.ReadBits(codeLength);
                deltaX = Jbig2HuffmanTable.Standard(15).DecodeValue(reader);
                deltaY = Jbig2HuffmanTable.Standard(15).DecodeValue(reader);
                size = Jbig2HuffmanTable.Standard(1).DecodeValue(reader);
                reader.AlignToByte();
                decoder = new Jbig2ArithmeticDecoder(data, reader.Position, end);
            }
            else
            {
                id = arithmetic.DecodeId(textContexts.SymbolId, codeLength);
                deltaX = arithmetic.DecodeValue(textContexts.RefinementX);
                deltaY = arithmetic.DecodeValue(textContexts.RefinementY);
            }

            if ((uint)id >= (uint)known)
                throw new InvalidDataException($"A JBIG2 symbol is a correction of symbol {id} of {known}.");

            Jbig2RefinementRegion.Decode(decoder, refinementContexts, symbol, refinementTemplate, symbols[id], deltaX, deltaY, false,
                refinementAdaptive);
            if (isHuffman)
                reader.Skip(size);
            return symbol;
        }
    }
}
