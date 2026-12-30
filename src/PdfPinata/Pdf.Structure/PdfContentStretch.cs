namespace PdfPinata.Pdf.Structure;

/// <summary>
/// What a structure element draws from where one of its scopes opens, or goes on after a scope
/// nested in it, to where the next nested scope interrupts it. Drawn in one content stream it is
/// one marked-content sequence and one content item. A transparency group in the way cuts it
/// into several, one for each content stream it is drawn in, and they have to read as the one
/// would: together, where the first of them stands among the element's kids.
/// </summary>
/// <remarks>
/// The first content item goes last among the kids, as every kid does when it is added. Each
/// later one goes right after the one before it, however many kids the element has gained
/// since, so a child element made while the stretch was being drawn reads after all of it. A
/// kid is found by which object it is and never by where it stood, so that nothing added to
/// the element by anyone else, another page being drawn at the same time included, moves it.
/// </remarks>
internal sealed class PdfContentStretch
{
    private bool _begun;

    // The kid the next content item goes after: this stretch's last one, or what stood before
    // that one when it was taken back. Null is the start of the kids.
    private PdfItem _before;

    private PdfItem _last;

    public PdfContentStretch(PdfStructureElement element) => Element = element;

    public PdfStructureElement Element { get; }

    /// <summary>
    /// Puts the stretch's next content item among the element's kids.
    /// </summary>
    internal void Add(PdfItem item)
    {
        var kids = Element.Kids().Elements;
        if (_begun)
            kids.Insert(IndexAfter(kids, _before), item);
        else
            kids.Add(item);

        _begun = true;
        _before = item;
        _last = item;
    }

    /// <summary>
    /// Takes the content item added last out of the element's kids, wherever it now stands
    /// among them, and keeps its place for the next one.
    /// </summary>
    /// <returns>False when the item is no longer there, and then nothing has changed.</returns>
    internal bool TakeBackLast()
    {
        var kids = Element.Kids().Elements;
        var index = IndexOf(kids, _last);
        if (index < 0)
            return false;

        _before = index > 0 ? kids[index - 1] : null;
        _last = null;
        kids.RemoveAt(index);
        return true;
    }

    // At the end when the kid it stood after has gone: that is where a kid goes by default.
    private static int IndexAfter(PdfArray.ArrayElements kids, PdfItem before)
    {
        if (before == null)
            return 0;

        var index = IndexOf(kids, before);
        return index < 0 ? kids.Count : index + 1;
    }

    // From the end, because a stretch being drawn is among the last of its element's kids.
    private static int IndexOf(PdfArray.ArrayElements kids, PdfItem kid)
    {
        if (kid == null)
            return -1;

        for (var index = kids.Count - 1; index >= 0; index--)
        {
            if (ReferenceEquals(kids[index], kid))
                return index;
        }

        return -1;
    }
}
