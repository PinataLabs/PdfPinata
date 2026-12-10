using System;
using System.IO;
using System.Numerics;
using PdfPinata.Fonts.OpenType;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;
using AdobeGlyphList = PinataLabs.Typography.Unicode.AdobeGlyphList;
using FontProgramFormat = PinataLabs.Typography.FontProgramFormat;
using GlyphPaintType = PinataLabs.Typography.GlyphPaintType;
using GlyphNameEncodings = PinataLabs.Typography.Unicode.GlyphNameEncodings;
using IGlyphOutlineSink = PinataLabs.Typography.IGlyphOutlineSink;
using NamedEncoding = PinataLabs.Typography.Unicode.SimpleFontEncoding;
using TypographyFontProgram = PinataLabs.Typography.FontProgram;
using TypographyFontProgramOptions = PinataLabs.Typography.FontProgramOptions;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The glyphs of a CFF font program embedded in the file as <c>/FontFile3</c>, or of a Type 1
/// font program embedded as <c>/FontFile</c>, chosen by the PDF's rules for a simple Type 1 font
/// or a <c>CIDFontType0</c> font.
/// </summary>
/// <remarks>
/// <para>
/// <b>PinataLabs.Typography reads the font program and this chooses the glyph.</b> Its
/// <c>FontProgram</c> decodes the outlines: CFF bare or in an OpenType file, name-keyed or
/// CID-keyed, and Type 1 with its <c>eexec</c> part and <c>seac</c> composites. What a code
/// means is the PDF's to say, through <c>/Encoding</c>, <c>/Differences</c> and the CID, and no
/// font library knows of those.
/// </para>
/// <para>
/// Nothing is read until the first outline is asked for, and a font program that cannot be read
/// is reported against each glyph shown in it, as <see cref="EmbeddedTrueTypeGlyphSource"/> does
/// and for the same reasons. Like that source this keeps the font's own objects and nothing read
/// from them: the program and a simple font's glyph choices are kept by the document's
/// <see cref="RenderFontCache"/>.
/// </para>
/// <para>
/// <b>A <c>/FontFile3</c> whose outlines are TrueType is read as a <c>/FontFile2</c>.</b> An
/// OpenType file with a <c>glyf</c> table is that, and its glyphs are chosen by the <c>cmap</c>
/// rules of ISO 32000-1 9.6.6.4 and the <c>/CIDToGIDMap</c>, as Ghostscript chooses them, by
/// <see cref="EmbeddedTrueTypeGlyphSource"/>.
/// </para>
/// <para>
/// <b>A Type 1 program of <c>PaintType</c> 2 is stroked, and a CFF one is filled</b>, because
/// that is what Ghostscript does with each.
/// </para>
/// </remarks>
internal sealed class EmbeddedFontProgramGlyphSource : PageGlyphSource
{
    /// <summary>
    /// The most points one outline may have, control points included: what a TrueType glyph can
    /// have. A charstring of a few bytes can call subroutines to draw a million, and no glyph of
    /// a real font comes near this.
    /// </summary>
    internal const int MaximumOutlinePoints = 65536;

    private readonly RenderFontCache _cache;
    private readonly PdfDictionary _font;
    private readonly PdfDictionary _descendant;
    private readonly PdfDictionary _fontFile;
    private PageGlyphSource _trueType;

    /// <summary>Reads nothing: the font program is read when the first outline is asked for.</summary>
    /// <param name="font">The font dictionary a <c>Tf</c> names.</param>
    /// <param name="descendant">The descendant of a composite font, or null for a simple one.</param>
    /// <param name="fontFile">The <c>/FontFile3</c> or <c>/FontFile</c> stream.</param>
    /// <param name="cache">What keeps everything read from the font.</param>
    internal EmbeddedFontProgramGlyphSource(PdfDictionary font, PdfDictionary descendant, PdfDictionary fontFile,
        RenderFontCache cache)
    {
        _font = font;
        _descendant = descendant;
        _fontFile = fontFile;
        _cache = cache;
    }

    public override PagePath GetOutline(int code)
    {
        var glyph = GlyphOf(code);
        return glyph < 0 ? null : OutlineOfGlyph(glyph);
    }

    /// <summary>
    /// The glyph of a simple font's code by its name, and of a composite font's CID by
    /// ISO 32000-1 9.7.4.2: through the charset of a CID-keyed program, and as the glyph of the
    /// same number in any other. A <c>CIDFontType2</c> font's CID goes through its
    /// <c>/CIDToGIDMap</c> first, whatever the program, and what that gives is looked up the
    /// same way, as Ghostscript reads it.
    /// </summary>
    internal override int GlyphOf(int code)
    {
        if (HoldsTrueTypeOutlines(out var program))
            return TrueType.GlyphOf(code);

        if (_descendant != null)
        {
            var cid = _descendant.Elements.GetNameOrEmpty("/Subtype") == "/CIDFontType2"
                ? CidToGidMap.GlyphOf(_descendant, code, _cache)
                : code;
            return cid >= 0 && program.TryGetGlyphIdForCid(cid, out var ofCid) ? ofCid : -1;
        }

        var codes = _cache.Data(FontDataKind.SimpleGlyphs, _font, static font => new SimpleFontCodes(font));
        return codes.GlyphOf(code, program);
    }

