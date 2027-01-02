using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Security;
using TUnit.Core;

// This namespace has a PdfReader of its own, so the library's needs naming.
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.Security;

/// <summary>
///   An incremental update of an encrypted document is encrypted with the keys the document already
///   has (ISO 32000-1 7.5.6): the same encryption dictionary, the same first identifier, the same
///   file key, so that a reader holding the password reads the old revisions and the new one alike.
///   <see cref="PdfDocument.SaveIncremental"/> threw a <see cref="NullReferenceException"/> instead,
///   because the security handler had only ever been prepared for writing by a full save, which
///   makes new keys. Issue #412.
/// </summary>
/// <remarks>
///   The ciphertext is checked by the independent implementations in <see cref="StandardSecurity"/>
///   and <see cref="Aes256Security"/>, not only by reopening: the reader hands back as it stands any
///   AES string it cannot decrypt, so a revision written in plain would read back perfectly.
/// </remarks>
public class IncrementalSaveOfEncryptedDocumentTests
{
    private const string NewTitle = "A title appended to an encrypted document";

    private const int InfoObject = 6;

    [Test]
    [Arguments("/V2", 3, CryptFilterDocument.OwnerPassword)]
    [Arguments("/V2", 3, "")]
    [Arguments("/V2", 4, CryptFilterDocument.OwnerPassword)]
    [Arguments("/V2", 4, "")]
    [Arguments("/AESV2", 4, CryptFilterDocument.OwnerPassword)]
    [Arguments("/AESV2", 4, "")]
    [Arguments("/AESV3", 6, CryptFilterDocument.OwnerPassword)]
    [Arguments("/AESV3", 6, "")]
    public void TheAppendedRevisionReopensWithThePasswordAndShowsTheChange(string method, int revision, string password)
    {
        var fixture = new CryptFilterDocument { Method = method, Revision = revision };

        var updated = AppendChange(fixture.Build(), password, document => document.Info.Title = NewTitle);

        var reread = Reader.Open(new MemoryStream(updated), password, PdfDocumentOpenMode.Import);
        reread.Info.Title.Should().Be(NewTitle);
        reread.PageCount.Should().Be(1);
    }

    [Test]
    [Arguments("/V2", 3)]
    [Arguments("/V2", 4)]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void TheAppendedStringIsEncryptedWithTheDocumentsOwnKey(string method, int revision)
    {
        var fixture = new CryptFilterDocument { Method = method, Revision = revision };
        var original = fixture.Build();

        var updated = AppendChange(original, "", document => document.Info.Title = NewTitle);

        var raw = StandardSecurity.StringValue(AppendedObject(updated, original.Length, InfoObject), "/Title");
        Text(Decrypt(fixture, InfoObject, raw)).Should().Be(NewTitle);
    }

    [Test]
    [Arguments("/V2", 3)]
    [Arguments("/V2", 4)]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void AnAppendedStreamIsEncryptedWithTheDocumentsOwnKey(string method, int revision)
    {
        var fixture = new CryptFilterDocument { Method = method, Revision = revision };
        var original = fixture.Build();

        var updated = AppendChange(original, "", document =>
        {
            using var gfx = XGraphics.FromPdfPage(document.Pages[0], XGraphicsPdfPageOptions.Append);
            gfx.DrawRectangle(XBrushes.Black, 10, 10, 20, 20);
        });

        var contents = NewStreams(updated, original.Length)
            .Select(stream => Inflated(stream.Dictionary, Decrypt(fixture, stream.Number, stream.Data)))
            .Select(Encoding.ASCII.GetString)
            .ToList();
        contents.Should().Contain(content => content.Contains(" re"),
            "the rectangle is drawn in a content stream of the appended revision, decrypted with that object's key");
    }

