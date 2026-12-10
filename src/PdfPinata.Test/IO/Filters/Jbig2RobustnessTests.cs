using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf.Filters;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO.Filters;

/// <summary>
/// JBIG2Decode handed damaged data: every file under <c>Assets/Jbig2</c> cut short, and changed a
/// few bytes at a time. Whatever the data says, decoding ends, and ends with the page as far as
/// it could be decoded or with an <see cref="InvalidDataException"/>.
/// </summary>
/// <remarks>
/// The decoder's loops are bounded by counts read from the data, and the arithmetic coder never
/// runs out of data to decode, so a mistake here is a decode that never ends, not one that
/// fails. Each test therefore runs its decodes through <see cref="Interruptibly"/> under a timeout,
/// and stops between decodes once the timeout has passed, because a timeout does not stop the work:
/// left running, it takes the processor from every test after it.
/// </remarks>
public class Jbig2RobustnessTests
{
    private const int MutationsOfEach = 8;

    /// <summary>
    /// The output each decode is held to. It cuts the page, not the work: every region is still
    /// decoded, and the budget a cap this small leaves is 2 to the 24th and 512 a byte of it.
    /// </summary>
    private const int OutputLimit = 4096;

    [Test, Timeout(600_000)]
    public async Task DataChangedAFewBytesAtATimeDecodesOrIsRefused(CancellationToken cancellationToken)
    {
        var failures = await Interruptibly.Run(() =>
        {
            var failures = new List<string>();
            var seeds = Seeds();
            for (var seed = 0; seed < seeds.Count; seed++)
            {
                var random = new Random(seed * 7919 + 1);
                for (var mutation = 0; mutation < MutationsOfEach; mutation++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Failure(Mutated(seeds[seed].Data, random)) is { } failure)
                        failures.Add($"{seeds[seed].Name}, change {mutation}: {failure}");
                }
            }

            return failures;
        });

