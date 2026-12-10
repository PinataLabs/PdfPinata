using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>Reads bits, most significant first, from a stretch of bytes. Reading past its end is damage.</summary>
internal sealed class Jbig2BitReader
{
    private readonly byte[] _data;
    private readonly int _end;
    private long _bit;

    internal Jbig2BitReader(byte[] data, int start, int end)
    {
        _data = data;
        _end = end;
        _bit = (long)start * 8;
    }

    /// <summary>The index of the byte the next bit is in.</summary>
    internal int Position => (int)(_bit >> 3);

    internal int End => _end;

    internal byte[] Data => _data;

    internal int ReadBit()
    {
        var index = (int)(_bit >> 3);
        if (index >= _end)
            throw new InvalidDataException("JBIG2 data ends inside a segment.");
        var bit = (_data[index] >> (7 - (int)(_bit & 7))) & 1;
        _bit++;
        return bit;
    }

    internal uint ReadBits(int count)
    {
        var value = 0u;
        for (var index = 0; index < count; index++)
            value = (value << 1) | (uint)ReadBit();
        return value;
    }

    internal void AlignToByte() => _bit = (_bit + 7) & ~7L;

    /// <summary>Steps over <paramref name="count"/> whole bytes from a byte boundary.</summary>
    internal void Skip(long count)
    {
        if (count < 0 || Position + count > _end)
            throw new InvalidDataException("JBIG2 data ends inside a segment.");
        _bit += count * 8;
    }
}
