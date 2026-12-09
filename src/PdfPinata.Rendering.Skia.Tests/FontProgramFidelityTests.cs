using System;
using System.IO;
using PdfPinata.Pdf;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Interpreter;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// Pages of text set in an embedded CFF or Type 1 font program, rendered here and by Ghostscript
/// and compared.
/// </summary>
/// <remarks>
/// Each font dictionary is written by hand around a font program of
/// <c>Assets/FontPrograms</c>, whose README says where each came from, or around Source Code Pro.
/// Both renderers place the glyphs by the widths the font dictionary states, so what is compared
/// is the outlines and which glyph each code draws: a wrong glyph, or one drawn at the wrong
/// size, moves the share over the threshold far past its tolerance.
///
/// What remains is the two rasterizers' anti-aliasing of small shapes, which is more of a page
/// of text than of a page of rectangles.
/// </remarks>
[Rasterizing]
public class FontProgramFidelityTests
{
    private const string Lines = "BT /F1 24 Tf 12 80 Td {0} Tj 0 -40 Td {1} Tj ET";

    // A simple font over Source Code Pro's CFF table cut out bare, its codes named by WinAnsiEncoding.
    [Test]
    public void ASimpleFontOverABareCffProgram() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(0123 \u00C1\u00C9 &@ {|})"), document =>
                FontProgramFonts.SimpleCff(document, FontProgramFonts.CffTableOf(Asset("SourceCodePro-Regular.otf")),
                    "/Type1C", new PdfName("/WinAnsiEncoding"))),
            nameof(ASimpleFontOverABareCffProgram), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.5, shareOverThreshold: 0.009);

    // The CIDs are characters and not glyph IDs, and the font has 2048 units to the em.
    [Test]
    public void ACompositeFontOverACidKeyedCffProgram() =>
        Fidelity.Of(Page(string.Format(Lines, $"<{FontProgramFonts.Hex("Hamburgefonstiv")}>",
                    $"<{FontProgramFonts.Hex("0123456789 \u00C1\u00C9&@")}>"), document =>
                FontProgramFonts.CompositeCff(document, Asset("cid-keyed-sample.cff"), "/CIDFontType0C")),
            nameof(ACompositeFontOverACidKeyedCffProgram), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.7, shareOverThreshold: 0.0095);

    // How this library embeds a face with PostScript outlines: a CIDFontType0 over the OpenType
    // file, shown by glyph ID. The glyph IDs are Source Code Pro's for the same two lines.
    [Test]
    public void ACompositeFontOverAnOpenTypeCffProgramShownByGlyphId() =>
        Fidelity.Of(Page(string.Format(Lines,
                    "<0009001C0028001D0030002D002200200021002A0029002E002F00240031>",
                    "<036D036E036F037000010037005E>"), document =>
                FontProgramFonts.CompositeCff(document, Asset("SourceCodePro-Regular.otf"), "/OpenType")),
            nameof(ACompositeFontOverAnOpenTypeCffProgramShownByGlyphId), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.1, shareOverThreshold: 0.0065);

    // Bitstream Charter. The second line's letters are seac composites: a base letter and an
    // accent that the charstring places over or under it.
    [Test]
    public void ASimpleFontOverAType1Program() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(\u00C1\u00C9 \u00C7\u00F1 \u00E0\u00FC \u00C5\u00EA)"), document =>
                FontProgramFonts.SimpleType1(document, FontProgramFonts.FontFileOf(Asset("bchr8a.pfb")),
                    new PdfName("/WinAnsiEncoding"))),
            nameof(ASimpleFontOverAType1Program), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 0.6, shareOverThreshold: 0.002);

    private static PdfDocument Page(string content, Func<PdfDocument, PdfDictionary> font) =>
        HandWritten.Page(content, 300, 120, (document, page) =>
        {
            var added = font(document);
            document.Internals.AddObject(added);
            HandWritten.Resource(document, page, "/Font", "/F1", added);
        });

    private static byte[] Asset(string name)
    {
        using var stream = typeof(FontProgramFidelityTests).Assembly.GetManifestResourceStream("Assets/" + name)
                           ?? throw new InvalidOperationException("No embedded asset " + name + ".");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
