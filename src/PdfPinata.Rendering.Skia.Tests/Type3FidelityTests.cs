using System.Linq;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages of text set in Type 3 fonts, whose glyphs are content streams, rendered here and by
/// Ghostscript and compared.
/// </summary>
/// <remarks>
/// Each font is written by hand, its codes <c>a</c>, <c>b</c> and <c>c</c> naming glyphs of those
/// names. The text is set in a blue that a glyph beginning with <c>d0</c> must ignore and one
/// beginning with <c>d1</c> must be painted in, so a glyph drawn in the wrong colour moves the
/// share over the threshold far past its tolerance.
/// </remarks>
[Rasterizing]
public class Type3FidelityTests
{
    private const string Lines = "0.1 0.2 0.8 rg BT /T3 {0} Tf 12 80 Td (abcabc) Tj 0 -60 Td (cba) Tj ET";

    private static PdfDocument Page(string content, string matrix, int width, params (string Name, string Glyph)[] glyphs) =>
        HandWritten.Page(content, page: (document, page) =>
        {
            var charProcs = HandWritten.Object(document, glyphs
                .Select(glyph => (glyph.Name, (object)HandWritten.Stream(document, glyph.Glyph)))
                .ToArray());
            var font = HandWritten.Object(document,
                ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 0 0]"), ("/FontMatrix", matrix),
                ("/CharProcs", charProcs), ("/Encoding", "<< /Type /Encoding /Differences [97 /a /b /c] >>"),
                ("/FirstChar", "97"), ("/LastChar", "99"), ("/Widths", $"[{width} {width} {width}]"),
                ("/Resources", "<< >>"));
            HandWritten.Resource(document, page, "/Font", "/T3", font);
        });

    // Glyphs that paint in colours of their own, and in two of them at once.
    [Test]
    public void GlyphsThatBeginWithD0PaintInTheirOwnColours() =>
        Fidelity.Of(Page(string.Format(Lines, 30), "[0.001 0 0 0.001 0 0]", 1000,
                ("/a", "1000 0 d0 0.9 0.1 0.1 rg 100 0 m 900 0 l 500 800 l f"),
                ("/b", "1000 0 d0 0 0.6 0.2 rg 100 0 800 800 re f 1 0.8 0 rg 300 200 400 400 re f"),
                ("/c", "1000 0 d0 80 w 0.5 0 0.5 RG 100 100 m 900 700 l 100 700 m 900 100 l S")),
                nameof(GlyphsThatBeginWithD0PaintInTheirOwnColours), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.3, shareOverThreshold: 0.001);

    // A bitmap font's glyphs: image masks, which with d1 are painted in the text's fill colour, as
    // are a path filled and a line stroked, whatever colour the glyph sets, and whatever the
    // render mode: the second line is set in mode 1, stroked in red. Most of what differs is
    // the mask's edge: eight samples drawn 48 pixels wide are blended here and stepped by
    // Ghostscript, as any image mask drawn that large is.
    [Test]
    public void GlyphsThatBeginWithD1ArePaintedInTheTextsColour() =>
        Fidelity.Of(Page(string.Format(Lines, 30).Replace("0 -60 Td", "1 0 0 RG 1 Tr 0 -60 Td"), "[0.001 0 0 0.001 0 0]", 1000,
                ("/a", "1000 0 0 0 1000 1000 d1 q 800 0 0 800 100 0 cm BI /W 8 /H 8 /IM true /BPC 1 /D [1 0] ID " +
                       "\u0018\u003C\u007E\u00FF\u00FF\u007E\u003C\u0018 EI Q"),
                ("/b", "1000 0 0 0 1000 1000 d1 0 1 0 rg 100 0 800 800 re f"),
                ("/c", "1000 0 0 0 1000 1000 d1 /DeviceRGB cs 1 0 0 sc 80 w 1 0 0 RG 100 100 m 900 700 l S")),
                nameof(GlyphsThatBeginWithD1ArePaintedInTheTextsColour), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1, shareOverThreshold: 0.01);

    // A matrix of a twentieth that turns y down, as a bitmap font's commonly does, so each glyph is
    // drawn in a space 20 units to the em with its origin at the top.
    [Test]
    public void AFontMatrixThatIsNotAThousandthScalesAndFlipsTheGlyphs() =>
        Fidelity.Of(Page(string.Format(Lines, 30), "[0.05 0 0 -0.05 0 0.8]", 20,
                ("/a", "20 0 d0 0.9 0.1 0.1 rg 2 16 m 18 16 l 10 0 l f"),
                ("/b", "20 0 d0 0 0.6 0.2 rg 2 0 12 6 re f"),
                ("/c", "20 0 d0 2 w 0.5 0 0.5 RG 2 2 m 18 14 l S")),
                nameof(AFontMatrixThatIsNotAThousandthScalesAndFlipsTheGlyphs), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.3, shareOverThreshold: 0.001);
}
