using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// JPX images through a decoder that answers components written out here, so that each rule of
/// ISO 32000-1 8.9.5 page rendering applies is seen alone: which colour space, which palette,
/// which channel is which, and which is the soft mask.
/// </summary>
public class JpxImageTests
{
    private const string DrawIm1 = "q 10 0 0 10 0 0 cm /Im1 Do Q";

    private static readonly byte[] JpxData = [0xFF, 0x4F, 0xFF, 0x51];

    // ----- Which colour space -------------------------------------------------------------------

    [Test]
    public void AColourSpaceInTheDictionaryReadsTheComponentsAsTheyAre()
    {
        var image = DrawnImage(Image(1, 1, Components(8, [10], [20], [30])), ("/ColorSpace", "/DeviceRGB"));

        image.Data.ToArray().Should().Equal(10, 20, 30, 255);
    }

    [Test]
    [Arguments(16u, 3, new byte[] { 10, 20, 30, 255 })]
    [Arguments(17u, 1, new byte[] { 10, 10, 10, 255 })]
    public void WithNoColourSpaceTheColrBoxSaysWhatTheComponentsAre(uint enumerated, int count, byte[] expected)
    {
        var decoded = Image(1, 1, Components(8, new[] { 10, 20, 30 }.Take(count).Select(value => new[] { value }).ToArray()));
        var image = DrawnImage(WithColour(decoded, enumerated));

        image.Data.ToArray().Should().Equal(expected);
    }

    [Test]
    public void TheColrBoxOfTheHighestPrecedenceThatCanBeDrawnIsUsed()
    {
        var decoded = Image(1, 1, Components(8, [10], [20], [30]));
        var image = DrawnImage(new PageJpxImage(1, 1, decoded.Components)
        {
            ColorSpecifications =
            [
                new PageJpxColorSpecification(17, default, 0),
                new PageJpxColorSpecification(16, default, 2),
                new PageJpxColorSpecification(12, default, 1)
            ]
        });

        image.Data.ToArray().Should().Equal(10, 20, 30, 255);
    }

    [Test]
    public void AColrBoxNotDrawnIsReportedAndTheImageDrawnByItsComponents()
    {
        var drawn = Draw(WithColour(Image(1, 1, Components(8, [10], [20], [30])), 19));

        drawn.Problems.Should().Equal("UnsupportedFeature /Im1");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(10, 20, 30, 255);
    }

    [Test]
    [Arguments(1, new byte[] { 51, 51, 51, 255 })]
    [Arguments(4, new byte[] { 0, 255, 255, 255 })]
    public void ARawCodestreamWithNoColourSpaceIsDrawnByItsNumberOfComponents(int count, byte[] expected)
    {
        var values = count == 1 ? new[] { new[] { 51 } } : [[255], [0], [0], [0]];

        DrawnImage(Image(1, 1, Components(8, values))).Data.ToArray().Should().Equal(expected);
    }

    [Test]
    [Arguments(2)]
    [Arguments(5)]
    public void ARawCodestreamOfAnotherNumberOfComponentsIsNotDrawn(int count)
    {
        var drawn = Draw(Image(1, 1, Components(8, Enumerable.Repeat(new[] { 0 }, count).ToArray())));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
    }

    [Test]
    public void AColourSpaceOfMoreComponentsThanTheImageHasIsNotDrawn()
    {
        var drawn = Draw(Image(1, 1, Components(8, [0], [0], [0])), ("/ColorSpace", "/DeviceCMYK"));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
    }

    [Test]
    public void ASyccImageIsConvertedToRgb()
    {
        var image = DrawnImage(WithColour(Image(1, 1, Components(8, [100], [128], [200])), 18));

        // R = Y + 1.402 (Cr - 0.5), G = Y - 0.344 (Cb - 0.5) - 0.714 (Cr - 0.5), B = Y + 1.772 (Cb - 0.5).
        image.Data.ToArray().Should().Equal(202, 48, 101, 255);
    }

    [Test]
    public void ACielabBoxWithNoParametersSpreadsTheSamplesAsT801Says()
    {
        // L* from 0 to 100, a* from -85.3 over 170 and b* from -75.3 over 200: 128 and 96 are 0.
        var image = DrawnImage(WithColour(Image(2, 1, Components(8, [255, 0], [128, 128], [96, 96])), 14));

        image.Data.ToArray().Should().Equal(255, 255, 255, 255, 0, 0, 0, 255);
    }

