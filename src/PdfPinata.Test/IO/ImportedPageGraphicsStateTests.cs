using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.PageInk;

namespace PdfPinata.Test.IO;

/// <summary>
///   The line style, opacity and overprint an imported page is drawn in. A form XObject inherits them
///   from where it is drawn (ISO 32000-1 8.10.1), and a page's own content takes them to be what a
///   page starts with, so it came out dashed, wide or faint as the line before it had been.
/// </summary>
[Rasterizing]
public sealed class ImportedPageGraphicsStateTests : IDisposable
{
    private const string Nothing = "nothing";
    private const string Plain = "plain";
    private const string Wide = "wide";
    private const string Dashed = "dashed";
    private const string RoundEnds = "round ends";
    private const string RoundCorners = "round corners";
    private const string CutCorners = "cut corners";
    private const string Translucent = "translucent";
    private const string Everything = "everything";

    private readonly Rasterizations _rasterized = new("Out/ImportedPageGraphicsState");

    public void Dispose() => _rasterized.Dispose();

    private static readonly XRect A4 = new(0, 0, 595, 842);

    /// <summary>Where the imported page strokes, in world space. Nothing else draws there.</summary>
    private static readonly XRect ImportedArea = new(50, 100, 500, 250);

    /// <summary>The middle of one arm of the sharp corner the imported page strokes, in world space.</summary>
    private static readonly XPoint OnTheCorner = new(250, 842 - 570);

    /// <summary>Where the caller strokes after the imported page, in world space.</summary>
    private static readonly XRect CallerAfter = new(50, 400, 500, 100);

    private static XPen PenOf(string kind)
    {
        var pen = new XPen(XColors.Black, 1);
        if (kind is Wide or Everything)
            pen.Width = 12;
        if (kind is Dashed or Everything)
            pen.DashStyle = XDashStyle.Dash;
        if (kind is RoundEnds or Everything)
            pen.LineCap = XLineCap.Round;
        if (kind == RoundCorners)
            pen.LineJoin = XLineJoin.Round;
        if (kind is CutCorners or Everything)
            pen.MiterLimit = 1.5;
        if (kind is Translucent or Everything)
            pen.Color = XColor.FromArgb(128, 0, 0, 0);
        return pen;
    }

    private static void Stroke(XGraphics gfx, string kind, double y)
    {
        if (kind != Nothing)
            gfx.DrawLines(PenOf(kind), [new XPoint(60, y), new XPoint(300, y), new XPoint(80, y + 40)]);
    }

    /// <summary>
    ///   An A4 page that strokes a line with no graphics state operator at all, and a sharp corner
    ///   with a width and no more, heavy enough to show its ends, its join and any dashes.
    /// </summary>
    private static XPdfForm AnImportedPage()
    {
        var document = new PdfDocument();
        document.AddPage().Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(
            "100 700 m 450 700 l S\n12 w 100 550 m 400 590 l 100 630 l S\n"));

