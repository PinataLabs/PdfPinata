using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace PdfPinata.Pdf.Metadata;

/// <summary>
/// The XMP metadata packet of a document: the same facts the document information dictionary holds,
/// said again in RDF/XML, plus the conformance identifier that is the only place a document can say
/// which standard it claims to meet.
/// </summary>
/// <remarks>
/// <para>
/// Every fact here also lives in <see cref="PdfDocumentInformation"/>, and a validator compares the
/// two and complains when they disagree. So the packet is built from the information dictionary at
/// save time rather than kept alongside it and hoped about — see <see cref="FromDocument"/>.
/// </para>
/// <para>
/// The packet is deliberately built to be extended. PDF/UA adds an identifier of its own, ZUGFeRD
/// adds a whole extension schema, and a caller may want a namespace nobody has thought of; all three
/// go in through <see cref="AdditionalDescriptions"/> rather than by editing this class.
/// </para>
/// </remarks>
public sealed class XmpMetadata
{
    /// <summary>
    /// The identifier every XMP packet carries. It is a fixed string rather than anything
    /// meaningful — a marker a byte scanner can find without parsing the PDF around it.
    /// </summary>
    private const string PacketId = "W5M0MpCehiHzreSzNTczkc9d";

    private const string RdfNamespace = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>The document title. Required by every PDF/A profile, and by PDF/UA.</summary>
    public string Title { get; set; }

    /// <summary>The document author, going out as the single entry of a <c>dc:creator</c> sequence.</summary>
    public string Author { get; set; }

    /// <summary>The document subject, going out as <c>dc:description</c>.</summary>
    public string Subject { get; set; }

    /// <summary>The document keywords, going out as <c>pdf:Keywords</c>.</summary>
    public string Keywords { get; set; }

    /// <summary>The application that produced the content, going out as <c>xmp:CreatorTool</c>.</summary>
    public string CreatorTool { get; set; }

    /// <summary>The library that wrote the file, going out as <c>pdf:Producer</c>.</summary>
    public string Producer { get; set; }

    /// <summary>When the document was created.</summary>
    public DateTime? CreationDate { get; set; }

    /// <summary>When the document was last changed.</summary>
    public DateTime? ModificationDate { get; set; }

    /// <summary>
    /// The archival profile the document claims, which becomes the <c>pdfaid:part</c> and
    /// <c>pdfaid:conformance</c> pair. <see cref="PdfAConformance.None"/> writes neither.
    /// </summary>
    public PdfAConformance Conformance { get; set; }

    /// <summary>
    /// The accessibility profile the document claims, which becomes the <c>pdfuaid:part</c> entry.
    /// <see cref="PdfUAConformance.None"/> writes none.
    /// </summary>
    /// <remarks>
    /// XMP is the only place a PDF/UA claim can be made — unlike PDF/A there is no dictionary entry
    /// for it, so a document with a perfect structure tree and no identifier claims nothing at all.
    /// The two claims are independent and a document may carry both: PDF/A-3 says it will still open
    /// in fifty years, PDF/UA-1 says it can be read aloud, and neither implies the other.
    /// </remarks>
    public PdfUAConformance UAConformance { get; set; }

