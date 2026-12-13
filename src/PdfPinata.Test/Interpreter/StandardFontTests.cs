using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Fonts with no font program, drawn in the face the font resolver serves: here
/// <see cref="PinnedFontResolver"/>, which serves Liberation Sans for Arial and for every family it
/// does not know, Source Code Pro (CFF outlines) for Times New Roman and Courier New, and nothing
/// for ZapfDingbats.
/// </summary>
/// <remarks>
/// A glyph's outline is kept once for each face, so two fonts drawn in one face hand the device
/// the same path, and fonts drawn in different faces do not.
/// </remarks>
public class StandardFontTests
{
    private static Drawn Shown(string content, params Func<PdfDocument, PdfDictionary>[] fonts) =>
        Drawn.Page(content, (document, resources) =>
        {
            for (var i = 0; i < fonts.Length; i++)
                Drawn.Add(document, resources, "/Font", "/F" + (i + 1), fonts[i](document));
        });

    private static Func<PdfDocument, PdfDictionary> Font(string baseFont, string subtype = "/Type1", int? flags = null,
        double? weight = null, Action<PdfDocument, PdfDictionary> more = null) => document =>
    {
        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", subtype);
        font.Elements.SetName("/BaseFont", baseFont);
        if (flags != null || weight != null)
        {
            var descriptor = new PdfDictionary(document);
            descriptor.Elements.SetName("/Type", "/FontDescriptor");
            descriptor.Elements.SetName("/FontName", baseFont);
            if (flags != null)
                descriptor.Elements.SetInteger("/Flags", flags.Value);
            if (weight != null)
                descriptor.Elements.SetReal("/FontWeight", weight.Value);
            font.Elements["/FontDescriptor"] = descriptor;
        }

        more?.Invoke(document, font);
        return font;
    };

    private static PagePath[] Glyphs(Drawn drawn) => drawn.Device.Fills.Select(fill => fill.Path).ToArray();

    [Test]
    public void HelveticaIsDrawnInTheFaceTheResolverServesForArial()
    {
        var drawn = Shown("BT /F1 10 Tf 20 50 Td (AB) Tj ET", Font("/Helvetica"));

        drawn.Problems.Should().BeEmpty();
        Glyphs(drawn).Should().HaveCount(2);
        Glyphs(drawn)[0].Should().NotBeSameAs(Glyphs(drawn)[1]);
    }

    [Test]
    public void AGlyphIsPlacedByAdobesWidthAndNotByTheFacesAdvance()
    {
        // Helvetica's A is 667 thousandths wide and its B 667; with /Widths the PDF's own numbers win.
        var adobe = Shown("BT /F1 10 Tf 20 50 Td (AB) Tj ET", Font("/Helvetica"));
        var stated = Font("/Helvetica", more: (document, font) =>
        {
            font.Elements.SetInteger("/FirstChar", 65);
            font.Elements.SetInteger("/LastChar", 65);
            font.Elements["/Widths"] = new PdfArray(document, new PdfReal(1000));
        });
        var withWidths = Shown("BT /F1 10 Tf 20 50 Td (AB) Tj ET", stated);

        adobe.Device.Fills.Select(fill => Math.Round(fill.Origin.X, 6)).Should().Equal(20, 26.67);
        withWidths.Device.Fills.Select(fill => Math.Round(fill.Origin.X, 6)).Should().Equal(20, 30);
    }

    [Test]
    public void AGlyphOfAFontWithNoProgramIsSqueezedToItsWidthWhereTheFacesIsWider()
    {
        // As pdf.js and PDFium fit one. Liberation Sans advances its A 1366 of 2048 of an em.
        var plain = Shown("BT /F1 10 Tf 20 50 Td (A) Tj ET", Font("/Helvetica")).Device.Fills.Single();
        var narrow = Shown("BT /F1 10 Tf 20 50 Td (A) Tj ET", WithWidthOfA(Font("/Verdana", "/TrueType", flags: 32), 500)).Device.Fills.Single();

        narrow.Transform.M11.Should().BeApproximately(plain.Transform.M11 * 0.5 / (1366.0 / 2048), 1e-9);
        narrow.Origin.Should().Be(plain.Origin);
    }

