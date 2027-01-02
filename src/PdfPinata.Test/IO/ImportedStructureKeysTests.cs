using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   A form, an image and an annotation each name their place in the parent tree of their document
///   by a number. Importing a page leaves that tree behind, so a number that came along would name
///   whatever the importing document files under it.
/// </summary>
public class ImportedStructureKeysTests
{
    private static readonly string[] StructureKeys = ["/StructParent", "/StructParents"];

    /// <summary>
    ///   Two pages that share their resources and one annotation. The form in the resources paints a
    ///   form and an image of its own, and keeps private data that happens to use the same key. The
    ///   first page also holds an annotation written straight into <c>/Annots</c> with no
    ///   <c>/Type</c>, which that entry is allowed to go without.
    /// </summary>
    private static byte[] TaggedSource() => RawPdf.Build(
    [
        "<</Type/Catalog/Pages 2 0 R>>",
        "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Resources 5 0 R/Contents 9 0 R/StructParents 0" +
        "/Annots[10 0 R<</Subtype/Link/Rect[50 10 90 20]/StructParent 7>>]>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Resources 5 0 R/Contents 9 0 R/StructParents 1" +
        "/Annots[10 0 R]>>",
        "<</XObject<</Outer 6 0 R>>>>",
        RawPdf.Stream("/Type/XObject/Subtype/Form/BBox[0 0 200 200]/StructParents 2" +
                      "/Resources<</XObject<</Inner 7 0 R/Im 8 0 R>>>>" +
                      "/PieceInfo<</Maker<</Private<</StructParent 99>>>>>>",
            "/Inner Do /Im Do"),
        RawPdf.Stream("/Subtype/Form/BBox[0 0 200 200]/StructParents 3", "/P <</MCID 0>> BDC 0 0 9 9 re f EMC"),
        RawPdf.Stream("/Subtype/Image/Width 1/Height 1/BitsPerComponent 8/ColorSpace/DeviceGray/StructParent 4", "x"),
        RawPdf.Stream("", "/Outer Do"),
        "<</Type/Annot/Subtype/Stamp/Rect[10 10 40 20]/StructParent 5/AP<</N 11 0 R>>>>",
        RawPdf.Stream("/Subtype/Form/BBox[0 0 30 10]/StructParent 6", "0 0 9 9 re f")
    ]);

    public static IEnumerable<Func<(string, Action<PdfDocument, PdfDocument>)>> Imports()
    {
        yield return () => ("AddPage", (target, source) => target.AddPage(source.Pages[0]));
        yield return () => ("AddPage with a deep copy of the annotations",
            (target, source) => target.AddPage(source.Pages[0], AnnotationCopyingType.DeepCopy));
        yield return () => ("InsertRange", (target, source) => target.Pages.InsertRange(0, source, 0, 1));
    }

    [Test]
    [MethodDataSource(nameof(Imports))]
    public void NothingThatComesWithAPageKeepsItsKeyIntoTheParentTreeItLeft(
        string path, Action<PdfDocument, PdfDocument> import)
    {
        var source = Saved.Open(TaggedSource(), PdfDocumentOpenMode.Import);
        var before = KeysIn(source);
        var target = new PdfDocument();

        import(target, source);

        var saved = target.Reopened();
        var page = saved.Pages[0];
        page.Elements.GetArray("/Annots").Elements.Count.Should().Be(2, path + " brings the annotations along");
        var outer = XObjectOf(page, "/Outer");
        XObjectOf(outer, "/Inner").Should().NotBeNull();
        XObjectOf(outer, "/Im").Should().NotBeNull();
        KeysIn(saved).Should().Equal([99], "only the private data of the form keeps a number that means nothing here");

        KeysIn(source).Should().Equal(before, "the document imported from is read and not changed");
        before.Should().BeEquivalentTo([0, 1, 2, 3, 4, 5, 6, 7, 99]);
    }

    [Test]
    public void DrawingAPageOfAnotherDocumentLeavesNoKeyInWhatItDraws()
    {
        var target = new PdfDocument();

        using (var form = XPdfForm.FromStream(new MemoryStream(TaggedSource())))
        using (var gfx = XGraphics.FromPdfPage(target.AddPage()))
            gfx.DrawImage(form, 0, 0);

        var saved = target.Reopened();
        var drawn = saved.Pages[0].Resources.Elements.GetDictionary("/XObject").Elements.Values
            .OfType<PdfReference>().Select(reference => (PdfDictionary)reference.Value).Single();
        XObjectOf(XObjectOf(drawn, "/Outer"), "/Inner").Should().NotBeNull();
        KeysIn(saved).Should().Equal([99], "only the private data of the form keeps a number that means nothing here");
    }

