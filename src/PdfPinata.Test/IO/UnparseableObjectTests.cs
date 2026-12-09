using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Exceptions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.IO;

/// <summary>
///   An indirect object that cannot be parsed (#423). Under Moderate an eager open reads it as
///   null and records it, as qpdf opens such a file with a warning; under Strict it fails the open,
///   and a lazy document still throws on the read that reaches it.
/// </summary>
public class UnparseableObjectTests
{
    /// <summary>A dictionary closed by an array's bracket.</summary>
    private const string Garbled = "<</A ] >>";

    private static readonly string TooDeep =
        new string('[', ParserProbe.MaximumNesting + 2) + new string(']', ParserProbe.MaximumNesting + 2);

    public enum Damage
    {
        Garbled,
        TooDeep
    }

    /// <summary>
    ///   How the file says where its objects are. A cross-reference stream's /Root is read before
    ///   the table it is in is finished, so it is a temporary reference with no value until
    ///   <c>PdfTrailer.Finish</c> replaces it.
    /// </summary>
    public enum Indexing
    {
        Table,
        Stream
    }

    public enum EagerMode
    {
        Modify = PdfDocumentOpenMode.Modify,
        Import = PdfDocumentOpenMode.Import,
        ReadOnly = PdfDocumentOpenMode.ReadOnly,
        Append = PdfDocumentOpenMode.Append
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task AnObjectNothingRefersToDoesNotStopTheDocumentOpeningUnderModerate(Damage damage, EagerMode mode)
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R>>", Body(damage)));

