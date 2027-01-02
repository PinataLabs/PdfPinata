using System;
using System.Collections.Generic;
using PdfPinata.Pdf.Actions;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;

namespace PdfPinata.Pdf.Structure;

/// <summary>
/// Gives each destination inside a tagged PDF 2.0 document the structure destination that goes with
/// it: an <c>/SD</c> beside the <c>/D</c>, naming the element found where the destination points
/// (ISO 32000-2 12.3.2.3, 12.3.2.4 and 12.6.4.2).
/// </summary>
/// <remarks>
/// <para>
/// A link, an outline item and <c>/OpenAction</c> that state their destination outright are written
/// as a go-to action, because <c>/Dest</c> has room for one destination and the action has room for
/// both. A reader that knows nothing of structure destinations then still goes to the page. A
/// named destination becomes the dictionary form, which has room for both as well.
/// </para>
/// <para>
/// A destination with no element to name keeps its page and is given no <c>/SD</c>. Under a PDF/UA-2
/// claim that is a refusal, because ISO 14289-2 8.8 wants every destination inside the document to
/// be a structure destination. An <c>/SD</c> the caller wrote is never changed.
/// </para>
/// </remarks>
internal sealed class PdfStructureDestinations
{
    private readonly PdfDocument _document;
    private readonly PdfStructureBuilder _structure;

    /// <summary>What puts each entry changed by the last save back as it was, in the order they were changed.</summary>
    private readonly Stack<Action> _changes = new();

    // What one save looks at. Each page that is pointed at is read once, and the tree walked once.
    private Dictionary<PdfPage, TaggedPageContent> _pages;
    private HashSet<PdfStructureElement> _tree;
    private HashSet<PdfItem> _actionsSeen;
    private HashSet<string> _names;

    internal PdfStructureDestinations(PdfDocument document, PdfStructureBuilder structure)
    {
        _document = document;
        _structure = structure;
    }

    /// <summary>
    /// Puts back what the last save wrote, so that the next one works from what the caller said, with
    /// the elements and the version the document has by then.
    /// </summary>
    internal void TakeBack()
    {
        while (_changes.Count > 0)
            _changes.Pop()();
    }

    /// <summary>
    /// Writes the structure destinations. Called once the pages are closed, their fonts are embedded
    /// and the outline and the named destinations are in the catalog.
    /// </summary>
    internal void Write()
    {
        _pages = [];
        _actionsSeen = [];

        try
        {
            NameDestinations();

            for (var index = 0; index < _document.PageCount; index++)
                VisitPage(_document.Pages[index], index + 1);

            var catalog = _document.Catalog;
            VisitOutline(catalog.Elements.GetDictionary(PdfCatalog.Keys.Outlines));

            if (PdfReference.Dereference(catalog.Elements[PdfCatalog.Keys.OpenAction]) is PdfArray)
                VisitDestination(catalog, PdfCatalog.Keys.OpenAction, PdfCatalog.Keys.OpenAction, "/OpenAction");
            else
                VisitAction(catalog.Elements[PdfCatalog.Keys.OpenAction], "/OpenAction");
            VisitAdditionalActions(catalog, "The document");
        }
        finally
        {
            _pages = null;
            _tree = null;
            _actionsSeen = null;
            _names = null;
        }
    }

    private void VisitPage(PdfPage page, int number)
    {
        VisitAdditionalActions(page, "Page " + number);

        // The element rather than the property, which gives a page without annotations an empty array.
        if (PdfReference.Dereference(page.Elements[PdfPage.Keys.Annots]) is not PdfArray annotations)
            return;

        foreach (var item in annotations.Elements)
        {
            if (PdfReference.Dereference(item) is not PdfDictionary annotation)
                continue;

            var who = "An annotation on page " + number;
            if (annotation is PdfLinkAnnotation link)
                VisitLink(link, who);
            VisitHolder(annotation, who);
            VisitAdditionalActions(annotation, who);
        }
    }

    /// <summary>
    /// A link made here to a page or a name holds no <c>/Dest</c> until it is written.
    /// </summary>
    private void VisitLink(PdfLinkAnnotation link, string who)
    {
        if (link.DestinationName is { } name)
        {
            RequireNamed(new PdfString(name), who);
            return;
        }

        if (link.PageDestination() is not { } destination)
            return;

        // What an earlier save wrote. The link writes it again unless it goes by an action.
        link.Elements.Remove(PdfLinkAnnotation.Keys.Dest);

        if (link.Elements.ContainsKey(PdfAnnotation.Keys.A) || StructureDestinationFor(destination) is not { } structured)
        {
            Refuse(who);
            return;
        }

        var action = GoTo(destination, structured);
        link.Elements[PdfAnnotation.Keys.A] = action;
        link.GoesByAction = true;
        _changes.Push(() =>
        {
            link.GoesByAction = false;
            if (ReferenceEquals(link.Elements[PdfAnnotation.Keys.A], action))
                link.Elements.Remove(PdfAnnotation.Keys.A);
        });
    }

