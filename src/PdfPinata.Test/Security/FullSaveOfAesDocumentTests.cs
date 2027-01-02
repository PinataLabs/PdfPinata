using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using ImageMagick;
using ImageMagick.Formats;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Content;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Metadata;
using PdfPinata.Pdf.Security;
using PdfPinata.Test.Helpers;
using TUnit.Core;

// This namespace has a PdfReader of its own, so the library's needs naming.
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.Security;

/// <summary>
///   A document read as AES and saved with <see cref="PdfDocument.Save(Stream)"/> is written as AES, at
///   the strength it was read with. It was written as RC4. Issue #741.
/// </summary>
/// <remarks>
///   Reopening is not enough to show it: the reader hands back as it stands any AES string it cannot
///   decrypt, and a writer and a reader that make the same mistake agree. So the keys are checked by
///   <see cref="StandardSecurity"/> and <see cref="Aes256Security"/>, and the pages by Ghostscript.
/// </remarks>
public class FullSaveOfAesDocumentTests
{
    private const string Owner = CryptFilterDocument.OwnerPassword;
    private const string User = "reader741";
    private const string NewOwner = "new owner";
    private const string NewUser = "new user";

    /// <summary>Printing and copying withheld, everything else permitted.</summary>
    private const int Restricted = -4 & ~0x14;

    [Test]
    [Arguments("/AESV2", 4, false)]
    [Arguments("/AESV2", 4, true)]
    [Arguments("/AESV3", 5, false)]
    [Arguments("/AESV3", 5, true)]
    [Arguments("/AESV3", 6, false)]
    [Arguments("/AESV3", 6, true)]
    public void ASaveWithNothingChangedKeepsTheEncryption(string method, int revision, bool crossReferenceStream)
    {
        var fixture = Fixture(method, revision);
        var original = fixture.Build();

        var saved = Save(original, Owner, document =>
        {
            if (crossReferenceStream)
                document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        });

        foreach (var key in new[] { "/V", "/R", "/Length", "/P", "/StmF", "/StrF" })
            Entry(saved, User, key).Should().Be(Entry(original, User, key), key);
        foreach (var key in new[] { "/O", "/U", "/OE", "/UE", "/Perms" })
            Bytes(saved, key).Should().Equal(Bytes(original, key), key);
        foreach (var password in new[] { User, Owner })
            ShouldRead(saved, password, fixture);
        ShouldHideItsText(saved, fixture);
        if (!crossReferenceStream)
            new StandardSecurity(saved, User).DecryptInfoString("/Title").Should().Be(fixture.Title);
    }

    [Test]
    [Arguments("/AESV2", 4, "/AESV2", 4)]
    [Arguments("/AESV3", 5, "/AESV3", 6)]
    [Arguments("/AESV3", 6, "/AESV3", 6)]
    public void NewPasswordsReplaceTheOldOnesAtTheStrengthTheFileHad(string method, int revision, string savedMethod, int savedRevision)
    {
        var fixture = Fixture(method, revision);

        var saved = Save(fixture.Build(), Owner, document =>
        {
            document.SecuritySettings.UserPassword = NewUser;
            document.SecuritySettings.OwnerPassword = NewOwner;
        });

        MethodOf(saved, NewUser).Should().Be(savedMethod);
        Entry(saved, NewUser, "/R").Should().Be(savedRevision.ToString());
        ShouldRead(saved, NewUser, fixture);
        ShouldRead(saved, NewOwner, fixture);
        ShouldRefuse(saved, User);
        ShouldRefuse(saved, Owner);
        new StandardSecurity(saved, NewUser).DerivedKeyMatchesTheDocument.Should().BeTrue();
        if (savedRevision == 6)
            ShouldValidateIndependently(saved, NewUser, NewOwner);
    }