    [Test]
    [Arguments("/V2", 4)]
    [Arguments("/AESV3", 6)]
    public void TheAppendedTrailerKeepsTheEncryptionDictionaryAndTheFirstIdentifier(string method, int revision)
    {
        var fixture = new CryptFilterDocument { Method = method, Revision = revision };
        var original = fixture.Build();
        var originalId = Regex.Match(Encoding.Latin1.GetString(original), @"/ID \[<([0-9A-F]+)>").Groups[1].Value;

        var updated = AppendChange(original, "", document => document.Info.Title = NewTitle);

        var appended = Encoding.Latin1.GetString(updated, original.Length, updated.Length - original.Length);
        appended.Should().MatchRegex(@"/Encrypt\s*7 0 R");
        appended.Should().NotContain("7 0 obj", "the encryption dictionary is the original's, and is not written again");
        Regex.Match(appended, @"/ID\s*\[\s*<([0-9A-Fa-f]+)>").Groups[1].Value
            .Should().BeEquivalentTo(originalId, "the file key is derived from the first identifier");
    }

    [Test]
    [Arguments("/V2", 4)]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void AChangedStreamThatEncryptsItselfIsNotAppendedInPlain(string method, int revision)
    {
        // The document leaves its streams in plain, and its metadata names the crypt filter that encrypts it.
        var fixture = new CryptFilterDocument
        {
            Method = method, Revision = revision, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };
        var changed = Encoding.ASCII.GetBytes("<?xpacket changed?>");

        var updated = AppendChange(fixture.Build(), "", document =>
            document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.Value = changed);

        Encoding.Latin1.GetString(updated).Should().NotContain("<?xpacket changed?>");
        Reader.Open(new MemoryStream(updated), "", PdfDocumentOpenMode.Import)
            .Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue.Should().Equal(changed);
    }

    [Test]
    [Arguments("/V2", 4)]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void ACopyOfAStreamThatEncryptsItselfIsNotAppendedInPlain(string method, int revision)
    {
        var fixture = new CryptFilterDocument
        {
            Method = method, Revision = revision, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };

        var updated = AppendChange(fixture.Build(), "", document =>
        {
            var metadata = document.Internals.Catalog.Elements.GetDictionary("/Metadata");
            metadata.Stream = metadata.Stream.Clone();
            metadata.Elements.SetString("/Changed", "yes");
        });

        Encoding.Latin1.GetString(updated).Should().NotContain("<?xpacket");
        Reader.Open(new MemoryStream(updated), "", PdfDocumentOpenMode.Import)
            .Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue.Should().Equal(fixture.Metadata);
    }

    /// <summary>What a caller can ask of the encryption, none of which an appended revision can give it.</summary>
    public enum SecurityChange
    {
        Nothing,
        Permission,
        UserPassword,
        OwnerPassword,
        Rc4,
        NoEncryption
    }

    [Test]
    [MatrixDataSource]
    public void ARevisionIsUnderTheKeysAndTheDictionaryOfTheFileWhateverWasSet(
        [Matrix("/V2 3", "/V2 4", "/AESV2 4", "/AESV3 5", "/AESV3 6")] string cipher,
        [Matrix] SecurityChange change,
        [Matrix(false, true)] bool savedInFullFirst)
    {
        var (method, revision) = (cipher.Split(' ')[0], int.Parse(cipher.Split(' ')[1]));
        var fixture = new CryptFilterDocument { Method = method, Revision = revision, UserPassword = "reader" };
        var original = fixture.Build();
        var document = Reader.Open(new MemoryStream(original), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Append);

        Apply(change, document.SecuritySettings);
        // Saving a document read as RC4 is refused until a password or a level is set.
        if (savedInFullFirst && document.CanSave().CanSave)
            document.Save(new MemoryStream(), false);
        document.Info.Title = NewTitle;
        using var output = new MemoryStream();
        document.SaveIncremental(output);
        var updated = output.ToArray();

        foreach (var password in new[] { "reader", CryptFilterDocument.OwnerPassword })
        {
            var reread = Reader.Open(new MemoryStream(updated), password, PdfDocumentOpenMode.Import);
            reread.Info.Title.Should().Be(NewTitle);
            reread.Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue.Should().Equal(fixture.Content);
            reread.SecuritySettings.PermitPrint.Should().BeTrue();
        }
        var raw = StandardSecurity.StringValue(AppendedObject(updated, original.Length, InfoObject), "/Title");
        Text(Decrypt(fixture, InfoObject, raw)).Should().Be(NewTitle);
        Encoding.Latin1.GetString(updated, original.Length, updated.Length - original.Length)
            .Should().Contain("/Encrypt 7 0 R").And.NotContain("7 0 obj");
    }

