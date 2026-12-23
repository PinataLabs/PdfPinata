using System;
using System.Collections;
using System.Collections.Generic;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.Visitors;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   The two root styles have no base to take a type from, so a redefined one keeps the type its
///   name stands for.
/// </summary>
public class RedefinedRootStyleTests
{
    public static IEnumerable<Func<(string way, Action<Styles, Style> redefine)>> Ways()
    {
        yield return () => ("Add", (styles, style) => styles.Add(style));
        yield return () => ("indexer", (styles, style) => ((IList)styles)[styles.GetIndex(style.Name)] = style);
    }

    [Test]
    [MethodDataSource(nameof(Ways))]
    public void ARedefinedNormalIsAParagraphStyle(string way, Action<Styles, Style> redefine)
    {
        foreach (var (name, baseStyle) in new[] { ("Normal", ""), ("NORMAL", null), ("Normal", "DefaultParagraphFont") })
        {
            var document = new Document();

            redefine(document.Styles, new Style(name, baseStyle) { Font = { Name = "Arial", Size = 12 } });
            var based = document.AddStyle("X", "Normal");
            document.AddSection().AddParagraph("text", "X");
            new PdfFlattenVisitor().Visit(document);

            document.Styles["Normal"].Type.Should().Be(StyleType.Paragraph, "{0} by {1}", name, way);
            based.Type.Should().Be(StyleType.Paragraph);
            document.LastSection.LastParagraph.Format.Font.Size.Point.Should().Be(12);
        }
    }

    [Test]
    [MethodDataSource(nameof(Ways))]
    public void ARedefinedDefaultParagraphFontIsACharacterStyle(string way, Action<Styles, Style> redefine)
    {
        foreach (var (name, baseStyle) in new[] { ("DefaultParagraphFont", ""), ("defaultparagraphfont", null), ("DefaultParagraphFont", "Normal") })
        {
            var document = new Document();

            redefine(document.Styles, new Style(name, baseStyle));

            document.Styles["DefaultParagraphFont"].Type.Should().Be(StyleType.Character, "{0} by {1}", name, way);
            document.AddStyle("X", "DefaultParagraphFont").Type.Should().Be(StyleType.Character);
            document.AddStyle("Y", "X").Type.Should().Be(StyleType.Character);
        }
    }

    [Test]
    [MethodDataSource(nameof(Ways))]
    public void ARedefinedNormalKeepsWhatItSetsAndTakesTheRestFromTheBuiltInOne(string way, Action<Styles, Style> redefine)
    {
        var document = new Document();
        redefine(document.Styles, new Style("Normal", "")
        {
            Font = { Size = 30, Italic = true },
            ParagraphFormat = { SpaceAfter = 7, Alignment = ParagraphAlignment.Right }
        });

        redefine(document.Styles, new Style("normal", "") { Font = { Bold = true }, ParagraphFormat = { WidowControl = false } });

        var normal = document.Styles.Normal;
        normal.Font.Bold.Should().BeTrue(way);
        normal.ParagraphFormat.WidowControl.Should().BeFalse();
        var builtIn = new Document().Styles.Normal;
        builtIn.Font.Bold = true;
        builtIn.ParagraphFormat.WidowControl = false;
        normal.ParagraphFormat.Should().BeEquivalentTo(builtIn.ParagraphFormat, options => options
            .Including(format => format.Font.Name).Including(format => format.Font.Size)
            .Including(format => format.Font.Bold).Including(format => format.Font.Italic)
            .Including(format => format.Font.Color).Including(format => format.Font.Underline)
            .Including(format => format.Alignment).Including(format => format.SpaceAfter)
            .Including(format => format.LineSpacing).Including(format => format.LineSpacingRule)
            .Including(format => format.OutlineLevel).Including(format => format.WidowControl));
        normal.IsNull("ParagraphFormat.LeftIndent").Should().BeFalse();
    }

    [Test]
    public void AddingANormalLeavesTheStyleItWasGivenAsItWas()
    {
        var given = new Style("Normal", "") { Font = { Bold = true } };

        new Document().Styles.Add(given);

        given.IsNull("Font.Size").Should().BeTrue();
        given.IsNull("Font.Name").Should().BeTrue();
    }

    [Test]
    public void ANormalAddedAfterTheBuiltInOneWasRemovedIsFilledInToo()
    {
        var styles = new Document().Styles;
        styles.RemoveObjectAt(styles.GetIndex("Normal"));
        styles.Add(new Style("Normal", ""));
        styles.Normal.Font.Size.Point.Should().Be(10);

        styles.RemoveObjectAt(styles.GetIndex("Normal"));
        styles.InsertObject(1, new Style("Normal", ""));
        styles.Normal.Font.Size.Point.Should().Be(10);
    }

    [Test]
    [MethodDataSource(nameof(Ways))]
    public void ARootStyleOfAnotherDocumentIsNotChanged(string way, Action<Styles, Style> redefine)
    {
        var source = new Document().Styles;
        var normal = source["Normal"];
        normal.ParagraphFormat = new ParagraphFormat { Font = { Bold = true } };
        var target = new Document().Styles;

        try
        {
            redefine(target, normal);
        }
        catch (ArgumentException)
        {
            way.Should().Be("indexer");
        }

        normal.Type.Should().Be(StyleType.Paragraph);
        source["Normal"].Should().BeSameAs(normal);
        normal.IsNull("Font.Size").Should().BeTrue();
        target["Normal"].Should().NotBeSameAs(normal);
        target["Normal"].Type.Should().Be(StyleType.Paragraph);
    }
}
