using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AwesomeAssertions;
using ImageMagick;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.AcroForms;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Metadata;
using PdfPinata.Pdf.Signatures;
using PdfPinata.Signing;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   What the writer adds on its own that PDF 2.0 deprecates is left out of a 2.0 document, and the
///   XMP packet 2.0 reads first is written. A document below 2.0 has what it always had, and what a
///   file came with is kept.
/// </summary>
public class DeprecatedAtPdf20Tests : IDisposable
{
    private const string ProcSet = "/ProcSet";

    // With its bracket, because a /ToUnicode map names a PostScript ProcSet of its own.
    private const string WrittenProcSet = "/ProcSet [";

    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";

    private readonly Rasterizations _rasterizations = new("DeprecatedAtPdf20");

    public void Dispose() => _rasterizations.Dispose();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ANewDocumentHasNoProcSetWheneverItsVersionIsSet(bool versionFirst)
    {
        var bytes = Saved.Bytes(Drawn(20, versionFirst));

        Text(bytes).Should().NotContain(WrittenProcSet);
        var resources = Saved.Open(bytes).Pages[0].Elements.GetDictionary("/Resources");
        resources.Elements.GetDictionary("/Font").Elements.Count.Should().Be(1);
        resources.Elements.GetDictionary("/XObject").Elements.Count.Should().Be(2, "an image and a form");
    }

    [Test]
    public void ADocumentWrittenWithObjectStreamsHasNoProcSet()
    {
        var document = Drawn(20);
        document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        document.Options.CompressContentStreams = false;

        var reopened = Saved.Open(Saved.Bytes(document));

        reopened.Pages[0].Elements.GetDictionary("/Resources").Elements.ContainsKey(ProcSet).Should().BeFalse();
        reopened.Internals.Catalog.Elements.GetDictionary("/Metadata").Should().NotBeNull();
    }

    [Test]
    public void ADuplicatedPageHasNoProcSet()
    {
        var document = Drawn(20);
        document.Pages.Duplicate(0, 1);

        Text(Saved.Bytes(document)).Should().NotContain(WrittenProcSet);
    }

    [Test]
    public void ADocumentWrittenByCloseIsAPdf20DocumentToo()
    {
        using var output = new MemoryStream();
        var document = new PdfDocument(output);
        Draw(document);
        document.Version = 20;

        document.Close();

        Text(output.ToArray()).Should().NotContain(WrittenProcSet).And.Contain("/Type /Metadata");
    }

    [Test]
    public void ADocumentBelowPdf20KeepsItsProcSetAndHasNoPacket()
    {
        var text = Text(Saved.Bytes(Drawn(17)));

        text.Should().Contain("/ProcSet [/PDF/Text/ImageB/ImageC/ImageI]").And.NotContain("/Metadata");
    }

    [Test]
    public void TheVersionAtTheTimeOfTheSaveDecides()
    {
        var document = Drawn(20);
        Saved.Bytes(document);

        document.Version = 17;
        var text = Text(Saved.Bytes(document));

        text.Should().Contain(WrittenProcSet).And.NotContain("/Metadata");
    }

    [Test]
    public void ThePacketSaysWhatInfoSays()
    {
        var document = Drawn(20);
        document.Info.Title = "A title & more";
        document.Info.Author = "An author";

        var reopened = Saved.Open(Saved.Bytes(document));

        reopened.Info.Title.Should().Be("A title & more");
        reopened.Info.Author.Should().Be("An author");
        var packet = Packet(reopened);
        packet.Descendants(Dc + "title").Single().Value.Trim().Should().Be("A title & more");
        packet.Descendants(Dc + "creator").Single().Value.Trim().Should().Be("An author");
        DateTimeOffset.Parse(packet.Descendants(Xmp + "CreateDate").Single().Value).UtcDateTime
            .Should().Be(reopened.Info.CreationDate.ToUniversalTime());
    }

