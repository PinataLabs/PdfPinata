using System;
using System.Collections.Generic;
using System.IO;
using PdfPinata.Internal;
using TypographyFont = PinataLabs.Typography.Font;
using TypographyFontCollection = PinataLabs.Typography.FontCollection;
using TypographyShaper = PinataLabs.Typography.TextShaper;
using TypographyShapingFeature = PinataLabs.Typography.ShapingFeature;
using TypographyShapingOptions = PinataLabs.Typography.ShapingOptions;
using TypographyTag = PinataLabs.Typography.Tables.AdvancedTypographic.Tag;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The glyphs a face that stands in for a font in vertical writing has for characters set
/// upright there: what its <c>vert</c> and <c>vrt2</c> features substitute, as PDFium reads them.
/// A comma, a full stop, brackets and the long vowel mark are turned or moved for vertical text.
/// </summary>
/// <remarks>
/// <para>
/// <c>PinataLabs.Typography</c> runs the face's <c>GSUB</c>. A character is shaped alone with the
/// two features on and with them as the script plans, and where the glyphs differ the first is its
/// vertical form; so a feature the script turns on, such as <c>locl</c>, changes nothing here.
/// </para>
/// <para>
/// The face is the font resolver's and not the PDF's, so the open Typography#209, a hostile font
/// that makes shaping run without end, is no way in for a file. The face is read again from the
/// resolver by its face name the first time a vertical form is asked for, and each character's
/// answer is kept.
/// </para>
/// </remarks>
internal sealed class VerticalForms : IFontData
{
    private static readonly TypographyShapingOptions Vertical = new()
    {
        Features = [new TypographyShapingFeature(TypographyTag.Parse("vert"), true), new TypographyShapingFeature(TypographyTag.Parse("vrt2"), true)]
    };

    private static readonly TypographyShapingOptions Planned = new();

    private readonly TypographyFont _font;
    private readonly Dictionary<int, ushort> _forms = [];
    private readonly long _bytes;

    private VerticalForms(TypographyFont font, long bytes)
    {
        _font = font;
        _bytes = bytes;
    }

    public long HeldBytes => 64 + _bytes + 16L * _forms.Count;

    public long ReadBytes => _bytes;

    /// <summary>Reads the face a request was served, or none where it cannot be read, in which case every glyph is its own vertical form.</summary>
    /// <exception cref="UnsetSeamException">No resolver is set.</exception>
    public static VerticalForms Read(SubstituteFace face)
    {
        var resolver = RequiredSeams.FontResolver;
        try
        {
            var bytes = face.FaceName != null ? resolver.GetFont(face.FaceName) : null;
            if (bytes == null || bytes.Length > RenderFontCache.ProgramByteLimit)
                return new VerticalForms(null, 0);

            using var stream = new MemoryStream(bytes, writable: false);
            var family = new TypographyFontCollection().Add(stream);
            return new VerticalForms(family.CreateFont(1000), bytes.Length);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            return new VerticalForms(null, 0);
        }
    }

    /// <summary>The glyph the face sets a character in vertically, which is <paramref name="glyph"/> where it has no other.</summary>
    public ushort Of(int character, ushort glyph)
    {
        if (_font == null)
            return glyph;

        lock (_forms)
        {
            if (_forms.TryGetValue(character, out var known))
                return known == 0 ? glyph : known;

            ushort form = 0;
            try
            {
                var text = char.ConvertFromUtf32(character).AsSpan();
                var vertical = TypographyShaper.Shape(_font, text, Vertical);
                var planned = TypographyShaper.Shape(_font, text, Planned);
                if (vertical.Length == 1 && planned.Length == 1 && vertical[0].GlyphId != planned[0].GlyphId && planned[0].GlyphId == glyph)
                    form = vertical[0].GlyphId;
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                // A face whose GSUB cannot be read has no vertical forms.
            }

            _forms[character] = form;
            return form == 0 ? glyph : form;
        }
    }
}
