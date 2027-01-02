using System;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using ImageMagick;
using ImageMagick.Formats;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Security;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

// This namespace has a PdfReader of its own, so the library's needs naming.
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.Security;

/// <summary>
///   A password set at <see cref="PdfDocumentSecurityLevel.EncryptedAes256"/>, or at PDF 2.0 with no
///   level named, is written at revision 6, prepared with SASLprep. Issue #742.
/// </summary>
/// <remarks>
///   What is written is checked by <see cref="Aes256Security"/> and <see cref="StandardSecurity"/>,
///   which share nothing with the library, and by Ghostscript. The reader alone would agree with a
///   writer that made the same mistake.
/// </remarks>
public class Aes256NewPasswordTests
{
    private const string User = "reader742";
    private const string Owner = "owner742";
    private const string Title = "Under AES-256";

    /// <summary>Everything permitted but printing and copying.</summary>
    private const int Restricted = -4 & ~0x14;

    [Test]
    [Arguments(PdfCrossReferenceFormat.Classic)]
    [Arguments(PdfCrossReferenceFormat.Stream)]
    public void ANewDocumentIsWrittenAtRevision6AndAsPdf20(PdfCrossReferenceFormat format)
    {
        var document = NewDocument();
        document.Options.CrossReferenceFormat = format;
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        document.SecuritySettings.UserPassword = User;
        document.SecuritySettings.OwnerPassword = Owner;
        document.SecuritySettings.PermitPrint = false;
        document.SecuritySettings.PermitExtractContent = false;

        var saved = Saved(document);

        document.Version.Should().Be(20);
        Text(saved).Should().StartWith("%PDF-2.0").And.NotContain(Title).And.NotContain("<?xpacket");
        ShouldBeAes256(saved, User, Owner, Restricted);
        var asUser = Open(saved, User);
        asUser.Version.Should().Be(20);
        asUser.Info.Title.Should().Be(Title);
        asUser.SecuritySettings.HasOwnerPermissions.Should().BeFalse();
        asUser.SecuritySettings.PermitPrint.Should().BeFalse();
        asUser.SecuritySettings.PermitAnnotations.Should().BeTrue();
        Open(saved, Owner).SecuritySettings.HasOwnerPermissions.Should().BeTrue();
        ShouldRefuse(saved, "not the password");
        ShouldRefuse(saved, "");
        if (format == PdfCrossReferenceFormat.Classic)
            new StandardSecurity(saved, User).DecryptInfoString("/Title").Should().Be(Title);
    }

