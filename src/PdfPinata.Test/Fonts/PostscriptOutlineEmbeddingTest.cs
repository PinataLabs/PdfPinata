using System;
using System.IO;
using System.Linq;
using System.Numerics;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using PdfPinata.Utils;
using PinataLabs.Typography;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
/// A font with PostScript (CFF) outlines has no 'glyf' and no 'loca' table, so it cannot be
/// subsetted. The simple-font path used to walk into that and throw NullReferenceException; the
/// CID path survived by embedding the whole OTTO file as '/FontFile2' under a '/CIDFontType2'
/// descendant, which describes a TrueType program and is therefore a lie about what is in the
/// stream. Such a font is now subsetted by PinataLabs.Typography and embedded as '/FontFile3'
/// with a subtype of '/OpenType'.
/// </summary>
[Rasterizing]
public class PostscriptOutlineEmbeddingTest
{
    [Test]
    public void AFontWithPostscriptOutlinesIsEmbeddedAsAnOpenTypeProgram()
    {
        var saved = DrawAndReopen(PdfFontEncoding.Unicode);

        var descriptor = FontDescriptorOf(saved);

        descriptor.Elements.ContainsKey("/FontFile3").Should()
            .BeTrue("PostScript outlines are an OpenType program, not a TrueType one");
        descriptor.Elements.ContainsKey("/FontFile2").Should()
            .BeFalse("'/FontFile2' is defined as a TrueType font program");

        var program = Resolve(descriptor.Elements["/FontFile3"]);
        program.Elements.GetName("/Subtype").Should().Be("/OpenType");

        // '/Length1' belongs to a TrueType program; '/Subtype' takes its place here.
        program.Elements.ContainsKey("/Length1").Should().BeFalse();
    }

    /// <summary>
    /// The program embedded holds the glyphs the page draws and nothing else, at the glyph IDs they
    /// had in the face. The IDs have to stay put: they are the character codes the content stream
    /// shows, read through no mapping, because a CIDFontType0's CIDs are the program's own.
    /// </summary>
    [Test]
    public void TheEmbeddedProgramIsASubsetKeepingEveryGlyphId()
    {
        var saved = DrawAndReopen(PdfFontEncoding.Unicode);

        var embedded = Resolve(FontDescriptorOf(saved).Elements["/FontFile3"]).Stream.UnfilteredValue;
        var whole = File.ReadAllBytes(
            PathHelper.GetInstance().GetAssetPath("Fonts", "SourceCodePro-Regular.otf"));

        embedded.Length.Should().BeLessThan(whole.Length / 2);

        var subset = FontProgram.Load(embedded);
        var face = FontProgram.Load(whole);
        subset.GlyphCount.Should().Be(face.GlyphCount, "a dropped glyph keeps its place");

        HasOutline(subset, GlyphOf(face, 'E')).Should().BeTrue("'E' is drawn on the page");
        HasOutline(subset, GlyphOf(face, 'Z')).Should().BeFalse("'Z' is not");
    }

    /// <summary>
    /// The subset tag is a statement that the program holds only some of the face's glyphs
    /// (ISO 32000-1 9.6.4), which is now true of a CFF font as it is of a TrueType one.
    /// </summary>
    [Test]
    public void ASubsettedCffFontIsNamedAsOne()
    {
        var saved = DrawAndReopen(PdfFontEncoding.Unicode);

        var name = FontDescriptorOf(saved).Elements.GetName("/FontName");

        name.Should().MatchRegex(@"^/[A-Z]{6}\+Source Code Pro$");
        DescendantFontsOf(saved).Single().Elements.GetName("/BaseFont").Should().Be(name);
    }