    [Test]
    public void AMarkedContentSequenceInAnImportedFormStaysAsItWas()
    {
        var target = new PdfDocument();
        target.AddPage(Saved.Open(TaggedSource(), PdfDocumentOpenMode.Import).Pages[0]);

        var inner = XObjectOf(XObjectOf(target.Reopened().Pages[0], "/Outer"), "/Inner");

        Encoding.ASCII.GetString(inner.Stream.UnfilteredValue)
            .Should().Contain("/P <</MCID 0>> BDC 0 0 9 9 re f EMC");
    }

    /// <summary>
    ///   Pages imported from one document share what they have in common, so the second import meets
    ///   the annotation the first one brought, which by now has a key that belongs to this document.
    /// </summary>
    [Test]
    public void AKeyGivenHereAfterOneImportSurvivesTheNextFromTheSameDocument()
    {
        var source = Saved.Open(TaggedSource(), PdfDocumentOpenMode.Import);
        var target = new PdfDocument();
        var first = target.AddPage(source.Pages[0]);
        var stamp = first.Elements.GetArray("/Annots").Elements.GetDictionary(0);
        target.Structure.AddAnnotation(target.Structure.CreateElement(new PdfTag("/Annot")), first, stamp);

        var second = target.AddPage(source.Pages[1]);

        second.Elements.GetArray("/Annots").Elements.GetDictionary(0).Should().BeSameAs(stamp);
        stamp.Elements.ContainsKey("/StructParent").Should().BeTrue();
    }

    [Test]
    public void EveryParentTreeKeyBelongsToOneObjectInADocumentTaggedAfterTheImport()
    {
        var target = new PdfDocument();
        target.AddPage(TaggedByThisLibrary().Reopened(PdfDocumentOpenMode.Import).Pages[0]);
        for (var index = 0; index < 4; index++)
            TagText(target, target.AddPage());

        var saved = target.Reopened();

        XObjectsOf(saved.Pages[0]).Should().ContainSingle("the group is imported with the page");
        saved.Pages[0].Elements.GetArray("/Annots").Elements.Count.Should().Be(1);
        KeysIn(saved).Should().OnlyHaveUniqueItems().And.HaveCount(4, "the four tagged pages have one each");
    }

    private static PdfDocument TaggedByThisLibrary()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        using (gfx.BeginTransparencyGroup(new XRect(0, 0, 200, 200), 0.5))
        using (gfx.BeginMarkedContent(PdfTag.P))
            gfx.DrawRectangle(XBrushes.Black, 10, 10, 20, 20);

        var link = page.AddWebLink(new PdfRectangle(new XRect(10, 10, 20, 20)), "https://example.com/");
        document.Structure.AddAnnotation(document.Structure.CreateElement(PdfTag.Link), page, link);
        KeysIn(document.Reopened()).Should().HaveCount(3, "the page, the group and the link are in the tree");
        return document;
    }

    private static void TagText(PdfDocument document, PdfPage page)
    {
        using var gfx = XGraphics.FromPdfPage(page);
        using (gfx.BeginMarkedContent(PdfTag.P))
            gfx.DrawRectangle(XBrushes.Black, 10, 10, 20, 20);
    }

    private static PdfDictionary XObjectOf(PdfDictionary content, string name) =>
        content.Elements.GetDictionary("/Resources").Elements.GetDictionary("/XObject").Elements.GetDictionary(name);

    private static ICollection<PdfItem> XObjectsOf(PdfDictionary content) =>
        content.Elements.GetDictionary("/Resources").Elements.GetDictionary("/XObject").Elements.Values;

    /// <summary>Every structure key in the document as its number, direct objects included.</summary>
    private static List<int> KeysIn(PdfDocument document)
    {
        var found = new List<int>();
        foreach (var obj in document.Internals.GetAllObjects())
            Collect(obj, found);
        return found;
    }

    private static void Collect(PdfItem item, List<int> found)
    {
        switch (item)
        {
            case PdfDictionary dictionary:
                foreach (var key in StructureKeys.Where(dictionary.Elements.ContainsKey))
                    found.Add(dictionary.Elements.GetInteger(key));
                foreach (var value in dictionary.Elements.Values)
                    Collect(value, found);
                break;

            case PdfArray array:
                foreach (var value in array.Elements)
                    Collect(value, found);
                break;
        }
    }
}
