using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Signing;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.IO;

/// <summary>
///   A file may have bytes before its header, and its offsets then count either from the header or
///   from the first byte of the file. What is found where <c>startxref</c> points says which, and
///   either kind opens under <c>Strict</c> in every mode, without a rebuild.
/// </summary>
public partial class OffsetsFromTheHeaderTests
{
    private const string FirstTitle = "Before the update";

    private const string SecondTitle = "After the update";

    private static readonly byte[] Lead = Encoding.Latin1.GetBytes(
        "@PJL JOB NAME = \"a job ticket in front of the document\"\r\n" + new string('#', 300) + "\r\n");

    // ----- Reading -------------------------------------------------------------------------------

    /// <summary>
    ///   Two revisions, so that <c>startxref</c>, <c>/Prev</c> and the offsets of the objects in both
    ///   sections, and in an object stream with the second format, are all counted from the header.
    /// </summary>
    [Test, Timeout(20_000), MatrixDataSource]
    public async Task AFileCountedFromItsHeaderOpens(PdfCrossReferenceFormat format,
        [Matrix(PdfDocumentOpenMode.Modify, PdfDocumentOpenMode.Import, PdfDocumentOpenMode.ReadOnly,
            PdfDocumentOpenMode.Append, PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        var plain = TwoRevisions(format);

        var expected = await Interruptibly.Run(() => WhatIsIn(plain, mode));
        var actual = await Interruptibly.Run(() => WhatIsIn(Led(plain), mode));

        expected.Title.Should().Be(SecondTitle);
        actual.Should().Be(expected);
    }

    [Test, Timeout(20_000)]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Lazy)]
    public async Task AFileCountedFromItsFirstByteStillOpens(PdfDocumentOpenMode mode)
    {
        var file = CountedFromTheFirstByte(Led(TwoRevisions(PdfCrossReferenceFormat.Classic)), Lead.Length);

        var actual = await Interruptibly.Run(() => WhatIsIn(file, mode));

        actual.Title.Should().Be(SecondTitle);
        actual.Pages.Should().Be(1);
    }

