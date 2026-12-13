using System;
using PdfPinata.Fonts;
using PdfPinata.Internal;
using TypographyFontProgram = PinataLabs.Typography.FontProgram;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The glyphs of a composite font with no font program, drawn in the face
/// <c>GlobalFontSettings.FontResolver</c> serves for its <c>/BaseFont</c>, and for a character
/// that face lacks in a family <c>GlobalFontSettings.FontFallback</c> names.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which glyph.</b> A face is asked for a glyph by character, and a CID is not one. The
/// character is what <see cref="CompositeEncoding.CharacterOf"/> answers: the font's
/// <c>/ToUnicode</c>, or else Adobe's table for the font's ordering. A CID neither gives a
/// character has no glyph, and is reported with that reason.
/// </para>
/// <para>
/// <b>Which face.</b> The resolver is asked for the family <c>/BaseFont</c> names, less a subset
/// tag and a style after a comma, in the bold and italic <see cref="FaceRequest.StyleOf"/> reads.
/// A name in the legacy code page of the font's ordering is decoded first (<see cref="LegacyFontNames"/>).
/// A resolver that answers every family, as <c>FontResolverBase</c> does unless told to answer
/// null, serves a face with no glyph for the text of a font it does not have. So each character
/// the face lacks is asked of the font fallback, as text that is drawn is, and the first family it
/// names whose face has the glyph draws it. With no fallback set, the families
/// <see cref="DefaultCjkFamilies"/> lists for the font's ordering are asked instead. Where none
/// has it, the character is not drawn and is reported.
/// </para>
/// <para>
/// <b>The widths are the font's.</b> The text is placed by <c>/W</c> and <c>/DW</c>, where its
/// producer laid it out, and each glyph is fitted to its width as pdf.js and PDFium fit one: a
/// glyph of the face wider than the width is squeezed across to it, and a narrower one is centred
/// in it (<see cref="RenderFont"/>). A bold or italic the resolver says to simulate is drawn by
/// stroking or slanting the glyph. In vertical writing a glyph is the face's vertical form of the
/// character where it has one (<see cref="VerticalForms"/>).
/// </para>
/// <para>
/// Nothing is kept here. A face is kept by the document's <see cref="RenderFontCache"/> under
/// its request, and each glyph's outline under the request of the face it came from, so fonts
/// drawn in one face share both.
/// </para>
/// </remarks>
internal sealed class SubstituteCidGlyphSource : PageGlyphSource
{
    private const int Serif = 1 << 1;

    private static readonly object NothingToDraw = new();

    private readonly RenderFontCache _cache;
    private readonly CompositeEncoding _encoding;
    private readonly FaceRequest _request;
    private readonly bool _isSerif;
    private readonly bool _isVertical;

    private SubstituteCidGlyphSource(CompositeEncoding encoding, FaceRequest request, bool isSerif, bool isVertical, RenderFontCache cache)
    {
        _encoding = encoding;
        _request = request;
        _isSerif = isSerif;
        _isVertical = isVertical;
        _cache = cache;
    }

    /// <summary>Reads the font's dictionaries, and nothing else: no seam, and no face.</summary>
    internal static SubstituteCidGlyphSource For(PdfDictionary font, PdfDictionary descendant, PdfDictionary descriptor,
        CompositeEncoding encoding, RenderFontCache cache)
    {
        var baseFont = descendant.Elements.GetNameOrEmpty("/BaseFont");
        if (baseFont.Length == 0)
            baseFont = font.Elements.GetNameOrEmpty("/BaseFont");
        baseFont = baseFont.TrimStart('/');
        if (baseFont.Length > 7 && baseFont[6] == '+')
            baseFont = baseFont.Substring(7);

        var (isBold, isItalic) = FaceRequest.StyleOf(baseFont, descriptor);
        var comma = baseFont.IndexOf(',');
        var family = LegacyFontNames.FamilyOf(comma >= 0 ? baseFont.Substring(0, comma) : baseFont, encoding.Ordering);
        var isSerif = descriptor != null && PdfItemValues.TryGetInteger(descriptor.Elements["/Flags"], out var flags) && (flags & Serif) != 0;
        return new SubstituteCidGlyphSource(encoding, cache.RequestFor(family.Length > 0 ? family : "a font with no name", isBold, isItalic), isSerif,
            RenderFont.IsVerticalCMap(font.Elements["/Encoding"]), cache);
    }

    public override PagePath GetOutline(int code)
    {
        var chosen = Choose(code, _encoding.IsIdentity ? code : null);
        return chosen.Owner == null ? null : OutlineOf(chosen);
    }

    internal override ChosenGlyph Choose(int code, int? shown)
    {
        var character = _encoding.CharacterOf(shown, code);
        if (character <= 0)
            return ChosenGlyph.None("Nothing says what character a CID of the font stands for, so no face can be asked for its glyph.");

        var face = FaceOf(_request);
        if (face.Program != null && SubstituteFace.TryGetGlyph(face.Program, character, out var glyph))
            return Chosen(_request, face, character, glyph);

        if (character <= char.MaxValue && char.IsWhiteSpace((char)character))
            return new ChosenGlyph(NothingToDraw, 0);

        var families = GlobalFontSettings.FontFallback is { } fallback
            ? fallback.FamiliesFor(character, _request.IsBold, _request.IsItalic)
            : DefaultCjkFamilies.For(_encoding.Ordering, _isSerif) is { } defaults
                ? _cache.Data(FontDataKind.DistinctFaces, defaults, DistinctFaces.Of).Families
                : null;
        if (families != null)
        {
            foreach (var family in families)
            {
                if (string.IsNullOrWhiteSpace(family))
                    continue;

                var request = _cache.RequestFor(family, _request.IsBold, _request.IsItalic);
                var other = FaceOf(request);
                if (other.Program is { } program && SubstituteFace.TryGetGlyph(program, character, out glyph))
                    return Chosen(request, other, character, glyph);
            }
        }

        return ChosenGlyph.None(face.Program == null
            ? face.Unserved + " No font fallback names a family that has them either."
            : $"The font resolver's face for {_request.Name} has no glyph for a character the text shows, and no font fallback names a family that has.");
    }

    internal override PagePath OutlineOf(ChosenGlyph chosen)
    {
        if (ReferenceEquals(chosen.Owner, NothingToDraw))
            return PagePath.Empty;

        var request = (FaceRequest)chosen.Owner;
        var face = FaceOf(request);
        var program = face.Program ?? throw new InvalidOperationException(face.Unserved);
        var sink = new EmbeddedFontProgramGlyphSource.PathSink(program.FontMatrix);
        if (!program.TryWriteOutline((ushort)chosen.Glyph, ref sink))
            throw new InvalidOperationException($"The font resolver's face for {request.Name} has no outline for a glyph.");
        return sink.ToPath();
    }

    /// <summary>A face's glyph for a character, or in vertical writing its vertical form.</summary>
    private ChosenGlyph Chosen(FaceRequest request, SubstituteFace face, int character, ushort glyph) =>
        new(request, _isVertical ? _cache.Data(FontDataKind.VerticalForms, request, _ => VerticalForms.Read(face)).Of(character, glyph) : glyph);

    internal override SubstituteGlyph? SubstituteOf(ChosenGlyph chosen) =>
        chosen.Owner is FaceRequest request && FaceOf(request).Program != null ? FaceOf(request).Of(chosen.Glyph) : null;

    /// <exception cref="UnsetSeamException">No resolver is set.</exception>
    private SubstituteFace FaceOf(FaceRequest request) => _cache.Data(FontDataKind.SubstituteFace, request, SubstituteFace.Read);
}
