using System;
using System.IO;
using AwesomeAssertions;
using PdfPinata.Fonts;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// A composite font with no font program, against Ghostscript.
/// </summary>
/// <remarks>
/// <para>
/// This process sets no font resolver, which the first two tests need. The pages compared with
/// Ghostscript are rendered by <see cref="WithFontResolver"/>, whose resolver serves Liberation
/// Sans for MS Mincho and no face for Ryumin-Light, and whose font fallback names Liberation Sans.
/// </para>
/// <para>
/// Ghostscript draws such a font in the Droid Sans Fallback it carries, and neither it nor this
/// library can be told to use the other's face: given <c>-sCIDFSubstFont</c>, Ghostscript 10.08
/// stops reading the font as a CID font and sets the bytes of the string in Helvetica. So the text
/// is Latin, Greek and Cyrillic, which both faces have, and the tolerances are the difference
/// between two sans-serif designs set in the same places: 4.69 mean and 0.0255 over the threshold,
/// measured. The last two tests show what the tolerances are for. The same text an em apart
/// measured 9.26 and 0.044, and one line of two in the wrong letters 7.58 and 0.037.
/// </para>
/// </remarks>
[Rasterizing]
public class CompositeFontWithoutProgramTests
{
    // Shift-JIS, as 90ms-RKSJ-H reads it: "Hamburgefonstiv" in single bytes, which are half-width
    // CIDs, and then capital Greek and Cyrillic letters in two bytes, which are an em wide.
    private const string Latin = "<48616D6275726765666F6E73746976>";
    private const string GreekAndCyrillic = "<839F83A083A183A283A384408441844284438444>";
    private const string Lines = "BT /F1 24 Tf 12 80 Td {0} Tj 0 -40 Td {1} Tj ET";

    [Test]
    public void APageThatDrawsACompositeFontWithNoProgramAndNoFontResolverSetSaysHowToSetOne()
    {
        GlobalFontSettings.IsFontResolverSet.Should().BeFalse("this process sets no resolver");
        var page = Saved.Open(Saved.Bytes(Page(string.Format(Lines, Latin, GreekAndCyrillic), Japanese("/MS-Mincho")))).Pages[0];

        var render = () => page.ToSKBitmap().Dispose();

        render.Should().Throw<InvalidOperationException>().WithMessage("*FontResolver*");
    }