        failures.Should().BeEmpty();
    }

    [Test, Timeout(300_000)]
    public async Task DataCutShortAtEveryByteDecodesOrIsRefused(CancellationToken cancellationToken)
    {
        var failures = await Interruptibly.Run(() =>
        {
            var failures = new List<string>();
            foreach (var (name, data) in Seeds().Where(seed => seed.Name.StartsWith("annex-h", StringComparison.Ordinal)))
            {
                for (var length = 0; length < data.Length; length++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Failure(data[..length]) is { } failure)
                        failures.Add($"{name}, cut to {length} bytes: {failure}");
                }
            }

            return failures;
        });

        failures.Should().BeEmpty();
    }

    [Test, Timeout(60_000)]
    public async Task AFewBytesCannotAskForMoreWorkThanTheBudget()
    {
        var data = Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(16384, 16384))
            .Concat(Jbig2Data.Segment(1, Jbig2Data.IntermediateGenericRegion, Jbig2Data.Region(16384, 16384), Jbig2Data.ArithmeticFlags))
            .ToArray();
        var limit = new DecodeLimit(2048);

        var decoded = await Interruptibly.Run(() => Filtering.Jbig2Decode.Decode(data, null, limit));

        decoded.Should().HaveCount(2048).And.OnlyContain(value => value == 0xFF);
        limit.Truncated.Should().BeTrue();
        limit.Damaged.Should().BeTrue();
    }

    [Test, Timeout(60_000)]
    [Arguments(1 << 28, 1)]
    [Arguments(1, 1 << 28)]
    public async Task ARegionOneRowHighOrOnePixelWideIsChargedTheMemoryItTakes(int width, int height)
    {
        // Each is 2 to the 28th pixels, within the budget by pixels. One row of 2 to the 28th
        // pixels is a gigabyte of the generic decoder's rows of a byte a pixel, and a column of
        // them a byte a row.
        var data = Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(8, 2))
            .Concat(Jbig2Data.Segment(1, Jbig2Data.IntermediateGenericRegion, Jbig2Data.Region(width, height), Jbig2Data.ArithmeticFlags))
            .ToArray();
        var limit = new DecodeLimit(long.MaxValue);

        var allocated = await Interruptibly.Run(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Filtering.Jbig2Decode.Decode(data, null, limit);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });

        allocated.Should().BeLessThan(16L << 20);
        limit.Damaged.Should().BeTrue();
    }

    [Test, Timeout(60_000)]
    [Arguments("generic")]
    [Arguments("refinement")]
    [Arguments("halftone")]
    public async Task ARegionOfNoWidthIsChargedForEveryRowItLoopsOver(string kind)
    {
        // No pixels at all, and 2 to the 28th rows, each of which the decoder starts. The halftone
        // region is a small one whose grid is no cells wide and as many high.
        const int rows = 1 << 28;
        var region = kind switch
        {
            "generic" => Jbig2Data.Segment(1, Jbig2Data.IntermediateGenericRegion, Jbig2Data.Region(0, rows), Jbig2Data.ArithmeticFlags),
            "refinement" => Jbig2Data.Segment(1, Jbig2Data.IntermediateRefinementRegion, Jbig2Data.Region(0, rows), [1]),
            _ => [.. Jbig2Data.Segment(1, Jbig2Data.PatternDictionary, [0, 1, 1, .. Jbig2Data.UInt32(0)]),
                .. Jbig2Data.SegmentReferringTo(2, Jbig2Data.IntermediateHalftoneRegion, 1, Jbig2Data.Region(8, 2),
                    [0, .. Jbig2Data.UInt32(0), .. Jbig2Data.UInt32(rows), .. Jbig2Data.UInt32(0), .. Jbig2Data.UInt32(0), 1, 0, 0, 0])],
        };
        var data = Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(8, 2)).Concat(region).ToArray();
        var limit = new DecodeLimit(long.MaxValue);

        var elapsed = await Interruptibly.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Filtering.Jbig2Decode.Decode(data, null, limit);
            return clock.Elapsed;
        });

        limit.Damaged.Should().BeTrue();
        elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Test, Timeout(60_000)]
    public async Task SymbolDictionariesOfNoSymbolsAreChargedTheContextsTheyKeep()
    {
        // Each dictionary is 29 bytes, codes nothing and keeps its template 0 contexts for the
        // next to go on from: 72 KiB. 4096 of them would keep 288 MiB.
        byte[] empty = [0x02, 0x00, 3, unchecked((byte)-1), unchecked((byte)-3), unchecked((byte)-1), 2, unchecked((byte)-2), unchecked((byte)-2),
            unchecked((byte)-2), .. Jbig2Data.UInt32(0), .. Jbig2Data.UInt32(0)];
        var data = Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(8, 2))
            .Concat(Enumerable.Range(1, 4096).SelectMany(number => Jbig2Data.Segment(number, Jbig2Data.SymbolDictionary, empty)))
            .ToArray();
        var limit = new DecodeLimit(long.MaxValue);

        var allocated = await Interruptibly.Run(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Filtering.Jbig2Decode.Decode(data, null, limit);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });

        allocated.Should().BeLessThan(160L << 20);
        limit.Damaged.Should().BeTrue();
    }

    [Test, Timeout(60_000)]
    public async Task ACodeTableIsChargedTheLinesItHolds()
    {
        // Prefixes and ranges of one bit each, from 0 up to 2 to the 31st: a line every two bits
        // of the data, four million of them in a megabyte, 24 bytes each.
        byte[] table = [0, .. Jbig2Data.UInt32(0), .. Jbig2Data.UInt32(int.MaxValue), .. new byte[1 << 20]];
        var data = Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(8, 2))
            .Concat(Jbig2Data.Segment(1, Jbig2Data.Tables, table))
            .ToArray();
        var limit = new DecodeLimit(2048);

        var allocated = await Interruptibly.Run(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Filtering.Jbig2Decode.Decode(data, null, limit);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });

        allocated.Should().BeLessThan(16L << 20);
        limit.Damaged.Should().BeTrue();
    }

    /// <summary>What decoding threw that it may not throw, or null.</summary>
    private static string Failure(byte[] data)
    {
        try
        {
            Filtering.Jbig2Decode.Decode(data, null, new DecodeLimit(OutputLimit));
            return null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    /// <summary>
    /// Every stream a PDF could embed from the files under <c>Assets/Jbig2</c>, each with the
    /// global segments it needs in front of it, which is the same data to the decoder.
    /// </summary>
    private static List<(string Name, byte[] Data)> Seeds()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Jbig2");
        var seeds = new List<(string, byte[])>
        {
            ("generic.jb2", Jbig2Data.Asset("generic.jb2")),
            ("generic-tpgd.jb2", Jbig2Data.Asset("generic-tpgd.jb2")),
            ("symbol", [.. Jbig2Data.Asset("symbol.globals.jb2"), .. Jbig2Data.Asset("symbol.page.jb2")]),
            ("pages.1", [.. Jbig2Data.Asset("pages.globals.jb2"), .. Jbig2Data.Asset("pages.1.jb2")]),
        };

        foreach (var file in Directory.GetFiles(folder, "*.jbig2", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var streams = Jbig2Data.Embedded(File.ReadAllBytes(file));
            var globals = streams.GetValueOrDefault(0, []);
            foreach (var (page, stream) in streams.Where(stream => stream.Key != 0))
                seeds.Add(($"{Path.GetFileName(file)} page {page}", [.. globals, .. stream]));
        }

        return seeds;
    }

    /// <summary>The data with one to three changes: a byte set or a bit flipped, a number overwritten, a stretch removed or repeated, or the end cut off.</summary>
    private static byte[] Mutated(byte[] seed, Random random)
    {
        ReadOnlySpan<uint> numbers = [0, 1, 0x7F, 0x80, 0xFF, 0x100, 0xFFFF, 0x10000, 4096, 16384, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFE, 0xFFFFFFFF];
        var data = (byte[])seed.Clone();
        for (var changes = random.Next(1, 4); changes > 0 && data.Length > 4; changes--)
        {
            var at = random.Next(data.Length - 3);
            var end = Math.Min(data.Length, at + random.Next(1, 40));
            switch (random.Next(6))
            {
                case 0:
                    data[at] = (byte)random.Next(256);
                    break;
                case 1:
                    data[at] ^= (byte)(1 << random.Next(8));
                    break;
                case 2:
                    Jbig2Data.UInt32(numbers[random.Next(numbers.Length)]).CopyTo(data, at);
                    break;
                case 3:
                    data = data[..at];
                    break;
                case 4:
                    data = [.. data[..at], .. data[end..]];
                    break;
                default:
                    data = [.. data[..end], .. data[at..end], .. data[end..]];
                    break;
            }
        }

        return data;
    }
}