    [Test]
    public void AGlyphOfAFontWithNoProgramIsCentredInItsWidthWhereTheFacesIsNarrowerAndNotStretched()
    {
        var plain = Shown("BT /F1 10 Tf 20 50 Td (A) Tj ET", Font("/Helvetica")).Device.Fills.Single();
        var wide = Shown("BT /F1 10 Tf 20 50 Td (A) Tj ET", WithWidthOfA(Font("/Verdana", "/TrueType", flags: 32), 1000)).Device.Fills.Single();

        wide.Transform.M11.Should().Be(plain.Transform.M11);
        wide.Origin.X.Should().BeApproximately(20 + 10 * (1 - 1366.0 / 2048) / 2, 1e-9);
    }

    [Test]
    public void AStandardFontIsDrawnAtItsFacesWidthWhateverItsWidthsSay()
    {
        // The face a platform installs for one of the 14 has its widths, so a different number is
        // the producer's spacing and not a narrower design.
        var plain = Shown("BT /F1 10 Tf 20 50 Td (A) Tj ET", Font("/Helvetica")).Device.Fills.Single();
        var stated = Shown("BT /F1 10 Tf 20 50 Td (A) Tj ET", WithWidthOfA(Font("/Helvetica"), 500)).Device.Fills.Single();

        stated.Transform.Should().Be(plain.Transform);
    }

    private static Func<PdfDocument, PdfDictionary> WithWidthOfA(Func<PdfDocument, PdfDictionary> font, double width) => document =>
    {
        var dictionary = font(document);
        dictionary.Elements.SetInteger("/FirstChar", 65);
        dictionary.Elements.SetInteger("/LastChar", 65);
        dictionary.Elements["/Widths"] = new PdfArray(document, new PdfReal(width));
        return dictionary;
    };

    [Test]
    public void FontsDrawnInOneFaceShareItsOutlines()
    {
        var drawn = Shown("BT /F1 10 Tf (A) Tj /F2 10 Tf (A) Tj /F3 10 Tf (A) Tj ET",
            Font("/Helvetica"), Font("/ABCDEF+ArialMT", "/TrueType"), Font("/Verdana", "/TrueType", flags: 32));

        drawn.Problems.Should().BeEmpty();
        Glyphs(drawn).Distinct().Should().ContainSingle("Arial is Helvetica, and a sans-serif font with no program is drawn as it");
    }

    [Test]
    public void BoldIsAskedOfTheResolverAndDrawnInItsBoldFace()
    {
        var drawn = Shown("BT /F1 10 Tf (A) Tj /F2 10 Tf (A) Tj /F3 10 Tf (A) Tj /F4 10 Tf (A) Tj ET",
            Font("/Helvetica"), Font("/Helvetica-Bold"), Font("/Arial,Bold", "/TrueType"), Font("/Verdana", "/TrueType", weight: 700));

        var glyphs = Glyphs(drawn);
        glyphs[1].Should().NotBeSameAs(glyphs[0]);
        glyphs[2].Should().BeSameAs(glyphs[1]);
        glyphs[3].Should().BeSameAs(glyphs[1], "a weight of 700 is bold");
    }

    [Test]
    public void AFontWithNoProgramIsDrawnInTheNearestStandardFaceByItsFlags()
    {
        var drawn = Shown("BT /F1 10 Tf (A) Tj /F2 10 Tf (A) Tj /F3 10 Tf (A) Tj /F4 10 Tf (A) Tj /F5 10 Tf (A) Tj /F6 10 Tf (A) Tj ET",
            Font("/Times-Roman"), Font("/Georgia", "/TrueType", flags: 2 | 32),
            Font("/Courier"), Font("/Consolas", "/TrueType", flags: 1 | 32),
            Font("/Helvetica-Oblique"), Font("/Verdana-Italic", "/TrueType", flags: 32));

        var glyphs = Glyphs(drawn);
        drawn.Problems.Should().BeEmpty();
        glyphs[1].Should().BeSameAs(glyphs[0], "a serif font is drawn as Times");
        glyphs[3].Should().BeSameAs(glyphs[2], "a fixed-pitch font is drawn as Courier");
        glyphs[5].Should().BeSameAs(glyphs[4], "a name that says italic is drawn as Helvetica-Oblique");
    }

