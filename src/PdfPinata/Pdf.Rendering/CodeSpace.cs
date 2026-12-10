using System;
using System.Collections.Generic;
using System.Globalization;
using PdfPinata.Internal;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// How a shown string splits into codes: one byte a code for a simple font, two for a composite
/// font whose CMap is <c>Identity-H</c> or <c>Identity-V</c>, and for any other CMap as long as the
/// codespace ranges it was read from say, which may be one to four bytes in one string.
/// </summary>
/// <remarks>
/// <para>
/// A code is the shortest run of bytes from where the string has got to that lies in a range of
/// its own length, byte by byte (ISO 32000-1 9.7.6.2). So <c>&lt;00&gt; &lt;80&gt;</c> and
/// <c>&lt;8140&gt; &lt;9FFC&gt;</c> together read <c>41 8140 42</c> out of <c>41814042</c>, as
/// Shift-JIS has it.
/// </para>
/// <para>
/// Bytes that lie in no range are taken as long as the first range whose first byte they begin
/// with, or else as the shortest range, so that a string goes on being read past a code the CMap
/// does not have (9.7.6.3).
/// </para>
/// </remarks>
internal sealed class CodeSpace : IFontData
{
    /// <summary>One byte a code, as a simple font has it.</summary>
    internal static readonly CodeSpace OneByte = new(1);

    /// <summary>Two bytes a code, as <c>Identity-H</c> and <c>Identity-V</c> have it.</summary>
    internal static readonly CodeSpace TwoBytes = new(2);

    /// <summary>
    /// The most ranges read from one CMap. The predefined CMaps state a handful each; past this a
    /// stream is making every code a search through ranges no producer wrote.
    /// </summary>
    private const int MaximumRanges = 256;

    private readonly int _fixedLength;
    private readonly Range[] _ranges;
    private readonly long _readBytes;

    private CodeSpace(int fixedLength)
    {
        _fixedLength = fixedLength;
        _ranges = [];
    }

    private CodeSpace(Range[] ranges, long readBytes)
    {
        _ranges = ranges;
        _readBytes = readBytes;

        // A CMap that states no codespace says nothing about how codes split, and is read as two
        // bytes, as a composite font's codes were before codespaces were read.
        if (ranges.Length == 0)
            _fixedLength = 2;
    }

    /// <inheritdoc/>
    public long HeldBytes => 64 + 24L * _ranges.Length;

    /// <inheritdoc/>
    public long ReadBytes => _readBytes;

    /// <summary>The codespace ranges of a CMap stream. One that cannot be decoded states none.</summary>
    internal static CodeSpace Read(PdfDictionary cmap)
    {
        byte[] bytes;
        try
        {
            bytes = cmap.Stream.UnfilteredValue;
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            return new CodeSpace([], 0);
        }

        if (bytes == null)
            return new CodeSpace([], 0);

        var text = PdfEncoders.RawEncoding.GetString(bytes, 0, bytes.Length);
        var ranges = new List<Range>();
        var at = 0;
        while (ranges.Count < MaximumRanges && (at = text.IndexOf("begincodespacerange", at, StringComparison.Ordinal)) >= 0)
        {
            var end = text.IndexOf("endcodespacerange", at, StringComparison.Ordinal);
            if (end < 0)
                break;

            var tokens = ToUnicodeCMap.HexTokens(text, at, end);
            for (var index = 0; index + 1 < tokens.Count && ranges.Count < MaximumRanges; index += 2)
            {
                if (Range.TryParse(tokens[index], tokens[index + 1], out var range))
                    ranges.Add(range);
            }

            at = end;
        }

        return new CodeSpace(ranges.ToArray(), bytes.Length);
    }

    /// <summary>
    /// The code that starts at <paramref name="at"/> in a shown string, one character for each
    /// byte, and how many bytes it takes: 0 where fewer bytes are left than the code needs, which
    /// are no code.
    /// </summary>
    internal int Next(string shown, int at, out int code)
    {
        code = 0;
        if (at >= shown.Length)
            return 0;

        var length = _fixedLength > 0 ? _fixedLength : LengthAt(shown, at);
        if (at + length > shown.Length)
            return 0;

        for (var index = 0; index < length; index++)
            code = code << 8 | shown[at + index] & 0xFF;
        return length;
    }

    private int LengthAt(string shown, int at)
    {
        var value = 0u;
        for (var length = 1; length <= 4 && at + length <= shown.Length; length++)
        {
            value = value << 8 | (uint)(shown[at + length - 1] & 0xFF);
            foreach (var range in _ranges)
            {
                if (range.Length == length && range.Contains(value))
                    return length;
            }
        }

        var first = (uint)(shown[at] & 0xFF);
        var shortest = 4;
        foreach (var range in _ranges)
        {
            if (range.FirstByteContains(first))
                return range.Length;
            shortest = Math.Min(shortest, range.Length);
        }

        return shortest;
    }

    /// <summary>One codespace range: codes of one length, each byte between the low and high one in its place.</summary>
    private readonly struct Range
    {
        private readonly uint _low;
        private readonly uint _high;

        private Range(int length, uint low, uint high)
        {
            Length = length;
            _low = low;
            _high = high;
        }

        public int Length { get; }

        /// <summary>A range written as two hexadecimal strings of one to four bytes, the same length.</summary>
        public static bool TryParse(string low, string high, out Range range)
        {
            range = default;
            if (low.Length != high.Length || low.Length is 0 or > 8 || low.Length % 2 != 0
                || !uint.TryParse(low, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var lowValue)
                || !uint.TryParse(high, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var highValue))
            {
                return false;
            }

            range = new Range(low.Length / 2, lowValue, highValue);
            return true;
        }

        public bool Contains(uint value)
        {
            for (var shift = 0; shift < 8 * Length; shift += 8)
            {
                var b = value >> shift & 0xFF;
                if (b < (_low >> shift & 0xFF) || b > (_high >> shift & 0xFF))
                    return false;
            }

            return true;
        }

        public bool FirstByteContains(uint b)
        {
            var shift = 8 * (Length - 1);
            return b >= (_low >> shift & 0xFF) && b <= (_high >> shift & 0xFF);
        }
    }
}
