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
    /// The most ranges read from one CMap. The predefined CMaps state five at most; past this a
    /// stream is making every code a search through ranges no producer wrote, and
    /// <see cref="Note"/> says that the rest were not read.
    /// </summary>
    private const int MaximumRanges = 256;

    /// <summary>
    /// The codespace ranges of the predefined CMaps of ISO 32000-1 Table 118, by name, as Adobe's
    /// CMap resources state them (github.com/adobe-type-tools/cmap-resources). A vertical CMap
    /// takes its horizontal twin's by <c>usecmap</c>. <c>Identity-H</c> and <c>Identity-V</c>
    /// are two bytes a code.
    /// </summary>
    private static readonly Dictionary<string, CodeSpace> Predefined = PredefinedCodeSpaces(
        (["GB-EUC-H", "GB-EUC-V", "KSC-EUC-H", "KSC-EUC-V"], "00 80 A1A1 FEFE"),
        (["GBpc-EUC-H", "GBpc-EUC-V"], "00 80 A1A1 FCFE FD FF"),
        (["GBK-EUC-H", "GBK-EUC-V", "GBKp-EUC-H", "GBKp-EUC-V"], "00 80 8140 FEFE"),
        (["GBK2K-H", "GBK2K-V"], "00 7F 81308130 FE39FE39 8140 FEFE"),
        (["B5pc-H", "B5pc-V"], "00 80 A140 FCFE FD FF"),
        (["HKscs-B5-H", "HKscs-B5-V"], "00 80 8740 FEFE"),
        (["ETen-B5-H", "ETen-B5-V", "ETenms-B5-H", "ETenms-B5-V"], "00 80 A140 FEFE"),
        (["CNS-EUC-H", "CNS-EUC-V"], "00 80 8EA1A1A1 8EA1FEFE 8EA2A1A1 8EA2FEFE 8EA3A1A1 8EA3FEFE A1A1 FEFE"),
        (["83pv-RKSJ-H", "90pv-RKSJ-H"], "00 80 8140 9FFC A0 DF E040 FCFC FD FF"),
        (["90ms-RKSJ-H", "90ms-RKSJ-V", "90msp-RKSJ-H", "90msp-RKSJ-V", "Add-RKSJ-H", "Add-RKSJ-V", "Ext-RKSJ-H", "Ext-RKSJ-V"],
            "00 80 8140 9FFC A0 DF E040 FCFC"),
        (["EUC-H", "EUC-V"], "00 80 8EA0 8EDF A1A1 FEFE"),
        (["H", "V"], "2121 7E7E"),
        (["KSCms-UHC-H", "KSCms-UHC-V", "KSCms-UHC-HW-H", "KSCms-UHC-HW-V"], "00 80 8141 FEFE"),
        (["KSCpc-EUC-H"], "00 84 A141 FDFE FE FF"),
        (["UniGB-UCS2-H", "UniGB-UCS2-V", "UniCNS-UCS2-H", "UniCNS-UCS2-V", "UniJIS-UCS2-H", "UniJIS-UCS2-V",
            "UniJIS-UCS2-HW-H", "UniJIS-UCS2-HW-V", "UniKS-UCS2-H", "UniKS-UCS2-V"], "0000 D7FF E000 FFFF"),
        (["UniGB-UTF16-H", "UniGB-UTF16-V", "UniCNS-UTF16-H", "UniCNS-UTF16-V", "UniJIS-UTF16-H", "UniJIS-UTF16-V",
            "UniKS-UTF16-H", "UniKS-UTF16-V"], "0000 D7FF D800DC00 DBFFDFFF E000 FFFF"));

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

    /// <summary>
    /// What about the codespace was not read, or null: a CMap stating more than
    /// <see cref="MaximumRanges"/> ranges, whose codes past them split as a code in no range does.
    /// </summary>
    internal string Note { get; private init; }

    /// <summary>The codespace of a predefined CMap, by its name with the slash, or null for one not known.</summary>
    internal static CodeSpace OfPredefined(string name) =>
        name is "/Identity-H" or "/Identity-V" ? TwoBytes
        : name != null && name.Length > 1 && Predefined.TryGetValue(name.Substring(1), out var known) ? known
        : null;

    private static Dictionary<string, CodeSpace> PredefinedCodeSpaces(params (string[] Names, string Ranges)[] table)
    {
        var byName = new Dictionary<string, CodeSpace>(StringComparer.Ordinal);
        foreach (var (names, written) in table)
        {
            var bounds = written.Split(' ');
            var ranges = new Range[bounds.Length / 2];
            for (var index = 0; index < ranges.Length; index++)
                Range.TryParse(bounds[2 * index], bounds[2 * index + 1], out ranges[index]);

            var codeSpace = new CodeSpace(ranges, 0);
            foreach (var name in names)
                byName.Add(name, codeSpace);
        }

        return byName;
    }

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
        var dropped = false;
        var at = 0;
        while (!dropped && (at = text.IndexOf("begincodespacerange", at, StringComparison.Ordinal)) >= 0)
        {
            var end = text.IndexOf("endcodespacerange", at, StringComparison.Ordinal);
            if (end < 0)
                break;

            var tokens = ToUnicodeCMap.HexTokens(text, at, end);
            for (var index = 0; index + 1 < tokens.Count && !dropped; index += 2)
            {
                if (!Range.TryParse(tokens[index], tokens[index + 1], out var range))
                    continue;

                if (ranges.Count == MaximumRanges)
                    dropped = true;
                else
                    ranges.Add(range);
            }

            at = end;
        }

        return new CodeSpace(ranges.ToArray(), bytes.Length)
        {
            Note = dropped
                ? $"The CMap states more than {MaximumRanges} codespace ranges, and only the first {MaximumRanges} are read."
                : null
        };
    }

    /// <summary>
    /// The code that starts at <paramref name="at"/> in a shown string, one character for each
    /// byte, and how many bytes it takes: 0 where fewer bytes are left than the code needs, which
    /// are no code.
    /// </summary>
    /// <remarks>
    /// The code is its bytes, big-endian, in 32 bits: so a code of four bytes whose first is 80 or
    /// more is negative, as <see cref="ToUnicodeCMap"/> keys it, and UTF-16's surrogate pairs and
    /// GB 18030's four-byte codes still read as the text <c>/ToUnicode</c> maps them to. No CID
    /// is that large, and <see cref="RenderFont"/> takes such a code to have no glyph.
    /// </remarks>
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
