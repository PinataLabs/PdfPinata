# Spec: rebuilding a damaged cross-reference table by scanning the file, issue #368

[PinataLabs/PdfPinata#368](https://github.com/PinataLabs/PdfPinata/issues/368) asks the reader to
open a file whose cross-reference table cannot be read. Before this change `PdfReader.Open` threw
in every mode, `Lazy` included, when `startxref` was missing, when the trailer was missing, or when
the sections it named could not be read. Other readers (pdf.js, qpdf, Ghostscript) recover such a
file by scanning it for `n g obj` headers.

| item | what | status |
|---|---|---|
| 1 | One forward scan that records each object's offset and never its body | done |
| 2 | The rebuild runs under `Moderate`, in every mode but `Append`; `Strict` still throws | done |
| 3 | Later definitions of an object number win | done |
| 4 | The trailer: the newest `trailer` dictionary or cross-reference stream that names a catalog, else one made for the catalog | done |
| 5 | Objects in object streams, recovered after the document is unlocked | done |
| 6 | `/Encrypt` comes through the recovered trailer | done |
| 7 | Reported through `PdfInternals.CrossReferenceRebuildReason` | done |
| 8 | A table that reads but whose offsets are wrong, in `Lazy` | deliberately not done |
| 9 | Finding `/Info` when the file has no trailer | deliberately not done |
| 10 | Appending a revision to a rebuilt file | refused |

---

## When the rebuild runs

`PdfReader.ReadTrailerOrRebuild` reads the file's own sections first, as before. It rebuilds when
that read throws an exception that `IsSetAside` takes as a fault in the file (the same filter #423
uses for one unreadable object), or when it ends with no trailer. These cases reach it:

- **No `startxref`.** `Parser.ReadTrailer` throws.
- **`startxref` pointing at garbage.** The section reader finds neither `xref` nor an object number
  and answers no trailer, or it throws on what it finds.
- **No trailer.** The table's last subsection runs into `startxref` and throws.
- **Junk before the header that has a `%PDF-` of its own.** Every offset is out by the junk's length,
  so `startxref` misses its section, and in the eager modes each entry's check against the object's
  header throws. Junk with no `%PDF-` in it does not reach here: the offsets are then counted from
  the header (`docs/specs/pdf-2.0.md`, "Bytes before the header").
- **Wrong offsets in a table that reads.** In the eager modes the same per-entry check throws.

Only `Moderate` rebuilds. Under `Strict` each of these still throws, and the missing-`startxref`
message now says that `Moderate` rebuilds the table. That is the policy #423 and #463 set:
`Moderate` works round a fault in the file, and `Strict` reports it.

**`Append` is refused** with `PSSR.AppendNeedsReadableCrossReference`. An appended revision's
`/Prev` points back at the newest section of the file, which is the one that could not be read, so
the result would need a rebuild of its own to open. `Modify` and `Save` write a whole new file.

## The scan

`CrossReferenceScan.Of` reads the file once from the start, 64 KiB at a time. It keeps 64 bytes
behind the current position and 32 ahead across a chunk boundary, which is enough for any token it
looks for, a name written wholly in `#hh` escapes included. It looks only at the bytes that can
start one (`o`, `e`, `s`, `t` and `/`), through `IndexOfAny`, and for each it does a fixed amount of
work. The scan is linear, whatever the bytes are.

It records:

- **Headers.** At an `obj` keyword it reads back over white space, a generation of up to five
  digits, white space, and an object number of up to ten digits. That number must not follow a
  regular character. A number above 8,388,607 (ISO 32000-1 Table C.1) or a generation above 65,535
  is not a header. Each number keeps its last header, as a `ScannedObject` of position, generation
  and mentions. So memory grows with the number of distinct object numbers, and the cap above
  bounds it.
- **Every `trailer` keyword.** Not the last alone: a linearized file's last trailer has only
  `/Size`, and the trailer that names its catalog is its first.
- **Mentions.** `/ObjStm`, `/XRef` and `/Catalog`, as whole names, are noted against the header
  they follow. These are the candidates that are read after the scan. Nothing else is read. A name
  is compared as the lexer reads it, with `#hh` as the byte hh (ISO 32000-1 7.3.5), so
  `/Obj#53tm` is `/ObjStm`.

**Streams.** Between `stream` and the next `endstream`, what the scan finds goes into a second
record. That record counts only for numbers that no header outside a stream defines, and what it
adds is marked `InStream`. Its `trailer` keywords are kept apart, as `TrailersInStreams`. This takes
care of two damages:

- A stream whose data holds the text of other objects, an uncompressed embedded PDF for example,
  does not take an object's number from the object that has it.
- A stream that has lost its `endstream` does not hide the objects after it. They are recorded
  inside the stream, and nothing outside it competes with them.

The cost is an edge case. A real object that was redefined inside a region a broken stream
swallowed loses to its older definition outside it.

The scan does not parse. A header in a comment or a string outside a stream is recorded, and the
read of the object decides. Under `Moderate` an object that does not parse is set aside as #423
describes.

## Filling the table

`Parser.RebuildCrossReferenceTable` replaces whatever the failed read put in the table. It also
clears the cross-reference streams the failed read kept, and the parser's stack. It then adds one
entry for each scanned number, under its generation, at its position. `LargestSize` becomes one
more than the highest number.

## The trailer

`Parser.RecoveredTrailer` tries these in order. Steps 1 and 2 run first on what was found outside
every stream and then again on what was found inside one, so that an uncompressed embedded file's
trailer or catalog cannot stand in for the file's own. What is inside a stream is still tried,
because the trailer of a file with a stream that has lost its `endstream` is found there.

1. **The newest trailer that names a catalog.** The candidates are every `trailer` keyword and
   every object that mentions `/XRef`, newest by position first. Each is read as a dictionary
   only, and a cross-reference stream's data is not read. The first one whose `/Root` is a
   reference is taken, provided an object's dictionary also says `/Type /XRef`. `/Prev`, `/XRefStm`, and the stream's own `/Type`, `/W`, `/Index`, `/Length`,
   `/Filter` and `/DecodeParms` are removed, because they describe sections that are gone. `/Info`,
   `/ID` and `/Encrypt` stay.
2. **A catalog written in full.** The objects that mention `/Catalog`, newest first. The first
   whose `/Type` is `/Catalog` becomes `/Root` of a new trailer.
3. **A catalog in an object stream.** This is for a file that has lost every trailer, as a file
   cut short loses the cross-reference stream at its end. It comes after the trailers found inside
   streams because it reads object streams, which an `/Encrypt` in such a trailer would first
   have to unlock. The object streams are recovered at once (below), and their members are read
   until one is a catalog. This step can run before the document is unlocked because, with no
   trailer, nothing says that the document is encrypted.

If none of these finds a catalog, the open throws `PdfReaderException`, with the reason the table
could not be read as its inner exception.

## Object streams

A file indexed by cross-reference streams keeps most objects in object streams, and only those
streams can say where the objects are. `Parser.RecoverCompressedObjects` reads every object that
mentions `/ObjStm`, newest first. For each member it claims the number with a `-1` position (as a
type 2 entry does), and it records a type 2 entry in one synthesized `PdfCrossReferenceStream`
that is added to `Parser.CrossReferenceStreams`. The eager reader's `ReadObjectStreamReferences`
and `ReadCompressedObjects`, and the `Lazy` source's `IndexCompressedObjects`, then read the members
through the path they already have.

When one number is defined more than once, the definition later in the file wins:

- Between two object streams, the later stream wins.
- Between an object stream and a header, the later one wins. A header before the stream is turned
  into a compressed entry. This is not done for a header of a generation other than 0, because a
  compressed object always has generation 0, so that header keeps the number.

An object stream is decoded and then put back, so that the table does not keep its data.

Because an object stream's index is in its data, this runs **after the document is unlocked**: in
`PdfReader.Open` after `TryUnlock`, and in `ReadLazily` before the source is armed (`Lazy` refuses
an encrypted file before that). This is why a damaged encrypted file whose information dictionary
is in an encrypted object stream reads its title back correctly.

## Reporting

`PdfInternals.CrossReferenceRebuildReason` is the exception that made the reader rebuild. When the
read ended without a trailer and without throwing, it is a `PdfReaderException` that names the
`startxref` position. It is null when the table was read from the file.

## Deliberately not done

- **A table that reads in `Lazy` but whose offsets are wrong.** `Lazy` checks an entry when its
  object is read, not when the file is opened. Checking every entry at open is the seek per object
  that `Lazy` exists to avoid. Such a file opens, and the read that reaches a wrong entry throws.
  If junk with a `%PDF-` of its own also moved `startxref`, which is the usual case, the file is
  rebuilt.
- **`/Info` without a trailer.** An information dictionary has no `/Type`. A guess from
  `/Producer` or `/CreationDate` would also match annotations. A trailer made for a catalog has no
  `/Info`.
- **A trailer with no `/Root`, from a file whose sections read.** The rebuild runs only when the
  sections cannot be read.
- **The `endstream` heuristics other readers use.** pdf.js, for example, scans `obj` to `endobj`.
  The two-record rule above covers the damage those heuristics are for, without parsing.
- **Signing a rebuilt file.** Signing appends a revision, and `Append` is refused.
- **Free entries.** The scan cannot know that a revision freed an object, so a freed object whose
  header is still in the file comes back. It is reached only through a reference that the newer
  revision kept, and `Modify` drops it on save when nothing reaches it.
- **`/Encrypt` without a trailer.** A file that lost every trailer and every cross-reference stream
  dictionary, as an encrypted single-revision file cut short does, gives no `/Encrypt`. Its object
  streams cannot be decoded, and the open fails saying that no catalog was found. Finding the
  encryption dictionary by its `/Filter` would be a guess, as finding `/Info` would.

## Verification

`src/PdfPinata.Test/IO/CrossReferenceRebuildTests.cs`. Every open runs on a thread that a timeout
can abandon, through `Interruptibly.Run`.

- Files that PdfPinata saved, with a classic table and with a cross-reference stream, damaged four
  ways (no `startxref`, no trailer, `startxref` pointing at the header, junk with a `%PDF-` of its own
  before the header).
  Each opens under `Moderate` in `Import`, `Modify`, `ReadOnly` and `Lazy` with its three pages,
  and reports the rebuild. Each is refused under `Strict`. Where a trailer survives, `/Info`
  reads back.
- An encrypted file in both formats, without `startxref` or with junk before the header, opens
  with its user password. Its title, which a cross-reference-stream file keeps in an encrypted
  object stream, reads back.
- An incremental update whose section is lost: the page it redefined is the one read, eager and
  `Lazy`.
- A linearized-shaped file whose last trailer has only `/Size`: the earlier trailer's `/Info` is
  read.
- A catalog in an object stream, found through the cross-reference stream's dictionary. An object
  written in full after the object stream that held it wins.
- A stream that holds another object's header text does not replace the object. The objects after
  a stream with no `endstream` are found. A file that has lost its trailer opens with its own
  pages, not those of an uncompressed embedded file after its catalog, with or without a trailer
  in the embedded file.
- `/Catalog`, `/ObjStm` and `/XRef` written with `#hh` escapes are found.
- `Append` is refused. A rebuilt file saved through `Modify` opens under `Strict`.
- **Cost.** A `Lazy` open of a file with a 512 MiB stream between its page tree and its catalog
  allocates less than 4 MiB, never reads more than 80 KiB at once, and reads between one and two
  times the file. The backward search for `startxref` reads it once, and the scan reads it once.
  The catalog is found, so the scan reached the end. A quarter of a million copies of `1 0 obj `
  outside any stream make one table entry. The scan is linear: opening 2, 4, 8, 16 and 32 MiB of
  them took 20, 18, 42, 69 and 128 ms in a Release build. The test is kept to 2 MiB because coverage
  instrumentation makes it about five times slower, and CI's runner slower again. Two million
  copies timed out at 30 seconds there.

Two of the rules were checked by breaking the code that keeps them. When a header inside a stream
was let override one outside, the stream test failed with "Expected pages to be 1, but found 0".
When an object stream was let override a later header, the object stream test failed with
"Expected width to be 400.0, but found 250.0".
