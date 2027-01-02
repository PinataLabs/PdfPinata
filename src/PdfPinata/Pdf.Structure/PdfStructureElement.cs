using System;
using System.Collections.Generic;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Structure;

/// <summary>
/// One node of the structure tree: a heading, a paragraph, a table cell. It says what a piece of
/// content is, and points at the marks on the page that draw it.
/// </summary>
public sealed class PdfStructureElement : PdfDictionary
{
    internal PdfStructureElement(PdfDocument document, PdfTag tag)
        : base(document)
    {
        Elements.SetName(Keys.Type, "/StructElem");
        Retag(tag);
    }

    /// <summary>
    /// Gets the structure type of this element.
    /// </summary>
    public PdfTag Tag { get; private set; }

    /// <summary>
    /// Changes the structure type of this element, for an element whose content has become
    /// something other than what it was tagged as.
    /// </summary>
    internal void Retag(PdfTag tag)
    {
        _tagBeforePlacing = null;
        Elements.SetName(Keys.S, tag.Name);
        Tag = tag;
        Namespace = null;
    }

    /// <summary>
    /// The type the caller gave this element, while saving has put it in the PDF 2.0 namespace, and
    /// null otherwise. Kept because neither half can be read back out of the element: a caller may
    /// name the PDF 2.0 namespace, and <c>/FENote</c>, themselves.
    /// </summary>
    private PdfTag? _tagBeforePlacing;

    /// <summary>
    /// Puts this element in the PDF 2.0 namespace as the given type, on the library's account rather
    /// than the caller's, until <see cref="TakeBackPlacing"/>.
    /// </summary>
    internal void PlaceInPdf20Namespace(PdfTag tag)
    {
        var asked = Tag;
        Retag(tag);
        Elements[Keys.NS] = Owner.Structure.Pdf20Namespace.Reference;
        _tagBeforePlacing = asked;
    }

    /// <summary>
    /// Undoes <see cref="PlaceInPdf20Namespace"/>. An element it did not place is left alone.
    /// </summary>
    internal void TakeBackPlacing()
    {
        if (_tagBeforePlacing is { } asked)
            Retag(asked);
    }

    /// <summary>
    /// Gets or sets the namespace that defines this element's structure type. Null means the default
    /// namespace, PDF 1.7's. Setting one raises the document to PDF 2.0, as
    /// <see cref="PdfStructureBuilder.AddNamespace"/> does.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A type that only PDF 2.0 defines, such as <see cref="PdfTag.Title"/>, needs nothing set here:
    /// saving puts an element with no namespace of its own in the PDF 2.0 one, unless
    /// <see cref="PdfStructureTreeRoot.RoleMap"/> maps the name, which makes it a type of yours in
    /// the default namespace. Until then this answers null. Set a namespace from
    /// <see cref="PdfStructureBuilder.AddNamespace"/> for a type of your own: the name then means what
    /// that namespace says, even where PDF 2.0 has a type of the same name.
    /// </para>
    /// <para>
    /// A child does not inherit it. Set it on each element that needs it.
    /// </para>
    /// </remarks>
    public PdfStructureNamespace Namespace
    {
        get => (Elements[Keys.NS] as PdfReference)?.Value as PdfStructureNamespace;
        set
        {
            if (value != null && value.Owner != Owner)
                throw new ArgumentException("The namespace belongs to another document.", nameof(value));

            TakeBackPlacing();
            if (value == null)
                Elements.Remove(Keys.NS);
            else
                // Added by name, because one read from an element that saving placed is not among the
                // caller's, and a save at PDF 1.7 may have dropped it from the document since.
                Elements[Keys.NS] = Owner.Structure.AddNamespace(value.Name).Reference;
        }
    }

    /// <summary>
    /// Gets or sets the text that stands in for this element for a reader who cannot see it. A
    /// figure without it says nothing at all, which is why tagging an image without alternate text
    /// is worse than leaving it an artifact.
    /// </summary>
    public string AlternateText
    {
        get => Elements.GetString(Keys.Alt);
        set => Elements.SetString(Keys.Alt, value ?? "");
    }