    private void VisitOutline(PdfDictionary root)
    {
        var seen = new HashSet<PdfDictionary>();
        var pending = new Stack<PdfDictionary>();
        pending.Push(root?.Elements.GetDictionary(PdfOutline.Keys.First));

        while (pending.Count > 0)
        {
            var item = pending.Pop();
            if (item == null || !seen.Add(item))
                continue;

            VisitHolder(item, "The outline entry '" + item.Elements.GetString(PdfOutline.Keys.Title) + "'");
            pending.Push(item.Elements.GetDictionary(PdfOutline.Keys.Next));
            pending.Push(item.Elements.GetDictionary(PdfOutline.Keys.First));
        }
    }

    /// <summary>An annotation or an outline item, which goes somewhere by <c>/Dest</c> or by <c>/A</c>.</summary>
    private void VisitHolder(PdfDictionary holder, string who)
    {
        if (holder.Elements.ContainsKey(PdfOutline.Keys.Dest))
            VisitDestination(holder, PdfOutline.Keys.Dest, PdfAnnotation.Keys.A, who);
        else
            VisitAction(holder.Elements[PdfAnnotation.Keys.A], who);
    }

    /// <summary>
    /// Replaces a destination stated outright under <paramref name="key"/> by a go-to action under
    /// <paramref name="actionKey"/>.
    /// </summary>
    private void VisitDestination(PdfDictionary holder, string key, string actionKey, string who)
    {
        var stated = holder.Elements[key];
        if (PdfReference.Dereference(stated) is not PdfArray destination)
        {
            RequireNamed(stated, who);
            return;
        }

        if (IsStructureDestination(destination))
            return;

        // An outline entry writes its parameters as one literal, which says nothing of where it goes.
        destination = (holder as PdfOutline)?.PageDestination() ?? destination;

        if ((key != actionKey && holder.Elements.ContainsKey(actionKey))
            || StructureDestinationFor(destination) is not { } structured)
        {
            Refuse(who);
            return;
        }

        var action = GoTo(destination.Reference ?? (PdfItem)destination, structured);
        holder.Elements.Remove(key);
        holder.Elements[actionKey] = action;
        _changes.Push(() =>
        {
            // The caller may have sent it somewhere else since.
            if (!ReferenceEquals(holder.Elements[actionKey], action))
                return;
            holder.Elements.Remove(actionKey);
            holder.Elements[key] = stated;
        });
    }

    private void VisitAdditionalActions(PdfDictionary holder, string who)
    {
        if (PdfReference.Dereference(holder.Elements["/AA"]) is not PdfDictionary triggers)
            return;

        foreach (var action in triggers.Elements.Values)
            VisitAction(action, who);
    }

    /// <summary>An action, and every action it leads on to.</summary>
    private void VisitAction(PdfItem item, string who)
    {
        var pending = new Stack<PdfItem>();
        pending.Push(item);

        while (pending.Count > 0)
        {
            switch (PdfReference.Dereference(pending.Pop()))
            {
                // Kept too, because an array in an object of its own can hold itself.
                case PdfArray array when _actionsSeen.Add(array):
                    foreach (var next in array.Elements)
                        pending.Push(next);
                    break;

                case PdfDictionary action when _actionsSeen.Add(action):
                    if (action.Elements.GetNameOrEmpty(PdfAction.Keys.S) == "/GoTo" && !AddStructureDestination(action, who))
                        Refuse(who);
                    pending.Push(action.Elements[PdfAction.Keys.Next]);
                    break;
            }
        }
    }

    /// <summary>
    /// Adds the <c>/SD</c> that goes with the <c>/D</c> of a go-to action or of a named destination's
    /// dictionary. Answers false where there is none to add.
    /// </summary>
    private bool AddStructureDestination(PdfDictionary holder, string who)
    {
        if (holder.Elements.ContainsKey(PdfGoToAction.Keys.SD))
            return true;

        var stated = holder.Elements[PdfGoToAction.Keys.D];
        if (PdfReference.Dereference(stated) is not PdfArray destination)
        {
            RequireNamed(stated, who);
            return true;
        }

        if (StructureDestinationFor(destination) is not { } structured)
            return false;

        holder.Elements[PdfGoToAction.Keys.SD] = structured;
        _changes.Push(() =>
        {
            if (ReferenceEquals(holder.Elements[PdfGoToAction.Keys.SD], structured))
                holder.Elements.Remove(PdfGoToAction.Keys.SD);
        });
        return true;
    }

