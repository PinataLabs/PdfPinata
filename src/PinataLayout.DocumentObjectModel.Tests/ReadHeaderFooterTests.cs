using System;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.IO;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   Reading a header or footer builds an empty one, which counts as none until it is given
///   something. One the caller assigns counts even when it is empty.
/// </summary>
public class ReadHeaderFooterTests
{
    [Test]
    [MatrixDataSource]
    public void AHeaderOrFooterThatWasOnlyReadIsNotThere(
        [Matrix(true, false)] bool header, [Matrix] HeaderFooterIndex slot)
    {
        var section = new Document().AddSection();
        var slots = header ? section.Headers : section.Footers;

        Read(slots, slot);

        slots.HasHeaderFooter(slot).Should().BeFalse();
        DdlWriter.WriteToString(section).Should().NotContain("header").And.NotContain("footer");
    }

    [Test]
    public void ReadingEverythingInAHeaderDoesNotMakeItThere()
    {
        var headers = new Document().AddSection().Headers;

        var header = headers.Primary;
        _ = header.Elements.Count;
        _ = header.Style;
        _ = header.Comment;
        _ = header.Format.Font.Color;
        _ = header.Format.Borders.Left.Color;
        _ = header.Format.Shading.Color;
        _ = header.Format.TabStops.Count;
        _ = header.Format.ListInfo.ListType;

        headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeFalse();
    }

    [Test]
    public void AHeaderReadByNameIsNotThere()
    {
        var section = new Document().AddSection();

        section.GetValue("Headers.Primary").Should().BeOfType<HeaderFooter>();

        section.Headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeFalse();
    }

    [Test]
    [MatrixDataSource]
    public void AnEmptyHeaderOrFooterThatWasAssignedIsThereAndStaysThereThroughMdddl(
        [Matrix(true, false)] bool header, [Matrix] HeaderFooterIndex slot)
    {
        var document = new Document();
        var slots = SlotsOf(document.AddSection(), header);

        Assign(slots, slot, new HeaderFooter());

        slots.HasHeaderFooter(slot).Should().BeTrue();
        SlotsOf(Reread(document).LastSection, header).HasHeaderFooter(slot).Should().BeTrue();
    }

    [Test]
    public void AnEmptyHeaderAssignedByNameIsThere()
    {
        var headers = new Document().AddSection().Headers;

        headers.SetValue("Primary", new HeaderFooter());

        headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeTrue();
    }

    [Test]
    public void ACopyOfAHeaderThatWasOnlyReadIsThereOnceItIsAssigned()
    {
        var document = new Document();
        var copy = document.AddSection().Headers.Primary.Clone();
        var headers = document.AddSection().Headers;

        headers.Primary = copy;

        headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeTrue();
    }

    [Test]
    [Arguments("an empty paragraph")]
    [Arguments("a format")]
    [Arguments("a style")]
    [Arguments("a comment")]
    public void AHeaderGivenOneThingIsThereAndStaysThereThroughMdddl(string given)
    {
        var document = new Document();
        var headers = document.AddSection().Headers;

        switch (given)
        {
            case "an empty paragraph": headers.Primary.AddParagraph(); break;
            case "a format": headers.Primary.Format.SpaceBefore = Unit.FromPoint(6); break;
            case "a style": headers.Primary.Style = "Header"; break;
            case "a comment": headers.Primary.Comment = "none here"; break;
            default: throw new ArgumentOutOfRangeException(nameof(given));
        }

        headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeTrue();
        Reread(document).LastSection.Headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeTrue();
    }

    [Test]
    public void AHeaderThatWasFilledAndThenEmptiedIsNotThere()
    {
        var headers = new Document().AddSection().Headers;
        headers.Primary.AddParagraph("Head");

        headers.Primary.Elements.Clear();

        headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeFalse();
    }

    [Test]
    public void AnAssignedEmptyHeaderThatIsSetToNullIsNotThere()
    {
        var headers = new Document().AddSection().Headers;
        headers.Primary = new HeaderFooter();

        headers.SetNull("Primary");

        headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeFalse();
    }

    [Test]
    public void ACopyOfASectionOrADocumentTellsTheTwoApartAsTheOriginalDoes()
    {
        var document = new Document();
        var section = document.AddSection();
        _ = section.Headers.Primary;
        section.Footers.Primary = new HeaderFooter();

        foreach (var copy in new[] { section.Clone(), document.Clone().LastSection })
        {
            copy.Headers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeFalse();
            copy.Footers.HasHeaderFooter(HeaderFooterIndex.Primary).Should().BeTrue();
        }
    }

    private static Document Reread(Document document) =>
        DdlReader.DocumentFromString(DdlWriter.WriteToString(document));

    private static HeadersFooters SlotsOf(Section section, bool header) =>
        header ? section.Headers : section.Footers;

    private static HeaderFooter Read(HeadersFooters slots, HeaderFooterIndex slot) => slot switch
    {
        HeaderFooterIndex.Primary => slots.Primary,
        HeaderFooterIndex.FirstPage => slots.FirstPage,
        HeaderFooterIndex.EvenPage => slots.EvenPage,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    private static void Assign(HeadersFooters slots, HeaderFooterIndex slot, HeaderFooter value)
    {
        switch (slot)
        {
            case HeaderFooterIndex.Primary: slots.Primary = value; break;
            case HeaderFooterIndex.FirstPage: slots.FirstPage = value; break;
            case HeaderFooterIndex.EvenPage: slots.EvenPage = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }
}
