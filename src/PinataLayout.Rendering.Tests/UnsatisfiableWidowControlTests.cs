using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Widow control that no page has room to satisfy is given up, and the layout still finishes
///   with every word drawn once.
/// </summary>
/// <remarks>
///   Each document here leaves the body so little room that the last lines of a paragraph cannot
///   be kept together on any page: a footnote, a paragraph border or a header takes the rest.
/// </remarks>
public class UnsatisfiableWidowControlTests
{
    [Test, Timeout(30_000)]
    [Arguments(44, 3)]
    [Arguments(45, 3)]
    [Arguments(42, 2)]
    [Arguments(45, 2)]
    public async Task AParagraphWhoseFootnoteLeavesRoomForOneLineIsStillLaidOut(double pageHeight, int lines)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;

        var section = document.AddSection();
        section.PageSetup.PageHeight = Unit.FromPoint(pageHeight);
        section.PageSetup.TopMargin = 0;
        section.PageSetup.BottomMargin = 0;

        section.AddParagraph("First").Format.Font.Size = 2;

        var paragraph = section.AddParagraph();
        paragraph.AddText("Second");
        paragraph.AddFootnote("Note");
        for (var line = 1; line < lines; line++)
        {
            paragraph.AddLineBreak();
            paragraph.AddText("Second");
        }

        (await Interruptibly.Run(() => TimesDrawn(document, "Second"))).Should().Be(lines);
    }

    [Test, Timeout(30_000)]
    [Arguments(false, 707)]
    [Arguments(false, 715)]
    [Arguments(true, 700)]
    [Arguments(true, 708)]
    public async Task ABorderedParagraphUnderAHeaderOrFooterLeavingTwoLinesIsStillLaidOut(bool footer, double space)
    {
        var document = new Document();
        var section = ASection(document, footer, space);
        for (var index = 0; index < 3; index++)
        {
            var paragraph = section.AddParagraph(Words(60));
            paragraph.Format.Borders.Width = 1;
            paragraph.Format.Borders.Distance = 8;
        }

        (await Interruptibly.Run(() => TimesDrawn(document, "Body"))).Should().Be(3 * 60);
    }

    [Test, Timeout(30_000)]
    [Arguments(false, 700)]
    [Arguments(false, 715)]
    [Arguments(true, 700)]
    [Arguments(true, 708)]
    public async Task AParagraphKeptWithTheNextUnderAHeaderOrFooterLeavingThreeLinesIsStillLaidOut(bool footer, double space)
    {
        var document = new Document();
        var section = ASection(document, footer, space);
        var words = 0;
        for (var index = 0; index < 8; index++)
        {
            var count = 20 + 13 * (index % 7);
            var paragraph = section.AddParagraph(Words(count));
            paragraph.Format.WidowControl = true;
            paragraph.Format.KeepWithNext = index % 3 == 0;
            paragraph.Format.Font.Size = index % 4 == 0 ? 18 : 10;
            words += count;
        }

        (await Interruptibly.Run(() => TimesDrawn(document, "Body"))).Should().Be(words);
    }

    [Test, Timeout(30_000)]
    public async Task AParagraphOfTwoLinesWhoseFirstPageHoldsOneStillMovesWholeToTheNext()
    {
        var document = new Document();
        var section = ASection(document, footer: false, space: 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        var header = section.Headers.FirstPage.AddParagraph("Zulu");
        header.Format.Font.Size = 10;
        header.Format.SpaceBefore = 720;
        section.AddParagraph(Words(30));

        var perPage = await Interruptibly.Run(() => Rendered.Of(document).Pages.Cast<PdfPage>()
            .Select(page => Glyphs.PlacedOn(page).Count(placed => placed.Run.SequenceEqual(Glyphs.For("Body"))))
            .ToArray());

        perPage.Should().Equal([0, 30], "the line the first page holds is taken back to keep the second company");
    }

    /// <summary>
    ///   An A4 section whose header's space before, or footer's space after, leaves the body
    ///   between two and three lines of room.
    /// </summary>
    private static Section ASection(Document document, bool footer, double space)
    {
        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.TopMargin = "2.5cm";
        section.PageSetup.HeaderDistance = "1.25cm";
        section.PageSetup.BottomMargin = "2cm";
        section.PageSetup.FooterDistance = "1cm";

        var paragraph = footer ? section.Footers.Primary.AddParagraph("Yank") : section.Headers.Primary.AddParagraph("Zulu");
        paragraph.Format.Font.Size = 10;
        if (footer)
            paragraph.Format.SpaceAfter = space;
        else
            paragraph.Format.SpaceBefore = space;

        return section;
    }

    private static string Words(int count) => string.Join(" ", Enumerable.Repeat("Body", count));

    private static int TimesDrawn(Document document, string word)
    {
        var glyphs = Glyphs.For(word);
        return Rendered.Of(document).Pages.Cast<PdfPage>()
            .Sum(page => Glyphs.PlacedOn(page).Count(placed => placed.Run.SequenceEqual(glyphs)));
    }
}