        var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        return XPdfForm.FromStream(stream);
    }

    /// <summary>A page with a stroke of a kind, what <paramref name="draw"/> draws, and the stroke again.</summary>
    private static PdfDocument StrokesAround(string kind, Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        Stroke(gfx, kind, 40);
        draw(document, gfx);
        Stroke(gfx, kind, 430);
        return document;
    }

    private void DrawsTheSameAfterAStroke(string kind, Action<PdfDocument, XGraphics> draw)
    {
        var expected = _rasterized.FirstPageOf(StrokesAround(Nothing, draw), "drawn_first");
        var actual = _rasterized.FirstPageOf(StrokesAround(kind, draw), "after_" + kind.Replace(' ', '_'));

        IsInk(At(expected, OnTheCorner.X, OnTheCorner.Y)).Should().BeTrue("the imported page strokes there");
        _rasterized.Compare(expected, actual,
            () => PixelsThatDiffer(expected, actual, ImportedArea).Should().Be(0));
    }

    private static bool IsInk(IMagickColor<byte> c) => c.R < 250;

    [Test, GoldenImage]
    [Arguments(Wide)]
    [Arguments(Dashed)]
    [Arguments(RoundEnds)]
    [Arguments(RoundCorners)]
    [Arguments(CutCorners)]
    [Arguments(Translucent)]
    [Arguments(Everything)]
    public void AnImportedPageLooksAsItDoesDrawnFirst(string kind)
    {
        using var imported = AnImportedPage();
        DrawsTheSameAfterAStroke(kind, (_, gfx) => gfx.DrawImage(imported, A4));
    }

    // The form is drawn in the state of the page, which its recording cannot know.
    [Test, GoldenImage]
    public void AnImportedPageInAFormLooksAsItDoesDrawnFirst()
    {
        using var imported = AnImportedPage();
        DrawsTheSameAfterAStroke(Everything, (document, gfx) =>
        {
            var form = new XForm(document, A4.Size);
            using (var inForm = XGraphics.FromForm(form))
                inForm.DrawImage(imported, A4);
            gfx.DrawImage(form, 0, 0);
        });
    }

    [Test, GoldenImage]
    public void AnImportedPageInASoftMaskLooksAsItDoesDrawnFirst()
    {
        using var imported = AnImportedPage();
        DrawsTheSameAfterAStroke(Everything, (_, gfx) =>
        {
            XSoftMask mask;
            using (gfx.BeginSoftMask(A4, XSoftMaskKind.Alpha, out mask))
                gfx.DrawImage(imported, A4);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Black, ImportedArea);
        });
    }

    [Test, GoldenImage]
    public void TheOpacityOfAGroupRoundAnImportedPageIsKept()
    {
        using var imported = AnImportedPage();
        DrawsTheSameAfterAStroke(Everything, Faded);

        var page = _rasterized.FirstPageOf(StrokesAround(Everything, Faded), "faded");
        ((int)At(page, OnTheCorner.X, OnTheCorner.Y).R).Should().BeInRange(120, 135, "the page is painted at half opacity");

        void Faded(PdfDocument _, XGraphics gfx)
        {
            using (gfx.BeginTransparencyGroup(A4, 0.5))
                gfx.DrawImage(imported, A4);
        }
    }

    [Test, GoldenImage]
    public void TheBlendModeSetForAnImportedPageIsKept()
    {
        using var imported = AnImportedPage();
        var page = _rasterized.FirstPageOf(StrokesAround(Everything, (_, gfx) =>
        {
            // Bare paper is not a backdrop to blend with: the page is a group of its own.
            gfx.DrawRectangle(XBrushes.White, ImportedArea);
            gfx.BlendMode = XBlendMode.Screen;
            gfx.DrawImage(imported, A4);
        }), "screen");

        Count(page, ImportedArea, IsInk).Should().Be(0, "black screened over white is white");
    }

    [Test, GoldenImage]
    [Arguments(Dashed)]
    [Arguments(Everything)]
    public void WhatIsStrokedAfterAnImportedPageLooksAsItDoesWithoutOne(string kind)
    {
        using var imported = AnImportedPage();
        var expected = _rasterized.FirstPageOf(StrokesAround(kind, (_, _) => { }), "no_import");
        var actual = _rasterized.FirstPageOf(
            StrokesAround(kind, (_, gfx) => gfx.DrawImage(imported, A4)), "with_import");

        Count(expected, CallerAfter, IsInk).Should().BePositive("the caller strokes there");
        PixelsThatDiffer(expected, actual, CallerAfter).Should().Be(0);
    }

    [Test]
    [Arguments(Nothing)]
    [Arguments(Plain)]
    public void AnImportedPageIsDrawnWithTheBytesItAlwaysWasWhereNothingWasChanged(string kind) =>
        ContentAround(kind).Should().MatchRegex(@"q [^Q]* cm 0 g 0 G 100 Tz /[A-Za-z0-9]+ Do Q\n");

    [Test]
    [Arguments(Wide, "1 w")]
    [Arguments(Dashed, @"\[\] 0 d")]
    [Arguments(RoundEnds, "0 J")]
    [Arguments(RoundCorners, "0 j")]
    [Arguments(CutCorners, "10 M")]
    [Arguments(Translucent, "/GS[0-9]+ gs")]
    public void OnlyWhatTheStrokeChangedIsPutBack(string kind, string operators) =>
        ContentAround(kind).Should().MatchRegex($@"q [^Q]* cm 0 g 0 G {operators} 100 Tz /[A-Za-z0-9]+ Do Q\n");

    private static string ContentAround(string kind)
    {
        using var imported = AnImportedPage();
        return DrawnText.ContentOf(StrokesAround(kind, (_, gfx) => gfx.DrawImage(imported, A4)).Pages[0]);
    }

    // Read from the file, because Ghostscript shows overprint only where it is asked to simulate it.
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void OverprintIsSwitchedOffForAnImportedPage(bool forStrokes)
    {
        using var imported = AnImportedPage();
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            if (forStrokes)
                gfx.DrawLine(new XPen(XColors.Black, 1) { Overprint = true }, 0, 0, 10, 10);
            else
                gfx.DrawRectangle(new XSolidBrush(XColors.Black) { Overprint = true }, 0, 0, 10, 10);

            // A paint that does not overprint leaves it in force all the same.
            gfx.DrawLine(XPens.Black, 0, 20, 10, 20);
            gfx.DrawImage(imported, A4);
        }

        using var stream = new MemoryStream();
        document.Save(stream, false);
        stream.Position = 0;
        var page = Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.ReadOnly).Pages[0];
        var content = DrawnText.ContentOf(page);
        var drawing = content[..content.IndexOf(" Do Q", StringComparison.Ordinal)];
        var last = drawing.Split(' ', '\n').Last(word => word.StartsWith("/GS", StringComparison.Ordinal));

        var state = page.Elements.GetDictionary("/Resources").Elements.GetDictionary("/ExtGState")
            .Elements.GetDictionary(last);
        state.Elements.Keys.Should().Contain(["/OP", "/op", "/OPM"]);
        state.Elements.GetBoolean("/OP").Should().BeFalse();
        state.Elements.GetBoolean("/op").Should().BeFalse();
        state.Elements.GetInteger("/OPM").Should().Be(0);
    }
}
