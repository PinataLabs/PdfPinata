using System.Collections.Generic;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Keeps a page whose form XObjects draw one another from running for ever: a form is entered at
/// most once at a time, at most <see cref="MaximumDepth"/> deep and at most <see cref="Limit"/>
/// times in all.
/// </summary>
internal sealed class FormVisits
{
    /// <summary>
    /// How many forms one page may enter in all. A tree of forms that each draw the next twice
    /// is never deep and never draws itself, and still doubles at every level.
    /// </summary>
    internal const int Limit = 4096;

    /// <summary>How deep forms may nest. A stack overflow cannot be caught.</summary>
    internal const int MaximumDepth = 32;

    private readonly HashSet<PdfDictionary> _active = [];
    private int _entered;

    /// <summary>Whether a form may be entered now. If so, it has been.</summary>
    internal bool TryEnter(PdfDictionary form)
    {
        if (_entered >= Limit || _active.Count >= MaximumDepth || !_active.Add(form))
            return false;

        _entered++;
        return true;
    }

    /// <summary>
    /// Whether a Type 3 glyph's content stream may be run now. If so, it has been entered. It is
    /// held to the same depth as forms, and to the same rule that nothing is entered inside itself,
    /// so a glyph that shows itself, or draws a form that does, stops there. It is not counted
    /// against <see cref="Limit"/>, which a page of text would reach: the bytes of content the glyphs
    /// run are counted instead, against <see cref="ContentInterpreter.MaximumGlyphContentBytes"/>.
    /// </summary>
    internal bool TryEnterGlyph(PdfDictionary charProc) =>
        _active.Count < MaximumDepth && _active.Add(charProc);

    internal void Leave(PdfDictionary form) => _active.Remove(form);

    /// <summary>How many forms have been entered and counted against <see cref="Limit"/>.</summary>
    internal int Entered => _entered;

    /// <summary>
    /// Takes the count back to what <see cref="Entered"/> answered, for content that was run and
    /// thrown away and is run again. Counted twice, forms the page may draw would be refused.
    /// </summary>
    internal void RewindTo(int entered) => _entered = entered;
}