    [Test, Rasterizing, GoldenImage]
    [Arguments(PdfCrossReferenceFormat.Classic)]
    [Arguments(PdfCrossReferenceFormat.Stream)]
    public void GhostscriptDrawsItAsItDrawsTheUnencryptedDocument(PdfCrossReferenceFormat format)
    {
        var plain = Saved(NewDocument());
        // A password SASLprep changes, so that Ghostscript, given the prepared form, says it was prepared.
        var document = NewDocument();
        document.Options.CrossReferenceFormat = format;
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        document.SecuritySettings.UserPassword = "I\u00ADX";
        document.SecuritySettings.OwnerPassword = Owner;
        var saved = Saved(document);

        using var expected = Rasterized(plain, null);
        PageInk.Count(expected, colour => colour.R > 200 && colour.G < 50).Should().Be(6000, "the red rectangle");
        foreach (var password in new[] { "IX", Owner })
        {
            using var drawn = Rasterized(saved, password);
            drawn.Compare(expected, ErrorMetric.Absolute).Should().Be(0, $"opened with '{password}'");
        }
        FullSaveOfAesDocumentTests.RedPixels(saved, "not the password").Should().Be(0, "Ghostscript refuses it");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void APasswordAtPdf20WithNoLevelNamedIsAes256(bool versionFirst)
    {
        var document = NewDocument();
        if (versionFirst)
            document.Version = 20;
        document.SecuritySettings.UserPassword = User;
        document.SecuritySettings.OwnerPassword = Owner;
        document.Version = 20;

        document.SecuritySettings.DocumentSecurityLevel.Should().Be(PdfDocumentSecurityLevel.EncryptedAes256);
        ShouldBeAes256(Saved(document), User, Owner);
    }

    [Test]
    [Arguments(14)]
    [Arguments(17)]
    public void BelowPdf20APasswordWithNoLevelNamedIsWrittenAsItWas(int version)
    {
        var document = NewDocument();
        document.Version = version;
        document.SecuritySettings.UserPassword = User;

        document.SecuritySettings.DocumentSecurityLevel.Should().Be(PdfDocumentSecurityLevel.Encrypted128Bit);
        var saved = Saved(document);

        document.Version.Should().Be(version);
        var entries = EncryptionEntries.Read(saved);
        (entries.Version, entries.Revision, entries.LengthInBits).Should().Be((2, 3, 128));
        entries.Dictionary.Should().NotContain("/CF");
    }

    [Test]
    [Arguments(PdfDocumentSecurityLevel.Encrypted40Bit, true)]
    [Arguments(PdfDocumentSecurityLevel.Encrypted40Bit, false)]
    [Arguments(PdfDocumentSecurityLevel.Encrypted128Bit, true)]
    [Arguments(PdfDocumentSecurityLevel.Encrypted128Bit, false)]
    public void ALevelThatMeansRc4IsRefusedAtPdf20(PdfDocumentSecurityLevel level, bool versionFirst)
    {
        var document = NewDocument();
        if (versionFirst)
            document.Version = 20;
        document.SecuritySettings.DocumentSecurityLevel = level;
        document.SecuritySettings.UserPassword = User;
        document.Version = 20;
        var output = new MemoryStream();

        var save = () => document.Save(output, false);

        save.Should().Throw<InvalidOperationException>().WithMessage($"*PdfDocumentSecurityLevel.{level}*PDF 2.0*");
        output.Length.Should().Be(0);
        document.CanSave().CanSave.Should().BeFalse();
        document.CanSave().Reason.Should().Contain(level.ToString()).And.Contain("2.0");

        document.Version = 17;
        EncryptionEntries.Read(Saved(document)).Version.Should().BeLessThan(4, "it means what it did below 2.0");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ALevelThatMeansRc4IsRefusedWhereTheSaveRaisesTheVersion(bool forATag)
    {
        var document = NewDocument();
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        document.SecuritySettings.UserPassword = User;
        var undo = NeedPdf20AtSave(document, forATag);
        var output = new MemoryStream();

        var save = () => document.Save(output, false);

        save.Should().Throw<InvalidOperationException>().WithMessage("*Encrypted128Bit*PDF 2.0*");
        output.Length.Should().Be(0);
        document.Version.Should().Be(17, "a refused save leaves the document as it was");

        undo();
        EncryptionEntries.Read(Saved(document)).Version.Should().Be(2, "nothing needs PDF 2.0 any more");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void PasswordsThatPrepareToOneAreRefusedWhereTheSaveRaisesTheVersion(bool forATag)
    {
        var document = NewDocument();
        document.SecuritySettings.UserPassword = "I\u00ADX";
        document.SecuritySettings.OwnerPassword = "\u2168";
        document.SecuritySettings.PermitPrint = false;
        NeedPdf20AtSave(document, forATag);

        var save = () => Saved(document);

        save.Should().Throw<PdfPinataException>().WithMessage("*owner password is the same as the user password*");
        document.Version.Should().Be(17);

        document.SecuritySettings.OwnerPassword = Owner;
        ShouldBeAes256(Saved(document), "IX", Owner, -4 & ~0x4);
    }

    /// <summary>Gives a document at PDF 1.7 something its save raises it to PDF 2.0 for.</summary>
    /// <returns>What takes it out again.</returns>
    private static Action NeedPdf20AtSave(PdfDocument document, bool forATag)
    {
        document.Version = 17;
        if (forATag)
        {
            _ = document.Structure.CreateElement(PdfTag.Title);
            return () => document.Structure.Root.RoleMap["Title"] = "/P";
        }

        document.Pages[0].OutputIntent = new PdfOutputIntent(document, PdfOutputIntents.SrgbProfile, "sRGB");
        document.Version = 17;
        return () => document.Pages[0].OutputIntent = null;
    }

    [Test]
    public void ALevelThatMeansRc4IsRefusedByCloseAsWell()
    {
        var output = new MemoryStream();
        var document = new PdfDocument(output) { Version = 20 };
        _ = document.AddPage();
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        document.SecuritySettings.UserPassword = User;

        var close = document.Close;

        close.Should().Throw<InvalidOperationException>().WithMessage("*Encrypted128Bit*PDF 2.0*");
    }

    [Test]
    [Arguments("I\u00ADX", "IX")]
    [Arguments("user", "user")]
    [Arguments("USER", "USER")]
    [Arguments("\u00AA", "a")]
    [Arguments("\u2168", "IX")]
    [Arguments("two\u00A0words", "two words")]
    [Arguments("caf\u0065\u0301", "caf\u00E9")]
    [Arguments("\uFF21\uFF22\uFF23", "ABC")]
    public void APasswordIsPreparedBeforeItIsWritten(string password, string prepared)
    {
        foreach (var asOwner in new[] { false, true })
        {
            var document = NewDocument();
            document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
            document.SecuritySettings.UserPassword = asOwner ? User : password;
            document.SecuritySettings.OwnerPassword = asOwner ? password : Owner;

            var saved = Saved(document);

            ShouldBeAes256(saved, asOwner ? User : prepared, asOwner ? prepared : Owner);
            foreach (var form in new[] { password, prepared })
                Open(saved, form).SecuritySettings.HasOwnerPermissions.Should().Be(asOwner);
        }
    }

    [Test]
    [Arguments("bell\u0007")]
    [Arguments("\u0627\u0031")]
    [Arguments("private\uE000use")]
    [Arguments("half\uD83Dpair")]
    [Arguments("newer than Unicode 3.2 \U0001F600")]
    [Arguments("\u00AD")] // nothing is left of it, and an empty password opens the file for anybody
    public void APasswordSaslPrepRefusesIsNotWritten(string password)
    {
        foreach (var asOwner in new[] { false, true })
        {
            var document = NewDocument();
            document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
            document.SecuritySettings.UserPassword = asOwner ? User : password;
            document.SecuritySettings.OwnerPassword = asOwner ? password : Owner;
            var output = new MemoryStream();

            var save = () => document.Save(output, false);

            var message = save.Should().Throw<PdfPinataException>().Which.Message;
            message.Should().Contain(asOwner ? "OwnerPassword" : "UserPassword").And.NotContain(password);
            document.CanSave().Reason.Should().Be(message);
            output.Length.Should().Be(0);
            document.Version.Should().Be(14, "nothing was written");
        }
    }

    [Test]
    public void APasswordSaslPrepRefusesIsNotWrittenByCloseEither()
    {
        var document = new PdfDocument(new MemoryStream());
        _ = document.AddPage();
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        document.SecuritySettings.UserPassword = "bell\u0007";

        var close = document.Close;

        close.Should().Throw<PdfPinataException>().WithMessage("*UserPassword*");
    }

    [Test]
    public void OnlyTheFirst127BytesOfAPasswordCount()
    {
        foreach (var password in new[] { new string('p', 200), new string('\u00E9', 100) })
        {
            var saved = Saved(Encrypted(password, Owner));

            ShouldBeAes256(saved, password, Owner);
            Open(saved, password).Info.Title.Should().Be(Title);
            ShouldRefuse(saved, password[..60]);
        }
        var ascii = Saved(Encrypted(new string('p', 200), Owner));
        Open(ascii, new string('p', 127)).Info.Title.Should().Be(Title);
        ShouldRefuse(ascii, new string('p', 126));
    }

    [Test]
    [Arguments(5, "I\u00ADX")]
    [Arguments(6, "I\u00ADX")]
    [Arguments(6, "bell\u0007")]
    [Arguments(6, "\U0001F600")]
    public void AFileWhoseWriterLeftSaslPrepOutStillOpens(int revision, string password)
    {
        foreach (var asOwner in new[] { false, true })
        {
            var file = ReadFixture(revision, password, asOwner, withoutSaslPrep: true).Build();

            Open(file, password).SecuritySettings.HasOwnerPermissions.Should().Be(asOwner);
            ShouldRefuse(file, "IX");
        }
    }

    [Test]
    [Arguments(5)]
    [Arguments(6)]
    public void AFileWhoseWriterPreparedThePasswordOpensWithEitherForm(int revision)
    {
        foreach (var asOwner in new[] { false, true })
        {
            var file = ReadFixture(revision, "I\u00ADX", asOwner, withoutSaslPrep: false).Build();

            foreach (var password in new[] { "I\u00ADX", "IX", "\u2168" })
                Open(file, password).SecuritySettings.HasOwnerPermissions.Should().Be(asOwner);
        }
    }

    [Test]
    [Arguments("I\u00ADX")]
    [Arguments("bell\u0007")]
    public void AnOwnerPasswordThatIsKeptStaysTheBytesItWas(string owner)
    {
        // It was written without SASLprep, so what its owner opens it with derives it without.
        var file = ReadFixture(6, owner, asOwner: true, withoutSaslPrep: true).Build();

        var saved = Resaved(file, owner, document => document.SecuritySettings.UserPassword = "new user");

        ShouldBeAes256(saved, "new user", owner);
        Open(saved, owner).SecuritySettings.HasOwnerPermissions.Should().BeTrue();
    }

    [Test]
    public void TwoPasswordsThatPrepareToOneAreTheSamePassword()
    {
        var document = Encrypted("I\u00ADX", "\u2168");
        document.CanSave().CanSave.Should().BeTrue("nothing is withheld");

        document.SecuritySettings.PermitPrint = false;

        document.CanSave().Reason.Should().Contain("owner password is the same as the user password");
    }

    [Test]
    public void AMissingOwnerPasswordIsOneNobodyKnows()
    {
        var document = Encrypted(User, null);

        var first = Saved(document);
        var second = Saved(document);

        foreach (var saved in new[] { first, second })
        {
            Open(saved, User).SecuritySettings.HasOwnerPermissions.Should().BeFalse();
            ShouldRefuse(saved, "");
        }
    }

    [Test]
    public void AnOwnerPasswordAloneLeavesTheDocumentOpenToEverybody()
    {
        ShouldBeAes256(Saved(Encrypted(null, Owner)), "", Owner);
    }

    [Test]
    [Arguments(User)]
    [Arguments(CryptFilterDocument.OwnerPassword)]
    public void ANewPasswordOnAnAes128DocumentIsAes256AtPdf20(string opened)
    {
        // Its streams that left themselves in plain are encrypted too, as with any change of cipher.
        var fixture = new CryptFilterDocument
        {
            Method = "/AESV2", UserPassword = User, EncryptMetadata = false,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /Identity >>"
        };
        PdfDocument document = null;

        var saved = Resaved(fixture.Build(), opened, d =>
        {
            document = d;
            d.Version = 20;
            d.SecuritySettings.UserPassword = "new user";
            d.SecuritySettings.OwnerPassword = Owner;
        });

        ShouldBeAes256(saved, "new user", Owner);
        Text(saved).Should().NotContain("<?xpacket").And.NotContain("/Crypt]");
        ShouldRead(saved, "new user", fixture);

        document.Version = 17;
        var again = Saved(document);
        ShouldBeAes256(again, "new user", Owner);
        ShouldRead(again, "new user", fixture);
    }

    [Test]
    public void AnAes128DocumentGivenOnlyAnOwnerPasswordAtPdf20NeedsItsUserPassword()
    {
        // /O gives the user password padded, which opens the file at revision 4 and is not the password.
        var file = new CryptFilterDocument { Method = "/AESV2", UserPassword = User }.Build();
        var document = Reader.Open(new MemoryStream(file), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Modify);
        document.Version = 20;
        document.SecuritySettings.OwnerPassword = Owner;

        document.CanSave().Reason.Should().Contain("UserPassword");

        var open = new CryptFilterDocument { Method = "/AESV2" }.Build();
        var saved = Resaved(open, CryptFilterDocument.OwnerPassword, d =>
        {
            d.Version = 20;
            d.SecuritySettings.OwnerPassword = Owner;
        });
        ShouldBeAes256(saved, "", Owner);
    }

    [Test]
    public void AnAes128DocumentGivenNoPasswordKeepsItsCipherAtPdf20()
    {
        var file = new CryptFilterDocument { Method = "/AESV2", UserPassword = User }.Build();

        var saved = Resaved(file, CryptFilterDocument.OwnerPassword, document => document.Version = 20);

        EncryptionEntries.Read(saved).Revision.Should().Be(4);
        Open(saved, User).PageCount.Should().Be(1);
    }

    [Test]
    public void NamingTheLevelOnARevision6DocumentKeepsItsPasswords()
    {
        var fixture = new CryptFilterDocument { Method = "/AESV3", UserPassword = User };

        var saved = Resaved(fixture.Build(), CryptFilterDocument.OwnerPassword,
            document => document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256);

        ShouldBeAes256(saved, User, CryptFilterDocument.OwnerPassword);
        ShouldRead(saved, User, fixture);
    }

    [Test]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 5)]
    public void NamingTheLevelOnAnOlderAesDocumentWritesRevision6(string method, int revision)
    {
        var fixture = new CryptFilterDocument { Method = method, Revision = revision, UserPassword = User };
        var document = Reader.Open(new MemoryStream(fixture.Build()), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Modify);
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;

        document.CanSave().Reason.Should().Contain("UserPassword", "nothing in the file gives the user password away");

        document.SecuritySettings.UserPassword = User;
        var saved = Saved(document);
        document.Version.Should().Be(20);
        ShouldBeAes256(saved, User, CryptFilterDocument.OwnerPassword);
        ShouldRead(saved, User, fixture);
    }

    [Test]
    [Arguments(3)]
    [Arguments(4)]
    public void AnRc4DocumentCanBeSavedAsAes256(int revision)
    {
        var fixture = new CryptFilterDocument { Revision = revision, UserPassword = User, EncryptMetadata = revision == 3 };

        var saved = Resaved(fixture.Build(), CryptFilterDocument.OwnerPassword, document =>
        {
            document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
            document.SecuritySettings.UserPassword = "new user";
        });

        ShouldBeAes256(saved, "new user", CryptFilterDocument.OwnerPassword);
        ShouldRead(saved, "new user", fixture);
        Text(saved).Should().NotContain("<?xpacket");
    }

    [Test]
    public void TheLevelCanBeChangedBetweenSaves()
    {
        var document = Encrypted(User, Owner);
        ShouldBeAes256(Saved(document), User, Owner);

        document.Version = 17;
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        var rc4 = Saved(document);
        EncryptionEntries.Read(rc4).Revision.Should().Be(3);
        EncryptionEntries.Read(rc4).Dictionary.Should().NotContain("/CF").And.NotContain("/UE");
        Open(rc4, User).Info.Title.Should().Be(Title);

        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        ShouldBeAes256(Saved(document), User, Owner);
    }

    [Test]
    public void APdfAClaimIsStillRefusedAndDoesNotRaiseTheVersion()
    {
        var document = Encrypted(User, Owner);
        document.Options.Conformance = PdfAConformance.PdfA2B;

        var save = () => Saved(document);

        save.Should().Throw<InvalidOperationException>().WithMessage("*may not be encrypted*");
        document.Version.Should().Be(14);
    }

    [Test]
    public void AnIncrementalSaveKeepsTheEncryptionAndTheVersionOfTheFile()
    {
        var file = new CryptFilterDocument { Method = "/AESV2", UserPassword = User }.Build();
        var document = Reader.Open(new MemoryStream(file), User, PdfDocumentOpenMode.Append);
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        document.Info.Author = "Somebody";
        var output = new MemoryStream();

        document.SaveIncremental(output);

        var saved = Open(output.ToArray(), User);
        saved.Info.Author.Should().Be("Somebody");
        saved.Version.Should().Be(16);
    }

    [Test]
    public void WritingWhereThereIsNoAesNamesTheEncryptionAndLeavesTheFileAlone()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "what was there");
            var document = Encrypted(User, Owner);