    [Test]
    public void ThePacketIsBuiltAfreshByEverySave()
    {
        var document = Drawn(20);
        document.Info.Title = "First";
        Saved.Bytes(document);

        document.Info.Title = "Second";
        var bytes = Saved.Bytes(document);

        Regex.Matches(Text(bytes), "/Type /Metadata").Should().ContainSingle();
        Packet(Saved.Open(bytes)).Descendants(Dc + "title").Single().Value.Trim().Should().Be("Second");
    }

    [Test]
    public void ACharacterThePacketCannotCarryStaysInInfo()
    {
        var document = Drawn(20);
        document.Info.Title = "One\u0001Two";
        document.Info.Subject = "";

        var reopened = Saved.Open(Saved.Bytes(document));

        reopened.Info.Title.Should().Be("One\u0001Two");
        reopened.Info.Elements.ContainsKey("/Subject").Should().BeTrue();
        Packet(reopened).Descendants(Dc + "title").Single().Value.Trim().Should().Be("OneTwo");
    }

    [Test]
    public void AnInfoEntryThatIsNotTextDoesNotStopTheSave()
    {
        var document = Drawn(20);
        document.Info.Elements.SetInteger("/Title", 5);
        document.Info.Elements.SetInteger("/CreationDate", 5);

        var reopened = Saved.Open(Saved.Bytes(document));

        reopened.Info.Elements.GetInteger("/Title").Should().Be(5);
        Packet(reopened).Descendants(Dc + "title").Should().BeEmpty();
    }

    [Test]
    public void AHookThatShapesThePacketIsCalled()
    {
        var document = Drawn(20);
        var called = 0;
        document.AddMetadataContributor(_ => called++);

        Saved.Bytes(document);

        called.Should().Be(1);
    }

    [Test]
    public void NoMetadataStillWritesNoPacket()
    {
        var document = Drawn(20);
        document.Options.MetadataStrategy = PdfMetadataStrategy.NoMetadata;

        Text(Saved.Bytes(document)).Should().NotContain("/Metadata");
    }

    [Test]
    public void AReadDocumentKeepsItsOwnProcSetAndPacket()
    {
        var reopened = Saved.Open(Pdf20WithItsOwn("/PDF", "OWN-PACKET"));
        using (var gfx = XGraphics.FromPdfPage(reopened.Pages[0]))
            gfx.DrawString("More", new XFont("Arial", 12), XBrushes.Black, 40, 300);
        reopened.Info.Title = "New title";

        var saved = Saved.Open(Saved.Bytes(reopened));

        saved.Pages[0].Resources.Elements.GetArray(ProcSet).Elements.Select(name => name.ToString())
            .Should().Equal("/PDF");
        Encoding.UTF8.GetString(PacketBytes(saved)).Should().Be("OWN-PACKET");
    }

    [Test]
    public void AnImportedPageKeepsTheProcSetItsFileHad()
    {
        var source = Drawn(17).Reopened(PdfDocumentOpenMode.Import);
        var document = new PdfDocument { Version = 20 };
        _ = document.AddPage(source.Pages[0]);

        var page = Saved.Open(Saved.Bytes(document)).Pages[0];

        page.Resources.Elements.GetArray(ProcSet).Elements.Count.Should().Be(5);
    }

    [Test]
    public void AnExampleFileWithAPacketKeepsItByteForByte()
    {
        var path = PathHelper.GetInstance().GetAssetPath("Pdf20Examples", "Simple PDF 2.0 file.pdf");
        var original = PacketBytes(Pdf.IO.PdfReader.Open(path, PdfDocumentOpenMode.ReadOnly));

        var saved = Saved.Open(Saved.Bytes(Pdf.IO.PdfReader.Open(path, PdfDocumentOpenMode.Modify)));

        PacketBytes(saved).Should().Equal(original);
    }

