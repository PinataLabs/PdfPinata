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
/// The groups a device cannot compose as their content is drawn (knockout groups, and groups that
/// are not isolated and are laid down in a blend mode or through a soft mask): what the
/// interpreter keeps of each and offers the device whole, and what it does where the device will
/// not take it.
/// </summary>
public class GroupsTakenWholeTests
{
    private const string Square = "0 0 5 5 re f";
    private const string TwoSquares = "0 0 50 50 re f 25 25 50 50 re f";
    private const string Knockout = "<< /S /Transparency /K true >>";
    private const string Multiplies = "<< /ExtGState << /M << /BM /Multiply >> /Half << /ca 0.5 >> >> >>";

    private static readonly Func<PageGroup, bool> Everything = _ => true;

    private static PdfDictionary Form(PdfDocument document, string content, params (string Key, object Value)[] entries) =>
        Drawn.Stream(document, content,
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", (object)"[0 0 100 100]")]).ToArray());

    private static Drawn Page(string content, RecordingDevice device, Action<PdfDocument, PdfDictionary> resources)
    {
        var page = Drawn.SavedPageOf(content, (document, own) =>
        {
            Drawn.Add(document, own, "/ExtGState", "/Half", Drawn.Object(document, ("/ca", "0.5")));
            Drawn.Add(document, own, "/ExtGState", "/M", Drawn.Object(document, ("/BM", "/Multiply")));
            resources(document, own);
        });
        return new Drawn(PageRendering.Render(page, device), device);
    }

    private static Action<PdfDocument, PdfDictionary> FormNamed(string name, string content, params (string Key, object Value)[] entries) =>
        (document, resources) => Drawn.Add(document, resources, "/XObject", name, Form(document, content, entries));

    private static RecordingDevice Whole() => new() { Composes = Everything, DrawsWhole = Everything };

    private static string[] Replayed(PagePicture content, RecordingDevice device = null)
    {
        device ??= new RecordingDevice { Composes = Everything };
        content.Replay(device, XMatrix.Identity);
        return device.Lines.ToArray();
    }

    [Test]
    public void AKnockoutGroupIsOfferedWholeWithWhatItDrawsAndItsBoxAsTheFirstClip()
    {
        var drawn = Page("/Half gs /Fm1 Do " + Square, Whole(), FormNamed("/Fm1", TwoSquares, ("/Group", Knockout), ("/Resources", "<< >>")));

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Normal a0.5 isolated knockout");
        whole.Group.Bounds.Should().Be(new XRect(0, 0, 100, 100));
        whole.Transform.Should().Be(XMatrix.Identity);
        Replayed(whole.Content).Should().Equal(
            "clip nonzero M0,100 L100,100 L100,0 L0,0 Z",
            "fill nonzero M0,100 L50,100 L50,50 L0,50 Z rgb(0,0,0)",
            "fill nonzero M25,75 L75,75 L75,25 L25,25 Z rgb(0,0,0)");
        drawn.Device.Groups.Should().BeEmpty("the group was taken whole");
        drawn.Device.Fills.Single().Paint.Alpha.Should().Be(0.5, "the alpha is back in force after the group");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AGroupThatIsNotIsolatedIsOfferedWholeWhereItIsLaidDownInABlendMode()
    {
        var blended = Page("/M gs /Fm1 Do", Whole(), FormNamed("/Fm1", "/M gs " + Square, ("/Group", "<< /S /Transparency >>"), ("/Resources", Multiplies)));
        blended.Device.Wholes.Single().ToString().Should().Be("whole Multiply");
        Replayed(blended.Device.Wholes.Single().Content).Should().Contain("group Multiply isolated");

        var plain = Page("/Half gs /Fm1 Do", Whole(), FormNamed("/Fm1", "/M gs " + Square, ("/Group", "<< /S /Transparency >>"), ("/Resources", Multiplies)));
        plain.Device.Wholes.Should().BeEmpty("a device composes it as its content is drawn");
        plain.Device.Lines.Should().Contain("group Normal a0.5");
    }

    [Test]
    public void AGroupThatIsNotIsolatedIsOfferedWholeWhereItIsLaidDownThroughASoftMask()
    {
        var drawn = Page("/Masked gs /Fm1 Do", Whole(), (document, resources) =>
        {
            var mask = Drawn.Object(document, ("/S", "/Alpha"), ("/G", Form(document, Square, ("/Group", "<< /S /Transparency >>"))));
            Drawn.Add(document, resources, "/ExtGState", "/Masked", Drawn.Object(document, ("/SMask", mask)));
            FormNamed("/Fm1", "/M gs " + Square, ("/Group", "<< /S /Transparency >>"), ("/Resources", Multiplies))(document, resources);
        });

        drawn.Device.Wholes.Single().ToString().Should().Be("whole Normal under Alpha");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AGroupInsideOneTakenWholeIsKeptInItsContentAndOfferedWholeInItsTurn()
    {
        var drawn = Page("/Outer Do", Whole(), (document, resources) =>
        {
            var inner = Form(document, TwoSquares, ("/Group", Knockout), ("/Resources", "<< >>"));
            Drawn.Add(document, resources, "/XObject", "/Outer", Form(document, Square + " /Half gs 1 0 0 1 10 0 cm /Inner Do",
                ("/Group", Knockout), ("/Resources", Drawn.Object(document,
                    ("/ExtGState", "<< /Half << /ca 0.5 >> >>"), ("/XObject", Drawn.Object(document, ("/Inner", inner)))))));
        });

        var outer = drawn.Device.Wholes.Single();
        Replayed(outer.Content).Where(line => !line.StartsWith("clip") && line is not ("save" or "restore")).Should().Equal(
            "fill nonzero M0,100 L5,100 L5,95 L0,95 Z rgb(0,0,0)",
            "group Normal a0.5 isolated knockout",
            "fill nonzero M10,100 L60,100 L60,50 L10,50 Z rgb(0,0,0)",
            "fill nonzero M35,75 L85,75 L85,25 L35,25 Z rgb(0,0,0)",
            "end");

        var taking = Whole();
        outer.Content.Replay(taking, new XMatrix(1, 0, 0, 1, 0, 7)).Should().BeTrue();
        var inner = taking.Wholes.Single();
        inner.Group.Bounds.Should().Be(new XRect(10, 7, 100, 100));
        inner.Transform.Should().Be(new XMatrix(1, 0, 0, 1, 0, 7));
        drawn.Problems.Should().BeEmpty();
    }

    // Laid down opaque as Normal a group is drawn straight, which leaves its pieces to knock one
    // another out as objects of the knockout group. It is one object, so it stays a group.
    [Test]
    public void AGroupLaidDownOpaqueInsideAKnockoutGroupIsStillOneObject()
    {
        var drawn = Page("/Outer Do", Whole(), (document, resources) =>
        {
            var inner = Form(document, "/Half gs " + TwoSquares, ("/Group", "<< /S /Transparency >>"),
                ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>"));
            Drawn.Add(document, resources, "/XObject", "/Outer", Form(document, "/Inner Do",
                ("/Group", Knockout), ("/Resources", Drawn.Object(document, ("/XObject", Drawn.Object(document, ("/Inner", inner)))))));
            Drawn.Add(document, resources, "/XObject", "/Inner", inner);
        });

        Replayed(drawn.Device.Wholes.Single().Content).Count(line => line.StartsWith("group Normal")).Should().Be(1);

        var outside = Page("/Inner Do", Whole(), (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Inner", Form(document, "/Half gs " + TwoSquares,
                ("/Group", "<< /S /Transparency >>"), ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>"))));
        outside.Device.Lines.Should().NotContain(line => line.StartsWith("group") || line.StartsWith("whole"));
    }

    [Test]
    public void AGroupThatPaintsNothingIsNotHandedOverAtAll()
    {
        var drawn = Page("/Half gs /Fm1 Do", Whole(), FormNamed("/Fm1", "0 0 5 5 re W n", ("/Group", Knockout), ("/Resources", "<< >>")));

        drawn.Device.Wholes.Should().BeEmpty();
        drawn.Device.Groups.Should().BeEmpty();
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AGroupADeviceWillNotTakeWholeIsBegunAndEndedRoundItsContent()
    {
        var device = new RecordingDevice { Composes = Everything, DrawsWhole = _ => false };

        var drawn = Page("/Fm1 Do", device, FormNamed("/Fm1", TwoSquares, ("/Group", Knockout), ("/Resources", "<< >>")));

        drawn.Device.Lines.Where(line => !line.StartsWith("clip") && line is not ("save" or "restore")).Should().Equal(
            "group Normal isolated knockout",
            "fill nonzero M0,100 L50,100 L50,50 L0,50 Z rgb(0,0,0)",
            "fill nonzero M25,75 L75,75 L75,25 L25,25 Z rgb(0,0,0)",
            "end");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AGroupNoDeviceComposesAtAllIsDrawnPieceByPieceAtItsAlphaAndReported()
    {
        var drawn = Page("/Half gs /Fm1 Do", new RecordingDevice(), FormNamed("/Fm1", TwoSquares, ("/Group", Knockout), ("/Resources", "<< >>")));

        drawn.Device.Fills.Select(fill => fill.Paint.Alpha).Should().Equal(0.5, 0.5);
        drawn.Result.IsComplete.Should().BeFalse();
    }

    // The group draws more than is kept of one, by a form of 100 squares drawn 3,000 times. Run
    // twice, the forms of the run that is thrown away are not counted against the 4,096 a render draws.
    [Test]
    public void AGroupThatDrawsMoreThanIsKeptIsComposedAsItIsDrawnAndReported()
    {
        var device = new CountingDevice();
        var page = Drawn.SavedPageOf("/Fm1 Do", (document, resources) =>
        {
            var squares = Form(document, string.Concat(Enumerable.Repeat(Square + " ", 100)));
            var content = string.Concat(Enumerable.Repeat("/Squares Do ", 3000));
            Drawn.Add(document, resources, "/XObject", "/Fm1", Form(document, content, ("/Group", Knockout),
                ("/Resources", Drawn.Object(document, ("/XObject", Drawn.Object(document, ("/Squares", squares)))))));
        });

        var result = PageRendering.Render(page, device);

        device.Wholes.Should().Be(0);
        device.Begun.Should().Be(1);
        device.Fills.Should().Be(300_000, "what was kept before the limit is not drawn, and the form is run again");
        result.Diagnostics.Select(d => d.Problem + " " + d.Subject).Should().Equal("LimitReached /Group");
    }

    [Test]
    public void AGroupADeviceThrowsAtTakingWholeIsReportedAndNotDrawnAgain()
    {
        var device = new CountingDevice { ThrowsAtWhole = true };
        var page = Drawn.SavedPageOf("/Fm1 Do " + Square, FormNamed("/Fm1", TwoSquares, ("/Group", Knockout), ("/Resources", "<< >>")));

        var result = PageRendering.Render(page, device);

        device.Begun.Should().Be(0);
        device.Fills.Should().Be(1, "the square after the group is still drawn");
        result.Diagnostics.Select(d => d.Problem).Should().Equal(PageRenderProblem.OperatorFailed);
    }

    [Test]
    public void AKnockoutGroupInAPatternsCellIsOfferedWholeUnderTheTransformTheCellIsDrawnBy()
    {
        var cell = Page("/Pattern cs /T0 scn 0 0 100 100 re f", Whole(), (document, resources) =>
        {
            var own = Drawn.Object(document,
                ("/XObject", Drawn.Object(document, ("/Fm1", Form(document, Square, ("/Group", Knockout), ("/Resources", "<< >>"))))));
            Drawn.Add(document, resources, "/Pattern", "/T0", Drawn.Stream(document, "/Fm1 Do",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"),
                ("/XStep", "10"), ("/YStep", "10"), ("/Resources", own)));
        }).Device.Fills.Single().ShaderAs<PageTiling>().Cell;

        var taking = Whole();
        cell.Replay(taking, new XMatrix(2, 0, 0, 2, 10, 20)).Should().BeTrue();
        var whole = taking.Wholes.Single();
        whole.Group.IsKnockout.Should().BeTrue();
        whole.Transform.Should().Be(new XMatrix(2, 0, 0, 2, 10, 20));

        var declining = new RecordingDevice { Composes = group => !group.IsKnockout };
        cell.Replay(declining, XMatrix.Identity).Should().BeFalse("the group is begun without knockout");
        declining.Groups.Single().IsKnockout.Should().BeFalse();
    }

    private sealed class CountingDevice : PageDevice
    {
        public bool ThrowsAtWhole { get; init; }
        public int Fills { get; private set; }
        public int Begun { get; private set; }
        public int Wholes { get; private set; }

        public override void Save()
        {
        }

        public override void Restore()
        {
        }

        public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
        {
        }

        public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint) => Fills++;

        public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
        {
        }

        public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint)
        {
        }

        public override bool TryBeginGroup(PageGroup group)
        {
            Begun++;
            return true;
        }

        public override void EndGroup()
        {
        }

        public override bool TryDrawGroup(PageGroup group, PagePicture content, XMatrix transform)
        {
            if (ThrowsAtWhole)
                throw new InvalidOperationException("No group.");

            Wholes++;
            return false;
        }
    }
}
