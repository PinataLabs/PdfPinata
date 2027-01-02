#region Copyright
//
// Authors:
//   Stefan Lange (mailto:Stefan.Lange@pdfsharp.com)
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne (Germany)
//
// http://www.pdfsharp.com
// http://sourceforge.net/projects/pdfsharp
//
// Permission is hereby granted, free of charge, to any person obtaining a
// copy of this software and associated documentation files (the "Software"),
// to deal in the Software without restriction, including without limitation
// the rights to use, copy, modify, merge, publish, distribute, sublicense,
// and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included
// in all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
// THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Internal;


namespace PdfPinata.Pdf.Security;

/// <summary>
/// Represents the standard PDF security handler.
/// </summary>
public sealed partial class PdfStandardSecurityHandler : PdfSecurityHandler
{
    internal PdfStandardSecurityHandler(PdfDocument document)
        : base(document)
    { }

    internal PdfStandardSecurityHandler(PdfDictionary dict)
        : base(dict)
    { }

    /// <summary>
    /// Sets the user password of the document. Setting a password automatically sets the
    /// PdfDocumentSecurityLevel to PdfDocumentSecurityLevel.Encrypted128Bit, or to
    /// PdfDocumentSecurityLevel.EncryptedAes256 at PDF 2.0, if its current value is
    /// PdfDocumentSecurityLevel.None.
    /// </summary>
    /// <remarks>See <see cref="PdfSecuritySettings.UserPassword"/> for the owner password it is saved with.</remarks>
    public string UserPassword
    {
        set
        {
            _document._securitySettings.EncryptForPassword();
            _userPassword = value;
        }
    }
    internal string _userPassword;

    /// <summary>
    /// Sets the owner password of the document. Setting a password automatically sets the
    /// PdfDocumentSecurityLevel to PdfDocumentSecurityLevel.Encrypted128Bit, or to
    /// PdfDocumentSecurityLevel.EncryptedAes256 at PDF 2.0, if its current value is
    /// PdfDocumentSecurityLevel.None.
    /// </summary>
    /// <remarks>See <see cref="PdfSecuritySettings.OwnerPassword"/>.</remarks>
    public string OwnerPassword
    {
        set
        {
            _document._securitySettings.EncryptForPassword();
            _ownerPassword = value;
        }
    }
    internal string _ownerPassword;

    /// <summary>
    /// Gets or sets the user access permission represented as an integer in the P key.
    /// </summary>
    internal PdfUserAccessPermission Permission
    {
        get
        {
            // Asked of the entry rather than of its value: a file whose /P is 0 permits nothing.
            return Elements.ContainsKey(Keys.P)
                ? (PdfUserAccessPermission)Elements.GetInteger(Keys.P)
                : PdfUserAccessPermission.PermitAll;
        }
        set => Elements.SetInteger(Keys.P, (int)value);
    }

    /// <summary>
    /// Encrypts the whole document.
    /// </summary>
    public void EncryptDocument()
    {
        foreach (var iref in _document._irefTable.AllReferences)
        {
            if (ReferenceEquals(iref.Value, this))
                continue;

            // An object that came out of an object stream has already had everything done to it
            // that needs doing. The stream holding it was decrypted as a unit, and PDF 32000-1
            // 7.5.7 says strings inside an object stream are not separately encrypted — so running
            // the decryption over them a second time is what turns a title into mojibake. This
            // affects any encrypted file that uses object streams, whoever wrote it; it only became
            // reachable here once this library could write one itself.
            if (iref.Value.IsFromObjectStream)
                continue;

            EncryptObject(iref.Value);
        }
    }

