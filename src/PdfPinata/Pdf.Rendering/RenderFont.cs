using System;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using AdobeGlyphList = PinataLabs.Typography.Unicode.AdobeGlyphList;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// One font dictionary, ready to set text with: how its shown strings split into codes, how far
/// each code advances, and the outline of each glyph.
/// </summary>
/// <remarks>
/// <para>
/// <b>This keeps nothing that grows</b>: references to the font's own objects, a few numbers and
/// its glyph source. The widths, the outlines and everything else read from the font are kept by
/// the document's <see cref="RenderFontCache"/>, under the object each was read from, and asked
/// for there each time. That is the rule the cache states, and a collection added here breaks it.
/// </para>
/// <para>
/// A glyph's outline is one <see cref="PagePath"/> however often it is drawn, which is what gives
/// the path the identity a device caches on. Outlines are kept by glyph and not by code, so codes
/// that draw one glyph hold one path, and only while the cache has room for them.
/// </para>
/// </remarks>
internal sealed class RenderFont
{
    private readonly RenderFontCache _cache;
    private readonly FontWidths _widths;
    private readonly VerticalMetrics _vertical;

    private const string NoGlyph = "The font has no glyph for a code the text shows.";

    // The font dictionary and its /ToUnicode stream, from which what a code says is read through
    // the cache, and which of the standard 14 a simple font with no font program is.
    private readonly PdfDictionary _font;
    private readonly PdfDictionary _toUnicode;
    private readonly Core14Font? _core14;

    // How a composite font's strings split: the name of a predefined CMap whose codespace is
    // known, or else the CMap stream it is read from, or neither where they split one byte a
    // code, or two.
    private readonly string _predefinedCMap;
    private readonly PdfDictionary _codeSpace;

    private readonly CompositeEncoding _encoding;

    private RenderFont(RenderFontCache cache, PdfDictionary font, PdfDictionary descendant, bool isComposite, FontWidths widths, VerticalMetrics vertical)
    {
        _cache = cache;
        _font = font;
        IsComposite = isComposite;
        _widths = widths;
        _vertical = vertical;
        _toUnicode = font.Elements.GetDictionary("/ToUnicode") is { Stream: not null } toUnicode ? toUnicode : null;
        _encoding = isComposite ? CompositeEncoding.Of(font, descendant, _toUnicode, cache) : null;
        _core14 = !isComposite && !HasFontProgram(font) && Core14Metrics.TryResolve(font.Elements.GetNameOrEmpty("/BaseFont").TrimStart('/'), out var core14)
            ? core14
            : null;
        if (!isComposite)
            return;

        var encoding = font.Elements["/Encoding"];
        if (PdfReference.Dereference(encoding) is PdfDictionary { Stream: not null } cmap)
            _codeSpace = cmap;
        else if (PdfItemValues.TryGetName(encoding, out var name))
        {
            if (CodeSpace.OfPredefined(name) != null)
                _predefinedCMap = name;
            else
                _codeSpace = _toUnicode;
        }
    }

    private static bool HasFontProgram(PdfDictionary font) =>
        font.Elements.GetDictionary("/FontDescriptor") is { } descriptor
        && (descriptor.Elements.ContainsKey("/FontFile") || descriptor.Elements.ContainsKey("/FontFile2")
            || descriptor.Elements.ContainsKey("/FontFile3"));

    /// <summary>Whether this is a Type 0 font, whose codes name CIDs.</summary>
    internal bool IsComposite { get; }

    /// <summary>How a shown string splits into codes.</summary>
    /// <exception cref="FontDataNotReadException">The codespace is not kept, and the page has read all the font data it may.</exception>
    /// <remarks>
    /// A composite font's codespace is its <c>/Encoding</c>'s: an embedded CMap's own ranges, or
    /// the ranges of a predefined CMap of ISO 32000-1 Table 118. For a predefined CMap this
    /// version does not know, it is its <c>/ToUnicode</c>'s, which is written over the same codes;
    /// and with no <c>/Encoding</c> at all, two bytes a code.
    /// </remarks>
    internal CodeSpace Codes => _predefinedCMap != null ? CodeSpace.OfPredefined(_predefinedCMap)
        : (_codeSpace != null ? _cache.Data(FontDataKind.CodeSpace, _codeSpace, CodeSpace.Read)
        : IsComposite ? CodeSpace.TwoBytes
        : CodeSpace.OneByte);

    /// <summary>
    /// Whether the text is set in vertical writing, down the page: a composite font whose CMap is
    /// a predefined one whose name ends in <c>-V</c>, or an embedded one of <c>/WMode 1</c>.
    /// </summary>
    internal bool IsVertical => _vertical != null;