        var opened = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate);
            return (document.PageCount, Unreadable: document.Internals.UnreadableObjects.Keys.Select(id => id.ObjectNumber).ToArray());
        });

        opened.PageCount.Should().Be(1);
        opened.Unreadable.Should().Equal(4);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task AnObjectSomethingRefersToIsReadAsNullUnderModerate(Damage damage, EagerMode mode)
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R/Bad 4 0 R/Good 5 0 R>>", Body(damage), "(fine)"));

        var read = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate);
            var catalog = document.Internals.Catalog;
            return (Bad: catalog.Elements.GetValue("/Bad"), Good: catalog.Elements.GetString("/Good"));
        });

        read.Bad.Should().BeNull();
        read.Good.Should().Be("fine", "the objects after the one that failed are read as before");
    }

    [Test, Timeout(10_000)]
    [Arguments(Damage.Garbled, "*Unexpected token*")]
    [Arguments(Damage.TooDeep, "*nested deeper*")]
    public async Task WhyTheObjectCouldNotBeReadIsRecorded(Damage damage, string reason)
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R/Bad 4 0 R>>", Body(damage)));

        var unreadable = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import, PdfReadAccuracy.Moderate);
            return document.Internals.UnreadableObjects.ToArray();
        });

        unreadable.Should().ContainSingle();
        unreadable[0].Key.Should().Be(new PdfObjectID(4));
        unreadable[0].Value.Should().BeOfType<PdfReaderException>().Which.Message.Should().Match(reason);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task AnObjectThatCannotBeParsedStillFailsTheOpenUnderStrict(Damage damage, EagerMode mode)
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R>>", Body(damage)));

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Strict).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>();
    }

    [Test, Timeout(10_000)]
    public async Task AnObjectThatFailedPartWayLeavesNothingBehindForTheNextOne()
    {
        // "[0 R]" has no object number for its reference. Read alone it is unreadable; read after
        // "<</A 7 ]>>" failed, it took as its number the 7 that object left on the parser's stack.
        const string ReferenceWithNoNumber = "[0 R]";
        var alone = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R/Next 5 0 R>>", "(fine)", ReferenceWithNoNumber));
        var after = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R/Next 5 0 R>>", "<</A 7 ]>>", ReferenceWithNoNumber));

        var read = await Interruptibly.Run(() => (Alone: ObjectFive(alone), After: ObjectFive(after)));

        read.After.Should().Be(read.Alone, "object 5 reads the same whatever failed before it");
        read.Alone.Unreadable.Should().BeTrue();

        static (bool Unreadable, string Value) ObjectFive(byte[] pdf)
        {
            using var document = Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import, PdfReadAccuracy.Moderate);
            return (document.Internals.UnreadableObjects.ContainsKey(new PdfObjectID(5)),
                document.Internals.Catalog.Elements.GetObject("/Next")?.ToString());
        }
    }

    [Test, Timeout(10_000)]
    [Arguments(PdfReadAccuracy.Strict)]
    [Arguments(PdfReadAccuracy.Moderate)]
    public async Task ALazyDocumentStillThrowsOnTheReadThatReachesTheObject(PdfReadAccuracy accuracy)
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R/Bad 4 0 R>>", Garbled));

        var reading = () => Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Lazy, accuracy);
            return document.Internals.Catalog.Elements.GetObject("/Bad");
        });

        await reading.Should().ThrowAsync<PdfReaderException>();
    }

    [Test, Timeout(10_000)]
    public async Task ADocumentWithAnObjectReadAsNullSavesAndReadsBack()
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R/Bad 4 0 R>>", Garbled));

        var reread = await Interruptibly.Run(() =>
        {
            var saved = new MemoryStream();
            using (var document = Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Modify, PdfReadAccuracy.Moderate))
                document.Save(saved);

            using var again = Reader.Open(new MemoryStream(saved.ToArray()), PdfDocumentOpenMode.Import);
            return (again.PageCount, Bad: again.Internals.Catalog.Elements.GetValue("/Bad"));
        });

        reread.PageCount.Should().Be(1);
        reread.Bad.Should().BeNull();
    }

    [Test, Timeout(10_000)]
    public async Task AnObjectWithNoPositionSavesAsNullRatherThanAsAnotherObject()
    {
        var pdf = WithObjectFiveNowhere();

        var reread = await Interruptibly.Run(() =>
        {
            var saved = new MemoryStream();
            using (var document = Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Modify, PdfReadAccuracy.Moderate))
                document.Save(saved);

            using var again = Reader.Open(new MemoryStream(saved.ToArray()), PdfDocumentOpenMode.Import);
            var catalog = again.Internals.Catalog;
            return (again.PageCount, Bad: catalog.Elements.GetObject("/Bad")?.ToString(), Good: catalog.Elements.GetString("/Good"));
        });

        reread.PageCount.Should().Be(1);
        reread.Bad.Should().BeNull("a reference to an object the file does not hold reads as null");
        reread.Good.Should().Be("fine");
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task AnObjectWithNoPositionIsRecordedUnderModerate(EagerMode mode)
    {
        var pdf = WithObjectFiveNowhere();

        var unreadable = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate);
            return document.Internals.UnreadableObjects.ToArray();
        });

        unreadable.Should().ContainSingle();
        unreadable[0].Key.Should().Be(new PdfObjectID(5));
        unreadable[0].Value.Should().BeOfType<PositionNotFoundException>();
    }

    [Test, Timeout(10_000)]
    public async Task AnObjectWithNoPositionStillFailsTheOpenUnderStrict()
    {
        var pdf = WithObjectFiveNowhere();

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Modify, PdfReadAccuracy.Strict).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PositionNotFoundException>();
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACatalogWithNoPositionStillFailsTheOpenUnderModerate(EagerMode mode)
    {
        var pdf = new SplicedPdf();
        pdf.Object(2, "<</Type/Pages/Kids[3 0 R]/Count 1>>");
        pdf.Object(3, "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>");
        pdf.ObjectStream(4, (1, "(unused)"));
        pdf.Object(4, SplicedPdf.Stream("8 0 <</Type/Catalog/Pages 2 0 R>>\n", "/Type /ObjStm /N 1 /First 4"));
        pdf.CrossReferenceStream(5);
        var bytes = pdf.ToBytes();

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(bytes), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>().WithMessage("*catalog*");
    }

    /// <summary>
    ///   <see cref="Compressed(string, (int, string)[])" /> with object 5 found nowhere: the
    ///   cross-reference stream puts it first in object stream 4, and the stream's own header says
    ///   the object there is 8.
    /// </summary>
    private static byte[] WithObjectFiveNowhere() =>
        Compressed(SplicedPdf.Stream("8 0 6 7 (lost)\n(fine)\n", "/Type /ObjStm /N 2 /First 8"),
            (5, "(unused)"), (6, "(unused)"));

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACatalogThatCannotBeParsedStillFailsTheOpenUnderModerate(EagerMode mode, Indexing index)
    {
        var pdf = IndexedBy(index, Garbled, "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>");

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>().WithMessage("*catalog*");
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACompressedObjectThatCannotBeParsedIsReadAsNullUnderModerate(EagerMode mode)
    {
        var pdf = Compressed((5, Garbled), (6, "(fine)"));

        var read = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate);
            var catalog = document.Internals.Catalog;
            return (Bad: catalog.Elements.GetValue("/Bad"), Good: catalog.Elements.GetString("/Good"),
                Unreadable: document.Internals.UnreadableObjects.Keys.Select(id => id.ObjectNumber).ToArray());
        });

        read.Bad.Should().BeNull();
        read.Good.Should().Be("fine", "the other objects in the same object stream are read as before");
        read.Unreadable.Should().Equal(5);
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACompressedObjectThatCannotBeParsedStillFailsTheOpenUnderStrict(EagerMode mode)
    {
        var pdf = Compressed((5, Garbled), (6, "(fine)"));

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Strict).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>();
    }

    [Test, Timeout(10_000)]
    [Arguments(Garbled)]
    [Arguments("<</Type/ObjStm/N 1/First 4>>")]
    public async Task AnObjectStreamThatCannotBeReadStillFailsTheOpenUnderModerate(string objectStream)
    {
        // Every object in it would be lost, which is not the same decision as losing one.
        var pdf = Compressed(objectStream, (5, "(fine)"), (6, "(fine)"));

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import, PdfReadAccuracy.Moderate).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>();
    }

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task APageTreeRootThatCannotBeParsedStillFailsTheOpenUnderModerate(EagerMode mode, Indexing index)
    {
        var pdf = IndexedBy(index, "<</Type/Catalog/Pages 2 0 R>>", Garbled,
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>");

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>().WithMessage("*page tree*object 2*");
    }

    [Test, Timeout(10_000)]
    public async Task AnEncryptedDocumentWithAnObjectThatCannotBeParsedOpensUnderModerate()
    {
        var encrypted = new PdfDocument();
        encrypted.AddPage();
        encrypted.SecuritySettings.UserPassword = "user";
        var (pdf, bad) = WithAGarbledObjectAppended(Saved.Bytes(encrypted));

        var opened = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), "user", PdfDocumentOpenMode.Import,
                PdfReadAccuracy.Moderate);
            return (document.PageCount, Unreadable: document.Internals.UnreadableObjects.Keys.Select(id => id.ObjectNumber).ToArray());
        });

        opened.PageCount.Should().Be(1);
        opened.Unreadable.Should().Equal(bad);
    }

    [Test, Timeout(10_000)]
    public async Task TheRecordCannotBeChangedByTheCaller()
    {
        var pdf = RawPdf.Build(Objects("<</Type/Catalog/Pages 2 0 R>>", Garbled));

        var (clearing, count) = await Interruptibly.Run(() =>
        {
            using var document = Reader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import, PdfReadAccuracy.Moderate);
            var record = document.Internals.UnreadableObjects;
            try
            {
                ((IDictionary<PdfObjectID, Exception>)record).Clear();
                return (null, record.Count);
            }
            catch (NotSupportedException refused)
            {
                return (refused, record.Count);
            }
        });

        clearing.Should().NotBeNull("clearing the record is refused");
        count.Should().Be(1);
    }

    /// <summary><paramref name="bodies" /> as objects 1 onwards, with /Root naming object 1.</summary>
    private static byte[] IndexedBy(Indexing index, params string[] bodies)
    {
        var pdf = new SplicedPdf();
        for (var number = 1; number <= bodies.Length; number++)
            pdf.Object(number, bodies[number - 1]);

        if (index == Indexing.Table)
            pdf.ClassicTable(0, bodies.Length + 1, "/Size " + (bodies.Length + 1) + " /Root 1 0 R");
        else
            pdf.CrossReferenceStream(bodies.Length + 1);
        return pdf.ToBytes();
    }

    private static string Body(Damage damage) => damage == Damage.Garbled ? Garbled : TooDeep;

    private static string[] Objects(string catalog, params string[] more) =>
    [
        catalog,
        "<</Type/Pages/Kids[3 0 R]/Count 1>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>",
        .. more
    ];

    /// <summary>
    ///   A catalog naming objects 5 and 6 as /Bad and /Good, a page tree, and
    ///   <paramref name="compressed" /> in object stream 4, found through cross-reference stream 7.
    /// </summary>
    private static byte[] Compressed(params (int Number, string Body)[] compressed) =>
        Compressed(null, compressed);

    /// <param name="objectStream">Written in place of object stream 4 after it, when not null.</param>
    private static byte[] Compressed(string objectStream, params (int Number, string Body)[] compressed)
    {
        var pdf = new SplicedPdf();
        pdf.Object(1, "<</Type/Catalog/Pages 2 0 R/Bad 5 0 R/Good 6 0 R>>");
        pdf.Object(2, "<</Type/Pages/Kids[3 0 R]/Count 1>>");
        pdf.Object(3, "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>");
        pdf.ObjectStream(4, compressed);
        if (objectStream != null)
            pdf.Object(4, objectStream);
        pdf.CrossReferenceStream(7);
        return pdf.ToBytes();
    }

    /// <summary>
    ///   <paramref name="pdf" /> with a revision appended that adds one garbled object nothing
    ///   refers to, and the number it was given. The trailer is copied, so /Encrypt and /ID hold.
    /// </summary>
    private static (byte[] Pdf, int Number) WithAGarbledObjectAppended(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var startxref = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var trailerAt = text.LastIndexOf("trailer", startxref, StringComparison.Ordinal);
        trailerAt.Should().BePositive("the saved document has a classic trailer to copy");
        var trailer = text[(trailerAt + "trailer".Length)..startxref].Trim();
        var previous = Regex.Match(text[startxref..], @"\d+").Value;
        var number = int.Parse(Regex.Match(trailer, @"/Size\s*(\d+)").Groups[1].Value);

        var appended = new StringBuilder(text);
        var objectAt = appended.Length;
        appended.Append(number).Append(" 0 obj\n").Append(Garbled).Append("\nendobj\n");
        var xrefAt = appended.Length;
        appended.Append("xref\n").Append(number).Append(" 1\n").Append(objectAt.ToString("D10")).Append(" 00000 n \n");
        var revised = Regex.Replace(trailer, @"/Size\s*\d+", "/Size " + (number + 1));
        revised = revised[..revised.LastIndexOf(">>", StringComparison.Ordinal)] + "/Prev " + previous + ">>";
        appended.Append("trailer\n").Append(revised).Append("\nstartxref\n").Append(xrefAt).Append("\n%%EOF\n");

        return (Encoding.Latin1.GetBytes(appended.ToString()), number);
    }
}