    [Test]
    public void ACielabBoxsParametersSayWhatTheSamplesStandFor()
    {
        // L* over 255 from 0, a* and b* over 255 from -128: the samples are L* 50, a* 0 and b* 0, a
        // mid grey, which the defaults would read as a* 0 and b* 25, a yellow.
        var parameters = new byte[] { 0, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 255, 0, 0, 0, 128, 0, 0, 0, 255, 0, 0, 0, 128, 0, 0x44, 0x36, 0x35 };

        var image = DrawnImage(WithLab(Image(1, 1, Components(8, [50], [128], [128])), parameters));

        image.Data.ToArray().Should().Equal(119, 119, 119, 255);
    }

    [Test]
    public void CielabParametersThatCannotBeReadAreReportedAndTheDefaultsDrawn()
    {
        var drawn = Draw(WithLab(Image(1, 1, Components(8, [255], [128], [96])), [1, 2, 3]));

        drawn.Problems.Should().Equal("InvalidValue /Im1");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(255, 255, 255, 255);
    }

    [Test]
    public void AVendorColrBoxIsReportedAndTheNextOneTried()
    {
        var drawn = Draw(new PageJpxImage(1, 1, Components(8, [10], [20], [30]))
        {
            ColorSpecifications =
            [
                new PageJpxColorSpecification(0, default, 1) { VendorColorSpace = Enumerable.Range(1, 20).Select(b => (byte)b).ToArray() },
                new PageJpxColorSpecification(17, default, 0)
            ]
        });

        drawn.Problems.Should().Equal("UnsupportedFeature /Im1");
        drawn.Result.Diagnostics[0].Message.Should().Contain("vendor colour space, 01020304-0506-0708-090a-0b0c0d0e0f10,");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(10, 10, 10, 255);
    }

    // ----- Palettes -----------------------------------------------------------------------------

    [Test]
    public void WithNoColourSpaceThePaletteIsApplied()
    {
        var image = DrawnImage(Paletted(new PageJpxImage(2, 1, Components(8, [1, 0]))
        {
            ColorSpecifications = [new PageJpxColorSpecification(16, default, 0)]
        }));

        image.Data.ToArray().Should().Equal(255, 0, 0, 255, 0, 0, 255, 255);
    }

    [Test]
    public void ASignedPaletteColumnIsMovedUpToStartAtZero()
    {
        var image = DrawnImage(new PageJpxImage(2, 1, Components(8, [1, 0]))
        {
            ColorSpecifications = [new PageJpxColorSpecification(16, default, 0)],
            Palette = new PageJpxPalette(2, [8, 8, 8], new[] { -128, -128, 127, 127, -128, -128 }) { IsSigned = [true, true, true] },
            ComponentMappings = [new(0, 0), new(0, 1), new(0, 2)]
        });

        image.Data.ToArray().Should().Equal(255, 0, 0, 255, 0, 0, 255, 255);
    }

    [Test]
    public void AnIndexedColourSpaceReadsTheComponentAsIndicesAndThePaletteIsNotApplied()
    {
        var decoded = Paletted(new PageJpxImage(2, 1, Components(8, [1, 0])));

        var image = DrawnImage(decoded, (document, dictionary) => dictionary.Elements["/ColorSpace"] = new PdfArray(document,
            new PdfName("/Indexed"), new PdfName("/DeviceRGB"), new global::PdfPinata.Pdf.PdfInteger(1),
            new PdfString(Encoding.Latin1.GetString([0, 255, 0, 255, 255, 0]), PdfStringEncoding.RawEncoding)));

        image.Data.ToArray().Should().Equal(255, 255, 0, 255, 0, 255, 0, 255);
    }

    [Test]
    public void AMappingToAComponentTheImageDoesNotHaveIsReported()
    {
        var drawn = Draw(new PageJpxImage(1, 1, Components(8, [0]))
        {
            ComponentMappings = [new PageJpxComponentMapping(3, -1)]
        });

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("InvalidValue /Im1");
    }

    // ----- Channels and opacity -----------------------------------------------------------------

