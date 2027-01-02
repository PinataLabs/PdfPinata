using System;
using System.IO;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using TUnit.Core;

namespace PdfPinata.Test.Helpers;

/// <summary>
///   What <see cref="Rasterizations"/> does with the pages it draws: writes each one out where the
///   seventeen copies it replaced wrote them, hands them back, and frees every one of them when it
///   is disposed and not before.
/// </summary>
[Rasterizing]
public class RasterizationsTests
{
    private const string OutDir = "Out/Rasterizations";

    private static PdfDocument TwoPages()
    {
        var document = new PdfDocument();
        for (var index = 0; index < 2; index++)
        {
            using var gfx = XGraphics.FromPdfPage(document.AddPage());
            gfx.DrawRectangle(XBrushes.Blue, 100, 100, 200, 200);
        }
        return document;
    }

    [Test, GoldenImage]
    public void EveryPageIsWrittenOutAndHandedBack()
    {
        using var rasterized = new Rasterizations(OutDir);

        var pages = rasterized.Of(TwoPages(), "two");

        pages.Count.Should().Be(2);
        var directory = Path.Combine(PathHelper.GetInstance().RootDir, OutDir);
        File.Exists(Path.Combine(directory, "two_1.png")).Should().BeTrue();
        File.Exists(Path.Combine(directory, "two_2.png")).Should().BeTrue();
        PageInk.Count(pages[1], PageInk.IsBlue).Should().BeGreaterThan(10000);
    }

    [Test, GoldenImage]
    public void TheFirstPageIsTheFirstOfThoseHandedBack()
    {
        using var rasterized = new Rasterizations(OutDir);

        var page = rasterized.FirstPageOf(TwoPages(), "first");

        PageInk.Count(page, PageInk.IsBlue).Should().BeGreaterThan(10000);
    }

    [Test, GoldenImage]
    public void ThePagesAreHeldUntilDisposedAndFreedThen()
    {
        var rasterized = new Rasterizations(OutDir);
        var first = rasterized.Of(TwoPages(), "held_a");
        var second = rasterized.Of(TwoPages(), "held_b");

        // Still there after a second rasterization: nothing is freed while the test holds it.
        first.Count.Should().Be(2);
        PageInk.Count(first[0], PageInk.IsBlue).Should().BeGreaterThan(10000);

        rasterized.Dispose();

        // A disposed collection has disposed its images and let them go. Nothing here reads a
        // pixel of a disposed image, which is native memory already handed back.
        first.Should().BeEmpty();
        second.Should().BeEmpty();
    }

    // The page added after the document was rasterized is what tells the bytes that were drawn from
    // a second save.
    [Test, GoldenImage]
    public void AFailedComparisonKeepsThePdfThatWasRasterizedAndNamesIt() => InAFolderOfItsOwn(folder =>
    {
        var document = TwoPages();
        using (var gfx = XGraphics.FromPdfPage(document.Pages[1]))
            gfx.DrawRectangle(XBrushes.Red, 300, 300, 100, 100);

        using var rasterized = new Rasterizations(folder);
        var pages = rasterized.Of(document, "apart");
        document.AddPage();

        var failure = Failure(() => rasterized.ShouldBeOnePicture(pages[0], pages[1], "they were made to differ"));

        var kept = Path.Combine(folder, "apart.pdf");
        failure.Should().Contain("they were made to differ")
            .And.Contain($"The expected page is page 1 of {kept}.")
            .And.Contain($"The actual page is page 2 of {kept}.");
        File.Exists(Path.Combine(folder, "apart_2.png")).Should().BeTrue();

        using var stream = File.OpenRead(kept);
        Pdf.IO.PdfReader.Open(stream, PdfDocumentOpenMode.Import).PageCount.Should().Be(2);
    });

    [Test, GoldenImage]
    public void AFailedComparisonSaysWhichPageIsBlank() => InAFolderOfItsOwn(folder =>
    {
        var document = TwoPages();
        document.AddPage();

        using var rasterized = new Rasterizations(folder);
        var pages = rasterized.Of(document, "blank");

        var failure = Failure(() => rasterized.ShouldBeOnePicture(pages[0], pages[2]));

        var kept = Path.Combine(folder, "blank.pdf");
        failure.Should().Contain($"The expected page is page 1 of {kept}.")
            .And.Contain($"The actual page is page 3 of {kept}, and it came back fully blank.");
    });

    [Test, GoldenImage]
    public void AFailedComparisonOfTwoDocumentsKeepsBoth() => InAFolderOfItsOwn(folder =>
    {
        using var rasterized = new Rasterizations(folder);
        var before = rasterized.FirstPageOf(TwoPages(), "before");
        var after = rasterized.FirstPageOf(TwoPages(), "after");

        Failure(() => rasterized.Compare(before, after, () => true.Should().BeFalse()));

        File.Exists(Path.Combine(folder, "before.pdf")).Should().BeTrue();
        File.Exists(Path.Combine(folder, "after.pdf")).Should().BeTrue();
    });

    [Test, GoldenImage]
    public void AComparisonThatHoldsKeepsNoPdf() => InAFolderOfItsOwn(folder =>
    {
        using var rasterized = new Rasterizations(folder);
        var pages = rasterized.Of(TwoPages(), "alike");

        rasterized.ShouldBeOnePicture(pages[0], pages[1]);

        Directory.GetFiles(folder).Should().BeEquivalentTo(
            [Path.Combine(folder, "alike_1.png"), Path.Combine(folder, "alike_2.png")]);
    });

    private static string Failure(Action comparison) =>
        comparison.Should().Throw<AssertionFailedException>().Which.Message;

    /// <summary>
    ///   Hands the test a folder and deletes it after, so that a comparison failed on purpose leaves
    ///   nothing among the files of the ones that failed by themselves.
    /// </summary>
    private static void InAFolderOfItsOwn(Action<string> test)
    {
        var folder = Directory.CreateTempSubdirectory("PdfPinata").FullName;
        try
        {
            test(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
