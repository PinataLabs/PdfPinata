using System;
using System.Collections.Generic;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>What a JBIG2 image decoded to.</summary>
/// <param name="Width">The pixels in a row.</param>
/// <param name="PageWidth">The pixels in a row of the page the data holds, which the rows were cut or padded from to make <paramref name="Width"/>.</param>
/// <param name="Height">The rows decoded.</param>
/// <param name="Data">
/// The rows, 1 bit a pixel, each padded to a whole byte, with black as 0, which is what
/// ISO 32000-1 7.4.7 has the filter produce.
/// </param>
/// <param name="Problem">What was wrong with the data, in sentences; or null where nothing was.</param>
/// <param name="Truncated">Whether the page has more rows than the limit on the output let through.</param>
internal sealed record Jbig2Result(int Width, int PageWidth, int Height, byte[] Data, string Problem, bool Truncated);

/// <summary>
/// The limits one JBIG2 image is decoded within, and what was found wrong with it on the way.
/// </summary>
/// <remarks>
/// The arithmetic coder never runs out of data, so a few bytes can ask for any amount of work.
/// Every bitmap decoded and every symbol drawn is charged to one budget, a unit a pixel, and the
/// image is given up where it is spent. A bitmap is charged the bits it holds, whole bytes a row,
/// a byte more a row for the work of starting it, and 40 a pixel of its width for the five rows of
/// a byte a pixel the refinement region decoder works in, three of which the generic region decoder
/// uses, so that a bitmap one pixel wide, one row high or of no width costs what it allocates and loops over. The budget is 2 to the 30th, four of the largest bitmaps,
/// and less for an image whose output is capped: 2 to the 24th and 64 for each pixel the cap
/// lets through, so that an image of a few pixels cannot ask for the work of a page.
/// </remarks>
internal sealed class Jbig2Budget
{
    /// <summary>The most pixels a page, a region or a symbol has: 2 to the 28th, which is 32 MiB of them.</summary>
    internal const long MaximumPixels = 1L << 28;

    /// <summary>The most symbols a dictionary or a text region has.</summary>
    internal const int MaximumSymbols = 1 << 20;

    /// <summary>What a symbol costs beyond its pixels, so that symbols of no size are not free.</summary>
    internal const long SymbolCost = 64;

    /// <summary>
    /// What a row of a bitmap costs beyond its pixels: every decoder starts each row whatever its
    /// width, so that a bitmap of no width and 2 to the 28th rows is not free to decode.
    /// </summary>
    internal const long RowCost = 8;

    /// <summary>What drawing a symbol or a pattern costs beyond its pixels.</summary>
    internal const long PlacementCost = 16;

    /// <summary>
    /// What a segment kept for later segments to refer to costs beyond what it holds: its object
    /// and its entry, about 128 bytes, so that segments holding nothing are not free to keep.
    /// </summary>
    internal const long SegmentCost = 1024;

    private long _remaining;
    private readonly List<string> _problems = [];

    /// <summary>A budget for an image whose output is at most <paramref name="maximumLength"/> bytes.</summary>
    internal Jbig2Budget(long maximumLength) =>
        _remaining = Math.Min(1L << 30, (1L << 24) + 512 * Math.Min(maximumLength, 1L << 21));

    internal string Problem => _problems.Count == 0 ? null : string.Join(" ", _problems);

    /// <summary>Records something wrong with the data that decoding went on past. Only the first few are kept.</summary>
    internal void Note(string problem)
    {
        if (_problems.Count < 4 && !_problems.Contains(problem))
            _problems.Add(problem);
    }

    internal void Charge(long units)
    {
        if (units < 0 || units > _remaining)
            throw new InvalidDataException("JBIG2 data asks for more work than is done for one image.");
        _remaining -= units;
    }

    /// <summary>The contexts the arithmetic coder learns in, a byte each, charged the bits they take.</summary>
    internal byte[] NewContexts(int count)
    {
        Charge(count * 8L);
        return new byte[count];
    }

