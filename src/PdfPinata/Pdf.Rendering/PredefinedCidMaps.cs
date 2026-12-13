using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What Adobe's character collections say that a PDF leaves unsaid: the CID each code of a
/// predefined CMap of ISO 32000-1 Table 118 means, and the character each CID of Adobe-Japan1,
/// Adobe-GB1, Adobe-CNS1 and Adobe-Korea1 stands for.
/// </summary>
/// <remarks>
/// <para>
/// A file that names <c>/90ms-RKSJ-H</c> as a font's <c>/Encoding</c> carries no CMap: the reader
/// is taken to have it. Without it a code is not a CID, so <c>/W</c> gives it the wrong width, and
/// an embedded font draws the wrong glyph. A font with no font program needs the second table too,
/// because a face is asked for a glyph by character, and such a font seldom has a
/// <c>/ToUnicode</c>.
/// </para>
/// <para>
/// The data is <c>src/assets/cmap/cid-maps.bin</c>, written by <c>tools/CidMapGenerator</c> from
/// Adobe's CMap resources and embedded in this assembly. Its README has the layout. Each map and
/// each ordering is inflated when first asked for and kept for the life of the process: the
/// largest is 120 KB as it is kept, and a document needs one or two of them.
/// </para>
/// <para>
/// <b>A <c>Uni*</c> CMap is written as what it adds to the inverse of its ordering's characters</b>,
/// each character's code to the lowest CID that stands for it. So it maps every code Adobe's CMap
/// maps, to the same CID, and also maps a character Adobe's CMap leaves out where the ordering has
/// a CID for it. <see cref="Inverse"/> is that rule, and the generator applies the same one.
/// </para>
/// </remarks>
internal static class PredefinedCidMaps
{
    private const int OverInverseOfBmp = 1, OverInverseOfUtf16 = 2, FirstMapBase = 3;

    private static readonly Lazy<Dictionary<string, Entry>> Entries = new(ReadDirectory, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The CIDs of a predefined CMap, by its name with the slash, or null for one this version has no data for.</summary>
    internal static CidRuns Of(string name) => Find(name, isMap: true)?.Map.Value;

    /// <summary>The ordering a predefined CMap's CIDs are of, by the CMap's name with the slash, or null.</summary>
    internal static string OrderingOf(string name) => Find(name, isMap: true)?.Ordering.Name;

    /// <summary>The characters of an ordering, by its name as <c>/CIDSystemInfo</c> writes it, or null for one not known.</summary>
    internal static CidCharacters CharactersOf(string ordering) =>
        ordering != null && Entries.Value.TryGetValue(ordering, out var entry) && !entry.IsMap ? entry.Characters.Value : null;

    private static Entry Find(string name, bool isMap) =>
        name != null && name.Length > 1 && Entries.Value.TryGetValue(name, out var entry) && entry.IsMap == isMap ? entry : null;

    private static Dictionary<string, Entry> ReadDirectory()
    {
        byte[] file;
        using (var resource = typeof(PredefinedCidMaps).Assembly.GetManifestResourceStream("PdfPinata.cid-maps.bin")
                              ?? throw new InvalidOperationException("The resource PdfPinata.cid-maps.bin is missing from the assembly."))
        using (var copy = new MemoryStream())
        {
            resource.CopyTo(copy);
            file = copy.ToArray();
        }

        var at = 5;
        var entries = new Entry[ReadVarint(file, ref at)];
        var lengths = new int[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            var name = System.Text.Encoding.ASCII.GetString(file, at + 1, file[at]);
            at += 1 + file[at];
            var isMap = file[at++] == 1;
            var ordering = entries[ReadVarint(file, ref at)];
            var under = (int)ReadVarint(file, ref at);
            lengths[index] = (int)ReadVarint(file, ref at);
            entries[index] = new Entry(name, isMap, isMap ? ordering : null);
            entries[index].Under = under >= FirstMapBase ? entries[under - FirstMapBase] : null;
            entries[index].UnderInverse = under is OverInverseOfBmp or OverInverseOfUtf16 ? under : 0;
        }

        var byName = new Dictionary<string, Entry>(StringComparer.Ordinal);
        for (var index = 0; index < entries.Length; index++)
        {
            entries[index].Payload = new ArraySegment<byte>(file, at, lengths[index]);
            at += lengths[index];
            byName.Add(entries[index].IsMap ? "/" + entries[index].Name : entries[index].Name, entries[index]);
        }

        return byName;
    }

    private static CidCharacters ReadCharacters(Entry entry)
    {
        var raw = Inflate(entry.Payload);
        var at = 0;
        var characters = new int[ReadVarint(raw, ref at)];
        long expected = 0;
        for (var cid = 0; cid < characters.Length; cid++)
        {
            characters[cid] = (int)(expected + UnZigZag(ReadVarint(raw, ref at)));
            expected = characters[cid] + 1;
        }

        return new CidCharacters(characters);
    }

    /// <summary>A map's own runs laid over the map it is written over, as one sorted list of runs.</summary>
    private static CidRuns ReadMap(Entry entry)
    {
        var cids = new SortedDictionary<uint, int>();
        if (entry.UnderInverse != 0)
            Inverse(entry.Ordering.Characters.Value, entry.UnderInverse == OverInverseOfUtf16, cids);
        else if (entry.Under != null)
            entry.Under.Map.Value.CopyTo(cids);

        var raw = Inflate(entry.Payload);
        var at = 0;
        var runs = ReadVarint(raw, ref at);
        long nextCode = 0, nextCid = 0;
        for (var run = 0UL; run < runs; run++)
        {
            var code = nextCode + UnZigZag(ReadVarint(raw, ref at));
            var length = (long)ReadVarint(raw, ref at) + 1;
            var cid = nextCid + UnZigZag(ReadVarint(raw, ref at));
            for (var index = 0L; index < length; index++)
                cids[(uint)(code + index)] = (int)(cid + index);
            nextCode = code + length;
            nextCid = cid + length;
        }

        return CidRuns.Of(cids);
    }

    /// <summary>
    /// The CMap an ordering's characters imply: each character's code, in UCS-2 or UTF-16, to the
    /// lowest CID that stands for it.
    /// </summary>
    private static void Inverse(CidCharacters characters, bool utf16, SortedDictionary<uint, int> cids)
    {
        for (var cid = 1; cid < characters.Count; cid++)
        {
            var character = characters.Of(cid);
            if (character == 0 || (character > 0xFFFF && !utf16))
                continue;

            var code = (uint)character;
            if (character > 0xFFFF)
            {
                var pair = char.ConvertFromUtf32(character);
                code = (uint)pair[0] << 16 | pair[1];
            }

            if (!cids.ContainsKey(code))
                cids.Add(code, cid);
        }
    }

    private static byte[] Inflate(ArraySegment<byte> deflated)
    {
        using var source = new MemoryStream(deflated.Array, deflated.Offset, deflated.Count);
        using var inflate = new DeflateStream(source, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        return raw.ToArray();
    }

    private static ulong ReadVarint(byte[] bytes, ref int at)
    {
        var value = 0UL;
        for (var shift = 0; ; shift += 7)
        {
            var b = bytes[at++];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80)
                return value;
        }
    }

    private static long UnZigZag(ulong value) => (long)(value >> 1) ^ -(long)(value & 1);

    private sealed class Entry
    {
        public Entry(string name, bool isMap, Entry ordering)
        {
            Name = name;
            IsMap = isMap;
            Ordering = ordering;
            Map = new Lazy<CidRuns>(() => ReadMap(this), LazyThreadSafetyMode.ExecutionAndPublication);
            Characters = new Lazy<CidCharacters>(() => ReadCharacters(this), LazyThreadSafetyMode.ExecutionAndPublication);
        }

        public string Name { get; }

        public bool IsMap { get; }

        public Entry Ordering { get; }

        public Entry Under { get; set; }

        public int UnderInverse { get; set; }

        public ArraySegment<byte> Payload { get; set; }

        public Lazy<CidRuns> Map { get; }

        public Lazy<CidCharacters> Characters { get; }
    }
}

/// <summary>The character each CID of an ordering stands for.</summary>
internal sealed class CidCharacters(int[] characters)
{
    /// <summary>One more than the last CID the ordering has.</summary>
    internal int Count => characters.Length;

