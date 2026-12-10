using System;
using System.Collections.Generic;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// A Huffman table of ITU-T T.88 Annex B: lines of a prefix code and a range of values, of which
/// the code selects the line and the bits after it the value within the range.
/// </summary>
internal sealed class Jbig2HuffmanTable
{
    private const int MaximumPrefixLength = 32;

    private enum LineKind
    {
        Range,
        Lower,
        OutOfBand,
    }

    private readonly record struct Line(int PrefixLength, int RangeLength, long RangeLow, LineKind Kind);

    /// <summary>
    /// What a line of a table read from the data is charged: the bits of its 24 bytes, held twice
    /// while the table is built. A table of a range of 2 to the 32nd values may have a line for each.
    /// </summary>
    private const long LineCost = 2 * 24 * 8;

    private readonly Line[] _sorted;
    private readonly long[] _firstCode = new long[MaximumPrefixLength + 2];
    private readonly int[] _count = new int[MaximumPrefixLength + 2];
    private readonly int[] _offset = new int[MaximumPrefixLength + 2];

    private Jbig2HuffmanTable(List<Line> lines)
    {
        // B.3: codes are assigned in order of length and, within a length, in the table's order.
        foreach (var line in lines)
            _count[line.PrefixLength]++;
        _count[0] = 0;

        var sorted = new List<Line>(lines.Count);
        for (var length = 1; length <= MaximumPrefixLength; length++)
        {
            _firstCode[length] = (_firstCode[length - 1] + _count[length - 1]) << 1;
            _offset[length] = sorted.Count;
            foreach (var line in lines)
            {
                if (line.PrefixLength == length)
                    sorted.Add(line);
            }
        }

        _sorted = [.. sorted];
    }

    /// <summary>Decodes a value by B.4, or null for the out-of-band value.</summary>
    internal int? Decode(Jbig2BitReader reader)
    {
        var code = 0L;
        for (var length = 1; length <= MaximumPrefixLength; length++)
        {
            code = (code << 1) | (uint)reader.ReadBit();
            var index = code - _firstCode[length];
            if (index < 0 || index >= _count[length])
                continue;

            var line = _sorted[_offset[length] + (int)index];
            if (line.Kind == LineKind.OutOfBand)
                return null;

            long offset = reader.ReadBits(line.RangeLength);
            var value = line.Kind == LineKind.Lower ? line.RangeLow - offset : line.RangeLow + offset;
            return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
        }

        throw new InvalidDataException("JBIG2 data holds a Huffman code that its table does not.");
    }

    /// <summary>Decodes a value that must be there: the out-of-band value where none is allowed is damage.</summary>
    internal int DecodeValue(Jbig2BitReader reader) =>
        Decode(reader) ?? throw new InvalidDataException("JBIG2 data codes an out-of-band value where a number is needed.");

    /// <summary>The table whose codes have the lengths given, each standing for its index: 7.4.3.1.7 and B.3.</summary>
    internal static Jbig2HuffmanTable FromLengths(ReadOnlySpan<int> lengths)
    {
        var lines = new List<Line>(lengths.Length);
        for (var index = 0; index < lengths.Length; index++)
            lines.Add(new Line(lengths[index], 0, index, LineKind.Range));
        return new Jbig2HuffmanTable(lines);
    }

    /// <summary>A table whose every code is <paramref name="length"/> bits and stands for its own value: 6.5.8.2.3.</summary>
    internal static Jbig2HuffmanTable FixedLength(int length, int count)
    {
        var lengths = new int[count];
        lengths.AsSpan().Fill(length);
        return FromLengths(lengths);
    }

    /// <summary>The table a code table segment holds, B.2.</summary>
    internal static Jbig2HuffmanTable Read(byte[] data, int start, int end, Jbig2Budget budget)
    {
        if (end - start < 9)
            throw new InvalidDataException("A JBIG2 code table segment is too short to hold a table.");

        var flags = data[start];
        var hasOutOfBand = (flags & 1) != 0;
        var prefixSize = ((flags >> 1) & 7) + 1;
        var rangeSize = ((flags >> 4) & 7) + 1;
        var low = ReadInt32(data, start + 1);
        var high = ReadInt32(data, start + 5);
        if (low > high)
            throw new InvalidDataException("A JBIG2 code table's lowest value is above its highest.");

        var reader = new Jbig2BitReader(data, start + 9, end);
        var lines = new List<Line>();
        long current = low;
        while (current < high)
        {
            var prefixLength = (int)reader.ReadBits(prefixSize);
            var rangeLength = (int)reader.ReadBits(rangeSize);
            if (rangeLength > 32)
                throw new InvalidDataException("A JBIG2 code table has a range of more than 32 bits.");
            budget.Charge(LineCost);
            lines.Add(new Line(prefixLength, rangeLength, current, LineKind.Range));
            current += 1L << rangeLength;
        }

        lines.Add(new Line((int)reader.ReadBits(prefixSize), 32, low - 1L, LineKind.Lower));
        lines.Add(new Line((int)reader.ReadBits(prefixSize), 32, high, LineKind.Range));
        if (hasOutOfBand)
            lines.Add(new Line((int)reader.ReadBits(prefixSize), 0, 0, LineKind.OutOfBand));

        foreach (var line in lines)
        {
            if (line.PrefixLength > MaximumPrefixLength)
                throw new InvalidDataException("A JBIG2 code table has a code of more than 32 bits.");
        }

        return new Jbig2HuffmanTable(lines);
    }

