using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   Two paths through <c>ParagraphRenderer</c> that nothing reached: the named symbols, which
///   are the one kind of element whose text is decided by the renderer rather than carried in the
///   model, and the decimal-aligned tab, which is the only tab whose position depends on what is
///   written after it as well as before.
/// </summary>
public class SymbolAndDecimalTabTests
{
    private static Document ADocumentShowing(params object[] pieces)
    {
        var document = new Document();
        var paragraph = document.AddSection().AddParagraph();
        foreach (var piece in pieces)
        {
            if (piece is string text)
                paragraph.AddText(text);
            else
                paragraph.AddCharacter((SymbolName)piece);
        }
        return document;
    }

    /// <summary>The glyphs a paragraph showing the given text draws, for comparison.</summary>
    private static System.Collections.Generic.IReadOnlyList<int> GlyphsFor(string text) =>
        Glyphs.On(Rendered.FirstPageOf(ADocumentShowing(text)));

    // ----- GetSymbol -------------------------------------------------------------------------

    /// <summary>
    ///   Each named symbol draws the character it stands for. The renderer holds the mapping, so
    ///   the only way to see it is to compare against a paragraph carrying that character as
    ///   text - which is what <see cref="Glyphs"/> exists for, the fonts being Identity-H.
    /// </summary>
    [Test]
    [Arguments(SymbolName.Euro, "€")]
    [Arguments(SymbolName.Copyright, "©")]
    [Arguments(SymbolName.Trademark, "™")]
    [Arguments(SymbolName.RegisteredTrademark, "®")]
    [Arguments(SymbolName.Bullet, "•")]
    [Arguments(SymbolName.Not, "¬")]
    [Arguments(SymbolName.EmDash, "—")]
    [Arguments(SymbolName.EnDash, "–")]
    public void EveryNamedSymbolDrawsTheCharacterItStandsFor(SymbolName symbol, string expected)
    {
        var page = Rendered.FirstPageOf(ADocumentShowing(symbol));

        Glyphs.On(page).Should().Equal(GlyphsFor(expected));
    }

    [Test]
    public void TheSymbolsAreAllDifferentFromOneAnother()
    {
        // A mapping that answered the same character for two of them would satisfy every case
        // above that happened to be checked against the right one, and this catches that.
        var drawn = new[]
        {
            SymbolName.Euro, SymbolName.Copyright, SymbolName.Trademark,
            SymbolName.RegisteredTrademark, SymbolName.Bullet, SymbolName.Not,
            SymbolName.EmDash, SymbolName.EnDash
        }.Select(symbol => string.Join(",", Glyphs.On(Rendered.FirstPageOf(ADocumentShowing(symbol)))));

        drawn.Distinct().Should().HaveCount(8);
    }

    [Test]
    public void ASymbolSitsBetweenTheTextEitherSideOfIt()
    {
        var page = Rendered.FirstPageOf(ADocumentShowing("a", SymbolName.Euro, "b"));

        Glyphs.On(page).Should().Equal(GlyphsFor("a€b"));
    }

    [Test]
    public void ACharacterGivenByNumberDrawsThatCharacter()
    {
        // The default arm: anything that is not one of the named symbols is the character the
        // model carries.
        var document = new Document();
        document.AddSection().AddParagraph().AddCharacter('A');

        Glyphs.On(Rendered.FirstPageOf(document)).Should().Equal(GlyphsFor("A"));
    }

    /// <summary>
    ///   A character beyond ASCII draws itself too. The default arm used to take the character's
    ///   low byte and decode that one byte as UTF-8, which is only the character it was below 128:
    ///   'é' is 0xE9, a lead byte with nothing after it, and came out as U+FFFD, and anything above
    ///   U+00FF lost its high byte before that.
    /// </summary>
    [Test]
    [Arguments('é')]
    [Arguments('ß')]
    [Arguments('Ω')]
    [Arguments('€')]
    public void ACharacterBeyondAsciiGivenByNumberDrawsThatCharacter(char ch)
    {
        var document = new Document();
        document.AddSection().AddParagraph().AddCharacter(ch);

        Glyphs.On(Rendered.FirstPageOf(document)).Should().Equal(GlyphsFor(ch.ToString()));
    }

