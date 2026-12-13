using System;
using System.Collections.Generic;
using System.Globalization;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The CIDs an embedded CMap stream maps codes to: its <c>cidchar</c> and <c>cidrange</c>
/// entries, over those of the CMap it uses, which is another stream or a predefined CMap by name.
/// </summary>
/// <remarks>
/// A code is its bytes as one number, as <see cref="CodeSpace.Next"/> answers it, so two codes of
/// different lengths and one value are one code here. A code no <c>cidchar</c> or <c>cidrange</c>
/// of the CMap or of those it uses maps is the CID a <c>notdefchar</c> or <c>notdefrange</c> names
/// (ISO 32000-1 9.7.6.3), and CID 0 where none does. Adobe's CMaps name a space for the control
/// codes this way: CID 231 in <c>90ms-RKSJ-H</c>, CID 1 in <c>UniJIS-UTF16-H</c>.
/// </remarks>
internal sealed class CidMap : IFontData
{
    /// <summary>The most bytes of a CMap stream that are read. Adobe's largest is under 400 KB.</summary>
    private const int MaximumBytes = 4 << 20;

    /// <summary>The most entries read from one stream, which <see cref="Note"/> says where a stream has more.</summary>
    private const int MaximumEntries = 1 << 16;

    private const int MaximumDepth = 4;

    private CidRuns _characters;
    private CidRuns _ranges;
    private CidRuns _notdefCharacters;
    private CidRuns _notdefRanges;
    private CidMap _under;
    private CidRuns _underPredefined;
    private bool _underIdentity;

    /// <inheritdoc/>
    public long HeldBytes => 64 + (_characters?.HeldBytes ?? 0) + (_ranges?.HeldBytes ?? 0) + (_notdefCharacters?.HeldBytes ?? 0) + (_notdefRanges?.HeldBytes ?? 0) + (_under?.HeldBytes ?? 0);

    /// <inheritdoc/>
    public long ReadBytes { get; private set; }

    /// <summary>What about the CMap was not read, or null.</summary>
    internal string Note { get; private set; }

    /// <summary>Reads a CMap stream. One that cannot be decoded reads each code as the CID, and says so.</summary>
    internal static CidMap Read(PdfDictionary cmap) => Read(cmap, 0);

    /// <summary>
    /// The CID a code maps to. Where nothing maps it, that is the code itself under a CMap that
    /// uses an Identity one, or else the CID a notdef entry names, or else 0.
    /// </summary>
    internal int CidOf(int code)
    {
        for (var map = this; map != null; map = map._under)
        {
            var cid = map._characters?.CidOf((uint)code) ?? -1;
            if (cid < 0)
                cid = map._ranges?.CidOf((uint)code) ?? -1;
            if (cid < 0)
                cid = map._underPredefined?.CidOf((uint)code) ?? -1;
            if (cid >= 0)
                return cid;
            if (map._underIdentity)
                return code;
        }

        for (var map = this; map != null; map = map._under)
        {
            var cid = map._notdefCharacters?.CidOf((uint)code) ?? -1;
            if (cid < 0)
                cid = map._notdefRanges?.CidOf((uint)code) ?? -1;
            if (cid >= 0)
                return cid;
        }

        return 0;
    }