    private static int ReadInt32(byte[] data, int at) =>
        data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3];

    private static readonly Jbig2HuffmanTable[] StandardTables = BuildStandardTables();

    /// <summary>Standard table B.<paramref name="number"/>, 1 to 15.</summary>
    internal static Jbig2HuffmanTable Standard(int number) => StandardTables[number - 1];

    private static Jbig2HuffmanTable[] BuildStandardTables()
    {
        return
        [
            Table([(0, 1, 4), (16, 2, 8), (272, 3, 16)], null, (65808, 3), 0),
            Table([(0, 1, 0), (1, 2, 0), (2, 3, 0), (3, 4, 3), (11, 5, 6)], null, (75, 6), 6),
            Table([(-256, 8, 8), (0, 1, 0), (1, 2, 0), (2, 3, 0), (3, 4, 3), (11, 5, 6)], (-257, 8), (75, 7), 6),
            Table([(1, 1, 0), (2, 2, 0), (3, 3, 0), (4, 4, 3), (12, 5, 6)], null, (76, 5), 0),
            Table([(-255, 7, 8), (1, 1, 0), (2, 2, 0), (3, 3, 0), (4, 4, 3), (12, 5, 6)], (-256, 7), (76, 6), 0),
            Table(
                [
                    (-2048, 5, 10), (-1024, 4, 9), (-512, 4, 8), (-256, 4, 7), (-128, 5, 6), (-64, 5, 5), (-32, 4, 5),
                    (0, 2, 7), (128, 3, 7), (256, 3, 8), (512, 4, 9), (1024, 4, 10),
                ], (-2049, 6), (2048, 6), 0),
            Table(
                [
                    (-1024, 4, 9), (-512, 3, 8), (-256, 4, 7), (-128, 5, 6), (-64, 5, 5), (-32, 4, 5), (0, 4, 5),
                    (32, 5, 5), (64, 5, 6), (128, 4, 7), (256, 3, 8), (512, 3, 9), (1024, 3, 10),
                ], (-1025, 5), (2048, 5), 0),
            Table(
                [
                    (-15, 8, 3), (-7, 9, 1), (-5, 8, 1), (-3, 9, 0), (-2, 7, 0), (-1, 4, 0), (0, 2, 1), (2, 5, 0),
                    (3, 6, 0), (4, 3, 4), (20, 6, 1), (22, 4, 4), (38, 4, 5), (70, 5, 6), (134, 5, 7), (262, 6, 7),
                    (390, 7, 8), (646, 6, 10),
                ], (-16, 9), (1670, 9), 2),
            Table(
                [
                    (-31, 8, 4), (-15, 9, 2), (-11, 8, 2), (-7, 9, 1), (-5, 7, 1), (-3, 4, 1), (-1, 3, 1), (1, 3, 1),
                    (3, 5, 1), (5, 6, 1), (7, 3, 5), (39, 6, 2), (43, 4, 5), (75, 4, 6), (139, 5, 7), (267, 5, 8),
                    (523, 6, 8), (779, 7, 9), (1291, 6, 11),
                ], (-32, 9), (3339, 9), 2),
            Table(
                [
                    (-21, 7, 4), (-5, 8, 0), (-4, 7, 0), (-3, 5, 0), (-2, 2, 2), (2, 5, 0), (3, 6, 0), (4, 7, 0),
                    (5, 8, 0), (6, 2, 6), (70, 5, 5), (102, 6, 5), (134, 6, 6), (198, 6, 7), (326, 6, 8), (582, 6, 9),
                    (1094, 6, 10), (2118, 7, 11),
                ], (-22, 8), (4166, 8), 2),
            Table(
                [
                    (1, 1, 0), (2, 2, 1), (4, 4, 0), (5, 4, 1), (7, 5, 1), (9, 5, 2), (13, 6, 2), (17, 7, 2),
                    (21, 7, 3), (29, 7, 4), (45, 7, 5), (77, 7, 6),
                ], null, (141, 7), 0),
            Table(
                [
                    (1, 1, 0), (2, 2, 0), (3, 3, 1), (5, 5, 0), (6, 5, 1), (8, 6, 1), (10, 7, 0), (11, 7, 1),
                    (13, 7, 2), (17, 7, 3), (25, 7, 4), (41, 8, 5),
                ], null, (73, 8), 0),
            Table(
                [
                    (1, 1, 0), (2, 3, 0), (3, 4, 0), (4, 5, 0), (5, 4, 1), (7, 3, 3), (15, 6, 1), (17, 6, 2),
                    (21, 6, 3), (29, 6, 4), (45, 6, 5), (77, 7, 6),
                ], null, (141, 7), 0),
            Table([(-2, 3, 0), (-1, 3, 0), (0, 1, 0), (1, 3, 0), (2, 3, 0)], null, null, 0),
            Table(
                [
                    (-24, 7, 4), (-8, 6, 2), (-4, 5, 1), (-2, 4, 0), (-1, 3, 0), (0, 1, 0), (1, 3, 0), (2, 4, 0),
                    (3, 5, 1), (5, 6, 2), (9, 7, 4),
                ], (-25, 7), (25, 7), 0),
        ];
    }

    private static Jbig2HuffmanTable Table((int Low, int Prefix, int Range)[] ranges, (int Low, int Prefix)? lower,
        (int Low, int Prefix)? upper, int outOfBandPrefix)
    {
        var lines = new List<Line>();
        foreach (var (low, prefix, range) in ranges)
            lines.Add(new Line(prefix, range, low, LineKind.Range));
        if (lower is var (lowerLow, lowerPrefix))
            lines.Add(new Line(lowerPrefix, 32, lowerLow, LineKind.Lower));
        if (upper is var (upperLow, upperPrefix))
            lines.Add(new Line(upperPrefix, 32, upperLow, LineKind.Range));
        if (outOfBandPrefix != 0)
            lines.Add(new Line(outOfBandPrefix, 0, 0, LineKind.OutOfBand));
        return new Jbig2HuffmanTable(lines);
    }
}