    [Test]
    public void ACharacterAboveTheBasicMultilingualPlaneIsDrawnWhole()
    {
        // Reachable only through SymbolName, which keeps the whole code where Char keeps 16 bits.
        // The face has no glyph for it, so what is compared is that one character is drawn rather
        // than nothing: the low 16 bits of U+1F600 used to end in a zero byte, which was dropped.
        var document = new Document();
        document.AddSection().AddParagraph().AddCharacter((SymbolName)0x1F600);

        Glyphs.On(Rendered.FirstPageOf(document)).Should().Equal(GlyphsFor("\U0001F600"));
    }

    /// <summary>
    ///   A repeated symbol is drawn once per repeat, and no more. It used to be drawn Count
    ///   squared times - four bullets for a count of two, nine for three - because GetSymbol
    ///   already answers the character as many times as it repeats and the renderer repeated that
    ///   again. The formatter measured Count of them, so the extras were drawn into a width that
    ///   had not been reserved for them. See the backlog spec's finding F17.
    /// </summary>
    [Test]
    [Arguments(1, "•")]
    [Arguments(2, "••")]
    [Arguments(3, "•••")]
    [Arguments(5, "•••••")]
    public void ARepeatedSymbolIsDrawnAsManyTimesAsItSaysItIs(int count, string expected)
    {
        var document = new Document();
        document.AddSection().AddParagraph().AddCharacter(SymbolName.Bullet, count);

        Glyphs.On(Rendered.FirstPageOf(document)).Should().Equal(GlyphsFor(expected));
    }

    [Test]
    public void ARepeatedSymbolTakesTheWidthTheFormatterReservedForIt()
    {
        // The consequence of drawing more than were measured: the text after the symbols has to
        // begin where the symbols actually end.
        var document = new Document();
        var paragraph = document.AddSection().AddParagraph();
        paragraph.AddCharacter(SymbolName.Bullet, 3);
        paragraph.AddText("after");

        var runs = TextBaselines.PositionsOf(Rendered.FirstPageOf(document));
        var reference = new Document();
        var referenceParagraph = reference.AddSection().AddParagraph();
        referenceParagraph.AddText("•••");
        referenceParagraph.AddText("after");
        var expected = TextBaselines.PositionsOf(Rendered.FirstPageOf(reference));

        runs[^1].X.Should().BeApproximately(expected[^1].X, 0.01);
    }

    // ----- the non-breakable blank ------------------------------------------------------------

    [Test]
    public void ANonBreakableBlankDrawsTheNoBreakSpace()
    {
        // It used to have no character at all: the symbol carries no code, so GetSymbol fell to
        // its default arm and answered U+0000, which text normalization drops before a glyph is
        // looked up - so the blank drew nothing and took no room.
        var page = Rendered.FirstPageOf(ADocumentShowing("a", SymbolName.NonBreakableBlank, "b"));

        Glyphs.On(page).Should().Equal(GlyphsFor("a b"));
    }

    [Test]
    public void ANonBreakableBlankTakesTheRoomOfASpace()
    {
        var withTheSymbol = TextBaselines.PositionsOf(
            Rendered.FirstPageOf(ADocumentShowing("a", SymbolName.NonBreakableBlank, "b")));
        var withABlank = TextBaselines.PositionsOf(Rendered.FirstPageOf(ADocumentShowing("a b")));

        withTheSymbol[^1].X.Should().BeApproximately(withABlank[^1].X, 0.01);
    }

    /// <summary>
    ///   A paragraph sixty points wide, which holds "aaaa bbbb" but not "aaaa bbbb cccc", with the
    ///   last two words joined by <paramref name="join"/>.
    /// </summary>
    private static PdfPinata.Pdf.PdfPage ThreeWordsJoinedBy(object join)
    {
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.LeftMargin = Unit.FromPoint(10);
        section.PageSetup.RightMargin = Unit.FromPoint(10);
        section.PageSetup.PageWidth = Unit.FromPoint(80);
        var paragraph = section.AddParagraph();
        paragraph.AddText("aaaa bbbb");
        if (join is string text)
            paragraph.AddText(text);
        else
            paragraph.AddCharacter((SymbolName)join);
        paragraph.AddText("cccc");
        return Rendered.FirstPageOf(document);
    }

