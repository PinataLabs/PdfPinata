using System;
using System.Diagnostics;
using System.Linq;
using PdfPinata.Pdf.Internal;
using PdfPinata.Pdf.IO;

namespace PdfPinata.Pdf.Security;

// A full save of a document that was read as AES, which is written as AES at the same strength.
public sealed partial class PdfStandardSecurityHandler
{
    /// <summary>
    /// What a document encrypted with AES was read with. Nothing a save does changes it, so that each
    /// save starts from the file as it was read and from what the caller has set since.
    /// </summary>
    /// <param name="Entries">The entries of the encryption dictionary, and the file key.</param>
    /// <param name="DocumentId">The first document identifier, which the file key depends on up to revision 4.</param>
    /// <param name="OwnerPassword">The owner password, or null if the document was opened with the user password.</param>
    /// <param name="UserPassword">The user password, or null if it is not known.</param>
    private sealed record AesDocument(StandardSecurityEntries Entries, byte[] DocumentId, string OwnerPassword,
        string UserPassword);

    private AesDocument _readAsAes;

    /// <summary>
    /// Whether a full save keeps the AES the document was read with. It does unless the caller named a
    /// security level, because those mean RC4, or none.
    /// </summary>
    internal bool KeepsAes => _readAsAes != null && !_document.SecuritySettings.LevelSetByName;

    /// <summary>
    /// Whether the caller set an owner password other than the one the document was read with.
    /// </summary>
    private bool OwnerPasswordReplaced =>
        !string.IsNullOrEmpty(_ownerPassword) && _ownerPassword != _readAsAes.OwnerPassword;

    /// <summary>
    /// Whether a save would need the user password of the document, which is not known: its owner
    /// password alone is new, and the file is at revision 5, which is never written anew.
    /// </summary>
    internal bool NeedsUserPassword =>
        KeepsAes && _readAsAes is { Entries.Revision: 5, UserPassword: null } && _userPassword == null && OwnerPasswordReplaced;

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
            openedAsOwner ? password : null, openedAsOwner ? UserPasswordBehind(password, entries) : password);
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
        var written = read.Revision >= 5 ? Aes256EntriesToWrite() : Aes128EntriesToWrite();

        // The bytes are written again even when nothing changed: an entry whose bytes open with
        // FE FF by chance was read as text, and need not come out as it went in.
        Elements[Keys.R] = new PdfInteger(written.Revision);
        Elements[Keys.P] = new PdfInteger(written.Permissions);
        SetKeyBytes(Keys.O, written.O);
        SetKeyBytes(Keys.U, written.U);
        SetKeyBytes(Keys.OE, written.OE);
        SetKeyBytes(Keys.UE, written.UE);
        SetKeyBytes(Keys.Perms, written.Perms);
        if (!ReferenceEquals(written, read))
            Elements[PdfSecurityHandler.Keys.Length] = new PdfInteger(written.FileKey.Length * 8);

        stringEncryptor.EncryptionKey = written.FileKey;
        streamEncryptor.EncryptionKey = written.FileKey;
        _writesThroughCryptFilters = true;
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
        var userPassword = _userPassword;
        if (userPassword == null && OwnerPasswordReplaced)
        {
            if (read.Revision == Aes256Algorithms.Revision)
                return Aes256Algorithms.WithOwnerPassword(read, _ownerPassword, PermissionsToWrite, EncryptsMetadata);

            Debug.Assert(!NeedsUserPassword, "PdfSecuritySettings.CanSave refuses this.");
            userPassword = _readAsAes.UserPassword;
        }

        if (userPassword != null)
            return Aes256Algorithms.NewEntries(userPassword, OwnerPasswordToWrite(), PermissionsToWrite, EncryptsMetadata);

        return PermissionsChanged ? Aes256Algorithms.WithPermissions(read, PermissionsToWrite, EncryptsMetadata) : read;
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
    /// Stands for the crypt filters of the file that was read: a stream's <see cref="StreamCryptFilter"/>
    /// names one of these filters only if it holds this same object.
    /// </summary>
    internal object CryptFilterSet { get; } = new();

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
