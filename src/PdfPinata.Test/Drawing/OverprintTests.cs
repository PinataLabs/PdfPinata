using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Content;
using PdfPinata.Pdf.Content.Objects;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   What overprints: what an overprinting pen strokes and an overprinting brush fills, and nothing
///   drawn after them. An ExtGState changes only the entries it has, and /OP without /op sets both
///   (ISO 32000-1 Table 58), so a pen or brush that said nothing of overprint drew in what the last
///   one had left.
/// </summary>
/// <remarks>
///   Each test reads the paints of the saved page in order: "S" for a stroke and "f" for a fill, with
///   a "+" where overprint is in force for it. Read from the file, because Ghostscript shows
///   overprint only where it is asked to simulate it.
/// </remarks>
public class OverprintTests
{
    private static XPen Pen(bool overprint, int alpha = 255) =>
        new(XColor.FromArgb(alpha, 0, 0, 0), 2) { Overprint = overprint };

    private static XSolidBrush Brush(bool overprint, int alpha = 255) =>
        new(XColor.FromArgb(alpha, 0, 0, 0)) { Overprint = overprint };

    private static void Stroke(XGraphics gfx, bool overprint, int alpha = 255) =>
        gfx.DrawLine(Pen(overprint, alpha), 10, 10, 90, 10);

    private static void Fill(XGraphics gfx, bool overprint, int alpha = 255) =>
        gfx.DrawRectangle(Brush(overprint, alpha), 10, 10, 80, 20);

    private static readonly XRect Area = new(0, 0, 100, 100);

    private static void StrokeAndFill(XGraphics gfx)
    {
        Stroke(gfx, false);
        Fill(gfx, false);
    }

    [Test]
    [Arguments(255)]
    [Arguments(128)]
    public void AnOverprintingPenLeavesThePensAndBrushesAfterItAlone(int alphaAfter) =>
        PaintsOf((_, gfx) =>
        {
            Stroke(gfx, true);
            Stroke(gfx, false, alphaAfter);
            Fill(gfx, false, alphaAfter);
        }).Should().Equal("S+", "S", "f");

    [Test]
    [Arguments(255)]
    [Arguments(128)]
    public void AnOverprintingBrushLeavesThePensAndBrushesAfterItAlone(int alphaAfter) =>
        PaintsOf((_, gfx) =>
        {
            Fill(gfx, true);
            Stroke(gfx, false, alphaAfter);
            Fill(gfx, false, alphaAfter);
        }).Should().Equal("f+", "S", "f");

    [Test]
    public void AFillRightAfterAnOverprintingPenDoesNotOverprint() =>
        PaintsOf((_, gfx) =>
        {
            Fill(gfx, false);
            Stroke(gfx, true);
            Fill(gfx, false);
        }).Should().Equal("f", "S+", "f");

    [Test]
    public void AnOverprintingPenAndAnOverprintingBrushTakeTurns() =>
        PaintsOf((_, gfx) =>
        {
            Stroke(gfx, true);
            Fill(gfx, true);
            Stroke(gfx, true);
            Fill(gfx, true);
            Stroke(gfx, false);
            Fill(gfx, true);
            Stroke(gfx, true);
            Fill(gfx, true);
            Fill(gfx, false);
            Stroke(gfx, true);
        }).Should().Equal("S+", "f+", "S+", "f+", "S", "f+", "S+", "f+", "f", "S+");

    [Test]
    [Arguments(true, false, "S+")]
    [Arguments(false, true, "f+")]
    public void AShapeFilledAndStrokedAtOnceOverprintsInTheOneThatAsks(bool pen, bool brush, string asks)
    {
        string[] both = asks == "S+" ? ["f", "S+"] : ["f+", "S"];

        PaintsOf((_, gfx) =>
        {
            Fill(gfx, true);
            Stroke(gfx, true);
            gfx.DrawRectangle(Pen(pen), Brush(brush), 10, 10, 80, 20);
            gfx.DrawRectangle(Pen(false), Brush(false), 10, 10, 80, 20);
        }).Should().Equal(["f+", "S+", ..both, "f", "S"]);
    }

