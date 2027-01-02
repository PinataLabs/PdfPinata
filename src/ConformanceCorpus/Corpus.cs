using System;
using System.Collections.Generic;
using System.Text;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering;
using PdfPinata.Drawing;
using PdfPinata.EInvoice;
using PdfPinata.Pdf;
using PdfPinata.Pdf.AcroForms;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Structure;

namespace ConformanceCorpus;

/// <summary>
/// The documents a validator is asked about, and what each of them is for.
/// </summary>
/// <remarks>
/// <para>
/// Every document here <b>makes a claim</b> — a PDF/A or a PDF/UA part — and that is the whole
/// entry requirement. veraPDF is run with automatic flavour detection, so each file is held to the
/// profile it names in its own metadata; a file claiming nothing would be held to the fallback
/// flavour instead and fail for saying nothing rather than for being wrong.
/// </para>
/// <para>
/// They are small on purpose. A corpus is read by whoever is looking at a failure, and a hundred-page
/// document says no more about a rule than a paragraph does while making the report far harder to
/// place. Each one covers a feature that has a way of breaking conformance: an embedded subset, an
/// output intent, transparency, an associated file, a structure tree.
/// </para>
/// </remarks>
internal static class Corpus
{
    internal static IEnumerable<(string Name, byte[] Bytes)> Documents()
    {
        yield return ("pdfa-1b", Drawn(PdfAConformance.PdfA1B, transparency: false));
        yield return ("pdfa-2b", Drawn(PdfAConformance.PdfA2B, transparency: true));
        yield return ("pdfa-3b", Drawn(PdfAConformance.PdfA3B, transparency: true));
        yield return ("pdfa-2b-cff", Cff());
        yield return ("pdfa-3b-facturx", Invoice());
        yield return ("pdfa-2b-flattened-form", FlattenedForm());
        yield return ("pdfua-1-flattened-form", FlattenedTaggedForm());
        yield return ("pdfua-1-tagged-group", TaggedGroups());
        yield return ("pdfua-1", Tagged(doc => doc.Options.UAConformance = PdfUAConformance.PdfUA1));
        yield return ("pdfa-1a", Tagged(doc => doc.Options.Conformance = PdfAConformance.PdfA1A));
        yield return ("pdfa-2a", Tagged(doc => doc.Options.Conformance = PdfAConformance.PdfA2A));
        yield return ("pdfa-3a", Tagged(doc => doc.Options.Conformance = PdfAConformance.PdfA3A));
        yield return ("pdfua-2", Navigated());
    }

