using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Lab colour as the sRGB that reaches the device. The expected bytes are what Ghostscript
/// 10.08 draws for each colour with no output intent.
/// </summary>
public class LabColorSpaceTests
{
    private const string Fill = " 0 0 5 5 re f";

    private const string D65 = "[/Lab << /WhitePoint [0.9505 1 1.089] /Range [-100 100 -100 100] >>]";

    private static Drawn Page(string content, string space) =>
        Drawn.Saved(content, (document, resources) => Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", space));

    // Within one step of 255 of each channel: Ghostscript interpolates a table and this computes.
    private static void ShouldBeWithinOne(PagePaint paint, int red, int green, int blue)
    {
        (paint.Red * 255).Should().BeApproximately(red, 1);
        (paint.Green * 255).Should().BeApproximately(green, 1);
        (paint.Blue * 255).Should().BeApproximately(blue, 1);
    }

    [Test]
    [Arguments("50 0 0", 119, 119, 119)]
    [Arguments("50 60 -30", 194, 66, 172)]
    [Arguments("75 -40 70", 135, 203, 23)]
    [Arguments("25 20 20", 92, 46, 30)]
    [Arguments("100 0 0", 255, 255, 255)]
    public void ALabColourIsTheSrgbGhostscriptDraws(string colour, int red, int green, int blue)
    {
        var drawn = Page("/Cs1 cs " + colour + " sc" + Fill, D65);

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, red, green, blue);
        drawn.Result.IsComplete.Should().BeTrue();
    }

    // Blue far past sRGB and red just under it: held to sRGB a channel at a time, as Ghostscript
    // 10.08 draws it. Ghostscript 10.02.1, which CI's Ubuntu installs, draws red 35 instead, so a
    // colour outside sRGB is pinned here rather than against Ghostscript in a fidelity test.
    [Test]
    public void AColourOutsideSrgbIsHeldToItAChannelAtATime()
    {
        var drawn = Page("/Cs1 cs 94.1176 -8 -88 sc" + Fill, D65);

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, 0, 249, 255);
    }

    [Test]
    [Arguments("[0.9642 1 0.8249]")]
    [Arguments("[0.9807 1 1.1822]")]
    public void TheWhitePointDoesNotChangeTheColour(string whitePoint)
    {
        var drawn = Page("/Cs1 cs 50 60 -30 sc" + Fill, "[/Lab << /WhitePoint " + whitePoint + " >>]");

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, 194, 66, 172);
    }

    [Test]
    public void AAndBAreHeldToTheRangeAndLToNoMoreThan100()
    {
        var drawn = Page("/Cs1 cs 50 60 -30 sc" + Fill + " 120 0 0 sc" + Fill,
            "[/Lab << /WhitePoint [0.9505 1 1.089] /Range [-20 20 -20 20] >>]");

        ShouldBeWithinOne(drawn.Device.Fills.First().Paint, 140, 107, 153);
        ShouldBeWithinOne(drawn.Device.Fills.Last().Paint, 255, 255, 255);
    }

    [Test]
    public void SelectingALabSpaceSetsZeroHeldToTheRange()
    {
        var drawn = Page("/Cs1 cs" + Fill, "[/Lab << /WhitePoint [0.9505 1 1.089] /Range [10 20 10 20] >>]");

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, 26, 0, 0);
    }

    [Test]
    public void ARangeThatIsNotTwoIntervalsIsReportedAndTheDefaultIsUsed()
    {
        var drawn = Page("/Cs1 cs 50 60 -30 sc" + Fill, "[/Lab << /WhitePoint [0.9505 1 1.089] /Range [20 -20] >>]");

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, 194, 66, 172);
        drawn.Problems.Should().Equal("InvalidValue /Lab");
    }

    // Ghostscript reads the bytes of an Indexed table over Lab as ICC's 8-bit Lab, a* and b* from
    // -128 to 127, whatever the /Range says; ISO 32000-1 8.6.6.3 spreads them over the /Range, as
    // pdf.js does. The two agree where the range is -128 to 127, which is what this is.
    [Test]
    public void AnIndexedTableOverLabIsSpreadOverTheRange()
    {
        var drawn = Page("/Cs1 cs 0 sc" + Fill, "[/Indexed [/Lab << /WhitePoint [0.9505 1 1.089] /Range [-128 127 -128 127] >>] 0 <80cc66>]");

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, 218, 25, 166);
    }

    [Test]
    public void AByteAShortTableOverLabLacksIsTheBottomOfTheRangeAndNotZero()
    {
        const string Space = "/Lab << /WhitePoint [0.9505 1 1.089] /Range [-100 100 -100 100] >>";

        var shortTable = Page("/Cs1 cs 0 sc" + Fill, "[/Indexed [" + Space + "] 0 <80>]");
        var zeroBytes = Page("/Cs1 cs 0 sc" + Fill, "[/Indexed [" + Space + "] 0 <800000>]");
        var zeroAB = Page("/Cs1 cs 50.2 0 0 sc" + Fill, "[" + Space + "]");

        shortTable.Device.Fills.Single().Paint.Should().Be(zeroBytes.Device.Fills.Single().Paint)
            .And.NotBe(zeroAB.Device.Fills.Single().Paint);
        shortTable.Problems.Should().Equal("InvalidValue /Indexed");
    }

    [Test]
    public void AnIccBasedSpaceDrawsInItsLabAlternate()
    {
        var drawn = Drawn.Saved("/Cs1 cs 50 60 -30 sc" + Fill, (document, resources) =>
        {
            var profile = Drawn.Stream(document, "abc", ("/N", "3"), ("/Alternate", D65));
            Drawn.Add(document, resources, "/ColorSpace", "/Cs1",
                new PdfPinata.Pdf.PdfArray(document, new PdfPinata.Pdf.PdfName("/ICCBased"), profile.Reference));
        });

        ShouldBeWithinOne(drawn.Device.Fills.Single().Paint, 194, 66, 172);
    }
}
