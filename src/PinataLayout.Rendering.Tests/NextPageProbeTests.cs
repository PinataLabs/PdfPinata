using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Widow control lays out the next page's header and footer to learn how much room its body has.
///   That page is laid out for real later, so measuring it must not change anything.
/// </summary>
/// <remarks>
///   Items of four lines are what make the measuring happen: two lines fit at the foot of the
///   first page, so widow control asks whether the next page could take the whole item.
/// </remarks>
public class NextPageProbeTests
{
    private const int Items = 40;
    private static readonly Unit TopMargin = Unit.FromCentimeter(2.5);

    private static Document NumberedItemsUnder(string header, bool numberedHeader)
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.TopMargin = TopMargin;
        section.PageSetup.HeaderDistance = "1.25cm";

        var head = section.Headers.Primary.AddParagraph(header);
        if (numberedHeader)
            head.Format.ListInfo.ListType = ListType.NumberList2;

        for (var index = 0; index < Items; index++)
        {
            var item = section.AddParagraph(string.Join(" ", Enumerable.Repeat("Item words", 40)));
            item.Format.ListInfo.ListType = ListType.NumberList1;
            item.Format.WidowControl = true;
        }

        return document;
    }

    private static List<List<IReadOnlyList<int>>> BodyOf(PdfDocument pdf) =>
        pdf.Pages.Cast<PdfPage>()
            .Select(page => Glyphs.PlacedOn(page)
                .Where(placed => placed.Y < page.Height.Point - TopMargin.Point)
                .Select(placed => placed.Run)
                .ToList())
            .ToList();

    [Test]
    public void ANumberedListInTheHeaderLeavesTheBodysNumberingAlone()
    {
        var plain = Rendered.Of(NumberedItemsUnder("Head", numberedHeader: false));
        var numbered = Rendered.Of(NumberedItemsUnder("Head", numberedHeader: true));

        numbered.PageCount.Should().BeGreaterThan(1);
        BodyOf(numbered).Should().BeEquivalentTo(BodyOf(plain), options => options.WithStrictOrdering(),
            "the header's list is numbered on its own, so the body's items are numbered 1 to {0} either way", Items);
    }
}
