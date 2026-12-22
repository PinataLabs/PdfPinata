using System;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using TUnit.Core;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// What the interpreter hands a device where an object's shape is not its opacity (#493): the
/// glyphs of a text object that knock one another out (<c>/TK</c>), an alpha that is shape
/// (<c>/AIS</c>), and an image whose alpha is a soft mask's.
/// </summary>
public class ShapeAndOpacityTests
{
    private const string Knockout = "<< /S /Transparency /K true >>";

    // Helvetica at 40 points. With a character spacing of -20 each letter lies over the one before.
    private const string Crowded = "BT /F1 40 Tf -20 Tc 10 40 Td (HHH) Tj ET";
    private const string Spaced = "BT /F1 40 Tf 10 Tc 10 40 Td (HH) Tj ET";

    private static readonly Func<PageGroup, bool> Everything = _ => true;

    private static RecordingDevice Whole() => new() { Composes = Everything, DrawsWhole = Everything };

    private static Drawn Page(string content, RecordingDevice device, Action<PdfDocument, PdfDictionary> resources = null)
    {
        var page = Drawn.SavedPageOf(content, (document, own) =>
        {
            var font = new PdfDictionary(document);
            font.Elements.SetName("/Type", "/Font");
            font.Elements.SetName("/Subtype", "/Type1");
            font.Elements.SetName("/BaseFont", "/Helvetica");
            Drawn.Add(document, own, "/Font", "/F1", font);
            Drawn.Add(document, own, "/ExtGState", "/Half", Drawn.Object(document, ("/ca", "0.5"), ("/CA", "0.5")));
            Drawn.Add(document, own, "/ExtGState", "/Apart", Drawn.Object(document, ("/ca", "0.5"), ("/TK", "false")));
            Drawn.Add(document, own, "/ExtGState", "/M", Drawn.Object(document, ("/BM", "/Multiply")));
            Drawn.Add(document, own, "/ExtGState", "/Shape", Drawn.Object(document, ("/ca", "0.5"), ("/AIS", "true")));
            Drawn.Add(document, own, "/ExtGState", "/ShapeWhole", Drawn.Object(document, ("/AIS", "true")));
            resources?.Invoke(document, own);
        });
        return new Drawn(PageRendering.Render(page, device), device);
    }

