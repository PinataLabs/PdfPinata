using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.Structure;
using PdfPinata.Drawing;
using PinataLayout.DocumentObjectModel.Shapes;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Pdfs;

/// <summary>
///   PDF 2.0 lets a file be associated with a part of a document and not only with the whole of it,
///   through an <c>/AF</c> entry on that part.
/// </summary>
public class AssociatedFileTests
{
    private static readonly string[] PartKinds = ["page", "form", "image", "annotation", "element"];

    // ── Each kind of part ───────────────────────────────────────────────────────────────────────

    [Test]
    [MethodDataSource(nameof(Parts))]
    public void AFileAssociatedWithAPartIsReadBackFromIt(string kind)
    {
        var bytes = Save(document => Associate(document,
            Embed(document, PdfAFRelationship.Supplement), Draw(document, kind)).Should().BeTrue());

        var reread = Saved.Open(bytes);

        var file = reread.Attachments.AssociatedWith(Find(reread, kind)).Single();
        file.FileName.Should().Be("rows.csv");
        file.Relationship.Should().Be(PdfAFRelationship.Supplement);
        file.EmbeddedFile.MimeType.Should().Be("/text/csv");
        file.EmbeddedFile.Stream.UnfilteredValue.Should().Equal(1, 2, 3);
        reread.Attachments.Count.Should().Be(0, "the file belongs to the part and not to the document");
        Latin1(bytes).Should().StartWith("%PDF-1.4");
    }

    public static string[] Parts() => PartKinds;

    [Test]
    public void AFileAssociatedWithTwoPartsIsWrittenOnce()
    {
        var bytes = Save(document =>
        {
            var file = Embed(document, PdfAFRelationship.Data);
            Associate(document, file, Draw(document, "page"));
            Associate(document, file, Draw(document, "annotation"));
            document.Attachments.Associate(file, document.Pages[0]).Should().BeFalse("it is listed already");
        });

        var reread = Saved.Open(bytes);

        var onPage = reread.Attachments.AssociatedWith(reread.Pages[0]).Single();
        var onAnnotation = reread.Attachments.AssociatedWith(reread.Pages[0].Annotations[0]).Single();
        onAnnotation.Should().BeSameAs(onPage);
        Regex.Count(Latin1(bytes), "/Type /Filespec").Should().Be(1);
    }

    [Test]
    public void AnImageAssociatedBeforeItIsDrawnIsTheImageThatIsDrawn()
    {
        var bytes = Save(document =>
        {
            using var image = RedSquare();
            document.Attachments.Associate(Embed(document, PdfAFRelationship.Source), image);
            using var gfx = XGraphics.FromPdfPage(document.Pages[0]);
            gfx.DrawImage(image, 10, 10);
        });

        var reread = Saved.Open(bytes);

        reread.Attachments.AssociatedWith(Find(reread, "image")).Should().ContainSingle();
    }

    [Test]
    public void AnImportedPageDrawnAsAFormTakesAFile()
    {
        var source = Save(document => Draw(document, "form"));
        var bytes = Save(document =>
        {
            using var imported = XPdfForm.FromStream(new MemoryStream(source));
            document.Attachments.Associate(Embed(document, PdfAFRelationship.Source), imported);
            using var gfx = XGraphics.FromPdfPage(document.Pages[0]);
            gfx.DrawImage(imported, 0, 0);
        });

        var reread = Saved.Open(bytes);

        reread.Attachments.AssociatedWith(Find(reread, "form")).Should().ContainSingle();
    }

    [Test]
    public void APartWithNothingAssociatedHasNoFilesAndGainsNoEntry()
    {
        var document = new PdfDocument();
        var page = document.AddPage();

        document.Attachments.AssociatedWith(page).Should().BeEmpty();

        page.Elements.ContainsKey("/AF").Should().BeFalse();
    }

