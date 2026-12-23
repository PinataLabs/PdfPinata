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

    // ----- a strip beside the shape, narrower than the next word (#594) ---------------------------

    [Test, Timeout(LayoutTimeout)]
    [Arguments(5, WrapStyle.Left)]
    [Arguments(15, WrapStyle.Left)]
    [Arguments(22, WrapStyle.Left)]
    [Arguments(5, WrapStyle.Right)]
    [Arguments(22, WrapStyle.Right)]
    public async Task AParagraphWhoseFirstWordIsWiderThanTheStripStandsDirectlyBelowTheShape(double strip, WrapStyle style)
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, strip, style: style);
            section.AddParagraph(Words(4));
        });

        pages.Should().ContainSingle();
        var line = pages[0].Should().ContainSingle().Subject;
        TopOf(line).Should().BeApproximately(Margin + FrameHeight, 0.05);
        line.Xs.Should().HaveCount(4);
        line.Xs[0].Should().BeApproximately(Margin, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(WrapStyle.Left, Margin)]
    [Arguments(WrapStyle.Right, Margin + BodyWidth - 26)]
    public async Task AStripTheWordFitsInHasTextBesideTheShape(WrapStyle style, double x)
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 26, style: style);
            section.AddParagraph(Words(8));
        });

        pages.Should().ContainSingle();
        TopOf(pages[0][0]).Should().BeApproximately(Margin, 0.05);
        pages[0].Take(4).Should().AllSatisfy(line => line.Xs.Should().ContainSingle().Which.Should().BeApproximately(x, 0.05));
        pages[0].Should().HaveCount(5);
        pages[0][4].Xs.Should().HaveCount(4);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(ParagraphAlignment.Left)]
    [Arguments(ParagraphAlignment.Justify)]
    [Arguments(ParagraphAlignment.Right)]
    [Arguments(ParagraphAlignment.Center)]
    public async Task ALongWordLaterInTheParagraphMovesBelowAndTheWordsBeforeItStay(ParagraphAlignment alignment)
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 26);
            section.AddParagraph("Body Body Considerable Body").Format.Alignment = alignment;
        });

        pages.Should().ContainSingle();
        pages[0].Should().HaveCount(3);
        LineTops(pages[0]).ToArray().Should().BeEquivalentTo([Margin, Margin + LineHeight, Margin + FrameHeight],
            options => options.WithStrictOrdering().Using<double>(c => c.Subject.Should().BeApproximately(c.Expectation, 0.05)).WhenTypeIs<double>());
        pages[0][2].Xs.Should().HaveCount(2);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task TextMovesPastATallerShapeThatLeavesAStripTooNarrowAsWell()
    {
        var pages = await Laid(section =>
        {
            LeftWrappedFrame(section, height: 40);
            LeftWrappedFrame(section, height: 100, left: 5);
            section.AddParagraph(Words(4));
        });

        pages.Should().ContainSingle();
        TopOf(pages[0].Should().ContainSingle().Subject).Should().BeApproximately(Margin + 100, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ALineThatPassesAShortShapeStopsBesideATallerOneWhereItsWordFits()
    {
        var pages = await Laid(section =>
        {
            LeftWrappedFrame(section, height: 40, left: 5);
            LeftWrappedFrame(section, height: 100, left: 60);
            section.AddParagraph(Words(4));
        });

        pages.Should().ContainSingle();
        TopOf(pages[0][0]).Should().BeApproximately(Margin + 40, 0.05);
        pages[0][0].Xs.Should().HaveCount(2);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(LineHeight + 1, 1)]
    [Arguments(LineHeight - 1, 2)]
    public async Task ALineWithNoRoomBelowTheShapeStartsOnTheNextPage(double roomBelow, int pageCount)
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 26, height: BodyHeight - roomBelow);
            section.AddParagraph("Body Considerable Body").Format.WidowControl = false;
        });

        pages.Should().HaveCount(pageCount);
        CountOf(pages, "Considerable").Should().Be(1);
        CountOf(pages[..1], "Body").Should().Be(pageCount == 1 ? 2 : 1);
        if (pageCount == 2)
            TopOf(pages[1], "Considerable").Should().BeApproximately(Margin, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AWordWiderThanTheBodyIsSetOnceBelowTheShape()
    {
        var word = new string('W', 60);
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 5);
            section.AddParagraph(word + " Body");
        });

        pages.Should().ContainSingle();
        CountOf(pages, word).Should().Be(1);
        TopOf(pages[0], word).Should().BeApproximately(Margin + FrameHeight, 0.05);
        TopOf(pages[0], "Body").Should().BeApproximately(Margin + FrameHeight + LineHeight, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ABorderedParagraphTooWideForTheStripStandsWhollyBelowTheShape()
    {
        IReadOnlyList<StrokedLines.Line> strokes = null;
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 5);
            var paragraph = section.AddParagraph("Body");
            paragraph.Format.Borders.Width = 1;
            paragraph.Format.Borders.Distance = 4;
        }, pdf => strokes = StrokedLines.Of(pdf.Pages[0]));

        pages.Should().ContainSingle();
        TopOf(pages[0], "Body").Should().BeApproximately(Margin + FrameHeight + 5, 0.05);
        strokes.Select(line => PageHeight - line.Top).Min().Should().BeInRange(Margin + FrameHeight, Margin + FrameHeight + 1);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments("nothing")]
    [Arguments("empty formatted text")]
    [Arguments("empty hyperlink")]
    public async Task AListItemTooWideForTheStripMovesWithItsNumber(string before)
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 26);
            foreach (var text in new[] { "Body", "Next" })
            {
                var paragraph = section.AddParagraph();
                paragraph.Format.ListInfo.ListType = ListType.NumberList1;
                if (before == "empty formatted text")
                    paragraph.AddFormattedText("");
                else if (before == "empty hyperlink")
                    paragraph.AddHyperlink("nowhere");
                paragraph.AddText(text);
            }
        });

        pages.Should().ContainSingle();
        TopOf(pages[0], "Body").Should().BeApproximately(Margin + FrameHeight, 0.05);
        BaselineOf(pages[0], NumberLabel('1')).Should().BeApproximately(BaselineOf(pages[0], "Body"), 0.05);
        BaselineOf(pages[0], NumberLabel('2')).Should().BeApproximately(BaselineOf(pages[0], "Next"), 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(ListType.NumberList1, 0, "in", 0)]
    [Arguments(ListType.BulletList1, 0, "in", 0)]
    [Arguments(ListType.NumberList1, 20, "in", 0)]
    [Arguments(ListType.NumberList1, 0, "in\tBody", 0)]
    [Arguments(ListType.NumberList1, 0, "in", 100)]
    public async Task AListItemWhoseTabDoesNotFitInTheStripMovesWithItsNumber(ListType type, double indent, string text, double tabStop)
    {
        var below = await Laid(section => Fill(section, true));
        var alone = await Laid(section => Fill(section, false));

        below.Should().ContainSingle();
        below[0].Should().HaveCount(2);
        TopOf(below[0][0]).Should().BeApproximately(TopOf(alone[0][0]) + FrameHeight, 0.05);
        for (var i = 0; i < 2; i++)
        {
            below[0][i].Xs.Should().Equal(alone[0][i].Xs, "the text stands as far from its number as without the shape");
            below[0][i].Runs.Should().BeEquivalentTo(alone[0][i].Runs, options => options.WithStrictOrdering(), "the item takes one number");
        }

        void Fill(Section section, bool withFrame)
        {
            if (withFrame)
                FrameLeaving(section, 26);
            foreach (var item in new[] { text, "Next" })
            {
                var paragraph = section.AddParagraph(item);
                paragraph.Format.ListInfo.ListType = type;
                paragraph.Format.LeftIndent = indent;
                paragraph.Format.FirstLineIndent = -indent;
                if (tabStop > 0)
                    paragraph.Format.TabStops.AddTabStop(tabStop);
            }
        }
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(10, 26)]
    [Arguments(30, 40)]
    public async Task ANumberOfTwoRunsAtADecimalTabMovesBelowTheShapeItWouldReach(double stop, double strip)
    {
        var below = await Laid(section => Fill(section, true));
        var alone = await Laid(section => Fill(section, false));

        below.Should().ContainSingle();
        var line = below[0].Should().ContainSingle().Subject;
        TopOf(line).Should().BeApproximately(Margin + FrameHeight, 0.05);
        line.Xs.Should().Equal(alone[0][0].Xs, "the number still lines up on its stop");

        void Fill(Section section, bool withFrame)
        {
            if (withFrame)
                FrameLeaving(section, strip);
            var paragraph = section.AddParagraph();
            paragraph.Format.TabStops.AddTabStop(stop, TabAlignment.Decimal);
            paragraph.AddTab();
            paragraph.AddText("1234");
            paragraph.AddFormattedText(".5012", TextFormat.Bold);
        }
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task TheWordsAfterANumberAtADecimalTabStopShortOfTheShape()
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 90);
            var paragraph = section.AddParagraph();
            paragraph.Format.TabStops.AddTabStop(30, TabAlignment.Decimal);
            paragraph.AddTab();
            paragraph.AddText("1234.5012 Body Body");
        });

        pages.Should().ContainSingle();
        TopOf(pages[0][0]).Should().BeApproximately(Margin, 0.05);
        foreach (var line in pages[0].Where(line => TopOf(line) < Margin + FrameHeight))
            (line.Xs[^1] + WidthOf(line.Xs.Count == 1 && line.Runs[0].Count == 9 ? "1234.5012" : "Body")).Should().BeLessThan(Margin + 90.05);
        CountOf(pages, "Body").Should().Be(2);
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(TabAlignment.Left, 1)]
    [Arguments(TabAlignment.Right, 1)]
    [Arguments(TabAlignment.Center, 1)]
    [Arguments(TabAlignment.Decimal, 1)]
    [Arguments(TabAlignment.Left, 2)]
    public async Task ALeadingTabMovesWithTheWordAfterIt(TabAlignment alignment, int tabs)
    {
        var below = await Laid(section => Fill(section, true));
        var alone = await Laid(section => Fill(section, false));

        below.Should().ContainSingle();
        var line = below[0].Should().ContainSingle().Subject;
        TopOf(line).Should().BeApproximately(Margin + FrameHeight, 0.05);
        line.Xs.Should().Equal(alone[0][0].Xs, "the tab still sets the text at its stop");

        void Fill(Section section, bool withFrame)
        {
            if (withFrame)
                FrameLeaving(section, 26);
            var paragraph = section.AddParagraph();
            if (tabs > 1)
                paragraph.Format.TabStops.AddTabStop(20);
            paragraph.Format.TabStops.AddTabStop(100, alignment);
            for (var i = 0; i < tabs; i++)
                paragraph.AddTab();
            paragraph.AddText("Considerable");
        }
    }

    [Test, Timeout(LayoutTimeout)]
    [Arguments(10)]
    [Arguments(20)]
    public async Task AWordOfTwoRunsIsNeitherDrawnOverTheShapeNorBrokenBetweenThem(double secondSize)
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 26);
            var paragraph = section.AddParagraph("Body ");
            paragraph.AddText("Body");
            paragraph.AddFormattedText("word", TextFormat.Bold).Size = secondSize;
        });

        pages.Should().ContainSingle();
        pages[0].Should().HaveCount(2);
        TopOf(pages[0][0]).Should().BeApproximately(Margin, 0.05);
        pages[0][1].Runs.Should().HaveCount(2);
        pages[0][1].Baseline.Should().BeGreaterThan(Margin + FrameHeight + Ascent - 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task AWordOfTwoRunsWhoseTallerHalfReachesTheShapeMovesWhole()
    {
        var pages = await Laid(section =>
        {
            section.AddParagraph("First").Format.SpaceAfter = 15;
            FrameLeaving(section, 26);
            var paragraph = section.AddParagraph("Body");
            paragraph.Format.SpaceBefore = -15;
            paragraph.AddFormattedText("Tall").Size = 30;
        });

        pages.Should().ContainSingle();
        pages[0].Should().HaveCount(2);
        pages[0][1].Runs.Should().HaveCount(2);
        pages[0][1].Baseline.Should().BeGreaterThan(Margin + LineHeight + 15 + FrameHeight);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ABookmarkBeforeTheWordLeavesNoEmptyLineBesideTheShape()
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 5, height: 100);
            var paragraph = section.AddParagraph();
            paragraph.AddBookmark("mark");
            paragraph.AddText("Body");
        });

        TopOf(pages[0], "Body").Should().BeApproximately(Margin + 100, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task ALineBreakBesideTheShapeIsALineThere()
    {
        var pages = await Laid(section =>
        {
            FrameLeaving(section, 26);
            var paragraph = section.AddParagraph();
            paragraph.AddLineBreak();
            paragraph.AddText("Body");
        });

        TopOf(pages[0], "Body").Should().BeApproximately(Margin + LineHeight, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task TheTextOfACellMovesBelowAShapeThatLeavesAStripTooNarrow()
    {
        var pages = await Laid(section =>
        {
            var table = section.AddTable();
            table.LeftPadding = table.RightPadding = 0;
            table.AddColumn(100);
            table.AddColumn(110);
            var cell = table.AddRow().Cells[1];
            var frame = cell.Elements.AddTextFrame();
            LeftWrappedFrame(frame);
            frame.WrapFormat.Style = WrapStyle.Right;
            cell.AddParagraph(Words(2));
        });

        pages.Should().ContainSingle();
        var line = pages[0].Should().ContainSingle().Subject;
        TopOf(line).Should().BeApproximately(Margin + FrameHeight, 0.05);
        line.Xs[0].Should().BeApproximately(Margin + 100, 0.05);
    }

    [Test, Timeout(LayoutTimeout)]
    public async Task NoWordOfAGeneratedDocumentIsDrawnOverAShapeOrLost()
    {
        string[] words = ["a", "Body", "Considerable", "in", "Straightforwardly", "word"];
        var glyphs = words.Select(word => Glyphs.For(word)).ToList();
        var widths = words.Select(WidthOf).ToList();
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var frames = new List<(double Left, double Height, WrapStyle Style)>();
            for (var i = random.Next(1, 4); i > 0; i--)
                frames.Add((random.Next(0, 200), random.Next(10, 150), random.Next(2) == 0 ? WrapStyle.Left : WrapStyle.Right));
            var texts = new List<string>();
            for (var i = random.Next(1, 4); i > 0; i--)
                texts.Add(string.Join(" ", Enumerable.Range(0, random.Next(1, 40)).Select(_ => words[random.Next(words.Length)])));
            var alignment = (ParagraphAlignment)random.Next(4);

            var pages = await Laid(section =>
            {
                foreach (var (left, height, style) in frames)
                {
                    var frame = section.AddTextFrame();
                    LeftWrappedFrame(frame, height, left);
                    frame.WrapFormat.Style = style;
                }
                foreach (var text in texts)
                    section.AddParagraph(text).Format.Alignment = alignment;
            });

            foreach (var word in words)
            {
                pages.SelectMany(page => page).SelectMany(line => line.Runs).Count(run => run.SequenceEqual(glyphs[Array.IndexOf(words, word)]))
                    .Should().Be(texts.Sum(text => text.Split(' ').Count(w => w == word)), "seed {0}, '{1}'", seed, word);
            }

            foreach (var line in pages[0])
            {
                for (var i = 0; i < line.Runs.Count; i++)
                {
                    var right = line.Xs[i] + widths[glyphs.FindIndex(run => run.SequenceEqual(line.Runs[i]))];
                    foreach (var (left, height, _) in frames.Where(frame => TopOf(line) < Margin + frame.Height - 0.1))
                    {
                        (right <= Margin + left + 0.2 || line.Xs[i] >= Margin + left + 100 - 0.2)
                            .Should().BeTrue("seed {0}: a word from {1} to {2} at {3} stands clear of the frame at {4}, {5} high",
                                seed, line.Xs[i], right, TopOf(line), Margin + left, height);
                    }
                }
            }
        }
    }

    /// <summary>The width of a word in the body's font, read off where the word after it stands.</summary>
    private static double WidthOf(string word)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;
        var paragraph = document.AddSection().AddParagraph(word);
        paragraph.AddFormattedText("x", TextFormat.Bold);
        var placed = Glyphs.PlacedOn(Rendered.FirstPageOf(document));
        return placed[1].X - placed[0].X;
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

    /// <summary>A frame that leaves a strip of the given width between it and the margin on its open side.</summary>
    private static void FrameLeaving(Section section, double strip, double height = FrameHeight, WrapStyle style = WrapStyle.Left)
    {
        var frame = section.AddTextFrame();
        LeftWrappedFrame(frame, height, style == WrapStyle.Left ? strip : 0);
        frame.WrapFormat.Style = style;
        frame.Width = style == WrapStyle.Left ? 100 : BodyWidth - strip;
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

    private static double TopOf(DrawnLine line) => line.Baseline - Ascent;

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