    private static PdfDictionary Form(PdfDocument document, string content, params (string Key, object Value)[] entries) =>
        Drawn.Stream(document, content,
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Form"), ("/BBox", (object)"[0 0 100 100]")]).ToArray());

    private static string[] Replayed(PagePicture content)
    {
        var device = new RecordingDevice { Composes = Everything };
        content.Replay(device, XMatrix.Identity);
        return device.Lines.Select(line => line.Split(' ')[0]).ToArray();
    }

    [Test]
    public void ATextObjectWhoseGlyphsOverlapAtAnAlphaIsOfferedWholeAsAKnockoutGroup()
    {
        var drawn = Page("/Half gs " + Crowded, Whole());

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Normal isolated knockout");
        Replayed(whole.Content).Should().Equal("fill", "fill", "fill");
        whole.Group.Bounds.Should().NotBeNull();
        drawn.Device.Fills.Should().BeEmpty("the glyphs are in the group");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void ATextObjectWhoseGlyphsBlendIsAGroupThatIsNotIsolated()
    {
        var drawn = Page("/M gs " + Crowded, Whole());

        drawn.Device.Wholes.Single().ToString().Should().Be("whole Normal knockout");
        Replayed(drawn.Device.Wholes.Single().Content).Should().Equal("group", "fill", "end", "group", "fill", "end", "group", "fill", "end");
    }

    // Glyphs replace one another only where they overlap, so these are drawn as they come.
    [Test]
    [Arguments("/Half gs " + Spaced, "glyphs that lie apart")]
    [Arguments("/Apart gs " + Crowded, "text knockout switched off")]
    [Arguments(Crowded, "opaque glyphs")]
    [Arguments("/Half gs 3 Tr " + Crowded, "invisible text")]
    public void ATextObjectIsDrawnAsItComesWhereKnockingOutWouldNotShow(string content, string because)
    {
        var drawn = Page(content, Whole());

        drawn.Device.Wholes.Should().BeEmpty(because);
        drawn.Device.Groups.Should().BeEmpty(because);
        drawn.Device.Fills.Count().Should().Be(content.Contains("3 Tr") ? 0 : content.Contains("(HH)") ? 2 : 3);
        drawn.Problems.Should().BeEmpty();
    }

    // A soft mask is how opaque a glyph is, as an alpha is: each glyph is drawn in a group
    // through the mask, and the groups knock one another out.
    [Test]
    public void ATextObjectWhoseGlyphsOverlapUnderASoftMaskIsOfferedWholeAsAKnockoutGroup()
    {
        var drawn = Page("/Masked gs " + Crowded, Whole(), (document, resources) =>
            Drawn.Add(document, resources, "/ExtGState", "/Masked", Drawn.Object(document,
                ("/SMask", Drawn.Object(document, ("/S", "/Luminosity"),
                    ("/G", Form(document, "0.5 g 0 0 100 100 re f", ("/Group", "<< /S /Transparency >>"), ("/Resources", "<< >>"))))))));

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Normal isolated knockout");
        Replayed(whole.Content).Should().Equal("group", "fill", "end", "group", "fill", "end", "group", "fill", "end");
        drawn.Problems.Should().BeEmpty();
    }

    // Glyphs are kept from the first painted at an alpha, so one painted before it is already
    // drawn, and one kept that lies over it cannot replace it.
    [Test]
    [Arguments("BT /F1 40 Tf -20 Tc 10 40 Td (H) Tj /Half gs (HH) Tj ET", true)]
    [Arguments("BT /F1 40 Tf -20 Tc 10 40 Td (H) Tj /Half gs 100 0 Td (HH) Tj ET", false)]
    public void AGlyphKeptOverOnePaintedBeforeItInTheTextObjectIsReported(string content, bool reported)
    {
        var drawn = Page(content, Whole());

        Replayed(drawn.Device.Wholes.Single().Content).Should().Equal("fill", "fill");
        drawn.Device.Fills.Should().ContainSingle("the first glyph was painted before any was kept");
        if (reported)
            drawn.Problems.Should().Equal("UnsupportedFeature /TK");
        else
            drawn.Problems.Should().BeEmpty();
    }

    // Filled and stroked, a glyph's stroke lies over its own fill.
    [Test]
    public void AGlyphFilledAndStrokedAtAnAlphaIsAGroupOfItsOwn()
    {
        var drawn = Page("/Half gs BT /F1 40 Tf 2 Tr 10 40 Td (H) Tj ET", Whole());

        Replayed(drawn.Device.Wholes.Single().Content).Should().Equal("fill", "stroke");
    }

    [Test]
    public void ADeviceThatTakesNoGroupWholeIsHandedTheGlyphsAsTheyComeAndTheRenderSaysSo()
    {
        var drawn = Page("/Half gs " + Crowded, new RecordingDevice { Composes = Everything });

        drawn.Device.Fills.Count().Should().Be(3);
        drawn.Device.Fills.Should().OnlyContain(fill => fill.Paint.Alpha == 0.5);
        drawn.Device.Groups.Should().BeEmpty();
        drawn.Problems.Should().Equal("UnsupportedFeature /TK");
    }

    // What a text object keeps ends where the content saves, restores or draws something else,
    // so the device is saved and restored in the order the content asked.
    [Test]
    public void ASaveInsideATextObjectEndsWhatIsKeptOfIt()
    {
        var drawn = Page("/Half gs BT /F1 40 Tf -20 Tc 10 40 Td (HH) Tj q (HH) Tj Q (H) Tj ET 0 0 5 5 re f", Whole());

        drawn.Device.Lines.Select(line => line.Split(' ')[0]).Where(kind => kind != "clip").Should().Equal(
            "save", "whole", "save", "whole", "restore", "fill", "fill", "restore");
        drawn.Device.Wholes.Select(whole => Replayed(whole.Content).Length).Should().Equal(2, 2);
    }

    [Test]
    public void TheGlyphsOfTwoTextObjectsDoNotKnockOneAnotherOut()
    {
        var drawn = Page("/Half gs BT /F1 40 Tf 10 40 Td (H) Tj ET BT /F1 40 Tf 10 40 Td (H) Tj ET", Whole());

        drawn.Device.Wholes.Should().BeEmpty();
        drawn.Device.Fills.Count().Should().Be(2);
    }

    // A Type 3 font at 40 points whose glyphs are 40 wide and advance by 20, so each lies over
    // half of the one before.
    private static Drawn Type3Page(string content, params (string Name, string Glyph)[] glyphs) =>
        Page(content, Whole(), (document, resources) =>
        {
            var helvetica = Drawn.Object(document, ("/Type", "/Font"), ("/Subtype", "/Type1"), ("/BaseFont", "/Helvetica"));
            var own = Drawn.Object(document,
                ("/ExtGState", "<< /M << /BM /Multiply >> /Full << /ca 1 >> >>"),
                ("/Font", Drawn.Object(document, ("/F1", helvetica))),
                ("/XObject", Drawn.Object(document, ("/Two", Form(document, "0 0 60 100 re f 40 0 60 100 re f",
                    ("/Group", "<< /S /Transparency >>"), ("/Resources", "<< >>"))),
                    ("/Hundred", Form(document, string.Concat(Enumerable.Repeat("0 0 100 100 re f ", 100)), ("/Resources", "<< >>"))))));
            Drawn.Add(document, resources, "/Font", "/T3", Drawn.Object(document,
                ("/Type", "/Font"), ("/Subtype", "/Type3"), ("/FontBBox", "[0 0 100 100]"), ("/FontMatrix", "[0.01 0 0 0.01 0 0]"),
                ("/CharProcs", Drawn.Object(document, glyphs.Select(glyph => (glyph.Name, (object)Drawn.Stream(document, glyph.Glyph))).ToArray())),
                ("/Encoding", "<< /Differences [97 /a /b] >>"), ("/FirstChar", "97"), ("/LastChar", "98"),
                ("/Widths", "[50 50]"), ("/Resources", own)));
        });

    private const string Square = "50 0 0 0 100 100 d1 0 0 100 100 re f";

    private static string[] Painted(PagePicture content) =>
        Replayed(content).Where(kind => kind is not ("save" or "restore" or "clip")).ToArray();

    // Ghostscript replaces each thing a Type 3 glyph paints by whatever the text object paints
    // over it later, in the same glyph or in another, so each is an object of the group.
    [Test]
    [Arguments("(aa)", 2)]
    [Arguments("(b)", 2)]
    [Arguments("(ab)", 3)]
    public void WhatType3GlyphsPaintAtAnAlphaIsOfferedWholeAsAKnockoutGroup(string shown, int objects)
    {
        var drawn = Type3Page("/Half gs BT /T3 40 Tf 10 40 Td " + shown + " Tj ET", ("/a", Square),
            ("/b", "50 0 d0 1 0 0 rg 0 0 60 100 re f 0 0 1 rg 40 0 60 100 re f"));

        var whole = drawn.Device.Wholes.Single();
        whole.ToString().Should().Be("whole Normal isolated knockout");
        Painted(whole.Content).Should().Equal(Enumerable.Repeat("fill", objects));
        drawn.Device.Fills.Should().BeEmpty("the glyphs are in the group");
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    [Arguments("/Half gs BT /T3 40 Tf 20 Tc 10 40 Td (aa) Tj ET", 2, "glyphs that lie apart")]
    [Arguments("/Apart gs BT /T3 40 Tf 10 40 Td (aa) Tj ET", 2, "text knockout switched off")]
    [Arguments("BT /T3 40 Tf 10 40 Td (aa) Tj ET", 2, "opaque glyphs")]
    [Arguments("/Half gs BT 3 Tr /T3 40 Tf 10 40 Td (aa) Tj ET", 0, "invisible text")]
    public void Type3GlyphsAreDrawnAsTheyComeWhereKnockingOutWouldNotShow(string content, int fills, string because)
    {
        var drawn = Type3Page(content, ("/a", Square));

        drawn.Device.Wholes.Should().BeEmpty(because);
        drawn.Device.Fills.Count().Should().Be(fills);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void GlyphsOfAType3FontAndOfAnotherKnockOneAnotherOut()
    {
        var drawn = Type3Page("/Half gs BT /F1 40 Tf 10 40 Td (H) Tj /T3 40 Tf -10 0 Td (a) Tj /F1 40 Tf (H) Tj ET", ("/a", Square));

        Painted(drawn.Device.Wholes.Single().Content).Should().Equal("fill", "fill", "fill");
        drawn.Problems.Should().BeEmpty();
    }

    // The mode is the glyph's own and not the text's, and blends with what is under the text.
    [Test]
    public void AType3GlyphThatBlendsMakesAGroupThatIsNotIsolated()
    {
        var drawn = Type3Page("/Half gs BT /T3 40 Tf 10 40 Td (aa) Tj ET", ("/a", "50 0 d0 /M gs 0 0 100 100 re f"));

        drawn.Device.Wholes.Single().ToString().Should().Be("whole Normal knockout");
    }

    // The form is a group, whose two rectangles are one object of the text. Drawn straight, as
    // one laid down opaque is elsewhere, each would replace the other.
    [Test]
    public void AGroupAType3GlyphDrawsIsOneObjectOfTheText()
    {
        var drawn = Type3Page("/Half gs BT /T3 40 Tf 10 40 Td (aa) Tj ET", ("/a", "50 0 d0 /Full gs /Two Do"));

        Painted(drawn.Device.Wholes.Single().Content).Should().Equal("group", "fill", "fill", "end", "group", "fill", "fill", "end");
    }

    [Test]
    public void AType3GlyphThatShowsTextKnocksOutWithTheGlyphsRoundIt()
    {
        var drawn = Type3Page("/Half gs BT /T3 40 Tf 10 40 Td (ba) Tj ET", ("/a", Square),
            ("/b", "50 0 d0 BT /F1 100 Tf 40 0 Td (H) Tj ET"));

        Painted(drawn.Device.Wholes.Single().Content).Should().Equal("fill", "fill");
        drawn.Problems.Should().BeEmpty();
    }

    // Each glyph is a thousand rectangles, so 262 of them fill what one picture holds.
    [Test]
    public void Type3GlyphsThatDrawMoreThanIsKeptAreAllDrawn()
    {
        var glyph = "50 0 d0 " + string.Concat(Enumerable.Repeat("0 0 100 100 re f ", 1000));
        var drawn = Type3Page("/Half gs BT /T3 40 Tf 10 40 Td (" + new string('a', 270) + ") Tj ET", ("/a", glyph));

        var kept = Painted(drawn.Device.Wholes.Single().Content).Length;
        kept.Should().BeInRange(200_000, 262_144).And.Match(count => count % 1000 == 0, "a glyph is kept whole or not at all");
        (kept + drawn.Device.Fills.Count()).Should().Be(270_000);
        drawn.Problems.Should().Equal("LimitReached /TK");
    }

    // The page draws 4,080 of the 4,096 forms it may, thirty of them in the glyph that is run
    // twice. Counted twice, the last of them would be refused.
    [Test]
    public void TheFormsOfAType3GlyphRunAgainAreCountedOnce()
    {
        var glyph = "50 0 d0 " + string.Concat(Enumerable.Repeat("/Hundred Do ", 30));
        var drawn = Type3Page("/Half gs BT /T3 40 Tf 10 40 Td (" + new string('a', 136) + ") Tj ET", ("/a", glyph));

        var kept = Painted(drawn.Device.Wholes.Single().Content).Length;
        (kept + drawn.Device.Fills.Count()).Should().Be(136 * 30 * 100);
        drawn.Problems.Should().Equal("LimitReached /TK");
    }

    // The interpreter keeps 32,768 glyphs of one text object, an eighth of what a picture holds.
    private const int Kept = 32768;

    [Test]
    public void ATextObjectThatShowsMoreGlyphsThanAreKeptKnocksOutThoseItKeepsAndSaysSo()
    {
        var shown = new string('H', 1000);
        var content = "/Half gs BT /F1 40 Tf -20 Tc 10 40 Td " +
                      string.Concat(Enumerable.Repeat("(" + shown + ") Tj ", Kept / 1000 + 1)) + "ET";
        var drawn = Page(content, Whole());

        Replayed(drawn.Device.Wholes.Single().Content).Length.Should().Be(Kept);
        drawn.Device.Fills.Count().Should().Be((Kept / 1000 + 1) * 1000 - Kept);
        drawn.Problems.Should().Equal("LimitReached /TK");
    }

    // An alpha that is shape shows only in a knockout group, where the object is handed over in
    // a group that carries the alpha and says so.
    [Test]
    public void AnObjectWhoseAlphaIsShapeIsAGroupThatSaysSoInAKnockoutGroup()
    {
        var drawn = Page("/Fm1 Do /Shape gs 0 0 5 5 re f", Whole(), (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Fm1", Form(document,
                "/Shape gs 0 0 50 50 re f /Half gs 0 0 50 50 re f", ("/Group", Knockout),
                ("/Resources", "<< /ExtGState << /Shape << /ca 0.5 /AIS true >> /Half << /ca 0.5 /AIS false >> >> >>"))));

        var content = new RecordingDevice { Composes = Everything };
        drawn.Device.Wholes.Single().Content.Replay(content, XMatrix.Identity);
        content.Lines.Where(line => !line.StartsWith("clip")).Should().Equal(
            "group Normal a0.5 isolated shape",
            "fill nonzero M0,100 L50,100 L50,50 L0,50 Z rgb(0,0,0)",
            "end",
            "fill nonzero M0,100 L50,100 L50,50 L0,50 Z rgb(0,0,0) a0.5");
        drawn.Device.Groups.Should().BeEmpty("outside a knockout group the alpha is in the paint");
        drawn.Device.Fills.Single().Paint.Alpha.Should().Be(0.5);
        drawn.Problems.Should().BeEmpty();
    }

    [Test]
    public void AGroupLaidDownAtAnAlphaThatIsShapeSaysSoInAKnockoutGroup()
    {
        var drawn = Page("/Fm1 Do", Whole(), (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Fm1", Form(document, "/Shape gs /Inner Do", ("/Group", Knockout),
                ("/Resources", Drawn.Object(document,
                    ("/ExtGState", "<< /Shape << /ca 0.5 /AIS true >> >>"),
                    ("/XObject", Drawn.Object(document, ("/Inner", Form(document, "0 0 50 50 re f",
                        ("/Group", "<< /S /Transparency >>"), ("/Resources", "<< >>"))))))))));

        var content = new RecordingDevice { Composes = Everything };
        drawn.Device.Wholes.Single().Content.Replay(content, XMatrix.Identity);
        content.Lines.Should().Contain("group Normal a0.5 isolated shape");
    }

    private static PdfDictionary Image(PdfDocument document, params (string Key, object Value)[] entries) =>
        Drawn.Stream(document, "\u00FF\u0000\u0000",
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"),
                ("/ColorSpace", (object)"/DeviceRGB"), ("/BitsPerComponent", "8")]).ToArray());