    [Test]
    public void TheChannelDefinitionsPutTheColoursInTheirPlaces()
    {
        var image = DrawnImage(new PageJpxImage(1, 1, Components(8, [30], [20], [10]))
        {
            ColorSpecifications = [new PageJpxColorSpecification(16, default, 0)],
            ChannelDefinitions = [Colour(0, 3), Colour(1, 2), Colour(2, 1)]
        });

        image.Data.ToArray().Should().Equal(10, 20, 30, 255);
    }

    [Test]
    public void AColourSpaceInTheDictionaryReadsTheColoursInTheOrderTheyAreEncodedWhateverTheChannelDefinitionsSay()
    {
        var image = DrawnImage(new PageJpxImage(1, 1, Components(8, [30], [20], [10]))
        {
            ChannelDefinitions = [Colour(0, 3), Colour(1, 2), Colour(2, 1)]
        }, ("/ColorSpace", "/DeviceRGB"));

        image.Data.ToArray().Should().Equal(30, 20, 10, 255);
    }

    [Test]
    [Arguments(1, PageJpxChannelType.Opacity, new byte[] { 200, 100, 50, 51 })]
    [Arguments(1, PageJpxChannelType.PremultipliedOpacity, new byte[] { 255, 255, 250, 51 })]
    [Arguments(2, PageJpxChannelType.Opacity, new byte[] { 255, 255, 250, 51 })]
    public void SMaskInDataTakesTheOpacityChannelAndDividesItOutWhereTheColoursAreMultipliedByIt(
        int smaskInData, PageJpxChannelType type, byte[] expected)
    {
        var image = DrawnImage(new PageJpxImage(1, 1, Components(8, [51], [200], [100], [50]))
        {
            ColorSpecifications = [new PageJpxColorSpecification(16, default, 0)],
            ChannelDefinitions = [new PageJpxChannelDefinition(0, type, 0), Colour(1, 1), Colour(2, 2), Colour(3, 3)]
        }, ("/SMaskInData", smaskInData));

        image.Data.ToArray().Should().Equal(expected);
    }

    [Test]
    public void WithNoSMaskInDataTheOpacityChannelIsLeftOut()
    {
        var image = DrawnImage(new PageJpxImage(1, 1, Components(8, [200], [100], [50], [51]))
        {
            ColorSpecifications = [new PageJpxColorSpecification(16, default, 0)],
            ChannelDefinitions = [Colour(0, 1), Colour(1, 2), Colour(2, 3), new PageJpxChannelDefinition(3, PageJpxChannelType.Opacity, 0)]
        });

        image.Data.ToArray().Should().Equal(200, 100, 50, 255);
    }

    [Test]
    public void WithNoChannelDefinitionsTheChannelAfterTheColoursIsTheOpacity()
    {
        var image = DrawnImage(Image(1, 1, Components(8, [200], [100], [50], [51])), ("/SMaskInData", 1));

        image.Data.ToArray().Should().Equal(200, 100, 50, 51);
    }

    [Test]
    public void SMaskInDataWithNoOpacityInTheDataIsReported()
    {
        var drawn = Draw(Image(1, 1, Components(8, [200], [100], [50])), ("/ColorSpace", "/DeviceRGB"), ("/SMaskInData", 1));

        drawn.Problems.Should().Equal("InvalidValue /Im1");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(200, 100, 50, 255);
    }

    [Test]
    public void AnSMaskIsDrawnInPlaceOfTheOpacityInTheData()
    {
        var drawn = Draw(Image(1, 1, Components(8, [200], [100], [50], [51])), (document, image) =>
        {
            Set(image, ("/ColorSpace", "/DeviceRGB"), ("/SMaskInData", 1));
            image.Elements["/SMask"] = SoftMask(document, [128]).Reference;
        });

        drawn.Problems.Should().Equal("InvalidValue /Im1");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(200, 100, 50, 128);
    }

    // ----- Samples ------------------------------------------------------------------------------

    [Test]
    public void SignedSamplesAreMovedUpToStartAtZero()
    {
        var image = DrawnImage(new PageJpxImage(2, 1, [new PageJpxComponent(2, 1, 1, 1, 8, true, new[] { -128, 127 })]),
            ("/ColorSpace", "/DeviceGray"));

        image.Data.ToArray().Should().Equal(0, 0, 0, 255, 255, 255, 255, 255);
    }

