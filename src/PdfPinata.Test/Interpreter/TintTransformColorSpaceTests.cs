using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Separation and DeviceN colour: tints mapped by the tint transform into the alternate space,
/// as the RGB that reaches the device. Each space is written as PDF text, saved and read back.
/// </summary>
public class TintTransformColorSpaceTests
{
    private const string Fill = " 0 0 5 5 re f";

    /// <summary>The work one render spends on tint transforms, as much as on shadings: <c>ShadingWork.Maximum</c>.</summary>
    internal const long RenderWork = 1L << 27;

    /// <summary>The steps of the costly calculator programs here: a <c>dup pop</c> is two.</summary>
    internal const int StepsPerColour = 16_000;

    /// <summary>
    /// A calculator program charged <see cref="StepsPerColour"/> steps more than <paramref name="body"/>,
    /// which are never run. A render is charged a program's length, not what it executes, and running
    /// a whole render's work took a test 41 seconds under coverage instrumentation.
    /// </summary>
    internal static string CostlyProgram(string body)
    {
        var program = new StringBuilder("{ false {");
        for (var step = 0; step < StepsPerColour / 2; step++)
            program.Append(" dup pop");
        return program.Append(" } if ").Append(body).Append(" }").ToString();
    }

    /// <summary>White to red, squared: a tint t is (1, 1 - t², 1 - t²).</summary>
    private const string WhiteToRedSquared = "<< /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [1 0 0] /N 2 >>";

    private static Drawn Page(string content, string space) =>
        Drawn.Saved(content, (document, resources) => Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", space));

    /// <summary>As <see cref="Page(string, string)"/>, with a calculator function as the space's last entry.</summary>
    private static Drawn WithCalculator(string content, string entries, string program, string domain, string range,
        string attributes = null) =>
        Drawn.Saved(content, (document, resources) =>
        {
            var function = Drawn.Stream(document, program, ("/FunctionType", "4"), ("/Domain", domain), ("/Range", range));
            var space = new PdfArray(document, new PdfLiteral(entries), function.Reference);
            if (attributes != null)
                space.Elements.Add(new PdfLiteral(attributes));
            Drawn.Add(document, resources, "/ColorSpace", "/Cs1", space);
        });

    private static PagePaint Filled(Drawn drawn) => drawn.Device.Fills.Single().Paint;

    [Test]
    public void ATintIsMappedByTheTintTransformIntoTheAlternate()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill + " 0 sc" + Fill, "[/Separation /Spot /DeviceRGB " + WhiteToRedSquared + "]");

        drawn.Device.Fills.Select(f => f.Paint).Should().Equal(new PagePaint(1, 0.75, 0.75), new PagePaint(1, 1, 1));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void SelectingASeparationSpaceSetsTheFullTintAndStrokingUsesItToo()
    {
        var drawn = Page("/Cs1 cs /Cs1 CS 0.5 SC" + Fill + " 0 0 m 5 5 l S", "[/Separation /Spot /DeviceRGB " + WhiteToRedSquared + "]");

        Filled(drawn).Should().Be(new PagePaint(1, 0, 0));
        drawn.Device.Strokes.Single().Paint.Should().Be(new PagePaint(1, 0.75, 0.75));
    }

