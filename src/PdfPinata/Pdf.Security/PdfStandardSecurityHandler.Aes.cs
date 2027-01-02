using System;
using System.Diagnostics;
using System.Linq;
using PdfPinata.Pdf.Internal;
using PdfPinata.Pdf.IO;

namespace PdfPinata.Pdf.Security;

// A full save with AES: of a document that was read as AES, which keeps its strength, and of one that is
// given AES-256.
public sealed partial class PdfStandardSecurityHandler
{
    /// <summary>
    /// What a document encrypted with AES was read with. Nothing a save does changes it, so that each
    /// save starts from the file as it was read and from what the caller has set since.
    /// </summary>
    /// <param name="Entries">The entries of the encryption dictionary, and the file key.</param>
    /// <param name="DocumentId">The first document identifier, which the file key depends on up to revision 4.</param>
    /// <param name="OwnerPassword">The owner password, or null if the document was opened with the user password.</param>
    /// <param name="UserPassword">
    /// The user password, or null if it is not known. Up to revision 4 it is <see cref="UserPasswordBehind"/>,
    /// padded, where the document was opened with its owner password.
    /// </param>
    /// <param name="PasswordBytes">The bytes of the password that opened the document, from revision 5 on.</param>
    private sealed record AesDocument(StandardSecurityEntries Entries, byte[] DocumentId, string OwnerPassword,
        string UserPassword, byte[] PasswordBytes);

    private AesDocument _readAsAes;

    /// <summary>
    /// Whether a full save starts from the AES the document was read with. It does unless the caller named
    /// a security level that means RC4, or none.
    /// </summary>
    internal bool KeepsAes => _readAsAes != null
        && (!_document.SecuritySettings.LevelSetByName || AsksForAes256);

    /// <summary>
    /// Whether the document is to be AES-256 whatever it was read as, because the caller said so or
    /// because it was given a password at PDF 2.0.
    /// </summary>
    private bool AsksForAes256 =>
        _document.SecuritySettings.DocumentSecurityLevel == PdfDocumentSecurityLevel.EncryptedAes256;

    /// <summary>Whether a full save writes the document with AES-256, at revision 6 or as it was read.</summary>
    private bool WritesAes256 => AsksForAes256 || KeepsAes && _readAsAes.Entries.Revision >= 5;

    /// <summary>
    /// Whether the caller set an owner password other than the one the document was read with.
    /// </summary>
    private bool OwnerPasswordReplaced =>
        !string.IsNullOrEmpty(_ownerPassword) && _ownerPassword != _readAsAes.OwnerPassword;

    /// <summary>
    /// Whether a save with AES-256 makes a new file key and new entries for both passwords. A document at
    /// revision 6 needs them for a new user password alone. Nothing is written anew at revision 5,
    /// which is deprecated, so there and below they are needed for any new password.
    /// </summary>
    private bool NeedsNewEntries => _userPassword != null || !KeepsAes
        || _readAsAes.Entries.Revision < Aes256Algorithms.Revision && (AsksForAes256 || OwnerPasswordReplaced);

    /// <summary>
    /// The user password new entries are made for, or null where the document has one that is not known.
    /// </summary>
    private string UserPasswordToWrite
    {
        get
        {
            if (_userPassword != null || !KeepsAes)
                return _userPassword ?? "";
            if (_readAsAes.Entries.Revision >= 5 || _readAsAes.OwnerPassword == null)
                return _readAsAes.UserPassword;
            // Padded, which is the password at revision 4 and not at revision 6. Only an empty one is
            // sure to be told from it.
            return StandardSecurityAlgorithms.PadPassword(_readAsAes.UserPassword)
                .SequenceEqual(StandardSecurityAlgorithms.PasswordPadding) ? "" : null;
        }
    }

    /// <summary>
    /// The bytes of a password at revision 6. The one that opened the document keeps the bytes that did,
    /// so that it still opens it for whoever wrote it without SASLprep; any other is prepared.
    /// </summary>
    private bool TryPasswordBytes(string password, bool openedTheDocument, out byte[] bytes)
    {
        bytes = openedTheDocument ? _readAsAes?.PasswordBytes : null;
        return bytes != null || Aes256Algorithms.TryPrepare(password, out bytes);
    }

    private bool TryUserPasswordBytes(out byte[] bytes) =>
        TryPasswordBytes(UserPasswordToWrite, _userPassword == null && _readAsAes is { OwnerPassword: null }, out bytes);

    private bool TryOwnerPasswordBytes(out byte[] bytes) =>
        TryPasswordBytes(_ownerPassword, _readAsAes is { OwnerPassword: { } known } && known == _ownerPassword, out bytes);

