using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Interpreter;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   The pages of one document can be read at the same time. Each extraction and each image
///   placement keeps the fonts it reads to itself, as it did before it read through the page
///   renderer's interpreter (#388), so nothing two threads share is written.
/// </summary>
public class ParallelTextExtractionTests
{
    private const int PageCount = 400;

    [Test, Timeout(120_000)]
    public async Task ThePagesOfOneDocumentExtractInParallelAsTheyDoOneAfterAnother()
    {
        var document = Document();
        var sequential = document.Pages.Cast<PdfPage>().Select(PdfTextExtractor.ExtractText).ToArray();

        var parallel = await Interruptibly.Run(() =>
        {
            var texts = new string[PageCount];
            for (var round = 0; round < 4; round++)
                Parallel.For(0, PageCount, index => texts[index] = PdfTextExtractor.ExtractText(document.Pages[index]));
            return texts;
        });

        sequential.Should().OnlyContain(text => text.StartsWith("Page "));
        parallel.Should().Equal(sequential);
    }

    /// <summary>
    /// Pages that each select a font of their own, with its own <c>/Widths</c> and
    /// <c>/ToUnicode</c>, so that reading every page reads fonts nobody else has read.
    /// </summary>
    private static PdfDocument Document()
    {
        var document = new PdfDocument();
        for (var index = 0; index < PageCount; index++)
        {
            var page = document.AddPage();
            page.MediaBox = new PdfRectangle(new XPoint(0, 0), new XPoint(200, 100));
            page.Contents.AppendContent().CreateStream(Encoding.Latin1.GetBytes($"BT /F1 10 Tf 10 50 Td (Page {index}) Tj ET"));

            var resources = new PdfDictionary(document);
            page.Elements["/Resources"] = resources;
            var font = TestFonts.Simple(document, 32, Enumerable.Repeat(500.0, 96).ToArray());
            var toUnicode = new PdfDictionary(document);
            toUnicode.CreateStream(Encoding.Latin1.GetBytes(
                "/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n1 begincodespacerange <00> <FF> endcodespacerange\n" +
                "1 beginbfrange <20> <7E> <0020> endbfrange\nendcmap CMapName currentdict /CMap defineresource pop end end"));
            document.Internals.AddObject(toUnicode);
            font.Elements["/ToUnicode"] = toUnicode.Reference;
            Drawn.Add(document, resources, "/Font", "/F1", font);
        }

        return document.Reopened();
    }
}
