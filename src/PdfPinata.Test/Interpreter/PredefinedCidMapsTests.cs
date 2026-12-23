using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// The predefined CMaps and the orderings as the library reads them out of its embedded data,
/// against a checksum of each as Adobe's files state it.
/// </summary>
/// <remarks>
/// <c>tools/CidMapGenerator</c> writes both the data and <c>Assets/CidMaps/checksums.txt</c>, and
/// computes a checksum from what it parsed and not from what it wrote. So this fails when the
/// reader and the data disagree about the layout, and when one is changed without the other.
/// The classes are internal and this repository has no <c>InternalsVisibleTo</c>, so they are
/// reached by name.
/// </remarks>
public class PredefinedCidMapsTests
{
    private const BindingFlags Internal = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly Type Maps = typeof(PageRendering).Assembly.GetType("PdfPinata.Pdf.Rendering.PredefinedCidMaps", true);

    [Test]
    public void EveryCMapAndOrderingReadsBackAsAdobeStatesIt()
    {
        var expected = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Assets", "CidMaps", "checksums.txt"))
            .Select(line => line.Split(' ')).ToDictionary(parts => parts[0], parts => parts[1]);
        expected.Should().HaveCount(64, "59 CMaps of ISO 32000-1 Table 118 and five orderings");

        var read = expected.Keys.ToDictionary(name => name, name => ChecksumOf(name).ToString("X16"));

        read.Should().Equal(expected);
    }

    private static ulong ChecksumOf(string name)
    {
        if (Maps.GetMethod("CharactersOf", Internal)!.Invoke(null, [name]) is { } characters)
        {
            var count = (int)characters.GetType().GetProperty("Count", Internal)!.GetValue(characters)!;
            var of = characters.GetType().GetMethod("Of", Internal)!;
            return Checksum(Enumerable.Range(0, count).Select(cid => ((uint)cid, (int)of.Invoke(characters, [cid])!)));
        }

        var runs = Maps.GetMethod("Of", Internal)!.Invoke(null, ["/" + name])!;
        var cids = new SortedDictionary<uint, int>();
        runs.GetType().GetMethod("CopyTo", Internal)!.Invoke(runs, [cids]);
        return Checksum(cids.Select(pair => (pair.Key, pair.Value)));
    }

    // FNV-1a over each key and value in order, four bytes each, low byte first, as the generator computes it.
    private static ulong Checksum(IEnumerable<(uint Key, int Value)> pairs)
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
}
