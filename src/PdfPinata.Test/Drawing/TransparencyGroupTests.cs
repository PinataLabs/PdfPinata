using System;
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
///   What a transparency group scope does to the surface it is opened on, what it refuses, and
///   what it leaves in the file - the parts of it no picture shows.
/// </summary>
public class TransparencyGroupTests
{
    private static readonly XRect Bounds = new(0, 0, 100, 100);

    [Test]
    public void TheBlendModeIsNormalInsideAndWhatItWasAfterwards()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        gfx.BlendMode = XBlendMode.Multiply;

        using (gfx.BeginTransparencyGroup(Bounds))
        {
            gfx.BlendMode.Should().Be(XBlendMode.Normal);
            gfx.BlendMode = XBlendMode.Screen;
        }

        gfx.BlendMode.Should().Be(XBlendMode.Multiply);
    }

    [Test]
    public void TheTransformIsWhatItWasInsideAndAChangeMadeInsideEndsWithTheScope()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        gfx.TranslateTransform(30, 40);
        var outside = gfx.Transform;

        using (gfx.BeginTransparencyGroup(Bounds))
        {
            gfx.Transform.Should().Be(outside);
            gfx.RotateTransform(45);
        }

        gfx.Transform.Should().Be(outside);
    }

    [Test]
    public void AContextThatOnlyMeasuresOpensAndClosesAGroupToo()
    {
        using var gfx = XGraphics.CreateMeasureContext(new XSize(100, 100), XGraphicsUnit.Point,
            XPageDirection.Downwards);
        gfx.BlendMode = XBlendMode.Darken;

        using (gfx.BeginTransparencyGroup(Bounds, 0.5))
        {
            gfx.BlendMode.Should().Be(XBlendMode.Normal);
            gfx.TranslateTransform(5, 5);
        }

        gfx.BlendMode.Should().Be(XBlendMode.Darken);
        gfx.Transform.IsIdentity.Should().BeTrue();
    }

    [Test]
    [Arguments(-0.01)]
    [Arguments(1.01)]
    [Arguments(double.NaN)]
    public void AnOpacityThatIsNotFromNoughtToOneIsRefused(double opacity)
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var opening = () => gfx.BeginTransparencyGroup(Bounds, opacity);

        opening.Should().Throw<ArgumentOutOfRangeException>();
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void BoundsThatAreNotNumbersAreRefused()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());

        var opening = () => gfx.BeginTransparencyGroup(new XRect(0, double.NaN, 10, 10));

        opening.Should().Throw<ArgumentException>();
    }

    [Test]
    public void AStateSavedOutsideCannotBeRestoredInside()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var state = gfx.Save();
        var container = gfx.BeginContainer();
        var group = gfx.BeginTransparencyGroup(Bounds);

        var restoring = () => gfx.Restore(state);
        var ending = () => gfx.EndContainer(container);
        var restoringTheLast = () => gfx.Restore();

        restoring.Should().Throw<InvalidOperationException>().WithMessage("*transparency group*still open*");
        ending.Should().Throw<InvalidOperationException>().WithMessage("*transparency group*still open*");
        restoringTheLast.Should().Throw<InvalidOperationException>();

        group.Dispose();
        gfx.EndContainer(container);
        gfx.Restore(state);
        gfx.GraphicsStateLevel.Should().Be(0);
    }

    [Test]
    public void AStateSavedInsideAndNeverRestoredIsClosedWithTheGroup()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        XGraphicsState left;
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            using (gfx.BeginTransparencyGroup(Bounds))
            {
                left = gfx.Save();
                gfx.TranslateTransform(10, 10);
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            }

            gfx.GraphicsStateLevel.Should().Be(0);
            var restoringItLate = () => gfx.Restore(left);
            restoringItLate.Should().Throw<ArgumentException>();
        }

        UnrestoredSaves(GroupContentOf(page)).Should().Be(0);
        UnrestoredSaves(Latin1(PageContent.Of(page))).Should().Be(0);
    }

    [Test]
    public void AnOuterGroupCannotBeDisposedBeforeTheOneInsideIt()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var outer = gfx.BeginTransparencyGroup(Bounds);
            var inner = gfx.BeginTransparencyGroup(Bounds);
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);

            var disposingTheOuterFirst = () => outer.Dispose();
            disposingTheOuterFirst.Should().Throw<InvalidOperationException>().WithMessage("*inside this one*still open*");

            inner.Dispose();
            outer.Dispose();
        }

        Latin1(PageContent.Of(page)).Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1,
            "the refusal painted nothing, so the page holds the outer group alone");
        GroupContentOf(page).Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1,
            "the outer group holds the inner one alone");
    }

    [Test]
    public void DisposingAGroupTwicePaintsItOnce()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var group = gfx.BeginTransparencyGroup(Bounds, 0.5);
            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            group.Dispose();
            group.Dispose();
        }

        Latin1(PageContent.Of(page)).Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1);
    }

    [Test]
    public void DisposingTheGraphicsWithAGroupOpenPaintsTheGroup()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        var gfx = XGraphics.FromPdfPage(page);
        var outer = gfx.BeginTransparencyGroup(Bounds, 0.5);
        var inner = gfx.BeginTransparencyGroup(Bounds, 0.5);
        gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);

        gfx.Dispose();
        inner.Dispose();
        outer.Dispose();

        Latin1(PageContent.Of(page)).Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1);
        var outerContent = GroupContentOf(page);
        outerContent.Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1);
        UnrestoredSaves(outerContent).Should().Be(0);
    }

    [Test]
    public void SavingWithTheGraphicsNeverDisposedPaintsTheGroupToo()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        var gfx = XGraphics.FromPdfPage(page);
        var group = gfx.BeginTransparencyGroup(Bounds, 0.5);
        gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);

        document.Save(Stream.Null, false);
        group.Dispose();

        Latin1(PageContent.Of(page)).Split('\n').Count(line => line.EndsWith(" Do")).Should().Be(1);
    }

    [Test]
    public void AGroupNothingIsDrawnInLeavesThePageAsItWas()
    {
        var never = ContentOf(gfx => gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10), out var neverPage);
        var empty = ContentOf(gfx =>
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                gfx.BlendMode = XBlendMode.Multiply;

            using (gfx.BeginTransparencyGroup(new XRect(0, 0, 0, 100), 0.5))
                gfx.DrawRectangle(XBrushes.Blue, 0, 0, 10, 10);

            gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }, out var emptyPage);

        empty.Should().Be(never);
        emptyPage.Resources.Elements.ContainsKey("/XObject").Should().BeFalse();
        emptyPage.Elements.ContainsKey("/Group").Should().Be(neverPage.Elements.ContainsKey("/Group"));
    }

    [Test]
    public void MarkedContentAndAnArtifactOpenedInsideAreRefusedAndSayWhy()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using var gfx = XGraphics.FromPdfPage(page);
        var element = document.Structure.CreateElement(PdfTag.P, null);

        using (gfx.BeginTransparencyGroup(Bounds))
        {
            var byTag = () => gfx.BeginMarkedContent(PdfTag.P);
            var byElement = () => gfx.BeginMarkedContent(element);
            var artifact = () => gfx.BeginArtifact();

            byTag.Should().Throw<InvalidOperationException>().WithMessage("*inside a transparency group*");
            byElement.Should().Throw<InvalidOperationException>().WithMessage("*inside a transparency group*");
            artifact.Should().Throw<InvalidOperationException>().WithMessage("*inside a transparency group*");
        }
    }

    [Test]
    public void AMarkedContentScopeCannotBeClosedBeforeAGroupOpenedInsideIt()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var marked = gfx.BeginMarkedContent(PdfTag.P);
        var artifact = gfx.BeginArtifact();
        var group = gfx.BeginTransparencyGroup(Bounds);

        var closingTheArtifact = () => artifact.Dispose();
        var closingTheMarks = () => marked.Dispose();

        closingTheArtifact.Should().Throw<InvalidOperationException>().WithMessage("*transparency group*still open*");
        closingTheMarks.Should().Throw<InvalidOperationException>().WithMessage("*transparency group*still open*");

        group.Dispose();
        artifact.Dispose();
        marked.Dispose();
    }

    // ISO 32000-1 14.7.4.2: a form painted within a marked-content sequence is content of that
    // sequence's element as a whole, and then the form itself carries no marks and no
    // /StructParents.
    [Test]
    public void AGroupOpenedInsideMarkedContentIsPaintedWithinThatSequenceAndCarriesNoMarksItself()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            using (gfx.BeginMarkedContent(PdfTag.P))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                gfx.DrawString("faded", new XFont("Liberation Sans", 12), XBrushes.Black, 10, 20);
        }

        var content = Latin1(PageContent.Of(page));
        var opened = content.IndexOf("BDC", StringComparison.Ordinal);
        var painted = content.IndexOf(" Do", StringComparison.Ordinal);
        var closed = content.IndexOf("EMC", StringComparison.Ordinal);
        opened.Should().BeGreaterThan(-1);
        painted.Should().BeGreaterThan(opened);
        closed.Should().BeGreaterThan(painted);

        GroupOf(page).Elements.ContainsKey("/StructParents").Should().BeFalse();
        GroupContentOf(page).Should().NotContain("BDC").And.NotContain("MCID");
    }

    [Test]
    public void ALinkAddedInsideAGroupIsPlacedOnThePage()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using var gfx = XGraphics.FromPdfPage(page);
        gfx.TranslateTransform(100, 50);
        var area = new XRect(10, 20, 30, 40);
        var outside = gfx.Transformer.WorldToDefaultPage(area);

        using (gfx.BeginTransparencyGroup(new XRect(0, 0, 200, 200), 0.5))
        {
            gfx.Transformer.WorldToDefaultPage(area).Should().Be(outside);
            gfx.PdfPage.Should().BeSameAs(page);
            gfx.AddWebLink(area, "https://example.invalid/");
        }

        var placed = page.Annotations[0].Rectangle;
        placed.X1.Should().BeApproximately(outside.X, 1e-9);
        placed.Y1.Should().BeApproximately(outside.Y, 1e-9);
        placed.Width.Should().BeApproximately(30, 1e-9);
    }

    [Test]
    public void TheGroupSaysWhetherItIsIsolatedAndThePageIsGivenAGroupOfItsOwn()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            using (gfx.BeginTransparencyGroup(Bounds, 1, isolated: false))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
            using (gfx.BeginTransparencyGroup(Bounds))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        document.Save(Stream.Null, false);

        var groups = FormsOf(page).Select(form => form.Elements.GetDictionary("/Group")!).ToList();
        groups.Should().HaveCount(2);
        groups.Should().OnlyContain(group => group.Elements.GetName("/S") == "/Transparency");
        groups.Select(group => group.Elements.GetBoolean("/I")).Should().Equal(false, true);
        page.Elements.GetDictionary("/Group").Should().NotBeNull();
    }

    [Test]
    public void ADocumentOfAVersionBeforeTransparencyGetsTheContentAndNoGroup()
    {
        var document = new PdfDocument { Version = 13 };
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        GroupOf(page).Elements.ContainsKey("/Group").Should().BeFalse();
        Latin1(PageContent.Of(page)).Should().Contain(" Do").And.NotContain(" gs");
        GroupContentOf(page).Should().Contain("re");
    }

    [Test]
    public void PdfA1RefusesAGroupEvenAtFullOpacity()
    {
        var saving = SavingWithAGroup(PdfAConformance.PdfA1B);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-1 forbids transparency*page 1*");
    }

    [Test]
    public void PdfA2AllowsAGroup() => SavingWithAGroup(PdfAConformance.PdfA2B).Should().NotThrow();

    private static Action SavingWithAGroup(PdfAConformance conformance)
    {
        var document = new PdfDocument();
        document.Options.Conformance = conformance;
        document.Info.Title = "Transparency group";
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            using (gfx.BeginTransparencyGroup(Bounds))
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 10, 10);
        }

        return () => document.Save(Stream.Null, false);
    }

    private static string ContentOf(Action<XGraphics> draw, out PdfPage page)
    {
        var document = new PdfDocument();
        page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
            draw(gfx);

        document.Save(Stream.Null, false);
        return Latin1(PageContent.Of(page));
    }

    private static PdfDictionary[] FormsOf(PdfDictionary pageOrForm)
    {
        var xObjects = pageOrForm.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
        return xObjects == null
            ? []
            : [..xObjects.Elements.KeyNames.Select(name => xObjects.Elements.GetDictionary(name.Value)!)];
    }

    private static PdfDictionary GroupOf(PdfDictionary pageOrForm) => FormsOf(pageOrForm).Single();

    private static string GroupContentOf(PdfDictionary pageOrForm) =>
        Latin1(GroupOf(pageOrForm).Stream.UnfilteredValue);

    private static int UnrestoredSaves(string content)
    {
        var lines = content.Split('\n');
        return lines.Count(line => line == "q") - lines.Count(line => line == "Q");
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
