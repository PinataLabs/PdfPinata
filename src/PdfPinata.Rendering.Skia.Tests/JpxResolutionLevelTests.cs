using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Test.Helpers;
using PinataLabs.ImagePastel;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// How far <see cref="JpxDecoder"/> reduces an image whose tiles and components decompose a
/// different number of levels: by the fewest any of them has, whichever header says so.
/// </summary>
/// <remarks>
/// All but one of the codestreams are written here, 32 by 32 samples whose tile-parts hold no packets, so each
/// decodes to flat grey and only its size says what was asked of the decoder. A reduction the
/// decoder refuses is tried again with none, so an image 32 wide was decoded at full size.
/// </remarks>
public class JpxResolutionLevelTests
{
    private const int Size = 32;
    private const int Deepest = 5;

    // ITU-T T.800 A.6.1 and A.6.2: a tile-part's COC, then its COD, then the main header's COC,
    // then its COD. Null leaves the marker out. Each pair of neighbours is told apart both ways,
    // since taking the lowest of them all would be right only half the time.
    [Test]
    [Arguments(3, null, null, null, 3)]
    [Arguments(3, 1, null, null, 1)]
    [Arguments(1, 3, null, null, 3)]
    [Arguments(3, null, 1, null, 1)]
    [Arguments(1, null, 3, null, 3)]
    [Arguments(5, 3, 1, null, 1)]
    [Arguments(5, 1, 3, null, 3)]
    [Arguments(5, 5, 3, 1, 1)]
    [Arguments(5, 5, 1, 3, 3)]
    [Arguments(3, null, null, 1, 1)]
    [Arguments(1, null, null, 3, 3)]
    [Arguments(5, null, 0, null, 0)]
    public void TheLevelsAreTheOnesTheInnermostHeaderGives(int mainCod, int? mainCoc, int? tileCod, int? tileCoc, int levels)
    {
        var codestream = Codestream(1, Coding(mainCod, (0, mainCoc)), TilePart(0, Coding(tileCod, (0, tileCoc))));

        WidthOf(codestream).Should().Be(Size >> levels);
    }

    [Test]
    public void TheComponentOfTheFewestLevelsLimitsTheImage()
    {
        WidthOf(Codestream(3, Coding(3), TilePart(0, Coding(null, (1, 2))))).Should().Be(Size >> 2);
        WidthOf(Codestream(3, Coding(1), TilePart(0, Coding(null, (0, 3), (2, 3))))).Should().Be(Size >> 1);
        WidthOf(Codestream(3, Coding(1), TilePart(0, Coding(null, (0, 3), (1, 2), (2, 3))))).Should().Be(Size >> 2);
        WidthOf(Codestream(3, Coding(4, (1, 2)), TilePart(0, Coding(null, (1, 3))))).Should().Be(Size >> 3);
    }

    // From 257 components on, a COC names its component in two bytes.
    [Test]
    public void AComponentPastTheFirst256IsNamedInTwoBytes()
    {
        byte[] coc = [0xFF, 0x53, .. Two(10), .. Two(256), 0, 1, 4, 4, 0, 1];

        WidthOf(Codestream(257, Coding(3), TilePart(0, coc))).Should().Be(Size >> 1);
        WidthOf(Codestream(257, [.. Coding(3), .. coc], TilePart(0, []))).Should().Be(Size >> 1);
    }

    [Test]
    public void TheTileOfTheFewestLevelsLimitsTheImage()
    {
        WidthOf(Codestream(1, Coding(3), TilePart(0, []), TilePart(1, Coding(2)), TilePart(2, Coding(1)), TilePart(3, [])))
            .Should().Be(Size >> 1);
        WidthOf(Codestream(1, Coding(1), TilePart(0, Coding(3)), TilePart(1, Coding(2)), TilePart(2, Coding(3)), TilePart(3, Coding(3))))
            .Should().Be(Size >> 2, "no tile takes the main header's one level");
    }

    // The decoder reads a tile's parameters out of all its tile-parts, so a later one that says
    // nothing leaves what the first said.
    [Test]
    public void ATilesLaterTilePartKeepsWhatItsFirstSaid()
    {
        WidthOf(Codestream(1, Coding(1), TilePart(0, Coding(3)), TilePart(0, []))).Should().Be(Size >> 3);
        WidthOf(Codestream(1, Coding(3), TilePart(0, []), TilePart(0, Coding(1)))).Should().Be(Size >> 1);
    }

    // T.800 A.4.2: a Psot of 0 is a tile-part that runs to the end of the codestream.
    [Test]
    public void ATilePartOfNoStatedLengthRunsToTheEndOfTheCodestream()
    {
        WidthOf(Codestream(1, Coding(3), TilePart(0, []), TilePart(1, Coding(1), length: 0))).Should().Be(Size >> 1);
    }

    [Test]
    public void OtherMarkersOfATilePartHeaderArePassedOver()
    {
        byte[] comment = [0xFF, 0x64, 0, 6, 0, 1, 0xFF, 0x52];
        byte[] alone = [0xFF, 0x30];

        WidthOf(Codestream(1, Coding(3), TilePart(0, [.. comment, .. alone, .. Coding(1)]))).Should().Be(Size >> 1);
    }