            using (AesRefusal.BeginAtTransform())
            {
                var save = () => document.Save(path);
                save.Should().Throw<NotSupportedException>().WithMessage("AES-256 encryption is not supported*written*");
            }

            File.ReadAllText(path).Should().Be("what was there");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static PdfDocument NewDocument()
    {
        var document = new PdfDocument();
        document.Info.Title = Title;
        var page = document.AddPage();
        page.Width = 200;
        page.Height = 200;
        using var gfx = XGraphics.FromPdfPage(page);
        gfx.DrawRectangle(XBrushes.Red, 20, 20, 100, 60);
        gfx.DrawString("Secret", new XFont("Arial", 20), XBrushes.Blue, new XPoint(20, 150));
        return document;
    }

    private static PdfDocument Encrypted(string user, string owner)
    {
        var document = NewDocument();
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
        if (user != null)
            document.SecuritySettings.UserPassword = user;
        if (owner != null)
            document.SecuritySettings.OwnerPassword = owner;
        return document;
    }

    /// <summary>A file with <paramref name="password"/> as one of its passwords, and an ordinary one as the other.</summary>
    private static CryptFilterDocument ReadFixture(int revision, string password, bool asOwner, bool withoutSaslPrep) => new()
    {
        Method = "/AESV3", Revision = revision, WithoutSaslPrep = withoutSaslPrep,
        UserPassword = asOwner ? User : password,
        OtherOwnerPassword = asOwner ? password : Owner
    };