    /// <summary>
    /// Gets or sets the text this element's marks really spell, for when the glyphs and the text
    /// disagree — a ligature, or a word broken across a hyphenation point.
    /// </summary>
    public string ActualText
    {
        get => Elements.GetString(Keys.ActualText);
        set => Elements.SetString(Keys.ActualText, value ?? "");
    }

    /// <summary>
    /// Gets or sets the language of this element, when it differs from the document's.
    /// </summary>
    public string Language
    {
        get => Elements.GetString(Keys.Lang);
        set => Elements.SetString(Keys.Lang, value ?? "");
    }

    /// <summary>
    /// Gets or sets the name this element can be referred to by from elsewhere in the document.
    /// Setting it to null or empty removes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Most elements need none — the tree already says where they are. What needs one is an element
    /// something else has to point at, and PDF/UA-1 requires it of every <c>/Note</c>, so that a
    /// reader can offer to jump from a footnote's reference mark to the note and back.
    /// </para>
    /// <para>
    /// A byte string rather than a text string, and written raw for that reason: this is a key in the
    /// structure tree root's <c>/IDTree</c>, which a reader compares byte by byte. Re-encoding it as
    /// UTF-16 would change the bytes and stop the key matching the element that owns it.
    /// </para>
    /// </remarks>
    public string Id
    {
        get => Elements.GetString(Keys.ID);
        set
        {
            if (string.IsNullOrEmpty(value))
                Elements.Remove(Keys.ID);
            else
                Elements.SetString(Keys.ID, value, PdfStringEncoding.RawEncoding);
        }
    }

    /// <summary>
    /// Sets the numbering scheme of an <c>/L</c> element — how a reader should announce its items,
    /// bulleted or numbered and in what style. ISO 32000-2 Table 349's "List" attribute owner class;
    /// ISO 14289-2 clause 8.2.5.25 requires it, at any value but <see cref="PdfListNumbering.None"/>,
    /// on every list carrying a <c>/Lbl</c>.
    /// </summary>
    public void SetListNumbering(PdfListNumbering listNumbering)
    {
        var attributes = new PdfDictionary(Owner);
        attributes.Elements.SetName("/O", "/List");
        attributes.Elements.SetName("/ListNumbering", listNumbering.ToString());
        Elements[Keys.A] = attributes;
    }

    /// <summary>
    /// Adds a child element and records this element as its parent. The tree is doubly linked
    /// because a reader walks it in both directions — down to read, up to work out context.
    /// </summary>
    internal void Add(PdfStructureElement child)
    {
        Kids().Elements.Add(child.Reference);
        child.Elements[Keys.P] = Reference;
    }

    /// <summary>
    /// The content item that points this element at a run of marks on a page, or in a form
    /// painted on it. The integer is the marked-content identifier that the <c>BDC</c> in the
    /// content stream carries. A <see cref="PdfContentStretch"/> puts the item among the kids.
    /// </summary>
    /// <remarks>
    /// A bare integer in <c>/K</c> is read against the element's own <c>/Pg</c>, so it can only ever
    /// mean a mark on that one page. An element whose marks are on more than one page is not an edge
    /// case once anything tags automatically — a paragraph broken over a page boundary is one, and so
    /// is a table heading repeated at the top of each page the table continues onto. For those the
    /// standard has a marked-content reference, which carries its own <c>/Pg</c>, and this switches
    /// to one the moment a second page turns up. Writing an integer instead would file the mark under
    /// whichever page happened to be named first, and a reader following it would land on the wrong
    /// page or on nothing at all.
    /// </remarks>
    internal PdfItem ContentItem(PdfPage page, int mcid, PdfFormXObject form) =>
        form == null ? MarkedContentKid(this, page, mcid) : MarkedContentInForm(page, form, mcid);

