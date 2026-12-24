using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Visitors;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   A style with the name of a built-in one is written so that the reader, which starts from the
///   built-in style, ends with the same style. (#646)
/// </summary>
public class RedefinedBuiltInStyleDdlTests
{
    public static IEnumerable<Func<(string name, string how, Action<Document> redefine, OutlineLevel level)>> Redefined()
    {
        for (var i = 1; i <= 9; i++)
        {
            var name = "Heading" + i;
            var own = (OutlineLevel)i;
            yield return () => (name, "size", Add(name, "Normal", style => style.Font.Size = 20), OutlineLevel.BodyText);
            yield return () => (name, "nothing", Add(name, "Normal", _ => { }), OutlineLevel.BodyText);
            yield return () => (name, "own level", Add(name, "Normal", style => style.ParagraphFormat.OutlineLevel = own), own);
            yield return () => (name, "other level", Add(name, "Normal", style => style.ParagraphFormat.OutlineLevel = OutlineLevel.Level5), OutlineLevel.Level5);
            yield return () => (name, "BodyText set", Add(name, "Normal", style => style.ParagraphFormat.OutlineLevel = OutlineLevel.BodyText), OutlineLevel.BodyText);
            yield return () => (name, "changed in place", document => document.Styles[name]!.Font.Size = 20, own);
            yield return () => (name, "BodyText in place", document => document.Styles[name]!.ParagraphFormat.OutlineLevel = OutlineLevel.BodyText, OutlineLevel.BodyText);
        }

        yield return () => ("Heading2", "on Heading1", Add("Heading2", "Heading1", style => style.Font.Size = 20), OutlineLevel.Level1);
        yield return () => ("Heading2", "on a redefined Heading1", document =>
        {
            Add("Heading1", "Normal", style => style.Font.Size = 20)(document);
            Add("Heading2", "Heading1", _ => { })(document);
        }, OutlineLevel.BodyText);
        yield return () => ("Heading1", "on a style of the document", document =>
        {
            document.AddStyle("Mine", "Normal").ParagraphFormat.OutlineLevel = OutlineLevel.Level3;
            Add("Heading1", "Mine", _ => { })(document);
        }, OutlineLevel.Level3);
        yield return () => ("Heading1", "through a base that sets no level", document =>
        {
            document.AddStyle("Mine", "Normal").Font.Italic = true;
            Add("Heading1", "Mine", _ => { })(document);
        }, OutlineLevel.BodyText);
        yield return () => ("Header", "size", Add("Header", "Normal", style => style.Font.Size = 20), OutlineLevel.BodyText);
        yield return () => ("InvalidStyleName", "size", Add("InvalidStyleName", "Normal", style => style.Font.Size = 20), OutlineLevel.BodyText);
        yield return () => ("InvalidStyleName", "bold", Add("InvalidStyleName", "Normal", style => style.Font.Bold = true), OutlineLevel.BodyText);
        yield return () => ("InvalidStyleName", "not bold in place", document => document.Styles["InvalidStyleName"]!.Font.Bold = false, OutlineLevel.BodyText);
    }

    private static Action<Document> Add(string name, string baseStyle, Action<Style> set) => document =>
    {
        var style = new Style(name, baseStyle);
        set(style);
        document.Styles.Add(style);
    };

    [Test]
    [MethodDataSource(nameof(Redefined))]
    public void AParagraphLooksTheSameAfterWritingAndReading(string name, string how, Action<Document> redefine, OutlineLevel level)
    {
        var text = DdlWriter.WriteToString(ADocument(name, redefine));
        var read = DdlReader.DocumentFromString(text);
        var rewritten = DdlWriter.WriteToString(read);

        var before = FormatOfTheParagraph(ADocument(name, redefine));
        before.OutlineLevel.Should().Be(level, how);
        foreach (var after in new[] { read, DdlReader.DocumentFromString(rewritten) }.Select(FormatOfTheParagraph))
        {
            after.OutlineLevel.Should().Be(level, text);
            after.Font.Size.Should().Be(before.Font.Size);
            after.Font.Bold.Should().Be(before.Font.Bold);
            after.Font.Italic.Should().Be(before.Font.Italic);
            after.Font.Underline.Should().Be(before.Font.Underline);
            after.Font.Color.Should().Be(before.Font.Color);
        }

        DdlWriter.WriteToString(DdlReader.DocumentFromString(rewritten)).Should().Be(rewritten);
    }

    [Test]
    public void WritingAStyleDoesNotChangeIt()
    {
        var document = ADocument("Heading2", Add("Heading2", "Heading1", _ => { }));
        var style = document.Styles["Heading2"]!;

        DdlWriter.WriteToString(document).Should().Be(DdlWriter.WriteToString(document));

        style.IsNull("ParagraphFormat").Should().BeTrue();
        document.Styles["Heading1"]!.ParagraphFormat.OutlineLevel.Should().Be(OutlineLevel.Level1);
        document.Styles["Normal"]!.ParagraphFormat.OutlineLevel.Should().Be(OutlineLevel.BodyText);
        new Document().Styles["Heading2"]!.ParagraphFormat.OutlineLevel.Should().Be(OutlineLevel.Level2);
    }

    [Test]
    [Arguments("Heading1 { Font.Size = 20 }")]
    [Arguments("Heading1 : Normal { Font.Size = 20 }")]
    public void AHeadingWrittenByHandKeepsTheLevelOfTheBuiltInOne(string style)
    {
        var document = DdlReader.DocumentFromString("\\document { \\styles { " + style + " } \\section { \\paragraph [ Style = \"Heading1\" ] { x } } }");

        FormatOfTheParagraph(document).OutlineLevel.Should().Be(OutlineLevel.Level1);
    }

    private static Document ADocument(string style, Action<Document> redefine)
    {
        var document = new Document();
        redefine(document);
        document.AddSection().AddParagraph("text", style);
        return document;
    }

    private static ParagraphFormat FormatOfTheParagraph(Document document)
    {
        var copy = document.Clone();
        new PdfFlattenVisitor().Visit(copy);
        return copy.LastSection.LastParagraph.Format;
    }
}
