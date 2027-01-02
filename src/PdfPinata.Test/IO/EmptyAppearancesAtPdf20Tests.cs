using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.AcroForms;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   PDF 2.0 requires an appearance of an annotation that shows nothing too: one that draws itself and
///   was asked for nothing, and a form field that is empty. The box a viewer draws from a widget's
///   <c>/MK</c> has to be in it, because an appearance is shown instead of that box.
/// </summary>
[Rasterizing]
public sealed class EmptyAppearancesAtPdf20Tests : IDisposable
{
    private static readonly XRect Where = new(40, 40, 120, 30);

    private readonly Rasterizations _rasterizations = new("EmptyAppearancesAtPdf20");

    public void Dispose() => _rasterizations.Dispose();

    public static IEnumerable<Func<PdfAnnotation>> AskedForNothing() =>
    [
        () => new PdfSquareAnnotation { BorderWidth = 0 }, () => new PdfCircleAnnotation { BorderWidth = 0 },
        () => new PdfLineAnnotation(), () => new PdfFreeTextAnnotation(), () => new PdfInkAnnotation(),
        () => new PdfPolygonAnnotation(), () => new PdfPolyLineAnnotation(),
        () => new PdfHighlightAnnotation(), () => new PdfUnderlineAnnotation()
    ];

    public static IEnumerable<Func<PdfDocument, PdfAcroField>> EmptyFields() =>
    [
        document => new PdfTextField(document), document => new PdfComboBoxField(document),
        document => new PdfListBoxField(document), document => new PdfPushButtonField(document),
        document => new PdfSignatureField(document)
    ];

    [Test, GoldenImage]
    [MethodDataSource(nameof(AskedForNothing))]
    public void AnAnnotationAskedForNothingHasAnAppearanceThatPaintsNothing(PdfAnnotation annotation)
    {
        var document = new PdfDocument { Version = 17 };
        var page = document.AddPage();
        page.Size = PageSize.A4;
        page.Annotations.Add(annotation);
        annotation.Elements.SetRectangle("/Rect", OnA4(Where));
        HasAppearance(document.Reopened()).Should().BeFalse();

        document.Version = 20;

        ShouldHaveANormalAppearance(document.Reopened());
        PageInk.Count(_rasterizations.FirstPageOf(document, "annotation"), IsInk).Should().Be(0);

        document.Version = 17;
        HasAppearance(document.Reopened()).Should().BeFalse();
    }

    [Test, GoldenImage]
    [MethodDataSource(nameof(EmptyFields))]
    public void AnEmptyFieldHasAnAppearanceThatPaintsNothing(Func<PdfDocument, PdfAcroField> make)
    {
        var document = With(make, out _, out _);
        HasAppearance(document.Reopened()).Should().BeFalse();

        document.Version = 20;

        ShouldHaveANormalAppearance(document.Reopened());
        PageInk.Count(_rasterizations.FirstPageOf(document, "field"), IsInk).Should().Be(0);

        document.Version = 17;
        HasAppearance(document.Reopened()).Should().BeFalse();
    }

    [Test, GoldenImage]
    [MethodDataSource(nameof(EmptyFields))]
    public void TheBoxAWidgetAsksForIsStillShown(Func<PdfDocument, PdfAcroField> make)
    {
        // Written on the widget, so that no kind of field has drawn it already.
        var document = With(make, out _, out var widget);
        widget.Elements["/MK"] = new PdfDictionary(document)
        {
            Elements = { ["/BG"] = Color(document, 1, 1, 0), ["/BC"] = Color(document, 0, 0, 1) }
        };
        var before = _rasterizations.FirstPageOf(document, "box-below");
        HasAppearance(document.Reopened()).Should().BeFalse();

        document.Version = 20;
        var after = _rasterizations.FirstPageOf(document, "box");

        ShouldHaveANormalAppearance(document.Reopened());
        foreach (var image in new[] { before, after })
        {
            PageInk.Count(image, Where, c => c is { R: > 200, G: > 200, B: < 60 }).Should().BeGreaterThan(3000);
            PageInk.Count(image, Where, PageInk.IsBlue).Should().BeGreaterThan(200);
        }
    }

