using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   Which of an element's marked-content sequences on a page carries its <c>/ActualText</c>: the
///   first that paints something, or the first of all where none does. Every other one says
///   <c>/ActualText ()</c>, so that the text is read once.
/// </summary>
public class ActualTextPlacementTests
{
    private const string Whole = "WHOLE";

    private static readonly XRect Bounds = new(0, 0, 400, 400);

    [Test]
    public void TheTextIsReadOnceWhereANestedScopeOpensBeforeTheElementDrawsAnything()
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            {
                Nested(gfx);
                Say(gfx, "le", 40);
            }
        });

        Words(saved).Should().BeEquivalentTo("x", Whole);
        TextsCarriedOnThePage(saved).Should().Equal("", Whole);
        WordOf(saved).Elements.GetString("/ActualText").Should().Be(Whole, "the tree says it as well");
        KidsOf(WordOf(saved)).Should().Be("0 /Span 2", "the sequence that holds nothing keeps its content item");
    }

    [Test]
    [Arguments("nothing")]
    [Arguments("transform")]
    [Arguments("save")]
    [Arguments("clip")]
    [Arguments("empty group")]
    [Arguments("group of state")]
    [Arguments("recorded mask")]
    [Arguments("hidden by a mask")]
    [Arguments("empty artifact")]
    [Arguments("comment")]
    public void TheTextGoesWithTheGlyphsInAGroup(string before)
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            {
                OnlyState(gfx, before);
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                {
                    Say(gfx, "who", 20, 100);
                    Nested(gfx, 20, 120);
                    Say(gfx, "le", 20, 140);
                }
            }
        });

        Words(saved).Should().Equal(Whole, "x");
    }

    [Test]
    public void TheTextGoesWithTheGlyphsInAGroupInAGroupThatHoldsOnlyATransform()
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                gfx.TranslateTransform(5, 5);
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                {
                    Say(gfx, "who", 20, 100);
                    Nested(gfx, 20, 120);
                    Say(gfx, "le", 20, 140);
                }
            }
        });

        Words(saved).Should().Equal(Whole, "x");
    }

    [Test]
    [Arguments("nothing")]
    [Arguments("transform")]
    [Arguments("save")]
    [Arguments("clip")]
    [Arguments("empty group")]
    [Arguments("group of state")]
    [Arguments("recorded mask")]
    [Arguments("hidden by a mask")]
    [Arguments("empty artifact")]
    [Arguments("comment")]
    public void ASequenceOfOnlyStateOperatorsDoesNotCarryTheText(string state)
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            {
                OnlyState(gfx, state);
                Nested(gfx);
                Say(gfx, "le", 40);
            }
        });

        Words(saved).Should().BeEquivalentTo("x", Whole);
        TextsCarriedOnThePage(saved).Should().Equal("", Whole);
    }

    // The group is a finished stream by the time the page shows which sequence carries the text.
    [Test]
    public void TheTextPassesOverASequenceOfOnlyStateOperatorsInAGroup()
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            {
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                {
                    gfx.Save();
                    Nested(gfx, 20, 120);
                }

                Say(gfx, "whole", 20, 140);
            }
        });

        Words(saved).Should().Equal("x", Whole);
        TextsCarriedIn(FormContentOf(saved)).Should().Equal("");
        TextsCarriedOnThePage(saved).Should().Equal(Whole);
    }

    [Test]
    [Arguments("text")]
    [Arguments("outlined text")]
    [Arguments("line")]
    [Arguments("curve")]
    [Arguments("stroked rectangle")]
    [Arguments("filled rectangle")]
    [Arguments("filled and stroked rectangle")]
    [Arguments("path")]
    [Arguments("gradient")]
    [Arguments("translucent gradient and outline")]
    [Arguments("image")]
    [Arguments("part of an image")]
    [Arguments("form")]
    [Arguments("group")]
    [Arguments("masked")]
    public void TheFirstSequenceCarriesTheTextWhateverItPaints(string mark)
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            {
                PaintOne(gfx, mark);
                Nested(gfx);
                Say(gfx, "le", 40);
            }
        });

        TextsCarriedOnThePage(saved).Should().Equal(Whole, "");
    }

    [Test]
    [Arguments("line")]
    [Arguments("gradient")]
    [Arguments("image")]
    [Arguments("form")]
    [Arguments("group")]
    public void ASequenceThatPaintsNoTextTakesItFromOneThatPaintsNothing(string mark)
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
            {
                gfx.Save();
                Nested(gfx);
                PaintOne(gfx, mark);
                Nested(gfx);
                Say(gfx, "le", 40);
            }
        });

        TextsCarriedOnThePage(saved).Should().Equal("", Whole, "");
    }

    [Test]
    public void AWordBrokenAcrossTwoLinesIsReadOnce()
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginMarkedContent(word))
                Say(gfx, "who-", 20, 100);
            using (gfx.BeginMarkedContent(word))
                Say(gfx, "le", 20, 120);
        });

        Words(saved).Should().Equal(Whole);
        TextsCarriedOnThePage(saved).Should().Equal(Whole, "");
    }

    [Test]
    public void AnElementThatPaintsNothingKeepsItsTextOnItsFirstSequence()
    {
        var saved = Drawn((gfx, word) =>
        {
            var other = word.Owner.Structure.CreateElement(PdfTag.Span);
            other.ActualText = "another";

            foreach (var element in new[] { word, other, word, other })
            {
                using (gfx.BeginMarkedContent(element))
                    OnlyState(gfx, "clip");
            }
        });

        TextsCarriedOnThePage(saved).Should().Equal(Whole, "another", "", "");
    }

    [Test]
    public void AnElementThatPaintsNothingInAGroupKeepsItsTextThere()
    {
        var saved = Drawn((gfx, word) =>
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                using (gfx.BeginMarkedContent(word))
                    gfx.Save();
                Nested(gfx);
            }
        });

        TextsCarriedIn(FormContentOf(saved)).Should().Equal(Whole);
        Words(saved).Should().Equal("x");
    }

    // The artifact begins after the word's first sequence and is still open when that gives its text
    // up, so where the artifact began moves. It has to end outside the span all the same.
    [Test]
    public void WhatIsLeftOpenStillEndsInsideWhatItBeganInWhenTheTextHasMoved()
    {
        var saved = Drawn((gfx, word) =>
        {
            word.ActualText = new string('w', 40);
            gfx.BeginMarkedContent(word);
            gfx.BeginArtifact();
            gfx.Save();
            gfx.BeginMarkedContent(PdfTag.Span);
            Say(gfx, "x", 20);
        });

        // The span, the Save in the artifact, the artifact.
        Encoding.Latin1.GetString(PageContent.Of(saved.Pages[0])).Should().Contain("ET\nEMC\nQ\nQ\nEMC\n");
    }

    private static void OnlyState(XGraphics gfx, string state)
    {
        switch (state)
        {
            case "nothing":
                break;
            case "transform":
                gfx.TranslateTransform(5, 5);
                break;
            case "save":
                gfx.Save();
                break;
            case "clip":
                gfx.IntersectClip(Bounds);
                break;
            case "empty group":
                gfx.BeginTransparencyGroup(Bounds, 0.5).Dispose();
                break;
            case "group of state":
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                    gfx.Save();
                break;
            case "recorded mask":
                RecordMask(gfx);
                break;
            case "hidden by a mask":
                XSoftMask mask;
                using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out mask))
                {
                }

                using (gfx.ApplySoftMask(mask))
                    Say(gfx, "hidden", 20);
                break;
            case "empty artifact":
                gfx.BeginArtifact().Dispose();
                break;
            case "comment":
                gfx.WriteComment("a comment");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, null);
        }
    }

    private static void PaintOne(XGraphics gfx, string mark)
    {
        var area = new XRect(20, 200, 40, 40);
        switch (mark)
        {
            case "text":
                Say(gfx, "who", 20);
                break;
            case "outlined text":
                gfx.DrawString("who", Font, XPens.Black, null, new XPoint(20, 200), XStringFormats.Default);
                break;
            case "line":
                gfx.DrawLine(XPens.Black, 20, 200, 60, 200);
                break;
            case "curve":
                gfx.DrawBezier(XPens.Black, 20, 200, 30, 210, 40, 190, 60, 200);
                break;
            case "stroked rectangle":
                gfx.DrawRectangle(XPens.Black, area);
                break;
            case "filled rectangle":
                gfx.DrawRectangle(XBrushes.Red, area);
                break;
            case "filled and stroked rectangle":
                gfx.DrawRectangle(XPens.Black, XBrushes.Red, area);
                break;
            case "path":
                gfx.DrawEllipse(XBrushes.Red, area);
                break;
            case "gradient":
                gfx.DrawRectangle(new XLinearGradientBrush(area.TopLeft, area.BottomRight, XColors.Red, XColors.Blue), area);
                break;
            case "translucent gradient and outline":
                gfx.DrawRectangle(XPens.Black,
                    new XLinearGradientBrush(area.TopLeft, area.BottomRight, XColor.FromArgb(90, XColors.Red), XColors.Blue), area);
                break;
            case "image":
                using (var image = XImage.FromFile(ImagePath))
                    gfx.DrawImage(image, area);
                break;
            case "part of an image":
                using (var image = XImage.FromFile(ImagePath))
                    gfx.DrawImage(image, area, new XRect(0, 0, 10, 10), XGraphicsUnit.Point);
                break;
            case "form":
                var form = new XForm(gfx.PdfPage.Owner, area.Size);
                using (var inner = XGraphics.FromForm(form))
                    inner.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
                gfx.DrawImage(form, area.X, area.Y);
                break;
            case "group":
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                    gfx.DrawRectangle(XBrushes.Red, area);
                break;
            case "masked":
                using (gfx.ApplySoftMask(RecordMask(gfx)))
                    gfx.DrawRectangle(XBrushes.Red, area);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mark), mark, null);
        }
    }

    private static string ImagePath => Path.Combine("Assets", "lenna.png");

    private static XFont Font => new("Arial", 12);

    private static XSoftMask RecordMask(XGraphics gfx)
    {
        using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out var mask))
        {
            gfx.DrawRectangle(XBrushes.White, Bounds);
            return mask;
        }
    }

    private static void Nested(XGraphics gfx, double x = 20, double y = 40)
    {
        using (gfx.BeginMarkedContent(PdfTag.Span))
            Say(gfx, "x", x, y);
    }

    private static void Say(XGraphics gfx, string text, double x, double y = 40) =>
        gfx.DrawString(text, Font, XBrushes.Black, x, y);

    /// <summary>
    ///   A document of one page that <paramref name="draw"/> draws on, given a <c>Span</c> that
    ///   stands for <see cref="Whole"/>, saved and read back.
    /// </summary>
    private static PdfDocument Drawn(Action<XGraphics, PdfStructureElement> draw)
    {
        var document = new PdfDocument();
        var word = document.Structure.CreateElement(PdfTag.Span);
        word.ActualText = Whole;
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            draw(gfx, word);

        return document.Reopened();
    }

    private static string[] Words(PdfDocument document) =>
        PdfTextExtractor.ExtractText(document.Pages[0]).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

    private static List<string> TextsCarriedOnThePage(PdfDocument document) =>
        TextsCarriedIn(Encoding.Latin1.GetString(PageContent.Of(document.Pages[0])));

    /// <summary>
    ///   The replacement text of each numbered sequence that states one, in the order they open.
    /// </summary>
    private static List<string> TextsCarriedIn(string content) =>
        [..Regex.Matches(content, @"/MCID \d+ /ActualText (?:\(\)|<FEFF([0-9A-F]+)>)").Select(match =>
            Encoding.BigEndianUnicode.GetString(Convert.FromHexString(match.Groups[1].Value)))];

    private static string FormContentOf(PdfDocument document)
    {
        var forms = document.Pages[0].Elements.GetDictionary("/Resources").Elements.GetDictionary("/XObject");
        return Encoding.Latin1.GetString(
            forms.Elements.GetDictionary(forms.Elements.KeyNames.Single().Value)!.Stream.UnfilteredValue);
    }

    private static PdfDictionary WordOf(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot").Elements.GetArray("/K")
            .Elements.GetDictionary(0);

    private static string KidsOf(PdfDictionary element)
    {
        var kids = element.Elements.GetArray("/K");
        return string.Join(" ", Enumerable.Range(0, kids.Elements.Count).Select(index =>
            kids.Elements[index] is global::PdfPinata.Pdf.PdfInteger mcid
                ? mcid.Value.ToString()
                : kids.Elements.GetDictionary(index).Elements.GetName("/S")));
    }
}
