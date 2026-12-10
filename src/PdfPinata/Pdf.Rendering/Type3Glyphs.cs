using System;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The glyphs of a Type 3 font: a content stream for each glyph name in <c>/CharProcs</c>, run by
/// the interpreter under <c>/FontMatrix</c> (ISO 32000-1 9.6.5).
/// </summary>
/// <remarks>
/// A Type 3 glyph is not an outline, so it has no <see cref="PageGlyphSource"/>. This holds only
/// references to the font's own objects and its matrix; what a glyph's stream parses to is kept
/// by the render with the forms' content, under the stream.
/// </remarks>
internal sealed class Type3Glyphs
{
    private readonly PdfDictionary _charProcs;

    private Type3Glyphs(PdfDictionary font, PdfDictionary charProcs, XMatrix fontMatrix)
    {
        Font = font;
        _charProcs = charProcs;
        FontMatrix = fontMatrix;
    }

    /// <summary>The font dictionary, whose <c>/Resources</c> a glyph's stream looks its resource names up in.</summary>
    internal PdfDictionary Font { get; }

    /// <summary>What takes glyph space to text space.</summary>
    internal XMatrix FontMatrix { get; }

    /// <summary>The glyphs of a Type 3 font dictionary, or null where it has none that can be drawn.</summary>
    /// <param name="font">The font dictionary, whose <c>/Subtype</c> is <c>/Type3</c>.</param>
    /// <param name="why">Why its glyphs cannot be drawn, where they cannot.</param>
    /// <remarks>
    /// A <c>/FontMatrix</c> that is not six numbers is read as a thousandth, which is what
    /// <see cref="FontWidths"/> reads the widths by, so that each glyph is drawn the size it
    /// advances by. A singular matrix gives every glyph no size, and so draws none.
    /// </remarks>
    internal static Type3Glyphs Of(PdfDictionary font, out string why)
    {
        var charProcs = font.Elements.GetDictionary("/CharProcs");
        if (charProcs == null)
        {
            why = "The Type 3 font has no /CharProcs, so it has no glyphs to draw.";
            return null;
        }

        var matrix = ReadFontMatrix(font.Elements.GetArray("/FontMatrix"));
        if (matrix.M11 * matrix.M22 - matrix.M12 * matrix.M21 == 0)
        {
            why = "The Type 3 font's /FontMatrix gives its glyphs no size that can be drawn.";
            return null;
        }

        why = null;
        return new Type3Glyphs(font, charProcs, matrix);
    }

    /// <summary>The content stream that draws a glyph name, or null where <c>/CharProcs</c> has none.</summary>
    internal PdfDictionary CharProcOf(string glyphName) =>
        _charProcs.Elements.GetDictionary("/" + glyphName) is { Stream: not null } charProc ? charProc : null;

    private static XMatrix ReadFontMatrix(PdfArray array)
    {
        const double thousandth = 0.001;
        Span<double> m = stackalloc double[6];
        if (array == null || array.Elements.Count != 6)
            return new XMatrix(thousandth, 0, 0, thousandth, 0, 0);

        for (var index = 0; index < 6; index++)
        {
            if (!PdfItemValues.TryGetNumber(array.Elements[index], out m[index]) || !double.IsFinite(m[index]))
                return new XMatrix(thousandth, 0, 0, thousandth, 0, 0);
        }

        return new XMatrix(m[0], m[1], m[2], m[3], m[4], m[5]);
    }
}
