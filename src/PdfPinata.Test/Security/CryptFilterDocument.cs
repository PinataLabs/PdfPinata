using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PdfPinata.Test.Security;

/// <summary>
///   A one-page document encrypted by the standard security handler at revision 4, or at revision 6
///   or 5 when <see cref="Method"/> is <c>/AESV3</c>, written byte by byte with the crypt filters a test
///   asks for — including <c>/Identity</c>, which no writer to
///   hand will produce on request. The keys come from <see cref="StandardSecurity"/> and
///   <see cref="Aes256Security"/>, the independent implementations, so nothing here shares the reader's assumptions.
/// </summary>
/// <remarks>
///   The user password is <see cref="UserPassword"/>, empty unless a test says otherwise, and the owner password <see cref="OwnerPassword"/>. Objects: 1 the
///   catalog, 2 the page tree, 3 the page, 4 the metadata stream, 5 the content stream, 6 the
///   information dictionary, 7 the encryption dictionary, and from 8 the
///   <see cref="ExtraObjects"/>.
/// </remarks>
internal sealed class CryptFilterDocument
{
    public const string OwnerPassword = "owner328";
    public const int MetadataObject = 4;

    /// <summary>
    ///   The crypt filter <c>/StdCF</c> is defined as: <c>/V2</c> (RC4) or <c>/AESV2</c> at <c>/V</c> 4 and
    ///   revision 4, or <c>/AESV3</c> (AES-256) at <c>/V</c> 5 and revision 6.
    /// </summary>
    public string Method { get; init; } = "/V2";

    /// <summary>
    ///   The revision RC4 (<c>/V2</c>) is written at: 4, through the crypt filter <c>/StdCF</c>, or 3, at
    ///   <c>/V</c> 2 with no crypt filters at all. Both derive the same keys.
    ///   <c>/AESV3</c> is written at revision 6 unless this is 5, Adobe's deprecated form of it.
    /// </summary>
    public int Revision { get; init; } = 4;

    public string UserPassword { get; init; } = "";

    /// <summary>The owner password in place of <see cref="OwnerPassword"/>, at <c>/AESV3</c>.</summary>
    public string OtherOwnerPassword { get; init; } = OwnerPassword;

    /// <summary>Whether <c>/AESV3</c> is written from the passwords as they stand, by a writer that leaves SASLprep out.</summary>
    public bool WithoutSaslPrep { get; init; }

    /// <summary>The <c>/P</c> entry, which permits everything by default.</summary>
    public int Permissions { get; init; } = -4;

    /// <summary>More crypt filters for <c>/CF</c>, or more entries beside it, such as <c>/EFF /StdCF</c>.</summary>
    public string HandlerEntries { get; init; } = "";

    /// <summary>Whether the trailer has an <c>/ID</c>. Without one the keys are derived from no bytes at all.</summary>
    public bool HasId { get; init; } = true;

    /// <summary>
    ///   Entries added to the page dictionary, object 3. The function given writes a hex string holding
    ///   the bytes it is handed, encrypted under the page's own object key, as every string the page
    ///   holds is, however deep in it.
    /// </summary>
    public Func<Func<byte[], string>, string> PageEntries { get; init; }

    /// <summary>The crypt filter streams are encrypted with: <c>/StdCF</c> or <c>/Identity</c>, or null to leave <c>/StmF</c> out, which means <c>/Identity</c>.</summary>
    public string StreamFilter { get; init; } = "/StdCF";

    /// <summary>The crypt filter strings are encrypted with: <c>/StdCF</c> or <c>/Identity</c>, or null to leave <c>/StrF</c> out, which means <c>/Identity</c>.</summary>
    public string StringFilter { get; init; } = "/StdCF";

    public bool EncryptMetadata { get; init; } = true;

    /// <summary>Whether the metadata stream is left in plain whatever <see cref="EncryptMetadata"/> says.</summary>
    public bool PlainMetadata { get; init; }

    /// <summary>
    ///   Whether the metadata stream is encrypted with <c>/StdCF</c> whatever <see cref="StreamFilter"/> says,
    ///   as a stream naming that crypt filter in a <c>/Filter /Crypt</c> of its own is.
    /// </summary>
    public bool MetadataUnderStdCF { get; init; }

    /// <summary>The extra entries of the metadata stream's dictionary, such as a <c>/Filter /Crypt</c>.</summary>
    public string MetadataEntries { get; init; } = "";

