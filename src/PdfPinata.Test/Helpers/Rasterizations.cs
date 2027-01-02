using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using AwesomeAssertions.Execution;
using ImageMagick;
using PdfPinata.Pdf;

namespace PdfPinata.Test.Helpers;

/// <summary>
///   The pages a test class has rasterized, each set written out for a person to look at and all
///   of them held until the class is disposed. <b>Dispose it</b>, from the test class's own
///   <c>Dispose</c>.
/// </summary>
/// <remarks>
///   A test asserts on the pages it is handed, often comparing two of them, so they cannot be freed
///   the moment they are drawn - but nor can they be left to a finalizer, because the bitmaps are in
///   unmanaged memory the collector cannot see the size of, and enough of them end the test host
///   with no failing test at all (see <see cref="RasterizeOutput"/>). One instance per test class,
///   created as a field: TUnit builds the class afresh for every test and disposes it after, so
///   what one test drew is freed before the next begins.
///
///   A user of this is marked <see cref="RasterizingAttribute"/>, like anything that rasterizes.
/// </remarks>
internal sealed class Rasterizations(string outDir) : IDisposable
{
    private readonly List<(string Name, MagickImageCollection Pages, byte[] Pdf)> _held = [];

    /// <summary>
    ///   Every page of <paramref name="document"/>, rasterized, written to the output directory as
    ///   <c><paramref name="name"/>_1.png</c> and on, and held until this is disposed.
    /// </summary>
    internal MagickImageCollection Of(PdfDocument document, string name)
    {
        var rasterized = PdfHelper.Rasterize(document);
        var images = rasterized.ImageCollection;
        _held.Add((name, images, rasterized.Pdf));
        PdfHelper.WriteImageCollection(images, outDir, name);
        return images;
    }

    /// <summary>The first page of <paramref name="document"/>, as <see cref="Of"/> draws it.</summary>
    internal IMagickImage<byte> FirstPageOf(PdfDocument document, string name) => Of(document, name)[0];

    /// <summary>
    ///   Holds two pages with a shape on them to be one picture, but for what a rasterizer rounds.
    /// </summary>
    internal void ShouldBeOnePicture(IMagickImage<byte> expected, IMagickImage<byte> actual, string because = "") =>
        Compare(expected, actual, () =>
        {
            PageInk.Count(expected, c => c is { R: < 245 } or { G: < 245 } or { B: < 245 }).Should()
                .BeGreaterThan(5000, "two blank pages would agree");
            (expected.Compare(actual, ErrorMetric.MeanAbsolute) * 255).Should().BeLessThan(0.1, because);
        });

    /// <summary>
    ///   Runs the <paramref name="assertions"/> a test makes about two pages drawn here, both of
    ///   which should have ink on them. If they fail, the PDF each page was drawn from is written
    ///   beside its images, and the failure names the file and says which page is blank.
    /// </summary>
    internal void Compare(IMagickImage<byte> expected, IMagickImage<byte> actual, Action assertions)
    {
        try
        {
            assertions();
        }
        catch (AssertionFailedException failure)
        {
            throw new AssertionFailedException(
                string.Join(Environment.NewLine, failure.Message, Kept("expected", expected), Kept("actual", actual)));
        }
    }

    private string Kept(string role, IMagickImage<byte> page)
    {
        // By reference: two images are equal when their pixels are, and the pages of a comparison
        // are meant to be.
        var (name, pages, pdf) = _held.Single(held => held.Pages.Any(other => ReferenceEquals(other, page)));
        var number = pages.TakeWhile(other => !ReferenceEquals(other, page)).Count() + 1;

        var path = PdfHelper.GetOutFilePath(outDir, $"{name}.pdf");
        File.WriteAllBytes(path, pdf);

        var blank = PageInk.Count(page, c => c is not { R: 255, G: 255, B: 255 }) == 0;
        return $"The {role} page is page {number} of {path}{(blank ? ", and it came back fully blank" : "")}.";
    }

    public void Dispose()
    {
        foreach (var (_, pages, _) in _held)
            pages.Dispose();

        _held.Clear();
    }
}
