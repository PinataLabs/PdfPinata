using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Rendering;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// The files a document carries, and the way to add one or associate one with a part of it.
/// </summary>
/// <remarks>
/// <para>
/// An attachment reaches a document through two places at once, and both are needed. The catalog's
/// <c>/AF</c> array <em>associates</em> the file with the document — which is what makes it part of
/// the document rather than merely present in it, and what PDF/A-3 requires of every embedded file
/// — while the <c>/Names /EmbeddedFiles</c> name tree is what a viewer reads to populate its
/// attachments pane. A file in only the first is invisible to a reader; a file in only the second
/// is invisible to a validator. <see cref="Add(string,byte[],PdfAFRelationship,string,string)"/>
/// writes both.
/// </para>
/// <para>
/// Reading looks in both, so an attachment put there by another producer is found whichever of the
/// two that producer wrote. The order is the <c>/AF</c> order first, then anything the name tree
/// holds that <c>/AF</c> does not.
/// </para>
/// <para>
/// A page, a form or image XObject, an annotation and a structure element may each have an
/// <c>/AF</c> of their own, for a file that belongs to that part alone.
/// <see cref="Embed"/> makes such a file, <see cref="Associate(PdfFileSpecification,PdfDictionary)"/>
/// associates it and <see cref="AssociatedWith"/> reads it back. One file may be associated with
/// several parts and is still written once. Those files are not counted among the document's own:
/// neither the enumeration nor <see cref="Count"/> reports them.
/// </para>
/// <para>
/// PDF/A-3 is the only archival profile that may carry an attachment at all, and it is what the
/// hybrid e-invoice formats — ZUGFeRD, Factur-X — are built on. Attaching the invoice XML with
/// <see cref="PdfAFRelationship.Data"/> and claiming
/// <see cref="PdfAConformance.PdfA3B"/> is the whole of what those formats ask of the PDF side.
/// </para>
/// </remarks>
public sealed class PdfAttachments : IEnumerable<PdfFileSpecification>
{
    /// <summary>
    /// The kind of name tree an attachment is listed in, under the catalog's <c>/Names</c>.
    /// </summary>
    private const string EmbeddedFiles = "/EmbeddedFiles";

    /// <summary>
    /// What ISO 19005-3 says to write as an attachment's media type when the real one is not known.
    /// </summary>
    private const string UnknownMediaType = "application/octet-stream";

    private readonly PdfDocument _document;

    internal PdfAttachments(PdfDocument document)
    {
        _document = document;
    }

    /// <summary>
    /// Gets how many files the document carries.
    /// </summary>
    public int Count => Specifications().Count;

    /// <summary>
    /// Gets the file at the given position, in the order <see cref="GetEnumerator"/> reports.
    /// </summary>
    public PdfFileSpecification this[int index]
    {
        get
        {
            var specifications = Specifications();
            if (index < 0 || index >= specifications.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "The document carries " + specifications.Count + " attachment(s).");
            return specifications[index];
        }
    }

    /// <summary>
    /// Attaches a file to the document and returns the specification describing it, so that a caller
    /// can set anything this does not cover.
    /// </summary>
    /// <param name="fileName">
    /// The name the file is carried under, which is both what a reader shows and the key it is found
    /// by. Two attachments may not share one.
    /// </param>
    /// <param name="bytes">The content of the file. Embedded as it is given, uncompressed by this.</param>
    /// <param name="relationship">
    /// What the file has to do with the document. The default says nothing, honestly; an e-invoice
    /// wants <see cref="PdfAFRelationship.Data"/>.
    /// </param>
    /// <param name="description">What a viewer shows beside the name, or null for none.</param>
    /// <param name="mimeType">
    /// The media type, written as the embedded stream's <c>/Subtype</c> — "text/xml" for an invoice.
    /// Null leaves it unsaid.
    /// </param>
    public PdfFileSpecification Add(string fileName, byte[] bytes,
        PdfAFRelationship relationship = PdfAFRelationship.Unspecified,
        string description = null, string mimeType = null)
    {
        CheckFile(fileName, bytes);

        if (IsTaken(fileName))
            throw new InvalidOperationException(
                "This document already carries a file called '" + fileName + "'. A name is what "
                + "identifies an attachment to a reader and what it is listed under, so two cannot "
                + "share one — attach the second under a name of its own.");

        var specification = Embed(fileName, bytes, relationship, description, mimeType);

        // An attachment is written with entries later than the header this library defaults to: /UF
        // is PDF 1.7 and /AF later still, and a document announcing 1.4 while carrying them tells a
        // reader it may ignore exactly the parts that make the attachment findable. A PDF/A-3 claim
        // raises the same floor, so this is what the document that makes no claim was missing.
        PdfVersionRequirements.Require(_document, 17);

        Associate(specification);
        Register(fileName, specification);

        return specification;
    }