    internal override PagePath OutlineOfGlyph(int glyph)
    {
        if (HoldsTrueTypeOutlines(out var program))
            return TrueType.OutlineOfGlyph(glyph);

        var sink = new PathSink(program.FontMatrix);
        bool written;
        try
        {
            written = (uint)glyph <= ushort.MaxValue && program.TryWriteOutline((ushort)glyph, ref sink);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            throw new InvalidDataException("The embedded font program's outline of a glyph cannot be read.", ex);
        }

        if (!written)
            throw new InvalidDataException("The embedded font program's outline of a glyph cannot be read.");

        return sink.ToPath();
    }

    /// <summary>
    /// A Type 1 program's <c>/StrokeWidth</c>, in ems through its <c>/FontMatrix</c>, where its
    /// <c>/PaintType</c> is 2. A CFF program of PaintType 2 is filled, as Ghostscript fills it.
    /// </summary>
    internal override bool TryGetCentrelineWidth(out double width)
    {
        width = 0;
        if (HoldsTrueTypeOutlines(out var program) || program.Format != FontProgramFormat.Type1 || program.PaintType != GlyphPaintType.Stroked)
            return false;

        var matrix = program.FontMatrix;
        width = program.StrokeWidth * Math.Sqrt(Math.Abs((double)matrix.M11 * matrix.M22 - (double)matrix.M12 * matrix.M21));
        return double.IsFinite(width);
    }

    /// <summary>The font program's stream: a glyph's outline is the same for every font dictionary over it.</summary>
    internal override object OutlineOwner => ReferenceIdentity.KeyOf(_fontFile);

    /// <summary>The source that chooses and draws the glyphs of a program with TrueType outlines.</summary>
    private PageGlyphSource TrueType =>
        _trueType ??= new EmbeddedTrueTypeGlyphSource(_font, _descendant, _fontFile, _cache, withinFontFile3: true);

    /// <summary>
    /// The TrueType program of a <c>/FontFile3</c> whose outlines are TrueType, read from the entry
    /// this source keeps for the stream, so the stream is decoded and charged once.
    /// </summary>
    internal static EmbeddedTrueTypeGlyphSource.FontProgram TrueTypeProgramOf(PdfDictionary fontFile, RenderFontCache cache) =>
        cache.Data(FontDataKind.OutlineProgram, fontFile, OutlineProgram.Read).TrueType
        ?? throw new InvalidDataException("The embedded font program's outlines are not TrueType.");

    /// <summary>
    /// Whether the stream's outlines are TrueType, whose glyphs are <see cref="TrueType"/>'s, and
    /// else the font program, read where the document does not hold it. One that cannot be read throws
    /// for every glyph asked for, with the same message, and is not read again while that is kept.
    /// </summary>
    private bool HoldsTrueTypeOutlines(out TypographyFontProgram program)
    {
        var read = _cache.Data(FontDataKind.OutlineProgram, _fontFile, OutlineProgram.Read);
        program = read.Program;
        if (read.TrueType != null)
            return true;
        if (program == null)
            throw new InvalidDataException(read.Unreadable);
        return false;
    }

    /// <summary>
    /// A font program as the document keeps it: read, or why it cannot be, or read as a TrueType
    /// program where its outlines are TrueType.
    /// </summary>
    private sealed class OutlineProgram : IFontData
    {
        /// <summary>What the objects of a program are taken to cost beside what it says it retains.</summary>
        private const int ProgramObjectBytes = 1024;

        /// <summary>The font program, or null where it cannot be read.</summary>
        public TypographyFontProgram Program { get; private init; }

        /// <summary>Why it cannot be read, where it cannot.</summary>
        public string Unreadable { get; private init; }

        /// <summary>The program of an OpenType file whose outlines are TrueType, read as a <c>/FontFile2</c>.</summary>
        public EmbeddedTrueTypeGlyphSource.FontProgram TrueType { get; private init; }

        public long HeldBytes => TrueType?.HeldBytes
                                 ?? (Program != null ? ProgramObjectBytes + Program.RetainedByteCount : 64 + 2L * Unreadable.Length);

        /// <summary>What the stream decoded to, which for one past the limit is the limit and not what is held.</summary>
        public long ReadBytes { get; private init; }