    [Test]
    [Arguments("/V2", 4)]
    [Arguments("/AESV2", 4)]
    [Arguments("/AESV3", 6)]
    public void ARevisionLeavesWhatWasSetToTheNextFullSave(string method, int revision)
    {
        var fixture = new CryptFilterDocument { Method = method, Revision = revision, UserPassword = "reader" };
        var document = Reader.Open(new MemoryStream(fixture.Build()), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Append);
        document.SecuritySettings.UserPassword = "new reader";
        document.SecuritySettings.PermitPrint = false;

        document.SaveIncremental(new MemoryStream());

        document.SecuritySettings.PermitPrint.Should().BeFalse();
        document.CanSave().CanSave.Should().BeTrue();
    }

    [Test]
    [Arguments("/AESV2")]
    [Arguments("/AESV3")]
    public void AStreamKeepsItsOwnCryptFilterInARevisionAfterASaveAsRc4(string method)
    {
        // Saving as RC4 takes the crypt filters out of the handler the document has.
        var fixture = new CryptFilterDocument
        {
            Method = method, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };
        var changed = Encoding.ASCII.GetBytes("<?xpacket changed?>");

        var updated = AppendChange(fixture.Build(), "", document =>
        {
            // PDF 2.0, which the AES-256 file is, allows no RC4.
            document.Version = 17;
            Apply(SecurityChange.Rc4, document.SecuritySettings);
            document.Save(new MemoryStream(), false);
            document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.Value = changed;
        });

        Encoding.Latin1.GetString(updated).Should().NotContain("<?xpacket changed?>");
        Reader.Open(new MemoryStream(updated), "", PdfDocumentOpenMode.Import)
            .Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue.Should().Equal(changed);
    }

    [Test]
    [Arguments("/V2")]
    [Arguments("/AESV2")]
    public void AStreamKeepsItsOwnCryptFilterInARevisionAfterASaveAsAes256(string method)
    {
        // Saving as AES-256 puts other crypt filters in the handler the document has.
        var fixture = new CryptFilterDocument
        {
            Method = method, StreamFilter = "/Identity", MetadataUnderStdCF = true,
            MetadataEntries = " /Filter /Crypt /DecodeParms << /Name /StdCF >>"
        };
        var changed = Encoding.ASCII.GetBytes("<?xpacket changed?>");

        var updated = AppendChange(fixture.Build(), "", document =>
        {
            document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
            document.SecuritySettings.UserPassword = "new reader";
            document.Save(new MemoryStream(), false);
            document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.Value = changed;
        });

        Encoding.Latin1.GetString(updated).Should().NotContain("<?xpacket changed?>");
        Reader.Open(new MemoryStream(updated), "", PdfDocumentOpenMode.Import)
            .Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.UnfilteredValue.Should().Equal(changed);
    }

    [Test]
    [Arguments("/AESV2", false)]
    [Arguments("/AESV2", true)]
    [Arguments("/AESV3", false)]
    [Arguments("/AESV3", true)]
    public void AFileIndexedByAStreamTakesARevisionAfterAFullSave(string method, bool permissionChanged)
    {
        var fixture = new CryptFilterDocument { Method = method, UserPassword = "reader" };
        var whole = Reader.Open(new MemoryStream(fixture.Build()), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Modify);
        whole.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        var original = new MemoryStream();
        whole.Save(original, false);

        var updated = AppendChange(original.ToArray(), CryptFilterDocument.OwnerPassword, document =>
        {
            if (permissionChanged)
                document.SecuritySettings.PermitPrint = false;
            document.Save(new MemoryStream(), false);
            document.Info.Title = NewTitle;
        });

        var reread = Reader.Open(new MemoryStream(updated), "reader", PdfDocumentOpenMode.Import);
        reread.Info.Title.Should().Be(NewTitle);
        reread.Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue.Should().Equal(fixture.Content);
    }