    /// <summary>
    /// Encrypts an indirect object.
    /// </summary>
    /// <remarks>
    /// Every string the object holds, however deep in its direct arrays and dictionaries, is under
    /// this object's key (ISO 32000-1 7.6.2), so the key is made here once and nothing the walk
    /// reaches makes another. A direct array keyed on its own object ID, which is empty, misread
    /// every string in it and after it (#411).
    /// </remarks>
    internal void EncryptObject(PdfObject value)
    {
        Debug.Assert(value.Reference != null);

        stringEncryptor.CreateHashKey(value.ObjectID);

        PdfDictionary dict;
        PdfArray array;
        PdfStringObject str;
        if ((dict = value as PdfDictionary) != null)
            EncryptDictionary(dict);
        else if ((array = value as PdfArray) != null)
            EncryptArray(array);
        else if ((str = value as PdfStringObject) != null)
        {
            if (PdfItemValues.TryGetBytes(str, out var bytes) && bytes.Length != 0)
                str.EncryptionValue = DecryptString(bytes);
        }
    }

    /// <summary>
    /// Encrypts a dictionary.
    /// </summary>
    private void EncryptDictionary(PdfDictionary dict)
    {
        // Pdf Reference 1.7, Chapter 7.5.8.2: The cross-reference stream shall not be encrypted
        // Pdf Reference 1.7, Chapter 7.6.1: Strings in the Encryption-Dictionary shall not be encrypted
        if (dict.Elements.GetName("/Type") == "/XRef"
            || dict.ObjectNumber == ObjectNumber)
            return;

        EncryptElements(dict);
        EncryptStream(dict);
    }

    /// <summary>
    /// Encrypts every string of a dictionary, and walks into the dictionaries and arrays it holds.
    /// </summary>
    private void EncryptElements(PdfDictionary dict)
    {
        // A PdfString is immutable, so a string this walk decrypts has to be put back where the old
        // one was rather than written into. The replacements are collected here and applied below,
        // after the enumeration has finished. Writing them as they are found would be fine on the
        // net8.0 and net10.0 legs — .NET Core stopped bumping a Dictionary's version on an
        // overwrite — but netstandard2.1 exists for Unity's Mono runtime, which still bumps it, and
        // there the same loop would throw halfway through decrypting a document.
        List<KeyValuePair<string, PdfString>> decrypted = null;

        foreach (var item in dict.Elements)
        {
            switch (item.Value)
            {
                case PdfString when IsSignatureValue(dict, item.Key):
                    break;

                case PdfString value1:
                    decrypted ??= [];
                    decrypted.Add(new KeyValuePair<string, PdfString>(item.Key, EncryptString(value1)));
                    break;

                case PdfDictionary value2:
                    EncryptDictionary(value2);
                    break;

                case PdfArray value3:
                    EncryptArray(value3);
                    break;
            }
        }

        if (decrypted == null)
            return;

        // Through the indexer, which is the one path that tells the owning object it changed.
        // The old setter reached past it and mutated the string the dictionary was still
        // holding, which is what made the replacement invisible to everything watching.
        foreach (var replacement in decrypted)
            dict.Elements[replacement.Key] = replacement.Value;
    }

    /// <summary>
    /// Whether <paramref name="key"/> of <paramref name="dict"/> is a signature value, which is never
    /// encrypted — so neither decrypted as it is read nor encrypted as it is written.
    /// </summary>
    /// <remarks>
    /// ISO 32000-1 7.6.2 leaves out the <c>/Contents</c> of a signature dictionary, because it is the
    /// signature over the bytes of the file, itself among them. A dictionary is taken to be one by its
    /// <c>/ByteRange</c>, which nothing else has: <c>/Type /Sig</c> is optional, and a
    /// <c>/Contents</c> alone is an annotation's text, which is encrypted like any other string.
    /// Only that entry is left alone; <c>/Name</c>, <c>/Reason</c> and the rest are encrypted as usual.
    /// </remarks>
    internal static bool IsSignatureValue(PdfDictionary dict, string key) =>
        key == SignatureValueKey && dict.Elements.ContainsKey(SignatureByteRangeKey);

    private const string SignatureValueKey = "/Contents";
    private const string SignatureByteRangeKey = "/ByteRange";

