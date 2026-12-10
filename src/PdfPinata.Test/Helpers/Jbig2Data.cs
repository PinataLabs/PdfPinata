using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PdfPinata.Test.Helpers;

/// <summary>
/// JBIG2 data for tests: the files under <c>Assets/Jbig2</c>, segments written by hand as ITU-T
/// T.88 7.2 lays them out, and a JBIG2 file cut into the streams a PDF would embed.
/// </summary>
internal static class Jbig2Data
{
    internal const int PageInformation = 48;
    internal const int EndOfStripe = 50;
    internal const int IntermediateGenericRegion = 36;
    internal const int ImmediateGenericRegion = 38;
    internal const int ImmediateLosslessGenericRegion = 39;
    internal const int SymbolDictionary = 0;
    internal const int PatternDictionary = 16;
    internal const int IntermediateHalftoneRegion = 20;
    internal const int IntermediateRefinementRegion = 40;
    internal const int Tables = 53;

    internal static byte[] Asset(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Jbig2", name));

    /// <summary>A segment of page 1 that refers to no other.</summary>
    internal static byte[] Segment(int number, int type, params byte[][] data)
    {
        var body = data.SelectMany(part => part).ToArray();
        return [.. UInt32((uint)number), (byte)type, 0, 1, .. UInt32((uint)body.Length), .. body];
    }

    /// <summary>A segment of page 1 that refers to segment <paramref name="referred"/>, which is at most 256.</summary>
    internal static byte[] SegmentReferringTo(int number, int type, int referred, params byte[][] data)
    {
        var body = data.SelectMany(part => part).ToArray();
        return [.. UInt32((uint)number), (byte)type, 1 << 5, (byte)referred, 1, .. UInt32((uint)body.Length), .. body];
    }

    /// <summary>The data of a page information segment for a page with no stripes, 7.4.8; a height of null is one not known yet.</summary>
    internal static byte[] Page(int width, int? height) =>
        [.. UInt32((uint)width), .. UInt32(height is { } known ? (uint)known : 0xFFFFFFFF), .. UInt32(0), .. UInt32(0), 0, 0, 0];

    /// <summary>The start of a region segment's data, 7.4.1: where the region is, combined with OR.</summary>
    internal static byte[] Region(int width, int height, int x = 0, int y = 0) =>
        [.. UInt32((uint)width), .. UInt32((uint)height), .. UInt32((uint)x), .. UInt32((uint)y), 0];

    /// <summary>The flags of a generic region coded as MMR, 7.4.6.2, which is followed by T.6 data.</summary>
    internal static byte[] MmrFlags => [1];

    /// <summary>
    /// The flags of a generic region coded with the arithmetic coder and template 0, and its four
    /// adaptive pixels where T.88 Figure 3 puts them. Any data after it decodes, and none does too.
    /// </summary>
    internal static byte[] ArithmeticFlags => [0, 3, unchecked((byte)-1), unchecked((byte)-3), unchecked((byte)-1), 2, unchecked((byte)-2), unchecked((byte)-2), unchecked((byte)-2)];

    internal static byte[] UInt32(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    /// <summary>
    /// Cuts a JBIG2 file (Annex D.1 or D.2) into the streams a PDF embeds: the segments of each
    /// page under its number, and those that belong to no page, the global segments, under 0.
    /// </summary>
    internal static SortedDictionary<int, byte[]> Embedded(byte[] file)
    {
        // The header: an eight byte signature, flags, and the number of pages unless bit 1 says it
        // is not known. Bit 0 set is the sequential organisation, each segment's data after its
        // header; clear is the random-access one, every header and then every segment's data.
        var isSequential = (file[8] & 1) != 0;
        var at = (file[8] & 2) != 0 ? 9 : 13;

        var streams = new SortedDictionary<int, List<byte>>();
        var headers = new List<(byte[] Header, int Page, int Length)>();
        while (at < file.Length)
        {
            var start = at;
            var number = ReadUInt32(file, at);
            var flags = file[at + 4];
            at += 5;

            long referred = file[at] >> 5;
            if (referred == 7)
            {
                referred = ReadUInt32(file, at) & 0x1FFFFFFF;
                at += 4 + (int)((referred + 8) / 8);
            }
            else
            {
                at++;
            }

            at += (int)referred * (number <= 256 ? 1 : number <= 65536 ? 2 : 4);
            var page = (flags & 0x40) != 0 ? (int)ReadUInt32(file, at) : file[at];
            at += (flags & 0x40) != 0 ? 4 : 1;
            var length = (int)ReadUInt32(file, at);
            at += 4;

            var header = file[start..at];
            if (isSequential)
            {
                // 7.2.7: a generic region may leave its length out, and then ends four bytes
                // after the two that end its data, which are 00 00 for MMR and FF AC otherwise.
                if (length == -1)
                {
                    var isMmr = (file[at + 17] & 1) != 0;
                    var end = at + 18;
                    while (file[end] != (isMmr ? 0x00 : 0xFF) || file[end + 1] != (isMmr ? 0x00 : 0xAC))
                        end++;
                    length = end + 6 - at;
                }

                Stream(page).AddRange(header);
                Stream(page).AddRange(file.AsSpan(at, length).ToArray());
                at += length;
            }
            else
            {
                headers.Add((header, page, length));
                if ((flags & 0x3F) == 51)
                    break;
            }
        }

        foreach (var (header, page, length) in headers)
        {
            Stream(page).AddRange(header);
            Stream(page).AddRange(file.AsSpan(at, length).ToArray());
            at += length;
        }

        return new SortedDictionary<int, byte[]>(streams.ToDictionary(stream => stream.Key, stream => stream.Value.ToArray()));

        List<byte> Stream(int page) => streams.TryGetValue(page, out var stream) ? stream : streams[page] = [];
    }

    private static uint ReadUInt32(byte[] data, int at) =>
        (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);
}
