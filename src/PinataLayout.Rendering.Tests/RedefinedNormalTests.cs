using System.Collections;
using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class RedefinedNormalTests
{
    [Test]
    [Arguments("", 10)]
    [Arguments("Font.Size = 12", 12)]
    [Arguments("Font.Name = \"Arial\"", 10)]
    [Arguments("Font.Bold = true", 10)]
    [Arguments("ParagraphFormat.Alignment = Center", 10)]
    [Arguments("Font.Name = \"Arial\" Font.Size = 12", 12)]
    public void ANormalThatSetsPartOfTheFormatIsDrawnAsMdddlThatSetsTheSame(string sets, int size)
    {
        var expected = ContentOf(DdlReader.DocumentFromString(
            "\\document { \\styles { Normal { " + sets + " } } \\section { \\paragraph { plain } } }"));
        expected.Should().MatchRegex($@"/F\d+ -?{size} Tf");

        foreach (var baseStyle in new[] { "", "DefaultParagraphFont" })
        {
            ContentOf(Redefined(false, baseStyle)).Should().Be(expected, "added, based on '{0}'", baseStyle);
            ContentOf(Redefined(true, baseStyle)).Should().Be(expected, "through the indexer, based on '{0}'", baseStyle);
        }

        Document Redefined(bool throughTheIndexer, string baseStyle)
        {
            var document = new Document();
            var normal = new Style("Normal", baseStyle);
            if (sets.Contains("Name"))
                normal.Font.Name = "Arial";
            if (sets.Contains("Size"))
                normal.Font.Size = 12;
            if (sets.Contains("Bold"))
                normal.Font.Bold = true;
            if (sets.Contains("Center"))
                normal.ParagraphFormat.Alignment = ParagraphAlignment.Center;
            if (throughTheIndexer)
                ((IList)document.Styles)[document.Styles.GetIndex("Normal")] = normal;
            else
                document.Styles.Add(normal);
            document.AddSection().AddParagraph("plain");
            return document;
        }
    }

    private static string ContentOf(Document document) =>
        Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(document)));

    [Test]
    [Arguments("Add")]
    [Arguments("indexer")]
    public void ADocumentWhoseNormalIsRedefinedRendersInItAndInStylesBasedOnIt(string way)
    {
        var document = new Document();
        var normal = new Style("Normal", "") { Font = { Name = "Arial", Size = 23 } };
        if (way == "Add")
            document.Styles.Add(normal);
        else
            ((IList)document.Styles)[document.Styles.GetIndex("Normal")] = normal;
        document.AddStyle("X", "Normal").Font.Italic = true;
        var section = document.AddSection();
        section.AddParagraph("plain");
        section.AddParagraph("based", "X");

        var content = Encoding.Latin1.GetString(PageContent.Of(Rendered.FirstPageOf(document)));

        content.Should().MatchRegex(@"/F\d+ -?23 Tf[\s\S]*/F\d+ -?23 Tf");
    }
}