    /// <summary>
    ///   The extra entries of the content stream's dictionary. Where there are any, the stream is
    ///   encrypted with <c>/StdCF</c> whatever <see cref="StreamFilter"/> says, as one naming it is.
    /// </summary>
    public string ContentEntries { get; init; } = "";

    /// <summary>
    ///   Objects written after the encryption dictionary, numbered from 8, for the entries of
    ///   <see cref="MetadataEntries"/> and <see cref="ContentEntries"/> to refer to. Nothing in them is encrypted.
    /// </summary>
    public IReadOnlyList<string> ExtraObjects { get; init; } = [];

    public byte[] Metadata { get; init; } = Encoding.ASCII.GetBytes(
        "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>\n<?xpacket end=\"w\"?>");

    /// <summary>
    ///   The crypt filter the content stream names in a <c>/Filter /Crypt</c> of its own, <c>/StdCF</c> or
    ///   <c>/Identity</c>, or null for a stream that is under <see cref="StreamFilter"/>.
    /// </summary>
    public string ContentOwnFilter { get; init; }

    public byte[] Content { get; init; } = Encoding.ASCII.GetBytes("0 0 m 100 100 l S\n");

    public string Title { get; init; } = "Plain or not";

    /// <summary>The bytes of the title before encryption, in place of <see cref="Title"/>.</summary>
    public byte[] TitleBytes { get; init; }

    /// <summary>Whether the title is written as a literal string rather than as a hex string.</summary>
    public bool LiteralTitle { get; init; }

    /// <summary>The document identifier, which the file key of every revision but 6 is derived from.</summary>
    public byte[] Id { get; init; } = Enumerable.Range(0, 16).Select(i => (byte)(i * 17)).ToArray();

    /// <summary>The initialization vector every AES ciphertext opens with.</summary>
    public byte[] InitializationVector { get; init; } = Enumerable.Range(0, 16).Select(i => (byte)(0xA0 + i)).ToArray();

    /// <summary>At revision 6 the file key is chosen rather than derived, and stored under each password.</summary>
    public byte[] Aes256FileKey { get; init; } = Enumerable.Range(0, 32).Select(i => (byte)(0x40 + 3 * i)).ToArray();

    public byte[] FileKey => Aes256 ? Aes256FileKey
        : StandardSecurity.FileKey(StandardSecurity.Pad(UserPassword), Owner, Permissions, IdInKey, 4, 16, EncryptMetadata);

    private byte[] Owner => StandardSecurity.OwnerEntry(OwnerPassword, UserPassword, 4, 16);

    private byte[] IdInKey => HasId ? Id : [];

    private bool Aes => Method is "/AESV2" or "/AESV3";

    private bool Aes256 => Method == "/AESV3";

    private bool Revision3 => Revision == 3 && !Aes;

