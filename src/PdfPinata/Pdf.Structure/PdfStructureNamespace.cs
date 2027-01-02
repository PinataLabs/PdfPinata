using System.Collections.Generic;

namespace PdfPinata.Pdf.Structure;

/// <summary>
/// A structure namespace (PDF 2.0, ISO 32000-2 14.7.4): the vocabulary an element's structure type
/// is a word of. Made by <see cref="PdfStructureBuilder.AddNamespace"/> and given to an element as
/// <see cref="PdfStructureElement.Namespace"/>.
/// </summary>
public sealed class PdfStructureNamespace : PdfDictionary
{
    internal PdfStructureNamespace(PdfDocument document, string name)
        : base(document)
    {
        Name = name;
        Elements.SetName(Keys.Type, "/Namespace");
        Elements.SetString(Keys.NS, name);
        document._irefTable.Add(this);
    }

    /// <summary>
    /// Gets the namespace name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Maps a structure type of this namespace onto a standard one a reader understands. The key is
    /// the type's name, with or without its solidus. A value that only PDF 2.0 defines is taken from
    /// the PDF 2.0 namespace, and any other from the default one.
    /// </summary>
    public IDictionary<string, PdfTag> RoleMap { get; } = new Dictionary<string, PdfTag>();

    /// <summary>
    /// The name of the standard type that a type of this namespace is, both with their solidus, or
    /// empty when it is none and <see cref="RoleMap"/> does not explain it.
    /// </summary>
    internal string StandardTypeOf(string type)
    {
        if (Name is PdfStructureBuilder.Pdf17NamespaceName or PdfStructureBuilder.Pdf20NamespaceName)
            return type;

        foreach (var pair in RoleMap)
        {
            if (PdfName.WithSolidus(pair.Key) == type)
                return pair.Value.Name;
        }

        return "";
    }

    /// <summary>
    /// Writes out the role map, if there is one. Left to save time because entries may be added at
    /// any point before then.
    /// </summary>
    internal override void PrepareForSave()
    {
        if (RoleMap.Count == 0)
        {
            Elements.Remove(Keys.RoleMapNS);
            return;
        }

        var map = new PdfDictionary(Owner);
        foreach (var pair in RoleMap)
        {
            PdfItem target = new PdfName(pair.Value.Name);

            // A name on its own is a type of the default namespace; any other namespace is named
            // beside it (ISO 32000-2 Table 356).
            if (pair.Value.IsPdf20Only)
            {
                var pdf20 = Owner.Structure.Pdf20Namespace;
                target = new PdfArray(Owner, target, pdf20.Reference);
            }

            map.Elements[PdfName.WithSolidus(pair.Key)] = target;
        }

        Elements[Keys.RoleMapNS] = map;
    }

    /// <summary>
    /// The entries of a namespace dictionary.
    /// </summary>
    public sealed class Keys : KeysBase
    {
        /// <summary>(Optional) Must be Namespace.</summary>
        [KeyInfo(KeyType.Name | KeyType.Optional, FixedValue = "Namespace")]
        public const string Type = "/Type";

        /// <summary>(Required) The namespace name.</summary>
        [KeyInfo(KeyType.TextString | KeyType.Required)]
        public const string NS = "/NS";

        /// <summary>(Optional) Types of this namespace explained in terms of standard ones.</summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Optional)]
        public const string RoleMapNS = "/RoleMapNS";

        /// <summary>Gets the KeysMeta for these keys.</summary>
        internal static DictionaryMeta Meta => _meta ??= CreateMeta(typeof(Keys));

        private static DictionaryMeta _meta;
    }

    internal override DictionaryMeta Meta => Keys.Meta;
}