    [Test]
    [Arguments(12, 4095, 255)]
    [Arguments(12, 2048, 128)]
    [Arguments(4, 15, 255)]
    [Arguments(16, 32768, 128)]
    public void SamplesOfAnyDepthAreScaledToTheirRange(int depth, int sample, int expected)
    {
        var image = DrawnImage(new PageJpxImage(1, 1, [new PageJpxComponent(1, 1, 1, 1, depth, false, new[] { sample })]),
            ("/ColorSpace", "/DeviceGray"));

        image.Data.ToArray()[0].Should().Be((byte)expected);
    }

    [Test]
    public void AComponentSampledMoreCoarselyIsReadAtTheSampleThatCoversEachPosition()
    {
        // Two by two, the second and third components one sample for every two columns and rows.
        var decoded = new PageJpxImage(2, 2,
        [
            new PageJpxComponent(2, 2, 1, 1, 8, false, new[] { 1, 2, 3, 4 }),
            new PageJpxComponent(1, 1, 2, 2, 8, false, new[] { 50 }),
            new PageJpxComponent(1, 1, 2, 2, 8, false, new[] { 60 })
        ]);

        var image = DrawnImage(decoded, ("/ColorSpace", "/DeviceRGB"));

        image.Data.ToArray().Should().Equal(1, 50, 60, 255, 2, 50, 60, 255, 3, 50, 60, 255, 4, 50, 60, 255);
    }

    [Test]
    public void AnOriginOffTheGridStartsEachComponentWhereT800Says()
    {
        // XOsiz 1 with a separation of 2: the component's samples cover columns 2 and 3 of the
        // reference grid, then 4 and 5. Column 1, the image's first, is before them and is read
        // at the nearest, the first.
        var decoded = new PageJpxImage(4, 1, [new PageJpxComponent(2, 1, 2, 1, 8, false, new[] { 10, 20 })]) { OriginX = 1 };

        var image = DrawnImage(decoded, ("/ColorSpace", "/DeviceGray"));

        image.Data.ToArray().Where((_, index) => index % 4 == 0).Should().Equal(10, 10, 10, 20);
    }

    [Test]
    public void TheDecodeArrayIsIgnored()
    {
        var image = DrawnImage(Image(1, 1, Components(8, [10])), ("/ColorSpace", "/DeviceGray"), ("/Decode", new[] { 1, 0 }));

        image.Data.ToArray().Should().Equal(10, 10, 10, 255);
    }

    [Test]
    public void AColourKeyMaskIsApplied()
    {
        var image = DrawnImage(Image(2, 1, Components(8, [10, 200])), ("/ColorSpace", "/DeviceGray"), ("/Mask", new[] { 0, 50 }));

        image.Data.ToArray().Should().Equal(10, 10, 10, 0, 200, 200, 200, 255);
    }

    [Test]
    public void AColourKeyIsComparedWithTheSamplesAtTheirOwnDepth()
    {
        // 100 of 12 bits is in the key; scaled to 16 bits it would be 1600, and out of it.
        var image = DrawnImage(Image(2, 1, Components(12, [100, 300])), ("/ColorSpace", "/DeviceGray"), ("/Mask", new[] { 0, 200 }));

        image.Data.ToArray().Where((_, index) => index % 4 == 3).Should().Equal(0, 255);
    }

    // ----- ICC profiles -------------------------------------------------------------------------

    [Test]
    public void AnEmbeddedProfileIsDrawnThroughWhereTheRenderHasColourManagement()
    {
        var management = new FakeColorManagement();

        var drawn = Draw(WithProfile(Image(1, 1, Components(8, [51], [102], [153])), FakeProfile.Bytes(FakeProfile.Rgb)),
            colorManagement: management);

        drawn.Problems.Should().BeEmpty();
        management.Created.Should().ContainSingle();
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(153, 51, 64, 255);
    }

    [Test]
    public void WithNoColourManagementAnEmbeddedProfileIsDrawnByItsNumberOfComponents()
    {
        var image = DrawnImage(WithProfile(Image(1, 1, Components(8, [51], [102], [153])), FakeProfile.Bytes(FakeProfile.Rgb)));

        image.Data.ToArray().Should().Equal(51, 102, 153, 255);
    }

