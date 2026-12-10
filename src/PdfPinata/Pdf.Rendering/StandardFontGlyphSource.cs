using System;
using PdfPinata.Fonts;
using PdfPinata.Fonts.OpenType;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;
using TypographyFontProgram = PinataLabs.Typography.FontProgram;
using TypographyFontProgramOptions = PinataLabs.Typography.FontProgramOptions;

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
/// <b>Nothing is read from the face but outlines.</b> Widths are the font's <c>/Widths</c> or
/// Adobe's, from <see cref="Core14Metrics"/>, so the text is placed where its producer laid it out
/// whichever face draws it. A bold or italic the resolver says to simulate is not simulated.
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
    private const int FixedPitch = 1, Serif = 1 << 1, Italic = 1 << 6, ForceBold = 1 << 18;

    private readonly RenderFontCache _cache;
    private readonly PdfDictionary _font;
    private readonly Core14Font _face;

    private StandardFontGlyphSource(PdfDictionary font, Core14Font face, RenderFontCache cache)
    {
        _font = font;
        _face = face;
        _cache = cache;
    }

    /// <summary>Reads the font dictionary and its descriptor, and nothing else: no seam, and no face.</summary>
    internal static StandardFontGlyphSource For(PdfDictionary font, PdfDictionary descriptor, RenderFontCache cache) =>
        new(font, FaceOf(font.Elements.GetNameOrEmpty("/BaseFont").TrimStart('/'), descriptor), cache);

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
        if (character > 0 && (FromCmap(program, 3, 10, character, out glyph) || FromCmap(program, 3, 1, character, out glyph)
                              || FromCmap(program, 0, 4, character, out glyph) || FromCmap(program, 0, 3, character, out glyph)))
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
        program.TryGetGlyphIdFromCmap(platform, encoding, character, out glyph) && glyph != 0;

    /// <summary>Which of the 14 a font is drawn as: the one its name says, or the nearest by its descriptor.</summary>
    private static Core14Font FaceOf(string baseFont, PdfDictionary descriptor)
    {
        if (Core14Metrics.TryResolve(baseFont, out var face))
            return face;

        var flags = descriptor != null && PdfItemValues.TryGetInteger(descriptor.Elements["/Flags"], out var stated) ? stated : 0;
        var weight = descriptor != null && PdfItemValues.TryGetNumber(descriptor.Elements["/FontWeight"], out var w) ? w : 0;
        var bold = (flags & ForceBold) != 0 || weight >= 600 || baseFont.IndexOf("bold", StringComparison.OrdinalIgnoreCase) >= 0;
        var italic = (flags & Italic) != 0 || baseFont.IndexOf("italic", StringComparison.OrdinalIgnoreCase) >= 0
                     || baseFont.IndexOf("oblique", StringComparison.OrdinalIgnoreCase) >= 0;
        var family = (flags & FixedPitch) != 0 ? "Courier" : (flags & Serif) != 0 ? "Times" : "Helvetica";
        Core14Metrics.TryPick(family, bold, italic, out face);
        return face;
    }

    /// <summary>What the resolver is asked for to draw one of the 14: the families in order, and the style.</summary>
    private sealed class FaceRequest
    {
        private static readonly FaceRequest[] Requests = Build();

        private FaceRequest(Core14Font face)
        {
            Face = face;
            var name = Core14Metrics.NameOf(face);
            IsBold = name.Contains("Bold");
            IsItalic = name.Contains("Italic") || name.Contains("Oblique");
            Families = name.StartsWith("Helvetica", StringComparison.Ordinal) ? ["Arial", "Helvetica"]
                : name.StartsWith("Times", StringComparison.Ordinal) ? ["Times New Roman", "Times"]
                : name.StartsWith("Courier", StringComparison.Ordinal) ? ["Courier New", "Courier"]
                : [name];
        }

        public Core14Font Face { get; }

        public string[] Families { get; }

        public bool IsBold { get; }

        public bool IsItalic { get; }

        public static FaceRequest Of(Core14Font face) => Requests[(int)face];

        private static FaceRequest[] Build()
        {
            var requests = new FaceRequest[(int)Core14Font.ZapfDingbats + 1];
            for (var i = 0; i < requests.Length; i++)
                requests[i] = new FaceRequest((Core14Font)i);
            return requests;
        }
    }

    /// <summary>The face the resolver serves for a request, or why there is none.</summary>
    private sealed class SubstituteFace : IFontData
    {
        private const int ProgramObjectBytes = 1024;

        /// <summary>The face's font program, or null where the resolver serves none that can be read.</summary>
        public TypographyFontProgram Program { get; private init; }

        /// <summary>Why there is no program, where there is none.</summary>
        public string Unserved { get; private init; }

        public long HeldBytes => Program != null ? ProgramObjectBytes + Program.RetainedByteCount : 64 + 2L * Unserved.Length;

        public long ReadBytes { get; private init; }

        /// <summary>
        /// Asks the resolver for each family in turn and reads the first face it serves. What the
        /// resolver throws is kept as the reason, except that it is unset, which ends the render.
        /// </summary>
        public static SubstituteFace Read(FaceRequest request)
        {
            var resolver = RequiredSeams.FontResolver;
            var name = Core14Metrics.NameOf(request.Face);
            try
            {
                byte[] bytes = null;
                foreach (var family in request.Families)
                {
                    var info = resolver.ResolveTypeface(family, request.IsBold, request.IsItalic);
                    if (info != null)
                    {
                        bytes = resolver.GetFont(info.FaceName);
                        break;
                    }
                }

                if (bytes == null)
                    return new SubstituteFace { ReadBytes = 64, Unserved = $"The font resolver serves no face for {name}, so its glyphs are not drawn." };

                var limit = RenderFontCache.ProgramByteLimit;
                if (bytes.Length > limit)
                {
                    return new SubstituteFace
                    {
                        ReadBytes = bytes.Length,
                        Unserved = $"The font resolver's face for {name} is larger than {limit >> 20} MiB, and is not read."
                    };
                }

                var program = TypographyFontProgram.Load(bytes, new TypographyFontProgramOptions { MaxRetainedBytes = limit });
                return new SubstituteFace { ReadBytes = bytes.Length, Program = program };
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                return new SubstituteFace { ReadBytes = 64, Unserved = $"The font resolver's face for {name} cannot be read: {ex.Message}" };
            }
        }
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