    /// <summary>
    /// The named destinations, in the name tree and in the dictionary PDF 1.1 kept them in.
    /// </summary>
    private void NameDestinations()
    {
        if (PdfNameTree.Root(_document, PdfCatalog.Keys.Dests) != null)
            _document.NamedDestinations.Write(InDictionaryForm);

        var legacy = _document.Catalog.Elements.GetDictionary(PdfCatalog.Keys.Dests);
        if (legacy == null)
            return;

        foreach (var key in legacy.Elements.KeyNames)
        {
            var written = legacy.Elements[key.Value];
            var described = InDictionaryForm(PdfName.WithoutSolidus(key.Value), written);
            if (ReferenceEquals(described, written))
                continue;

            legacy.Elements[key.Value] = described;
            _changes.Push(() => legacy.Elements[key.Value] = written);
        }
    }

    private PdfItem InDictionaryForm(string name, PdfItem written)
    {
        var who = "The named destination '" + name + "'";
        switch (PdfReference.Dereference(written))
        {
            case PdfArray destination when IsStructureDestination(destination):
                return written;

            case PdfArray destination when StructureDestinationFor(destination) is { } structured:
                var both = new PdfDictionary(_document);
                both.Elements[PdfGoToAction.Keys.D] = written;
                both.Elements[PdfGoToAction.Keys.SD] = structured;
                return both;

            case PdfDictionary dictionary when AddStructureDestination(dictionary, who):
                return written;

            default:
                Refuse(who);
                return written;
        }
    }

    private PdfGoToAction GoTo(PdfItem destination, PdfArray structured)
    {
        var action = new PdfGoToAction(_document);
        action.Elements[PdfGoToAction.Keys.D] = destination;
        action.Elements[PdfGoToAction.Keys.SD] = structured;
        return action;
    }

    /// <summary>
    /// The same destination with the element at that place where the page was, or null when there is
    /// no element there.
    /// </summary>
    private PdfArray StructureDestinationFor(PdfArray destination)
    {
        if (destination.Elements.Count == 0
            || PdfReference.Dereference(destination.Elements[0]) is not PdfPage page)
            return null;

        if (!_pages.TryGetValue(page, out var content))
        {
            _tree ??= [.._structure.ElementsOfTheTree()];
            _pages[page] = content = TaggedPageContent.Of(page, _structure, _tree);
        }

        var element = content.ElementAt(LeftOf(destination), TopOf(destination));
        if (element == null)
            return null;

        var structured = (PdfArray)destination.Clone();
        structured.Elements[0] = element.Reference;
        return structured;
    }

    /// <summary>
    /// Whether the first item is a structure element rather than a page. <c>/S</c> is required in the
    /// one and means nothing in the other.
    /// </summary>
    private static bool IsStructureDestination(PdfArray destination) =>
        destination.Elements.Count > 0
        && PdfReference.Dereference(destination.Elements[0]) is PdfDictionary target
        && target.Elements.ContainsKey(PdfStructureElement.Keys.S);

    private static double? LeftOf(PdfArray destination) => TypeOf(destination) switch
    {
        "/XYZ" or "/FitV" or "/FitBV" or "/FitR" => NumberAt(destination, 2),
        _ => null
    };

    private static double? TopOf(PdfArray destination) => TypeOf(destination) switch
    {
        "/XYZ" => NumberAt(destination, 3),
        "/FitH" or "/FitBH" => NumberAt(destination, 2),
        "/FitR" => NumberAt(destination, 5),
        _ => null
    };

    private static string TypeOf(PdfArray destination) =>
        destination.Elements.Count > 1 && PdfItemValues.TryGetName(destination.Elements[1], out var type) ? type : null;

    private static double? NumberAt(PdfArray destination, int index) =>
        index < destination.Elements.Count && PdfItemValues.TryGetNumber(destination.Elements[index], out var number)
            ? number
            : null;

    private void RequireNamed(PdfItem name, string who)
    {
        if (_document.Options.UAConformance != PdfUAConformance.PdfUA2)
            return;

        if (PdfNameTree.TextOf(name) is not { } text)
        {
            Refuse(who);
            return;
        }

        if ((_names ??= Names()).Contains(text))
            return;

        throw new InvalidOperationException(
            who + " goes to the destination '" + text + "', which the document does "
            + "not name, and PDF/UA-2 requires every destination inside the document to be a structure "
            + "destination. Name it through PdfDocument.NamedDestinations.");
    }

    private HashSet<string> Names()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in PdfNameTree.Enumerate(_document, PdfCatalog.Keys.Dests))
            names.Add(entry.Key);

        if (_document.Catalog.Elements.GetDictionary(PdfCatalog.Keys.Dests) is { } legacy)
        {
            foreach (var key in legacy.Elements.KeyNames)
                names.Add(PdfName.WithoutSolidus(key.Value));
        }

        return names;
    }

    private void Refuse(string who)
    {
        if (_document.Options.UAConformance != PdfUAConformance.PdfUA2)
            return;

        throw new InvalidOperationException(
            who + " goes to a place with no tagged content at it or below it, and PDF/UA-2 requires "
            + "every destination inside the document to be a structure destination, one that names a "
            + "structure element. Point it at content that is tagged.");
    }
}