    internal Jbig2Bitmap NewBitmap(long width, long height)
    {
        if (width < 0 || height < 0 || width > MaximumPixels || height > MaximumPixels || width * height > MaximumPixels)
            throw new InvalidDataException($"JBIG2 data holds a bitmap of {width} by {height} pixels, which is past the {MaximumPixels} decoded.");
        Charge(((width + 7) / 8 * 8 + RowCost) * height + 40 * width + SymbolCost);
        return new Jbig2Bitmap((int)width, (int)height);
    }
}

/// <summary>The segment types of ITU-T T.88 7.3 that are decoded. A segment of any other type is stepped over.</summary>
internal enum Jbig2SegmentType
{
    SymbolDictionary = 0,
    IntermediateTextRegion = 4,
    ImmediateTextRegion = 6,
    ImmediateLosslessTextRegion = 7,
    PatternDictionary = 16,
    IntermediateHalftoneRegion = 20,
    ImmediateHalftoneRegion = 22,
    ImmediateLosslessHalftoneRegion = 23,
    IntermediateGenericRegion = 36,
    ImmediateGenericRegion = 38,
    ImmediateLosslessGenericRegion = 39,
    IntermediateRefinementRegion = 40,
    ImmediateRefinementRegion = 42,
    ImmediateLosslessRefinementRegion = 43,
    PageInformation = 48,
    EndOfPage = 49,
    EndOfStripe = 50,
    EndOfFile = 51,
    Tables = 53,
}

/// <summary>
/// Decodes a JBIG2 image as PDF embeds it (ITU-T T.88 Annex D.3, ISO 32000-1 7.4.7): the segments
/// of one page with no file header, after those of the global segments stream if there is one.
/// </summary>
internal sealed class Jbig2Decoder
{
    private const uint UnknownLength = 0xFFFFFFFF;

    /// <summary>The bytes of the region information a region segment's data begins with: 7.4.1.</summary>
    private const int RegionInfoLength = 17;

    private readonly Jbig2Budget _budget;
    private readonly Dictionary<uint, object> _segments = [];
    private readonly long _maximumLength;
    private readonly int _width;

    private Jbig2Bitmap _page;
    private bool _isHeightKnown;
    private bool _isPageBlack;
    private bool _isTruncated;
    private bool _isFinished;

    private Jbig2Decoder(long maximumLength, int width)
    {
        _maximumLength = maximumLength;
        _width = width;
        _budget = new Jbig2Budget(maximumLength);
    }

    /// <summary>Where a region goes on the page and how: 7.4.1.</summary>
    private readonly record struct RegionInfo(long Width, long Height, long X, long Y, Jbig2Combination Combination);

    private readonly record struct Segment(uint Number, Jbig2SegmentType Type, uint[] Referred, int Start, int End, bool IsLengthUnknown = false);

    /// <summary>
    /// Decodes the page <paramref name="data"/> holds. Damage is decoded as far as it goes and
    /// said in the result.
    /// </summary>
    /// <param name="data">The segments of the page.</param>
    /// <param name="globals">The global segments, or null.</param>
    /// <param name="maximumLength">The most bytes the result may be; rows past it are left out.</param>
    /// <param name="width">
    /// The pixels in a row of the result, each row of the page cut to it or padded with white; or
    /// 0 for the page's own width.
    /// </param>
    /// <exception cref="InvalidDataException">The data holds no page that can be decoded at all.</exception>
    internal static Jbig2Result Decode(byte[] data, byte[] globals, long maximumLength = long.MaxValue, int width = 0)
    {
        var decoder = new Jbig2Decoder(maximumLength, width);
        try
        {
            if (globals != null)
                decoder.ReadSegments(globals);
            decoder.ReadSegments(data);
        }
        catch (InvalidDataException ex)
        {
            decoder._budget.Note(ex.Message);
        }

        var page = decoder._page ?? throw new InvalidDataException(decoder._budget.Problem ?? "JBIG2 data holds no page.");
        var output = width == 0 || width == page.Width ? page : page.Extract(0, 0, width, page.Height);
        var pixels = output.Data.AsSpan(0, output.Stride * output.Height).ToArray();
        for (var index = 0; index < pixels.Length; index++)
            pixels[index] = (byte)~pixels[index];
        return new Jbig2Result(output.Width, page.Width, output.Height, pixels, decoder._budget.Problem, decoder._isTruncated);
    }