    /// <summary>
    /// A page drawn straight onto the graphics surface, claiming a PDF/A part.
    /// </summary>
    /// <remarks>
    /// Text in an embedded subset and a filled rectangle: between them they exercise the font
    /// embedding and the output intent, which is most of what a basic-level claim rests on.
    /// Transparency is what separates PDF/A-1b from the two after it — 1b forbids it outright — so
    /// the same page is drawn with and without, and a validator that disagrees with us about which
    /// part allows what says so on exactly one of them.
    /// </remarks>
    private static byte[] Drawn(PdfAConformance conformance, bool transparency)
    {
        var document = new PdfDocument();
        document.Info.Title = "Conformance corpus: " + conformance;
        document.Info.Author = "PdfPinata conformance corpus";

        // The output intent is not set, and that is the point of not setting it: an RGB document
        // claiming PDF/A is given PdfOutputIntents.SrgbProfile and the sRGB condition to name it,
        // so what veraPDF passes here is what a caller gets for writing nothing at all.
        document.Options.Conformance = conformance;

        var page = document.AddPage();

        // A file of the page alone: nothing lists it on the catalog or in the name tree.
        if (conformance == PdfAConformance.PdfA3B)
            document.Attachments.Associate(
                document.Attachments.Embed("page.csv", "a,b\n"u8.ToArray(),
                    PdfPinata.Pdf.PdfAFRelationship.Supplement, mimeType: "text/csv"),
                page);

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var font = new XFont("Arial", 14);
            gfx.DrawString("PdfPinata conformance corpus", font, XBrushes.Black, 50, 70);
            gfx.DrawString(conformance.ToString(), new XFont("Arial", 24), XBrushes.Black, 50, 110);

            gfx.DrawRectangle(XBrushes.LightSteelBlue, 50, 140, 200, 60);

            // A spot colour, filled and stroked: a /Separation space with a Type 2 tint transform.
            // Its alternate is RGB because the output intent is sRGB - a CMYK alternate is device
            // CMYK to a reader without the ink, and is refused here exactly as "k" would be.
            var spot = new XSpotColor("PdfPinata Corpus Orange", XColor.FromArgb(240, 120, 0));
            gfx.DrawRectangle(new XPen(XColor.FromSpot(spot), 3), new XSolidBrush(XColor.FromSpot(spot, 0.4)), 300, 140, 120, 60);

            var band = new XRect(50, 250, 370, 30);
            gfx.DrawRectangle(new XLinearGradientBrush(band, (XGradientStop[])
                [new(XColors.Red, 0), new(XColors.Lime, 0.5), new(XColors.Blue, 1)],
                XLinearGradientMode.Horizontal), band);

            // A conic gradient is a type 4 shading, a mesh in a stream of its own, and opaque here so
            // that every part of PDF/A allows it.
            gfx.DrawEllipse(new XConicGradientBrush(new XPoint(480, 180), -90, XColors.Red, XColors.Blue),
                440, 140, 80, 80);

            if (transparency)
            {
                // Forbidden by PDF/A-1b and allowed by the two after it, which is the one thing
                // these three pages do not have in common.
                var translucent = new XSolidBrush(XColor.FromArgb(128, 0, 0, 160));
                gfx.DrawRectangle(translucent, 150, 170, 200, 60);

                var fading = new XRect(50, 290, 370, 30);
                gfx.DrawRectangle(new XLinearGradientBrush(fading, (XGradientStop[])
                    [new(XColors.Red, 0), new(XColor.FromArgb(0, XColors.Lime), 0.5), new(XColors.Blue, 1)],
                    XLinearGradientMode.Horizontal), fading);

                gfx.BlendMode = XBlendMode.Multiply;
                gfx.DrawRectangle(XBrushes.Gold, 100, 190, 200, 60);
                gfx.BlendMode = XBlendMode.Normal;

                // Neither group names a colour space of its own, so each composes in the page
                // group's.
                using (gfx.BeginTransparencyGroup(new XRect(50, 270, 200, 60), 0.5))
                {
                    gfx.DrawRectangle(XBrushes.Firebrick, 50, 270, 120, 60);
                    gfx.DrawString("grouped", font, XBrushes.Black, 130, 305);
                }

                using (gfx.BeginTransparencyGroup(new XRect(300, 270, 120, 60), 1, isolated: false))
                {
                    gfx.BlendMode = XBlendMode.Multiply;
                    gfx.DrawRectangle(new XLinearGradientBrush(new XRect(300, 270, 120, 60), XColors.White,
                        XColors.SteelBlue, XLinearGradientMode.Horizontal), 300, 270, 120, 60);
                }

                var faded = new XRect(50, 360, 200, 60);
                XSoftMask fade, word;
                using (gfx.BeginSoftMask(faded, XSoftMaskKind.Luminosity, out fade))
                    gfx.DrawRectangle(new XLinearGradientBrush(faded, XColors.White, XColors.Black,
                        XLinearGradientMode.Horizontal), faded);
                using (gfx.BeginSoftMask(new XRect(300, 360, 120, 60), XSoftMaskKind.Alpha, out word))
                    gfx.DrawString("masked", new XFont("Arial", 30), XBrushes.Black, 300, 400);

                using (gfx.ApplySoftMask(fade))
                    gfx.DrawRectangle(XBrushes.Firebrick, faded);

                var beforeTheTurn = gfx.Save();
                gfx.RotateTransform(5);
                using (gfx.ApplySoftMask(word, isolated: false))
                    gfx.DrawRectangle(XBrushes.SteelBlue, 250, 300, 250, 150);
                gfx.Restore(beforeTheTurn);
            }
        }

