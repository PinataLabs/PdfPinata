using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

// This namespace has a PdfReader of its own, so the one that opens documents needs saying in full.
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.IO;

/// <summary>
///   Every tagged page and every tagged annotation has an entry in the parent tree of the structure
///   tree, and the tree is written whole, in new nodes, each time it is written. Saving has to write it
///   once, not once for each entry: the work then grows with the square of the length of the document.
/// </summary>
/// <remarks>
///   Measured by what a save allocates, which is the same on any machine, where its time is not.
/// </remarks>
public class TaggedDocumentSavingTests
{
    private const int Pages = 200;

    [Test]
    public void SavingATaggedDocumentAllocatesInProportionToItsPages()
    {
        // The first run of anything allocates what later runs find already there.
        AllocatedSaving(Pages);

        var shorter = AllocatedSaving(Pages);
        var longer = AllocatedSaving(8 * Pages);

        ((double)longer / shorter).Should().BeLessThan(10, "the document is eight times as long");
    }

    [Test]
    public void ARevisionThatTagsADocumentAddsNoTreeNodesThatNothingRefersTo()
    {
        using var saved = new MemoryStream(Saved.Bytes(Untagged(Pages)));
        using var document = Reader.Open(saved, PdfDocumentOpenMode.Append);
        foreach (var page in document.Pages)
            Tag(document, page);

        using var revised = new MemoryStream();
        document.SaveIncremental(revised);

        // In the bytes, because opening the file drops what nothing refers to.
        var leaves = Regex.Matches(Encoding.Latin1.GetString(revised.ToArray()), "/Nums\\b").Count;

        // A page and its link have an entry each, and a leaf of the tree holds 64.
        leaves.Should().Be((2 * Pages + 63) / 64);
    }

    private static long AllocatedSaving(int pages)
    {
        using var document = Untagged(pages);
        foreach (var page in document.Pages)
            Tag(document, page);

        // Large enough at the start, so that growing it is not part of what is counted.
        using var output = new MemoryStream(pages * 4096);

        var before = GC.GetAllocatedBytesForCurrentThread();
        document.Save(output, false);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        output.Capacity.Should().Be(pages * 4096);
        return allocated;
    }

    private static PdfDocument Untagged(int pages)
    {
        var document = new PdfDocument();
        for (var page = 0; page < pages; page++)
            document.AddPage();
        return document;
    }

    private static void Tag(PdfDocument document, PdfPage page)
    {
        using var gfx = XGraphics.FromPdfPage(page);
        using (gfx.BeginMarkedContent(PdfTag.P))
            gfx.DrawRectangle(XBrushes.Black, 40, 40, 100, 20);

        var link = page.AddWebLink(new PdfRectangle(new XRect(40, 40, 100, 20)), "https://example.com/");
        document.Structure.AddAnnotation(document.Structure.CreateElement(PdfTag.Link), page, link);
    }
}
