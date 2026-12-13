using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Test.Helpers;
using PdfPinata.Utils;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
/// The numbers in a font descriptor describe the face to a viewer that sizes a caret or
/// substitutes a font, so each is checked against the table of the face it came from, not
/// against what the writer happens to emit.
/// </summary>
public class FontDescriptorMetricsTests
{
    private const int FixedPitch = 1;
    private const int Symbolic = 4;
    private const int Nonsymbolic = 32;
    private const int Italic = 64;

    [Test]
    [Arguments(PdfFontEncoding.Unicode)]
    [Arguments(PdfFontEncoding.WinAnsi)]
    public void ADescentIsNegativeAndIsTheFacesOwn(PdfFontEncoding encoding)
    {
        var descriptor = DescriptorOf(Draw("Arial", XFontStyle.Regular, encoding));

        var hhea = Table(LiberationRegular.Value, "hhea");
        var unitsPerEm = ReadUShort(Table(LiberationRegular.Value, "head"), 18);
        var expected = (int)Math.Round(ReadShort(hhea, 6) * 1000.0 / unitsPerEm);

        expected.Should().Be(-212, "the face's own descender is negative");
        descriptor.Elements.GetInteger("/Descent").Should().Be(expected);
    }

    [Test]
    [Arguments(PdfFontEncoding.Unicode)]
    [Arguments(PdfFontEncoding.WinAnsi)]
    public void ADescentIsNegativeForAFaceWithPostscriptOutlines(PdfFontEncoding encoding)
    {
        var descriptor = DescriptorOf(Draw(PinnedFontResolver.CffFamilyName, XFontStyle.Regular, encoding));

        descriptor.Elements.GetInteger("/Descent").Should().BeNegative();
        descriptor.Elements.GetInteger("/Descent").Should().Be(
            -(int)Math.Round(ReadShort(Table(SourceCodePro.Value, "hhea"), 6) * -1000.0
                             / ReadUShort(Table(SourceCodePro.Value, "head"), 18)));
    }

    [Test]
    public void AnItalicFaceSetsTheItalicFlagAndNothingElseIsLost()
    {
        var flags = FlagsOf(DescriptorOf(Draw("Arial", XFontStyle.Italic, PdfFontEncoding.Unicode)));

        (flags & Italic).Should().Be(Italic);
        (flags & Nonsymbolic).Should().Be(Nonsymbolic);
        (flags & Symbolic).Should().Be(0);
        (flags & FixedPitch).Should().Be(0);
    }

    [Test]
    public void AnUprightFaceDoesNotSetTheItalicFlag()
    {
        var flags = FlagsOf(DescriptorOf(Draw("Arial", XFontStyle.Regular, PdfFontEncoding.Unicode)));

        (flags & Italic).Should().Be(0);
    }

    [Test]
    [Arguments(PdfFontEncoding.Unicode)]
    [Arguments(PdfFontEncoding.WinAnsi)]
    public void AMonospaceFaceSetsFixedPitch(PdfFontEncoding encoding)
    {
        var post = Table(SourceCodePro.Value, "post");
        ReadUInt(post, 12).Should().NotBe(0, "the face's post table says it is fixed pitch");

        var flags = FlagsOf(DescriptorOf(Draw(PinnedFontResolver.CffFamilyName, XFontStyle.Regular, encoding)));

        (flags & FixedPitch).Should().Be(FixedPitch);
        (flags & Nonsymbolic).Should().Be(Nonsymbolic);
    }

    [Test]
    public void ACapHeightComesFromTheFacesOs2Table()
    {
        var os2 = Table(SourceCodePro.Value, "OS/2");
        ReadUShort(os2, 0).Should().BeGreaterThanOrEqualTo(2);
        var unitsPerEm = ReadUShort(Table(SourceCodePro.Value, "head"), 18);

        var descriptor = DescriptorOf(Draw(PinnedFontResolver.CffFamilyName, XFontStyle.Regular, PdfFontEncoding.Unicode));

        descriptor.Elements.GetInteger("/CapHeight")
            .Should().Be((int)Math.Round(ReadShort(os2, 88) * 1000.0 / unitsPerEm));
        descriptor.Elements.GetInteger("/XHeight")
            .Should().Be((int)Math.Round(ReadShort(os2, 86) * 1000.0 / unitsPerEm));
    }

