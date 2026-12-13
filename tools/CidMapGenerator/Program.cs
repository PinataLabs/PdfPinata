using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

var cmapResources = Option("--cmap-resources");
var mappingResources = Option("--mapping-resources");
var output = Option("--out") ?? Path.Combine("src", "assets", "cmap", "cid-maps.bin");
var checksums = Option("--checksums") ?? Path.Combine("src", "PdfPinata.Test", "Assets", "CidMaps", "checksums.txt");
if (cmapResources == null || mappingResources == null)
{
    Console.Error.WriteLine("Usage: --cmap-resources <checkout> --mapping-resources <checkout> [--out <file>] [--checksums <file>]");
    return 1;
}

(string Ordering, string Directory, string[] Maps)[] collections =
[
    ("GB1", "Adobe-GB1-6", ["GB-EUC", "GBpc-EUC", "GBK-EUC", "GBKp-EUC", "GBK2K", "UniGB-UCS2", "UniGB-UTF16"]),
    ("CNS1", "Adobe-CNS1-7", ["B5pc", "HKscs-B5", "ETen-B5", "ETenms-B5", "CNS-EUC", "UniCNS-UCS2", "UniCNS-UTF16"]),
    ("Japan1", "Adobe-Japan1-7",
        ["83pv-RKSJ-H", "90ms-RKSJ", "90msp-RKSJ", "90pv-RKSJ-H", "Add-RKSJ", "EUC", "Ext-RKSJ", "", "UniJIS-UCS2", "UniJIS-UCS2-HW", "UniJIS-UTF16"]),
    ("Korea1", "Adobe-Korea1-2", ["KSC-EUC", "KSCms-UHC", "KSCms-UHC-HW", "KSCpc-EUC-H", "UniKS-UCS2", "UniKS-UTF16"])
];

var entries = new List<Entry>();
foreach (var (ordering, directory, maps) in collections)
{
    var characters = CharactersOf(Path.Combine(mappingResources, "pdf2unicode", $"Adobe-{ordering}-UCS2"));
    var orderingIndex = entries.Count;
    entries.Add(new Entry(ordering, 0, 0, 0, OrderingPayload(characters))
    {
        Checksum = Checksum(characters.Select((character, cid) => ((uint)cid, character)))
    });

    var written = new List<(int Index, Dictionary<uint, int> Map)>();
    foreach (var map in maps)
    {
        foreach (var name in map.EndsWith("-H", StringComparison.Ordinal) ? [map] : map.Length == 0 ? ["H", "V"] : new[] { map + "-H", map + "-V" })
        {
            var cids = Flatten(Path.Combine(cmapResources, directory, "CMap", name));
            var candidates = new List<(int Base, Dictionary<uint, int> Under)> { (0, []) };
            Dictionary<uint, int> inverse = [];
            if (name.StartsWith("Uni", StringComparison.Ordinal))
            {
                var mode = name.Contains("UTF16") ? 2 : 1;
                inverse = Inverse(characters, mode == 2);
                candidates.Add((mode, inverse));
            }

            // A base is everything the reader lays under this map, so it may hold no code this
            // map is not to answer: Adobe's own, and for a Unicode CMap the inverse's.
            foreach (var (index, under) in written)
            {
                if (under.Keys.All(code => cids.ContainsKey(code) || inverse.ContainsKey(code)))
                    candidates.Add((3 + index, under));
            }

            var best = candidates
                .Select(candidate => (candidate.Base, Payload: MapPayload(Over(cids, candidate.Under))))
                .MinBy(candidate => candidate.Payload.Length);
            var read = best.Base switch
            {
                0 => new SortedDictionary<uint, int>(),
                1 or 2 => new SortedDictionary<uint, int>(Inverse(characters, best.Base == 2)),
                _ => new SortedDictionary<uint, int>(entries[best.Base - 3].Read)
            };
            foreach (var (code, cid) in cids)
                read[code] = cid;

            written.Add((entries.Count, new Dictionary<uint, int>(read)));
            entries.Add(new Entry(name, 1, orderingIndex, best.Base, best.Payload)
            {
                Read = read,
                Checksum = Checksum(read.Select(pair => (pair.Key, pair.Value)))
            });
        }
    }
}