    [Test]
    public void AnEmbeddedProfileThatCannotBeReadIsReported()
    {
        var drawn = Draw(WithProfile(Image(1, 1, Components(8, [51], [102], [153])), [1, 2, 3]));

        drawn.Problems.Should().Equal("UnsupportedColorProfile /Im1");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(51, 102, 153, 255);
    }

    [Test]
    public void AnEmbeddedProfileOfMoreComponentsThanTheImageIsNotUsed()
    {
        var image = DrawnImage(WithProfile(Image(1, 1, Components(8, [51], [102], [153])), FakeProfile.Bytes(FakeProfile.Cmyk)));

        image.Data.ToArray().Should().Equal(51, 102, 153, 255);
    }

    [Test]
    public void WithNoChannelDefinitionsAColrBoxOfFewerColoursDrawsTheFirstChannels()
    {
        // Grey and an opacity, with no cdef box to say so and no /SMaskInData to use it.
        var image = DrawnImage(WithColour(Image(1, 1, Components(8, [51], [128])), 17));

        image.Data.ToArray().Should().Equal(51, 51, 51, 255);
    }

    [Test]
    public void ChannelDefinitionsThatNameMoreColoursThanTheColrBoxPassItOver()
    {
        var image = DrawnImage(new PageJpxImage(1, 1, Components(8, [10], [20], [30]))
        {
            ColorSpecifications = [new PageJpxColorSpecification(17, default, 0)],
            ChannelDefinitions = [Colour(0, 1), Colour(1, 2), Colour(2, 3)]
        });

        image.Data.ToArray().Should().Equal(10, 20, 30, 255);
    }

    [Test]
    public void OfColrBoxesOfEqualPrecedenceTheFirstIsUsed()
    {
        var image = DrawnImage(new PageJpxImage(1, 1, Components(8, [100], [128], [200]))
        {
            ColorSpecifications =
            [
                new PageJpxColorSpecification(16, default, 0),
                new PageJpxColorSpecification(18, default, 0),
                new PageJpxColorSpecification(16, default, 0),
                new PageJpxColorSpecification(18, default, 0),
                new PageJpxColorSpecification(16, default, 0)
            ]
        });

        image.Data.ToArray().Should().Equal(100, 128, 200, 255);
    }

    [Test]
    public void AnEmbeddedProfileThatColourManagementRefusesIsReportedAndDrawnByItsComponents()
    {
        var management = new FakeColorManagement { Create = _ => throw new InvalidOperationException("No.") };

        var drawn = Draw(WithProfile(Image(1, 1, Components(8, [51], [102], [153])), FakeProfile.Bytes(FakeProfile.Rgb)),
            colorManagement: management);

        drawn.Problems.Should().Equal("UnsupportedColorProfile /JPXDecode");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(51, 102, 153, 255);
    }

    // ----- What is not drawn --------------------------------------------------------------------

    [Test]
    public void WithNoDecoderAJpxImageIsReported()
    {
        var drawn = Drawn.Page(DrawIm1, Resources((_, image) => Set(image, ("/ColorSpace", "/DeviceRGB"))));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("no JPX decoder");
    }

    [Test]
    public void ADecoderThatThrowsIsReportedWithItsMessage()
    {
        var drawn = Draw(_ => throw new FormatException("Not a codestream."));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("Not a codestream.");
    }

    [Test]
    public void ADecoderThatAnswersNullIsReported()
    {
        var drawn = Draw(_ => null);

        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
    }

    [Test]
    public void AnImageLargerThanIsDrawnIsReported()
    {
        var drawn = Draw(Image(1 << 15, (1 << 13) + 1, Components(8, [0])), ("/ColorSpace", "/DeviceGray"));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("LimitReached /Im1");
    }

    [Test]
    public void TheDecoderIsHandedTheDataAndTheLimits()
    {
        PageJpxRequest asked = null;

        Draw(request =>
        {
            asked = request;
            return Image(1, 1, Components(8, [0]));
        }, ("/ColorSpace", "/DeviceGray"));

        asked.MaximumReduction.Should().Be(0);
        asked.MaximumSamples.Should().Be(1L << 28);
    }