    /// <summary>
    /// An OS/2 table older than version 2 has no <c>sCapHeight</c>. This library used to write the
    /// ascent for such a face, which is a capital as tall as the tallest accent. The height of the
    /// face's own capital H is what the key means.
    /// </summary>
    [Test]
    public void AFaceWithNoStoredCapHeightGetsTheHeightOfItsCapitalH()
    {
        var old = (byte[])LiberationRegular.Value.Clone();
        var (os2, _) = TableRecord(old, "OS/2");
        old[os2] = 0;
        old[os2 + 1] = 1;
        PinnedFontResolver.Register("Descriptor No Cap Height Probe", old);

        var descriptor = DescriptorOf(Draw("Descriptor No Cap Height Probe", XFontStyle.Regular, PdfFontEncoding.Unicode));

        var unitsPerEm = ReadUShort(Table(old, "head"), 18);
        var capitalH = PinataLabs.Typography.FontProgram.Load(old);
        capitalH.TryGetGlyphIdFromCmap(3, 1, 'H', out var glyph).Should().BeTrue();
        var top = new HighestPoint();
        capitalH.TryWriteOutline(glyph, ref top).Should().BeTrue();

        descriptor.Elements.GetInteger("/CapHeight")
            .Should().Be((int)Math.Round(top.Y * 1000.0 / unitsPerEm))
            .And.NotBe(descriptor.Elements.GetInteger("/Ascent"));
    }

    private struct HighestPoint : PinataLabs.Typography.IGlyphOutlineSink
    {
        public float Y;

        public void MoveTo(System.Numerics.Vector2 point) => Y = Math.Max(Y, point.Y);
        public void LineTo(System.Numerics.Vector2 point) => Y = Math.Max(Y, point.Y);
        public void QuadraticBezierTo(System.Numerics.Vector2 control, System.Numerics.Vector2 point) => Y = Math.Max(Y, point.Y);
        public void CubicBezierTo(System.Numerics.Vector2 control1, System.Numerics.Vector2 control2, System.Numerics.Vector2 point) => Y = Math.Max(Y, point.Y);
        public void ClosePath() { }
    }

    /// <summary>
    /// A Windows symbol cmap is what makes a face Symbolic here, and the font dictionary names no
    /// encoding for one, which PDF/A checks against the flag. That decision stays with the cmap this
    /// library reads, whatever the face's other tables say.
    /// </summary>
    [Test]
    public void ASymbolFaceIsSymbolicAndNamesNoEncoding()
    {
        var symbol = (byte[])LiberationRegular.Value.Clone();
        PatchCmapToSymbol(symbol);
        PinnedFontResolver.Register("Descriptor Symbol Probe", symbol);

        var saved = Draw("Descriptor Symbol Probe", XFontStyle.Regular, PdfFontEncoding.WinAnsi);

        var flags = FlagsOf(DescriptorOf(saved));
        (flags & Symbolic).Should().Be(Symbolic);
        (flags & Nonsymbolic).Should().Be(0);

        var font = saved.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Single(d => d.Elements.GetName("/Type") == "/Font");
        font.Elements.ContainsKey("/Encoding").Should().BeFalse();
    }

    /// <summary>
    /// This library reads no CFF table, but PinataLabs.Typography does, so a face with that table
    /// emptied is one the core opens and Typography refuses. The save still succeeds, and the
    /// descent is still negative: the sign is not something only the Typography path gets right.
    /// </summary>
    [Test]
    [Arguments(PdfFontEncoding.Unicode)]
    [Arguments(PdfFontEncoding.WinAnsi)]
    public void AFaceTypographyRefusesStillSavesWithANegativeDescent(PdfFontEncoding encoding)
    {
        var damaged = (byte[])SourceCodePro.Value.Clone();
        var cff = TableRecord(damaged, "CFF ");
        Array.Clear(damaged, cff.Offset, cff.Length);
        PinnedFontResolver.Register("Descriptor Refused CFF", damaged);

        var descriptor = DescriptorOf(Draw("Descriptor Refused CFF", XFontStyle.Regular, encoding));

        descriptor.Elements.GetInteger("/Descent").Should().BeNegative();
    }

    [Test]
    [Arguments("Arial", "LiberationSans-Regular.ttf")]
    [Arguments(PinnedFontResolver.CffFamilyName, "SourceCodePro-Regular.otf")]
    public void TheWidthSummariesAreTheFacesOwnInDesignUnits(string family, string file)
    {
        var face = File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("Fonts", file));
        var small = new XFont(family, 8).Metrics;
        var large = new XFont(family, 40).Metrics;