    private static byte[] Resaved(byte[] file, string password, Action<PdfDocument> change)
    {
        // Append is the mode that opens with either password and can be saved.
        var document = Reader.Open(new MemoryStream(file), password, PdfDocumentOpenMode.Append);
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

    private static void ShouldRefuse(byte[] saved, string password)
    {
        var open = () => Open(saved, password);
        open.Should().Throw<PdfReaderException>().WithMessage("*password*");
    }

    private static void ShouldRead(byte[] saved, string password, CryptFilterDocument fixture)
    {
        var document = Open(saved, password);
        document.Info.Title.Should().Be(fixture.Title);
        document.Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue.Should().Equal(fixture.Content);
        document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue.Should().Equal(fixture.Metadata);
    }

    /// <summary>
    ///   Algorithms 8, 9 and 10 as <see cref="Aes256Security"/> has them, over the salts in the file,
    ///   for the two passwords exactly as they are given here.
    /// </summary>
    private static void ShouldBeAes256(byte[] saved, string user, string owner, int permissions = -4)
    {
        var entries = EncryptionEntries.Read(saved);
        (entries.Version, entries.Revision).Should().Be((5, 6));
        entries.Dictionary.Should().MatchRegex(@"/StdCF\s*<<[^>]*/CFM\s*/AESV3").And.MatchRegex(@"/StmF\s*/StdCF").And.MatchRegex(@"/StrF\s*/StdCF");
        entries.LengthInBits.Should().Be(256, "qpdf warns about a file without it");
        entries.Permissions.Should().Be(permissions);

        var (o, u) = (entries.Owner, entries.User);
        Aes256Security.Hash(user, u[32..40], []).Should().Equal(u[..32], "the user password");
        Aes256Security.Hash(owner, o[32..40], u).Should().Equal(o[..32], "the owner password");

        var fileKey = Aes256Security.UnwrapKey(Aes256Security.Hash(user, u[40..48], []), StandardSecurity.StringValue(entries.Dictionary, "/UE"));
        Aes256Security.UnwrapKey(Aes256Security.Hash(owner, o[40..48], u), StandardSecurity.StringValue(entries.Dictionary, "/OE"))
            .Should().Equal(fileKey);

        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = fileKey;
        var perms = aes.DecryptEcb(StandardSecurity.StringValue(entries.Dictionary, "/Perms"), System.Security.Cryptography.PaddingMode.None);
        perms[..12].Should().Equal([..BitConverter.GetBytes(permissions), 0xFF, 0xFF, 0xFF, 0xFF, .."Tadb"u8]);
    }

    private static MagickImage Rasterized(byte[] pdf, string password)
    {
        var defines = new PdfReadDefines { Password = password };
        return new MagickImage(pdf, new MagickReadSettings(defines) { Density = new Density(72), Format = MagickFormat.Pdf });
    }

    private static string Text(byte[] file) => Encoding.Latin1.GetString(file);
}
