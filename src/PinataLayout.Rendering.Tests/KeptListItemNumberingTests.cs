using System;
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

    private static string Body(int index) => $"Body{index:00}";

    private static string Cell(int index) => $"Cell{index:000}";

    private static Document KeptItems(bool widowControl, Func<int, bool> keepWithNext, bool footnotes = false,
        Func<int, bool> restarts = null, Func<int, bool> tableAfter = null)
    {
        var document = NewDocument();
        var section = document.AddSection();
        var cells = 0;
        for (var index = 0; index < Items; index++)
        {
            var item = section.AddParagraph($"{Body(index)} " + Words(index));
            item.Format.ListInfo.ListType = ListType.NumberList1;
            item.Format.WidowControl = widowControl;
            item.Format.KeepWithNext = keepWithNext(index);
            item.Format.KeepTogether = true;
            if (restarts?.Invoke(index) == true)
                item.Format.ListInfo.ContinuePreviousList = false;
            if (footnotes && index % 2 == 1)
            {
                var footnote = item.AddFootnote();
                for (var line = 0; line < index % 7 + 1; line++)
                    footnote.AddParagraph($"fn{index:00}x{line} " + Words(index % 3));
            }

            if (tableAfter?.Invoke(index) == true)
            {
                var table = section.AddTable();
                table.AddColumn("6cm");
                table.AddColumn("6cm");
                table.Format.KeepWithNext = true;
                for (var row = 0; row < 2; row++)
                {
                    var cellsOfRow = table.AddRow().Cells;
                    for (var column = 0; column < 2; column++)
                        cellsOfRow[column].AddParagraph($"{Cell(cells++)} " + Words(0)).Format.ListInfo.ListType = ListType.NumberList2;
                }
            }
        }

        return document;
    }

    private static List<IReadOnlyList<int>> LabelsOneTo(int count, ListType listType = ListType.NumberList1)
    {
        var document = NewDocument();
        var section = document.AddSection();
        for (var index = 0; index < count; index++)
            section.AddParagraph("Item").Format.ListInfo.ListType = listType;

        var runs = Glyphs.RunsOn(Rendered.Of(document).Pages[0]);
        return Enumerable.Range(0, count).Select(index => runs[2 * index]).ToList();
    }

    private static void EachIsLabelled(PdfDocument pdf, Func<int, string> text, IReadOnlyList<int> numbers,
        ListType listType = ListType.NumberList1)
    {
        var runs = pdf.Pages.Cast<PdfPage>().SelectMany(Glyphs.RunsOn).ToList();
        var labels = LabelsOneTo(numbers.Max(), listType);
        for (var index = 0; index < numbers.Count; index++)
        {
            var paragraph = Glyphs.For(text(index));
            var at = runs.FindIndex(run => run.SequenceEqual(paragraph));
            at.Should().BePositive();
            runs[at - 1].Should().Equal(labels[numbers[index] - 1],
                $"{text(index)} is labelled {numbers[index]} by its place in the list, however often layout tried to place it");
        }
    }

    private static int[] OneTo(int count) => Enumerable.Range(1, count).ToArray();

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [Arguments(false, true)]
    public void KeptItemsAreNumberedInTheOrderTheyAreWritten(bool widowControl, bool footnotes)
    {
        var pdf = Rendered.Of(KeptItems(widowControl, index => index % 3 == 0, footnotes));

        pdf.PageCount.Should().BeGreaterThan(2);
        EachIsLabelled(pdf, Body, OneTo(Items));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ItemsKeptInChainsAreNumberedInTheOrderTheyAreWritten(bool widowControl)
    {
        var pdf = Rendered.Of(KeptItems(widowControl, index => index % 4 < 2));

        pdf.PageCount.Should().BeGreaterThan(2);
        EachIsLabelled(pdf, Body, OneTo(Items));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ItemsEachKeptWithTheNextAreNumberedInTheOrderTheyAreWritten(bool widowControl)
    {
        var pdf = Rendered.Of(KeptItems(widowControl, _ => true));

        pdf.PageCount.Should().BeGreaterThan(2);
        EachIsLabelled(pdf, Body, OneTo(Items));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AListRestartedInsideAKeptChainStartsAgainAtOne(bool widowControl)
    {
        static bool Restarts(int index) => index is 20 or 31;
        var pdf = Rendered.Of(KeptItems(widowControl, index => index % 3 == 0 || index is 19 or 30, restarts: Restarts));

        var numbers = new int[Items];
        for (var index = 0; index < Items; index++)
            numbers[index] = index == 0 || Restarts(index) ? 1 : numbers[index - 1] + 1;
        pdf.PageCount.Should().BeGreaterThan(2);
        EachIsLabelled(pdf, Body, numbers);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void NumberedCellsAfterAKeptItemAreNumberedInTheOrderTheyAreWritten(bool widowControl)
    {
        static bool TableAfter(int index) => index % 3 == 0;
        var pdf = Rendered.Of(KeptItems(widowControl, TableAfter, tableAfter: TableAfter));

        pdf.PageCount.Should().BeGreaterThan(2);
        EachIsLabelled(pdf, Body, OneTo(Items));
        EachIsLabelled(pdf, Cell, OneTo(Enumerable.Range(0, Items).Count(TableAfter) * 4), ListType.NumberList2);
    }
}
