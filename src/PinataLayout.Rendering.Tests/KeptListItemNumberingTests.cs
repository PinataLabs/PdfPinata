using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class KeptListItemNumberingTests
{
    private const int Items = 40;

    private static Document NewDocument()
    {
        var document = new Document();
        document.Styles[StyleNames.Normal].Font.Name = "Arial";
        document.Styles[StyleNames.Normal].Font.Size = 11;
        return document;
    }

    private static string Words(int index) => string.Join(" ", Enumerable.Repeat("Item words", (index % 5 + 1) * 10));

    private static Document KeptItems(bool widowControl, bool footnotes)
    {
        var document = NewDocument();
        var section = document.AddSection();
        for (var index = 0; index < Items; index++)
        {
            var item = section.AddParagraph($"Body{index:00} " + Words(index));
            item.Format.ListInfo.ListType = ListType.NumberList1;
            item.Format.WidowControl = widowControl;
            item.Format.KeepWithNext = index % 3 == 0;
            item.Format.KeepTogether = true;
            if (footnotes && index % 2 == 1)
            {
                var footnote = item.AddFootnote();
                for (var line = 0; line < index % 7 + 1; line++)
                    footnote.AddParagraph($"fn{index:00}x{line} " + Words(index % 3));
            }
        }

        return document;
    }

    private static List<IReadOnlyList<int>> LabelsOneTo(int count)
    {
        var document = NewDocument();
        var section = document.AddSection();
        for (var index = 0; index < count; index++)
            section.AddParagraph("Item").Format.ListInfo.ListType = ListType.NumberList1;

        var runs = Glyphs.RunsOn(Rendered.Of(document).Pages[0]);
        return Enumerable.Range(0, count).Select(index => runs[2 * index]).ToList();
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [Arguments(false, true)]
    public void KeptItemsAreNumberedInTheOrderTheyAreWritten(bool widowControl, bool footnotes)
    {
        var pdf = Rendered.Of(KeptItems(widowControl, footnotes));
        var runs = pdf.Pages.Cast<PdfPage>().SelectMany(Glyphs.RunsOn).ToList();
        var labels = LabelsOneTo(Items);

        pdf.PageCount.Should().BeGreaterThan(2);
        for (var index = 0; index < Items; index++)
        {
            var body = Glyphs.For($"Body{index:00}");
            var at = runs.FindIndex(run => run.SequenceEqual(body));
            at.Should().BePositive();
            runs[at - 1].Should().Equal(labels[index],
                $"item {index + 1} is labelled by its place in the list, however often layout tried to place it");
        }
    }
}
