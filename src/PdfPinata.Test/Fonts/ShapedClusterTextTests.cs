using System;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.HarfBuzz;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   That shaped text is read back as it was written, where the glyphs and the characters do not
///   pair off: a syllable of Devanagari and an Arabic letter with its dots or vowel marks are each
///   several glyphs, and <c>/ToUnicode</c> gives every one of them all of the characters.
/// </summary>
[TextShaperSensitive]
public class ShapedClusterTextTests
{
    private const string Kitab = "किताब";
    private const string TwoWords = "में किताबें";

    private const string Arabic = PinnedFontResolver.ArabicFamilyName;
    private const string Devanagari = PinnedFontResolver.DevanagariFamilyName;

    // One letter of this is drawn as two glyphs.
    private const string Alaykum = "\u0639\u0644\u064A\u0643\u0645";

    // "Muhammad" with its vowel marks, which the face raises and displaces.
    private const string Muhammad = "\u0645\u064F\u062D\u064E\u0645\u0651\u064E\u062F";

    private const string Salam = "\u0633\u0644\u0627\u0645";

    private static readonly XPoint Origin = new(60, 100);

    [Test]
    [Arguments(Kitab, Devanagari)]
    [Arguments(TwoWords, Devanagari)]
    [Arguments(Salam, Arabic)]
    [Arguments(Alaykum, Arabic)]
    [Arguments(Muhammad, Arabic)]
    [Arguments(Salam + " 12.5 " + Muhammad + " " + Alaykum, Arabic)]
    public void AShapedStringIsReadBackAsItWasWritten(string text, string family)
    {
        using var shaper = new OnlyFor(text);
        using var _ = SeamScope.TextShaper(shaper);

        Read(gfx => gfx.DrawString(text, new XFont(family, 30), XBrushes.Black, Origin)).Should().Be(text);
    }

    [Test]
    [Arguments(Kitab, Devanagari, XTextDirection.LeftToRight)]
    [Arguments(Alaykum, Arabic, XTextDirection.RightToLeft)]
    [Arguments(Muhammad, Arabic, XTextDirection.RightToLeft)]
    public void ARunTheCallerShapedIsReadBackAsItWasWritten(string text, string family, XTextDirection direction)
    {
        var run = Shape(text, family, direction);

        Read(gfx => gfx.DrawShapedRun(run, text, new XFont(family, 30), XBrushes.Black, Origin)).Should().Be(text);
    }

    // The face draws the base of both letters with one glyph, and the dots with another.
    [Test]
    [Arguments("\u0634\u0645\u0633", Salam)]
    [Arguments(Salam, "\u0634\u0645\u0633")]
    [Arguments("\u0636\u0648\u0621", "\u0635\u0628\u0627\u062D")]
    [Arguments("\u0635\u0628\u0627\u062D", "\u0636\u0648\u0621")]
    public void ALetterWithoutDotsIsNotReadAsItsDottedTwin(string first, string second)
    {
        var document = new PdfDocument();
        foreach (var word in new[] { first, second })
        {
            var run = Shape(word, Arabic, XTextDirection.RightToLeft);
            Draw(document, gfx => gfx.DrawShapedRun(run, word, new XFont(Arabic, 30), XBrushes.Black, Origin));
        }

        var pages = document.Reopened().Pages;
        PdfTextExtractor.ExtractText(pages[0]).Should().Be(first);
        PdfTextExtractor.ExtractText(pages[1]).Should().Be(second);
    }

    // Glyph 40 is one of two in the first cluster, then alone for two other letters.
    [Test]
    public void AGlyphAloneForTwoCharactersIsReadAsEach()
    {
        ShapedGlyph[] glyphs = [new(40, 0, 500), new(41, 0, 500), new(40, 1, 500), new(40, 2, 500), new(40, 3, 500)];

        Read(gfx => gfx.DrawShapedRun(new ShapedRun(glyphs, 2048), "abcb", new XFont("Arial", 30),
            XBrushes.Black, Origin)).Should().Be("abcb");
    }

    // A shaper draws a joiner it keeps as the empty glyph of a space.
    [Test]
    public void AJoinerDrawnAsASpaceDoesNotTakeTheMeaningOfTheSpace()
    {
        ShapedGlyph[] glyphs = [new(40, 0, 500), new(3, 1, 0), new(41, 2, 500), new(3, 3, 500), new(42, 4, 500)];

        Read(gfx => gfx.DrawShapedRun(new ShapedRun(glyphs, 2048), "a\u200Db c", new XFont("Arial", 30),
            XBrushes.Black, Origin)).Should().Be("ab c");
    }

    [Test]
    public void OneGlyphForACharacterAboveTheBmpIsLeftToToUnicode()
    {
        const string text = "A \U0001F512 B";
        var font = new XFont(PinnedFontResolver.CffFamilyName, 30);
        var page = DrawnText.PageShowing(gfx => gfx.DrawString(text, font, XBrushes.Black, Origin));

        DrawnText.ContentOf(page).Should().NotContain("ActualText");
        PdfTextExtractor.ExtractText(page.Owner.Reopened().Pages[0]).Should().Be(text);
    }

    [Test]
    public void ANoBreakSpaceDrawnWithTheGlyphOfASpaceSplitsNothing()
    {
        var page = DrawnText.PageShowing(gfx =>
            gfx.DrawString("a b\u00A0c", new XFont("Arial", 30), XBrushes.Black, Origin));

        DrawnText.ContentOf(page).Should().NotContain("ActualText");
    }