    [Test]
    public void APageThatShowsSuchAFontOnlyAsInvisibleTextNeedsNoFontResolver()
    {
        GlobalFontSettings.IsFontResolverSet.Should().BeFalse("this process sets no resolver");
        var page = Saved.Open(Saved.Bytes(Page("BT /F1 24 Tf 3 Tr 12 80 Td " + Latin + " Tj ET", Japanese("/MS-Mincho")))).Pages[0];

        var result = page.ToImage(new MemoryStream(), SkiaSharp.SKEncodedImageFormat.Png);

        result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ACompositeFontWithNoProgramIsDrawnInTheFaceTheResolverServesForItsName() =>
        Fidelity.Of(Right("/MS-Mincho"), nameof(ACompositeFontWithNoProgramIsDrawnInTheFaceTheResolverServesForItsName), TwiceTheSize, withFontResolver: true)
            .ShouldBeWithin(meanChannelDifference: 5.5, shareOverThreshold: 0.03);

    [Test]
    public void ACompositeFontWhoseFamilyIsNotServedIsDrawnThroughTheFontFallback() =>
        Fidelity.Of(Right("/Ryumin-Light"), nameof(ACompositeFontWhoseFamilyIsNotServedIsDrawnThroughTheFontFallback), TwiceTheSize, withFontResolver: true)
            .ShouldBeWithin(meanChannelDifference: 5.5, shareOverThreshold: 0.03);

    [Test]
    public void GlyphsSetAnEmApartAreFurtherFromGhostscriptThanTheToleranceAllows()
    {
        // The same text with no /W, so every glyph advances by /DW, against Ghostscript's drawing
        // of the page whose half-width CIDs are half an em.
        var anEmEach = Page(string.Format(Lines, Latin, GreekAndCyrillic), Japanese("/MS-Mincho", halfWidths: false));

        Fidelity.Of(anEmEach, nameof(GlyphsSetAnEmApartAreFurtherFromGhostscriptThanTheToleranceAllows), TwiceTheSize,
            withFontResolver: true, ghostscriptDraws: Right("/MS-Mincho")).MeanChannelDifference.Should().BeGreaterThan(7);
    }

    [Test]
    public void ALineOfTheWrongLettersIsFurtherFromGhostscriptThanTheToleranceAllows()
    {
        // The second line with its first letter moved to the end, so every letter of it is another.
        var shifted = Page(string.Format(Lines, Latin, "<83A083A183A283A3839F84418442844384448440>"), Japanese("/MS-Mincho"));

        Fidelity.Of(shifted, nameof(ALineOfTheWrongLettersIsFurtherFromGhostscriptThanTheToleranceAllows), TwiceTheSize,
            withFontResolver: true, ghostscriptDraws: Right("/MS-Mincho")).MeanChannelDifference.Should().BeGreaterThan(7);
    }

    private static PageRenderOptions TwiceTheSize => new() { Scale = 2 };

    private static PdfDocument Right(string baseFont) => Page(string.Format(Lines, Latin, GreekAndCyrillic), Japanese(baseFont));

    private static Func<PdfDocument, PdfDictionary> Japanese(string baseFont, bool halfWidths = true) => document =>
    {
        var descendant = new PdfDictionary(document);
        descendant.Elements.SetName("/Type", "/Font");
        descendant.Elements.SetName("/Subtype", "/CIDFontType2");
        descendant.Elements.SetName("/BaseFont", baseFont);
        descendant.Elements.SetInteger("/DW", 1000);
        if (halfWidths)
            descendant.Elements["/W"] = new PdfArray(document, new PdfInteger(231), new PdfInteger(632), new PdfInteger(500));
        document.Internals.AddObject(descendant);

        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", "/Type0");
        font.Elements.SetName("/BaseFont", baseFont);
        font.Elements.SetName("/Encoding", "/90ms-RKSJ-H");
        font.Elements["/DescendantFonts"] = new PdfArray(document, descendant.Reference);
        var system = new PdfDictionary(document);
        system.Elements.SetString("/Registry", "Adobe");
        system.Elements.SetString("/Ordering", "Japan1");
        system.Elements.SetInteger("/Supplement", 2);
        descendant.Elements["/CIDSystemInfo"] = system;
        var descriptor = new PdfDictionary(document);
        descriptor.Elements.SetName("/Type", "/FontDescriptor");
        descriptor.Elements.SetName("/FontName", baseFont);
        descriptor.Elements.SetInteger("/Flags", 4);
        descriptor.Elements["/FontBBox"] = new PdfArray(document, new PdfInteger(0), new PdfInteger(-200), new PdfInteger(1000), new PdfInteger(900));
        descriptor.Elements.SetInteger("/ItalicAngle", 0);
        descriptor.Elements.SetInteger("/Ascent", 859);
        descriptor.Elements.SetInteger("/Descent", -140);
        descriptor.Elements.SetInteger("/CapHeight", 700);
        descriptor.Elements.SetInteger("/StemV", 80);
        document.Internals.AddObject(descriptor);
        descendant.Elements["/FontDescriptor"] = descriptor.Reference;
        return font;
    };

    private static PdfDocument Page(string content, Func<PdfDocument, PdfDictionary> font) =>
        HandWritten.Page(content, 400, 120, (document, page) =>
        {
            var added = font(document);
            document.Internals.AddObject(added);
            HandWritten.Resource(document, page, "/Font", "/F1", added);
        });
}