    internal static uint ReadUInt32(byte[] data, int at) =>
        (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);

    private void ReadSegments(byte[] data)
    {
        var at = 0;
        while (at < data.Length && !_isFinished)
        {
            var segment = ReadHeader(data, ref at);
            Process(data, segment);
        }
    }

    /// <summary>Reads a segment header, 7.2, and steps over the segment's data.</summary>
    private Segment ReadHeader(byte[] data, ref int at)
    {
        var reader = new Jbig2BitReader(data, at, data.Length);
        var number = reader.ReadBits(32);
        var flags = (int)reader.ReadBits(8);

        // 7.2.4: up to four segments are counted in three bits, and more in 29 bits after them,
        // followed by a bit for each that says whether it is retained, which is not needed here.
        long count = reader.ReadBits(3);
        if (count == 7)
        {
            count = reader.ReadBits(29);
            reader.Skip((count + 8) / 8);
        }
        else
        {
            reader.ReadBits(5);
        }

        var size = number <= 256 ? 1 : number <= 65536 ? 2 : 4;
        if (count * size > data.Length - reader.Position)
            throw new InvalidDataException("JBIG2 data ends inside a segment header.");
        var referred = new uint[count];
        for (var index = 0; index < referred.Length; index++)
            referred[index] = reader.ReadBits(size * 8);

        reader.ReadBits((flags & 0x40) != 0 ? 32 : 8);
        var length = reader.ReadBits(32);
        var start = reader.Position;
        var type = (Jbig2SegmentType)(flags & 0x3F);

        long end;
        if (length == UnknownLength)
        {
            end = UnknownLengthEnd(data, start, type);
        }
        else
        {
            end = (long)start + length;
            if (end > data.Length)
            {
                _budget.Note("JBIG2 data ends inside a segment, which is decoded as far as it goes.");
                end = data.Length;
            }
        }

        at = (int)end;
        return new Segment(number, type, referred, start, (int)end, length == UnknownLength);
    }

    /// <summary>
    /// Where an immediate generic region of unknown length ends, 7.2.7: after the two bytes that
    /// end its coded data and the four that say how many rows it turned out to have. The search
    /// starts after the adaptive template pixels, which may hold the same two bytes.
    /// </summary>
    private static long UnknownLengthEnd(byte[] data, int start, Jbig2SegmentType type)
    {
        if (type is not (Jbig2SegmentType.ImmediateGenericRegion or Jbig2SegmentType.ImmediateLosslessGenericRegion)
            || data.Length - start <= RegionInfoLength)
            throw new InvalidDataException("A JBIG2 segment does not say how long it is, and is not one that may leave it out.");

        var flags = data[start + RegionInfoLength];
        var isMmr = (flags & 1) != 0;
        var (first, second) = isMmr ? ((byte)0x00, (byte)0x00) : ((byte)0xFF, (byte)0xAC);
        var adaptiveBytes = isMmr ? 0 : Jbig2GenericRegion.AdaptivePixelCount((flags >> 1) & 3) * 2;
        for (var index = start + RegionInfoLength + 1 + adaptiveBytes; index + 5 < data.Length; index++)
        {
            if (data[index] == first && data[index + 1] == second)
                return index + 6;
        }

        throw new InvalidDataException("A JBIG2 generic region of unknown length has no end.");
    }

