using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using PdfPinata.Text;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A side-wrapped shape that leaves no room beside it moves the text below it, on the same page
///   where the page has room there and on the next where it has not.
/// </summary>
/// <remarks>
///   A baseline is read as its distance below the top of the page. Each document is laid out under
///   a timeout, because a line that never finds its place would hang the host.
/// </remarks>
public class ShapeWithNoRoomBesideTests
{
    private const int LayoutTimeout = 60_000;
    private const double PageHeight = 400;
    private const double Margin = 50;
    private const double BodyWidth = 300;
    private const double BodyHeight = PageHeight - 2 * Margin;
    private const double LineHeight = 11.5;
    private const double FrameHeight = 40;

    /// <summary>How far below the top of its line a baseline is.</summary>
    private const double Ascent = 9.38;

    [Test, Timeout(LayoutTimeout)]
    [Arguments(0)]
    [Arguments(-100)]
    public async Task TheNextParagraphStandsDirectlyBelowTheShape(double left)
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First");
            LeftWrappedFrame(section, left: left);
            section.AddParagraph("Second");
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Second").Should().BeApproximately(Margin + LineHeight + FrameHeight, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AShapeWithRoomBesideItStillHasTheTextBesideIt()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First");
            LeftWrappedFrame(section, left: 200);
            section.AddParagraph("Second");
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Second").Should().BeApproximately(Margin + LineHeight, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(LineHeight + 1, 1)]
    [Arguments(LineHeight - 1, 2)]
    public async Task ThePageBreaksOnlyWhereALineDoesNotFitBelowTheShape(double roomBelow, int pageCount)
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First");
            LeftWrappedFrame(section, height: BodyHeight - LineHeight - roomBelow);
            section.AddParagraph("Second");
        });

        pages.Should().HaveCount(pageCount);
        if (pageCount == 2)
            TopOf(pages[1], "Second").Should().BeApproximately(Margin, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ALineThatClearsOneShapeAndRunsIntoATallerOneMovesPastBoth()
    {
        var pages = await Laid(section =>
        {
            LeftWrappedFrame(section, height: 40);
            LeftWrappedFrame(section, height: 95);
            LeftWrappedFrame(section, height: 60);
            section.AddParagraph("Second");
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Second").Should().BeApproximately(Margin + 95, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ALineMovesOnlyAsFarAsTheFirstPlaceWithRoomBesideTheTallerShape()
    {
        var pages = await Laid(section =>
        {
            LeftWrappedFrame(section, height: 40);
            LeftWrappedFrame(section, height: 100, left: 200);
            section.AddParagraph("Second");
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Second").Should().BeApproximately(Margin + 40, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(ParagraphAlignment.Left)]
    [Arguments(ParagraphAlignment.Justify)]
    [Arguments(ParagraphAlignment.Right)]
    [Arguments(ParagraphAlignment.Center)]
    public async Task AParagraphStartingAboveTheShapeGoesOnBelowIt(ParagraphAlignment alignment)
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 30;
            LeftWrappedFrame(section);
            StartingAbove(section, Words(40)).Format.Alignment = alignment;
        });

        pages.Should().ContainSingle();
        var tops = LineTops(pages[0]).Skip(1).ToList();
        var shapeTop = Margin + LineHeight + 30;
        tops[..2].Should().AllSatisfy(top => (top + LineHeight).Should().BeLessThan(shapeTop + 0.05));
        tops.Should().HaveCountGreaterThan(3);
        for (var idx = 2; idx < tops.Count; idx++)
        {
            tops[idx].Should().BeApproximately(shapeTop + FrameHeight + (idx - 2) * LineHeight, 0.05,
                "the lines below the shape are drawn where they were laid out");
        }

        CountOf(pages, "Body").Should().Be(40);
        pages[0].SelectMany(line => line.Xs).Should().OnlyContain(x => x > Margin - 0.05 && x < Margin + BodyWidth);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ATallWordThatWouldReachTheShapeTakesItsWholeLineBelow()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 15;
            LeftWrappedFrame(section);
            var paragraph = section.AddParagraph();
            paragraph.Format.SpaceBefore = -15;
            paragraph.AddText("Small ");
            paragraph.AddFormattedText("Tall").Size = 30;
        });

        pages.Should().ContainSingle();
        BaselineOf(pages[0], "Small").Should().BeApproximately(BaselineOf(pages[0], "Tall"), 0.05);
        BaselineOf(pages[0], "Small").Should().BeGreaterThan(Margin + LineHeight + 15 + FrameHeight);
        CountOf(pages, "Small").Should().Be(1);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AListItemMovedBelowTheShapeTakesOneNumber()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 15;
            LeftWrappedFrame(section);
            var item = section.AddParagraph();
            item.Format.ListInfo.ListType = ListType.NumberList1;
            item.Format.SpaceBefore = -15;
            item.AddText("Small ");
            item.AddFormattedText("Tall").Size = 30;
            var next = section.AddParagraph("Next");
            next.Format.ListInfo.ListType = ListType.NumberList1;
        });

        pages.Should().ContainSingle();
        BaselineOf(pages[0], NumberLabel('1')).Should().BeApproximately(BaselineOf(pages[0], "Tall"), 0.05);
        BaselineOf(pages[0], NumberLabel('2')).Should().BeApproximately(BaselineOf(pages[0], "Next"), 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task SpaceBeforeIsNotAddedToTheMoveWhereTheShapeAlreadyTakesIt()
    {
        var pages = await Laid(section =>
        {
            LeftWrappedFrame(section);
            section.AddParagraph("Second").Format.SpaceBefore = 25;
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Second").Should().BeApproximately(Margin + FrameHeight, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(0)]
    [Arguments(-LineHeight)]
    [Arguments(-LineHeight - 2)]
    public async Task ABorderedParagraphStandsWhollyBelowTheShape(double spaceBefore)
    {
        const double distance = 4;
        const double shapeTop = Margin + LineHeight + 20;
        IReadOnlyList<StrokedLines.Line> strokes = null;

        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 20;
            LeftWrappedFrame(section);
            var paragraph = section.AddParagraph("Second");
            paragraph.Format.SpaceBefore = spaceBefore;
            paragraph.Format.Borders.Width = 1;
            paragraph.Format.Borders.Distance = distance;
            section.AddParagraph("Third");
        }, pdf => strokes = StrokedLines.Of(pdf.Pages[0]));

        pages.Should().ContainSingle();
        TopOf(pages[0], "Second").Should().BeApproximately(shapeTop + FrameHeight + distance + 1, 0.05);
        var horizontals = strokes.Where(line => line.IsHorizontal).Select(line => PageHeight - line.Y1).Order().ToList();
        horizontals.Should().HaveCount(2);
        horizontals[0].Should().BeInRange(shapeTop + FrameHeight, shapeTop + FrameHeight + 1);
        horizontals[1].Should().BeGreaterThan(TopOf(pages[0], "Second") + LineHeight);
        TopOf(pages[0], "Third").Should().BeApproximately(TopOf(pages[0], "Second") + LineHeight + distance + 1, 0.05,
            "what the paragraph takes of the page is counted from where it stands");
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ParagraphsAfterTheOneMovedFollowOnBelowIt()
    {
        var pages = await Laid(section =>
        {
            LeftWrappedFrame(section);
            section.AddParagraph("Second").Format.SpaceAfter = 10;
            section.AddParagraph("Third");
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Third").Should().BeApproximately(Margin + FrameHeight + LineHeight + 10, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AHeadingKeptWithItsParagraphLeavesWithItWhereOnlyTheHeadingFitsBelow()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First");
            LeftWrappedFrame(section, height: BodyHeight - LineHeight - 2.5 * LineHeight);
            section.AddParagraph("Heading").Format.KeepWithNext = true;
            section.AddParagraph(Words(60)).Format.KeepTogether = true;
        });

        pages.Should().HaveCount(2);
        CountOf(pages[..1], "Heading").Should().Be(0);
        CountOf(pages[1..], "Heading").Should().Be(1);
        CountOf(pages[1..], "Body").Should().Be(60);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AParagraphKeptTogetherLeavesWholeWhereItDoesNotFitBelow()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First");
            LeftWrappedFrame(section, height: BodyHeight - LineHeight - 2.5 * LineHeight);
            section.AddParagraph(Words(60)).Format.KeepTogether = true;
        });

        pages.Should().HaveCount(2);
        CountOf(pages[..1], "Body").Should().Be(0);
        CountOf(pages[1..], "Body").Should().Be(60);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(1.5, 0)]
    [Arguments(2.5, 2)]
    public async Task WidowControlHoldsBelowTheShape(double linesOfRoom, int linesBelow)
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First");
            LeftWrappedFrame(section, height: BodyHeight - LineHeight - linesOfRoom * LineHeight);
            var paragraph = section.AddParagraph(Words(80));
            paragraph.Format.WidowControl = true;
        });

        pages.Should().HaveCount(2);
        LineTops(pages[0]).Should().HaveCount(1 + linesBelow);
        CountOf(pages, "Body").Should().Be(80);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ARightToLeftParagraphMovesBelowTheShapeInTheOrderItReads()
    {
        const string hebrew = "\u05D0\u05D1 \u05D2\u05D3 \u05D4\u05D5";
        var beside = await Laid(section => RightToLeft(section, hebrew));
        var below = await Laid(section =>
        {
            LeftWrappedFrame(section);
            RightToLeft(section, hebrew);
        });

        below.Should().ContainSingle();
        below[0].Should().ContainSingle();
        below[0][0].Xs.Should().Equal(beside[0][0].Xs, "a move down the page changes nothing across it");
        below[0][0].Baseline.Should().BeApproximately(beside[0][0].Baseline + FrameHeight, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(WrapStyle.Left, FrameHeight, 0)]
    [Arguments(WrapStyle.Right, 0, 100)]
    public async Task TheTextOfACellStaysInItsColumnBesideAndBelowAShapeInTheCell(WrapStyle style, double moved, double indent)
    {
        const double columnLeft = Margin + 100;
        var pages = await Laid(section =>
        {
            var table = section.AddTable();
            table.AddColumn(100);
            table.AddColumn(200);
            var cell = table.AddRow().Cells[1];
            var frame = cell.Elements.AddTextFrame();
            LeftWrappedFrame(frame);
            frame.WrapFormat.Style = style;
            cell.AddParagraph(Words(30));
        });

        pages.Should().ContainSingle();
        LineTops(pages[0]).First().Should().BeApproximately(Margin + moved, 0.05);
        pages[0].Should().HaveCountGreaterThan(2);
        pages[0].Take(2).Should().AllSatisfy(line => line.Xs.Min().Should().BeApproximately(columnLeft + indent, 0.05));
        pages[0].Last().Xs.Min().Should().BeApproximately(columnLeft, 0.05);
        CountOf(pages, "Body").Should().Be(30);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(TabAlignment.Left)]
    [Arguments(TabAlignment.Right)]
    [Arguments(TabAlignment.Center)]
    [Arguments(TabAlignment.Decimal)]
    public async Task ALineWithATabMovesWholeWhereTheTextAfterTheTabReachesTheShape(TabAlignment alignment)
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 15;
            LeftWrappedFrame(section);
            var paragraph = section.AddParagraph();
            paragraph.Format.SpaceBefore = -15;
            paragraph.Format.TabStops.AddTabStop(150, alignment);
            paragraph.AddText("Small");
            paragraph.AddTab();
            paragraph.AddFormattedText("Tall").Size = 30;
        });

        pages.Should().ContainSingle();
        var line = pages[0].Should().HaveCount(2).And.Subject.Last();
        line.Baseline.Should().BeGreaterThan(Margin + LineHeight + 15 + FrameHeight);
        line.Xs.Should().HaveCount(2);
        line.Xs[1].Should().BeGreaterThan(Margin + 80, "the tab still sets the text at its stop");
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AWordIsNotHyphenatedToKeepHalfOfItAboveTheShape()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 20;
            LeftWrappedFrame(section);
            var paragraph = section.AddParagraph("Small\u00ADTall");
            paragraph.Format.SpaceBefore = -14;
            paragraph.Format.Borders.Bottom.Width = 1;
            paragraph.Format.Borders.DistanceFromBottom = 5;
        });

        pages.Should().ContainSingle();
        var line = pages[0].Should().HaveCount(2).And.Subject.Last();
        line.Baseline.Should().BeGreaterThan(Margin + LineHeight + 20 + FrameHeight);
        line.Runs.Should().HaveCount(2, "the word is drawn in one line, without a hyphen");
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ThePageKeepsNoBorderForLinesTakenBackFromBelowTheShape()
    {
        const double shapeTop = Margin + LineHeight + 40;
        IReadOnlyList<StrokedLines.Line> strokes = null;

        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 40;
            LeftWrappedFrame(section, height: Margin + BodyHeight - shapeTop - 1.5 * LineHeight);
            var paragraph = section.AddParagraph();
            for (var line = 0; line < 5; line++)
            {
                if (line > 0)
                    paragraph.AddLineBreak();
                paragraph.AddText("Body");
            }

            paragraph.Format.SpaceBefore = -40;
            paragraph.Format.WidowControl = true;
            paragraph.Format.Borders.Left.Width = 1;
        }, pdf => strokes = StrokedLines.Of(pdf.Pages[0]));

        pages.Should().HaveCount(2);
        CountOf(pages[..1], "Body").Should().Be(3);
        CountOf(pages[1..], "Body").Should().Be(2);
        strokes.Where(line => line.IsVertical).Should().ContainSingle()
            .Which.Bottom.Should().BeGreaterThan(PageHeight - shapeTop - 0.05, "the border ends with the last line above the shape");
    }

    private static Paragraph StartingAbove(Section section, string text)
    {
        var paragraph = section.AddParagraph(text);
        paragraph.Format.SpaceBefore = -30;
        return paragraph;
    }

    private static void RightToLeft(Section section, string text)
    {
        var paragraph = section.AddParagraph(text);
        paragraph.Format.TextDirection = BidiParagraphDirection.RightToLeft;
        paragraph.Format.Alignment = ParagraphAlignment.Right;
    }

    /// <summary>
    ///   A frame the text is to run down the left of, which at the default <paramref name="left"/>
    ///   is at the margin and leaves it no room there.
    /// </summary>
    private static void LeftWrappedFrame(Section section, double height = FrameHeight, double left = 0) =>
        LeftWrappedFrame(section.AddTextFrame(), height, left);

    private static void LeftWrappedFrame(TextFrame frame, double height = FrameHeight, double left = 0)
    {
        frame.Width = 100;
        frame.Height = height;
        frame.RelativeVertical = RelativeVertical.Line;
        frame.RelativeHorizontal = RelativeHorizontal.Margin;
        frame.Left = Unit.FromPoint(left);
        frame.WrapFormat.Style = WrapStyle.Left;
    }

    private static string Words(int count) => string.Join(" ", Enumerable.Repeat("Body", count));

    private sealed record DrawnLine(double Baseline, IReadOnlyList<double> Xs, IReadOnlyList<IReadOnlyList<int>> Runs);

    /// <summary>The lines of each page, top down, of a document with the given content.</summary>
    private static Task<List<List<DrawnLine>>> Laid(Action<Section> fill, Action<PdfDocument> inspect = null)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;
        var section = document.AddSection();
        section.PageSetup.PageWidth = Unit.FromPoint(BodyWidth + 2 * Margin);
        section.PageSetup.PageHeight = Unit.FromPoint(PageHeight);
        section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromPoint(Margin);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromPoint(Margin);
        fill(section);

        return Interruptibly.Run(() =>
        {
            var pdf = Rendered.Of(document);
            inspect?.Invoke(pdf);
            return pdf.Pages.Cast<PdfPage>().Select(LinesOf).ToList();
        });
    }

    private static List<DrawnLine> LinesOf(PdfPage page) =>
    [
        .. Glyphs.PlacedOn(page)
            .GroupBy(run => Math.Round(run.Y, 1))
            .OrderByDescending(line => line.Key)
            .Select(line => new DrawnLine(PageHeight - line.First().Y, [.. line.Select(run => run.X)], [.. line.Select(run => run.Run)]))
    ];

    private static IEnumerable<double> LineTops(List<DrawnLine> page) => page.Select(line => line.Baseline - Ascent);

    private static double TopOf(List<DrawnLine> page, string word) => BaselineOf(page, word) - Ascent;

    private static double BaselineOf(List<DrawnLine> page, string word) => BaselineOf(page, Glyphs.For(word));

    private static double BaselineOf(List<DrawnLine> page, IReadOnlyList<int> run) =>
        page.Single(line => line.Runs.Any(drawn => drawn.SequenceEqual(run))).Baseline;

    /// <summary>
    ///   The label of a numbered item, which is written a byte to a character and so reads as one
    ///   glyph of two bytes.
    /// </summary>
    private static int[] NumberLabel(char digit) => [(digit << 8) | '.'];

    private static int CountOf(IEnumerable<List<DrawnLine>> pages, string word)
    {
        var glyphs = Glyphs.For(word);
        return pages.SelectMany(page => page).SelectMany(line => line.Runs).Count(run => run.SequenceEqual(glyphs));
    }
}