    /// <summary>
    /// The content item that names a mark in the content of a form painted on a page: a
    /// marked-content reference whose <c>/Stm</c> is the form (ISO 32000-1 14.7.4.2, Table 324).
    /// </summary>
    /// <remarks>
    /// Never the bare integer, which means the page's own content, and always with a <c>/Pg</c>
    /// of its own, so that it reads the same whichever page the element's other marks are on.
    /// </remarks>
    private PdfDictionary MarkedContentInForm(PdfPage page, PdfFormXObject form, int mcid)
    {
        var reference = new PdfDictionary(Owner);
        reference.Elements.SetName(Keys.Type, "/MCR");
        reference.Elements[MarkedContentKeys.Pg] = page.Reference;
        reference.Elements[MarkedContentKeys.Stm] = form.Reference;
        reference.Elements.SetInteger(MarkedContentKeys.MCID, mcid);
        return reference;
    }

    /// <summary>
    /// The content item that names a mark on a page, for any structure element - one built in this
    /// session or one read from a file: a bare integer when the element's own <c>/Pg</c> is that page,
    /// else a marked-content reference carrying its own.
    /// </summary>
    /// <remarks>
    /// An element with no <c>/Pg</c> yet is given the page, so that the integer has a page to be read
    /// against. The caller puts the item where it belongs; see <see cref="ContentItem"/> for why
    /// the two forms exist.
    /// </remarks>
    internal static PdfItem MarkedContentKid(PdfDictionary element, PdfPage page, int mcid)
    {
        var pg = element.Elements[Keys.Pg];

        if (pg == null)
        {
            element.Elements[Keys.Pg] = page.Reference;
            return new PdfInteger(mcid);
        }

        // By object number, because a file's elements hold a reference of their own to the page
        // rather than the one the page holds of itself.
        if (ReferenceEquals(pg, page.Reference) || (pg is PdfReference same && same.ObjectID == page.ObjectID))
            return new PdfInteger(mcid);

        // Direct rather than indirect: it is two entries long, it has exactly one referent, and
        // tagging already multiplies the object count enough without a fresh object per mark.
        var reference = new PdfDictionary(element.Owner);
        reference.Elements.SetName(Keys.Type, "/MCR");
        reference.Elements[MarkedContentKeys.Pg] = page.Reference;
        reference.Elements.SetInteger(MarkedContentKeys.MCID, mcid);
        return reference;
    }

    /// <summary>
    /// Points this element at an annotation, which is content as much as anything drawn is — a link
    /// is unreachable to a screen reader that only walks the marks.
    /// </summary>
    internal void AddObjectReference(PdfPage page, PdfDictionary annotation)
    {
        var objr = new PdfDictionary(Owner);
        objr.Elements.SetName(Keys.Type, "/OBJR");
        objr.Elements[ObjectReferenceKeys.Obj] = annotation.Reference;
        objr.Elements[ObjectReferenceKeys.Pg] = page.Reference;
        Owner._irefTable.Add(objr);

        Kids().Elements.Add(objr.Reference);
    }

    /// <summary>
    /// The page an element begins on, built in this session or read from a file: the page of the first
    /// content item of it or of an element inside it. Null when it has none that says.
    /// </summary>
    /// <remarks>
    /// The element's own <c>/Pg</c> does not answer this. It is the page the bare integers among the kids
    /// are read against, so an element has none when all its content is in forms or in elements inside
    /// it, and has a later page when only its first content is.
    /// </remarks>
    internal static PdfReference PageOfFirstContent(PdfDictionary element)
    {
        // A file may hold an element, or an array of kids, that is inside itself.
        var seen = new HashSet<PdfItem>();
        var pending = new Stack<(PdfItem Kid, PdfReference Page)>();
        pending.Push((element, null));

        while (pending.Count > 0)
        {
            var (kid, page) = pending.Pop();
            switch (PdfReference.Dereference(kid))
            {
                case PdfInteger when page != null:
                    return page;

                case PdfArray kids when seen.Add(kids):
                    for (var index = kids.Elements.Count - 1; index >= 0; index--)
                        pending.Push((kids.Elements[index], page));
                    break;

                case PdfDictionary inside when PdfObject.IsStructureElement(inside):
                    if (seen.Add(inside))
                        pending.Push((inside.Elements[Keys.K], inside.Elements[Keys.Pg] as PdfReference));
                    break;

                // A marked-content reference or an object reference, which share the key.
                case PdfDictionary item when (item.Elements[MarkedContentKeys.Pg] as PdfReference ?? page) is { } stated:
                    return stated;
            }
        }

        return null;
    }

