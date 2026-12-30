using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Drawing.TransparencyGroupReadingOrderTests;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   Marked content and the two soft mask scopes. What is drawn through an applied mask is content
///   of the page, painted once from a form of its own, so its marks are tagged as a transparency
///   group's are. What is recorded as a mask is not content, so a mark is refused there, however
///   deep in the recording it is opened. The reading order is held by
///   <see cref="TransparencyGroupReadingOrderTests"/>, which draws every case through an applied
///   mask as well as in a group.
/// </summary>
public class SoftMaskTaggingTests
{
    [Test]
    public void TextTaggedInsideAnAppliedMaskIsFoundThroughTheMasksFormInTheStructureTree()
    {
        var saved = Drawn((gfx, _) =>
        {
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
            using (gfx.BeginMarkedContent(PdfTag.P))
                Say(gfx, "shown");
        });

        var page = saved.Pages[0];
        var form = FormsOf(page).Single();
        var paragraph = saved.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot").Elements.GetArray("/K")
            .Elements.GetDictionary(0);
        var item = paragraph.Elements.GetArray("/K").Elements.GetDictionary(0);

        item.Elements.GetName("/Type").Should().Be("/MCR");
        item.Elements.GetDictionary("/Stm").Should().BeSameAs(form, "the mark is in the masked content, not the page's");
        item.Elements["/Stm"].Should().BeOfType<PdfReference>("ISO 32000-1 Table 324 wants an indirect reference");
        item.Elements.GetDictionary("/Pg").Should().BeSameAs(page);
        item.Elements.GetInteger("/MCID").Should().Be(0);
        form.Elements.ContainsKey("/StructParents").Should().BeTrue("the form files its marks in the parent tree");

        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( 'shown' )");
        Latin1(PageContent.Of(page)).Should().NotContain("BDC", "the page's own content holds no mark");
    }

    [Test]
    public void AGroupInAnAppliedMaskAndAMaskInAGroupReadAsTheSameDrawingWithNeither()
    {
        var neither = Nested((_, _) => null, (_, _) => null);
        var groupInMask = Nested((gfx, mask) => gfx.ApplySoftMask(mask), (gfx, _) => gfx.BeginTransparencyGroup(Bounds, 0.5));
        var maskInGroup = Nested((gfx, _) => gfx.BeginTransparencyGroup(Bounds, 0.5), (gfx, mask) => gfx.ApplySoftMask(mask));

        TreeText(neither).Should().Be("P( 'a b c ' Link( 'd ' ) 'e f g' )");
        foreach (var nested in (PdfDocument[])[groupInMask, maskInGroup])
        {
            TheTreeNamesTheMarksInTheContentAndNoOther(nested);
            FormsOf(FormsOf(nested.Pages[0]).Single()).Should().ContainSingle("one scope is inside the other");
            TreeText(nested).Should().Be(TreeText(neither));
        }
    }

