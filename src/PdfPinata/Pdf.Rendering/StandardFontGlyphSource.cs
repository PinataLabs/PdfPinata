using System;
using PdfPinata.Fonts;
using PdfPinata.Fonts.OpenType;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;
using TypographyFontProgram = PinataLabs.Typography.FontProgram;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The glyphs of a simple font with no font program, drawn in the face
/// <c>GlobalFontSettings.FontResolver</c> serves for the standard 14 font it is, or for the nearest
/// one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which of the 14.</b> A <c>/BaseFont</c> that <see cref="Core14Metrics.TryResolve"/> knows is
/// that font, aliases such as <c>Arial,Bold</c> included. Any other font is drawn in the nearest
/// of Helvetica, Times and Courier, chosen by its descriptor's flags as pdf.js and MuPDF choose
/// one: Courier where they say fixed pitch, Times where they say serif, and Helvetica otherwise; bold where they say
/// force bold, its <c>/FontWeight</c> is 600 or more, or its name says bold; italic where they say
/// italic or its name says italic or oblique. A symbolic font is substituted the same way, and a
/// code whose glyph the face lacks is reported as a missing glyph.
/// </para>
/// <para>
/// <b>Which face.</b> The resolver is asked for the families a platform installs in their place,
/// then for the standard name: Arial, then Helvetica; Times New Roman, then Times; Courier New,
/// then Courier. The substitute comes first because a resolver that answers an unknown family with
/// a face of its own, as <c>FontResolverBase</c> does unless told to answer null, would otherwise
/// answer Helvetica with a face of no relation to it. Symbol and ZapfDingbats are asked for by
/// name, and nothing is bundled for them. A family the resolver answers null for leaves the glyphs
/// undrawn and reported. The face may hold TrueType or CFF outlines.
/// </para>
/// <para>
/// <b>Which glyph.</b> A code's glyph name is the one <c>/Differences</c> or the named base
/// encoding gives it, or else the one the standard 14 font's built-in encoding gives it. The glyph
/// is found by that name in the face (its <c>post</c> table or CFF charset), or else by the
/// name's character through its Unicode <c>cmap</c>, and for Symbol and ZapfDingbats through a
/// symbol <c>cmap</c> by the code itself.
/// </para>
/// <para>
/// <b>The widths are the font's.</b> Widths are the font's <c>/Widths</c> or Adobe's, from
/// <see cref="Core14Metrics"/>, so the text is placed where its producer laid it out whichever
/// face draws it. A font that is not one of the 14 by name has each glyph fitted to its width, as
/// pdf.js and PDFium fit one: squeezed across where the face's glyph is wider, centred where it is
/// narrower. A bold or italic the resolver says to simulate is drawn by stroking or slanting the glyph.
/// </para>
/// <para>
/// The resolver is read when the first glyph is drawn and not before, so a page that shows such a
/// font only as invisible text renders with none set. The face is kept by the document's
/// <see cref="RenderFontCache"/> under the request, so every font dictionary drawn in one face
/// shares it and its outlines. It is kept by request and not by resolver: what a resolver answered,
/// a face or none, stands for that document until the cache lets go of it, even if another
/// resolver is set in between.
/// </para>
/// </remarks>
internal sealed class StandardFontGlyphSource : PageGlyphSource
{
    private const int FixedPitch = 1, Serif = 1 << 1;

    private readonly RenderFontCache _cache;
    private readonly PdfDictionary _font;
    private readonly Core14Font _face;
    private readonly bool _isNamed;

    private StandardFontGlyphSource(PdfDictionary font, Core14Font face, bool isNamed, RenderFontCache cache)
    {
        _font = font;
        _face = face;
        _isNamed = isNamed;
        _cache = cache;
    }

    /// <summary>Reads the font dictionary and its descriptor, and nothing else: no seam, and no face.</summary>
    internal static StandardFontGlyphSource For(PdfDictionary font, PdfDictionary descriptor, RenderFontCache cache)
    {
        var baseFont = font.Elements.GetNameOrEmpty("/BaseFont").TrimStart('/');
        var isNamed = Core14Metrics.TryResolve(baseFont, out _);
        return new(font, FaceOf(baseFont, descriptor), isNamed, cache);
    }

    public override PagePath GetOutline(int code)
    {
        var glyph = GlyphOf(code);
        return glyph < 0 ? null : OutlineOfGlyph(glyph);
    }

    internal override int GlyphOf(int code)
    {
        if ((uint)code > 255)
            return -1;

        var program = Program;
        return _cache.Data(FontDataKind.SimpleGlyphs, _font, static _ => new ChosenGlyphs())
            .GlyphOf(code, this, program);
    }

