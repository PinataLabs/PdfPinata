using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Pdfs;

/// <summary>
///   A file specification that carries a file has to be an object of its own (ISO 32000-1 7.11.3),
///   but some producers write it inside the name tree or the annotation that holds it. Reading one
///   that way has to answer the object the document holds and not a copy of it.
/// </summary>
public class InlineFileSpecificationTests
{
    [Test]
    [Arguments("name tree", false)]
    [Arguments("name tree", true)]
    [Arguments("name tree with kids", false)]
    [Arguments("name tree with kids", true)]
    [Arguments("annotation", false)]
    [Arguments("annotation", true)]
    public void AssociatingAnInlineFileLeavesOneOfIt(string holder, bool withThePage)
    {
        var document = Open(Written(holder), PdfDocumentOpenMode.Modify);
        Associate(document, FileIn(document, holder), withThePage);

        var bytes = Saved.Bytes(document);

        ShouldBeOneFile(Saved.Open(bytes), holder, withThePage);
        Regex.Count(Encoding.Latin1.GetString(bytes), "/Type /Filespec").Should().Be(1);
    }

    [Test]
    [Arguments("name tree", false)]
    [Arguments("name tree with kids", true)]
    [Arguments("annotation", false)]
    [Arguments("annotation", true)]
    public void AnAppendedRevisionHasTheChangedHolder(string holder, bool withThePage)
    {
        var document = Open(Written(holder), PdfDocumentOpenMode.Append);
        Associate(document, FileIn(document, holder), withThePage);

        ShouldBeOneFile(Saved.Open(Appended(document)), holder, withThePage);
    }

    [Test]
    [Arguments("name tree", PdfDocumentOpenMode.ReadOnly)]
    [Arguments("name tree", PdfDocumentOpenMode.Import)]
    [Arguments("name tree with kids", PdfDocumentOpenMode.Modify)]
    [Arguments("annotation", PdfDocumentOpenMode.ReadOnly)]
    [Arguments("annotation", PdfDocumentOpenMode.Import)]
    public void ReadingAnInlineFileTwiceAnswersOneObject(string holder, PdfDocumentOpenMode mode)
    {
        var document = Open(Written(holder), mode);

        var file = FileIn(document, holder);

        file.FileName.Should().Be("inline.txt");
        file.EmbeddedFile.Stream.UnfilteredValue.Should().Equal(1, 2, 3);
        FileIn(document, holder).Should().BeSameAs(file);
    }

    [Test]
    [Arguments("name tree")]
    [Arguments("name tree with kids")]
    [Arguments("annotation")]
    [Arguments("association array")]
    [Arguments("association")]
    public void ReadingAnInlineFileAddsNothingToAnAppendedRevision(string holder)
    {
        var original = Written(holder);
        var untouched = Appended(Open(original, PdfDocumentOpenMode.Append));
        var document = Open(original, PdfDocumentOpenMode.Append);

        FileIn(document, holder).Should().NotBeNull();

        ObjectsIn(Appended(document)).Should().Equal(ObjectsIn(untouched));
    }

