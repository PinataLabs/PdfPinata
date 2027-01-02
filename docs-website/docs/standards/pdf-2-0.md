---
title: PDF 2.0
description: Ask for PDF 2.0 (ISO 32000-2), see what PdfPinata writes differently at that version, and give a page its own output intent and files.
demos: [Pdf20]
---

PDF 2.0 (ISO 32000-2) is the current version of the PDF standard. PdfPinata reads PDF 2.0 files and
writes them. It does not write one unless you ask: a new document is PDF 1.4, and a document that you
open keeps the version it came with. Everything on this page is in the core `PdfPinata` package.

Use PDF 2.0 when a rule or a reader asks for it, or when you need one of the features below. Current
readers open PDF 2.0 files. An old one may not.

## Ask for PDF 2.0

Set `PdfDocument.Version` to 20:

```csharp demo=Pdf20 snippet=version
```

You can set it at any time before you save. There is no other option to set. Everything that
PdfPinata writes differently for PDF 2.0 depends on this number.

Some features exist only in PDF 2.0. If you use one of them, the document becomes PDF 2.0 and you do not
have to set the version:

- the encryption level `EncryptedAes256`
- an output intent on a page, also on a page that you import
- a structure type that only PDF 2.0 defines, or a structure namespace of your own
- a PDF/UA-2 claim

If you set `Version` back to 17 and the document still uses one of these, the next save makes it PDF 2.0
again.

## What changes in the file

| At PDF 2.0 | See |
|---|---|
| A password means AES-256. RC4 is refused. | [Encryption](./encryption.md#use-aes-256) |
| `Save` writes an XMP metadata packet if the document has none. The title, author and other entries of `Info` are still written too. | [Document properties](../interactive/navigation-and-viewer-preferences.md#document-information) |
| A tagged document uses the PDF 2.0 structure namespace. A footnote is tagged `/FENote` and not `/Note`. Links and bookmarks inside the document also name the structure element they go to. | [Accessibility](./accessibility.md#pdf-20-structure-types-and-namespaces) |
| An annotation or an empty form field that you add without a drawing gets one. | [Annotations](../interactive/annotations.md#notes) |
| A standard font added to a form with `AddStandardFont` has its widths and descriptor. | |
| `/ProcSet`, and the `/DigestMethod` of a signature that certifies or locks fields, are left out, because PDF 2.0 deprecates them. | |

PdfPinata refuses two kinds of claim on a PDF 2.0 document. [PDF/A](./pdf-a.md)-1, 2 and 3 and
[PDF/UA-1](./accessibility.md) are defined on older versions, so `Save` throws
`InvalidOperationException`. PDF/UA-2 is the accessibility claim for PDF 2.0.

## Encrypt with AES-256

At PDF 2.0, set the passwords and nothing else:

```csharp demo=Pdf20 snippet=encrypt
```

Below PDF 2.0, the same two lines give 128-bit RC4, unless you name `EncryptedAes256`.
[Encryption](./encryption.md) has the rest, such as which passwords are refused.

## Use the new structure types

`PdfTag.Title` tags the title of the document, which PDF 1.7 could only call a heading. In these
examples, `gfx` is the `XGraphics` of a page and `root` is the document's `/Document` element:

```csharp demo=Pdf20 snippet=structure
```

`PdfTag.Aside` holds content beside the main text:

```csharp demo=Pdf20 snippet=aside
```

[Accessibility](./accessibility.md#pdf-20-structure-types-and-namespaces) lists the other new types and
shows how to add a namespace of your own.

## Give a page an output intent

An output intent holds an ICC colour profile and says what colours mean. Before PDF 2.0, one output
intent served the whole document. Now a page can have its own, for example when one page of a report was
made for a press:

```csharp demo=Pdf20 snippet=output-intent
```

- Give the same `PdfOutputIntent` to several pages, and its profile is written once.
- To remove it, set `OutputIntent` to `null`.
- A page that you import keeps its output intent, and raises your document to PDF 2.0.

PdfPinata does not check that the colours on the page suit the profile.

## Associate a file with a page

`Attachments.Add` attaches a file to the whole document. A file can also belong to one part of it, such
as the data behind a chart. Embed the file, then associate it with the part. Here `figures` is the
list of months and orders that the chart was drawn from, and `second` is the page with the chart:

```csharp demo=Pdf20 snippet=associate
```

The part can be a page, an annotation, a structure element, an `XImage` or an `XForm`.
`PdfAFRelationship` says what the file is to that part: `Source`, `Data`, `Alternative`, `Supplement` and
so on. `Associate` does not add the file to the document's own list of attachments.

This does not raise the version, because PDF/A-3 uses it at PDF 1.7.

## Read a PDF 2.0 file

Open it as you open any PDF. This reads the page's output intent and files back. Here `buffer` is a
stream that holds the file, `ReaderPassword` is its user password, and `found` is a list of strings:

```csharp demo=Pdf20 snippet=read-back
```

Content that PdfPinata has no class for, such as document parts, rich media and 3D, is kept when you
open a document and save it. You can reach it as [PDF objects](../existing-pdfs/pdf-objects.md).
Nothing is taken out of a file because PDF 2.0 deprecates it.

`SaveIncremental` can raise the version of a file, and cannot lower it.

## What is not covered

- **PDF/A-4**, the part of PDF/A for PDF 2.0. You cannot claim it.
- **Document timestamps.** [Signatures](./digital-signatures.md) can have a timestamp of their own.
- **An API for every new feature.** Document parts, rich media, 3D, geospatial data, black point
  compensation and halftone origins have no class of their own. Set them through `Elements`.
- **Some annotations without a drawing.** PDF 2.0 requires a drawing for these too, and PdfPinata does
  not write it: a push button with a caption, a check box or a radio button that you drew nothing for, and
  a `PdfGenericAnnotation`. Use `SetAppearance` to give a generic annotation one.
- **AES in Blazor WebAssembly**, because .NET in the browser has none. So a PDF 2.0 document cannot have
  a password there. See [Blazor WebAssembly](../reference/blazor-webassembly.md#encrypted-documents).

There is no validator profile for PDF 2.0 itself. [veraPDF](https://verapdf.org) checks a PDF/UA-2 claim,
and PdfPinata's own build runs it on such a document.

## See it in action

[The Pdf20 demo](../demos.mdx#pdf20) writes the document that the examples on this page come from. It
opens with the password `pdf-2.0`.

<details>
<summary>The full Pdf20 demo</summary>

```csharp demo=Pdf20
```

</details>