    [Test]
    public void ALineIsNotBrokenAtANonBreakableBlank()
    {
        // The breaking blank first, to show the measure really does break between the last two
        // words: "aaaa bbbb" stays together and "cccc" goes down.
        var broken = Glyphs.PlacedOn(ThreeWordsJoinedBy(" "));
        broken[1].Y.Should().Be(broken[0].Y);
        broken[^1].Y.Should().BeLessThan(broken[0].Y);

        // Joined by a blank a line may not be broken at, "bbbb" has to go down with "cccc".
        var joined = Glyphs.PlacedOn(ThreeWordsJoinedBy(SymbolName.NonBreakableBlank));
        joined[1].Y.Should().BeLessThan(joined[0].Y, "\"bbbb\" goes down to the line \"cccc\" is on");
        joined[1].Y.Should().Be(joined[^1].Y);
    }

    [Test]
    public void ARunTooLongForAnyLineIsStillBrokenAtItsNonBreakableBlank()
    {
        // The last resort, as for a word longer than the measure: a run of words joined by
        // non-breakable blanks that no line can hold is set from the start of a line and broken
        // where it has to be, rather than refusing to lay out.
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.LeftMargin = Unit.FromPoint(10);
        section.PageSetup.RightMargin = Unit.FromPoint(10);
        section.PageSetup.PageWidth = Unit.FromPoint(80);
        var paragraph = section.AddParagraph();
        paragraph.AddText("aaaa");
        paragraph.AddCharacter(SymbolName.NonBreakableBlank);
        paragraph.AddText("bbbb");
        paragraph.AddCharacter(SymbolName.NonBreakableBlank);
        paragraph.AddText("cccc");

        var placed = Glyphs.PlacedOn(Rendered.FirstPageOf(document));

        placed[0].Y.Should().BeGreaterThan(placed[^1].Y);
    }

    /// <summary>
    ///   The paragraph of <see cref="ThreeWordsJoinedBy"/>, with "aaaa " written first and the
    ///   last two words joined by <paramref name="join"/> typed as text, in one of the shapes it
    ///   can take at the edge of a leaf.
    /// </summary>
    private static PdfPinata.Pdf.PdfPage ThreeWordsJoinedByTextIn(string shape, int join)
    {
        var joining = ((char)join).ToString();
        var document = new Document();
        var section = document.AddSection();
        section.PageSetup.LeftMargin = Unit.FromPoint(10);
        section.PageSetup.RightMargin = Unit.FromPoint(10);
        section.PageSetup.PageWidth = Unit.FromPoint(80);
        var paragraph = section.AddParagraph();
        paragraph.AddText("aaaa ");
        switch (shape)
        {
            case "a text of its own":
                paragraph.AddText("bbbb");
                paragraph.AddText(joining);
                paragraph.AddText("cccc");
                break;

            case "the end of a run before a link":
                paragraph.AddFormattedText("bbbb" + joining).Font.Italic = true;
                paragraph.AddHyperlink("https://example.com", HyperlinkType.Url).AddText("cccc");
                break;

            case "the start of a run":
                paragraph.AddText("bbbb");
                paragraph.AddFormattedText(joining + "cccc").Font.Bold = true;
                break;

            default:
                throw new System.ArgumentOutOfRangeException(nameof(shape), shape, "No such shape.");
        }
        return Rendered.FirstPageOf(document);
    }

    [Test]
    [Arguments("a text of its own", 0x00A0)]
    [Arguments("the end of a run before a link", 0x00A0)]
    [Arguments("the start of a run", 0x00A0)]
    [Arguments("the end of a run before a link", 0x202F)]
    [Arguments("the end of a run before a link", 0x2007)]
    [Arguments("the end of a run before a link", 0x2011)]
    public void ALineIsNotBrokenAtANoBreakCharacterTypedAsText(string shape, int join)
    {
        // A no-break space in the text is not split into a leaf of its own, so it reaches the
        // renderer at the edge of a word rather than as the symbol - and a line used to be broken
        // there like at any other leaf boundary, splitting "label:" and its no-break space from
        // the link after it. The narrow no-break space, the figure space and the non-breaking
        // hyphen forbid a break just as much.
        var placed = Glyphs.PlacedOn(ThreeWordsJoinedByTextIn(shape, join));

        placed[1].Y.Should().BeLessThan(placed[0].Y, "\"bbbb\" goes down to the line \"cccc\" is on");
        placed[1].Y.Should().Be(placed[^1].Y);
    }

