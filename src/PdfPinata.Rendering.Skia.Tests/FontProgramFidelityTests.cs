using System;
using System.IO;
using System.Linq;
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

    // A Type 1 font program of PaintType 2, whose outlines are lines to stroke 40 units wide
    // rather than shapes to fill. The first line is shown in fill mode, which strokes each outline
    // with that width in the fill colour. The second fills and strokes, and Ghostscript then fills
    // the outline and strokes it with the graphics state's pen, as it does any glyph's. What
    // remains is how the two draw a thin stroke: Ghostscript puts about 15% more ink in one,
    // whether its pen is the font's or the graphics state's. Filling the first line is 4.5 times
    // as far.
    [Test]
    public void ASimpleFontOverAStrokedType1Program() =>
        Fidelity.Of(Page("0 0 1 RG BT /F1 24 Tf 12 80 Td (Hamburgefonstiv) Tj 0 -40 Td 2 Tr (0123456789) Tj ET", document =>
                FontProgramFonts.SimpleType1(document, FontProgramFonts.FontFileOf(Asset("stroked-sample.pfb")),
                    new PdfName("/WinAnsiEncoding"))),
            nameof(ASimpleFontOverAStrokedType1Program), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 2, shareOverThreshold: 0.0095);

    // A CFF font program of PaintType 2 is filled, because Ghostscript fills it: it strokes a
    // Type 1 program of PaintType 2 and not a CFF one.
    [Test]
    public void ASimpleFontOverAStrokedCffProgramIsFilled() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(0123456789)"), document =>
                FontProgramFonts.SimpleCff(document, Asset("stroked-sample.cff"), "/Type1C", new PdfName("/WinAnsiEncoding"))),
            nameof(ASimpleFontOverAStrokedCffProgramIsFilled), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.4, shareOverThreshold: 0.0075);

    [Test]
    public void ACidFontType2OverAnOpenTypeCffProgramMapsItsCidsThroughTheCidToGidMap() =>
        Fidelity.Of(Page(string.Format(Lines, $"<{FontProgramFonts.Hex("Hamburgefonstiv")}>",
                    $"<{FontProgramFonts.Hex("0123456789")}>"), document =>
                FontProgramFonts.CompositeCff(document, Asset("SourceCodePro-Regular.otf"), "/OpenType",
                    cidToGidMap: SourceCodeProGlyphs())),
            nameof(ACidFontType2OverAnOpenTypeCffProgramMapsItsCidsThroughTheCidToGidMap), new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.4, shareOverThreshold: 0.0075);

    // A CIDFontType2 over a CID-keyed CFF program. The /CIDToGIDMap sends the CID of "H" to that
    // of "v", and what it gives is a CID that the program's charset is asked about, as Ghostscript
    // asks it, and not a glyph ID: the first letter is drawn as "v".
    [Test]
    public void ACidFontType2OverACidKeyedCffProgramLooksUpWhatItsCidToGidMapGivesInTheCharset() =>
        Fidelity.Of(Page(string.Format(Lines, $"<{FontProgramFonts.Hex("Hamburgefonstiv")}>",
                    $"<{FontProgramFonts.Hex("0123456789")}>"), document =>
                FontProgramFonts.CompositeCff(document, Asset("cid-keyed-sample.cff"), "/CIDFontType0C",
                    cidToGidMap: Enumerable.Range(0, 128).Select(cid => (ushort)(cid == 'H' ? 'v' : cid)).ToArray())),
            nameof(ACidFontType2OverACidKeyedCffProgramLooksUpWhatItsCidToGidMapGivesInTheCharset),
            new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 1.4, shareOverThreshold: 0.0075);

    // An OpenType program with TrueType outlines whose 'post' names each glyph after another
    // letter. The 'cmap' is what says which glyph a character is. The same program embedded as a
    // /FontFile2 is as far from Ghostscript, to the third decimal place: what remains is how the
    // two draw this TrueType face, and a wrong letter is seven times as far.
    [Test]
    public void ASimpleTrueTypeFontOverAnOpenTypeProgramWithTrueTypeOutlinesMapsItsCodesThroughTheCmap() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(0123456789)"), document =>
                FontProgramFonts.SimpleOpenTypeTrueType(document, Asset("truetype-outlines-sample.otf"),
                    new PdfName("/WinAnsiEncoding"))),
            nameof(ASimpleTrueTypeFontOverAnOpenTypeProgramWithTrueTypeOutlinesMapsItsCodesThroughTheCmap),
            new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 2.6, shareOverThreshold: 0.017);

    // The same program behind a PNG predictor, which yields nothing until a whole row is decoded:
    // the sfnt version that says the outlines are TrueType is read from the program decoded in full.
    [Test]
    public void AnOpenTypeProgramWithTrueTypeOutlinesBehindAPredictorIsStillMappedThroughTheCmap() =>
        Fidelity.Of(Page(string.Format(Lines, "(Hamburgefonstiv)", "(0123456789)"), document =>
            {
                var font = FontProgramFonts.SimpleOpenTypeTrueType(document,
                    FlateWithUpPredictor(Asset("truetype-outlines-sample.otf"), Columns), new PdfName("/WinAnsiEncoding"));
                var file = font.Elements.GetDictionary("/FontDescriptor")!.Elements.GetDictionary("/FontFile3")!;
                file.Elements.SetName("/Filter", "/FlateDecode");
                var parms = new PdfDictionary(document);
                parms.Elements.SetInteger("/Predictor", 12);
                parms.Elements.SetInteger("/Columns", Columns);
                file.Elements["/DecodeParms"] = parms;
                return font;
            }),
            nameof(AnOpenTypeProgramWithTrueTypeOutlinesBehindAPredictorIsStillMappedThroughTheCmap),
            new PageRenderOptions { Scale = 2 })
            .ShouldBeWithin(meanChannelDifference: 2.6, shareOverThreshold: 0.017);

    private const int Columns = 16;

    /// <summary><paramref name="data" />, padded to whole rows, each row PNG Up-predicted, then deflated.</summary>
    private static byte[] FlateWithUpPredictor(byte[] data, int columns)
    {
        var rows = (data.Length + columns - 1) / columns;
        var padded = new byte[rows * columns];
        data.CopyTo(padded, 0);
        var predicted = new byte[rows * (columns + 1)];
        for (var row = 0; row < rows; row++)
        {
            predicted[row * (columns + 1)] = 2;
            for (var column = 0; column < columns; column++)
            {
                var above = row == 0 ? 0 : padded[(row - 1) * columns + column];
                predicted[row * (columns + 1) + 1 + column] = (byte)(padded[row * columns + column] - above);
            }
        }

        var deflated = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(deflated, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(predicted);
        return deflated.ToArray();
    }

    /// <summary>Source Code Pro's glyph of each character the tests show, by character: a <c>/CIDToGIDMap</c> whose CIDs are characters.</summary>
    private static ushort[] SourceCodeProGlyphs()
    {
        var map = new ushort[128];
        foreach (var (character, glyph) in new[]
                 {
                     ('H', 0x09), ('a', 0x1C), ('b', 0x1D), ('e', 0x20), ('f', 0x21), ('g', 0x22), ('i', 0x24), ('m', 0x28),
                     ('n', 0x29), ('o', 0x2A), ('r', 0x2D), ('s', 0x2E), ('t', 0x2F), ('u', 0x30), ('v', 0x31)
                 })
            map[character] = (ushort)glyph;
        for (var digit = 0; digit < 10; digit++)
            map['0' + digit] = (ushort)(0x36D + digit);
        return map;
    }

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
