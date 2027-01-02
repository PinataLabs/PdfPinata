using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   Marked content whose scope is still open when its graphics is disposed. The two operators of a
///   sequence have to be in one content stream (ISO 32000-1 14.6.1), and disposing the graphics is
///   the last that is written to it, so that is where the sequences end. What the caller then does
///   with the scopes changes nothing.
/// </summary>
public class OpenMarkedContentTests
{
    private const string Artifact = "artifact";
    private const string Paragraph = "P";
    private const string Group = "group";
    private const string SoftMask = "soft mask";

    private static readonly XRect Area = new(0, 0, 200, 200);

    private static IDisposable Open(XGraphics gfx, string kind) =>
        kind == Artifact ? gfx.BeginArtifact() : gfx.BeginMarkedContent(PdfTag.P);

    private static void Say(XGraphics gfx, string text) =>
        gfx.DrawString(text, new XFont("Arial", 12), XBrushes.Black, 20, 40);

    /// <summary>The content of a page whose graphics is disposed after <paramref name="draw"/>.</summary>
    private static string PageAfter(Action<XGraphics> draw) =>
        Encoding.Latin1.GetString(PageContent.Of(DrawnText.PageShowing(draw)));

    /// <summary>The content of a form whose graphics is disposed after <paramref name="draw"/>.</summary>
    private static string FormAfter(Action<XGraphics> draw)
    {
        var document = new PdfDocument();
        var form = new XForm(document, Area.Size);
        using (var gfx = XGraphics.FromForm(form))
            draw(gfx);

        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawImage(form, 0, 0);

        return FormContentOf(page);
    }

    private static string FormContentOf(PdfPage page)
    {
        var forms = page.Resources.Elements.GetDictionary("/XObject")!;
        return Encoding.Latin1.GetString(
            forms.Elements.GetDictionary(forms.Elements.KeyNames.Single().Value)!.Stream.UnfilteredValue);
    }

    /// <summary>
    ///   Asserts that every sequence, saved state and text object in the content ends inside what it
    ///   began in, and answers how many sequences there are.
    /// </summary>
    private static int SequencesNestedIn(string content)
    {
        var sequences = 0;
        var open = new Stack<string>();
        foreach (var token in content.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token)
            {
                case "BMC" or "BDC":
                    sequences++;
                    open.Push("EMC");
                    break;
                case "q":
                    open.Push("Q");
                    break;
                case "BT":
                    open.Push("ET");
                    break;
                case "EMC" or "Q" or "ET":
                    open.Should().NotBeEmpty($"{token} ends something in:\n{content}");
                    open.Pop().Should().Be(token, $"what began last ends first in:\n{content}");
                    break;
            }
        }

