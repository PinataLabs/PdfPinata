using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf.Content;
using PdfPinata.Pdf.Content.Objects;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A table's paragraph shading is drawn behind the table's own paragraphs, and behind no other
///   paragraph that shares a style with one of its cells.
/// </summary>
public class TableParagraphShadingTests
{
    [Test]
    public void AStyledCellIsShadedByItsTable()
    {
        FilledShapesOn(Document((_, _) => { })).Should().Be(1);
    }

    [Test]
    public void AParagraphAfterTheTableInACellsStyleIsNotShaded()
    {
        FilledShapesOn(Document((section, style) => section.AddParagraph("after", style)))
            .Should().Be(1, "only the cell's paragraph belongs to the table");
    }

    [Test]
    public void AParagraphInAStyleBasedOnACellsStyleIsNotShaded()
    {
        FilledShapesOn(Document((section, style) =>
        {
            // A style added this way has no format of its own until something asks for it.
            section.Document.Styles.Add(new Style("Derived", style));
            section.AddParagraph("after", "Derived");
        })).Should().Be(1, "only the cell's paragraph belongs to the table");
    }

    [Test]
    public void ALaterTableWithACellInTheSameStyleIsNotShaded()
    {
        FilledShapesOn(Document((section, style) =>
        {
            section.AddParagraph("between");
            AddOneCellTable(section, style);
        })).Should().Be(1, "the second table sets no shading");
    }

    private static Document Document(Action<Section, string> addAfterTheTable)
    {
        var document = new Document();
        document.Styles.AddStyle("Cell", "Normal");
        var section = document.AddSection();
        AddOneCellTable(section, "Cell").Format.Shading.Color = Colors.Red;
        addAfterTheTable(section, "Cell");
        return document;
    }

    private static Table AddOneCellTable(Section section, string cellStyle)
    {
        var table = section.AddTable();
        table.AddColumn("5cm");
        var cell = table.AddRow()[0];
        cell.Style = cellStyle;
        cell.AddParagraph("cell");
        return table;
    }

    /// <summary>These documents hold text and shading alone, and text is not a filled shape.</summary>
    private static int FilledShapesOn(Document document) =>
        ContentReader.ReadContent(PageContent.Of(Rendered.FirstPageOf(document))).OfType<COperator>()
            .Count(op => op.OpCode.OpCodeName is OpCodeName.f or OpCodeName.fx);
}
