using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.IO;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

public class StyleReplacementTests
{
    public static IEnumerable<Func<(string way, Action<Styles, DocumentObject> put)>> WaysIn()
    {
        yield return () => ("IList indexer", (styles, value) => ((IList)styles)[styles.Count - 1] = value);
        yield return () => ("typed indexer", (styles, value) => ((DocumentObjectCollection)styles)[styles.Count - 1] = value);
        yield return () => ("IList.Insert", (styles, value) => ((IList)styles).Insert(styles.Count, value));
        yield return () => ("InsertObject", (styles, value) => styles.InsertObject(styles.Count, value));
        yield return () => ("IList.Add", (styles, value) => ((IList)styles).Add(value));
    }

    [Test]
    [MethodDataSource(nameof(WaysIn))]
    public void SomethingThatIsNotAStyleIsRefusedAsAddRefusesIt(string way, Action<Styles, DocumentObject> put) =>
        IsRefusedAsAddRefusesIt<InvalidOperationException>(way, put, () => new Paragraph());

    [Test]
    [MethodDataSource(nameof(WaysIn))]
    public void ANullIsRefusedAsAddRefusesIt(string way, Action<Styles, DocumentObject> put) =>
        IsRefusedAsAddRefusesIt<ArgumentNullException>(way, put, () => null);

    [Test]
    [MethodDataSource(nameof(WaysIn))]
    public void AStyleBasedOnOneThatIsNotDefinedIsRefusedAsAddRefusesIt(string way, Action<Styles, DocumentObject> put) =>
        IsRefusedAsAddRefusesIt<ArgumentException>(way, put, () => new Style("Mine", "NoSuchStyle"));

    [Test]
    [MethodDataSource(nameof(WaysIn))]
    public void AStyleBasedOnNothingIsRefusedAsAddRefusesIt(string way, Action<Styles, DocumentObject> put) =>
        IsRefusedAsAddRefusesIt<ArgumentException>(way, put, () => new Style("Mine", null));

    [Test]
    public void AStyleBasedOnTheOneItReplacesIsRefused()
    {
        var styles = new Document().Styles;
        styles.AddStyle("Old", "Normal");
        var old = styles["Old"];

        var replacing = () => ((IList)styles)[styles.Count - 1] = new Style("New", "old");

        replacing.Should().Throw<ArgumentException>()
            .WithMessage(Refusal<ArgumentException>(new Document().Styles, new Style("New", "old")));
        styles["Old"].Should().BeSameAs(old);
        styles["New"].Should().BeNull();
    }

    [Test]
    [MethodDataSource(nameof(WaysIn))]
    public void AStyleWhoseBaseIsDefinedIsTaken(string way, Action<Styles, DocumentObject> put)
    {
        var styles = new Document().Styles;
        styles.AddStyle("Old", "Normal");
        var style = new Style("Mine", "Hyperlink");

        put(styles, style);

        styles["Mine"].Should().BeSameAs(style, way);
        style.Document.Should().BeSameAs(styles.Document);
        style.Type.Should().Be(StyleType.Character);
    }

    [Test]
    [Arguments("Normal", "")]
    [Arguments("DefaultParagraphFont", "")]
    [Arguments("Heading1", "Normal")]
    public void AStyleCanBeReplacedByOneOfTheSameNameThroughTheUntypedList(string name, string baseStyle)
    {
        var styles = new Document().Styles;
        var count = styles.Count;
        var style = new Style(name, baseStyle);

        ((IList)styles)[styles.GetIndex(name)] = style;

        styles[name].Should().BeSameAs(style);
        styles.Count.Should().Be(count);
    }

    [Test]
    public void AReplacementTakesTheTypeOfItsBaseAsAnAddedStyleDoes()
    {
        var document = new Document();
        document.AddStyle("Base", "Normal");
        var replacement = document.AddStyle("Mine", "Base").Clone();
        document.AddStyle("Base", "Hyperlink");

        ((IList)document.Styles)[document.Styles.GetIndex("Mine")] = replacement;

        replacement.Type.Should().Be(StyleType.Character);
    }

    [Test]
    public void ADocumentWithAReplacedStyleIsClonedAndReadBackFromMdddl()
    {
        var document = new Document();
        document.AddStyle("Old", "Normal");
        ((IList)document.Styles)[document.Styles.Count - 1] = new Style("Mine", "Heading1");

        document.Clone().Styles["Mine"].BaseStyle.Should().Be("Heading1");
        document.Styles.Clone()["Mine"].BaseStyle.Should().Be("Heading1");
        DdlReader.DocumentFromString(DdlWriter.WriteToString(document))
            .Styles["Mine"].BaseStyle.Should().Be("Heading1");
    }

    [Test]
    [Arguments("add")]
    [Arguments("insert")]
    [Arguments("replace")]
    public void AStyleOfAnotherDocumentKeepsItsType(string way)
    {
        var source = new Document();
        source.AddStyle("Base", "Normal");
        source.AddStyle("Body", "Base");
        var body = source.Styles["Body"];
        var target = new Document();
        target.AddStyle("Base", "Hyperlink");
        target.AddStyle("Body", "Base");

        try
        {
            if (way == "add")
                target.Styles.Add(body);
            else if (way == "insert")
                target.Styles.InsertObject(target.Styles.Count, body);
            else
                ((IList)target.Styles)[target.Styles.Count - 1] = body;
        }
        catch (ArgumentException)
        {
            way.Should().NotBe("add");
        }

        body.Type.Should().Be(StyleType.Paragraph);
        target.Styles["Body"].Type.Should().Be(StyleType.Character);
        target.Styles.Cast<object>().Should().NotContain(body);
    }

    private static void IsRefusedAsAddRefusesIt<TException>(
        string way, Action<Styles, DocumentObject> put, Func<DocumentObject> value)
        where TException : Exception
    {
        var styles = new Document().Styles;
        var before = styles.Cast<Style>().ToArray();
        var refused = value();

        var putting = () => put(styles, refused);

        putting.Should().ThrowExactly<TException>(way)
            .WithMessage(Refusal<TException>(new Document().Styles, value()));
        styles.Cast<object>().Should().Equal(before);
        refused?.Document.Should().BeNull();
        styles["NoSuchStyle"].Should().BeNull();
    }

    private static string Refusal<TException>(Styles styles, DocumentObject value) where TException : Exception =>
        styles.Invoking(all => all.Add(value)).Should().ThrowExactly<TException>().Which.Message;
}
