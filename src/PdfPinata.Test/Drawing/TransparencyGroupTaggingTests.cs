using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   Marked content opened inside a transparency group. A group is a form XObject, which numbers
///   its marks itself, so the structure tree names each one through the form (ISO 32000-1
///   14.7.4.2 and 14.7.4.4). A test of what was written reads the saved file back: the tree, the
///   parent tree and the text each content item marks.
/// </summary>
public class TransparencyGroupTaggingTests
{
    private static readonly XRect Bounds = new(0, 0, 400, 400);

    [Test]
    public void TextTaggedInsideAGroupIsFoundThroughTheGroupsFormInTheStructureTree()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginMarkedContent(PdfTag.P))
                Say(gfx, "faded");
        });

        var page = saved.Pages[0];
        var group = FormsOf(page).Single();
        var paragraph = ElementsOf(saved).Single();
        var item = paragraph.Elements.GetArray("/K").Elements.GetDictionary(0);

        item.Elements.GetName("/Type").Should().Be("/MCR");
        item.Elements.GetDictionary("/Stm").Should().BeSameAs(group, "the mark is in the group's content, not the page's");
        item.Elements["/Stm"].Should().BeOfType<PdfReference>("ISO 32000-1 Table 324 wants an indirect reference");
        item.Elements.GetDictionary("/Pg").Should().BeSameAs(page);
        item.Elements.GetInteger("/MCID").Should().Be(0);

        ParentOf(saved, group, 0).Should().BeSameAs(paragraph, "the parent tree leads from the mark back to its element");
        Reading(saved).Should().Equal("P group: faded");

        Latin1(PageContent.Of(page)).Should().NotContain("BDC", "the page's own content holds no mark");
        page.Elements.ContainsKey("/StructParents").Should().BeTrue("a page whose only marks are in a group is still in the tree");
        page.Elements.GetName("/Tabs").Should().Be("/S");
    }

    [Test]
    public void TheTreeReadsInTheOrderTheScopesWereOpenedInAcrossPageGroupAndPage()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginMarkedContent(PdfTag.H1))
                Say(gfx, "one");

            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "two");
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "three");
            }

            using (gfx.BeginMarkedContent(PdfTag.P))
                Say(gfx, "four");
        });

        Reading(saved).Should().Equal("H1 page: one", "P group: two", "P group: three", "P page: four");
        EveryMarkLeadsBackToItsElement(saved);
    }

    [Test]
    public void AnElementOwnsContentInsideAGroupAndOutsideIt()
    {
        var saved = Drawn((gfx, document) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);

            using (gfx.BeginMarkedContent(paragraph))
                Say(gfx, "before");

            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginMarkedContent(paragraph))
                Say(gfx, "inside");

            using (gfx.BeginMarkedContent(paragraph))
                Say(gfx, "after");
        });

        ElementsOf(saved).Should().ContainSingle();
        Reading(saved).Should().Equal("P page: before", "P group: inside", "P page: after");
        EveryMarkLeadsBackToItsElement(saved);
    }

    // The Do that paints a form holding marks may not lie inside a sequence, and no content may lie
    // inside two (ISO 32000-1 14.7.4.2 and 14.7.4.1). So the paragraph's sequence ends before the
    // group is painted, and what the group draws outside the span is the paragraph's in the form.
    [Test]
    public void AScopeOpenAroundAGroupIsSuspendedOnceTheGroupHoldsMarksOfItsOwn()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginMarkedContent(PdfTag.P))
            {
                Say(gfx, "before");
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                {
                    Say(gfx, "intro");
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        Say(gfx, "span");
                    Say(gfx, "outro");
                }

                Say(gfx, "after");
            }
        });

        Reading(saved).Should().Equal(
            "P page: before", "P group: intro", "Span group: span", "P group: outro", "P page: after");
        EveryMarkLeadsBackToItsElement(saved);

        var page = saved.Pages[0];
        DepthAtEachDo(Latin1(PageContent.Of(page))).Should().Equal([0], "the group is painted outside every sequence");
        DeepestNesting(ContentOf(FormsOf(page).Single())).Should().Be(1, "no mark lies inside another");
        PdfTextExtractor.ExtractRuns(page).Should().OnlyContain(run => run.MarkedContentId != null,
            "everything drawn in the paragraph's scope is tagged, in the group or out of it");
    }

    [Test]
    public void AGroupInsideAGroupNumbersItsOwnMarksAndTheElementAroundBothGoesOnInEach()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginMarkedContent(PdfTag.P))
            {
                Say(gfx, "a");
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                {
                    Say(gfx, "b");
                    using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                    {
                        Say(gfx, "c");
                        using (gfx.BeginMarkedContent(PdfTag.Span))
                            Say(gfx, "d");
                        Say(gfx, "e");
                    }

                    Say(gfx, "f");
                }

                Say(gfx, "g");
            }
        });

        var page = saved.Pages[0];
        var outer = FormsOf(page).Single();
        var inner = FormsOf(outer).Single();

        Reading(saved, new() { [outer] = "outer", [inner] = "inner" }).Should().Equal(
            "P page: a", "P outer: b", "P inner: c", "Span inner: d", "P inner: e", "P outer: f", "P page: g");
        EveryMarkLeadsBackToItsElement(saved);

        DepthAtEachDo(Latin1(PageContent.Of(page))).Should().Equal(0);
        DepthAtEachDo(ContentOf(outer)).Should().Equal(0);
        outer.Elements.GetInteger("/StructParents").Should().NotBe(inner.Elements.GetInteger("/StructParents"));
    }

    [Test]
    public void AGroupThatOnlyHoldsAnotherGroupHasNoPlaceInTheParentTree()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginMarkedContent(PdfTag.Section))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginMarkedContent(PdfTag.P))
                Say(gfx, "deep");
        });

        var page = saved.Pages[0];
        var outer = FormsOf(page).Single();
        var inner = FormsOf(outer).Single();

        outer.Elements.ContainsKey("/StructParents").Should().BeFalse("it has no mark of its own");
        inner.Elements.ContainsKey("/StructParents").Should().BeTrue();
        ContentOf(outer).Should().NotContain("BDC");
        Latin1(PageContent.Of(page)).Should().NotContain("BDC",
            "the section drew nothing before the groups, so its sequence on the page is taken back");
        Reading(saved).Should().Equal("P group: deep");
        EveryMarkLeadsBackToItsElement(saved);
        ParentTreeKeys(saved).Should().Equal(
            page.Elements.GetInteger("/StructParents"), inner.Elements.GetInteger("/StructParents"));
    }

    // The section's sequence is reopened in the group after the paragraph and on the page after
    // the group, and nothing is drawn in either. Both are taken back with their identifiers.
    [Test]
    public void ASequenceReopenedAfterAGroupAndLeftEmptyIsTakenBackWithItsIdentifier()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginMarkedContent(PdfTag.Section))
            {
                Say(gfx, "lead");
                using (gfx.BeginTransparencyGroup(Bounds, 0.5))
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "body");
            }
        });

        var page = saved.Pages[0];
        var group = FormsOf(page).Single();

        Reading(saved).Should().Equal("Sect page: lead", "P group: body");
        Occurrences(Latin1(PageContent.Of(page)), "BDC").Should().Be(1);
        Occurrences(ContentOf(group), "BDC").Should().Be(1);
        ParentsOf(saved, page).Should().HaveCount(1);
        ParentsOf(saved, group).Should().HaveCount(1);
    }

    [Test]
    public void AnArtifactInsideAGroupIsWrittenInTheGroupAndJoinsNoElement()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                using (gfx.BeginArtifact())
                    Say(gfx, "furniture");
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "content");
            }
        });

        var page = saved.Pages[0];
        ContentOf(FormsOf(page).Single()).Should().Contain("/Artifact BMC");
        Reading(saved).Should().Equal("P group: content");

        var furniture = PdfTextExtractor.ExtractRuns(page).Single(run => run.Text == "furniture");
        furniture.IsArtifact.Should().BeTrue();
        furniture.MarkedContentId.Should().BeNull();
    }

    [Test]
    public void MarkedContentIsRefusedInAGroupWhileAnArtifactIsOpenAroundTheGroupOrInsideIt()
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        var existing = document.Structure.CreateElement(PdfTag.P);

        using (gfx.BeginArtifact())
        using (gfx.BeginTransparencyGroup(Bounds))
        {
            var byTag = () => gfx.BeginMarkedContent(PdfTag.P);
            var byElement = () => gfx.BeginMarkedContent(existing);

            byTag.Should().Throw<InvalidOperationException>().WithMessage("*while an artifact is open*");
            byElement.Should().Throw<InvalidOperationException>().WithMessage("*while an artifact is open*");
        }

        using (gfx.BeginTransparencyGroup(Bounds))
        {
            using (gfx.BeginArtifact())
            {
                var inside = () => gfx.BeginMarkedContent(PdfTag.P);
                inside.Should().Throw<InvalidOperationException>().WithMessage("*while an artifact is open*");
            }

            using (gfx.BeginMarkedContent(existing))
                Say(gfx, "after the artifact");
        }

        document.Structure.Root.Elements.GetArray("/K").Elements.Count.Should().Be(1,
            "a refused scope leaves no element behind");
    }

    [Test]
    public void AGroupWithNoAreaLeavesNothingOfItsMarkedContentBehind()
    {
        var saved = Drawn((gfx, _) =>
        {
            using (gfx.BeginTransparencyGroup(new XRect(10, 10, 0, 50)))
            {
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "unseen");

                using (gfx.BeginTransparencyGroup(Bounds))
                using (gfx.BeginMarkedContent(PdfTag.P))
                    Say(gfx, "unseen too");
            }
        });

        saved.Internals.Catalog.Elements.ContainsKey("/StructTreeRoot").Should().BeFalse(
            "nothing was tagged, so the document is not a tagged one");
        FormsOf(saved.Pages[0]).Should().BeEmpty();
    }

    [Test]
    public void AGroupWithNoAreaAddsNoContentItemToAnElementThatAlreadyExists()
    {
        var saved = Drawn((gfx, document) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "seen");
                using (gfx.BeginTransparencyGroup(new XRect(10, 10, 50, 0)))
                {
                    using (gfx.BeginMarkedContent(paragraph))
                        Say(gfx, "unseen");
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        Say(gfx, "unseen");
                }
            }
        });

        Reading(saved).Should().Equal("P page: seen");
        ElementsOf(saved).Should().ContainSingle("the span was never made");
        ParentTreeKeys(saved).Should().Equal(saved.Pages[0].Elements.GetInteger("/StructParents"));
    }

    [Test]
    public void AGroupCannotBeClosedBeforeAScopeOpenedInsideIt()
    {
        using var gfx = XGraphics.FromPdfPage(new PdfDocument().AddPage());
        var group = gfx.BeginTransparencyGroup(Bounds);
        var marked = gfx.BeginMarkedContent(PdfTag.P);

        var closingTheGroup = () => group.Dispose();
        closingTheGroup.Should().Throw<InvalidOperationException>().WithMessage("*opened inside this transparency group*still open*");

        marked.Dispose();
        var artifact = gfx.BeginArtifact();
        closingTheGroup.Should().Throw<InvalidOperationException>().WithMessage("*opened inside this transparency group*still open*");

        artifact.Dispose();
        group.Dispose();
    }

    [Test]
    public void AnElementGoesOnInAGroupOnTheNextPage()
    {
        var document = new PdfDocument();
        var paragraph = document.Structure.CreateElement(PdfTag.P);

        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        using (gfx.BeginTransparencyGroup(Bounds, 0.5))
        using (gfx.BeginMarkedContent(paragraph))
            Say(gfx, "one");

        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            using (gfx.BeginMarkedContent(paragraph))
                Say(gfx, "two");

            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginMarkedContent(paragraph))
                Say(gfx, "three");
        }

        var saved = Saved.Open(Saved.Bytes(document));
        var first = FormsOf(saved.Pages[0]).Single();
        var second = FormsOf(saved.Pages[1]).Single();

        Reading(saved, new() { [first] = "first group", [second] = "second group" }).Should().Equal(
            "P first group: one", "P page: two", "P second group: three");
        EveryMarkLeadsBackToItsElement(saved);

        var items = ElementsOf(saved).Single().Elements.GetArray("/K");
        items.Elements.GetDictionary(0).Elements.GetDictionary("/Pg").Should().BeSameAs(saved.Pages[0]);
        items.Elements.GetDictionary(2).Elements.GetDictionary("/Pg").Should().BeSameAs(saved.Pages[1]);
    }

    [Test]
    public void MarkedContentInAGroupOnAFormIsRefusedAsItIsOnTheFormItself()
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromForm(new XForm(document, new XSize(100, 100)));

        using (gfx.BeginTransparencyGroup(new XRect(0, 0, 100, 100)))
        {
            var marking = () => gfx.BeginMarkedContent(PdfTag.P);
            marking.Should().Throw<InvalidOperationException>().WithMessage("*not to a form*");
        }
    }

    // A property list is written out in the operator, so the group's resources need no
    // /Properties for a reader to find the replacement text in.
    [Test]
    public void ActualTextOfAnElementIsWrittenWithTheMarkInTheGroup()
    {
        var saved = Drawn((gfx, document) =>
        {
            var word = document.Structure.CreateElement(PdfTag.Span);
            word.ActualText = "whole";

            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginMarkedContent(word))
                Say(gfx, "who-");
        });

        var page = saved.Pages[0];
        var group = FormsOf(page).Single();

        group.Elements.GetDictionary("/Resources").Elements.ContainsKey("/Properties").Should().BeFalse();
        PdfTextExtractor.ExtractRuns(page).Single().ActualText.Should().Be("whole");
    }

    // The element's sequence on the page holds nothing: everything in its scope was drawn in the
    // group. Left there, it would keep the replacement text, and the sequence in the group that
    // holds the glyphs would say they stand for nothing.
    [Test]
    public void ActualTextGoesWithTheFirstThingAnElementDrawsWhenThatIsInAGroup()
    {
        var saved = Drawn((gfx, document) =>
        {
            var word = document.Structure.CreateElement(PdfTag.Span);
            word.ActualText = "whole";

            using (gfx.BeginMarkedContent(word))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            {
                Say(gfx, "who-");
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, " and ");
                Say(gfx, "le");
            }
        });

        var page = saved.Pages[0];

        PdfTextExtractor.ExtractRuns(page).Select(run => run.ActualText).Should().Equal("whole", null, "");
        Latin1(PageContent.Of(page)).Should().NotContain("BDC",
            "the sequence that held nothing is taken back, not left holding the replacement text");
        Reading(saved).Should().Equal("Span group: who-", "Span group:  and ", "Span group: le");
        EveryMarkLeadsBackToItsElement(saved);
    }

    // The paragraph's sequence on the page holds nothing and would be taken back, but the paragraph
    // has gained a child since, so the tree will not let the mark go. The operator has to stay
    // then, or the tree names a mark the page does not hold.
    [Test]
    public void ASequenceTheTreeWillNotLetGoKeepsItsOperator()
    {
        var saved = Drawn((gfx, document) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);

            using (gfx.BeginMarkedContent(paragraph))
            using (gfx.BeginTransparencyGroup(Bounds, 0.5))
            using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.Span, paragraph)))
                Say(gfx, "child");
        });

        var page = saved.Pages[0];
        var onThePage = ItemsOf(saved).Where(item => item.Stream == null).ToList();
        var content = Latin1(PageContent.Of(page));

        onThePage.Should().ContainSingle();
        Occurrences(content, "BDC").Should().Be(1);
        Occurrences(content, "EMC").Should().Be(1);
        EveryMarkLeadsBackToItsElement(saved);
    }

    [Test]
    public void ADocumentWithTaggedTextInAGroupMayClaimPdfUa()
    {
        var document = new PdfDocument();
        document.Info.Title = "Tagged group";
        document.Structure.Language = "en-GB";
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        using (gfx.BeginTransparencyGroup(Bounds, 0.5))
        using (gfx.BeginMarkedContent(PdfTag.P))
            Say(gfx, "faded");

        var saving = () => document.Save(Stream.Null, false);

        saving.Should().NotThrow();
    }

    // Disposing the XGraphics closes the groups left open, and each form has to come out with
    // its own sequences ended, whatever the caller left open inside it. Nothing is left to close
    // a sequence opened after that, so the element does not go on on the page.
    [Test]
    public void AGroupClosedByDisposingTheGraphicsEndsTheSequenceLeftOpenInIt()
    {
        var document = new PdfDocument();
        var gfx = XGraphics.FromPdfPage(document.AddPage());
        gfx.BeginTransparencyGroup(Bounds, 0.5);
        gfx.BeginMarkedContent(PdfTag.P);
        Say(gfx, "left open");

        gfx.Dispose();

        var saved = Saved.Open(Saved.Bytes(document));
        var page = saved.Pages[0];
        var content = ContentOf(FormsOf(page).Single());
        Occurrences(content, "BDC").Should().Be(1);
        Occurrences(content, "EMC").Should().Be(1);
        Latin1(PageContent.Of(page)).Should().NotContain("BDC", "no sequence is opened that nothing will close");
        Reading(saved).Should().Equal("P group: left open");
        EveryMarkLeadsBackToItsElement(saved);
    }

    [Test]
    public void AGroupClosedByDisposingTheGraphicsEndsTheArtifactLeftOpenInItAndNoOther()
    {
        var document = new PdfDocument();
        var gfx = XGraphics.FromPdfPage(document.AddPage());
        gfx.BeginArtifact();
        gfx.BeginTransparencyGroup(Bounds, 0.5);
        gfx.BeginArtifact();
        Say(gfx, "left open");

        gfx.Dispose();

        var content = ContentOf(FormsOf(Saved.Open(Saved.Bytes(document)).Pages[0]).Single());
        Occurrences(content, "/Artifact BMC").Should().Be(1);
        Occurrences(content, "EMC").Should().Be(1, "the artifact open around the group is not the form's to end");
    }

    private static PdfDocument Drawn(Action<XGraphics, PdfDocument> draw)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            draw(gfx, document);

        return Saved.Open(Saved.Bytes(document));
    }

    private static void Say(XGraphics gfx, string text) =>
        gfx.DrawString(text, new XFont("Arial", 12), XBrushes.Black, 20, 40);

    /// <summary>
    ///   What the structure tree says the document reads as: one line for each content item, in
    ///   the order the tree lists them, with the element's type, the content stream the item is
    ///   in and the text the item marks there.
    /// </summary>
    private static List<string> Reading(PdfDocument document, Dictionary<PdfDictionary, string> streamNames = null)
    {
        var runs = Enumerable.Range(0, document.PageCount).Select(index => document.Pages[index])
            .ToDictionary(page => (PdfDictionary)page, page => PdfTextExtractor.ExtractRuns(page));

        return [..ItemsOf(document).Select(item =>
        {
            var text = string.Concat(runs[item.Page]
                .Where(run => run.MarkedContentId == item.Mcid && run.MarkedContentStream == item.Stream)
                .Select(run => run.Text));
            var stream = item.Stream == null ? "page"
                : streamNames != null ? streamNames[item.Stream] : "group";

            return $"{item.Element.Elements.GetName("/S")[1..]} {stream}: {text}";
        })];
    }

    /// <summary>
    ///   Asserts that the parent tree answers, for every content item of every element, the
    ///   element that lists it: the way a reader goes from a mark back to what it means.
    /// </summary>
    private static void EveryMarkLeadsBackToItsElement(PdfDocument document)
    {
        var items = ItemsOf(document).ToList();
        items.Should().NotBeEmpty();
        foreach (var item in items)
            ParentOf(document, item.Stream ?? item.Page, item.Mcid).Should().BeSameAs(item.Element);
    }

    private sealed record Item(PdfDictionary Element, PdfDictionary Page, PdfDictionary Stream, int Mcid);

    private static IEnumerable<Item> ItemsOf(PdfDocument document) =>
        ItemsUnder(document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot"));

    private static IEnumerable<Item> ItemsUnder(PdfDictionary parent)
    {
        var kids = parent.Elements.GetArray("/K");
        for (var index = 0; kids != null && index < kids.Elements.Count; index++)
        {
            if (kids.Elements[index] is PdfPinata.Pdf.PdfInteger mcid)
            {
                yield return new Item(parent, parent.Elements.GetDictionary("/Pg"), null, mcid.Value);
                continue;
            }

            var kid = kids.Elements.GetDictionary(index);
            if (kid.Elements.GetName("/Type") == "/MCR")
            {
                yield return new Item(parent, kid.Elements.GetDictionary("/Pg") ?? parent.Elements.GetDictionary("/Pg"),
                    kid.Elements.GetDictionary("/Stm"), kid.Elements.GetInteger("/MCID"));
                continue;
            }

            foreach (var item in ItemsUnder(kid))
                yield return item;
        }
    }

    private static List<PdfDictionary> ElementsOf(PdfDocument document)
    {
        var found = new List<PdfDictionary>();
        Collect(document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot"));
        return found;

        void Collect(PdfDictionary parent)
        {
            var kids = parent.Elements.GetArray("/K");
            for (var index = 0; kids != null && index < kids.Elements.Count; index++)
            {
                if (kids.Elements.GetDictionary(index) is { } kid && kid.Elements.GetName("/Type") == "/StructElem")
                {
                    found.Add(kid);
                    Collect(kid);
                }
            }
        }
    }

    /// <summary>
    ///   The elements the parent tree files under a page's or a form's <c>/StructParents</c>, by
    ///   marked-content identifier.
    /// </summary>
    private static PdfArray ParentsOf(PdfDocument document, PdfDictionary pageOrForm)
    {
        var key = pageOrForm.Elements.GetInteger("/StructParents");
        var numbers = document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot")
            .Elements.GetDictionary("/ParentTree").Elements.GetArray("/Nums");

        for (var index = 0; index < numbers.Elements.Count; index += 2)
        {
            if (numbers.Elements.GetInteger(index) == key)
                return numbers.Elements.GetArray(index + 1);
        }

        throw new InvalidOperationException("The parent tree has no entry under " + key + ".");
    }

    private static PdfDictionary ParentOf(PdfDocument document, PdfDictionary pageOrForm, int mcid) =>
        ParentsOf(document, pageOrForm).Elements.GetDictionary(mcid);

    private static List<int> ParentTreeKeys(PdfDocument document)
    {
        var numbers = document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot")
            .Elements.GetDictionary("/ParentTree").Elements.GetArray("/Nums");

        return [..Enumerable.Range(0, numbers.Elements.Count / 2).Select(index => numbers.Elements.GetInteger(index * 2))];
    }

    private static PdfDictionary[] FormsOf(PdfDictionary pageOrForm)
    {
        var xObjects = pageOrForm.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
        return xObjects == null
            ? []
            : [..xObjects.Elements.KeyNames.Select(name => xObjects.Elements.GetDictionary(name.Value)!)];
    }

    private static string ContentOf(PdfDictionary form) => Latin1(form.Stream.UnfilteredValue);

    /// <summary>How many marked-content sequences are open at each <c>Do</c> of a content stream.</summary>
    private static List<int> DepthAtEachDo(string content)
    {
        var depths = new List<int>();
        var depth = 0;
        foreach (var line in content.Split('\n'))
        {
            if (line.EndsWith("BDC", StringComparison.Ordinal) || line.EndsWith("BMC", StringComparison.Ordinal))
                depth++;
            else if (line == "EMC")
                depth--;
            else if (line.EndsWith(" Do", StringComparison.Ordinal))
                depths.Add(depth);
        }

        return depths;
    }

    private static int DeepestNesting(string content)
    {
        var deepest = 0;
        var depth = 0;
        foreach (var line in content.Split('\n'))
        {
            if (line.EndsWith("BDC", StringComparison.Ordinal) || line.EndsWith("BMC", StringComparison.Ordinal))
                deepest = Math.Max(deepest, ++depth);
            else if (line == "EMC")
                depth--;
        }

        return deepest;
    }

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
