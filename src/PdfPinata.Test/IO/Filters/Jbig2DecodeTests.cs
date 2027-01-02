using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Filters;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using Pbm = PdfPinata.Test.IO.Filters.CcittFaxDecodeTests.Pbm;

namespace PdfPinata.Test.IO.Filters;

/// <summary>
/// JBIG2Decode (ISO 32000-1 7.4.7, ITU-T T.88), checked against data this library did not write
/// and bitmaps it did not decode. Under <c>Assets/Jbig2</c>, the <c>.jb2</c> files are jbig2enc's
/// encodings of the two bitmaps under <c>Assets/Ccitt</c>, <c>annex-h.jbig2</c> is the test
/// sequence of T.88 Annex H, and each <c>.pbm</c> is what jbig2dec decodes the data beside it to.
/// <c>Generate.sh</c> makes them all again.
/// </summary>
public class Jbig2DecodeTests
{
    private static readonly Pbm Scan = Pbm.Read("scan.pbm");
    private static readonly Pbm Text = Pbm.Read("text.pbm");

    [Test]
    [Arguments("generic.jb2")]
    [Arguments("generic-tpgd.jb2")]
    public void AGenericRegionDecodesToTheBitmapItWasMadeFrom(string name)
    {
        Decode(Jbig2Data.Asset(name)).Should().Equal(Scan.Bits(blackIs1: false));
    }

    [Test]
    [Arguments("g4.bin")]
    [Arguments("g4-noeob.bin")]
    public void AGenericRegionCodedAsMmrIsGroup4FacsimileData(string name)
    {
        var data = Page(Text.Width, Text.Height,
            Jbig2Data.Segment(1, Jbig2Data.ImmediateGenericRegion, Jbig2Data.Region(Text.Width, Text.Height), Jbig2Data.MmrFlags,
                CcittFaxDecodeTests.Asset(name)));

        Decode(data).Should().Equal(Text.Bits(blackIs1: false));
    }

    [Test]
    public void ARegionIsDrawnWhereItSaysOnThePageAndTheRestIsWhite()
    {
        var region = Jbig2Data.Segment(1, Jbig2Data.ImmediateGenericRegion, Jbig2Data.Region(Text.Width, Text.Height, x: 16, y: 3),
            Jbig2Data.MmrFlags, CcittFaxDecodeTests.Asset("g4.bin"));

        var page = Decode(Page(Text.Width + 16, Text.Height + 5, region));

        var rowLength = (Text.Width + 16 + 7) / 8;
        var expected = Enumerable.Repeat((byte)0xFF, rowLength * (Text.Height + 5)).ToArray();
        var text = Text.Bits(blackIs1: false);
        for (var y = 0; y < Text.Height; y++)
            Array.Copy(text, y * Text.RowLength, expected, (y + 3) * rowLength + 2, Text.RowLength);
        page.Should().Equal(expected);
    }

    [Test]
    public void APageWhoseHeightIsNotKnownIsAsHighAsItsStripes()
    {
        // 7.4.8.2: a height of 0xFFFFFFFF, and an end-of-stripe segment saying where each stripe
        // ends. Two stripes of the same bitmap, one under the other.
        var data = Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(Text.Width, null))
            .Concat(Stripe(1, 0))
            .Concat(Jbig2Data.Segment(2, Jbig2Data.EndOfStripe, Jbig2Data.UInt32((uint)Text.Height - 1)))
            .Concat(Stripe(3, Text.Height))
            .Concat(Jbig2Data.Segment(4, Jbig2Data.EndOfStripe, Jbig2Data.UInt32((uint)Text.Height * 2 - 1)))
            .ToArray();

        Decode(data).Should().Equal([.. Text.Bits(blackIs1: false), .. Text.Bits(blackIs1: false)]);