    [Test]
    public void AClusterOfSeveralGlyphsForOneCharacterIsReadOnce()
    {
        ShapedGlyph[] glyphs = [new(40, 0, 500), new(41, 1, 500), new(42, 1, 500), new(43, 2, 500)];

        Read(gfx => gfx.DrawShapedRun(new ShapedRun(glyphs, 2048), "abc", new XFont("Arial", 30),
            XBrushes.Black, Origin)).Should().Be("abc");
    }

    // PDFium loses a space that is the whole of an operator between two sequences, so the space has
    // to be inside one of them. This library's own extractor reads it either way.
    [Test]
    public void ASpaceBetweenTwoClustersIsInTheSequenceOfTheFirst()
    {
        var run = Shape(TwoWords, Devanagari, XTextDirection.LeftToRight);
        var page = DrawnText.PageShowing(gfx =>
            gfx.DrawShapedRun(run, TwoWords, new XFont(Devanagari, 30), XBrushes.Black, Origin))
            .Owner.Reopened().Pages[0];

        PdfTextExtractor.ExtractRuns(page)[0].ActualText.Should().Be("में ");
    }

    [Test]
    [Arguments(Kitab, Devanagari, XTextDirection.LeftToRight)]
    [Arguments(Muhammad, Arabic, XTextDirection.RightToLeft)]
    public void ClustersSayNothingInsideASequenceThatSpeaksForThem(string text, string family,
        XTextDirection direction)
    {
        var run = Shape(text, family, direction);
        var document = new PdfDocument();
        Draw(document, gfx =>
        {
            var word = document.Structure.CreateElement(PdfTag.Span);
            word.ActualText = "the whole word";
            using (gfx.BeginMarkedContent(word))
                gfx.DrawShapedRun(run, text, new XFont(family, 30), XBrushes.Black, Origin);
        });

        var page = document.Reopened().Pages[0];
        PdfTextExtractor.ExtractRuns(page).Should().OnlyContain(shown => shown.ActualText == "the whole word");
        PdfTextExtractor.ExtractText(page).Should().Be("the whole word");
    }

    [Test]
    public void ClustersAreNamedInsideAnElementThatDeclaresNothing()
    {
        var run = Shape(Kitab, Devanagari, XTextDirection.LeftToRight);

        Read(gfx =>
        {
            using (gfx.BeginMarkedContent(PdfTag.P))
                gfx.DrawShapedRun(run, Kitab, new XFont(Devanagari, 30), XBrushes.Black, Origin);
        }).Should().Be(Kitab);
    }

    [Test, GoldenImage]
    [Rasterizing]
    [Arguments(TwoWords, Devanagari, XTextDirection.LeftToRight)]
    [Arguments(Muhammad, Arabic, XTextDirection.RightToLeft)]
    public void NamingTheClustersMovesNoGlyph(string text, string family, XTextDirection direction)
    {
        var run = Shape(text, family, direction);
        var font = new XFont(family, 60);
        var document = new PdfDocument();

        // The first page names its clusters and the second, inside a declaration, does not.
        Draw(document, gfx => gfx.DrawShapedRun(run, text, font, XBrushes.Black, Origin));
        Draw(document, gfx =>
        {
            var word = document.Structure.CreateElement(PdfTag.Span);
            word.ActualText = text;
            using (gfx.BeginMarkedContent(word))
                gfx.DrawShapedRun(run, text, font, XBrushes.Black, Origin);
        });

        using var rasterized = new Rasterizations("Out/ShapedCluster");
        var pages = rasterized.Of(document, family.Replace(' ', '_'));

        rasterized.Compare(pages[0], pages[1], () =>
        {
            PageInk.DarkPixelsOf(pages[0]).Should().HaveCountGreaterThan(500);
            pages[0].Compare(pages[1], ErrorMetric.Absolute).Should().Be(0);
        });
    }

    private static string Read(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        Draw(document, draw);
        return PdfTextExtractor.ExtractText(document.Reopened().Pages[0]);
    }

    private static void Draw(PdfDocument document, Action<XGraphics> draw)
    {
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        draw(gfx);
    }

    private static ShapedRun Shape(string text, string family, XTextDirection direction)
    {
        var face = GlobalFontSettings.FontResolver.ResolveTypeface(family, false, false).FaceName;
        using var shaper = new HarfBuzzTextShaper();
        return shaper.Shape(text, new ShapingFont(family, face, "ShapedClusterTextTests/" + face, false, false,
            30, new XFont(family, 30).Metrics.UnitsPerEm, GlobalFontSettings.FontResolver.GetFont(face)),
            direction, null, null);
    }

    /// <summary>
    ///   HarfBuzz for the runs of one string, so that no other test is shaped by it.
    /// </summary>
    private sealed class OnlyFor(string mine) : ITextShaper, IDisposable
    {
        private readonly HarfBuzzTextShaper _shaper = new();

        public ShapedRun Shape(ReadOnlySpan<char> text, ShapingFont font, XTextDirection direction,
            string script, string language) =>
            font.FamilyName is Arabic or Devanagari && mine.AsSpan().IndexOf(text) >= 0
                ? _shaper.Shape(text, font, direction, script, language)
                : null;

        public void Dispose() => _shaper.Dispose();
    }
}