    [Test]
    public void TextOverprintsOnlyInThePenOrBrushThatAsks()
    {
        var font = new XFont("Arial", 20);

        PaintsOf((_, gfx) =>
        {
            Stroke(gfx, true);
            Show(null, Brush(false));
            Show(null, Brush(true));
            Show(null, Brush(false));
            Show(Pen(true), null);
            Show(Pen(true), Brush(false));
            Show(Pen(false), Brush(false));
            Show(null, Brush(false));
            return;

            void Show(XPen pen, XBrush brush) => gfx.DrawString("a", font, pen, brush, new XPoint(10, 40));
        }).Should().Equal("S+", "f", "f+", "f", "S+", "f", "S+", "f", "S", "f");
    }

    [Test]
    public void SimulatedBoldDoesNotTakeOverprintFromThePenBeforeIt()
    {
        var bold = new XFont(PinnedFontResolver.CffFamilyName, 20, XFontStyle.Bold);

        PaintsOf((_, gfx) =>
        {
            Stroke(gfx, true);
            gfx.DrawString("a", bold, Brush(false), new XPoint(10, 40));
        }).Should().Equal("S+", "f", "S");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AnImageAndAGradientDoNotOverprint(bool gradientFirst)
    {
        using var image = XImage.FromFile(Path.Combine("Assets", "lenna.png"));
        var gradient = new XLinearGradientBrush(Area, XColors.Red, XColors.Blue, XLinearGradientMode.Horizontal);

        PaintsOf((_, gfx) =>
        {
            Fill(gfx, true);
            if (gradientFirst)
                gfx.DrawRectangle(gradient, Area);
            else
                gfx.DrawImage(image, Area);
            Fill(gfx, true);
            Stroke(gfx, true);
            if (gradientFirst)
                gfx.DrawRectangle(gradient, Area);
            else
                gfx.DrawImage(image, Area);
        }).Should().Equal("f+", "f", "f+", "S+", "f");
    }

    [Test]
    public void RestorePutsBackWhatWasInForce() =>
        PaintsOf((_, gfx) =>
        {
            var outer = gfx.Save();
            Stroke(gfx, true);
            Fill(gfx, true);
            var inner = gfx.Save();
            StrokeAndFill(gfx);
            gfx.Restore(inner);
            Stroke(gfx, true);
            Fill(gfx, true);
            gfx.Restore(outer);
            StrokeAndFill(gfx);
        }).Should().Equal("S+", "f+", "S", "f", "S+", "f+", "S", "f");

    [Test]
    public void AFormDoesNotTakeOverprintFromWhereItIsDrawn() =>
        PaintsOf((document, gfx) =>
        {
            var inner = Form(document, StrokeAndFill);
            var outer = Form(document, form =>
            {
                StrokeAndFill(form);
                Stroke(form, true);
                form.DrawImage(inner, Area);
                Stroke(form, true);
            });

            Fill(gfx, true);
            Stroke(gfx, true);
            gfx.DrawImage(outer, Area);
            Stroke(gfx, true);
            Fill(gfx, true);
            gfx.DrawImage(inner, Area);
            StrokeAndFill(gfx);
        }).Should().Equal("f+", "S+", "S", "f", "S+", "S", "f", "S+", "S+", "f+", "S", "f", "S", "f");

    [Test]
    public void ATransparencyGroupOverprintsInWhatAsksInsideIt() =>
        PaintsOf((_, gfx) =>
        {
            Fill(gfx, true);
            Stroke(gfx, true);
            using (gfx.BeginTransparencyGroup(Area, 0.5))
            {
                StrokeAndFill(gfx);
                Stroke(gfx, true);
                Fill(gfx, true);
            }
            Stroke(gfx, true);
            StrokeAndFill(gfx);
        }).Should().Equal("f+", "S+", "S", "f", "S+", "f+", "S+", "S", "f");

    [Test]
    public void ASoftMaskAndWhatIsDrawnThroughItDoNotTakeOverprintFromBefore() =>
        PaintsOf((_, gfx) =>
        {
            XSoftMask mask;
            using (gfx.BeginSoftMask(Area, XSoftMaskKind.Luminosity, out mask))
                StrokeAndFill(gfx);

            Fill(gfx, true);
            Stroke(gfx, true);
            using (gfx.ApplySoftMask(mask))
                StrokeAndFill(gfx);
            StrokeAndFill(gfx);
        }).Should().Equal("f+", "S+", "S", "f", "S", "f", "S", "f");

    [Test]
    public void NothingIsWrittenOfOverprintWhereNothingAsksForIt()
    {
        using var saved = DocumentWith((document, gfx) =>
        {
            StrokeAndFill(gfx);
            Stroke(gfx, false, 128);
            Fill(gfx, false, 128);
            gfx.DrawImage(Form(document, StrokeAndFill), Area);
            using (gfx.BeginTransparencyGroup(Area, 0.5))
                StrokeAndFill(gfx);
        }).Reopened();

        var states = saved.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Where(dictionary => dictionary.Elements.GetName("/Type") == "/ExtGState").ToArray();

        states.Should().NotBeEmpty();
        states.SelectMany(state => state.Elements.Keys).Should().NotContain(["/OP", "/op", "/OPM"]);
    }

    private static XForm Form(PdfDocument document, Action<XGraphics> draw)
    {
        var form = new XForm(document, Area.Size);
        using var gfx = XGraphics.FromForm(form);
        draw(gfx);
        return form;
    }

    private static PdfDocument DocumentWith(Action<PdfDocument, XGraphics> draw)
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        draw(document, gfx);
        return document;
    }