    private void Process(byte[] data, Segment segment)
    {
        switch (segment.Type)
        {
            case Jbig2SegmentType.SymbolDictionary:
                Keep(segment, Jbig2SymbolDictionary.Decode(data, segment.Start, segment.End, SymbolsOf(segment),
                    Last<Jbig2SymbolDictionary>(segment), TablesOf(segment), _budget));
                break;

            case Jbig2SegmentType.IntermediateTextRegion or Jbig2SegmentType.ImmediateTextRegion
                or Jbig2SegmentType.ImmediateLosslessTextRegion:
                Place(segment, Jbig2SegmentType.IntermediateTextRegion, ReadTextRegion(data, segment, out var textInfo), textInfo);
                break;

            case Jbig2SegmentType.PatternDictionary:
                Keep(segment, Jbig2Halftone.DecodePatterns(data, segment.Start, segment.End, _budget));
                break;

            case Jbig2SegmentType.IntermediateHalftoneRegion or Jbig2SegmentType.ImmediateHalftoneRegion
                or Jbig2SegmentType.ImmediateLosslessHalftoneRegion:
                var halftoneInfo = ReadRegionInfo(new Jbig2BitReader(data, segment.Start, segment.End));
                var halftone = _budget.NewBitmap(halftoneInfo.Width, halftoneInfo.Height);
                Jbig2Halftone.DecodeRegion(data, segment.Start + RegionInfoLength, segment.End, halftone,
                    Last<Jbig2Bitmap[]>(segment) ?? throw new InvalidDataException("A JBIG2 halftone region refers to no pattern dictionary."),
                    _budget);
                Place(segment, Jbig2SegmentType.IntermediateHalftoneRegion, halftone, halftoneInfo);
                break;

            case Jbig2SegmentType.IntermediateGenericRegion or Jbig2SegmentType.ImmediateGenericRegion
                or Jbig2SegmentType.ImmediateLosslessGenericRegion:
                Place(segment, Jbig2SegmentType.IntermediateGenericRegion, ReadGenericRegion(data, segment, out var genericInfo), genericInfo);
                break;

            case Jbig2SegmentType.IntermediateRefinementRegion or Jbig2SegmentType.ImmediateRefinementRegion
                or Jbig2SegmentType.ImmediateLosslessRefinementRegion:
                Place(segment, Jbig2SegmentType.IntermediateRefinementRegion, ReadRefinementRegion(data, segment, out var refinementInfo),
                    refinementInfo);
                break;

            case Jbig2SegmentType.PageInformation:
                ReadPageInformation(data, segment);
                break;

            case Jbig2SegmentType.EndOfPage or Jbig2SegmentType.EndOfFile:
                _isFinished = _page != null;
                break;

            case Jbig2SegmentType.EndOfStripe:
                if (_page != null && !_isHeightKnown)
                    EnsureRows(new Jbig2BitReader(data, segment.Start, segment.End).ReadBits(32) + 1L);
                break;

            case Jbig2SegmentType.Tables:
                Keep(segment, Jbig2HuffmanTable.Read(data, segment.Start, segment.End, _budget));
                break;
        }
    }

    /// <summary>Keeps what a segment decoded to for the segments that refer to it, which is until the image is decoded.</summary>
    private void Keep(Segment segment, object decoded)
    {
        _budget.Charge(Jbig2Budget.SegmentCost);
        _segments[segment.Number] = decoded;
    }

    /// <summary>
    /// Keeps a region that other segments refer to, or draws one that is the page's: the first of
    /// a region's three segment types is the intermediate one.
    /// </summary>
    private void Place(Segment segment, Jbig2SegmentType intermediateType, Jbig2Bitmap region, RegionInfo info)
    {
        if (segment.Type == intermediateType)
        {
            Keep(segment, region);
            return;
        }

        if (_page == null)
            throw new InvalidDataException("JBIG2 data draws a region before it says what the page is.");

        if (!_isHeightKnown)
            EnsureRows(info.Y + region.Height);
        _budget.Charge(region.Pixels);
        _page.Combine(region, info.X, info.Y, info.Combination);
    }

