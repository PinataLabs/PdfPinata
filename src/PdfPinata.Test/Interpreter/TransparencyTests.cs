using System;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Blend modes, transparency groups and soft masks: what the interpreter asks a device to
/// compose, and what it does and says where the device will not.
/// </summary>
public class TransparencyTests
{
    private const string Square = "0 0 5 5 re f";
    private const string Filled = "fill nonzero M0,100 L5,100 L5,95 L0,95 Z rgb(0,0,0)";

    private const int MaximumGroupDepth = 8;
    private const long MaximumSoftMaskWork = 1L << 24;

    private static readonly Func<PageGroup, bool> Everything = _ => true;

    private static Drawn Page(string content, Func<PageGroup, bool> composes, params (string Name, (string Key, object Value)[] State)[] states) =>
        Page(content, composes, null, states);

    private static Drawn Page(string content, Func<PageGroup, bool> composes, Action<PdfDocument, PdfDictionary> more,
        params (string Name, (string Key, object Value)[] State)[] states) =>
        Drawn.Saved(content, (document, resources) =>
        {
            foreach (var (name, state) in states)
                Drawn.Add(document, resources, "/ExtGState", name, Drawn.Object(document, state));
            more?.Invoke(document, resources);
        }, composes: composes);

    private static (string Name, (string Key, object Value)[] State) State(string name, params (string Key, object Value)[] entries) =>
        (name, entries);

