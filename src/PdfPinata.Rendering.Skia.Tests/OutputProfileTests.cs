using System;
using System.IO;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PdfPinata.Rendering.Skia.Tests.Helpers;
using PdfPinata.Test.Helpers;
using PinataLabs.ImagePastel.ColorManagement;
using SkiaSharp;
using TUnit.Core;

namespace PdfPinata.Rendering.Skia.Tests;

/// <summary>
/// A page rendered to an RGB space other than sRGB: what the pixels hold, and what the bitmap and
/// the encoded image say they are. Nothing here asks Ghostscript.
/// </summary>
public class OutputProfileTests
{
    private static readonly IccColorManagement ToDisplayP3 =
        new(IccColorManagement.Fogra39Coated, IccColorManagement.DisplayP3);

    private static PdfPage Page(string content, Action<PdfDocument, PdfPage> page = null) =>
        Saved.Reopened(HandWritten.Page(content, 20, 20, page)).Pages[0];

    private static PdfPage Filled(string colour, Action<PdfDocument, PdfPage> page = null) =>
        Page(colour + " 0 0 20 20 re f", page);

    /// <summary>The numbers a pixel holds, whatever colour space the bitmap says they are in.</summary>
    private static (int Red, int Green, int Blue) Held(SKBitmap bitmap, int x = 10, int y = 10)
    {
        var pixel = bitmap.GetPixelSpan().Slice(y * bitmap.RowBytes + x * 4, 4);
        return bitmap.ColorType == SKColorType.Bgra8888 ? (pixel[2], pixel[1], pixel[0]) : (pixel[0], pixel[1], pixel[2]);
    }

    private static (int Red, int Green, int Blue) Held(PdfPage page, PageColorManagement management)
    {
        using var bitmap = page.ToSKBitmap(new PageRenderOptions { ColorManagement = management });
        return Held(bitmap);
    }

    private static void ShouldBeWithinOne((int Red, int Green, int Blue) held, int red, int green, int blue)
    {
        held.Red.Should().BeCloseTo(red, 1);
        held.Green.Should().BeCloseTo(green, 1);
        held.Blue.Should().BeCloseTo(blue, 1);
    }

    /// <summary>What the engine makes of an sRGB colour in Display P3, in levels of 255.</summary>
    private static (int Red, int Green, int Blue) SrgbInDisplayP3((int Red, int Green, int Blue) srgb)
    {
        var rgb = new float[3];
        ToDisplayP3.CreateConverter(PageColorProfile.Read(Profiles.Srgb), PageRenderingIntent.RelativeColorimetric)
            .Convert([srgb.Red / 255f, srgb.Green / 255f, srgb.Blue / 255f], rgb);
        return ((int)Math.Round(rgb[0] * 255), (int)Math.Round(rgb[1] * 255), (int)Math.Round(rgb[2] * 255));
    }

    /// <summary>A colour management that names an output and converts nothing.</summary>
    private sealed class NamesAnOutput(PageColorProfile output) : PageColorManagement
    {
        public override PageColorProfile OutputProfile => output;

        public override PageColorConverter CreateConverter(PageColorProfile source, PageRenderingIntent intent) => null;
    }

    // ----- What the bitmap and the image say they are -------------------------------------------

    [Test]
    public void ABitmapRenderedToDisplayP3IsTaggedWithItAndHoldsItsNumbers()
    {
        using var bitmap = Filled("1 0 0 rg").ToSKBitmap(new PageRenderOptions { ColorManagement = ToDisplayP3 });

        bitmap.ColorSpace.Should().NotBeNull();
        bitmap.ColorSpace.IsSrgb.Should().BeFalse();
        ShouldBeWithinOne(Held(bitmap), 234, 51, 35);
    }