    /// <summary>
    /// Encrypts the stream of a dictionary, if it has one with anything in it.
    /// </summary>
    private void EncryptStream(PdfDictionary dict)
    {
        if (dict.Stream == null)
            return;

        // Taken off whether or not there is anything to decrypt, or the stream would not unfilter.
        var ownCryptFilter = TakeOffCryptFilter(dict);
        if (ownCryptFilter != null)
            dict.Stream.OwnCryptFilter = new StreamCryptFilter(CryptFilterSet, ownCryptFilter);

        var bytes = dict.Stream.Value;
        if (bytes.Length == 0)
            return;

        var encryptor = IsPlainMetadata(dict) ? null
            : ownCryptFilter != null ? EncryptorFactory.CreateForStreamFilter(_document, this, ownCryptFilter, streamEncryptor)
            : streamEncryptor;
        if (encryptor == null)
            return;

        encryptor.CreateHashKey(dict.ObjectID);
        dict.Stream.Value = encryptor.Encrypt(bytes);
    }

    /// <summary>
    /// Whether the stream of <paramref name="dict"/> is a metadata stream the encryption dictionary
    /// says is not encrypted, and so is left as it is read.
    /// </summary>
    /// <remarks>
    /// <c>/EncryptMetadata</c> false (ISO 32000-1 Table 20). It is read at <c>/V</c> 4 and 5 alone,
    /// where it is part of the file key too; the rule is applied to every <c>/Type /Metadata</c>
    /// stream, as qpdf does, because some writers leave out the <c>/Crypt</c> filter that would
    /// otherwise say the stream is plain.
    /// </remarks>
    private bool IsPlainMetadata(PdfDictionary dict) =>
        !EncryptsMetadata && dict.Elements.GetName("/Type") == "/Metadata";

    /// <summary>
    /// Takes off the <c>/Crypt</c> filter the stream of <paramref name="dict"/> names for itself,
    /// if it has one, and answers the crypt filter it named: <c>/Identity</c> when it names none.
    /// Null when the stream has no <c>/Crypt</c> filter of its own.
    /// </summary>
    /// <remarks>
    /// ISO 32000-1 7.4.10 puts it first among the stream's filters, with the crypt filter's name in
    /// <c>/Name</c> of its decode parameters. It is taken off because it is applied here, as the
    /// document is read: what is read is then plain, and nothing downstream knows how to apply one.
    /// A save that keeps the document's crypt filters puts it back: see <see cref="CryptFilterFor"/>.
    /// </remarks>
    private static string TakeOffCryptFilter(PdfDictionary dict)
    {
        var filter = dict.Elements[PdfStream.Keys.Filter];
        var parms = dict.Elements[PdfStream.Keys.DecodeParms];
        if (filter is PdfReference filterReference)
            filter = filterReference.Value;
        if (parms is PdfReference parmsReference)
            parms = parmsReference.Value;

        var filterArray = filter as PdfArray;
        var first = filterArray is { Elements.Count: > 0 } ? filterArray.Elements[0] : filter;
        if (!PdfItemValues.TryGetName(first, out var firstName) || firstName != CryptFilter)
            return null;

        var parmsArray = parms as PdfArray;
        var firstParms = parmsArray is { Elements.Count: > 0 } ? parmsArray.Elements[0] : parms;
        if (firstParms is PdfReference firstParmsReference)
            firstParms = firstParmsReference.Value;
        var name = (firstParms as PdfDictionary)?.Elements.GetName("/Name");
        if (string.IsNullOrEmpty(name))
            name = EncryptorFactory.IdentityFilter;

        if (filterArray is { Elements.Count: > 1 })
        {
            // Arrays of the stream's own, because another stream may share the ones it was read with.
            dict.Elements[PdfStream.Keys.Filter] = WithoutFirst(filterArray);
            if (parmsArray is { Elements.Count: > 0 })
                dict.Elements[PdfStream.Keys.DecodeParms] = WithoutFirst(parmsArray);
        }
        else
        {
            dict.Elements.Remove(PdfStream.Keys.Filter);
            dict.Elements.Remove(PdfStream.Keys.DecodeParms);
        }
        return name;

        PdfArray WithoutFirst(PdfArray array) =>
            new(dict.Owner, [.. array.Elements.Skip(1).Select(item => item is PdfObject ? item.Clone() : item)]);
    }

    private const string CryptFilter = "/Crypt";

