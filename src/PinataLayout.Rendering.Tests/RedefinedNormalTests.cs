using System.Collections;
using System.Text;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class RedefinedNormalTests
{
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
