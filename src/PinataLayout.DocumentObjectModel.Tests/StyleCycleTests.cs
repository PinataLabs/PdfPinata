using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.DocumentObjectModel.Visitors;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   A style whose chain of base styles leads back to itself is refused, whichever way it arrives.
/// </summary>
/// <remarks>
///   No test here flattens a document that holds a cycle: that overflows the stack and ends the
///   test host, which shows as a short run and not as a failure.
/// </remarks>
public class StyleCycleTests
{
    [Test]
    [Arguments("A", "A")]
    [Arguments("a", "A")]
    [Arguments("A", "B")]
    [Arguments("A", "c")]
    [Arguments("Heading1", "Heading3")]
    [Arguments("Normal", "Heading1")]
    public void AStyleThatLeadsBackToItselfIsRefusedByEveryWayIn(string name, string baseStyle)
    {
        IsRefused((styles, _) => styles.AddStyle(name, baseStyle));
        IsRefused((styles, _) => styles.Add(new Style(name, baseStyle)));
        IsRefused((styles, index) => ((IList)styles)[index] = new Style(name, baseStyle));
        IsRefused((styles, index) => ((DocumentObjectCollection)styles)[index] = new Style(name, baseStyle));
        IsRefused((styles, index) => styles.InsertObject(index, new Style(name, baseStyle)));

        void IsRefused(Action<Styles, int> put)
        {
            var document = DocumentWithAChain();
            var styles = document.Styles;
            var before = styles.Cast<Style>().ToArray();
            var bases = before.Select(style => style.BaseStyle).ToArray();

            var putting = () => put(styles, styles.GetIndex(name));

            putting.Should().ThrowExactly<ArgumentException>()
                .WithMessage($"Base style '{baseStyle}' leads to a circular dependency.");
            styles.Cast<Style>().Should().Equal(before);
            before.Select(style => style.BaseStyle).Should().Equal(bases);
            styles["A"].Font.Size.Point.Should().Be(17);
            new PdfFlattenVisitor().Visit(document);
        }
    }

    [Test]
    public void AStyleIsRefusedWhenAStyleLeftWithoutItsBaseWouldLeadBackToIt()
    {
        var styles = DocumentWithAChain().Styles;
        styles.RemoveObjectAt(styles.GetIndex("A"));

        styles.Invoking(all => all.AddStyle("A", "B")).Should().ThrowExactly<ArgumentException>()
            .WithMessage("*circular dependency*");
        styles["A"].Should().BeNull();
    }

    [Test, Timeout(30_000)]
    [Arguments("Normal")]
    [Arguments("DefaultParagraphFont")]
    public async Task ARootStyleThatWasRemovedIsNotAddedOnItself(string name)
    {
        await Interruptibly.Run(() =>
        {
            var styles = new Document().Styles;
            styles.RemoveObjectAt(styles.GetIndex(name));

            styles.Invoking(all => all.Add(new Style(name, name))).Should().ThrowExactly<ArgumentException>()
                .WithMessage("*circular dependency*");
            styles.Add(new Style(name, ""));
            styles.AddStyle("X", name).BaseStyle.Should().Be(name);
        });
    }

    [Test]
    public void AStyleCanBeRedefinedOnABaseThatMakesNoCycle()
    {
        var document = DocumentWithAChain();

        document.AddStyle("Heading2", "Normal");
        document.AddStyle("B", "Heading3");
        new PdfFlattenVisitor().Visit(document);

        document.Styles["Heading2"].BaseStyle.Should().Be("Normal");
        document.Styles["C"].GetBaseStyle().GetBaseStyle().Name.Should().Be("Heading3");
    }

    [Test]
    public void TheBaseStyleSetterAndMdddlRefuseACycleWithTheSameMessage()
    {
        const string message = "Base style 'C' leads to a circular dependency.";
        var document = DocumentWithAChain();

        document.Invoking(doc => doc.Styles["A"].BaseStyle = "C").Should().ThrowExactly<ArgumentException>()
            .WithMessage(message);
        var reading = () => DdlReader.DocumentFromString(
            "\\document { \\styles { A : Normal {} B : A {} C : B {} A : C {} } \\section {} }");
        reading.Should().ThrowExactly<ArgumentException>().WithMessage(message);
    }

    /// <summary>C is based on B, and that on A.</summary>
    private static Document DocumentWithAChain()
    {
        var document = new Document();
        document.AddStyle("A", "Normal").Font.Size = 17;
        document.AddStyle("B", "A");
        document.AddStyle("C", "B");
        document.AddSection().AddParagraph("text", "C");
        return document;
    }
}
