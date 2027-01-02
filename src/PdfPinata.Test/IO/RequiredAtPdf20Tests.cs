using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   What PDF 2.0 requires and earlier versions left optional is in a 2.0 document: an appearance
///   for an annotation that has an icon, and the metrics of a standard font. A document below 2.0
///   has neither, and what the caller or a file supplied is kept.
/// </summary>
[Rasterizing]
public sealed class RequiredAtPdf20Tests : IDisposable
{
    private static readonly XRect Where = new(40, 40, 60, 40);

    private static readonly string[] Metrics = ["/FirstChar", "/LastChar", "/Widths", "/FontDescriptor"];

    private readonly Rasterizations _rasterizations = new("RequiredAtPdf20");

    public void Dispose() => _rasterizations.Dispose();

    public static IEnumerable<Func<PdfAnnotation>> WithIcons() =>
        Enum.GetValues<PdfTextAnnotationIcon>()
            .Select(icon => (Func<PdfAnnotation>)(() => new PdfTextAnnotation { Icon = icon }))
            .Concat(Enum.GetValues<PdfFileAttachmentAnnotation.IconType>()
                .Select(icon => (Func<PdfAnnotation>)(() => new PdfFileAttachmentAnnotation { Icon = icon })))
            .Concat(Enum.GetValues<PdfRubberStampAnnotationIcon>()
                .Select(icon => (Func<PdfAnnotation>)(() => new PdfRubberStampAnnotation { Icon = icon })));

    public static IEnumerable<Func<PdfAnnotation>> OneOfEach() =>
    [
        () => new PdfTextAnnotation(), () => new PdfFileAttachmentAnnotation(),
        () => new PdfRubberStampAnnotation()
    ];

    [Test]
    [MethodDataSource(nameof(OneOfEach))]
    public void AnAnnotationHasAnAppearanceTheSizeOfItsRectangle(PdfAnnotation annotation)
    {
        var document = With(annotation, 20);

        var normal = Normal(document.Reopened());

        normal.Should().NotBeNull();
        var box = normal.Elements.GetRectangle("/BBox");
        box.Width.Should().BeApproximately(Where.Width, 0.001);
        box.Height.Should().BeApproximately(Where.Height, 0.001);
        normal.Elements.GetDictionary("/Resources")?.Elements.ContainsKey("/Font").Should()
            .NotBe(true, "a save must not need a font resolver");
    }

    [Test]
    [MethodDataSource(nameof(OneOfEach))]
    public void TheVersionCanBeSetAfterTheAnnotationIsAdded(PdfAnnotation annotation)
    {
        var document = With(annotation, 17);
        document.Version = 20;

        Normal(document.Reopened()).Should().NotBeNull();
    }

    [Test, GoldenImage]
    public void EveryIconIsPaintedInItsRectangleAndEachOneDiffers()
    {
        var document = new PdfDocument { Version = 20 };
        var page = document.AddPage();
        page.Size = PageSize.A4;
        var places = new List<XRect>();
        foreach (var make in WithIcons())
        {
            var place = new XRect(30 + places.Count % 4 * 135, 30 + places.Count / 4 * 60, 120, 40);
            places.Add(place);
            var annotation = make();
            annotation.Rectangle = OnA4(place);
            page.Annotations.Add(annotation);
        }

        var image = _rasterizations.FirstPageOf(document, "icons");

        var pictures = new List<string>();
        var inside = 0;
        foreach (var place in places)
        {
            var ink = PageInk.Count(image, place, IsInk);
            ink.Should().BeGreaterThan(200);
            inside += ink;
            pictures.Add(Signature(image, place));
        }

        PageInk.Count(image, IsInk).Should().BeCloseTo(inside, 200, "nothing is drawn outside the rectangles");

        // The two without a name are drawn as the default ISO 32000-2 gives the entry: Note and Draft.
        var alike = Enumerable.Range(0, pictures.Count)
            .Sum(i => pictures.Skip(i + 1).Count(other => Differing(pictures[i], other) < 200));
        alike.Should().Be(2);

        static int Differing(string one, string other) => one.Zip(other).Count(pair => pair.First != pair.Second);
    }

    [Test, GoldenImage]
    public void TheColourAndTheOpacityOfTheAnnotationAreDrawn()
    {
        var solid = _rasterizations.FirstPageOf(Coloured(1), "solid");
        var faint = _rasterizations.FirstPageOf(Coloured(0.3), "faint");

        PageInk.Count(solid, Where, PageInk.IsBlue).Should().BeGreaterThan(500);
        PageInk.Count(faint, Where, PageInk.IsBlue).Should().Be(0);
        PageInk.Count(faint, Where, IsInk).Should().BeGreaterThan(500);

        static PdfDocument Coloured(double opacity) =>
            With(new PdfRubberStampAnnotation { Color = XColors.Blue, Opacity = opacity }, 20);
    }