    /// <summary>
    /// The character a CID stands for, as a Unicode code point, or 0 where the ordering gives it
    /// none. A CID that stands for a character and its variation selector answers the character.
    /// </summary>
    internal int Of(int cid) => (uint)cid < (uint)characters.Length ? characters[cid] : 0;
}

/// <summary>
/// Codes mapped to CIDs, as runs of consecutive codes that map to consecutive CIDs. A code is its
/// bytes as one number, whatever their count.
/// </summary>
internal sealed class CidRuns
{
    private readonly uint[] _first;
    private readonly uint[] _last;
    private readonly int[] _cid;

    private CidRuns(uint[] first, uint[] last, int[] cid)
    {
        _first = first;
        _last = last;
        _cid = cid;
    }

    /// <summary>About how many bytes this holds.</summary>
    internal long HeldBytes => 64 + 12L * _first.Length;

    /// <summary>The runs of a map from code to CID.</summary>
    internal static CidRuns Of(SortedDictionary<uint, int> cids)
    {
        var first = new List<uint>();
        var last = new List<uint>();
        var cid = new List<int>();
        foreach (var pair in cids)
        {
            var end = first.Count - 1;
            if (end >= 0 && last[end] + 1 == pair.Key && pair.Key != 0 && cid[end] + (long)(pair.Key - first[end]) == pair.Value)
            {
                last[end] = pair.Key;
                continue;
            }

            first.Add(pair.Key);
            last.Add(pair.Key);
            cid.Add(pair.Value);
        }

        return new CidRuns(first.ToArray(), last.ToArray(), cid.ToArray());
    }

    /// <summary>Runs as they are written, which must not overlap. They are sorted here.</summary>
    internal static CidRuns Of(List<(uint First, uint Last, int Cid)> runs)
    {
        runs.Sort(static (a, b) => a.First.CompareTo(b.First));
        var first = new uint[runs.Count];
        var last = new uint[runs.Count];
        var cid = new int[runs.Count];
        for (var index = 0; index < runs.Count; index++)
            (first[index], last[index], cid[index]) = runs[index];
        return new CidRuns(first, last, cid);
    }

    /// <summary>The CID a code maps to, or -1 where no run holds it.</summary>
    internal int CidOf(uint code)
    {
        int low = 0, high = _first.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            if (code < _first[middle])
                high = middle - 1;
            else if (code > _last[middle])
                low = middle + 1;
            else
                return (int)(_cid[middle] + (code - _first[middle]));
        }

        return -1;
    }

    internal void CopyTo(SortedDictionary<uint, int> cids)
    {
        for (var run = 0; run < _first.Length; run++)
        {
            for (var code = _first[run]; ; code++)
            {
                cids[code] = (int)(_cid[run] + (code - _first[run]));
                if (code == _last[run])
                    break;
            }
        }
    }
}