    /// <summary>
    /// Embeds a file in the document without attaching it to anything, for a file that belongs to a
    /// part of the document. Hand the result to
    /// <see cref="Associate(PdfFileSpecification,PdfDictionary)"/>.
    /// </summary>
    /// <param name="fileName">The name the file is carried under, which is what a reader shows.</param>
    /// <param name="bytes">The content of the file. Embedded as it is given, uncompressed by this.</param>
    /// <param name="relationship">What the file has to do with what it is associated with.</param>
    /// <param name="description">What a viewer shows beside the name, or null for none.</param>
    /// <param name="mimeType">The media type, or null for <c>application/octet-stream</c>.</param>
    /// <remarks>
    /// A file that is never associated with anything is left out by a full save, though
    /// <see cref="PdfDocument.SaveIncremental"/> writes it, as it writes every new object. Neither
    /// this nor associating the file with a part raises the document's version.
    /// </remarks>
    public PdfFileSpecification Embed(string fileName, byte[] bytes,
        PdfAFRelationship relationship = PdfAFRelationship.Unspecified,
        string description = null, string mimeType = null)
    {
        CheckFile(fileName, bytes);

        var embedded = new PdfEmbeddedFile(_document, bytes)
        {
            // Always said, and said as octet-stream when the caller had nothing to say. PDF/A-3 requires
            // the media type of every attachment, and the standard names this value for "unknown" —
            // so leaving the entry out to be honest about not knowing produces a file that conforms to
            // nothing, where writing it says exactly as much and conforms.
            MimeType = string.IsNullOrEmpty(mimeType) ? UnknownMediaType : mimeType,

            // Stamped rather than left out. PDF/A-3 requires it of an attachment, and an archive that
            // cannot say how old the thing it is keeping is has lost half the point of keeping it — the
            // file system the bytes came from is not there to be asked afterwards.
            ModificationDate = GlobalTimeSettings.Now
        };

        var specification = new PdfFileSpecification(_document, fileName, embedded)
        {
            Relationship = relationship,
            Description = description
        };

        // Indirect because it has to be: ISO 32000-1 says a file specification carrying /EF is
        // referenced indirectly, and everything that lists it holds a reference to it rather than
        // a copy — which is what keeps them talking about one file instead of two.
        _document._irefTable.Add(specification);

        return specification;
    }

    private static void CheckFile(string fileName, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        if (fileName.Length == 0)
            throw new ArgumentException(
                "An attachment has to be named: the name is what a reader shows and what the file is "
                + "found by.", nameof(fileName));
        ArgumentNullException.ThrowIfNull(bytes);
    }

    /// <summary>
    /// Associates a file specification the caller already has with the document, by listing it in
    /// the catalog's <c>/AF</c> array. Answers whether it was added, which is false if it was listed
    /// already.
    /// </summary>
    /// <remarks>
    /// What <see cref="Add(string,byte[],PdfAFRelationship,string,string)"/> does for a file it has
    /// just embedded, offered on its own for the file that arrived another way — the one on a
    /// <see cref="Annotations.PdfFileAttachmentAnnotation"/>, most of all. Such a file is in the
    /// document and PDF/A-3 requires it to be associated, and there is nothing to attach a second
    /// time: it is the same bytes, wanting one more mention. The name tree is deliberately not
    /// touched, because an annotation's attachment is shown by the annotation.
    /// </remarks>
    public bool Associate(PdfFileSpecification specification) =>
        Associate(specification, _document.Catalog);

    /// <summary>
    /// Associates a file with a part of the document, by listing it in that part's <c>/AF</c> array
    /// after whatever is there already. Answers whether it was added, which is false if it was listed
    /// already.
    /// </summary>
    /// <param name="specification">
    /// The file, from <see cref="Embed"/> or from anywhere else in this document. Its
    /// <see cref="PdfFileSpecification.Relationship"/> says what it has to do with the part.
    /// </param>
    /// <param name="part">
    /// A page, an annotation, a structure element, or the dictionary of a form or image XObject read
    /// from a file. It has to belong to this document already, so add a page or an annotation first.
    /// </param>
    /// <remarks>
    /// The name tree is not touched, so a viewer's attachments pane does not list a file for being
    /// associated with a part.
    /// </remarks>
    public bool Associate(PdfFileSpecification specification, PdfDictionary part)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(part);