    [Test]
    public void AnAppearanceTheCallerSuppliedIsKept()
    {
        foreach (var make in OneOfEach())
        {
            var document = With(make(), 20);
            var annotation = document.Pages[0].Annotations[0];
            annotation.SetAppearance(Square(document));
            annotation.Color = XColors.Red;
            var supplied = annotation.Elements.GetDictionary("/AP").Elements["/N"];

            Saved.Bytes(document);

            annotation.Elements.GetDictionary("/AP").Elements["/N"].Should().BeSameAs(supplied);
        }
    }

    [Test]
    public void AnAppearanceSuppliedAfterASaveReplacesTheIcon()
    {
        var document = With(new PdfTextAnnotation(), 20);
        Saved.Bytes(document);
        var annotation = document.Pages[0].Annotations[0];

        annotation.SetAppearance("/On", Square(document));
        var reopened = document.Reopened().Pages[0].Annotations[0];

        reopened.AppearanceState.Should().Be("/On");
        reopened.Elements.GetDictionary("/AP").Elements.GetDictionary("/N").Elements.Keys.Should().Equal("/On");
    }

    [Test]
    public void WhatAFileHasIsKept()
    {
        var file = With(new PdfTextAnnotation(), 20).Reopened();
        var before = Normal(file).Stream.Value;
        ((PdfTextAnnotation)file.Pages[0].Annotations[0]).Icon = PdfTextAnnotationIcon.Key;

        Normal(file.Reopened()).Stream.Value.Should().Equal(before);

        var bare = With(new PdfTextAnnotation(), 17).Reopened();
        bare.Version = 20;
        _ = bare.Pages[0].Annotations[0];
        bare.Reopened().Pages[0].Annotations[0].Elements.ContainsKey("/AP").Should()
            .BeFalse("the file chose to leave the drawing to the viewer");
    }

    [Test]
    public void TheAppearanceFollowsTheAnnotationFromOneSaveToTheNext()
    {
        var note = new PdfTextAnnotation { Icon = PdfTextAnnotationIcon.Note };
        var document = With(note, 20);
        var first = Normal(document.Reopened()).Stream.Value;
        Normal(document.Reopened()).Stream.Value.Should().Equal(first);

        note.Icon = PdfTextAnnotationIcon.Key;
        var changed = Normal(document.Reopened()).Stream.Value;
        changed.Should().NotEqual(first);

        note.Rectangle = OnA4(new XRect(40, 40, 20, 20));
        Normal(document.Reopened()).Elements.GetRectangle("/BBox").Width.Should().BeApproximately(20, 0.001);
    }

    [Test]
    public void ADocumentBelowPdf20HasNeither()
    {
        var document = With(new PdfTextAnnotation(), 17);
        var font = StandardFont(document, "Helvetica");
        ShouldHaveNeither(document.Reopened());

        document.Version = 20;
        Saved.Bytes(document);
        document.Version = 17;
        ShouldHaveNeither(document.Reopened());
        font.Elements.Keys.Should().NotContain(Metrics);

        static void ShouldHaveNeither(PdfDocument reopened)
        {
            reopened.Pages[0].Annotations[0].Elements.ContainsKey("/AP").Should().BeFalse();
            Font(reopened).Elements.Keys.Should().BeEquivalentTo("/Type", "/Subtype", "/BaseFont", "/Encoding");
        }
    }

    [Test]
    public void ARolloverAppearanceTheCallerAddedIsKeptBelowPdf20()
    {
        var document = With(new PdfTextAnnotation(), 20);
        Saved.Bytes(document);
        var appearance = document.Pages[0].Annotations[0].Elements.GetDictionary("/AP");
        appearance.Elements["/R"] = appearance.Elements["/N"];

        document.Version = 17;

        document.Reopened().Pages[0].Annotations[0].Elements.GetDictionary("/AP").Elements.Keys
            .Should().BeEquivalentTo("/N", "/R");
    }

    [Test]
    public void AnEmptyRectangleNeedsNoAppearanceAndANarrowOneHasIt()
    {
        foreach (var make in OneOfEach())
        {
            var document = With(make(), 20);
            document.Pages[0].Annotations[0].Rectangle = new PdfRectangle(new XRect(40, 40, 0, 0));
            document.Reopened().Pages[0].Annotations[0].Elements.ContainsKey("/AP").Should().BeFalse();

            document.Pages[0].Annotations[0].Rectangle = new PdfRectangle(new XRect(40, 40, 0.25, 30));
            Normal(document.Reopened()).Elements.GetRectangle("/BBox").Width.Should().BeApproximately(1, 0.001);
        }
    }