    /// <summary>
    /// Where the outlines come from, or null where this version has no source for the font, in
    /// which case <see cref="UnsupportedReason"/> says why.
    /// </summary>
    internal PageGlyphSource Source { get; private set; }

    /// <summary>The glyphs of a Type 3 font, which are content streams and not outlines, or null.</summary>
    internal Type3Glyphs Type3 { get; private set; }

    /// <summary>Whether the font has glyphs this version can draw: a <see cref="Source"/>, or <see cref="Type3"/>.</summary>
    internal bool HasGlyphs => Source != null || Type3 != null;

    /// <summary>Why the font has no glyphs it can draw, where it has none.</summary>
    internal string UnsupportedReason { get; private set; }

    /// <summary>
    /// What about the font's encoding is not read as written, or null. The text is still set,
    /// by the reading that is right for most such fonts.
    /// </summary>
    internal string EncodingNote => _encoding?.Note;

    /// <summary>What about a composite font's CMap stream was too large to read, or null.</summary>
    /// <exception cref="FontDataNotReadException">The CMap is not kept, and the page has read all the font data it may.</exception>
    internal string CMapNote => _encoding?.MapNote;

    /// <summary>Reads a font dictionary.</summary>
    /// <param name="font">The font dictionary a <c>Tf</c> names.</param>
    /// <param name="custom">Asked for the font's glyph source before the library's own, or null.</param>
    /// <param name="cache">What keeps everything read from the font.</param>
    internal static RenderFont From(PdfDictionary font, Func<PdfDictionary, PageGlyphSource> custom, RenderFontCache cache)
    {
        var isComposite = font.Elements.GetNameOrEmpty("/Subtype") == "/Type0";
        var descendants = isComposite ? font.Elements.GetArray("/DescendantFonts") : null;
        var descendant = descendants != null && descendants.Elements.Count > 0
            ? PdfReference.Dereference(descendants.Elements[0]) as PdfDictionary
            : null;

        // A composite font with no descendant states no widths, and every CID takes the default.
        var metricsOf = isComposite ? descendant ?? new PdfDictionary() : null;
        var vertical = isComposite && IsVerticalCMap(font.Elements["/Encoding"]) ? VerticalMetrics.Of(metricsOf) : null;
        var renderFont = new RenderFont(cache, font, descendant, isComposite, FontWidths.Of(font, metricsOf), vertical);

        try
        {
            renderFont.Source = custom?.Invoke(font);
        }
        catch (Exception ex) when (IsAboutTheFont(ex))
        {
            renderFont.UnsupportedReason = ex.Message;
            return renderFont;
        }

        if (renderFont.Source == null && font.Elements.GetNameOrEmpty("/Subtype") == "/Type3")
        {
            renderFont.Type3 = Type3Glyphs.Of(font, out var why);
            renderFont.UnsupportedReason = why;
        }
        else if (renderFont.Source == null)
        {
            renderFont.Source = BuiltInGlyphSources.Select(font, descendant, renderFont._encoding, cache, out var why);
            renderFont.UnsupportedReason = why;
        }

        return renderFont;
    }

    /// <summary>
    /// What text extraction takes a code to advance where nothing about the font gives it a width:
    /// half an em, the estimate extraction has always made.
    /// </summary>
    internal const double EstimatedWidth = 0.5;

    /// <summary>
    /// How far a code advances, in text space before the type size is applied, or nothing where
    /// <see cref="TryGetWidth"/> finds no width.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The widths are not kept, and the page has read all the font data it may.</exception>
    internal double WidthOf(int code) => TryGetWidth(code, out var width) ? width : 0;

    /// <summary>
    /// How far a code advances, in text space before the type size is applied: the font
    /// dictionary's own width, or else what the glyph source knows, or else for a standard 14
    /// font Adobe's width for the glyph its encoding names. False where none of them gives one.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The widths are not kept, and the page has read all the font data it may.</exception>
    internal bool TryGetWidth(int code, out double width)
    {
        code = CidOf(code);
        var stated = _widths.Of(code, _cache);
        if (stated != null)
        {
            width = stated.Value;
            return true;
        }

        try
        {
            if (Source != null && code >= 0 && Source.TryGetAdvance(code, out width) && double.IsFinite(width))
                return true;
        }
        catch (Exception ex) when (IsAboutTheFont(ex))
        {
            width = 0;
            return false;
        }

        if (_core14 is { } core14 && EncodedNameOf(code) is { } name && Core14Metrics.TryGetWidth(core14, name.AsSpan(), out var adobe))
        {
            width = adobe / 1000.0;
            return true;
        }

        width = 0;
        return false;
    }