    [Test]
    [Arguments(SKEncodedImageFormat.Png)]
    [Arguments(SKEncodedImageFormat.Jpeg)]
    public void AnImageRenderedToDisplayP3CarriesTheProfile(SKEncodedImageFormat format)
    {
        using var stream = new MemoryStream();
        Filled("1 0 0 rg").ToImage(stream, format, options: new PageRenderOptions { ColorManagement = ToDisplayP3 })
            .IsComplete.Should().BeTrue();

        stream.Position = 0;
        using var codec = SKCodec.Create(stream);
        codec.Info.ColorSpace.Should().NotBeNull();
        codec.Info.ColorSpace.IsSrgb.Should().BeFalse();
    }

    [Test]
    public void WithNoColourManagementTheBitmapIsUntaggedAndRedIsRed()
    {
        using var bitmap = Filled("1 0 0 rg").ToSKBitmap();

        bitmap.ColorSpace.Should().BeNull();
        Held(bitmap).Should().Be((255, 0, 0));
    }

    [Test]
    public void ColourManagementThatNamesNoOutputLeavesTheBitmapUntagged()
    {
        using var bitmap = Filled("1 0 0 rg").ToSKBitmap(new PageRenderOptions { ColorManagement = IccColorManagement.Default });

        bitmap.ColorSpace.Should().BeNull();
        Held(bitmap).Should().Be((255, 0, 0));
    }

    // ----- An output a page cannot be rendered to -----------------------------------------------

    [Test]
    public void AnOutputProfileThatIsCmykIsRefused()
    {
        var management = new NamesAnOutput(IccColorManagement.Fogra39Coated);
        var page = Filled("1 0 0 rg");

        var toBitmap = () => page.ToSKBitmap(new PageRenderOptions { ColorManagement = management });
        toBitmap.Should().Throw<ArgumentException>().WithMessage("*4 components*");

        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        var toCanvas = () => page.Render(canvas, new PageRenderOptions { ColorManagement = management });
        toCanvas.Should().Throw<ArgumentException>().WithMessage("*4 components*");
    }

    // A profile of tables has no primaries for Skia to read. Taking the red primary out of a
    // matrix profile leaves it as short of one.
    [Test]
    public void ABitmapCannotBeTaggedWithAnOutputProfileSkiaCannotDescribe()
    {
        var bytes = (byte[])Profiles.AdobeRgb.Clone();
        var tag = bytes.AsSpan().IndexOf("rXYZ"u8);
        tag.Should().BePositive();
        bytes[tag] = (byte)'x';
        var management = new NamesAnOutput(PageColorProfile.Read(bytes));
        var page = Filled("1 0 0 rg");

        var toBitmap = () => page.ToSKBitmap(new PageRenderOptions { ColorManagement = management });
        toBitmap.Should().Throw<ArgumentException>().WithMessage("*cannot describe*");

        using var bitmap = new SKBitmap(20, 20);
        using var canvas = new SKCanvas(bitmap);
        var toCanvas = () => page.Render(canvas, new PageRenderOptions { ColorManagement = management });
        toCanvas.Should().NotThrow();
    }

    // ----- What the pixels hold -----------------------------------------------------------------

    [Test]
    public void TheBackgroundIsAnSrgbColourTakenToTheOutput()
    {
        using var bitmap = Page("").ToSKBitmap(new PageRenderOptions { ColorManagement = ToDisplayP3, Background = new SKColor(255, 0, 0) });

        ShouldBeWithinOne(Held(bitmap), 234, 51, 35);
    }

    [Test]
    public void AColourAlreadyInTheOutputSpaceIsPaintedAsItsOwnNumbers()
    {
        var page = Filled("/Cs1 cs 1 0 0 sc", (document, added) => HandWritten.Resource(document, added, "/ColorSpace", "/Cs1",
            Profiles.IccBased(document, IccColorManagement.DisplayP3.Data.ToArray(), 3)));

        Held(page, ToDisplayP3).Should().Be((255, 0, 0));
    }