    private static List<string> PaintsOf(Action<PdfDocument, XGraphics> draw)
    {
        using var saved = DocumentWith(draw).Reopened();
        var page = saved.Pages[0];
        var paints = new List<string>();
        Read(PageContent.Of(page), page.Elements.GetDictionary("/Resources"), new State(false, false, 0), paints);
        return paints;
    }

    private readonly record struct State(bool Strokes, bool Fills, int RenderingMode);

    /// <summary>
    ///   Follows overprint through a stream and the forms it draws. The group of a soft mask is read
    ///   in the state in force where the mask is set, which is how Ghostscript draws it.
    /// </summary>
    private static void Read(byte[] content, PdfDictionary resources, State state, List<string> paints)
    {
        var saved = new Stack<State>();
        foreach (var op in ContentReader.ReadContent(content).OfType<COperator>())
        {
            switch (op.OpCode.Name)
            {
                case "q": saved.Push(state); break;
                case "Q": state = saved.Pop(); break;
                case "Tr": state = state with { RenderingMode = ((CInteger)op.Operands[0]).Value }; break;
                case "gs": Apply(Resource("/ExtGState")); break;
                case "S" or "s": Paint(false, true); break;
                case "f" or "f*" or "F": Paint(true, false); break;
                case "B" or "B*" or "b" or "b*": Paint(true, true); break;
                case "Tj" or "TJ": Paint(state.RenderingMode is 0 or 2, state.RenderingMode is 1 or 2); break;
                case "Do":
                    var drawn = Resource("/XObject");
                    if (drawn.Elements.GetName("/Subtype") == "/Form")
                        ReadForm(drawn);
                    else
                        Paint(true, false);
                    break;
            }
            continue;

            PdfDictionary Resource(string category) => resources.Elements.GetDictionary(category)
                .Elements.GetDictionary(((CName)op.Operands[0]).Name);
        }
        return;

        void Paint(bool fills, bool strokes)
        {
            if (fills)
                paints.Add(state.Fills ? "f+" : "f");
            if (strokes)
                paints.Add(state.Strokes ? "S+" : "S");
        }

        void ReadForm(PdfDictionary form) =>
            Read(form.Stream.UnfilteredValue, form.Elements.GetDictionary("/Resources"), state, paints);

        void Apply(PdfDictionary extGState)
        {
            var entries = extGState.Elements;
            if (entries.ContainsKey("/OP"))
                state = state with { Strokes = entries.GetBoolean("/OP"), Fills = entries.GetBoolean("/OP") };
            if (entries.ContainsKey("/op"))
                state = state with { Fills = entries.GetBoolean("/op") };

            if (entries.GetDictionary("/SMask")?.Elements.GetDictionary("/G") is { } group)
                ReadForm(group);
        }
    }
}
