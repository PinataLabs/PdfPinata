using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using HarfBuzzSharp;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.HarfBuzz;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Fonts;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Interpreter;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   <see cref="XGraphics.DrawShapedRun"/> draws glyphs a caller has already chosen and placed. It
///   must write what <c>DrawString</c> writes for the same glyphs, honour the advances and offsets it
///   is given, and leave behind the subset, the widths and <c>/ToUnicode</c>.
/// </summary>
[TextShaperSensitive]
public class DrawShapedRunTests
{
    private const double Size = 20;
    private static readonly XPoint Origin = new(20, 40);

    // "e" and a combining acute accent, which the face composes into one glyph.
    private const string Composed = "Sh\u0065\u0301p";

    private const string Kerned = "AVATAR To Wave";

    // "salam" in Arabic.
    private const string Salam = "\u0633\u0644\u0627\u0645";

    private static XFont Arial(XFontStyle style = XFontStyle.Regular) => new("Arial", Size, style);

    /// <summary>Shapes as a caller outside the library has to: from the font file's own bytes.</summary>
    private static ShapedRun HarfBuzz(string text, string family = "Arial",
        XTextDirection direction = XTextDirection.LeftToRight)
    {
        var face = GlobalFontSettings.FontResolver.ResolveTypeface(family, false, false).FaceName;
        var font = new XFont(family, Size);

        using var shaper = new HarfBuzzTextShaper();
        return shaper.Shape(text, new ShapingFont(family, face, "DrawShapedRunTests/" + face, false, false,
            Size, font.Metrics.UnitsPerEm, GlobalFontSettings.FontResolver.GetFont(face)), direction, null, null);
    }

    /// <summary>
    ///   One glyph per character at the font's own advance, which is what the library itself does
    ///   with no shaper registered.
    /// </summary>
    private static ShapedRun CharacterByCharacter(string text, string family = "Arial",
        XFontStyle style = XFontStyle.Regular)
    {
        var face = GlobalFontSettings.FontResolver.ResolveTypeface(family,
            (style & XFontStyle.Bold) != 0, (style & XFontStyle.Italic) != 0).FaceName;
        using var stream = new System.IO.MemoryStream(GlobalFontSettings.FontResolver.GetFont(face));
        using var blob = Blob.FromStream(stream);
        using var hbFace = new Face(blob, 0);
        using var hbFont = new Font(hbFace);
        hbFont.SetFunctionsOpenType();

        var glyphs = text.Select((character, index) =>
        {
            hbFont.TryGetGlyph(character, out var glyph);
            return new ShapedGlyph((ushort)glyph, index, hbFont.GetHorizontalGlyphAdvance(glyph));
        }).ToArray();

        return new ShapedRun(glyphs, hbFace.UnitsPerEm);
    }

    private static string ContentOf(Action<XGraphics> draw) => DrawnText.ContentOf(DrawnText.PageShowing(draw));

    private static string RunContent(ShapedRun run, string text, XFont font) =>
        ContentOf(gfx => gfx.DrawShapedRun(run, text, font, XBrushes.Black, Origin));

    private static string StringContent(string text, XFont font) =>
        ContentOf(gfx => gfx.DrawString(text, font, XBrushes.Black, Origin));

    private static PdfDocument Saved(ShapedRun run, string text, string family = "Arial")
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            gfx.DrawShapedRun(run, text, new XFont(family, Size), XBrushes.Black, Origin);

