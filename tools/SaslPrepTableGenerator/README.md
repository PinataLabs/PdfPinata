# SaslPrepTableGenerator

Writes the tables `PdfPinata.Pdf.Security.SaslPrep` prepares an AES-256 password with: those of
RFC 3454 (stringprep) that RFC 4013 (SASLprep) names, and the data of Unicode 3.2 that
normalization form KC needs.

```
dotnet run --project tools/SaslPrepTableGenerator
```

Run it from the repository root. It writes one file, which is checked in:
`src/PdfPinata/Pdf.Security/SaslPrepTables.g.cs`. `--out` names another place. The input is
downloaded on first use and read from `--cache` afterwards, by default a directory under the
system temp:

- `https://www.rfc-editor.org/rfc/rfc3454.txt`, for tables A.1, B.1, C.1.2 to C.9, D.1 and D.2
- `https://www.unicode.org/Public/3.2-Update/UnicodeData-3.2.0.txt`, for the decompositions and the
  combining classes
- `https://www.unicode.org/Public/3.2-Update/CompositionExclusions-3.2.0.txt`

Like `tools/UnicodeTableGenerator`, it is outside `PdfPinata.slnx`, so the build and CI never see it.

## These tables do not move on a Unicode bump

RFC 3454 fixes Unicode 3.2, and both the writer and the reader of a file have to prepare a password
the same way. With the data of a later version, a password would be normalized differently from
what other programs do, and would not open the file. So leave this file alone when
`tools/UnicodeTableGenerator` is run for a new version.

## Why the library does not call `string.Normalize`

It gives a different answer, and no error, where an application is published with
`InvariantGlobalization`: .NET then returns every string as it stands. A password with an accent or
a full-width letter in it would then be written in a form that other readers do not derive. In the browser,
form KC is not supported at all. Elsewhere it uses the Unicode version of the machine.

## What it does that is not obvious

**Decompositions are written out in full.** The database gives one step at a time; the table has the
last one, in canonical order, so a lookup is not repeated. Hangul syllables are left out, because they are
computed.

**The five decompositions that Corrigendum 4 corrected are the old ones**: U+2F868, U+2F874, U+2F91F,
U+2F95F and U+2F9BF. The correction came with Unicode 4.0, so Unicode 3.2 has the values before it.