var file = new MemoryStream();
file.Write("PCID"u8);
file.WriteByte(1);
WriteVarint(file, (ulong)entries.Count);
foreach (var entry in entries)
{
    file.WriteByte((byte)entry.Name.Length);
    file.Write(Encoding.ASCII.GetBytes(entry.Name));
    file.WriteByte((byte)entry.Kind);
    WriteVarint(file, (ulong)entry.Ordering);
    WriteVarint(file, (ulong)entry.Base);
    WriteVarint(file, (ulong)entry.Payload.Length);
}

foreach (var entry in entries)
    file.Write(entry.Payload);

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
File.WriteAllBytes(output, file.ToArray());

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(checksums)));
File.WriteAllLines(checksums, entries.Select(entry => $"{entry.Name} {entry.Checksum:X16}"));

foreach (var entry in entries)
    Console.WriteLine($"{entry.Name,-18} {(entry.Kind == 0 ? "ordering" : entry.Base switch { 0 => "", 1 or 2 => "over the inverse", _ => "over " + entries[entry.Base - 3].Name }),-24} {entry.Payload.Length,7}");
Console.WriteLine($"{output}: {file.Length} bytes, {entries.Count} entries");
return 0;

string Option(string name)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

static Dictionary<uint, int> Flatten(string path)
{
    var text = File.ReadAllText(path, Encoding.Latin1);
    var cids = new Dictionary<uint, int>();
    var lengths = new Dictionary<uint, int>();
    var used = Regex.Match(text, @"/(\S+)\s+usecmap");
    if (used.Success)
    {
        foreach (var (code, cid) in Flatten(Path.Combine(Path.GetDirectoryName(path), used.Groups[1].Value)))
            cids[code] = cid;
    }

    foreach (Match block in Regex.Matches(text, @"begincid(range|char)(.*?)endcid(?:range|char)", RegexOptions.Singleline))
    {
        var tokens = block.Groups[2].Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        var isRange = block.Groups[1].Value == "range";
        for (var at = 0; at < tokens.Length; at += isRange ? 3 : 2)
        {
            var low = uint.Parse(tokens[at].Trim('<', '>'), NumberStyles.HexNumber);
            var high = isRange ? uint.Parse(tokens[at + 1].Trim('<', '>'), NumberStyles.HexNumber) : low;
            var cid = int.Parse(tokens[at + (isRange ? 2 : 1)]);
            var length = (tokens[at].Length - 2) / 2;
            for (var code = low; ; code++)
            {
                if (lengths.TryGetValue(code, out var other) && other != length)
                    throw new InvalidDataException($"{path}: the code {code:X} is written in {other} bytes and in {length}.");
                lengths[code] = length;
                cids[code] = cid + (int)(code - low);
                if (code == high)
                    break;
            }
        }
    }

    return cids;
}

static int[] CharactersOf(string path)
{
    var text = File.ReadAllText(path, Encoding.Latin1);
    var characters = new SortedDictionary<int, int>();
    foreach (Match block in Regex.Matches(text, @"beginbf(range|char)(.*?)endbf(?:range|char)", RegexOptions.Singleline))
    {
        var tokens = Regex.Matches(block.Groups[2].Value, @"<([0-9A-Fa-f]+)>|\[|\]").Select(match => match.Value).ToList();
        var isRange = block.Groups[1].Value == "range";
        for (var at = 0; at < tokens.Count;)
        {
            var low = int.Parse(tokens[at].Trim('<', '>'), NumberStyles.HexNumber);
            if (!isRange)
            {
                characters[low] = First(tokens[at + 1], 0);
                at += 2;
                continue;
            }

            var high = int.Parse(tokens[at + 1].Trim('<', '>'), NumberStyles.HexNumber);
            if (tokens[at + 2] == "[")
            {
                var close = tokens.IndexOf("]", at);
                for (var index = at + 3; index < close; index++)
                    characters[low + index - at - 3] = First(tokens[index], 0);
                at = close + 1;
                continue;
            }

            for (var cid = low; cid <= high; cid++)
                characters[cid] = First(tokens[at + 2], cid - low);
            at += 3;
        }
    }

    var byCid = new int[characters.Keys.Max() + 1];
    foreach (var (cid, character) in characters)
        byCid[cid] = character;
    return byCid;

    // A destination is UTF-16BE, and a range adds to its last unit.
    static int First(string hex, int added)
    {
        hex = hex.Trim('<', '>');
        var units = Enumerable.Range(0, hex.Length / 4).Select(index => int.Parse(hex.AsSpan(4 * index, 4), NumberStyles.HexNumber)).ToArray();
        units[^1] += added;
        return units.Length > 1 && char.IsHighSurrogate((char)units[0]) ? char.ConvertToUtf32((char)units[0], (char)units[1]) : units[0];
    }
}