    // T.800 ends a codestream with an EOC. In this JP2 file it is missing and another box follows, so
    // the tile-parts do not end as they should and what they say is not relied on. The main header's
    // two levels are asked for and refused, and the image is decoded again at full size.
    [Test]
    public void WhereTheTilePartsCannotBeReadARefusedReductionIsDecodedAgainAtFullSize()
    {
        byte[] imageHeader = [.. Four(Size), .. Four(Size), .. Two(3), 7, 7, 0, 0];
        byte[] srgb = [1, 0, 0, .. Four(16)];
        byte[] file =
        [
            .. Box("jP  ", [0x0D, 0x0A, 0x87, 0x0A]),
            .. Box("ftyp", [.. "jp2 "u8, .. Four(0), .. "jp2 "u8]),
            .. Box("jp2h", [.. Box("ihdr", imageHeader), .. Box("colr", srgb)]),
            .. Box("jp2c", Asset("fewer-levels-in-tile.j2k")[..^2]),
            .. Box("free", new byte[4])
        ];

        var image = JpxDecoder.Default.Decode(file, new PageJpxRequest(2, 1 << 20));

        image.Width.Should().Be(Size);
        image.Components[0].Samples.Span[1].Should().Be(8, "red rises by 8 a column");
    }

    // Every byte of the headers set to each of these, and the data cut at every length: a length of
    // zero, one that runs backwards and one past the end are all among them.
    [Test, Timeout(60_000)]
    public async Task ADamagedHeaderIsReadToAnEndAndRefusedOnlyByTheDecoder()
    {
        byte[] whole = Codestream(3, Coding(3, (1, 2)), TilePart(0, Coding(2, (0, 1))), TilePart(1, []), TilePart(2, Coding(1), length: 0));

        var failures = await Interruptibly.Run(() => Damaged(whole).Select(Failure).Where(failure => failure != null).Distinct().ToList());

        failures.Should().BeEmpty();
    }

    private static IEnumerable<byte[]> Damaged(byte[] whole)
    {
        for (var length = 0; length < whole.Length; length++)
            yield return whole[..length];

        // The image's own size and tile grid are left alone, or the decoder allocates for them.
        for (var at = SizeSegmentEnd; at < whole.Length; at++)
        {
            foreach (var value in new byte[] { 0x00, 0x01, 0x02, 0x7F, 0x80, 0x90, 0x93, 0xFE, 0xFF })
            {
                var damaged = (byte[])whole.Clone();
                damaged[at] = value;
                yield return damaged;
            }
        }
    }

    /// <summary>What a decode threw that the decoder does not say it throws, or null.</summary>
    private static string Failure(byte[] data)
    {
        try
        {
            JpxDecoder.Default.Decode(data, new PageJpxRequest(Deepest, 1 << 20));
            return null;
        }
        catch (Exception exception) when (exception is InvalidImageContentException or NotSupportedException)
        {
            return null;
        }
        catch (Exception exception)
        {
            return exception.ToString();
        }
    }

    private static int WidthOf(byte[] codestream)
    {
        var image = JpxDecoder.Default.Decode(codestream, new PageJpxRequest(Deepest, 1 << 20));
        image.Height.Should().Be(image.Width);
        return image.Width;
    }

    // SOC, then SIZ of three components.
    private const int SizeSegmentEnd = 2 + 2 + 38 + 3 * 3;

    /// <summary>A codestream of 32 by 32 samples in tiles of 16 by 16, each component of 8 bits.</summary>
    private static byte[] Codestream(int components, byte[] mainCoding, params byte[][] tileParts)
    {
        List<byte> codestream =
        [
            0xFF, 0x4F, 0xFF, 0x51, .. Two(38 + 3 * components), 0, 0,
            .. Four(Size), .. Four(Size), .. Four(0), .. Four(0),
            .. Four(Size / 2), .. Four(Size / 2), .. Four(0), .. Four(0), .. Two(components)
        ];
        for (var component = 0; component < components; component++)
            codestream.AddRange([7, 1, 1]);
        codestream.AddRange(mainCoding);
        // One exponent for each sub-band of the deepest decomposition used here, with no quantization.
        codestream.AddRange([0xFF, 0x5C, .. Two(3 + 3 * Deepest + 1), 0x40, .. Enumerable.Repeat((byte)0x48, 3 * Deepest + 1)]);
        foreach (var tilePart in tileParts)
            codestream.AddRange(tilePart);
        codestream.AddRange([0xFF, 0xD9]);
        return [.. codestream];
    }

    /// <summary>A COD and a COC for each component named, each left out where it has no levels.</summary>
    private static byte[] Coding(int? all, params (int Component, int? Levels)[] components)
    {
        List<byte> segments = [];
        if (all is { } levels)
            segments.AddRange([0xFF, 0x52, 0, 12, 0, 0, 0, 1, 0, (byte)levels, 4, 4, 0, 1]);
        foreach (var (component, own) in components)
        {
            if (own is { } fewer)
                segments.AddRange([0xFF, 0x53, .. Two(9), (byte)component, 0, (byte)fewer, 4, 4, 0, 1]);
        }

        return [.. segments];
    }

    /// <summary>A tile-part of a header and no packets, whose Psot is its true length unless another is given.</summary>
    private static byte[] TilePart(int tile, byte[] header, int? length = null) =>
    [
        0xFF, 0x90, 0, 10, .. Two(tile), .. Four(length ?? 14 + header.Length), 0, 0, .. header, 0xFF, 0x93
    ];

    private static byte[] Box(string kind, byte[] content) =>
        [.. Four(8 + content.Length), .. System.Text.Encoding.ASCII.GetBytes(kind), .. content];

    private static byte[] Two(int value) => [(byte)(value >> 8), (byte)value];

    private static byte[] Four(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static byte[] Asset(string name)
    {
        using var stream = typeof(JpxResolutionLevelTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No asset " + name);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