    /// <summary>
    /// Why a save with AES-256 cannot write the passwords of the document, or null when it can.
    /// </summary>
    internal string WhyPasswordsCannotBeWritten()
    {
        if (!WritesAes256)
            return null;

        if (NeedsNewEntries)
        {
            if (UserPasswordToWrite == null)
                return PSSR.UserPasswordNotKnown(_readAsAes.Entries.Revision);
            if (!TryUserPasswordBytes(out _))
                return PSSR.PasswordNotAllowed(nameof(UserPassword));
        }

        // Left unset, it is a random one.
        var ownerPasswordIsWritten = !string.IsNullOrEmpty(_ownerPassword) && (NeedsNewEntries || OwnerPasswordReplaced);
        return ownerPasswordIsWritten && !TryOwnerPasswordBytes(out _) ? PSSR.PasswordNotAllowed(nameof(OwnerPassword)) : null;
    }

    /// <summary>Whether a save with AES-256 makes the same bytes of the two passwords, however they are spelled.</summary>
    private bool PreparesBothPasswordsAlike =>
        WritesAes256 && _userPassword != null
        && TryUserPasswordBytes(out var user) && TryOwnerPasswordBytes(out var owner) && user.SequenceEqual(owner);

    /// <summary>
    /// Keeps what a save has to have to write the document as AES again, if that is what it was read
    /// as. Called once a password has opened it.
    /// </summary>
    private void RememberAes(string password, PasswordValidity validity)
    {
        var revision = Elements.GetInteger(Keys.R);
        // A document that leaves both strings and streams in plain by default still encrypts what
        // names a crypt filter of its own, such as its attachments.
        var aes = revision >= 5 || stringEncryptor is AESEncryptor || streamEncryptor is AESEncryptor
            || stringEncryptor is IdentityEncryptor && streamEncryptor is IdentityEncryptor && EncryptorFactory.DefinesAes(this);
        if (!aes)
            return;

        var entries = new StandardSecurityEntries
        {
            Revision = revision,
            Permissions = Elements.GetInteger(Keys.P),
            FileKey = stringEncryptor.EncryptionKey,
            O = BytesOf(Keys.O),
            U = BytesOf(Keys.U),
            OE = BytesOf(Keys.OE),
            UE = BytesOf(Keys.UE),
            Perms = BytesOf(Keys.Perms)
        };
        var openedAsOwner = validity == PasswordValidity.OwnerPassword;
        _readAsAes = new AesDocument(entries, _document._trailer.DocumentIDBytes(0),
            openedAsOwner ? password : null, openedAsOwner ? UserPasswordBehind(password, entries) : password,
            stringEncryptor.PasswordBytes);
    }

    /// <summary>
    /// The user password of a document opened with its owner password, where that can be told. Up to
    /// revision 4 <c>/O</c> holds it, padded to 32 bytes, which pads to itself. From revision 5 on
    /// nothing does, but that it is empty can be tried.
    /// </summary>
    private string UserPasswordBehind(string ownerPassword, StandardSecurityEntries entries)
    {
        if (entries.Revision >= 5)
            return IsUserPassword("") ? "" : null;

        var padded = StandardSecurityAlgorithms.UserPasswordFromOwnerValue(_md5, _rc4,
            StandardSecurityAlgorithms.PadPassword(ownerPassword), entries.O, entries.Revision, entries.FileKey.Length);
        return PdfEncoders.RawEncoding.GetString(padded, 0, padded.Length);
    }

    /// <summary>Whether <paramref name="password"/> opens the document that was read, and as its user only.</summary>
    private bool IsUserPassword(string password)
    {
        var encryptor = new AESEncryptor();
        encryptor.Initialize(_document, this);
        encryptor.InitEncryptionKey(password);
        return encryptor.ValidatePassword(password) && !encryptor.HaveOwnerPermission;
    }

    private byte[] BytesOf(string key) =>
        PdfItemValues.TryGetBytes(Elements[key], out var bytes) ? bytes : null;

    /// <summary>
    /// Prepares the handler to write the whole document with the cipher and the crypt filters it was
    /// read with. Its entries and its file key are kept unless the caller changed something they depend on.
    /// </summary>
    private void PrepareAesEncryption()
    {
        var read = _readAsAes.Entries;
        if (WritesAes256 && read.Revision < 5)
        {
            ReplaceAes128();
            return;
        }

        var written = WritesAes256 ? Aes256EntriesToWrite() : Aes128EntriesToWrite();
        SetEntries(written);
        if (!ReferenceEquals(written, read))
            Elements[PdfSecurityHandler.Keys.Length] = new PdfInteger(written.FileKey.Length * 8);
        EncryptWith(written.FileKey);
    }