        /// <summary>
        /// Reads a <c>/FontFile3</c> or <c>/FontFile</c> stream. The format is found from the
        /// bytes, so the stream's <c>/Subtype</c> and its three lengths are not asked. One that
        /// cannot be read is kept as that, so font dictionaries that name it do not each decode
        /// it to find out.
        /// </summary>
        public static OutlineProgram Read(PdfDictionary fontFile)
        {
            var limit = RenderFontCache.ProgramByteLimit;
            var read = EmbeddedTrueTypeGlyphSource.TryRead(fontFile, (int)limit, out var bytes, out var truncated, out var decoded);
            if (!read)
                return new OutlineProgram { ReadBytes = decoded, Unreadable = "The embedded font program's stream cannot be decoded." };
            if (truncated)
            {
                return new OutlineProgram
                {
                    ReadBytes = decoded,
                    Unreadable = $"The embedded font program is larger than {limit >> 20} MiB, and is not read."
                };
            }

            // Told by the sfnt version, so that a program the TrueType source draws is read as
            // that source reads one and not held to what a PostScript program may retain.
            if (HasTrueTypeVersion(bytes))
                return new OutlineProgram { ReadBytes = decoded, TrueType = EmbeddedTrueTypeGlyphSource.FontProgram.Of(bytes, decoded) };

            try
            {
                var program = TypographyFontProgram.Load(bytes, new TypographyFontProgramOptions { MaxRetainedBytes = limit });
                return new OutlineProgram { ReadBytes = decoded, Program = program };
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                return new OutlineProgram { ReadBytes = decoded, Unreadable = "The embedded font program cannot be read: " + ex.Message };
            }
        }

        /// <summary>Whether a font file begins with the sfnt version of TrueType outlines: 0x00010000, or <c>true</c>.</summary>
        private static bool HasTrueTypeVersion(byte[] head) =>
            head is [0, 1, 0, 0, ..] or [(byte)'t', (byte)'r', (byte)'u', (byte)'e', ..];
    }

    /// <summary>
    /// The glyph of each code of a simple font, by ISO 32000-1 9.6.6.2: the code's glyph name,
    /// looked up among the font program's own names.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The name is the one <c>/Differences</c> gives the code, or else the one the base encoding
    /// gives it: StandardEncoding, WinAnsiEncoding, MacRomanEncoding or MacExpertEncoding. Where
    /// the font names no base encoding, the code is looked up in the encoding the font program
    /// carries, which is how a symbolic font is read, and only a program that carries none is
    /// read by StandardEncoding.
    /// </para>
    /// <para>
    /// A name the program lacks is tried under the name the Adobe Glyph List prefers for its
    /// character and under its <c>uniXXXX</c> form, so <c>mu</c> finds a glyph the program calls
    /// <c>uni00B5</c>, and the reverse. A code that still has no glyph draws nothing: its code is
    /// not looked up in the program's own encoding, where it may mean another character. Nor
    /// does a code <c>/Differences</c> names <c>.notdef</c>.
    /// </para>
    /// <para>
    /// This is the font dictionary's side of the choice and is of a fixed size but for the names
    /// in <c>/Differences</c>. It holds no font program: the one a glyph is chosen from is handed
    /// to <see cref="GlyphOf"/>.
    /// </para>
    /// </remarks>
    private sealed class SimpleFontCodes : IFontData
    {
        private const int NotChosen = int.MinValue;

        private readonly NamedEncoding? _baseEncoding;
        private readonly string[] _differences = new string[256];
        private readonly int[] _chosen = new int[256];
        private readonly long _nameBytes;

        public SimpleFontCodes(PdfDictionary font)
        {
            var encoding = PdfReference.Dereference(font.Elements["/Encoding"]);
            if (PdfItemValues.TryGetName(encoding, out var name))
            {
                _baseEncoding = EncodingNamed(name);
            }
            else if (encoding is PdfDictionary dictionary)
            {
                if (PdfItemValues.TryGetName(dictionary.Elements["/BaseEncoding"], out var baseEncoding))
                    _baseEncoding = EncodingNamed(baseEncoding);
                EncodingDifferences.Read(dictionary.Elements.GetArray("/Differences"), _differences);
            }

            foreach (var glyphName in _differences)
                _nameBytes += glyphName == null ? 0 : 32 + 2 * glyphName.Length;
            Array.Fill(_chosen, NotChosen);
        }

        public long HeldBytes => 512 + 12 * 256 + _nameBytes;

        public long ReadBytes => HeldBytes;

        /// <summary>The glyph of a code, or -1 where the font has none for it.</summary>
        /// <param name="code">The code.</param>
        /// <param name="program">The font program the font dictionary names.</param>
        public int GlyphOf(int code, TypographyFontProgram program)
        {
            if ((uint)code > 255)
                return -1;
            if (_chosen[code] == NotChosen)
                _chosen[code] = Choose(code, program);
            return _chosen[code];
        }