    private static PdfDictionary Mask(PdfDocument document, string space, params (string Key, object Value)[] entries) =>
        Drawn.Stream(document, "\u0080",
            entries.Concat([("/Type", "/XObject"), ("/Subtype", "/Image"), ("/Width", "1"), ("/Height", "1"),
                ("/BitsPerComponent", (object)(space == null ? "1" : "8"))])
                .Concat(space == null ? [("/ImageMask", (object)"true")] : [("/ColorSpace", (object)space)]).ToArray());

    // A soft mask is how opaque an image is, and a stencil or a colour key is where it is.
    [Test]
    [Arguments("soft", "", true)]
    [Arguments("soft", "/ShapeWhole gs ", false)]
    [Arguments("stencil", "", false)]
    [Arguments("key", "", false)]
    [Arguments("none", "", false)]
    public void AnImagesAlphaIsItsOpacityWhereItIsASoftMasksAndTheAlphaIsNotShape(string mask, string state, bool isOpacity)
    {
        var drawn = Page(state + "q 50 0 0 50 0 0 cm /Im1 Do Q", Whole(), (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Im1", mask switch
            {
                "soft" => Image(document, ("/SMask", Mask(document, "/DeviceGray"))),
                "stencil" => Image(document, ("/Mask", Mask(document, null))),
                "key" => Image(document, ("/Mask", "[0 0 0 0 0 0]")),
                _ => Image(document)
            }));

        drawn.Device.Images.Single().Image.AlphaIsOpacity.Should().Be(isOpacity);
        drawn.Problems.Should().BeEmpty();
    }