    private static void Apply(SecurityChange change, PdfSecuritySettings settings)
    {
        switch (change)
        {
            case SecurityChange.Permission:
                settings.PermitPrint = false;
                break;
            case SecurityChange.UserPassword:
                settings.UserPassword = "new reader";
                break;
            case SecurityChange.OwnerPassword:
                settings.OwnerPassword = "new owner";
                break;
            case SecurityChange.Rc4:
                settings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
                settings.UserPassword = "new reader";
                break;
            case SecurityChange.NoEncryption:
                settings.DocumentSecurityLevel = PdfDocumentSecurityLevel.None;
                break;
        }
    }

    private static byte[] AppendChange(byte[] original, string password, Action<PdfDocument> change)
    {
        var document = Reader.Open(new MemoryStream(original), password, PdfDocumentOpenMode.Append);
        change(document);
        using var output = new MemoryStream();
        document.SaveIncremental(output);
        return output.ToArray();
    }

    /// <summary>The body of object <paramref name="number"/> as the appended revision defines it.</summary>
    private static string AppendedObject(byte[] updated, int originalLength, int number)
    {
        var appended = Encoding.Latin1.GetString(updated, originalLength, updated.Length - originalLength);
        var match = Regex.Match(appended, @"(?<![0-9])" + number + @"\s+0\s+obj(.*?)endobj", RegexOptions.Singleline);
        match.Success.Should().BeTrue($"object {number} is in the appended revision");
        return match.Groups[1].Value;
    }

    /// <summary>Every stream the appended revision defines, its data as it stands in the file.</summary>
    private static IEnumerable<(int Number, string Dictionary, byte[] Data)> NewStreams(byte[] updated, int originalLength)
    {
        var appended = Encoding.Latin1.GetString(updated, originalLength, updated.Length - originalLength);
        foreach (Match obj in Regex.Matches(appended, @"(?<![0-9])(\d+)\s+0\s+obj((?:(?!endobj).)*?)stream\r?\n", RegexOptions.Singleline))
        {
            var dictionary = obj.Groups[2].Value;
            var length = int.Parse(Regex.Match(dictionary, @"/Length\s+(\d+)").Groups[1].Value);
            var start = originalLength + obj.Index + obj.Length;
            yield return (int.Parse(obj.Groups[1].Value), dictionary, updated[start..(start + length)]);
        }
    }

    /// <summary>
    ///   <paramref name="data"/> of object <paramref name="number"/> decrypted by Algorithm 1 for RC4 and
    ///   AES-128, and with the file key itself for AES-256. An AES padding that does not check out throws.
    /// </summary>
    private static byte[] Decrypt(CryptFilterDocument fixture, int number, byte[] data)
    {
        if (fixture.Method == "/V2")
            return StandardSecurity.Rc4(StandardSecurity.ObjectKey(fixture.FileKey, number, 0), data);

        using var aes = Aes.Create();
        aes.Key = fixture.Method == "/AESV3"
            ? fixture.FileKey
            : StandardSecurity.ObjectKey(fixture.FileKey, number, 0, aes: true);
        return aes.DecryptCbc(data.AsSpan(16), data.AsSpan(0, 16), PaddingMode.PKCS7);
    }

    /// <summary>A text string as a reader decodes it: UTF-16 behind its byte order mark, or else a byte to a character.</summary>
    private static string Text(byte[] plain) =>
        plain is [0xFE, 0xFF, ..]
            ? Encoding.BigEndianUnicode.GetString(plain, 2, plain.Length - 2)
            : Encoding.Latin1.GetString(plain);

    private static byte[] Inflated(string dictionary, byte[] data)
    {
        if (!dictionary.Contains("/FlateDecode"))
            return data;

        using var inflater = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        inflater.CopyTo(plain);
        return plain.ToArray();
    }
}