    [Test]
    public void AnImageDrawnLargerThanItWasKeptAtIsDecodedAgainAndKeptAtThatSize()
    {
        var asked = new List<int>();
        var page = "q 1 0 0 1 0 0 cm /Im1 Do Q q 64 0 0 64 0 0 cm /Im1 Do Q q 64 0 0 64 0 0 cm /Im1 Do Q q 1 0 0 1 0 0 cm /Im1 Do Q";

        var drawn = Drawn.Page(page, Resources((_, image) => Set(image, ("/Width", 64), ("/Height", 64), ("/ColorSpace", "/DeviceGray"))),
            jpxDecoder: new Fake(request =>
            {
                asked.Add(request.MaximumReduction);
                var size = 64 >> request.MaximumReduction;
                return Image(size, size, [new PageJpxComponent(size, size, 1, 1, 8, false, new int[size * size])]);
            }));

        asked.Should().Equal(6, 0);
        drawn.Device.Images.Select(call => call.Image.Width).Should().Equal(1, 64, 64, 64);
    }

    [Test]
    public void AnImageTheDecoderDidNotReduceIsNotDecodedAgainForALargerDraw()
    {
        var asked = new List<int>();
        var page = "q 1 0 0 1 0 0 cm /Im1 Do Q q 64 0 0 64 0 0 cm /Im1 Do Q";

        var drawn = Drawn.Page(page, Resources((_, image) => Set(image, ("/Width", 64), ("/Height", 64), ("/ColorSpace", "/DeviceGray"))),
            jpxDecoder: new Fake(request =>
            {
                asked.Add(request.MaximumReduction);
                return Image(64, 64, [new PageJpxComponent(64, 64, 1, 1, 8, false, new int[64 * 64])]);
            }));

        asked.Should().Equal(6);
        drawn.Device.Images.Select(call => call.Image.Width).Should().Equal(64, 64);
    }

    [Test]
    public void ALargerDrawThatCannotBeDecodedDrawsTheSmallerOneKept()
    {
        var page = "q 1 0 0 1 0 0 cm /Im1 Do Q q 64 0 0 64 0 0 cm /Im1 Do Q q 1 0 0 1 0 0 cm /Im1 Do Q q 64 0 0 64 0 0 cm /Im1 Do Q";
        var decodes = 0;

        var drawn = Drawn.Page(page, Resources((_, image) => Set(image, ("/Width", 64), ("/Height", 64), ("/ColorSpace", "/DeviceGray"))),
            jpxDecoder: new Fake(
                _ =>
                {
                    decodes++;
                    return Image(1, 1, [new PageJpxComponent(1, 1, 1, 1, 8, false, new int[1])]);
                },
                _ =>
                {
                    decodes++;
                    throw new InvalidOperationException("Out of memory.");
                }));

        drawn.Device.Images.Select(call => call.Image.Width).Should().Equal(1, 1, 1, 1);
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
        decodes.Should().Be(2);
    }

    [Test]
    public void ALargerDrawThatCannotBeDecodedLeavesWhatIsKeptForEachIntentAsItWas()
    {
        const string small = "q 1 0 0 1 0 0 cm /Im1 Do Q ";
        const string large = "q 64 0 0 64 0 0 cm /Im1 Do Q ";
        var page = small + "/Perceptual ri " + small + large + "/RelativeColorimetric ri " + small;
        var profile = FakeProfile.Bytes(FakeProfile.Rgb);

        var drawn = Drawn.Page(page,
            Resources((_, image) => Set(image, ("/Width", 64), ("/Height", 64))),
            jpxDecoder: new Fake(request => request.MaximumReduction == 0
                ? throw new InvalidOperationException("Out of memory.")
                : WithProfile(Image(1, 1, Components(8, [51], [102], [153])), profile)),
            colorManagement: new FakeColorManagement());

        var images = drawn.Device.Images.Select(call => call.Image.Data.ToArray()).ToArray();
        images[3].Should().Equal(images[0]);
        images[2].Should().Equal(images[1]);
        images[1].Should().NotEqual(images[0]);
    }

    [Test]
    public void AStencilMaskCannotBeJpx()
    {
        var drawn = Draw(Image(1, 1, Components(1, [0])), ("/ImageMask", true));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
    }

