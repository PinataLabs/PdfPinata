using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Type 3 fonts, whose glyphs are content streams of <c>/CharProcs</c> run under <c>/FontMatrix</c>.
/// </summary>
/// <remarks>
/// <c>/T3</c> has a matrix of a hundredth, so a glyph 100 units wide is one em, and its codes
/// <c>a</c>, <c>b</c> and <c>c</c> draw the glyphs of those names, each advancing by one em.
/// The page is 200 by 100 and its y runs down on the device, so (x, y) lands at (x, 100 - y).
/// </remarks>
public class Type3FontTests
{
    private const string Square = "0 0 100 100 re f";

    private static Drawn Type3(string content, string a, string b = Square, string matrix = "[0.01 0 0 0.01 0 0]",
        Action<PdfDocument, PdfDictionary, PdfDictionary> more = null) =>
        Drawn.Saved(content, (document, resources) =>
        {
            var font = Font(document, matrix, ("/a", a), ("/b", b));
            Drawn.Add(document, resources, "/Font", "/T3", font);
            more?.Invoke(document, resources, font);
        });

    private static PdfDictionary Font(PdfDocument document, string matrix, params (string Name, string Content)[] glyphs)
    {
        var charProcs = Drawn.Object(document, glyphs
            .Select(glyph => (glyph.Name, (object)Drawn.Stream(document, glyph.Content)))
            .ToArray());
        return Drawn.Object(document,
            ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 100 100]"), ("/FontMatrix", matrix),
            ("/CharProcs", charProcs), ("/Encoding", "<< /Differences [97 /a /b /c] >>"),
            ("/FirstChar", "97"), ("/LastChar", "99"), ("/Widths", "[100 100 100]"));
    }

    /// <summary>
    /// A font of one glyph, <c>a</c>, written as objects for a page that is not saved: one whose
    /// numbers PDF cannot write, or that <see cref="FormXObjectTests.Layered"/> draws.
    /// </summary>
    private static PdfDictionary Unsaved(PdfDocument document, string glyph, PdfArray matrix = null)
    {
        var charProcs = new PdfDictionary(document);
        charProcs.Elements["/a"] = Drawn.Form(document, glyph).Reference;
        var encoding = new PdfDictionary(document);
        encoding.Elements["/Differences"] = new PdfArray(document, new PdfPinata.Pdf.PdfInteger(97), new PdfName("/a"));
        var font = new PdfDictionary(document);
        font.Elements.SetName("/Subtype", "/Type3");
        font.Elements["/CharProcs"] = charProcs;
        font.Elements["/Encoding"] = encoding;
        if (matrix != null)
            font.Elements["/FontMatrix"] = matrix;
        return font;
    }

    [Test]
    public void AGlyphIsItsContentStreamRunUnderTheFontMatrixAndTheTextsPlacement()
    {
        var drawn = Type3("BT /T3 10 Tf 20 30 Td (ab) Tj ET", "100 0 d0 0 0 50 100 re f");

        drawn.Device.Fills.Select(fill => fill.ToString()).Should().Equal(
            "fill nonzero M20,70 L25,70 L25,60 L20,60 Z rgb(0,0,0)",
            "fill nonzero M30,70 L40,70 L40,60 L30,60 Z rgb(0,0,0)");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AGlyphThatBeginsWithD0PaintsInTheColoursItSets()
    {
        var drawn = Type3("0 0 1 rg BT /T3 10 Tf (a) Tj ET", "100 0 d0 1 0 0 rg " + Square);

        drawn.Device.Fills.Single().Paint.Should().Be(new PagePaint(1, 0, 0));
    }

    [Test]
    public void AGlyphThatBeginsWithD1IsAShapePaintedInTheTextsColour()
    {
        var drawn = Type3("0 0 1 rg BT /T3 10 Tf (a) Tj ET 0 0 5 5 re f",
            "100 0 0 0 100 100 d1 1 0 0 rg 0 g /DeviceRGB cs 0 1 0 sc " + Square);

        drawn.Device.Fills.Select(fill => fill.Paint).Should().Equal(new PagePaint(0, 0, 1), new PagePaint(0, 0, 1));
    }

    [Test]
    public void AD1GlyphStrokesInTheTextsFillColour()
    {
        var drawn = Type3("0 0 1 rg 1 0 0 RG BT /T3 10 Tf (a) Tj ET", "100 0 0 0 100 100 d1 0 0 m 100 100 l S");

        drawn.Device.Strokes.Single().Paint.Should().Be(new PagePaint(0, 0, 1));
    }

    [Test]
    public void AD1GlyphIsPaintedInTheTextsFillColourEvenWhereTheModeOnlyStrokes()
    {
        var drawn = Type3("0 0 1 rg 1 0 0 RG BT /T3 10 Tf 1 Tr (a) Tj ET", "100 0 0 0 100 100 d1 " + Square);

        drawn.Device.Fills.Single().Paint.Should().Be(new PagePaint(0, 0, 1));
    }

    [Test]
    public void TheColoursAreUnlockedWhenAD1GlyphEnds()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET 0 1 0 rg 0 0 5 5 re f", "100 0 0 0 100 100 d1 " + Square);

        drawn.Device.Fills.Last().Paint.Should().Be(new PagePaint(0, 1, 0));
    }

    [Test]
    public void WhatAGlyphChangesInTheGraphicsStateIsUndoneWhenItEnds()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET 0 0 5 5 re f", "100 0 d0 1 0 0 rg 5 0 0 5 0 0 cm q q " + Square);

        drawn.Device.Fills.Last().ToString().Should().Be("fill nonzero M0,100 L5,100 L5,95 L0,95 Z rgb(0,0,0)");
        drawn.Device.Calls.Count(call => call.Kind == "save")
            .Should().Be(drawn.Device.Calls.Count(call => call.Kind == "restore"));
    }

    [Test]
    public void AFontMatrixOtherThanAThousandthScalesAndMovesTheGlyph()
    {
        // A matrix of a half, turned upside down and raised: a bitmap font's matrix commonly flips y.
        var drawn = Type3("BT /T3 10 Tf 50 50 Td (a) Tj ET", "1 0 d0 0 0 2 2 re f", matrix: "[0.5 0 0 -0.5 0 1]");

        drawn.Device.Fills.Single().ToString().Should().Be("fill nonzero M50,40 L60,40 L60,50 L50,50 Z rgb(0,0,0)");
    }

    [Test]
    public void AGlyphLooksNamesUpInTheFontsOwnResources()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET", "100 0 d0 /Fm1 Do", more: (document, _, font) =>
        {
            var form = Drawn.Stream(document, "1 0 0 rg " + Square, ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 100 100]"));
            var xObjects = Drawn.Object(document, ("/Fm1", form));
            font.Elements["/Resources"] = Drawn.Object(document, ("/XObject", xObjects)).Reference;
        });

        drawn.Device.Fills.Single().Paint.Should().Be(new PagePaint(1, 0, 0));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AFontWithNoResourcesOfItsOwnLooksNamesUpInThoseOfTheStreamShowingIt()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET", "100 0 d0 /Fm1 Do", more: (document, resources, _) =>
            Drawn.Add(document, resources, "/XObject", "/Fm1",
                Drawn.Stream(document, "1 0 0 rg " + Square, ("/Type", "/XObject"), ("/Subtype", "/Form"),
                    ("/BBox", "[0 0 100 100]"))));

        drawn.Device.Fills.Single().Paint.Should().Be(new PagePaint(1, 0, 0));
    }

    [Test]
    public void ACodeWithNoGlyphIsReportedAndStillAdvances()
    {
        var drawn = Type3("BT /T3 10 Tf (cb) Tj ET", Square);

        drawn.Device.Fills.Single().Origin.X.Should().BeApproximately(10, 1e-9);
        drawn.Problems.Should().Equal("MissingGlyph /T3");
    }

    [Test]
    public void AGlyphThatShowsItselfIsDrawnOnceAndReported()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET", "100 0 d0 " + Square + " BT /T3 1 Tf (a) Tj ET");

        drawn.Device.Fills.Should().HaveCount(1);
        drawn.Problems.Should().Equal("LimitReached /T3");
    }

    [Test]
    public void AGlyphThatShowsAnotherGlyphDrawsBoth()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET", "100 0 d0 BT /T3 50 Tf (b) Tj ET");

        drawn.Device.Fills.Single().ToString().Should().Be("fill nonzero M0,100 L5,100 L5,95 L0,95 Z rgb(0,0,0)");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AGlyphThatDrawsAFormThatShowsTheGlyphStopsThere()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET", "100 0 d0 " + Square + " /Fm1 Do", more: (document, resources, _) =>
            Drawn.Add(document, resources, "/XObject", "/Fm1",
                Drawn.Stream(document, "BT /T3 1 Tf (a) Tj ET", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                    ("/BBox", "[0 0 100 100]"))));

        drawn.Device.Fills.Should().HaveCount(1);
        drawn.Problems.Should().Equal("LimitReached /T3");
    }

    [Test]
    public void GlyphsThatShowEachOtherTwiceStopAtTheContentBudget()
    {
        // Each glyph shows the next twice, so the last of 22 would be shown two million times.
        var glyphs = Enumerable.Range(0, 22)
            .Select(index => ($"/g{index}", index == 21 ? "1 0 d0" : $"1 0 d0 BT /G 1 Tf <{index + 1:x2}{index + 1:x2}> Tj ET"))
            .ToArray();

        var drawn = Drawn.Saved("BT /G 1 Tf <00> Tj ET", (document, resources) =>
        {
            var charProcs = Drawn.Object(document, glyphs
                .Select(glyph => (glyph.Item1, (object)Drawn.Stream(document, glyph.Item2)))
                .ToArray());
            var names = string.Join(" ", glyphs.Select(glyph => glyph.Item1));
            var font = Drawn.Object(document,
                ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 1 1]"), ("/FontMatrix", "[1 0 0 1 0 0]"),
                ("/CharProcs", charProcs), ("/Encoding", $"<< /Differences [0 {names}] >>"),
                ("/FirstChar", "0"), ("/LastChar", "21"), ("/Widths", "[" + string.Concat(Enumerable.Repeat("0 ", 22)) + "]"));
            Drawn.Add(document, resources, "/Font", "/G", font);
        });

        // Each run of a glyph is charged its 30-odd bytes and one, some 2^22 times: twice the budget.
        drawn.Problems.Should().Contain("LimitReached /G");
    }

    [Test]
    public void ALongGlyphShownManyTimesStopsAtTheContentBudget()
    {
        var glyph = "100 0 d0" + string.Concat(Enumerable.Repeat(" 0 Tc", 4000));
        var shown = "(" + new string('a', 2000) + ")";

        var drawn = Type3($"BT /T3 1 Tf {shown} Tj {shown} Tj ET", glyph);

        // 4,000 glyphs of 20,008 bytes is about 80 million: the budget runs out five sixths of the way.
        drawn.Problems.Should().Equal("LimitReached /T3");
    }

    [Test]
    public void AGlyphOfFewOperatorsAndALongStringShownManyTimesStopsAtTheContentBudget()
    {
        // Six operators, but showing the glyph walks 100,000 invisible codes. 1,000 of them is
        // 10^8 codes, which an operator count would have charged as 7,000.
        var glyph = "100 0 d0 BT /T3 1 Tf 3 Tr (" + new string('b', 100_000) + ") Tj ET";

        var drawn = Type3("BT /T3 1 Tf (" + new string('a', 1000) + ") Tj ET", glyph);

        drawn.Problems.Should().Equal("LimitReached /T3");
    }

    [Test]
    public void AFontMatrixTooLargeToDrawUnderIsReportedAndDrawsNothing()
    {
        // A matrix as large as a PDF real can be, under a text matrix of 10^300: their product is
        // past what a double holds, though each is not.
        var drawn = Drawn.Page($"BT /T3 10 Tf 1{new string('0', 300)} 0 0 1 0 0 Tm (a) Tj ET", (document, resources) =>
            Drawn.Add(document, resources, "/Font", "/T3", Unsaved(document, Square,
                new PdfArray(document, new PdfReal(3e38), new PdfReal(0), new PdfReal(0), new PdfReal(1), new PdfReal(0), new PdfReal(0)))));

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("InvalidValue /T3");
    }

    [Test]
    public void ASingularFontMatrixIsReportedAsAFontThatCannotBeDrawn()
    {
        var drawn = Type3("BT /T3 10 Tf (a) Tj ET", Square, matrix: "[0 0 0 0 0 0]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedFont /T3");
    }

    [Test]
    public void InvisibleTextRunsNoGlyph()
    {
        var drawn = Type3("BT /T3 10 Tf 3 Tr (a) Tj ET", "100 0 d0 " + Square);

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AModeThatFillsAndClipsDrawsTheGlyphAndDoesNotClip()
    {
        var drawn = Type3("BT /T3 10 Tf 4 Tr (a) Tj ET 0 0 200 100 re f", "100 0 d0 " + Square);

        drawn.Device.Fills.Should().HaveCount(2);
        drawn.Device.Clips.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedFeature /T3");
    }

    [Test]
    public void AModeThatOnlyClipsDrawsNothing()
    {
        var drawn = Type3("BT /T3 10 Tf 7 Tr (a) Tj ET", "100 0 d0 " + Square);

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedFeature /T3");
    }

    [Test]
    public void AGlyphShownInHiddenOptionalContentIsNotRun()
    {
        var drawn = FormXObjectTests.Layered("/OC /L1 BDC BT /T3 10 Tf (a) Tj ET EMC",
            (document, configuration, first, _) => configuration.Elements["/OFF"] = new PdfArray(document, first.Reference),
            (document, resources, _, _) => Drawn.Add(document, resources, "/Font", "/T3", Unsaved(document, "100 0 d0 " + Square)));

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ExtractionReadsTheTextShownAndNotTheTextAGlyphShows()
    {
        var page = Drawn.PageOf("BT /T3 10 Tf (ab) Tj ET", (document, resources) =>
        {
            var helvetica = TestFonts.WithoutWidths(document);
            var own = new PdfDictionary(document);
            Drawn.Add(document, own, "/Font", "/F1", helvetica);
            var font = Font(document, "[0.01 0 0 0.01 0 0]",
                ("/a", "100 0 d0 BT /F1 1 Tf (zzz) Tj ET"), ("/b", "100 0 d0 " + Square));
            font.Elements["/Resources"] = own;
            Drawn.Add(document, resources, "/Font", "/T3", font);
        });

        PdfTextExtractor.ExtractText(page.Owner.Reopened().Pages[0]).Should().Be("ab");
    }
}