    /// <summary>
    /// Whole <c>rdf:Description</c> elements to place after the ones built here, for schemas this
    /// class knows nothing about. Each entry is written verbatim, so each is the caller's to get
    /// right — including its own namespace declarations.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Each entry has to be well-formed XML 1.0.</b> It may use the <c>rdf</c> and <c>x</c>
    /// prefixes, which the packet declares around it, and has to declare any other prefix itself.
    /// It may not begin with an XML declaration, because the packet writes it inside
    /// <c>rdf:RDF</c>, and may not hold an <c>xpacket</c> processing instruction, which a reader
    /// could take for the packet's own header or trailer.
    /// </para>
    /// <para>
    /// <b>Each entry has to follow RDF/XML as XMP's parser reads it, too.</b> The rules that most
    /// often bite:
    /// </para>
    /// <list type="bullet">
    /// <item>Its top-level elements are <c>rdf:Description</c>s. Every element and attribute is in
    /// a namespace, except an unqualified <c>about</c> or <c>ID</c> on an <c>rdf</c> element.</item>
    /// <item>A node, an <c>rdf:Bag</c>, <c>rdf:Seq</c> or <c>rdf:Alt</c>, and a property with
    /// <c>rdf:parseType="Resource"</c> hold properties and no text but whitespace. A node carries
    /// at most one of <c>rdf:about</c>, <c>rdf:ID</c> and <c>rdf:nodeID</c>, and no other RDF
    /// syntax term such as <c>rdf:parseType</c>, <c>rdf:resource</c> or <c>rdf:li</c>.</item>
    /// <item>A property with no attribute but <c>xml:lang</c> holds text, one node, or nothing. One
    /// with <c>rdf:datatype</c> holds text, and one with <c>rdf:parseType="Resource"</c> holds
    /// properties; neither carries another attribute but <c>xml:lang</c>. A property with any other
    /// attribute, such as <c>rdf:resource</c> or <c>rdf:ID</c>, is empty, and never carries
    /// <c>rdf:resource</c> with <c>rdf:nodeID</c> or <c>rdf:value</c>. No other
    /// <c>rdf:parseType</c> is allowed.</item>
    /// <item><c>rdf:li</c> stands only directly inside <c>rdf:Bag</c>, <c>rdf:Seq</c> or
    /// <c>rdf:Alt</c>, and <c>rdf:value</c> only inside a structure. No other RDF syntax term, such
    /// as <c>rdf:Description</c> or <c>rdf:RDF</c>, names a property or a property's value.</item>
    /// <item>No property is set twice in one structure, in one array, or at the packet's top level,
    /// where the properties this class writes count too: an entry may not set <c>dc:title</c> when
    /// <see cref="Title"/> is set, or <c>pdfaid:part</c> when <see cref="Conformance"/> is.
    /// Every top-level <c>rdf:about</c> that is not empty has the same value.</item>
    /// <item>The entry holds no processing instruction and no CDATA section.</item>
    /// </list>
    /// <para>
    /// veraPDF reads a packet breaking any of these as not XMP at all, and holds a PDF/A document
    /// carrying one to PDF/A-1b rather than to the part it claims. <see cref="Build"/>, and so a
    /// save, throws <see cref="InvalidOperationException"/> naming the entry and the rule when one
    /// breaks any of them, or holds a character XML cannot write. These rules are about whether the
    /// packet parses. They do not make an entry valid XMP for a PDF/A validator, which also checks
    /// that each property is defined in a schema and holds a value of that property's type.
    /// </para>
    /// <para>
    /// <b>A document claiming PDF/A has to declare a namespace before it uses one.</b> ISO 19005
    /// clause 6.6.2.3.1 holds every property in the packet to a schema the file either predefines
    /// or describes, so a property in a namespace of the caller's own needs a
    /// <c>pdfaExtension:schemas</c> description naming it, placed here alongside the description
    /// that uses it. Without one the document opens perfectly in every reader and fails validation
    /// — for its metadata rather than for anything a reader would notice, which is a confusing way
    /// to be wrong. <c>PdfPinata.EInvoice</c> writes exactly that pair for the invoice
    /// namespace, and is worth reading as the worked example.
    /// </para>
    /// </remarks>
    public IList<string> AdditionalDescriptions { get; } = new List<string>();

    private readonly List<XmpExtensionSchema> _extensionSchemas = [];

    /// <summary>
    /// The extension schemas declared so far, in declaration order. Populated by
    /// <see cref="DeclareSchema"/>; there is no other way to add to it, because a schema added any
    /// other way could not have had its prefix checked against the ones already here.
    /// </summary>
    public IReadOnlyList<XmpExtensionSchema> ExtensionSchemas => _extensionSchemas.AsReadOnly();

    /// <summary>
    /// Declares a namespace of the caller's own, so that the properties it describes may be written
    /// into the packet. Declaration and value are the same list by construction — see
    /// <see cref="XmpExtensionSchema"/> — so a property cannot be declared without being written, or
    /// written without being declared.
    /// </summary>
    /// <remarks>
    /// Refused immediately, not at save time, when a schema already declared here uses the same
    /// prefix: two schemas sharing a prefix would leave a property's namespace ambiguous, and nothing
    /// about that depends on the rest of the document.
    /// </remarks>
    public void DeclareSchema(XmpExtensionSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        foreach (var already in _extensionSchemas)
        {
            if (already.Prefix == schema.Prefix)
                throw new InvalidOperationException(
                    "A schema with prefix '" + schema.Prefix + "' is already declared in this packet. "
                    + "Two schemas cannot share a prefix, or a property's namespace would be "
                    + "ambiguous — give the new one a prefix of its own.");
        }

        _extensionSchemas.Add(schema);
    }

