using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// What CalGray, CalRGB and Lab colour asks of a colour management that names an output profile,
/// and what is drawn where it is not answered. The colours themselves are checked against a real
/// engine in PdfPinata.Rendering.Skia.Tests.
/// </summary>
public class CieToOutputTests
{
    private const string Lab = "[/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-128 127 -128 127] >>]";

    private const string CalRgb =
        "[/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505] >>]";

    private const string CalGray = "[/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>]";

    private static Drawn Page(string space, string colour, PageColorManagement management = null) =>
        Drawn.Saved($"/Cs1 cs {colour} sc 0 0 5 5 re f",
            (document, resources) => Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", space), colorManagement: management);

    private static int[] LevelsOf(Drawn drawn)
    {
        var paint = drawn.Device.Fills.Single().Paint;
        return new[] { paint.Red, paint.Green, paint.Blue }.Select(channel => (int)Math.Round(channel * 255)).ToArray();
    }

    private static FakeColorManagement NamesAnOutput(bool isSrgb) => new()
    {
        Output = FakeProfile.Of(FakeProfile.Rgb),
        IsIdentity = _ => isSrgb
    };

    // What was drawn before these colours were converted for a wider output, inside sRGB and out.
    public static IEnumerable<(string Space, string Colour, int[] Levels)> DrawnInSrgb() =>
    [
        (Lab, "50 0 0", [119, 119, 119]),
        (Lab, "60 40 30", [217, 114, 94]),
        (Lab, "50 60 -30", [194, 66, 172]),
        (Lab, "75 -40 70", [135, 203, 23]),
        (Lab, "25 20 20", [92, 46, 30]),
        (Lab, "60 80 60", [255, 47, 44]),
        (Lab, "86 -72 70", [58, 247, 59]),
        (Lab, "32 70 -100", [85, 0, 241]),
        (Lab, "100 0 -128", [0, 255, 255]),
        (Lab, "0 -100 0", [0, 43, 0]),
        (Lab, "30 0 127", [92, 69, 0]),
        (CalRgb, "0.2 0.4 0.6", [48, 102, 154]),
        (CalRgb, "1 0 0", [255, 0, 0]),
        (CalRgb, "0.9 0.6 0.1", [230, 154, 18]),
        (CalGray, "0.5", [128, 128, 128]),
        (CalGray, "0.25", [61, 61, 61])
    ];

    [Test]
    [MethodDataSource(nameof(DrawnInSrgb))]
    public void DrawnToSrgbTheColourIsWhatItWasWhetherAnOutputIsNamedOrNot(string space, string colour, int[] levels)
    {
        var namesSrgb = NamesAnOutput(isSrgb: true);

        LevelsOf(Page(space, colour)).Should().Equal(levels);
        LevelsOf(Page(space, colour, new FakeColorManagement())).Should().Equal(levels);
        LevelsOf(Page(space, colour, namesSrgb)).Should().Equal(levels);
        namesSrgb.Created.Should().ContainSingle("sRGB is asked whether it is the output, and nothing else is converted");
    }

    [Test]
    public void ALabColourIsConvertedFromAProfileThatIsNotSrgbs()
    {
        var management = NamesAnOutput(isSrgb: false);

        var drawn = Page(Lab, "60 80 60", management);

        management.Created.Should().HaveCount(2);
        management.Created[1].Profile.ComponentCount.Should().Be(3);
        management.Created[1].Intent.Should().Be(PageRenderingIntent.RelativeColorimetric);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    // The colour management converts sRGB and nothing else, as one written before this may.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void WhereTheColourManagementHasNoConversionTheColourGoesByWayOfSrgbAndIsNotReported(bool throws)
    {
        var asked = 0;
        var management = new FakeColorManagement
        {
            Output = FakeProfile.Of(FakeProfile.Rgb),
            Create = _ => asked++ == 0 ? new Turned() : throws ? throw new NotSupportedException() : null
        };
        var srgb = LevelsOf(Page(Lab, "60 20 30"));

        var drawn = Page(Lab, "60 20 30", management);

        LevelsOf(drawn).Should().Equal(srgb[2], srgb[1], srgb[0]);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AConverterThatThrowsForTheColourLeavesItToGoByWayOfSrgb()
    {
        var asked = 0;
        var management = new FakeColorManagement
        {
            Output = FakeProfile.Of(FakeProfile.Rgb),
            Create = _ => asked++ == 0 ? new Turned() : new Throws()
        };
        var srgb = LevelsOf(Page(CalRgb, "0.2 0.4 0.6"));

        var drawn = Page(CalRgb, "0.2 0.4 0.6", management);

        LevelsOf(drawn).Should().Equal(srgb[2], srgb[1], srgb[0]);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    private sealed class Turned : PageColorConverter
    {
        public override void Convert(ReadOnlySpan<float> components, Span<float> rgb)
        {
            for (var at = 0; at < components.Length; at += 3)
                (rgb[at], rgb[at + 1], rgb[at + 2]) = (components[at + 2], components[at + 1], components[at]);
        }
    }

    private sealed class Throws : PageColorConverter
    {
        public override void Convert(ReadOnlySpan<float> components, Span<float> rgb) => throw new InvalidOperationException("Not this one.");
    }
}
