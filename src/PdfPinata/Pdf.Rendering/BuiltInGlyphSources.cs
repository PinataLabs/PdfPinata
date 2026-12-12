namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Chooses where a font dictionary's glyph outlines come from.
/// </summary>
/// <remarks>
/// <para>
/// The order of the branches is the rule: a font program embedded in the file is used before a
/// standard 14 font's name is looked at, because a file that embeds one means it.
/// </para>
/// <para>
/// <b>A font whose glyphs are outlines, set along x in codes of a fixed length, is a new
/// <see cref="PageGlyphSource"/> and a branch here, and nothing in the interpreter.</b> That is
/// TrueType, CFF, Type 1, the standard 14 and a composite font with no font program. A composite
/// font's codes reach a source as CIDs: <see cref="CompositeEncoding"/> has applied its CMap. One
/// kind of font is not that, and needs more than a source:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>Type 3.</b> A glyph is a content stream of the font's <c>/CharProcs</c>, with its own
/// resources, drawn under <c>/FontMatrix</c>, and it may set its own colour (<c>d0</c>) or
/// take the text's (<c>d1</c>). It is not an outline, so it never reaches this class:
/// <see cref="RenderFont"/> reads it into <see cref="Type3Glyphs"/>, and <c>DrawGlyph</c> runs
/// each glyph as it runs a form.
/// </description></item>
/// </list>
/// </remarks>
internal static class BuiltInGlyphSources
{
    /// <summary>The source for a font, or null where this version has none.</summary>
    /// <param name="font">The font dictionary a <c>Tf</c> names: for a composite font, the Type 0 dictionary.</param>
    /// <param name="descendant">The descendant of a composite font, or null for a simple one.</param>
    /// <param name="encoding">What a composite font's codes mean, or null for a simple one.</param>
    /// <param name="cache">What a source keeps everything it reads from the font in.</param>
    /// <param name="why">Why there is no source, where there is none. It is what the font is reported with.</param>
    /// <remarks>
    /// This must not read a seam, and nor may the constructor of what it answers. It is called
    /// when a font is selected, and a page that selects Helvetica only to show invisible text
    /// has to render with no font resolver set.
    /// </remarks>
    internal static PageGlyphSource Select(PdfDictionary font, PdfDictionary descendant, CompositeEncoding encoding, RenderFontCache cache, out string why)
    {
        var descriptor = (descendant ?? font).Elements.GetDictionary("/FontDescriptor");
        var fontFile2 = descriptor?.Elements.GetDictionary("/FontFile2");
        if (fontFile2 != null)
        {
            why = null;
            return new EmbeddedTrueTypeGlyphSource(font, descendant, fontFile2, cache);
        }

        // CFF, bare or in an OpenType file, and Type 1. Which of them a stream holds is found from
        // its bytes when the first glyph is asked for, and not from which key names it; an
        // OpenType file whose outlines are TrueType is then handed to the TrueType source.
        var fontFile = descriptor?.Elements.GetDictionary("/FontFile3") ?? descriptor?.Elements.GetDictionary("/FontFile");
        if (fontFile != null)
        {
            why = null;
            return new EmbeddedFontProgramGlyphSource(font, descendant, fontFile, cache);
        }

        why = null;
        return descendant != null
            ? SubstituteCidGlyphSource.For(font, descendant, descriptor, encoding, cache)
            : StandardFontGlyphSource.For(font, descriptor, cache);
    }
}
