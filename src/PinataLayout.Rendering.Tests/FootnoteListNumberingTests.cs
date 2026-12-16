using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class FootnoteListNumberingTests
{
    private static readonly string ThreeLines = string.Join(" ", Enumerable.Repeat("Item words", 30));

    private static Document ItemsWithListsInFootnotes(bool numbered, bool widowControl, bool keepTogether)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal].Font.Name = "Arial";
        document.Styles[StyleNames.Normal].Font.Size = 11;
        var section = document.AddSection();

        for (var index = 0; index < 30; index++)
        {
            var item = section.AddParagraph(ThreeLines);
            item.Format.ListInfo.ListType = ListType.NumberList1;
            item.Format.WidowControl = widowControl;
            item.Format.KeepTogether = keepTogether;
            if (index % 3 != 0)
                continue;

            var footnote = item.AddFootnote();
            foreach (var text in new[] { "fnA", "fnB" })
            {
                var line = footnote.AddParagraph(text);
                if (numbered)
                    line.Format.ListInfo.ListType = ListType.NumberList1;
            }
        }

        return document;
    }

    private static double RuleY(PdfPage page) =>
        StrokedLines.Of(page).Where(line => line is { IsHorizontal: true, Width: <= 1 })
            .Select(line => line.Y1).DefaultIfEmpty(double.MinValue).First();

    private static List<List<IReadOnlyList<int>>> BodyOf(PdfDocument pdf) =>
        pdf.Pages.Cast<PdfPage>()
            .Select(page => Glyphs.PlacedOn(page).Where(placed => placed.Y > RuleY(page)).Select(placed => placed.Run).ToList())
            .ToList();

    private static List<IReadOnlyList<int>> FootnotesOf(PdfDocument pdf) =>
        pdf.Pages.Cast<PdfPage>()
            .SelectMany(page => Glyphs.PlacedOn(page).Where(placed => placed.Y < RuleY(page)).Select(placed => placed.Run))
            .ToList();

    private static IReadOnlyList<int> LabelOf(int item)
    {
        var document = new Document();
        var section = document.AddSection();
        for (var index = 0; index < item; index++)
            section.AddParagraph("Item").Format.ListInfo.ListType = ListType.NumberList1;
        return Glyphs.RunsOn(Rendered.Of(document).Pages[0])[2 * (item - 1)];
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [Arguments(false, true)]
    public void AListInAFootnoteLeavesTheBodysNumberingAlone(bool widowControl, bool keepTogether)
    {
        var plain = Rendered.Of(ItemsWithListsInFootnotes(numbered: false, widowControl, keepTogether));
        var numbered = Rendered.Of(ItemsWithListsInFootnotes(numbered: true, widowControl, keepTogether));

        numbered.PageCount.Should().BeGreaterThan(2);
        BodyOf(numbered).Should().BeEquivalentTo(BodyOf(plain), options => options.WithStrictOrdering(),
            "a list in a footnote is numbered on its own, so the body's items are numbered as they are without one");
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public void EveryFootnotesListIsNumberedFromTheStart(bool widowControl, bool keepTogether)
    {
        var pdf = Rendered.Of(ItemsWithListsInFootnotes(numbered: true, widowControl, keepTogether));

        var notes = FootnotesOf(pdf);
        var first = Glyphs.For("fnA");
        var second = Glyphs.For("fnB");
        var firsts = Enumerable.Range(1, notes.Count - 1).Where(index => notes[index].SequenceEqual(first)).ToList();
        firsts.Should().HaveCount(10, "every third of the thirty items carries a footnote");
        foreach (var index in firsts)
        {
            notes[index - 1].Should().Equal(LabelOf(1), "each footnote's list starts at 1.");
            notes[index + 1].Should().Equal(LabelOf(2));
            notes[index + 2].Should().Equal(second);
        }
    }
}