    [Test]
    public void ChangingAnInlineFileIsSavedWhereItStands()
    {
        var document = Open(Written("name tree"), PdfDocumentOpenMode.Append);

        document.Attachments[0].Description = "Said later";

        Saved.Open(Appended(document)).Attachments.Single().Description.Should().Be("Said later");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void AnInlineFileCanBeRemoved(bool associatedFirst)
    {
        var document = Open(Written("name tree"), PdfDocumentOpenMode.Modify);
        var file = document.Attachments.Single();
        if (associatedFirst)
            document.Attachments.Associate(file);

        document.Attachments.Remove(file).Should().BeTrue();

        var bytes = Saved.Bytes(document);
        Saved.Open(bytes).Attachments.Should().BeEmpty();
        Encoding.Latin1.GetString(bytes).Should().NotContain("/Filespec");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void AnInlineFileGivenANumberAnotherWayIsStillOneFile(bool byAnAnnotation)
    {
        var document = Open(Written("name tree"), PdfDocumentOpenMode.Modify);
        var file = document.Attachments.Single();

        if (byAnAnnotation)
        {
            var annotation = new PdfFileAttachmentAnnotation(document);
            document.Pages[0].Annotations.Add(annotation);
            annotation.File = file;
        }
        else
        {
            document.Internals.AddObject(file);
        }

        var bytes = Saved.Bytes(document);
        var reread = Saved.Open(bytes);
        reread.Attachments.Single().FileName.Should().Be("inline.txt");
        if (byAnAnnotation)
            FileIn(reread, "annotation").Should().BeSameAs(reread.Attachments.Single());
        Regex.Count(Encoding.Latin1.GetString(bytes), "/Type /Filespec").Should().Be(1);
    }

    [Test]
    public void AnInlineFileOfAnImportedPageIsOneFileToo()
    {
        var source = Open(Written("annotation"), PdfDocumentOpenMode.Import);
        FileIn(source, "annotation").Should().NotBeNull();
        var document = new PdfDocument();
        document.AddPage(source.Pages[0]);
        Associate(document, FileIn(document, "annotation"), withThePage: false);

        ShouldBeOneFile(Saved.Open(Saved.Bytes(document)), "annotation", withThePage: false);
    }

    // ── Arranging ───────────────────────────────────────────────────────────────────────────────

    /// <summary>A document holding one file, with its specification written inside the holder.</summary>
    private static byte[] Written(string holder)
    {
        var document = new PdfDocument();
        var page = document.AddPage();

        // Embedded for its stream alone. Nothing refers to the specification, so it is not saved.
        var embedded = document.Attachments.Embed("inline.txt", [1, 2, 3]).EmbeddedFile;
        var inline = new PdfDictionary(document);
        inline.Elements.SetName("/Type", "/Filespec");
        inline.Elements.SetString("/F", "inline.txt");
        inline.Elements["/EF"] = new PdfDictionary(document) { Elements = { ["/F"] = embedded.Reference } };

        switch (holder)
        {
            case "annotation":
                var annotation = new PdfDictionary(document);
                annotation.Elements.SetName("/Type", "/Annot");
                annotation.Elements.SetName("/Subtype", "/FileAttachment");
                annotation.Elements["/Rect"] = new PdfRectangle(new XRect(0, 0, 10, 10));
                annotation.Elements["/FS"] = inline;
                document.Internals.AddObject(annotation);
                page.Elements["/Annots"] = new PdfArray(document, annotation.Reference);
                break;
            case "association":
                document.Internals.Catalog.Elements["/AF"] = inline;
                break;
            case "association array":
                document.Internals.Catalog.Elements["/AF"] = new PdfArray(document, inline);
                break;
            default:
                var node = new PdfDictionary(document)
                {
                    Elements = { ["/Names"] = new PdfArray(document, new PdfString("inline.txt"), inline) }
                };
                if (holder == "name tree with kids")
                {
                    node.Elements["/Limits"] = new PdfArray(document, new PdfString("inline.txt"), new PdfString("inline.txt"));
                    document.Internals.AddObject(node);
                    node = new PdfDictionary(document) { Elements = { ["/Kids"] = new PdfArray(document, node.Reference) } };
                }

                document.Internals.Catalog.Elements["/Names"] =
                    new PdfDictionary(document) { Elements = { ["/EmbeddedFiles"] = node } };
                break;
        }

        return Saved.Bytes(document);
    }

    private static PdfDocument Open(byte[] bytes, PdfDocumentOpenMode mode) =>
        Pdf.IO.PdfReader.Open(new MemoryStream(bytes), mode);

    private static byte[] Appended(PdfDocument document)
    {
        using var appended = new MemoryStream();
        document.SaveIncremental(appended);
        return appended.ToArray();
    }

    private static PdfFileSpecification FileIn(PdfDocument document, string holder) =>
        holder == "annotation"
            ? ((PdfFileAttachmentAnnotation)document.Pages[0].Annotations[0]).File
            : document.Attachments.Single();

    private static void Associate(PdfDocument document, PdfFileSpecification file, bool withThePage)
    {
        var part = withThePage ? document.Pages[0] : (PdfDictionary)document.Internals.Catalog;
        document.Attachments.Associate(file, part).Should().BeTrue();
    }

    private static void ShouldBeOneFile(PdfDocument document, string holder, bool withThePage)
    {
        var listed = !withThePage || holder != "annotation" ? 1 : 0;
        document.Attachments.Should().HaveCount(listed, "only the document's own files are listed");

        var part = withThePage ? document.Pages[0] : (PdfDictionary)document.Internals.Catalog;
        var associated = document.Attachments.AssociatedWith(part).Single();

        associated.IsIndirect.Should().BeTrue();
        associated.EmbeddedFile.Stream.UnfilteredValue.Should().Equal(1, 2, 3);
        HeldBy(document, holder).Should().BeSameAs(associated.Reference);
    }

    /// <summary>What the holder has where the specification was written.</summary>
    private static PdfItem HeldBy(PdfDocument document, string holder)
    {
        if (holder == "annotation")
            return document.Pages[0].Annotations[0].Elements["/FS"];

        var node = document.Internals.Catalog.Elements.GetDictionary("/Names").Elements.GetDictionary("/EmbeddedFiles");
        if (holder == "name tree with kids")
            node = node.Elements.GetArray("/Kids").Elements.GetDictionary(0);
        return node.Elements.GetArray("/Names").Elements[1];
    }

    private static string[] ObjectsIn(byte[] bytes) =>
        [..Regex.Matches(Encoding.Latin1.GetString(bytes), @"(?m)^\d+ \d+ obj\b").Select(match => match.Value)];
}