        static byte[] Stripe(int number, int y) =>
            Jbig2Data.Segment(number, Jbig2Data.ImmediateGenericRegion, Jbig2Data.Region(Text.Width, Text.Height, y: y),
                Jbig2Data.MmrFlags, CcittFaxDecodeTests.Asset("g4.bin"));
    }

    [Test]
    public void ATextRegionDrawsTheSymbolsOfTheGlobalSegments()
    {
        // jbig2enc's symbol coding: a symbol dictionary in /JBIG2Globals and a text region in the
        // image's own stream. It is lossy, so what it decodes to is what jbig2dec says it does.
        var decoded = Decode(Jbig2Data.Asset("symbol.page.jb2"), Globals(Jbig2Data.Asset("symbol.globals.jb2")));

        decoded.Should().Equal(Expected("symbol.pbm"));
    }

    [Test]
    public void TheGlobalSegmentsAreReadThroughTheirOwnFilter()
    {
        var globals = Globals(Jbig2Data.Asset("symbol.globals.jb2"));
        globals.Elements.GetDictionary("/JBIG2Globals").Stream.Zip();

        Decode(Jbig2Data.Asset("symbol.page.jb2"), globals).Should().Equal(Expected("symbol.pbm"));
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public void TwoPagesShareOneStreamOfGlobalSegments(int page)
    {
        var decoded = Decode(Jbig2Data.Asset($"pages.{page}.jb2"), Globals(Jbig2Data.Asset("pages.globals.jb2")));

        decoded.Should().Equal(Expected($"pages.{page}.pbm"));
    }

    [Test]
    public void WithoutItsGlobalSegmentsATextRegionHasNoSymbolsToDraw()
    {
        var limit = new DecodeLimit(long.MaxValue);

        var decoded = Filtering.Jbig2Decode.Decode(Jbig2Data.Asset("symbol.page.jb2"), null, limit);

        decoded.Should().OnlyContain(value => value == 0xFF);
        limit.Damaged.Should().BeTrue();
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public void TheTestSequenceOfAnnexHDecodesAsJbig2decDecodesIt(int page)
    {
        // Page 1 is coded without the arithmetic coder: symbols and text with Huffman tables, and
        // a generic region, a pattern dictionary and a halftone region as MMR. Page 2 is the same
        // things coded with it, the generic region with typical prediction. Page 3 is symbols made
        // by correcting other symbols, and a text region that corrects the ones it draws.
        var streams = Jbig2Data.Embedded(Jbig2Data.Asset("annex-h.jbig2"));
        var data = streams.TryGetValue(0, out var globals) ? [.. globals, .. streams[page]] : streams[page];

        Decode(data).Should().Equal(Expected($"annex-h.{page}.pbm"));
    }

    [Test]
    public void ALimitCutsThePageToTheRowsThatFit()
    {
        var limit = new DecodeLimit(Scan.RowLength * 10 + 5);

        var decoded = Filtering.Jbig2Decode.Decode(Jbig2Data.Asset("generic.jb2"), null, limit);

        decoded.Should().Equal(Scan.Bits(blackIs1: false).Take(Scan.RowLength * 10));
        limit.Truncated.Should().BeTrue();
    }

    [Test]
    public void DataThatStopsShortIsDecodedAsFarAsItGoes()
    {
        var whole = Jbig2Data.Asset("generic.jb2");
        var limit = new DecodeLimit(long.MaxValue);

        var decoded = Filtering.Jbig2Decode.Decode(whole[..(whole.Length / 2)], null, limit);

        decoded.Should().HaveCount(Scan.RowLength * Scan.Height);
        decoded.Take(Scan.RowLength * 100).Should().Equal(Scan.Bits(blackIs1: false).Take(Scan.RowLength * 100));
        limit.Damaged.Should().BeTrue();
    }

    [Test]
    public void DataWithNoPageCannotBeDecoded()
    {
        var decode = () => Decode([1, 2, 3]);

        decode.Should().Throw<InvalidDataException>();
    }

    [Test]
    public void APageOfMoreThanTwoToThe28thPixelsIsRefused()
    {
        var decode = () => Decode(Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(20000, 20000)));

        decode.Should().Throw<InvalidDataException>().WithMessage("*20000 by 20000*");
    }

    [Test]
    public void ARegionOfMoreThanTwoToThe28thPixelsIsLeftOutAndThePageKept()
    {
        var limit = new DecodeLimit(long.MaxValue);
        var data = Page(8, 2, Jbig2Data.Segment(1, Jbig2Data.IntermediateGenericRegion, Jbig2Data.Region(20000, 20000), Jbig2Data.ArithmeticFlags));

        var decoded = Filtering.Jbig2Decode.Decode(data, null, limit);

        decoded.Should().Equal(0xFF, 0xFF);
        limit.Damaged.Should().BeTrue();
    }

    [Test]
    public void GlobalSegmentsCodedWithJbig2DecodeThatNameThemselvesAreRefused()
    {
        // Decoding them would read their own /JBIG2Globals, which here are themselves, without end.
        var parameters = Globals(Jbig2Data.Asset("symbol.globals.jb2"));
        var globals = parameters.Elements.GetDictionary("/JBIG2Globals");
        globals.Elements.SetName("/Filter", "/JBIG2Decode");
        globals.Elements["/DecodeParms"] = parameters;

        var decode = () => Decode(Jbig2Data.Asset("symbol.page.jb2"), parameters);

        decode.Should().Throw<InvalidDataException>().WithMessage("*themselves coded with JBIG2Decode*");
    }

    [Test]
    public void GlobalSegmentsThatNameJbig2DecodeThroughAReferenceAreRefusedToo()
    {
        var parameters = Globals(Jbig2Data.Asset("symbol.globals.jb2"));
        var globals = parameters.Elements.GetDictionary("/JBIG2Globals");
        var name = new PdfNameObject(globals.Owner, "/JBIG2Decode");
        globals.Owner.Internals.AddObject(name);
        globals.Elements["/Filter"] = new PdfArray(globals.Owner, name.Reference);
        globals.Elements["/DecodeParms"] = new PdfArray(globals.Owner, parameters);

        var decode = () => Decode(Jbig2Data.Asset("symbol.page.jb2"), parameters);

        decode.Should().Throw<InvalidDataException>().WithMessage("*themselves coded with JBIG2Decode*");
    }

    [Test]
    [Arguments("/JPXDecode")]
    [Arguments("/NoSuchFilter")]
    public void GlobalSegmentsWhoseFilterIsNotDecodedAreRefusedRatherThanReadAsSegments(string filter)
    {
        var parameters = Globals(Jbig2Data.Asset("symbol.globals.jb2"));
        parameters.Elements.GetDictionary("/JBIG2Globals").Elements.SetName("/Filter", filter);

        var decode = () => Decode(Jbig2Data.Asset("symbol.page.jb2"), parameters);

        decode.Should().Throw<InvalidDataException>().WithMessage("*cannot be decoded*");
    }

    [Test]
    public void APatternDictionaryOfPatternsWiderThan128PixelsDecodes()
    {
        // 6.7.5 puts the first adaptive pixel a pattern's width to the left, and a pattern may be
        // 255 wide: further than a generic region's own adaptive pixels can reach.
        var limit = new DecodeLimit(long.MaxValue);
        var data = Page(8, 2, Jbig2Data.Segment(1, Jbig2Data.PatternDictionary, [0, 200, 4], Jbig2Data.UInt32(1)));

        Filtering.Jbig2Decode.Decode(data, null, limit).Should().Equal(0xFF, 0xFF);
        limit.Damaged.Should().BeFalse();
    }

    [Test]
    [Arguments(Jbig2Data.ImmediateGenericRegion)]
    [Arguments(Jbig2Data.ImmediateLosslessGenericRegion)]
    public void AnImmediateGenericRegionOfUnknownLengthEndsWhereItsDataDoes(int type)
    {
        // 7.2.7: the coded data ends FF AC and the rows it had follow. The second adaptive pixel,
        // at (-1, -84), is FF AC too, and is not where the data ends.
        byte[] region =
        [
            .. Jbig2Data.Region(8, 2), 0, 3, 0xFF, 0xFF, 0xAC, 2, 0xFE, 0xFE, 0xFE,
            0xFF, 0xAC, .. Jbig2Data.UInt32(2),
        ];
        byte[] header = [.. Jbig2Data.UInt32(1), (byte)type, 0, 1, .. Jbig2Data.UInt32(0xFFFFFFFF)];
        var limit = new DecodeLimit(long.MaxValue);

        var decoded = Filtering.Jbig2Decode.Decode(Page(8, 2, [.. header, .. region], Jbig2Data.Segment(2, 49)), null, limit);

        decoded.Should().HaveCount(2);
        limit.Damaged.Should().BeFalse();
    }

    [Test]
    public void TheFilterIsFoundByItsName()
    {
        Filtering.GetFilter("/JBIG2Decode").Should().BeSameAs(Filtering.Jbig2Decode);
    }

    [Test]
    public void AStreamIsUnfilteredThroughIt()
    {
        var image = new PdfDictionary(new PdfDocument());
        image.CreateStream(Jbig2Data.Asset("symbol.page.jb2"));
        image.Elements.SetName("/Filter", "/JBIG2Decode");
        image.Elements["/DecodeParms"] = Globals(Jbig2Data.Asset("symbol.globals.jb2"));

        image.Stream.UnfilteredValue.Should().Equal(Expected("symbol.pbm"));
    }

    [Test]
    public void ItDoesNotEncode()
    {
        var encode = () => Filtering.Jbig2Decode.Encode([1, 2, 3]);

        encode.Should().Throw<NotSupportedException>();
    }

    private static byte[] Decode(byte[] data, PdfDictionary parameters = null) => Filtering.Jbig2Decode.Decode(data, parameters);

    private static byte[] Page(int width, int height, params byte[][] segments) =>
        [.. Jbig2Data.Segment(0, Jbig2Data.PageInformation, Jbig2Data.Page(width, height)), .. segments.SelectMany(segment => segment)];

    /// <summary>Decode parameters whose <c>/JBIG2Globals</c> is a stream of <paramref name="segments"/>.</summary>
    internal static PdfDictionary Globals(byte[] segments)
    {
        var document = new PdfDocument();
        var globals = new PdfDictionary(document);
        globals.CreateStream(segments);
        document.Internals.AddObject(globals);

        var parameters = new PdfDictionary(document);
        parameters.Elements["/JBIG2Globals"] = globals.Reference;
        return parameters;
    }

    /// <summary>A bitmap jbig2dec decoded, as the filter answers it: black is 0.</summary>
    private static byte[] Expected(string name) => Pbm.Read(Path.Combine("..", "Jbig2", name)).Bits(blackIs1: false);
}