    [Test]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 5)]
    [Arguments("/AESV3", 6)]
    public void ANewUserPasswordAloneKeepsTheOwnerPassword(string method, int revision)
    {
        var fixture = Fixture(method, revision);

        var saved = Save(fixture.Build(), Owner, document => document.SecuritySettings.UserPassword = NewUser);

        ShouldRead(saved, NewUser, fixture);
        Open(saved, Owner).SecuritySettings.HasOwnerPermissions.Should().BeTrue();
        ShouldRefuse(saved, User);
    }

    [Test]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void ANewOwnerPasswordAloneKeepsTheUserPassword(string method, int revision)
    {
        // It is not known here: the document is opened with its owner password.
        var fixture = Fixture(method, revision);

        var saved = Save(fixture.Build(), Owner, document => document.SecuritySettings.OwnerPassword = NewOwner);

        ShouldRead(saved, User, fixture);
        ShouldRead(saved, NewOwner, fixture);
        ShouldRefuse(saved, Owner);
        ShouldRefuse(saved, "");
        if (revision == 6)
            ShouldValidateIndependently(saved, User, NewOwner);
    }

    [Test]
    public void ANewOwnerPasswordAloneIsRefusedAtRevision5WhereTheUserPasswordIsNotKnown()
    {
        // Revision 6 needs the user password, and writing an empty one would let anybody in.
        var document = Reader.Open(new MemoryStream(Fixture("/AESV3", 5).Build()), Owner, PdfDocumentOpenMode.Modify);
        document.SecuritySettings.OwnerPassword = NewOwner;

        document.CanSave().CanSave.Should().BeFalse();
        var save = () => document.Save(new MemoryStream(), false);
        save.Should().Throw<PdfPinataException>().WithMessage("*revision 5*UserPassword*");

        document.SecuritySettings.UserPassword = NewUser;
        document.CanSave().CanSave.Should().BeTrue();
    }

    [Test]
    public void ANewOwnerPasswordAloneIsEnoughAtRevision5WhereTheUserPasswordIsEmpty()
    {
        var fixture = new CryptFilterDocument { Method = "/AESV3", Revision = 5 };

        var saved = Save(fixture.Build(), Owner, document => document.SecuritySettings.OwnerPassword = NewOwner);

        Entry(saved, "", "/R").Should().Be("6");
        ShouldRead(saved, "", fixture);
        ShouldRead(saved, NewOwner, fixture);
    }

    [Test]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 5)]
    [Arguments("/AESV3", 6)]
    public void ADocumentOpenedWithItsUserPasswordKeepsItsOwnerPasswordAndItsPermissions(string method, int revision)
    {
        var fixture = Fixture(method, revision, Restricted);

        // Modify takes the owner password; Append is the mode that opens with either and can be saved.
        var saved = Save(fixture.Build(), User, _ => { }, PdfDocumentOpenMode.Append);

        Entry(saved, User, "/P").Should().Be(Restricted.ToString());
        var asUser = Open(saved, User);
        asUser.SecuritySettings.HasOwnerPermissions.Should().BeFalse();
        asUser.SecuritySettings.PermitPrint.Should().BeFalse();
        Open(saved, Owner).SecuritySettings.HasOwnerPermissions.Should().BeTrue();
    }

    [Test]
    [Arguments("/AESV2", 4, User)]
    [Arguments("/AESV2", 4, Owner)]
    [Arguments("/AESV3", 5, User)]
    [Arguments("/AESV3", 5, Owner)]
    [Arguments("/AESV3", 6, User)]
    [Arguments("/AESV3", 6, Owner)]
    public void AChangedPermissionKeepsBothPasswords(string method, int revision, string password)
    {
        // At revision 4 the file key depends on /P, so a new one is made; from revision 5 on /Perms is.
        var fixture = Fixture(method, revision);

        var saved = Save(fixture.Build(), password, document => document.SecuritySettings.PermitPrint = false,
            PdfDocumentOpenMode.Append);

        Entry(saved, User, "/R").Should().Be(revision.ToString());
        ShouldRead(saved, User, fixture);
        Open(saved, User).SecuritySettings.PermitPrint.Should().BeFalse();
        Open(saved, User).SecuritySettings.PermitExtractContent.Should().BeTrue();
        Open(saved, Owner).SecuritySettings.HasOwnerPermissions.Should().BeTrue();
        if (revision >= 5)
            PermsOf(saved, fixture.FileKey)[..4].Should().Equal(BitConverter.GetBytes(-4 & ~4));
    }

    [Test]
    public void AFileThatPermitsNothingIsNotGivenEveryPermission()
    {
        // /P 0 breaks the rule for the reserved bits, and means what it says. It used to be taken for a
        // document with no /P at all.
        var fixture = Fixture("/AESV3", 6, permissions: 0);

        var saved = Save(fixture.Build(), Owner, document => document.SecuritySettings.UserPassword = NewUser);

        Open(saved, NewUser).SecuritySettings.PermitPrint.Should().BeFalse();
    }

    [Test]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void TheOwnerPasswordCannotBeMadeTheSameAsTheUserPasswordTheFileKeeps(string method, int revision)
    {
        var document = Reader.Open(new MemoryStream(Fixture(method, revision, Restricted).Build()), Owner, PdfDocumentOpenMode.Modify);
        document.SecuritySettings.OwnerPassword = User;

        document.CanSave().CanSave.Should().BeFalse("every reader would then open the document as its owner");
    }

    [Test]
    [Arguments("/AESV2", 4, false)]
    [Arguments("/AESV2", 4, true)]
    [Arguments("/AESV3", 5, false)]
    [Arguments("/AESV3", 5, true)]
    [Arguments("/AESV3", 6, false)]
    [Arguments("/AESV3", 6, true)]
    public void MetadataLeftInPlainStaysInPlain(string method, int revision, bool newPassword)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, Revision = revision, UserPassword = User, EncryptMetadata = false
        };

        var saved = Save(fixture.Build(), Owner, document =>
        {
            if (newPassword)
                document.SecuritySettings.UserPassword = NewUser;
        });

        var user = newPassword ? NewUser : User;
        Entry(saved, user, "/EncryptMetadata").Should().Be("False");
        Text(saved).Should().Contain("<?xpacket begin", "the metadata is in the file as it stands");
        Regex.IsMatch(Text(saved), @"/Filter\[/Crypt\]\s*/DecodeParms\[<<\s*/Type/CryptFilterDecodeParms/Name\s*/Identity")
            .Should().BeTrue("a reader that does not look at /EncryptMetadata is told so by the stream");
        ShouldRead(saved, user, fixture);
        if (revision >= 5)
            PermsOf(saved, FileKeyOf(saved, user))[8].Should().Be((byte)'F');
    }

    [Test]
    [Arguments("/Filter 8 0 R /DecodeParms 9 0 R", "/FlateDecode", "<< /Predictor 1 >>")]
    [Arguments("/Filter 8 0 R /DecodeParms 9 0 R", "[/FlateDecode]", "[<< /Predictor 1 >>]")]
    [Arguments("/Filter [8 0 R] /DecodeParms [9 0 R]", "/FlateDecode", "<< /Predictor 1 >>")]
    public void FiltersHeldInObjectsOfTheirOwnGoBehindTheCryptFilter(string entries, string filter, string parms)
    {
        var plain = new CryptFilterDocument().Metadata;
        var deflated = new MemoryStream();
        using (var zlib = new ZLibStream(deflated, CompressionMode.Compress, leaveOpen: true))
            zlib.Write(plain);
        var fixture = new CryptFilterDocument
        {
            Method = "/AESV2", UserPassword = User, EncryptMetadata = false, Metadata = deflated.ToArray(),
            MetadataEntries = " " + entries, ExtraObjects = [filter, parms]
        };

        var saved = Save(fixture.Build(), Owner, _ => { });

        var header = Regex.Match(Text(saved), @"/Type\s*/Metadata.*?stream\r?\n", RegexOptions.Singleline).Value;
        header.Should().Contain("/Crypt").And.NotContain("endobj", "a stream's dictionary holds no object of its own");
        var metadata = (PdfDictionary)((PdfReference)Open(saved, User).Internals.Catalog.Elements["/Metadata"]).Value;
        metadata.Stream.UnfilteredValue.Should().Equal(plain);
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AStreamThatLeftItselfInPlainStaysInPlain(string method)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, PlainMetadata = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /Identity >>"
        };

        var saved = Save(fixture.Build(), Owner, _ => { });

        Text(saved).Should().Contain("<?xpacket begin");
        ShouldRead(saved, User, fixture);
    }

    [Test]
    [Arguments("/AESV2", "/Identity")]
    [Arguments("/AESV3", "/Identity")]
    [Arguments("/AESV2", null)]
    [Arguments("/AESV3", null)]
    public void AStreamThatEncryptedItselfIsNotWrittenInPlain(string method, string streamFilter)
    {
        // The document leaves its streams in plain, and one names the crypt filter that encrypts it.
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, StreamFilter = streamFilter, MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };

        var saved = Save(fixture.Build(), Owner, _ => { });

        Text(saved).Should().NotContain("<?xpacket");
        ShouldRead(saved, User, fixture);
    }

    [Test]
    [Arguments("/AESV2", false)]
    [Arguments("/AESV2", true)]
    [Arguments("/AESV3", false)]
    [Arguments("/AESV3", true)]
    public void ACopyOfAStreamThatEncryptedItselfIsNotWrittenInPlain(string method, bool wholeObject)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };

        var saved = Save(fixture.Build(), Owner, document =>
        {
            var catalog = document.Internals.Catalog;
            var metadata = catalog.Elements.GetDictionary("/Metadata");
            if (wholeObject)
            {
                var copy = metadata.Clone();
                document.Internals.AddObject(copy);
                catalog.Elements["/Metadata"] = copy.Reference;
            }
            else
                metadata.Stream = metadata.Stream.Clone();
        });

        Text(saved).Should().NotContain("<?xpacket");
        ShouldRead(saved, User, fixture);
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void ContentThatEncryptedItselfIsNotWrittenInPlainWhenItIsReplaced(string method)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, StreamFilter = "/Identity", ContentOwnFilter = "/StdCF"
        };

        var saved = Save(fixture.Build(), Owner, document =>
        {
            document.Options.NoCompression = true;
            document.Options.CompressContentStreams = false;
            var page = document.Pages[0];
            page.Contents.ReplaceContent(ContentReader.ReadContent(page));
        });

        Text(saved).Should().NotContain("100 100 l");
        var content = Open(saved, User).Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue;
        Encoding.ASCII.GetString(content).Should().Contain("100 100 l");
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void MetadataThatEncryptedItselfIsNotWrittenInPlainWhenItIsGeneratedAgain(string method)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };

        var saved = Save(fixture.Build(), Owner, document =>
            document.Options.MetadataStrategy = PdfMetadataStrategy.AutoGenerate);

        Text(saved).Should().NotContain("<?xpacket").And.NotContain(fixture.Title);
        var metadata = Open(saved, User).Internals.Catalog.Elements.GetDictionary("/Metadata");
        Encoding.UTF8.GetString(metadata.Stream.UnfilteredValue).Should().Contain(fixture.Title);
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AStreamImportedFromAnotherDocumentLeavesItsCryptFilterBehind(string method)
    {
        // Both documents call their crypt filter /StdCF, and a stream the source leaves in plain is
        // encrypted like any other in a document that encrypts its streams.
        var plain = new CryptFilterDocument { Method = method, ContentOwnFilter = "/Identity", Content = "7 7 m 70 70 l S"u8.ToArray() };
        var encrypted = new CryptFilterDocument { Method = method, StreamFilter = "/Identity", ContentOwnFilter = "/StdCF" };

        var saved = Save(Fixture(method, 4).Build(), Owner, document => document.AddPage(Import(plain)));
        Text(saved).Should().NotContain("70 70 l").And.NotContain("/Crypt/").And.NotContain("[/Crypt");
        Open(saved, User).Pages[1].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue.Should().Equal(plain.Content);

        var unprotected = new PdfDocument();
        unprotected.AddPage(Import(encrypted));
        Text(Saved(unprotected)).Should().Contain("100 100 l").And.NotContain("/Crypt");

        static PdfPage Import(CryptFilterDocument source) =>
            Reader.Open(new MemoryStream(source.Build()), "", PdfDocumentOpenMode.Import).Pages[0];
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AFileAttachedToADocumentThatEncryptsOnlyItsAttachmentsIsEncrypted(string method)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, StreamFilter = "/Identity", StringFilter = "/Identity",
            HandlerEntries = "/EFF /StdCF"
        };
        var secret = "attached and secret"u8.ToArray();

        var saved = Save(fixture.Build(), Owner, document =>
        {
            document.Options.NoCompression = true;
            document.Attachments.Add("secret.txt", secret);
        });

        Text(saved).Should().NotContain("attached and secret");
        Open(saved, User).Attachments.Single().EmbeddedFile.Stream.UnfilteredValue.Should().Equal(secret);
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void StringsAreNotMovedIntoAnObjectStreamThatIsInPlain(string method)
    {
        // The strings of an object stream are not encrypted on their own, and this document leaves its
        // streams in plain.
        var fixture = new CryptFilterDocument { Method = method, UserPassword = User, StreamFilter = "/Identity" };

        var saved = Save(fixture.Build(), Owner, document =>
        {
            document.Options.NoCompression = true;
            document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        });

        Text(saved).Should().Contain("/XRef").And.NotContain(fixture.Title).And.NotContain("/ObjStm");
        ShouldRead(saved, User, fixture);
    }

    [Test]
    public void ADocumentWithNoIdentifierIsReadWithTheOneItIsGiven()
    {
        // The AES-128 key depends on the first identifier, and opening gives a file without one a new one.
        var fixture = new CryptFilterDocument { Method = "/AESV2", UserPassword = User, HasId = false };

        var saved = Save(fixture.Build(), Owner, _ => { });

        ShouldRead(saved, User, fixture);
        ShouldRead(saved, Owner, fixture);
        new StandardSecurity(saved, User).DerivedKeyMatchesTheDocument.Should().BeTrue();
    }

    [Test]
    public void AnIdentifierThatOpensLikeTextIsWrittenAsItWasRead()
    {
        byte[] id = [0xFE, 0xFF, ..Enumerable.Range(0, 13).Select(i => (byte)(i * 17))];
        var fixture = new CryptFilterDocument { Method = "/AESV2", UserPassword = User, Id = id };

        var saved = Save(fixture.Build(), Owner, _ => { });

        ShouldRead(saved, User, fixture);
        new StandardSecurity(saved, User).DerivedKeyMatchesTheDocument.Should().BeTrue();
    }

    [Test]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 5)]
    [Arguments("/AESV3", 6)]
    public void EachSaveStandsOnItsOwn(string method, int revision)
    {
        var fixture = Fixture(method, revision);
        var document = Reader.Open(new MemoryStream(fixture.Build()), Owner, PdfDocumentOpenMode.Modify);

        var first = Saved(document);
        document.SecuritySettings.UserPassword = NewUser;
        var second = Saved(document);
        var third = Saved(document);

        ShouldRead(first, User, fixture);
        ShouldRead(second, NewUser, fixture);
        ShouldRead(third, NewUser, fixture);
        ShouldRead(third, Owner, fixture);
        if (revision >= 5)
            FileKeyOf(second, NewUser).Should().NotEqual(FileKeyOf(third, NewUser), "a new key is random each time");
    }

    [Test]
    public void APasswordLongerThanTheAlgorithmReadsOpensTheFileItWasSetOn()
    {
        var password = new string('p', 200);

        var saved = Save(Fixture("/AESV3", 6).Build(), Owner, document => document.SecuritySettings.UserPassword = password);

        ShouldRead(saved, password, Fixture("/AESV3", 6));
        ShouldRead(saved, password[..127], Fixture("/AESV3", 6));
    }

    [Test]
    public void AnEncryptedDocumentIsNotSavedAsPdfA()
    {
        var document = Reader.Open(new MemoryStream(Fixture("/AESV2", 4).Build()), Owner, PdfDocumentOpenMode.Modify);
        document.Options.Conformance = PdfAConformance.PdfA2B;

        var save = () => document.Save(new MemoryStream(), false);

        save.Should().Throw<InvalidOperationException>().WithMessage("*may not be encrypted*");
    }

    [Test, Rasterizing, GoldenImage]
    [Arguments("/AESV2", 4, false, true)]
    [Arguments("/AESV2", 4, true, true)]
    [Arguments("/AESV2", 4, true, false)]
    [Arguments("/AESV3", 5, false, true)]
    [Arguments("/AESV3", 5, true, true)]
    [Arguments("/AESV3", 6, false, true)]
    [Arguments("/AESV3", 6, true, true)]
    [Arguments("/AESV3", 6, true, false)]
    public void GhostscriptDrawsTheSavedDocumentWithItsPassword(string method, int revision, bool newPasswords, bool encryptMetadata)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, Revision = revision, UserPassword = User, EncryptMetadata = encryptMetadata,
            Content = "1 0 0 rg 20 20 100 60 re f 0 0 1 rg 80 100 90 70 re f"u8.ToArray()
        };
        var plain = Save(fixture.Build(), Owner,
            document => document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.None);

        foreach (var format in new[] { PdfCrossReferenceFormat.Classic, PdfCrossReferenceFormat.Stream })
        {
            var saved = Save(fixture.Build(), Owner, document =>
            {
                document.Options.CrossReferenceFormat = format;
                if (!newPasswords)
                    return;
                document.SecuritySettings.UserPassword = NewUser;
                document.SecuritySettings.OwnerPassword = NewOwner;
            });

            using var expected = Rasterized(plain, null);
            foreach (var password in newPasswords ? new[] { NewUser, NewOwner } : [User, Owner])
            {
                using var drawn = Rasterized(saved, password);
                drawn.Compare(expected, ErrorMetric.Absolute).Should().Be(0, $"{format}, opened with '{password}'");
            }
            RedPixels(saved, "not the password").Should().Be(0, "Ghostscript refuses it");
        }
    }

    [Test, Rasterizing, GoldenImage]
    [Arguments("/AESV2", "/Identity", "/StdCF")]
    [Arguments("/AESV3", "/Identity", "/StdCF")]
    [Arguments("/AESV2", "/StdCF", "/Identity")]
    [Arguments("/AESV3", "/StdCF", "/Identity")]
    public void GhostscriptDrawsADocumentThatLeavesItsStreamsOrItsStringsInPlain(string method, string streams, string strings)
    {
        var ownFilter = streams == "/Identity";
        var fixture = new CryptFilterDocument
        {
            Method = method, UserPassword = User, StreamFilter = streams, StringFilter = strings,
            MetadataUnderStdCF = ownFilter,
            MetadataEntries = ownFilter ? " /Filter /Crypt /DecodeParms << /Name /StdCF >>" : "",
            Content = "1 0 0 rg 20 20 100 60 re f"u8.ToArray()
        };

        foreach (var format in new[] { PdfCrossReferenceFormat.Classic, PdfCrossReferenceFormat.Stream })
        {
            var saved = Save(fixture.Build(), Owner, document => document.Options.CrossReferenceFormat = format);
            foreach (var password in new[] { User, Owner })
                Rasterized(saved, password).Dispose();
        }
    }

    private static MagickImage Rasterized(byte[] pdf, string password)
    {
        var image = Drawn(pdf, password);
        RedPixels(image).Should().Be(6000, "the red rectangle");
        return image;
    }

    /// <summary>
    ///   How much red Ghostscript draws with a password. None, when it refuses the password: its
    ///   library makes that an exception on Windows, and the <c>gs</c> of other systems a blank page.
    /// </summary>
    internal static int RedPixels(byte[] pdf, string password)
    {
        try
        {
            using var image = Drawn(pdf, password);
            return RedPixels(image);
        }
        catch (MagickException)
        {
            return 0;
        }
    }

    private static int RedPixels(MagickImage image) => PageInk.Count(image, colour => colour.R > 200 && colour.G < 50);

    private static MagickImage Drawn(byte[] pdf, string password) =>
        new(pdf, new MagickReadSettings(new PdfReadDefines { Password = password })
        {
            Density = new Density(72), Format = MagickFormat.Pdf
        });

    private static CryptFilterDocument Fixture(string method, int revision, int permissions = -4) =>
        new() { Method = method, Revision = revision, UserPassword = User, Permissions = permissions };

    private static byte[] Save(byte[] original, string password, Action<PdfDocument> change,
        PdfDocumentOpenMode mode = PdfDocumentOpenMode.Modify)
    {
        var document = Reader.Open(new MemoryStream(original), password, mode);
        change(document);
        return Saved(document);
    }

    private static byte[] Saved(PdfDocument document)
    {
        var saved = new MemoryStream();
        document.Save(saved, false);
        return saved.ToArray();
    }

    private static PdfDocument Open(byte[] saved, string password) =>
        Reader.Open(new MemoryStream(saved), password, PdfDocumentOpenMode.Import);

    private static void ShouldRead(byte[] saved, string password, CryptFilterDocument fixture)
    {
        var document = Open(saved, password);
        document.Info.Title.Should().Be(fixture.Title);
        document.Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue.Should().Equal(fixture.Content);
        document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue.Should().Equal(fixture.Metadata);
    }

    private static void ShouldRefuse(byte[] saved, string password)
    {
        var open = () => Open(saved, password);
        open.Should().Throw<PdfReaderException>().WithMessage("*password*");
    }

    /// <summary>The reader returns an AES string or stream it cannot decrypt as it stands, so plain text would read back.</summary>
    private static void ShouldHideItsText(byte[] saved, CryptFilterDocument fixture) =>
        Text(saved).Should().NotContain(fixture.Title).And.NotContain("<?xpacket");

    private static string Entry(byte[] file, string password, string key) =>
        Open(file, password).SecurityHandler.Elements[key]?.ToString();

    private static string MethodOf(byte[] file, string password) =>
        Open(file, password).SecurityHandler.Elements.GetDictionary("/CF").Elements.GetDictionary("/StdCF").Elements.GetName("/CFM");

    /// <summary>Algorithms 8, 9 and 10 as <see cref="Aes256Security"/> has them, over the salts in the file.</summary>
    private static void ShouldValidateIndependently(byte[] saved, string user, string owner)
    {
        var u = Bytes(saved, "/U");
        var o = Bytes(saved, "/O");
        Aes256Security.Hash(user, u[32..40], []).Should().Equal(u[..32]);
        Aes256Security.Hash(owner, o[32..40], u).Should().Equal(o[..32]);

        var fileKey = FileKeyOf(saved, user);
        Aes256Security.UnwrapKey(Aes256Security.Hash(owner, o[40..48], u), Bytes(saved, "/OE")).Should().Equal(fileKey);
        var perms = PermsOf(saved, fileKey);
        perms[..4].Should().Equal(BitConverter.GetBytes(int.Parse(Entry(saved, user, "/P"))));
        perms[4..12].Should().Equal([0xFF, 0xFF, 0xFF, 0xFF, .."Tadb"u8]);
    }

    private static byte[] FileKeyOf(byte[] saved, string user) => new StandardSecurity(saved, user).FileKeyInUse;

    private static byte[] PermsOf(byte[] saved, byte[] fileKey)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = fileKey;
        return aes.DecryptEcb(Bytes(saved, "/Perms"), System.Security.Cryptography.PaddingMode.None);
    }

    /// <summary>A string of the encryption dictionary as it stands in the file, or null where there is none.</summary>
    private static byte[] Bytes(byte[] file, string key) =>
        StandardSecurity.StringValue(EncryptionEntries.Read(file).Dictionary, key);

    private static string Text(byte[] file) => Encoding.Latin1.GetString(file);
}
