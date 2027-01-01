using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   That text read from right to left is extracted in the order it was written, though its glyphs
///   are drawn from left to right. Nothing here is shaped.
/// </summary>
public class RightToLeftTextExtractionTests
{
    private const string Salam = "\u0633\u0644\u0627\u0645";
    private const string Ali = "\u0639\u0644\u064A";
    private const string Shalom = "\u05E9\u05DC\u05D5\u05DD";
    private const string Olam = "\u05E2\u05D5\u05DC\u05DD";
    private const string Marked = "\u0645\u064F\u062D\u064E\u0645\u062F";

    [Test]
    [Arguments(Salam)]
    [Arguments(Salam + " " + Ali)]
    [Arguments(Marked)]
    [Arguments(Salam + " 1,234.5 " + Ali)]
    [Arguments(Salam + " 2026")]
    [Arguments("2026 " + Salam)]
    public void AStringIsReadBackAsItWasWritten(string text) =>
        Extracted(gfx => gfx.DrawString(text, Font(), XBrushes.Black, 60, 100)).Should().Be(text);

    // Hebrew, because the Arabic face has no Latin letters.
    [Test]
    [Arguments(Shalom + " abc def " + Olam)]
    [Arguments("abc " + Shalom + " " + Olam + " def")]
    [Arguments("abc " + Shalom + " " + Olam)]
    public void TextInBothDirectionsIsReadBackAsItWasWritten(string text) =>
        Extracted(gfx => gfx.DrawString(text, new XFont("Arial", 20), XBrushes.Black, 60, 100)).Should().Be(text);

    // The two are drawn alike, so no reader can tell which was written first.
    [Test]
    public void LatinDrawnToTheLeftOfHebrewIsReadFirst() =>
        Extracted(gfx => gfx.DrawString(Shalom + " abc", new XFont("Arial", 20), XBrushes.Black, 60, 100))
            .Should().Be("abc " + Shalom);

    // The same glyphs in the same places, so one answer has to do for both.
    [Test]
    [Arguments(Shalom + " abc 12 " + Olam)]
    [Arguments(Shalom + " 12 abc " + Olam)]
    public void ANumberBesideLatinInsideHebrewIsReadAfterTheLatin(string text) =>
        Extracted(gfx => gfx.DrawString(text, new XFont("Arial", 20), XBrushes.Black, 60, 100))
            .Should().Be(Shalom + " abc 12 " + Olam);

    [Test]
    public void WordsPlacedFromTheRightInReadingOrderAreLeftInThatOrder() =>
        Extracted(gfx =>
        {
            gfx.DrawString(Salam + " ", Font(), XBrushes.Black, 300, 100);
            gfx.DrawString(Ali, Font(), XBrushes.Black, 100, 100);
        }).Should().Be(Salam + " " + Ali);

    [Test]
    public void EachLineIsPutInOrderOnItsOwn() =>
        Extracted(gfx =>
        {
            gfx.DrawString(Salam, Font(), XBrushes.Black, 60, 100);
            gfx.DrawString(Ali, Font(), XBrushes.Black, 60, 140);
        }).Should().Be(Salam + "\n" + Ali);

    [Test]
    public void ARunStillHoldsItsGlyphsInTheOrderTheyAreDrawn()
    {
        var page = Page(gfx => gfx.DrawString(Salam, Font(), XBrushes.Black, 60, 100));

        PdfTextExtractor.ExtractRuns(page)[0].Text.Should().Be("\u0645\u0627\u0644\u0633");
    }

    [Test]
    public void TextRaisedFromTheLineIsStillOnTheLine() =>
        Extracted(gfx =>
        {
            var font = new XFont("Arial", 20);
            gfx.DrawString("x", font, XBrushes.Black, 60, 100);
            gfx.DrawString("2", font, XBrushes.Black, 60 + gfx.MeasureString("x", font).Width, 100,
                new XStringFormat { LineAlignment = XLineAlignment.BaseLine, TextRise = 8 });
        }).Should().Be("x2");

    private static XFont Font() => new(PinnedFontResolver.ArabicFamilyName, 20);

    private static string Extracted(System.Action<XGraphics> draw) =>
        PdfTextExtractor.ExtractText(Page(draw));

    private static PdfPage Page(System.Action<XGraphics> draw) =>
        DrawnText.PageShowing(draw).Owner.Reopened().Pages[0];
}
