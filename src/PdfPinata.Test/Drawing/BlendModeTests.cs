using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

public class BlendModeTests
{
    [Test]
    public void TheModeIsNormalUntilSetAndRestoreAndEndContainerPutItBack()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        gfx.BlendMode.Should().Be(XBlendMode.Normal);

        var state = gfx.Save();
        gfx.BlendMode = XBlendMode.Multiply;
        var container = gfx.BeginContainer();
        gfx.BlendMode = XBlendMode.Screen;

        gfx.EndContainer(container);
        gfx.BlendMode.Should().Be(XBlendMode.Multiply);
        gfx.Restore(state);
        gfx.BlendMode.Should().Be(XBlendMode.Normal);
    }

    [Test]
    public void AContextThatOnlyMeasuresKeepsTheModeToo()
    {
        using var gfx = XGraphics.CreateMeasureContext(new XSize(100, 100), XGraphicsUnit.Point,
            XPageDirection.Downwards);

        var state = gfx.Save();
        gfx.BlendMode = XBlendMode.Darken;
        gfx.BlendMode.Should().Be(XBlendMode.Darken);
        gfx.Restore(state);

        gfx.BlendMode.Should().Be(XBlendMode.Normal);
    }

    [Test]
    public void AValueThatIsNoModeIsRefused()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var setting = () => gfx.BlendMode = (XBlendMode)16;

        setting.Should().Throw<ArgumentException>();
    }

    [Test]
    public void SettingAModeAndDrawingNothingInItWritesNothing()
    {
        var never = ContentOf(gfx => gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10));
        var unused = ContentOf(gfx =>
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.BlendMode = XBlendMode.Normal;
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            gfx.BlendMode = XBlendMode.Screen;
        });

        unused.Should().Equal(never);
    }

    [Test]
    public void GoingBackToNormalWritesNormalAndOneModeIsOneResource()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            foreach (var mode in new[] { XBlendMode.Multiply, XBlendMode.Normal, XBlendMode.Multiply })
            {
                gfx.BlendMode = mode;
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            }
        }

        var states = page.Resources.Elements.GetDictionary("/ExtGState")!;
        var modes = states.Elements.KeyNames
            .Select(name => states.Elements.GetDictionary(name.Value)!.Elements.GetName("/BM"))
            .Where(mode => mode.Length > 0);

        modes.Should().BeEquivalentTo("/Multiply", "/Normal");
    }

    // Text knockout stops the glyphs of one text object blending with each other (ISO 32000-1
    // 9.3.8). Ghostscript does not show it where only the mode changed, so no raster can check this.
    [Test]
    public void AStringInAModeAndTheOneAfterItHaveTextObjectsOfTheirOwn()
    {
        var font = new XFont("Liberation Sans", 20);
        var content = System.Text.Encoding.Latin1.GetString(ContentOf(gfx =>
        {
            gfx.DrawString("one", font, XBrushes.Red, 10, 50);
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawString("two", font, XBrushes.Red, 10, 50);
            gfx.DrawString("three", font, XBrushes.Red, 10, 50);
            gfx.BlendMode = XBlendMode.Normal;
            gfx.DrawString("four", font, XBrushes.Red, 10, 50);
            gfx.DrawString("five", font, XBrushes.Red, 10, 50);
        }));

        content.Split('\n').Count(line => line == "BT").Should().Be(4);
    }

    [Test]
    public void ADocumentOfAVersionBeforeTransparencyIsGivenNoMode()
    {
        var document = new PdfDocument { Version = 13 };
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        Saved(document).Should().NotContain("/Multiply");
    }

    [Test]
    public void APageDrawnInAModeIsGivenATransparencyGroup()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        document.Save(Stream.Null, false);

        page.Elements.GetDictionary("/Group").Should().NotBeNull();
    }

    [Test]
    public void APageWithAFormThatBlendsIsGivenATransparencyGroup()
    {
        var document = new PdfDocument();
        var form = new XForm(document, XUnit.FromPoint(10), XUnit.FromPoint(10));
        using (var inside = XGraphics.FromForm(form))
        {
            inside.BlendMode = XBlendMode.Multiply;
            inside.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawImage(form, 0, 0);

        document.Save(Stream.Null, false);

        page.Elements.GetDictionary("/Group").Should().NotBeNull();
    }

    [Test]
    public void PdfA1RefusesAModeAndNamesIt()
    {
        var saving = SavingWithAMode(PdfAConformance.PdfA1B, XBlendMode.SoftLight);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-1*page 1*/SoftLight*");
    }

    [Test]
    public void PdfA2AllowsAMode() =>
        SavingWithAMode(PdfAConformance.PdfA2B, XBlendMode.SoftLight).Should().NotThrow();

    [Test]
    public void PdfA1IsNotBotheredByNormalAskedForOutright()
    {
        var saving = SavingWithAMode(PdfAConformance.PdfA1B, XBlendMode.Normal);

        saving.Should().NotThrow();
    }

    private static Action SavingWithAMode(PdfAConformance conformance, XBlendMode mode)
    {
        var document = new PdfDocument();
        document.Options.Conformance = conformance;
        document.Info.Title = "Blend mode";
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            gfx.BlendMode = mode;
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        return () => document.Save(Stream.Null, false);
    }

    private static byte[] ContentOf(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);

        return PageContent.Of(page);
    }

    private static string Saved(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return System.Text.Encoding.Latin1.GetString(stream.ToArray());
    }
}