    /// <summary>
    /// Prepares the handler to write a document with AES-256 that was not read as that, and answers the
    /// entries it is written with.
    /// </summary>
    private StandardSecurityEntries PrepareNewAes256Encryption()
    {
        DescribeAes256();
        var written = NewAes256Entries();
        SetEntries(written);
        EncryptorFactory.Create(_document, this, out stringEncryptor, out streamEncryptor);
        EncryptWith(written.FileKey);
        return written;
    }

    /// <summary>
    /// Writes a document that was read as AES-128 with AES-256. Later saves start from that, as they
    /// would from a file at revision 6.
    /// </summary>
    private void ReplaceAes128()
    {
        var userPassword = UserPasswordToWrite;
        var written = PrepareNewAes256Encryption();
        _readAsAes = new AesDocument(written, _readAsAes.DocumentId, _ownerPassword, userPassword, null);
    }

    /// <summary>
    /// Makes the encryption dictionary describe AES-256 for every string and every stream, as Table 20 and
    /// Table 25 of ISO 32000-2 have it.
    /// </summary>
    private void DescribeAes256()
    {
        foreach (var key in KeysNotWrittenByRc4)
            Elements.Remove(key);
        // What a stream named is one of the filters just removed, which a revision appended to the file
        // is still written with: see CopyForAppending.
        CryptFilterSet = new object();

        var filter = new PdfDictionary(_document);
        filter.Elements.SetName(PdfSecurityHandler.Keys.CFM, "/AESV3");
        filter.Elements.SetName("/AuthEvent", "/DocOpen");
        // In bytes, where the other is in bits.
        filter.Elements.SetInteger(PdfSecurityHandler.Keys.Length, 32);
        var filters = new PdfDictionary(_document);
        filters.Elements[StandardCryptFilter] = filter;

        Elements.SetName(PdfSecurityHandler.Keys.Filter, "/Standard");
        Elements.SetInteger(PdfSecurityHandler.Keys.V, 5);
        // PDF 2.0 deprecates it, and it says nothing at /V 5, but qpdf warns about a file without it.
        Elements.SetInteger(PdfSecurityHandler.Keys.Length, 256);
        Elements[PdfSecurityHandler.Keys.CF] = filters;
        Elements.SetName(PdfSecurityHandler.Keys.StmF, StandardCryptFilter);
        Elements.SetName(PdfSecurityHandler.Keys.StrF, StandardCryptFilter);
    }

    private const string StandardCryptFilter = "/StdCF";

    private void EncryptWith(byte[] fileKey)
    {
        stringEncryptor.EncryptionKey = fileKey;
        streamEncryptor.EncryptionKey = fileKey;
        _writesThroughCryptFilters = true;
    }

    private void SetEntries(StandardSecurityEntries written)
    {
        // The bytes are written again even when nothing changed: an entry whose bytes open with
        // FE FF by chance was read as text, and need not come out as it went in.
        Elements[Keys.R] = new PdfInteger(written.Revision);
        Elements[Keys.P] = new PdfInteger(written.Permissions);
        SetKeyBytes(Keys.O, written.O);
        SetKeyBytes(Keys.U, written.U);
        SetKeyBytes(Keys.OE, written.OE);
        SetKeyBytes(Keys.UE, written.UE);
        SetKeyBytes(Keys.Perms, written.Perms);
    }

    private void SetKeyBytes(string key, byte[] bytes)
    {
        if (bytes != null)
            Elements[key] = KeyBytes(bytes);
    }

    private bool PermissionsChanged => Elements.GetInteger(Keys.P) != _readAsAes.Entries.Permissions;

    /// <summary>
    /// The entries at revision 4. The file key is made from the user password, <c>/O</c>, <c>/P</c> and
    /// the document identifier, so a change to any of them makes a new one. The user password is always
    /// known, and <c>/O</c> depends on the two passwords alone, so an owner password that is not known
    /// stays what it was unless the user password changes.
    /// </summary>
    private StandardSecurityEntries Aes128EntriesToWrite()
    {
        var read = _readAsAes.Entries;
        var documentId = _document._trailer.PinFirstDocumentIDBytes();
        var passwordsChanged = _userPassword != null || OwnerPasswordReplaced;
        // A file with no usable identifier is given one as it is opened.
        if (!passwordsChanged && !PermissionsChanged && documentId.SequenceEqual(_readAsAes.DocumentId))
            return read;

        var permissions = PermissionsToWrite;
        var userPad = StandardSecurityAlgorithms.PadPassword(_userPassword ?? _readAsAes.UserPassword);
        var keyLength = passwordsChanged ? 16 : read.FileKey.Length;
        var owner = passwordsChanged
            ? StandardSecurityAlgorithms.OwnerValue(_md5, _rc4,
                StandardSecurityAlgorithms.PadPassword(OwnerPasswordToWrite()), userPad, read.Revision, keyLength)
            : read.O;
        var fileKey = StandardSecurityAlgorithms.FileKey(_md5, userPad, owner, permissions, documentId, read.Revision,
            keyLength, EncryptsMetadata);
        return read with
        {
            Permissions = permissions,
            FileKey = fileKey,
            O = owner,
            U = StandardSecurityAlgorithms.UserValue(_md5, _rc4, fileKey, documentId, read.Revision)
        };
    }

