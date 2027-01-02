using System;
using System.Collections.Generic;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Structure;

/// <summary>
/// Builds a document's structure tree as it is drawn, and joins it up at save time.
/// </summary>
/// <remarks>
/// <para>
/// Three things have to line up for a tagged PDF to work, and this owns all three so that they
/// cannot disagree: the marked-content identifiers written into a page's content stream, the
/// structure elements that give them meaning, and the parent tree that takes a reader from one back
/// to the other.
/// </para>
/// <para>
/// Reached through <see cref="PdfDocument.Structure"/>. Asking for it is what makes a document
/// tagged; a document that never does is written exactly as it was before.
/// </para>
/// </remarks>
public sealed class PdfStructureBuilder
{
    private readonly PdfDocument _document;
    private readonly Dictionary<PdfDictionary, StreamMarks> _streams = new();
    private readonly List<KeyValuePair<int, PdfStructureElement>> _annotations = [];

    /// <summary>The namespaces the caller added, each of which is a request for PDF 2.0.</summary>
    private readonly List<PdfStructureNamespace> _namespaces = [];

    private PdfStructureNamespace _pdf20Namespace;

    /// <summary>
    /// The next key to hand out in the parent tree.
    /// </summary>
    /// <remarks>
    /// One counter for pages, forms and annotations, because they share the tree and their keys have
    /// to be distinct: a page's or a form's key resolves to the array of elements its marks belong
    /// to, while an annotation's resolves straight to its own element. Handing an annotation the page's key —
    /// which is what deriving keys from the page count did — points a reader at an array where it
    /// expects an element, so the annotation's place in the structure cannot be found at all.
    /// </remarks>
    private int _nextParentKey;

    internal PdfStructureBuilder(PdfDocument document)
    {
        _document = document;
        Root = new PdfStructureTreeRoot(document);
        Destinations = new PdfStructureDestinations(document, this);
    }

    /// <summary>
    /// Gets the root of the structure tree.
    /// </summary>
    public PdfStructureTreeRoot Root { get; }

    /// <summary>The structure destinations of the links and the outline, written at PDF 2.0 alone.</summary>
    internal PdfStructureDestinations Destinations { get; }

    /// <summary>
    /// Gets or sets the language of the document as a whole, as an RFC 3066 tag such as "en-GB".
    /// PDF/UA requires it, and a reader that does not know the language cannot choose a voice.
    /// </summary>
    public string Language { get; set; }

    /// <summary>
    /// Creates an element of the given type under the given parent, or under the root when there is
    /// no parent.
    /// </summary>
    public PdfStructureElement CreateElement(PdfTag tag, PdfStructureElement parent = null)
    {
        var element = new PdfStructureElement(_document, tag);
        _document._irefTable.Add(element);

        if (parent == null)
            Root.Add(element);
        else
            parent.Add(element);

        return element;
    }

    /// <summary>
    /// Answers the namespace of the given name, adding it to the tree first when it is new, and
    /// raises the document to PDF 2.0, which is where namespaces come from.
    /// </summary>
    /// <param name="name">
    /// The namespace name, usually a URI, such as one of your own or
    /// <c>http://iso.org/pdf2/ssn</c> for PDF 2.0's standard types. Compared exactly.
    /// </param>
    public PdfStructureNamespace AddNamespace(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        PdfVersionRequirements.Require(_document, 20);

        foreach (var existing in _namespaces)
        {
            if (existing.Name == name)
                return existing;
        }

        var added = name == Pdf20NamespaceName ? Pdf20Namespace : new PdfStructureNamespace(_document, name);
        _namespaces.Add(added);
        return added;
    }

    // Namespace names, not addresses: nothing is ever fetched from them, and ISO 32000-2 spells them
    // with "http", so those are the only strings a reader will recognise.
#pragma warning disable S5332 // Namespace identifiers, never requested; the standard fixes their scheme.
    internal const string Pdf17NamespaceName = "http://iso.org/pdf/ssn";
    internal const string Pdf20NamespaceName = "http://iso.org/pdf2/ssn";
#pragma warning restore S5332

    /// <summary>The PDF 2.0 standard structure namespace, one dictionary for the whole document.</summary>
    internal PdfStructureNamespace Pdf20Namespace =>
        _pdf20Namespace ??= new PdfStructureNamespace(_document, Pdf20NamespaceName);

