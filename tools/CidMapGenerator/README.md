# CidMapGenerator

Writes the data `PdfPinata.Pdf.Rendering.PredefinedCidMaps` reads: the CID each code of a
predefined CMap means, and the character each CID of Adobe's five CJK orderings stands for. Page
rendering needs both for a composite font whose file names a CMap, or an ordering, and embeds
neither the CMap nor a font program.

```
dotnet run --project tools/CidMapGenerator -- --cmap-resources <checkout> --mapping-resources <checkout>
```

Run it from the repository root. It writes two files, both checked in:

- `src/assets/cmap/cid-maps.bin`, which the core embeds. `--out` names another place.
- `src/PdfPinata.Test/Assets/CidMaps/checksums.txt`, which `PredefinedCidMapsTests` holds the
  library's reading of the data to. `--checksums` names another place.

## Where the input comes from

Two of Adobe's repositories, both under the BSD 3-Clause licence. Neither is checked in here: they
are 23 MB between them. Check each out at the commit below and pass its directory.

| option | repository | commit |
|---|---|---|
| `--cmap-resources` | `https://github.com/adobe-type-tools/cmap-resources` | `f5cf3bca7fdfeaceb77aa82847e974f2306c20b4` |
| `--mapping-resources` | `https://github.com/adobe-type-tools/mapping-resources-pdf` | `2dd5e53fb74a01718b9dfd448a0d1cce6fff2aa5` |

From the first it reads the CMaps of ISO 32000-1 Table 118 out of `Adobe-Japan1-7`, `Adobe-GB1-6`,
`Adobe-CNS1-7` and `Adobe-Korea1-2`, each with the CMap it names by `usecmap`. From the second it
reads `pdf2unicode/Adobe-Japan1-UCS2` and its four siblings. Adobe-KR is the one ordering with no CMap in
Table 118, so only its characters are read.

`src/assets/cmap/LICENSE.txt` carries Adobe's notice and the checksum of the file. **Change the
commits and the checksum there when you regenerate from a later commit**, and the size in
`THIRD-PARTY-NOTICES.md` and `PdfPinata.csproj` if it moved.

## What it writes

The file opens with `PCID`, a version byte, and a count of entries. Every number after that is a
variable-length integer, seven bits to a byte, low bits first. A directory follows with, for each
entry, the length of its name and the name, a byte that is 0 for an ordering and 1 for a CMap, the
index of the entry of its ordering, what it is written over, and the length of its payload. The
payloads follow in the same order, each deflated on its own so that one is inflated without the
others.

- **An ordering** is a count and then the character of each CID from 0, each written as its
  difference from one more than the character before, zigzag-coded. A CID with no character is 0.
  A CID that stands for a sequence, such as a character and its variation selector, is its first
  character.
- **A CMap** is a count of runs and then the runs in order of code. A run is consecutive codes
  that map to consecutive CIDs: how far its first code is past the end of the run before, its
  length less one, and how far its first CID is past where the run before would have gone on to.
  A code is its bytes as one number. The generator refuses a CMap in which codes of two lengths
  are one number, because the reader keeps no length. A code that only a `notdefchar` or
  `notdefrange` names is written as mapped to that CID, below every `cidchar` and `cidrange` of
  the CMap and of those it uses. Every code of a `notdefrange` maps to the one CID it names. In
  Adobe's CMaps these are the control codes, mapped to a space.

**Most CMaps are written over another**, and hold only what differs:

- 0: over nothing.
- 1 or 2: over the inverse of the ordering, in UCS-2 or in UTF-16. That is each character's code
  mapped to the lowest CID that stands for the character. It is why a `Uni*` CMap of 35 KB is
  written in 1 KB. `CidMapCodec.AddInverse` is that rule, for the generator and the library
  both.
- 3 and up: over the entry of that index less 3. A `-V` CMap is written over its `-H` twin, and
  `GBKp-EUC-H` over `GBK-EUC-H`.

The generator tries each of those and keeps the smallest. It writes a CMap over another only where
every code of the other is a code of this one, because a run cannot take a code away. The inverse
is the exception: it maps a character Adobe's `Uni*` CMap leaves out, where the ordering has a CID
for it, and the library does too.

## Changing it

The output is the same file when nothing changed, on one version of .NET. Another version may
deflate the same numbers into other bytes, which changes the file and not what it says:
`checksums.txt` is computed from what was parsed, and does not move unless Adobe's mappings or the
list of CMaps did.

The layout is `src/PdfPinata/Pdf.Rendering/CidMapCodec.cs`, which this project compiles by link.
The library compiles its reading half; the writing half is behind `CID_MAP_GENERATOR`, which only
this project defines. So a change to the layout, or to the inverse a `Uni*` CMap is written over,
is made once and reaches both. `PredefinedCidMapsTests` reads every entry back against its
checksum, which the generator computes from what it parsed and not through the codec.