        private int Choose(int code, TypographyFontProgram program)
        {
            var name = _differences[code];
            if (name == ".notdef")
                return -1;
            if (name != null)
                return Named(name, program);
            if (_baseEncoding is { } named)
            {
                var encoded = GlyphNameEncodings.GetGlyphName(named, (byte)code);
                return encoded is null or ".notdef" ? -1 : Named(encoded, program);
            }

            Span<ushort> builtIn = stackalloc ushort[256];
            if (program.TryGetBuiltInEncoding(builtIn))
                return builtIn[code] != 0 ? builtIn[code] : -1;
            return Named(GlyphNameEncodings.GetGlyphName(NamedEncoding.Standard, (byte)code), program);
        }

        /// <summary>The glyph the program has under a name, or under another name of the same character, or -1.</summary>
        private static int Named(string name, TypographyFontProgram program)
        {
            if (name == null)
                return -1;
            if (program.TryGetGlyphId(name.AsSpan(), out var glyph))
                return glyph;

            var character = TrueTypeGlyphs.CharacterOf(name);
            if (character <= 0)
                return -1;
            if (program.TryGetGlyphId(AdobeGlyphList.GetGlyphName(character).AsSpan(), out glyph))
                return glyph;

            var byNumber = character <= 0xFFFF ? $"uni{character:X4}" : $"u{character:X}";
            return program.TryGetGlyphId(byNumber.AsSpan(), out glyph) ? glyph : -1;
        }

        private static NamedEncoding? EncodingNamed(string name) => name switch
        {
            "/StandardEncoding" => NamedEncoding.Standard,
            "/WinAnsiEncoding" => NamedEncoding.WinAnsi,
            "/MacRomanEncoding" => NamedEncoding.MacRoman,
            "/MacExpertEncoding" => NamedEncoding.MacExpert,
            _ => null
        };
    }

    /// <summary>
    /// Receives one outline in glyph space and builds the path a device is handed: in ems, through
    /// the font program's matrix.
    /// </summary>
    private struct PathSink : IGlyphOutlineSink
    {
        private readonly PagePathBuilder _builder = new();
        private readonly Matrix3x2 _toEms;
        private int _points;
        private bool _notFinite;

        public PathSink(Matrix3x2 toEms) => _toEms = toEms;

        public void MoveTo(Vector2 point)
        {
            if (Take(1, point, point, point))
                _builder.MoveTo(X(point), Y(point));
        }

        public void LineTo(Vector2 point)
        {
            if (Take(1, point, point, point))
                _builder.LineTo(X(point), Y(point));
        }

        public void QuadraticBezierTo(Vector2 control, Vector2 point)
        {
            if (Take(2, control, point, point))
                _builder.QuadraticTo(X(control), Y(control), X(point), Y(point));
        }

        public void CubicBezierTo(Vector2 control1, Vector2 control2, Vector2 point)
        {
            if (Take(3, control1, control2, point))
                _builder.CubicTo(X(control1), Y(control1), X(control2), Y(control2), X(point), Y(point));
        }

        public void ClosePath() => _builder.Close();

        /// <summary>The path, empty for a glyph that draws nothing.</summary>
        /// <exception cref="InvalidDataException">The outline has too many points, or one that is not a number.</exception>
        public PagePath ToPath()
        {
            if (_notFinite)
                throw new InvalidDataException("The embedded font program gives a glyph a point that is not a number.");
            if (_points > MaximumOutlinePoints)
                throw new InvalidDataException($"The embedded font program gives a glyph more than {MaximumOutlinePoints} points, and it is not drawn.");
            return _builder.ToPath();
        }

        /// <summary>
        /// Counts a segment's points, and says whether to keep it: not past the most an outline
        /// may have, and not once a point has come out as no number, which a charstring's own
        /// arithmetic or the font's matrix can make of one.
        /// </summary>
        private bool Take(int points, Vector2 a, Vector2 b, Vector2 c)
        {
            if (_points <= MaximumOutlinePoints)
                _points += points;
            if (!(IsFinite(a) && IsFinite(b) && IsFinite(c)))
                _notFinite = true;
            return !_notFinite && _points <= MaximumOutlinePoints;
        }

        private readonly bool IsFinite(Vector2 point) => double.IsFinite(X(point)) && double.IsFinite(Y(point));

        private readonly double X(Vector2 point) => (double)point.X * _toEms.M11 + (double)point.Y * _toEms.M21 + _toEms.M31;

        private readonly double Y(Vector2 point) => (double)point.X * _toEms.M12 + (double)point.Y * _toEms.M22 + _toEms.M32;
    }
}
