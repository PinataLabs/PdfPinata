using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Fonts;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Interpreter;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages of text in a standard 14 font with no font program, which is drawn in the face the font
/// resolver serves for it.
/// </summary>
/// <remarks>
/// <para>
/// This process sets no resolver, which is what the first tests rely on. The pages compared with
/// Ghostscript are rendered by <see cref="WithFontResolver"/>, which serves Liberation Sans as
/// Arial and nothing for any other family.
/// </para>
/// <para>
/// Ghostscript draws Helvetica in its own URW Nimbus Sans, and this library in Liberation Sans.
/// Both place each glyph by Adobe's widths, so what differs is the two designs' outlines: the same
/// letters in the same places, drawn by two foundries, which the difference images show as an
/// outline round every letter. That is the whole of each tolerance, and it is far larger than the
/// tolerances of the embedded fonts, where both renderers draw one font program. Measured against
/// it, Helvetica drawn where Ghostscript draws Helvetica-Bold is 13.0 and 0.062, and the first line
/// drawn one letter on in the alphabet is 11.1 and 0.054. The italics are not compared: their
/// designs differ so much (Liberation Sans Italic's capitals stand about a point and a half left of
/// Nimbus Sans Italic's) that the right letters are 10.9 and 0.054, and a wrong one barely further.
/// </para>
/// </remarks>
[Rasterizing]
public class StandardFontTests
{
    private const string Lines = "BT /F1 24 Tf 12 80 Td {0} Tj 0 -40 Td {1} Tj ET";

    [Test]
    public void APageThatDrawsHelveticaWithNoFontResolverSetSaysHowToSetOne()
    {
        GlobalFontSettings.IsFontResolverSet.Should().BeFalse("this process sets no resolver");
        var page = Saved.Open(Saved.Bytes(Page("BT /F1 24 Tf 12 80 Td (Hamburg) Tj ET", Standard("/Helvetica")))).Pages[0];

        var render = () => page.ToSKBitmap().Dispose();

        render.Should().Throw<InvalidOperationException>().WithMessage("*FontResolver*");
    }

    [Test]
    public void APageThatShowsHelveticaOnlyAsInvisibleTextNeedsNoFontResolver()
    {
        GlobalFontSettings.IsFontResolverSet.Should().BeFalse("this process sets no resolver");
        var document = Page("BT /F1 24 Tf 3 Tr 12 80 Td (Hamburg) Tj /F2 24 Tf 0 Tr 0 -40 Td (Hamburg) Tj ET",
            Standard("/Helvetica"), document => FontProgramFonts.SimpleCff(document,
                FontProgramFonts.CffTableOf(Asset("SourceCodePro-Regular.otf")), "/Type1C", new PdfName("/WinAnsiEncoding")));
        var page = Saved.Open(Saved.Bytes(document)).Pages[0];

        var result = page.ToImage(new MemoryStream(), SkiaSharp.SKEncodedImageFormat.Png);

        result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void HelveticaIsDrawnInTheResolversArial() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(0123 &@ {|})"), Standard("/Helvetica")),
                nameof(HelveticaIsDrawnInTheResolversArial), new PageRenderOptions { Scale = 2 }, withFontResolver: true)
            .ShouldBeWithin(meanChannelDifference: 3.5, shareOverThreshold: 0.022);

    [Test]
    public void HelveticaBoldIsDrawnInTheResolversBoldArial() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(0123 &@ {|})"), Standard("/Helvetica-Bold")),
                nameof(HelveticaBoldIsDrawnInTheResolversBoldArial), new PageRenderOptions { Scale = 2 }, withFontResolver: true)
            .ShouldBeWithin(meanChannelDifference: 4.2, shareOverThreshold: 0.027);

    // An unembedded TrueType font named as Arial is Helvetica, and its WinAnsiEncoding names the accented letters.
    [Test]
    public void ArialIsDrawnByItsEncoding() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(ÁÉ Çñ àü Åê)"), document =>
                {
                    var font = Standard("/ArialMT")(document);
                    font.Elements.SetName("/Subtype", "/TrueType");
                    font.Elements.SetName("/Encoding", "/WinAnsiEncoding");
                    return font;
                }),
                nameof(ArialIsDrawnByItsEncoding), new PageRenderOptions { Scale = 2 }, withFontResolver: true)
            .ShouldBeWithin(meanChannelDifference: 3.2, shareOverThreshold: 0.02);

    [Test]
    public void SymbolTheResolverServesNoFaceForIsReportedAndNotDrawn()
    {
        var diagnostics = WithFontResolver.Diagnostics(Saved.Bytes(Page("BT /F1 24 Tf 12 80 Td (abc) Tj ET", Standard("/Symbol"))));

        diagnostics.Should().ContainSingle().Which.Should().Contain("MissingGlyph").And.Contain("serves no face for Symbol");
    }

    private static Func<PdfDocument, PdfDictionary> Standard(string baseFont) => document =>
    {
        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", "/Type1");
        font.Elements.SetName("/BaseFont", baseFont);
        return font;
    };

    private static PdfDocument Page(string content, params Func<PdfDocument, PdfDictionary>[] fonts) =>
        HandWritten.Page(content, 300, 120, (document, page) =>
        {
            for (var i = 0; i < fonts.Length; i++)
            {
                var added = fonts[i](document);
                document.Internals.AddObject(added);
                HandWritten.Resource(document, page, "/Font", "/F" + (i + 1), added);
            }
        });

    private static byte[] Asset(string name)
    {
        using var stream = typeof(StandardFontTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No embedded asset " + name + ".");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
