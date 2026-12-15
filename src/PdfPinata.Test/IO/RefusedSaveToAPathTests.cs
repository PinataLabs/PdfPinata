using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Metadata;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   Saving to a path replaces the file there. A save that is refused has written nothing, so the
///   file it was to replace has to be left as it was rather than emptied.
/// </summary>
public class RefusedSaveToAPathTests
{
    public enum Refusal
    {
        OpenedReadOnly,
        NoPages,
        PdfAWithoutATitle,
        ConformanceClaimWithoutMetadata,
    }

    [Test]
    [Arguments(Refusal.OpenedReadOnly, "This document was opened with PdfDocumentOpenMode.ReadOnly*")]
    [Arguments(Refusal.NoPages, "Cannot save a PDF document with no pages.")]
    [Arguments(Refusal.PdfAWithoutATitle, "A PDF/A document has to have a title*")]
    [Arguments(Refusal.ConformanceClaimWithoutMetadata, "*Options.MetadataStrategy is NoMetadata*")]
    public async Task ARefusedSaveLeavesTheFileAtThePathAsItWas(Refusal refusal, string reason)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{nameof(RefusedSaveToAPathTests)}-{Guid.NewGuid():N}.pdf");
        byte[] before = [.. "ORIGINAL-CONTENT"u8];
        await File.WriteAllBytesAsync(path, before);
        try
        {
            var document = Refused(refusal);

            var saving = () => document.Save(path);

            saving.Should().Throw<InvalidOperationException>().WithMessage(reason);
            (await File.ReadAllBytesAsync(path)).Should().Equal(before);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static PdfDocument Refused(Refusal refusal)
    {
        switch (refusal)
        {
            case Refusal.OpenedReadOnly:
                var saved = new MemoryStream();
                var source = new PdfDocument();
                _ = source.AddPage();
                source.Save(saved);
                return Pdf.IO.PdfReader.Open(saved, PdfDocumentOpenMode.ReadOnly);

            case Refusal.NoPages:
                return new PdfDocument();

            case Refusal.PdfAWithoutATitle:
                var untitled = ConformingDocument.Prepared();
                ConformingDocument.Conforming(PdfAConformance.PdfA2B)(untitled);
                untitled.Info.Title = "";
                return untitled;

            case Refusal.ConformanceClaimWithoutMetadata:
                var withoutMetadata = ConformingDocument.Prepared();
                ConformingDocument.Conforming(PdfAConformance.PdfA2B)(withoutMetadata);
                withoutMetadata.Options.MetadataStrategy = PdfMetadataStrategy.NoMetadata;
                return withoutMetadata;

            default:
                throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null);
        }
    }
}