    // FOGRA39's yellow is outside sRGB, which holds its blue at nothing. Display P3 reaches it.
    [Test]
    public void AnInkOutsideSrgbIsKeptInDisplayP3()
    {
        var page = Filled("0 0 1 0 k");

        Held(page, IccColorManagement.Default).Blue.Should().Be(0);
        Held(page, ToDisplayP3).Blue.Should().BeCloseTo(60, 2);
    }

    // Each is colour page rendering works out in sRGB with no profile's help.
    [Test]
    [Arguments("0.5 g")]
    [Arguments("0.2 0.7 0.4 rg")]
    [Arguments("0.1 0.6 0.9 0.2 k")]
    [Arguments("/Lab cs 60 40 30 sc")]
    [Arguments("/Cal cs 0.8 0.3 0.1 sc")]
    [Arguments("/Gray cs 0.4 sc")]
    public void ColourWorkedOutInSrgbIsTakenToTheOutput(string colour)
    {
        var page = Filled(colour, (document, added) =>
        {
            HandWritten.Resource(document, added, "/ColorSpace", "/Lab",
                new PdfLiteral("[/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-100 100 -100 100] >>]"));
            HandWritten.Resource(document, added, "/ColorSpace", "/Cal",
                new PdfLiteral("[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505] >>]"));
            HandWritten.Resource(document, added, "/ColorSpace", "/Gray",
                new PdfLiteral("[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]"));
        });
        var noCmykProfile = new IccColorManagement(null, IccColorManagement.DisplayP3);

        var expected = SrgbInDisplayP3(Held(page, null));

        ShouldBeWithinOne(Held(page, noCmykProfile), expected.Red, expected.Green, expected.Blue);
    }

    // The device decodes a JPEG to sRGB, which is not what the bitmap holds.
    [Test]
    public void ADeviceRgbJpegIsTakenToTheOutput()
    {
        using var red = new SKBitmap(16, 16);
        red.Erase(new SKColor(255, 0, 0));
        using var jpeg = red.Encode(SKEncodedImageFormat.Jpeg, 100);
        var page = Page("q 20 0 0 20 0 0 cm /Im1 Do Q", (document, added) =>
            HandWritten.Image(document, added, "/Im1", jpeg.ToArray(), image =>
            {
                image.Elements.SetInteger("/Width", 16);
                image.Elements.SetInteger("/Height", 16);
                image.Elements.SetInteger("/BitsPerComponent", 8);
                image.Elements.SetName("/ColorSpace", "/DeviceRGB");
                image.Elements.SetName("/Filter", "/DCTDecode");
            }));

        var expected = SrgbInDisplayP3(Held(page, null));

        expected.Green.Should().BeGreaterThan(40);
        ShouldBeWithinOne(Held(page, ToDisplayP3), expected.Red, expected.Green, expected.Blue);
    }

    [Test]
    public void NamingSrgbAsTheOutputDrawsWhatNamingNoneDoes()
    {
        const string content =
            "1 0 0 rg 0 0 5 20 re f 0.5 g 5 0 5 20 re f 0.1 0.6 0.9 0.2 k 10 0 5 20 re f /Lab cs 60 40 30 sc 15 0 5 20 re f";
        var page = Page(content, (document, added) => HandWritten.Resource(document, added, "/ColorSpace", "/Lab",
            new PdfLiteral("[/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-100 100 -100 100] >>]")));
        var toSrgb = new IccColorManagement(IccColorManagement.Fogra39Coated, PageColorProfile.Read(IccProfileFactory.CreateSrgb().ToByteArray()));

        using var named = page.ToSKBitmap(new PageRenderOptions { ColorManagement = toSrgb });
        using var unnamed = page.ToSKBitmap(new PageRenderOptions { ColorManagement = IccColorManagement.Default });

        named.GetPixelSpan().SequenceEqual(unnamed.GetPixelSpan()).Should().BeTrue();
    }
}
