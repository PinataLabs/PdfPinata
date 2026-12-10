using System;
using System.Collections.Generic;
using System.IO;

namespace PdfPinata.Pdf.IO;

/// <summary>
/// What one forward pass over a file finds in it when its cross-reference sections cannot be
/// read: where the last header of each object number is, where the <c>trailer</c> keywords are,
/// and which objects name a type the rebuild goes looking for. No object is parsed and no body is
/// kept, so the memory it takes grows with the number of objects and not with the file.
/// </summary>
/// <remarks>
/// The file is read once, a chunk at a time. What is found between a <c>stream</c> keyword and the
/// next <c>endstream</c> is marked as found there, and counts only where nothing outside a stream
/// says the same: a header written in a stream's data, an embedded file's for instance, does not
/// take an object's number from the object that has it, and the objects after a stream that has
/// lost its <c>endstream</c> are still found. Anything else that looks like a header is recorded,
/// in a comment or a string as much as in the body of the file, and reading the object later is
/// what decides.
/// </remarks>
internal sealed class CrossReferenceScan
{
    private CrossReferenceScan() { }

    /// <summary>Each object number's last header in the file, which is the newest definition of it.</summary>
    internal Dictionary<int, ScannedObject> Objects { get; } = [];

    /// <summary>
    /// Where every <c>trailer</c> keyword begins. All of them, not the last alone: a linearized
    /// file's last trailer has only <c>/Size</c>, and the one naming its catalog is its first.
    /// </summary>
    internal List<long> Trailers { get; } = [];

    /// <summary>
    /// Where every <c>trailer</c> keyword inside a stream's data begins: an embedded file's, or the
    /// file's own after a stream that has lost its <c>endstream</c>.
    /// </summary>
    internal List<long> TrailersInStreams { get; } = [];

    internal static CrossReferenceScan Of(Stream stream)
    {
        var scan = new CrossReferenceScan();
        var inStreams = new CrossReferenceScan();
        new Scanner(scan, inStreams, stream).Run();

        foreach (var pair in inStreams.Objects)
            scan.Objects.TryAdd(pair.Key, pair.Value with { InStream = true });
        scan.TrailersInStreams.AddRange(inStreams.Trailers);
        return scan;
    }

    /// <summary>ISO 32000-1 Table C.1: the most indirect objects a file can have.</summary>
    private const int MaximumObjectNumber = 8_388_607;

    private const int MaximumGeneration = 65535;

    private sealed class Scanner(CrossReferenceScan outside, CrossReferenceScan inStreams, Stream stream)
    {
        private const int ChunkSize = 64 * 1024;

        // Kept across a chunk boundary: how far back a header's numbers may begin before its "obj",
        // and how far past the start of a token the longest token reaches, a name written wholly
        // in #hh escapes included.
        private const int Lookback = 64;
        private const int Lookahead = 32;

        private static readonly byte[] TokenStarts = "oest/"u8.ToArray();

        private readonly byte[] _buffer = new byte[ChunkSize];
        private long _bufferStart;
        private int _filled;

        private bool _inStream;
        private int _current = -1;

        private CrossReferenceScan Found => _inStream ? inStreams : outside;

        internal void Run()
        {
            stream.Position = 0;
            var next = 0;
            while (true)
            {
                _filled += PdfPinata.Internal.StreamHelper.ReadUpTo(stream, _buffer, _filled, _buffer.Length - _filled);
                var atEnd = _filled < _buffer.Length;
                next = ScanTo(atEnd ? _filled : _filled - Lookahead, next);
                if (atEnd)
                    return;

                var keepFrom = Math.Max(0, next - Lookback);
                Array.Copy(_buffer, keepFrom, _buffer, 0, _filled - keepFrom);
                _bufferStart += keepFrom;
                _filled -= keepFrom;
                next -= keepFrom;
            }
        }

        private int ScanTo(int limit, int next)
        {
            while (next < limit)
            {
                var hit = _buffer.AsSpan(next, limit - next).IndexOfAny(TokenStarts);
                if (hit < 0)
                    return limit;

                next = Examine(next + hit);
            }

            return next;
        }

        private int Examine(int at)
        {
            switch (_buffer[at])
            {
                case (byte)'o' when Matches(at, "obj") && EndsToken(at + 3):
                    TryRecordHeader(at);
                    return at + 3;

                case (byte)'e' when _inStream && Matches(at, "endstream") && EndsToken(at + 9):
                    _inStream = false;
                    _current = -1;
                    return at + 9;

                case (byte)'s' when !_inStream && Matches(at, "stream") && StartsToken(at) && IsEndOfLine(at + 6):
                    _inStream = true;
                    _current = -1;
                    return at + 6;

                case (byte)'t' when Matches(at, "trailer") && StartsToken(at) && EndsToken(at + 7):
                    Found.Trailers.Add(_bufferStart + at);
                    _current = -1;
                    return at + 7;

                case (byte)'/':
                    Mention(at + 1);
                    return at + 1;

                default:
                    return at + 1;
            }
        }

