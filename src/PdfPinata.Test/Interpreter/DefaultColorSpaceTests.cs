using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// The <c>/DefaultGray</c>, <c>/DefaultRGB</c> and <c>/DefaultCMYK</c> colour spaces of a page's
/// or a form's resources, which colour painted in a device space is drawn in instead
/// (ISO 32000-1 8.6.5.6), and a page's own <c>/OutputIntents</c>. The defaults here are
/// Separation and DeviceN spaces, whose colours are plainly not the device space's, so most of
/// these need no colour management.
/// </summary>
public class DefaultColorSpaceTests
{
    private const string Fill = " 0 0 5 5 re f";

    private const string GrayDrawnRed = "[/Separation /Red /DeviceRGB << /FunctionType 2 /Domain [0 1] /C0 [0 0 0] /C1 [1 0 0] /N 1 >>]";
    private const string GrayDrawnBlue = "[/Separation /Blue /DeviceRGB << /FunctionType 2 /Domain [0 1] /C0 [0 0 0] /C1 [0 0 1] /N 1 >>]";

    private static readonly PagePaint Red = new(1, 0, 0);
    private static readonly PagePaint Blue = new(0, 0, 1);
    private static readonly PagePaint White = new(1, 1, 1);

    private static PagePaint[] Fills(Drawn drawn) => drawn.Device.Fills.Select(fill => fill.Paint).ToArray();

    private static PdfDictionary FormWith(PdfDocument document, string content, string defaultGray = null)
    {
        var form = Drawn.Form(document, content);
        if (defaultGray != null)
        {
            var resources = new PdfDictionary(document);
            Drawn.AddText(document, resources, "/ColorSpace", "/DefaultGray", defaultGray);
            form.Elements["/Resources"] = resources;
        }

        return form;
    }

    /// <summary>
    /// A DeviceN space of three colorants over DeviceRGB whose tint transform turns the colour
    /// round, so 0.2 0.4 0.6 is drawn as 0.6 0.2 0.4.
    /// </summary>
    private static PdfArray TurnedRgb(PdfDocument document)
    {
        var turn = Drawn.Stream(document, "{ 3 1 roll }",
            ("/FunctionType", "4"), ("/Domain", "[0 1 0 1 0 1]"), ("/Range", "[0 1 0 1 0 1]"));
        return new PdfArray(document, new PdfName("/DeviceN"),
            new PdfArray(document, new PdfName("/A"), new PdfName("/B"), new PdfName("/C")),
            new PdfName("/DeviceRGB"), turn.Reference);
    }