    /// <summary>7.4.8. A second page is not read: an image in a PDF is one page.</summary>
    private void ReadPageInformation(byte[] data, Segment segment)
    {
        if (_page != null)
        {
            _budget.Note("JBIG2 data holds more than one page, and only the first is decoded.");
            _isFinished = true;
            return;
        }

        var reader = new Jbig2BitReader(data, segment.Start, segment.End);
        long width = reader.ReadBits(32);
        var height = reader.ReadBits(32);
        reader.ReadBits(32);
        reader.ReadBits(32);
        var flags = reader.ReadBits(8);

        _isHeightKnown = height != UnknownLength;
        _isPageBlack = (flags & 4) != 0;
        long rows = _isHeightKnown ? height : 0;
        if (width == 0 || width > Jbig2Budget.MaximumPixels || width * rows > Jbig2Budget.MaximumPixels)
            throw new InvalidDataException($"A JBIG2 page of {width} by {rows} pixels is past the {Jbig2Budget.MaximumPixels} decoded.");

        if (rows > MostRows(width))
        {
            rows = MostRows(width);
            _isTruncated = true;
        }

        _page = _budget.NewBitmap(width, rows);
        _page.Fill(_isPageBlack);
    }

    private long MostRows(long width) =>
        Math.Min(_maximumLength / (((_width == 0 ? width : _width) + 7) / 8), Jbig2Budget.MaximumPixels / width);

    /// <summary>Gives a page whose height was not known at least <paramref name="rows"/> rows, within the limits.</summary>
    private void EnsureRows(long rows)
    {
        if (rows <= _page.Height)
            return;

        if (rows > MostRows(_page.Width))
        {
            rows = MostRows(_page.Width);
            _isTruncated = true;
            if (rows <= _page.Height)
                return;
        }

        _budget.Charge((rows - _page.Height) * _page.Stride * 8);
        _page.Grow((int)rows, _isPageBlack);
    }

    private static RegionInfo ReadRegionInfo(Jbig2BitReader reader)
    {
        long width = reader.ReadBits(32);
        long height = reader.ReadBits(32);
        long x = reader.ReadBits(32);
        long y = reader.ReadBits(32);
        var flags = reader.ReadBits(8);
        var combination = (int)(flags & 7);
        if (combination > (int)Jbig2Combination.Replace)
            throw new InvalidDataException("A JBIG2 region names a combination operator that T.88 does not define.");
        return new RegionInfo(width, height, x, y, (Jbig2Combination)combination);
    }

    /// <summary>7.4.6.</summary>
    private Jbig2Bitmap ReadGenericRegion(byte[] data, Segment segment, out RegionInfo info)
    {
        var reader = new Jbig2BitReader(data, segment.Start, segment.End);
        info = ReadRegionInfo(reader);
        var flags = reader.ReadBits(8);
        var isMmr = (flags & 1) != 0;
        var template = (int)(flags >> 1) & 3;
        if ((flags & 0x10) != 0 && !isMmr)
            throw new InvalidDataException("A JBIG2 generic region uses the template of twelve adaptive pixels, which is not decoded.");

        var adaptive = new int[8];
        if (!isMmr)
        {
            for (var index = 0; index < Jbig2GenericRegion.AdaptivePixelCount(template) * 2; index++)
                adaptive[index] = (sbyte)reader.ReadBits(8);
        }

        // Rows are decoded from the top and none depends on one below it, so those that would
        // fall below the page are left undecoded.
        var height = info.Height;
        var dataEnd = segment.End;
        if (segment.IsLengthUnknown)
        {
            // 7.2.7: the rows the region turned out to have follow its data.
            dataEnd -= 4;
            height = Math.Min(height, ReadUInt32(data, dataEnd));
        }

        if (segment.Type != Jbig2SegmentType.IntermediateGenericRegion && _page != null && _isHeightKnown)
            height = Math.Clamp(_page.Height - info.Y, 0, height);

        var region = _budget.NewBitmap(info.Width, height);
        if (isMmr)
        {
            Jbig2GenericRegion.DecodeMmr(data, reader.Position, dataEnd, region, _budget.Note);
        }
        else
        {
            Jbig2GenericRegion.Decode(new Jbig2ArithmeticDecoder(data, reader.Position, dataEnd),
                _budget.NewContexts(Jbig2GenericRegion.ContextCount(template)), region, template, (flags & 8) != 0, adaptive);
        }

        return region;
    }

