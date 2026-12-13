using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Pdf;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A header or footer too tall for the margin it sits in leaves room for itself in the body (#521).
/// </summary>
/// <remarks>
///   <para>
///   A footer is drawn up from <see cref="PageSetup.FooterDistance"/>, so one taller than the gap
///   between that and the bottom margin reaches up into the body; a header is drawn down from
///   <see cref="PageSetup.HeaderDistance"/> and reaches down into it the same way. The body used to
///   be laid out between the margins whatever the header and footer held, and its lines were
///   printed through them.
///   </para>
///   <para>
///   The body is paragraphs of the word "Body" and the header and footer paragraphs of "Zulu", so
///   which is which can be read off the glyphs: PinataLayout draws one run per word.
///   </para>
/// </remarks>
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

    private static List<double> BaselinesOf(PdfPage page, string word)
    {
        var glyphs = Glyphs.For(word);
        return Glyphs.PlacedOn(page)
            .Where(placed => placed.Run.SequenceEqual(glyphs))
            .Select(placed => placed.Y)
            .ToList();
    }

    /// <summary>The distance from one line of the furniture to the next.</summary>
    private static double PitchOf(List<double> baselines) =>
        baselines.Max() - baselines.Where(y => y < baselines.Max()).Max();

    private static void TheBodyEndsAboveTheFooter(PdfPage page)
    {
        var body = BaselinesOf(page, "Body");
        var footer = BaselinesOf(page, "Zulu");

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
        var body = BaselinesOf(page, "Body");
        var header = BaselinesOf(page, "Zulu");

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
            BaselinesOf(after.Pages[index], "Body").Should().Equal(BaselinesOf(before.Pages[index], "Body"));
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
        BaselinesOf(pages.Pages[1], "Body").Min().Should().BeLessThan(BaselinesOf(pages.Pages[0], "Body").Min(),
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
        BaselinesOf(pages.Pages[2], "Body").Min().Should().BeLessThan(BaselinesOf(pages.Pages[1], "Body").Min(),
            "an odd page's footer fits in the margin, so its body runs on down to the margin");
    }
}
