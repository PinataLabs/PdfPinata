using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// What the interpreter hands a device of the colour space a transparency group is composed in
/// (ISO 32000-1 11.6.6, <c>/CS</c>), and what it reports where the space is not composed in (#494).
/// </summary>
public class GroupBlendingSpaceTests
{
    private const string Fill = "0 1 0 rg 0 0 50 50 re f";

    private static readonly Func<PageGroup, bool> Everything = _ => true;
    private static readonly Func<PageGroup, bool> NoSpace = group => group.BlendingSpace == PageBlendingSpace.Inherited;

    private static Drawn Page(string content, string group, RecordingDevice device, string formContent = Fill, string pageGroup = null)
    {
        var page = Drawn.PageOf(content, (document, resources) =>
        {
            Drawn.Add(document, resources, "/ExtGState", "/Half", Drawn.Object(document, ("/ca", "0.5")));
            Drawn.Add(document, resources, "/XObject", "/Im1", Drawn.Stream(document, "\u00FF\u0000\u0000",
                ("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"),
                ("/ColorSpace", "/DeviceRGB"), ("/BitsPerComponent", "8"),
                ("/SMask", Drawn.Stream(document, "\u0080", ("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "1"),
                    ("/Height", "1"), ("/ColorSpace", "/DeviceGray"), ("/BitsPerComponent", "8")))));
            Drawn.Add(document, resources, "/XObject", "/Fm1", Drawn.Stream(document, formContent,
                ("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", "[0 0 100 100]"),
                ("/Group", "<< /S /Transparency " + group + " >>"),
                ("/Resources", formContent.Contains("/Mul") ? "<< /ExtGState << /Mul << /BM /Multiply >> >> >>" : "<< >>")));
        });
        if (pageGroup != null)
            page.Elements["/Group"] = new PdfLiteral("<< /S /Transparency " + pageGroup + " >>");

        var read = Helpers.Saved.Reopened(page.Owner).Pages[0];
        return new Drawn(PageRendering.Render(read, device), device);
    }

    private static string[] Kinds(RecordingDevice device) =>
        device.Lines.Select(line => line.Split(' ')[0]).Where(kind => kind is not ("clip" or "save" or "restore")).ToArray();

    [Test]
    [Arguments("/I true /CS /DeviceGray", "group Normal a0.5 isolated gray")]
    [Arguments("/I true /CS [/CalGray << /WhitePoint [0.9505 1 1.089] >>]", "group Normal a0.5 isolated gray")]
    [Arguments("/I true /CS /DeviceRGB", "group Normal a0.5 isolated")]
    [Arguments("/I true", "group Normal a0.5 isolated")]
    public void AnIsolatedGroupIsHandedOverInTheGrayItNames(string attributes, string group)
    {
        var drawn = Page("/Half gs /Fm1 Do", attributes, new RecordingDevice { Composes = Everything });

        drawn.Device.Lines.Should().Contain(group);
        drawn.Problems.Should().BeEmpty();
    }

    // A group that is not isolated is composed in the space it is laid down into, whatever it names.
    [Test]
    [Arguments("/CS /DeviceGray")]
    [Arguments("/CS /DeviceCMYK")]
    public void AGroupThatIsNotIsolatedIsHandedOverInNoSpaceOfItsOwn(string attributes)
    {
        var drawn = Page("/Half gs /Fm1 Do", attributes, new RecordingDevice { Composes = Everything });

        drawn.Device.Groups.Single().BlendingSpace.Should().Be(PageBlendingSpace.Inherited);
        drawn.Problems.Should().BeEmpty();
    }

    // Laid down whole, as Normal and unmasked, a gray group is its content drawn in gray, and is
    // handed over as a group that is only that.
    [Test]
    public void AGrayGroupThatWouldBeDrawnStraightIsAGroupThatIsOnlyItsSpace()
    {
        var drawn = Page("/Fm1 Do " + Fill, "/I true /CS /DeviceGray", new RecordingDevice { Composes = Everything });

        var group = drawn.Device.Groups.Single();
        group.IsOnlyItsBlendingSpace.Should().BeTrue();
        group.IsIsolated.Should().BeFalse();
        Kinds(drawn.Device).Should().Equal("group", "fill", "end", "fill");
        drawn.Problems.Should().BeEmpty();
    }

    // Isolated and painting in a blend mode, it finds nothing under it to blend with, so it is
    // isolated on the device as well.
    [Test]
    public void AGrayGroupThatBlendsIsIsolated()
    {
        var drawn = Page("/Fm1 Do", "/I true /CS /DeviceGray", new RecordingDevice { Composes = Everything },
            formContent: "/Mul gs " + Fill);

        drawn.Device.Lines.Should().Contain("group Normal isolated gray");
        drawn.Device.Groups.First().IsOnlyItsBlendingSpace.Should().BeFalse();
    }

    [Test]
    public void ADeviceThatDoesNotComposeInGrayIsAskedForTheGroupWithoutAndTheRenderSaysSo()
    {
        var drawn = Page("/Half gs /Fm1 Do", "/I true /CS /DeviceGray", new RecordingDevice { Composes = NoSpace });

        drawn.Device.Lines.Should().Contain("group Normal a0.5 isolated");
        drawn.Problems.Should().Equal("UnsupportedFeature /CS");
    }

    // What is left of a group that was only its space is its content, drawn straight.
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ADeviceThatDoesNotComposeInGrayDrawsAGroupThatIsOnlyItsSpaceStraight(bool composesGroups)
    {
        var drawn = Page("/Fm1 Do", "/I true /CS /DeviceGray", new RecordingDevice { Composes = composesGroups ? NoSpace : null });

        Kinds(drawn.Device).Should().Equal("fill");
        drawn.Problems.Should().Equal("UnsupportedFeature /CS");
    }

    [Test]
    public void AnIsolatedGroupThatNamesCmykIsComposedWithoutAndReported()
    {
        var drawn = Page("/Half gs /Fm1 Do", "/I true /CS /DeviceCMYK", new RecordingDevice { Composes = Everything });

        drawn.Device.Lines.Should().Contain("group Normal a0.5 isolated");
        drawn.Problems.Should().Equal("UnsupportedFeature /CS");
    }

    // Laid down whole it is drawn straight, which is the same picture in any space but for the
    // gamut of its colours.
    [Test]
    public void AnIsolatedGroupThatNamesCmykAndIsDrawnStraightIsNotReported()
    {
        var drawn = Page("/Fm1 Do", "/I true /CS /DeviceCMYK", new RecordingDevice { Composes = Everything });

        Kinds(drawn.Device).Should().Equal("fill");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    [Arguments(true, "whole Normal a0.5 isolated knockout gray", null)]
    [Arguments(false, "whole Normal a0.5 isolated knockout", "UnsupportedFeature /CS")]
    public void AGrayKnockoutGroupIsOfferedWholeInGrayAndThenWithout(bool composesGray, string whole, string reported)
    {
        var drawn = Page("/Half gs /Fm1 Do", "/I true /K true /CS /DeviceGray",
            new RecordingDevice { Composes = composesGray ? Everything : NoSpace, DrawsWhole = composesGray ? Everything : NoSpace });

        drawn.Device.Wholes.Single().ToString().Should().Be(whole);
        drawn.Problems.Should().Equal(reported == null ? [] : [reported]);
    }

    // A page's own group is composed in the space it names whether or not it says it is isolated.
    [Test]
    [Arguments("/CS /DeviceGray")]
    [Arguments("/I true /CS /DeviceGray")]
    public void APageWhoseGroupNamesGrayIsDrawnInAGroupThatIsOnlyThat(string pageGroup)
    {
        var drawn = Page(Fill + " q /Half gs " + Fill, "", new RecordingDevice { Composes = Everything }, pageGroup: pageGroup);

        drawn.Device.Groups.Single().IsOnlyItsBlendingSpace.Should().BeTrue();
        drawn.Device.Lines.Select(line => line.Split(' ')[0]).Should().Equal(
            "save", "clip", "group", "fill", "save", "fill", "restore", "end", "restore");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void APageWhoseGroupNamesGrayOnADeviceThatDoesNotComposeInItIsDrawnWithoutAndReported()
    {
        var drawn = Page(Fill, "", new RecordingDevice { Composes = NoSpace }, pageGroup: "/CS /DeviceGray");

        Kinds(drawn.Device).Should().Equal("fill");
        drawn.Problems.Should().Equal("UnsupportedFeature /CS");
    }

    // A page that composes nothing is the same picture in any space, so the space it is not
    // composed in is reported from the first thing it composes, and once.
    [Test]
    [Arguments(Fill, false)]
    [Arguments("/Half gs " + Fill + " " + Fill, true)]
    [Arguments("/Half gs /Fm1 Do", true)]
    [Arguments("/Fm1 Do", false)]
    [Arguments("q 50 0 0 50 0 0 cm /Im1 Do Q", true)]
    public void APageWhoseGroupNamesCmykIsReportedWhereItComposesAnything(string content, bool reported)
    {
        var drawn = Page(content, "", new RecordingDevice { Composes = Everything }, pageGroup: "/CS /DeviceCMYK");

        drawn.Device.Groups.Should().OnlyContain(group => group.BlendingSpace == PageBlendingSpace.Inherited);
        drawn.Problems.Should().Equal(reported ? ["UnsupportedFeature /CS"] : []);
        drawn.Result.Diagnostics.Sum(diagnostic => diagnostic.Occurrences).Should().Be(reported ? 1 : 0);
    }

    [Test]
    [Arguments("/CS /DeviceRGB")]
    [Arguments("/S /Other /CS /DeviceGray")]
    public void APageWhoseGroupNamesRgbOrIsNoTransparencyGroupIsDrawnAsItWas(string pageGroup)
    {
        var page = Drawn.PageOf("/Half gs " + Fill, (document, resources) =>
            Drawn.Add(document, resources, "/ExtGState", "/Half", Drawn.Object(document, ("/ca", "0.5"))));
        page.Elements["/Group"] = new PdfLiteral(pageGroup.StartsWith("/S") ? "<< " + pageGroup + " >>" : "<< /S /Transparency " + pageGroup + " >>");
        var device = new RecordingDevice { Composes = Everything };
        var result = PageRendering.Render(Helpers.Saved.Reopened(page.Owner).Pages[0], device);

        device.Groups.Should().BeEmpty();
        result.Diagnostics.Should().BeEmpty();
    }
}