    [Test]
    public void ARevisionHasTheAppearanceOfWhatItAddsAndNoOther()
    {
        var original = Saved.Bytes(With(new PdfTextAnnotation(), 17));
        var document = Saved.Open(original, PdfDocumentOpenMode.Append);
        document.Version = 20;
        document.Pages[0].Annotations.Add(new PdfRubberStampAnnotation { Rectangle = OnA4(Where) });
        StandardFont(document, "Helvetica");

        using var output = new System.IO.MemoryStream();
        document.SaveIncremental(output);

        var reopened = Saved.Open(output.ToArray());
        reopened.Pages[0].Annotations[0].Elements.ContainsKey("/AP").Should().BeFalse();
        reopened.Pages[0].Annotations[1].Elements.GetDictionary("/AP").Should().NotBeNull();
        Font(reopened).Elements.GetDictionary("/FontDescriptor").Should().NotBeNull();
    }

    [Test]
    public void AFullSaveOfADocumentOpenForAppendingCanBeRepeated()
    {
        var document = Saved.Open(Saved.Bytes(With(new PdfTextAnnotation(), 17)), PdfDocumentOpenMode.Append);
        document.Version = 20;
        document.Pages[0].Annotations.Add(new PdfRubberStampAnnotation { Rectangle = OnA4(Where) });
        StandardFont(document, "Helvetica");
        var count = document.Reopened().Internals.GetAllObjects().Length;

        document.Reopened().Internals.GetAllObjects().Length.Should().Be(count);
    }

    // Expected widths are read off the AFM files in tools/Core14MetricsGenerator/afm.
    [Test]
    [Arguments("Helvetica", 32, 255, 'A', 667, 0x80, 556)]
    [Arguments("Helvetica-Bold", 32, 255, 'A', 722, 0x95, 350)]
    [Arguments("Times-Roman", 32, 255, 'A', 722, 0xE9, 444)]
    [Arguments("Courier", 32, 255, 'i', 600, 0xA0, 600)]
    [Arguments("Symbol", 32, 254, 'a', 631, 0x22, 713)]
    [Arguments("ZapfDingbats", 32, 254, '!', 974, '4', 846)]
    public void AStandardFontHasItsPublishedWidths(string face, int first, int last, int code, int width,
        int otherCode, int otherWidth)
    {
        var document = new PdfDocument();
        document.AddPage();
        StandardFont(document, face);
        document.Version = 20;

        var font = Font(document.Reopened());

        font.Elements.GetInteger("/FirstChar").Should().Be(first);
        font.Elements.GetInteger("/LastChar").Should().Be(last);
        var widths = font.Elements.GetArray("/Widths");
        widths.Elements.Count.Should().Be(last - first + 1);
        widths.Elements.GetInteger(code - first).Should().Be(width);
        widths.Elements.GetInteger(otherCode - first).Should().Be(otherWidth);
        font.Elements.ContainsKey("/Encoding").Should().Be(face is not ("Symbol" or "ZapfDingbats"));
    }

    [Test]
    [Arguments("Helvetica", 32, 718, -207, 718, 88, 0.0)]
    [Arguments("Times-BoldItalic", 2 | 32 | 64, 683, -217, 669, 121, -15.0)]
    [Arguments("Courier", 1 | 2 | 32, 629, -157, 562, 51, 0.0)]
    [Arguments("ZapfDingbats", 4, 820, -143, null, 90, 0.0)]
    public void AStandardFontHasADescriptor(string face, int flags, int ascent, int descent, int? capHeight,
        int stem, double angle)
    {
        var document = new PdfDocument { Version = 20 };
        document.AddPage();
        StandardFont(document, face);

        var font = Font(document.Reopened());
        font.Elements.GetReference("/FontDescriptor").Should().NotBeNull("it has to be an indirect object");
        var descriptor = font.Elements.GetDictionary("/FontDescriptor").Elements;

        descriptor.GetName("/Type").Should().Be("/FontDescriptor");
        descriptor.GetName("/FontName").Should().Be("/" + face);
        descriptor.GetInteger("/Flags").Should().Be(flags);
        descriptor.GetInteger("/Ascent").Should().Be(ascent);
        descriptor.GetInteger("/Descent").Should().Be(descent);
        descriptor.ContainsKey("/CapHeight").Should().Be(capHeight != null);
        descriptor.GetInteger("/CapHeight").Should().Be(capHeight ?? 0);
        descriptor.GetInteger("/StemV").Should().Be(stem);
        descriptor.GetReal("/ItalicAngle").Should().BeApproximately(angle, 0.001);
        descriptor.GetRectangle("/FontBBox").Height.Should().BeGreaterThan(900);
    }

