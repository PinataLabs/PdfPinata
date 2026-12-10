using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Pdf.Security;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.IO;

/// <summary>
///   A file whose cross-reference table cannot be read opens under <c>Moderate</c> from a table
///   rebuilt by scanning the file for object headers, in every mode that reads (#368).
/// </summary>
/// <remarks>
///   Each file is damaged input for the parser, so every open runs on a thread a timeout can abandon.
/// </remarks>
public class CrossReferenceRebuildTests
{
    private const string Title = "Rebuilt from a scan";

    private const int PageCount = 3;

    public enum Damage
    {
        NoStartxref,
        NoTrailer,
        StartxrefPointingAtGarbage,
        JunkPrepended
    }

    // ----- Files a saved document was damaged into -----------------------------------------------

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task ADamagedFileOpensWithItsPagesUnderModerate(Damage damage, PdfCrossReferenceFormat format,
        [Matrix(PdfDocumentOpenMode.Import, PdfDocumentOpenMode.Modify, PdfDocumentOpenMode.ReadOnly,
            PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        var file = Damaged(Saved(format), damage);

        var (pages, rebuilt) = await Interruptibly.Run(() =>
        {
            using var document = Open(file, mode);
            return (document.PageCount, document.Internals.CrossReferenceRebuildReason);
        });

        pages.Should().Be(PageCount);
        rebuilt.Should().NotBeNull("the table was rebuilt, and that is reported");
    }

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task TheRecoveredTrailerStillNamesTheInformationDictionary(
        [Matrix(Damage.NoStartxref, Damage.StartxrefPointingAtGarbage, Damage.JunkPrepended)] Damage damage,
        PdfCrossReferenceFormat format)
    {
        var file = Damaged(Saved(format), damage);

        var title = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).Info.Title);

        title.Should().Be(Title);
    }

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task ADamagedFileIsStillRefusedUnderStrict(Damage damage, PdfCrossReferenceFormat format)
    {
        var file = Damaged(Saved(format), damage);

        var open = () => Interruptibly.Run(() =>
            Reader.Open(new MemoryStream(file), PdfDocumentOpenMode.Import, PdfReadAccuracy.Strict));

        await open.Should().ThrowAsync<Exception>();
    }

    [Test, Timeout(10_000)]
    public async Task AFileWithoutStartxrefSaysUnderStrictThatModerateRebuildsIt()
    {
        var file = Damaged(Saved(PdfCrossReferenceFormat.Classic), Damage.NoStartxref);

        var open = () => Interruptibly.Run(() =>
            Reader.Open(new MemoryStream(file), PdfDocumentOpenMode.Import, PdfReadAccuracy.Strict));

        (await open.Should().ThrowAsync<PdfReaderException>()).WithMessage("*PdfReadAccuracy.Moderate*");
    }

    [Test, Timeout(10_000)]
    public async Task ASoundFileReportsNoRebuild()
    {
        var file = Saved(PdfCrossReferenceFormat.Classic);

        var rebuilt = await Interruptibly.Run(() =>
            Open(file, PdfDocumentOpenMode.Import).Internals.CrossReferenceRebuildReason);

        rebuilt.Should().BeNull();
    }

    [Test, Timeout(20_000), MatrixDataSource]
    public async Task AnEncryptedDamagedFileOpensWithItsPassword(PdfCrossReferenceFormat format,
        [Matrix(Damage.NoStartxref, Damage.JunkPrepended)] Damage damage)
    {
        // In the cross-reference stream format the information dictionary is in an encrypted object
        // stream, so there the title reads back only if the members were recovered after decryption.
        var file = Damaged(Saved(format, document =>
        {
            document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
            document.SecuritySettings.OwnerPassword = "owner";
            document.SecuritySettings.UserPassword = "user";
        }), damage);

        var (pages, title) = await Interruptibly.Run(() =>
        {
            var document = Reader.Open(new MemoryStream(file), "user", PdfDocumentOpenMode.Import,
                PdfReadAccuracy.Moderate);
            return (document.PageCount, document.Info.Title);
        });

        pages.Should().Be(PageCount);
        title.Should().Be(Title);
    }

