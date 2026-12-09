# Spec: an indirect object that cannot be parsed, under `Moderate` (#423)

| item | what | status |
|---|---|---|
| 1 | An eager open under `Moderate` reads an object it cannot parse as the null object | done |
| 2 | Why each one could not be read is recorded, in `PdfInternals.UnreadableObjects` | done |
| 3 | The same for an object in an object stream | done |
| 4 | A catalog, or a `/Pages` root, that cannot be parsed still fails the open, saying so | done |
| 5 | `Strict` unchanged: the open throws | done |
| 6 | `Lazy` unchanged: the read that reaches the object throws, under either accuracy | deliberately not done |
| 7 | An object stream whose own dictionary or index cannot be read | deliberately not done |
| 8 | An object whose position cannot be found is set aside the same way (#463) | done |

## The problem

`PdfReader.Open` reads every indirect object in the eager modes (`Modify`, `Import`, `ReadOnly`,
`Append`). Before this change one object that did not parse failed the whole open, under both
accuracies, even when nothing referred to it. `<</A ] >>` is enough, and so, since #414, is an object
nested deeper than `Parser.MaximumNesting`. The one failure `Moderate` tolerated was
`PositionNotFoundException`, an entry with no position, in `PdfReader.ReadIndirectObject`.

Other readers open such a file. qpdf warns ("ignoring excessively deeply nested data structure")
and goes on, Ghostscript renders it, and a document opened here with `Lazy` already opened it and
threw only on the read that reached the object.

## The policy

Under `Moderate`, an eager open that fails to read an indirect object:

- **Files the null object under its reference.** `PdfReader.SetAside` makes a `PdfNullObject` and
  files it with `SetObjectID`, as the parser files an object it has read. An entry holding the null
  object is an absent entry to every accessor (`DictionaryElements.ValueOf`, `PdfItemValues.IsNull`),
  which is what a reference to an object the file does not hold already reads as (ISO 32000-1
  7.3.10). Whatever refers to the object therefore reads nothing there, rather than a half-read
  object. The parser files a dictionary under its reference before it reads the dictionary's stream,
  so filing the null object also replaces anything a read that failed part-way left behind.
- **Records why.** `PdfInternals.UnreadableObjects` maps the object's number, as the file gives it,
  to the exception reading it threw. For an object past the nesting limit that is the same
  `PdfReaderException` `Strict` throws, so the refusal is not hidden. It moves from the throw to the
  record. The property answers a `ReadOnlyDictionary` over the document's own record, so a caller
  that casts it to `IDictionary` cannot change it.
- **Reads on.** The objects after it are read as before. The parser gives back every nesting level
  it counted when a read fails (`document-nesting-limit.md`), and `Parser.ReadObject` cuts the shift
  stack back to its depth on entry, failed or not. An array or a dictionary takes its items off the
  stack only once it is closed, so a failed read left them there, and `ReduceReference` takes the
  two items below an `R` from wherever they are: after `<</A 7 ]>>` failed, a following `[0 R]` took
  the stale `7` as its object number and read as an empty array where, read alone, it is unreadable.

`PdfReader.IsSetAside` decides which failures are set aside, for both kinds of object. It takes any
exception that says the bytes of this object are bad, and which exception the parser happened to
throw for those bytes says nothing more about whether the rest of the file can be read. It leaves
out the exceptions that say something about the process or the stream instead, because the next
object would fail the same way:

- out-of-memory (`Unrecoverable.Is`);
- `OperationCanceledException` and `ObjectDisposedException`;
- an `IOException`, except `EndOfStreamException`, which a truncated object throws.

An object in an object stream gets the same treatment in `PdfReader.ReadCompressedObjects`, filed
under the compressed object's own number. `ReadIndirectObjects` then finds it read and leaves it.
Only the parse of the one compressed object is inside the catch. The object stream is resolved
outside it, so a stream that cannot be read is never set aside one object at a time (see below).

### Why the null object and not no object

The first version left the reference with no value, as a `PositionNotFoundException` does. Opening
worked. Saving after `Modify` did not. `PdfCrossReferenceTable`'s transitive closure skips a
reference with no value or no document as unreachable, so compaction dropped it from the table
while the catalog's `/Bad 4 0 R` kept the number. Renumbering then gave number 4 to the document
information dictionary, and the saved catalog's `/Bad` pointed at it. Filing a `PdfNullObject`
through `SetObjectID` gives the reference both a value and its document. The object then survives
compaction and is written as `4 0 obj null endobj`.
`ADocumentWithAnObjectReadAsNullSavesAndReadsBack` pins this.

### An object whose position cannot be found (#463)

A `PositionNotFoundException` is an entry the cross-reference data names whose position is never
learned: a compressed entry whose object stream's header names another object at that index, so
the object is never read from the stream. Under `Moderate` it used to be skipped and not recorded,
which left the reference with no value. That is the save hazard above, and it happened: after
`Modify` the saved catalog's `/Bad 5 0 R` named the information dictionary. It is now set aside
like an object that cannot be parsed. It reads as null, it is recorded with the
`PositionNotFoundException` as the reason, and a catalog or `/Pages` root with no position fails
the open as one that cannot be parsed does. `Strict` still throws the `PositionNotFoundException`.

### A catalog or a `/Pages` root that cannot be parsed

`PdfReader.EnsureCatalogAndPageTreeWereRead` refuses the document with a `PdfReaderException` when
the catalog was set aside, or when the object the catalog's `/Pages` names was. The message names
the object, and the parse failure is both in the message and the inner exception. The catalog is
looked up in the cross-reference table by its number rather than through the trailer's `/Root`: a
cross-reference stream's `/Root` is read while the table is still being built, so it is a temporary
reference with no value until `PdfTrailer.Finish` replaces it, and the `/Pages` check was skipped. Without it every
eager mode opened a document with no pages and no error. The catalog accessor reads a `/Root`
holding the null object as absent and makes a new, empty catalog, and the page tree reads a
`/Pages` holding the null object as no pages. Nothing would have said why except
`UnreadableObjects`.

A page below the root needs no check of its own. It fails the open with the page tree's own
`PdfReaderException` ("Object 3 0 stands in a page tree but is a PdfNullObject rather than a
dictionary"). That behaviour was observed rather than designed.

## What `Strict` does

Nothing new. Every catch added here is filtered on `Moderate`, so under `Strict` the parse failure
propagates from `PdfReader.Open` exactly as before. `UnreadableObjects` is always empty under
`Strict`.

## What was deliberately left out

- **`Lazy`.** A lazy document reads an object when it is asked for and throws `PdfReaderException`
  from that read, under either accuracy. That already lets the file open, which is the complaint in
  #423. Reading the object as null there would mean deciding, per read, whether a caller who asked
  for a specific object would rather have null than the reason. It would also need a record that
  grows after `Open` returns. `UnreadableObjects` is empty for a lazy document.
- **An object stream that cannot be read.** `ReadObjectStreamReferences` reads every object
  stream's dictionary and index before any compressed object. A failure there still fails the open
  under both accuracies. `ReadCompressedObjects` resolves each stream outside its catch as well, so
  a failure there could not be set aside either, but in the current order it is never the first
  to see one. Tolerating it would lose every object the stream holds, and those objects
  are usually most of the document. That is a separate decision from losing one object.
- **The trailer and the cross-reference sections.** These are read before any object, and their
  tolerance is `Parser.ReadTrailer`'s own (`hybrid-reference-files.md`, `large-file-trailer-scan.md`).
- **The encryption dictionary.** It is read through `ReadEncryptDictionary` before the objects, and
  a document whose `/Encrypt` cannot be parsed cannot be decrypted, so that failure still propagates.

## Tests

`src/PdfPinata.Test/IO/UnparseableObjectTests.cs`, every eager mode and both kinds of damage (a
garbled dictionary and an object nested past the limit):

- an object nothing refers to does not stop the open under `Moderate`, and is recorded;
- an object something refers to reads as null, and the objects after it read as before;
- the recorded reason is the parse exception;
- `Strict` still throws;
- `Lazy` still throws on the read, under both accuracies;
- a document holding a set-aside object saves after `Modify` and reads back with the entry null;
- a catalog that cannot be parsed fails the open with a `PdfReaderException` naming the catalog;
- a `/Pages` root that cannot be parsed fails the open with a `PdfReaderException` naming it;
- a garbled object in an object stream reads as null under `Moderate`, with the other objects in
  that stream read as before, and fails the open under `Strict`;
- an object stream that cannot be read (garbled, or a dictionary with no stream) fails the open
  under `Moderate`;
- an encrypted document, written by the library with an appended revision that adds a garbled
  object, opens under `Moderate` and records the object;
- the record is read-only: a caller casting it to `IDictionary` cannot change it;
- an object with no position saves after `Modify` and reads back null rather than as the
  information dictionary, is recorded under `Moderate` in every eager mode, and still fails the
  open under `Strict`.

`DeepNestingTests` was changed where it asserted that `Moderate` eager opens throw. Its
`ShouldBeRefused` now expects a refusal under `Strict` and under `Lazy`, and under `Moderate` eager
it expects a null `/Deep` and one recorded "nested deeper" reason. That covers the object-stream path,
in `AnObjectInAnObjectStreamIsHeldToTheSameLimit`.