    /// <summary>
    /// What a code stands for, as text: what <c>/ToUnicode</c> maps it to; or else the character
    /// of the glyph name its encoding gives it; or else the character of the font program's own
    /// name for the glyph it draws. Failing all three, a simple font's code is read as Latin-1, and
    /// a composite font's as the character Adobe gives its CID in the font's ordering, or as nothing.
    /// </summary>
    /// <remarks>
    /// The order is the order the glyph is chosen in when the code is drawn: the encoding's name
    /// first, then the program's encoding. A font program that cannot be read, or font data the
    /// page may no longer read, leaves the code to the next way of reading it.
    /// </remarks>
    internal string TextOf(int code)
    {
        try
        {
            if (_toUnicode != null && _cache.Data(FontDataKind.ToUnicode, _toUnicode, ReadToUnicode)[code] is { } mapped)
                return mapped;

            var name = EncodedNameOf(code) ?? ProgramNameOf(CidOf(code));
            if (name != null && AdobeGlyphList.TryGetUnicode(name.AsSpan(), out var text))
                return text;

            if (_encoding?.CharacterOf(null, CidOf(code)) is > 0 and var character)
                return char.ConvertFromUtf32(character);
        }
        catch (FontDataNotReadException)
        {
        }

        return IsComposite ? "" : ((char)code).ToString();
    }

    /// <summary>
    /// What <see cref="FontWidths"/>, <see cref="VerticalMetrics"/> and a glyph source know a code
    /// by: a composite font's CID, which its CMap maps the code to, or a simple font's code.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The CMap is not kept, and the page has read all the font data it may.</exception>
    private int CidOf(int code) => _encoding?.CidOf(code) ?? code;

    /// <summary>A <c>/ToUnicode</c> stream's map. One that cannot be decoded maps no code.</summary>
    internal static ToUnicodeCMap ReadToUnicode(PdfDictionary toUnicode)
    {
        try
        {
            return ToUnicodeCMap.Parse(toUnicode.Stream.UnfilteredValue);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            return ToUnicodeCMap.Parse(null);
        }
    }

    /// <summary>
    /// The glyph name a simple font's encoding gives a code: its <c>/Differences</c>, its named base
    /// encoding, or a standard 14 font's own. Null for a composite font, or where none names it.
    /// </summary>
    private string EncodedNameOf(int code)
    {
        if (IsComposite)
            return null;

        var name = _cache.Data(FontDataKind.Encoding, _font, EncodedGlyphNames.Of).NameOf(code);
        return name ?? (_core14 is { } core14 ? Core14Metrics.GlyphNameOf(core14, code) : null);
    }

    /// <summary>
    /// The content stream that draws a code of a Type 3 font, chosen by the glyph name its
    /// <c>/Encoding</c> gives the code, and that name; or null where there is none.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The encoding is not kept, and the page has read all the font data it may.</exception>
    internal PdfDictionary CharProcOf(int code, out string glyphName)
    {
        glyphName = EncodedNameOf(code);
        return glyphName == null ? null : Type3.CharProcOf(glyphName);
    }

