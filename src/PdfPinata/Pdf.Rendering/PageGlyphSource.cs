using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Where the glyph outlines of one font dictionary come from.
/// </summary>
/// <remarks>
/// <para>
/// <b>A source answers outlines and nothing about layout.</b> How a shown string splits into
/// codes, how far each code advances by the PDF's own <c>/Widths</c> or <c>/W</c>, character and
/// word spacing, horizontal scaling, rise and the adjustments in a <c>TJ</c> array are all worked
/// out by page rendering, the same way for every kind of font.
/// </para>
/// <para>
/// Each glyph is asked for once and the answer kept, so a source need not cache, and the path a
/// device is handed for a glyph is the same instance every time. That holds for about the first
/// million points of outline a document's fonts draw, 18 MiB with what keeping each glyph costs.
/// Past that, a glyph not yet kept is asked for each time it is drawn and handed over with
/// <see cref="PagePath.IsShared"/> false, so a font program of a few hundred bytes cannot hold
/// gigabytes of outline. Between pages, the outlines least recently drawn are forgotten where
/// they are over half of that, and asked for again when a later page draws them.
/// </para>
/// <para>
/// A source is made when a font is selected and may be made for text that is never drawn, such as
/// the invisible text under a scanned page. So making one reads no seam, and nor does
/// <see cref="TryGetAdvance"/>, which is asked for invisible text too: a source that needs
/// <c>GlobalFontSettings.FontResolver</c> reads it in <see cref="GetOutline"/> and nowhere else.
/// </para>
/// </remarks>
[Experimental("PPEXP001")]
public abstract class PageGlyphSource
{
    /// <summary>The outline of a glyph.</summary>
    /// <param name="code">
    /// For a simple font, the character code, from 0 to 255: choosing the glyph through
    /// <c>/Encoding</c>, <c>/Differences</c> and the font program's <c>cmap</c> is the source's
    /// work. For a composite font, the CID: the font's CMap has been applied, and
    /// <c>/CIDToGIDMap</c> is the source's work.
    /// </param>
    /// <returns>
    /// The outline in text space before the type size is applied, y upwards, with its origin on
    /// the baseline where the glyph is placed: a glyph one em wide spans 0 to 1. So the units per
    /// em of a font program are already divided out. <see cref="PagePath.Empty"/> for a glyph
    /// that draws nothing, such as a space. Null where the font has no such glyph, which is
    /// reported as <see cref="PageRenderProblem.MissingGlyph"/> and drawn as nothing, though the
    /// text still advances past it.
    /// </returns>
    public abstract PagePath GetOutline(int code);

    /// <summary>
    /// How far a glyph advances, for a font whose dictionary does not say: a standard 14 font
    /// written without <c>/Widths</c>. Never asked where the PDF gives a width, because the PDF's
    /// numbers are the ones its producer laid the text out with.
    /// </summary>
    /// <param name="code">As for <see cref="GetOutline"/>.</param>
    /// <param name="advance">The advance in the units of <see cref="GetOutline"/>: 1 is one em.</param>
    /// <returns>
    /// False, which is what this base implementation answers, where the source knows no advance
    /// either. The glyph then advances by nothing.
    /// </returns>
    public virtual bool TryGetAdvance(int code, out double advance)
    {
        advance = 0;
        return false;
    }

    /// <summary>
    /// The glyph a code draws, as a number that every code drawing that glyph shares, or -1 where
    /// the font has no glyph for it. Page rendering keeps one outline for each such number, so
    /// codes that draw one glyph hold one path. This base numbers each code as its own glyph.
    /// </summary>
    internal virtual int GlyphOf(int code) => code;

    /// <summary>
    /// The font program's own name for the glyph a code draws, which says what character it is
    /// where nothing in the PDF does, or null. This base knows no names.
    /// </summary>
    internal virtual string GlyphNameOf(int code) => null;

    /// <summary>The outline of a glyph that <see cref="GlyphOf"/> numbered, as <see cref="GetOutline"/> answers one.</summary>
    internal virtual PagePath OutlineOfGlyph(int glyph) => GetOutline(glyph);

    /// <summary>
    /// What the glyphs <see cref="GlyphOf"/> numbers are glyphs of. Outlines are kept under it, so
    /// sources that answer the same thing here share them: every font dictionary over one font
    /// program draws one set of paths. This base is its own, and shares with no other source.
    /// </summary>
    internal virtual object OutlineOwner => this;

    /// <summary>
    /// The glyph a shown code draws and what it is a glyph of, which together are what its outline
    /// is kept under. This base answers <see cref="GlyphOf"/> of <see cref="OutlineOwner"/>, which
    /// is right for a source whose glyphs all come from one place. A source that draws from more
    /// than one face answers the face with each glyph.
    /// </summary>
    /// <param name="code">As for <see cref="GetOutline"/>: a simple font's code, or a composite font's CID.</param>
    /// <param name="shown">The code a composite font's string showed, which its <c>/ToUnicode</c> is keyed by, or null.</param>
    internal virtual ChosenGlyph Choose(int code, int? shown)
    {
        var glyph = GlyphOf(code);
        return glyph < 0 ? default : new ChosenGlyph(OutlineOwner, glyph);
    }

    /// <summary>The outline of a glyph that <see cref="Choose"/> answered.</summary>
    internal virtual PagePath OutlineOf(ChosenGlyph chosen) => OutlineOfGlyph(chosen.Glyph);

    /// <summary>
    /// What the face a glyph was chosen from says about it, where that face stands in for a font
    /// the PDF does not embed, or null where the glyph is the font's own. This base answers null.
    /// </summary>
    internal virtual SubstituteGlyph? SubstituteOf(ChosenGlyph chosen) => null;

    /// <summary>
    /// Whether the font's outlines are lines to stroke rather than shapes to fill, and how wide a
    /// pen strokes them, in the units of <see cref="GetOutline"/>. This base answers false: every
    /// glyph is filled.
    /// </summary>
    internal virtual bool TryGetCentrelineWidth(out double width)
    {
        width = 0;
        return false;
    }
}

/// <summary>
/// A glyph of a face that stands in for a font the PDF does not embed: how far the face advances
/// it, in ems or NaN where the face does not say, and the bold and italic the font resolver says
/// to simulate because the face has no such style of its own.
/// </summary>
/// <param name="Advance">The face's own advance, in ems.</param>
/// <param name="BoldStroke">How wide a pen strokes the glyph on top of its fill, in ems, or 0 for no bold to simulate.</param>
/// <param name="IsSlanted">Whether the glyph is slanted to simulate italic.</param>
internal readonly record struct SubstituteGlyph(double Advance, double BoldStroke, bool IsSlanted);

/// <summary>
/// A glyph a source chose for a code: its number, and what that is a number in. The default is no
/// glyph, and <see cref="Why"/> may then say why there is none.
/// </summary>
internal readonly struct ChosenGlyph
{
    internal ChosenGlyph(object owner, int glyph)
    {
        Owner = owner;
        Glyph = glyph;
    }

    private ChosenGlyph(string why) => Why = why;

    /// <summary>What <see cref="Glyph"/> is a glyph of, or null where there is no glyph.</summary>
    internal object Owner { get; }

    internal int Glyph { get; }

    /// <summary>Why there is no glyph, or null where the source does not say.</summary>
    internal string Why { get; }

    internal static ChosenGlyph None(string why) => new(why);
}