    /// <summary>
    /// This library reads none of a CFF table, so a face it opens can still be one the subsetter
    /// calls malformed. Such a face goes in whole and untagged, as every CFF face did before #453,
    /// rather than failing the save.
    /// </summary>
    [Test]
    public void ACffFontTheSubsetterRefusesIsEmbeddedWholeAndNotNamedAsASubset()
    {
        var damaged = File.ReadAllBytes(
            PathHelper.GetInstance().GetAssetPath("Fonts", "SourceCodePro-Regular.otf"));
        ZeroTable(damaged, "CFF ");
        PinnedFontResolver.Register(RefusedCffFamily, damaged);

        var saved = DrawAndReopen(PdfFontEncoding.Unicode, RefusedCffFamily);

        var descriptor = FontDescriptorOf(saved);
        Resolve(descriptor.Elements["/FontFile3"]).Stream.UnfilteredValue.Should().Equal(damaged);

        var name = descriptor.Elements.GetName("/FontName");
        name.Should().NotContain("+", "nothing was left out, so there is no subset to tag");
        DescendantFontsOf(saved).Single().Elements.GetName("/BaseFont").Should().Be(name);
    }

    private const string RefusedCffFamily = "Refused CFF";

    private static void ZeroTable(byte[] font, string tag)
    {
        var tables = (font[4] << 8) | font[5];
        for (var record = 12; record < 12 + tables * 16; record += 16)
        {
            if (System.Text.Encoding.ASCII.GetString(font, record, 4) != tag)
                continue;

            var offset = ReadUInt32(font, record + 8);
            var length = ReadUInt32(font, record + 12);
            Array.Clear(font, offset, length);
            return;
        }

        throw new InvalidOperationException("The font has no '" + tag + "' table.");
    }