    /// <summary>7.4.7. With no region to refine, what is refined is the page where the region is.</summary>
    private Jbig2Bitmap ReadRefinementRegion(byte[] data, Segment segment, out RegionInfo info)
    {
        var reader = new Jbig2BitReader(data, segment.Start, segment.End);
        info = ReadRegionInfo(reader);
        var flags = reader.ReadBits(8);
        var template = (int)flags & 1;
        var adaptive = new sbyte[4];
        if (template == 0)
        {
            for (var index = 0; index < 4; index++)
                adaptive[index] = (sbyte)reader.ReadBits(8);
        }

        var region = _budget.NewBitmap(info.Width, info.Height);
        var reference = Last<Jbig2Bitmap>(segment);
        if (reference == null)
        {
            if (_page == null)
                throw new InvalidDataException("JBIG2 data refines a page before it says what the page is.");
            _budget.Charge(region.Pixels);
            reference = _page.Extract(info.X, info.Y, region.Width, region.Height);
        }

        Jbig2RefinementRegion.Decode(new Jbig2ArithmeticDecoder(data, reader.Position, segment.End),
            _budget.NewContexts(Jbig2RefinementRegion.ContextCount(template)), region, template, reference, 0, 0, (flags & 2) != 0, adaptive);
        return region;
    }

    /// <summary>7.4.3.</summary>
    private Jbig2Bitmap ReadTextRegion(byte[] data, Segment segment, out RegionInfo info)
    {
        var reader = new Jbig2BitReader(data, segment.Start, segment.End);
        info = ReadRegionInfo(reader);
        var flags = (int)reader.ReadBits(16);
        var isHuffman = (flags & 1) != 0;
        var refine = (flags & 2) != 0;
        var refinementTemplate = (flags >> 15) & 1;
        var tableFlags = isHuffman ? (int)reader.ReadBits(16) : 0;

        var refinementAdaptive = new sbyte[4];
        if (refine && refinementTemplate == 0)
        {
            for (var index = 0; index < 4; index++)
                refinementAdaptive[index] = (sbyte)reader.ReadBits(8);
        }

        long instances = reader.ReadBits(32);
        var symbols = SymbolsOf(segment);
        var codeLength = 0;
        while ((1L << codeLength) < symbols.Length)
            codeLength++;

        Jbig2TextTables tables = null;
        if (isHuffman)
        {
            var referred = TablesOf(segment);
            var next = 0;
            tables = new Jbig2TextTables
            {
                FirstS = Select(tableFlags & 3, 6, 7, 0),
                DeltaS = Select((tableFlags >> 2) & 3, 8, 9, 10),
                DeltaT = Select((tableFlags >> 4) & 3, 11, 12, 13),
                RefinementWidth = Select((tableFlags >> 6) & 3, 14, 15, 0),
                RefinementHeight = Select((tableFlags >> 8) & 3, 14, 15, 0),
                RefinementX = Select((tableFlags >> 10) & 3, 14, 15, 0),
                RefinementY = Select((tableFlags >> 12) & 3, 14, 15, 0),
                RefinementSize = Select((tableFlags >> 14) & 1, 1, 0, 0),
                SymbolCodes = ReadSymbolCodes(reader, symbols.Length),
            };

            Jbig2HuffmanTable Select(int selection, int first, int second, int third)
            {
                var standard = selection switch { 0 => first, 1 => second, 2 => third, _ => 0 };
                if (standard != 0)
                    return Jbig2HuffmanTable.Standard(standard);
                if (next >= referred.Count)
                    throw new InvalidDataException("A JBIG2 text region uses a code table that it does not refer to.");
                return referred[next++];
            }
        }

        var region = _budget.NewBitmap(info.Width, info.Height);
        region.Fill((flags & 0x200) != 0);

        // The offset is five bits, signed.
        var offset = (flags >> 10) & 0x1F;
        new Jbig2TextRegion
        {
            Symbols = symbols,
            SymbolCodeLength = codeLength,
            Instances = instances,
            Refine = refine,
            LogStrips = (flags >> 2) & 3,
            Corner = (Jbig2Corner)((flags >> 4) & 3),
            Transposed = (flags & 0x40) != 0,
            Combination = (Jbig2Combination)((flags >> 7) & 3),
            DeltaSOffset = offset >= 16 ? offset - 32 : offset,
            RefinementTemplate = refinementTemplate,
            RefinementAdaptive = refinementAdaptive,
            Arithmetic = isHuffman ? null : new Jbig2ArithmeticDecoder(data, reader.Position, segment.End),
            Contexts = new Jbig2TextContexts(isHuffman ? 0 : codeLength,
                _budget.NewContexts(Jbig2RefinementRegion.ContextCount(refinementTemplate)), _budget),
            Reader = isHuffman ? reader : null,
            Tables = tables,
        }.Decode(region, _budget);
        return region;
    }