    [Test, GoldenImage]
    [Arguments(false)]
    [Arguments(true)]
    public void AFieldFilledInAfterwardsShowsItsValue(bool reopened)
    {
        var document = With(owner => new PdfTextField(owner), out _, out _, 20);
        Saved.Bytes(document);
        if (reopened)
            document = document.Reopened();

        ((PdfTextField)document.AcroForm.Fields["field"]).Text = "MMMMMM";

        PageInk.Count(_rasterizations.FirstPageOf(document, "filled"), Where, IsInk).Should().BeGreaterThan(100);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void AFieldClearedAgainStillHasAnAppearance(bool reopened)
    {
        var document = With(owner => new PdfTextField(owner) { Text = "Value" }, out _, out _, 20);
        Saved.Bytes(document);
        if (reopened)
            document = document.Reopened();

        ((PdfTextField)document.AcroForm.Fields["field"]).Text = "";

        ShouldHaveANormalAppearance(document.Reopened());
    }

    [Test]
    public void TheEmptyAppearanceOfAFieldSaysWhereItsTextGoes()
    {
        var content = Content(With(owner => new PdfTextField(owner), out _, out _, 20));

        content.Should().MatchRegex(@"/Tx BMC\s+EMC");
    }

    [Test]
    public void TheBoxFollowsTheFieldFromOneSaveToTheNext()
    {
        var document = With(owner => new PdfPushButtonField(owner) { BackColor = XColors.Yellow }, out var field,
            out var widget, 20);
        var yellow = Content(document);
        Content(document).Should().Be(yellow);

        field.BackColor = XColors.Red;
        var red = Content(document);
        red.Should().NotBe(yellow);

        widget.Rectangle = OnA4(new XRect(40, 40, 60, 0.5));
        Content(document).Should().NotBe(red);

        widget.Rectangle = OnA4(new XRect(40, 40, 0, 0));
        HasAppearance(document.Reopened()).Should().BeFalse("an empty rectangle needs none");
    }

    public static IEnumerable<Func<PdfDocument, PdfAcroField>> DrawnByTheViewer() =>
    [
        document => new PdfCheckBoxField(document) { BackColor = XColors.Yellow },
        document => new PdfRadioButtonField(document),
        document => new PdfPushButtonField(document) { Caption = "Press" }
    ];

    [Test]
    [MethodDataSource(nameof(DrawnByTheViewer))]
    public void AFieldThatShowsMoreThanItsBoxIsLeftToTheViewer(Func<PdfDocument, PdfAcroField> make)
    {
        HasAppearance(With(make, out _, out _, 20).Reopened()).Should().BeFalse();
    }

    [Test]
    public void AButtonGivenACaptionAfterASaveIsLeftToTheViewerToo()
    {
        var document = With(owner => new PdfPushButtonField(owner), out var field, out _, 20);
        HasAppearance(document.Reopened()).Should().BeTrue();

        ((PdfPushButtonField)field).Caption = "Press";

        HasAppearance(document.Reopened()).Should().BeFalse("the empty one would hide the caption");
    }

    [Test]
    public void AValueThatHasNotBeenDrawnIsNotHidden()
    {
        // What a field is left as when there is no font to draw its value in.
        var document = With(owner => new PdfTextField(owner) { Text = "Value" }, out _, out var widget, 20);
        widget.Elements.Remove("/AP");

        HasAppearance(document.Reopened()).Should().BeFalse();
    }

    [Test]
    public void WhatAFileOrTheCallerHasIsKept()
    {
        var file = With(owner => new PdfTextField(owner), out _, out _).Reopened();
        file.Version = 20;
        _ = file.Pages[0].Annotations[0];
        HasAppearance(file.Reopened()).Should().BeFalse();

        var document = With(owner => new PdfPushButtonField(owner), out _, out var widget, 20);
        var form = new XForm(document, new XSize(10, 10));
        using (var gfx = XGraphics.FromForm(form))
            gfx.DrawRectangle(XBrushes.Green, 0, 0, 10, 10);
        widget.SetAppearance(form);
        var supplied = widget.Elements.GetDictionary("/AP").Elements["/N"];
        Saved.Bytes(document);
        widget.Elements.GetDictionary("/AP").Elements["/N"].Should().BeSameAs(supplied);
    }

    [Test]
    public void AGenericAnnotationIsLeftAsTheCallerMadeIt()
    {
        var document = new PdfDocument { Version = 20 };
        document.AddPage().Annotations.Add(new PdfGenericAnnotation("/Sound") { Rectangle = OnA4(Where) });

        HasAppearance(document.Reopened()).Should().BeFalse();
    }

    private static PdfDocument With(Func<PdfDocument, PdfAcroField> make, out PdfAcroField field,
        out PdfWidgetAnnotation widget, int version = 17)
    {
        var document = new PdfDocument { Version = version };
        var page = document.AddPage();
        page.Size = PageSize.A4;
        field = make(document);
        field.Name = "field";
        document.GetOrCreateAcroForm().Fields.Add(field);
        widget = field.AddWidget(page, OnA4(Where));
        return document;
    }

    private static PdfRectangle OnA4(XRect world) =>
        new(new XRect(world.X, 842 - world.Bottom, world.Width, world.Height));

    private static PdfArray Color(PdfDocument document, params double[] components) =>
        new(document, [..components.Select(component => new PdfReal(component))]);

    private static bool HasAppearance(PdfDocument document) =>
        document.Pages[0].Annotations[0].Elements.ContainsKey("/AP");

    private static void ShouldHaveANormalAppearance(PdfDocument document)
    {
        var normal = document.Pages[0].Annotations[0].Elements.GetDictionary("/AP")?.Elements.GetDictionary("/N");
        normal.Should().NotBeNull();
        normal.Elements.ContainsKey("/BBox").Should().BeTrue();
    }

    private static string Content(PdfDocument document)
    {
        var normal = document.Reopened().Pages[0].Annotations[0].Elements.GetDictionary("/AP").Elements.GetDictionary("/N");
        return System.Text.Encoding.Latin1.GetString(normal.Stream.UnfilteredValue);
    }

    private static bool IsInk(IMagickColor<byte> c) => c is { R: < 245 } or { G: < 245 } or { B: < 245 };
}
