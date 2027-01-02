using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   What a PDF/UA-2 claim makes of the destinations PinataLayout writes: each heading's outline
///   entry and each link to a bookmark names the element it goes to, beside the page.
/// </summary>
public class StructureDestinationTests
{
    [Test]
    public void EachOutlineEntryNamesItsOwnHeading()
    {
        var document = new Document();
        var section = document.AddSection();
        section.AddParagraph("One", "Heading1");
        section.AddParagraph("Text of one.");
        section.AddParagraph("One point one", "Heading2");
        section.AddParagraph("Two", "Heading1").Format.PageBreakBefore = true;
        section.AddParagraph("Text of two.");

        var saved = Save(document);

        var one = saved.Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        var headings = Elements(saved).Where(element => element.Elements.GetName("/S") is "/H1" or "/H2")
            .Select(NumberOf).ToList();
        new[] { one, one.Elements.GetDictionary("/First"), one.Elements.GetDictionary("/Next") }
            .Select(entry => TargetOf(entry.Elements.GetDictionary("/A"))).Should().Equal(headings);
    }

    [Test]
    public void ALinkToABookmarkNamesTheParagraphTheBookmarkIsIn()
    {
        var document = new Document();
        var section = document.AddSection();
        var contents = section.AddParagraph();
        contents.AddHyperlink("middle").AddText("Middle");
        contents.AddLineBreak();
        contents.AddHyperlink("heading").AddText("Heading");
        contents.AddLineBreak();
        contents.AddHyperlink("between").AddText("Between");
        section.AddPageBreak();
        section.AddParagraph("Before.");
        var middle = section.AddParagraph(string.Concat(Enumerable.Repeat("A paragraph of several lines. ", 20)));
        middle.AddBookmark("middle");
        middle.AddText(string.Concat(Enumerable.Repeat("It goes on past the bookmark. ", 20)));
        section.AddParagraph("After.");
        var heading = section.AddParagraph("", "Heading1");
        heading.AddBookmark("heading");
        heading.AddText("Heading");
        section.AddParagraph().AddBookmark("between");
        section.AddParagraph("Last.");

        var saved = Save(document);

        // The contents, "Before.", the long one, "After.", the heading, and what follows it.
        var blocks = ((PdfDictionary)Kids(Root(saved)).Single()).Elements.GetArray("/K").Elements
            .Select(Dictionary).SelectMany(block => block.Elements.GetName("/S") == "/Sect" ? Kids(block) : [block]).ToList();
        var links = saved.Pages[0].Annotations.Cast<PdfAnnotation>().Select(link => TargetOf(link.Elements.GetDictionary("/A"))).ToList();
        links[0].Should().Be(NumberOf(blocks[2]));
        links[1].Should().Be(NumberOf(blocks.Single(block => block.Elements.GetName("/S") == "/H1")));
        links[2].Should().Be(NumberOf(blocks[^1]), "an empty paragraph shows nothing, and the next one is what is there");
    }

    [Test]
    public void WithoutTheClaimTheOutlineIsWrittenAsItWas()
    {
        var document = new Document();
        document.AddSection().AddParagraph("One", "Heading1");

        var saved = Saved.Open(Saved.Bytes(Render(document)));

        var entry = saved.Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        entry.Elements.GetArray("/Dest").Should().NotBeNull();
        entry.Elements.ContainsKey("/A").Should().BeFalse();
    }

    private static PdfDocument Render(Document document)
    {
        var renderer = new PdfDocumentRenderer(true) { Document = document, Language = "en-GB" };
        renderer.RenderDocument();
        renderer.PdfDocument.Info.Title = "Structure destinations";
        return renderer.PdfDocument;
    }

    private static PdfDocument Save(Document document)
    {
        var rendered = Render(document);
        rendered.Options.UAConformance = PdfUAConformance.PdfUA2;
        return Saved.Open(Saved.Bytes(rendered));
    }

    private static int TargetOf(PdfDictionary action)
    {
        action.Elements.GetArray("/D").Should().NotBeNull();
        return ((PdfReference)action.Elements.GetArray("/SD").Elements[0]).ObjectNumber;
    }

    private static PdfDictionary Root(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot");

    private static IEnumerable<PdfDictionary> Elements(PdfDocument document)
    {
        return Below(Root(document));

        static IEnumerable<PdfDictionary> Below(PdfDictionary element) =>
            Kids(element).SelectMany(kid => Below(kid).Prepend(kid));
    }

    private static IEnumerable<PdfDictionary> Kids(PdfDictionary element) =>
        element.Elements.GetArray("/K")?.Elements.Select(Dictionary)
            .Where(kid => kid?.Elements.ContainsKey("/S") == true) ?? [];

    private static PdfDictionary Dictionary(PdfItem item) => (item as PdfReference)?.Value as PdfDictionary ?? item as PdfDictionary;

    private static int NumberOf(PdfDictionary element) => element.Reference.ObjectNumber;
}
