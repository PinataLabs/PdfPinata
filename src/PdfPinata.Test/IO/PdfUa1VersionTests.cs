using System;
using System.IO;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Security;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   PDF/UA-1 is defined on PDF 1.7, so a claim to it is refused on a file that would be PDF 2.0,
///   whichever save writes it and whatever made it PDF 2.0.
/// </summary>
public class PdfUa1VersionTests
{
    private const string Refusal = "*PdfUA1*PDF 1.7*PDF 2.0*Version to 17*";

    [Test]
    public void AClaimAtPdf20IsRefusedAndStandsAtPdf17()
    {
        var document = Tagged(out _);
        document.Version = 20;
        document.Options.UAConformance = PdfUAConformance.PdfUA1;

        Saving(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
        document.Version = 17;

        Header(Saved.Bytes(document)).Should().Be("%PDF-1.7");
    }

    [Test]
    public void AClaimIsRefusedWhereAFeatureRaisedTheVersion()
    {
        var document = Tagged(out _);
        document.Options.UAConformance = PdfUAConformance.PdfUA1;
        document.Structure.AddNamespace("https://example.com/ns/book");

        Saving(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
    }

    [Test]
    public void AClaimIsRefusedWhereTheSaveWouldRaiseTheVersionForAes256()
    {
        var document = Tagged(out _);
        document.Version = 17;
        document.Options.UAConformance = PdfUAConformance.PdfUA1;
        EncryptAsAes256(document);

        Saving(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
        document.Version.Should().Be(17);
    }

    [Test]
    public void AClaimIsRefusedWhereTheSaveWouldRaiseTheVersionForAPageOutputIntent()
    {
        var document = Tagged(out _);
        document.Options.UAConformance = PdfUAConformance.PdfUA1;
        document.Pages[0].OutputIntent = new PdfOutputIntent(document, PdfOutputIntents.SrgbProfile, "sRGB");
        document.Version = 17;

        Saving(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
        document.Version.Should().Be(17);
    }

    [Test]
    public void TheFirstSaveWithAes256TagsTheDocumentAsPdf20()
    {
        var document = Tagged(out var note);
        document.Version = 17;
        EncryptAsAes256(document);

        Header(Saved.Bytes(document)).Should().Be("%PDF-2.0");
        note.Tag.Should().Be(PdfTag.FootnoteOrEndnote);
    }

    [Test]
    public void ARefusedSaveLeavesADocumentSavedAsPdfUa2AsItWas()
    {
        var document = Tagged(out var note);
        document.Options.UAConformance = PdfUAConformance.PdfUA2;
        Saved.Bytes(document);
        document.Options.UAConformance = PdfUAConformance.PdfUA1;
        document.Info.Elements.Remove("/Producer");

        Saving(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);

        document.Version.Should().Be(20);
        note.Tag.Should().Be(PdfTag.FootnoteOrEndnote);
        document.Info.Elements.ContainsKey("/Producer").Should().BeFalse();

        document.Version = 17;
        Header(Saved.Bytes(document)).Should().Be("%PDF-1.7");
        note.Tag.Should().Be(PdfTag.Note);
    }

    [Test]
    public void AnAppendedRevisionThatRaisesTheVersionIsRefused()
    {
        var document = ReadAndTagged(17);
        document.Version = 20;

        AppendingTo(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
        document.Version = 17;

        AppendingTo(document).Should().NotThrow();
    }

    [Test]
    public void AnAppendedRevisionIsRefusedForTheVersionItsFileDeclaresWhateverVersionIsSet()
    {
        var document = ReadAndTagged(20);
        document.Version = 17;

        AppendingTo(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);

        Header(Saved.Bytes(document)).Should().Be("%PDF-1.7", "a full save writes a header of its own");
    }

    [Test]
    public void ARefusedFullSaveLeavesTheIndexOfTheFileForTheNextRevision()
    {
        var source = new PdfDocument { Version = 17 };
        source.AddPage();
        source.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        var original = Saved.Bytes(source);
        var document = Tag(Saved.Open(original, PdfDocumentOpenMode.Append));
        document.Version = 20;

        Saving(document).Should().Throw<InvalidOperationException>().WithMessage(Refusal);
        document.Version = 17;
        using var output = new MemoryStream();
        document.SaveIncremental(output);

        var revision = Encoding.Latin1.GetString(output.ToArray(), original.Length, (int)output.Length - original.Length);
        revision.Should().Contain("/XRef").And.NotContain("trailer",
            "a file indexed by a cross-reference stream goes on being indexed by one");
    }

    [Test]
    [Arguments(PdfUAConformance.PdfUA1, PdfAConformance.None)]
    [Arguments(PdfUAConformance.None, PdfAConformance.PdfA2A)]
    public void AClaimOnAFileItsCatalogMadePdf20IsWrittenAsPdf17(PdfUAConformance accessible, PdfAConformance archival)
    {
        var raised = ReadAndTagged(17);
        raised.Options.UAConformance = PdfUAConformance.None;
        raised.Version = 20;
        using var file = new MemoryStream();
        raised.SaveIncremental(file);
        var document = Tag(Saved.Open(file.ToArray()));
        document.Version.Should().Be(20);
        document.Version = 17;
        document.Options.UAConformance = accessible;
        document.Options.Conformance = archival;

        Saved.Open(Saved.Bytes(document)).Version.Should().Be(17);
    }

    private static Action Saving(PdfDocument document) => () => Saved.Bytes(document);

    private static Action AppendingTo(PdfDocument document) => () =>
    {
        using var output = new MemoryStream();
        document.SaveIncremental(output);
    };

    private static string Header(byte[] bytes) => Encoding.ASCII.GetString(bytes, 0, 8);

    private static PdfDocument Tagged(out PdfStructureElement note)
    {
        var document = new PdfDocument();
        document.AddPage();
        Tag(document, out note);
        document.Options.UAConformance = PdfUAConformance.None;
        return document;
    }

    /// <summary>A document read for appending from a file of the given version, and then tagged.</summary>
    private static PdfDocument ReadAndTagged(int version)
    {
        var source = new PdfDocument { Version = version };
        source.AddPage();
        return Tag(source.Reopened(PdfDocumentOpenMode.Append));
    }

    private static PdfDocument Tag(PdfDocument document) => Tag(document, out _);

    private static PdfDocument Tag(PdfDocument document, out PdfStructureElement note)
    {
        document.Structure.RegisterPage(document.Pages[0]);
        note = document.Structure.CreateElement(PdfTag.Note, document.Structure.CreateElement(PdfTag.Document));
        note.Id = "note1";
        document.Info.Title = "Version";
        document.Language = "en-GB";
        document.Options.UAConformance = PdfUAConformance.PdfUA1;
        return document;
    }

    private static void EncryptAsAes256(PdfDocument document)
    {
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        document.SecuritySettings.UserPassword = "user";
        document.SecuritySettings.OwnerPassword = "owner";
    }
}