    [Test]
    public void AFilterAfterJpxIsReported()
    {
        var drawn = Drawn.Page(DrawIm1, Resources((_, image) =>
        {
            Set(image, ("/ColorSpace", "/DeviceGray"));
            image.Elements["/Filter"] = new PdfArray(null, new PdfName("/JPXDecode"), new PdfName("/ASCIIHexDecode"));
        }), jpxDecoder: new Fake(_ => Image(1, 1, Components(8, [0]))));

        drawn.Device.Images.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
        drawn.Result.Diagnostics.Single().Message.Should().Contain("filtered after /JPXDecode");
    }

    [Test]
    public void AJpxSoftMaskIsReadAsItsFirstComponent()
    {
        var decoder = new Fake(_ => Image(1, 1, Components(8, [10], [20], [30])), _ => Image(1, 1, Components(8, [64])));

        var drawn = Drawn.Page(DrawIm1, Resources((document, image) =>
        {
            Set(image, ("/ColorSpace", "/DeviceRGB"));
            var mask = Drawn.Stream(document, JpxData);
            Set(mask, ("/Subtype", "/Image"), ("/Width", 1), ("/Height", 1), ("/ColorSpace", "/DeviceGray"), ("/Filter", "/JPXDecode"));
            image.Elements["/SMask"] = mask.Reference;
        }), jpxDecoder: decoder);

        drawn.Problems.Should().BeEmpty();
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(10, 20, 30, 64);
    }

    [Test]
    public void AJpxStencilMaskIsReported()
    {
        var drawn = Drawn.Page(DrawIm1, Resources((document, image) =>
        {
            Set(image, ("/ColorSpace", "/DeviceRGB"));
            var mask = Drawn.Stream(document, JpxData);
            Set(mask, ("/Subtype", "/Image"), ("/Width", 1), ("/Height", 1), ("/ImageMask", true), ("/Filter", "/JPXDecode"));
            image.Elements["/Mask"] = mask.Reference;
        }), jpxDecoder: new Fake(_ => Image(1, 1, Components(8, [10], [20], [30]))));

        drawn.Problems.Should().Equal("UnsupportedImage /Im1");
        drawn.Device.Images.Single().Image.Data.ToArray().Should().Equal(10, 20, 30, 255);
    }

    // ----- The seam's own checks ----------------------------------------------------------------

