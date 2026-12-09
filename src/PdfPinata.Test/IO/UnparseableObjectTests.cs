using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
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

    [Test, Timeout(10_000), MatrixDataSource]
    public async Task ACatalogThatCannotBeParsedStillFailsTheOpenUnderModerate(EagerMode mode)
    {
        var pdf = RawPdf.Build(Objects(Garbled));

        var opening = () => Interruptibly.Run(() =>
        {
            Reader.Open(new MemoryStream(pdf), (PdfDocumentOpenMode)mode, PdfReadAccuracy.Moderate).Dispose();
            return true;
        });

        await opening.Should().ThrowAsync<PdfReaderException>().WithMessage("*catalog*");
    }

    private static string Body(Damage damage) => damage == Damage.Garbled ? Garbled : TooDeep;

    private static string[] Objects(string catalog, params string[] more) =>
    [
        catalog,
        "<</Type/Pages/Kids[3 0 R]/Count 1>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 100 100]>>",
        .. more
    ];
}