    [Test]
    public void ACmykAlternateIsConvertedAsDeviceCmykIs()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill,
            "[/Separation /Spot /DeviceCMYK << /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [1 0 0 0] /N 1 >>]");

        Filled(drawn).Should().Be(new PagePaint(0.5, 1, 1));
    }

    [Test]
    public void ACalculatorTintTransformIsRun()
    {
        var drawn = WithCalculator("/Cs1 cs 0.25 sc" + Fill, "/Separation /Spot /DeviceRGB",
            "{ dup 1 exch sub 0 }", "[0 1]", "[0 1 0 1 0 1]");

        Filled(drawn).Should().Be(new PagePaint(0.25, 0.75, 0));
    }

    [Test]
    public void TheColorantAllIsDrawnThroughItsTintTransform()
    {
        var drawn = Page("/Cs1 cs 0.25 sc" + Fill,
            "[/Separation /All /DeviceGray << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>]");

        Filled(drawn).Should().Be(new PagePaint(0.75, 0.75, 0.75));
    }

    [Test]
    public void TheColorantNonePaintsNothingAndIsNotReported()
    {
        var drawn = Page("/Cs1 cs /Cs1 CS 1 sc 1 SC" + Fill + " 0 0 m 5 5 l S 1 0 0 rg" + Fill,
            "[/Separation /None /DeviceRGB " + WhiteToRedSquared + "]");

        Filled(drawn).Should().Be(new PagePaint(1, 0, 0));
        drawn.Device.Strokes.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnUncolouredPatternOverTheColorantNonePaintsNothing()
    {
        var drawn = Drawn.Saved("/Tinted cs 1 /T0 scn" + Fill, (document, resources) =>
        {
            Drawn.Add(document, resources, "/Pattern", "/T0",
                TilingPatternTests.Tiling(document, "0 0 4 4 re f", ("/PaintType", "2")));
            Drawn.AddText(document, resources, "/ColorSpace", "/Tinted",
                "[/Pattern [/Separation /None /DeviceRGB " + WhiteToRedSquared + "]]");
        });

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AnUncolouredPatternIsPaintedInTheTintItIsGiven()
    {
        var drawn = Drawn.Saved("/Tinted cs 0.5 /T0 scn" + Fill, (document, resources) =>
        {
            Drawn.Add(document, resources, "/Pattern", "/T0",
                TilingPatternTests.Tiling(document, "0 0 4 4 re f", ("/PaintType", "2")));
            Drawn.AddText(document, resources, "/ColorSpace", "/Tinted",
                "[/Pattern [/Separation /Spot /DeviceRGB " + WhiteToRedSquared + "]]");
        });

        var cell = new RecordingDevice();
        drawn.Device.Fills.Single().ShaderAs<PageTiling>().Cell.Replay(cell, PdfPinata.Drawing.XMatrix.Identity);
        cell.Fills.Single().Paint.Should().Be(new PagePaint(1, 0.75, 0.75));
    }

    [Test]
    public void AnIndexedSpaceOverASeparationLooksUpTints()
    {
        var drawn = Page("/Cs1 cs 1 sc" + Fill, "[/Indexed [/Separation /Spot /DeviceRGB " + WhiteToRedSquared + "] 1 <00ff>]");

        Filled(drawn).Should().Be(new PagePaint(1, 0, 0));
    }

    [Test]
    public void ATintTransformThatCannotBeReadIsReportedAndPaintsNothing()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill, "[/Separation /Spot /DeviceRGB << /FunctionType 7 >>]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("InvalidValue /Separation");
    }

    [Test]
    public void ATintTransformOfTheWrongShapeIsReportedAndPaintsNothing()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill,
            "[/Separation /Spot /DeviceCMYK " + WhiteToRedSquared + "]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("InvalidValue /Separation");
    }

    [Test]
    public void APatternAlternateIsReportedAndPaintsNothing()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill, "[/Separation /Spot /Pattern " + WhiteToRedSquared + "]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("InvalidValue /Separation");
    }

    [Test]
    [Arguments("[/Separation /Inner /DeviceRGB " + WhiteToRedSquared + "]")]
    [Arguments("[/Separation /None /DeviceRGB " + WhiteToRedSquared + "]")]
    [Arguments("[/DeviceN [/A] /DeviceRGB]")]
    public void ASeparationOrDeviceNAlternateIsReportedAndPaintsNothing(string alternate)
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill,
            "[/Separation /Spot " + alternate + " << /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Contain("InvalidValue /Separation");
    }

    [Test]
    public void ASeparationWithTooFewEntriesIsReportedAndItsColoursAreStillReadAsOneTint()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill + " 1 0 0 rg" + Fill, "[/Separation /Spot /DeviceRGB]");

        Filled(drawn).Should().Be(new PagePaint(1, 0, 0));
        drawn.Problems.Should().Equal("InvalidValue /Separation");
    }

    [Test]
    public void AnUnsupportedAlternateIsReportedOnceAndPaintsNothing()
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill, "[/Separation /Spot [/NotASpace] " + WhiteToRedSquared + "]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedColorSpace /NotASpace");
        drawn.Result.Diagnostics.Single().Message.Should().NotContain("black");
    }

    [Test, Timeout(60_000)]
    public async Task TintsPastWhatTheRenderSpendsAreReportedAndDrawnInBlack()
    {
        var content = new StringBuilder("/Cs1 cs");
        for (var colour = 0; colour < RenderWork / StepsPerColour + 600; colour++)
            content.Append(" 0.5 sc");

        var drawn = await Interruptibly.Run(() => WithCalculator(content + Fill, "/Separation /Spot /DeviceRGB",
            CostlyProgram("dup dup"), "[0 1]", "[0 1 0 1 0 1]"));

        Filled(drawn).Should().Be(new PagePaint(0, 0, 0));
        drawn.Problems.Should().Equal("LimitReached /Separation");
    }

    [Test, Timeout(60_000)]
    public async Task TintsPastWhatTheRenderSpendsLeaveTheShadingsAfterThemDrawn()
    {
        // The program is some 11,000 steps, every one charged though all but a few are skipped.
        var content = new StringBuilder("/Cs1 cs");
        for (var colour = 0; colour < RenderWork / 10_000 + 600; colour++)
            content.Append(" 0.5 sc");

        var drawn = await Interruptibly.Run(() => Drawn.Saved(content + Fill + " /Sh0 sh", (document, resources) =>
        {
            var function = Drawn.Stream(document, ShadingLimitTests.LongProgram(1 << 16, inputs: 1), ("/FunctionType", "4"),
                ("/Domain", "[0 1]"), ("/Range", "[0 1 0 1 0 1]"));
            Drawn.Add(document, resources, "/ColorSpace", "/Cs1",
                new PdfArray(document, new PdfLiteral("/Separation /Spot /DeviceRGB"), function.Reference));
            Drawn.Add(document, resources, "/Shading", "/Sh0", Drawn.Object(document, ("/ShadingType", "2"),
                ("/ColorSpace", "/DeviceRGB"), ("/Coords", "[0 0 100 0]"), ("/Function", ShadingTests.RedToBlue)));
        }));

        drawn.Problems.Should().Equal("LimitReached /Separation");
        drawn.Device.Fills.Should().HaveCount(2);
        drawn.Device.Fills.First().Paint.Should().Be(new PagePaint(0, 0, 0));
        drawn.Device.Fills.Last().Stops.Should().Equal("0 rgb(1,0,0)", "1 rgb(0,0,1)");
    }

    [Test, Timeout(60_000)]
    public async Task ShadingsPastWhatTheRenderSpendsLeaveTheTintsAfterThemMapped()
    {
        var drawn = await Interruptibly.Run(() => Drawn.Saved("/S0 sh /S1 sh /S2 sh /Cs1 cs 0.5 sc" + Fill, (document, resources) =>
        {
            var function = Drawn.Stream(document, ShadingLimitTests.LongProgram(1 << 16), ("/FunctionType", "4"),
                ("/Domain", "[0 1 0 1]"), ("/Range", "[0 1 0 1 0 1]"));
            for (var index = 0; index < 3; index++)
                Drawn.Add(document, resources, "/Shading", $"/S{index}", ShadingLimitTests.FunctionGrid(document, function, 100 + index));
            Drawn.AddText(document, resources, "/ColorSpace", "/Cs1", "[/Separation /Spot /DeviceRGB " + WhiteToRedSquared + "]");
        }));

        drawn.Problems.Should().Contain(problem => problem.StartsWith("LimitReached /S"));
        drawn.Device.Fills.Last().Paint.Should().Be(new PagePaint(1, 0.75, 0.75));
    }

    private const string OneMinusBThenA = "{ 1 exch sub exch 0 }";

    [Test]
    public void DeviceNTintsAreMappedTogetherByTheTintTransform()
    {
        var drawn = WithCalculator("/Cs1 cs 0.5 0.25 sc" + Fill, "/DeviceN [/A /B] /DeviceRGB", OneMinusBThenA,
            "[0 1 0 1]", "[0 1 0 1 0 1]");

        Filled(drawn).Should().Be(new PagePaint(0.75, 0.5, 0));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void SelectingADeviceNSpaceSetsEveryColorantToItsFullTint()
    {
        var drawn = WithCalculator("/Cs1 cs" + Fill, "/DeviceN [/A /B] /DeviceRGB", OneMinusBThenA, "[0 1 0 1]", "[0 1 0 1 0 1]");

        Filled(drawn).Should().Be(new PagePaint(0, 1, 0));
    }

    [Test]
    public void ADeviceNOfOnlyTheColorantNoneIsStillDrawnThroughItsTintTransformAsGhostscriptDrawsIt()
    {
        var drawn = WithCalculator("/Cs1 cs 0.5 0.25 sc" + Fill, "/DeviceN [/None /None] /DeviceRGB", OneMinusBThenA,
            "[0 1 0 1]", "[0 1 0 1 0 1]");

        Filled(drawn).Should().Be(new PagePaint(0.75, 0.5, 0));
    }

    [Test]
    public void AnNChannelSpaceIsDrawnThroughItsTintTransformAndNotItsAttributes()
    {
        var drawn = WithCalculator("/Cs1 cs 0.5 0.25 sc" + Fill,
            "/DeviceN [/Cyan /Spot] /DeviceRGB", OneMinusBThenA, "[0 1 0 1]", "[0 1 0 1 0 1]",
            "<< /Subtype /NChannel /Process << /ColorSpace /DeviceCMYK /Components [/Cyan /Magenta /Yellow /Black] >> " +
            "/Colorants << /Spot [/Separation /Spot /DeviceRGB " + WhiteToRedSquared + "] >> >>");

        Filled(drawn).Should().Be(new PagePaint(0.75, 0.5, 0));
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void ADeviceNColourIsReadAsOneTintForEachName()
    {
        var drawn = WithCalculator("/Cs1 cs 0.5 sc" + Fill + " 0.5 0.25 sc" + Fill, "/DeviceN [/A /B] /DeviceRGB",
            OneMinusBThenA, "[0 1 0 1]", "[0 1 0 1 0 1]");

        drawn.Device.Fills.Select(f => f.Paint).Should().Equal(new PagePaint(0, 1, 0), new PagePaint(0.75, 0.5, 0));
        drawn.Problems.Should().Equal("WrongOperands sc");
    }

    [Test]
    [Arguments("[/DeviceN /A /DeviceRGB " + WhiteToRedSquared + "]")]
    [Arguments("[/DeviceN [] /DeviceRGB " + WhiteToRedSquared + "]")]
    [Arguments("[/DeviceN [/A /B] /DeviceRGB]")]
    public void ADeviceNThatIsNotNamesAnAlternateAndATintTransformIsReportedAndPaintsNothing(string space)
    {
        var drawn = Page("/Cs1 cs 0.5 sc" + Fill, space);

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Contain("InvalidValue /DeviceN");
    }

    [Test]
    public void ATintTransformOfFewerInputsThanTheNamesIsReportedAndPaintsNothing()
    {
        var drawn = Page("/Cs1 cs 0.5 0.5 sc" + Fill, "[/DeviceN [/A /B] /DeviceRGB " + WhiteToRedSquared + "]");

        drawn.Device.Fills.Should().BeEmpty();
        drawn.Problems.Should().Equal("InvalidValue /DeviceN");
    }
}
