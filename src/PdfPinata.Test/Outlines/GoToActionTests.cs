using System.IO;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Actions;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.IO;
using TUnit.Core;

namespace PdfPinata.Test.Outlines;

/// <summary>
///   An action made by <see cref="PdfGoToAction"/>, saved and read back.
/// </summary>
public class GoToActionTests
{
    [Test]
    public void ALinkAnnotationKeepsTheActionUnderTheNameTheStandardGivesIt()
    {
        using var document = new PdfDocument();
        var page = document.AddPage();
        var link = new PdfLinkAnnotation(document);
        link.Elements["/A"] = GoTo(document, page);
        page.Annotations.Add(link);

        using var read = SaveAndReopen(document);

        read.Pages[0].Annotations[0].Elements.GetDictionary("/A").Elements.GetName("/S")
            .Should().Be("/GoTo");
    }

    [Test]
    public void AnOutlineEntryWithTheActionIsReadBackWithItsDestination()
    {
        using var document = new PdfDocument();
        document.AddPage();
        var target = document.AddPage();
        var outline = new PdfOutline { Title = "Second page" };
        document.Outlines.Add(outline);
        outline.Elements["/A"] = GoTo(document, target);

        using var read = SaveAndReopen(document);

        var entry = read.Outlines[0];
        entry.DestinationPage.Should().BeSameAs(read.Pages[1]);
        entry.PageDestinationType.Should().Be(PdfPageDestinationType.Fit);
    }

    private static PdfGoToAction GoTo(PdfDocument document, PdfPage page)
    {
        var action = new PdfGoToAction(document);
        action.Elements["/D"] = new PdfArray(document, page.Reference, new PdfName("/Fit"));
        return action;
    }

    private static PdfDocument SaveAndReopen(PdfDocument document)
    {
        var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        return PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Modify);
    }
}
