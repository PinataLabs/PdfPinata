# Spec: PDF 2.0 (ISO 32000-2), issue #735

What the library does for PDF 2.0, what was decided, and what is left out. The goal was two things. A
2.0 file opens and is saved without loss and without being downgraded. A caller who asks for 2.0 gets a
valid 2.0 file. A typed API for every new feature was not a goal.

| child | what | status |
|---|---|---|
| 1, #736 | This note, the PDF Association's example files, the deprecation list | done |
| 2, #737 | A UTF-8 text string is read. See "UTF-8 strings" | done |
| 3, #738 | What survives of a 2.0 file in each open mode, `Pdf20RoundTripTests` | done |
| 4, #739 | A PDF/UA-2 claim raises the version, and 2.0 tagging depends on the version | done |
| 5, #740 | `/ProcSet` and `/DigestMethod` left out, and the XMP packet written by default | done |
| 6, #741 | A document read as AES is saved as AES | done |
| 7, #742 | `EncryptedAes256`, AES-256 for a new password at 2.0, and SASLprep. See "AES-256" | done |
| 8, #743 | `/AF` on pages, XObjects, annotations and structure elements | done |
| 9, #744 | A page's own output intent, and both it and `/AF` kept on import | done |
| 10, #745 | The 2.0 structure types and namespaces. See "Structure types and namespaces" | done |
| 11, #746 | Structure destinations, and a PDF/UA-2 document that veraPDF passes | done, see [conformance-completeness.md](conformance-completeness.md) |
| 12, #747 | The `Pdf20` demo, and the PDF 2.0 page of the documentation site | done |
| #756 | A file whose offsets count from a header that is not at byte 0 | done |
| #757 | The annotation appearances and standard font metrics 2.0 requires | done |
| #784 | A PDF/UA-1 claim on a 2.0 file is refused. See "Structure types and namespaces" | done |
| #790 | The appearance of an annotation that shows nothing | done, but for the buttons that #797 is about |

ISO 32000-2 itself was not read for this note. "What 2.0 deprecates" names the sources used and what
they cannot show.

## What the library does today