    // A picture is as opaque as it can be where nothing in it is painted at an alpha, through a
    // mask or from an image whose alpha is opacity. A device draws the shape of any other apart.
    [Test]
    [Arguments("0 0 5 5 re f", true)]
    [Arguments("/Half gs 0 0 5 5 re f", false)]
    [Arguments("/M gs 0 0 5 5 re f", true)]
    [Arguments("/Half gs /Fm2 Do", false)]
    [Arguments("/Fm3 Do", false)]
    public void APictureSaysWhetherItsAlphaIsItsShape(string content, bool isOpaque)
    {
        var drawn = Page("/Fm1 Do", Whole(), (document, resources) =>
            Drawn.Add(document, resources, "/XObject", "/Fm1", Form(document, content, ("/Group", Knockout),
                ("/Resources", Drawn.Object(document,
                    ("/ExtGState", "<< /Half << /ca 0.5 >> /M << /BM /Multiply >> >>"),
                    ("/XObject", Drawn.Object(document,
                        ("/Fm2", Form(document, "0 0 5 5 re f", ("/Group", "<< /S /Transparency >>"), ("/Resources", "<< >>"))),
                        ("/Fm3", Form(document, "/Half gs 0 0 5 5 re f", ("/Group", "<< /S /Transparency /K true >>"),
                            ("/Resources", "<< /ExtGState << /Half << /ca 0.5 >> >> >>"))))))))));

        drawn.Device.Wholes.Single().Content.IsOpaque.Should().Be(isOpaque);
    }
}
