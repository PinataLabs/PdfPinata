using PdfPinata.Pdf.Advanced;
using GlyphNameEncodings = PinataLabs.Typography.Unicode.GlyphNameEncodings;
using NamedEncoding = PinataLabs.Typography.Unicode.SimpleFontEncoding;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The glyph name a simple font's <c>/Encoding</c> gives each code: the name <c>/Differences</c>
/// gives it, or else the one its named base encoding gives it.
/// </summary>
/// <remarks>
/// A code this names nothing for is left to the font's own encoding: the one its font program
/// carries, or a standard 14 font's. Which glyph that is, is the font's to say, so it is not here.
/// The document's <see cref="RenderFontCache"/> keeps one of these for each font dictionary.
/// </remarks>
internal sealed class EncodedGlyphNames : IFontData
{
    private readonly NamedEncoding? _baseEncoding;
    private readonly string[] _differences = new string[256];
    private readonly long _nameBytes;

    private EncodedGlyphNames(PdfDictionary font)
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
    }

    /// <summary>Reads a simple font dictionary's <c>/Encoding</c>.</summary>
    internal static EncodedGlyphNames Of(PdfDictionary font) => new(font);

    /// <summary>Whether the font names a base encoding, which every code not in <c>/Differences</c> is read by.</summary>
    internal bool HasBaseEncoding => _baseEncoding != null;

    public long HeldBytes => 512 + 8 * 256 + _nameBytes;

    public long ReadBytes => HeldBytes;

    /// <summary>
    /// The glyph name of a code, without its solidus, or null where neither <c>/Differences</c>
    /// nor a named base encoding gives the code one. <c>.notdef</c> is a name like any other.
    /// </summary>
    internal string NameOf(int code)
    {
        if ((uint)code > 255)
            return null;
        if (_differences[code] != null)
            return _differences[code];
        return _baseEncoding is { } named ? GlyphNameEncodings.GetGlyphName(named, (byte)code) : null;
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