    [Test, Timeout(10_000)]
    public async Task ARebuiltFileIsRefusedForAppend()
    {
        var file = Damaged(Saved(PdfCrossReferenceFormat.Classic), Damage.NoStartxref);

        var open = () => Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Append));

        (await open.Should().ThrowAsync<PdfReaderException>()).WithMessage("*PdfDocumentOpenMode.Modify*");
    }

    [Test, Timeout(10_000)]
    public async Task ARebuiltFileSavedWholeOpensUnderStrict()
    {
        var file = Damaged(Saved(PdfCrossReferenceFormat.Stream), Damage.NoStartxref);

        var (pages, title) = await Interruptibly.Run(() =>
        {
            var output = new MemoryStream();
            Open(file, PdfDocumentOpenMode.Modify).Save(output);
            var reread = Reader.Open(output, PdfDocumentOpenMode.Import, PdfReadAccuracy.Strict);
            return (reread.PageCount, reread.Info.Title);
        });

        pages.Should().Be(PageCount);
        title.Should().Be(Title);
    }

    // ----- Files written by hand ------------------------------------------------------------------

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task TheLaterOfTwoDefinitionsOfAnObjectIsTheOneRead(
        [Matrix(PdfDocumentOpenMode.Import, PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        // An incremental update redefines the page with a wider media box, and its section is lost.
        var pdf = new SplicedPdf();
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        pdf.ClassicTable(0, 5, "/Size 5 /Root 1 0 R");
        pdf.Object(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 4 0 R >>");
        pdf.Append("xref\n0 1\n0000000000 65535 f \ntrailer\n<< /Size 5 /Root 1 0 R /Prev 0 >>\n%%EOF\n");

        var file = WithoutStartxref(pdf.ToBytes());

        var width = await Interruptibly.Run(() => Open(file, mode).Pages[0].Width.Point);

        width.Should().Be(300);
    }

    [Test, Timeout(10_000)]
    public async Task ATrailerNamingTheCatalogIsFoundBehindALaterOneThatDoesNot()
    {
        // The shape of a linearized file: its first trailer names the catalog and the information
        // dictionary, and the trailer of the main table at its end has only /Size.
        var pdf = new SplicedPdf();
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        pdf.Object(5, "<< /Title (" + Title + ") >>");
        pdf.Append("trailer\n<< /Size 6 /Root 1 0 R /Info 5 0 R >>\n");
        pdf.Append("trailer\n<< /Size 6 >>\n%%EOF\n");
        var file = pdf.ToBytes();

        var title = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).Info.Title);

        title.Should().Be(Title);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACatalogInAnObjectStreamIsFoundThroughTheCrossReferenceStreamsDictionary(
        [Matrix(PdfDocumentOpenMode.Import, PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        var pdf = new SplicedPdf();
        pdf.ObjectStream(5,
            (1, "<< /Type /Catalog /Pages 2 0 R >>"),
            (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"));
        pdf.Object(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 250 200] /Contents 4 0 R >>");
        pdf.Object(4, SplicedPdf.Stream("0 0 1 rg 0 0 10 10 re f"));
        pdf.CrossReferenceStream(6);
        var file = WithoutStartxref(pdf.ToBytes());

        var width = await Interruptibly.Run(() => Open(file, mode).Pages[0].Width.Point);

        width.Should().Be(250);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task AnObjectWrittenInFullAfterTheObjectStreamHoldingItWins(
        [Matrix(PdfDocumentOpenMode.Import, PdfDocumentOpenMode.Lazy)] PdfDocumentOpenMode mode)
    {
        var pdf = new SplicedPdf();
        pdf.ObjectStream(5,
            (1, "<< /Type /Catalog /Pages 2 0 R >>"),
            (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            (3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 250 200] >>"));
        pdf.CrossReferenceStream(6);
        pdf.Object(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 200] >>");
        var file = WithoutStartxref(pdf.ToBytes());

        var width = await Interruptibly.Run(() => Open(file, mode).Pages[0].Width.Point);

        width.Should().Be(400);
    }

    [Test, Timeout(10_000)]
    public async Task AHeaderInsideAStreamDoesNotTakeTheNumberOfTheObjectThatHasIt()
    {
        // An uncompressed stream holding the text of another file's objects, after the real ones.
        var pdf = new SplicedPdf();
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        pdf.Object(5, SplicedPdf.Stream("2 0 obj\n<< /Type /Pages /Kids [] /Count 0 >>\nendobj\n"));
        var file = pdf.ToBytes();

        var pages = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).PageCount);

        pages.Should().Be(1);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task AnEmbeddedFilesCatalogDoesNotStandInForTheFilesOwn(bool embeddedTrailer)
    {
        // The file has lost its trailer, and an uncompressed embedded file, written after the
        // file's own catalog, has a catalog of its own and, in one case, a trailer naming it.
        var embedded = "11 0 obj\n<< /Type /Catalog /Pages 12 0 R >>\nendobj\n"
                       + "12 0 obj\n<< /Type /Pages /Kids [13 0 R] /Count 1 >>\nendobj\n"
                       + "13 0 obj\n<< /Type /Page /Parent 12 0 R /MediaBox [0 0 500 500] >>\nendobj\n"
                       + (embeddedTrailer ? "trailer\n<< /Size 14 /Root 11 0 R >>\n" : "")
                       + "%%EOF\n";
        var pdf = new SplicedPdf();
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        pdf.Object(5, SplicedPdf.Stream(embedded, "/Type /EmbeddedFile"));
        var file = pdf.ToBytes();

        var width = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).Pages[0].Width.Point);

        width.Should().Be(200);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACatalogOrObjectStreamWhoseTypeIsWrittenInEscapesIsFound(
        [Matrix("/Catalog", "/ObjStm")] string name)
    {
        // With /Catalog escaped the file has no trailer, so only the catalog can be found; with
        // /ObjStm escaped the catalog is held in the object stream.
        var pdf = new SplicedPdf();
        byte[] file;
        if (name == "/Catalog")
        {
            pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
            file = pdf.ToBytes();
        }
        else
        {
            pdf.ObjectStream(5,
                (1, "<< /Type /Catalog /Pages 2 0 R >>"),
                (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"));
            pdf.Object(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>");
            pdf.CrossReferenceStream(6);
            file = WithoutStartxref(pdf.ToBytes());
        }

        file = Escaped(file, name, name == "/Catalog" ? "/Cat#61log" : "/Obj#53tm");

        var width = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).Pages[0].Width.Point);

        width.Should().Be(200);
    }

    [Test, Timeout(10_000)]
    public async Task ACrossReferenceStreamWhoseTypeIsWrittenInEscapesIsFound()
    {
        // Only the cross-reference stream names the information dictionary, so the title reads
        // back only if the stream is found as a trailer.
        var pdf = new SplicedPdf();
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        pdf.Object(5, "<< /Title (" + Title + ") >>");
        pdf.CrossReferenceStream(6, "/Info 5 0 R");
        var file = Escaped(WithoutStartxref(pdf.ToBytes()), "/XRef", "/X#52#65f");

        var title = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).Info.Title);

        title.Should().Be(Title);
    }

    [Test, Timeout(10_000)]
    public async Task ObjectsAfterAStreamWithNoEndstreamAreStillFound()
    {
        var pdf = new SplicedPdf();
        pdf.InPlaceOfObject(5, "5 0 obj\n<< /Length 999 >>\nstream\ntruncated here");
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        var file = pdf.ToBytes();

        var pages = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).PageCount);

        pages.Should().Be(1);
    }

    [Test, Timeout(10_000)]
    public async Task AFileWithNoTrailerAndNoCatalogIsRefusedSayingSo()
    {
        var file = Encoding.Latin1.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Pages /Kids [] /Count 0 >>\nendobj\n");

        var open = () => Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import));

        (await open.Should().ThrowAsync<PdfReaderException>()).WithMessage("*neither a trailer nor a document catalog*");
    }

    // ----- What the scan costs --------------------------------------------------------------------

    [Test, Timeout(60_000)]
    public async Task TheScanReadsALargeFileAChunkAtATimeWithoutHoldingIt()
    {
        const long Filler = 512L * 1024 * 1024;
        var pdf = new SplicedPdf();
        pdf.Object(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        pdf.Object(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>");
        pdf.StreamOfFiller(4, Filler);
        pdf.Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        var stream = new RecordingStream(pdf.ToStream());

        var (pages, allocated) = await Interruptibly.Run(() =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            using var document = Reader.Open(stream, PdfDocumentOpenMode.Lazy, PdfReadAccuracy.Moderate);
            var count = document.PageCount;
            return (count, GC.GetAllocatedBytesForCurrentThread() - before);
        });

        pages.Should().Be(1);
        allocated.Should().BeLessThan(4 * 1024 * 1024);
        stream.LargestRead.Should().BeLessThanOrEqualTo(80 * 1024);
        // The backward search for startxref and the scan each read the file once, and only the scan
        // finds the catalog, which is past the stream.
        var searchForStartxref = stream.Length;
        var scan = stream.Length;
        const long objectsRead = 1024 * 1024;
        stream.BytesRead.Should().BeInRange(scan, searchForStartxref + scan + objectsRead);
    }

    [Test, Timeout(30_000)]
    public async Task AFileOfNothingButHeadersIsScannedInOnePass()
    {
        // Every one of these is a header to the scan, and all but the last are for the same number,
        // so the table it builds stays one entry long. A quarter of a million is two megabytes over
        // 32 chunks: a scan that did work in proportion to the headers before each one would take
        // tens of seconds, and with coverage instrumentation the linear one takes under a second.
        var junk = string.Concat(Enumerable.Repeat("1 0 obj ", 256 * 1024));
        var pdf = new SplicedPdf();
        pdf.Append(junk + "\n");
        pdf.OnePage("0 0 1 rg 0 0 10 10 re f");
        var file = pdf.ToBytes();

        var pages = await Interruptibly.Run(() => Open(file, PdfDocumentOpenMode.Import).PageCount);

        pages.Should().Be(1);
    }

    // ----- Helpers --------------------------------------------------------------------------------

    private static PdfDocument Open(byte[] file, PdfDocumentOpenMode mode) =>
        Reader.Open(new MemoryStream(file), mode, PdfReadAccuracy.Moderate);

    private static byte[] Saved(PdfCrossReferenceFormat format, Action<PdfDocument> configure = null)
    {
        var document = new PdfDocument();
        document.Options.CrossReferenceFormat = format;
        document.Info.Title = Title;
        for (var page = 0; page < PageCount; page++)
            document.AddPage();
        configure?.Invoke(document);

        var output = new MemoryStream();
        document.Save(output);
        return output.ToArray();
    }

    private static byte[] Damaged(byte[] file, Damage damage) => damage switch
    {
        Damage.NoStartxref => WithoutStartxref(file),
        Damage.NoTrailer => WithoutTrailer(file),
        Damage.StartxrefPointingAtGarbage => WithStartxrefAt(file, 3),
        Damage.JunkPrepended => [.. Encoding.Latin1.GetBytes("%PDF-1.7\n% junk a mailer put in front\n"), .. file],
        _ => throw new ArgumentOutOfRangeException(nameof(damage))
    };

    private static byte[] WithoutStartxref(byte[] file)
    {
        var text = Encoding.Latin1.GetString(file);
        var at = text.LastIndexOf("startxref", StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(text[..at] + new string(' ', "startxref".Length) + text[(at + "startxref".Length)..]);
    }

    /// <summary>
    /// Every <c>/Type</c> of <paramref name="name" /> written as <paramref name="escaped" />. The
    /// file grows, which only a rebuilt table can follow.
    /// </summary>
    private static byte[] Escaped(byte[] file, string name, string escaped) =>
        Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(file).Replace("/Type " + name, "/Type " + escaped));

    /// <summary>Every trailer, a <c>trailer</c> dictionary or a cross-reference stream, blanked out.</summary>
    private static byte[] WithoutTrailer(byte[] file)
    {
        var text = Encoding.Latin1.GetString(file);
        var end = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var start = text.LastIndexOf("trailer", end, StringComparison.Ordinal);
        if (start < 0)
            start = text.LastIndexOf(" obj", text.LastIndexOf("/XRef", end, StringComparison.Ordinal), StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(text[..start] + new string(' ', end - start) + text[end..]);
    }

    private static byte[] WithStartxrefAt(byte[] file, long position)
    {
        var text = Encoding.Latin1.GetString(file);
        var at = text.LastIndexOf("startxref", StringComparison.Ordinal) + "startxref".Length;
        var eof = text.IndexOf("%%EOF", at, StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(text[..at] + "\n" + position + "\n" + text[eof..]);
    }
}
