using System;
using System.IO;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   The text state a form is drawn in. A form XObject inherits it from where the form is drawn
///   (ISO 32000-1 8.10.1), and its content takes every parameter of it to be at the default, so text
///   in a form came out bold, spaced or raised as the text before it on the page had been.
/// </summary>
[Rasterizing]
public sealed class FormTextStateTests : IDisposable
{
    private const string Plain = "plain";
    private const string SimulatedBold = "simulated bold";
    private const string Stroked = "stroked";
    private const string CharacterSpacing = "character spacing";
    private const string WordSpacing = "word spacing";
    private const string HorizontalScaling = "horizontal scaling";
    private const string TextRise = "text rise";

    private readonly Rasterizations _rasterized = new("Out/FormTextState");

    public void Dispose() => _rasterized.Dispose();

    /// <summary>Where the form is drawn, in world space.</summary>
    private static readonly XRect FormArea = new(20, 100, 400, 100);

    /// <summary>Where the page shows text after the form, in world space.</summary>
    private static readonly XRect AfterArea = new(0, 220, 595, 100);

    // Tw speaks for a WinAnsi font alone.
    private static XFont FontOf(XFontStyle style) =>
        new(PinnedFontResolver.CffFamilyName, 30, style, XPdfFontOptions.WinAnsiDefault);

    private static void DrawText(XGraphics gfx, string kind, double y, XBrush brush = null)
    {
        var format = new XStringFormat();
        var font = FontOf(kind == SimulatedBold ? XFontStyle.Bold : XFontStyle.Regular);
        var pen = kind == Stroked ? new XPen(XColors.Black, 1) : null;
        switch (kind)
        {
            case CharacterSpacing: format.CharacterSpacing = 5; break;
            case WordSpacing: format.WordSpacing = 20; break;
            case HorizontalScaling: format.HorizontalScaling = 150; break;
            case TextRise: format.TextRise = 10; break;
        }

        gfx.DrawString("A b c", font, pen, brush ?? XBrushes.Black, new XPoint(20, y), format);
    }

    private static XForm AForm(PdfDocument document, Action<XGraphics> draw)
    {
        var form = new XForm(document, FormArea.Size);
        using var gfx = XGraphics.FromForm(form);
        draw(gfx);
        return form;
    }

    private static XForm AFormWithText(PdfDocument document) =>
        AForm(document, gfx => DrawText(gfx, Plain, 60));

    private static XPdfForm AnImportedPageWithText()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(FormArea.Width);
        page.Height = XUnit.FromPoint(FormArea.Height);
        using (var gfx = XGraphics.FromPdfPage(page))
            DrawText(gfx, Plain, 60);