    private static PdfDictionary Form(PdfDocument document, string content, params (string Key, object Value)[] entries) =>
        Drawn.Stream(document, content,
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", (object)"[0 0 100 100]")]).ToArray());

    private static Action<PdfDocument, PdfDictionary> FormNamed(string name, string content, params (string Key, object Value)[] entries) =>
        (document, resources) => Drawn.Add(document, resources, "/XObject", name, Form(document, content, entries));

    [Test]
    public void AnObjectPaintedInABlendModeIsAGroupOfItsOwnBoundedByWhatItDraws()
    {
        var drawn = Page("/GS1 gs " + Square + " 2 w 10 10 m 20 10 l S", Everything, State("/GS1", ("/BM", "/Multiply")));

        drawn.Device.Body.Should().Equal(
            "group Multiply isolated", Filled, "end",
            "group Multiply isolated", "stroke M10,90 L20,90 rgb(0,0,0)", "end");
        var bounds = drawn.Device.Groups.Select(group => group.Bounds!.Value).ToArray();
        bounds[0].Should().Be(new XRect(0, 95, 5, 5));
        bounds[1].Should().Be(new XRect(0, 80, 30, 20), "a stroke reaches its miter limit past the path");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    [Arguments("/Normal")]
    [Arguments("/Compatible")]
    [Arguments("[/Normal /Multiply]")]
    public void WhatIsPaintedAsNormalIsNoGroup(string mode)
    {
        var drawn = Page("/GS1 gs " + Square, Everything, State("/GS1", ("/BM", mode)));

        drawn.Device.Body.Should().Equal(Filled);
    }

    [Test]
    public void TheFirstModeOfAnArrayThatIsKnownIsTheMode()
    {
        var drawn = Page("/GS1 gs " + Square, Everything, State("/GS1", ("/BM", "[/Glow /Screen /Multiply]")));

        drawn.Device.Groups.Single().BlendMode.Should().Be(PageBlendMode.Screen);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    [Arguments("/Glow")]
    [Arguments("[/Glow]")]
    [Arguments("7")]
    public void AModeThatIsNotKnownIsNormalAndIsReported(string mode)
    {
        var drawn = Page("/GS0 gs /GS1 gs " + Square, Everything, State("/GS0", ("/BM", "/Multiply")), State("/GS1", ("/BM", mode)));

        drawn.Device.Body.Should().Equal(Filled);
        drawn.Problems.Should().Equal("UnsupportedFeature /BM");
    }

    [Test]
    public void EachOfTheSixteenModesIsHandedOver()
    {
        var modes = Enum.GetNames<PageBlendMode>().Skip(1).ToArray();
        var drawn = Page(string.Concat(modes.Select(mode => $"/{mode} gs {Square} ")), Everything,
            modes.Select(mode => State("/" + mode, ("/BM", "/" + mode))).ToArray());

        drawn.Device.Groups.Select(group => group.BlendMode.ToString()).Should().Equal(modes);
    }

    [Test]
    public void TheModeIsSavedAndRestoredWithTheGraphicsState()
    {
        var drawn = Page("q /GS1 gs Q " + Square, Everything, State("/GS1", ("/BM", "/Multiply")));

        drawn.Device.Groups.Should().BeEmpty();
    }

    [Test]
    public void AnImageInABlendModeIsAGroupBoundedByTheSquareItIsDrawnIn()
    {
        var drawn = Page("/GS1 gs q 20 0 0 10 30 40 cm BI /W 1 /H 1 /CS /G /BPC 8 ID \u0080 EI Q", Everything,
            State("/GS1", ("/BM", "/Darken")));

        drawn.Device.Groups.Single().Bounds.Should().Be(new XRect(30, 50, 20, 10));
        drawn.Device.Images.Should().ContainSingle();
    }

    [Test]
    public void ADeviceThatComposesNothingDrawsAsNormalAndUnmaskedAndTheRenderSaysSo()
    {
        var drawn = Page("/GS1 gs " + Square, null, (document, resources) => { },
            State("/GS1", ("/BM", "/Multiply"), ("/SMask", "<< /S /Alpha /G 99 0 R >>")));

        drawn.Device.Body.Should().Equal(Filled);
        drawn.Problems.Should().Equal("InvalidValue /SMask", "UnsupportedFeature /BM");
        drawn.Result.IsComplete.Should().BeFalse();
    }

    [Test]
    public void NothingIsComposedForContentThatIsSwitchedOff()
    {
        var drawn = FormXObjectTests.Layered("/OC /L1 BDC /GS1 gs " + Square + " EMC",
            (document, configuration, first, _) => configuration.Elements["/OFF"] = new PdfArray(document, first.Reference),
            (document, resources, _, _) =>
            {
                var state = new PdfDictionary(document);
                state.Elements.SetName("/BM", "/Multiply");
                Drawn.Add(document, resources, "/ExtGState", "/GS1", state);
            });

        drawn.Device.Body.Should().BeEmpty();
        drawn.Problems.Should().BeEmpty();
    }

    private const string TwoSquares = "0 0 50 50 re f 25 25 50 50 re f 0 0 m 9 9 l S";
    private const string Group = "<< /S /Transparency >>";

    [Test]
    public void AGroupAtAnAlphaIsComposedOnceAndItsContentIsDrawnOpaque()
    {
        var drawn = Page("/GS1 gs /Fm1 Do " + Square, Everything,
            FormNamed("/Fm1", TwoSquares, ("/Group", Group), ("/Resources", "<< >>")),
            State("/GS1", ("/ca", "0.5"), ("/CA", "0.25")));

        drawn.Device.Lines.Skip(4).Take(5).Should().Equal(
            "group Normal a0.5 isolated",
            "fill nonzero M0,100 L50,100 L50,50 L0,50 Z rgb(0,0,0)",
            "fill nonzero M25,75 L75,75 L75,25 L25,25 Z rgb(0,0,0)",
            "stroke M0,100 L9,91 rgb(0,0,0)",
            "end");
        drawn.Device.Fills.Last().Paint.Alpha.Should().Be(0.5, "the alpha is back in force after the group");
        drawn.Device.Groups.Single().Bounds.Should().Be(new XRect(0, 0, 100, 100), "the form's box bounds it");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AGroupLaidDownOpaqueAsNormalIsDrawnStraightAndItsStrokesAreOpaqueToo()
    {
        var drawn = Page("/GS1 gs /Fm1 Do", Everything, FormNamed("/Fm1", TwoSquares, ("/Group", Group)),
            State("/GS1", ("/CA", "0.25")));

        drawn.Device.Groups.Should().BeEmpty();
        drawn.Device.Strokes.Single().Paint.Alpha.Should().Be(1, "the stroking alpha is the page's and a group begins at 1");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void AFormThatIsNoGroupIsDrawnPieceByPieceInTheModeAndAtTheAlpha()
    {
        var drawn = Page("/GS1 gs /Fm1 Do", Everything, FormNamed("/Fm1", "0 0 50 50 re f 25 25 50 50 re f"),
            State("/GS1", ("/BM", "/Multiply"), ("/ca", "0.5")));

        drawn.Device.Groups.Should().HaveCount(2);
        drawn.Device.Fills.Should().AllSatisfy(fill => fill.Paint.Alpha.Should().Be(0.5));
    }

    [Test]
    public void AGroupInABlendModeIsLaidDownInItAndItsContentIsNormal()
    {
        var drawn = Page("/GS1 gs /Fm1 Do", Everything, FormNamed("/Fm1", TwoSquares, ("/Group", Group)),
            State("/GS1", ("/BM", "/Screen")));

        drawn.Device.Lines.Count(line => line.StartsWith("group")).Should().Be(1);
        drawn.Device.Groups.Single().BlendMode.Should().Be(PageBlendMode.Screen);
    }

    private const string Multiplies = "<< /ExtGState << /M << /BM /Multiply >> >> >>";

    [Test]
    public void AGroupIsHandedOverAsNotIsolatedOnlyWhereItsContentMayBlend()
    {
        static PageGroup Composed(params (string Key, object Value)[] form) =>
            Page("/GS1 gs /Fm1 Do", Everything, FormNamed("/Fm1", Square, form), State("/GS1", ("/ca", "0.5")))
                .Device.Groups.First();

        Composed(("/Group", Group), ("/Resources", "<< >>")).IsIsolated.Should().BeTrue("nothing in it blends");
        Composed(("/Group", Group), ("/Resources", Multiplies)).IsIsolated.Should().BeFalse();
        Composed(("/Group", Group), ("/Resources", "<< /ExtGState << /M << /BM [/Multiply] >> >> >>")).IsIsolated.Should().BeFalse();
        Composed(("/Group", Group)).IsIsolated.Should().BeFalse("it draws with resources that are not its own");
        Composed(("/Group", "<< /S /Transparency /I true >>"), ("/Resources", Multiplies)).IsIsolated.Should().BeTrue();
    }

    [Test]
    public void AFormInsideAGroupIsLookedIntoForBlendModes()
    {
        var drawn = Page("/GS1 gs /Outer Do", Everything, (document, resources) =>
        {
            var inner = Form(document, Square, ("/Resources", Multiplies));
            var middle = Form(document, "/Inner Do", ("/Resources", Drawn.Object(document,
                ("/XObject", Drawn.Object(document, ("/Inner", inner))))));
            Drawn.Add(document, resources, "/XObject", "/Outer", Form(document, "/Middle Do", ("/Group", Group),
                ("/Resources", Drawn.Object(document, ("/XObject", Drawn.Object(document, ("/Middle", middle)))))));
        }, State("/GS1", ("/ca", "0.5")));

        drawn.Device.Groups.Single().IsIsolated.Should().BeFalse();
    }

    [Test]
    public void AnIsolatedGroupThatBlendsIsComposedEvenWhereItIsLaidDownOpaque()
    {
        var drawn = Page("/Fm1 Do", Everything,
            FormNamed("/Fm1", "/M gs " + Square, ("/Group", "<< /S /Transparency /I true >>"), ("/Resources", Multiplies)));

        drawn.Device.Lines.Where(line => line.StartsWith("group")).Should().Equal("group Normal isolated", "group Multiply isolated");
    }

    [Test]
    public void AKnockoutGroupIsAskedForAndWhereDeclinedIsComposedWithoutAndReported()
    {
        var knockout = ("/Group", (object)"<< /S /Transparency /K true >>");

        var taken = Page("/Fm1 Do", Everything, FormNamed("/Fm1", TwoSquares, knockout, ("/Resources", "<< >>")));
        taken.Device.Groups.Single().IsKnockout.Should().BeTrue();
        taken.Result.IsComplete.Should().BeTrue();

        var declined = Page("/Fm1 Do", group => !group.IsKnockout, FormNamed("/Fm1", TwoSquares, knockout, ("/Resources", "<< >>")));
        declined.Device.Lines.Should().Contain("group Normal isolated");
        declined.Problems.Should().Equal("UnsupportedFeature /K");
    }

    [Test]
    public void AGroupADeviceWillOnlyComposeIsolatedIsComposedSoAndReported()
    {
        var drawn = Page("/GS1 gs /Fm1 Do", group => group.IsIsolated && !group.IsKnockout,
            FormNamed("/Fm1", "/M gs " + Square, ("/Group", "<< /S /Transparency /K true >>"), ("/Resources", Multiplies)),
            State("/GS1", ("/ca", "0.5")));

        drawn.Device.Lines.Should().Contain("group Normal a0.5 isolated");
        drawn.Problems.Should().Equal("UnsupportedFeature /K", "UnsupportedFeature /Group");
    }

    [Test]
    public void GroupsNestedPastTheLimitAreDrawnPieceByPieceAndReported()
    {
        var drawn = Page("/GS1 gs /Fm0 Do", Everything, (document, resources) =>
        {
            PdfDictionary inner = null;
            for (var level = MaximumGroupDepth; level >= 0; level--)
            {
                var content = inner == null ? Square : "/GS1 gs /Fm Do";
                var own = Drawn.Object(document, ("/ExtGState", "<< /GS1 << /ca 0.5 >> >>"));
                if (inner != null)
                    own.Elements["/XObject"] = Drawn.Object(document, ("/Fm", inner)).Reference;
                inner = Form(document, content, ("/Group", Group), ("/Resources", own));
            }

            Drawn.Add(document, resources, "/XObject", "/Fm0", inner);
        }, State("/GS1", ("/ca", "0.5")));

        drawn.Device.Groups.Should().HaveCount(MaximumGroupDepth);
        drawn.Device.Fills.Single().Paint.Alpha.Should().Be(0.5, "the group that was not composed leaves the alpha on its content");
        drawn.Problems.Should().Equal("LimitReached /Group");
    }

    [Test]
    public void AGroupADeviceThrowsAtIsDeclinedAndNotEnded()
    {
        var page = Drawn.PageOf("/GS1 gs /Fm1 Do", (document, resources) =>
        {
            var state = new PdfDictionary(document);
            state.Elements.SetReal("/ca", 0.5);
            Drawn.Add(document, resources, "/ExtGState", "/GS1", state);
            var form = Drawn.Form(document, Square);
            var group = new PdfDictionary(document);
            group.Elements.SetName("/S", "/Transparency");
            form.Elements["/Group"] = group;
            form.Elements["/Resources"] = new PdfDictionary(document);
            Drawn.Add(document, resources, "/XObject", "/Fm1", form);
        });
        var device = new Throwing();

        var result = PageRendering.Render(page, device);

        device.Fills.Should().Be(1);
        device.Ended.Should().Be(0);
        device.FillAlpha.Should().Be(0.5);
        result.Diagnostics.Select(d => d.Problem).Should().Equal(PageRenderProblem.OperatorFailed, PageRenderProblem.UnsupportedFeature);
    }

    [Test]
    public void AGroupADeviceThrowsAtTheEndOfIsReported()
    {
        var page = Drawn.PageOf("/GS1 gs " + Square, (document, resources) =>
        {
            var state = new PdfDictionary(document);
            state.Elements.SetName("/BM", "/Multiply");
            Drawn.Add(document, resources, "/ExtGState", "/GS1", state);
        });
        var device = new Throwing { ThrowsAtBegin = false };

        var result = PageRendering.Render(page, device);

        device.Ended.Should().Be(1);
        result.Diagnostics.Select(d => d.Problem).Should().Equal(PageRenderProblem.OperatorFailed);
    }

    private sealed class Throwing : PageDevice
    {
        public bool ThrowsAtBegin { get; init; } = true;
        public int Fills { get; private set; }
        public double FillAlpha { get; private set; }
        public int Ended { get; private set; }

        public override void Save()
        {
        }

        public override void Restore()
        {
        }

        public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
        {
        }

        public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint)
        {
            Fills++;
            FillAlpha = paint.Alpha;
        }

        public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
        {
        }

        public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint)
        {
        }

        public override bool TryBeginGroup(PageGroup group) =>
            ThrowsAtBegin ? throw new InvalidOperationException("No layer.") : true;

        public override void EndGroup()
        {
            Ended++;
            throw new InvalidOperationException("No layer to end.");
        }
    }

    private static Action<PdfDocument, PdfDictionary> Masked(string name, string content, string group, params (string Key, object Value)[] mask) =>
        (document, resources) =>
        {
            var form = Form(document, content, ("/Group", group));
            Drawn.Add(document, resources, "/ExtGState", name, Drawn.Object(document,
                ("/SMask", Drawn.Object(document, mask.Concat([("/G", (object)form)]).ToArray()))));
        };

    [Test]
    public void AnObjectUnderASoftMaskIsAGroupLaidDownThroughIt()
    {
        var drawn = Page("2 0 0 2 10 10 cm /GS1 gs 1 0 0 1 50 0 cm " + Square, Everything,
            Masked("/GS1", "0.5 g 0 0 30 30 re f", Group, ("/S", "/Alpha")));

        drawn.Device.Body.Should().Equal("group Normal isolated under Alpha", "fill nonzero M110,90 L120,90 L120,80 L110,80 Z rgb(0,0,0)", "end");
        var mask = drawn.Device.Groups.Single().SoftMask;
        mask.Transform.Should().Be(new XMatrix(2, 0, 0, -2, 10, 90), "the mask stays where the content stood when it set it");
        mask.Transfer.IsEmpty.Should().BeTrue();

        var replayed = new RecordingDevice();
        mask.Group.Replay(replayed, mask.Transform).Should().BeTrue();
        replayed.Lines.Should().Equal(
            "save", "clip nonzero M10,90 L210,90 L210,-110 L10,-110 Z",
            "fill nonzero M10,90 L70,90 L70,30 L10,30 Z rgb(0.5,0.5,0.5)", "restore");
        drawn.Result.IsComplete.Should().BeTrue();
    }

    [Test]
    public void NoneTakesTheMaskOffAndSoDoesRestoringTheState()
    {
        var drawn = Page("q /GS1 gs /Off gs " + Square + " /GS1 gs Q " + Square, Everything,
            Masked("/GS1", Square, Group, ("/S", "/Alpha")), State("/Off", ("/SMask", "/None")));

        drawn.Device.Groups.Should().BeEmpty();
        drawn.Device.Fills.Should().HaveCount(2);
    }

    [Test]
    [Arguments("[0.2 0.4 0.6]", "<< /S /Transparency /CS /DeviceRGB >>", 0.2, 0.4, 0.6)]
    [Arguments("[0.25]", "<< /S /Transparency >>", 0.25, 0.25, 0.25)]
    [Arguments("[0 0 0 1]", "<< /S /Transparency >>", 0, 0, 0)]
    [Arguments(null, "<< /S /Transparency /CS /DeviceCMYK >>", 0, 0, 0)]
    [Arguments(null, "<< /S /Transparency >>", 0, 0, 0)]
    public void ALuminosityMaskIsDrawnOverItsBackdropColour(string backdrop, string group, double red, double green, double blue)
    {
        var entries = backdrop == null
            ? new (string, object)[] { ("/S", "/Luminosity") }
            : [("/S", "/Luminosity"), ("/BC", backdrop)];
        var drawn = Page("/GS1 gs " + Square, Everything, Masked("/GS1", Square, group, entries));

        var mask = drawn.Device.Groups.Single().SoftMask;
        mask.Kind.Should().Be(PageSoftMaskKind.Luminosity);
        mask.Backdrop.Should().Be(new PagePaint(red, green, blue));
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    [Arguments("[0.2 0.4]", "<< /S /Transparency /CS /DeviceRGB >>")]
    [Arguments("[0.2 0.4]", "<< /S /Transparency >>")]
    [Arguments("/Black", "<< /S /Transparency >>")]
    public void ABackdropThatIsNoColourOfTheGroupsSpaceIsBlackAndReported(string backdrop, string group)
    {
        var drawn = Page("/GS1 gs " + Square, Everything, Masked("/GS1", Square, group, ("/S", "/Luminosity"), ("/BC", backdrop)));

        drawn.Device.Groups.Single().SoftMask.Backdrop.Should().Be(new PagePaint(0, 0, 0));
        drawn.Problems.Should().Equal("InvalidValue /BC");
    }

    [Test]
    public void ATransferFunctionIsHandedOverAsATable()
    {
        var drawn = Page("/GS1 gs " + Square, Everything, (document, resources) => Masked("/GS1", Square, Group, ("/S", "/Luminosity"),
            ("/TR", Drawn.Stream(document, "{ 1 exch sub }", ("/FunctionType", "4"), ("/Domain", "[0 1]"), ("/Range", "[0 1]"))))(document, resources));

        var transfer = drawn.Device.Groups.Single().SoftMask.Transfer;
        drawn.Problems.Should().BeEmpty();
        transfer.Length.Should().Be(256);
        transfer[0].Should().Be(255);
        transfer[64].Should().Be(191);
        transfer[255].Should().Be(0);
    }

    [Test]
    [Arguments("/Identity", null)]
    [Arguments("<< /FunctionType 2 /Domain [0 1 0 1] /C0 [0] /C1 [1] /N 1 >>", "InvalidValue /TR")]
    [Arguments("<< /FunctionType 2 /Domain [0 1] /C0 [0 0] /C1 [1 1] /N 1 >>", "InvalidValue /TR")]
    [Arguments("<< /FunctionType 9 >>", "InvalidValue /TR")]
    public void ATransferFunctionThatIsNoneOrCannotBeUsedLeavesTheMaskAsItIs(string transfer, string problem)
    {
        var drawn = Page("/GS1 gs " + Square, Everything, Masked("/GS1", Square, Group, ("/S", "/Alpha"), ("/TR", transfer)));

        drawn.Device.Groups.Single().SoftMask.Transfer.IsEmpty.Should().BeTrue();
        drawn.Problems.Should().Equal(problem == null ? [] : [problem]);
    }

    [Test]
    [Arguments("<< /S /Alpha >>")]
    [Arguments("<< /S /Shape /G {0} 0 R >>")]
    [Arguments("<< /G {0} 0 R >>")]
    public void AMaskThatCannotBeReadIsReportedAndNothingIsMasked(string mask)
    {
        var drawn = Page("/GS1 gs " + Square + " /GS1 gs " + Square, Everything, (document, resources) =>
        {
            var form = Form(document, Square, ("/Group", Group));
            Drawn.Add(document, resources, "/ExtGState", "/GS1", Drawn.Object(document,
                ("/SMask", string.Format(mask, form.Reference.ObjectNumber))));
        });

        drawn.Device.Body.Should().Equal(Filled, Filled);
        drawn.Problems.Should().Equal("InvalidValue /SMask");
    }

    [Test]
    public void AMaskThatIsNeitherNoneNorADictionaryLeavesTheMaskInForce()
    {
        var drawn = Page("/GS1 gs /Bad gs " + Square, Everything, Masked("/GS1", Square, Group, ("/S", "/Alpha")),
            State("/Bad", ("/SMask", "/Sometimes")));

        drawn.Device.Groups.Should().ContainSingle();
        drawn.Problems.Should().Equal("InvalidValue /SMask");
    }

    [Test]
    public void AMaskReadOnceServesEveryTimeItIsSet()
    {
        var drawn = Page("/GS1 gs " + Square + " 1 0 0 1 20 0 cm /GS1 gs " + Square, Everything,
            Masked("/GS1", Square, Group, ("/S", "/Alpha")));

        var masks = drawn.Device.Groups.Select(group => group.SoftMask).ToArray();
        masks[1].Group.Should().BeSameAs(masks[0].Group);
        masks[1].Transform.OffsetX.Should().Be(20);
    }

    [Test]
    public void AMaskWhoseGroupSetsTheMaskItselfIsReadOnceAndReported()
    {
        var drawn = Page("/GS1 gs " + Square, Everything, (document, resources) =>
        {
            var own = Drawn.Object(document);
            var form = Form(document, "/GS1 gs " + Square, ("/Group", Group), ("/Resources", own));
            var state = Drawn.Object(document, ("/SMask", Drawn.Object(document, ("/S", "/Alpha"), ("/G", form))));
            own.Elements["/ExtGState"] = Drawn.Object(document, ("/GS1", state)).Reference;
            Drawn.Add(document, resources, "/ExtGState", "/GS1", state);
        });

        drawn.Device.Groups.Single().SoftMask.Should().NotBeNull();
        drawn.Problems.Should().Equal("LimitReached /SMask");
    }

    [Test]
    public void AMaskWhoseContentCannotBeDecodedIsReported()
    {
        var drawn = Page("/GS1 gs " + Square, Everything, (document, resources) =>
        {
            var form = Form(document, Square, ("/Group", Group), ("/Filter", "/FlateDecode"));
            Drawn.Add(document, resources, "/ExtGState", "/GS1", Drawn.Object(document,
                ("/SMask", Drawn.Object(document, ("/S", "/Alpha"), ("/G", form)))));
        });

        drawn.Device.Groups.Should().BeEmpty();
        drawn.Problems.Should().Contain("UnreadableContent /SMask");
    }

    [Test]
    public void AGroupUnderAMaskIsMaskedAsOneThing()
    {
        var drawn = Page("/GS1 gs /Fm1 Do", Everything, (document, resources) =>
        {
            Masked("/GS1", Square, Group, ("/S", "/Alpha"))(document, resources);
            FormNamed("/Fm1", TwoSquares, ("/Group", Group), ("/Resources", "<< >>"))(document, resources);
        });

        drawn.Device.Lines.Where(line => line.StartsWith("group")).Should().Equal("group Normal isolated under Alpha");
    }

    [Test]
    public void TheWorkOfDrawingMasksIsBoundedAndPastItNothingIsMasked()
    {
        var mask = new StringBuilder();
        for (var call = 0; call < 60_000; call++)
            mask.Append("0 0 1 1 re f ");
        var paints = (int)(MaximumSoftMaskWork / 60_000) + 2;
        var content = new StringBuilder("/GS1 gs ");
        for (var paint = 0; paint < paints; paint++)
            content.Append(Square).Append(' ');
        content.Append("/Fm1 Do");

        var drawn = Page(content.ToString(), Everything, (document, resources) =>
        {
            Masked("/GS1", mask.ToString(), Group, ("/S", "/Alpha"))(document, resources);
            FormNamed("/Fm1", TwoSquares, ("/Group", Group), ("/Resources", "<< >>"))(document, resources);
        });

        drawn.Device.Groups.Count().Should().BeLessThan(paints).And.BeGreaterThan(paints - 4);
        drawn.Device.Fills.Should().HaveCount(paints + 2);
        drawn.Problems.Should().Equal("LimitReached /SMask");
    }

    // The mask is drawn for the fill and for the stroke, and not for the group that was declined.
    [Test]
    public void AMaskIsNotChargedForAFillAndStrokeTheDeviceDoesNotTakeWhole()
    {
        var mask = new StringBuilder();
        for (var call = 0; call < 60_000; call++)
            mask.Append("0 0 1 1 re f ");
        var paints = (int)(MaximumSoftMaskWork / 60_001) / 2;
        var content = new StringBuilder("/GS1 gs ");
        for (var paint = 0; paint < paints; paint++)
            content.Append("10 10 20 20 re B ");

        var drawn = Page(content.ToString(), Everything, (document, resources) =>
            Masked("/GS1", mask.ToString(), Group, ("/S", "/Alpha"))(document, resources));

        drawn.Device.Groups.Should().HaveCount(2 * paints);
        drawn.Problems.Should().Equal("UnsupportedFeature /K");
    }

    private static Drawn Tiled(Func<PageGroup, bool> composes) =>
        Page("/Pattern cs /T0 scn 0 0 100 100 re f", composes, (document, resources) =>
        {
            var mask = Drawn.Object(document, ("/S", "/Alpha"), ("/G", Form(document, Square, ("/Group", Group))));
            var own = Drawn.Object(document,
                ("/ExtGState", Drawn.Object(document, ("/GS1", Drawn.Object(document, ("/BM", "/Multiply"), ("/SMask", mask))))));
            Drawn.Add(document, resources, "/Pattern", "/T0", Drawn.Stream(document, "q /GS1 gs " + Square + " Q " + Square,
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"),
                ("/XStep", "10"), ("/YStep", "10"), ("/Resources", own)));
        });

    [Test]
    public void AGroupInAPictureIsReplayedUnderTheTransformThePictureIs()
    {
        var cell = Tiled(Everything).Device.Fills.Single().ShaderAs<PageTiling>().Cell;
        var device = new RecordingDevice { Composes = Everything };

        cell.Replay(device, new XMatrix(2, 0, 0, 2, 10, 20)).Should().BeTrue();

        device.Lines.Skip(2).Should().Equal(
            "save", "group Multiply isolated under Alpha", "fill nonzero M10,20 L20,20 L20,30 L10,30 Z rgb(0,0,0)", "end", "restore",
            "fill nonzero M10,20 L20,20 L20,30 L10,30 Z rgb(0,0,0)", "restore");
        var group = device.Groups.Single();
        group.Bounds.Should().Be(new XRect(10, 20, 10, 10));
        group.SoftMask.Transform.Should().Be(new XMatrix(2, 0, 0, 2, 10, 20));
    }

    [Test]
    public void APictureReplayedOnADeviceThatComposesNothingDrawsItsGroupsStraightAndSaysSo()
    {
        var cell = Tiled(Everything).Device.Fills.Single().ShaderAs<PageTiling>().Cell;
        var device = new RecordingDevice();

        cell.Replay(device, XMatrix.Identity).Should().BeFalse();

        device.Fills.Should().HaveCount(2);
        device.Lines.Count(line => line == "save").Should().Be(device.Lines.Count(line => line == "restore"));
    }

    [Test]
    public void AKnockoutGroupInAPictureIsBegunWithoutKnockoutOnADeviceThatDeclinesIt()
    {
        var cell = Page("/Pattern cs /T0 scn 0 0 100 100 re f", Everything, (document, resources) =>
        {
            var own = Drawn.Object(document,
                ("/ExtGState", Drawn.Object(document, ("/GS1", Drawn.Object(document, ("/ca", "0.5"))))),
                ("/XObject", Drawn.Object(document, ("/Fm1", Form(document, Square,
                    ("/Group", "<< /S /Transparency /K true >>"), ("/Resources", "<< >>"))))));
            Drawn.Add(document, resources, "/Pattern", "/T0", Drawn.Stream(document, "/GS1 gs /Fm1 Do",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"),
                ("/XStep", "10"), ("/YStep", "10"), ("/Resources", own)));
        }).Device.Fills.Single().ShaderAs<PageTiling>().Cell;
        var device = new RecordingDevice { Composes = group => !group.IsKnockout };

        cell.Replay(device, XMatrix.Identity).Should().BeFalse();

        var begun = device.Groups.Single();
        begun.IsKnockout.Should().BeFalse();
        begun.Alpha.Should().Be(0.5);
        device.Lines.Count(line => line == "end").Should().Be(1);
    }

    [Test]
    public void AMaskDrawnThroughAChainOfMasksKeptBeforeItIsRefusedPastTheDepthGroupsCompose()
    {
        const int Masks = 12;
        var content = new StringBuilder();
        for (var index = 0; index < Masks; index++)
            content.Append("/M").Append(index).Append(" gs ");
        content.Append(Square);

        var drawn = Page(content.ToString(), Everything, (document, resources) =>
        {
            PdfDictionary last = null;
            for (var index = 0; index < Masks; index++)
            {
                var own = last == null
                    ? Drawn.Object(document)
                    : Drawn.Object(document, ("/ExtGState", Drawn.Object(document, ("/Under", last))));
                var form = Form(document, (last == null ? "" : "/Under gs ") + Square, ("/Group", Group), ("/Resources", own));
                last = Drawn.Object(document, ("/SMask", Drawn.Object(document, ("/S", "/Alpha"), ("/G", form))));
                Drawn.Add(document, resources, "/ExtGState", "/M" + index, last);
            }
        });

        drawn.Problems.Should().Contain("LimitReached /SMask");
        DepthOf(drawn.Device.Groups.Single().SoftMask).Should().BeLessThanOrEqualTo(MaximumGroupDepth);
    }

    private static int DepthOf(PageSoftMask mask)
    {
        var device = new RecordingDevice { Composes = Everything };
        mask.Group.Replay(device, XMatrix.Identity);
        return 1 + device.Groups.Select(group => group.SoftMask == null ? 1 : 1 + DepthOf(group.SoftMask)).DefaultIfEmpty(0).Max();
    }

    [Test]
    public void APictureEndsTheGroupsItBeganWhenTheDeviceThrows()
    {
        var cell = Tiled(Everything).Device.Fills.Single().ShaderAs<PageTiling>().Cell;
        var device = new FailsToFill();

        var replay = () => cell.Replay(device, XMatrix.Identity);

        replay.Should().Throw<InvalidOperationException>();
        device.Open.Should().Be(0);
    }

    private sealed class FailsToFill : PageDevice
    {
        public int Open { get; private set; }

        public override void Save() => Open++;

        public override void Restore() => Open--;

        public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
        {
        }

        public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint) =>
            throw new InvalidOperationException("No paint.");

        public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
        {
        }

        public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint)
        {
        }

        public override bool TryBeginGroup(PageGroup group)
        {
            Open++;
            return true;
        }

        public override void EndGroup() => Open--;
    }
}
