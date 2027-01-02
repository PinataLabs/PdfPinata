#region Copyright
//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfPinata.com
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

namespace PdfPinata.Pdf.Security;

/// <summary>
/// Encapsulates access to the security settings of a PDF document.
/// </summary>
public sealed class PdfSecuritySettings
{
    internal PdfSecuritySettings(PdfDocument document)
    {
        _document = document;
    }
    private readonly PdfDocument _document;

    /// <summary>
    /// Indicates whether the granted access to the document is 'owner permission'. Returns true if the document
    /// is unprotected or was opened with the owner password. Returns false if the document was opened with the
    /// user password.
    /// </summary>
    public bool HasOwnerPermissions => _hasOwnerPermissions;

    internal bool _hasOwnerPermissions = true;

    /// <summary>
    /// Gets or sets the document security level. If you set the security level to anything but PdfDocumentSecurityLevel.None
    /// you must also set a user and/or an owner password. Otherwise saving the document will fail.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A document read from an encrypted file is at None whatever the file had. One that was encrypted
    /// with AES is saved with AES again, at the strength and under the passwords the file has, unless
    /// you set this. Setting a password does not change the cipher, except that below. Set this to None to
    /// save it without protection, or to another value to have it encrypted as that value says.
    /// </para>
    /// <para>
    /// The version of the document decides too, as it is when the document is saved. At PDF 2.0, which
    /// deprecates every cipher but AES-256, a document given a password and no level is at
    /// <see cref="PdfDocumentSecurityLevel.EncryptedAes256"/>, and saving one that you set to an RC4 level
    /// throws an <see cref="InvalidOperationException"/>. Setting this to
    /// <see cref="PdfDocumentSecurityLevel.EncryptedAes256"/> makes the save raise the version to PDF 2.0.
    /// </para>
    /// <para>
    /// Saving one that was encrypted with RC4 is refused until you choose: set a password to save it
    /// encrypted, or set this to None to save it without protection.
    /// </para>
    /// </remarks>
    public PdfDocumentSecurityLevel DocumentSecurityLevel
    {
        get => _documentSecurityLevel != PdfDocumentSecurityLevel.None && !LevelSetByName && _document._version >= 20
            ? PdfDocumentSecurityLevel.EncryptedAes256
            : _documentSecurityLevel;
        set
        {
            _documentSecurityLevel = value;
            _securityChosen = true;
            LevelSetByName = true;
        }
    }
    private PdfDocumentSecurityLevel _documentSecurityLevel;

    // Whether the caller has said what the saved document's security is to be: set by assigning the
    // level, which setting either password does too. A document read encrypted is refused a save
    // until it is (#318), because None is what reading leaves it at, not what anybody asked for.
    private bool _securityChosen;

    /// <summary>
    /// Whether the caller set the level, rather than a password setting it. Only a caller who names an RC4
    /// level asks for that in place of the AES a document was read with, or at PDF 2.0.
    /// </summary>
    internal bool LevelSetByName { get; private set; }

    /// <summary>
    /// Turns encryption on for a document given a password, if the level does not say so already.
    /// </summary>
    internal void EncryptForPassword()
    {
        if (_documentSecurityLevel != PdfDocumentSecurityLevel.None)
            return;
        _documentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        _securityChosen = true;
        LevelSetByName = false;
    }

    /// <summary>
    /// Refuses a save at PDF 2.0 with an RC4 level. Asked when the document is saved, because its version
    /// can be set after its level.
    /// </summary>
    internal void EnsureLevelIsAllowed()
    {
        if (LevelIsDeprecated)
            throw new InvalidOperationException(PSSR.SecurityLevelDeprecated(DocumentSecurityLevel));
    }

    private bool LevelIsDeprecated => _document._version >= 20
        && DocumentSecurityLevel is PdfDocumentSecurityLevel.Encrypted40Bit or PdfDocumentSecurityLevel.Encrypted128Bit;