        var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        return XPdfForm.FromStream(stream);
    }

    /// <summary>A page with text of a kind, what <paramref name="draw"/> draws, and the text again.</summary>
    private static PdfDocument TextAround(string kind, Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        DrawText(gfx, kind, 60);
        draw(document, gfx);
        DrawText(gfx, kind, 270);
        return document;
    }

    private void DrawsTheSameAfterAnyText(string kind, Action<PdfDocument, XGraphics> draw)
    {
        var expected = _rasterized.FirstPageOf(TextAround(Plain, draw), "after_plain");
        var actual = _rasterized.FirstPageOf(TextAround(kind, draw), "after_" + kind.Replace(' ', '_'));

        Count(expected, FormArea, IsDark).Should().BePositive("there is text in the form to compare");
        PixelsThatDiffer(expected, actual, FormArea).Should().Be(0);
    }

    private static bool IsDark(IMagickColor<byte> c) => c.R < 128;

    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(Stroked)]
    [Arguments(CharacterSpacing)]
    [Arguments(WordSpacing)]
    [Arguments(HorizontalScaling)]
    [Arguments(TextRise)]
    public void TextInAFormLooksAsItDoesAfterPlainText(string kind) =>
        DrawsTheSameAfterAnyText(kind, (document, gfx) => gfx.DrawImage(AFormWithText(document), FormArea));

    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(CharacterSpacing)]
    [Arguments(WordSpacing)]
    [Arguments(TextRise)]
    public void TextOnAnImportedPageLooksAsItDoesAfterPlainText(string kind)
    {
        using var imported = AnImportedPageWithText();
        DrawsTheSameAfterAnyText(kind, (_, gfx) => gfx.DrawImage(imported, FormArea));
    }

    // Obsolete, but FromPdfPage still reaches it, and its horizontal scaling was left as it was.
    #pragma warning disable CS0618
    [Test, GoldenImage]
    public void TextOnAnImportedPageOnAnUpwardsPageLooksAsItDoesAfterPlainText()
    {
        using var imported = AnImportedPageWithText();
        var expected = _rasterized.FirstPageOf(Upwards(Plain), "upwards_after_plain");
        var actual = _rasterized.FirstPageOf(Upwards(HorizontalScaling), "upwards_after_scaled");

        var area = new XRect(FormArea.X, 442, FormArea.Width, FormArea.Height);
        Count(expected, area, IsDark).Should().BePositive("there is text in the form to compare");
        PixelsThatDiffer(expected, actual, area).Should().Be(0);

        PdfDocument Upwards(string kind)
        {
            var document = new PdfDocument();
            using var gfx = XGraphics.FromPdfPage(document.AddPage(), XPageDirection.Upwards);
            DrawText(gfx, kind, 60);
            gfx.DrawImage(imported, FormArea.X, 400, FormArea.Width, FormArea.Height);
            return document;
        }
    }
    #pragma warning restore CS0618

    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(CharacterSpacing)]
    public void TextInAFormInAFormLooksAsItDoesAfterPlainText(string kind) =>
        DrawsTheSameAfterAnyText(kind, (document, gfx) =>
        {
            var inner = AFormWithText(document);
            gfx.DrawImage(AForm(document, outer => outer.DrawImage(inner, 0, 0)), FormArea);
        });

    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(CharacterSpacing)]
    public void AFormDrawnAfterTextInTheFormAroundItLooksAsItDoesAfterPlainText(string kind)
    {
        var expected = _rasterized.FirstPageOf(Nested(Plain), "nested_after_plain");
        var actual = _rasterized.FirstPageOf(Nested(kind), "nested_after_" + kind.Replace(' ', '_'));

        Count(expected, FormArea, IsDark).Should().BePositive("there is text in the form to compare");
        PixelsThatDiffer(expected, actual, FormArea).Should().Be(0);

        static PdfDocument Nested(string kind)
        {
            var document = new PdfDocument();
            var inner = AFormWithText(document);
            var outer = new XForm(document, new XSize(595, 842));
            using (var gfx = XGraphics.FromForm(outer))
            {
                DrawText(gfx, kind, 60);
                gfx.DrawImage(inner, FormArea);
            }

            using var page = XGraphics.FromPdfPage(document.AddPage());
            page.DrawImage(outer, 0, 0);
            return document;
        }
    }

    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(CharacterSpacing)]
    public void AFormInATransparencyGroupLooksAsItDoesAfterPlainText(string kind) =>
        DrawsTheSameAfterAnyText(kind, (document, gfx) =>
        {
            var form = AFormWithText(document);
            using (gfx.BeginTransparencyGroup(FormArea, 1))
                gfx.DrawImage(form, FormArea);
        });

    // A mask is drawn in the state in force where it is applied, which its recording cannot know.
    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(CharacterSpacing)]
    public void AFormInASoftMaskLooksAsItDoesAfterPlainText(string kind) =>
        DrawsTheSameAfterAnyText(kind, (document, gfx) =>
        {
            var form = AForm(document, inForm => DrawText(inForm, Plain, 60, XBrushes.White));
            XSoftMask mask;
            using (gfx.BeginSoftMask(FormArea, XSoftMaskKind.Luminosity, out mask))
                gfx.DrawImage(form, FormArea);

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Black, FormArea);
        });

    [Test, GoldenImage]
    [Arguments(SimulatedBold)]
    [Arguments(Stroked)]
    [Arguments(CharacterSpacing)]
    [Arguments(WordSpacing)]
    [Arguments(HorizontalScaling)]
    [Arguments(TextRise)]
    public void TextOnThePageAfterAFormLooksAsItDoesWithNoForm(string kind)
    {
        var expected = _rasterized.FirstPageOf(TextAround(kind, (_, _) => { }), "no_form");
        var actual = _rasterized.FirstPageOf(
            TextAround(kind, (document, gfx) => gfx.DrawImage(AFormWithText(document), FormArea)), "with_form");

        Count(expected, AfterArea, IsDark).Should().BePositive("there is text after the form to compare");
        PixelsThatDiffer(expected, actual, AfterArea).Should().Be(0);
    }

    [Test]
    public void AFormAfterPlainTextIsDrawnWithTheBytesItAlwaysWas() =>
        ContentAround(Plain).Should().MatchRegex(@"q [^Q]* cm 100 Tz /[A-Za-z0-9]+ Do Q\n");

    [Test]
    [Arguments(Stroked, "0 Tr")]
    [Arguments(CharacterSpacing, "0 Tc")]
    [Arguments(WordSpacing, "0 Tw")]
    [Arguments(TextRise, "0 Ts")]
    public void OnlyWhatTheTextChangedIsPutBack(string kind, string operators) =>
        ContentAround(kind).Should().MatchRegex($@"q [^Q]* cm 100 Tz {operators} /[A-Za-z0-9]+ Do Q\n");

    private static string ContentAround(string kind) =>
        DrawnText.ContentOf(TextAround(kind, (document, gfx) =>
            gfx.DrawImage(AFormWithText(document), FormArea)).Pages[0]);
}