static Dictionary<uint, int> Inverse(int[] characters, bool utf16)
{
    var inverse = new Dictionary<uint, int>();
    for (var cid = 1; cid < characters.Length; cid++)
    {
        var character = characters[cid];
        if (character == 0 || (character > 0xFFFF && !utf16))
            continue;

        var code = (uint)character;
        if (character > 0xFFFF)
        {
            var pair = char.ConvertFromUtf32(character);
            code = (uint)pair[0] << 16 | pair[1];
        }

        inverse.TryAdd(code, cid);
    }

    return inverse;
}

static SortedDictionary<uint, int> Over(Dictionary<uint, int> cids, Dictionary<uint, int> under)
{
    var over = new SortedDictionary<uint, int>();
    foreach (var (code, cid) in cids)
    {
        if (!under.TryGetValue(code, out var known) || known != cid)
            over[code] = cid;
    }

    return over;
}

static byte[] OrderingPayload(int[] characters)
{
    var raw = new MemoryStream();
    WriteVarint(raw, (ulong)characters.Length);
    var expected = 0;
    foreach (var character in characters)
    {
        WriteVarint(raw, ZigZag(character - expected));
        expected = character + 1;
    }

    return Deflate(raw.ToArray());
}

static byte[] MapPayload(SortedDictionary<uint, int> cids)
{
    var runs = new List<(uint Code, int Length, int Cid)>();
    foreach (var (code, cid) in cids)
    {
        if (runs.Count > 0 && runs[^1] is var last && last.Code + (uint)last.Length == code && last.Cid + last.Length == cid)
            runs[^1] = (last.Code, last.Length + 1, last.Cid);
        else
            runs.Add((code, 1, cid));
    }

    var raw = new MemoryStream();
    WriteVarint(raw, (ulong)runs.Count);
    long nextCode = 0, nextCid = 0;
    foreach (var (code, length, cid) in runs)
    {
        WriteVarint(raw, ZigZag(code - nextCode));
        WriteVarint(raw, (ulong)(length - 1));
        WriteVarint(raw, ZigZag(cid - nextCid));
        nextCode = code + length;
        nextCid = cid + length;
    }

    return Deflate(raw.ToArray());
}

static ulong Checksum(IEnumerable<(uint Key, int Value)> pairs)
{
    var hash = 14695981039346656037UL;
    foreach (var (key, value) in pairs)
    {
        foreach (var number in new[] { key, (uint)value })
        {
            for (var shift = 0; shift < 32; shift += 8)
                hash = (hash ^ (number >> shift & 0xFF)) * 1099511628211UL;
        }
    }

    return hash;
}

static ulong ZigZag(long value) => (ulong)(value << 1 ^ value >> 63);

static void WriteVarint(Stream stream, ulong value)
{
    for (; value >= 0x80; value >>= 7)
        stream.WriteByte((byte)(value | 0x80));
    stream.WriteByte((byte)value);
}

static byte[] Deflate(byte[] raw)
{
    var deflated = new MemoryStream();
    using (var deflate = new DeflateStream(deflated, CompressionLevel.SmallestSize, leaveOpen: true))
        deflate.Write(raw);
    return deflated.ToArray();
}

internal sealed record Entry(string Name, int Kind, int Ordering, int Base, byte[] Payload)
{
    public SortedDictionary<uint, int> Read { get; init; }

    public ulong Checksum { get; init; }
}