    [Test]
    public void AReadDocumentWithNoPacketGetsOneFromAFullSave()
    {
        var reopened = Saved.Open(Bare20());

        Packet(Saved.Open(Saved.Bytes(reopened))).Descendants(Dc + "title").Single().Value.Trim()
            .Should().Be("Bare");
    }

    [Test]
    public void ARevisionAppendsNoPacketAndRewritesNoPage()
    {
        var original = Bare20();

        var updated = Revisions.AppendChange(original, document => document.Info.Title = "Changed");

        var appended = Revisions.Appended(updated, original.Length);
        appended.Should().NotContain("/Metadata").And.NotContain("/Type /Page").And.NotContain("/Catalog");
        Saved.Open(updated).Info.Title.Should().Be("Changed");
    }

    [Test]
    public void ARevisionThatRaisesTheVersionAppendsNoPacketAndKeepsTheProcSetOfTheFile()
    {
        var original = Saved.Bytes(Drawn(17));

        var updated = Revisions.AppendChange(original, document =>
        {
            document.Version = 20;
            _ = document.AddPage().Resources;
        });

        Revisions.Appended(updated, original.Length).Should().NotContain("/Metadata").And.NotContain(WrittenProcSet);
        var reopened = Saved.Open(updated);
        reopened.Version.Should().Be(20);
        reopened.Pages[0].Resources.Elements.ContainsKey(ProcSet).Should().BeTrue();
    }

    [Test]
    public void ARevisionAfterAFullSaveOfTheSameDocumentAppendsNoPacket()
    {
        var original = Bare20();

        var updated = Revisions.AppendChange(original, document => Saved.Bytes(document));

        Revisions.Appended(updated, original.Length).Should().NotContain("/Metadata").And.NotContain("/Catalog");
    }

    [Test]
    [Arguments(PdfCrossReferenceFormat.Classic)]
    [Arguments(PdfCrossReferenceFormat.Stream)]
    public void ADocumentOpenForAppendingCanBeFullySavedTwice(PdfCrossReferenceFormat format)
    {
        var document = Saved.Open(Bare20(), PdfDocumentOpenMode.Append);
        document.Options.CrossReferenceFormat = format;
        Saved.Bytes(document);
        document.Info.Title = "Second";
        _ = document.AddPage();

        var reopened = Saved.Open(Saved.Bytes(document));

        reopened.PageCount.Should().Be(2);
        Packet(reopened).Descendants(Dc + "title").Single().Value.Trim().Should().Be("Second");
    }

    [Test]
    [MatrixDataSource]
    public void ASaveThatAddsNoPacketHoldsNothingOfTheOneBefore(
        [Matrix(PdfDocumentOpenMode.Modify, PdfDocumentOpenMode.Append)] PdfDocumentOpenMode mode,
        [Matrix("NoMetadata", "a lower version", "a packet of the caller's")] string reason)
    {
        var document = Saved.Open(Bare20(), mode);
        Text(Saved.Bytes(document)).Should().Contain("<x:xmpmeta").And.Contain(">Bare<");
        document.Info.Title = "Second";
        switch (reason)
        {
            case "NoMetadata":
                document.Options.MetadataStrategy = PdfMetadataStrategy.NoMetadata;
                break;
            case "a lower version":
                document.Version = 17;
                break;
            default:
                AttachPacket(document, "OWN-PACKET");
                break;
        }

        var bytes = Saved.Bytes(document);

        Text(bytes).Should().NotContain("<x:xmpmeta").And.NotContain(">Bare<");
        Saved.Open(bytes).Info.Title.Should().Be("Second");
    }