    [Test]
    public void APartThatIsNotYetInTheDocumentIsRefused()
    {
        var document = new PdfDocument();
        var file = Embed(document, PdfAFRelationship.Data);

        var associating = () => document.Attachments.Associate(file, new PdfTextAnnotation());

        associating.Should().Throw<InvalidOperationException>().WithMessage("*part of this document*");
    }

    [Test]
    public void AFileOrAFormOfAnotherDocumentIsRefused()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        var other = new PdfDocument();
        var foreign = Embed(other, PdfAFRelationship.Data);
        var form = new XForm(other, new XRect(0, 0, 10, 10));

        var file = () => document.Attachments.Associate(foreign, page);
        var drawing = () => document.Attachments.Associate(Embed(document, PdfAFRelationship.Data), form);

        file.Should().Throw<InvalidOperationException>().WithMessage("*another document*");
        drawing.Should().Throw<InvalidOperationException>().WithMessage("*another document*");
    }

    // ── An /AF from elsewhere ───────────────────────────────────────────────────────────────────

    [Test]
    [Arguments("single")]
    [Arguments("single direct")]
    [Arguments("direct array of direct")]
    [Arguments("indirect array")]
    public void AnAssociationWrittenAnotherWayIsReadAndKept(string shape)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        var first = Embed(document, PdfAFRelationship.Data);
        var direct = new PdfDictionary(document);
        direct.Elements.SetName("/Type", "/Filespec");
        direct.Elements.SetString("/F", "direct.txt");
        var array = new PdfArray(document);
        if (shape == "indirect array")
        {
            array.Elements.Add(first.Reference);
            document.Internals.AddObject(array);
            page.Elements["/AF"] = array.Reference;
        }
        else if (shape == "direct array of direct")
        {
            array.Elements.Add(direct);
            page.Elements["/AF"] = array;
        }
        else
        {
            page.Elements["/AF"] = shape == "single" ? first.Reference : direct;
        }

        var before = document.Attachments.AssociatedWith(page).Single();
        var second = Embed(document, PdfAFRelationship.Schema);
        document.Attachments.Associate(second, page).Should().BeTrue();

        document.Attachments.AssociatedWith(page).Should().Equal(before, second);
        if (shape == "indirect array")
            array.Elements.Count.Should().Be(1, "another part may share the array");
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public void ASpecificationWrittenDirectlyIsReferredToOnceItIsAssociated(bool inAnArray, bool elsewhere)
    {
        var reread = Saved.Open(Save(document =>
        {
            var first = document.Pages[0];
            var second = document.AddPage();
            WriteDirectly(document, first, inAnArray);
            var file = document.Attachments.AssociatedWith(first).Single();

            document.Attachments.Associate(file, elsewhere ? second : first).Should().Be(elsewhere);
        }));

        ShouldReferToTheFile(reread, elsewhere);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public void AnAppendedRevisionRefersToItToo(bool inAnArray, bool elsewhere)
    {
        var original = Save(document =>
        {
            document.AddPage();
            WriteDirectly(document, document.Pages[0], inAnArray);
        });
        var document = Pdf.IO.PdfReader.Open(new MemoryStream(original), Pdf.IO.PdfDocumentOpenMode.Append);
        var first = document.Pages[0];
        var file = document.Attachments.AssociatedWith(first).Single();

        document.Attachments.Associate(file, elsewhere ? document.Pages[1] : first);
        using var appended = new MemoryStream();
        document.SaveIncremental(appended);

        ShouldReferToTheFile(Saved.Open(appended.ToArray()), elsewhere);
    }

    [Test]
    public void AnUnassociatedFileIsLeftOutByAFullSaveButNotByAnIncrementalOne()
    {
        var full = Save(document => Embed(document, PdfAFRelationship.Data));

        var document = Pdf.IO.PdfReader.Open(new MemoryStream(full), Pdf.IO.PdfDocumentOpenMode.Append);
        Embed(document, PdfAFRelationship.Data);
        using var appended = new MemoryStream();
        document.SaveIncremental(appended);

        Latin1(full).Should().NotContain("/Filespec");
        Latin1(appended.ToArray()).Should().Contain("/Filespec");
    }

    [Test]
    public void AResourceThatHappensToBeNamedAfIsLeftAlone()
    {
        var document = Claiming(PdfAConformance.PdfA3B);
        var form = new PdfDictionary(document);
        form.Elements.SetName("/Type", "/XObject");
        form.Elements.SetName("/Subtype", "/Form");
        form.CreateStream([]);
        document.Internals.AddObject(form);
        var named = new PdfDictionary(document) { Elements = { ["/AF"] = form.Reference } };
        document.Pages[0].Elements["/PieceInfo"] = named;

        _ = Saved.Bytes(document);

        form.Reference.Value.Should().BeSameAs(form);
    }

    [Test]
    public void AssociatingKeepsASingleSpecificationThatWasNotInAnArray()
    {
        var document = new PdfDocument();
        _ = document.AddPage();
        var first = document.Attachments.Add("first.txt", [1]);
        var second = document.Attachments.Add("second.txt", [2]);
        document.Internals.Catalog.Elements["/AF"] = first.Reference;

        document.Attachments.Associate(second).Should().BeTrue();

        var associated = document.Internals.Catalog.Elements.GetArray("/AF");
        associated.Elements.Select(item => ((PdfReference)item).Value).Should().Equal(first, second);
    }

    // ── What the archival profiles make of a part's file ─────────────────────────────────────────

    [Test]
    [Arguments(PdfAConformance.PdfA1B)]
    [Arguments(PdfAConformance.PdfA2B)]
    public void OnlyPdfA3MayCarryAPartsFile(PdfAConformance conformance)
    {
        var document = Claiming(conformance);
        document.Attachments.Associate(Embed(document, PdfAFRelationship.Data), document.Pages[0]);

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>()
            .WithMessage("*may not carry an embedded file*rows.csv*");
    }

    [Test]
    public void AFileOfADictionaryWrittenInsideAnotherIsFoundToo()
    {
        var document = Claiming(PdfAConformance.PdfA1B);
        var part = new PdfDictionary(document);
        document.Pages[0].Elements["/PieceInfo"] = new PdfDictionary(document) { Elements = { ["/Part"] = part } };
        document.Attachments.Associate(Embed(document, PdfAFRelationship.Data), part);

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>()
            .WithMessage("*may not carry an embedded file*rows.csv*");
    }

    [Test]
    public void PdfA3HoldsAPartsFileToTheSameRulesAsTheDocuments()
    {
        var document = Claiming(PdfAConformance.PdfA3B);
        var file = Embed(document, PdfAFRelationship.Data);
        file.Elements.Remove(PdfFileSpecification.Keys.AFRelationship);
        document.Attachments.Associate(file, document.Pages[0]);

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*rows.csv*says nothing*");
    }

    [Test]
    public void PdfA3CountsAFileAssociatedWithAPageAsAssociated()
    {
        var document = Claiming(PdfAConformance.PdfA3B);
        var attachment = document.Attachments.Add("rows.csv", [1], PdfAFRelationship.Data);

        // Listed for a reader, and of the page rather than of the whole document.
        document.Internals.Catalog.Elements.Remove("/AF");
        var associated = new PdfArray(document);
        associated.Elements.Add(attachment.Reference);
        document.Pages[0].Elements["/AF"] = associated;

        var saving = () => Saved.Bytes(document);

        saving.Should().NotThrow();
    }

    // ── Arranging ───────────────────────────────────────────────────────────────────────────────

    private static void WriteDirectly(PdfDocument document, PdfPage page, bool inAnArray)
    {
        var specification = new PdfDictionary(document);
        specification.Elements.SetName("/Type", "/Filespec");
        specification.Elements.SetString("/F", "direct.txt");

        if (!inAnArray)
        {
            page.Elements["/AF"] = specification;
            return;
        }

        var array = new PdfArray(document);
        array.Elements.Add(specification);
        page.Elements["/AF"] = array;
    }

    private static void ShouldReferToTheFile(PdfDocument document, bool onBothPages)
    {
        var entries = document.Pages.Cast<PdfPage>().Take(onBothPages ? 2 : 1)
            .Select(page => page.Elements["/AF"] is PdfArray array ? array.Elements[0] : page.Elements["/AF"])
            .ToList();

        entries.Should().AllBeOfType<PdfReference>();
        entries.Distinct().Should().ContainSingle();
        document.Attachments.AssociatedWith(document.Pages[0]).Single().FileName.Should().Be("direct.txt");
    }

    private static PdfFileSpecification Embed(PdfDocument document, PdfAFRelationship relationship) =>
        document.Attachments.Embed("rows.csv", [1, 2, 3], relationship, mimeType: "text/csv");

    private static XImage RedSquare()
    {
        using var pixels = new MagickImage(new MagickColor(255, 0, 0), 4, 4);
        var png = pixels.ToByteArray(MagickFormat.Png24);
        return XImage.FromImageSource(ImageSource.FromBinary("associated_red", () => png));
    }

    /// <summary>Puts one part of the kind on the first page and answers it, associated by the caller.</summary>
    private static object Draw(PdfDocument document, string kind)
    {
        var page = document.Pages[0];
        switch (kind)
        {
            case "page":
                return page;
            case "annotation":
                var annotation = new PdfTextAnnotation { Contents = "note" };
                page.Annotations.Add(annotation);
                return annotation;
            case "element":
                return document.Structure.CreateElement(PdfTag.Figure);
            case "form":
                var form = new XForm(document, new XRect(0, 0, 10, 10));
                using (var inside = XGraphics.FromForm(form))
                    inside.DrawRectangle(XBrushes.Black, 0, 0, 5, 5);
                using (var gfx = XGraphics.FromPdfPage(page))
                    gfx.DrawImage(form, 0, 0);
                return form;
            default:
                var image = RedSquare();
                using (var gfx = XGraphics.FromPdfPage(page))
                    gfx.DrawImage(image, 10, 10);
                return image;
        }
    }

    private static bool Associate(PdfDocument document, PdfFileSpecification file, object part) =>
        part is XImage image
            ? document.Attachments.Associate(file, image)
            : document.Attachments.Associate(file, (PdfDictionary)part);

    /// <summary>The dictionary of that part in a document read back.</summary>
    private static PdfDictionary Find(PdfDocument document, string kind)
    {
        var page = document.Pages[0];
        return kind switch
        {
            "page" => page,
            "annotation" => page.Annotations[0],
            "element" => (PdfDictionary)((PdfReference)document.Internals.Catalog.Elements
                .GetDictionary("/StructTreeRoot").Elements.GetArray("/K").Elements[0]).Value,
            _ => (PdfDictionary)page.Elements.GetDictionary("/Resources").Elements.GetDictionary("/XObject")
                .Elements.Values.Cast<PdfReference>().Select(reference => reference.Value)
                .Single()
        };
    }

    private static byte[] Save(Action<PdfDocument> arrange)
    {
        var document = new PdfDocument();
        _ = document.AddPage();

        arrange(document);

        return Saved.Bytes(document);
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);

    private static PdfDocument Claiming(PdfAConformance conformance)
    {
        var document = new PdfDocument();
        _ = document.AddPage();
        document.Info.Title = "Associated files";
        document.Options.Conformance = conformance;
        document.Options.OutputIntentIccProfile = [.."NOT-AN-ICC-PROFILE"u8];
        document.Options.OutputIntentIdentifier = "sRGB IEC61966-2.1";
        return document;
    }
}
