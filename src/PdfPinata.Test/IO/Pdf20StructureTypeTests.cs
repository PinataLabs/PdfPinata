using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   The structure types PDF 2.0 adds, the namespace they belong to and a caller's own namespaces
///   (ISO 32000-2 14.7.4 and 14.8.6).
/// </summary>
public class Pdf20StructureTypeTests
{
    private const string Pdf2 = "http://iso.org/pdf2/ssn";

    [Test]
    public void ASecondSaveNamesTheNamespaceTheStructureTreeStillLists()
    {
        var document = Tagged(out var root);
        document.Version = 20;
        document.Structure.CreateElement(PdfTag.Note, root);

        Saved.Bytes(document);
        var saved = Saved.Open(Saved.Bytes(document));

        var listed = Namespaces(saved).Elements.Cast<PdfReference>().ToList();
        listed.Should().ContainSingle();
        Kid(saved).Elements["/NS"].Should().BeSameAs(listed[0]);
        Kid(saved, 0).Elements["/NS"].Should().BeSameAs(listed[0]);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ADocumentElementThatIsNotTheOnlyOneNamesNoNamespace(bool savedBefore)
    {
        var document = Tagged(out _);
        document.Version = 20;
        if (savedBefore)
            Saved.Bytes(document);
        document.Structure.CreateElement(PdfTag.Part);

        var saved = Saved.Open(Saved.Bytes(document));

        Namespaces(saved).Elements.Count.Should().Be(1);
        Kid(saved).Elements.ContainsKey("/NS").Should().BeFalse("an earlier save decides nothing for this one");
    }

    private static readonly string[] NewTypes =
        ["/DocumentFragment", "/Aside", "/Title", "/Sub", "/Em", "/Strong", "/H7"];

    [Test]
    public void EachPdf20TypeIsWrittenInThePdf20NamespaceAndMakesTheDocumentPdf20()
    {
        var document = Tagged(out var root);
        PdfTag[] tags =
        [
            PdfTag.DocumentFragment, PdfTag.Aside, PdfTag.Title, PdfTag.Sub, PdfTag.Em, PdfTag.Strong,
            PdfTag.Heading(7)
        ];
        foreach (var tag in tags)
            document.Structure.CreateElement(tag, root);

        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(20, "naming a PDF 2.0 type is asking for PDF 2.0");
        var listed = Namespaces(saved).Elements.Cast<PdfReference>().Should().ContainSingle().Subject;
        ((PdfDictionary)listed.Value).Elements.GetString("/NS").Should().Be(Pdf2);
        var elements = Enumerable.Range(0, NewTypes.Length).Select(index => Kid(saved, index)).ToList();
        elements.Select(element => element.Elements.GetName("/S")).Should().Equal(NewTypes);
        elements.Should().OnlyContain(element => ReferenceEquals(element.Elements["/NS"], listed));
    }

    [Test]
    public void ATypeBothVersionsDefineNamesNoNamespaceAndLeavesTheVersionAlone()
    {
        var document = Tagged(out var root);
        var heading = document.Structure.CreateElement(PdfTag.Heading(6), root);

        heading.Tag.Should().Be(PdfTag.H6);
        heading.Namespace.Should().BeNull();
        document.Version.Should().Be(14);
        Namespaces(Saved.Open(Saved.Bytes(document))).Should().BeNull();
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public void AHeadingLevelBelowOneIsRefused(int level)
    {
        var naming = () => PdfTag.Heading(level);

        naming.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public void ACallersNamespaceIsListedWithItsRoleMap()
    {
        var document = Tagged(out var root);
        var own = document.Structure.AddNamespace("https://example.com/ns/invoice");
        own.RoleMap["Total"] = PdfTag.P;
        own.RoleMap["/Caveat"] = PdfTag.Aside;
        document.Structure.CreateElement(new PdfTag("Total"), root).Namespace = own;

        document.Version.Should().Be(20, "namespaces come from PDF 2.0");
        document.Structure.AddNamespace("https://example.com/ns/invoice").Should().BeSameAs(own);
        var saved = Saved.Open(Saved.Bytes(document));

        var listed = Namespaces(saved).Elements.Cast<PdfReference>().ToList();
        var mine = listed.Single(reference => NameOf(reference) == "https://example.com/ns/invoice");
        var pdf2 = listed.Single(reference => NameOf(reference) == Pdf2);
        Kid(saved, 0).Elements["/NS"].Should().BeSameAs(mine);

        var map = ((PdfDictionary)mine.Value).Elements.GetDictionary("/RoleMapNS");
        map.Elements.GetName("/Total").Should().Be("/P");
        var caveat = map.Elements.GetArray("/Caveat");
        caveat.Elements.GetName(0).Should().Be("/Aside");
        caveat.Elements[1].Should().BeSameAs(pdf2);
    }

    [Test]
    public void ACallersNamespaceKeepsItsOwnTypesThatPdf20AlsoNames()
    {
        var document = Tagged(out var root);
        var own = document.Structure.AddNamespace("https://example.com/ns/book");
        var title = document.Structure.CreateElement(PdfTag.Title, root);
        var note = document.Structure.CreateElement(PdfTag.Note, root);
        title.Namespace = own;
        note.Namespace = own;

        var saved = Saved.Open(Saved.Bytes(document));

        var mine = Namespaces(saved).Elements.Cast<PdfReference>()
            .Single(reference => NameOf(reference) != Pdf2);
        Kid(saved, 0).Elements["/NS"].Should().BeSameAs(mine);
        Kid(saved, 1).Elements["/NS"].Should().BeSameAs(mine);
        Kid(saved, 1).Elements.GetName("/S").Should().Be("/Note", "it is their type, not PDF 1.7's");
    }

    [Test]
    public void TakingTheNamespaceOffAPdf20TypePutsItBackInThePdf20One()
    {
        var document = Tagged(out var root);
        var title = document.Structure.CreateElement(PdfTag.Title, root);
        title.Namespace = document.Structure.AddNamespace("https://example.com/ns/book");

        title.Namespace = null;

        Saved.Bytes(document);
        title.Namespace.Name.Should().Be(Pdf2);
    }

    [Test]
    public void ANamespaceOfAnotherDocumentIsRefused()
    {
        var other = new PdfDocument().Structure.AddNamespace("https://example.com/ns/book");
        var document = Tagged(out var root);

        var naming = () => root.Namespace = other;

        naming.Should().Throw<ArgumentException>();
        document.Version.Should().Be(14);
    }

    [Test]
    public void AnArchivalClaimIsRefusedForADocumentWithAPdf20Type()
    {
        var document = Tagged(out var root);
        var emphasis = document.Structure.CreateElement(PdfTag.Em, root);
        document.Info.Title = "Archive";
        document.Options.Conformance = PdfAConformance.PdfA2A;

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PdfA2A*/Em*PDF 2.0*RoleMap*");
        document.Version.Should().BeLessThan(20, "a refused save leaves the version where it was");
        emphasis.Namespace.Should().BeNull();
    }

    [Test]
    public void TheValidatorAcceptsHeadingsDownToASeventhLevel()
    {
        var validating = () => PdfUaValidator.Validate(Headed(1, 2, 3, 4, 5, 6, 7, 2));

        validating.Should().NotThrow();
    }

    [Test]
    [Arguments(new[] { 1, 2, 3, 4, 5, 6, 8 }, "*level 8*skips level 7.*")]
    [Arguments(new[] { 1, 2, 3, 4, 5, 6, 7, 10 }, "*level 10*skips levels 8 to 9.*")]
    public void TheValidatorReportsALevelSkippedPastTheSixth(int[] levels, string message)
    {
        var validating = () => PdfUaValidator.Validate(Headed(levels));

        validating.Should().Throw<InvalidOperationException>().WithMessage(message);
    }

    [Test]
    public void TheTextOfPdf20ElementsIsExtractedInReadingOrder()
    {
        var document = new PdfDocument();
        var font = new XFont("Arial", 12);
        string[] words = ["fragment", "aside", "title", "sub", "em", "strong", "seventh"];
        PdfTag[] tags =
        [
            PdfTag.DocumentFragment, PdfTag.Aside, PdfTag.Title, PdfTag.Sub, PdfTag.Em, PdfTag.Strong,
            PdfTag.Heading(7)
        ];
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            for (var index = 0; index < tags.Length; index++)
            {
                using (gfx.BeginMarkedContent(tags[index]))
                    gfx.DrawString(words[index], font, XBrushes.Black, 40, 60 + (20 * index));
            }
        }

        var page = Saved.Open(Saved.Bytes(document)).Pages[0];

        var runs = PdfTextExtractor.ExtractRuns(page);
        runs.Select(run => run.Text).Should().Equal(words);
        runs.Select(run => run.Tag!.Value).Should().Equal(tags);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ANameTheRootRoleMapExplainsIsTheCallersOwnType(bool mappedBeforeTheElement)
    {
        var document = Tagged(out var root);
        document.Version = 17;

        if (mappedBeforeTheElement)
            document.Structure.Root.RoleMap["Title"] = "/P";
        var title = document.Structure.CreateElement(PdfTag.Title, root);
        if (!mappedBeforeTheElement)
            document.Structure.Root.RoleMap["/Title"] = "/P";
        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(17);
        title.Namespace.Should().BeNull();
        Kid(saved, 0).Elements.ContainsKey("/NS").Should().BeFalse();
        Namespaces(saved).Should().BeNull();
        TreeRoot(saved).Elements.GetDictionary("/RoleMap").Elements.GetName("/Title").Should().Be("/P");
    }

    [Test]
    public void AnElementIsPlacedAndIndexedHoweverDeepItIs()
    {
        var document = Tagged(out var parent);
        document.Version = 17;
        for (var depth = 0; depth < 200; depth++)
            parent = document.Structure.CreateElement(PdfTag.Section, parent);
        var title = document.Structure.CreateElement(PdfTag.Title, parent);
        title.Id = "deep";

        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(20);
        title.Namespace.Should().NotBeNull();
        TreeRoot(saved).Elements.ContainsKey("/IDTree").Should().BeTrue();
    }

    [Test]
    public void APdfUa1ClaimStandsWithATitleAndAnH7OfTheCallersOwn()
    {
        var document = Headed(1);
        var root = (PdfStructureElement)Kid(document);
        document.Structure.Root.RoleMap["Title"] = "/P";
        document.Structure.Root.RoleMap["H7"] = "/P";
        document.Structure.CreateElement(PdfTag.Title, root);
        document.Structure.CreateElement(new PdfTag("H7"), root);
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().BeLessThan(20);
        Kid(saved, 1).Elements.ContainsKey("/NS").Should().BeFalse();
    }

    [Test]
    public void APdfUa1ClaimIsRefusedForATypeOnlyPdf20Defines()
    {
        var document = Headed(1);
        document.Structure.CreateElement(PdfTag.Title, (PdfStructureElement)Kid(document));
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*/Title*PDF 2.0*RoleMap*");
        document.Version.Should().BeLessThan(20, "a refused save leaves the version where it was");
    }

    [Test]
    public void APdfUa1ClaimMadeAfterASaveIsRefusedForATypeOnlyPdf20Defines()
    {
        var document = Headed(1);
        document.Structure.CreateElement(PdfTag.Title, (PdfStructureElement)Kid(document));
        Saved.Bytes(document);
        document.Version = 17;
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PdfUA1*/Title*PDF 2.0*RoleMap*");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ACallersNamespaceMakesTheDocumentPdf20WhateverVersionWasSetAfterwards(bool savedBefore)
    {
        var document = Tagged(out var root);
        root.Namespace = document.Structure.AddNamespace("https://example.com/ns/book");
        if (savedBefore)
            Saved.Bytes(document);
        document.Version = 17;

        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(20);
        NameOf((PdfReference)Kid(saved).Elements["/NS"]).Should().Be("https://example.com/ns/book");
    }

    [Test]
    public void AnArchivalClaimIsRefusedForADocumentWithACallersNamespace()
    {
        var document = Tagged(out _);
        document.Structure.AddNamespace("https://example.com/ns/book");
        document.Version = 17;
        document.Info.Title = "Archive";
        document.Language = "en-GB";
        document.Options.Conformance = PdfAConformance.PdfA2A;

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>()
            .WithMessage("*PdfA2A*https://example.com/ns/book*PDF 2.0*");
        document.Version.Should().Be(17, "a refused save leaves the version where it was");
    }

    [Test]
    public void ASaveAtPdf17TakesBackWhatASaveAtPdf20Retagged()
    {
        var document = Tagged(out var root);
        document.Structure.CreateElement(PdfTag.Note, root).Id = "note1";
        document.Info.Title = "Archive";
        document.Language = "en-GB";
        document.Version = 20;
        Saved.Bytes(document);

        document.Version = 17;
        document.Options.Conformance = PdfAConformance.PdfA2A;
        var older = Saved.Open(Saved.Bytes(document));
        document.Options.Conformance = PdfAConformance.None;
        document.Version = 20;
        var newer = Saved.Open(Saved.Bytes(document));

        older.Version.Should().Be(17);
        Namespaces(older).Should().BeNull();
        Kid(older).Elements.ContainsKey("/NS").Should().BeFalse();
        Kid(older, 0).Elements.ContainsKey("/NS").Should().BeFalse();
        Kid(older, 0).Elements.GetName("/S").Should().Be("/Note");

        var listed = Namespaces(newer).Elements.Cast<PdfReference>().Should().ContainSingle().Subject;
        NameOf(listed).Should().Be(Pdf2);
        Kid(newer).Elements["/NS"].Should().BeSameAs(listed);
        Kid(newer, 0).Elements["/NS"].Should().BeSameAs(listed);
        Kid(newer, 0).Elements.GetName("/S").Should().Be("/FENote");
    }

    [Test]
    public void AFootnoteTypeTheCallerNamedIsNotTakenBack()
    {
        var document = Tagged(out var root);
        document.Structure.CreateElement(PdfTag.FootnoteOrEndnote, root);
        Saved.Bytes(document);
        document.Version = 17;

        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(20);
        Kid(saved, 0).Elements.GetName("/S").Should().Be("/FENote");
        Kid(saved, 0).Elements.ContainsKey("/NS").Should().BeTrue();
    }

    [Test]
    public void ANamespaceSetAfterASaveHoldsTheTypeTheCallerNamed()
    {
        var document = Tagged(out var root);
        var note = document.Structure.CreateElement(PdfTag.Note, root);
        document.Version = 20;
        Saved.Bytes(document);

        note.Namespace = document.Structure.AddNamespace("https://example.com/ns/book");

        note.Tag.Should().Be(PdfTag.Note);
        Kid(Saved.Open(Saved.Bytes(document)), 0).Elements.GetName("/S").Should().Be("/Note");
    }

    [Test]
    public void ANameMappedAfterASaveIsTheCallersOwnTypeAtTheNext()
    {
        var document = Tagged(out var root);
        document.Structure.CreateElement(PdfTag.Title, root);
        Saved.Bytes(document);
        document.Structure.Root.RoleMap["Title"] = "/P";
        document.Version = 17;

        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(17);
        Kid(saved, 0).Elements.ContainsKey("/NS").Should().BeFalse();
    }

    [Test]
    public void TheValidatorReadsATypeOfACallersNamespaceByThatNamespacesRoleMap()
    {
        var document = Headed(1);
        var own = document.Structure.AddNamespace("https://example.com/ns/book");
        own.RoleMap["H7"] = PdfTag.P;
        own.RoleMap["/Figure"] = PdfTag.P;
        foreach (var name in new[] { "H7", "Figure", "Note" })
            document.Structure.CreateElement(new PdfTag(name), (PdfStructureElement)Kid(document)).Namespace = own;
        document.Options.UAConformance = PdfUAConformance.PdfUA2;

        var saving = () => Saved.Bytes(document);

        saving.Should().NotThrow();
    }

    [Test]
    public void TheValidatorHoldsATypeOfACallersNamespaceToTheTypeItIsMappedOnto()
    {
        var document = Headed(1);
        var own = document.Structure.AddNamespace("https://example.com/ns/book");
        own.RoleMap["Chapter"] = PdfTag.H3;
        document.Structure.CreateElement(new PdfTag("Chapter"), (PdfStructureElement)Kid(document)).Namespace = own;

        var validating = () => PdfUaValidator.Validate(document);

        validating.Should().Throw<InvalidOperationException>().WithMessage("*level 3*skips level 2.*");
    }

    [Test]
    [Arguments("http://iso.org/pdf/ssn")]
    [Arguments(Pdf2)]
    public void TheValidatorReadsATypeOfAStandardNamespaceByItsName(string name)
    {
        var document = Headed(1);
        document.Structure.CreateElement(PdfTag.H3, (PdfStructureElement)Kid(document)).Namespace =
            document.Structure.AddNamespace(name);

        var validating = () => PdfUaValidator.Validate(document);

        validating.Should().Throw<InvalidOperationException>().WithMessage("*level 3*skips level 2.*");
    }

    [Test]
    public void ARoleMappedH7DoesNotHideALevelSkippedByATypeOfACallersNamespace()
    {
        var document = Headed(1);
        document.Structure.Root.RoleMap["H7"] = "/P";
        var own = document.Structure.AddNamespace("https://example.com/ns/book");
        own.RoleMap["Chapter"] = PdfTag.Heading(7);
        document.Structure.CreateElement(new PdfTag("Chapter"), (PdfStructureElement)Kid(document)).Namespace = own;

        var validating = () => PdfUaValidator.Validate(document);

        validating.Should().Throw<InvalidOperationException>().WithMessage("*level 7*skips levels 2 to 6.*");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ANamespaceTakenFromAnotherElementMakesTheDocumentPdf20(bool savedAsPdf17Between)
    {
        var document = Tagged(out var root);
        var paragraph = document.Structure.CreateElement(PdfTag.P, root);
        document.Version = 20;
        Saved.Bytes(document);
        var taken = root.Namespace;
        taken.Should().NotBeNull();
        document.Version = 17;
        if (savedAsPdf17Between)
            Saved.Bytes(document);

        paragraph.Namespace = taken;
        document.Version = 17;
        var saved = Saved.Open(Saved.Bytes(document));

        saved.Version.Should().Be(20);
        var listed = Namespaces(saved).Elements.Cast<PdfReference>().Should().ContainSingle().Subject;
        NameOf(listed).Should().Be(Pdf2);
        Kid(saved, 0).Elements["/NS"].Should().BeSameAs(listed);
    }

    [Test, Timeout(20_000)]
    public async Task AnArrayOfKidsThatHoldsItselfIsWalkedOnce()
    {
        var document = Tagged(out var root);
        var paragraph = document.Structure.CreateElement(PdfTag.P, root);
        var kids = new PdfArray(document);
        document.Internals.AddObject(kids);
        kids.Elements.Add(kids.Reference);
        kids.Elements.Add(paragraph.Reference);
        root.Elements["/K"] = kids.Reference;
        paragraph.Id = "found";

        var saved = await Interruptibly.Run(() => Saved.Open(Saved.Bytes(document)));

        TreeRoot(saved).Elements.ContainsKey("/IDTree").Should().BeTrue();
    }

    private static PdfDocument Headed(params int[] levels)
    {
        var document = Tagged(out var root);
        document.Info.Title = "Headings";
        document.ViewerPreferences.DisplayDocTitle = true;
        document.Language = "en-GB";
        foreach (var level in levels)
            document.Structure.CreateElement(PdfTag.Heading(level), root);
        Saved.Bytes(document);
        return document;
    }

    private static string NameOf(PdfReference ns) => ((PdfDictionary)ns.Value).Elements.GetString("/NS");

    private static PdfDocument Tagged(out PdfStructureElement root)
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        document.Structure.RegisterPage(page);
        root = document.Structure.CreateElement(PdfTag.Document);
        return document;
    }

    private static PdfDictionary TreeRoot(PdfDocument saved) =>
        saved.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot");

    private static PdfArray Namespaces(PdfDocument saved) => TreeRoot(saved).Elements.GetArray("/Namespaces");

    /// <summary>The element reached from the root's /Document child by the kid indexes given.</summary>
    private static PdfDictionary Kid(PdfDocument saved, params int[] path)
    {
        var element = TreeRoot(saved).Elements.GetArray("/K").Elements.GetDictionary(0);
        foreach (var index in path)
            element = element.Elements.GetArray("/K").Elements.GetDictionary(index);
        return element;
    }
}
