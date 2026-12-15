using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A document's clone is drawn exactly as the document itself is.
/// </summary>
public class CloneRenderingTests
{
    private static string ContentOf(Document document) =>
        Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(document)));

    private static Document ACellMergedDownOntoARowWithABottomBorder()
    {
        var document = new Document();
        var table = document.AddSection().AddTable();
        table.AddColumn(Unit.FromCentimeter(3));
        table.AddColumn(Unit.FromCentimeter(3));
        table.AddRow();
        table.AddRow();
        table.Rows[1].Borders.Bottom.Width = 0.5;
        table[0, 1].MergeDown = 1;
        return document;
    }

    [Test]
    public void ACloneOfATableWithAMergedCellDrawsTheSameAsTheOriginal()
    {
        var expected = ContentOf(ACellMergedDownOntoARowWithABottomBorder());

        var clone = ContentOf(ACellMergedDownOntoARowWithABottomBorder().Clone());

        clone.Should().Be(expected);
    }
}
