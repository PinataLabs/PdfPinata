using System;
using System.IO;
using AwesomeAssertions;
using PdfPinata.Fonts;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Interpreter;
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
/// What Ghostscript draws such a font in is the build's own business: the Windows package carries
/// Droid Sans Fallback and Ubuntu's draws something else, and given <c>-sCIDFSubstFont</c>,
/// Ghostscript 10.08 stops reading the font as a CID font and sets the bytes of the string in
/// Helvetica. So Ghostscript is not asked to draw the font. It draws <see cref="Embedded"/>, a
/// page of the same characters in the same places from Liberation Sans embedded whole, which is
/// the face the resolver serves here. The text is Latin, Greek and Cyrillic, which that face has.
/// What is left is how the two draw one TrueType face: 1.16 mean and 0.0068 over the threshold,
/// measured. The last three tests show what the tolerances are for: the same text an em apart
/// measured 8.57, one line of two in the wrong letters 5.69, and the glyphs drawn at the face's
/// widths and not fitted to the font's 10.22.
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
        Fidelity.Of(Right("/MS-Mincho"), nameof(ACompositeFontWithNoProgramIsDrawnInTheFaceTheResolverServesForItsName), TwiceTheSize,
                withFontResolver: true, ghostscriptDraws: Embedded())
            .ShouldBeWithin(meanChannelDifference: 1.5, shareOverThreshold: 0.009);

    [Test]
    public void ACompositeFontWhoseFamilyIsNotServedIsDrawnThroughTheFontFallback() =>
        Fidelity.Of(Right("/Ryumin-Light"), nameof(ACompositeFontWhoseFamilyIsNotServedIsDrawnThroughTheFontFallback), TwiceTheSize,
                withFontResolver: true, ghostscriptDraws: Embedded())
            .ShouldBeWithin(meanChannelDifference: 1.5, shareOverThreshold: 0.009);

    [Test]
    public void GlyphsSetAnEmApartAreFurtherFromGhostscriptThanTheToleranceAllows()
    {
        // The same text with no /W, so every glyph advances by /DW, against Ghostscript's drawing
        // of the page whose half-width CIDs are half an em.
        var anEmEach = Page(string.Format(Lines, Latin, GreekAndCyrillic), Japanese("/MS-Mincho", halfWidths: false));

        Fidelity.Of(anEmEach, nameof(GlyphsSetAnEmApartAreFurtherFromGhostscriptThanTheToleranceAllows), TwiceTheSize,
            withFontResolver: true, ghostscriptDraws: Embedded()).MeanChannelDifference.Should().BeGreaterThan(4);
    }

    [Test]
    public void ALineOfTheWrongLettersIsFurtherFromGhostscriptThanTheToleranceAllows()
    {
        // The second line with its first letter moved to the end, so every letter of it is another.
        var shifted = Page(string.Format(Lines, Latin, "<83A083A183A283A3839F84418442844384448440>"), Japanese("/MS-Mincho"));

        Fidelity.Of(shifted, nameof(ALineOfTheWrongLettersIsFurtherFromGhostscriptThanTheToleranceAllows), TwiceTheSize,
            withFontResolver: true, ghostscriptDraws: Embedded()).MeanChannelDifference.Should().BeGreaterThan(4);
    }

    [Test]
    public void GlyphsNotFittedToTheirWidthsAreFurtherFromGhostscriptThanTheToleranceAllows() =>
        Fidelity.Of(Right("/MS-Mincho"), nameof(GlyphsNotFittedToTheirWidthsAreFurtherFromGhostscriptThanTheToleranceAllows), TwiceTheSize,
            withFontResolver: true, ghostscriptDraws: Embedded(fitted: false)).MeanChannelDifference.Should().BeGreaterThan(4);

    private static PageRenderOptions TwiceTheSize => new() { Scale = 2 };

    private static PdfDocument Right(string baseFont) => Page(string.Format(Lines, Latin, GreekAndCyrillic), Japanese(baseFont));

    /// <summary>
    /// The page <see cref="Right"/> is, with nothing left to a font resolver: the same characters
    /// from Liberation Sans embedded whole, each CID a character, each glyph placed by a matrix of
    /// its own where the font's width puts it. Half an em for the Latin letters and an em for the
    /// rest, and a glyph is fitted to that as pdf.js and PDFium fit one: squeezed across where the
    /// face's is wider, centred where it is narrower.
    /// </summary>
    /// <param name="fitted">False to draw each glyph at the face's own width where the font's puts it, as this library drew one before it fitted them.</param>
    private static PdfDocument Embedded(bool fitted = true)
    {
        const string text = "Hamburgefonstiv", wide = "\u0391\u0392\u0393\u0394\u0395\u0410\u0411\u0412\u0413\u0414";
        var bytes = Asset("LiberationSans-Regular.ttf");
        var program = PinataLabs.Typography.FontProgram.Load(bytes);
        var glyphs = new byte[2 * 0x500];
        var content = new System.Text.StringBuilder("BT /F1 1 Tf ");
        foreach (var (line, width, y) in new[] { (text, 0.5, 80.0), (wide, 1.0, 40.0) })
        {
            var x = 12.0;
            foreach (var character in line)
            {
                program.TryGetGlyphIdFromCmap(3, 1, character, out var glyph).Should().BeTrue();
                glyphs[2 * character] = (byte)(glyph >> 8);
                glyphs[2 * character + 1] = (byte)glyph;
                program.TryGetAdvanceWidth(glyph, out var units).Should().BeTrue();
                var advance = units * program.FontMatrix.M11;
                var (scale, shift) = !fitted ? (1.0, 0.0) : advance > width ? (width / advance, 0.0) : (1.0, (width - advance) / 2);
                content.Append(FormattableString.Invariant($"{24 * scale} 0 0 24 {x + 24 * shift} {y} Tm <{FontProgramFonts.Hex(character.ToString())}> Tj "));
                x += 24 * width;
            }
        }

        return Page(content.Append("ET").ToString(), document =>
        {
            var font = Japanese("/Embedded")(document);
            font.Elements.SetName("/Encoding", "/Identity-H");
            var descendant = font.Elements.GetArray("/DescendantFonts").Elements.GetDictionary(0);
            descendant.Elements.GetDictionary("/CIDSystemInfo").Elements.SetString("/Ordering", "Identity");
            descendant.Elements["/CIDToGIDMap"] = HandWritten.Stream(document, System.Text.Encoding.Latin1.GetString(glyphs)).Reference;
            descendant.Elements.GetDictionary("/FontDescriptor").Elements["/FontFile2"] = HandWritten.Stream(document, System.Text.Encoding.Latin1.GetString(bytes)).Reference;
            return font;
        });
    }

    private static byte[] Asset(string name)
    {
        using var stream = typeof(CompositeFontWithoutProgramTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No embedded asset " + name + ".");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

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
