using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// What the interpreter hands a device where one operator fills and strokes (ISO 32000-1
/// 11.7.4.4): a knockout group of the two where that shows, and the two calls where it does not.
/// </summary>
public class FillAndStrokeTests
{
    private const string Box = "20 w 20 20 60 40 re B";
    private const string Letter = "BT /F1 40 Tf 2 Tr 10 40 Td (H) Tj ET";
    private const string Group = "<< /S /Transparency >>";
    private const string Knockout = "<< /S /Transparency /K true >>";

    private static readonly Func<PageGroup, bool> Everything = _ => true;

    private static RecordingDevice Whole() => new() { Composes = Everything, DrawsWhole = Everything };

    private static Drawn Page(string content, RecordingDevice device)
    {
        var page = Drawn.SavedPageOf(content, (document, own) =>
        {
            Drawn.Add(document, own, "/Font", "/F1",
                Drawn.Object(document, ("/Type", "/Font"), ("/Subtype", "/Type1"), ("/BaseFont", "/Helvetica")));

            var mask = Drawn.Object(document, ("/S", "/Alpha"), ("/G", Form(document, "0 0 200 100 re f", Group)));
            var states = Drawn.Object(document,
                ("/Opaque", "<< /ca 1 /CA 1 /BM /Normal >>"),
                ("/Half", "<< /ca 0.5 /CA 0.5 >>"),
                ("/FillHalf", "<< /ca 0.5 >>"),
                ("/StrokeHalf", "<< /CA 0.5 >>"),
                ("/Multiply", "<< /BM /Multiply /ca 0.7 /CA 0.3 >>"),
                ("/Masked", Drawn.Object(document, ("/SMask", mask))),
                ("/MaskIsShape", Drawn.Object(document, ("/SMask", mask), ("/AIS", "true"))),
                ("/Apart", "<< /ca 0.5 /CA 0.5 /TK false >>"));
            own.Elements["/ExtGState"] = states.Reference;
            var resources = Drawn.Object(document, ("/ExtGState", states));
            Drawn.Add(document, own, "/XObject", "/Plain", Form(document, "/Half gs " + Box, Group, resources));
            Drawn.Add(document, own, "/XObject", "/Knockout", Form(document, "/Half gs " + Box, Knockout, resources));

            Drawn.Add(document, own, "/Pattern", "/Faint", Drawn.Stream(document, "/Half gs 0 0 5 5 re f",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 5 5]"),
                ("/XStep", "5"), ("/YStep", "5"), ("/Resources", resources)));
            Drawn.Add(document, own, "/Pattern", "/Solid", Drawn.Stream(document, "0 0 5 5 re f",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 5 5]"),
                ("/XStep", "5"), ("/YStep", "5"), ("/Resources", "<< >>")));
        });
        return new Drawn(PageRendering.Render(page, device), device);
    }

    private static PdfDictionary Form(PdfDocument document, string content, string group, object resources = null) =>
        Drawn.Stream(document, content, ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 200 100]"),
            ("/Group", group), ("/Resources", resources ?? "<< >>"));

    private static string[] Replayed(PagePicture content)
    {
        var device = new RecordingDevice { Composes = Everything };
        content.Replay(device, XMatrix.Identity);
        return device.Lines.ToArray();
    }

    private static string[] Kinds(Drawn drawn) => drawn.Device.Body.Select(line => line.Split(' ')[0]).ToArray();

    [Test]
    [Arguments("B")]
    [Arguments("B*")]
    [Arguments("b")]
    [Arguments("b*")]
    public void AFillAndStrokeAtAnAlphaAreOneKnockoutGroup(string paint)
    {
        var drawn = Page("/Half gs 20 20 60 40 re " + paint, Whole());

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Normal isolated knockout");
        Replayed(whole.Content).Select(line => line.Split(' ')[0] + line[line.LastIndexOf(' ')..])
            .Should().Equal("fill a0.5", "stroke a0.5");
        Kinds(drawn).Should().Equal("whole");
        drawn.Problems.Should().BeEmpty();
    }

    // The two are painted plainly at their own alphas and blended once, as one object.
    [Test]
    public void TheBlendModeIsTheGroupsAndTheAlphasAreEachPaints()
    {
        var drawn = Page("/Multiply gs " + Box + " 0 0 5 5 re f", Whole());

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Multiply isolated knockout");
        Replayed(whole.Content).Should().Equal(
            "fill nonzero M20,80 L80,80 L80,40 L20,40 Z rgb(0,0,0) a0.7",
            "stroke M20,80 L80,80 L80,40 L20,40 Z rgb(0,0,0) a0.3");
        drawn.Device.Groups.Single().BlendMode.Should().Be(PageBlendMode.Multiply, "the mode is back in force after the group");
    }

    [Test]
    public void TheSoftMaskIsTheGroups()
    {
        var drawn = Page("/Masked gs " + Box + " 0 0 5 5 re f", Whole());

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Normal isolated knockout under Alpha");
        Replayed(whole.Content).Select(line => line.Split(' ')[0]).Should().Equal("fill", "stroke");
        drawn.Device.Groups.Single().SoftMask.Should().NotBeNull("the mask is back in force after the group");
    }

    // A mask that is shape says how much of the fill the stroke replaces.
    [Test]
    public void ASoftMaskThatIsShapeStaysOnEachPaint()
    {
        var whole = Page("/MaskIsShape gs " + Box, Whole()).Device.Wholes.Single();

        whole.ToString().Should().Be("whole Normal isolated knockout");
        Replayed(whole.Content).Select(line => line.Split(" M")[0]).Should().Equal(
            "group Normal isolated shape under Alpha", "fill nonzero", "end",
            "group Normal isolated shape under Alpha", "stroke", "end");
    }

    // Part of the fill is left under the stroke then, and each is blended with the page by itself.
    [Test]
    public void ABlendModeStaysOnEachPaintWhereAlphaIsShape()
    {
        var whole = Page("/MaskIsShape gs /Multiply gs " + Box, Whole()).Device.Wholes.Single();

        whole.ToString().Should().Be("whole Normal knockout");
        Replayed(whole.Content).Select(line => line.Split(" M2")[0]).Should().Equal(
            "group Multiply a0.7 isolated shape under Alpha", "fill nonzero", "end",
            "group Multiply a0.3 isolated shape under Alpha", "stroke", "end");
    }

    // A miter reaches its limit, 10 unless the content says otherwise, times half the width.
    [Test]
    public void TheGroupReachesAsFarAsAMiterOfTheStrokeMay()
    {
        Page("/Half gs " + Box, Whole()).Device.Wholes.Single().Group.Bounds
            .Should().Be(new XRect(20 - 100, 40 - 100, 60 + 200, 40 + 200));
        Page("/Half gs 1 j 0.1 w 2 M 2 0 0 1 0 0 cm 20 20 60 40 re B", Whole()).Device.Wholes.Single().Group.Bounds!.Value
            .Width.Should().BeApproximately(120 + 0.4, 1e-9);
    }

    // The same calls as a fill and a stroke of two operators: no group is asked for.
    [Test]
    [Arguments(Box, "opaque and Normal")]
    [Arguments("/Opaque gs " + Box, "opaque and Normal, and said so")]
    [Arguments("/FillHalf gs " + Box, "an opaque stroke hides a fill at an alpha as it does any")]
    [Arguments("/Pattern CS /Solid SCN " + Box, "a pattern of an opaque cell is opaque")]
    [Arguments(Letter, "opaque text")]
    public void AnOpaqueStrokeIsPaintedOverTheFill(string content, string because)
    {
        var drawn = Page(content, Whole());

        drawn.Device.Wholes.Should().BeEmpty(because);
        drawn.Device.Groups.Should().BeEmpty(because);
        drawn.Device.Lines.Select(line => line.Split(' ')[0]).Where(kind => kind is "fill" or "stroke").Should().Equal("fill", "stroke");
    }

    [Test]
    [Arguments("/StrokeHalf gs " + Box)]
    [Arguments("/Pattern CS /Faint SCN " + Box)]
    public void AStrokeThatIsNotOpaqueReplacesAnOpaqueFill(string content) =>
        Kinds(Page(content, Whole())).Should().Equal("whole");

    // Nothing is stroked, or nothing filled, so there is nothing to compose.
    [Test]
    [Arguments("/Half gs 20 20 60 40 re 1 0 0 0 0 0 cm B", "fill")]
    [Arguments("/Half gs /Pattern cs " + Box, "stroke")]
    [Arguments("/Half gs /Pattern CS " + Box, "fill")]
    public void OnePaintThatPaintsNothingLeavesTheOtherAsItIs(string content, string kind) =>
        Kinds(Page(content, Whole())).Should().Equal(kind);

    // In a knockout group each replaces what is under it already, so the two are objects of it.
    [Test]
    public void InAKnockoutGroupTheTwoAreObjectsOfThatGroup()
    {
        var content = Page("/Knockout Do", Whole()).Device.Wholes.Single().Content;
        Replayed(content).Select(line => line.Split(' ')[0]).Where(kind => kind is not ("clip" or "save" or "restore"))
            .Should().Equal("fill", "stroke");

        Page("/Plain Do", Whole()).Device.Wholes.Single().ToString().Should().Be("whole Normal isolated knockout");
    }

    [Test]
    [Arguments("/Half")]
    [Arguments("/Apart")]
    public void AGlyphIsOneObjectWhateverTextKnockoutSays(string state)
    {
        var whole = Page(state + " gs " + Letter, Whole()).Device.Wholes.Single();

        whole.ToString().Should().Be("whole Normal isolated knockout");
        Replayed(whole.Content).Select(line => line.Split(' ')[0]).Should().Equal("fill", "stroke");
    }

    [Test]
    public void AGlyphThatAlsoClipsIsAddedToTheClipOnce()
    {
        var drawn = Page("/Apart gs " + Letter.Replace("2 Tr", "6 Tr"), Whole());

        Kinds(drawn).Should().Equal("whole", "clip");
        drawn.Device.Clips.Single().Path.Points.Length.Should().Be(drawn.Device.Wholes.Single().Content is { } content
            ? PathPointsOf(content) : 0);
    }

    private static int PathPointsOf(PagePicture content)
    {
        var device = new RecordingDevice();
        content.Replay(device, XMatrix.Identity);
        return device.Fills.Single().Path.Points.Length;
    }

    [Test]
    public void ADeviceThatTakesNoGroupWholeIsHandedTheTwoAsBeforeAndTheRenderSaysSo()
    {
        var drawn = Page("/Multiply gs " + Box, new RecordingDevice { Composes = Everything });

        drawn.Device.Body.Select(line => line.Split(" M2")[0]).Should().Equal(
            "group Multiply isolated", "fill nonzero", "end", "group Multiply isolated", "stroke", "end");
        drawn.Problems.Should().Equal("UnsupportedFeature /K");
    }
}