        small.AverageWidth.Should().Be(ReadShort(Table(face, "OS/2"), 2), "it is the face's xAvgCharWidth");
        small.MaxWidth.Should().Be(ReadUShort(Table(face, "hhea"), 10), "it is the face's advanceWidthMax");
        large.AverageWidth.Should().Be(small.AverageWidth);
        large.MaxWidth.Should().Be(small.MaxWidth);
    }

    [Test]
    public void AFaceWithNoAverageWidthOfItsOwnIsGivenTheMeanOfItsAdvances()
    {
        var face = (byte[])LiberationRegular.Value.Clone();
        var (os2, _) = TableRecord(face, "OS/2");
        face[os2 + 2] = 0;
        face[os2 + 3] = 0;
        PinnedFontResolver.Register("Average Width Probe", face);

        new XFont("Average Width Probe", 12).Metrics.AverageWidth.Should().Be(MeanOfNonZeroAdvances(face));
    }

    private static readonly Lazy<byte[]> LiberationRegular = new(() => File.ReadAllBytes(
        PathHelper.GetInstance().GetAssetPath("Fonts", "LiberationSans-Regular.ttf")));

    private static readonly Lazy<byte[]> SourceCodePro = new(() => File.ReadAllBytes(
        PathHelper.GetInstance().GetAssetPath("Fonts", "SourceCodePro-Regular.otf")));

    private static PdfDocument Draw(string family, XFontStyle style, PdfFontEncoding encoding)
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        var font = new XFont(family, 12, style, new XPdfFontOptions(encoding));
        gfx.DrawString("Descriptor", font, XBrushes.Black, new XPoint(20, 40));
        return document.Reopened();
    }

    private static PdfDictionary DescriptorOf(PdfDocument saved) =>
        saved.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Single(d => d.Elements.GetName("/Type") == "/FontDescriptor");

    private static int FlagsOf(PdfDictionary descriptor) => descriptor.Elements.GetInteger("/Flags");

    private static (int Offset, int Length) TableRecord(byte[] font, string tag)
    {
        var tables = ReadUShort(font, 4);
        for (var record = 12; record < 12 + tables * 16; record += 16)
        {
            if (System.Text.Encoding.ASCII.GetString(font, record, 4) == tag)
                return (ReadInt(font, record + 8), ReadInt(font, record + 12));
        }

        throw new InvalidOperationException("The font has no '" + tag + "' table.");
    }

    private static byte[] Table(byte[] font, string tag)
    {
        var (offset, length) = TableRecord(font, tag);
        return font.AsSpan(offset, length).ToArray();
    }

    /// <summary>
    /// OpenType's definition of xAvgCharWidth: every glyph with a non-zero advance, including those
    /// past numberOfHMetrics, which take the last advance in the table.
    /// </summary>
    private static int MeanOfNonZeroAdvances(byte[] font)
    {
        var metrics = ReadUShort(Table(font, "hhea"), 34);
        var glyphs = ReadUShort(Table(font, "maxp"), 4);
        var hmtx = Table(font, "hmtx");
        var advances = Enumerable.Range(0, glyphs)
            .Select(glyph => ReadUShort(hmtx, Math.Min(glyph, metrics - 1) * 4))
            .Where(advance => advance != 0)
            .ToList();
        return (int)Math.Round(advances.Average());
    }

    private static void PatchCmapToSymbol(byte[] font)
    {
        var (offset, _) = TableRecord(font, "cmap");
        var subtables = ReadUShort(font, offset + 2);
        var patched = 0;
        for (var index = 0; index < subtables; index++)
        {
            var record = offset + 4 + index * 8;
            var platform = ReadUShort(font, record);
            if (platform == 0)
            {
                // A Unicode-platform record would be taken for the character map ahead of the
                // symbol one, so it is made a Macintosh record, which is not read.
                font[record + 1] = 1;
            }
            else if (platform == 3 && ReadUShort(font, record + 2) == 1)
            {
                font[record + 3] = 0;
                patched++;
            }
        }

        patched.Should().BeGreaterThan(0, "the face has a Windows Unicode subtable to turn into a symbol one");
    }

    private static int ReadUShort(byte[] data, int at) => (data[at] << 8) | data[at + 1];
    private static int ReadShort(byte[] data, int at) => (short)ReadUShort(data, at);
    private static int ReadInt(byte[] data, int at) => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
    private static uint ReadUInt(byte[] data, int at) => (uint)ReadInt(data, at);
}
