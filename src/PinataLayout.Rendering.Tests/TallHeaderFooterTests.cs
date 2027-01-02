using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Fields;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

public class TallHeaderFooterTests
{
    private const int TallLines = 6;

    private static Section ASectionOfBody(Document document, int paragraphs = 100)
    {
        var section = document.AddSection();
        section.PageSetup.TopMargin = "2.5cm";
        section.PageSetup.HeaderDistance = "1.25cm";
        section.PageSetup.BottomMargin = "2cm";
        section.PageSetup.FooterDistance = "1cm";
        for (var index = 0; index < paragraphs; index++)
            section.AddParagraph("Body");
        return section;
    }

    private static void Fill(HeaderFooter headerFooter, int lines)
    {
        for (var index = 0; index < lines; index++)
            headerFooter.AddParagraph("Zulu");
    }

    private static List<double> BaselinesOfTheWord(PdfPage page, string word)
    {
        var glyphs = Glyphs.For(word);
        return Glyphs.PlacedOn(page)
            .Where(placed => placed.Run.SequenceEqual(glyphs))
            .Select(placed => placed.Y)
            .ToList();
    }

    private static double PitchOf(List<double> baselines) =>
        baselines.Max() - baselines.Where(y => y < baselines.Max()).Max();

    private static void TheBodyEndsAboveTheFooter(PdfPage page)
    {
        var body = BaselinesOfTheWord(page, "Body");
        var footer = BaselinesOfTheWord(page, "Zulu");

        footer.Should().HaveCount(TallLines);
        body.Min().Should().BeGreaterThan(footer.Max() + PitchOf(footer),
            "the body's last line has to finish above the footer's first");
    }

    [Test]
    public void ABodyEndsAboveAFooterTallerThanTheBottomMargin()
    {
        var document = new Document();
        Fill(ASectionOfBody(document).Footers.Primary, TallLines);

        TheBodyEndsAboveTheFooter(Rendered.FirstPageOf(document));
    }

    [Test]
    public void ABodyBeginsBelowAHeaderTallerThanTheTopMargin()
    {
        var document = new Document();
        Fill(ASectionOfBody(document).Headers.Primary, TallLines);

        var page = Rendered.FirstPageOf(document);
        var body = BaselinesOfTheWord(page, "Body");
        var header = BaselinesOfTheWord(page, "Zulu");

        // The body begins one line below, give or take the four decimals a position is written with.
        header.Should().HaveCount(TallLines);
        body.Max().Should().BeLessThan(header.Min() - PitchOf(header) + 0.0003,
            "the body's first line has to start below the header's last");
    }

    [Test]
    public void AFooterThatFitsInTheMarginLeavesTheBodyWhereItWas()
    {
        var plain = new Document();
        ASectionOfBody(plain);
        var withFooter = new Document();
        Fill(ASectionOfBody(withFooter).Footers.Primary, 1);
        Fill(withFooter.LastSection.Headers.Primary, 1);

        var before = Rendered.Of(plain);
        var after = Rendered.Of(withFooter);

        after.PageCount.Should().Be(before.PageCount);
        for (var index = 0; index < before.PageCount; index++)
            BaselinesOfTheWord(after.Pages[index], "Body").Should().Equal(BaselinesOfTheWord(before.Pages[index], "Body"));
    }