        open.Should().BeEmpty($"everything is ended in:\n{content}");
        return sequences;
    }

    [Test]
    [Arguments(Artifact)]
    [Arguments(Paragraph)]
    public void AScopeLeftOpenIsEnded(string kind) =>
        SequencesNestedIn(PageAfter(gfx =>
        {
            Open(gfx, kind);
            Say(gfx, "left open");
        })).Should().Be(1);

    [Test]
    [Arguments(Paragraph, Artifact)]
    [Arguments(Artifact, Paragraph)]
    [Arguments(Artifact, Artifact)]
    public void AScopeLeftOpenInsideAnotherIsEndedBeforeIt(string outer, string inner) =>
        SequencesNestedIn(PageAfter(gfx =>
        {
            Open(gfx, outer);
            Say(gfx, "outside");
            Open(gfx, inner);
            Say(gfx, "inside");
        })).Should().Be(2);

    [Test]
    [Arguments(Artifact)]
    [Arguments(Paragraph)]
    public void AStateSavedInAScopeLeftOpenIsRestoredBeforeTheScopeEnds(string kind) =>
        SequencesNestedIn(PageAfter(gfx =>
        {
            Open(gfx, kind);
            Say(gfx, "one");
            gfx.Save();
            Say(gfx, "two");
        })).Should().Be(1);

    [Test]
    [Arguments(Artifact)]
    [Arguments(Paragraph)]
    public void AScopeLeftOpenInASavedStateIsEndedBeforeTheStateIsRestored(string kind) =>
        SequencesNestedIn(PageAfter(gfx =>
        {
            Say(gfx, "one");
            gfx.Save();
            Open(gfx, kind);
            Say(gfx, "two");
        })).Should().Be(1);

    [Test]
    [Arguments(Artifact)]
    [Arguments(Paragraph)]
    public void AClipSetInAScopeLeftOpenIsGivenUpBeforeTheScopeEnds(string kind) =>
        SequencesNestedIn(PageAfter(gfx =>
        {
            Open(gfx, kind);
            gfx.IntersectClip(Area);
            Say(gfx, "clipped");
        })).Should().Be(1);

    [Test]
    [Arguments(Paragraph, Artifact)]
    [Arguments(Artifact, Paragraph)]
    public void StatesSavedBetweenScopesLeftOpenAreRestoredBetweenTheirEnds(string outer, string inner) =>
        SequencesNestedIn(PageAfter(gfx =>
        {
            Open(gfx, outer);
            gfx.Save();
            gfx.IntersectClip(Area);
            Open(gfx, inner);
            gfx.Save();
            Say(gfx, "inside");
        })).Should().Be(2);

    [Test]
    public void AnArtifactLeftOpenOnAFormIsEnded() =>
        SequencesNestedIn(FormAfter(gfx =>
        {
            Open(gfx, Artifact);
            gfx.Save();
            gfx.IntersectClip(Area);
            Open(gfx, Artifact);
            Say(gfx, "left open");
        })).Should().Be(2);

    [Test]
    [Arguments(Artifact)]
    [Arguments(Paragraph)]
    public void AStateSavedInAScopeLeftOpenInAGroupIsRestoredBeforeTheScopeEnds(string kind)
    {
        var page = DrawnText.PageShowing(gfx =>
        {
            gfx.BeginTransparencyGroup(Area, 0.5);
            Open(gfx, kind);
            gfx.Save();
            Say(gfx, "left open");
        });

        SequencesNestedIn(FormContentOf(page)).Should().Be(1);
        SequencesNestedIn(Encoding.Latin1.GetString(PageContent.Of(page))).Should().Be(0);
    }

    [Test]
    public void AnArtifactLeftOpenWithNothingDrawnInItIsTakenBackAsADisposedOneIs()
    {
        var leftOpen = PageAfter(gfx =>
        {
            Say(gfx, "before");
            gfx.BeginArtifact();
        });
        var disposed = PageAfter(gfx =>
        {
            Say(gfx, "before");
            gfx.BeginArtifact().Dispose();
        });

        leftOpen.Should().Be(disposed).And.NotContain("BMC");
    }

    [Test]
    public void AParagraphLeftOpenAfterANestedScopeClosedLeavesNoEmptySequence()
    {
        var content = PageAfter(gfx =>
        {
            gfx.BeginMarkedContent(PdfTag.P);
            Say(gfx, "before");
            using (gfx.BeginMarkedContent(PdfTag.Link))
                Say(gfx, "link");
        });

        content.Split("BDC\n").Length.Should().Be(3, "the paragraph and the link have one sequence each");
        content.Split("EMC\n").Length.Should().Be(3);
    }

    [Test]
    [Arguments(Artifact, Artifact, false)]
    [Arguments(Artifact, Artifact, true)]
    [Arguments(Artifact, Paragraph, false)]
    [Arguments(Artifact, Paragraph, true)]
    [Arguments(Paragraph, Artifact, false)]
    [Arguments(Paragraph, Artifact, true)]
    [Arguments(Paragraph, Paragraph, false)]
    [Arguments(Paragraph, Paragraph, true)]
    public void AScopeDisposedAfterItsGraphicsDoesNothing(string outer, string inner, bool outerFirst)
    {
        var scopes = new List<IDisposable>();
        var page = DrawnText.PageShowing(gfx =>
        {
            scopes.Add(Open(gfx, outer));
            scopes.Add(Open(gfx, inner));
            Say(gfx, "left open");
        });
        var written = PageContent.Of(page);
        if (!outerFirst)
            scopes.Reverse();

        foreach (var scope in scopes)
            scope.Dispose();

        PageContent.Of(page).Should().Equal(written);
    }

    [Test]
    public void AScopeInAGroupDisposedAfterItsGraphicsDoesNothing()
    {
        IDisposable group = null;
        IDisposable artifact = null;
        DrawnText.PageShowing(gfx =>
        {
            artifact = gfx.BeginArtifact();
            group = gfx.BeginTransparencyGroup(Area, 0.5);
            Say(gfx, "left open");
        });

        var disposing = () =>
        {
            artifact.Dispose();
            group.Dispose();
        };

        disposing.Should().NotThrow();
    }

    // Saving the document writes the page's content, so it ends the sequences as disposing does.
    [Test]
    [Arguments(Artifact)]
    [Arguments(Paragraph)]
    public void AScopeDisposedAfterItsPageIsSavedDoesNothing(string kind)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        using (Open(gfx, Paragraph))
        using (Open(gfx, kind))
        {
            Say(gfx, "left open");
            document.Save(Stream.Null, false);
        }

        SequencesNestedIn(Encoding.Latin1.GetString(PageContent.Of(page))).Should().BePositive();
    }

    [Test]
    [Arguments(Artifact, Group)]
    [Arguments(Paragraph, Group)]
    [Arguments(Artifact, SoftMask)]
    [Arguments(Paragraph, SoftMask)]
    public void AScopeInAGroupOrSoftMaskDisposedAfterItsPageIsSavedLetsTheGroupEnd(string kind, string redirection)
    {
        var saving = () =>
        {
            var document = new PdfDocument();
            var page = document.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            using (Redirect(gfx, redirection))
            using (Open(gfx, kind))
            {
                Say(gfx, "left open");
                document.Save(Stream.Null, false);
            }
        };

        saving.Should().NotThrow();
    }

    private static IDisposable Redirect(XGraphics gfx, string redirection)
    {
        if (redirection == Group)
            return gfx.BeginTransparencyGroup(Area, 0.5);

        XSoftMask mask;
        using (gfx.BeginSoftMask(Area, XSoftMaskKind.Alpha, out mask))
            gfx.DrawRectangle(XBrushes.Black, Area);
        return gfx.ApplySoftMask(mask);
    }
}