    [Test]
    public void TheWidthsFollowTheEncodingAndTheCallersOwnAreKept()
    {
        var document = new PdfDocument { Version = 20 };
        document.AddPage();
        var font = StandardFont(document, "Helvetica");
        Saved.Bytes(document);

        var encoding = new PdfDictionary(document);
        encoding.Elements.SetName("/BaseEncoding", "/WinAnsiEncoding");
        encoding.Elements["/Differences"] = new PdfArray(document, new global::PdfPinata.Pdf.PdfInteger('A'), new PdfName("/i"));
        font.Elements["/Encoding"] = encoding;
        Font(document.Reopened()).Elements.GetArray("/Widths").Elements.GetInteger('A' - 32).Should().Be(222);

        var own = new PdfArray(document, new global::PdfPinata.Pdf.PdfInteger(500));
        font.Elements["/Widths"] = own;
        Saved.Bytes(document);
        font.Elements["/Widths"].Should().BeSameAs(own);
    }

    [Test]
    public void AnEncodingThatNamesNoGlyphOfTheFaceStillSaves()
    {
        var document = new PdfDocument { Version = 20 };
        document.AddPage();
        var font = StandardFont(document, "Helvetica");
        var differences = new PdfArray(document, new global::PdfPinata.Pdf.PdfInteger(0));
        for (var code = 0; code < 256; code++)
            differences.Elements.Add(new PdfName("/.notdef"));
        var encoding = new PdfDictionary(document);
        encoding.Elements["/Differences"] = differences;
        font.Elements["/Encoding"] = encoding;

        var widths = Font(document.Reopened()).Elements.GetArray("/Widths");

        widths.Elements.Should().ContainSingle();
        widths.Elements.GetInteger(0).Should().Be(0);
    }

    [Test]
    public void ADescriptorOfTheCallersOwnLeavesTheWidths()
    {
        var document = new PdfDocument { Version = 20 };
        document.AddPage();
        var font = StandardFont(document, "Helvetica");
        Saved.Bytes(document);

        var own = new PdfDictionary(document);
        document.Internals.AddObject(own);
        font.Elements.SetReference("/FontDescriptor", own);
        Saved.Bytes(document);

        font.Elements.GetDictionary("/FontDescriptor").Should().BeSameAs(own);
        font.Elements.Keys.Should().Contain(["/FirstChar", "/LastChar", "/Widths"]);
    }

    [Test]
    public void AFontThatIsNotAStandardOneIsLeftAlone()
    {
        var document = new PdfDocument { Version = 20 };
        document.AddPage();
        StandardFont(document, "Comic Sans");

        Font(document.Reopened()).Elements.Keys.Should().NotContain(Metrics);
    }

    private static PdfDocument With(PdfAnnotation annotation, int version)
    {
        var document = new PdfDocument { Version = version };
        var page = document.AddPage();
        page.Size = PageSize.A4;
        annotation.Rectangle = OnA4(Where);
        page.Annotations.Add(annotation);
        return document;
    }

    private static PdfRectangle OnA4(XRect world) =>
        new(new XRect(world.X, 842 - world.Bottom, world.Width, world.Height));

    private static PdfDictionary Normal(PdfDocument document) =>
        document.Pages[0].Annotations[0].Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N");

    private static XForm Square(PdfDocument document)
    {
        var form = new XForm(document, new XSize(10, 10));
        using var gfx = XGraphics.FromForm(form);
        gfx.DrawRectangle(XBrushes.Green, 0, 0, 10, 10);
        return form;
    }

    private static PdfDictionary StandardFont(PdfDocument document, string face)
    {
        document.GetOrCreateAcroForm().AddStandardFont("F", face);
        return Font(document);
    }

    private static PdfDictionary Font(PdfDocument document) =>
        document.AcroForm.DefaultResources.Elements.GetDictionary("/Font").Elements.GetDictionary("/F");

    private static bool IsInk(IMagickColor<byte> c) => c is { R: < 245 } or { G: < 245 } or { B: < 245 };

    /// <summary>Which points of the place are dark.</summary>
    private static string Signature(IMagickImage<byte> image, XRect place)
    {
        var marks = new StringBuilder();
        for (var y = 0.5; y < place.Height; y++)
        {
            for (var x = 0.5; x < place.Width; x++)
            {
                var c = PageInk.At(image, place.X + x, place.Y + y);
                marks.Append(c.R + c.G + c.B < 380 ? '#' : '.');
            }
        }

        return marks.ToString();
    }
}
