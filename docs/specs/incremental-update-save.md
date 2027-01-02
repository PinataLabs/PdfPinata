# Proposal — saving a document as an incremental update

What appending to a PDF instead of rewriting it covers, and what it deliberately leaves out.
Gap **G6** of the competitive gap analysis.

| item | what | status |
|---|---|---|
| 1 | `PdfDocument.SaveIncremental(Stream)` | done |
| 2 | Dirty tracking on `PdfObject` | done |
| 3 | ~~`PdfReader.Open` retains the source bytes in `Modify` mode~~ — a new `Append` mode | done |
| 4 | A new xref section with `/Prev`, and a trailer keeping `/ID[0]` | done |

Covered by `src/PdfPinata.Test/IO/IncrementalUpdateTests.cs`.

## The proposal was wrong about the open mode, and it matters

It said the document "must have been opened `PdfDocumentOpenMode.Modify`". **`Modify` is precisely
the mode that cannot work.** Opening that way ends with

```csharp
document._irefTable.Compact();
document._irefTable.Renumber();     // ← every object renumbered from 1
```

and an incremental update shadows an object by writing a new definition *under the same number*. A
document whose numbers have been reassigned can no longer be appended to at all — every appended
definition would shadow the wrong object, and the result opens and is quietly, thoroughly wrong.

Hence `PdfDocumentOpenMode.Append`: reads like `Modify`, but neither compacts nor renumbers, and
keeps the bytes. `PdfDocument.PrepareForSave` renumbers too, and is guarded the same way.

Compacting is skipped for its own reason, not merely as a bystander: an object unreachable from the
catalog is still *in the file being appended to*, so dropping it from the table would not remove it
from the document — it would only lose track of a number that remains taken.

## Two latent defects this surfaced

Both were pre-existing, and both were reachable only because nothing had ever written a PDF without
first writing its header.

**`PdfPages.PrepareForSave` read the `_pagesArray` field instead of the `PagesArray` property.** The
field is filled in lazily by the property, and every existing path happened to touch the property
first. An incremental save does not, and got a `NullReferenceException`.

**`PdfWriter.WriteEof` seeks backwards to patch its header comments.** In verbose layout — *the
default in a debug build* — it rewinds to `_commentPosition` and overwrites the creation date, the
elapsed time and the file size in place. A writer that never wrote a header has no such position,
and `_commentPosition` defaulted to 0, so an incremental save scribbled the comment block over the
first two hundred bytes of somebody else's document. It now defaults to -1 and the patching is
skipped. Note where this would have been found and where it would not: broken in development, fine
in release.

*Since removed.* Nothing in the library selected the verbose layout any more, so the header
comments, the patching and `PdfWriterLayout.Verbose` itself were deleted, and `WriteEof` no longer
seeks anywhere.

## A revision after a cross-reference stream is indexed by one (#55)

When the file's last revision is indexed by a cross-reference stream, the document's trailer is that
stream, read back in as a `PdfCrossReferenceStream`. The appended revision used to be written the
classic way regardless — `trailer`, then `_trailer.WriteObject` — which put the old stream there,
`7 0 obj` and all, and nothing could read the result. Every test fixture was classic, so nothing saw it.

`SaveIncremental` now asks which the trailer is. A classic trailer gets a classic section, as before.
A stream gets `PdfCrossReferenceStreamWriter.WriteIncrementalSection`: a new cross-reference stream
numbered one past the highest number the file accounts for (see below), with `/Index` naming the
runs the changed objects fall into, `/Prev` naming the previous stream, and `/Root`, `/Info`, `/ID`
and `/Encrypt` carried over. Three choices in it:

