using System;
using System.Text;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What a code of one composite font means: the CID its <c>/Encoding</c> CMap maps it to, and the
/// character that stands for.
/// </summary>
/// <remarks>
/// <para>
/// <b>The CID.</b> <c>Identity-H</c> and <c>Identity-V</c> say the code is the CID. A CMap stream
/// is read for its <c>cidchar</c> and <c>cidrange</c> entries (<see cref="CidMap"/>), and a
/// predefined CMap of ISO 32000-1 Table 118 is known by name (<see cref="PredefinedCidMaps"/>).
/// A name this version has no data for is read as <c>Identity</c> is, and <see cref="Note"/> says so.
/// </para>
/// <para>
/// <b>The character.</b> What <c>/ToUnicode</c> maps the code to, where that is one character or composes to one.
/// Otherwise the character Adobe gives the CID in the font's ordering, where that is Adobe-Japan1,
/// Adobe-GB1, Adobe-CNS1, Adobe-Korea1 or Adobe-KR. A predefined CMap's CIDs are of its own ordering
/// whatever the font's <c>/CIDSystemInfo</c> says. This is how pdf.js reads such a font, and it is
/// the same for a font with a font program as for one with none.
/// </para>
/// <para>
/// This keeps nothing it reads: references and names alone, as <see cref="RenderFont"/> does.
/// </para>
/// </remarks>
internal sealed class CompositeEncoding
{
    private readonly RenderFontCache _cache;
    private readonly PdfDictionary _toUnicode;
    private readonly PdfDictionary _stream;
    private readonly string _predefined;
    private readonly string _ordering;

    private CompositeEncoding(RenderFontCache cache, PdfDictionary toUnicode, PdfDictionary stream, string predefined, string ordering, string note)
    {
        _cache = cache;
        _toUnicode = toUnicode;
        _stream = stream;
        _predefined = predefined;
        _ordering = ordering;
        Note = note;
    }

    /// <summary>The ordering the font's CIDs are of, as <c>/CIDSystemInfo</c> writes it, or null.</summary>
    internal string Ordering => _ordering;

    /// <summary>Whether a code is its CID.</summary>
    internal bool IsIdentity => _stream == null && _predefined == null;

    /// <summary>What about the encoding is not read as written, or null.</summary>
    internal string Note { get; }

    /// <summary>Reads the font's dictionaries, and no stream and no table.</summary>
    /// <param name="font">The Type 0 font.</param>
    /// <param name="descendant">Its descendant, or null.</param>
    /// <param name="toUnicode">Its <c>/ToUnicode</c> stream, or null.</param>
    /// <param name="cache">What keeps what is read from the font.</param>
    internal static CompositeEncoding Of(PdfDictionary font, PdfDictionary descendant, PdfDictionary toUnicode, RenderFontCache cache)
    {
        var encoding = font.Elements["/Encoding"];
        string ordering = null;
        (PdfReference.Dereference(descendant?.Elements["/CIDSystemInfo"]) as PdfDictionary)?.Elements.TryGetString("/Ordering", out ordering);
        if (PdfReference.Dereference(encoding) is PdfDictionary { Stream: not null } stream)
            return new CompositeEncoding(cache, toUnicode, stream, null, ordering, null);

        if (!PdfItemValues.TryGetName(encoding, out var name))
            return new CompositeEncoding(cache, toUnicode, null, null, ordering, "The font has no /Encoding. Each code is read as the CID.");
        if (name is "/Identity-H" or "/Identity-V")
            return new CompositeEncoding(cache, toUnicode, null, null, ordering, null);

        return PredefinedCidMaps.OrderingOf(name) is { } ofMap
            ? new CompositeEncoding(cache, toUnicode, null, name, ofMap, null)
            : new CompositeEncoding(cache, toUnicode, null, null, ordering,
                $"The font's CMap, {name.Substring(1)}, is not one this version has. Each code is read as the CID.");
    }

    /// <summary>The CID a code means: 0 where the CMap does not map it.</summary>
    /// <exception cref="FontDataNotReadException">The CMap is not kept, and the page has read all the font data it may.</exception>
    internal int CidOf(int code) =>
        _predefined != null ? Math.Max(0, PredefinedCidMaps.Of(_predefined).CidOf((uint)code))
        : _stream != null ? Map.CidOf(code)
        : code;

    /// <summary>What about the CMap stream was not read, or null. It reads the stream.</summary>
    /// <exception cref="FontDataNotReadException">The CMap is not kept, and the page has read all the font data it may.</exception>
    internal string MapNote => _stream != null ? Map.Note : null;

    /// <summary>
    /// The character a code is drawn as, as a Unicode code point, or 0 where nothing says.
    /// </summary>
    /// <remarks>
    /// What <c>/ToUnicode</c> maps the code to, where that is one character once composed, as a
    /// kana and a separate voiced sound mark are; else the character the font's ordering gives
    /// the CID; else the first of the characters <c>/ToUnicode</c> gives, which is what pdf.js and
    /// PDFium draw for a ligature.
    /// </remarks>
    /// <param name="code">The code as shown, or null where only its CID is known.</param>
    /// <param name="cid">Its CID.</param>
    /// <exception cref="FontDataNotReadException">The data is not kept, and the page has read all the font data it may.</exception>
    internal int CharacterOf(int? code, int cid)
    {
        var first = 0;
        if (code is { } shown && _toUnicode != null
            && _cache.Data(FontDataKind.ToUnicode, _toUnicode, RenderFont.ReadToUnicode)[shown] is { Length: > 0 } text)
        {
            if (OneCharacterOf(text) is > 0 and var said)
                return said;
            first = ScalarAt(text, 0, out _);
        }

        return PredefinedCidMaps.CharactersOf(_ordering)?.Of(cid) is > 0 and var ofOrdering ? ofOrdering : first;
    }

    private CidMap Map => _cache.Data(FontDataKind.CidMap, _stream, CidMap.Read);

    /// <summary>
    /// The character a text is, alone or before its variation selector, or composed by Unicode
    /// normalization form C; or 0 for any other text.
    /// </summary>
    private static int OneCharacterOf(string text)
    {
        var first = ScalarAt(text, 0, out var length);
        if (first <= 0 || length == text.Length)
            return first;

        var selector = ScalarAt(text, length, out var selectorLength);
        if (selector is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF && length + selectorLength == text.Length)
            return first;

        var composed = Composed(text);
        return composed.Length < text.Length && ScalarAt(composed, 0, out length) is > 0 and var one && length == composed.Length ? one : 0;
    }

    private static string Composed(string text)
    {
        try
        {
            return text.Normalize(NormalizationForm.FormC);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or ArgumentException)
        {
            // Invariant globalization may not normalize, and an unpaired surrogate cannot be.
            return text;
        }
    }

    private static int ScalarAt(string text, int at, out int length)
    {
        length = 1;
        if (!char.IsSurrogate(text[at]))
            return text[at];
        if (at + 1 >= text.Length || !char.IsSurrogatePair(text[at], text[at + 1]))
            return 0;

        length = 2;
        return char.ConvertToUtf32(text[at], text[at + 1]);
    }
}