    /// <summary>
    /// Whether a full save writes the document encrypted. It does at <see cref="PdfDocumentSecurityLevel.None"/>
    /// too, for a document read as AES and left as it is.
    /// </summary>
    /// <remarks>
    /// The handler is taken from the trailer's field: asking <see cref="SecurityHandler"/> of a document
    /// that is not encrypted would give it an empty one.
    /// </remarks>
    internal bool EncryptsOnSave =>
        DocumentSecurityLevel != PdfDocumentSecurityLevel.None
        || _document._trailer._securityHandler is { KeepsAes: true };

    /// <summary>
    /// Sets the user password of the document. Setting a password automatically sets the
    /// PdfDocumentSecurityLevel to PdfDocumentSecurityLevel.Encrypted128Bit, or to
    /// PdfDocumentSecurityLevel.EncryptedAes256 at PDF 2.0, if its current value is
    /// PdfDocumentSecurityLevel.None.
    /// </summary>
    /// <remarks>
    /// For AES-256 a password is prepared with SASLprep (RFC 4013), so that it opens the document however it
    /// is typed, and cut to 127 bytes of UTF-8. One that SASLprep refuses, such as one with a control
    /// character or an emoji in it, is refused when the document is saved.
    /// A document read as AES stays AES, at the strength it had: see <see cref="DocumentSecurityLevel"/>.
    /// Setting a user password and no <see cref="OwnerPassword"/> never makes the user password the
    /// owner password as well. A document read with its owner password keeps that owner password. A
    /// document with no owner password known, which includes one read with only its user password, is
    /// given a random one when it is saved, so its original owner password no longer opens it. Nobody can
    /// recover that password, PdfPinata included, so nobody can open the document as its owner. Set
    /// <see cref="OwnerPassword"/> to be able to lift the permissions later.
    /// </remarks>
    public string UserPassword
    {
        set => SecurityHandler.UserPassword = value;
    }

    /// <summary>
    /// Sets the owner password of the document. Setting a password automatically sets the
    /// PdfDocumentSecurityLevel to PdfDocumentSecurityLevel.Encrypted128Bit, or to
    /// PdfDocumentSecurityLevel.EncryptedAes256 at PDF 2.0, if its current value is
    /// PdfDocumentSecurityLevel.None.
    /// </summary>
    /// <remarks>
    /// Opening the document with the owner password lifts every permission the <c>Permit*</c>
    /// properties withhold. Saving is therefore refused when this is the same as
    /// <see cref="UserPassword"/> and any permission is withheld, because every reader would then be
    /// the owner. Left unset, it is the owner password the document was read with, or a random one
    /// generated when the document is saved; see <see cref="UserPassword"/>. A document read as AES
    /// keeps its user password when only this is set.
    /// </remarks>
    public string OwnerPassword
    {
        set => SecurityHandler.OwnerPassword = value;
    }

    /// <summary>
    /// Determines whether the document can be saved.
    /// </summary>
    internal PdfSaveCheck CanSave()
    {
        if (_document._readEncrypted && !_securityChosen && !EncryptsOnSave)
            return PdfSaveCheck.Refused(PSSR.SecurityOfReadEncryptedDocumentNotChosen);

        if (LevelIsDeprecated)
            return PdfSaveCheck.Refused(PSSR.SecurityLevelDeprecated(DocumentSecurityLevel));

        if (DocumentSecurityLevel != PdfDocumentSecurityLevel.None
            && string.IsNullOrEmpty(SecurityHandler._userPassword)
            && string.IsNullOrEmpty(SecurityHandler._ownerPassword))
        {
            return PdfSaveCheck.Refused(PSSR.UserOrOwnerPasswordRequired);
        }

        if (EncryptsOnSave && SecurityHandler.WhyPasswordsCannotBeWritten() is { } reason)
            return PdfSaveCheck.Refused(reason);

        if (DocumentSecurityLevel != PdfDocumentSecurityLevel.None
            && SecurityHandler.OwnerPasswordIsUserPassword
            && SecurityHandler.RestrictsAnything)
        {
            return PdfSaveCheck.Refused(PSSR.OwnerPasswordIsUserPassword);
        }

        return PdfSaveCheck.Allowed;
    }