    [Test]
    public void TheSeamsTypesRefuseWhatCannotBeAnImage()
    {
        var samples = new int[1];
        new Action(() => _ = new PageJpxRequest(-1, 1)).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxRequest(0, 0)).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxImage(0, 1, Components(8, [0]))).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxImage(1, 0, Components(8, [0]))).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxImage(1, 1, [])).Should().Throw<ArgumentException>();
        new Action(() => _ = new PageJpxComponent(0, 1, 1, 1, 8, false, samples)).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxComponent(1, 1, 0, 1, 8, false, samples)).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxComponent(1, 1, 1, 1, 17, false, samples)).Should().Throw<ArgumentOutOfRangeException>();
        new Action(() => _ = new PageJpxComponent(1, 2, 1, 1, 8, false, samples)).Should().Throw<ArgumentException>();
        new Action(() => _ = new PageJpxPalette(1, [8, 8], new int[1])).Should().Throw<ArgumentException>();
        new Action(() => _ = new PageJpxPalette(1, [8, 8], new int[2]) { IsSigned = [true] }).Should().Throw<ArgumentException>();
    }

    // ----- Helpers ------------------------------------------------------------------------------

    private static PageJpxChannelDefinition Colour(int channel, int association) =>
        new(channel, PageJpxChannelType.Color, association);

    /// <summary>Components of one depth, one array of samples each, all of one size.</summary>
    private static PageJpxComponent[] Components(int depth, params int[][] samples) =>
        samples.Select(values => new PageJpxComponent(values.Length, 1, 1, 1, depth, false, values)).ToArray();

    private static PageJpxImage Image(int width, int height, PageJpxComponent[] components) =>
        new(width, height, components);

    private static PageJpxImage WithColour(PageJpxImage image, uint enumerated) =>
        new(image.Width, image.Height, image.Components) { ColorSpecifications = [new PageJpxColorSpecification(enumerated, default, 0)] };

    private static PageJpxImage WithLab(PageJpxImage image, byte[] parameters) =>
        new(image.Width, image.Height, image.Components)
        {
            ColorSpecifications = [new PageJpxColorSpecification(14, default, 0) { EnumeratedParameters = parameters }]
        };

    private static PageJpxImage WithProfile(PageJpxImage image, byte[] profile) =>
        new(image.Width, image.Height, image.Components) { ColorSpecifications = [new PageJpxColorSpecification(0, profile, 0)] };

    /// <summary>The image with a palette of two entries, blue then red, mapped from its first component.</summary>
    private static PageJpxImage Paletted(PageJpxImage image) =>
        new(image.Width, image.Height, image.Components)
        {
            ColorSpecifications = image.ColorSpecifications,
            Palette = new PageJpxPalette(2, [8, 8, 8], new[] { 0, 0, 255, 255, 0, 0 }),
            ComponentMappings = [new(0, 0), new(0, 1), new(0, 2)]
        };

    private static PageImage DrawnImage(PageJpxImage decoded, params (string Key, object Value)[] entries)
    {
        var drawn = Draw(decoded, entries);
        drawn.Problems.Should().BeEmpty();
        return drawn.Device.Images.Single().Image;
    }

    private static PageImage DrawnImage(PageJpxImage decoded, Action<PdfDocument, PdfDictionary> entries)
    {
        var drawn = Draw(decoded, entries);
        drawn.Problems.Should().BeEmpty();
        return drawn.Device.Images.Single().Image;
    }

    private static Drawn Draw(PageJpxImage decoded, params (string Key, object Value)[] entries) =>
        Draw(decoded, (_, image) => Set(image, entries));

    private static Drawn Draw(PageJpxImage decoded, Action<PdfDocument, PdfDictionary> entries,
        PageColorManagement colorManagement = null) =>
        Drawn.Page(DrawIm1, Resources(entries), jpxDecoder: new Fake(_ => decoded), colorManagement: colorManagement);

    private static Drawn Draw(PageJpxImage decoded, PageColorManagement colorManagement) =>
        Draw(decoded, (_, _) => { }, colorManagement);

    private static Drawn Draw(Func<PageJpxRequest, PageJpxImage> decode, params (string Key, object Value)[] entries) =>
        Drawn.Page(DrawIm1, Resources((_, image) => Set(image, entries)), jpxDecoder: new Fake(decode));

    private static Action<PdfDocument, PdfDictionary> Resources(Action<PdfDocument, PdfDictionary> entries) =>
        (document, resources) =>
        {
            var image = Drawn.Stream(document, JpxData);
            Set(image, ("/Subtype", "/Image"), ("/Width", 1), ("/Height", 1), ("/Filter", "/JPXDecode"));
            entries(document, image);
            Drawn.Add(document, resources, "/XObject", "/Im1", image);
        };

    private static PdfDictionary SoftMask(PdfDocument document, byte[] samples)
    {
        var mask = Drawn.Stream(document, samples);
        Set(mask, ("/Subtype", "/Image"), ("/Width", samples.Length), ("/Height", 1), ("/ColorSpace", "/DeviceGray"),
            ("/BitsPerComponent", 8));
        return mask;
    }

    private static void Set(PdfDictionary dictionary, params (string Key, object Value)[] entries)
    {
        foreach (var (key, value) in entries)
        {
            dictionary.Elements[key] = value switch
            {
                int integer => new global::PdfPinata.Pdf.PdfInteger(integer),
                bool boolean => new PdfBoolean(boolean),
                string name => new PdfName(name),
                int[] numbers => new PdfArray(null, numbers.Select(number => (PdfItem)new global::PdfPinata.Pdf.PdfInteger(number)).ToArray()),
                _ => throw new ArgumentException("No PDF item for " + value)
            };
        }
    }

    /// <summary>A decoder answering what it is told: the first function for the first image decoded, and the second for any after.</summary>
    private sealed class Fake(Func<PageJpxRequest, PageJpxImage> first, Func<PageJpxRequest, PageJpxImage> later = null) : PageJpxDecoder
    {
        private int _calls;

        public override PageJpxImage Decode(ReadOnlyMemory<byte> data, PageJpxRequest request) =>
            _calls++ == 0 || later == null ? first(request) : later(request);
    }
}
