using System;
using PdfPinata.Fonts;
using PdfPinata.Internal;
using TypographyFontProgram = PinataLabs.Typography.FontProgram;
using TypographyFontProgramOptions = PinataLabs.Typography.FontProgramOptions;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What the font resolver is asked for to draw a font with no font program: the families in
/// order, and the style.
/// </summary>
/// <remarks>
/// A request is the key a face and its outlines are kept under, and keys are compared by which
/// object they are. So there is one request for each of the standard 14 fonts, and a document's
/// <see cref="RenderFontCache.RequestFor"/> keeps one for each family and style a composite font
/// or a font fallback names. Those are a document's own, so a file of many font names costs the
/// documents drawn after it nothing.
/// </remarks>
internal sealed class FaceRequest
{
    private const int Italic = 1 << 6, ForceBold = 1 << 18;

    private static readonly FaceRequest[] Standard = BuildStandard();

    private FaceRequest(string name, string[] families, bool isBold, bool isItalic)
    {
        Name = name;
        Families = families;
        IsBold = isBold;
        IsItalic = isItalic;
    }

    /// <summary>What the font is called where a problem with its face is reported.</summary>
    public string Name { get; }

    public string[] Families { get; }

    public bool IsBold { get; }

    public bool IsItalic { get; }

    /// <summary>
    /// The request for one of the standard 14: the family a platform installs in its place, then
    /// its own name.
    /// </summary>
    public static FaceRequest Of(Core14Font face) => Standard[(int)face];

    /// <summary>
    /// The request for a family by name. A PostScript name is asked for with its hyphens as
    /// spaces, which is how <c>MS-Mincho</c> finds the family MS Mincho, and then as it is written.
    /// The spaced name is first because a resolver that answers every family, as
    /// <c>FontResolverBase</c> does unless told to answer null, is never asked for a second.
    /// </summary>
    /// <remarks>A new request each time: <see cref="RenderFontCache.RequestFor"/> is what keeps one.</remarks>
    public static FaceRequest Of(string family, bool isBold, bool isItalic)
    {
        var spaced = family.Replace('-', ' ');
        return new FaceRequest(family, spaced == family ? [family] : [spaced, family], isBold, isItalic);
    }

    /// <summary>
    /// Whether a font with no font program is bold or italic: bold where its descriptor says force
    /// bold, its <c>/FontWeight</c> is 600 or more, or its name says bold; italic where the
    /// descriptor says italic or the name says italic or oblique.
    /// </summary>
    public static (bool IsBold, bool IsItalic) StyleOf(string baseFont, PdfDictionary descriptor)
    {
        var flags = descriptor != null && PdfItemValues.TryGetInteger(descriptor.Elements["/Flags"], out var stated) ? stated : 0;
        var weight = descriptor != null && PdfItemValues.TryGetNumber(descriptor.Elements["/FontWeight"], out var w) ? w : 0;
        var bold = (flags & ForceBold) != 0 || weight >= 600 || baseFont.Contains("bold", StringComparison.OrdinalIgnoreCase);
        var italic = (flags & Italic) != 0 || baseFont.Contains("italic", StringComparison.OrdinalIgnoreCase)
                     || baseFont.Contains("oblique", StringComparison.OrdinalIgnoreCase);
        return (bold, italic);
    }

    private static FaceRequest[] BuildStandard()
    {
        var requests = new FaceRequest[(int)Core14Font.ZapfDingbats + 1];
        for (var i = 0; i < requests.Length; i++)
        {
            var name = Core14Metrics.NameOf((Core14Font)i);
            string[] families = name.StartsWith("Helvetica", StringComparison.Ordinal) ? ["Arial", "Helvetica"]
                : name.StartsWith("Times", StringComparison.Ordinal) ? ["Times New Roman", "Times"]
                : name.StartsWith("Courier", StringComparison.Ordinal) ? ["Courier New", "Courier"]
                : [name];
            requests[i] = new FaceRequest(name, families, name.Contains("Bold"), name.Contains("Italic") || name.Contains("Oblique"));
        }

        return requests;
    }
}

/// <summary>The face the resolver serves for a request, or why there is none.</summary>
internal sealed class SubstituteFace : IFontData
{
    private const int ProgramObjectBytes = 1024;

    /// <summary>The face's font program, or null where the resolver serves none that can be read.</summary>
    public TypographyFontProgram Program { get; private init; }

    /// <summary>Why there is no program, where there is none.</summary>
    public string Unserved { get; private init; }

    /// <summary>
    /// How wide a pen strokes each glyph on top of its fill, in ems, where the resolver says the
    /// face has no bold of its own and bold is to be simulated; otherwise 0.
    /// </summary>
    public double BoldStroke { get; private init; }

    /// <summary>Whether the resolver says the face has no italic of its own and italic is to be simulated.</summary>
    public bool IsSlanted { get; private init; }

    /// <summary>The name the resolver gave the face, by which <see cref="VerticalForms"/> asks for it again.</summary>
    public string FaceName { get; private init; }

    public long HeldBytes => Program != null ? ProgramObjectBytes + Program.RetainedByteCount : 64 + 2L * Unserved.Length;

    public long ReadBytes { get; private init; }

    /// <summary>
    /// Asks the resolver for each family in turn and reads the first face it serves. What the
    /// resolver throws is kept as the reason, except that it is unset, which ends the render.
    /// </summary>
    public static SubstituteFace Read(FaceRequest request)
    {
        var resolver = RequiredSeams.FontResolver;
        var name = request.Name;
        try
        {
            byte[] bytes = null;
            FontResolverInfo info = null;
            foreach (var family in request.Families)
            {
                info = resolver.ResolveTypeface(family, request.IsBold, request.IsItalic);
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
            return new SubstituteFace
            {
                ReadBytes = bytes.Length,
                Program = program,
                FaceName = info.FaceName,
                BoldStroke = request.IsBold && info.MustSimulateBold ? info.BoldSimulation.StrokeWidth : 0,
                IsSlanted = request.IsItalic && info.MustSimulateItalic
            };
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            return new SubstituteFace { ReadBytes = 64, Unserved = $"The font resolver's face for {name} cannot be read: {ex.Message}" };
        }
    }

    /// <summary>What the face says of one of its glyphs, as a font the PDF does not embed is drawn in it.</summary>
    public SubstituteGlyph Of(int glyph)
    {
        var advance = (uint)glyph <= ushort.MaxValue && Program.TryGetAdvanceWidth((ushort)glyph, out var width)
            ? width * Program.FontMatrix.M11
            : double.NaN;
        return new SubstituteGlyph(advance, BoldStroke, IsSlanted);
    }

    /// <summary>The glyph a face has for a character, through its Unicode <c>cmap</c>: false where it has none.</summary>
    public static bool TryGetGlyph(TypographyFontProgram program, int character, out ushort glyph) =>
        FromCmap(program, 3, 10, character, out glyph) || FromCmap(program, 3, 1, character, out glyph)
        || FromCmap(program, 0, 4, character, out glyph) || FromCmap(program, 0, 3, character, out glyph);

    public static bool FromCmap(TypographyFontProgram program, ushort platform, ushort encoding, int character, out ushort glyph) =>
        program.TryGetGlyphIdFromCmap(platform, encoding, character, out glyph) && glyph != 0;
}