    private static CidMap Read(PdfDictionary cmap, int depth)
    {
        var map = new CidMap();
        if (!EmbeddedTrueTypeGlyphSource.TryRead(cmap, MaximumBytes, out var bytes, out var truncated, out var decoded))
        {
            map._underIdentity = true;
            map.Note = "The font's CMap cannot be decoded. Each code is read as the CID.";
            return map;
        }

        map.ReadBytes = decoded;
        var text = PdfEncoders.RawEncoding.GetString(bytes, 0, bytes.Length);
        var characters = new List<(uint, uint, int)>();
        var ranges = new List<(uint, uint, int)>();
        var notdefCharacters = new List<(uint, uint, int)>();
        var notdefRanges = new List<(uint, uint, int)>();
        var complete = ReadBlocks(text, "begincidchar", "endcidchar", 2, characters) & ReadBlocks(text, "begincidrange", "endcidrange", 3, ranges)
                       & ReadBlocks(text, "beginnotdefchar", "endnotdefchar", 2, notdefCharacters)
                       & ReadBlocks(text, "beginnotdefrange", "endnotdefrange", 3, notdefRanges);
        map._characters = CidRuns.Of(characters);
        map._ranges = CidRuns.Of(ranges);
        map._notdefCharacters = CidRuns.Of(notdefCharacters);
        map._notdefRanges = CidRuns.Of(notdefRanges, constant: true);
        if (truncated || !complete)
            map.Note = "The font's CMap is too large to read in full, and a code it was not read as far as is read as CID 0.";

        var used = cmap.Elements["/UseCMap"];
        if (PdfReference.Dereference(used) is PdfDictionary { Stream: not null } stream)
        {
            if (depth < MaximumDepth)
            {
                map._under = Read(stream, depth + 1);
                map.ReadBytes += map._under.ReadBytes;
                map.Note ??= map._under.Note;
            }
        }
        else
        {
            if (!PdfItemValues.TryGetName(used, out var name))
                name = UsedInText(text);
            map._underPredefined = PredefinedCidMaps.Of(name);
            map._underIdentity = name is "/Identity-H" or "/Identity-V";
            if (name != null && map._underPredefined == null && !map._underIdentity)
            {
                map._underIdentity = true;
                map.Note ??= $"The font's CMap uses {name.Substring(1)}, which is not one this version has. A code the font's CMap does not map itself is read as the CID.";
            }
        }

        return map;
    }

    /// <summary>The name before <c>usecmap</c> in a CMap's text, with its slash, or null.</summary>
    private static string UsedInText(string text)
    {
        var at = text.IndexOf("usecmap", StringComparison.Ordinal);
        if (at < 0)
            return null;

        var slash = text.LastIndexOf('/', at);
        return slash < 0 ? null : text.Substring(slash, at - slash).Trim();
    }

    /// <summary>
    /// Reads every block of one kind: entries of one or two hexadecimal codes and a CID. False
    /// where there were more than <see cref="MaximumEntries"/>.
    /// </summary>
    private static bool ReadBlocks(string text, string begin, string end, int tokensEach, List<(uint, uint, int)> entries)
    {
        var at = 0;
        while ((at = text.IndexOf(begin, at, StringComparison.Ordinal)) >= 0)
        {
            var close = text.IndexOf(end, at, StringComparison.Ordinal);
            if (close < 0)
                break;

            var tokens = Tokens(text, at + begin.Length, close, (MaximumEntries - entries.Count + 1) * tokensEach);
            for (var index = 0; index + tokensEach <= tokens.Count; index += tokensEach)
            {
                if (!TryParseCode(tokens[index], out var first)
                    || !int.TryParse(tokens[index + tokensEach - 1], NumberStyles.None, CultureInfo.InvariantCulture, out var cid))
                {
                    continue;
                }

                var last = first;
                if (tokensEach == 3 && (!TryParseCode(tokens[index + 1], out last) || last < first))
                    continue;

                if (entries.Count == MaximumEntries)
                    return false;
                entries.Add((first, last, cid));
            }

            at = close;
        }

        return true;
    }

    /// <summary>A hexadecimal string's digits, marked with a <c>&lt;</c>, or a run of decimal digits.</summary>
    private static List<string> Tokens(string text, int from, int to, int most)
    {
        var tokens = new List<string>();
        for (var at = from; at < to && tokens.Count < most; at++)
        {
            if (text[at] == '<')
            {
                var close = text.IndexOf('>', at, to - at);
                if (close < 0)
                    break;
                tokens.Add(text.Substring(at, close - at));
                at = close;
            }
            else if (text[at] is >= '0' and <= '9')
            {
                var end = at;
                while (end < to && text[end] is >= '0' and <= '9')
                    end++;
                tokens.Add(text.Substring(at, end - at));
                at = end - 1;
            }
        }

        return tokens;
    }

    private static bool TryParseCode(string token, out uint code)
    {
        code = 0;
        return token.Length is > 1 and <= 9 && token[0] == '<'
               && uint.TryParse(token.AsSpan(1).Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code);
    }
}
