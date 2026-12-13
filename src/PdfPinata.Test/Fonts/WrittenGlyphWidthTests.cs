using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Content.Objects;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   The widths a font dictionary states are what a viewer moves the pen by after each glyph, so
///   they have to be the widths the text was measured with. They used to be cut down to whole
///   thousandths of an em, which left every glyph of a 2048-unit face up to a thousandth short
///   and a line of a hundred glyphs at 12 pt about a point short of where it was measured to end.
/// </summary>
/// <remarks>
///   A width is written to three decimals of a thousandth of an em, the precision a <c>TJ</c>
///   displacement is written to in the same unit. That holds a glyph within 0.0005 of its advance,
///   and a hundred glyphs at 12 pt within 0.0006 pt, under the 0.001 pt <c>Tc</c> and <c>Tw</c>
///   are written to. Two decimals would let the same line drift 0.006 pt.
/// </remarks>
public class WrittenGlyphWidthTests
{
    private const string Line =
        "When WAVES of Wide Words wrap, a justified line must end where it was measured: "
        + "MMMM WWWW mmmm wwww 0123456789 @%&#";

    private const double FontSize = 12;

    /// <summary>How far a written width may be from the advance it stands for.</summary>
    private const double WidthPrecision = 0.0005;

    [Test]
    [Arguments("Arial", PdfFontEncoding.Unicode)]
    [Arguments("Arial", PdfFontEncoding.WinAnsi)]
    [Arguments(PinnedFontResolver.CffFamilyName, PdfFontEncoding.Unicode)]
    [Arguments(PinnedFontResolver.CffFamilyName, PdfFontEncoding.WinAnsi)]
    public void AViewerAdvancingByTheWrittenWidthsEndsALineWhereItWasMeasured(string family, PdfFontEncoding encoding)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        double measured;
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var font = new XFont(family, FontSize, XFontStyle.Regular, new XPdfFontOptions(encoding));
            measured = gfx.MeasureString(Line, font).Width;
            gfx.DrawString(Line, font, XBrushes.Black, 20, 40);
        }

        var saved = document.Reopened();
        var codes = ShownCodes(saved.Pages[0], encoding);
        var widthOf = WidthsOf(saved, encoding);

        codes.Should().HaveCount(Line.Length, "every character of the line is one glyph in this face");
        var drawn = codes.Sum(code => widthOf(code)) * FontSize / 1000;

        drawn.Should().BeApproximately(measured, Line.Length * FontSize * WidthPrecision / 1000 + 1e-9,
            "a viewer moves the pen by the width the font dictionary states for each glyph");
    }

    [Test]
    public void EveryWidthOfASimpleFontIsTheAdvanceOfItsGlyph()
    {
        var font = new TrueTypeGlyphs(File.ReadAllBytes(
            PathHelper.GetInstance().GetAssetPath("Fonts", "LiberationSans-Regular.ttf")));
        var widthOf = WidthsOf(Saved("Arial", PdfFontEncoding.WinAnsi), PdfFontEncoding.WinAnsi);

        foreach (var character in Line.Distinct())
            widthOf(character).Should().BeApproximately(
                font.AdvanceInThousandths(font.GlyphIndexOf(character)), WidthPrecision,
                "'{0}' is shown by its WinAnsi code, and /Widths states its glyph's advance", character);
    }

    [Test]
    [Arguments(PdfFontEncoding.Unicode)]
    [Arguments(PdfFontEncoding.WinAnsi)]
    public void AFaceOfAThousandUnitsToTheEmStillStatesWholeNumbers(PdfFontEncoding encoding)
    {
        var saved = Saved(PinnedFontResolver.CffFamilyName, encoding);

        var widths = encoding == PdfFontEncoding.Unicode
            ? DescendantOf(saved).Elements.GetArray("/W").Elements.OfType<PdfArray>().SelectMany(run => run.Elements)
            : SimpleFontOf(saved).Elements.GetArray("/Widths").Elements;

        widths.Should().NotBeEmpty().And.AllBeOfType<PdfPinata.Pdf.PdfInteger>(
            "an advance in thousandths of an em is already a whole number, and is written as one");
    }

    // ── Arranging and reading ───────────────────────────────────────────────────────────────────

    private static PdfDocument Saved(string family, PdfFontEncoding encoding)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            var font = new XFont(family, FontSize, XFontStyle.Regular, new XPdfFontOptions(encoding));
            gfx.DrawString(Line, font, XBrushes.Black, 20, 40);
        }

        return document.Reopened();
    }

    /// <summary>
    ///   The character codes the page shows: one byte each for WinAnsi, two for Identity-H.
    /// </summary>
    private static List<int> ShownCodes(PdfPage page, PdfFontEncoding encoding)
    {
        TextOperators.ShowTextOperators(page).Should().Equal([OpCodeName.Tj],
            "one Tj moves the pen by the widths alone, with nothing in between to correct them");

        var shown = TextOperators.ShownStrings(page).Single();
        if (encoding == PdfFontEncoding.WinAnsi)
            return [..shown.Select(ch => (int)ch)];

        return [..Enumerable.Range(0, shown.Length / 2).Select(at => (shown[at * 2] << 8) | shown[at * 2 + 1])];
    }

    /// <summary>
    ///   The width the font dictionary states for a character code, in thousandths of an em.
    /// </summary>
    private static Func<int, double> WidthsOf(PdfDocument document, PdfFontEncoding encoding)
    {
        if (encoding == PdfFontEncoding.WinAnsi)
        {
            var simple = SimpleFontOf(document);
            var first = simple.Elements.GetInteger("/FirstChar");
            var stated = simple.Elements.GetArray("/Widths");
            return code => stated.Elements.GetReal(code - first);
        }

        var widths = new Dictionary<int, double>();
        var w = DescendantOf(document).Elements.GetArray("/W");
        for (var at = 0; at < w.Elements.Count; at += 2)
        {
            var first = w.Elements.GetInteger(at);
            var run = (PdfArray)w.Elements[at + 1];
            for (var offset = 0; offset < run.Elements.Count; offset++)
                widths.Add(first + offset, run.Elements.GetReal(offset));
        }

        return code => widths[code];
    }

    private static PdfDictionary SimpleFontOf(PdfDocument document) =>
        document.Internals.GetAllObjects()
            .OfType<PdfDictionary>()
            .Single(dictionary => dictionary.Elements.GetName("/Subtype") == "/TrueType");

    private static PdfDictionary DescendantOf(PdfDocument document) =>
        document.Internals.GetAllObjects()
            .OfType<PdfDictionary>()
            .Single(dictionary => dictionary.Elements.GetName("/Subtype") == "/Type0")
            .Elements.GetArray("/DescendantFonts").Elements.GetDictionary(0);
}
