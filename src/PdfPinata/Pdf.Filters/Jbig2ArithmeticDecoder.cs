using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// The MQ arithmetic decoder of ITU-T T.88 Annex E, and the integer decoding procedures of
/// Annex A over it. A context is one byte: the index of its probability estimate in the upper
/// seven bits and its more probable symbol in the lowest.
/// </summary>
/// <remarks>
/// The decoder never runs out of data: past the end it reads the 1 bits a marker stands for, as
/// E.3.4 says. A loop that decodes with it is therefore bounded by a count, never by the data.
/// </remarks>
internal sealed class Jbig2ArithmeticDecoder
{
    // T.88 Table E.1, each row packed as Qe << 16 | NMPS << 9 | NLPS << 1 | SWITCH.
    private static readonly uint[] Estimates = BuildEstimates();

    private readonly byte[] _data;
    private readonly int _end;
    private int _at;
    private uint _c;
    private uint _a;
    private int _ct;

    /// <summary>A decoder over the bytes of <paramref name="data"/> from <paramref name="start"/> to <paramref name="end"/>.</summary>
    internal Jbig2ArithmeticDecoder(byte[] data, int start, int end)
    {
        _data = data;
        _at = start;
        _end = end;

        _c = (uint)ByteAt(_at) << 16;
        ByteIn();
        _c <<= 7;
        _ct -= 7;
        _a = 0x8000;
    }

    /// <summary>How many contexts an integer decoding procedure has, A.2.</summary>
    internal const int IntegerContexts = 512;

    /// <summary>Decodes one decision in the context <paramref name="contexts"/>[<paramref name="index"/>].</summary>
    internal int Decode(byte[] contexts, int index)
    {
        var context = contexts[index];
        var state = Estimates[context >> 1];
        var mps = context & 1;
        var qe = state >> 16;
        int decision;

        _a -= qe;
        if ((_c >> 16) < qe)
        {
            // The less probable sub-interval, unless the two have changed places.
            if (_a < qe)
            {
                decision = mps;
                context = (byte)(((state >> 9) & 0x7F) << 1 | (uint)mps);
            }
            else
            {
                decision = mps ^ 1;
                context = LessProbable(state, mps);
            }

            _a = qe;
        }
        else
        {
            _c -= qe << 16;
            if ((_a & 0x8000) != 0)
                return mps;

            if (_a < qe)
            {
                decision = mps ^ 1;
                context = LessProbable(state, mps);
            }
            else
            {
                decision = mps;
                context = (byte)(((state >> 9) & 0x7F) << 1 | (uint)mps);
            }
        }

        do
        {
            if (_ct == 0)
                ByteIn();
            _a <<= 1;
            _c <<= 1;
            _ct--;
        }
        while ((_a & 0x8000) == 0);

        contexts[index] = context;
        return decision;
    }

    /// <summary>The value ranges of Table A.1, as the width of each one's field and its first value.</summary>
    private static readonly (int Width, long Offset)[] IntegerRanges =
        [(2, 0), (4, 4), (6, 20), (8, 84), (12, 340), (32, 4436)];

    /// <summary>
    /// Decodes an integer by A.2, or null for the out-of-band value. <paramref name="contexts"/>
    /// holds <see cref="IntegerContexts"/> contexts.
    /// </summary>
    internal int? DecodeInteger(byte[] contexts)
    {
        var previous = 1;
        var isNegative = Bit() == 1;
        // Table A.1: each prefix bit of 1 moves to a longer field, and the sixth range has no stop bit.
        var range = 0;
        while (range < IntegerRanges.Length - 1 && Bit() == 1)
            range++;
        var (width, offset) = IntegerRanges[range];
        var value = Bits(width) + offset;

        if (!isNegative)
            return (int)Math.Min(value, int.MaxValue);
        return value == 0 ? null : (int)Math.Max(-value, int.MinValue);

        int Bit()
        {
            var bit = Decode(contexts, previous);
            previous = previous < 256 ? (previous << 1) | bit : (((previous << 1) | bit) & 511) | 256;
            return bit;
        }

        long Bits(int count)
        {
            var bits = 0L;
            for (var index = 0; index < count; index++)
                bits = (bits << 1) | (uint)Bit();
            return bits;
        }
    }

