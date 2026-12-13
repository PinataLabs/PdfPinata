using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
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

    // A group may be composed only in a gray, an RGB or a CMYK space (ISO 32000-1 11.6.6). One
    // that names any other is told by its family, not by how many components it has, and is
    // composed in no space of its own and reported.
    [Test]
    [Arguments("/I true /CS [/Indexed /DeviceGray 1 <00FF>]")]
    [Arguments("/I true /CS [/Separation /Spot /DeviceGray << /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>]")]
    [Arguments("/I true /CS [/Separation /Spot]")]
    [Arguments("/I true /CS [/DeviceN [/A /B] /DeviceGray << /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>]")]
    [Arguments("/I true /CS [/Lab << /WhitePoint [0.9505 1 1.089] >>]")]
    public void AnIsolatedGroupThatNamesNoBlendingSpaceIsComposedInNoneOfItsOwnAndReported(string attributes)
    {
        var drawn = Page("/Half gs /Fm1 Do", attributes, new RecordingDevice { Composes = Everything });

        drawn.Device.Groups.Single().BlendingSpace.Should().Be(PageBlendingSpace.Inherited);
        drawn.Problems.Should().Contain("UnsupportedFeature /CS");
    }

    // What a pattern's cell composes is composed on the page, which is drawn in a space the page
    // does not name, as much as what the page composes itself.
    [Test]
    public void APageWhoseGroupNamesCmykIsReportedWhereAPatternsCellComposes()
    {
        var page = Drawn.PageOf("/Pattern cs /P0 scn 0 0 50 50 re f", (document, resources) =>
            Drawn.Add(document, resources, "/Pattern", "/P0", Drawn.Stream(document, "/Half gs 0 0 5 5 re f",
                ("/PatternType", "1"), ("/PaintType", "1"), ("/TilingType", "1"), ("/BBox", "[0 0 10 10]"),
                ("/XStep", "10"), ("/YStep", "10"), ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>"))));
        page.Elements["/Group"] = new PdfLiteral("<< /S /Transparency /CS /DeviceCMYK >>");

        var result = PageRendering.Render(Helpers.Saved.Reopened(page.Owner).Pages[0], new RecordingDevice { Composes = Everything });

        result.Diagnostics.Select(diagnostic => diagnostic.Problem + " " + diagnostic.Subject).Should().Equal("UnsupportedFeature /CS");
    }

    // A /CS that cannot be read is reported, and what names it is drawn as though it named no
    // space: a page as it was before its group was read, and a form as it was before its group's
    // space was read before it was drawn straight.
    [Test]
    [Arguments("page", Fill, "fill")]
    [Arguments("form", "/Fm1 Do", "fill")]
    [Arguments("form", "/Half gs /Fm1 Do", "group")]
    public void AGroupWhoseSpaceCannotBeReadIsReportedAndDrawnAsThoughItNamedNone(string owner, string content, string first)
    {
        var drawn = WithUnreadableSpace(content, owner == "page");

        Kinds(drawn.Device).First().Should().Be(first);
        drawn.Device.Groups.Should().OnlyContain(group => group.BlendingSpace == PageBlendingSpace.Inherited);
        drawn.Device.Fills.Should().ContainSingle();
        drawn.Problems.Should().Equal("InvalidValue /CS");
    }

    // The document is read lazily, every object the render reads but the space is read first, and
    // then every read that reaches the space's bytes fails, as a file that does not hold the object
    // where it says does.
    private static Drawn WithUnreadableSpace(string content, bool onPage)
    {
        PdfDictionary form = null;
        var page = Drawn.PageOf(content, (document, resources) =>
        {
            Drawn.Add(document, resources, "/ExtGState", "/Half", Drawn.Object(document, ("/ca", "0.5")));
            form = Drawn.Form(document, Fill);
            form.Elements["/Resources"] = new PdfDictionary(document);
            Drawn.Add(document, resources, "/XObject", "/Fm1", form);
        });
        var written = page.Owner;
        var space = new PdfArray(written, new PdfName("/CalGray"), new PdfLiteral("<< /WhitePoint [0.9505 1 1.089] /Unreadable true >>"));
        written.Internals.AddObject(space);
        var group = new PdfDictionary(written);
        group.Elements.SetName("/S", "/Transparency");
        group.Elements.SetBoolean("/I", true);
        group.Elements["/CS"] = space.Reference;
        (onPage ? page.Elements : form.Elements)["/Group"] = group;

        var bytes = Helpers.Saved.Bytes(written);
        var text = Encoding.Latin1.GetString(bytes);
        var at = text.IndexOf("/Unreadable", StringComparison.Ordinal);
        var header = text.LastIndexOf(" 0 obj", at, StringComparison.Ordinal);
        var number = int.Parse(text[(text.LastIndexOf('\n', header) + 1)..header]);

        var stream = new FailingStream(bytes, at);
        var read = PdfPinata.Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Lazy);
        var readPage = read.Pages[0];
        ReadAllBut(readPage, number, []);
        ReadAllBut(read.Internals.Catalog, number, []);
        stream.Armed = true;

        var device = new RecordingDevice { Composes = Everything };
        return new Drawn(PageRendering.Render(readPage, device), device);
    }

    private static void ReadAllBut(PdfItem item, int unread, HashSet<PdfObject> seen)
    {
        if (item is PdfReference reference)
        {
            if (reference.ObjectNumber == unread)
                return;
            item = reference.Value;
        }

        switch (item)
        {
            case PdfDictionary dictionary when seen.Add(dictionary):
                _ = dictionary.Stream?.Value;
                foreach (var key in dictionary.Elements.Keys.ToArray())
                    ReadAllBut(dictionary.Elements[key], unread, seen);
                break;
            case PdfArray array when seen.Add(array):
                foreach (var element in array.Elements)
                    ReadAllBut(element, unread, seen);
                break;
        }
    }

    /// <summary>Once armed, fails every read that reaches <paramref name="at" />.</summary>
    private sealed class FailingStream(byte[] bytes, long at) : MemoryStream(bytes, writable: false)
    {
        internal bool Armed { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            FailIfReaching(count);
            return base.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            FailIfReaching(buffer.Length);
            return base.Read(buffer);
        }

        private void FailIfReaching(int count)
        {
            if (Armed && Position <= at && at < Position + count)
                throw new IOException("The source could not be read.");
        }

        public override int ReadByte()
        {
            Span<byte> one = stackalloc byte[1];
            return Read(one) == 1 ? one[0] : -1;
        }
    }
}
