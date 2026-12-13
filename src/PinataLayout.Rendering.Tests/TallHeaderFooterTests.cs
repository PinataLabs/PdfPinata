using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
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

        header.Should().HaveCount(TallLines);
        body.Max().Should().BeLessThan(header.Min() - PitchOf(header),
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

    private const int Words = 300;

    private static int WordsDrawnWith(int lines, bool inTheFooter)
    {
        var document = new Document();
        var section = ASectionOfBody(document, 0);
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("Body", Words)));
        Fill(inTheFooter ? section.Footers.Primary : section.Headers.Primary, lines);

        var pages = Rendered.Of(document);
        return Enumerable.Range(0, pages.PageCount).Sum(index => BaselinesOfTheWord(pages.Pages[index], "Body").Count);
    }

    [Test, Timeout(60_000)]
    public async Task AFooterLeavingTheBodyLessThanALineStillDrawsEveryWord()
    {
        foreach (var lines in Enumerable.Range(55, 16))
            (await Interruptibly.Run(() => WordsDrawnWith(lines, inTheFooter: true)))
                .Should().Be(Words, $"a footer of {lines} lines may crowd the body, but not lose it or never finish");
    }

    [Test, Timeout(60_000)]
    public async Task AHeaderLeavingTheBodyLessThanALineStillDrawsEveryWord()
    {
        foreach (var lines in Enumerable.Range(55, 16))
            (await Interruptibly.Run(() => WordsDrawnWith(lines, inTheFooter: false)))
                .Should().Be(Words, $"a header of {lines} lines may crowd the body, but not lose it or never finish");
    }
}
