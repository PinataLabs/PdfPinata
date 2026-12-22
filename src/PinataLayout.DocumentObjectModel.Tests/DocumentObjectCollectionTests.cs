using System;
using System.Collections;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.Tables;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   <see cref="DocumentObjectCollection"/> is what every list in the DOM is — a section's
///   elements, a table's rows, a paragraph's content. It is an <see cref="IList"/> as well as a
///   typed collection, and the untyped half is the one nothing in the library calls: it is there
///   for a caller binding the DOM to something that wants an <c>IList</c>.
/// </summary>
public class DocumentObjectCollectionTests
{
    private static DocumentElements AnEmptyCollection() => new Document().AddSection().Elements;

    private static DocumentElements ACollectionOf(params string[] paragraphs)
    {
        var section = new Document().AddSection();
        foreach (var text in paragraphs)
            section.AddParagraph(text);
        return section.Elements;
    }

    // ----- the typed half ---------------------------------------------------------------------------

    [Test]
    public void AnEmptyCollectionHasNeitherAFirstNorALastObject()
    {
        var elements = AnEmptyCollection();

        elements.Count.Should().Be(0);
        elements.First.Should().BeNull();
        elements.LastObject.Should().BeNull();
        elements.IsNull().Should().BeTrue();
    }

    [Test]
    public void ACollectionAnswersItsFirstAndLastObject()
    {
        var elements = ACollectionOf("one", "two", "three");

        ((Paragraph)elements.First).Elements.Count.Should().Be(1);
        elements.First.Should().BeSameAs(elements[0]);
        elements.LastObject.Should().BeSameAs(elements[2]);
        elements.IsNull().Should().BeFalse();
    }

    [Test]
    public void AnObjectCanBeReplacedByIndexThroughTheUntypedList()
    {
        var elements = ACollectionOf("one", "two");
        var replacement = new Paragraph();

        ((DocumentObjectCollection)elements)[1] = replacement;

        elements[1].Should().BeSameAs(replacement);
    }

    [Test]
    public void ACollectionIsClonedWithEverythingInIt()
    {
        var elements = ACollectionOf("one", "two");

        var clone = elements.Clone();
        clone.RemoveObjectAt(0);

        clone.Count.Should().Be(1);
        elements.Count.Should().Be(2, "the clone is a copy, not a view");
        clone[0].Should().NotBeSameAs(elements[1], "and everything in it is a copy too");
    }

    [Test]
    public void ACollectionOfEmptyObjectsIsItselfEmpty()
    {
        var section = new Document().AddSection();
        section.Elements.Add(new Paragraph());

        section.Elements.IsNull().Should().BeTrue("a paragraph with nothing in it says nothing");
    }

    // ----- the untyped half -------------------------------------------------------------------------

    [Test]
    public void TheCollectionDescribesItselfAsAWritableListOfNoFixedSize()
    {
        IList list = AnEmptyCollection();
        ICollection collection = AnEmptyCollection();

        list.IsReadOnly.Should().BeFalse();
        list.IsFixedSize.Should().BeFalse();
        collection.IsSynchronized.Should().BeFalse();
        collection.SyncRoot.Should().BeNull();
    }

    [Test]
    public void TheUntypedListAddsFindsAndRemovesTheSameObjects()
    {
        IList list = AnEmptyCollection();
        var first = new Paragraph();
        var second = new Paragraph();

        list.Add(first).Should().Be(0);
        list.Insert(0, second);

        list.Contains(first).Should().BeTrue();
        list.IndexOf(first).Should().Be(1);
        list[0].Should().BeSameAs(second);

        list.Remove(second);

        list.Count.Should().Be(1);
        list.Contains(second).Should().BeFalse();
    }

    // The untyped members go through the typed ones, so an object reaching the collection through
    // an IList belongs to it exactly as one added directly does, and a collection that does more
    // on Add or InsertObject - Rows giving a row its cells, Styles checking a style - does it here
    // too. They used to go straight at the list underneath and did none of it.

    [Test]
    public void AnObjectAddedThroughTheUntypedListBelongsToTheCollection()
    {
        var elements = AnEmptyCollection();
        var paragraph = new Paragraph();

        ((IList)elements).Add(paragraph);

        paragraph.Document.Should().BeSameAs(elements.Document, "it hangs from the collection");
    }