    // The Permit* properties are the user access permission bits of the /P entry, ISO 32000-1
    // Table 22. Bits 9 to 12 are honoured only by revision 3 or later of the standard security
    // handler, which is what every other level writes; Encrypted40Bit writes revision 2, and there
    // those four bits are always set, whatever their properties say.
    //
    // They bind only a reader who opened the document with the user password; the owner password
    // lifts all of them. So a withheld permission means something only while the owner password is
    // one the readers were not given: see OwnerPassword and UserPassword for what it is when it is
    // not set (#315).
    #region Permissions

    /// <summary>
    /// Permits printing the document (bit 3). With 128-bit encryption the quality it may be printed
    /// at also depends on <see cref="PermitFullQualityPrint"/>.
    /// </summary>
    public bool PermitPrint
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitPrint) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitPrint;
            else
                permission &= ~PdfUserAccessPermission.PermitPrint;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits modifying the contents of the document by operations other than those controlled
    /// by <see cref="PermitAnnotations"/>, <see cref="PermitFormsFill"/> and
    /// <see cref="PermitAssembleDocument"/> (bit 4).
    /// </summary>
    public bool PermitModifyDocument
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitModifyDocument) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitModifyDocument;
            else
                permission &= ~PdfUserAccessPermission.PermitModifyDocument;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits copying or otherwise extracting text and graphics from the document (bit 5). With
    /// 40-bit encryption this includes extraction for accessibility; with 128-bit encryption that
    /// is <see cref="PermitAccessibilityExtractContent"/> instead.
    /// </summary>
    public bool PermitExtractContent
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitExtractContent) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitExtractContent;
            else
                permission &= ~PdfUserAccessPermission.PermitExtractContent;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits adding or modifying text annotations and filling in interactive form fields, and,
    /// together with <see cref="PermitModifyDocument"/>, creating or modifying form fields,
    /// signature fields included (bit 6).
    /// </summary>
    public bool PermitAnnotations
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitAnnotations) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitAnnotations;
            else
                permission &= ~PdfUserAccessPermission.PermitAnnotations;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits filling in existing interactive form fields, signature fields included, even when
    /// <see cref="PermitAnnotations"/> is not set (bit 9; 128-bit encryption only).
    /// </summary>
    public bool PermitFormsFill
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitFormsFill) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitFormsFill;
            else
                permission &= ~PdfUserAccessPermission.PermitFormsFill;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits extracting text and graphics in support of accessibility to users with disabilities
    /// or for other purposes (bit 10; 128-bit encryption only).
    /// </summary>
    public bool PermitAccessibilityExtractContent
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitAccessibilityExtractContent) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitAccessibilityExtractContent;
            else
                permission &= ~PdfUserAccessPermission.PermitAccessibilityExtractContent;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits assembling the document - inserting, rotating or deleting pages and creating
    /// bookmarks or thumbnail images - even when <see cref="PermitModifyDocument"/> is not set
    /// (bit 11; 128-bit encryption only).
    /// </summary>
    public bool PermitAssembleDocument
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitAssembleDocument) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitAssembleDocument;
            else
                permission &= ~PdfUserAccessPermission.PermitAssembleDocument;
            SecurityHandler.Permission = permission;
        }
    }

    /// <summary>
    /// Permits printing the document faithfully from its digital representation (bit 12; 128-bit
    /// encryption only). When it is not set but <see cref="PermitPrint"/> is, printing is limited
    /// to a low-level, possibly degraded representation.
    /// </summary>
    public bool PermitFullQualityPrint
    {
        get => (SecurityHandler.Permission & PdfUserAccessPermission.PermitFullQualityPrint) != 0;
        set
        {
            var permission = SecurityHandler.Permission;
            if (value)
                permission |= PdfUserAccessPermission.PermitFullQualityPrint;
            else
                permission &= ~PdfUserAccessPermission.PermitFullQualityPrint;
            SecurityHandler.Permission = permission;
        }
    }
    #endregion

    /// <summary>
    /// PdfStandardSecurityHandler is the only implemented handler.
    /// </summary>
    internal PdfStandardSecurityHandler SecurityHandler => _document._trailer.SecurityHandler;
}