    /// <summary>
    /// Takes back what the last save wrote for PDF 2.0, then puts each element whose type only PDF 2.0
    /// defines in the PDF 2.0 namespace. Raises the document to PDF 2.0 for such a type and for a
    /// namespace the caller added, whatever the version was set to since. Called before anything else
    /// is prepared for saving, because the version decides what is written, and no sooner, because
    /// <see cref="PdfStructureTreeRoot.RoleMap"/> may name a type as the caller's own at any time
    /// until then.
    /// </summary>
    internal void PlacePdf20Types()
    {
        foreach (var ns in _namespaces)
            RequirePdf20("the structure namespace " + ns.Name + ", which only PDF 2.0 can hold. "
                         + "Drop the claim, or build the document without the namespace.");

        foreach (var element in ElementsOfTheTree())
        {
            element.TakeBackPlacing();

            if (!element.Tag.IsPdf20Only || element.Elements.ContainsKey(PdfStructureElement.Keys.NS)
                                         || Root.Maps(element.Tag.Name))
                continue;

            RequirePdf20("the structure element type " + element.Tag.Name + ", which only PDF 2.0 "
                         + "defines. Use a type of PDF 1.7, drop the claim, or, if the name is a type of "
                         + "your own, map it in Structure.Root.RoleMap.");
            element.PlaceInPdf20Namespace(element.Tag);
        }
    }

    /// <summary>
    /// Raises the document to PDF 2.0 for something the caller named, or refuses when a claim rules
    /// that version out.
    /// </summary>
    private void RequirePdf20(string what)
    {
        // Before the version is raised or an element placed, so that a refused save leaves neither
        // behind in a document the caller goes on to change and save.
        if (_document.Options.UAConformance == PdfUAConformance.PdfUA1
            || _document.Options.Conformance != PdfAConformance.None)
            throw new InvalidOperationException(
                "The document claims " + Metadata.PdfConformanceWriter.ClaimName(_document.Options)
                + ", which is defined on PDF 1.7 or earlier, and uses " + what);

        PdfVersionRequirements.Require(_document, 20);
    }

    /// <summary>
    /// Allocates the next marked-content identifier for a content stream and records which element
    /// it belongs to. The identifier is an index into that stream's run of the parent tree, so it
    /// counts from zero in every stream rather than across the document.
    /// </summary>
    /// <param name="page">The page the mark is drawn on.</param>
    /// <param name="stretch">
    /// The stretch of its element's content the mark is part of, which says where among the
    /// element's kids the content item goes.
    /// </param>
    /// <param name="form">
    /// The form whose content holds the mark, or null for the page's own content. It has to be
    /// painted on <paramref name="page"/>, once, and not inside a sequence that is itself a
    /// content item: ISO 32000-1 14.7.4.2 lets a form's content join the tree as a whole or mark
    /// by mark, and never both.
    /// </param>
    internal int AddMarkedContent(PdfPage page, PdfContentStretch stretch, PdfFormXObject form = null)
    {
        // Whichever stream the mark is in. A page whose only marks are in a form is still a page
        // of a tagged document, which PdfUaValidator holds to its /StructParents and /Tabs.
        RegisterPage(page);

        var marks = form == null ? MarksOf(page) : MarksOf(form);
        var mcid = marks.Add(stretch.Element);
        stretch.Add(stretch.Element.ContentItem(page, mcid, form));
        return mcid;
    }

    /// <summary>
    /// Hands out the next marked-content identifier for a page and records which element it belongs
    /// to in the page's run of the parent tree, without adding a content item to the element.
    /// </summary>
    /// <remarks>
    /// For a caller that puts the content item in itself, because it is replacing a kid in place
    /// rather than adding one at the end: flattening a form puts a marked-content reference where
    /// the annotation's <c>/OBJR</c> was.
    /// </remarks>
    internal int AllocateMarkedContent(PdfPage page, PdfStructureElement element)
    {
        return MarksOf(page).Add(element);
    }