    [Test]
    public void AnObjectInsertedThroughTheUntypedListBelongsToTheCollection()
    {
        var elements = ACollectionOf("one");
        var paragraph = new Paragraph();

        ((IList)elements).Insert(0, paragraph);

        paragraph.Document.Should().BeSameAs(elements.Document, "it hangs from the collection");
        elements[0].Should().BeSameAs(paragraph);
    }

    [Test]
    public void AnObjectSetByIndexThroughTheUntypedListBelongsToTheCollection()
    {
        var elements = ACollectionOf("one", "two");
        var paragraph = new Paragraph();

        ((IList)elements)[1] = paragraph;

        paragraph.Document.Should().BeSameAs(elements.Document, "it hangs from the collection");
        elements[1].Should().BeSameAs(paragraph);
    }

    [Test]
    public void TheUntypedListAnswersTheIndexOfWhatItAdded()
    {
        IList list = ACollectionOf("one", "two");

        list.Add(new Paragraph()).Should().Be(2);
        list.Add(new Paragraph()).Should().Be(3);
    }

    [Test]
    public void ARowAddedThroughTheUntypedListGetsACellForEveryColumn()
    {
        var table = new Document().AddSection().AddTable();
        table.AddColumn("2cm");
        table.AddColumn("2cm");
        table.AddColumn("2cm");
        var row = new Row();

        ((IList)table.Rows).Add(row);

        row.Cells.Count.Should().Be(3, "a row has as many cells as its table has columns");
        row.Table.Should().BeSameAs(table);
    }

    [Test]
    public void ARowInsertedThroughTheUntypedListGetsACellForEveryColumn()
    {
        var table = new Document().AddSection().AddTable();
        table.AddColumn("2cm");
        table.AddColumn("2cm");
        table.AddRow();
        var row = new Row();

        ((IList)table.Rows).Insert(0, row);

        row.Cells.Count.Should().Be(2);
        table.Rows[0].Should().BeSameAs(row);
    }

    [Test]
    public void ARowThatReplacesAnotherThroughTheUntypedListGetsACellForEveryColumn()
    {
        var table = ATableOf(columns: 3, rows: 2);
        var row = new Row();

        ((IList)table.Rows)[0] = row;

        row.Cells.Count.Should().Be(3);
        table.Rows[0].Should().BeSameAs(row);
        table.Rows.Count.Should().Be(2);
    }

    [Test]
    public void ARowThatReplacesAnotherThroughTheBaseCollectionGetsACellForEveryColumn()
    {
        var table = ATableOf(columns: 3, rows: 2);
        DocumentObjectCollection rows = table.Rows;
        var row = new Row();

        rows[1] = row;

        row.Cells.Count.Should().Be(3);
    }

    [Test]
    [Arguments(1)]
    [Arguments(3)]
    [Arguments(5)]
    public void ARowThatReplacesAnotherKeepsTheCellsItCameWithAsAnAddedRowDoes(int cells)
    {
        var added = ARowOf(cells);
        ATableOf(columns: 3, rows: 0).Rows.Add(added);
        var replacement = ARowOf(cells);
        var first = replacement.Cells.First;

        ((IList)ATableOf(columns: 3, rows: 1).Rows)[0] = replacement;

        replacement.Cells.Count.Should().Be(added.Cells.Count);
        replacement.Cells.First.Should().BeSameAs(first);
    }

    [Test]
    public void ANullCanReplaceARow()
    {
        var table = ATableOf(columns: 3, rows: 2);

        ((IList)table.Rows)[0] = null;

        table.Rows[0].Should().BeNull();
        table.Rows.Count.Should().Be(2);
    }

    private static Table ATableOf(int columns, int rows)
    {
        var table = new Document().AddSection().AddTable();
        for (var column = 0; column < columns; column++)
            table.AddColumn("2cm");
        for (var row = 0; row < rows; row++)
            table.AddRow();
        return table;
    }

    private static Row ARowOf(int cells)
    {
        var row = new Row();
        for (var cell = 0; cell < cells; cell++)
            row.Cells.Add(new Cell());
        return row;
    }

    [Test]
    public void AnObjectAlreadyOwnedElsewhereIsNotTakenOverThroughTheUntypedListEither()
    {
        var paragraph = new Document().AddSection().AddParagraph("x");
        IList list = AnEmptyCollection();

        list.Invoking(l => l.Add(paragraph)).Should().Throw<ArgumentException>();
        list.Invoking(l => l.Insert(0, paragraph)).Should().Throw<ArgumentException>();
        list.Count.Should().Be(0);
    }