    [Test]
    public void ATallFirstPageFooterShortensTheFirstPageAlone()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 200);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Fill(section.Footers.FirstPage, TallLines);
        Fill(section.Footers.Primary, 1);

        var pages = Rendered.Of(document);

        TheBodyEndsAboveTheFooter(pages.Pages[0]);
        BaselinesOfTheWord(pages.Pages[1], "Body").Min().Should().BeLessThan(BaselinesOfTheWord(pages.Pages[0], "Body").Min(),
            "the second page's footer fits in the margin, so its body runs on down to the margin");
    }

    [Test]
    public void ATallEvenPageFooterShortensTheEvenPagesAlone()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 250);
        section.PageSetup.OddAndEvenPagesHeaderFooter = true;
        Fill(section.Footers.EvenPage, TallLines);
        Fill(section.Footers.Primary, 1);

        var pages = Rendered.Of(document);

        pages.PageCount.Should().BeGreaterThan(3);
        TheBodyEndsAboveTheFooter(pages.Pages[1]);
        BaselinesOfTheWord(pages.Pages[2], "Body").Min().Should().BeLessThan(BaselinesOfTheWord(pages.Pages[1], "Body").Min(),
            "an odd page's footer fits in the margin, so its body runs on down to the margin");
    }

    [Test]
    public void ALandscapeBodyEndsAboveAFooterTallerThanTheBottomMargin()
    {
        var document = new Document();
        var section = ASectionOfBody(document);
        section.PageSetup.Orientation = Orientation.Landscape;
        Fill(section.Footers.Primary, TallLines);

        TheBodyEndsAboveTheFooter(Rendered.FirstPageOf(document));
    }

    [Test]
    public void OnlyTheSectionWithATallFooterIsShortened()
    {
        var document = new Document();
        Fill(ASectionOfBody(document).Footers.Primary, TallLines);
        var plain = document.AddSection();
        plain.PageSetup.BottomMargin = "1.5cm";
        Fill(plain.Footers.Primary, 1);
        for (var index = 0; index < 100; index++)
            plain.AddParagraph("Yank");

        var pages = Rendered.Of(document);
        var tall = Enumerable.Range(0, pages.PageCount).Where(index => BaselinesOfTheWord(pages.Pages[index], "Body").Count > 0).ToList();
        var untouched = Enumerable.Range(0, pages.PageCount).First(index => BaselinesOfTheWord(pages.Pages[index], "Yank").Count > 0);

        tall.Should().NotBeEmpty();
        tall.Should().AllSatisfy(index => TheBodyEndsAboveTheFooter(pages.Pages[index]));
        BaselinesOfTheWord(pages.Pages[untouched], "Yank").Min().Should().BeLessThan(BaselinesOfTheWord(pages.Pages[tall[0]], "Body").Min(),
            "the second section's footer fits in its margin, so its body runs on down to the margin");
    }

    private const int Words = 300;

    public enum Crowded { Footer, Header, EvenPageFooter, FirstPageHeader }

    private static HeaderFooter TheOneCrowding(Section section, Crowded crowded)
    {
        section.PageSetup.OddAndEvenPagesHeaderFooter = crowded == Crowded.EvenPageFooter;
        section.PageSetup.DifferentFirstPageHeaderFooter = crowded == Crowded.FirstPageHeader;
        return crowded switch
        {
            Crowded.Footer => section.Footers.Primary,
            Crowded.Header => section.Headers.Primary,
            Crowded.EvenPageFooter => section.Footers.EvenPage,
            _ => section.Headers.FirstPage
        };
    }

    private static int WordsDrawnOnThePageWith(int lines, Crowded crowded)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words)));
        Fill(TheOneCrowding(section, crowded), lines);

        var pages = Rendered.Of(document);
        var glyphs = Glyphs.For("Body");
        return pages.Pages.Cast<PdfPage>().Sum(page => Glyphs.PlacedOn(page).Count(placed =>
            placed.Run.SequenceEqual(glyphs) &&
            placed.X >= page.MediaBox.X1 && placed.X < page.MediaBox.X2 &&
            placed.Y >= page.MediaBox.Y1 && placed.Y < page.MediaBox.Y2));
    }

    [Test, Timeout(60_000)]
    [Arguments(Crowded.Footer)]
    [Arguments(Crowded.Header)]
    [Arguments(Crowded.EvenPageFooter)]
    [Arguments(Crowded.FirstPageHeader)]
    public async Task AHeaderOrFooterLeavingTheBodyRoomForALineOrLessStillDrawsEveryWordOnThePage(Crowded crowded)
    {
        foreach (var lines in Enumerable.Range(55, 46))
            (await Interruptibly.Run(() => WordsDrawnOnThePageWith(lines, crowded)))
                .Should().Be(Words, $"{lines} lines may crowd the body, but not lose it, push it off the page or never finish");
    }

    private const int LessThanALine = 65;

    private const int NoRoom = 70;

    private static Section ASectionOfOneLongParagraph(Document document)
    {
        var section = ASectionOfBody(document, 0);
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words)));
        return section;
    }

    private static PdfDocument WithoutAHeader()
    {
        var plain = new Document();
        ASectionOfOneLongParagraph(plain);
        return Rendered.Of(plain);
    }

    [Test]
    [Arguments(LessThanALine)]
    [Arguments(NoRoom)]
    public void ABodyAFirstPageHeaderLeavesNoLineOfRoomStartsOnTheNextPage(int lines)
    {
        var document = new Document();
        var section = ASectionOfOneLongParagraph(document);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Fill(section.Headers.FirstPage, lines);

        var pages = Rendered.Of(document);
        var plain = WithoutAHeader();

        BaselinesOfTheWord(pages.Pages[0], "Body").Should().BeEmpty("the header leaves no line of room, and the next page has room");
        BaselinesOfTheWord(pages.Pages[0], "Zulu").Should().NotBeEmpty();
        pages.PageCount.Should().Be(plain.PageCount + 1);
        BaselinesOfTheWord(pages.Pages[1], "Body").Should().Equal(BaselinesOfTheWord(plain.Pages[0], "Body"),
            "the second page's header fits in the margin, so the body is laid out there as it is with no header");
    }

    [Test]
    [Arguments(LessThanALine)]
    [Arguments(NoRoom)]
    public void ABodyNoPageHasALineOfRoomForFallsBackToTheMargins(int lines)
    {
        var document = new Document();
        Fill(ASectionOfOneLongParagraph(document).Headers.Primary, lines);

        var pages = Rendered.Of(document);
        var plain = WithoutAHeader();

        pages.PageCount.Should().Be(plain.PageCount, "no page has room under the header, so each page uses its margins");
        for (var index = 0; index < plain.PageCount; index++)
            BaselinesOfTheWord(pages.Pages[index], "Body").Should().Equal(BaselinesOfTheWord(plain.Pages[index], "Body"));
    }

    [Test]
    public void ParagraphsKeptWithTheNextLayOutUnderAHeaderLeavingNoPageRoomAsBetweenTheMargins()
    {
        static Section KeptTogether(Section section)
        {
            for (var index = 0; index < 30; index++)
            {
                var paragraph = section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", 50)));
                paragraph.Format.KeepWithNext = index % 4 != 3;
            }
            return section;
        }

        var document = new Document();
        Fill(KeptTogether(ASectionOfBody(document, 0)).Headers.Primary, NoRoom);
        var plain = new Document();
        KeptTogether(ASectionOfBody(plain, 0));

        var pages = Rendered.Of(document);
        var before = Rendered.Of(plain);

        pages.PageCount.Should().Be(before.PageCount);
        for (var index = 0; index < before.PageCount; index++)
            BaselinesOfTheWord(pages.Pages[index], "Body").Should().Equal(BaselinesOfTheWord(before.Pages[index], "Body"),
                "a page with no room under its header has its margins, and so does the next page asked about");
    }

    [Test]
    public void ASecondSectionsBodyStartsAfterItsTallFirstPageHeader()
    {
        var document = new Document();
        ASectionOfBody(document, 5);
        var section = ASectionOfOneLongParagraph(document);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Fill(section.Headers.FirstPage, LessThanALine);

        var pages = Rendered.Of(document);
        var plain = WithoutAHeader();

        pages.PageCount.Should().Be(plain.PageCount + 2);
        BaselinesOfTheWord(pages.Pages[0], "Body").Should().HaveCount(5);
        BaselinesOfTheWord(pages.Pages[1], "Body").Should().BeEmpty("the second section's first page has room for its header alone");
        BaselinesOfTheWord(pages.Pages[2], "Body").Should().Equal(BaselinesOfTheWord(plain.Pages[0], "Body"));
    }

    private static int WordsAfterAFrameTallerThanThePage(bool firstPageOnly)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = firstPageOnly;
        Fill(firstPageOnly ? section.Headers.FirstPage : section.Headers.Primary, NoRoom);
        section.AddTextFrame().Height = "40cm";
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words)));

        var glyphs = Glyphs.For("Body");
        return Rendered.Of(document).Pages.Cast<PdfPage>()
            .Sum(page => Glyphs.PlacedOn(page).Count(placed => placed.Run.SequenceEqual(glyphs)));
    }

    [Test, Timeout(60_000)]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AnElementNoPageHasRoomForUnderATallHeaderIsStillPlaced(bool firstPageOnly)
    {
        (await Interruptibly.Run(() => WordsAfterAFrameTallerThanThePage(firstPageOnly)))
            .Should().Be(Words, "an element that fits on no page is placed anyway, and the layout finishes");
    }

    private static void NoWordIsDrawnOverTheHeaderOrFooter(PdfDocument pages, string word)
    {
        foreach (var page in pages.Pages.Cast<PdfPage>())
        {
            var headerFooter = BaselinesOfTheWord(page, "Zulu");
            if (headerFooter.Count == 0)
                continue;

            var (bottom, top) = (headerFooter.Min() - 3, headerFooter.Max() + 8);
            BaselinesOfTheWord(page, word).Where(y => y + 8 > bottom && y - 3 < top).Should().BeEmpty(
                $"the band of the header or footer, {bottom:0.#} to {top:0.#}, leaves room for a line under it");
        }
    }

    private static Image AnImage(Section section, string height)
    {
        var image = section.AddImage(ImageSource.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "lenna.png")));
        image.Height = height;
        image.LockAspectRatio = true;
        return image;
    }

    [Test]
    public void AnImageFirstUnderATallHeaderLeavesTheTextAfterItClearOfTheHeader()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        Fill(section.Headers.Primary, 55);
        AnImage(section, "6cm");
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", 200)));

        NoWordIsDrawnOverTheHeaderOrFooter(Rendered.Of(document), "Body");
    }

    [Test]
    public void AnImageTallerThanWhatATallFooterLeavesKeepsTheTextAfterItClearOfTheFooter()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        Fill(section.Footers.Primary, TallLines);
        AnImage(section, "24cm");
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", 200)));

        NoWordIsDrawnOverTheHeaderOrFooter(Rendered.Of(document), "Body");
    }

    [Test]
    public void AFrameTallerThanWhatATallHeaderLeavesKeepsItsTextClearOfTheHeader()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        Fill(section.Headers.Primary, 30);
        var frame = section.AddTextFrame();
        frame.Height = "24cm";
        frame.Width = "8cm";
        frame.AddParagraph("Kilo");
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", 200)));

        var pages = Rendered.Of(document);
        NoWordIsDrawnOverTheHeaderOrFooter(pages, "Kilo");
        NoWordIsDrawnOverTheHeaderOrFooter(pages, "Body");
    }

    public enum Edge { Header, Footer }

    private static Section ASectionOfOneLongParagraphUnder(Document document, Edge edge, double space)
    {
        var section = ASectionOfOneLongParagraph(document);
        var spacer = (edge == Edge.Header ? section.Headers.Primary : section.Footers.Primary).AddParagraph("Zulu");
        spacer.Format.Font.Size = 10;
        if (edge == Edge.Header)
            spacer.Format.SpaceBefore = space;
        else
            spacer.Format.SpaceAfter = space;
        return section;
    }

    [Test]
    [Arguments(Edge.Footer, 700)]
    [Arguments(Edge.Header, 720)]
    public void ABodyLineSmallerThanANormalStyleLineIsSetInTheRoomLeftForIt(Edge edge, double space)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal].Font.Size = 30;
        ASectionOfOneLongParagraphUnder(document, edge, space).LastParagraph.Format.Font.Size = 8;

        var pages = Rendered.Of(document);

        pages.PageCount.Should().BeGreaterThan(1, "every page has room for a line of the body, so the body runs on from page to page");
        foreach (var page in pages.Pages.Cast<PdfPage>())
        {
            var body = BaselinesOfTheWord(page, "Body");
            var line = BaselinesOfTheWord(page, "Zulu").Single();
            if (edge == Edge.Header)
                body.Max().Should().BeLessThan(line - 8, "the body begins below the header's line");
            else
                body.Min().Should().BeGreaterThan(line + 8, "the body ends above the footer's line");
        }
    }

    [Test]
    public void ASingleSpacedBodyLineIsSetInTheRoomADoubleSpacedNormalStyleLeaves()
    {
        var document = new Document();
        document.Styles[StyleNames.Normal].ParagraphFormat.LineSpacingRule = LineSpacingRule.Double;
        ASectionOfOneLongParagraphUnder(document, Edge.Footer, 700).LastParagraph.Format.LineSpacingRule = LineSpacingRule.Single;

        var pages = Rendered.Of(document);

        pages.PageCount.Should().BeGreaterThan(1, "every page has room for a line of the body, so the body runs on from page to page");
        NoWordIsDrawnOverTheHeaderOrFooter(pages, "Body");
    }

    private const double RoomForANormalLineAlone = 718;

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ALineTallerThanTheRoomOnTheFirstPageStartsOnTheNextPage(bool behindAHeading)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        var spacer = section.Headers.FirstPage.AddParagraph("Zulu");
        spacer.Format.SpaceBefore = RoomForANormalLineAlone;
        if (behindAHeading)
        {
            var heading = section.AddParagraph("Kilo");
            heading.Format.Font.Size = 24;
            heading.Format.KeepWithNext = true;
        }
        var body = section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words)));
        body.Format.Font.Size = behindAHeading ? 10 : 24;

        var pages = Rendered.Of(document);

        BaselinesOfTheWord(pages.Pages[0], "Zulu").Should().NotBeEmpty();
        BaselinesOfTheWord(pages.Pages[0], behindAHeading ? "Kilo" : "Body").Should().BeEmpty(
            "the first page has room for a line of the Normal style but not for the 24-point line the body starts with");
        BaselinesOfTheWord(pages.Pages[1], behindAHeading ? "Kilo" : "Body").Should().NotBeEmpty();
    }

    [Test]
    public void ALineTallerThanTheRoomOnEveryPageFallsBackToTheMargins()
    {
        static Section TwentyFourPoint(Section section)
        {
            section.LastParagraph.Format.Font.Size = 24;
            return section;
        }

        var document = new Document();
        TwentyFourPoint(ASectionOfOneLongParagraphUnder(document, Edge.Header, RoomForANormalLineAlone));
        var plain = new Document();
        TwentyFourPoint(ASectionOfOneLongParagraph(plain));

        var pages = Rendered.Of(document);
        var before = Rendered.Of(plain);

        pages.PageCount.Should().Be(before.PageCount, "no page has room for a 24-point line under the header, so each page uses its margins");
        for (var index = 0; index < before.PageCount; index++)
            BaselinesOfTheWord(pages.Pages[index], "Body").Should().Equal(BaselinesOfTheWord(before.Pages[index], "Body"));
    }

    [Test]
    public void AnImageFirstUnderAHeaderLeavingNoPageRoomLaysOutBetweenTheMargins()
    {
        static Section ImageFirst(Section section)
        {
            AnImage(section, "6cm");
            section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", 200)));
            return section;
        }

        var document = new Document();
        Fill(ImageFirst(ASectionOfBody(document, 0)).Headers.Primary, NoRoom);
        var plain = new Document();
        ImageFirst(ASectionOfBody(plain, 0));

        var pages = Rendered.Of(document);
        var before = Rendered.Of(plain);

        pages.PageCount.Should().Be(before.PageCount, "no page has room under the header, so each page uses its margins");
        for (var index = 0; index < before.PageCount; index++)
            BaselinesOfTheWord(pages.Pages[index], "Body").Should().Equal(BaselinesOfTheWord(before.Pages[index], "Body"));
    }

    private const double RoomForLessThanANormalLine = 730;

    private static Paragraph Spacer(HeaderFooter headerFooter, double spaceBefore)
    {
        var spacer = headerFooter.AddParagraph("Zulu");
        spacer.Format.SpaceBefore = spaceBefore;
        return spacer;
    }

    private static Table ATableOfCells(Section section, int rows, bool headed = false)
    {
        var table = section.AddTable();
        table.AddColumn("8cm");
        if (headed)
        {
            var heading = table.AddRow();
            heading.HeadingFormat = true;
            heading.Cells[0].AddParagraph("Kilo");
        }
        for (var index = 0; index < rows; index++)
            table.AddRow().Cells[0].AddParagraph("Cell");
        return table;
    }

    [Test]
    public void ATableFirstUnderAFirstPageHeaderLeavingNoRoomForARowStartsOnTheNextPage()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Spacer(section.Headers.FirstPage, RoomForLessThanANormalLine);
        ATableOfCells(section, 20);

        var pages = Rendered.Of(document);

        BaselinesOfTheWord(pages.Pages[0], "Cell").Should().BeEmpty("the header leaves less room than a line of the table's first row");
        BaselinesOfTheWord(pages.Pages[1], "Cell").Should().HaveCount(20);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ATableGoingOnOntoPagesLeftNoRoomForARowSkipsThem(bool headed)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.OddAndEvenPagesHeaderFooter = true;
        Spacer(section.Headers.EvenPage, RoomForLessThanANormalLine);
        ATableOfCells(section, 150, headed);

        var pages = Rendered.Of(document);
        var cells = Enumerable.Range(0, pages.PageCount).Select(index => BaselinesOfTheWord(pages.Pages[index], "Cell").Count).ToList();

        cells.Sum().Should().Be(150);
        cells.Where((_, index) => index % 2 == 1).Should().AllSatisfy(count => count.Should().Be(0),
            "an even page leaves less room than a line of the row the table goes on with");
        cells.Where((_, index) => index % 2 == 0).Should().AllSatisfy(count => count.Should().BeGreaterThan(0));
    }

    [Test]
    public void ARowOfFixedHeightTallerThanTheRoomStartsThePageWhereItsFirstLineFits()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Spacer(section.Headers.FirstPage, RoomForANormalLineAlone);
        var table = ATableOfCells(section, 20);
        foreach (Row row in table.Rows)
        {
            row.HeightRule = RowHeightRule.Exactly;
            row.Height = 30;
        }

        var pages = Rendered.Of(document);

        BaselinesOfTheWord(pages.Pages[0], "Cell").Should().ContainSingle(
            "the header leaves room for the row's line of text, so the page starts with the row as it did before");
        BaselinesOfTheWord(pages.Pages[0], "Cell").Single().Should().BeLessThan(BaselinesOfTheWord(pages.Pages[0], "Zulu").Single() - 8);
    }

    [Test]
    public void ABookmarkAheadOfTheBodyIsPassedOverWhenAskingWhatThePageStartsWith()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Spacer(section.Headers.FirstPage, RoomForANormalLineAlone);
        section.Elements.Add(new BookmarkField("start"));
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words))).Format.Font.Size = 24;

        var pages = Rendered.Of(document);

        BaselinesOfTheWord(pages.Pages[0], "Body").Should().BeEmpty("the page starts with the 24-point paragraph after the bookmark");
        BaselinesOfTheWord(pages.Pages[1], "Body").Should().NotBeEmpty();
    }

    public enum FirstRow { LargeRun, Image, TallSecondHeading, KeptWithTheNext, MergedDown, NestedTable, ThickBorders }

    private static void ALargeRun(Cell cell) => cell.AddParagraph().AddFormattedText("Cell").Font.Size = 28;

    private static int TableFirst(Section section, FirstRow firstRow)
    {
        var table = section.AddTable();
        table.Borders.Width = firstRow == FirstRow.ThickBorders ? 6 : 0.5;
        table.AddColumn("8cm");
        if (firstRow == FirstRow.MergedDown)
            table.AddColumn("4cm");
        if (firstRow == FirstRow.TallSecondHeading)
        {
            for (var index = 0; index < 2; index++)
            {
                var heading = table.AddRow();
                heading.HeadingFormat = true;
                heading.Cells[0].AddParagraph("Kilo").Format.Font.Size = index == 1 ? 24 : 10;
            }
        }

        const int rows = 30;
        for (var index = 0; index < rows; index++)
        {
            var row = table.AddRow();
            var cell = row.Cells[0];
            switch (firstRow)
            {
                case FirstRow.LargeRun:
                    ALargeRun(cell);
                    break;

                case FirstRow.Image:
                    var image = cell.AddImage(ImageSource.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "lenna.png")));
                    image.Height = "1cm";
                    image.LockAspectRatio = true;
                    cell.AddParagraph("Cell");
                    break;

                case FirstRow.KeptWithTheNext:
                    row.KeepWith = index % 2 == 0 ? 1 : 0;
                    ALargeRun(cell);
                    break;

                case FirstRow.MergedDown:
                    if (index % 2 == 0)
                    {
                        cell.MergeDown = 1;
                        ALargeRun(cell);
                    }
                    row.Cells[1].AddParagraph("Cell");
                    break;

                case FirstRow.NestedTable:
                    var nested = cell.Elements.AddTable();
                    nested.AddColumn("4cm");
                    ALargeRun(nested.AddRow().Cells[0]);
                    break;

                default:
                    cell.AddParagraph("Cell");
                    break;
            }
        }

        return firstRow == FirstRow.MergedDown ? rows + rows / 2 : rows;
    }

    [Test]
    [Arguments(63, FirstRow.LargeRun)]
    [Arguments(64, FirstRow.LargeRun)]
    [Arguments(63, FirstRow.Image)]
    [Arguments(64, FirstRow.Image)]
    [Arguments(63, FirstRow.TallSecondHeading)]
    [Arguments(64, FirstRow.TallSecondHeading)]
    [Arguments(63, FirstRow.KeptWithTheNext)]
    [Arguments(64, FirstRow.KeptWithTheNext)]
    [Arguments(63, FirstRow.MergedDown)]
    [Arguments(64, FirstRow.MergedDown)]
    [Arguments(63, FirstRow.NestedTable)]
    [Arguments(64, FirstRow.NestedTable)]
    [Arguments(64, FirstRow.ThickBorders)]
    public void ATableFirstUnderAFirstPageHeaderLeavingNoRoomForTheLineItsFirstRowSetsStartsOnTheNextPage(int lines, FirstRow firstRow)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Fill(section.Headers.FirstPage, lines);
        var cells = TableFirst(section, firstRow);

        var pages = Rendered.Of(document);
        var drawn = Enumerable.Range(0, pages.PageCount).Select(index => BaselinesOfTheWord(pages.Pages[index], "Cell").Count).ToList();

        drawn[0].Should().Be(0, $"a {lines}-line header leaves less room than the line the table's first row sets");
        BaselinesOfTheWord(pages.Pages[0], "Kilo").Should().BeEmpty();
        drawn.Sum().Should().Be(cells);
    }

    [Test]
    public void ATableWhoseFirstRowFitsWholeUnderATallHeaderStartsThatPage()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Fill(section.Headers.FirstPage, 63);
        TableFirst(section, FirstRow.ThickBorders);

        var page = Rendered.Of(document).Pages[0];
        var cells = BaselinesOfTheWord(page, "Cell");

        cells.Should().ContainSingle("the 63-line header leaves room for one 6-point-bordered row, whole");
        cells.Single().Should().BeLessThan(BaselinesOfTheWord(page, "Zulu").Min());
        cells.Single().Should().BeGreaterThan(Unit.FromCentimeter(2).Point, "the row ends above the bottom margin");
    }

    [Test]
    public void AParagraphAfterATableWithNoRowsUnderATallHeaderStartsOnTheNextPage()
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Spacer(section.Headers.FirstPage, RoomForLessThanANormalLine);
        section.AddTable().AddColumn("8cm");
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words)));

        var pages = Rendered.Of(document);

        BaselinesOfTheWord(pages.Pages[0], "Body").Should().BeEmpty("the header leaves less room than the paragraph's first line");
        BaselinesOfTheWord(pages.Pages[1], "Body").Should().NotBeEmpty();
    }

    [Test]
    public void AnEmptyFirstRowWhosePaddingTheRoomCannotHoldStartsOnTheNextPage()
    {
        static void ATableStartingWithAnEmptyPaddedRow(Section section)
        {
            var table = section.AddTable();
            table.AddColumn("8cm");
            table.AddRow().TopPadding = 20;
            for (var index = 0; index < 20; index++)
                table.AddRow().Cells[0].AddParagraph("Cell");
        }

        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.PageSetup.DifferentFirstPageHeaderFooter = true;
        Fill(section.Headers.FirstPage, 64);
        ATableStartingWithAnEmptyPaddedRow(section);
        var plain = new Document();
        ATableStartingWithAnEmptyPaddedRow(ASectionOfBody(plain, 0));

        var pages = Rendered.Of(document);

        BaselinesOfTheWord(pages.Pages[0], "Cell").Should().BeEmpty();
        BaselinesOfTheWord(pages.Pages[1], "Cell").Max().Should().BeApproximately(
            BaselinesOfTheWord(Rendered.FirstPageOf(plain), "Cell").Max(), 0.01,
            "the empty row's top padding does not fit under the header, so the table starts on the next page with it");
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public void PaddingBelowARowsFirstLineIsNotPartOfTheRoomItNeeds(int columns)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        Fill(section.Headers.Primary, 63);
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        for (var column = 0; column < columns; column++)
            table.AddColumn("6cm");
        for (var index = 0; index < 60; index++)
        {
            var row = table.AddRow();
            row.TopPadding = 12;
            row.BottomPadding = 12;
            row.Cells[0].AddParagraph("Cell");
        }

        var pages = Rendered.Of(document);

        pages.PageCount.Should().Be(60, "each page has room for a row's top padding and first line, so it takes one row");
        NoWordIsDrawnOverTheHeaderOrFooter(pages, "Cell");
    }
}
