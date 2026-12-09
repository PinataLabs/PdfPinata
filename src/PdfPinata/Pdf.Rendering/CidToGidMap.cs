using System.IO;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A <c>/CIDToGIDMap</c> stream as the document keeps it: two bytes for each CID.
/// </summary>
/// <remarks>
/// ISO 32000-1 gives the map to a <c>CIDFontType2</c> font, and files give that font a CFF
/// program as well as a TrueType one. Ghostscript applies the map to either, so both sources
/// read it here.
/// </remarks>
internal sealed class CidToGidMap : IFontData
{
    private byte[] _map;

    public long HeldBytes => 64 + (_map?.Length ?? 0);

    public long ReadBytes { get; private init; }

    /// <summary>
    /// The glyph a <c>CIDFontType2</c> font's <c>/CIDToGIDMap</c> maps a CID to: the CID itself
    /// under <c>/Identity</c>, which is what an absent entry means, or else what the stream
    /// says, or -1 for a CID past its end. A CID mapped to glyph 0 draws glyph 0, as viewers do:
    /// some files keep a real glyph there, such as a check box's tick.
    /// </summary>
    /// <param name="descendant">The <c>CIDFontType2</c> font.</param>
    /// <param name="cid">The CID.</param>
    /// <param name="cache">What keeps the decoded stream.</param>
    /// <exception cref="InvalidDataException">The stream cannot be decoded.</exception>
    internal static int GlyphOf(PdfDictionary descendant, int cid, RenderFontCache cache)
    {
        if (PdfReference.Dereference(descendant.Elements["/CIDToGIDMap"]) is not PdfDictionary stream)
            return cid;

        var map = cache.Data(FontDataKind.CidToGidMap, stream, Read)._map
                  ?? throw new InvalidDataException("The font's /CIDToGIDMap stream cannot be decoded.");
        var at = 2 * cid;
        return at + 1 < map.Length ? map[at] << 8 | map[at + 1] : -1;
    }

    /// <summary>Reads the stream as far as the last CID there can be. One that cannot be decoded is kept as that.</summary>
    private static CidToGidMap Read(PdfDictionary stream)
    {
        EmbeddedTrueTypeGlyphSource.TryRead(stream, 2 * (FontWidths.MaximumCid + 1), out var map, out _, out var decoded);
        return new CidToGidMap { _map = map, ReadBytes = decoded };
    }
}