    internal PdfArray Kids()
    {
        if (Elements[Keys.K] is PdfArray kids)
            return kids;

        var array = new PdfArray(Owner);
        Elements[Keys.K] = array;
        return array;
    }

    /// <summary>
    /// The entries of a structure element dictionary.
    /// </summary>
    public sealed class Keys : KeysBase
    {
        /// <summary>(Required) Must be StructElem.</summary>
        [KeyInfo(KeyType.Name | KeyType.Required, FixedValue = "StructElem")]
        public const string Type = "/Type";

        /// <summary>(Required) The structure type — what this element is.</summary>
        [KeyInfo(KeyType.Name | KeyType.Required)]
        public const string S = "/S";

        /// <summary>(Required) The parent of this element in the structure tree.</summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Required)]
        public const string P = "/P";

        /// <summary>(Optional) The children: elements, marked-content identifiers, object references.</summary>
        [KeyInfo(KeyType.Various | KeyType.Optional)]
        public const string K = "/K";

        /// <summary>(Optional) The page the marked content of this element is on.</summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Optional)]
        public const string Pg = "/Pg";

        /// <summary>(Optional) Alternate text, for a reader who cannot see the content.</summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string Alt = "/Alt";

        /// <summary>(Optional) What the marks really spell, when the glyphs disagree with the text.</summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string ActualText = "/ActualText";

        /// <summary>(Optional) The language of this element.</summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string Lang = "/Lang";

        /// <summary>
        /// (Optional) Attributes for this element, owned by a class such as List, Table or Layout —
        /// a dictionary, or an array of them when more than one class contributes.
        /// </summary>
        [KeyInfo(KeyType.Various | KeyType.Optional)]
        public const string A = "/A";

        /// <summary>
        /// (Optional; PDF 2.0) The namespace this element's structure type is defined in, one of those
        /// the tree root lists in <c>/Namespaces</c>. An element without one is in the default
        /// namespace, PDF 1.7's, whatever its ancestors name, so each element that needs a namespace
        /// has this entry of its own.
        /// </summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Optional)]
        public const string NS = "/NS";

        /// <summary>
        /// (Optional; required by ISO 14289-1 of every Note) The name this element may be referred to
        /// by, unique within the document and a key of the structure tree root's IDTree. A byte
        /// string, not a text string.
        /// </summary>
        [KeyInfo(KeyType.ByteString | KeyType.Optional)]
        public const string ID = "/ID";

        /// <summary>Gets the KeysMeta for these keys.</summary>
        internal static DictionaryMeta Meta => _meta ??= CreateMeta(typeof(Keys));

        private static DictionaryMeta _meta;
    }

    /// <summary>
    /// The entries of an object reference, which is how an annotation joins the structure tree.
    /// </summary>
    private static class ObjectReferenceKeys
    {
        public const string Obj = "/Obj";
        public const string Pg = "/Pg";
    }

    /// <summary>
    /// The entries of a marked-content reference, which is how a mark on a page other than the
    /// element's own says which page it is on, and a mark in a form which form it is in.
    /// </summary>
    private static class MarkedContentKeys
    {
        public const string Pg = "/Pg";
        public const string Stm = "/Stm";
        public const string MCID = "/MCID";
    }

    internal override DictionaryMeta Meta => Keys.Meta;
}