        /// <summary>
        /// <c>_current</c> is forgotten at <c>stream</c>, so that names in a stream's data are noted
        /// only against a header found in that data, and never against the stream's own object.
        /// </summary>
        private void Mention(int at)
        {
            if (_current < 0)
                return;

            var mention = NameAt(at, "ObjStm", ObjectMentions.ObjectStream)
                          | NameAt(at, "XRef", ObjectMentions.CrossReferenceStream)
                          | NameAt(at, "Catalog", ObjectMentions.Catalog);
            if (mention == ObjectMentions.None)
                return;

            var found = Found.Objects[_current];
            Found.Objects[_current] = found with { Mentions = found.Mentions | mention };
        }

        /// <summary>
        /// Whether the name at <paramref name="at" /> is <paramref name="name" />, read as the lexer
        /// reads it: <c>#hh</c> is the byte hh (ISO 32000-1 7.3.5), so <c>/Obj#53tm</c> is <c>/ObjStm</c>.
        /// </summary>
        private ObjectMentions NameAt(int at, string name, ObjectMentions mention)
        {
            foreach (var expected in name)
            {
                if (at >= _filled)
                    return ObjectMentions.None;

                var actual = _buffer[at++];
                if (actual == '#' && at + 1 < _filled && IsHex(_buffer[at]) && IsHex(_buffer[at + 1]))
                {
                    actual = (byte)(CharacterScanning.HexValue((char)_buffer[at]) << 4
                                    | CharacterScanning.HexValue((char)_buffer[at + 1]));
                    at += 2;
                }

                if (actual != expected)
                    return ObjectMentions.None;
            }

            return EndsToken(at) ? mention : ObjectMentions.None;
        }

        private static bool IsHex(byte b) => CharacterScanning.IsHexChar((char)b);

        private void TryRecordHeader(int obj)
        {
            var index = obj - 1;
            if (!TryReadNumberBackwards(ref index, 5, out var generation))
                return;
            if (!TryReadNumberBackwards(ref index, 10, out var number))
                return;

            var startsTheFile = index < 0 && _bufferStart == 0;
            if (!startsTheFile && (index < 0 || IsRegular(_buffer[index])))
                return;

            if (number is < 1 or > MaximumObjectNumber || generation > MaximumGeneration)
                return;

            _current = (int)number;
            Found.Objects[_current] = new ScannedObject(_bufferStart + index + 1, (int)generation, ObjectMentions.None);
        }

        private bool TryReadNumberBackwards(ref int index, int maximumDigits, out long value)
        {
            value = 0;
            if (index < 0 || !CharacterScanning.IsWhiteSpace((char)_buffer[index]))
                return false;
            while (index >= 0 && CharacterScanning.IsWhiteSpace((char)_buffer[index]))
                index--;

            var last = index;
            while (index >= 0 && IsDigit(_buffer[index]) && last - index < maximumDigits)
                index--;
            if (index == last || (index >= 0 && IsDigit(_buffer[index])))
                return false;

            for (var digit = index + 1; digit <= last; digit++)
                value = value * 10 + (_buffer[digit] - '0');
            return true;
        }

        private bool Matches(int at, string token)
        {
            if (at + token.Length > _filled)
                return false;
            for (var i = 0; i < token.Length; i++)
            {
                if (_buffer[at + i] != token[i])
                    return false;
            }

            return true;
        }

        private bool StartsToken(int at) => at > 0 ? !IsRegular(_buffer[at - 1]) : _bufferStart == 0;

        private bool EndsToken(int at) => at >= _filled || !IsRegular(_buffer[at]);

        private bool IsEndOfLine(int at) => at < _filled && _buffer[at] is (byte)'\r' or (byte)'\n';

        private static bool IsDigit(byte b) => b is >= (byte)'0' and <= (byte)'9';

        private static bool IsRegular(byte b) =>
            !CharacterScanning.IsWhiteSpace((char)b) && !CharacterScanning.IsDelimiter((char)b);
    }
}

internal readonly record struct ScannedObject(long Position, int Generation, ObjectMentions Mentions, bool InStream = false);

[Flags]
internal enum ObjectMentions
{
    None = 0,
    ObjectStream = 1,
    CrossReferenceStream = 2,
    Catalog = 4
}