        return document.Reopened(PdfDocumentOpenMode.ReadOnly);
    }

    /// <summary>Installs HarfBuzz for one string, so that no other test is shaped by it.</summary>
    private sealed class OnlyFor(string mine) : ITextShaper, IDisposable
    {
        private readonly HarfBuzzTextShaper _shaper = new();

        public ShapedRun Shape(ReadOnlySpan<char> text, ShapingFont font, XTextDirection direction,
            string script, string language)
            => text.SequenceEqual(mine.AsSpan())
                ? _shaper.Shape(text, font, direction, script, language)
                : null;

        public void Dispose() => _shaper.Dispose();
    }

    // ----- the same content as DrawString ---------------------------------------------------------

    [Test]
    [Arguments("Hello, World", XFontStyle.Regular)]
    [Arguments("Underlined", XFontStyle.Underline | XFontStyle.Strikeout)]
    [Arguments("Bold italic", XFontStyle.BoldItalic)]
    public void ARunWritesWhatDrawStringWritesWithNoShaper(string text, XFontStyle style)
    {
        var font = Arial(style);
        var run = CharacterByCharacter(text, style: style);

        RunContent(run, text, font).Should().Be(StringContent(text, font));
    }

    [Test]
    public void SimulatedBoldAndItalicAreDrawnAsDrawStringDrawsThem()
    {
        var font = new XFont(PinnedFontResolver.DefaultBoldFamilyName, Size,
            XFontStyle.BoldItalic | XFontStyle.Underline);
        const string text = "Simulated";

        var content = RunContent(CharacterByCharacter(text), text, font);

        content.Should().Be(StringContent(text, font));
        content.Should().Contain("2 Tr", "bold is simulated by stroking");
        content.Should().Contain("Tc", "and by spacing the glyphs out");
        content.Should().Contain(" Tm", "italic by leaning the text matrix");
    }

    [Test]
    [Arguments(Kerned)]
    [Arguments(Composed)]
    public void ARunWritesWhatDrawStringWritesWithAShaper(string text)
    {
        using var shaper = new OnlyFor(text);
        using var _ = SeamScope.TextShaper(shaper);
        var font = Arial();

        RunContent(HarfBuzz(text), text, font).Should().Be(StringContent(text, font));
    }

    [Test]
    public void ARightToLeftRunWritesWhatDrawStringWrites()
    {
        using var shaper = new OnlyFor(Salam);
        using var _ = SeamScope.TextShaper(shaper);
        var font = new XFont(PinnedFontResolver.ArabicFamilyName, Size);
        var run = HarfBuzz(Salam, PinnedFontResolver.ArabicFamilyName, XTextDirection.RightToLeft);

        RunContent(run, Salam, font).Should().Be(StringContent(Salam, font));
    }

    // ----- advances and offsets -------------------------------------------------------------------

    [Test]
    public void AnAdvanceThatIsNotTheGlyphsOwnWidthIsMadeUpInTheShowOperator()
    {
        var run = CharacterByCharacter("ab");
        var spaced = new ShapedRun([.. run.Glyphs.Select(glyph =>
            new ShapedGlyph(glyph.GlyphId, glyph.Cluster, glyph.Advance + run.UnitsPerEm / 2.0))], run.UnitsPerEm);

        // Half an em more each, and negative because a TJ number moves the pen back.
        RunContent(spaced, "ab", Arial()).Should().MatchRegex(@"\[<[0-9A-F]{4}> -500 <[0-9A-F]{4}> -500\] TJ");
    }

    [Test]
    public void AnOffsetAndAnAdvanceThatCancelWriteNoEmptyMovement()
    {
        // A pair kerned by the legacy kern table: the second glyph is drawn 76 units to the left
        // and advances by 76 less.
        var run = CharacterByCharacter("11");
        var (first, second) = (run.Glyphs[0], run.Glyphs[1]);
        var kerned = new ShapedRun([
            new ShapedGlyph(first.GlyphId, 0, first.Advance - 76),
            new ShapedGlyph(second.GlyphId, 1, second.Advance - 76, -76)
        ], run.UnitsPerEm);

        // No third number, a "0", between the two that move the second glyph and the closing one.
        RunContent(kerned, "11", Arial()).Should().Contain("[<0014> 37.109  37.109 <0014>] TJ");
    }

    [Test]
    public void DrawStringAppliesTheKerningItsShaperReported()
    {
        using var shaper = new OnlyFor(Kerned);
        using var _ = SeamScope.TextShaper(shaper);

        HarfBuzz(Kerned).Width.Should().BeLessThan(CharacterByCharacter(Kerned).Width);
        StringContent(Kerned, Arial()).Should().Contain("] TJ",
            "the text is measured with its kerning, so it has to be drawn with it");
    }

    // ----- letter spacing ---------------------------------------------------------------------------

    private static string SpacedContent(ShapedRun run, string text, double spacing, XFont font = null) =>
        ContentOf(gfx => gfx.DrawShapedRun(run, text, font ?? Arial(), XBrushes.Black, Origin, spacing));

    [Test]
    public void LetterSpacingIsWrittenAsDrawStringWritesIt()
    {
        const string text = "spaced";
        var format = XStringFormats.Default;
        format.CharacterSpacing = 3;

        var content = SpacedContent(CharacterByCharacter(text), text, 3, Arial(XFontStyle.Underline));

        content.Should().Be(ContentOf(gfx =>
            gfx.DrawString(text, Arial(XFontStyle.Underline), XBrushes.Black, Origin, format)));
        content.Should().Contain("3 Tc").And.NotContain("TJ");
    }

    [Test]
    public void NoLetterSpacingWritesWhatTheRunAloneWrites()
    {
        SpacedContent(HarfBuzz(Kerned), Kerned, 0).Should().Be(RunContent(HarfBuzz(Kerned), Kerned, Arial()));
    }

    // The mark is a glyph of its own in both, and has the letter's cluster in one and its own in the other.
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    public void AMarkIsNotSpacedFromItsBase(int clusterOfTheMark)
    {
        var (letter, mark) = (CharacterByCharacter("b").Glyphs[0], CharacterByCharacter("\u0301").Glyphs[0]);
        ShapedRun Run(double extra) => new([
            new ShapedGlyph(letter.GlyphId, 0, letter.Advance),
            new ShapedGlyph(mark.GlyphId, clusterOfTheMark, extra, -100),
            new ShapedGlyph(letter.GlyphId, 2, letter.Advance + extra)
        ], 2048);

        // Three points of spacing at a size of twenty is 307.2 design units.
        var advances = PenPositionsOf(gfx => gfx.DrawShapedRun(Run(307.2), "b\u0301b", Arial(), XBrushes.Black, Origin));
        var spacing = PenPositionsOf(gfx => gfx.DrawShapedRun(Run(0), "b\u0301b", Arial(), XBrushes.Black, Origin, 3));

        advances.Should().HaveCount(3);
        for (var idx = 0; idx < advances.Length; idx++)
        {
            spacing[idx].X.Should().BeApproximately(advances[idx].X, 0.001, "glyph {0}", idx);
            spacing[idx].Y.Should().BeApproximately(advances[idx].Y, 0.001, "glyph {0}", idx);
        }
    }

    // Painted from left to right, so the mark comes before its base and the space goes after the base.
    [Test]
    public void AMarkIsNotSpacedFromItsBaseInARightToLeftRun()
    {
        const string text = "\u0628\u064E\u0628";
        var run = new ShapedRun([new ShapedGlyph(10, 2, 1000), new ShapedGlyph(11, 1, 0), new ShapedGlyph(10, 0, 1000)],
            2048, XTextDirection.RightToLeft);

        var pens = PenPositionsOf(gfx => gfx.DrawShapedRun(run, text, Arial(), XBrushes.Black, Origin, 3));

        (pens[1].X - pens[0].X).Should().BeApproximately(1000 * Size / 2048 + 3, 0.001);
        (pens[2].X - pens[1].X).Should().BeApproximately(0, 0.001);
    }

    /// <summary>Where the page paints the origin of each glyph.</summary>
    private static XPoint[] PenPositionsOf(Action<XGraphics> draw)
    {
        var device = new RecordingDevice();
        PageRendering.Render(DrawnText.PageShowing(draw).Owner.Reopened().Pages[0], device);
        return [.. device.Fills.Select(fill => new XPoint(fill.Transform.OffsetX, fill.Transform.OffsetY))];
    }

    [Test]
    [Arguments(double.NaN)]
    [Arguments(double.PositiveInfinity)]
    public void LetterSpacingThatIsNotAFiniteNumberThrows(double spacing)
    {
        ((Action)(() => SpacedContent(OneGlyph(68, 0), "a", spacing))).Should().Throw<ArgumentException>()
            .WithParameterName("characterSpacing");
    }

    // ----- what the file says about the glyphs ----------------------------------------------------

    [Test]
    public void ALigatureReadsBackAsAllItsCharacters()
    {
        var document = Saved(HarfBuzz(Composed), Composed);
        var meanings = ShapedFontEmbeddingTests.Meanings(document);

        string.Concat(DrawnText.Glyphs(document.Pages[0]).Select(glyph => meanings[glyph]))
            .Should().Be(Composed);
        meanings.Values.Should().Contain("\u0065\u0301");
        ShapedFontEmbeddingTests.ContentOf(document).Should().Contain("/ActualText");
    }

    [Test]
    public void ARightToLeftRunReadsBackAsItsText()
    {
        var run = HarfBuzz(Salam, PinnedFontResolver.ArabicFamilyName, XTextDirection.RightToLeft);
        var document = Saved(run, Salam, PinnedFontResolver.ArabicFamilyName);
        var meanings = ShapedFontEmbeddingTests.Meanings(document);

        // Painted left to right, so the last character of the word comes first.
        string.Concat(DrawnText.Glyphs(document.Pages[0]).AsEnumerable().Reverse().Select(glyph => meanings[glyph]))
            .Should().Be(Salam);
    }

    [Test]
    public void TheSubsetHoldsTheGlyphsDrawnAndGivesThemTheirWidths()
    {
        var run = HarfBuzz(Composed);
        var document = Saved(run, Composed);
        var drawn = run.Glyphs.Select(glyph => (int)glyph.GlyphId).Distinct().ToArray();

        ShapedFontEmbeddingTests.GlyphsGivenAWidth(document).Should().BeEquivalentTo(drawn);

        var program = new TrueTypeGlyphs(TrueTypeGlyphs.EmbeddedIn(document, _ => true));
        foreach (var glyph in drawn)
            program.LengthOf(glyph).Should().BeGreaterThan(0, "glyph {0} has an outline to draw", glyph);
    }

    // ----- tagged output --------------------------------------------------------------------------

    [Test]
    public void ARunDrawnInAMarkedContentScopeReachesTheStructureTree()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        using (gfx.BeginMarkedContent(PdfTag.P))
            gfx.DrawShapedRun(CharacterByCharacter("Tagged"), "Tagged", Arial(), XBrushes.Black, Origin);

        var saved = document.Reopened(PdfDocumentOpenMode.ReadOnly);
        var content = ShapedFontEmbeddingTests.ContentOf(saved);
        var opened = content.IndexOf("/P <</MCID 0>> BDC", StringComparison.Ordinal);
        var shown = content.IndexOf("Tj", StringComparison.Ordinal);

        opened.Should().BeGreaterThan(-1);
        shown.Should().BeGreaterThan(opened);
        content.IndexOf("EMC", shown, StringComparison.Ordinal).Should().BeGreaterThan(shown);

        var root = saved.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot");
        var element = root.Elements.GetDictionary("/K")
                      ?? root.Elements.GetArray("/K").Elements.GetDictionary(0);
        element.Elements.GetName("/S").Should().Be("/P");
        element.Elements.GetArray("/K").Elements.GetInteger(0).Should().Be(0);
    }

    // ----- what is refused ------------------------------------------------------------------------

    private static Action Drawing(ShapedRun run, string text, XFont font) =>
        () => RunContent(run, text, font);

    private static ShapedRun OneGlyph(ushort glyph, int cluster, double advance = 1000, int unitsPerEm = 2048) =>
        new([new ShapedGlyph(glyph, cluster, advance)], unitsPerEm);

    [Test]
    public void AGlyphTheFaceDoesNotHaveThrowsAndSaysWhich()
    {
        Drawing(OneGlyph(65000, 0), "a", Arial()).Should().Throw<ArgumentException>()
            .WithMessage("*Glyph 0 of the run has glyph ID 65000*");
    }

    [Test]
    [Arguments(-1)]
    [Arguments(1)]
    public void AClusterOutsideTheTextThrowsAndSaysWhich(int cluster)
    {
        Drawing(OneGlyph(68, cluster), "a", Arial()).Should().Throw<ArgumentException>()
            .WithMessage($"*Glyph 0 of the run has cluster {cluster}*length 1*");
    }

    [Test]
    public void ARunInOtherDesignUnitsThanTheFaceThrows()
    {
        Drawing(OneGlyph(68, 0, unitsPerEm: 1000), "a", Arial()).Should().Throw<ArgumentException>()
            .WithMessage("*1000*2048*");
    }

    [Test]
    public void AnAdvanceThatIsNotANumberThrows()
    {
        Drawing(OneGlyph(68, 0, double.NaN), "a", Arial()).Should().Throw<ArgumentException>()
            .WithMessage("*Glyph 0*finite*");
    }

    [Test]
    public void AWinAnsiFontIsRefused()
    {
        var font = new XFont("Arial", Size, XFontStyle.Regular, XPdfFontOptions.WinAnsiDefault);

        Drawing(OneGlyph(68, 0), "a", font).Should().Throw<ArgumentException>()
            .WithMessage("*PdfFontEncoding.Unicode*");
    }

    [Test]
    public void NullArgumentsAreRefused()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var run = OneGlyph(68, 0);

        ((Action)(() => gfx.DrawShapedRun(null, "a", Arial(), XBrushes.Black, Origin)))
            .Should().Throw<ArgumentNullException>().WithParameterName("run");
        ((Action)(() => gfx.DrawShapedRun(run, null, Arial(), XBrushes.Black, Origin)))
            .Should().Throw<ArgumentNullException>().WithParameterName("text");
        ((Action)(() => gfx.DrawShapedRun(run, "a", null, XBrushes.Black, Origin)))
            .Should().Throw<ArgumentNullException>().WithParameterName("font");
        ((Action)(() => gfx.DrawShapedRun(run, "a", Arial(), null, Origin)))
            .Should().Throw<ArgumentNullException>().WithParameterName("brush");
    }

    [Test]
    public void AnEmptyRunWritesNothing()
    {
        var page = DrawnText.PageShowing(gfx =>
            gfx.DrawShapedRun(ShapedRun.Empty(2048), "", Arial(XFontStyle.Underline), XBrushes.Black, Origin));

        DrawnText.ContentOf(page).Should().Be(ContentOf(_ => { }));
        var fonts = page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/Font");
        (fonts?.Elements.Count ?? 0).Should().Be(0, "no font is registered for glyphs that were not drawn");
    }
}