    [Test]
    public void TheResolverMayServeAFaceWithPostScriptOutlines()
    {
        var drawn = Shown("BT /F1 10 Tf (Ab) Tj ET", Font("/Times-Roman"));

        drawn.Problems.Should().BeEmpty();
        Glyphs(drawn).Should().HaveCount(2);
        Glyphs(drawn).Select(glyph => glyph.Points.Length).Should().OnlyContain(points => points > 0);
    }

    [Test]
    public void SymbolsCodesAreReadByItsOwnEncoding()
    {
        var symbol = Shown("BT /F1 10 Tf (a) Tj ET", Font("/Symbol"));
        var latin = Shown("BT /F1 10 Tf (a) Tj ET", Font("/Helvetica"));

        symbol.Problems.Should().BeEmpty();
        Glyphs(symbol).Single().Points.ToArray().Should().NotEqual(Glyphs(latin).Single().Points.ToArray());
    }

    [Test]
    public void AStandardFontTheResolverServesNoFaceForIsReportedAndNotDrawn()
    {
        var drawn = Shown("BT /F1 10 Tf (!!) Tj ET 0 0 5 5 re f", Font("/ZapfDingbats"));

        drawn.Device.Fills.Should().ContainSingle("only the rectangle after the text");
        drawn.Problems.Should().Equal("MissingGlyph /F1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("serves no face for ZapfDingbats");
        drawn.Result.Diagnostics.Single().Occurrences.Should().Be(2);
    }

    [Test]
    public void AGlyphNameTheFaceLacksIsFoundThroughItsCharacter()
    {
        // No face names a glyph Aacute.pinata, and the Adobe Glyph List reads it as U+00C1.
        var font = Font("/Helvetica", more: (document, dictionary) =>
        {
            var encoding = new PdfDictionary(document);
            encoding.Elements["/Differences"] = new PdfArray(document, new PdfReal(65), new PdfName("/Aacute.pinata"));
            dictionary.Elements["/Encoding"] = encoding;
        });
        var winAnsi = Font("/Helvetica", more: (_, dictionary) => dictionary.Elements.SetName("/Encoding", "/WinAnsiEncoding"));

        var drawn = Shown("BT /F1 10 Tf (A) Tj /F2 10 Tf <C1> Tj ET", font, winAnsi);

        drawn.Problems.Should().BeEmpty();
        Glyphs(drawn)[0].Should().BeSameAs(Glyphs(drawn)[1]);
    }

    [Test]
    public void ASymbolGlyphNameNeitherTheFaceNorSymbolsEncodingHasDrawsNothing()
    {
        // The face names no such glyph, the Adobe Glyph List gives it no character, and Symbol's
        // own encoding gives it no code to look up in the symbol cmap.
        var font = Font("/Symbol", more: (document, dictionary) =>
        {
            var encoding = new PdfDictionary(document);
            encoding.Elements["/Differences"] = new PdfArray(document, new PdfReal(97), new PdfName("/pinata"));
            dictionary.Elements["/Encoding"] = encoding;
        });

        var drawn = Shown("BT /F1 10 Tf (ab) Tj ET", font);

        Glyphs(drawn).Should().ContainSingle("b is still Symbol's beta");
        drawn.Problems.Should().Equal("MissingGlyph /F1");
    }

    [Test]
    public void ACodeTheEncodingNamesNoGlyphForDrawsNothing()
    {
        // Code 1 is in no encoding Helvetica has.
        var drawn = Shown("BT /F1 10 Tf <0141> Tj ET", Font("/Helvetica"));

        Glyphs(drawn).Should().ContainSingle();
        drawn.Problems.Should().Equal("MissingGlyph /F1");
    }

    [Test]
    public void DifferencesNameTheGlyphACodeDraws()
    {
        var font = Font("/Helvetica", more: (document, dictionary) =>
        {
            var encoding = new PdfDictionary(document);
            encoding.Elements["/Differences"] = new PdfArray(document, new PdfReal(65), new PdfName("/B"));
            dictionary.Elements["/Encoding"] = encoding;
        });

        var drawn = Shown("BT /F1 10 Tf (A) Tj /F2 10 Tf (B) Tj ET", font, Font("/Helvetica"));

        Glyphs(drawn)[0].Should().BeSameAs(Glyphs(drawn)[1]);
    }
}