    /// <summary>
    /// Decodes an integer that must be there: the out-of-band value where none is allowed is damage.
    /// </summary>
    internal int DecodeValue(byte[] contexts) =>
        DecodeInteger(contexts) ?? throw new InvalidDataException("JBIG2 data codes an out-of-band value where a number is needed.");

    /// <summary>
    /// Decodes a symbol ID of <paramref name="length"/> bits by A.3. <paramref name="contexts"/>
    /// holds 2 to the <paramref name="length"/> contexts.
    /// </summary>
    internal int DecodeId(byte[] contexts, int length)
    {
        var previous = 1;
        for (var index = 0; index < length; index++)
            previous = (previous << 1) | Decode(contexts, previous);
        return previous - (1 << length);
    }

    private static byte LessProbable(uint state, int mps)
    {
        if ((state & 1) != 0)
            mps ^= 1;
        return (byte)(((state >> 1) & 0x7F) << 1 | (uint)mps);
    }

    private int ByteAt(int index) => index < _end ? _data[index] : 0xFF;

    private void ByteIn()
    {
        if (ByteAt(_at) == 0xFF)
        {
            if (ByteAt(_at + 1) > 0x8F)
            {
                // A marker: the data has ended, and 1 bits are read from here on.
                _c += 0xFF00;
                _ct = 8;
            }
            else
            {
                _at++;
                _c += (uint)ByteAt(_at) << 9;
                _ct = 7;
            }
        }
        else
        {
            _at++;
            _c += (uint)ByteAt(_at) << 8;
            _ct = 8;
        }
    }

    private static uint[] BuildEstimates()
    {
        ReadOnlySpan<ushort> rows =
        [
            0x5601, 1, 1, 1, 0x3401, 2, 6, 0, 0x1801, 3, 9, 0, 0x0AC1, 4, 12, 0,
            0x0521, 5, 29, 0, 0x0221, 38, 33, 0, 0x5601, 7, 6, 1, 0x5401, 8, 14, 0,
            0x4801, 9, 14, 0, 0x3801, 10, 14, 0, 0x3001, 11, 17, 0, 0x2401, 12, 18, 0,
            0x1C01, 13, 20, 0, 0x1601, 29, 21, 0, 0x5601, 15, 14, 1, 0x5401, 16, 14, 0,
            0x5101, 17, 15, 0, 0x4801, 18, 16, 0, 0x3801, 19, 17, 0, 0x3401, 20, 18, 0,
            0x3001, 21, 19, 0, 0x2801, 22, 19, 0, 0x2401, 23, 20, 0, 0x2201, 24, 21, 0,
            0x1C01, 25, 22, 0, 0x1801, 26, 23, 0, 0x1601, 27, 24, 0, 0x1401, 28, 25, 0,
            0x1201, 29, 26, 0, 0x1101, 30, 27, 0, 0x0AC1, 31, 28, 0, 0x09C1, 32, 29, 0,
            0x08A1, 33, 30, 0, 0x0521, 34, 31, 0, 0x0441, 35, 32, 0, 0x02A1, 36, 33, 0,
            0x0221, 37, 34, 0, 0x0141, 38, 35, 0, 0x0111, 39, 36, 0, 0x0085, 40, 37, 0,
            0x0049, 41, 38, 0, 0x0025, 42, 39, 0, 0x0015, 43, 40, 0, 0x0009, 44, 41, 0,
            0x0005, 45, 42, 0, 0x0001, 45, 43, 0, 0x5601, 46, 46, 0,
        ];

        var estimates = new uint[rows.Length / 4];
        for (var index = 0; index < estimates.Length; index++)
        {
            estimates[index] = (uint)rows[index * 4] << 16 | (uint)rows[index * 4 + 1] << 9
                               | (uint)rows[index * 4 + 2] << 1 | rows[index * 4 + 3];
        }

        return estimates;
    }
}
