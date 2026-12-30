using System;
using System.Buffers.Binary;
using System.IO;

namespace PdfPinata.Fonts.OpenType;

/// <summary>
/// A font program read as though its table directory listed some of its tables and no others.
/// </summary>
/// <remarks>
/// A table's offset counts from the start of the file, so the directory is all that differs. It
/// is shorter, and everything after it is read from the program where it lies, so nothing is
/// copied.
/// </remarks>
internal sealed class FontProgramTablesStream : Stream
{
    private const int OffsetTableLength = 12;
    private const int TableRecordLength = 16;

    private readonly byte[] _program;
    private readonly byte[] _directory;
    private long _position;

    public FontProgramTablesStream(byte[] program, string[] tags)
    {
        _program = program;

        var tableCount = BinaryPrimitives.ReadUInt16BigEndian(program.AsSpan(4));
        var directory = new byte[OffsetTableLength + tableCount * TableRecordLength];
        var kept = 0;
        for (var idx = 0; idx < tableCount; idx++)
        {
            var record = program.AsSpan(OffsetTableLength + idx * TableRecordLength, TableRecordLength);
            if (!IsOneOf(tags, record))
                continue;

            record.CopyTo(directory.AsSpan(OffsetTableLength + kept * TableRecordLength));
            kept++;
        }

        var entrySelector = 0;
        while (2 << entrySelector <= kept)
            entrySelector++;
        var searchRange = TableRecordLength << entrySelector;

        program.AsSpan(0, 4).CopyTo(directory);
        BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(4), (ushort)kept);
        BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(6), (ushort)searchRange);
        BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(8), (ushort)entrySelector);
        BinaryPrimitives.WriteUInt16BigEndian(directory.AsSpan(10), (ushort)(kept * TableRecordLength - searchRange));

        Array.Resize(ref directory, OffsetTableLength + kept * TableRecordLength);
        _directory = directory;
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _program.Length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var read = 0;
        while (read < buffer.Length && _position < _program.Length)
        {
            var source = _position < _directory.Length
                ? _directory.AsSpan((int)_position)
                : _program.AsSpan((int)_position);
            var count = Math.Min(source.Length, buffer.Length - read);
            source.Slice(0, count).CopyTo(buffer.Slice(read));
            _position += count;
            read += count;
        }

        return read;
    }

    public override int ReadByte()
    {
        Span<byte> one = stackalloc byte[1];
        return Read(one) == 0 ? -1 : one[0];
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        var position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _program.Length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        if (position < 0)
            throw new IOException("A font program cannot be read from before its first byte.");

        _position = position;
        return position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private static bool IsOneOf(string[] tags, ReadOnlySpan<byte> record)
    {
        foreach (var tag in tags)
        {
            if (record[0] == tag[0] && record[1] == tag[1] && record[2] == tag[2] && record[3] == tag[3])
                return true;
        }

        return false;
    }
}
