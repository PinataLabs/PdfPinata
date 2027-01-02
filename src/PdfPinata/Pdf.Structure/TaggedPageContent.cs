using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Rendering;

namespace PdfPinata.Pdf.Structure;

/// <summary>
/// What a page shows that belongs to a structure element, and where on the page, which is how a
/// place on the page is taken to the element that is there.
/// </summary>
internal sealed class TaggedPageContent
{
    private readonly PdfPage _page;

    /// <summary>Everything painted for an element, in the order of the content, in user space.</summary>
    private readonly List<Painted> _painted = [];

    private readonly record struct Painted(double Right, double Lower, double Upper, PdfStructureElement Element);

    private TaggedPageContent(PdfPage page) => _page = page;

    /// <summary>Reads a page's content.</summary>
    /// <param name="page">The page, its content closed and its fonts embedded.</param>
    /// <param name="structure">Who its marks belong to.</param>
    /// <param name="tree">The elements that can be named, which are those the structure tree reaches.</param>
    internal static TaggedPageContent Of(PdfPage page, PdfStructureBuilder structure, HashSet<PdfStructureElement> tree)
    {
        var content = new TaggedPageContent(page);
        PageRendering.Read(page, new Marks(content, structure, tree));
        return content;
    }

    /// <summary>
    /// The element whose content is at a place on the page: the first, in the order of the content,
    /// of those on the topmost line that is to the right of <paramref name="left"/> and is at
    /// <paramref name="top"/> or below it. That is what the corner of the window lands on. Null when
    /// nothing tagged is there.
    /// </summary>
    /// <remarks>
    /// With no <paramref name="top"/> the destination is the page itself. It is then the first
    /// element that begins on the page, and only where none does one that goes on from the page before:
    /// a reader that goes by the element goes to where the element begins.
    /// </remarks>
    internal PdfStructureElement ElementAt(double? left, double? top)
    {
        var below = _painted.FindAll(painted =>
            (left == null || painted.Right > left) && (top == null || painted.Lower < top));
        if (below.Count == 0)
            return null;

        if (top == null)
        {
            var beginning = below.FindIndex(painted => BeginsHere(painted.Element));
            return below[Math.Max(beginning, 0)].Element;
        }

        var topmost = below[0];
        foreach (var painted in below)
        {
            if (UpperEdge(painted) > UpperEdge(topmost))
                topmost = painted;
        }

        var middle = (UpperEdge(topmost) + topmost.Lower) / 2;
        return below.Find(painted => painted.Lower <= middle && UpperEdge(painted) >= middle).Element;

        double UpperEdge(Painted painted) => Math.Min(painted.Upper, top.Value);
    }

    // An element is given the page of the first content it has, and none where that is in a form.
    private bool BeginsHere(PdfStructureElement element) =>
        element.Elements[PdfStructureElement.Keys.Pg] is not { } page || ReferenceEquals(page, _page.Reference);

    /// <summary>
    /// Keeps which element the content being read belongs to, and where what it paints is.
    /// </summary>
    private sealed class Marks(TaggedPageContent content, PdfStructureBuilder structure, HashSet<PdfStructureElement> tree)
        : ContentObserver
    {
        // Null inside an artifact and outside every mark. Nothing inside an artifact is content.
        private readonly Stack<(PdfStructureElement Element, bool IsArtifact)> _open = new();
        private readonly Stack<PdfDictionary> _forms = new();

        internal override void BeginForm(PdfDictionary form) => _forms.Push(form);

        internal override void EndForm() => _forms.Pop();

        internal override void BeginMarkedContent(string tag, string actualText, int? mcid)
        {
            var (element, isArtifact) = _open.Count > 0 ? _open.Peek() : default;
            isArtifact |= tag == PdfTag.Artifact.Name;
            if (isArtifact)
                element = null;
            else if (mcid is { } number)
                element = structure.ElementOfMark(_forms.Count > 0 ? _forms.Peek() : content._page, number);

            _open.Push((element, isArtifact));
        }

        internal override void EndMarkedContent() => _open.Pop();

        internal override void ShowText(ShownText shown)
        {
            // The box of the line, near enough to tell one line from the next: the real one is the
            // font's to say, and an embedded subset need not.
            var across = shown.FontSize;
            Add(shown.Font.IsVertical
                    ? Box(-across / 2, 0, across / 2, shown.Advance)
                    : Box(0, shown.Rise - 0.2 * across, shown.Advance, shown.Rise + 0.8 * across),
                shown.TextToUser);
        }

        internal override void DrawImage(string name, PdfDictionary image, XMatrix transform) =>
            Add(new XRect(0, 0, 1, 1), transform);

        internal override void PaintPath(PagePath path, XMatrix transform)
        {
            if (path.Extent is { } extent)
                Add(extent, transform);
        }

        private void Add(XRect box, XMatrix transform)
        {
            if (_open.Count == 0 || _open.Peek().Element is not { } element || !tree.Contains(element))
                return;

            box.Transform(transform);
            // Up the page is up in y here, where XRect has it down.
            content._painted.Add(new Painted(box.Right, box.Top, box.Bottom, element));
        }

        private static XRect Box(double x1, double y1, double x2, double y2) => new(new XPoint(x1, y1), new XPoint(x2, y2));
    }
}