    /// <summary>
    /// Takes the facts from the document's information dictionary, so that the two cannot drift
    /// apart. Anything set on the result afterwards wins.
    /// </summary>
    public static XmpMetadata FromDocument(PdfDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return new XmpMetadata
        {
            Title = Text(PdfDocumentInformation.Keys.Title),
            Author = Text(PdfDocumentInformation.Keys.Author),
            Subject = Text(PdfDocumentInformation.Keys.Subject),
            Keywords = Text(PdfDocumentInformation.Keys.Keywords),
            CreatorTool = Text(PdfDocumentInformation.Keys.Creator),
            Producer = Text(PdfDocumentInformation.Keys.Producer),
            CreationDate = Date(PdfDocumentInformation.Keys.CreationDate),
            ModificationDate = Date(PdfDocumentInformation.Keys.ModDate)
        };

        // A file can hold anything under these keys, and an entry of the wrong type has nothing to
        // say in the packet. It is no reason to refuse the save.
        string Text(string key) =>
            document.Info.Elements.TryGetString(key, out var value) ? NullIfEmpty(value) : null;

        DateTime? Date(string key)
        {
            try
            {
                return NullIfDefault(document.Info.Elements.GetDateTime(key, default));
            }
            catch (InvalidCastException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Builds the packet, ready to become the value of a metadata stream.
    /// </summary>
    /// <remarks>
    /// UTF-8 without a byte order mark on the stream itself: the mark belongs inside the
    /// <c>begin</c> attribute of the processing instruction, where the specification puts it, and a
    /// second one in front of that is a parse error in some readers.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// An entry of <see cref="AdditionalDescriptions"/> is not well-formed XML, or breaks one of the
    /// rules that property lists for reading the packet as XMP; or a schema in
    /// <see cref="ExtensionSchemas"/> sets a property the packet already sets, or one those rules
    /// do not allow at the top level, such as <c>rdf:li</c>.
    /// </exception>
    public byte[] Build()
    {
        var descriptions = new StringBuilder();
        AppendDublinCore(descriptions);
        AppendPdf(descriptions);
        AppendBasic(descriptions);
        AppendConformance(descriptions);
        AppendAccessibility(descriptions);
        AppendSchemaDeclarations(descriptions);

        var check = new PacketCheck();
        var ownFault = check.WhyNot(descriptions.ToString(), out _);
        Debug.Assert(ownFault == null, ownFault);

        foreach (var schema in _extensionSchemas)
        {
            var values = SchemaValues(schema);
            var reason = check.WhyNot(values, out _);
            if (reason != null)
                throw new InvalidOperationException("The schema '" + schema.SchemaName + "' declared with "
                    + "prefix '" + schema.Prefix + "' cannot be written into the XMP packet: " + reason);
            descriptions.Append(values);
        }

        for (var index = 0; index < AdditionalDescriptions.Count; index++)
        {
            var reason = check.WhyNot(AdditionalDescriptions[index] ?? "", out var malformed);
            if (reason != null)
                throw new InvalidOperationException("AdditionalDescriptions[" + index + "] cannot be "
                    + "written into the XMP packet: " + reason, malformed);
        }

        var xmp = new StringBuilder();

        // U+FEFF inside the attribute is how a scanner works out the encoding of what follows.
        xmp.Append("<?xpacket begin=\"﻿\" id=\"").Append(PacketId).Append("\"?>\n");
        xmp.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n");
        xmp.Append(" <rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n");
        xmp.Append(descriptions);

        foreach (var description in AdditionalDescriptions)
            xmp.Append("  ").Append(description).Append('\n');

        xmp.Append(" </rdf:RDF>\n");
        xmp.Append("</x:xmpmeta>\n");

        // The run of spaces is padding a writer may overwrite in place to change the metadata
        // without moving anything after it. Nothing here does that yet, and leaving the room costs
        // a few hundred bytes against the day something does.
        for (var line = 0; line < 4; line++)
            xmp.Append(' ', 99).Append('\n');

        // "w" says the packet may be written over in place; "r" would say it may not.
        xmp.Append("<?xpacket end=\"w\"?>\n");

        return new UTF8Encoding(false).GetBytes(xmp.ToString());
    }

    private sealed class PacketCheck
    {
        private readonly XmlReaderSettings _settings = new() { ConformanceLevel = ConformanceLevel.Fragment };
        private readonly XmlParserContext _context;
        private readonly RdfGrammar _grammar = new();

        public PacketCheck()
        {
            var inScope = new XmlNamespaceManager(new NameTable());
            inScope.AddNamespace("x", "adobe:ns:meta/");
            inScope.AddNamespace("rdf", RdfNamespace);
            _context = new XmlParserContext(null, inScope, null, XmlSpace.None);
        }

        public string WhyNot(string xml, out XmlException malformed)
        {
            malformed = null;
            try
            {
                using var reader = XmlReader.Create(new StringReader(xml), _settings, _context);
                while (reader.Read())
                {
                    var reason = _grammar.WhyNot(reader);
                    if (reason != null)
                        return reason;
                }

                return null;
            }
            catch (XmlException e)
            {
                malformed = e;
                return "it is not well-formed XML, and would leave the whole packet unreadable: " + e.Message;
            }
        }
    }

    private sealed class RdfGrammar
    {
        private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
        private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
        private const string DcNamespace = "http://purl.org/dc/elements/1.1/";
        private const string DeprecatedDcNamespace = "http://purl.org/dc/1.1/";

        private static readonly HashSet<string> CoreAndOldSyntaxTerms =
        [
            "RDF", "ID", "about", "parseType", "resource", "nodeID", "datatype",
            "aboutEach", "aboutEachPrefix", "bagID"
        ];

        private enum Compound { TopLevel, Structure, Array }

        private sealed class Properties(Compound compound, bool hasLanguage)
        {
            public Compound Compound { get; } = compound;
            public bool HasLanguage { get; } = hasLanguage;
            public HashSet<(string Namespace, string LocalName)> Names { get; } = [];
        }

        private enum Holds { Properties, TextOrNode, Text, Nothing }

        private sealed class Open
        {
            public string Name { get; set; }
            public Holds Holds { get; set; }
            public Properties Properties { get; set; }
            public bool HasLanguage { get; set; }
            public string EmptyBecause { get; set; }
            public bool HasText { get; set; }
            public bool HasNode { get; set; }
        }

        private readonly Stack<Open> _open = new();
        private readonly Properties _topLevel = new(Compound.TopLevel, false);
        private string _about;

        public string WhyNot(XmlReader reader)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.XmlDeclaration:
                    return "it begins with an XML declaration, which the packet would put inside "
                        + "rdf:RDF, where a parser cannot read it";

                case XmlNodeType.ProcessingInstruction when reader.Name == "xpacket":
                    return "it holds an xpacket processing instruction, and a reader looking for the "
                        + "packet's own header or trailer could stop at it";

                case XmlNodeType.ProcessingInstruction:
                    return "it holds the processing instruction <?" + reader.Name + "?>, and XMP "
                        + "allows none inside rdf:RDF";

                case XmlNodeType.CDATA:
                    return "it holds a CDATA section, which XMP does not allow; escape the text instead";

                case XmlNodeType.Text:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    return WhyNotText(reader.Value);

                case XmlNodeType.Element:
                    return WhyNotElement(reader);

                case XmlNodeType.EndElement:
                    _open.Pop();
                    return null;

                default:
                    return null;
            }
        }

        private string WhyNotText(string text)
        {
            var open = _open.Count == 0 ? null : _open.Peek();
            if (open is { Holds: Holds.Nothing })
                return MustBeEmpty(open);

            if (open is { Holds: Holds.Text } || IsXmpWhitespace(text))
                return null;

            if (open is { Holds: Holds.TextOrNode })
            {
                if (open.HasNode)
                    return BothTextAndNode(open);

                open.HasText = true;
                return null;
            }

            if (text.Contains('\uFEFF'))
                return "it holds a byte order mark, which belongs to the packet header alone";

            return open == null
                ? "it holds text outside any element, and every child of rdf:RDF must be an "
                    + "rdf:Description"
                : "it holds text inside " + open.Name + ", where XMP allows only elements";
        }

        private string WhyNotElement(XmlReader reader)
        {
            var name = "<" + reader.Name + ">";
            if (reader.NamespaceURI.Length == 0)
                return "the element " + name + " is in no namespace, and XMP names every element in one";

            var isEmpty = reader.IsEmptyElement;
            var parent = _open.Count == 0 ? null : _open.Peek();
            var (reason, opened) = parent switch
            {
                null => TopLevelNode(reader, name),
                { Holds: Holds.Properties } => Property(reader, name, parent.Properties),
                { Holds: Holds.TextOrNode } => ValueNode(reader, name, parent),
                { Holds: Holds.Text } => (parent.Name + " carries rdf:datatype, so its value is "
                    + "text and cannot be the element " + name, null),
                _ => (MustBeEmpty(parent), null)
            };

            if (reason == null && !isEmpty)
                _open.Push(opened);
            return reason;
        }

        private (string Reason, Open Opened) TopLevelNode(XmlReader reader, string name)
        {
            if (reader.LocalName != "Description" || reader.NamespaceURI != RdfNamespace)
                return ("the element " + name + " in the namespace " + reader.NamespaceURI
                    + " stands where XMP allows only an rdf:Description, in the namespace "
                    + RdfNamespace, null);

            return Node(reader, name, _topLevel);
        }

        private (string Reason, Open Opened) ValueNode(XmlReader reader, string name, Open property)
        {
            if (property.HasText)
                return (BothTextAndNode(property), null);
            if (property.HasNode)
                return (property.Name + " holds more than one element, and the value of an XMP "
                    + "property is a single node", null);
            property.HasNode = true;

            var isRdf = reader.NamespaceURI == RdfNamespace;
            if (isRdf && reader.LocalName == "li")
                return (property.Name + " holds " + name + " as its value, but rdf:li stands only "
                    + "directly inside rdf:Bag, rdf:Seq or rdf:Alt", null);
            if (isRdf && CoreAndOldSyntaxTerms.Contains(reader.LocalName))
                return (property.Name + " holds " + name + " as its value, and rdf:"
                    + reader.LocalName + " is an RDF syntax term, which cannot name a node", null);

            var isArray = isRdf && reader.LocalName is "Bag" or "Seq" or "Alt";
            return Node(reader, name,
                new Properties(isArray ? Compound.Array : Compound.Structure, property.HasLanguage));
        }

        private (string Reason, Open Opened) Node(XmlReader reader, string name, Properties properties)
        {
            var onRdf = reader.NamespaceURI == RdfNamespace;
            var identities = 0;
            while (reader.MoveToNextAttribute())
            {
                if (reader.NamespaceURI == XmlnsNamespace)
                    continue;

                var term = RdfTerm(reader, onRdf);
                string reason;
                if (term == null)
                    reason = reader.NamespaceURI.Length == 0
                        ? NoNamespace(reader, name)
                        : Add(properties, reader.NamespaceURI, reader.LocalName, reader.Name);
                else if (term is not ("about" or "ID" or "nodeID"))
                    reason = "the attribute rdf:" + term + " is not allowed on the node element " + name;
                else if (++identities > 1)
                    reason = name + " carries more than one of rdf:about, rdf:ID and rdf:nodeID, "
                        + "which name a node in ways that exclude one another";
                else
                    reason = term == "about" && properties == _topLevel ? WhyNotAbout(reader.Value) : null;

                if (reason != null)
                    return (reason, null);
            }

            return (null, new Open { Name = name, Holds = Holds.Properties, Properties = properties });
        }

        private (string Reason, Open Opened) Property(XmlReader reader, string name, Properties properties)
        {
            var isRdf = reader.NamespaceURI == RdfNamespace;
            if (isRdf && (CoreAndOldSyntaxTerms.Contains(reader.LocalName) || reader.LocalName == "Description"))
                return ("the element " + name + " is an RDF syntax term, which cannot name a property", null);

            var isValue = isRdf && reader.LocalName == "value";
            var added = Add(properties, reader.NamespaceURI, reader.LocalName, name);
            if (added != null)
                return (added, null);

            var hasLanguage = false;
            var attributes = new List<(string Term, string Name)>();
            string parseType = null;
            bool hasDatatype = false, hasResource = false, hasNodeId = false, hasValue = false;
            while (reader.MoveToNextAttribute())
            {
                if (reader.NamespaceURI == XmlnsNamespace)
                    continue;
                if (reader.NamespaceURI == XmlNamespace && reader.LocalName == "lang")
                {
                    hasLanguage = true;
                    continue;
                }

                var term = RdfTerm(reader, isRdf);
                if (term == null && reader.NamespaceURI.Length == 0)
                    return (NoNamespace(reader, name), null);

                attributes.Add((term, AttributeName(reader, term)));
                parseType = term == "parseType" ? reader.Value : parseType;
                hasDatatype |= term == "datatype";
                hasResource |= term == "resource";
                hasNodeId |= term == "nodeID";
                hasValue |= reader.NamespaceURI == RdfNamespace && reader.LocalName == "value";
            }

            if (isValue && hasLanguage && properties.HasLanguage)
                return (name + " carries xml:lang, and so does the property it gives the value of", null);

            if (parseType != null)
            {
                if (parseType != "Resource")
                    return (name + " has rdf:parseType=\"" + parseType + "\", and XMP allows only "
                        + "\"Resource\"", null);
                if (attributes.Count > 1)
                    return (name + " has rdf:parseType=\"Resource\", which allows only xml:lang beside it", null);

                return (null, new Open
                {
                    Name = name, Holds = Holds.Properties,
                    Properties = new Properties(Compound.Structure, hasLanguage)
                });
            }

            if (hasDatatype)
                return attributes.Count > 1
                    ? (name + " carries rdf:datatype, which allows only xml:lang beside it", null)
                    : (null, new Open { Name = name, Holds = Holds.Text });

            if (attributes.Count == 0)
                return (null, new Open { Name = name, Holds = Holds.TextOrNode, HasLanguage = hasLanguage });

            foreach (var (term, attributeName) in attributes)
            {
                if (term is not (null or "ID" or "nodeID" or "resource"))
                    return ("the attribute " + attributeName + " is not allowed on the property " + name, null);
            }

            if (hasResource && (hasNodeId || hasValue))
                return (name + " carries both rdf:resource and " + (hasNodeId ? "rdf:nodeID" : "rdf:value")
                    + ", which give its value in ways that exclude one another", null);

            return (null, new Open { Name = name, Holds = Holds.Nothing, EmptyBecause = attributes[0].Name });
        }

        private static string Add(Properties properties, string ns, string localName, string name)
        {
            if (ns == RdfNamespace && localName == "li")
                return properties.Compound == Compound.Array
                    ? null
                    : name + " is not directly inside rdf:Bag, rdf:Seq or rdf:Alt, the only place "
                        + "rdf:li may stand";

            if (ns == RdfNamespace && localName == "value" && properties.Compound != Compound.Structure)
                return name + " is outside a structure, and rdf:value gives the value of a structure "
                    + "that carries qualifiers";

            if (properties.Names.Add((ns == DeprecatedDcNamespace ? DcNamespace : ns, localName)))
                return null;

            return "the property " + name + " of " + ns + " is set more than once "
                + properties.Compound switch
                {
                    Compound.TopLevel => "at the top level of the packet, where the descriptions "
                        + "the packet writes for itself count too",
                    Compound.Structure => "in one structure",
                    _ => "in one array"
                };
        }

        private string WhyNotAbout(string about)
        {
            if (about.Length == 0)
                return null;

            _about ??= about;
            return about == _about
                ? null
                : "rdf:about=\"" + about + "\" differs from the rdf:about=\"" + _about + "\" of an "
                    + "earlier description, and every description in the packet is of one resource";
        }

        // veraPDF reads an unqualified about or ID on an rdf element as rdf:about or rdf:ID.
        private static string RdfTerm(XmlReader attribute, bool onRdfElement)
        {
            var ns = attribute.NamespaceURI;
            var local = attribute.LocalName;
            var isRdf = ns == RdfNamespace || (ns.Length == 0 && onRdfElement && local is "about" or "ID");
            return isRdf && (CoreAndOldSyntaxTerms.Contains(local) || local is "li" or "Description") ? local : null;
        }

        private static string AttributeName(XmlReader attribute, string term) =>
            term != null ? "rdf:" + term
            : attribute.NamespaceURI == XmlNamespace ? attribute.Name
            : attribute.Name + " in the namespace " + attribute.NamespaceURI;

        private static string NoNamespace(XmlReader attribute, string name) =>
            "the attribute " + attribute.Name + " on " + name + " is in no namespace, and XMP names "
            + "every property in one";

        private static string MustBeEmpty(Open property) =>
            property.Name + " carries " + property.EmptyBecause + ", and a property with any attribute "
            + "but xml:lang, rdf:datatype or rdf:parseType must be empty";

        private static string BothTextAndNode(Open property) =>
            property.Name + " holds both text and an element, and an XMP property holds one or the other";

        // XMP's parser skips text that Java calls whitespace, which takes in every Unicode space
        // but the three no-break ones, and refuses any other text where it expects an element.
        private static bool IsXmpWhitespace(string text)
        {
            foreach (var c in text)
            {
                var space = c is '\t' or '\n' or '\r'
                    || (c is not ('\u00A0' or '\u2007' or '\u202F')
                        && char.GetUnicodeCategory(c) is UnicodeCategory.SpaceSeparator
                            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
                if (!space)
                    return false;
            }

            return true;
        }
    }

    private void AppendDublinCore(StringBuilder xmp)
    {
        if (Title == null && Author == null && Subject == null)
            return;

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">\n");
        AppendLanguageAlternative(xmp, "dc:title", Title);
        AppendSequence(xmp, "dc:creator", Author);
        AppendLanguageAlternative(xmp, "dc:description", Subject);
        xmp.Append("  </rdf:Description>\n");
    }

    private void AppendPdf(StringBuilder xmp)
    {
        if (Keywords == null && Producer == null)
            return;

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\">\n");
        AppendSimple(xmp, "pdf:Keywords", Keywords);
        AppendSimple(xmp, "pdf:Producer", Producer);
        xmp.Append("  </rdf:Description>\n");
    }