    /// <summary>
    /// Takes back a marked-content identifier and the content item that names it, because the
    /// sequence was removed from the content stream without ever holding anything.
    /// </summary>
    /// <remarks>
    /// Only the identifier handed out last in its content stream can go. Removing one from the
    /// middle would renumber every mark after it, and those numbers are already in the content
    /// stream. A sequence is taken back when it is found to be empty and nothing was drawn in
    /// between, so it is the last unless something numbered a mark there without drawing one,
    /// as flattening a form field does.
    /// <para>
    /// The content item is the stretch's own and is found wherever it stands among the element's
    /// kids. An element that has gained a child element or an annotation since the sequence
    /// opened has that last, and the item still has to go: left behind it names a mark that is
    /// not in the content, a hole a reader following it falls into.
    /// </para>
    /// </remarks>
    /// <returns>
    /// Whether the identifier was taken back. False changes nothing and leaves the tree naming
    /// the mark, so the mark has to stay in the content stream.
    /// </returns>
    internal bool RemoveMarkedContent(PdfPage page, PdfContentStretch stretch, int mcid, PdfFormXObject form = null)
    {
        var stream = (PdfDictionary)form ?? page;
        if (!_streams.TryGetValue(stream, out var marks))
            return false;

        var last = marks.Elements.Count - 1;
        if (mcid != last)
            return false;

        // Both or neither: the index into the stream's marks is the identifier, so the next
        // sequence reuses the number, and an element still naming it would then point at a mark
        // that has become somebody else's.
        if (!stretch.TakeBackLast())
            return false;

        marks.Elements.RemoveAt(last);

        // A page stays in the tree once it is there, marked or not. A form is there for its marks
        // alone, and one left with none is a form like any other again.
        if (form != null && marks.Elements.Count == 0)
        {
            _streams.Remove(form);
            form.Elements.Remove(PdfFormXObject.Keys.StructParents);
        }

        return true;
    }

    /// <summary>
    /// Brings a page into the structure tree without tagging anything on it, giving it the
    /// <c>/StructParents</c> and <c>/Tabs</c> that every page of a tagged document needs.
    /// </summary>
    /// <remarks>
    /// A page acquires those the moment something on it is tagged, so this is only needed for a page
    /// that draws nothing — a blank page between chapters, say. Without it such a page is
    /// indistinguishable from one imported out of an untagged document, and a validator is right to
    /// object to both. Calling it twice for the same page does nothing the second time.
    /// </remarks>
    public void RegisterPage(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        MarksOf(page);
    }

    /// <summary>
    /// Joins an annotation to an element, so that a link is reachable by a reader walking the
    /// structure rather than only by one hit-testing rectangles.
    /// </summary>
    public void AddAnnotation(PdfStructureElement element, PdfPage page, PdfDictionary annotation)
    {
        element.AddObjectReference(page, annotation);

        // An annotation is indexed by the parent tree through its own /StructParent — a key of its
        // own, resolving to a single element rather than to the array a page's key resolves to.
        var key = _nextParentKey++;
        annotation.Elements.SetInteger("/StructParent", key);
        _annotations.Add(new KeyValuePair<int, PdfStructureElement>(key, element));
    }

    /// <summary>
    /// Forgets the parent tree entries <see cref="AddAnnotation"/> recorded for annotations that
    /// have been removed from the document.
    /// </summary>
    /// <remarks>
    /// The entries are held here until <see cref="PrepareForSave"/> writes them into the parent
    /// tree, so removing the annotation's key from the tree alone would be undone at the next save.
    /// </remarks>
    internal void ForgetAnnotationKeys(ICollection<int> keys)
    {
        if (keys.Count == 0)
            return;

        var forgotten = new HashSet<int>(keys);
        _annotations.RemoveAll(pair => forgotten.Contains(pair.Key));
    }

    /// <summary>
    /// The element a mark belongs to, by the page or the form whose content it is in, or null when
    /// this builder handed out no such identifier there.
    /// </summary>
    internal PdfStructureElement ElementOfMark(PdfDictionary stream, int mcid) =>
        _streams.TryGetValue(stream, out var marks) && mcid >= 0 && mcid < marks.Elements.Count
            ? marks.Elements[mcid]
            : null;

    private StreamMarks MarksOf(PdfPage page)
    {
        if (_streams.TryGetValue(page, out var marks))
            return marks;

        marks = new StreamMarks(_nextParentKey++);
        _streams[page] = marks;
        page.Elements.SetInteger(PdfPage.Keys.StructParents, marks.StructParents);

        // Written for every tagged page rather than only for one claiming PDF/UA, because it is a
        // mechanical consequence of there being a structure tree and no caller could want otherwise.
        // Unset, the tab key walks the annotations in the order they sit in the array — which is
        // drawing order, which is the order the tree exists to correct.
        page.Elements.SetName(PdfPage.Keys.Tabs, "/S");
        return marks;
    }