        if (!ReferenceEquals(part.Owner, _document))
            throw new InvalidOperationException(
                "A file can be associated only with a part of this document. Add the page or the "
                + "annotation to it first.");
        if (specification.Owner != null && !ReferenceEquals(specification.Owner, _document))
            throw new InvalidOperationException(
                "The file specification belongs to another document. Embed the file in this one.");

        MakeIndirect(specification);

        if (AssociatedWith(part).Contains(specification))
            return false;

        AssociatedFilesOf(part).Elements.Add(specification.Reference);
        return true;
    }

    /// <summary>
    /// Associates a file with an image or a form drawn by this library, by listing it in the
    /// <c>/AF</c> array of the XObject the image or form is written as. Answers whether it was added.
    /// </summary>
    /// <param name="specification">The file, as for the other overload.</param>
    /// <param name="image">
    /// An <see cref="XImage"/>, <see cref="XForm"/> or <see cref="XPdfForm"/>. This may be called
    /// before or after it is drawn. Set an image's properties first, and an <see cref="XPdfForm"/>'s
    /// page number, because they decide which XObject is meant.
    /// </param>
    /// <remarks>
    /// Every place that draws the same image shares one XObject, and so shares the association. An
    /// image that is never drawn is left out by a full save, and its file with it;
    /// <see cref="PdfDocument.SaveIncremental"/> writes both.
    /// </remarks>
    public bool Associate(PdfFileSpecification specification, XImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Associate(specification, XObjectOf(image));
    }

    /// <summary>
    /// The files listed in the <c>/AF</c> entry of a part of the document, in the order it lists them.
    /// Empty if it has none.
    /// </summary>
    /// <param name="part">
    /// A page, an annotation, a structure element, or the dictionary of a form or image XObject.
    /// </param>
    public IReadOnlyList<PdfFileSpecification> AssociatedWith(PdfDictionary part)
    {
        ArgumentNullException.ThrowIfNull(part);

        var found = new List<PdfFileSpecification>();
        // Another producer may have written one specification where this library writes an array.
        var entry = part.Elements[PdfCatalog.Keys.AF];
        if (PdfReference.Dereference(entry) is PdfArray array)
        {
            for (var idx = 0; idx < array.Elements.Count; idx++)
            {
                if (IsFileSpecification(array.Elements[idx]))
                    AddOnce(found, Resolve(array, idx));
            }
        }
        else if (IsFileSpecification(entry))
        {
            AddOnce(found, Resolve(part, PdfCatalog.Keys.AF));
        }

        return found;
    }

    /// <summary>
    /// Whether an item can be told to be a file specification. A key called <c>/AF</c> may also be a
    /// name a producer gave a resource, and resolving a font or an image listed under it would turn
    /// it into a file specification.
    /// </summary>
    private static bool IsFileSpecification(PdfItem item)
    {
        return PdfReference.Dereference(item) switch
        {
            PdfFileSpecification => true,
            PdfDictionary { Stream: null } dictionary =>
                dictionary.Elements.GetName(PdfFileSpecification.Keys.Type) == "/Filespec"
                || dictionary.Elements.ContainsKey(PdfFileSpecification.Keys.EF)
                || dictionary.Elements.ContainsKey(PdfFileSpecification.Keys.F)
                || dictionary.Elements.ContainsKey(PdfFileSpecification.Keys.UF),
            _ => false
        };
    }

    private PdfDictionary XObjectOf(XImage image)
    {
        PdfDictionary xObject;
        switch (image)
        {
            case XPdfForm imported:
                xObject = _document.FormTable.GetForm(imported);
                break;
            case XForm form:
                // Asking the form table would give a form of another document an empty XObject here.
                if (!ReferenceEquals(form.Owner, _document))
                    throw new InvalidOperationException("The XForm was made for another document.");
                xObject = form.PdfForm;
                break;
            default:
                xObject = _document.ImageTable.GetImage(image);
                break;
        }

        if (!xObject.IsIndirect)
            _document._irefTable.Add(xObject);

        return xObject;
    }

    /// <summary>
    /// Stops the document carrying the given file, and answers whether it was carrying it. The
    /// bytes are not hunted down and deleted: an object nothing reaches is dropped when the
    /// document is saved. A page or other part that lists the file in its own <c>/AF</c> still does.
    /// </summary>
    public bool Remove(PdfFileSpecification specification)
    {
        ArgumentNullException.ThrowIfNull(specification);

        var removedFromAssociated = RemoveFromAssociated(specification);
        var removedFromLeaves = RemoveFromLeaves(specification);
        return removedFromAssociated || removedFromLeaves;
    }

    /// <summary>
    /// Removes the file from the catalog's <c>/AF</c> array, dropping the array once it is empty.
    /// </summary>
    private bool RemoveFromAssociated(PdfFileSpecification specification)
    {
        if (!AssociatedWith(_document.Catalog).Contains(specification))
            return false;

        var associated = AssociatedFilesOf(_document.Catalog);
        for (var idx = associated.Elements.Count - 1; idx >= 0; idx--)
        {
            if (ReferenceEquals(Resolve(associated, idx), specification))
                associated.Elements.RemoveAt(idx);
        }

        if (associated.Elements.Count == 0)
            _document.Catalog.Elements.Remove(PdfCatalog.Keys.AF);

        return true;
    }

    /// <summary>
    /// Removes the file from the <c>/EmbeddedFiles</c> name tree's leaves.
    /// </summary>
    private bool RemoveFromLeaves(PdfFileSpecification specification)
    {
        var leaves = Leaves();
        if (leaves == null)
            return false;

        var removed = false;
        // Backwards, and two at a time: the array alternates key and value, so removing a pair
        // from the front would renumber every pair after it mid-walk.
        for (var idx = leaves.Elements.Count - 2; idx >= 0; idx -= 2)
        {
            if (!ReferenceEquals(Resolve(leaves, idx + 1), specification))
                continue;

            leaves.Elements.RemoveAt(idx + 1);
            leaves.Elements.RemoveAt(idx);
            removed = true;
        }

        return removed;
    }

    /// <summary>
    /// Gets an enumerator over the files the document carries.
    /// </summary>
    public IEnumerator<PdfFileSpecification> GetEnumerator() => Specifications().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Every file the document carries, from the association array first and then from the name
    /// tree, without repeating one that is in both — which, for anything this library wrote, is
    /// all of them.
    /// </summary>
    private List<PdfFileSpecification> Specifications() => Reachable(includeParts: false);

    /// <summary>
    /// Every file specification the document can be reached through: the catalog's <c>/AF</c> array
    /// first, then the <c>/EmbeddedFiles</c> name tree, and — when asked for — each page's file
    /// attachment annotations and the <c>/AF</c> of every part, without repeating one that is in more
    /// than one of them.
    /// </summary>
    /// <param name="includeParts">
    /// Whether to reach a file that hangs off a <see cref="Annotations.PdfFileAttachmentAnnotation"/>
    /// or is associated with a part alone. False is what the public enumeration wants, because such a
    /// file is shown by, or belongs to, that part — see
    /// <see cref="Associate(PdfFileSpecification)"/>. True is what the PDF/A rules want, because they
    /// are about the file being in the document and not about how it got there.
    /// </param>
    /// <remarks>
    /// The one walk, so that the public surface and
    /// <see cref="Metadata.PdfConformanceWriter"/> cannot drift apart over what a document carries.
    /// It answers what is reachable and nothing more: whether a specification carries bytes or
    /// merely names a file somewhere else is a PDF/A question, and stays beside the rule that asks
    /// it. No cycle guard of its own is needed either — <c>/AF</c> and a page's <c>/Annots</c> are
    /// flat arrays, <see cref="PdfNameTree"/> already guards the one structure that can lead back
    /// into itself, and the walk over every part is the cross-reference table's own.
    /// </remarks>
    internal List<PdfFileSpecification> Reachable(bool includeParts)
    {
        var found = new List<PdfFileSpecification>();

        foreach (var specification in AssociatedWith(_document.Catalog))
            AddOnce(found, specification);

        foreach (var (_, leaves, index) in PdfNameTree.Places(PdfNameTree.Root(_document, EmbeddedFiles), 0, []))
            AddOnce(found, Resolve(leaves, index));

        if (includeParts)
        {
            AddAnnotationAttachments(found);
            foreach (var specification in AssociatedWithAnything())
                AddOnce(found, specification);
        }

        return found;
    }

    /// <summary>
    /// Every file listed in the <c>/AF</c> of the catalog or of anything reachable from it.
    /// </summary>
    internal List<PdfFileSpecification> AssociatedWithAnything()
    {
        var found = new List<PdfFileSpecification>();

        var reachable = _document._irefTable.TransitiveClosure(_document.Catalog, null);
        foreach (var current in WithDirectValues(reachable.Select(reference => reference.Value)
                     .Prepend(_document.Catalog)))
        {
            if (current is not PdfDictionary dictionary)
                continue;

            foreach (var specification in AssociatedWith(dictionary))
                AddOnce(found, specification);
        }

        return found;
    }

    /// <summary>
    /// Adds the file each page's annotations hang off by <c>/FS</c>.
    /// </summary>
    private void AddAnnotationAttachments(List<PdfFileSpecification> found)
    {
        foreach (var page in _document.Pages)
        {
            var annotations = page.Elements.GetArray("/Annots");
            if (annotations == null)
                continue;

            foreach (var item in annotations.Elements)
            {
                var annotation = Dictionary(item);
                if (annotation != null)
                    AddOnce(found, Resolve(annotation, "/FS"));
            }
        }
    }

    /// <summary>
    /// Gives a file specification an object number. One read from inside an array or a dictionary
    /// stands there still, and everything holding it has to hold its reference instead: an array
    /// would otherwise write the whole object where the reference belongs.
    /// </summary>
    internal void MakeIndirect(PdfFileSpecification specification)
    {
        if (specification.IsIndirect)
            return;

        _document._irefTable.Add(specification);

        // Nothing holds one that was just made, and the search reads the whole document.
        if (specification.Container == null)
            return;

        var objects = _document._irefTable.AllReferences.Select(reference => reference.Value);
        foreach (var current in WithDirectValues(objects))
        {
            if (current is PdfDictionary dictionary)
            {
                foreach (var key in dictionary.Elements.Keys.ToList())
                {
                    if (ReferenceEquals(dictionary.Elements[key], specification))
                        dictionary.Elements[key] = specification.Reference;
                }
            }
            else if (current is PdfArray array)
            {
                for (var idx = 0; idx < array.Elements.Count; idx++)
                {
                    if (ReferenceEquals(array.Elements[idx], specification))
                        array.Elements[idx] = specification.Reference;
                }
            }
        }
    }

    /// <summary>
    /// The objects given and every direct dictionary and array written inside them, each once.
    /// </summary>
    private static IEnumerable<PdfObject> WithDirectValues(IEnumerable<PdfObject> objects)
    {
        var seen = new HashSet<PdfObject>(ReferenceIdentity.Instance);
        var open = new Stack<PdfObject>(objects);
        while (open.Count != 0)
        {
            var current = open.Pop();
            if (!seen.Add(current))
                continue;

            yield return current;

            // Read after the caller has had the object, which may have replaced what it holds.
            IEnumerable<PdfItem> values = current switch
            {
                PdfDictionary dictionary => dictionary.Elements.Values,
                PdfArray array => array.Elements,
                _ => []
            };
            foreach (var value in values)
            {
                if (value is PdfObject direct)
                    open.Push(direct);
            }
        }
    }

    private static void AddOnce(List<PdfFileSpecification> found, PdfFileSpecification specification)
    {
        if (specification == null)
            return;

        // By instance rather than by name. Resolving transforms the dictionary in place and points
        // the reference at the result, so the same file reached from both places is the same object
        // the second time — while two files that happen to share a name stay two.
        foreach (var existing in found)
        {
            if (ReferenceEquals(existing, specification))
                return;
        }

        found.Add(specification);
    }

    /// <summary>
    /// The specification an entry stands for, whichever of the three shapes it arrived in: already
    /// this type, an indirect reference to one, or the plain dictionary a reader parsed.
    /// </summary>
    internal static PdfFileSpecification Resolve(PdfDictionary holder, string key)
    {
        var entry = holder.Elements[key];
        var specification = Resolve(entry);

        // A reference now leads to the specification. A dictionary written inside the holder has
        // none, so without this every look would make another object, and associating one would
        // leave the holder with a copy of its own.
        if (specification != null && entry is not PdfReference)
            holder.Elements.PutBackRetyped(key, specification);

        return specification;
    }

    /// <summary>
    /// As the other overload, for a specification in an array.
    /// </summary>
    private static PdfFileSpecification Resolve(PdfArray holder, int index)
    {
        var entry = holder.Elements[index];
        var specification = Resolve(entry);
        if (specification != null && entry is not PdfReference)
            holder.Elements.PutBackRetyped(index, specification);

        return specification;
    }

    private static PdfFileSpecification Resolve(PdfItem item)
    {
        item = PdfReference.Dereference(item);

        if (item is PdfFileSpecification specification)
            return specification;

        // Transforming re-points the reference at the new instance, so a second look answers the
        // same object rather than building another wrapper around the same dictionary.
        return item is PdfDictionary dictionary ? new PdfFileSpecification(dictionary) : null;
    }

    /// <summary>
    /// The dictionary an annotation entry stands for, whether the array holds it directly or holds
    /// a reference to it.
    /// </summary>
    private static PdfDictionary Dictionary(PdfItem item)
    {
        item = PdfReference.Dereference(item);
        return item as PdfDictionary;
    }

    /// <summary>
    /// A part's own association array, made on first use out of whatever its <c>/AF</c> holds.
    /// </summary>
    private PdfArray AssociatedFilesOf(PdfDictionary part)
    {
        // An indirect array is copied rather than added to, because another part may share it.
        if (part.Elements[PdfCatalog.Keys.AF] is PdfArray direct)
            return direct;

        var associated = new PdfArray(_document);
        foreach (var specification in AssociatedWith(part))
        {
            MakeIndirect(specification);
            associated.Elements.Add(specification.Reference);
        }

        part.Elements[PdfCatalog.Keys.AF] = associated;
        return associated;
    }

    /// <summary>
    /// The one leaf of the <c>/EmbeddedFiles</c> name tree, or null if the document has no tree yet.
    /// </summary>
    private PdfArray Leaves()
    {
        return PdfNameTree.Root(_document, EmbeddedFiles)?.Elements.GetArray("/Names");
    }

    /// <summary>
    /// Whether the document already carries a file under this name, wherever it is listed.
    /// </summary>
    private bool IsTaken(string fileName)
    {
        foreach (var specification in Specifications())
        {
            if (string.Equals(specification.FileName, fileName, StringComparison.Ordinal))
                return true;
        }

        foreach (var entry in PdfNameTree.Enumerate(_document, EmbeddedFiles))
        {
            if (string.Equals(entry.Key, fileName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Lists the file in the <c>/EmbeddedFiles</c> name tree, which is what a viewer reads to show
    /// a document's attachments.
    /// </summary>
    /// <remarks>
    /// One flat leaf, however many files there are. A name tree may be nested and has to be sorted,
    /// and nesting exists so that a reader can binary-search a tree of thousands without loading it
    /// — which is a real concern for the destinations of a large document and no concern at all for
    /// attachments, of which a document has a handful. Sorted it must be regardless, because a
    /// reader is entitled to binary-search even one node.
    /// </remarks>
    private void Register(string fileName, PdfFileSpecification specification)
    {
        var names = _document.Catalog.Elements.GetDictionary(PdfCatalog.Keys.Names);
        if (names == null)
        {
            names = new PdfDictionary(_document);
            _document._irefTable.Add(names);
            _document.Catalog.Elements[PdfCatalog.Keys.Names] = names.Reference;
        }

        var root = names.Elements.GetDictionary(EmbeddedFiles);
        if (root == null)
        {
            root = new PdfDictionary(_document);
            names.Elements.SetObject(EmbeddedFiles, root);
        }

        var leaves = root.Elements.GetArray("/Names");
        if (leaves == null)
        {
            leaves = new PdfArray(_document);
            root.Elements.SetObject("/Names", leaves);
        }

        // Where the name belongs, by the byte order a reader compares keys in. The pair goes in
        // together, so the array keeps alternating key and value.
        var at = leaves.Elements.Count;
        for (var idx = 0; idx + 1 < leaves.Elements.Count; idx += 2)
        {
            if (string.CompareOrdinal(PdfNameTree.TextOf(leaves.Elements[idx]) ?? "", fileName) > 0)
            {
                at = idx;
                break;
            }
        }

        leaves.Elements.Insert(at, new PdfString(fileName));
        leaves.Elements.Insert(at + 1, specification.Reference);
    }
}