    [Test]
    public void ADefaultGrayStandsInForDeviceGrayWhereverColourIsPaintedInIt()
    {
        var drawn = Drawn.Saved("1 g" + Fill + " /DeviceGray cs 1 sc" + Fill + " 1 G 0 0 m 5 5 l S"
                               + " q 1 0 0 1 0 0 cm /Im1 Do Q",
            (document, resources) =>
            {
                Drawn.AddText(document, resources, "/ColorSpace", "/DefaultGray", GrayDrawnRed);
                Drawn.Add(document, resources, "/XObject", "/Im1", Drawn.Stream(document, new byte[] { 255 },
                    ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"), ("/BitsPerComponent", "8"),
                    ("/ColorSpace", "/DeviceGray")));
            });

        Fills(drawn).Should().Equal(Red, Red);
        drawn.Device.Strokes.Single().Paint.Should().Be(Red);
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(255, 0, 0, 255);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void TheInitialColourIsDeviceGraysBlackAndNotTheDefaults()
    {
        var drawn = Drawn.Saved("0 0 5 5 re f", (document, resources) =>
            Drawn.AddText(document, resources, "/ColorSpace", "/DefaultGray", GrayDrawnBlue));

        Fills(drawn).Should().Equal(new PagePaint(0, 0, 0));
    }

    [Test]
    public void AFormIsDrawnInThePagesDefaultUnlessItsOwnResourcesNameOne()
    {
        var drawn = Drawn.Saved("/Fm1 Do /Fm2 Do /Fm3 Do 1 g" + Fill, (document, resources) =>
        {
            Drawn.AddText(document, resources, "/ColorSpace", "/DefaultGray", GrayDrawnRed);
            Drawn.Add(document, resources, "/XObject", "/Fm1", FormWith(document, "1 g" + Fill));

            var ownResources = FormWith(document, "1 g" + Fill);
            ownResources.Elements["/Resources"] = new PdfDictionary(document);
            Drawn.Add(document, resources, "/XObject", "/Fm2", ownResources);

            var own = FormWith(document, "1 g" + Fill + " /Fm4 Do", GrayDrawnBlue);
            Drawn.Add(document, own.Elements.GetDictionary("/Resources"), "/XObject", "/Fm4", FormWith(document, "1 g" + Fill));
            Drawn.Add(document, resources, "/XObject", "/Fm3", own);
        });

        Fills(drawn).Should().Equal(Red, Red, Blue, Blue, Red);
    }

    [Test]
    public void AFormsOwnDefaultIsNotThePagesAfterTheFormEnds()
    {
        var drawn = Drawn.Saved("/Fm1 Do 1 g" + Fill, (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Fm1", FormWith(document, "1 g" + Fill, GrayDrawnBlue)));

        Fills(drawn).Should().Equal(Blue, White);
    }

    [Test]
    public void TheSameImageDrawnUnderDifferentDefaultsIsDrawnInEach()
    {
        var drawn = Drawn.Saved("/Fm1 Do /Fm2 Do /Im1 Do /Fm1 Do", (document, resources) =>
        {
            var image = Drawn.Stream(document, new byte[] { 255 },
                ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"), ("/BitsPerComponent", "8"),
                ("/ColorSpace", "/DeviceGray"));
            Drawn.Add(document, resources, "/XObject", "/Im1", image);

            var red = FormWith(document, "/Im1 Do", GrayDrawnRed);
            var blue = FormWith(document, "/Im1 Do", GrayDrawnBlue);
            foreach (var form in new[] { red, blue })
                Drawn.Add(document, form.Elements.GetDictionary("/Resources"), "/XObject", "/Im1", image);
            Drawn.Add(document, resources, "/XObject", "/Fm1", red);
            Drawn.Add(document, resources, "/XObject", "/Fm2", blue);
        });

        drawn.Device.Images.Select(call => call.Image.Data.ToArray()).Should().BeEquivalentTo(
            [new byte[] { 255, 0, 0, 255 }, [0, 0, 255, 255], [255, 255, 255, 255], [255, 0, 0, 255]],
            options => options.WithStrictOrdering());
    }

    [Test]
    public void TheSameShadingPaintedUnderDifferentDefaultsIsPaintedInEach()
    {
        var drawn = Drawn.Saved("/Fm1 Do /Fm2 Do /Sh1 sh", (document, resources) =>
        {
            var shading = Drawn.Object(document, ("/ShadingType", "2"), ("/ColorSpace", "/DeviceGray"),
                ("/Coords", "[0 0 10 0]"), ("/Function", "<< /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [1] /N 1 >>"));
            Drawn.Add(document, resources, "/Shading", "/Sh1", shading);

            var red = FormWith(document, "/Sh1 sh", GrayDrawnRed);
            var blue = FormWith(document, "/Sh1 sh", GrayDrawnBlue);
            foreach (var form in new[] { red, blue })
                Drawn.Add(document, form.Elements.GetDictionary("/Resources"), "/Shading", "/Sh1", shading);
            Drawn.Add(document, resources, "/XObject", "/Fm1", red);
            Drawn.Add(document, resources, "/XObject", "/Fm2", blue);
        });

        drawn.Device.Fills.Select(fill => fill.Stops.Last()).Should().Equal("1 rgb(1,0,0)", "1 rgb(0,0,1)", "1 rgb(1,1,1)");
    }

    [Test]
    public void TheSameTilingPatternPaintedUnderDifferentDefaultsIsRecordedInEach()
    {
        const string Paint = "/Pattern cs /P1 scn 0 0 50 50 re f";
        var drawn = Drawn.Saved("/Fm1 Do /Fm2 Do " + Paint, (document, resources) =>
        {
            var pattern = Drawn.Stream(document, "1 g 0 0 5 5 re f", ("/PatternType", "1"), ("/PaintType", "1"),
                ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"), ("/XStep", "10"), ("/YStep", "10"));
            Drawn.Add(document, resources, "/Pattern", "/P1", pattern);

            var red = FormWith(document, Paint, GrayDrawnRed);
            var blue = FormWith(document, Paint, GrayDrawnBlue);
            foreach (var form in new[] { red, blue })
                Drawn.Add(document, form.Elements.GetDictionary("/Resources"), "/Pattern", "/P1", pattern);
            Drawn.Add(document, resources, "/XObject", "/Fm1", red);
            Drawn.Add(document, resources, "/XObject", "/Fm2", blue);
        });

        drawn.Device.Fills.Select(fill =>
        {
            var cell = new RecordingDevice();
            fill.ShaderAs<PageTiling>().Cell.Replay(cell, XMatrix.Identity);
            return cell.Fills.Single().Paint;
        }).Should().Equal(Red, Blue, White);
    }

    [Test]
    public void TheSameSoftMaskSetUnderDifferentDefaultsIsReadInEach()
    {
        const string Masked = "/GS1 gs 0 0 5 5 re f";
        var drawn = Drawn.Saved("/Fm1 Do " + Masked, (document, resources) =>
        {
            var group = Drawn.Stream(document, "1 g 0 0 10 10 re f", ("/Type", "/XObject"), ("/Subtype", "/Form"),
                ("/BBox", "[0 0 10 10]"), ("/Group", "<< /S /Transparency >>"));
            var state = Drawn.Object(document, ("/SMask", Drawn.Object(document, ("/S", "/Luminosity"), ("/G", group))));
            Drawn.Add(document, resources, "/ExtGState", "/GS1", state);

            var red = FormWith(document, Masked, GrayDrawnRed);
            Drawn.Add(document, red.Elements.GetDictionary("/Resources"), "/ExtGState", "/GS1", state);
            Drawn.Add(document, resources, "/XObject", "/Fm1", red);
        }, composes: _ => true);

        drawn.Device.Groups.Select(masked =>
        {
            var mask = new RecordingDevice();
            masked.SoftMask.Group.Replay(mask, XMatrix.Identity);
            return mask.Fills.Single().Paint;
        }).Should().Equal(Red, White);
    }

    [Test]
    [Arguments("/DeviceRGB")]
    [Arguments("[/Indexed /DeviceGray 0 <00>]")]
    [Arguments("/Pattern")]
    [Arguments("[/Separation /None /DeviceGray << /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>]")]
    public void ADefaultThatCannotStandInForTheDeviceSpaceIsReportedAndPassedOver(string definition)
    {
        var drawn = Drawn.Saved("0.5 g" + Fill + " 0.5 g" + Fill, (document, resources) =>
            Drawn.AddText(document, resources, "/ColorSpace", "/DefaultGray", definition));

        Fills(drawn).Should().Equal(new PagePaint(0.5, 0.5, 0.5), new PagePaint(0.5, 0.5, 0.5));
        drawn.Problems.Should().Equal("InvalidValue /DefaultGray");
    }

    [Test]
    public void ADefaultThatIsNotResolvedIsReportedAsSuchAndTheDeviceSpaceIsUsed()
    {
        var drawn = Drawn.Saved("0.2 0.4 0.6 rg" + Fill, (document, resources) =>
            Drawn.AddText(document, resources, "/ColorSpace", "/DefaultRGB", "/NoSuchSpace"));

        Fills(drawn).Should().Equal(new PagePaint(0.2, 0.4, 0.6));
        drawn.Result.Diagnostics.Single().Message.Should().Contain("The device space is drawn in its place.");
    }

    [Test]
    public void ASpotColoursDeviceAlternateIsDrawnInADefaultThatIsItselfASeparation()
    {
        var drawn = Drawn.Saved("/Sp cs 1 sc" + Fill, (document, resources) =>
        {
            Drawn.AddText(document, resources, "/ColorSpace", "/DefaultGray", GrayDrawnRed);
            Drawn.AddText(document, resources, "/ColorSpace", "/Sp",
                "[/Separation /Spot /DeviceGray << /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>]");
        });

        Fills(drawn).Should().Equal(Red);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ADeviceSpaceInsideADefaultIsTheDeviceSpaceItself()
    {
        var drawn = Drawn.Saved("0.2 0.4 0.6 rg" + Fill, (document, resources) =>
            Drawn.Add(document, resources, "/ColorSpace", "/DefaultRGB", TurnedRgb(document)));

        Fills(drawn).Should().Equal(new PagePaint(0.6, 0.2, 0.4));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnIndexedBaseIsDrawnInTheDefaultAndAnIccBasedAlternateIsNot()
    {
        var drawn = Drawn.Saved("/Cs1 cs 0 sc" + Fill + " /Cs2 cs 0.2 0.4 0.6 sc" + Fill, (document, resources) =>
        {
            Drawn.Add(document, resources, "/ColorSpace", "/DefaultRGB", TurnedRgb(document));
            Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/Indexed /DeviceRGB 0 <336699>]");
            FakeProfile.AddSpace(document, resources, FakeProfile.Bytes(FakeProfile.Rgb), alternate: "/DeviceRGB", name: "/Cs2");
        });

        Fills(drawn).Should().Equal(new PagePaint(0.6, 0.2, 0.4), new PagePaint(0.2, 0.4, 0.6));
    }

    [Test]
    public void ADefaultCmykOfAnIccProfileIsDrawnThroughThatProfile()
    {
        var management = new FakeColorManagement();
        var profile = FakeProfile.Bytes(FakeProfile.Cmyk, marker: 5);

        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill, (document, resources) =>
            FakeProfile.AddSpace(document, resources, profile, name: "/DefaultCMYK"), colorManagement: management);

        management.Created.Should().ContainSingle().Which.Profile.Data.ToArray().Should().Equal(profile);
        Fills(drawn).Single().Red.Should().BeApproximately(0.4, 1e-6);
        Fills(drawn).Single().Green.Should().BeApproximately(0.1, 1e-6);
    }

    [Test]
    public void APagesOwnOutputIntentIsUsedInPlaceOfTheDocuments()
    {
        var management = new FakeColorManagement();
        var pages = FakeProfile.Bytes(FakeProfile.Cmyk, marker: 2);

        var drawn = Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill, (document, _) =>
        {
            FakeProfile.SetOutputIntent(document, FakeProfile.Bytes(FakeProfile.Cmyk, marker: 1));
            var intent = Drawn.Object(document, ("/Type", "/OutputIntent"), ("/S", "/GTS_PDFX"),
                ("/DestOutputProfile", FakeProfile.Stream(document, pages)));
            document.Pages[0].Elements["/OutputIntents"] = new PdfArray(document, intent.Reference);
        }, colorManagement: management);

        management.Created.Should().ContainSingle().Which.Profile.Data.ToArray().Should().Equal(pages);
        Fills(drawn).Single().Red.Should().BeApproximately(0.4, 1e-6);
    }

    [Test]
    [Arguments("[]")]
    [Arguments("null")]
    public void APageWhoseOutputIntentsNameNoProfileIsDrawnThroughTheDocuments(string pageIntents)
    {
        var management = new FakeColorManagement();
        var documents = FakeProfile.Bytes(FakeProfile.Cmyk, marker: 1);

        Drawn.Saved("0.1 0.2 0.3 0.4 k" + Fill, (document, _) =>
        {
            FakeProfile.SetOutputIntent(document, documents);
            document.Pages[0].Elements["/OutputIntents"] = new PdfLiteral(pageIntents);
        }, colorManagement: management);

        management.Created.Should().ContainSingle().Which.Profile.Data.ToArray().Should().Equal(documents);
    }

    [Test]
    public void PagesWhoseOwnOutputIntentsNameOneProfileStreamShareItsConverter()
    {
        var management = new FakeColorManagement();
        var page = Drawn.PageOf("0.1 0.2 0.3 0.4 k" + Fill);
        var document = page.Owner;
        document.AddPage().Contents.AppendContent().CreateStream(System.Text.Encoding.Latin1.GetBytes("0.1 0.2 0.3 0.4 k" + Fill));
        var profile = FakeProfile.Stream(document, FakeProfile.Bytes(FakeProfile.Cmyk));
        foreach (var each in document.Pages)
        {
            var intent = Drawn.Object(document, ("/Type", "/OutputIntent"), ("/S", "/GTS_PDFX"), ("/DestOutputProfile", profile));
            each.Elements["/OutputIntents"] = new PdfArray(document, intent.Reference);
        }

        var reopened = Helpers.Saved.Reopened(document);
        foreach (var each in reopened.Pages)
            PageRendering.Render(each, new RecordingDevice(), colorManagement: management);

        management.Created.Should().ContainSingle();
    }
}