    private static PdfDocument Nested(Func<XGraphics, XSoftMask, IDisposable> outer, Func<XGraphics, XSoftMask, IDisposable> inner) =>
        Drawn((gfx, document) =>
        {
            var mask = Recorded(gfx);
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "a ");
                using (outer(gfx, mask))
                {
                    Say(gfx, "b ");
                    var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                    using (inner(gfx, mask))
                    {
                        Say(gfx, "c ");
                        using (gfx.BeginMarkedContent(link))
                            Say(gfx, "d ");
                        Say(gfx, "e ");
                    }

                    Say(gfx, "f ");
                }

                Say(gfx, "g");
            }
        });

    // A form that holds marks may not be painted inside a sequence (ISO 32000-1 14.7.4.2), and
    // the mask is set in the same q and Q as the Do that paints the form.
    [Test]
    public void TheMaskIsSetAndItsContentPaintedOutsideEverySequenceWhenTheContentHoldsMarks()
    {
        var saved = Drawn((gfx, _) =>
        {
            var mask = Recorded(gfx);
            using (gfx.BeginMarkedContent(PdfTag.P))
            {
                Say(gfx, "a ");
                using (gfx.ApplySoftMask(mask))
                {
                    Say(gfx, "b ");
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        Say(gfx, "c ");
                    Say(gfx, "d ");
                }

                Say(gfx, "e");
            }
        });

        var page = saved.Pages[0];
        var lines = Latin1(PageContent.Of(page)).Split('\n');
        var painting = Array.FindIndex(lines, line => line.EndsWith(" Do", StringComparison.Ordinal));
        var saving = Array.LastIndexOf(lines, "q", painting);
        var restoring = Array.IndexOf(lines, "Q", painting);
        var states = page.Resources.Elements.GetDictionary("/ExtGState");

        lines[saving..painting].Where(line => line.EndsWith(" gs", StringComparison.Ordinal))
            .Select(line => states.Elements.GetDictionary(line[..^3]))
            .Should().Contain(state => state.Elements.GetDictionary("/SMask") != null, "the mask is set where the form is painted");
        for (var line = saving; line <= restoring; line++)
            SequencesOpenAt(lines, line).Should().Be(0, "line {0}, '{1}', paints a form that holds marks", line, lines[line]);

        TreeText(saved).Should().Be("P( 'a b ' Span( 'c ' ) 'd e' )");
    }

    [Test]
    public void MarkedContentAndAnArtifactAreRefusedAtEveryDepthOfARecordingAndTheRecordingGoesOn()
    {
        var document = new PdfDocument();
        var paragraph = document.Structure.CreateElement(PdfTag.P);
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            var shows = Recorded(gfx);
            XSoftMask recorded;
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "before ");
                using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out recorded))
                {
                    MarksAreRefused(gfx, paragraph);
                    using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                    {
                        MarksAreRefused(gfx, paragraph);
                        using (gfx.ApplySoftMask(shows))
                        {
                            MarksAreRefused(gfx, paragraph);
                            using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out _))
                                MarksAreRefused(gfx, paragraph);
                        }
                    }

                    using (gfx.ApplySoftMask(shows))
                        MarksAreRefused(gfx, paragraph);

                    gfx.DrawRectangle(XBrushes.Black, Bounds);
                    gfx.GraphicsStateLevel.Should().Be(1, "a refusal opens nothing");
                }

                Say(gfx, "after");
            }

            using (gfx.ApplySoftMask(recorded))
            using (gfx.BeginMarkedContent(PdfTag.Span))
                Say(gfx, "shown");
        }

        var saved = Saved.Open(Saved.Bytes(document));

        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( 'before after' ) Span( 'shown' )");
        MaskOf(saved.Pages[0]).Stream.Length.Should().BeGreaterThan(0, "what was drawn after the refusals was recorded");
    }

    // The recording is not content of the element open round it. It ends no sequence of the
    // element, wraps nothing as one, and leaves no mark in the mask.
    [Test]
    public void ARecordingBegunInAnOpenElementTakesNothingFromItAndLeavesItsSequenceOpen()
    {
        var saved = Drawn((gfx, _) =>
        {
            XSoftMask mask;
            using (gfx.BeginMarkedContent(PdfTag.P))
            {
                Say(gfx, "a ");
                using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out mask))
                    Say(gfx, "mask");
                Say(gfx, "b");
            }

            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Red, Bounds);
        });

        var page = saved.Pages[0];

        MarksIn(Latin1(PageContent.Of(page))).Should().Equal([0], "the element's one sequence goes on after the recording");
        Latin1(MaskOf(page).Stream.UnfilteredValue).Should().NotContain("BDC").And.NotContain("BMC");
        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( 'a b' )");
    }

    // Recording a mask leaves a state operator in the sequence of the element open round it, so
    // that sequence is not taken back when the element then draws through the mask. It stays,
    // marking no text, and the element reads from the masked content on.
    [Test]
    public void AnElementThatRecordsAMaskFirstReadsFromWhatItDrawsThroughTheMask()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginMarkedContent(PdfTag.P))
            {
                var mask = Recorded(gfx);
                using (gfx.ApplySoftMask(mask))
                {
                    Say(gfx, "who ");
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        Say(gfx, "x ");
                    Say(gfx, "le");
                }
            }
        });

        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( 'who ' Span( 'x ' ) 'le' )");
    }

    // A mask with nothing recorded in it hides what it is applied to, and from PDF 1.4 that
    // content is not painted. An element naming it would point at content no page shows.
    [Test]
    public void WhatIsDrawnThroughAMaskThatHidesEverythingLeavesNothingInTheTree()
    {
        var saved = Drawn((gfx, document) =>
        {
            XSoftMask blank;
            using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out blank))
            {
            }

            var made = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(PdfTag.H1))
                Say(gfx, "shown");

            using (gfx.ApplySoftMask(blank))
            {
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, "hidden");
                using (gfx.BeginMarkedContent(made))
                    Say(gfx, "hidden too");
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, "hidden in a group");
            }
        });

        var page = saved.Pages[0];

        FormsOf(page).Should().BeEmpty("the content is not painted");
        Latin1(PageContent.Of(page)).Should().NotContain(" Do");
        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( ) H1( 'shown' )", "no element was made in the mask and the one made outside gained nothing");
    }

    // Before PDF 1.4 there is no mask to hide anything, and the content is painted with none.
    [Test]
    public void BeforePdf14WhatIsDrawnThroughAMaskThatHidesEverythingIsPaintedAndSoTagged()
    {
        var document = new PdfDocument { Version = 13 };
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            XSoftMask blank;
            using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out blank))
            {
            }

            using (gfx.ApplySoftMask(blank))
            using (gfx.BeginMarkedContent(PdfTag.P))
                Say(gfx, "drawn");
        }

        var saved = Saved.Open(Saved.Bytes(document));

        FormsOf(saved.Pages[0]).Should().ContainSingle();
        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( 'drawn' )");
    }

    // Whether the content will be painted is asked once, when the scope opens, and its marks
    // follow that answer. Asked again when the scope ends, a version set in between would paint
    // content whose marks were dropped, or drop content whose marks were kept.
    [Test]
    [Arguments(13, 14, 1)]
    [Arguments(14, 13, 0)]
    public void MarksInAnAppliedMaskAreTaggedExactlyWhenItsContentIsPaintedWhateverTheVersionBecomes(
        int versionWhenOpened, int versionInside, int formsPainted)
    {
        var document = new PdfDocument { Version = versionWhenOpened };
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            XSoftMask blank;
            using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out blank))
            {
            }

            using (gfx.ApplySoftMask(blank))
            {
                document.Version = versionInside;
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "drawn");
            }
        }

        var saved = Saved.Open(Saved.Bytes(document));

        FormsOf(saved.Pages[0]).Should().HaveCount(formsPainted);
        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be(formsPainted == 1 ? "P( 'drawn' )" : "");
    }

    [Test]
    public void MarkedContentIsRefusedInAnAppliedMaskWhileAnArtifactIsOpenAroundTheMaskOrInsideIt()
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        var mask = Recorded(gfx);
        var element = document.Structure.CreateElement(PdfTag.P);

        using (gfx.BeginArtifact())
        using (gfx.ApplySoftMask(mask))
        {
            var byTag = () => gfx.BeginMarkedContent(PdfTag.P);
            var byElement = () => gfx.BeginMarkedContent(element);

            byTag.Should().Throw<InvalidOperationException>().WithMessage("*applied soft mask*while an artifact is open*");
            byElement.Should().Throw<InvalidOperationException>().WithMessage("*applied soft mask*while an artifact is open*");
        }

        using (gfx.ApplySoftMask(mask))
        using (gfx.BeginArtifact())
        {
            var inside = () => gfx.BeginMarkedContent(PdfTag.P);

            inside.Should().Throw<InvalidOperationException>().WithMessage("*while an artifact is open*");
        }
    }

    [Test]
    public void AnAppliedMaskCannotBeClosedBeforeAScopeOpenedInsideIt()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var applied = gfx.ApplySoftMask(Recorded(gfx));
        var marked = gfx.BeginMarkedContent(PdfTag.P);

        var closingTheMask = () => applied.Dispose();

        closingTheMask.Should().Throw<InvalidOperationException>()
            .WithMessage("*opened inside this transparency group or soft mask scope*still open*");

        marked.Dispose();
        applied.Dispose();
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void ADocumentWithTaggedTextInAnAppliedMaskMayClaimPdfUa()
    {
        var document = new PdfDocument();
        document.Info.Title = "Tagged mask";
        document.Structure.Language = "en-GB";
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
            using (gfx.BeginMarkedContent(PdfTag.P))
                Say(gfx, "shown");
        }

        var saving = () => document.Save(Stream.Null, false);

        saving.Should().NotThrow();
    }

    private static void MarksAreRefused(XGraphics gfx, PdfStructureElement element)
    {
        var byTag = () => gfx.BeginMarkedContent(PdfTag.P);
        var byElement = () => gfx.BeginMarkedContent(element);
        var artifact = () => gfx.BeginArtifact();

        byTag.Should().Throw<InvalidOperationException>().WithMessage("*soft mask is being recorded*not content*");
        byElement.Should().Throw<InvalidOperationException>().WithMessage("*soft mask is being recorded*not content*");
        artifact.Should().Throw<InvalidOperationException>().WithMessage("*soft mask is being recorded*not content*");
    }

    private static PdfDocument Drawn(Action<XGraphics, PdfDocument> draw)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            draw(gfx, document);

        return Saved.Open(Saved.Bytes(document));
    }

    /// <summary>The group of the one soft mask the page sets.</summary>
    private static PdfDictionary MaskOf(PdfPage page)
    {
        var states = page.Resources.Elements.GetDictionary("/ExtGState");
        return states.Elements.KeyNames.Select(name => states.Elements.GetDictionary(name.Value).Elements.GetDictionary("/SMask"))
            .Single(mask => mask != null).Elements.GetDictionary("/G");
    }

    /// <summary>How many marked-content sequences are open at a line of a content stream.</summary>
    private static int SequencesOpenAt(string[] lines, int index)
    {
        var open = 0;
        for (var line = 0; line < index; line++)
        {
            if (lines[line].EndsWith("BDC", StringComparison.Ordinal) || lines[line].EndsWith("BMC", StringComparison.Ordinal))
                open++;
            else if (lines[line] == "EMC")
                open--;
        }

        return open;
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