    [Test]
    [Arguments(17, true)]
    [Arguments(20, false)]
    public void ACertificationThatLocksFieldsVerifies(int version, bool digestMethod)
    {
        var unsigned = SigningCertificates.Unsigned(document => document.Version = version);

        var signed = SigningCertificates.Sign(unsigned, new PdfSignatureOptions
        {
            Certification = PdfCertificationLevel.NoChangesAllowed,
            LockAction = PdfFieldLockAction.All
        });

        var references = Regex.Matches(Text(signed), "/DigestMethod");
        references.Count.Should().Be(digestMethod ? 2 : 0);
        PdfSignatureVerifier.Verify(signed).Single().IsValid.Should().BeTrue();
        var opened = Saved.Open(signed, PdfDocumentOpenMode.ReadOnly);
        PdfSignatures.InDocument(opened).Single().CertificationLevel
            .Should().Be((int)PdfCertificationLevel.NoChangesAllowed);
    }

    [Test]
    public void ARevisionOfACertifiedDocumentLeavesItsMetadataAlone()
    {
        var signed = SigningCertificates.Sign(Bare20(), new PdfSignatureOptions
        {
            Certification = PdfCertificationLevel.FormFillingAllowed
        });

        var updated = SigningCertificates.Sign(signed, new PdfSignatureOptions { FieldName = "Second" });

        Text(updated).Should().NotContain("/Metadata");
        PdfSignatureVerifier.Verify(updated).Should().HaveCount(2)
            .And.OnlyContain(verification => verification.IsIntact);
    }

    [Test, Rasterizing, GoldenImage]
    public void TheDocumentLooksAsItDoesAtPdf17()
    {
        var at17 = _rasterizations.FirstPageOf(Drawn(17), "At17");
        var at20 = _rasterizations.FirstPageOf(Drawn(20), "At20");

        _rasterizations.Compare(at17, at20, () =>
        {
            PageInk.Count(at17, c => c is { R: < 245 } or { G: < 245 } or { B: < 245 }).Should()
                .BeGreaterThan(5000, "two blank pages would agree");
            at17.Compare(at20, ErrorMetric.Absolute).Should().Be(0);
        });
    }

    private static PdfDocument Drawn(int version, bool versionFirst = false)
    {
        var document = new PdfDocument();
        document.Options.CompressContentStreams = false;
        if (versionFirst)
            document.Version = version;
        Draw(document);
        document.Version = version;
        return document;
    }

    private static void Draw(PdfDocument document)
    {
        var form = new XForm(document, new XSize(100, 50));
        using (var gfx = XGraphics.FromForm(form))
            gfx.DrawRectangle(XBrushes.Green, 0, 0, 100, 50);

        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            gfx.DrawString("Some text", new XFont("Arial", 24), XBrushes.Black, 40, 100);
            gfx.DrawImage(XImage.FromFile(PathHelper.GetInstance().GetAssetPath("lenna.png")), 40, 150, 200, 200);
            gfx.DrawImage(form, 40, 400, 100, 50);
        }
    }

    /// <summary>A 2.0 file with no packet, as another writer leaves one.</summary>
    private static byte[] Bare20()
    {
        var document = Drawn(20);
        document.Info.Title = "Bare";
        document.Options.MetadataStrategy = PdfMetadataStrategy.NoMetadata;
        return Saved.Bytes(document);
    }

    private static byte[] Pdf20WithItsOwn(string procedure, string packet)
    {
        var document = Drawn(20);
        document.Pages[0].Resources.Elements[ProcSet] = new PdfArray(document, new PdfName(procedure));
        AttachPacket(document, packet);
        return Saved.Bytes(document);
    }

    private static void AttachPacket(PdfDocument document, string packet)
    {
        var metadata = new PdfDictionary(document);
        metadata.Elements.SetName("/Type", "/Metadata");
        metadata.Elements.SetName("/Subtype", "/XML");
        metadata.CreateStream(Encoding.UTF8.GetBytes(packet));
        document.Internals.AddObject(metadata);
        document.Internals.Catalog.Elements["/Metadata"] = metadata.Reference;
    }

    private static XDocument Packet(PdfDocument document) =>
        XDocument.Parse(Encoding.UTF8.GetString(PacketBytes(document)));

    private static byte[] PacketBytes(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue;

    private static string Text(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
