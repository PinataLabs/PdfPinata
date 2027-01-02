using System;
using System.Globalization;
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

public class SoftMaskTests
{
    private static readonly XRect Bounds = new(0, 0, 100, 100);

    [Test]
    public void AMaskCannotBeAppliedUntilItsRecordingHasEnded()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var recording = gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out var mask);
        var applyingItToItself = () => gfx.ApplySoftMask(mask);

        applyingItToItself.Should().Throw<InvalidOperationException>().WithMessage("*still being recorded*Dispose the scope*");
        gfx.GraphicsStateLevel.Should().Be(1, "the refusal opened nothing");

        recording.Dispose();
        gfx.ApplySoftMask(mask).Dispose();
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void AMaskRecordedInAnotherDocumentIsRefused()
    {
        using var elsewhere = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var mask = Recorded(elsewhere);
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var applying = () => gfx.ApplySoftMask(mask);

        applying.Should().Throw<InvalidOperationException>().WithMessage("*recorded in another document*");
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void AContextThatOnlyMeasuresRecordsAndAppliesAMaskToo()
    {
        using var gfx = XGraphics.CreateMeasureContext(new XSize(100, 100), XGraphicsUnit.Point,
            XPageDirection.Downwards);
        gfx.BlendMode = XBlendMode.Darken;

        XSoftMask mask;
        using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out mask))
        {
            gfx.BlendMode.Should().Be(XBlendMode.Normal);
            gfx.TranslateTransform(5, 5);

            var applyingItToItself = () => gfx.ApplySoftMask(mask);
            applyingItToItself.Should().Throw<InvalidOperationException>().WithMessage("*still being recorded*");
        }

        using (gfx.ApplySoftMask(mask))
            gfx.BlendMode.Should().Be(XBlendMode.Normal);

        gfx.BlendMode.Should().Be(XBlendMode.Darken);
        gfx.Transform.IsIdentity.Should().BeTrue();
    }

    [Test]
    public void AMaskRecordedWhereNothingIsDrawnCannotBeAppliedToAPage()
    {
        using var measuring = XGraphics.CreateMeasureContext(new XSize(100, 100), XGraphicsUnit.Point,
            XPageDirection.Downwards);
        var mask = Recorded(measuring);
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var applying = () => gfx.ApplySoftMask(mask);

        applying.Should().Throw<InvalidOperationException>().WithMessage("*only measures*");
    }

    [Test]
    public void BoundsThatAreNotNumbersAKindThatIsNotOneAndNoMaskAreRefused()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var withoutBounds = () => gfx.BeginSoftMask(new XRect(0, double.NaN, 10, 10), XSoftMaskKind.Alpha, out _);
        var withoutAKind = () => gfx.BeginSoftMask(Bounds, (XSoftMaskKind)7, out _);
        var withoutAMask = () => gfx.ApplySoftMask(null);

        withoutBounds.Should().Throw<ArgumentException>();
        withoutAKind.Should().Throw<ArgumentOutOfRangeException>();
        withoutAMask.Should().Throw<ArgumentNullException>();
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void TheBlendModeAndTheTransformAreWhatTheyWereAfterEachScope()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        gfx.BlendMode = XBlendMode.Multiply;
        gfx.TranslateTransform(30, 40);
        var outside = gfx.Transform;

        XSoftMask mask;
        using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out mask))
        {
            gfx.BlendMode.Should().Be(XBlendMode.Normal);
            gfx.Transform.Should().Be(outside);
            gfx.BlendMode = XBlendMode.Screen;
            gfx.RotateTransform(45);
        }

        gfx.BlendMode.Should().Be(XBlendMode.Multiply);
        gfx.Transform.Should().Be(outside);

        using (gfx.ApplySoftMask(mask))
        {
            gfx.BlendMode.Should().Be(XBlendMode.Normal);
            gfx.Transform.Should().Be(outside);
            gfx.BlendMode = XBlendMode.Screen;
            gfx.RotateTransform(45);
        }

        gfx.BlendMode.Should().Be(XBlendMode.Multiply);
        gfx.Transform.Should().Be(outside);
    }

    [Test]
    public void AStateSavedOutsideCannotBeRestoredInsideEitherScope()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var state = gfx.Save();

        var recording = gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out var mask);
        var restoringWhileRecording = () => gfx.Restore(state);
        restoringWhileRecording.Should().Throw<InvalidOperationException>().WithMessage("*soft mask scope*still open*");
        recording.Dispose();

        var applied = gfx.ApplySoftMask(mask);
        var restoringWhileApplied = () => gfx.Restore(state);
        var restoringTheLast = () => gfx.Restore();
        restoringWhileApplied.Should().Throw<InvalidOperationException>().WithMessage("*soft mask scope*still open*");
        restoringTheLast.Should().Throw<InvalidOperationException>();
        applied.Dispose();

        gfx.Restore(state);
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void AnOuterScopeCannotBeDisposedBeforeTheOneInsideIt()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var mask = Recorded(gfx);

        var outer = gfx.ApplySoftMask(mask);
        var inner = gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out var innerMask);

        var disposingTheOuterFirst = () => outer.Dispose();
        disposingTheOuterFirst.Should().Throw<InvalidOperationException>().WithMessage("*inside this one*still open*");

        inner.Dispose();
        outer.Dispose();
        gfx.ApplySoftMask(innerMask).Dispose();
    }

    [Test]
    public void MarkedContentAndAnArtifactAreRefusedWhileAMaskIsRecorded()
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        var element = document.Structure.CreateElement(PdfTag.P, null);

        using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out _))
        using (gfx.BeginTransparencyGroup(Bounds))
        {
            var byTag = () => gfx.BeginMarkedContent(PdfTag.P);
            var byElement = () => gfx.BeginMarkedContent(element);
            var artifact = () => gfx.BeginArtifact();

            byTag.Should().Throw<InvalidOperationException>().WithMessage("*soft mask is being recorded*not content*");
            byElement.Should().Throw<InvalidOperationException>().WithMessage("*soft mask is being recorded*not content*");
            artifact.Should().Throw<InvalidOperationException>().WithMessage("*soft mask is being recorded*not content*");
        }
    }

    [Test]
    public void AMarkedContentScopeCannotBeClosedBeforeAMaskScopeOpenedInsideIt()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var mask = Recorded(gfx);
        var marked = gfx.BeginMarkedContent(PdfTag.P);
        var applied = gfx.ApplySoftMask(mask);

        var closingTheMarks = () => marked.Dispose();

        closingTheMarks.Should().Throw<InvalidOperationException>().WithMessage("*soft mask scope*still open*");

        applied.Dispose();
        marked.Dispose();
    }

    [Test]
    public void AMaskNeverAppliedLeavesThePageAndTheDocumentAsTheyWere()
    {
        var never = Saved(gfx => gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10), out var neverPage);
        var recorded = Saved(gfx =>
        {
            using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out _))
                gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(128, 255, 255, 255)), 0, 0, 50, 50);

            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }, out var recordedPage);

        Latin1(PageContent.Of(recordedPage)).Should().Be(Latin1(PageContent.Of(neverPage)));
        recordedPage.Resources.Elements.ContainsKey("/XObject").Should().BeFalse();
        recordedPage.Elements.ContainsKey("/Group").Should().Be(neverPage.Elements.ContainsKey("/Group"));
        recorded.Length.Should().Be(never.Length, "the unused group is not written to the file");
    }

    [Test]
    public void AnAppliedScopeNothingIsDrawnInLeavesThePageAsItWas()
    {
        Saved(gfx => gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10), out var neverPage);
        Saved(gfx =>
        {
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
                gfx.BlendMode = XBlendMode.Multiply;

            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }, out var emptyPage);

        Latin1(PageContent.Of(emptyPage)).Should().Be(Latin1(PageContent.Of(neverPage)));
        emptyPage.Resources.Elements.ContainsKey("/XObject").Should().BeFalse();
    }

    [Test]
    public void AMaskWithNothingInItOrNoAreaHidesWhatItIsAppliedTo()
    {
        Saved(gfx => gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10), out var neverPage);
        Saved(gfx =>
        {
            XSoftMask blank, flat;
            using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out blank))
                gfx.BlendMode = XBlendMode.Multiply;
            using (gfx.BeginSoftMask(new XRect(0, 0, 0, 100), XSoftMaskKind.Luminosity, out flat))
                gfx.DrawRectangle(XBrushes.White, 0, 0, 50, 50);

            using (gfx.ApplySoftMask(blank))
                gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(128, 0, 0, 255)), 0, 0, 50, 50);
            using (gfx.ApplySoftMask(flat))
                gfx.DrawRectangle(XBrushes.Blue, 0, 0, 50, 50);

            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }, out var hiddenPage);

        Latin1(PageContent.Of(hiddenPage)).Should().Be(Latin1(PageContent.Of(neverPage)));
        hiddenPage.Elements.ContainsKey("/Group").Should().Be(neverPage.Elements.ContainsKey("/Group"));
    }

    [Test]
    public void DisposingAScopeTwiceEndsItOnce()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var recording = gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out var mask);
            gfx.DrawRectangle(XBrushes.White, 0, 0, 10, 10);
            recording.Dispose();
            recording.Dispose();

            var applied = gfx.ApplySoftMask(mask);
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            applied.Dispose();
            applied.Dispose();
            gfx.GraphicsStateLevel.Should().Be(0);
        }

        Latin1(PageContent.Of(page)).Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1);
    }

    [Test]
    public void DisposingTheGraphicsEndsARecordingLeftOpenAndPaintsAnAppliedScopeLeftOpen()
    {
        var document = new PdfDocument();
        var first = document.AddPage();
        var gfx = XGraphics.FromPdfPage(first);
        var recording = gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out var mask);
        gfx.DrawRectangle(XBrushes.White, 0, 0, 10, 10);
        gfx.Dispose();
        recording.Dispose();

        var second = document.AddPage();
        gfx = XGraphics.FromPdfPage(second);
        var applied = gfx.ApplySoftMask(mask);
        gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        gfx.Dispose();
        applied.Dispose();

        Latin1(PageContent.Of(first)).Should().NotContain(" Do");
        var content = Latin1(PageContent.Of(second));
        content.Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1);
        UnrestoredSaves(content).Should().Be(0);
    }

    // Ghostscript 10.08 draws what follows unmasked when the mask was set before the q of a q and
    // Q that hold the painting of the group, so no picture of its making shows a mask set there.
    // The operators do, and so does the page drawn by PdfPinata.Rendering.Skia in
    // SoftMaskDrawingFidelityTests.
    [Test]
    public void TheMaskIsSetBetweenTheSaveAndRestoreThatHoldThePaintingOfTheGroup()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var mask = Recorded(gfx);
            gfx.TranslateTransform(30, 40);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        var lines = Latin1(PageContent.Of(page)).Split('\n');
        var painted = Array.FindIndex(lines, line => line.EndsWith(" Do"));
        lines[(painted - 5)..(painted + 2)].Should().SatisfyRespectively(
            line => line.Should().Be("q"),
            line => line.Should().EndWith(" cm", "the mask was recorded under another transform"),
            line => line.Should().EndWith(" gs"),
            line => line.Should().EndWith(" cm", "the group is painted under the transform it was drawn in"),
            line => line.Should().EndWith(" gs"),
            line => line.Should().EndWith(" Do"),
            line => line.Should().Be("Q"));
    }

    [Test]
    public void WhereTheMaskIsAppliedAsItWasRecordedItIsSetWithNoTransformOfItsOwn()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            gfx.TranslateTransform(30, 40);
            gfx.RotateTransform(33);
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        var lines = Latin1(PageContent.Of(page)).Split('\n');
        var painted = Array.FindIndex(lines, line => line.EndsWith(" Do"));
        lines[(painted - 3)..(painted + 2)].Should().SatisfyRespectively(
            line => line.Should().Be("q"),
            line => line.Should().EndWith(" gs"),
            line => line.Should().EndWith(" gs"),
            line => line.Should().EndWith(" Do"),
            line => line.Should().Be("Q"));
    }

    [Test]
    [Arguments(1d, 3e7, 3e7)]
    [Arguments(1d, 1e9, 1e9)]
    [Arguments(1d, 1e16, 1d)]
    [Arguments(1d, 1e-7, 1e-7)]
    [Arguments(1e-7, 10d, 10d)]
    [Arguments(1e5, 1e-5, 1e-5)]
    public void AMaskAppliedUnderAnExtremeScaleIsSetInTheSpaceItWasRecordedIn(double recorded, double scaleX,
        double scaleY)
    {
        var saved = Saved(gfx =>
        {
            var outside = gfx.Save();
            gfx.ScaleTransform(recorded);
            var area = new XRect(0, 0, 100 / recorded, 100 / recorded);
            XSoftMask mask;
            using (gfx.BeginSoftMask(area, XSoftMaskKind.Alpha, out mask))
                gfx.DrawRectangle(XBrushes.Black, area);
            gfx.Restore(outside);

            gfx.TranslateTransform(20, 30);
            gfx.ScaleTransform(scaleX, scaleY);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 1, 1);
        }, out var page);

        using var reopened = Pdf.IO.PdfReader.Open(new MemoryStream(saved), Pdf.IO.PdfDocumentOpenMode.Import);
        reopened.PageCount.Should().Be(1);

        // The last q holds the painting of the group: what puts the mask in place, the gs that sets it,
        // what puts the transform back, and the Do.
        var content = Latin1(page.Contents.CreateSingleContent().Stream.UnfilteredValue);
        var lines = content.Split('\n');
        var start = Array.LastIndexOf(lines, "q");
        var set = Array.FindIndex(lines, start, line => line.EndsWith(" gs", StringComparison.Ordinal));
        var painted = Array.FindIndex(lines, start, line => line.EndsWith(" Do", StringComparison.Ordinal));

        // The transform the page has in force there is the last one written before the group.
        var inForce = Concatenated([lines[..start].Last(line => line.EndsWith(" cm", StringComparison.Ordinal))]);
        ShouldBe(inForce, new XMatrix(scaleX, 0, 0, scaleY, 20, 30));
        var recordedIn = new XMatrix(recorded, 0, 0, recorded, 0, 0);

        var toMask = Concatenated(lines[start..set]);
        ShouldBe(toMask, recordedIn * Inverse(inForce));

        var back = Concatenated(lines[set..painted]);
        ShouldBe(back, inForce * Inverse(recordedIn));

        var both = back * toMask;
        both.M11.Should().BeApproximately(1, 1e-3);
        both.M12.Should().BeApproximately(0, 1e-9);
        both.M21.Should().BeApproximately(0, 1e-9);
        both.M22.Should().BeApproximately(1, 1e-3);
        both.OffsetX.Should().BeApproximately(0, 1e-3 * 20 / scaleX, "the content is back where it was");
        both.OffsetY.Should().BeApproximately(0, 1e-3 * 30 / scaleY, "the content is back where it was");
    }

    [Test]
    public void ALuminosityGroupNamesTheColourSpaceOfTheDocumentAndAnAlphaGroupNamesNone()
    {
        GroupOfAMask(XSoftMaskKind.Luminosity, PdfColorMode.Rgb).Elements.GetName("/CS").Should().Be("/DeviceRGB");
        GroupOfAMask(XSoftMaskKind.Luminosity, PdfColorMode.Undefined).Elements.GetName("/CS").Should().Be("/DeviceRGB");
        GroupOfAMask(XSoftMaskKind.Luminosity, PdfColorMode.Cmyk).Elements.GetName("/CS").Should().Be("/DeviceCMYK");
        GroupOfAMask(XSoftMaskKind.Alpha, PdfColorMode.Rgb).Elements.ContainsKey("/CS").Should().BeFalse();

        static PdfDictionary GroupOfAMask(XSoftMaskKind kind, PdfColorMode mode)
        {
            var document = new PdfDocument();
            document.Options.ColorMode = mode;
            var page = document.AddPage();
            using (var gfx = XGraphics.FromPdfPage(page))
            {
                XSoftMask recorded;
                using (gfx.BeginSoftMask(Bounds, kind, out recorded))
                    gfx.DrawRectangle(XBrushes.White, 0, 0, 10, 10);
                using (gfx.ApplySoftMask(recorded))
                    gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            }

            var states = page.Resources.Elements.GetDictionary("/ExtGState")!;
            var softMask = states.Elements.KeyNames
                .Select(name => states.Elements.GetDictionary(name.Value)!.Elements.GetDictionary("/SMask"))
                .Single(mask => mask != null)!;
            softMask.Elements.GetName("/S").Should().Be("/" + kind);
            return softMask.Elements.GetDictionary("/G")!.Elements.GetDictionary("/Group")!;
        }
    }

    [Test]
    public void ADocumentOfAVersionBeforeTransparencyGetsTheContentAndNoMask()
    {
        var document = new PdfDocument { Version = 13 };
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        Latin1(PageContent.Of(page)).Should().Contain(" Do").And.NotContain(" gs");
        page.Resources.Elements.ContainsKey("/ExtGState").Should().BeFalse();
    }

    [Test]
    public void InADocumentOfAVersionBeforeTransparencyAnImportedPageWithAlphaDrawnInsideTheScopeGivesThePageItsGroup()
    {
        var translucent = new MemoryStream(Saved(
            gfx => gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(128, 255, 0, 0)), 0, 0, 10, 10), out _));

        var document = new PdfDocument { Version = 13 };
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawImage(XPdfForm.FromStream(translucent), 0, 0);
        }

        using var stream = new MemoryStream();
        document.Save(stream, false);

        page.Elements.ContainsKey("/Group").Should().BeTrue("the imported page drawn on the page itself gives it one too");
    }

    [Test]
    public void PdfA1RefusesAnAppliedMask()
    {
        var saving = SavingWithAMask(PdfAConformance.PdfA1B);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-1 forbids transparency*page 1*");
    }

    [Test]
    public void PdfA2AllowsAnAppliedMask() => SavingWithAMask(PdfAConformance.PdfA2B).Should().NotThrow();

    private static Action SavingWithAMask(PdfAConformance conformance)
    {
        var document = new PdfDocument();
        document.Options.Conformance = conformance;
        document.Info.Title = "Soft mask";
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            var mask = Recorded(gfx);
            using (gfx.ApplySoftMask(mask))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        return () => document.Save(Stream.Null, false);
    }

    private static XSoftMask Recorded(XGraphics gfx)
    {
        using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out var mask))
        {
            gfx.DrawRectangle(XBrushes.White, Bounds);
            return mask;
        }
    }

    private static byte[] Saved(Action<XGraphics> draw, out PdfPage page)
    {
        var document = new PdfDocument();
        page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);

        using var stream = new MemoryStream();
        document.Save(stream, false);
        return stream.ToArray();
    }

    private static void ShouldBe(XMatrix actual, XMatrix expected)
    {
        foreach (var (value, wanted) in actual.GetElements().Zip(expected.GetElements()))
            value.Should().BeApproximately(wanted, 1e-3 * Math.Abs(wanted), $"{actual} should be {expected}");
    }

    private static XMatrix Inverse(XMatrix matrix)
    {
        matrix.Invert();
        return matrix;
    }

    private static XMatrix Concatenated(string[] lines)
    {
        var all = new XMatrix();
        foreach (var line in lines.Where(line => line.EndsWith(" cm", StringComparison.Ordinal)))
        {
            var n = line.Split(' ').Take(6).Select(number => double.Parse(number, CultureInfo.InvariantCulture)).ToArray();
            all.Prepend(new XMatrix(n[0], n[1], n[2], n[3], n[4], n[5]));
        }

        return all;
    }

    private static int UnrestoredSaves(string content)
    {
        var lines = content.Split('\n');
        return lines.Count(line => line == "q") - lines.Count(line => line == "Q");
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