    /// <summary>
    /// The code of each symbol, 7.4.3.1.7: the lengths of the codes, themselves coded by run
    /// length with a code whose own lengths come first, four bits each.
    /// </summary>
    private static Jbig2HuffmanTable ReadSymbolCodes(Jbig2BitReader reader, int count)
    {
        Span<int> runLengths = stackalloc int[35];
        for (var index = 0; index < runLengths.Length; index++)
            runLengths[index] = (int)reader.ReadBits(4);
        var runCodes = Jbig2HuffmanTable.FromLengths(runLengths);

        var lengths = new int[count];
        for (var index = 0; index < count;)
        {
            var code = runCodes.DecodeValue(reader);
            if (code < 32)
            {
                lengths[index++] = code;
                continue;
            }

            var (run, length) = code switch
            {
                32 when index > 0 => (3 + (int)reader.ReadBits(2), lengths[index - 1]),
                33 => (3 + (int)reader.ReadBits(3), 0),
                34 => (11 + (int)reader.ReadBits(7), 0),
                _ => throw new InvalidDataException("A JBIG2 text region's symbol codes repeat a length before giving one."),
            };
            if (run > count - index)
                throw new InvalidDataException("A JBIG2 text region gives codes to more symbols than it has.");
            lengths.AsSpan(index, run).Fill(length);
            index += run;
        }

        reader.AlignToByte();
        return Jbig2HuffmanTable.FromLengths(lengths);
    }

    /// <summary>The symbols of every symbol dictionary the segment refers to, in order: 7.4.3.2 and 7.4.2.2.</summary>
    private Jbig2Bitmap[] SymbolsOf(Segment segment)
    {
        var symbols = new List<Jbig2Bitmap>();
        foreach (var number in segment.Referred)
        {
            if (_segments.GetValueOrDefault(number) is not Jbig2SymbolDictionary dictionary)
                continue;
            if (symbols.Count + dictionary.Exported.Length > Jbig2Budget.MaximumSymbols)
                throw new InvalidDataException($"A JBIG2 segment refers to more than the {Jbig2Budget.MaximumSymbols} symbols decoded.");
            _budget.Charge(dictionary.Exported.Length * 8L);
            symbols.AddRange(dictionary.Exported);
        }

        return [.. symbols];
    }

    private List<Jbig2HuffmanTable> TablesOf(Segment segment)
    {
        var tables = new List<Jbig2HuffmanTable>();
        foreach (var number in segment.Referred)
        {
            if (_segments.GetValueOrDefault(number) is Jbig2HuffmanTable table)
                tables.Add(table);
        }

        return tables;
    }

    /// <summary>The last segment of a kind that the segment refers to, or null.</summary>
    private T Last<T>(Segment segment)
        where T : class
    {
        for (var index = segment.Referred.Length - 1; index >= 0; index--)
        {
            if (_segments.GetValueOrDefault(segment.Referred[index]) is T found)
                return found;
        }

        return null;
    }
}