    internal override PagePath OutlineOfGlyph(int glyph)
    {
        var program = Program;
        var sink = new EmbeddedFontProgramGlyphSource.PathSink(program.FontMatrix);
        if ((uint)glyph > ushort.MaxValue || !program.TryWriteOutline((ushort)glyph, ref sink))
            throw new InvalidOperationException($"The font resolver's face for {Core14Metrics.NameOf(_face)} has no outline for a glyph.");
        return sink.ToPath();
    }

    /// <summary>
    /// The face's own advance for a glyph, except for a font that is one of the 14 by name: the
    /// faces a platform installs for those have their widths, as pdf.js and PDFium assume.
    /// </summary>
    internal override SubstituteGlyph? SubstituteOf(ChosenGlyph chosen)
    {
        var face = _cache.Data(FontDataKind.SubstituteFace, FaceRequest.Of(_face), SubstituteFace.Read);
        if (face.Program == null)
            return null;
        var glyph = face.Of(chosen.Glyph);
        return _isNamed ? glyph with { Advance = double.NaN } : glyph;
    }

    /// <summary>The request the face is kept under: one for each of the 14, shared by every document.</summary>
    internal override object OutlineOwner => FaceRequest.Of(_face);

    /// <summary>The face, read through the resolver where the document does not hold it.</summary>
    /// <exception cref="UnsetSeamException">No resolver is set.</exception>
    /// <exception cref="InvalidOperationException">The resolver serves no face, or one that cannot be read.</exception>
    private TypographyFontProgram Program
    {
        get
        {
            var face = _cache.Data(FontDataKind.SubstituteFace, FaceRequest.Of(_face), SubstituteFace.Read);
            return face.Program ?? throw new InvalidOperationException(face.Unserved);
        }
    }

    private int Choose(int code, TypographyFontProgram program)
    {
        var encoding = _cache.Data(FontDataKind.Encoding, _font, EncodedGlyphNames.Of);
        var name = encoding.NameOf(code) ?? (encoding.HasBaseEncoding ? null : Core14Metrics.GlyphNameOf(_face, code));
        if (name is null or ".notdef")
            return -1;
        if (program.TryGetGlyphId(name.AsSpan(), out var glyph))
            return glyph;

        var character = TrueTypeGlyphs.CharacterOf(name);
        if (character > 0 && SubstituteFace.TryGetGlyph(program, character, out glyph))
            return glyph;

        // A symbol font for Windows maps the codes of its own encoding from U+F000. That is the code
        // the built-in encoding gives the name, which is not the shown code where /Differences
        // renamed it.
        if (!Core14Metrics.IsSymbolic(_face))
            return -1;
        var builtIn = Core14Metrics.CodeOf(_face, name);
        return builtIn >= 0 && (FromCmap(program, 3, 0, 0xF000 | builtIn, out glyph) || FromCmap(program, 3, 0, builtIn, out glyph))
            ? glyph
            : -1;
    }

    private static bool FromCmap(TypographyFontProgram program, ushort platform, ushort encoding, int character, out ushort glyph) =>
        SubstituteFace.FromCmap(program, platform, encoding, character, out glyph);

    /// <summary>Which of the 14 a font is drawn as: the one its name says, or the nearest by its descriptor.</summary>
    private static Core14Font FaceOf(string baseFont, PdfDictionary descriptor)
    {
        if (Core14Metrics.TryResolve(baseFont, out var face))
            return face;

        var flags = descriptor != null && PdfItemValues.TryGetInteger(descriptor.Elements["/Flags"], out var stated) ? stated : 0;
        var (bold, italic) = FaceRequest.StyleOf(baseFont, descriptor);
        var family = (flags & FixedPitch) != 0 ? "Courier" : (flags & Serif) != 0 ? "Times" : "Helvetica";
        Core14Metrics.TryPick(family, bold, italic, out face);
        return face;
    }

    /// <summary>The glyph chosen for each code of one font dictionary so far. Of a fixed size.</summary>
    private sealed class ChosenGlyphs : IFontData
    {
        private const int NotChosen = int.MinValue;

        private readonly int[] _chosen = new int[256];

        public ChosenGlyphs() => Array.Fill(_chosen, NotChosen);

        public long HeldBytes => 64 + 4 * 256;

        public long ReadBytes => HeldBytes;

        public int GlyphOf(int code, StandardFontGlyphSource source, TypographyFontProgram program)
        {
            if (_chosen[code] == NotChosen)
                _chosen[code] = source.Choose(code, program);
            return _chosen[code];
        }
    }
}
