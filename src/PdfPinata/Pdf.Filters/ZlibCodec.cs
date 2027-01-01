using System;
using System.IO;
using System.IO.Compression;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Writes and reads zlib data (RFC 1950) with the runtime's own compression. netstandard2.1 has no
/// <see cref="ZLibStream"/>, and its build compiles ZlibCodec.SharpCompress.cs in place of this file.
/// </summary>
internal sealed class ZlibCodec : IDisposable
{
    private readonly byte[] _data;
    private readonly EndNotingStream _input;
    private readonly ZLibStream _inflate;
    private long _given;

    public ZlibCodec(byte[] data)
    {
        _data = data;
        _input = new EndNotingStream(data);
        _inflate = new ZLibStream(_input, CompressionMode.Decompress);
    }

    public static byte[] Deflate(byte[] data, PdfFlateEncodeMode mode)
    {
        // Before .NET 11 ZLibStream writes nothing at all for no data, which is not a zlib stream.
        if (data.Length == 0)
            return [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01];

        var level = mode switch
        {
            PdfFlateEncodeMode.BestCompression => CompressionLevel.SmallestSize,
            PdfFlateEncodeMode.BestSpeed => CompressionLevel.Fastest,
            _ => CompressionLevel.Optimal
        };
        var output = new MemoryStream();
        using (var deflate = new ZLibStream(output, level))
            deflate.Write(data, 0, data.Length);
        return output.ToArray();
    }

    /// <summary>
    /// Inflates up to <paramref name="count"/> bytes, or none at the end of the stream.
    /// </summary>
    /// <exception cref="InvalidDataException">The stream is damaged or cut off.</exception>
    public int Read(byte[] buffer, int count)
    {
        var read = _inflate.Read(buffer, 0, count);
        if (read == 0 && _input.ReadPastEnd)
            throw new InvalidDataException("The Flate data stops before the end of its stream.");
        _given += read;
        return read;
    }

    /// <summary>
    /// After <see cref="Read"/> has thrown, gives up to <paramref name="count"/> of the bytes that
    /// inflated before the damage and that it did not return.
    /// </summary>
    public int Recover(byte[] buffer, int count)
    {
        if (!HasZlibHeader(_data))
            return 0;

        // ZLibStream does not say how much a read that failed had inflated. The deflate data behind
        // the two header bytes is read again, with no checksum to fail on: what was given already,
        // and then a byte at a time, so that a failure loses nothing that came before it.
        using var inflate = new DeflateStream(new MemoryStream(_data, 2, _data.Length - 2), CompressionMode.Decompress);
        var recovered = 0;
        try
        {
            for (var left = _given; left > 0;)
            {
                var read = inflate.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                if (read == 0)
                    return 0;
                left -= read;
            }

            while (recovered < count && inflate.Read(buffer, recovered, 1) == 1)
                recovered++;
        }
        catch (InvalidDataException)
        {
            // The damage again. What came before it is in the buffer.
        }

        return recovered;
    }

    public void Dispose() => _inflate.Dispose();

    /// <summary>
    /// Whether the data starts as RFC 1950 says: deflate, a window of 32 KB at most, no preset
    /// dictionary, and a check that the two bytes are a multiple of 31.
    /// </summary>
    private static bool HasZlibHeader(byte[] data)
        => data.Length > 2 && (data[0] & 0x0F) == 8 && data[0] >> 4 <= 7
           && (data[1] & 0x20) == 0 && ((data[0] << 8) | data[1]) % 31 == 0;
}