    /// <summary>
    /// The entries at revision 5 or 6. Revision 5 is deprecated, so it is kept as long as no password
    /// changes and never made anew.
    /// </summary>
    private StandardSecurityEntries Aes256EntriesToWrite()
    {
        var read = _readAsAes.Entries;
        if (NeedsNewEntries)
            return NewAes256Entries();
        if (OwnerPasswordReplaced)
            return Aes256Algorithms.WithOwnerPassword(read, OwnerPasswordBytes(), PermissionsToWrite, EncryptsMetadata);

        return PermissionsChanged ? Aes256Algorithms.WithPermissions(read, PermissionsToWrite, EncryptsMetadata) : read;
    }

    private StandardSecurityEntries NewAes256Entries()
    {
        _ = TryUserPasswordBytes(out var user);
        return Aes256Algorithms.NewEntries(user, OwnerPasswordBytes(), PermissionsToWrite, EncryptsMetadata);
    }

    private byte[] OwnerPasswordBytes()
    {
        _ = OwnerPasswordToWrite();
        _ = TryOwnerPasswordBytes(out var bytes);
        return bytes;
    }

    /// <summary>
    /// The owner password, or a random one where none is known, for the reason
    /// <see cref="PrepareEncryption"/> gives.
    /// </summary>
    private string OwnerPasswordToWrite()
    {
        if (string.IsNullOrEmpty(_ownerPassword))
            _ownerPassword = RandomOwnerPassword();
        return _ownerPassword;
    }

    /// <summary>
    /// Stands for the crypt filters this handler describes: a stream's <see cref="StreamCryptFilter"/>
    /// names one of these filters only if it holds this same object.
    /// </summary>
    internal object CryptFilterSet { get; private set; } = new();

    /// <summary>
    /// The crypt filter the stream of <paramref name="dict"/> has to name for itself in the file being
    /// written, or null when it is under the document's own, <c>/StmF</c>. An embedded file that did
    /// not come with one is under <c>/EFF</c>.
    /// </summary>
    internal string CryptFilterFor(PdfDictionary dict)
    {
        if (!_writesThroughCryptFilters || Elements.GetInteger(PdfSecurityHandler.Keys.V) < 4)
            return null;

        string name;
        if (IsPlainMetadata(dict))
            name = EncryptorFactory.IdentityFilter;
        else if (dict.Stream.OwnCryptFilter is { } own && ReferenceEquals(own.FilterSet, CryptFilterSet))
            name = own.Name;
        else
            name = dict.Elements.GetName("/Type") == "/EmbeddedFile" ? Elements.GetName(PdfSecurityHandler.Keys.EFF) : null;

        if (name != EncryptorFactory.IdentityFilter && !EncryptorFactory.Defines(this, name))
            return null;
        var documents = Elements.GetName(PdfSecurityHandler.Keys.StmF);
        return name == (documents.Length == 0 ? EncryptorFactory.IdentityFilter : documents) ? null : name;
    }

    /// <summary>
    /// Whether the file being written encrypts its strings and leaves its streams in plain, so that a
    /// string moved into an object stream would be in plain as well.
    /// </summary>
    internal bool WouldBareStringsInObjectStreams =>
        _writesThroughCryptFilters && streamEncryptor is IdentityEncryptor && stringEncryptor is not IdentityEncryptor;

    /// <summary>
    /// What encrypts the stream of <paramref name="dict"/> in the file being written, or null when it
    /// is written in plain.
    /// </summary>
    private IEncryptor StreamEncryptorFor(PdfDictionary dict)
    {
        if (CryptFilterFor(dict) is { } name)
            return EncryptorFactory.CreateForStreamFilter(_document, this, name, streamEncryptor);
        return IsPlainMetadata(dict) ? null : streamEncryptor;
    }
}
