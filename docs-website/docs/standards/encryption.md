---
title: Encryption and permissions
description: Protect a PDF with a user and an owner password, set its permission flags, open protected documents, and remove protection.
demos: [Protect]
---

A PDF can be encrypted so that it opens only with a password, and it can carry permission flags that
ask a reader not to print, copy or change it. PdfPinata writes and reads documents encrypted with
AES-256 or RC4, and reads those encrypted with AES-128. Everything on this page is in the core `PdfPinata` package, in
namespaces `PdfPinata.Pdf.Security` and `PdfPinata.Pdf.IO`.

Use AES-256 to protect what a document says. RC4, which a document below PDF 2.0 gets unless you ask for
AES-256, keeps out casual readers only: see [Things to know](#things-to-know).

## Two passwords

A protected PDF has two passwords, and they do different jobs:

- The **user password** opens the document. A reader asks for it before it shows anything.
- The **owner password** lifts the restrictions. A reader asks for it before it lets someone change
  the permissions.

You can set either or both. A document with only an owner password opens for anyone, and the
permissions still apply. Most "protected" PDFs you meet are like this: they open without a password
and refuse to print.

A document with only a user password is given a random owner password when it is saved, so the
user password never opens it as the owner. Nobody can recover that owner password, PdfPinata
included, so set `OwnerPassword` if you will need to lift the permissions later. Setting both to
the same password is refused when any permission is turned off, because then every reader would
open the document as its owner.

## Protect a document

Set the passwords and permissions on `document.SecuritySettings`, then save. The settings are read
when the document is saved, so you can set them at any point before that:

```csharp demo=Protect snippet=encrypt
```

Setting either password turns encryption on. If `DocumentSecurityLevel` is still `None`, it becomes
`Encrypted128Bit`, or `EncryptedAes256` if the document's `Version` is 20. If you set a security level
but no password, the save fails.

`PdfDocumentSecurityLevel` has four values:

| Value | Meaning |
|---|---|
| `None` | Not encrypted. The default. |
| `Encrypted40Bit` | 40-bit RC4. Use it only for a reader that cannot open anything newer. |
| `Encrypted128Bit` | 128-bit RC4. |
| `EncryptedAes256` | AES-256. Saving the document raises its version to PDF 2.0. |

### Use AES-256

Name the level, and set the passwords as before:

```csharp
document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.EncryptedAes256;
document.SecuritySettings.UserPassword = "the user password";
document.SecuritySettings.OwnerPassword = "the owner password";
document.Save("protected.pdf");
```

The file is PDF 2.0, because AES-256 as PdfPinata writes it (revision 6 of the standard security
handler) is part of that version. Current readers open it. An old one may not. [PDF 2.0](./pdf-2-0.md) says
what else that version changes in the file.

PDF 2.0 deprecates RC4. If you set `Version` to 20 and name `Encrypted40Bit` or `Encrypted128Bit`, `Save`
throws `InvalidOperationException`. It does not matter which of the two you set first.

An AES-256 password can hold any letters, not only Latin ones. PdfPinata prepares it with SASLprep
(RFC 4013), as the standard requires, so that the same password typed on another keyboard opens the
file. For example, `é` typed as one character or as `e` and an accent is the same password. Only the first
127 bytes of its UTF-8 form count. `Save` throws `PdfPinataException` for a password that SASLprep refuses:

- one with a control character, a private-use character or half of a surrogate pair in it
- one with a character that is newer than Unicode 3.2 in it, which includes most emoji
- one that mixes left-to-right letters with right-to-left ones

Some programs leave SASLprep out. PdfPinata opens their files too: it tries the prepared password
first and then the password as you gave it.

AES-256 does not work in Blazor WebAssembly, because .NET in the browser has no AES.

A document that was read with AES keeps it: see [Save a protected document](#save-a-protected-document).

## Permission flags

Each flag is a `bool` on `PdfSecuritySettings`. All eight are allowed by default.

| Property | Allows the reader to |
|---|---|
| `PermitPrint` | print the document |
| `PermitFullQualityPrint` | print at full resolution rather than as a low-quality draft |
| `PermitExtractContent` | copy text and graphics |
| `PermitAccessibilityExtractContent` | extract text for a screen reader or other assistive tool |
| `PermitModifyDocument` | change the content |
| `PermitAssembleDocument` | insert, rotate or delete pages |
| `PermitAnnotations` | add or change comments and markup |
| `PermitFormsFill` | fill in form fields |

Leave `PermitAccessibilityExtractContent` on unless you have a reason. Turning it off stops screen
readers from reading the document.

## Open a protected document

Pass the password to `PdfReader.Open`. A wrong password throws `PdfReaderException`. A password
given for a document that is not encrypted is ignored.

Which password you give decides what you can do:

- The **owner password** opens the document in any mode, including `PdfDocumentOpenMode.Modify`.
- The **user password** opens it in `ReadOnly`, `Import` and `Append` mode. Opening it with
  `PdfDocumentOpenMode.Modify` throws `PdfReaderException`, which says the owner password is required.

```csharp demo=Protect snippet=open-modes
```

`PdfReader.Open(path, password)` without a mode opens for `Modify`, so with a user password you must
also pass another mode.

`SecuritySettings.HasOwnerPermissions` tells you which password opened the document: `true` for the
owner password or an unencrypted document, `false` for the user password. PdfPinata enforces the
open mode; the permission flags are yours to honour. If your program shows or processes documents
for other people, check the flags and `HasOwnerPermissions` before you print or copy.

### Ask for the password only when it is needed

If you do not know in advance whether a file is encrypted, pass a `PdfPasswordProvider` callback.
PdfPinata calls it only when the document needs a password, which is where an application shows a
password dialog. Set `args.Password` to try a password, or set `args.Abort` to `true` to give up, in
which case `Open` returns `null`:

```csharp demo=Protect snippet=password-provider
```

If the password the callback gives is wrong, or is only the user password when you asked for
`Modify`, PdfPinata calls it again. If it gives the same user password again for `Modify`, `Open` throws
`PdfReaderException` instead of asking again.

## Remove protection

If you have the owner password, you can save an unprotected copy. Set `DocumentSecurityLevel` to
`None` to say that this is what you want:

```csharp
PdfDocument document = PdfReader.Open("protected.pdf", "owner-password", PdfDocumentOpenMode.Modify);
document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.None;
document.Save("unprotected.pdf");
```

## Save a protected document

A document that was read from an **AES-encrypted** file is saved with AES again, at the strength the
file had. If you change nothing, the passwords and the permissions stay as they are. You can also
change them before you save:

- Set `UserPassword`, `OwnerPassword` or both. A password that you replace no longer opens the file.
  The owner password that you opened the file with is kept unless you set a new one.
- Set only `OwnerPassword`, and the user password is kept.
- Set a permission flag, and both passwords are kept.

Three cases are different:

- **AES-256 at revision 5** is an older form that PDF 2.0 deprecates. It is kept until you set a
  password. The file is then written at revision 6, the current form. That needs the user password.
  If the file has one and you set only `OwnerPassword`, `Save` throws `PdfPinataException`. Set
  `UserPassword` too.
- **AES-128 at PDF 2.0** is deprecated as well. If you set a password and the document's `Version` is 20,
  the file is written with AES-256. If you set no password, it keeps AES-128. Here too, set
  `UserPassword` if the file has one and you opened it with the owner password.
- **If you set `DocumentSecurityLevel` yourself**, you get what you ask for: `None` removes the
  protection, `EncryptedAes256` writes AES-256, and the other two values mean RC4.

A document that was read from an **RC4-encrypted** file is not saved until you choose its security.
Before you save, do one of these:

- To keep the file protected, set `UserPassword` or `OwnerPassword`. The owner password you opened
  it with, and its permissions, are kept unless you set new ones. To keep the owner password and
  set no user password, set `DocumentSecurityLevel` to `Encrypted128Bit` instead.
- To remove the protection, set `DocumentSecurityLevel` to `None`, as above.

If you do not, `Save` throws `PdfPinataException` and `CanSave()` gives the reason. The file you
named is not changed.

`SaveIncremental` on a document opened with `PdfDocumentOpenMode.Append` is different. It appends a
revision with the file's own encryption, so it needs no choice. It ignores any password, permission
or security level you set, because the earlier revisions stay encrypted as they were. To change the
encryption, use `Save`.

PdfPinata does not help to open a document without its password.

## Things to know

- **A permission is a request, not a lock.** The flags travel inside the file, and a well-behaved
  reader honours them. A program that has the user password can ignore them. Only the encryption
  itself stops someone reading the content.
- **RC4 is a broken cipher.** A determined attacker can recover the content of an RC4-encrypted PDF.
  Treat it as a statement to honest readers, not as protection for sensitive data. For that,
  [use AES-256](#use-aes-256) and a password that cannot be guessed.
- **AES does not work in Blazor WebAssembly**, because .NET in the browser has none. A document encrypted
  with AES-128 or AES-256 does not open there, and none can be written. See [Blazor WebAssembly](../reference/blazor-webassembly.md#encrypted-documents).
- **PDF/A forbids encryption.** A document that claims a [PDF/A](./pdf-a.md) level and has a password
  will not save.
- **Saving rewrites the whole file.** If you open a signed document and save it again, with or
  without new passwords, its signatures break. See [Digital signatures](./digital-signatures.md).
- **The demo's passwords are public.** The Protect demo's PDF opens with the user password `open-me`.
  Its owner password is `owner-only`. Both are printed on its first page.

## See it in action

[The Protect demo](../demos.mdx#protect) writes an encrypted document with a mixed set of
permissions. It then reads a protected document back with each password and shows which open modes
each allows.

<details>
<summary>The full Protect demo</summary>

```csharp demo=Protect
```

</details>