    private static int ReadUInt32(byte[] data, int at)
        => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];

    [Test]
    public void ASimpleFontWithPostscriptOutlinesIsSubsettedAndNamedAsOne()
    {
        var saved = DrawAndReopen(PdfFontEncoding.WinAnsi);

        var descriptor = FontDescriptorOf(saved);
        descriptor.Elements.GetName("/FontName").Should().MatchRegex(@"^/[A-Z]{6}\+");

        var embedded = Resolve(descriptor.Elements["/FontFile3"]).Stream.UnfilteredValue;
        var whole = new FileInfo(
            PathHelper.GetInstance().GetAssetPath("Fonts", "SourceCodePro-Regular.otf")).Length;
        embedded.Length.Should().BeLessThan((int)(whole / 2));
    }

    [Test]
    public void TheDescendantOfAPostscriptFontIsACidFontType0()
    {
        var saved = DrawAndReopen(PdfFontEncoding.Unicode);

        DescendantFontsOf(saved).Single()
            .Elements.GetName("/Subtype").Should().Be("/CIDFontType0",
                "CIDFontType2 means glyf outlines, which this font does not have");
    }

    [Test]
    public void EmbeddingAnOpenTypeProgramRaisesTheDocumentVersion()
    {
        // '/Subtype /OpenType' in a font program stream arrives in PDF 1.6.
        DrawAndReopen(PdfFontEncoding.Unicode).Version.Should().BeGreaterThanOrEqualTo(16);
    }

    [Test]
    public void ASimpleFontWithPostscriptOutlinesEmbedsRatherThanThrowing()
    {
        // The path that used to raise NullReferenceException on a missing 'loca' table.
        var saved = DrawAndReopen(PdfFontEncoding.WinAnsi);

        FontDescriptorOf(saved).Elements.ContainsKey("/FontFile3").Should().BeTrue();
    }

    /// <summary>
    /// TrueType fonts must be unaffected: still subsetted, still tagged, still '/FontFile2'.
    /// </summary>
    [Test]
    public void ASubsettedFontIsStillNamedAsOne()
    {
        var saved = DrawAndReopen(PdfFontEncoding.Unicode, "Arial");

        // Six upper-case letters and a plus, which is the form the standard fixes.
        FontDescriptorOf(saved).Elements.GetName("/FontName")
            .Should().MatchRegex(@"^/[A-Z]{6}\+");
    }

    [Test]
    public void ATrueTypeFontIsStillSubsettedIntoAFontFile2()
    {
        var saved = DrawAndReopen(PdfFontEncoding.Unicode, "Arial");

        var descriptor = FontDescriptorOf(saved);

        descriptor.Elements.ContainsKey("/FontFile2").Should().BeTrue();
        descriptor.Elements.ContainsKey("/FontFile3").Should().BeFalse();

        DescendantFontsOf(saved).Single()
            .Elements.GetName("/Subtype").Should().Be("/CIDFontType2");

        // The point of subsetting: what goes in is smaller than the font it came from.
        var program = Resolve(descriptor.Elements["/FontFile2"]);
        long embedded = program.Elements.GetInteger("/Length1");
        var source = new FileInfo(
            PathHelper.GetInstance().GetAssetPath("Fonts", "LiberationSans-Regular.ttf")).Length;

        embedded.Should().BeLessThan(source);
    }

    /// <summary>
    /// The bytes being right does not make the file readable: the old output embedded this same
    /// font correctly enough that lenient viewers coped, and described it as something it was
    /// not, which strict readers reject. Ghostscript is the strict reader on hand.
    /// </summary>
    /// <remarks>
    /// This asserts that the page is drawn, not which glyphs are on it: Ghostscript substitutes
    /// silently for a font it cannot use, so ink alone does not prove the embedded program was
    /// the one drawn from. What it does prove is that a reader that refuses malformed font
    /// dictionaries accepts this one and renders the page - which is what the old output failed
    /// to do. The identity of the program is settled above, against its bytes.
    /// </remarks>
    [Test, GoldenImage]
    public void GhostscriptRendersAPageCarryingAnEmbeddedOpenTypeProgram()
    {
        using var rendered = PdfHelper.Rasterize(Draw(PdfFontEncoding.Unicode)).ImageCollection;

        using var page = rendered.Single().Clone();
        page.ColorFuzz = new Percentage(20);
        page.Trim();

        page.Width.Should().BeGreaterThan(0, "the page must not come out blank");
        page.Height.Should().BeGreaterThan(0, "the page must not come out blank");
    }

    /// <summary>
    /// A simple font with CFF outlines ends up as a '/Subtype /TrueType' dictionary whose
    /// descriptor carries a '/FontFile3' of subtype '/OpenType'. That pairing looks contradictory
    /// - the traditional one for CFF outlines in a simple font is '/Type1' with '/Type1C' - so it
    /// is pinned here and put in front of the strict reader, rather than argued about from the
    /// specification alone. The CID path is covered above; this is the other half.
    /// </summary>
    [Test, GoldenImage]
    public void GhostscriptRendersASimpleFontCarryingPostscriptOutlines()
    {
        var saved = DrawAndReopen(PdfFontEncoding.WinAnsi);

        // The exact combination under test.
        SimpleFontOf(saved).Elements.GetName("/Subtype").Should().Be("/TrueType");
        Resolve(FontDescriptorOf(saved).Elements["/FontFile3"])
            .Elements.GetName("/Subtype").Should().Be("/OpenType");

        using var rendered = PdfHelper.Rasterize(Draw(PdfFontEncoding.WinAnsi)).ImageCollection;

        using var page = rendered.Single().Clone();
        page.ColorFuzz = new Percentage(20);
        page.Trim();

        page.Width.Should().BeGreaterThan(0, "the page must not come out blank");
        page.Height.Should().BeGreaterThan(0, "the page must not come out blank");
    }

    /// <summary>
    /// Discovery globbed '*.ttf' alone, so an .otf was invisible to the shipped resolver no
    /// matter what the embedding code could do with one.
    /// </summary>
    [Test]
    public void AnOtfIsDiscoveredAndResolvedByTheShippedResolver()
    {
        var resolver = new Probe();
        resolver.SetupFontsFiles([
            PathHelper.GetInstance().GetAssetPath("Fonts", "SourceCodePro-Regular.otf")
        ]);

        var info = resolver.ResolveTypeface("Source Code Pro", false, false);

        info.Should().NotBeNull();
        info.FaceName.Should().Be("SourceCodePro-Regular.otf");

        // 'OTTO' - the signature that says the outlines are PostScript rather than TrueType.
        resolver.GetFont(info.FaceName).Take(4).Should().Equal("OTTO"u8.ToArray());
    }

    private sealed class Probe : SkiaFontResolver
    {
        public Probe()
        {
            NullIfFontNotFound = true;
        }
    }

    private static PdfDocument Draw(PdfFontEncoding encoding,
        string familyName = PinnedFontResolver.CffFamilyName)
    {
        var document = new PdfDocument();
        var page = document.AddPage();

        using var gfx = XGraphics.FromPdfPage(page);
        var font = new XFont(familyName, 12, XFontStyle.Regular, new XPdfFontOptions(encoding));
        gfx.DrawString("Embedding check", font, XBrushes.Black, new XPoint(20, 40));

        return document;
    }

    private static PdfDocument DrawAndReopen(PdfFontEncoding encoding,
        string familyName = PinnedFontResolver.CffFamilyName)
    {
        byte[] saved;
        using (var stream = new MemoryStream())
        {
            Draw(encoding, familyName).Save(stream, false);
            saved = stream.ToArray();
        }

        // The returned document reads lazily through its lexer, so it is opened over a stream
        // that outlives this method rather than one disposed on the way out.
        return Pdf.IO.PdfReader.Open(new MemoryStream(saved), PdfDocumentOpenMode.Modify);
    }

    private static ushort GlyphOf(FontProgram face, char character)
    {
        face.TryGetGlyphIdFromCmap(3, 1, character, out var glyph).Should().BeTrue();
        return glyph;
    }

    private static bool HasOutline(FontProgram program, ushort glyph)
    {
        var sink = new SegmentCount();
        program.TryWriteOutline(glyph, ref sink).Should().BeTrue();
        return sink.Segments > 0;
    }

    private struct SegmentCount : IGlyphOutlineSink
    {
        public int Segments;

        public void MoveTo(Vector2 point) { }
        public void LineTo(Vector2 point) => Segments++;
        public void QuadraticBezierTo(Vector2 control, Vector2 point) => Segments++;
        public void CubicBezierTo(Vector2 control1, Vector2 control2, Vector2 point) => Segments++;
        public void ClosePath() { }
    }

    private static PdfDictionary FontDescriptorOf(PdfDocument document)
    {
        return document.Internals.GetAllObjects()
            .OfType<PdfDictionary>()
            .Single(d => d.Elements.GetName("/Type") == "/FontDescriptor");
    }

    /// <summary>
    /// The font dictionary of a simple font: a '/Font' that is not a CIDFont descendant and not
    /// the '/Type0' parent of one.
    /// </summary>
    private static PdfDictionary SimpleFontOf(PdfDocument document)
    {
        return document.Internals.GetAllObjects()
            .OfType<PdfDictionary>()
            .Where(d => d.Elements.GetName("/Type") == "/Font")
            .Single(d => !d.Elements.ContainsKey("/CIDSystemInfo")
                         && !d.Elements.ContainsKey("/DescendantFonts"));
    }

    private static PdfDictionary[] DescendantFontsOf(PdfDocument document)
    {
        return [..document.Internals.GetAllObjects()
            .OfType<PdfDictionary>()
            .Where(d => d.Elements.GetName("/Type") == "/Font")
            .Where(d => d.Elements.ContainsKey("/CIDSystemInfo"))];
    }

    private static PdfDictionary Resolve(PdfItem item)
    {
        return (PdfDictionary)(item is PdfReference reference ? reference.Value : item);
    }
}