- **The new stream is not added to the object table**, just as the classic path adds nothing, so a
  second `SaveIncremental` from the same document still appends to the same original.
  A full save does add its object streams and its cross-reference stream, to number them, and takes
  them out again when the file is written. It also replaces a trailer that is a cross-reference stream
  with a classic one, so which kind indexes the original is kept when the document is opened
  (`_originalCrossReferenceStream`) and not asked of the trailer. And it takes out the `/Prev` a
  revision left on the trailer, which names an offset in the original (#774).
  The object streams and cross-reference streams of the original are passed over as a full save
  writes, and stay in the table (`PdfDocument.ReferencesForFullSave`, #779): an object stream holds
  the original text of every object in it, and the numbers are still taken in the file the next
  revision is appended to. They are known by `/Type`, not by class, because the reader makes a
  `PdfObjectStream` of whatever now has the number an old entry names. Any other object that nothing
  refers to is still written.
- **The changed objects stand on their own** (type 1 entries) rather than going into an object stream.
  A revision is usually a handful of objects, where packing saves little.
- **A classic section after a stream is not written**, though ISO 32000-1 does not forbid it: this is
  the convention this note set out from — a file is updated in the form it was written in.

`IncrementalUpdateOfCrossReferenceStreamTests` covers it, and `FullSaveAfterIncrementalTests` the two
kinds of save made from one document.

## An encrypted document is appended to with the keys it already has (#412)

`SaveIncremental` on an encrypted document used to throw a `NullReferenceException` from the
security handler, classic or stream alike, with either password: the handler had only ever been
prepared for writing by `PrepareEncryption`, which a full save calls and which makes *new* keys. An
appended revision cannot have new keys. The revisions before it stay encrypted under the old ones,
and a file has one encryption dictionary and one first identifier (ISO 32000-1 7.5.6).

So opening for `Append` takes a copy of the handler (`PdfStandardSecurityHandler.CopyForAppending`),
and `SaveIncremental` encrypts with that, whatever a full save has made of the document's own handler
since. The copy has what the reader decrypted with: the same file key, the same crypt filters for
strings (`/StrF`) and streams (`/StmF`), `/Identity` left plain, a metadata stream left plain
under `/EncryptMetadata false`. RC4 at revisions 2 to 4, AES-128 (`/AESV2`) and AES-256 (`/AESV3`,
revisions 5 and 6) are all written. The encryption dictionary is not rewritten, and `/Encrypt` and
`/ID[0]` carry over in the new trailer.

Two details:

- **AES makes a stream longer**, by a 16-byte initialization vector and up to a block of padding,
  while `/Length` is written before the data. The length is known in advance
  (`EncryptedStreamLength`), so `PdfDictionary` writes that as `/Length` and leaves the in-memory
  entry at the plain length. RC4 keeps the length, which is why a full save never needed this.
- **The object key is made per string and per stream**, not once per object, because the encryptors
  are the reader's too, and anything read while an object is written would leave its key behind.

A new password, permission or security level set on the document before an incremental save is not
applied, whether or not a full save came between: changing the keys means rewriting every revision,
which is a full save. `IncrementalSaveOfEncryptedDocumentTests`
checks the ciphertext with the independent `StandardSecurity` and `Aes256Security`, not only by
reopening, because the reader hands back as it stands an AES string it cannot decrypt.

## A raised version is declared in the catalog (#395)

An appended revision cannot rewrite the header, so a change that raises `Version` — a `/UserUnit`,
an OpenType `/FontFile3`, an `/AF` — reopened at the header's version. `SaveIncremental` now writes
the catalog's `/Version` (ISO 32000-1 7.7.2) when `Version` is later than the version the file
declared when it was read, and `PdfReader` takes the later of the header's version and the catalog's
`/Version`, in every open mode but `Lazy`, which reads no object on opening and so reports the
header's version. `IncrementalSaveVersionTests` covers both.

## An appended revision never shrinks `/Size`

New objects used to be numbered from one past the highest object *in use*, and the appended `/Size`
was written the same way, on both paths. A file whose last cross-reference section ends in free
entries — its highest objects deleted, `/Size` left where it was — therefore got a revision whose
`/Size` was smaller than the previous one, and new objects, the new cross-reference stream among
them, took numbers the previous revision had freed. ISO 32000-1 7.5.5 has `/Size` one past the
highest number used anywhere in the file, and an update may not make it smaller.

`PdfReader` now raises the table's `MaxObjectNumber` to the largest `/Size` less one when it opens a
document for `Append`, before the page tree is flattened and so before anything can be given a
number. Every number handed out after that is at least the previous `/Size`, and both sections write
`/Size` as one past the highest number, so neither needed a rule of its own. Two details:

- **The largest over every revision, not the newest.** `Parser.ReadTrailer` records it as it walks
  `/Prev`, because a file this library appended to before the fix has its larger `/Size` only in the
  revision before the shrunken one.
- **A `/Size` above 8,388,608 is ignored.** ISO 32000-1 Annex C allows 8,388,607 indirect objects,
  so anything larger is damage, and believing `/Size 2147483647` gave the next object `int.MaxValue`
  and the one after it a negative number.

`AppendedRevisionSizeTests` hand-writes one file of each kind with `/Size 12` and four live objects.

## What it costs, honestly

The dirty set is **conservative**. After appending a change to nothing but a document property, the
information dictionary and one page object are rewritten — the page because reading and preparing it
mutates it in ways not worth unpicking. The font, the font descriptor, the content streams and the
catalog are not. That is the property the tests assert, and they assert it by looking at what the
appended bytes *contain* rather than by counting them: a byte count is a poor proxy in a debug build,
where a hundred-character rule sits between every object.

Erring towards rewriting is the safe direction. An object wrongly reported clean is silently left at
its old value, which is the worst shape a defect can take, because the file opens and looks right.

## Ordering that is not arbitrary

`PdfReader.Open` flattens the page tree **before** capturing, not after. Flattening mutates the page
tree, and capturing is what decides which objects count as untouched — the other way round, every
page is reported changed by the act of reading it and the saving evaporates.

---

## The defect

All three `PdfDocument.Save` overloads — `Save(string)`, `Save(Stream)`, `Save(Stream, bool)` — write
the whole file from the object graph. There is no path that appends.

For most work that is the right thing and nobody notices. It stops being right in three places:

**Signatures.** A signature covers a byte range of the file. Rewriting the file changes those bytes, so
the second signature invalidates the first, and so does any edit at all. Incremental update is not an
optimisation for signed documents — it is the only legal way to modify one.

**Non-destructive editing.** Fill a form, add an annotation, change a bookmark: rewriting the file
discards the original bytes, and with them anything the reader did not fully understand. An incremental
update preserves the original exactly and appends the change, which is also what makes the change
auditable and reversible.

**Large documents.** Adding one annotation to a 200 MB scanned PDF rewrites 200 MB.

---

## The shape of it

```text
┌─ original bytes, copied verbatim ─────────────────────────┐
│ %PDF-1.7                                                  │
│ 1 0 obj … endobj    2 0 obj … endobj    3 0 obj … endobj  │
│ xref                                                      │
│ trailer <</Root 1 0 R /ID[<A><B>]>>                       │
│ startxref 4096                                            │
├─ appended ────────────────────────────────────────────────┤
│ 3 1 obj … endobj          ← only the objects that changed │
│ 9 0 obj … endobj          ← and any new ones              │
│ xref                                                      │
│ trailer <</Root 1 0 R /Prev 4096 /ID[<A><C>]>>            │
│ startxref 8192            ← readers start here            │
└───────────────────────────────────────────────────────────┘
```

A reader starts at the last `startxref` and walks `/Prev` backwards, so later definitions of an object
shadow earlier ones. `/ID[0]` stays — it identifies the document across its whole life — and `/ID[1]`
is regenerated, because it identifies this revision. `Pdf/PdfDocument.cs` already has
`_trailer.CreateNewDocumentIDs()`; this needs the half that changes only the second element.

Once `docs/specs/cross-reference-streams.md` lands, the appended section can be a cross-reference
stream rather than a classic table. Both must work: a file whose original revision used a classic table
is conventionally updated with another classic table, and the reverse for streams.

## Item 2 — dirty tracking is the actual work

Everything above is bookkeeping. This is the part that needs care, because **an incremental update that
misses a changed object produces a file that is silently, subtly wrong** — the reader keeps using the
old definition and nobody finds out until a customer does.

`PdfObject` has no dirty flag today. Adding one is easy; making it *honest* is not, because mutation
reaches objects by several routes:

- `dictionary.Elements["/Foo"] = value` — `PdfDictionary.DictionaryElements` must mark its owner.
- `array.Elements.Add(…)` — likewise for `PdfArray`.
- `stream.Value = bytes` — and every path that rewrites stream data, including the filters.
- Objects reached through `PdfInternals`, which exists precisely to let callers reach past the API.

The safe default is to treat an object as dirty unless it can be proven clean, and to have a debug
mode that rewrites the file both ways and compares — an expensive check that only has to run in tests.

`PdfObject.IsNew` (objects created since the read) is the easy half and is already implicit in the
object-ID assignment.

## Item 3 — keeping the original bytes

`SaveIncremental` needs the file it is updating, byte for byte, and it needs the object numbers that
file was written with. **`PdfDocumentOpenMode.Append` is the mode that keeps both**, and it had to be
a new mode rather than a flag on `Modify`: `Modify` compacts and renumbers, and a renumbered document
cannot be appended to at all, because an appended definition shadows an object *by number*. That is
recorded here rather than left implicit, because this note originally said to make `Modify` retain
the buffer, which would have produced a file that opens and is quietly wrong.

**It is a memory-behaviour change** — opening a 200 MB PDF holds 200 MB — which is why it is a mode a
caller asks for rather than something `Modify` started doing. `CLAUDE.md` notes that the open mode
"decides far more than access" and that picking the wrong one is a common cause of "this API does
nothing"; a fifth thing for it to decide belongs in that list, and is in it.

`Append` is declared **last** in the enum, and is 4. The members carried no explicit values when it
was added, so putting it after `Modify` would have renumbered `Import`, `ReadOnly` and
`InformationOnly` — and because the C# compiler inlines an enum constant at the call site, an
assembly compiled against an earlier version would go on passing the old number and silently open in
the wrong mode. The same rule later decided what happened when `InformationOnly` was removed: every
member now states its value and 3 is left vacant rather than `Append` sliding down into it. See
`docs/specs/open-mode-enforcement.md`.

`SaveIncremental` must refuse — clearly, not silently — a document opened `Import` or `ReadOnly`, or one
built from scratch.

---

## What this deliberately does not cover

- **Rewriting history.** An incremental update appends. Removing a previous revision is a full save, by
  definition, and for a signed document it is destroying evidence.
- **Reverting to a previous revision.** Readable from `/Prev`, but exposing it is a separate feature.
- **Compacting away superseded objects.** That is what a full `Save` does; a "save flattened" helper is
  a one-line convenience over the existing path.
- **Object-level diffing to decide dirtiness.** Comparing serialised forms to avoid writing an object
  that was touched but not actually changed would shrink the appended section. Measure first; the
  common case is that a touched object did change.

## Tests

`PdfPinata.Test`. Open a fixture, change one annotation, save incrementally, and assert: the
original bytes are a prefix of the result; the appended section defines only the changed object; the
reopened document sees the new value; `/ID[0]` is unchanged and `/ID[1]` is not. Then apply **two**
successive updates and assert the `/Prev` chain resolves — one update is easy to get right by accident,
two is not.

The dirty-tracking check earns its own test class: mutate through `Elements`, through `PdfInternals`,
and through stream `Value`, and assert each marks its owner.

## Related

- `docs/specs/cross-reference-streams.md` — the same two-pass writer refactor; do it first.
- Digital signatures (gap G5) are blocked on this and are the main reason to build it.
