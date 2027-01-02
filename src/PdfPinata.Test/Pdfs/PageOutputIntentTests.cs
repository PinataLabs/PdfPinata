using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.IO;
using TUnit.Core;

namespace PdfPinata.Test.Pdfs;

/// <summary>
///   PDF 2.0 lets a page say what its own colours mean, through an <c>/OutputIntents</c> entry used
///   in place of the document's.
/// </summary>
public class PageOutputIntentTests
{
    [Test]
    public void OneSetOnOnePageOfTwoIsReadBackFromThatPageAlone()
    {
        var reread = Saved.Reopened(TwoPages(document =>
            document.Pages[1].OutputIntent = Cmyk(document, "FOGRA39")));

        reread.Version.Should().Be(20);
        reread.Pages[0].OutputIntent.Should().BeNull();
        var intent = reread.Pages[1].OutputIntent;
        intent.Identifier.Should().Be("FOGRA39");
        intent.IccProfile.Should().Equal(CmykProfile());
        intent.Elements.GetName("/Type").Should().Be("/OutputIntent");
        intent.Elements.GetName("/S").Should().Be("/GTS_PDFA1");
        intent.Elements.GetDictionary("/DestOutputProfile").Elements.GetInteger("/N").Should().Be(4);
    }

    [Test]
    public void OneSetOnTwoPagesIsWrittenOnce()
    {
        var bytes = Saved.Bytes(TwoPages(document =>
            document.Pages[0].OutputIntent = document.Pages[1].OutputIntent = Cmyk(document, "FOGRA39")));

        Count(bytes, "/Type /OutputIntent").Should().Be(1);
        Count(bytes, "/N 4").Should().Be(1);
    }

    [Test]
    public void SettingNullRemovesTheEntry()
    {
        var document = TwoPages(document => document.Pages[0].OutputIntent = Cmyk(document, "FOGRA39"));

        document.Pages[0].OutputIntent = null;

        document.Pages[0].Elements.ContainsKey("/OutputIntents").Should().BeFalse();
        Saved.Reopened(document).Pages[0].OutputIntent.Should().BeNull();
    }

    [Test]
    public void TheOneReadIsTheFirstThatEmbedsAProfile()
    {
        var document = Raw("/OutputIntents[<</S/GTS_PDFX/OutputConditionIdentifier(named)>>"
                           + "<</S/GTS_PDFX/OutputConditionIdentifier(embedded)/DestOutputProfile 5 0 R>>]");

        document.Pages[0].OutputIntent.Identifier.Should().Be("embedded");
        document.Pages[0].OutputIntent.Should().BeSameAs(document.Pages[0].OutputIntent);
    }

    [Test]
    public void OneThatOnlyNamesItsConditionIsReadWithNoProfile()
    {
        var intent = Raw("/OutputIntents[<</S/GTS_PDFX/OutputConditionIdentifier(FOGRA39)>>]").Pages[0].OutputIntent;

        intent.Identifier.Should().Be("FOGRA39");
        intent.IccProfile.Should().BeNull();
    }

    [Test]
    [Arguments("")]
    [Arguments("/OutputIntents[]")]
    [Arguments("/OutputIntents[null 7]")]
    [Arguments("/OutputIntents 7")]
    public void APageThatListsNoneReadsAsNull(string entry)
    {
        Raw(entry).Pages[0].OutputIntent.Should().BeNull();
    }

    [Test]
    public void OneReadFromInsideAPageCanBeGivenToAnother()
    {
        var document = Raw("/OutputIntents[<</S/GTS_PDFX/OutputConditionIdentifier(A)/DestOutputProfile 5 0 R>>]");

        document.Pages[1].OutputIntent = document.Pages[0].OutputIntent;

        var bytes = Saved.Bytes(document);
        var reread = Saved.Open(bytes);
        reread.Pages[0].OutputIntent.Identifier.Should().Be("A");
        reread.Pages[1].OutputIntent.Identifier.Should().Be("A");
        reread.Pages[1].OutputIntent.IccProfile.Should().Equal("profile"u8.ToArray());
        Count(bytes, "/N 4").Should().Be(1);
    }