    /// <summary>
    /// Whether the document's metadata streams are encrypted: <c>/EncryptMetadata</c>, which means
    /// something only at <c>/V</c> 4 and 5 and defaults to true.
    /// </summary>
    private bool EncryptsMetadata =>
        Elements.GetInteger(PdfSecurityHandler.Keys.V) < 4
        || !Elements.ContainsKey(Keys.EncryptMetadata)
        || Elements.GetBoolean(Keys.EncryptMetadata);

    /// <summary>
    /// Encrypts an array.
    /// </summary>
    private void EncryptArray(PdfArray array)
    {
        var count = array.Elements.Count;
        for (var idx = 0; idx < count; idx++)
        {
            var item = array.Elements[idx];
            PdfString value1;
            PdfDictionary value2;
            PdfArray value3;
            if ((value1 = item as PdfString) != null)
                array.Elements[idx] = EncryptString(value1);
            else if ((value2 = item as PdfDictionary) != null)
            {
                EncryptDictionary(value2);
            }
            else if ((value3 = item as PdfArray) != null)
            {
                EncryptArray(value3);
            }
        }
    }

    /// <summary>
    /// Encrypts a string, answering the string those bytes now spell.
    /// </summary>
    /// <remarks>
    /// A PdfString is a simple type and so immutable, which is why this answers a new string
    /// rather than writing back into the one it was given. The caller puts the answer where the
    /// old string was, through the owning collection's own indexer.
    /// </remarks>
    private PdfString EncryptString(PdfString value)
    {
        if (!PdfItemValues.TryGetBytes(value, out var bytes) || bytes.Length == 0)
            return value;

        return PdfString.FromDecryptedBytes(DecryptString(bytes), value.Flags);
    }

    /// <summary>
    /// The plaintext of a string, from its bytes as the file holds them. The lexer takes ciphertext
    /// that opens FE FF for UTF-16 text and drops the mark, and decrypting what is left garbles the
    /// string, or ends the open when the plaintext is a mark and an odd number of bytes (#408).
    /// </summary>
    private byte[] DecryptString(byte[] bytes)
    {
        // RC4 decrypts in place, so each reading is handed bytes of its own.
        var plain = stringEncryptor.Encrypt([.. bytes]);
        return MarkOutsideCiphertext(bytes, plain) ? [0xFE, 0xFF, .. stringEncryptor.Encrypt(bytes[2..])] : plain;
    }

    /// <summary>
    /// Whether a string is one PDFsharp wrote, as this library did until it encrypted the mark
    /// along with the text: FE FF in front of the ciphertext of the UTF-16BE text rather than
    /// inside it. Those documents have to keep opening. AES ciphertext is whole blocks, so the
    /// length settles it. RC4 ciphertext is as long as its plaintext, so the old form is told by
    /// a whole number of UTF-16 characters, and by the string not decrypting to a mark as a whole;
    /// an even number of bytes of RC4 ciphertext that opens FE FF by chance is still read the old
    /// way, as it always was.
    /// </summary>
    private bool MarkOutsideCiphertext(byte[] bytes, byte[] plain)
    {
        if (!CharacterScanning.StartsWithUtf16BigEndianMark(bytes))
            return false;
        if (stringEncryptor is AESEncryptor)
            return (bytes.Length - 2) % 16 == 0;
        return bytes.Length % 2 == 0 && !CharacterScanning.StartsWithUtf16BigEndianMark(plain);
    }

    /// <summary>
    /// Encrypts the bytes of a string of the object <see cref="SetHashKey"/> named.
    /// </summary>
    internal byte[] EncryptBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
            return bytes;

        if (_writesThroughCryptFilters)
            return EncryptAsRead(stringEncryptor, bytes);