    [Test, Timeout(20_000)]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Import)]
    [Arguments(PdfDocumentOpenMode.ReadOnly)]
    public async Task TheExampleFileCountedFromItsFirstByteOpens(PdfDocumentOpenMode mode)
    {
        const int header = 656;
        var example = await File.ReadAllBytesAsync(
            PathHelper.GetInstance().GetAssetPath("Pdf20Examples", "PDF 2.0 with offset start.pdf"));
        Encoding.Latin1.GetString(example, header, 8).Should().Be("%PDF-2.0");

        var actual = await Interruptibly.Run(() => WhatIsIn(CountedFromTheFirstByte(example, header), mode));

        actual.Pages.Should().Be(1);
    }

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task ACrossReferenceStreamSaysWhichByteTheOffsetsCountFrom(
        [Matrix(true, false)] bool fromTheHeader,
        [Matrix(PdfDocumentOpenMode.Modify, PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        var file = Led(WithACrossReferenceStream(fromTheHeader ? 0 : Lead.Length));

        var actual = await Interruptibly.Run(() => WhatIsIn(file, mode));

        actual.Pages.Should().Be(1);
    }

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task AHybridFilesStreamIsFoundFromEitherByte(
        [Matrix(true, false)] bool fromTheHeader,
        [Matrix(PdfDocumentOpenMode.Modify, PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        var file = Led(HybridCrossReferenceTests.Hybrid());
        if (!fromTheHeader)
            file = CountedFromTheFirstByte(file, Lead.Length);

        var opacity = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(file), mode);
            return document.Pages[0].Resources.Elements.GetDictionary("/ExtGState")
                .Elements.GetDictionary("/GS1")?.Elements.GetReal("/CA");
        });

        opacity.Should().Be(0.5);
    }

    /// <summary>
    ///   Counted from the wrong byte, <c>startxref</c> can name the start of an object, and that is
    ///   no cross-reference section.
    /// </summary>
    [Test, Timeout(20_000)]
    public async Task AnObjectWhereStartxrefPointsFromTheFirstByteIsNotTakenForASection()
    {
        var plain = WithAClassicTable();
        var text = Encoding.Latin1.GetString(plain);
        var lead = new string('#', text.LastIndexOf("xref\n0 ", StringComparison.Ordinal)
                                   - text.IndexOf("3 0 obj", StringComparison.Ordinal));
        lead.Length.Should().BeLessThan(1000);

        var actual = await Interruptibly.Run(() =>
            WhatIsIn([.. Encoding.Latin1.GetBytes(lead), .. plain], PdfDocumentOpenMode.Modify));

        actual.Pages.Should().Be(1);
    }

    /// <summary>
    ///   The end of an earlier revision's <c>startxref</c> spells <c>xref</c>, and no table begins there.
    /// </summary>
    [Test, Timeout(20_000)]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Lazy)]
    public async Task TheEndOfAnEarlierStartxrefIsNotTakenForATable(PdfDocumentOpenMode mode)
    {
        var first = Encoding.Latin1.GetString(WithAClassicTable());
        var keyword = first.LastIndexOf("startxref", StringComparison.Ordinal);
        var previous = first.LastIndexOf("xref\n0 ", StringComparison.Ordinal);
        var revised = first + "5 0 obj\n<</Title(" + SecondTitle + ")>>\nendobj\n";
        var table = revised.Length;
        revised += "xref\n5 1\n" + first.Length.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n"
                   + "trailer\n<</Size 6/Root 1 0 R/Info 5 0 R/Prev " + previous + ">>\nstartxref\n" + table + "\n%%EOF\n";
        var file = new string('#', table - (keyword + "start".Length)) + revised;
        file.Substring(table - "start".Length, "startxref".Length).Should().Be("startxref");

        var actual = await Interruptibly.Run(() => WhatIsIn(Encoding.Latin1.GetBytes(file), mode));

        actual.Title.Should().Be(SecondTitle);
    }

    [Test, Timeout(20_000)]
    [Arguments("9223372036854775807")]
    [Arguments("3")]
    public async Task AFileWhoseStartxrefIsRightFromNeitherByteIsStillDamaged(string startxref)
    {
        var text = Encoding.Latin1.GetString(Led(WithAClassicTable()));
        var at = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var file = Encoding.Latin1.GetBytes(text[..at] + "startxref\n" + startxref + "\n%%EOF\n");

        var strict = () => Interruptibly.Run(() => WhatIsIn(file, PdfDocumentOpenMode.Modify));
        await strict.Should().ThrowAsync<Exception>();

        var (pages, reason) = await Interruptibly.Run(() =>
        {
            var document = Reader.Open(new MemoryStream(file), PdfDocumentOpenMode.Modify, PdfReadAccuracy.Moderate);
            return (document.PageCount, document.Internals.CrossReferenceRebuildReason);
        });
        pages.Should().Be(1);
        reason.Should().NotBeNull();
    }

    // ----- A lazy document goes on reading -------------------------------------------------------

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task APageImportedFromALazyDocumentKeepsItsContent(PdfCrossReferenceFormat format)
    {
        var plain = TwoRevisions(format);

        var copied = await Interruptibly.Run(() =>
        {
            using var source = Reader.Open(new MemoryStream(Led(plain)), PdfDocumentOpenMode.Lazy);
            var target = new PdfDocument();
            target.AddPage(source.Pages[0]);
            return Saved.Bytes(target);
        });

        WhatIsIn(copied, PdfDocumentOpenMode.Import).Content
            .Should().Be(WhatIsIn(plain, PdfDocumentOpenMode.Import).Content);
    }

    // ----- Writing -------------------------------------------------------------------------------

    [Test]
    public void SavingBackIntoTheStreamReplacesEverythingInIt()
    {
        using var stream = new MemoryStream();
        stream.Write(Led(TwoRevisions(PdfCrossReferenceFormat.Classic)));
        var document = Reader.Open(stream, PdfDocumentOpenMode.Modify);

        document.Save(stream);

        var saved = stream.ToArray();
        Encoding.Latin1.GetString(saved, 0, 5).Should().Be("%PDF-");
        WhatIsIn(saved, PdfDocumentOpenMode.Modify).Title.Should().Be(SecondTitle);
    }

    [Test, MatrixDataSource]
    public void ARevisionAppendedToAFileCountedFromItsHeaderCountsFromItToo(PdfCrossReferenceFormat format)
    {
        var original = Led(TwoRevisions(format));

        var once = Revisions.AppendChange(original, document => document.Info.Title = "Third");
        var twice = Revisions.AppendChange(once, document => document.Info.Title = "Fourth");

        twice.Take(original.Length).Should().Equal(original);
        WhatIsIn(once, PdfDocumentOpenMode.Modify).Title.Should().Be("Third");
        WhatIsIn(twice, PdfDocumentOpenMode.Modify).Title.Should().Be("Fourth");
        // Taken out of the bytes before it, the document stands on its own: every offset in it, old
        // and new, counts from its header.
        WhatIsIn(twice[Lead.Length..], PdfDocumentOpenMode.Modify).Title.Should().Be("Fourth");
    }

    [Test]
    public void ARevisionAppendedToAFileCountedFromItsFirstByteCountsFromThatToo()
    {
        var original = CountedFromTheFirstByte(Led(TwoRevisions(PdfCrossReferenceFormat.Classic)), Lead.Length);

        var updated = Revisions.AppendChange(original, document => document.Info.Title = "Third");

        WhatIsIn(updated, PdfDocumentOpenMode.Modify).Title.Should().Be("Third");
        StartxrefOf(updated).Should().Be(
            Encoding.Latin1.GetString(updated).LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1);
    }

    /// <summary>
    ///   Ghostscript finds the objects of such a file by a scan, before the revision and after it. It
    ///   does not look inside object streams for the catalog, so the file with a cross-reference
    ///   stream here has none.
    /// </summary>
    [Test, Rasterizing, GoldenImage, MatrixDataSource]
    public void GhostscriptDrawsTheAppendedRevision(PdfCrossReferenceFormat format)
    {
        var original = Led(format == PdfCrossReferenceFormat.Classic
            ? TwoRevisions(format)
            : WithACrossReferenceStream(0));
        var updated = Revisions.AppendChange(original, document =>
        {
            using var gfx = XGraphics.FromPdfPage(document.Pages[0]);
            gfx.DrawRectangle(XBrushes.Lime, 50, 50, 100, 100);
        });

        using var pages = new MagickImageCollection();
        // Named, because ImageMagick tells a PDF by its first bytes and these are not.
        pages.Read(updated, new MagickReadSettings { Density = new Density(72), Format = MagickFormat.Pdf });

        pages.Should().ContainSingle();
        PageInk.Count(pages[0], colour => colour.G > 200 && colour.R < 50 && colour.B < 50)
            .Should().BeGreaterThan(100 * 100 * 9 / 10);
    }

    // ----- Signing -------------------------------------------------------------------------------

    /// <summary>
    ///   A <c>/ByteRange</c> counts from the first byte of the file whatever the other offsets do, so
    ///   the bytes before the header are signed with the rest.
    /// </summary>
    [Test]
    public void ASignatureCoversTheBytesBeforeTheHeader()
    {
        var signed = SigningCertificates.Sign(Led(SigningCertificates.Unsigned()));

        var verification = PdfSignatureVerifier.Verify(signed).Single();
        verification.Problem.Should().BeNull();
        verification.IsValid.Should().BeTrue();
        verification.CoversWholeDocument.Should().BeTrue();

        signed[2] ^= 1;
        PdfSignatureVerifier.Verify(signed).Single().IsIntact.Should().BeFalse();
    }

    [Test]
    public void ASignedFileThatBytesWerePutInFrontOfDoesNotVerify()
    {
        var signed = SigningCertificates.Sign(SigningCertificates.Unsigned());

        var verification = PdfSignatureVerifier.Verify(Led(signed)).Single();

        verification.IsValid.Should().BeFalse();
        verification.CoversWholeDocument.Should().BeFalse();
    }

    // ----- The files -----------------------------------------------------------------------------

    private static byte[] Led(byte[] file) => [.. Lead, .. file];

    private static byte[] TwoRevisions(PdfCrossReferenceFormat format)
    {
        var document = new PdfDocument { Options = { CrossReferenceFormat = format } };
        document.Info.Title = FirstTitle;
        // Long enough for every offset named in a trailer to have four digits, with Lead or without.
        document.Info.Elements["/Keywords"] = new PdfString(new string('k', 1000));
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            gfx.DrawRectangle(XBrushes.Red, 20, 20, 50, 50);

        return Revisions.AppendChange(Saved.Bytes(document), revised => revised.Info.Title = SecondTitle);
    }

    private static byte[] WithAClassicTable() => RawPdf.Build(
    [
        "<</Type/Catalog/Pages 2 0 R>>",
        "<</Type/Pages/Kids[3 0 R]/Count 1>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R>>",
        RawPdf.Stream("", "0 0 1 rg 20 20 100 100 re f")
    ]);

    /// <summary>A file whose only section is a cross-reference stream, with every offset in it greater by
    /// <paramref name="shift" />.</summary>
    private static byte[] WithACrossReferenceStream(int shift)
    {
        string[] objects =
        [
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R>>",
            RawPdf.Stream("", "0 0 1 rg 20 20 100 100 re f")
        ];
        var pdf = new StringBuilder("%PDF-1.7\n");
        var entries = new StringBuilder("\0\0\0\0");
        for (var index = 0; index < objects.Length; index++)
        {
            Entry(pdf.Length);
            pdf.Append(index + 1).Append(" 0 obj\n").Append(objects[index]).Append("\nendobj\n");
        }

        var section = pdf.Length;
        Entry(section);
        pdf.Append("5 0 obj\n")
            .Append(RawPdf.Stream("/Type/XRef/Size 6/W[1 2 1]/Root 1 0 R", entries.ToString()))
            .Append("\nendobj\nstartxref\n").Append(section + shift).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());

        void Entry(int position)
        {
            position += shift;
            entries.Append('\u0001').Append((char)(position >> 8)).Append((char)(position & 0xFF)).Append('\0');
        }
    }

    /// <summary>
    ///   A file with classic sections counted from its header, with every offset raised by what comes
    ///   before the header. Nothing in the file moves but what follows a longer number.
    /// </summary>
    private static byte[] CountedFromTheFirstByte(byte[] file, int header)
    {
        var text = Encoding.Latin1.GetString(file);
        text = TableEntry().Replace(text, entry => Raised(entry, 10));
        // Padded to the width it had, or the sections after it would move.
        text = TrailerOffset().Replace(text, offset => Raised(offset, offset.Groups["offset"].Length));
        return Encoding.Latin1.GetBytes(text);

        string Raised(Match match, int width)
        {
            var raised = (int.Parse(match.Groups["offset"].Value, CultureInfo.InvariantCulture) + header)
                .ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
            raised.Length.Should().Be(width, "a longer number would move what comes after it");
            return match.Groups["before"].Value + raised + match.Groups["after"].Value;
        }
    }

    [GeneratedRegex(@"(?<before>)(?<offset>\d{10})(?<after> \d{5} n)")]
    private static partial Regex TableEntry();

    [GeneratedRegex(@"(?<before>/Prev |/XRefStm |startxref\s+)(?<offset>\d+)(?<after>)")]
    private static partial Regex TrailerOffset();

    private static int StartxrefOf(byte[] file) => int.Parse(
        TrailerOffset().Matches(Encoding.Latin1.GetString(file)).Last().Groups["offset"].Value,
        CultureInfo.InvariantCulture);

    private static (int Pages, string Title, string Content) WhatIsIn(byte[] file, PdfDocumentOpenMode mode)
    {
        using var document = Reader.Open(new MemoryStream(file), mode, PdfReadAccuracy.Strict);
        var content = document.Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue;
        return (document.PageCount, document.Info.Title, Encoding.Latin1.GetString(content));
    }
}