    [Test]
    public void AStyleCollectionChecksWhatReachesItThroughTheUntypedList()
    {
        IList styles = new Document().Styles;

        styles.Invoking(l => l.Add(new Paragraph())).Should().Throw<InvalidOperationException>(
            "Styles.Add refuses anything that is not a style, whichever way it is reached");
    }

    /// <summary>
    ///   Removing a cell moves the ones after it one column to the left, and a cell caches which
    ///   column it is in. The typed removal tells the cells that moved to forget it.
    /// </summary>
    [Test]
    public void RemovingThroughTheUntypedListTellsTheObjectsAfterItThatTheyMoved()
    {
        var table = new Document().AddSection().AddTable();
        table.AddColumn("1cm");
        table.AddColumn("2cm");
        table.AddColumn("3cm");
        var cells = table.AddRow().Cells;
        var first = cells[0];
        var second = cells[1];
        second.Column.Should().BeSameAs(table.Columns[1]);

        ((IList)cells).Remove(first);

        cells.Count.Should().Be(2);
        ((IList)cells)[0].Should().BeSameAs(second);
        second.Column.Should().BeSameAs(table.Columns[0], "it is in the first column now");
    }

    // ----- what an untyped list can be handed that the typed one cannot ------------------------------

    [Test]
    public void SomethingThatIsNotADocumentObjectIsRefusedOnTheWayIn()
    {
        IList list = ACollectionOf("one");

        list.Invoking(l => l.Add("text")).Should().Throw<ArgumentException>();
        list.Invoking(l => l.Insert(0, 42)).Should().Throw<ArgumentException>();
        list.Invoking(l => l[0] = "text").Should().Throw<ArgumentException>();
        list.Count.Should().Be(1);
        list[0].Should().BeOfType<Paragraph>();
    }

    [Test]
    public void SomethingThatIsNotADocumentObjectIsSimplyNotFound()
    {
        IList list = ACollectionOf("one");

        list.Contains("one").Should().BeFalse();
        list.IndexOf("one").Should().Be(-1);
        list.Remove("one");
        list.Count.Should().Be(1);
    }

    [Test]
    public void RemovingAnObjectTheCollectionDoesNotHoldChangesNothing()
    {
        IList list = ACollectionOf("one");

        list.Remove(new Paragraph());

        list.Count.Should().Be(1);
    }

    [Test]
    public void TheWholeCollectionCopiesIntoAnArrayOfItsOwn()
    {
        var elements = ACollectionOf("one", "two");

        var copy = new DocumentObject[2];
        elements.CopyTo(copy, 0);

        copy[0].Should().BeSameAs(elements[0]);
        copy[1].Should().BeSameAs(elements[1]);
    }

    [Test]
    public void ACollectionEnumeratesWhatIsInIt()
    {
        var elements = ACollectionOf("one", "two");

        var seen = 0;
        foreach (var unused in elements)
            seen++;

        seen.Should().Be(2);
    }

    // ----- a typed collection of its own -------------------------------------------------------------

    [Test]
    public void ATypedCollectionAnswersForItsOwnKindToo()
    {
        var table = new Document().AddSection().AddTable();
        table.AddColumn("2cm");
        table.AddRow();
        table.AddRow();

        table.Rows.Count.Should().Be(2);
        ((Row)table.Rows.First).Index.Should().Be(0);
        ((Row)table.Rows.LastObject).Index.Should().Be(1);
    }

    [Test]
    public void AnObjectCanBeTakenOutByIndexAndTheRestCloseUp()
    {
        var elements = ACollectionOf("one", "two", "three");

        elements.RemoveObjectAt(1);

        elements.Count.Should().Be(2);
        ((Paragraph)elements[1]).Elements.Count.Should().Be(1);
    }

    [Test]
    public void AnObjectCanBeInsertedWhereItIsWanted()
    {
        var elements = ACollectionOf("one", "three");
        var inserted = new Paragraph();

        elements.InsertObject(1, inserted);

        elements.Count.Should().Be(3);
        elements[1].Should().BeSameAs(inserted);
    }

    [Test]
    public void AnObjectAlreadyOwnedElsewhereIsNotTakenOverTwice()
    {
        var first = new Document().AddSection();
        var paragraph = first.AddParagraph("x");
        var second = new Document().AddSection();

        var adding = () => second.Elements.Add(paragraph);

        adding.Should().Throw<ArgumentException>("an object belongs to one parent");
    }
}
