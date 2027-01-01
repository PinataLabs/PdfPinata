using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using ICSharpCode.SharpZipLib.Zip.Compression;
using ICSharpCode.SharpZipLib.Zip.Compression.Streams;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Filters;
using TUnit.Core;

namespace PdfPinata.Test.Pdfs.Filters;

/// <summary>
/// <see cref="FlateDecode"/> keeps its <c>Deflater</c>s between streams, because one allocates about
/// 0.3 MB of tables (#714). Nothing of one stream may reach the next.
/// </summary>
public class FlateDeflaterReuseTests
{
    private static readonly FlateDecode Filter = new();

    private static readonly PdfFlateEncodeMode[] Modes =
        [PdfFlateEncodeMode.Default, PdfFlateEncodeMode.BestSpeed, PdfFlateEncodeMode.BestCompression];

    /// <summary>
    /// The lengths lie either side of the shortest match, the longest match and the 32 KB window,
    /// and the shuffle has long streams followed by short ones and every mode by every other.
    /// </summary>
    [Test]
    public void AStreamIsCompressedToTheBytesANewDeflaterGives()
    {
        var random = new Random(714);
        var streams = (
            from length in new[] { 0, 1, 2, 3, 4, 257, 258, 259, 1000, 32767, 32768, 32769, 65535, 65536, 200_000 }
            from symbols in new[] { 1, 4, 256 }
            from mode in Modes
            select (Data: Symbols(random, length, symbols), Mode: mode)).ToArray();
        random.Shuffle(streams);

        var wrong = streams
            .Where(s => !Filter.Encode(s.Data, s.Mode).SequenceEqual(WithANewDeflater(s.Data, s.Mode)))
            .Select(s => $"{s.Data.Length} bytes, {s.Mode}");

        wrong.Should().BeEmpty();
    }

    [Test]
    public void StreamsCompressedAtOnceDoNotMix()
    {
        var random = new Random(715);
        var streams = Enumerable.Range(0, 200)
            .Select(i => (Data: Symbols(random, random.Next(50_000), 8), Mode: Modes[i % Modes.Length]))
            .Select(s => (s.Data, s.Mode, Expected: WithANewDeflater(s.Data, s.Mode)))
            .ToArray();
        var wrong = new ConcurrentBag<int>();

        Parallel.For(0, streams.Length, i =>
        {
            if (!Filter.Encode(streams[i].Data, streams[i].Mode).SequenceEqual(streams[i].Expected))
                wrong.Add(i);
        });

        wrong.Should().BeEmpty();
    }

    [Test]
    public void DocumentsSavedAtOnceEachKeepTheirOwnContent()
    {
        var wrong = new ConcurrentBag<string>();

        Parallel.For(0, 32, i =>
        {
            using var file = new MemoryStream();
            var document = new PdfDocument();
            document.Options.CompressContentStreams = true;
            for (var page = 0; page < 5; page++)
            {
                using var gfx = XGraphics.FromPdfPage(document.AddPage());
                for (var line = 0; line < 50; line++)
                    gfx.DrawRectangle(XBrushes.Black, 1000 * i + page, line, 10, 10);
            }

            document.Save(file, false);
            file.Position = 0;

            var reopened = PdfPinata.Pdf.IO.PdfReader.Open(file, PdfPinata.Pdf.IO.PdfDocumentOpenMode.ReadOnly);
            for (var page = 0; page < 5; page++)
            {
                var content = Encoding.Latin1.GetString(
                    reopened.Pages[page].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue);
                var own = content.Split('\n').Count(l => l.StartsWith($"{1000 * i + page} ") && l.Contains(" re"));
                if (own != 50)
                    wrong.Add($"document {i}, page {page}: {own} of its 50 rectangles");
            }
        });

        wrong.Should().BeEmpty();
    }

    [Test]
    public void AStreamThatFailsDoesNotSpoilTheNext()
    {
        var data = Symbols(new Random(716), 5000, 8);

        for (var i = 0; i < 2 * Environment.ProcessorCount; i++)
        {
            var failing = () => Filter.Encode(null, PdfFlateEncodeMode.Default);
            failing.Should().Throw<NullReferenceException>();
            Filter.Encode(data).Should().Equal(WithANewDeflater(data, PdfFlateEncodeMode.Default));
        }
    }

    [Test]
    public void AStreamDoesNotAllocateTablesOfItsOwn()
    {
        var data = new byte[100];
        Filter.Encode(data);

        // The least of several, because another test may have every kept deflater in use.
        var least = Enumerable.Range(0, 20).Min(_ =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Filter.Encode(data);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        });

        least.Should().BeLessThan(20_000, "a new deflater allocates about 300,000 bytes");
    }

    [Test]
    public void TheDataOfAStreamIsNotKept()
    {
        var data = EncodeAndForget();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        data.Count(d => d.IsAlive).Should().Be(0, "a kept deflater must not hold what it last compressed");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> EncodeAndForget()
    {
        var references = new List<WeakReference>();
        for (var i = 0; i < 10; i++)
        {
            var data = new byte[100_000];
            Filter.Encode(data);
            references.Add(new WeakReference(data));
        }

        return references;
    }

    private static byte[] Symbols(Random random, int length, int symbols)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++)
            data[i] = (byte)random.Next(symbols);
        return data;
    }

    private static byte[] WithANewDeflater(byte[] data, PdfFlateEncodeMode mode)
    {
        var level = mode switch
        {
            PdfFlateEncodeMode.BestCompression => Deflater.BEST_COMPRESSION,
            PdfFlateEncodeMode.BestSpeed => Deflater.BEST_SPEED,
            _ => Deflater.DEFAULT_COMPRESSION
        };
        var ms = new MemoryStream();
        var zip = new DeflaterOutputStream(ms, new Deflater(level, false));
        zip.Write(data, 0, data.Length);
        zip.Finish();
        return ms.ToArray();
    }
}
