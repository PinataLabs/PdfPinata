using System.IO;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Filters;
using PdfPinata.Pdf.IO;
using TUnit.Core;

namespace PdfPinata.Test.Security;

/// <summary>
///   A stream can name a crypt filter of its own, in a <c>/Filter /Crypt</c> ahead of its other
///   filters (ISO 32000-1 7.4.10), and is decrypted with that filter rather than with
///   <c>/StmF</c>. At <c>/V</c> 4 and later, a missing <c>/StmF</c> or <c>/StrF</c> is
///   <c>/Identity</c> (Table 20). Issue #328.
/// </summary>
public class StreamCryptFilterTests
{
    private const string OwnCryptFilter = " /Filter /Crypt /DecodeParms << /Name /StdCF >>";

    [Test]
    [Arguments("/V2", OwnCryptFilter)]
    [Arguments("/AESV2", OwnCryptFilter)]
    [Arguments("/AESV3", OwnCryptFilter)]
    [Arguments("/V2", " /Filter [/Crypt] /DecodeParms [<< /Name /StdCF >>]")]
    public void AStreamNamingACryptFilterIsDecryptedWithItThoughStreamsAreIdentity(string method, string entries)
    {
        var document = new CryptFilterDocument
        {
            Method = method, StreamFilter = "/Identity", MetadataUnderStdCF = true, MetadataEntries = entries
        };

        var read = Open(document.Build());

        var metadata = Metadata(read);
        metadata.Stream.Value.Should().Equal(document.Metadata);
        metadata.Elements.ContainsKey("/Filter").Should().BeFalse("the crypt filter has been applied");
        metadata.Elements.ContainsKey("/DecodeParms").Should().BeFalse();
        metadata.Stream.UnfilteredValue.Should().Equal(document.Metadata);
        ContentOf(read).Should().Equal(document.Content, "every other stream is under /Identity");
    }

    [Test]
    [Arguments("/V2", "/Filter 8 0 R /DecodeParms 9 0 R")]
    [Arguments("/V2", "/Filter [8 0 R] /DecodeParms [9 0 R]")]
    [Arguments("/AESV2", "/Filter [8 0 R] /DecodeParms [9 0 R]")]
    [Arguments("/AESV3", "/Filter [8 0 R] /DecodeParms [9 0 R]")]
    public void ACryptFilterNamedThroughAReferenceIsFollowed(string method, string entries)
    {
        var document = new CryptFilterDocument
        {
            Method = method, StreamFilter = "/Identity", MetadataUnderStdCF = true, MetadataEntries = " " + entries,
            ExtraObjects = ["/Crypt", "<< /Name /StdCF >>"]
        };

        var metadata = Metadata(Open(document.Build()));

        metadata.Stream.UnfilteredValue.Should().Equal(document.Metadata);
        metadata.Elements.ContainsKey("/Filter").Should().BeFalse("the crypt filter has been applied");
    }

    [Test]
    [Arguments("[/Crypt 8 0 R]", "/FlateDecode")]
    [Arguments("[8 0 R /FlateDecode]", "/Crypt")]
    public void AChainBehindACryptFilterIsFollowedThroughAReference(string filters, string extraObject)
    {
        var plain = new CryptFilterDocument().Metadata;
        var document = new CryptFilterDocument
        {
            Method = "/AESV2", StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = $" /Filter {filters} /DecodeParms [<< /Name /StdCF >> null]",
            Metadata = Filtering.FlateDecode.Encode(plain), ExtraObjects = [extraObject]
        };

        Metadata(Open(document.Build())).Stream.UnfilteredValue.Should().Equal(plain);
    }

    [Test]
    [MatrixDataSource]
    public void StreamsSharingTheirArraysAreEachDecryptedWithTheirOwnCryptFilter(
        [Matrix("/V2", "/AESV2", "/AESV3")] string method,
        [Matrix("/Filter 8 0 R /DecodeParms [<< /Name /StdCF >> << /Predictor 1 >>]",
            "/Filter [/Crypt /FlateDecode] /DecodeParms 9 0 R",
            "/Filter 8 0 R /DecodeParms 9 0 R",
            "/Filter [/Crypt /FlateDecode] /DecodeParms [<< /Name /StdCF >> << /Predictor 1 >>]")] string entries)
    {
        var plain = new CryptFilterDocument();
        var fixture = new CryptFilterDocument
        {
            Method = method, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " " + entries, ContentEntries = entries,
            Metadata = Filtering.FlateDecode.Encode(plain.Metadata),
            Content = Filtering.FlateDecode.Encode(plain.Content),
            ExtraObjects = ["[/Crypt /FlateDecode]", "[<< /Name /StdCF >> << /Predictor 1 >>]"]
        };

        var document = Pdf.IO.PdfReader.Open(new MemoryStream(fixture.Build()),
            CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Modify);
        ShouldHoldBoth(document);

        document.SecuritySettings.UserPassword = "user771";
        using var saved = new MemoryStream();
        document.Save(saved, false);
        saved.Position = 0;
        ShouldHoldBoth(Pdf.IO.PdfReader.Open(saved, "user771", PdfDocumentOpenMode.Import));

        void ShouldHoldBoth(PdfDocument read)
        {
            var metadata = Metadata(read);
            var content = read.Pages[0].Elements.GetDictionary("/Contents");
            metadata.Stream.UnfilteredValue.Should().Equal(plain.Metadata);
            content.Stream.UnfilteredValue.Should().Equal(plain.Content);
            foreach (var stream in new[] { metadata, content })
            {
                stream.Elements.GetArray("/Filter").Elements.Should().ContainSingle().Which.ToString().Should().Be("/FlateDecode");
                stream.Elements.GetArray("/DecodeParms").Elements.Should().ContainSingle()
                    .Which.Should().BeAssignableTo<PdfDictionary>().Which.Elements.GetInteger("/Predictor").Should().Be(1);
            }
        }
    }

    [Test]
    [Arguments("/V2")]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AStreamNamingTheCryptFilterStreamsAreUnderAlreadyLosesItsCryptEntry(string method)
    {
        var document = new CryptFilterDocument { Method = method, MetadataEntries = OwnCryptFilter };

        var read = Open(document.Build());

        var metadata = Metadata(read);
        metadata.Elements.ContainsKey("/Filter").Should().BeFalse();
        metadata.Stream.UnfilteredValue.Should().Equal(document.Metadata);
    }

    [Test]
    [Arguments("/V2")]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AMissingStmFMeansStreamsAreNotEncrypted(string method)
    {
        var document = new CryptFilterDocument { Method = method, StreamFilter = null };

        var read = Open(document.Build());

        ContentOf(read).Should().Equal(document.Content);
        Metadata(read).Stream.Value.Should().Equal(document.Metadata);
        read.Info.Title.Should().Be(document.Title, "strings are still under /StdCF");
    }

    [Test]
    [Arguments("/V2")]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AMissingStrFMeansStringsAreNotEncrypted(string method)
    {
        var document = new CryptFilterDocument { Method = method, StringFilter = null };

        var read = Open(document.Build());

        read.Info.Title.Should().Be(document.Title);
        ContentOf(read).Should().Equal(document.Content, "streams are still under /StdCF");
    }

    private static PdfDocument Open(byte[] bytes) =>
        Pdf.IO.PdfReader.Open(new MemoryStream(bytes), "", PdfDocumentOpenMode.Import);

    private static PdfDictionary Metadata(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/Metadata");

    private static byte[] ContentOf(PdfDocument document) =>
        document.Pages[0].Elements.GetDictionary("/Contents").Stream.Value;
}