    private void AppendBasic(StringBuilder xmp)
    {
        if (CreatorTool == null && CreationDate == null && ModificationDate == null)
            return;

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">\n");
        AppendSimple(xmp, "xmp:CreatorTool", CreatorTool);
        AppendSimple(xmp, "xmp:CreateDate", Iso8601(CreationDate));
        AppendSimple(xmp, "xmp:ModifyDate", Iso8601(ModificationDate));
        xmp.Append("  </rdf:Description>\n");
    }

    private void AppendConformance(StringBuilder xmp)
    {
        if (Conformance == PdfAConformance.None)
            return;

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\">\n");
        AppendSimple(xmp, "pdfaid:part", PartOf(Conformance));
        AppendSimple(xmp, "pdfaid:conformance", LevelOf(Conformance));
        xmp.Append("  </rdf:Description>\n");
    }

    private void AppendAccessibility(StringBuilder xmp)
    {
        if (UAConformance == PdfUAConformance.None)
            return;

        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:pdfuaid=\"http://www.aiim.org/pdfua/ns/id/\">\n");

        // No conformance letter to go with it. PDF/UA has parts and no levels, where PDF/A has
        // both — writing a pdfuaid:conformance to match the pdfaid one above is a common mistake and
        // a validator objects to it.
        AppendSimple(xmp, "pdfuaid:part", UAConformance == PdfUAConformance.PdfUA2 ? "2" : "1");

        // ISO 14289-2 clause 5 requires the revision year alongside the part, because part 2 of
        // the standard has already had one revision — 2024 is the only value that exists so far,
        // and part 1 carries no such property at all.
        if (UAConformance == PdfUAConformance.PdfUA2)
            AppendSimple(xmp, "pdfuaid:rev", "2024");

        xmp.Append("  </rdf:Description>\n");
    }

    private void AppendSchemaDeclarations(StringBuilder xmp)
    {
        if (_extensionSchemas.Count == 0)
            return;

        xmp.Append("  <rdf:Description rdf:about=\"\"")
           .Append(" xmlns:pdfaExtension=\"http://www.aiim.org/pdfa/ns/extension/\"")
           .Append(" xmlns:pdfaSchema=\"http://www.aiim.org/pdfa/ns/schema#\"")
           .Append(" xmlns:pdfaProperty=\"http://www.aiim.org/pdfa/ns/property#\">\n");
        xmp.Append("   <pdfaExtension:schemas>\n");
        xmp.Append("    <rdf:Bag>\n");

        foreach (var schema in _extensionSchemas)
            AppendSchemaDeclaration(xmp, schema);

        xmp.Append("    </rdf:Bag>\n");
        xmp.Append("   </pdfaExtension:schemas>\n");
        xmp.Append("  </rdf:Description>\n");
    }

    private static void AppendSchemaDeclaration(StringBuilder xmp, XmpExtensionSchema schema)
    {
        xmp.Append("     <rdf:li rdf:parseType=\"Resource\">\n");
        xmp.Append("      <pdfaSchema:schema>").Append(Escape(schema.SchemaName))
           .Append("</pdfaSchema:schema>\n");
        xmp.Append("      <pdfaSchema:namespaceURI>").Append(Escape(schema.NamespaceUri))
           .Append("</pdfaSchema:namespaceURI>\n");
        xmp.Append("      <pdfaSchema:prefix>").Append(schema.Prefix).Append("</pdfaSchema:prefix>\n");
        xmp.Append("      <pdfaSchema:property>\n");
        xmp.Append("       <rdf:Seq>\n");

        foreach (var property in schema.Properties)
        {
            xmp.Append("        <rdf:li rdf:parseType=\"Resource\">\n");
            xmp.Append("         <pdfaProperty:name>").Append(property.Name)
               .Append("</pdfaProperty:name>\n");
            xmp.Append("         <pdfaProperty:valueType>Text</pdfaProperty:valueType>\n");
            xmp.Append("         <pdfaProperty:category>").Append(CategoryOf(property.Category))
               .Append("</pdfaProperty:category>\n");
            xmp.Append("         <pdfaProperty:description>").Append(Escape(property.Description))
               .Append("</pdfaProperty:description>\n");
            xmp.Append("        </rdf:li>\n");
        }

        xmp.Append("       </rdf:Seq>\n");
        xmp.Append("      </pdfaSchema:property>\n");
        xmp.Append("     </rdf:li>\n");
    }

    private static string SchemaValues(XmpExtensionSchema schema)
    {
        var xmp = new StringBuilder();
        xmp.Append("  <rdf:Description rdf:about=\"\" xmlns:").Append(schema.Prefix).Append("=\"")
           .Append(EscapeAttribute(schema.NamespaceUri)).Append("\">\n");

        foreach (var property in schema.Properties)
        {
            xmp.Append("   <").Append(schema.Prefix).Append(':').Append(property.Name).Append('>')
               .Append(Escape(property.Value))
               .Append("</").Append(schema.Prefix).Append(':').Append(property.Name).Append(">\n");
        }

        xmp.Append("  </rdf:Description>\n");
        return xmp.ToString();
    }

    /// <summary>
    /// The category string PDF/A expects — the enum exists so a caller cannot misspell either of the
    /// two, and this is where the string it misspells nothing of comes from.
    /// </summary>
    private static string CategoryOf(XmpPropertyCategory category) => category switch
    {
        XmpPropertyCategory.Internal => "internal",
        XmpPropertyCategory.External => "external",
        _ => throw new ArgumentOutOfRangeException(nameof(category), category,
            "There is no PDF/A category string for this value.")
    };

    /// <summary>
    /// The part number of ISO 19005 a profile belongs to, which is what <c>pdfaid:part</c> holds.
    /// </summary>
    internal static string PartOf(PdfAConformance conformance) => conformance switch
    {
        PdfAConformance.PdfA1B or PdfAConformance.PdfA1A => "1",
        PdfAConformance.PdfA2B or PdfAConformance.PdfA2A => "2",
        PdfAConformance.PdfA3B or PdfAConformance.PdfA3A => "3",
        _ => null
    };

    /// <summary>
    /// The conformance letter a profile writes as <c>pdfaid:conformance</c> — <c>A</c> for a level
    /// that additionally requires a tagged structure tree, <c>B</c> for the basic level, and
    /// <c>null</c> for no claim at all, which is what stops <see cref="AppendConformance"/> writing
    /// the element.
    /// </summary>
    internal static string LevelOf(PdfAConformance conformance) => conformance switch
    {
        PdfAConformance.None => null,
        PdfAConformance.PdfA1A or PdfAConformance.PdfA2A or PdfAConformance.PdfA3A => "A",
        _ => "B"
    };

    private static void AppendSimple(StringBuilder xmp, string element, string value)
    {
        if (value == null)
            return;

        xmp.Append("   <").Append(element).Append('>')
           .Append(Escape(value))
           .Append("</").Append(element).Append(">\n");
    }

    /// <summary>
    /// A title or a description is a set of alternatives in different languages, even when there is
    /// only one of them, and the default one is marked <c>x-default</c> rather than by position.
    /// </summary>
    private static void AppendLanguageAlternative(StringBuilder xmp, string element, string value)
    {
        if (value == null)
            return;

        xmp.Append("   <").Append(element).Append("><rdf:Alt><rdf:li xml:lang=\"x-default\">")
           .Append(Escape(value))
           .Append("</rdf:li></rdf:Alt></").Append(element).Append(">\n");
    }

    /// <summary>
    /// An author is an ordered sequence, because a document may have several and the order is part
    /// of what it says.
    /// </summary>
    private static void AppendSequence(StringBuilder xmp, string element, string value)
    {
        if (value == null)
            return;

        xmp.Append("   <").Append(element).Append("><rdf:Seq><rdf:li>")
           .Append(Escape(value))
           .Append("</rdf:li></rdf:Seq></").Append(element).Append(">\n");
    }

    /// <summary>
    /// The date form XMP wants, which is ISO 8601 with the offset spelled out. A local time written
    /// without one is read as UTC by some tools and as local by others, so a date of unspecified kind
    /// is written with the local offset, as <c>/Info</c> writes it; see <see cref="PdfDateFormat"/>.
    /// </summary>
    private static string Iso8601(DateTime? value) =>
        value is { } date ? PdfDateFormat.Xmp(date) : null;

    /// <summary>
    /// A carriage return is written as a character reference, because a parser reads a raw one, or
    /// one followed by a line feed, as a line feed alone, and PDF/A-1 holds each <c>/Info</c> entry
    /// to the exact text of its property.
    /// </summary>
    private static string Escape(string value) => WithoutWhatXmlCannotWrite(value)
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\r", "&#13;");

    /// <summary>
    /// The value with every character XML 1.0 has no way to write left out: the controls other than
    /// tab, line feed and carriage return, U+FFFE and U+FFFF, and a surrogate with no partner. Not
    /// even a character reference can carry one, and a PDF string may hold any of them.
    /// </summary>
    internal static string WithoutWhatXmlCannotWrite(string value)
    {
        StringBuilder kept = null;
        for (var idx = 0; idx < value.Length; idx++)
        {
            var ch = value[idx];
            if (char.IsHighSurrogate(ch) && idx + 1 < value.Length && char.IsLowSurrogate(value[idx + 1]))
            {
                kept?.Append(ch).Append(value[idx + 1]);
                idx++;
                continue;
            }

            var writable = ch switch
            {
                < ' ' => ch is '\t' or '\n' or '\r',
                '\uFFFE' or '\uFFFF' => false,
                _ => !char.IsSurrogate(ch)
            };

            if (!writable)
                kept ??= new StringBuilder(value, 0, idx, value.Length);
            else
                kept?.Append(ch);
        }

        return kept?.ToString() ?? value;
    }

    /// <summary>
    /// For the one attribute value written from a caller's text, an extension schema's namespace
    /// URI: there a quotation mark ends the attribute early and everything after it becomes markup,
    /// and a parser reads a raw tab or line feed as a space.
    /// </summary>
    private static string EscapeAttribute(string value) => Escape(value)
        .Replace("\"", "&quot;")
        .Replace("\t", "&#9;")
        .Replace("\n", "&#10;");

    private static string NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

    private static DateTime? NullIfDefault(DateTime value) => value == default ? null : value;
}