| area | today | where |
|---|---|---|
| Header | `%PDF-2.0` is read and written, and `Version = 20` is accepted. A document read from a file has the later of its header's version and its catalog's `/Version`; under `Lazy`, the header's alone. AES-256 asked for by name, a page-level output intent, a PDF/UA-2 claim, a structure type only 2.0 defines and a namespace of the caller's own each raise a document to 2.0, and so does an imported page that has an output intent. | `PdfReader.ReadHeaderVersion`, `TakeCatalogVersion`; `PdfDocument.Version`; `PdfWriter.WriteFileHeader`; `PdfVersionRequirements` |
| Incremental save | A raised version goes in the catalog's `/Version`. | `PdfDocument.DeclareRaisedVersion` |
| Full save at a lower version | An entry in the catalog's `/Version` that is later than `Version` is written as `Version`. | `PdfDocument.Write` |
| Bytes before the header | The header is found in the first 1,024 bytes. The file opens in every mode, under `Strict` too, whether its offsets count from the header or from byte 0. An incremental save counts from the same byte as the file. "Bytes before the header" below has the rules. | `Parser.ReadTrailer`, `Lexer.CountFrom`, `PdfWriter.Origin` |
| Encryption, reading | RC4, AES-128 and AES-256 (`/R` 5 and 6). `/Perms` is not checked. An AES-256 password is tried prepared with SASLprep, and then as it was given. | `EncryptorFactory`, `AESEncryptor`, `SaslPrep` |
| Encryption, writing | A full save writes RC4, 40 or 128 bits, or AES-256 at `/R` 6. At 2.0 it writes AES-256 alone for a new password. A file read as AES keeps its cipher, and so does every incremental save. See "AES-256". | `PdfStandardSecurityHandler.PrepareEncryption` |
| Strings | UTF-16, with either byte order mark, and UTF-8 (`EF BB BF`) are read. UTF-16BE is written, except that a string read as UTF-8 and not changed keeps its bytes. See [UTF-8 strings](#utf-8-strings). | `CharacterScanning.TryDecodeUtf8`, `Lexer.DecodeLiteralString`, `PdfString` |
| Metadata | Info is always written. An XMP packet is written for a conformance claim, for `AutoGenerate`, and by a full save of a 2.0 document that has none. | `PdfDocument.PrepareForSave`, `PdfConformanceWriter` |
| `/ProcSet` | On every resource dictionary the library creates, below 2.0. | `PdfResources` |
| Tagging | A tagged document at `Version >= 20` has the 2.0 namespace and `/FENote`, claim or no claim. A type only 2.0 defines raises the document to 2.0. A caller can add namespaces with role maps. A page destination has a structure destination beside it where there is tagged content to name. | `PdfStructureBuilder`, `PdfStructureNamespace`, `PdfStructureDestinations` |
| Associated files | `/AF` on the catalog, a page, a form or image XObject, an annotation and a structure element, at any version. `Add` raises the version to 1.7, and `Embed` and `Associate` raise nothing. | `PdfAttachments`, `PdfAFRelationship` |
| Output intents | `PdfPage.OutputIntent` gives a page its own and reads it back, and rendering uses it. Assigned to several pages, one `PdfOutputIntent` is written once. The document's is written for a PDF/A claim alone. | `PdfOutputIntent`, `RenderColorCache`, `PdfConformanceWriter.AttachOutputIntent` |
| Page import | A page's `/OutputIntents` and `/AF` come along, and what several pages of one source share is written once. `DeduplicateResources` also merges equal profiles of pages from different sources. | `PdfPages.ImportExternalPage`, `PdfResourceDeduplicator` |
| Required at 2.0 | An annotation made here gets the `/AP` it lacks, and a standard 14 font its metrics. "Required at 2.0" below has the exceptions. | `RequiredAppearances`, `StandardFontMetrics` |
| Conformance | PDF/UA-2 can be claimed, and `pdfua-2` in the veraPDF corpus passes. A PDF/UA-1 or PDF/A claim is refused on a file that would be 2.0. | [conformance-completeness.md](conformance-completeness.md) |

## Decisions

1. **2.0 is opt-in.** A new document keeps today's default version, a document that is read keeps its
   own, and existing output stays byte-identical. A file may be on its way to a reader or a print
   workflow that expects 1.x, and an upgrade of the library is no reason to change it.
2. **`document.Version = 20` is the switch.** Every 2.0 write behaviour depends on `Version >= 20`.
   A second option could disagree with the header.
3. **A 2.0-only feature used by name raises the version to 2.0**, through `PdfVersionRequirements`, as
   `/UserUnit` raises it to 1.6: the AES-256 level, a page-level output intent, a 2.0 structure type, a
   structure namespace and a PDF/UA-2 claim. `/AF` does not, because PDF/A-3 allows it at 1.7. Nothing a file came with raises
   the version: a 1.7 file read with AES-256 keeps its 1.7 header, because the caller asked for nothing.
   An imported page is different, because it changes the document it is added to: one with an output
   intent of its own raises that document to 2.0.
4. **At 2.0, a deprecated construct the writer adds on its own is left out, and one the caller asks for
   by name is refused** with an `InvalidOperationException` that names the version and the construct. The
   first costs the caller nothing. The second cannot be dropped quietly, because the caller would believe
   it had been done; RC4 is the case that matters.
5. **Info is still written in full at 2.0, with the XMP packet beside it by default.** Deprecated is not
   forbidden, and a reader older than 2.0 shows no title without Info.
6. **2.0 content with no typed class passes through.** Document parts, rich media and the like stay plain
   dictionaries across open, modify and save, with no warning. A dictionary nobody touched is written
   back as it was read, which is all that a round trip needs.
7. **A UTF-8 text string is read at any version, and UTF-16BE is still what is written.** The `EF BB BF`
   mark says what the string is whatever the header says, and 2.0 still allows UTF-16BE, which every
   reader understands.
8. **Every child works on the netstandard2.1 leg.** Unity has no other build to fall back on.
9. **Page rendering is not part of this**, because it changes nothing that is written.
   [page-rendering-interpreter.md](page-rendering-interpreter.md) says what it does: a fill and a stroke
   of one operator are one object (#678), and a CMYK blending space is not used (#494). It does not read
   `/UseBlackPtComp`.

## Structure types and namespaces

**Which types only 2.0 defines** comes from the two lists veraPDF holds,
`PDF_1_7_STANDARD_ROLE_TYPES` and `PDF_2_0_STANDARD_ROLE_TYPES` in `TaggedPDFHelper` of
[veraPDF-parser](https://github.com/veraPDF/veraPDF-parser), at commit
`d9271b2e84fabf5b84eca4e57182377e6b179984`. The Arlington model describes the namespace dictionary
and `/RoleMapNS` and lists no structure types, and ISO 32000-2 14.8.4 was not read. In 2.0 and not in
the default namespace: `DocumentFragment`, `Aside`, `Title`, `FENote`, `Sub`, `Em`, `Strong`,
`Artifact` and a heading of level 7 or more.

- **A tag is a name, and the namespace belongs to the element.** Text extraction compares the tags of
  a content stream, which have no namespace, so a `PdfTag` that carried one could not be compared.
- **A type only 2.0 defines takes the 2.0 namespace at save**, and raises the version first of all in
  `PdfDocument.SettlePdf20`. `/NS` is not inherited, so each such element has its own.
- **A name the root's role map explains is the caller's type**, whether mapped before or after the
  element: no `/NS`, no version raise. Anyone could write `/Title` as their own before 2.0 did.
- **Every save works the tree out again.** It first takes back what the last save added on its own: the
  `/NS` of each element it placed, and `/FENote` where the caller wrote `/Note`. So `Version = 17` after
  a save at 2.0 writes a 1.7 tree.
- **What the caller named is kept, and raises the version at every save**: a 2.0 type, or a namespace from
  `AddNamespace` or given to an element, which adds it. Setting `Version` back to 17 does not remove either.
- **A PDF/UA-1 or PDF/A claim beside either is refused** by `PlacePdf20Types`, before the version is
  raised. veraPDF fails a PDF/UA-1 file whose type only a namespace's role map explains (clause 7.1).
- **A PDF/UA-1 claim on any file that would be 2.0 is refused** by `PdfConformanceWriter.SettlePdf20`,
  whatever made it 2.0, before the save changes anything. veraPDF fails such a file for its header
  (clause 6.1), and for `/FENote` where it has a note (clause 7.1). An incremental save is held to the
  later of `Version` and the version the file declares, because it cannot lower that one. Only
  `Options.UAConformance` is checked: a claim in the XMP packet of a file that was read is kept and not
  held to anything, as a PDF/A one is.
- **A caller's namespace wins.** A `Title` or a `Note` in it is the caller's type of that name: it keeps
  that namespace, and a `Note` is not retagged as `FENote`. `PdfUaValidator` reads it as the type the
  namespace's role map gives.
- **A role map value** that only 2.0 defines is written with the 2.0 namespace beside it. Any other is
  a bare name, which is a type of the default namespace.
- **PinataLayout writes none of the new types** and stops at `H6`.

Left out: a role map from one namespace of the caller's to another, and `/Schema`.

## What 2.0 deprecates

**Sources.** The list was derived from the PDF Association's
[Arlington PDF Model](https://github.com/pdf-association/arlington-pdf-model), at commit
`45b24c5b3a5cb201ae19064dad39432996fd523d`. It is a machine-readable form of the tables of ISO
32000-2:2020, and it includes resolved errata. Each key has a `DeprecatedIn` column, and a deprecated value is
marked `fn:Deprecated`. This prints the 462 rows that were sorted into the tables below:

```bash
awk -F'\t' 'FNR>1 && ($4 || /fn:Deprecated/) {print FILENAME, $1, $4}' tsv/latest/*.tsv
```

Use `tsv/latest`. The per-version folder `tsv/2.0` leaves out some removed keys, all of Web Capture's
among them. The [errata](https://github.com/pdf-association/pdf-issues/issues) settled the cases named
below.

**What this cannot show.** The model covers dictionaries, arrays and streams. It does not
cover content stream operators, lexical rules or FDF, and it cannot show a deprecation the standard states only in
prose. It marks a removed feature and a deprecated one alike. The one prose-only item found is
secondhand, so check it in the standard before anyone relies on it: 2.0 is reported to deprecate
restricting extraction for assistive technology, permission bit 10
(`PdfSecuritySettings.PermitAccessibilityExtractContent`).

**How the writer was checked.** By reading the code, and by scanning the object syntax of 54 files it
wrote for #736, the 42 demos `SampleApp` had then and the 12 documents of `ConformanceCorpus`, for the
names below.

### Written by the library on its own

| construct | when | at 2.0 |
|---|---|---|
| `/ProcSet` in a resource dictionary | Below 2.0, always. `PdfResources` constructor. In all 54 files. | Left out |
| `/DigestMethod` in a signature reference, `/DocMDP` or `/FieldMDP` | Below 2.0, when the caller certifies a document or locks fields. The caller asks for that, not for the key. `PdfSigner.Certify` and `Lock`. | Left out. Erratum 117 made the key optional and deprecated in [Table 256](https://pdf-issues.pdfa.org/32000-2-2020/clause12.html), which covers every signature reference. The model marks it on the `/DocMDP` one alone. |
| `/Producer` and `/Creator` in Info | Always. `PdfDocument.StampCreatorAndProducer`. Every Info entry but `/CreationDate` and `/ModDate` is deprecated. | Kept, decision 5 |
| `/CIDSet` in a font descriptor | Under a PDF/A-1 claim, which requires it. `PdfCIDFont.PrepareForSave`. | Never met: PDF/A-1 refuses a version above 1.4 |

**The version is asked when an entry is written**, not when its dictionary is made, because
`Version = 20` can come after the pages are drawn and a save can raise it. `PdfResources` knows its own
`/ProcSet` by type: one read from a file, an imported page's included, is a plain array and is written
back.

**The default packet belongs to one save.** `PdfDocument.Save` and `Close` add it after everything else
is prepared, and the next save takes it out before it starts. So the packet always agrees with Info, a
second save does not take it for one the document came with, and lowering the version removes it. Info is
not changed to suit it, as it is for a conformance claim: a character XML cannot write stays in Info and
is missing from the packet. An Info entry of the wrong type is left out of the packet.

**`SaveIncremental` adds no default packet**, for any document and at any version. A revision holds what
the caller changed, and a packet changes the catalog and adds an object, which is more than a certified
document may allow. A 2.0 document this library built has its packet before it is signed, because it is
saved first. To put a packet in a revision, set `AutoGenerate`. Nor does a revision rewrite an object
only to drop something from it.

### Written only when the caller asks

| construct | asked for by |
|---|---|
| RC4: `/V` 1 and 2, `/R` 2 and 3, and the encryption dictionary's `/Length` | `DocumentSecurityLevel`, or a user or owner password, which turns encryption on below 2.0. Refused at 2.0, decision 4. `/Length` is written at `/V` 5 as well: see "AES-256". |
| `/Title`, `/Author`, `/Subject`, `/Keywords` and custom entries in Info | `PdfDocument.Info`. Kept, decision 5. |
| `/NeedAppearances` | `PdfAcroForm.NeedAppearances` |
| The names `/adbe.pkcs7.sha1`, `/SHA1` and the like in a signature field's seed value | `PdfSignatureSeedValue.SubFilters` and `DigestMethods`, which take any name |
| Anything else | The caller writes the key through `Elements` |

Only `/V` 5 with `/R` 6 and `/AESV3` is not deprecated, so AES-128 and `/R` 5 are. The
`/Length` of a crypt filter is both deprecated and, for `/AESV3`, required to be 32. Erratum 785 is open
on that contradiction.

### Never written

- **Forms:** `/XFA`, `/NeedsRendering`, `/AlternatePresentations`.
- **Annotations and actions:** movie, sound and trap network annotations; movie and sound actions; the
  `/Win`, `/Mac` and `/Unix` entries of a launch action.
- **Fonts and XObjects:** `/CharSet`, `/Name` on a font, form or image, `/OPI`, `/ID` on an image,
  PostScript XObjects.
- **Graphics state:** `/TR`, `/TR2`, an array for `/BM`, the blend mode `/Compatible`. (`/TR` in a soft
  mask is a different key, and is not deprecated.)
- **Document level:** `/SpiderInfo` and the rest of Web Capture, slide shows, usage rights (`/UR3`),
  `/ViewArea`, `/ViewClip`, `/PrintArea` and `/PrintClip`. `PdfViewerPreferences` has key names for the
  last four and no property.
- **Structure:** `/Suspects` in `/MarkInfo`, `/R` on an element and revision numbers in class arrays.
- **Files and signatures:** `/DOS`, `/Mac` and `/Unix` in a file specification, `/Mac` in an embedded
  file's parameters, the sub-filter `/adbe.pkcs7.sha1`, `/DigestValue` and `/DigestLocation`.
- **Streams:** `/F`, `/FFilter` and `/FDecodeParms` on a cross-reference stream.

Any of these in a file that is opened and saved is kept, because what a file came with is not the library's to drop.

**Structure types are not deprecated.** `/TOC`, `/TOCI`, `/Reference` and `/Note` are missing from the
2.0 namespace and remain in the 1.7 namespace, which is the default at 2.0 as well. Erratum 62 says so.
PinataLayout's `/Reference` and `/Note` are valid as they are.

### Required at 2.0

The model also marks what 2.0 makes required. Two of these the library leaves out below 2.0, because
earlier versions allow it, and a save at 2.0 writes them (#757). Both are done in `PdfDocument.PrepareForSave`, after
everything that can raise the version and before unreachable objects are dropped: each needs an indirect
object, so neither can wait until the entry is written. A later save below 2.0 takes them away again,
except an `/AP` the caller has since added an `/R` or a `/D` to.

- **An annotation needs an `/AP`** unless it is a popup or link or its rectangle is empty.
  `RequiredAppearances` draws one for a `PdfTextAnnotation`, `PdfRubberStampAnnotation` or
  `PdfFileAttachmentAnnotation` that has none. The icons are this library's own (`AnnotationIcons`), and
  a stamp's words are drawn as lines, because a save must not need a font resolver. An icon is fitted
  into the top left of the rectangle and a stamp fills it. A name that is not a standard one gives a
  note or an attachment its default icon, and a stamp a frame with no words. The next save draws the
  icon again if its name, colour, opacity or size has changed.
- **An annotation that shows nothing needs an `/AP` too** (#790), and gets one that paints nothing. That is
  an annotation that draws itself and was asked for nothing, such as a square with no border and no fill,
  and the widget of a text or choice field with no value, of a signature field, or of a push button. A
  viewer shows an appearance and not the box it would build from `/MK`, so a widget whose `/MK` names a
  background or a border has that box drawn. Without it the box goes from Ghostscript and PDFium alike. A
  text or choice field also has its empty `/Tx BMC EMC`. PDFium shows the same box before and after, and
  still lets the field be filled in. What it stops showing is the arrow it draws on an empty combo box.
- **A standard 14 font needs `/FirstChar`, `/LastChar`, `/Widths` and `/FontDescriptor`.**
  `StandardFontMetrics` writes them for a font `PdfAcroForm.AddStandardFont` made, from the AFM values
  in `Core14Metrics`, with the widths of the codes its `/Encoding` gives. Widths or a
  descriptor the caller supplied is left alone, and the other is added. Another name for one of the 14, such as Arial, gets the metrics of that
  font. Any other `/BaseFont` has no published metrics and gets none.

**These are still saved without an `/AP` at 2.0**, because a viewer draws them itself and would stop if
they had one that says less. Whether the library should draw the first two itself is undecided, #797:

- a push button whose `/MK` has a caption or an icon. Drawing a caption needs a font, and fonts are
  subset before this runs.
- a check box or a radio button the caller drew nothing for. Its `/AP` has to hold an appearance for each
  state, with a mark in the "on" one, and with a single empty appearance PDFium no longer lets it be ticked.
- a field whose value was not drawn because there was no font resolver
- a `PdfGenericAnnotation`. It is the caller's dictionary, and the library cannot know what it should look
  like. `SetAppearance` gives it one.

**What a file came with is left alone.** An annotation or a font read from a file without these is written
back without them, even where the caller raises the version to 2.0, as a `/ProcSet` in a file is kept.
The exception is an annotation whose appearance the library took away after a change, such as a field
whose value was cleared, merged with its widget or not.

## The example files

Seven files from
[pdf-association/pdf20examples](https://github.com/pdf-association/pdf20examples), in
`src/PdfPinata.Test/Assets/Pdf20Examples`, whose `NOTICE.md` has the commit and the licence. They are
checked in byte for byte, and `.gitattributes` marks `*.pdf` binary; left to guess, git takes two of
them for text. `Pdf20ExampleFilesTests` opens each one.

| file | 2.0 is said in | pages | what it has |
|---|---|---|---|
| `Simple PDF 2.0 file.pdf` | header | 1 | Text and paths, and an XMP packet |
| `PDF 2.0 UTF-8 string and annotation.pdf` | header | 1 | A highlight whose `/Contents` is Thai in UTF-8 |
| `pdf20-utf8-test.pdf` | header | 1 | UTF-8 in outlines, layer names, alternate text and Info. The only file with Info. |
| `PDF 2.0 image with BPC.pdf` | header | 1 | `/UseBlackPtComp`, and two CalRGB spaces |
| `PDF 2.0 with page level output intent.pdf` | header | 2 | An output intent on the catalog and a different one on page 1 |
| `PDF 2.0 via incremental save.pdf` | catalog `/Version /2.0` | 1 | The header says 1.7. An incremental save raised it. |
| `PDF 2.0 with offset start.pdf` | header, at byte 656 | 1 | Commentary before the header |

All seven open under `Strict`. `PDF 2.0 with offset start.pdf` counts its offsets from the header: its
`startxref` says 4248, and the table is at byte 4904, which is 656 more.

The repository's README describes an eighth file, updated to 2.0 by an incremental save *and* with data
before its header. The repository does not have it. The incremental file it does have starts at byte 0.

## Bytes before the header

Files are written both ways: with offsets that count from the `%PDF-` header, and with offsets that
count from byte 0 of the file. `Parser.ReadTrailer` decides by what the file holds. Only when the first
`%PDF-` is past byte 0, it looks where `startxref` points, counted from byte 0. If a cross-reference
table or stream is there, nothing changes. If there is none, and one is there counted from the header,
it calls `Lexer.CountFrom`. Any other object at either place does not count as a section.

From then on the lexer reads through a view of the file that begins at the header
(`StreamFromOrigin`), so an offset in the file is a position in that view. `/Prev`, `/XRefStm`, table
entries, cross-reference stream entries, lazy reading and the rebuild scan need no change of their own.

- **An incremental save counts from the same byte.** `PdfWriter.Origin` takes the origin off every
  position it gives, so the new `startxref`, `/Prev` and entries agree with the old ones.
- **A signature's `/ByteRange` counts from byte 0 of the file in both kinds.** It names the bytes that
  were hashed, so the bytes before the header are signed with the rest. A file that gets such bytes
  after it was signed opens, and its signature does not verify.
- **One file, one origin.** A file updated by a program that counted from the other byte has two. Its
  newest section decides, and the older one does not read.
- **Only the first `%PDF-` is looked at.** Where the bytes in front have a `%PDF-` of their own,
  the file is rebuilt under `Moderate`, as before.

**Ghostscript counts from byte 0 alone.** It repairs a file that counts from the header, by a scan that
does not find a catalog in an object stream. So it reads such a file when its catalog is an object of
its own, before and after an incremental save, and refuses one with a packed catalog, also before any
save. `qpdf --check` reads all of them. Seen with Ghostscript 10.08.0 and qpdf 12.4.2.

`OffsetsFromTheHeaderTests` has the tests.

## Left out

| what | why |
|---|---|
| Black point compensation (`/UseBlackPtComp`) and halftone origin (`/HTO`) | Both are instructions to a device. They pass through. Page rendering does not read the first: see decision 9. |
| `/ca`, `/BM` and `/Lang` on an annotation | The annotations this library draws put opacity and blending in their appearance, which older readers honour too. `Elements` can set all three. |
| The unencrypted wrapper document | A delivery convention for an encryption scheme a reader may not have. This library writes the standard handler alone, which needs no wrapper. |
| Document parts, rich media, 3D, projection annotations, geospatial, CxF, `/Requirements` | Each is a feature of its own, and a round trip needs none of them typed. They pass through, decision 6. |
| The ISO/TS 32004 integrity entry (`/AuthCode`) | An extension in a separate specification, not part of ISO 32000-2. |
| Writing UTF-8 strings | UTF-16BE says the same and every reader understands it, decision 7. |
| An AES-128 level for new documents | 2.0 deprecates it, and `EncryptedAes256` is there instead. |
| Validating `/Perms` on read | It would detect a changed `/P`. A reader that holds the file key can ignore `/P` anyway, and refusing such a file would lose documents that open today. |
| Refusing an unknown `1.x` or `2.x` header, and the catalog's version under `Lazy` | Both stay as they are. The first is tolerance. The second would read an object, and a lazy open reads none. |

Tracked elsewhere: PDF/A-4 is #748, and document timestamps, PAdES B-LTA and `/VRI` are #749. PDF/X is
not a 2.0 gap, because the library claims no part of it.

## AES-256

**What decides the cipher is read at the save**, because the version can be set after the password.

| the document | a password, no level named | `Encrypted40Bit` or `Encrypted128Bit` by name | `EncryptedAes256` by name |
|---|---|---|---|
| below 2.0 | RC4, 128 bits, as before | RC4 | AES-256, and the save raises the version to 2.0 |
| at 2.0 | AES-256 | refused, `InvalidOperationException` | AES-256 |
| read as AES, below 2.0 | the cipher it was read with | RC4 | AES-256 |
| read as AES, at 2.0 | AES-256 | refused | AES-256 |

`DocumentSecurityLevel` answers what would be written. A file read as AES and given neither a password nor
a level keeps its entries, AES-128 and `/R` 5 included, at any version: nobody asked for a new cipher.
Writing one at `/R` 6 needs its user password, and a save that does not know it is refused. Up to `/R` 4
`/O` gives that password away, but padded, and what was typed cannot be told for certain.

**The version is raised after everything that can refuse a PDF/A claim**, so a refused save leaves it
alone. An incremental save keeps the encryption of the file whatever the level says, and raises nothing.

**`/Length 256` is in the dictionary**, though 2.0 deprecates the entry and it says nothing at `/V` 5. qpdf
12.4.2 reports every file without it: "operation for integer attempted on object of type null".

**A password is prepared with SASLprep** (RFC 4013) and cut to 127 bytes of UTF-8.

- **Writing** takes RFC 3454's rule for stored strings, which refuses a character Unicode 3.2 does not have, most
  emoji among them. What is refused is refused when the document is saved, and the message names the
  property and nothing of the password. One that is left empty, such as a lone soft hyphen, is refused
  too, because an empty user password opens the document for anybody.
- **Reading** tries the prepared password and then the bytes as they were given, at `/R` 5 and 6, as user
  and as owner each. So a file whose writer left SASLprep out still opens, and a character SASLprep refuses
  is no error. qpdf 12.4.2 is such a writer.
- **A password the document was opened with, and that is kept, keeps the bytes that opened it.** Its owner
  goes on using it with the program that wrote it.
- U+200B is both a space (table C.1.2) and mapped to nothing (B.1). It is made a space, because RFC 4013
  names that table first. libidn and PDFBox do the same.

**The normalization is the library's own, at Unicode 3.2.** `string.Normalize` cannot be relied on. .NET
[documents](https://github.com/dotnet/runtime/blob/main/docs/design/features/globalization-invariant-mode.md#string-normalization)
that under `InvariantGlobalization` it answers every string as it stands, and that was checked on
.NET 10: U+2168 stays U+2168, and `IsNormalized` says true. The password would then be written wrongly
and nothing would say so. In the browser form KC is marked unsupported, though there is no AES there
either. Unity's runtime was not run. The tables of `SaslPrepTables.g.cs` come from
`tools/SaslPrepTableGenerator` and **do not move on a Unicode bump**, because RFC 3454 fixes the version.

## UTF-8 strings

A string that opens `EF BB BF` is read as UTF-8, literal or hex, at any version, and after decryption in
an encrypted file.

- **What was read is written back.** The mark does not say that a string is text: a palette, a digest or
  an `/ID` can open with it by chance, and the reader cannot tell. So a string read as UTF-8 remembers
  it (`PdfStringFlags.Utf8Mark`), is written as the bytes it was read from, and becomes UTF-16BE when it
  is given a new value. UTF-16LE was already treated so. Code that wants the bytes asks
  `PdfItemValues.TryGetBytes`, never `Value`: the encryption entries, `/ID`, a signature's `/Contents`, a
  seed value's certificates and Indexed palettes all do.
- **Invalid UTF-8 after the mark is not decoded.** The string stays its bytes, one character each, mark
  included. Replacement characters would lose the bytes, and refusing would lose the file.
- **The content lexer does not decode it.** An operand that opens with these bytes is character codes for
  `Tj`, and decoded it would be written back as UTF-16. The one text string of a content stream that the
  library reads, `/ActualText` in an inline property list, is decoded by its reader,
  `InlineMarkedContentProperties`.

## How a child is proved

veraPDF has no profile for plain PDF 2.0. So the library reopens its own output and reads back what was
written, Ghostscript rasterizes it, and the example files read correctly. Where veraPDF has a profile,
PDF/UA-2 or PDF/A-3, `./verapdf-check.ps1` has to pass as well.
