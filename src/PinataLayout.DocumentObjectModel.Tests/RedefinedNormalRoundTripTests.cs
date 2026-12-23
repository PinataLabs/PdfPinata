using System;
using System.Collections;
using System.Collections.Generic;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.IO;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   A Normal redefined in code is written to MDDDL as one changed in place is, so that the reader,
///   which allows Normal no base style, takes it back.
/// </summary>
public class RedefinedNormalRoundTripTests
{
    public static IEnumerable<Func<(string way, Func<Styles, Style> redefine)>> Ways()
    {
        foreach (var name in new[] { "Normal", "normal" })
        {
            foreach (var baseStyle in new[] { "", null, "DefaultParagraphFont", "Hyperlink" })
            {
                var given = $"{name} : {baseStyle ?? "null"}";
                yield return () => ("Add " + given, styles =>
                {
                    styles.Add(new Style(name, baseStyle));
                    return styles.Normal;
                });
                yield return () => ("Add a set " + given, styles =>
                {
                    var style = new Style(name, baseStyle);
                    Change(style);
                    styles.Add(style);
                    return styles.Normal;
                });
                yield return () => ("indexer " + given, styles =>
                {
                    ((IList)styles)[styles.GetIndex("Normal")] = new Style(name, baseStyle);
                    return styles.Normal;
                });
            }

            yield return () => ("AddStyle " + name, styles => styles.AddStyle(name, "DefaultParagraphFont"));
        }
    }

    [Test]
    [MethodDataSource(nameof(Ways))]
    public void ARedefinedNormalIsWrittenAsOneChangedInPlaceAndReadsBack(string way, Func<Styles, Style> redefine)
    {
        var inPlace = DdlWriter.WriteToString(DocumentWith(styles => styles.Normal));

        var written = DdlWriter.WriteToString(DocumentWith(redefine));
        var read = DdlReader.DocumentFromString(written);

        written.Replace("normal", "Normal").Should().Be(inPlace, way);
        DdlWriter.WriteToString(read).Should().Be(inPlace);

        var normal = read.Styles.Normal;
        normal.Font.Name.Should().Be("Arial");
        normal.Font.Size.Point.Should().Be(12);
        normal.Font.Bold.Should().BeTrue();
        normal.Font.Italic.Should().BeFalse();
        normal.ParagraphFormat.Alignment.Should().Be(ParagraphAlignment.Justify);
        normal.ParagraphFormat.SpaceAfter.Point.Should().Be(6);
        normal.ParagraphFormat.WidowControl.Should().BeFalse();
        normal.ParagraphFormat.LineSpacingRule.Should().Be(LineSpacingRule.Single);

        var based = read.Styles["Quiet"];
        based.BaseStyle.Should().BeEquivalentTo("Normal");
        based.Font.Italic.Should().BeTrue();
        based.Font.Size.Point.Should().Be(8);
        based.ParagraphFormat.LeftIndent.Point.Should().Be(20);
        read.Styles["Heading1"].Font.Size.Point.Should().Be(16);
    }

    [Test]
    public void OnlyWhatDiffersFromTheBuiltInNormalIsWritten()
    {
        var document = new Document();
        document.Styles.Add(new Style("Normal", "")
        {
            Font = { Size = 10, Italic = true },
            ParagraphFormat = { WidowControl = true, SpaceBefore = 3 }
        });

        var written = DdlWriter.WriteToString(document);

        written.Should().Contain("Italic = true").And.Contain("SpaceBefore = 3");
        written.Should().NotContain("Size =").And.NotContain("WidowControl").And.NotContain("Alignment");
    }

    [Test]
    public void ANormalRedefinedToSetNothingIsWrittenAsTheBuiltInOne()
    {
        var document = new Document();
        document.Styles.Add(new Style("Normal", "DefaultParagraphFont"));

        DdlWriter.WriteToString(document).Should().Be(DdlWriter.WriteToString(new Document()));
    }

    [Test]
    public void ARedefinedNormalIsABuiltInStyleWithNoBase()
    {
        var document = new Document();

        var normal = document.AddStyle("Normal", "DefaultParagraphFont");

        normal.BuildIn.Should().BeTrue();
        normal.BaseStyle.Should().BeEmpty();
    }

    private static Document DocumentWith(Func<Styles, Style> normalOf)
    {
        var document = new Document();
        Change(normalOf(document.Styles));

        var based = document.AddStyle("Quiet", "Normal");
        based.Font.Size = 8;
        based.Font.Italic = true;
        based.ParagraphFormat.LeftIndent = 20;
        document.Styles["Heading1"].Font.Size = 16;
        document.AddSection().AddParagraph("text", "Quiet");
        return document;
    }

    private static void Change(Style normal)
    {
        normal.Font.Name = "Arial";
        normal.Font.Size = 12;
        normal.Font.Bold = true;
        normal.ParagraphFormat.Alignment = ParagraphAlignment.Justify;
        normal.ParagraphFormat.SpaceAfter = 6;
        normal.ParagraphFormat.WidowControl = false;
    }
}