        return Bytes(document);
    }

    /// <summary>
    /// A page set in a face with PostScript outlines, claiming PDF/A-2b.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CFF outlines take a different path through the writer from every other document here: the
    /// font is subsetted by PinataLabs.Typography rather than by this library, the descendant is a
    /// Type 0 CIDFont rather than a Type 2, and so it must carry <em>no</em> <c>/CIDToGIDMap</c>
    /// where the others must carry one. That branch had nothing exercising it.
    /// </para>
    /// <para>
    /// PDF/A-2b rather than 1b, and not by choice: embedding CFF writes a <c>/FontFile3</c> with
    /// <c>/Subtype /OpenType</c>, which arrives in PDF 1.6, and PDF/A-1 is defined against PDF 1.4 —
    /// so the writer refuses that combination outright. Which settles the question this document was
    /// added to ask. Clause 6.3.5, the one wanting a <c>/CIDSet</c> on a subset CIDFont, is PDF/A-1's
    /// alone, and a CFF font cannot appear in a PDF/A-1 document from this library at all.
    /// </para>
    /// </remarks>
    private static byte[] Cff()
    {
        var document = new PdfDocument();
        document.Info.Title = "Conformance corpus: PostScript outlines";
        document.Info.Author = "PdfPinata conformance corpus";

        document.Options.Conformance = PdfAConformance.PdfA2B;

        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var font = new XFont(CffFontResolver.Family, 14, XFontStyle.Regular,
                new XPdfFontOptions(PdfFontEncoding.Unicode));

            gfx.DrawString("PostScript outlines, subsetted", font, XBrushes.Black, 50, 70);
            gfx.DrawString("static void Main(string[] args)", font, XBrushes.Black, 50, 100);
        }

        return Bytes(document);
    }

    /// <summary>
    /// The hybrid e-invoice shape: a readable page for a person and the same invoice as XML for a
    /// machine, associated with the document rather than merely carried inside it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is what PDF/A-3 exists for, and the part a validator is worth most on — an associated
    /// file has to carry an <c>/AFRelationship</c>, be reachable from the catalog's <c>/AF</c>, and
    /// appear in the embedded-files name tree, and getting two of the three right produces a file
    /// that opens perfectly and conforms to nothing.
    /// </para>
    /// <para>
    /// Built through <see cref="FacturXInvoice"/>, which adds the second thing only a validator can
    /// settle: the XMP extension schema. PDF/A holds every property in the metadata packet to a
    /// schema the file predefines or describes, and the invoice namespace is nobody's predefined
    /// schema — so a packet naming <c>fx:DocumentType</c> without declaring it fails for its
    /// metadata rather than for its invoice. Nothing in the unit tests can settle whether the
    /// declaration is the shape PDF/A asks for; this document is how that gets checked.
    /// </para>
    /// <para>
    /// The XML is a plausible skeleton rather than real Factur-X. Nothing here validates against
    /// EN 16931 and nothing here could, so the profile the metadata names is a claim about the
    /// bytes attached and not a finding about them — the PDF side is what this document is for,
    /// and it is the only side veraPDF reads.
    /// </para>
    /// </remarks>
    private static byte[] Invoice()
    {
        var document = new PdfDocument();
        document.Info.Title = "Conformance corpus: invoice with an associated file";
        document.Info.Author = "PdfPinata conformance corpus";

        // Nothing about conformance is set here at all: attaching the invoice claims PDF/A-3, the
        // only profile that may carry one, and the output intent an RGB document needs comes with
        // the claim.

        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.DrawString("Invoice 2026-0042", new XFont("Arial", 20), XBrushes.Black, 50, 70);
            gfx.DrawString("Total due: 240.00 EUR", new XFont("Arial", 14), XBrushes.Black, 50, 110);
        }

        const string invoice =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<Invoice><ID>2026-0042</ID><Total currency=\"EUR\">240.00</Total></Invoice>\n";

        new FacturXInvoice(Encoding.UTF8.GetBytes(invoice)).AttachTo(document);

        return Bytes(document);
    }

    /// <summary>
    /// A tagged document rendered through PinataLayout, making whichever accessibility or archival
    /// claim <paramref name="claim"/> asks for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The shape that most needs an outside opinion. <c>PdfUaValidator</c> holds a document to the
    /// rules that can be settled by looking at it, and says in its own remarks what it cannot reach —
    /// the largest being that no content sits outside the structure tree, which needs a content-stream
    /// pass it does not make. That is exactly what veraPDF does make.
    /// </para>
    /// <para>
    /// It carries a heading, body text, a list, a table with a heading row, a hyperlink and a
    /// footnote, because each of those is a different corner of the tagger. The footnote is the
    /// reason this document exists: its <c>/Note</c> is built where the mark is drawn and filled in
    /// from the foot of the page, and the nesting that produces — a <c>/Lbl</c> and body paragraphs
    /// inside an inline-level <c>/Note</c> — is a reading of the standard that no test here can
    /// settle.
    /// </para>
    /// <para>
    /// An A-level archival claim is the archival rules of its part plus these same tagging rules, so
    /// one document shape now serves both PDF/UA and the three <c>A</c> levels — passed
    /// <paramref name="claim"/> rather than copied out per claim.
    /// </para>
    /// </remarks>
    private static byte[] Tagged(Action<PdfDocument> claim, Action<Section> more = null)
    {
        var document = new Document();
        var section = document.AddSection();

        section.AddParagraph("Statement of account", "Heading1");
        section.AddParagraph(
            "Amounts are shown in pounds sterling and include value added tax where it applies.");

        var cited = section.AddParagraph("The rate applied to this account changed in April.");
        cited.AddFootnote("Set by the schedule in force on the date of issue.");

        var bulleted = section.AddParagraph("Payable by bank transfer", "List");
        bulleted.Format.ListInfo = new ListInfo { ListType = ListType.BulletList1 };
        var alsoBulleted = section.AddParagraph("Payable by direct debit", "List");
        alsoBulleted.Format.ListInfo = new ListInfo { ListType = ListType.BulletList1 };

        var table = section.AddTable();
        table.AddColumn(Unit.FromCentimeter(6));
        table.AddColumn(Unit.FromCentimeter(4));

        var heading = table.AddRow();
        heading.HeadingFormat = true;
        heading.Cells[0].AddParagraph("Description");
        heading.Cells[1].AddParagraph("Amount");

        var row = table.AddRow();
        row.Cells[0].AddParagraph("Standing charge");
        row.Cells[1].AddParagraph("40.00");

        var linking = section.AddParagraph("Terms are published at ");
        var link = linking.AddHyperlink("https://example.org/terms", HyperlinkType.Web);
        link.AddText("example.org/terms");

        more?.Invoke(section);

        var renderer = new PdfDocumentRenderer(true)
        {
            Document = document,
            TagContent = true,
            Language = "en-GB"
        };

        renderer.RenderDocument();

        renderer.PdfDocument.Info.Title = "Statement of account";
        renderer.PdfDocument.Info.Author = "PdfPinata conformance corpus";
        claim(renderer.PdfDocument);

        return Bytes(renderer.PdfDocument);
    }

    /// <summary>
    /// The same document with places in it to go to, claiming PDF/UA-2.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ISO 14289-2 clause 8.8 wants every destination inside the document to be a structure
    /// destination, and there are four ways to have one: an outline entry, which each heading makes,
    /// a link to a place, a link to a name, and where the document opens. Each is given the kind of
    /// destination PDF 1.7 has and left to the save to turn into the other.
    /// </para>
    /// <para>
    /// veraPDF asks whether the <c>/SD</c> is there and not where it leads, so which element each one
    /// names is for the in-process tests. What this document settles is that the <c>/SD</c> is where
    /// a validator looks for it, and that the rest of a PDF/UA-2 claim holds as well: the
    /// <c>/FENote</c>, the list numbering, the namespace and the identifier.
    /// </para>
    /// </remarks>
    private static byte[] Navigated() => Tagged(document =>
    {
        document.Options.UAConformance = PdfUAConformance.PdfUA2;
        document.NamedDestinations.Add("terms", document.Pages[1]);

        var opening = new PdfArray(document, document.Pages[0].Reference, new PdfName("/Fit"));
        document.Internals.Catalog.Elements["/OpenAction"] = opening;

        // The linked text is drawn by hand below what PinataLayout drew.
        var whole = (PdfReference)document.Structure.Root.Elements.GetArray("/K").Elements[0];
        var paragraph = document.Structure.CreateElement(PdfTag.P, (PdfStructureElement)whole.Value);
        var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
        var page = document.Pages[1];
        using var gfx = XGraphics.FromPdfPage(page);
        using (gfx.BeginMarkedContent(link))
            gfx.DrawString("Back to the top of the terms", new XFont("Arial", 12), XBrushes.Black, 72, 400);
        var annotation = gfx.AddNamedLink(new XRect(72, 388, 170, 16), "terms");
        annotation.Contents = "The top of the terms";
        document.Structure.AddAnnotation(link, page, annotation);
    }, section =>
    {
        var onwards = section.AddParagraph("They are summarised ");
        onwards.AddHyperlink("summary").AddText("overleaf");
        section.AddPageBreak();

        var summary = section.AddParagraph("", "Heading2");
        summary.AddBookmark("summary");
        summary.AddText("Summary of terms");
        section.AddParagraph("Payment is due within thirty days of the date of issue.");
    });

    /// <summary>
    /// A filled form, flattened, claiming PDF/A-2b.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The one document here whose claim is about what a <em>change</em> leaves behind. Flattening
    /// draws each widget's appearance into the page and removes the form, and four things have to
    /// be true of what is left: no <c>/NeedAppearances</c> (PDF/A-2 forbids it true, and it goes with
    /// the form), no <c>/AcroForm</c> and no widget annotation, and every font the drawn appearances
    /// use still embedded - which is easy to lose, because after flattening the only thing that
    /// names those fonts is a form XObject in the page's resources rather than the form's own.
    /// </para>
    /// <para>
    /// A text field, a combo box and a check box, so that the three ways an appearance comes to
    /// exist are all here: drawn by a text field, drawn by a choice field, and drawn by the caller
    /// as one of a button's two states. The fonts are set on the fields because a font named only by
    /// a <c>/DA</c> string and the form's <c>/DR</c> is a standard font a PDF/A document cannot name.
    /// </para>
    /// </remarks>
    private static byte[] FlattenedForm()
    {
        var document = new PdfDocument();
        document.Info.Title = "Conformance corpus: flattened form";
        document.Info.Author = "PdfPinata conformance corpus";
        document.Options.Conformance = PdfAConformance.PdfA2B;

        var page = document.AddPage();
        var form = document.GetOrCreateAcroForm();
        var font = new XFont("Arial", 12);

        var name = new PdfTextField(document) { Name = "name", Font = font, BorderColor = XColors.Black };
        form.Fields.Add(name);
        name.AddWidget(page, new PdfRectangle(new XRect(50, 740, 240, 24)));
        name.Text = "Ada Lovelace";

        var country = new PdfComboBoxField(document)
        {
            Name = "country", Font = font, BorderColor = XColors.Black, Options = ["Australia", "Canada", "Ireland"]
        };
        form.Fields.Add(country);
        country.AddWidget(page, new PdfRectangle(new XRect(50, 700, 240, 24)));
        country.SelectedIndex = 1;

        var subscribe = new PdfCheckBoxField(document) { Name = "subscribe" };
        form.Fields.Add(subscribe);
        var widget = subscribe.AddWidget(page, new PdfRectangle(new XRect(50, 660, 20, 20)));
        var ticked = new XForm(document, new XSize(20, 20));
        using (var gfx = XGraphics.FromForm(ticked))
        {
            gfx.DrawRectangle(new XPen(XColors.Black, 1), 1, 1, 18, 18);
            gfx.DrawLine(new XPen(XColors.Black, 2), 4, 10, 8, 15);
            gfx.DrawLine(new XPen(XColors.Black, 2), 8, 15, 16, 4);
        }
        widget.SetAppearance("/Yes", ticked);
        widget.SetAppearance("/Off", new XForm(document, new XSize(20, 20)));
        subscribe.Checked = true;

        form.Flatten();

        return Bytes(document);
    }

    /// <summary>
    /// A tagged form, filled and flattened, claiming PDF/UA-1.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The one document here that asks what a change to a <em>tagged</em> document leaves behind.
    /// Before flattening, each widget is the content of a <c>/Form</c> element through an
    /// <c>/OBJR</c>; after it, the appearances are page content and the annotations are gone. For
    /// that to conform, every drawn appearance has to sit in a marked-content sequence with an
    /// <c>/MCID</c> that a structure element names, the parent tree has to say the same back, and no
    /// <c>/OBJR</c> may name an annotation that is no longer there. The in-process tests read each
    /// of those out of the saved file; whether a validator agrees that the result is a document
    /// whose content is all tagged is what this is for.
    /// </para>
    /// <para>
    /// A heading and two fields, a text field and a combo box, with the fonts set on the fields for
    /// the reason <see cref="FlattenedForm"/> sets them. Each field has a tool tip, which becomes the
    /// alternate text of the <c>/Span</c> its <c>/Form</c> element turns into.
    /// </para>
    /// </remarks>
    private static byte[] FlattenedTaggedForm()
    {
        var document = new PdfDocument();
        document.Info.Title = "Conformance corpus: flattened tagged form";
        document.Info.Author = "PdfPinata conformance corpus";
        document.Structure.Language = "en-GB";
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        var page = document.AddPage();
        var root = document.Structure.CreateElement(PdfTag.Document);
        var heading = document.Structure.CreateElement(PdfTag.H1, root);
        using (var gfx = XGraphics.FromPdfPage(page))
        using (gfx.BeginMarkedContent(heading))
        {
            // The second word is drawn in a transparency group inside the heading's sequence, so
            // the whole form belongs to the heading and carries no marks of its own
            // (ISO 32000-1 14.7.4.2).
            gfx.DrawString("Registration", new XFont("Arial", 18), XBrushes.Black, 50, 60);
            using (gfx.BeginTransparencyGroup(new XRect(160, 40, 100, 30), 0.6))
                gfx.DrawString("form", new XFont("Arial", 18), XBrushes.Black, 165, 60);
        }

        var form = document.GetOrCreateAcroForm();
        var font = new XFont("Arial", 12);

        var name = new PdfTextField(document)
        {
            Name = "name", Font = font, BorderColor = XColors.Black, ToolTip = "Full name"
        };
        form.Fields.Add(name);
        var nameWidget = name.AddWidget(page, new PdfRectangle(new XRect(50, 740, 240, 24)));
        name.Text = "Ada Lovelace";
        document.Structure.AddAnnotation(document.Structure.CreateElement(new PdfTag("/Form"), root), page, nameWidget);

        var country = new PdfComboBoxField(document)
        {
            Name = "country", Font = font, BorderColor = XColors.Black, ToolTip = "Country",
            Options = ["Australia", "Canada", "Ireland"]
        };
        form.Fields.Add(country);
        var countryWidget = country.AddWidget(page, new PdfRectangle(new XRect(50, 700, 240, 24)));
        country.SelectedIndex = 1;
        document.Structure.AddAnnotation(document.Structure.CreateElement(new PdfTag("/Form"), root), page, countryWidget);

        form.Flatten();

        return Bytes(document);
    }

    /// <summary>
    /// A page drawn by hand whose tagged text is partly inside transparency groups and partly
    /// drawn through a soft mask, claiming PDF/UA-1.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A group is a form XObject, and a form numbers its own marked-content sequences. So the
    /// structure tree names a mark in one by a marked-content reference whose <c>/Stm</c> is the
    /// form, and the form's <c>/StructParents</c> files its marks in the parent tree
    /// (ISO 32000-1 14.7.4.2 and 14.7.4.4). The in-process tests read all of that out of the
    /// saved file; whether a validator finds every glyph tagged, and none tagged twice, through
    /// that route is what this is for.
    /// </para>
    /// <para>
    /// Three shapes of it. A group opened outside every scope holds an artifact, a paragraph and
    /// a group of its own with more of that paragraph. A second paragraph is open around a group
    /// that holds a span, so its sequence ends before the group is painted, goes on inside the
    /// group either side of the span, and goes on again on the page. And the heading's second
    /// word is a group with no marks, which belongs to the heading whole.
    /// </para>
    /// <para>
    /// The last paragraph does the same through a soft mask. What is drawn through an applied
    /// mask is a form painted once, as a group is, so its marks are named the same way. The mask
    /// is recorded while the paragraph is open and holds a gradient that no element names,
    /// because a mask is not content: whether a validator agrees is the other thing this is for.
    /// </para>
    /// </remarks>
    private static byte[] TaggedGroups()
    {
        var document = new PdfDocument();
        document.Info.Title = "Conformance corpus: tagged text in transparency groups and through a soft mask";
        document.Info.Author = "PdfPinata conformance corpus";
        document.Structure.Language = "en-GB";
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        var root = document.Structure.CreateElement(PdfTag.Document);
        var heading = document.Structure.CreateElement(PdfTag.H1, root);
        var notice = document.Structure.CreateElement(PdfTag.P, root);
        var terms = document.Structure.CreateElement(PdfTag.P, root);
        var address = document.Structure.CreateElement(PdfTag.P, root);
        var font = new XFont("Arial", 12);

        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            using (gfx.BeginMarkedContent(heading))
            {
                gfx.DrawString("Notice of", new XFont("Arial", 18), XBrushes.Black, 50, 60);
                using (gfx.BeginTransparencyGroup(new XRect(130, 40, 120, 30), 0.6))
                    gfx.DrawString("renewal", new XFont("Arial", 18), XBrushes.Black, 135, 60);
            }

            using (gfx.BeginTransparencyGroup(new XRect(40, 80, 400, 70), 0.6))
            {
                using (gfx.BeginArtifact())
                    gfx.DrawRectangle(XBrushes.Gainsboro, 40, 80, 400, 70);

                using (gfx.BeginMarkedContent(notice))
                    gfx.DrawString("This policy renews on the first of the month,", font, XBrushes.Black, 50, 100);

                using (gfx.BeginTransparencyGroup(new XRect(40, 110, 400, 30), 0.5))
                using (gfx.BeginMarkedContent(notice))
                    gfx.DrawString("unless it is cancelled before then.", font, XBrushes.Black, 50, 130);
            }

            using (gfx.BeginMarkedContent(terms))
            {
                gfx.DrawString("The premium is", font, XBrushes.Black, 50, 180);
                using (gfx.BeginTransparencyGroup(new XRect(40, 190, 400, 30), 0.6))
                {
                    gfx.DrawString("unchanged, and", font, XBrushes.Black, 50, 210);
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        gfx.DrawString("no action is needed", font, XBrushes.Black, 150, 210);
                    gfx.DrawString("to keep it.", font, XBrushes.Black, 270, 210);
                }

                gfx.DrawString("Write to us to change it.", font, XBrushes.Black, 50, 240);
            }

            using (gfx.BeginMarkedContent(address))
            {
                gfx.DrawString("Our address", font, XBrushes.Black, 50, 290);

                var fading = new XRect(40, 300, 400, 30);
                XSoftMask fade;
                using (gfx.BeginSoftMask(fading, XSoftMaskKind.Luminosity, out fade))
                    gfx.DrawRectangle(new XLinearGradientBrush(fading, XColors.White, XColors.Gray,
                        XLinearGradientMode.Horizontal), fading);

                using (gfx.ApplySoftMask(fade))
                {
                    gfx.DrawString("is on the back,", font, XBrushes.Black, 50, 320);
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        gfx.DrawString("with our opening hours,", font, XBrushes.Black, 140, 320);
                    gfx.DrawString("and has not changed.", font, XBrushes.Black, 280, 320);
                }

                gfx.DrawString("Keep this notice.", font, XBrushes.Black, 50, 350);
            }
        }

        return Bytes(document);
    }

    private static byte[] Bytes(PdfDocument document)
    {
        using var stream = new System.IO.MemoryStream();
        document.Save(stream, false);
        return stream.ToArray();
    }
}
