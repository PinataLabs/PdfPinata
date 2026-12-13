using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The layout of <c>cid-maps.bin</c>, written by <c>tools/CidMapGenerator</c> and read by
/// <see cref="PredefinedCidMaps"/>. The generator compiles this file by link, so the two cannot
/// disagree about it. <c>tools/CidMapGenerator/README.md</c> describes the layout in prose.
/// </summary>
/// <remarks>
/// The writing half is compiled into the generator alone, where <c>CID_MAP_GENERATOR</c> is
/// defined, so the library carries none of it.
/// </remarks>
internal static class CidMapCodec
{
    /// <summary>What a map is written over: nothing, the inverse of its ordering in UCS-2 or in UTF-16, or the entry of this index less <see cref="FirstMapBase"/>.</summary>
    internal const int OverNothing = 0, OverInverseOfBmp = 1, OverInverseOfUtf16 = 2, FirstMapBase = 3;

    private const byte Version = 1;

    private static ReadOnlySpan<byte> Magic => "PCID"u8;

    /// <summary>
    /// An entry of the directory: an ordering, or a CMap with the index of its ordering's entry and
    /// what it is written over, and where its deflated payload lies in the file.
    /// </summary>
    internal readonly record struct DirectoryEntry(string Name, bool IsMap, int Ordering, int Base, int Offset, int Length);

    internal static DirectoryEntry[] ReadDirectory(byte[] file)
    {
        if (file.Length < Magic.Length + 1 || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic) || file[Magic.Length] != Version)
            throw new InvalidDataException($"The CID map data is not version {Version} of its layout.");

        var at = Magic.Length + 1;
        var entries = new DirectoryEntry[ReadVarint(file, ref at)];
        for (var index = 0; index < entries.Length; index++)
        {
            var name = System.Text.Encoding.ASCII.GetString(file, at + 1, file[at]);
            at += 1 + file[at];
            var isMap = file[at++] == 1;
            var ordering = (int)ReadVarint(file, ref at);
            var under = (int)ReadVarint(file, ref at);
            entries[index] = new DirectoryEntry(name, isMap, ordering, under, 0, (int)ReadVarint(file, ref at));
        }

        for (var index = 0; index < entries.Length; index++)
        {
            entries[index] = entries[index] with { Offset = at };
            at += entries[index].Length;
        }

        return entries;
    }

    /// <summary>The character of each CID from 0, each the difference from one more than the character before, zigzag-coded.</summary>
    internal static int[] ReadOrdering(byte[] file, DirectoryEntry entry)
    {
        var raw = Inflate(file, entry);
        var at = 0;
        var characters = new int[ReadVarint(raw, ref at)];
        long expected = 0;
        for (var cid = 0; cid < characters.Length; cid++)
        {
            characters[cid] = (int)(expected + UnZigZag(ReadVarint(raw, ref at)));
            expected = characters[cid] + 1;
        }

        return characters;
    }

    /// <summary>A map's own runs, laid over whatever <paramref name="cids"/> already holds.</summary>
    internal static void ReadMap(byte[] file, DirectoryEntry entry, SortedDictionary<uint, int> cids)
    {
        var raw = Inflate(file, entry);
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
    }

    /// <summary>
    /// The CMap an ordering's characters imply, added where <paramref name="cids"/> has no entry:
    /// each character's code, in UCS-2 or UTF-16, to the lowest CID that stands for it. A
    /// <c>Uni*</c> CMap is written as what it adds to this.
    /// </summary>
    internal static void AddInverse(ReadOnlySpan<int> characters, bool utf16, IDictionary<uint, int> cids)
    {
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

            if (!cids.ContainsKey(code))
                cids.Add(code, cid);
        }
    }

    private static byte[] Inflate(byte[] file, DirectoryEntry entry)
    {
        using var source = new MemoryStream(file, entry.Offset, entry.Length);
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

#if CID_MAP_GENERATOR
    internal static void WriteFile(Stream file, IReadOnlyList<(string Name, bool IsMap, int Ordering, int Base, byte[] Payload)> entries)
    {
        file.Write(Magic);
        file.WriteByte(Version);
        WriteVarint(file, (ulong)entries.Count);
        foreach (var entry in entries)
        {
            file.WriteByte((byte)entry.Name.Length);
            file.Write(System.Text.Encoding.ASCII.GetBytes(entry.Name));
            file.WriteByte(entry.IsMap ? (byte)1 : (byte)0);
            WriteVarint(file, (ulong)entry.Ordering);
            WriteVarint(file, (ulong)entry.Base);
            WriteVarint(file, (ulong)entry.Payload.Length);
        }

        foreach (var entry in entries)
            file.Write(entry.Payload);
    }

    internal static byte[] WriteOrdering(int[] characters)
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

    /// <summary>Runs of consecutive codes mapped to consecutive CIDs, each as how far it starts past the run before, its length less one, and how far its CID is past where the run before would have gone on to.</summary>
    internal static byte[] WriteMap(SortedDictionary<uint, int> cids)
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

    private static ulong ZigZag(long value) => (ulong)(value << 1 ^ value >> 63);

    private static void WriteVarint(Stream stream, ulong value)
    {
        for (; value >= 0x80; value >>= 7)
            stream.WriteByte((byte)(value | 0x80));
        stream.WriteByte((byte)value);
    }

    private static byte[] Deflate(byte[] raw)
    {
        var deflated = new MemoryStream();
        using (var deflate = new DeflateStream(deflated, CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(raw);
        return deflated.ToArray();
    }
#endif
}
