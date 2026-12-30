using System.IO;
using System.Linq;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   What a page drawn with a font face made from bytes (#669) looks like once a reader has
///   rasterized it: the glyphs of that face, in the places that face puts them.
/// </summary>
[Rasterizing]
public class FontFaceFromBytesRenderingTests
{
    private const string OutDir = "Out/FontFaceFromBytes";

    private const ushort UnitsPerEm = 2048;

    [Test, GoldenImage]
    [Arguments("LiberationSans-Regular.ttf", "Arial")]
    [Arguments("SourceCodePro-Regular.otf", PinnedFontResolver.CffFamilyName)]
    public void TextInAFaceIsThePixelsOfTheResolvedFontOfTheSameFile(string file, string family)
    {
        using var rasterized = new Rasterizations(OutDir);
        var name = Path.GetFileNameWithoutExtension(file);

        var ofFace = rasterized.FirstPageOf(
            Drawn("Hamburgefonstiv", new XFont(XFontFace.FromBytes(Asset(file)), 48)), name + "_face");
        var resolved = rasterized.FirstPageOf(
            Drawn("Hamburgefonstiv", new XFont(family, 48, XFontStyle.Regular,
                new XPdfFontOptions(PdfFontEncoding.Unicode))), name + "_resolved");

        var ink = PageInk.DarkPixelsOf(ofFace);
        ink.Count.Should().BeGreaterThan(1000, "the text has to be there to be compared");
        ink.Should().Equal(PageInk.DarkPixelsOf(resolved));
    }

    [Test, GoldenImage]
    public void TwoFacesOfOneFamilyNameAreEachDrawnInTheirOwnDocument()
    {
        const double size = 100;
        var narrow = XFontFace.FromBytes(LiberationSansWithH(1000));
        var wide = XFontFace.FromBytes(LiberationSansWithH(1500));

        var first = Drawn("HH", new XFont(narrow, size));
        var second = Drawn("HH", new XFont(wide, size));

        using var rasterized = new Rasterizations(OutDir);
        var ofNarrow = rasterized.FirstPageOf(first, "narrow");
        var ofWide = rasterized.FirstPageOf(second, "wide");

        var between = (1500 - 1000) * size / UnitsPerEm * PageInk.ScaleOf(ofNarrow);
        (RightEdgeOfInk(ofWide) - RightEdgeOfInk(ofNarrow)).Should().BeApproximately(between, 2);
    }

    private static double RightEdgeOfInk(IMagickImage<byte> page) =>
        PageInk.DarkPixelsOf(page).Max(pixel => pixel.X);

    private static PdfDocument Drawn(string text, XFont font)
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        gfx.DrawString(text, font, XBrushes.Black, new XPoint(40, 200));
        return document;
    }

    private static byte[] Asset(string file) =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("Fonts", file));

    private static byte[] LiberationSansWithH(ushort advance) =>
        new TrueTypeGlyphs(Asset("LiberationSans-Regular.ttf")).WithAdvanceOf('H', advance);
}
