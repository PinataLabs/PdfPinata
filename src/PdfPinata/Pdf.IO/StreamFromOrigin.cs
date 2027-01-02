using System;
using System.IO;

namespace PdfPinata.Pdf.IO;

/// <summary>
/// Reads another stream from one of its bytes on, as though that byte were its first. It keeps no
/// position of its own, so it and the stream under it can be read in turn.
/// </summary>
internal sealed class StreamFromOrigin(Stream source, long origin) : Stream
{
    public override bool CanRead => source.CanRead;

    public override bool CanSeek => source.CanSeek;

    public override bool CanWrite => false;

    public override long Length => source.Length - origin;

    public override long Position
    {
        get => source.Position - origin;
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            source.Position = origin + value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);

    public override int ReadByte() => source.ReadByte();

    public override long Seek(long offset, SeekOrigin from)
    {
        var target = from switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            SeekOrigin.End => Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(from))
        };

        Position = target;
        return target;
    }

    public override void Flush()
    { }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