    private StreamMarks MarksOf(PdfFormXObject form)
    {
        if (_streams.TryGetValue(form, out var marks))
            return marks;

        marks = new StreamMarks(_nextParentKey++);
        _streams[form] = marks;
        form.Elements.SetInteger(PdfFormXObject.Keys.StructParents, marks.StructParents);

        // A marked-content reference names the form by an indirect reference, so it needs one
        // before the form is ever painted.
        if (form.Reference == null)
            _document._irefTable.Add(form);

        return marks;
    }

    /// <summary>
    /// Hangs the tree off the catalog and fills in the parent tree. Called while the document is
    /// preparing to be saved, because elements may be added until then.
    /// </summary>
    internal void PrepareForSave()
    {
        var entries = new List<KeyValuePair<int, PdfItem>>(_streams.Count + _annotations.Count);
        foreach (var pair in _streams)
        {
            var elements = new PdfArray(_document);
            foreach (var element in pair.Value.Elements)
                elements.Elements.Add(element.Reference);

            _document._irefTable.Add(elements);
            entries.Add(new KeyValuePair<int, PdfItem>(pair.Value.StructParents, elements.Reference));
        }

        foreach (var pair in _annotations)
            entries.Add(new KeyValuePair<int, PdfItem>(pair.Key, pair.Value.Reference));

        // All the entries at once: the tree is written again whole each time one is put in, so putting
        // them in one by one takes time that grows with the square of the page count.
        Root.ParentTree.Update([], entries);

        // Greater than every key handed out, pages and annotations alike, because it is what a later
        // revision adding to the tree starts counting from. Derived from the page count it could
        // name a key that is already in use.
        Root.Elements.SetInteger(PdfStructureTreeRoot.Keys.ParentTreeNextKey, _nextParentKey);
        Root.SetIdTree(NamedElements());
        Root.PrepareForSave();

        if (_document.Version >= 20)
        {
            ApplyPdf20Namespace();
            ListNamespaces();
        }
        else if (_pdf20Namespace != null)
        {
            // An earlier save was at PDF 2.0. Nothing names the dictionary now, so compacting drops
            // it from the document and a later save at PDF 2.0 needs a new one.
            Root.Elements.Remove(PdfStructureTreeRoot.Keys.Namespaces);
            _pdf20Namespace = null;
        }

        var catalog = _document.Catalog;
        catalog.Elements[PdfCatalog.Keys.StructTreeRoot] = Root.Reference;

        // Saying the document is tagged is a claim about the whole of it, and it is what makes a
        // reader look for the tree at all.
        var markInfo = new PdfDictionary(_document);
        markInfo.Elements.SetBoolean("/Marked", true);
        catalog.Elements[PdfCatalog.Keys.MarkInfo] = markInfo;

        if (!string.IsNullOrEmpty(Language))
            catalog.Elements.SetString(PdfCatalog.Keys.Lang, Language);

        if (_document.Version >= 20)
            Destinations.Write();
    }

    /// <summary>
    /// Retags <c>/Note</c> as <c>/FENote</c>, and puts the root's <c>/Document</c> child and every
    /// retagged element explicitly in the PDF 2.0 structure namespace — ISO 14289-2 clauses 8.2.5.2
    /// and 8.2.5.14. Done for every document at PDF 2.0, whether or not it claims PDF/UA-2.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>/NS</c> only where it is needed, found by trial against veraPDF rather than assumed from
    /// the specification's inheritance rule for namespaces, which did not hold up here: a validator
    /// left unnamespaced held every element down the tree to the PDF 1.7 default regardless of what
    /// an ancestor declared, and held <em>every</em> element explicitly renamespaced to the PDF 2.0
    /// one instead — including <c>/Reference</c>, which that namespace does not recognise as a
    /// standard type but the PDF 1.7 default does.
    /// </para>
    /// <para>
    /// So this sets <c>/NS</c> on the root's single <c>/Document</c> child, which the rule names
    /// outright, and on each <c>/Note</c> it retags as <c>/FENote</c>, PDF 2.0's replacement. Everything
    /// else — <c>/Sect</c>, <c>/P</c>, <c>/L</c>, <c>/Lbl</c>, <c>/LI</c>, <c>/Reference</c> among
    /// them — is left with no <c>/NS</c> of its own, exactly as it already validated correctly under
    /// PDF/UA-1. An element the caller put in a namespace is left as it is.
    /// </para>
    /// </remarks>
    private void ApplyPdf20Namespace()
    {
        if (Root.Elements[PdfStructureTreeRoot.Keys.K] is PdfArray kids && kids.Elements.Count == 1
            && PdfReference.Dereference(kids.Elements[0]) is PdfStructureElement { Tag.Name: "/Document", Namespace: null } document)
        {
            document.PlaceInPdf20Namespace(document.Tag);
        }

        foreach (var element in ElementsOfTheTree())
        {
            // A /Note in a namespace of the caller's own is their type, not PDF 1.7's.
            if (element.Tag == PdfTag.Note && element.Namespace == null)
                element.PlaceInPdf20Namespace(PdfTag.FootnoteOrEndnote);
        }
    }