    /// <summary>
    ///   What the reader would answer for <paramref name="data"/> of object <paramref name="number"/>
    ///   if it decrypted bytes that were never encrypted, with AES-128 and the padding check off:
    ///   the last byte is the padding length a PKCS #7 check reads.
    /// </summary>
    public byte LastByteIfDecrypted(int number, byte[] data)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = StandardSecurity.ObjectKey(FileKey, number, 0, aes: true);
        var plain = aes.DecryptCbc(data.AsSpan(16), data.AsSpan(0, 16), PaddingMode.None);
        return plain[^1];
    }

    public byte[] Build()
    {
        var metadata = MetadataUnderStdCF ? Encrypt(MetadataObject, Metadata)
            : EncryptMetadata && !PlainMetadata ? EncryptStream(MetadataObject, Metadata) : Metadata;
        var content = ContentOwnFilter switch
        {
            null when ContentEntries == "" => EncryptStream(5, Content),
            "/Identity" => Content,
            _ => Encrypt(5, Content)
        };
        var plainTitle = TitleBytes ?? Encoding.ASCII.GetBytes(Title);
        var title = StringFilter is "/Identity" or null ? plainTitle : Encrypt(6, plainTitle);

        var encryptMetadata = EncryptMetadata ? "" : " /EncryptMetadata false";

        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R /Metadata 4 0 R >>"),
            Ascii("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R " +
                  $"{PageEntries?.Invoke(bytes => $"<{Hex(Encrypt(3, bytes))}>")} >>"),
            Stream($"/Type /Metadata /Subtype /XML{MetadataEntries}", metadata),
            Stream(ContentOwnFilter == null ? ContentEntries : $"/Filter /Crypt /DecodeParms << /Name {ContentOwnFilter} >>", content),
            Ascii($"<< /Title {(LiteralTitle ? Octal(title) : $"<{Hex(title)}>")} >>"),
            Ascii(Revision3
                ? $"<< /Filter /Standard {Handler()} /P {Permissions} >>"
                : $"<< /Filter /Standard {Handler()} /CF << /StdCF << /CFM {Method} /AuthEvent /DocOpen " +
                  $"/Length {FileKey.Length} >> >>{Entry("/StmF", StreamFilter)}{Entry("/StrF", StringFilter)} " +
                  $"/P {Permissions}{encryptMetadata} {HandlerEntries} >>")
        };
        objects.AddRange(ExtraObjects.Select(Ascii));

        var file = new List<byte>(Ascii(Aes256 ? "%PDF-2.0\n" : "%PDF-1.6\n"));
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Count);
            file.AddRange(Ascii($"{i + 1} 0 obj\n"));
            file.AddRange(objects[i]);
            file.AddRange(Ascii("\nendobj\n"));
        }

        var xref = file.Count;
        var table = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f\r\n");
        foreach (var offset in offsets)
            table.Append($"{offset:D10} 00000 n\r\n");
        table.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 6 0 R /Encrypt 7 0 R " +
                     $"{(HasId ? $"/ID [<{Hex(Id)}> <{Hex(Id)}>]" : "")} >>\nstartxref\n{xref}\n%%EOF\n");
        file.AddRange(Ascii(table.ToString()));
        return [..file];
    }

    /// <summary>The entries of the encryption dictionary that say which handler and hold its passwords.</summary>
    private string Handler()
    {
        if (!Aes256)
        {
            var user = StandardSecurity.UserEntry(FileKey, IdInKey, 4).Concat(new byte[16]).ToArray();
            return $"{(Revision3 ? "/V 2 /R 3" : "/V 4 /R 4")} /Length 128 /O <{Hex(Owner)}> /U <{Hex(user)}>";
        }

        var revision = Revision == 5 ? 5 : 6;
        var userPassword = WithoutSaslPrep ? UserPassword : Aes256Security.SaslPrep(UserPassword);
        var ownerPassword = WithoutSaslPrep ? OtherOwnerPassword : Aes256Security.SaslPrep(OtherOwnerPassword);
        var u = Aes256Security.UserEntry(userPassword, revision);
        return $"/V 5 /R {revision} /Length 256 /O <{Hex(Aes256Security.OwnerEntry(ownerPassword, u, revision))}> /U <{Hex(u)}> " +
               $"/OE <{Hex(Aes256Security.OwnerKeyEntry(ownerPassword, u, FileKey, revision))}> " +
               $"/UE <{Hex(Aes256Security.UserKeyEntry(userPassword, FileKey, revision))}> " +
               $"/Perms <{Hex(Aes256Security.PermsEntry(Permissions, EncryptMetadata, FileKey))}>";
    }

    private byte[] EncryptStream(int number, byte[] data) =>
        StreamFilter is "/Identity" or null ? data : Encrypt(number, data);

    private static string Entry(string key, string value) => value == null ? "" : $" {key} {value}";

    private byte[] Encrypt(int number, byte[] data)
    {
        if (!Aes)
            return StandardSecurity.Rc4(StandardSecurity.ObjectKey(FileKey, number, 0), data);
        if (Aes256)
            return Aes256Security.Encrypt(FileKey, InitializationVector, data);

        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = StandardSecurity.ObjectKey(FileKey, number, 0, aes: true);
        return [..InitializationVector, ..aes.EncryptCbc(data, InitializationVector, PaddingMode.PKCS7)];
    }

    private static byte[] Stream(string entries, byte[] data)
    {
        var bytes = new List<byte>(Ascii($"<< /Length {data.Length} {entries} >>\nstream\n"));
        bytes.AddRange(data);
        bytes.AddRange(Ascii("\nendstream"));
        return [..bytes];
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    private static string Octal(byte[] bytes) =>
        "(" + string.Concat(bytes.Select(b => "\\" + Convert.ToString(b, 8).PadLeft(3, '0'))) + ")";
}