    [Test]
    [Arguments("a text of its own")]
    [Arguments("the end of a run before a link")]
    [Arguments("the start of a run")]
    public void ALineIsBrokenAtASpaceTypedInTheSameShapes(string shape)
    {
        // The control: the same paragraph with an ordinary space in the same place breaks between
        // "bbbb" and "cccc", so "bbbb" moving down above is the join and not the measure.
        var placed = Glyphs.PlacedOn(ThreeWordsJoinedByTextIn(shape, ' '));

        placed[1].Y.Should().Be(placed[0].Y, "\"aaaa bbbb\" fits on the first line");
        placed[^1].Y.Should().BeLessThan(placed[0].Y);
    }

    // ----- the decimal-aligned tab ------------------------------------------------------------

    /// <summary>
    ///   A paragraph with a decimal tab stop, tabbing to it and then writing the number given.
    ///   The renderer has to look ahead past the tab for the decimal separator, because where the
    ///   text starts depends on how much of it comes before the point.
    /// </summary>
    private static Document ANumberOnADecimalTab(string number)
    {
        var document = new Document();
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.TabStops.AddTabStop(Unit.FromCentimeter(6), TabAlignment.Decimal);
        paragraph.AddText("label");
        paragraph.AddTab();
        paragraph.AddText(number);
        return document;
    }

    private static double WhereTheNumberStarts(string number)
    {
        var runs = TextBaselines.PositionsOf(Rendered.FirstPageOf(ANumberOnADecimalTab(number)));
        return runs.Max(run => run.X);
    }

    [Test]
    public void ANumberOnADecimalTabIsSetSoItsPointLandsOnTheStop()
    {
        // The whole point of a decimal tab: however many digits come before the separator, the
        // separator itself is in the same place. A number with more of them therefore starts
        // further left.
        WhereTheNumberStarts("1.5").Should().BeGreaterThan(WhereTheNumberStarts("1234.5"));
    }

    [Test]
    public void TwoNumbersWithTheSameDigitsBeforeThePointStartTogether()
    {
        WhereTheNumberStarts("12.3").Should()
            .BeApproximately(WhereTheNumberStarts("45.6789"), 0.01,
                "what follows the point does not move the point");
    }

    [Test]
    public void ANumberWithNoPointIsTreatedAsThoughItEndedInOne()
    {
        // There is nothing after the separator, so the whole of it sits before the stop - the
        // same place a number with the same digits and a point would start.
        WhereTheNumberStarts("123").Should()
            .BeApproximately(WhereTheNumberStarts("123.4"), 0.01);
    }

    [Test]
    public void ADecimalTabWithNothingAfterItIsStillLaidOut()
    {
        var document = new Document();
        var paragraph = document.AddSection().AddParagraph();
        paragraph.Format.TabStops.AddTabStop(Unit.FromCentimeter(6), TabAlignment.Decimal);
        paragraph.AddText("label");
        paragraph.AddTab();

        var render = () => Rendered.FirstPageOf(document);

        render.Should().NotThrow();
    }

    // The body of these is 300 points wide, starts 50 in, and is set in 10 point text.
    private const double BodyLeft = 50;
    private const double BodyRight = 350;

    /// <summary>The runs drawn, left to right and top down, of a line with a number at a decimal tab.</summary>
    private static System.Collections.Generic.List<(double X, double Y, double Right)> RunsAtADecimalTab(
        double stop, System.Action<Paragraph> fill, System.Action<ParagraphFormat> format = null) =>
    [
        .. Glyphs.PlacedOn(Rendered.FirstPageOf(ADocumentWithADecimalTab(stop, fill, format)))
            .Select(run => (run.X, run.Y, run.X + run.Run.Sum(WidthOfGlyph)))
    ];

