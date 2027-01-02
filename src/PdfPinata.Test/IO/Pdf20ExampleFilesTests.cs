using AwesomeAssertions;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
/// The PDF Association's example PDF 2.0 files open in every mode that reads the whole file.
/// <c>Assets/Pdf20Examples/NOTICE.md</c> says where they come from, and
/// <c>docs/specs/pdf-2.0.md</c> says what each one is.
/// </summary>
public class Pdf20ExampleFilesTests
{
    private const string OffsetStart = "PDF 2.0 with offset start.pdf";

    [Test]
    [MatrixDataSource]
    public void AnExampleFileOpensWithItsPagesAndItsVersion(
        [Matrix(
            "PDF 2.0 UTF-8 string and annotation.pdf",
            "PDF 2.0 image with BPC.pdf",
            "PDF 2.0 via incremental save.pdf",
            "PDF 2.0 with page level output intent.pdf",
            "Simple PDF 2.0 file.pdf",
            "pdf20-utf8-test.pdf")] string file,
        [Matrix(PdfDocumentOpenMode.Modify, PdfDocumentOpenMode.Import, PdfDocumentOpenMode.ReadOnly)]
        PdfDocumentOpenMode mode)
    {
        var pages = file == "PDF 2.0 with page level output intent.pdf" ? 2 : 1;

        ShouldOpen(file, mode, PdfReadAccuracy.Strict, pages);
    }

    [Test]
    [Skip("Offsets counted from a %PDF header that is not at byte 0 are read as counted from byte 0.")]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Import)]
    [Arguments(PdfDocumentOpenMode.ReadOnly)]
    public void TheFileWhoseHeaderIsNotAtByteZeroOpens(PdfDocumentOpenMode mode) =>
        ShouldOpen(OffsetStart, mode, PdfReadAccuracy.Strict, pages: 1);

    [Test]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Import)]
    [Arguments(PdfDocumentOpenMode.ReadOnly)]
    public void TheFileWhoseHeaderIsNotAtByteZeroOpensUnderModerate(PdfDocumentOpenMode mode) =>
        ShouldOpen(OffsetStart, mode, PdfReadAccuracy.Moderate, pages: 1);

    private static void ShouldOpen(string file, PdfDocumentOpenMode mode, PdfReadAccuracy accuracy, int pages)
    {
        var path = PathHelper.GetInstance().GetAssetPath("Pdf20Examples", file);

        using var document = Pdf.IO.PdfReader.Open(path, mode, accuracy);

        document.Version.Should().Be(20);
        document.PageCount.Should().Be(pages);
    }
}