        _rc4.SetKey(_key, 0, _keySize);
        _rc4.Apply(bytes);
        return bytes;
    }

    /// <summary>
    /// Encrypts the data of the stream of <paramref name="dict"/>, the object <see cref="SetHashKey"/>
    /// named.
    /// </summary>
    internal byte[] EncryptStreamBytes(PdfDictionary dict, byte[] bytes)
    {
        if (!_writesThroughCryptFilters)
            return EncryptBytes(bytes);

        return bytes.Length != 0 && StreamEncryptorFor(dict) is { } encryptor ? EncryptAsRead(encryptor, bytes) : bytes;
    }

    /// <summary>
    /// How many bytes <see cref="EncryptStreamBytes"/> makes of <paramref name="length"/> bytes of the
    /// stream of <paramref name="dict"/>, which is the <c>/Length</c> the file has to declare.
    /// </summary>
    /// <remarks>
    /// RC4 keeps the length. AES puts a 16-byte initialization vector in front and pads to the next
    /// whole block, a full one when the data already ends on a boundary (PKCS #5), so the length is
    /// known before anything is encrypted, and the dictionary can be written before its data.
    /// </remarks>
    internal long EncryptedStreamLength(PdfDictionary dict, long length) =>
        _writesThroughCryptFilters && length != 0 && StreamEncryptorFor(dict) is AESEncryptor
            ? 16 + (length / 16 + 1) * 16
            : length;

    /// <summary>
    /// Encrypts <paramref name="bytes"/> with the cipher and the crypt filter the document was read
    /// with, under the file key it is being written with.
    /// </summary>
    /// <remarks>
    /// The object key is made afresh for every call rather than once in <see cref="SetHashKey"/>,
    /// because the encryptors are the reader's as well, and anything read while an object is being
    /// written would leave its own key behind.
    /// </remarks>
    private byte[] EncryptAsRead(IEncryptor encryptor, byte[] bytes)
    {
        encryptor.CreateHashKey(_writingObjectId);
        return encryptor.EncryptForWriting(bytes);
    }

    /// <summary>
    /// A handler to write the revisions appended to the document with: the keys and the crypt filters
    /// it was read with (ISO 32000-1 7.5.6), so the earlier revisions and the new one open with the
    /// same password. Called as soon as the document has been read.
    /// </summary>
    /// <remarks>
    /// It is a copy because this handler takes the passwords and permissions the caller sets, and a
    /// full save makes new keys of them (<see cref="PrepareEncryption"/>). An appended revision can
    /// have neither, because the revisions before it stay encrypted with the old keys.
    /// </remarks>
    internal PdfStandardSecurityHandler CopyForAppending()
    {
        // Set by ValidatePassword, which every document read encrypted has been through.
        Debug.Assert(stringEncryptor != null && streamEncryptor != null);

        // The encryptors hold the file key, so the copy needs its own. It shares CryptFilterSet.
        var copy = (PdfStandardSecurityHandler)Clone();
        copy._document = _document;
        EncryptorFactory.Create(_document, copy, out copy.stringEncryptor, out copy.streamEncryptor);
        copy.stringEncryptor.EncryptionKey = stringEncryptor.EncryptionKey;
        copy.streamEncryptor.EncryptionKey = streamEncryptor.EncryptionKey;
        copy._writesThroughCryptFilters = true;
        return copy;
    }

    /// <summary>
    /// Whether the writer encrypts through the crypt filters this document was read with, for an
    /// appended revision or a full save that keeps its AES, rather than with RC4 under the key
    /// <see cref="PrepareEncryption"/> made.
    /// </summary>
    private bool _writesThroughCryptFilters;

    /// <summary>
    /// The object <see cref="SetHashKey"/> named, whose strings and stream the writer is encrypting.
    /// </summary>
    private PdfObjectID _writingObjectId;

    #region Encryption Algorithms

    /// <summary>
    /// Checks the password.
    /// </summary>
    /// <param name="inputPassword">Password or null if no password is provided.</param>
    public PasswordValidity ValidatePassword(string inputPassword)
    {
        // We can handle 40 and 128 bit standard encryption.
        var filter = Elements.GetName(PdfSecurityHandler.Keys.Filter);
        var v = Elements.GetInteger(PdfSecurityHandler.Keys.V);
        if (filter != "/Standard" || v is not (>= 1 and <= 5))
            throw new PdfReaderException(PSSR.UnknownEncryption);


        inputPassword ??= "";

        EncryptorFactory.Create(_document, this, out stringEncryptor, out streamEncryptor);
        stringEncryptor.InitEncryptionKey(inputPassword);
        if (!stringEncryptor.ValidatePassword(inputPassword))
            return PasswordValidity.Invalid;

        // Strings and streams can be covered by different crypt filters, but the document has
        // a single file encryption key, so the stream encryptor is given the key that was just
        // validated. Deriving it from the input password a second time would break an owner
        // password up to revision 4: the key belongs to the user password, which validation
        // recovers from the /O entry.
        streamEncryptor.EncryptionKey = stringEncryptor.EncryptionKey;

        var validity = stringEncryptor.HaveOwnerPermission
            ? PasswordValidity.OwnerPassword
            : PasswordValidity.UserPassword;
        RememberAes(inputPassword, validity);
        return validity;
    }

    /// <summary>
    /// Set the hash key for the specified object.
    /// </summary>
    internal void SetHashKey(PdfObjectID id)
    {
        _writingObjectId = id;
        if (!_writesThroughCryptFilters)
            _key = StandardSecurityAlgorithms.ObjectKey(_md5, _encryptionKey, id, aes: false, out _keySize);
    }

    /// <summary>
    /// Prepares the security handler for encrypting the document.
    /// </summary>
    public void PrepareEncryption()
    {
        Debug.Assert(_document._securitySettings.EncryptsOnSave);
        // PdfSecuritySettings.CanSave refuses this, and PdfDocument.Close does not ask it.
        if (WhyPasswordsCannotBeWritten() is { } reason)
            throw new PdfPinataException(reason);

        if (KeepsAes)
        {
            PrepareAesEncryption();
            return;
        }

        // What describes the AES is taken out of the dictionary below, so there is none to keep after.
        _readAsAes = null;
        if (AsksForAes256)
        {
            PrepareNewAes256Encryption();
            return;
        }

        _writesThroughCryptFilters = false;
        var strongEncryption = StrongEncryption;
        var permissions = PermissionsToWrite;

        // The only two combinations this makes of its own accord: RC4 at 128 bits with revision 3,
        // and at 40 bits with revision 2.
        var version = strongEncryption ? 2 : 1;
        var keyLength = strongEncryption ? 16 : 5;
        var revision = strongEncryption ? 3 : 2;

        if (string.IsNullOrEmpty(_userPassword))
            _userPassword = "";
        // A random owner password, never the user password a second time: that is what PDFsharp
        // did, and it let anyone who could open the document open it as its owner, which made
        // every permission written beside it meaningless (#315). It is kept for the next save.
        if (string.IsNullOrEmpty(_ownerPassword))
            _ownerPassword = RandomOwnerPassword();

        var pValue = new PdfInteger(permissions);

        Debug.Assert(_ownerPassword.Length > 0, "Empty owner password.");
        var userPad = StandardSecurityAlgorithms.PadPassword(_userPassword);
        var ownerPad = StandardSecurityAlgorithms.PadPassword(_ownerPassword);

        _ownerKey = StandardSecurityAlgorithms.OwnerValue(_md5, _rc4, ownerPad, userPad, revision, keyLength);
        var documentID = _document._trailer.PinFirstDocumentIDBytes();
        _encryptionKey = StandardSecurityAlgorithms.FileKey(_md5, userPad, _ownerKey, permissions, documentID,
            revision, keyLength, encryptMetadata: true);
        _userKey = StandardSecurityAlgorithms.UserValue(_md5, _rc4, _encryptionKey, documentID, revision);

        Elements[PdfSecurityHandler.Keys.Filter] = new PdfName("/Standard");
        Elements[PdfSecurityHandler.Keys.V] = new PdfInteger(version);
        Elements[PdfSecurityHandler.Keys.Length] = new PdfInteger(keyLength * 8);
        Elements[Keys.R] = new PdfInteger(revision);
        Elements[Keys.O] = KeyBytes(_ownerKey);
        Elements[Keys.U] = KeyBytes(_userKey);
        Elements[Keys.P] = pValue;

        // A handler read from a file still holds what described the encryption it was read with,
        // and none of this belongs to RC4 at revision 2 or 3: the crypt filters are read only at
        // /V 4 and 5, and /OE, /UE and /Perms only at revisions 5 and 6. Left in place, a document
        // read as AES-256 was saved naming an /AESV3 crypt filter it was not encrypted with (#304).
        foreach (var key in KeysNotWrittenByRc4)
            Elements.Remove(key);
    }

    /// <summary>
    /// A string of key bytes, not of text. It is named raw so that the bytes above ASCII are written
    /// as they are instead of being taken for characters and spelled out as UTF-16BE, which no reader
    /// could undo.
    /// </summary>
    private static PdfString KeyBytes(byte[] bytes) =>
        new(PdfEncoders.RawEncoding.GetString(bytes, 0, bytes.Length), PdfStringEncoding.RawEncoding);

    private bool StrongEncryption =>
        KeepsAes || _document._securitySettings.DocumentSecurityLevel
            is PdfDocumentSecurityLevel.Encrypted128Bit or PdfDocumentSecurityLevel.EncryptedAes256;

    /// <summary>
    /// The /P entry as it is written: the reserved bits set, bits 1 and 2 clear, and at revision 2
    /// bits 9 to 12 set as well, because only revision 3 or later honours them.
    /// </summary>
    private int PermissionsToWrite
    {
        get
        {
            var permissions = (int)Permission;
            permissions |= (int)(StrongEncryption ? 0xfffff0c0 : 0xffffffc0);
            permissions &= EveryPermission;
            return permissions;
        }
    }

    /// <summary>
    /// The /P entry that permits everything: every bit set but 1 and 2, which must be clear.
    /// </summary>
    private const int EveryPermission = unchecked((int)0xfffffffc);

    /// <summary>
    /// Whether the document is to be saved withholding any permission from a reader who opens it
    /// with the user password.
    /// </summary>
    internal bool RestrictsAnything => PermissionsToWrite != EveryPermission;

    /// <summary>
    /// Whether the user and owner passwords are the same, so that opening the document at all opens
    /// it as its owner.
    /// </summary>
    internal bool OwnerPasswordIsUserPassword =>
        !string.IsNullOrEmpty(_ownerPassword)
        && (_ownerPassword == _userPassword || PreparesBothPasswordsAlike || KeepsAes && _userPassword == null && OwnerPasswordReplaced && IsUserPassword(_ownerPassword));

    /// <summary>
    /// An owner password nobody knows: 32 random bytes in Base64, which SASLprep leaves as it is. The
    /// standard security handler up to revision 4 reads 32 characters of it, which is 192 bits.
    /// </summary>
    private static string RandomOwnerPassword()
    {
        var bytes = new byte[32];
        using (var random = RandomNumberGenerator.Create())
            random.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }

    /// <summary>
    /// The entries of an encryption dictionary that describe AES or crypt filters, which
    /// <see cref="PrepareEncryption"/> removes when it writes RC4.
    /// </summary>
    private static readonly string[] KeysNotWrittenByRc4 =
        [Keys.CF, Keys.StmF, Keys.StrF, Keys.EFF, Keys.OE, Keys.UE, Keys.Perms, Keys.EncryptMetadata];

    /// <summary>
    /// The global encryption key.
    /// </summary>
    private byte[] _encryptionKey;

    /// <summary>
    /// The MD5 implementation the standard security handler is built on. It is created on
    /// first use, because a handler is also instantiated for documents that are not encrypted.
    /// </summary>
    private MD5Managed _md5 => _md5Instance ??= new MD5Managed();
    private MD5Managed _md5Instance;

    /// <summary>
    /// The cipher the writer encrypts with, unless it writes through the crypt filters.
    /// </summary>
    private readonly Rc4 _rc4 = new();

    /// <summary>
    /// The encryption key for the owner.
    /// </summary>
    private byte[] _ownerKey = new byte[32];

    /// <summary>
    /// The encryption key for the user.
    /// </summary>
    private byte[] _userKey = new byte[32];

    /// <summary>
    /// The encryption key for a particular object/generation.
    /// </summary>
    private byte[] _key;

    /// <summary>
    /// The encryption key length for a particular object/generation.
    /// </summary>
    private int _keySize;

    private IEncryptor stringEncryptor;

    private IEncryptor streamEncryptor;

    #endregion

    internal override void WriteObject(PdfWriter writer)
    {
        // Don't encrypt myself.
        var securityHandler = writer.SecurityHandler;
        writer.SecurityHandler = null;
        base.WriteObject(writer);
        writer.SecurityHandler = securityHandler;
    }

    #region Keys
    /// <summary>
    /// Predefined keys of this dictionary.
    /// </summary>
    internal sealed new class Keys : PdfSecurityHandler.Keys
    {
        /// <summary>
        /// (Required) A number specifying which revision of the standard security handler
        /// should be used to interpret this dictionary:
        /// • 2 if the document is encrypted with a V value less than 2 and does not have any of
        ///   the access permissions set (by means of the P entry, below) that are designated
        ///   "Revision 3 or greater".
        /// • 3 if the document is encrypted with a V value of 2 or 3, or has any "Revision 3 or
        ///   greater" access permissions set.
        /// • 4 if the document is encrypted with a V value of 4
        /// • 5 (ExtensionLevel 3) if the document is encrypted with a V value of 5
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Required)]
        public const string R = "/R";

        /// <summary>
        ///  (Required) A string used in computing the encryption key.
        ///  The value of the string depends on the value of the
        ///  revision number, the R entry described above.
        ///  • The value of R is 4 or less: A 32-byte string, based on both the owner and user passwords, that is used in
        ///    computing the encryption key and in determining whether a valid owner password was entered.
        ///  • The value for R is 5: (ExtensionLevel 3) A 48-byte string,  based on the owner and user passwords, that is used in
        ///    computing the encryption key and in determining whether a valid owner password was entered.
        /// </summary>
        [KeyInfo(KeyType.String | KeyType.Required)]
        public const string O = "/O";

        /// <summary>
        /// (Required) A string based on the user password. The value
        /// of the string depends on the value of the revision number, the R entry described above.
        /// • The value of R is 4 or less: A 32-byte string, based on the user password, that is used in determining
        ///   whether to prompt the user for a password and, if so, whether a valid user or owner password was entered.
        /// • The value for R is 5: (ExtensionLevel 3) A 48-byte string, based on the user password, that is used in
        ///   determining whether to prompt the user for a password and, if so, whether a valid user password was entered.
        /// </summary>
        [KeyInfo(KeyType.String | KeyType.Required)]
        public const string U = "/U";

        /// <summary>
        /// (Required) A set of flags specifying which operations are permitted when the document
        /// is opened with user access.
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Required)]
        public const string P = "/P";

        /// <summary>
        /// (ExtensionLevel 3; required if R is 5)
        /// A 32-byte string, based on the owner and user passwords, that is used in computing the encryption key.
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Optional)]
        public const string OE = "/OE";

        /// <summary>
        /// (ExtensionLevel 3; required if R is 5)
        /// A 32-byte string, based on the user password, that is used in computing the encryption key.
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Optional)]
        public const string UE = "/UE";

        /// <summary>
        /// (ExtensionLevel 3; required if R is 5)
        /// A 16-byte string, encrypted with the file encryption key, that contains an encrypted copy of the permission flags.
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Optional)]
        public const string Perms = "/Perms";

        /// <summary>
        /// (Optional; meaningful only when the value of V is 4 or 5; PDF 1.5) Indicates whether
        /// the document-level metadata stream is to be encrypted. Applications should respect this value.
        /// Default value: true.
        /// </summary>
        [KeyInfo(KeyType.Boolean | KeyType.Optional)]
        public const string EncryptMetadata = "/EncryptMetadata";

        /// <summary>
        /// Gets the KeysMeta for these keys.
        /// </summary>
        public static DictionaryMeta Meta => _meta ??= CreateMeta(typeof(Keys));

        private static DictionaryMeta _meta;
    }

    /// <summary>
    /// Gets the KeysMeta of this dictionary type.
    /// </summary>
    internal override DictionaryMeta Meta => Keys.Meta;

    #endregion
}