    private static Document ADocumentWithADecimalTab(
        double stop, System.Action<Paragraph> fill, System.Action<ParagraphFormat> format)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;
        var section = document.AddSection();
        section.PageSetup.PageWidth = Unit.FromPoint(BodyRight + BodyLeft);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromPoint(BodyLeft);
        var paragraph = section.AddParagraph();
        paragraph.Format.TabStops.AddTabStop(Unit.FromPoint(stop), TabAlignment.Decimal);
        format?.Invoke(paragraph.Format);
        fill(paragraph);
        return document;
    }

    /// <summary>Digits are all as wide as one another, and so is everything else these tests measure to an edge.</summary>
    private static double WidthOfGlyph(int glyph) => glyph == Glyphs.For(".")[0] ? 2.78 : 5.56;

    [Test]
    public void WordsAfterANumberAtADecimalTabWrapAtTheRightMargin()
    {
        // The number was passed over without its width, so the line ran on past the margin by it.
        var runs = RunsAtADecimalTab(50, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddText("123456789.123456789 " + string.Join(" ", Enumerable.Repeat("0000", 30)));
        });

        runs.Should().HaveCount(31);
        runs.Max(run => run.Right).Should().BeInRange(BodyRight - 26, BodyRight + 0.1);
        runs[1].X.Should().BeApproximately(runs[0].Right + 2.78, 0.05);
    }

    [Test]
    [Arguments(ParagraphAlignment.Right)]
    [Arguments(ParagraphAlignment.Center)]
    public void AnAlignedLineCountsTheNumberAtItsDecimalTab(ParagraphAlignment alignment)
    {
        var runs = RunsAtADecimalTab(50, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddText("1234.5 0000");
        }, format => format.Alignment = alignment);

        // The line starts with the tab, which takes the room up to where the number begins.
        var lineLeft = runs[0].X - (50 - 4 * 5.56);
        if (alignment == ParagraphAlignment.Right)
            runs[1].Right.Should().BeApproximately(BodyRight, 0.1);
        else
            (lineLeft - BodyLeft).Should().BeApproximately(BodyRight - runs[1].Right, 0.1);
    }

    [Test]
    public void ATabAfterANumberAtADecimalTabGoesToAStopPastItsEnd()
    {
        // The number ends 57.8 points in, past the stop at 55 that is past where it starts.
        var runs = RunsAtADecimalTab(50, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddText("1234.5");
            paragraph.AddTab();
            paragraph.AddText("0000");
        }, format =>
        {
            format.TabStops.AddTabStop(Unit.FromPoint(55));
            format.TabStops.AddTabStop(Unit.FromPoint(150));
        });

        runs[1].X.Should().BeApproximately(BodyLeft + 150, 0.05);
    }

    [Test]
    [Arguments("1234.5012", "", 0)]
    [Arguments("1234", ".5012", 0)]
    [Arguments("1234.5012", "", 20)]
    public void ANumberWhoseDecimalsPassTheRightIndentEndsThereOnItsLine(string first, string second, double indent)
    {
        var runs = RunsAtADecimalTab(290 - indent, paragraph =>
        {
            paragraph.AddText("0000");
            paragraph.AddTab();
            paragraph.AddText(first);
            if (second != "")
                paragraph.AddFormattedText(second, TextFormat.Italic);
        }, format => format.RightIndent = Unit.FromPoint(indent));

        runs.Select(run => run.Y).Distinct().Should().ContainSingle();
        runs[^1].Right.Should().BeApproximately(BodyRight - indent, 0.1);
    }

    [Test]
    public void ANumberWithNoRoomLeftAfterTheTextBeforeItsTabGoesToTheNextLine()
    {
        var runs = RunsAtADecimalTab(290, paragraph =>
        {
            paragraph.AddText(new string('0', 50));
            paragraph.AddTab();
            paragraph.AddText("1234.5012");
        });

        runs.Should().HaveCount(2);
        runs[1].Y.Should().BeLessThan(runs[0].Y);
        runs[1].Right.Should().BeApproximately(BodyRight, 0.1);
    }

    [Test]
    public void ANumberTooLongForItsStopStartsAfterTheTextBeforeTheTab()
    {
        var runs = RunsAtADecimalTab(50, paragraph =>
        {
            paragraph.AddText("0000");
            paragraph.AddTab();
            paragraph.AddText("12345678.5");
        });

        runs[1].X.Should().BeApproximately(runs[0].Right, 0.05);
    }

    [Test]
    public void ANumberThatWouldStartOverTheTextBeforeItsTabGoesToTheNextLine()
    {
        // It ends inside the margin when it is lined up on the stop, but starts before the text ends.
        var runs = RunsAtADecimalTab(290, paragraph =>
        {
            paragraph.AddText(new string('0', 50));
            paragraph.AddTab();
            paragraph.AddText("1234.5");
        });

        runs[1].Y.Should().BeLessThan(runs[0].Y);
    }

    [Test]
    public void ANumberWiderThanTheBodyIsDrawnOnce()
    {
        var runs = RunsAtADecimalTab(290, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddText(new string('1', 80) + ".5");
        });

        runs.Should().ContainSingle();
    }

    [Test]
    public void ALineMeasuredAgainWhenDrawnKeepsTheNumberAtItsDecimalTab()
    {
        // A page number makes the line be measured a second time, when it is drawn.
        var runs = RunsAtADecimalTab(290, paragraph =>
        {
            paragraph.AddPageField();
            paragraph.AddTab();
            paragraph.AddText("1234.5012");
        });

        runs[^1].Right.Should().BeApproximately(BodyRight, 0.1);
    }

    /// <summary>Where the last separator drawn stands in the body, the pieces of the number being adjacent.</summary>
    private static double SeparatorAtADecimalTab(double stop, System.Action<Paragraph> fill)
    {
        var document = ADocumentWithADecimalTab(stop, fill, null);
        var runs = Glyphs.PlacedOn(Rendered.FirstPageOf(document));
        runs.Select(run => run.Y).Distinct().Should().ContainSingle("the number stays on one line");
        for (var i = 1; i < runs.Count; i++)
            runs[i].X.Should().BeApproximately(runs[i - 1].X + runs[i - 1].Run.Sum(WidthOfNumberGlyph), 0.1);

        var (x, _, glyphs) = runs.Last(run => run.Run.Any(IsSeparator));
        var before = glyphs.ToList().FindLastIndex(glyph => IsSeparator(glyph));
        return x + glyphs.Take(before).Sum(WidthOfNumberGlyph) - BodyLeft;
    }

    private static readonly int Point = Glyphs.For(".")[0];
    private static readonly int Comma = Glyphs.For(",")[0];
    private static readonly int Hyphen = Glyphs.For("-")[0];
    private static readonly int Bracket = Glyphs.For("(")[0];
    private static readonly int Minus = Glyphs.For("\u2212")[0];
    private static readonly int LetterU = Glyphs.For("U")[0];
    private static readonly int LetterS = Glyphs.For("S")[0];
    private static readonly int LetterD = Glyphs.For("D")[0];

    private static bool IsSeparator(int glyph) => glyph == Point || glyph == Comma;

    private static double WidthOfNumberGlyph(int glyph) =>
        IsSeparator(glyph) ? 2.78 :
        glyph == Hyphen || glyph == Bracket ? 3.33 :
        glyph == Minus ? 5.84 :
        glyph == LetterU || glyph == LetterD ? 7.22 :
        glyph == LetterS ? 6.67 : 5.56;

    [Test]
    [Arguments("1234.50")]
    [Arguments("-1234.50")]
    [Arguments("--12.50")]
    [Arguments("-1,234.50")]
    [Arguments("\u22121234.50")]
    [Arguments("(1234.50)")]
    [Arguments("USD-12.50")]
    [Arguments(".50")]
    [Arguments("-.50")]
    [Arguments("12|34.50")]
    [Arguments("1234|.50")]
    [Arguments("1,234|.50")]
    [Arguments("1234.5|0")]
    [Arguments("-|1234.50")]
    [Arguments("-12|34|.50")]
    [Arguments("1234|.|50")]
    public void TheLastSeparatorOfTheWholeNumberStandsAtTheStop(string runs)
    {
        SeparatorAtADecimalTab(100, paragraph =>
        {
            paragraph.AddTab();
            AddRuns(paragraph, runs);
        }).Should().BeApproximately(100, 0.1);
    }

    [Test]
    [Arguments("1234.50")]
    [Arguments("-1234.50")]
    public void ABookmarkBeforeTheNumberDoesNotMoveIt(string number)
    {
        SeparatorAtADecimalTab(100, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddBookmark("one");
            paragraph.AddBookmark("two");
            paragraph.AddText(number);
        }).Should().BeApproximately(100, 0.1);
    }

    /// <summary>Punctuation, or a second number, in another run is not the separator of this one.</summary>
    [Test]
    [Arguments("12.50|.", 2 * 5.56)]
    [Arguments("12.50|,", 2 * 5.56)]
    [Arguments("12.50.", 2 * 5.56)]
    [Arguments("12|.", 2 * 5.56)]
    [Arguments("12.", 2 * 5.56)]
    [Arguments("1.5-|2.5", 5.56)]
    [Arguments("10-|20.5", 2 * 5.56 + 3.33)]
    public void TheNumberIsLinedUpOnItsOwnSeparator(string text, double before)
    {
        var runs = Glyphs.PlacedOn(Rendered.FirstPageOf(ADocumentWithADecimalTab(100, paragraph =>
        {
            paragraph.AddTab();
            AddRuns(paragraph, text);
        }, null)));

        runs[0].X.Should().BeApproximately(BodyLeft + 100 - before, 0.1);
    }

    [Test]
    public void ABookmarkBeforeAFootnoteAndANumberDoesNotMoveThem()
    {
        var with = RunsAtADecimalTab(100, paragraph => AddNoteAndNumber(paragraph, true));
        var without = RunsAtADecimalTab(100, paragraph => AddNoteAndNumber(paragraph, false));

        with.Should().Equal(without);

        static void AddNoteAndNumber(Paragraph paragraph, bool bookmark)
        {
            paragraph.AddTab();
            if (bookmark)
                paragraph.AddBookmark("one");
            paragraph.AddFootnote("note");
            paragraph.AddText("12.50");
        }
    }

    /// <summary>Every other run is bold, whose digits and stops are as wide as the regular ones.</summary>
    private static void AddRuns(Paragraph paragraph, string runs)
    {
        var bold = false;
        foreach (var run in runs.Split('|'))
        {
            if (bold)
                paragraph.AddFormattedText(run, TextFormat.Bold);
            else
                paragraph.AddText(run);
            bold = !bold;
        }
    }

    [Test]
    [Arguments(270)]
    [Arguments(290)]
    [Arguments(299)]
    public void ANegativeNumberWhoseDecimalsPassTheMarginIsMovedLeftWhole(double stop)
    {
        var runs = RunsAtADecimalTab(stop, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddText("-1234.5012");
        });

        runs.Should().HaveCount(2, "the minus is drawn on its own");
        runs[1].Y.Should().Be(runs[0].Y);
        runs[1].X.Should().BeApproximately(runs[0].X + 3.33, 0.1);
        runs[1].Right.Should().BeApproximately(System.Math.Min(BodyRight, BodyLeft + stop + 2.78 + 4 * 5.56), 0.1);
    }

    [Test]
    public void ANegativeNumberWithNoRoomLeftOnTheLineGoesToTheNextWhole()
    {
        var runs = RunsAtADecimalTab(290, paragraph =>
        {
            paragraph.AddText(new string('0', 48));
            paragraph.AddTab();
            paragraph.AddText("-1234.5012");
        });

        runs.Should().HaveCount(3);
        runs[1].Y.Should().BeLessThan(runs[0].Y);
        runs[2].Y.Should().Be(runs[1].Y);
    }

    /// <summary>A hyphen after a digit ends the number, and one with no digit after it is not a sign.</summary>
    [Test]
    [Arguments("1.5-2.5", 1 * 5.56)]
    [Arguments("10-20", 2 * 5.56 + 3.33)]
    [Arguments("-10-20", 3.33 + 2 * 5.56 + 3.33)]
    [Arguments("- 12.50", 3.33)]
    [Arguments("-", 3.33)]
    [Arguments("U-U", 7.22 + 3.33)]
    [Arguments("U-D-12", 7.22 + 3.33)]
    [Arguments("1234", 4 * 5.56)]
    [Arguments("-1234", 3.33 + 4 * 5.56)]
    public void WhatIsNotOneNumberStartsTheWidthOfItsFirstPieceBeforeTheStop(string text, double before)
    {
        var runs = RunsAtADecimalTab(100, paragraph =>
        {
            paragraph.AddTab();
            paragraph.AddText(text);
        });

        runs[0].X.Should().BeApproximately(BodyLeft + 100 - before, 0.1);
    }

    [Test]
    public void ADecimalTabFollowedByWordsRatherThanANumberIsStillLaidOut()
    {
        var render = () => Rendered.FirstPageOf(ANumberOnADecimalTab("no digits here"));

        render.Should().NotThrow();
    }
}