    private string ProgramNameOf(int code)
    {
        try
        {
            return code >= 0 ? Source?.GlyphNameOf(code) : null;
        }
        catch (Exception ex) when (IsAboutTheFont(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// How a code of a font in vertical writing is placed and advanced, in text space before the
    /// type size is applied: the advance, negative for down the page, and the position vector that
    /// is put on the pen. Asked only where <see cref="IsVertical"/>.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The metrics are not kept, and the page has read all the font data it may.</exception>
    internal (double Advance, double X, double Y) VerticalMetricsOf(int code) => _vertical.Of(CidOf(code), WidthOf(code), _cache);

    /// <summary>
    /// The outline of a code's glyph: the same instance every time where the cache had room to
    /// keep it, empty for a glyph that draws nothing, and null where the font has no such glyph
    /// or no source at all.
    /// </summary>
    /// <param name="code">The character code of a simple font, or the CID of a composite one.</param>
    /// <param name="why">Why there is no glyph, where there is none.</param>
    /// <exception cref="FontDataNotReadException">
    /// What the glyph is read from is not kept, and the page has read all the font data it may. That
    /// is true of the page and not of the glyph, so it is not kept as the glyph's answer.
    /// </exception>
    internal PagePath OutlineOf(int code, out string why) => OutlineOf(code, out why, out _);

    /// <inheritdoc cref="OutlineOf(int, out string)"/>
    /// <param name="code">The character code of a simple font, or the CID of a composite one.</param>
    /// <param name="why">Why there is no glyph, where there is none.</param>
    /// <param name="fit">How the glyph of a face that stands in for the font is fitted to it, where it is.</param>
    internal PagePath OutlineOf(int code, out string why, out GlyphFit fit)
    {
        fit = GlyphFit.None;
        if (Source == null)
        {
            why = UnsupportedReason;
            return null;
        }

        ChosenGlyph chosen;
        try
        {
            var cid = CidOf(code);
            chosen = cid >= 0 ? Source.Choose(cid, IsComposite ? code : null) : default;
            if (chosen.Owner != null && Source.SubstituteOf(chosen) is { } substitute)
                fit = FitOf(code, substitute);
        }
        catch (Exception ex) when (IsAboutTheFont(ex))
        {
            why = ex.Message;
            return null;
        }

        if (chosen.Owner == null)
        {
            why = chosen.Why ?? NoGlyph;
            return null;
        }

        var (owner, glyph) = (chosen.Owner, chosen.Glyph);
        if (_cache.TryGetOutline(owner, glyph, out var kept, out why))
            return kept;

        PagePath outline = null;
        try
        {
            outline = Source.OutlineOf(chosen);
            if (outline == null)
                why = NoGlyph;
        }
        catch (Exception ex) when (IsAboutTheFont(ex))
        {
            why = ex.Message;
        }

        return _cache.KeepOutline(owner, glyph, outline, why);
    }

    /// <summary>
    /// A stand-in glyph fitted to the width the font gives its code, as pdf.js and PDFium fit one:
    /// squeezed across where the face's glyph is wider, and centred in the width where it is
    /// narrower, never stretched. Not in vertical writing, which PDFium does not fit either.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The widths are not kept, and the page has read all the font data it may.</exception>
    private GlyphFit FitOf(int code, SubstituteGlyph substitute)
    {
        double scale = 1, shift = 0;
        if (!IsVertical && substitute.Advance > 0 && TryGetWidth(code, out var width) && width > 0)
        {
            if (substitute.Advance > width + GlyphFit.Tolerance)
                scale = width / substitute.Advance;
            else if (substitute.Advance < width - GlyphFit.Tolerance)
                shift = (width - substitute.Advance) / 2;
        }

        return new GlyphFit(new XMatrix(scale, 0, substitute.IsSlanted ? Const.ItalicSkewAngleSinus : 0, 1, shift, 0), substitute.BoldStroke);
    }

    /// <summary>
    /// Whether the font's glyphs are lines to stroke rather than shapes to fill, and the width of
    /// the pen, in text space before the type size is applied.
    /// </summary>
    /// <exception cref="FontDataNotReadException">The font program is not kept, and the page has read all the font data it may.</exception>
    internal bool TryGetCentrelineWidth(out double width)
    {
        try
        {
            return Source.TryGetCentrelineWidth(out width);
        }
        catch (Exception ex) when (IsAboutTheFont(ex))
        {
            width = 0;
            return false;
        }
    }

    /// <summary>
    /// Whether a Type 0 font's <c>/Encoding</c> sets text vertically: a predefined CMap named for
    /// vertical writing, as <c>/V</c> and every one whose name ends in <c>-V</c> are, or a CMap
    /// stream whose dictionary says <c>/WMode 1</c>.
    /// </summary>
    internal static bool IsVerticalCMap(PdfItem encoding) =>
        PdfItemValues.TryGetName(encoding, out var name)
            ? name == "/V" || name.EndsWith("-V", StringComparison.Ordinal)
            : PdfReference.Dereference(encoding) is PdfDictionary { Stream: not null } cmap
              && PdfItemValues.TryGetLong(cmap.Elements["/WMode"], out var mode) && mode == 1;

    /// <summary>
    /// Whether an exception from a glyph source says the font could not be read, which is
    /// recorded, and not that the process is out of memory, a seam is unset or the page has read
    /// all the font data it may, which are not.
    /// </summary>
    private static bool IsAboutTheFont(Exception ex) =>
        !Unrecoverable.Is(ex) && ex is not UnsetSeamException and not FontDataNotReadException;
}

/// <summary>
/// How a glyph of a face that stands in for a font is drawn: placed by a matrix in text space
/// before the type size, which squeezes, centres or slants it, and stroked on top of its fill
/// where bold is simulated.
/// </summary>
/// <param name="Placement">Applied to the outline before the text state is.</param>
/// <param name="BoldStroke">How wide a pen strokes a filled glyph in its fill colour, in ems, or 0.</param>
internal readonly record struct GlyphFit(XMatrix Placement, double BoldStroke)
{
    /// <summary>How far a face's advance may be from the font's width, in ems, and the glyph still be drawn as it is: PDFium's one thousandth.</summary>
    internal const double Tolerance = 0.001;

    internal static GlyphFit None => new(XMatrix.Identity, 0);
}
