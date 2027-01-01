using System;
using System.IO;
using SharpCompress.Compressors;
using SharpCompress.Compressors.Deflate;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Writes and reads zlib data (RFC 1950) with SharpCompress, for the netstandard2.1 build. Every
/// other build compiles ZlibCodec.cs in place of this file. PdfPinata.Test compiles this one as
/// well, because no test runs the netstandard2.1 build.
/// </summary>
internal sealed class ZlibCodec : IDisposable
{
    private readonly EndNotingStream _input;
    private readonly ZlibStream _inflate;
    private long _given;

    public ZlibCodec(byte[] data)
    {
        _input = new EndNotingStream(data);
        _inflate = new ZlibStream(_input, CompressionMode.Decompress);
    }

    public static byte[] Deflate(byte[] data, PdfFlateEncodeMode mode)
    {
        var level = mode switch
        {
            PdfFlateEncodeMode.BestCompression => CompressionLevel.BestCompression,
            PdfFlateEncodeMode.BestSpeed => CompressionLevel.BestSpeed,
            _ => CompressionLevel.Default
        };
        var output = new MemoryStream();
        using (var deflate = new ZlibStream(output, CompressionMode.Compress, level))
            deflate.Write(data, 0, data.Length);
        return output.ToArray();
    }

    /// <summary>
    /// Inflates up to <paramref name="count"/> bytes, or none at the end of the stream.
    /// </summary>
    /// <exception cref="InvalidDataException">The stream is damaged or cut off.</exception>
    public int Read(byte[] buffer, int count)
    {
        int read;
        try
        {
            read = _inflate.Read(buffer, 0, count);
        }
        catch (ZlibException ex)
        {
            throw new InvalidDataException("The Flate data is damaged.", ex);
        }

        if (read == 0 && _input.ReadPastEnd)
            throw new InvalidDataException("The Flate data stops before the end of its stream.");
        _given += read;
        return read;
    }

    /// <summary>
    /// After <see cref="Read"/> has thrown, gives up to <paramref name="count"/> of the bytes that
    /// inflated before the damage and that it did not return. <paramref name="buffer"/> is the one
    /// that <see cref="Read"/> was given: they are in it already, and the stream counts them.
    /// </summary>
    public int Recover(byte[] buffer, int count) => (int)Math.Min(_inflate.TotalOut - _given, count);

    public void Dispose() => _inflate.Dispose();
}