    [Test]
    public void OneMadeForAnotherDocumentIsRefused()
    {
        var document = TwoPages();

        var ofAnother = () => document.Pages[0].OutputIntent = Cmyk(new PdfDocument(), "FOGRA39");
        var onALoosePage = () => new PdfPage().OutputIntent = Cmyk(document, "FOGRA39");

        ofAnother.Should().Throw<InvalidOperationException>().WithMessage("*the document it was made for*");
        onALoosePage.Should().Throw<InvalidOperationException>().WithMessage("*the document it was made for*");
        document.Version.Should().Be(14);
    }

    [Test]
    public void OneWithNothingToEmbedIsRefused()
    {
        var document = new PdfDocument();

        var noProfile = () => new PdfOutputIntent(document, null, "A");
        var emptyProfile = () => new PdfOutputIntent(document, [], "A");
        var noName = () => new PdfOutputIntent(document, CmykProfile(), null);

        noProfile.Should().Throw<ArgumentNullException>().WithParameterName("iccProfile");
        emptyProfile.Should().Throw<ArgumentException>().WithParameterName("iccProfile");
        noName.Should().Throw<ArgumentNullException>().WithParameterName("identifier");
    }

    [Test]
    public void ARevisionThatAddsOneDeclaresPdf20()
    {
        var original = Saved.Bytes(TwoPages());

        var updated = Revisions.AppendChange(original, document =>
            document.Pages[0].OutputIntent = Cmyk(document, "FOGRA39"));

        var reread = Saved.Open(updated);
        reread.Version.Should().Be(20);
        reread.Pages[0].OutputIntent.IccProfile.Should().Equal(CmykProfile());
    }

    // ── PDF/A ───────────────────────────────────────────────────────────────────────────────────

    [Test]
    [Arguments(PdfAConformance.PdfA1B)]
    [Arguments(PdfAConformance.PdfA2B)]
    [Arguments(PdfAConformance.PdfA3B)]
    public void APdfAClaimIsRefusedBesideOneThatWasSetOrImported(PdfAConformance conformance)
    {
        var set = TwoPages(document => document.Pages[0].OutputIntent = Cmyk(document, "FOGRA39"));
        var imported = new PdfDocument();
        _ = imported.AddPage(Source(set).Pages[0]);

        foreach (var document in new[] { set, imported })
        {
            document.Options.Conformance = conformance;
            var saving = () => document.Save(new MemoryStream(), false);
            saving.Should().Throw<InvalidOperationException>().WithMessage("*" + conformance + "*PDF 2.0*");
        }
    }

    [Test]
    public void AVersionSetBackAfterwardsIsRaisedAgainAndStillRulesOutAPdfAClaim()
    {
        var set = TwoPages(document => document.Pages[0].OutputIntent = Cmyk(document, "FOGRA39"));
        var imported = new PdfDocument();
        _ = imported.AddPage(Source(set).Pages[0]);

        foreach (var document in new[] { set, imported })
        {
            document.Version = 17;
            Saved.Reopened(document, PdfDocumentOpenMode.Import).Version.Should().Be(20);

            document.Version = 17;
            document.Options.Conformance = PdfAConformance.PdfA3B;
            var saving = () => document.Save(new MemoryStream(), false);
            saving.Should().Throw<InvalidOperationException>().WithMessage("*output intent*");

            document.Pages[0].OutputIntent = null;
            document.Options.Conformance = PdfAConformance.None;
            document.Version = 17;
            Saved.Reopened(document, PdfDocumentOpenMode.Import).Version.Should().Be(17);
        }
    }