    /// <summary>
    /// ISO 32000-2 14.7.4.1: the root lists every namespace the tree names. An element's <c>/NS</c>
    /// is a pointer into this array rather than a declaration of its own, so a namespace that
    /// appears only on the element is one a reader has nothing to resolve it against.
    /// </summary>
    private void ListNamespaces()
    {
        var namespaces = new PdfArray(_document);
        foreach (var ns in _namespaces)
        {
            ns.PrepareForSave();
            namespaces.Elements.Add(ns.Reference);
        }

        if (!_namespaces.Contains(Pdf20Namespace))
            namespaces.Elements.Add(Pdf20Namespace.Reference);

        Root.Elements[PdfStructureTreeRoot.Keys.Namespaces] = namespaces;
    }

    /// <summary>
    /// Every element that carries an <see cref="PdfStructureElement.Id"/>, sorted by it, ready to be
    /// written as the <c>/IDTree</c>.
    /// </summary>
    /// <remarks>
    /// Found by walking the tree rather than recorded as identifiers are handed out, so that an
    /// identifier a caller set themselves is indexed exactly like one this library generated. The
    /// alternative — a registration call beside the property — is a call somebody will forget, and
    /// forgetting it writes an element nothing can look up.
    /// </remarks>
    private List<KeyValuePair<string, PdfStructureElement>> NamedElements()
    {
        var named = new List<KeyValuePair<string, PdfStructureElement>>();
        foreach (var element in ElementsOfTheTree())
        {
            var id = element.Id;
            if (!string.IsNullOrEmpty(id))
                named.Add(new KeyValuePair<string, PdfStructureElement>(id, element));
        }

        // Ordinal, because a reader is entitled to binary-search the tree and compares the keys as
        // bytes.
        named.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));

        for (var idx = 1; idx < named.Count; idx++)
        {
            // Two elements under one name make the index ambiguous, and the loser is silently
            // unreachable. Refused rather than resolved, because which of the two a reader should
            // land on is a question about the document.
            if (string.CompareOrdinal(named[idx - 1].Key, named[idx].Key) == 0)
                throw new InvalidOperationException(
                    "Two structure elements share the identifier '" + named[idx].Key + "'. An "
                    + "identifier is what something else points at, so it has to name one element — "
                    + "give one of them an identifier of its own.");
        }

        return named;
    }

    /// <summary>
    /// Every element of the tree, each once however often the tree lists it, and however deep it is.
    /// Kids hold three different things, and only a structure element can have kids of its own.
    /// </summary>
    internal IEnumerable<PdfStructureElement> ElementsOfTheTree()
    {
        // An element made its own ancestor, or an array that holds itself, would otherwise be walked
        // forever.
        var seen = new HashSet<PdfItem>();
        var pending = new Stack<PdfItem>();
        pending.Push(Root.Elements[PdfStructureTreeRoot.Keys.K]);

        while (pending.Count > 0)
        {
            switch (PdfReference.Dereference(pending.Pop()))
            {
                case PdfArray array when seen.Add(array):
                    for (var index = array.Elements.Count - 1; index >= 0; index--)
                        pending.Push(array.Elements[index]);
                    break;

                case PdfStructureElement element when seen.Add(element):
                    yield return element;
                    pending.Push(element.Elements[PdfStructureElement.Keys.K]);
                    break;
            }
        }
    }

    /// <summary>
    /// What one content stream, a page's own or a form's, contributes to the parent tree: the key
    /// it is filed under, and the elements its marks belong to, in identifier order.
    /// </summary>
    private sealed class StreamMarks
    {
        public StreamMarks(int structParents) => StructParents = structParents;

        public int StructParents { get; }

        public List<PdfStructureElement> Elements { get; } = [];

        /// <summary>Files the next mark under an element and answers its identifier.</summary>
        public int Add(PdfStructureElement element)
        {
            Elements.Add(element);
            return Elements.Count - 1;
        }
    }
}