    [Test]
    public void ADuplicatedPageKeepsItsOutputIntentAndItsFiles()
    {
        var document = TwoPages(document => document.Pages[0].OutputIntent = Cmyk(document, "FOGRA39"));
        var file = document.Attachments.Embed("rows.csv", [1, 2, 3], PdfAFRelationship.Data, mimeType: "text/csv");
        document.Attachments.Associate(file, document.Pages[0]);

        var duplicate = document.Pages.Duplicate(0, 2);
        document.Attachments.Associate(document.Attachments.Embed("more.csv", [4], PdfAFRelationship.Data), duplicate);

        document.Attachments.AssociatedWith(document.Pages[0]).Should().Equal(file);
        document.Attachments.AssociatedWith(duplicate).Should().HaveCount(2).And.Contain(file);
        var reopened = Saved.Reopened(document, PdfDocumentOpenMode.Import);
        reopened.Pages[2].OutputIntent.Identifier.Should().Be("FOGRA39");
        reopened.Attachments.AssociatedWith(reopened.Pages[2]).Should().HaveCount(2);
    }

    // ── Import ──────────────────────────────────────────────────────────────────────────────────

    [Test]
    public void ImportingTwoPagesWritesTheProfileAndTheFileTheyShareOnce()
    {
        // Each page has an intent and a file specification of its own, and the source is read
        // through the typed members first, which leaves typed objects behind for the import to copy.
        var source = Source(TwoPages(document =>
        {
            document.Pages[0].OutputIntent = document.Pages[1].OutputIntent = Cmyk(document, "FOGRA39");
            var file = document.Attachments.Embed("rows.csv", [1, 2, 3], PdfAFRelationship.Data, mimeType: "text/csv");
            document.Attachments.Associate(file, document.Pages[0]);
            document.Attachments.Associate(file, document.Pages[1]);
        }));
        source.Pages[0].OutputIntent.Should().NotBeNull();
        source.Attachments.AssociatedWith(source.Pages[0]).Should().ContainSingle();

        var target = new PdfDocument();
        target.Pages.InsertRange(0, source);
        target.Attachments.AssociatedWith(target.Pages[0]).Single().Owner.Should().BeSameAs(target);
        var bytes = Saved.Bytes(target);

        Count(bytes, "/N 4").Should().Be(1);
        Count(bytes, "/Type /Filespec").Should().Be(1);
        Count(bytes, "/Type /EmbeddedFile").Should().Be(1);
        var reread = Saved.Open(bytes);
        foreach (var page in reread.Pages)
        {
            page.OutputIntent.IccProfile.Should().Equal(CmykProfile());
            var file = reread.Attachments.AssociatedWith(page).Single();
            file.FileName.Should().Be("rows.csv");
            file.Relationship.Should().Be(PdfAFRelationship.Data);
            file.EmbeddedFile.Stream.UnfilteredValue.Should().Equal(1, 2, 3);
        }
    }

    [Test]
    public void ImportingAPageWithAFileAloneLeavesTheVersionAlone()
    {
        var source = Source(TwoPages(document =>
            document.Attachments.Associate(document.Attachments.Embed("rows.csv", [1]), document.Pages[0])));

        var target = new PdfDocument();
        _ = target.AddPage(source.Pages[0]);

        target.Version.Should().Be(14);
    }

    private static PdfDocument TwoPages(Action<PdfDocument> change = null)
    {
        var document = new PdfDocument { Version = 14 };
        document.AddPage();
        document.AddPage();
        change?.Invoke(document);
        return document;
    }

    private static PdfDocument Source(PdfDocument document) => Saved.Reopened(document, PdfDocumentOpenMode.Import);

    private static PdfDocument Raw(string entry) => Saved.Open(RawPdf.Build(
    [
        "<</Type/Catalog/Pages 2 0 R>>",
        "<</Type/Pages/Kids[3 0 R 4 0 R]/Count 2>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]" + entry + ">>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>",
        RawPdf.Stream("/N 4", "profile")
    ]));

    private static PdfOutputIntent Cmyk(PdfDocument document, string identifier) =>
        new(document, CmykProfile(), identifier);

    /// <summary>The header of a profile, as far as the colour space it names.</summary>
    private static byte[] CmykProfile() => Encoding.ASCII.GetBytes(new string('.', 16) + "CMYK" + new string('.', 20));

    private static int Count(byte[] file, string text) =>
        Regex.Count(Encoding.Latin1.GetString(file), Regex.Escape(text) + @"(?!\w)");
}
