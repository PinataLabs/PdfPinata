# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

```powershell
dotnet build src/PdfPinata.slnx                     # SDK is pinned to 11.0.100 by global.json
dotnet test --solution src/PdfPinata.slnx           # whole suite, both test target frameworks
dotnet test --solution src/PdfPinata.slnx -f net10.0  # one framework; the test projects target net8.0;net10.0;net11.0
dotnet test --project src/PdfPinata.Test --treenode-filter "/*/*/CLexerTests/*"                 # one class
dotnet test --project src/PdfPinata.Test --treenode-filter "/*/*/CLexerTests/ScanNextToken*"    # one test
dotnet test --solution src/PdfPinata.slnx --coverlet                                            # with coverage (Linux, macOS)
dotnet test --solution src/PdfPinata.slnx --coverlet -p:EnableTUnitSourceGeneration=false       # with coverage (Windows)
./verapdf-check.ps1                                 # conformance corpus + veraPDF; Podman locally, Docker on CI (-Engine). Gates.
./verapdf-check.ps1 -NoGate                         # the same, but always succeeds — for reading a failure
```

Every project, and the solution, lives under `src/`; the build props and targets, `global.json`,
`tools/` and `docs/` stay at the root. Name the solution explicitly — a bare
`dotnet test` at the root finds nothing to run.

**The tests are TUnit, on Microsoft.Testing.Platform rather than VSTest.** `global.json` selects
that runner for `dotnet test`, which is why the solution is passed as `--solution` and a filter is a
`--treenode-filter` path — `/assembly/namespace/class/test`, `*` for any segment — rather than
`--filter`. Each test project is an executable, and `dotnet run --project` runs it with the same
options. Coverage is `--coverlet` (the `coverlet.MTP` extension), configured in `testconfig.json` at
the root, which every test project copies next to its assembly; reports land in `TestResults/`,
named for the moment they were written.

**On Windows, coverage needs `-p:EnableTUnitSourceGeneration=false`, or PdfPinata.dll cannot be instrumented.**
Coverlet rewrites each assembly on disk, and it does that in the *controller* process: the
test executable itself, which then starts itself again to run the tests. Windows will not open an
assembly for writing once a process has loaded it, so anything the controller loads is logged as
`Skipping module …: Locked` and gets no rows in the report. Linux lets the file be rewritten,
which is why CI never saw this. Two things loaded them. The test projects' module initializers
registered their backends, and now hand the registration to `Helpers/CoverageController.OutsideController`
as a delegate, which does nothing in the controller. Pass a delegate, never call the registering
code directly, because compiling a call loads its types; and wrap a static method of a class that
implements a PdfPinata interface in a lambda, because taking its address loads that class.
TUnit's generated test registration is the other, and test code cannot
stop it: it names every test class, and loading those loads PdfPinata and the DOM. The property
switches TUnit to reflection mode, which has no generated registration. It finds the same tests,
and changing the property recompiles. In that mode TUnit does not scan an assembly whose path
contains `ref` or `runtimes`, so keep those words out of an `--artifacts-path`. If the property is
left out, the controller sees PdfPinata loaded and **exits with an error naming the property**
rather than letting the run pass with a short report — a warning would not do, because
`dotnet test` shows a test application's standard error only when it fails. (#345)

CI (`.github/workflows/build-and-test.yml`) runs on Linux only, builds `src/PdfPinata.slnx` in Release,
installs Ghostscript, then runs `dotnet test --coverlet` for OpenCover coverage, which goes to Codecov
and, with the Debug build it ran against, to SonarCloud (`PinataLabs_PdfPinata`). It also publishes
`src/PinataLayout.AotSmokeTest` native and runs it: the DOM's value model by name, a document
rendered with `InMemoryFontResolver` as its only fonts, and `SkiaFontResolver` called directly,
because the global resolver is set once a process. `blazor-wasm-smoke.yml` publishes
`src/SampleBlazorWasm` trimmed in two jobs, one on `PdfPinata.ImageSharp4` and one, with
`-p:PdfBackend=ImagePastel`, on `PdfPinata.ImagePastel`.
Each publish **fails with IL2104 on a trim warning from a PdfPinata or PinataLayout assembly** (`-p:FailOnPdfPinataTrimWarnings=false` prints them in full), and with
IL2026 from any assembly, because ILLink never collapses IL2026 into IL2104 for a trimmable assembly,
so a call to a `[RequiresUnreferencedCode]` member would otherwise pass. The job then checks that the
published assemblies are its own backend's and drives the app in headless Chromium through
`src/SampleBlazorWasm.SmokeTest`. The release workflows build the
twelve packaged projects alone, so a sample cannot hold up a release, and
`.github/scripts/verify-packages.sh` fails a release or pre-release unless it produced exactly one
package per `PACKAGES` entry, all at one version, with no `sixlabors.lic` in any. The vulnerable-package check
allows nothing: its list of accepted advisories is empty. It held five against SixLabors.ImageSharp
2.1.x while `PdfPinata.ImageSharp` shipped on it, and that package is replaced by
`PdfPinata.ImagePastel` (#350), on `PinataLabs.ImagePastel` 3.0.0, which fixes all five. **NuGet
cannot audit that package**, because the advisories name `SixLabors.ImageSharp` and its ID is
different: a clean check says nothing about ImagePastel, and a new advisory against the 2.x line has
to be looked for by hand in ImagePastel's own repository. An advisory against 4.x fails the build;
only if NuGet's data is wrong about it (it still flags 3.2.0, which is fixed) does it get a temporary
entry, with a note saying when to remove it.

**Versions come from git tags, not from the project files.** MinVer (referenced for packable
projects in `Directory.Build.targets`) versions all twelve packages in lockstep from the latest
`v1.2.3` tag, so no csproj carries a `<Version>`; an untagged commit is a pre-release. Releasing is
the *Publish Release* workflow (`release-publish.yml`): it takes the version Release Drafter has
drafted from merged PRs' labels, rolls `CHANGELOG.md`'s `[Unreleased]` section, tags, and calls
`release.yml` to pack and push to NuGet. The labels come from a Conventional Commits prefix on the
**PR title** (`feat:`, `fix:`, `feat!:` …) — commit subjects keep the plain-prose convention below.
A new packable project has to be added to `PACKAGES` in both `release.yml` and
`release-prerelease.yml`.

**veraPDF runs the same script CI does, and it gates.** `ConformanceCorpus` writes one PDF per claim
the library can make into `artifacts/conformance-corpus`; each document *makes* a claim, because
flavour detection is automatic and a file claiming nothing would be held to the fallback flavour and
fail for saying nothing. All thirteen conform, so a failure is a regression. **veraPDF passes any
`/SD`**, one that holds a number included, so `pdfua-2` shows that each destination has one and
`StructureDestinationTests` shows which element it names.

**A tagged document at PDF 2.0 gets a structure destination beside every page destination.** The save
writes it, in `PdfStructureDestinations`, as the last step of `PdfStructureBuilder.PrepareForSave`,
and takes its own work back at the start of the next one. `/Dest` has no room for both, so a link or an
outline entry is then written with a `/GoTo` action. Where no tagged content is at the place or below
it there is no `/SD`, never one that names some other element, and a PDF/UA-2 claim is refused.
`docs/specs/conformance-completeness.md`, "Structure destinations", has the rule.

Its first run found three defects, all in the writer and none reachable by any test here — worth
knowing because two of them are easy to reintroduce. **`/Length` counts the stream data alone**: the
end-of-line marker before `endstream` sits outside the count and `PdfWriter` writes it
unconditionally, where it used to skip it when the data already ended with a newline, leaving the
data's last byte to serve as the separator. **A Type 2 CIDFont says `/CIDToGIDMap /Identity` out
loud**, because PDF/A and PDF/UA require what ISO 32000-1 leaves to a default. And **`/CIDSet` is
written for PDF/A-1 alone**, the one profile that asks for it. `StreamLengthTests` and
`CidFontConformanceTests` pin all three.

One document sets a page in a face with **PostScript outlines**: a `/CIDFontType0` whose
`/FontFile3 /OpenType` program is a CFF subset cut by `PinataLabs.Typography`'s `FontSubsetter`, so
it carries no `/CIDToGIDMap`, the opposite of every other document.

`docs/specs/verapdf-validation.md` has the rest. The entry worth carrying is that **the corpus sets
no output intent at all**: `src/assets/icc/sRGB-v2-micro.icc` is embedded by the *core* package and an
RGB document claiming PDF/A that names no profile is given it, so what veraPDF passes here is the
default path rather than a profile the corpus built for itself. It was built in code for several
months, and `SrgbProfile.cs` is gone. **A CMYK or `Undefined` document is still refused** — the same
four CMYK numbers are a different colour on every press — and that asymmetry is the whole of the
rule, in `PdfConformanceWriter.Enforce` and `PdfOutputIntents`.

**ImageSharp 4.x and Fonts 3.x refuse to build in Release without a Six Labors licence key.** The
repository's community key is committed as `src/PdfPinata.ImageSharp4/sixlabors.lic`; it covers the
assembly name `PdfPinata.ImageSharp4` and no other, and it expires on 2028-01-15. So **only
`PdfPinata.ImageSharp4` may have a `PackageReference` to SixLabors.ImageSharp 4.x or Fonts 3.x**:
any other project — its tests, the Blazor sample — takes them through a `ProjectReference` to it,
which is never checked, or needs a key of its own for its own assembly name.
`Directory.Build.targets` turns Six Labors' bare failure into PPSL001–PPSL004, which say which key
and what to do, and PPSL004 starts warning 60 days before expiry; `docs/specs/sixlabors-licence-key.md`
has the renewal steps. A consumer of the package needs no key: the check is in the package's
`build/` folder, which does not flow.

There is no lint or format step in the build or in CI.

**Judge a test run by its exit code, not by the word `Passed`.** Every rasterization on Windows
runs Ghostscript *inside* the test host, and its way of giving up is to end the process — so a
document it will not draw ends that test application with no failing test, and a total short of
what was discovered. A run whose total is below what `--list-tests` finds did not pass; it stopped.
Under VSTest such a run still printed `Passed!`; Microsoft.Testing.Platform says the application
"didn't exit gracefully" and exits non-zero, but the exit code is still the thing to read.
`--crashdump` then names the test that never finished — the run lists the tests still running when
the host died and leaves a `*_crash.sequence.log` in `TestResults/`, which is what `--blame-crash`
did under VSTest — and **whether that name repeats is the diagnosis**: the same one twice is a document to go
and look at, and it settled this twice. A different name every run is the machine rather than the
suite — the third episode crashed five runs in eight at a tenth of the memory of the first two, was
reproduced on a commit predating everything suspected, and then stopped for good with nothing
changed. Re-run before believing it. See `docs/specs/test-host-crash-investigation.md`.

A lexer or parser change can hang the test host rather than fail it. Tests that scan malformed
input carry `[Test, Timeout(…)]` and hand the scan to `Interruptibly.Run`. **TUnit's timeout does
not interrupt a synchronous test**: one that spins past it runs on and then *passes*, which was
checked rather than assumed. The test has to be `async` and the work has to be on a thread of its
own; `Interruptibly` explains why that thread is not the pool's. TUnit0015, which asks for a
`CancellationToken` on every such test, is turned off in `Directory.Build.props`, because a scan
that never ends never reads one.

**Tests in one class run at the same time.** xUnit ran a class's tests one after another and TUnit
does not, so a class sharing anything mutable between its tests — a static `XGraphics`, a cached
instance with state in its fields — is a race now where it was not before. That is how
`Filtering.LzwDecode`, one instance for the process with its string table in fields, was found to
corrupt two decodes running at once. Shared static state is fixed or given a `[NotInParallel]` key,
not waited out.

## Layout and dependency direction

```
PdfPinata ─────────────┬── PdfPinata.Skia        (SkiaSharp; the default backend)
   (no imaging dependency;├── PdfPinata.ImagePastel  (PinataLabs.ImagePastel 3.x, Fonts 1.0.1; Apache-2.0; has the Unity build)
    PinataLabs.Typography)├── PdfPinata.ImageSharp4  (ImageSharp 4.x, Fonts 3.x; net8.0;net10.0;net11.0 only)
                          │      ▲    (both compile src/ImageSharpBackend; 4 defines IMAGESHARP4, this one IMAGEPASTEL)
                          │      └── PdfPinata.ImageSharp4.Tests  (links its tests out of PdfPinata.Test)
                          ├── PdfPinata.HarfBuzz     (HarfBuzzSharp; shaping, any backend)
                          ├── PdfPinata.Signing      (CMS signing; net8.0;net10.0;net11.0 only)
                          ├── PdfPinata.EInvoice     (Factur-X / ZUGFeRD; no dependency at all)
                          ├── PdfPinata.Rendering.ImagePastel  (PinataLabs.ImagePastel; ICC colour management and JPX for rendering)
                          │      ▲
                          │      └── (PdfPinata.Rendering.Skia.Tests, below; the Skia package does not reference it)
                          └── PdfPinata.Rendering.Skia  (SkiaSharp; draws existing pages, needs no backend)
                                 ▲
                                 └── PdfPinata.Rendering.Skia.Tests  (against Ghostscript; no backend)
   ▲       ▲
   │       └── PinataLayout.DocumentObjectModel ── PinataLayout.Rendering ── PdfPinata.Charting
   │              ▲                                                              ▲
   │              └── PinataLayout.DocumentObjectModel.Tests  (the DOM alone; no backend)
   │                                                                             │
   │                             PdfPinata.Charting.Tests  (charting alone; no backend) ─┘
   └── PdfPinata.Test  (the broad one; covers PinataLayout and SampleApp too)
           ▲
           └── SampleApp  (the demonstration CLI; net8.0 alone, so both test legs can reference it)
```

Seven test projects, and which one a new test belongs in is worth a moment. `PdfPinata.Test`
is the broad one and the default; it runs the ImageSharp backend on PinataLabs.ImagePastel.
`PdfPinata.ImageSharp4.Tests` exists because **the two backends cannot be referenced from one project**: both compile `src/ImageSharpBackend` into their own assembly, so `PdfPinata.Utils.ImageSharpFontResolver` and the other backend types are defined twice (CS0433 on first use), and the two pin different SixLabors.Fonts majors, 1.0.1 for the ImagePastel backend and 3.x for ImageSharp4. It
holds no tests of its own beyond a few for 4.x alone, and compiles the backend's test files from
`PdfPinata.Test` by link (with `IMAGESHARP4` defined), so both packages answer to one set. A test of
the ImageSharp backend goes in `PdfPinata.Test` and, if it is not ImagePastel-specific, is added to that
project's link list; each linked file says "Shared" in its class comment. `PinataLayout.DocumentObjectModel.Generators.Tests` drives the
DOM's source generator through `CSharpGeneratorDriver`. `PinataLayout.Rendering.Tests` covers
PinataLayout's own layout — paragraphs, tables, fields, the paragraph iterator — and its tagged output,
and deliberately rasterizes nothing, so it needs neither Ghostscript nor ImageMagick. It links four
content-stream readers out of `src/PdfPinata.Test/Helpers` rather than keeping copies; edit those in
place and both projects get the change.

`PdfPinata.Charting.Tests` covers the charting renderers — axis scales, category axes, plot
areas, data labels, axis titles — and links three of those same readers. Every renderer in the
package is `internal` and this repository carries no `InternalsVisibleTo`, so they are reached the
only way a caller can reach them: a `Chart` handed to a `ChartFrame`, drawn, saved, reopened, and
read back out of the content stream. The three helpers under `Helpers/` are what make that legible —
`Drawn` puts a chart on a page, `PaintedRectangles` reads the `re` operators the columns and bars
are drawn with, and `ShownText` turns the Identity-H glyph runs back into text through the font's
own `/ToUnicode` map, so a test can assert `"0.0"` rather than a glyph number. Like the DOM's tests
it references no backend: a chart draws lines, rectangles, wedges and strings, so of the three
static seams it reads only `GlobalFontSettings.FontResolver`.

Writing those tests turned up seven defects, all reachable through public API and all since fixed:
`docs/specs/charting-renderer-findings.md` sets out each with the code, the fix and the test that
pins it. Most of them were one renderer having a guard its twin lacked, and the twins are now one
class each. **A column chart and a bar chart are drawn by the same code, turned through an
`AxisOrientation`**: `XAxisRenderer` and `YAxisRenderer` take one, and the `Horizontal*`/`Vertical*`
axis classes are thin shells over them; the plot areas, gridlines and data labels take one in
their constructor, and `PlotOrientation.At(category, value)` is the one place a point is placed.
So a fix belongs in the shared class, and `ColumnBarParityTests`, which draws the same data both
ways and asserts one is the other turned on its side, is what says whether it held.
**A blank is a null**, both in a series (`Series.AddBlank`) and in a category series
(`XSeries.AddBlank`); read a point's value through `PointRendererInfo.Value`, which answers `NaN`
for one, rather than through `point.value`, which throws.

`PinataLayout.DocumentObjectModel.Tests` covers the DOM itself — `Unit`, page sizes, the chart
object model, MDDDL reading and writing, and the flattening visitors. It references the DOM **and
nothing else**: no renderer, and so no backend, no Ghostscript and no font files. The one
qualification is `NamedFontsOnly.cs`, a module initializer serving a font *name*, because building
a `Document` builds its standard styles and the Normal style asks the resolver what the default
font is called. It resolves no face and throws if asked to, which is the line saying a test needing
a real font belongs in `PinataLayout.Rendering.Tests`. Note that `src/PdfPinata.Test/Dom/` also
covers the DOM, from the other side: the value model, colours, styles and the generated property
machinery. The two do not overlap.

`SampleApp` is the demonstration app: `dotnet run --project src/SampleApp -- list` says what it covers,
`… -- run` writes one PDF per demo into `src/SampleApp/output` and prints the source that drew each. Its
demos are covered by `src/PdfPinata.Test/Demos/DemoSmokeTests.cs`, so a demo that throws or changes
its page count fails the build.

Three rules there are load-bearing rather than stylistic, all explained in
`docs/specs/demonstration-app.md`: **a demo never registers a backend** (the smoke test runs demos
inside a test host that has already installed `PinnedFontResolver`, and
`GlobalFontSettings.FontResolver` throws once a font has been used — which is also why
`Backends.EnsureRegistered` rather than a demo sets `TextShaper` and `FontFallback`, and why no
demo's page count may depend on either); **its fonts, images and sources are embedded resources, not content files** (a referenced
project's content items do not reach the referencing project's output directory); and **a demo whose
output `Save` would destroy overrides `PdfDemo.Save`** — `Save` rewrites a file from the object
model, which invalidates every signature and discards every earlier revision, so `Signing` writes
through `PdfSigner.Sign` and `Revise` through `SaveIncremental`.

`SampleApp` references `PdfPinata.HarfBuzz` and `PdfPinata.Signing` for one demo each. Neither
is a dependency the library forces on a consumer, and both are written out in the project file so
that what those two demos cost is visible.

`src/SampleBlazorWasm` is the Blazor WebAssembly sample (net10.0, in the solution):
`PdfPinata.ImageSharp4`, by `ProjectReference` for the licence-key reason above, or
`PdfPinata.ImagePastel` with `-p:PdfBackend=ImagePastel`, and `InMemoryFontResolver`,
registered in `Program.cs` before `RunAsync`, with Liberation Sans fetched
from `wwwroot/fonts`. `PdfPinata.Test` links its `SampleDocument.cs` and `EncryptedSample.cs` and runs
them in `Samples/BlazorWasmSampleTests.cs`. `src/SampleBlazorWasm.SmokeTest` is **not** in the
solution: a Playwright console app that serves the published `wwwroot` and checks the download, with
the sample's element ids and page count written out in it — change one, change the other.
**Publish the two backends to different `--artifacts-path` and `-o` folders**: a shared `obj`
gives the second publish the first one's SixLabors.Fonts, a different major, and still succeeds.

`PdfPinata.Rendering.Skia` draws a page that already exists onto an `SKCanvas`, picture, bitmap or
encoded image: `page.Render(canvas, options)` and `ToSKPicture`, `ToSKBitmap` and `ToImage` over it.
It is thin. The core's `Pdf.Rendering` interpreter does the PDF work, and `SkiaPageDevice` is a
`PageDevice` that sets each call's matrix on the canvas and draws. It references the core and
SkiaSharp alone, **not `PdfPinata.Skia`**, which is the backend for *writing*, and rendering needs
no backend registered. It is in `PACKAGES` and ships as a pre-release (#378).
`PdfPinata.Rendering.Skia.Tests` compares each page with Ghostscript's rasterization of the same
saved bytes at the same resolution, through `Helpers/Fidelity`: two explicit tolerances per test,
and the three PNGs under `TestResults/rendering-fidelity` when one is exceeded.
`docs/specs/page-rendering.md` is the design.

**ICC colour management is opt-in, and its engine is a package of its own.** By default a render
draws DeviceCMYK by complement and multiply and an ICCBased colour in its alternate, and reads no
profile. `PageRenderOptions.ColorManagement`, or the `colorManagement` argument of
`PageRendering.Render`, takes a `PageColorManagement`: the core decides which profile a colour is
in and under which rendering intent, and the object does the arithmetic.
`PdfPinata.Rendering.ImagePastel` supplies one, `IccColorManagement`, over
`PinataLabs.ImagePastel`'s managed ICC engine, with the FOGRA39L coated profile embedded as what
DeviceCMYK means where a document names no CMYK output intent
(`THIRD-PARTY-NOTICES.md` in that project carries the profile's zlib/libpng notice, and it has to
stay in the package). The core references no engine and neither does `PdfPinata.Rendering.Skia`.
**The package is in both `PACKAGES` lists**, and binds ImagePastel to one major, `[3.1.0,4.0.0)`,
as the ImageSharp backends bind theirs, so a new major is never taken by a routine update.

**The fidelity tests hand Ghostscript the same FOGRA39 file**, because its own default for
DeviceCMYK is a profile close to SWOP. `Helpers/Ghostscript.Configure` sets
`GS_OPTIONS=-sDefaultCMYKProfile=…` through the C runtime, `_putenv_s` on Windows and `setenv`
elsewhere: Ghostscript reads it with `getenv`, which does not see what
`Environment.SetEnvironmentVariable` sets. It applies to every test of that project, so a test
rendered with no colour management is compared with FOGRA39 and not with Ghostscript's default;
`SkiaPageRenderingTests` checks unmanaged DeviceCMYK by pixel instead. Ghostscript ignores a
document's output intent unless given `-dUsePDFX3Profile`, and page rendering does not.
`docs/specs/page-rendering.md`, item 14, has the measurements.

**JPX images are opt-in the same way, through a seam of their own.** `PageRenderOptions.JpxDecoder`,
or the `jpxDecoder` argument of `PageRendering.Render`, takes a `PageJpxDecoder`, which answers a
JPEG 2000 file's components and boxes *unapplied*; `PdfPinata.Rendering.ImagePastel`'s `JpxDecoder`
is one. The core applies ISO 32000-1 8.9.5 to them in `PageImages.Jpx.cs`, so a wrong colour,
palette or opacity is a fix in the core and a wrong sample is a fix in ImagePastel. It is a
separate option from `ColorManagement`, and the two meet only where a JP2 file embeds an ICC
profile. The test images are written by `src/PdfPinata.Rendering.Skia.Tests/Assets/Jpx/generate.py`.
Ghostscript ignores a `/ColorSpace` that overrides a JP2 file's colour box, so the fidelity test of
that compares with the same inks drawn from a raw codestream: `docs/specs/page-rendering.md`,
item 15, has that and the measurements.

**The exact inks of a CMYK JPEG are opt-in too.** `PageRenderOptions.JpegInkDecoder`, or the
`jpegInkDecoder` argument, takes a `PageJpegInkDecoder`, which is asked before the device's
`DecodeComponents` and only where that would be asked. If it declines or throws, the device is asked.
`PdfPinata.Rendering.ImagePastel`'s `JpegInkDecoder` sets `SmoothUpsampling` because the device
smooths; Ghostscript repeats samples, so **a subsampled CMYK JPEG differs from Ghostscript on
purpose**. `docs/specs/page-rendering.md`, "The inks of a CMYK JPEG", has the measurements.

**Page rendering reads an embedded TrueType font program itself, and an embedded CFF or Type 1
one through `PinataLabs.Typography`'s `FontProgram`.** `EmbeddedFontProgramGlyphSource` keeps the
PDF side alone: which glyph a code means by `/Encoding` and `/Differences`, and which a CID means.
So a CFF or Type 1 outline drawn wrong is a fix in Typography, and a wrong *choice* of glyph is a
fix here. A glyph source holds no data of its own. What it reads is kept by `RenderFontCache` under
the object it was read from, and `FontMemoryTests` fails a source that gains a field of any other
kind.
`docs/specs/typography-font-programs.md`, "What was built", has the rules and what #457 leaves.

**The demos are also the documentation website's code.** `docs-website/` is a Docusaurus site
(pnpm, Node 22) published to GitHub Pages by `.github/workflows/docs.yml`; `docs-website/README.md`
has the commands. It keeps no copies of code: a block written ```` ```csharp demo=Protect snippet=encrypt ````
is filled at build time with the lines between `// docs:begin encrypt` and `// docs:end encrypt` in
`ProtectDemo.cs`, and a missing excerpt fails the site's build. So **renaming or deleting a marker
line breaks a page**, and moving code across one changes what a page shows — grep `docs-website/docs`
for the excerpt's name first. `DemoSource` drops the marker lines from the source the app prints,
and `DemoSmokeTests` checks every excerpt is begun once and ended. The workflow also runs the
SampleApp and Ghostscript to put every demo's PDF and first page in the gallery, so a new demo in
`DemoRegistry` appears there with no further step; a page claims it with `demos: [Name]` in its
front matter. The old `docs/PdfPinata` and `docs/PinataLayout` pages now live on the site;
`docs/specs` stays where it is.

The core package deliberately carries no imaging dependency. Its one font dependency is
`PinataLabs.Typography` (PinataLabs' own; managed, Apache-2.0, `netstandard2.1` up), taken to
subset CFF fonts (#453). It reads font programs and resolves none, so a consumer still picks the
font stack through the seams below. Its `FontEmbeddingPermissions` shares a simple name with the
core's own, so take its types by alias rather than by `using` the namespace. All five seams are static, and
the first three throw a descriptive `InvalidOperationException` when read unset:

- `GlobalFontSettings.FontResolver` — an `IFontResolver`; backends supply `SkiaFontResolver` /
  `ImageSharpFontResolver`, both built on `Utils/FontResolverBase`, which scans the machine's font
  folders and throws in a browser. The core's `Utils/InMemoryFontResolver` serves fonts from bytes the
  app adds, needs no backend, and is what Blazor WebAssembly uses; its face names are per instance,
  because `FontFactory` caches a face by name for the whole process. Must be set before any font is
  created: the setter throws once one has been.
- `ImageSource.ImageSourceImpl` — an `ImageSource`; backends supply `SkiaImageSource` /
  `ImageSharpImageSource`. Must be set before any image is loaded.
- `GlobalFontSettings.GlyphOutlineProvider` — an `IGlyphOutlineProvider`; backends supply
  `SkiaGlyphOutlineProvider` / `ImageSharpGlyphOutlineProvider`. Wanted by `XGraphicsPath.AddString`
  and nothing else, so it can be set, replaced or cleared at any time. A provider takes its font
  bytes **through** `FontResolver` rather than resolving a family itself, or the two seams will
  disagree about which face a family means.
- `GlobalFontSettings.TextShaper` — an `ITextShaper`; `PdfPinata.HarfBuzz` supplies
  `HarfBuzzTextShaper`. **One of the two seams whose unset state is not an error**: reading it
  answers null, and then every path does what this library always did, one character to one `cmap`
  lookup to one glyph. It can be set, replaced or cleared at any time, and a shaper that returns
  null for a run has declined it rather than failed, so the unshaped result stands.
- `GlobalFontSettings.FontFallback` — an `IFontFallback`, which says which families to try for a
  character the chosen face has no glyph for. **The other seam whose unset state is not an error**:
  null means a missing glyph stays `.notdef`, exactly as it always was. `FontFallbackList` is the
  whole of what most documents need. Reading it answers the registered `FontResolver` when that
  resolver implements `IFontFallback` too, so a resolver that already knows what is installed need
  not be registered twice. **Nothing about coverage is looked at while it is null** — that is what
  keeps the common path free. The one reader that does anything when it is null is page rendering
  of a composite font with no font program, which then asks `DefaultCjkFamilies` for its ordering;
  nothing that writes or measures text does.

Note the asymmetry between the last two and `FontResolver`: a new member on `IFontResolver` would
break every consumer who has written one, and netstandard2.1 rules out a default interface method
Unity's runtime would accept. That is why capability keeps arriving as a seam of its own rather
than as a wider resolver, and it is the answer to "why is this not just on `IFontResolver`".

`PdfPinata.HarfBuzz` is a package of its own rather than a class in a backend, because shaping
must not oblige a consumer to pick an imaging backend — `PdfPinata.ImagePastel` is pinned to
SixLabors.Fonts 1.0.1 for licence reasons and cannot shape for itself. It takes `HarfBuzzSharp`
alone, not `SkiaSharp.HarfBuzz`. **The core also offers `TypographyTextShaper`**, a managed shaper over
PinataLabs.Typography for Blazor WebAssembly and Unity, which needs no native code. It is opt-in and
never the default: Typography#209 (a hostile font can make shaping run without end) and #206 are open,
and it ignores the run's language, so a Marathi run is not shaped as HarfBuzz shapes it
(`docs/specs/typography-font-programs.md` has the comparison).

**There are two ImageSharp packages, and `PdfPinata.ImagePastel` is the one to recommend.** It is
`PinataLabs.ImagePastel` 3.x, Pinata Labs' Apache-2.0 fork of ImageSharp 2.1.13, with SixLabors.Fonts
1.0.1: advisories fixed, no licence key, and a `netstandard2.1` build for Unity (#350).
`PdfPinata.ImageSharp4` (ImageSharp 4.x, Fonts 3.x, Six Labors Split License, `net8.0;net10.0;net11.0`) is
for those who want the line Six Labors supports; Pinata Labs maintains ImagePastel alone. It replaces
`PdfPinata.ImageSharp`, which bound the 2.1.x line that Six Labors ended with five advisories that
will never be fixed; do not bring that package back. A package is named for the major it binds to
and never moves to another, so a new licence never arrives through a routine update; each one's range
stops below the next major and it throws a named `InvalidOperationException` if another loads anyway.
**ImagePastel's types are in the `PinataLabs.ImagePastel` namespace and assembly, not
`SixLabors.ImageSharp`**: its 3.0.0 renamed them, which the issue that proposed the package did not
know. The backend types (`ImageSharpImageSource<TPixel>` and the rest, in `PdfPinata.Utils`) are the
same in both packages, but a file that names `Rgba32` or `Image` behind a shared test needs
`#if IMAGEPASTEL` around its `using`, and that is how the shared tests are written. A project may
reference ImagePastel and SixLabors.ImageSharp together without CS0433; it may not reference both
Fonts 1.x and Fonts 3.x. `docs/specs/imagesharp4-backend.md` records the decisions and what was left out.

**Their source is in `src/ImageSharpBackend`, not in either project.** Both compile it, the
4.x project defines `IMAGESHARP4` and the ImagePastel one `IMAGEPASTEL`; a call whose API differs
between the two, and the namespace of the imaging library, goes behind those constants, and everything else is shared as it stands, so a fix lands in both. The 4.x build sets its
decoder options to give 2.1.13's pixels, which ImagePastel 3.0.0 still decodes to (`ImageSharpDecodingParityTests` pins it) — an embedded ICC profile is kept, not applied — and draws a
colour glyph from its COLR v0 layers or plain outline, as 2.x does. **A JPEG is the one exception**:
ImageSharp 3 rewrote the decoder and the two differ by up to 2/255 per channel, so never promise a
byte-identical PDF across a switch for JPEG input.

Everything that turns a character into a glyph goes through the internal `Fonts/TextShaping` — both
`FontHelper.MeasureString` and `XGraphicsPdfRenderer.DrawString`, so that the glyphs measured are the
glyphs drawn. A shaper is handed a `ShapingFont`, not an `XFont`, because the typeface and font source
are internal; it carries the already-resolved face and its bytes, so a shaper cannot disagree with the
renderer about which file a family means. Advances are in **font design units**, read against
`ShapedRun.UnitsPerEm`.

Both of them also filter the same characters first, through `Fonts/TextNormalization`: **a tab is a
single space and every other character below 32 is dropped**, `\n` and `\r` included. It runs
*before* `ShapeText` in both callers rather than inside it, because both keep using the original
string afterwards — for the text a run stands for, for `/ToUnicode` and for the WinAnsi bytes — so a
shaper filtering underneath them would answer cluster indices into a string nobody else has.
`DrawString` normalizes once, before the `font.Unicode` branch, and returns early when nothing
survives. **It does not split on `\n`**: it draws one line and drops the newline, while
`MeasureString` still splits and reports several — the one remaining disagreement, pinned on purpose
by `TextStateOperatorTests.ALineFeedIsAbsorbedByDrawStringWhileMeasureStringStillReportsTwoLines`.
Multi-line text is `XTextFormatter`'s job and PinataLayout's, and both split before `DrawString` is
reached.

Both of those call `TextShaping.ShapeText`, not `TextShaping.Shape`: a *string* is not a run, and
`ShapeText` is where it is cut into runs — one direction and one script each — and each is shaped on
its own terms. It answers a `ShapedText`, a list of `ShapedSegment` in **visual order**. Drawing them
back to back is all that reordering takes, because PDF has no notion of direction: a show-text
operator paints glyphs at the pen and moves the pen along. **A string of characters all below
`U+02B0` skips itemisation entirely** — everything there is Latin or Common and left to right, so
there can only be one run — which is what keeps the common path free of a bidi resolution and a
string copy, and what kept every existing golden image exactly where it was.

**`ShapedGlyph.Cluster` is load-bearing.** It is the character↔glyph map, and three separate things
read it. `CMapInfo.AddShapedRun` — which *replaces* `AddChars` on the Unicode path, because the
characters' own glyphs are not the ones drawn — records both the glyphs to embed and give widths to
and what each of them stands for. `PdfToUnicodeMap` writes a one-character glyph as a `bfrange` and a
several-character one as a `bfchar`, because a `bfrange` destination is a single code and cannot say
that one glyph swallowed two characters. And `XGraphicsPdfRenderer.ShowTextOperators` reads it to put
a word spacing after the space's *last* glyph rather than at the space's character index.

A glyph a shaper wants displaced is written as `-dx … +dx` inside a `TJ` array for the horizontal and
with `Ts` for the vertical — nothing else in the renderer writes `Ts`, so it is zero on entry and is
put back. A run needing no displacement is still a plain `Tj`, which is what keeps every existing
document byte-identical.

## Bidi and script itemisation

`src/PdfPinata/Text/` holds the Unicode Bidirectional Algorithm (UAX #9), script itemisation
(UAX #24) and the Unicode Line Breaking Algorithm (UAX #14). Pure text processing, no font and no backend, which is why it is in the core rather than
behind the shaping seam. `TextItemizer.Itemize` is the entry point worth knowing: it hands back runs
that are each one direction **and** one script, in the order they are drawn — which is exactly what
`ITextShaper.Shape` takes. `TextShaping.ShapeText` is its one caller inside the library, and through
it every `DrawString` and every `MeasureString` reorders.

**A joining control is inside a run, not between two.** U+200C and U+200D are bidi class `BN` and so
removed by rule X9, which is right for ordering and was wrong for shaping — they are exactly the
characters that tell the face how the letters either side of them join. `BidiResult.Runs` therefore
reaches over one rather than breaking at it, and `TextShaping.Unshaped` skips it explicitly so that
no glyph is drawn for a character that is zero width by definition. Both halves are load-bearing, and
it is only those two characters, not the whole of `BN`: `UnicodeProperties.IsJoiningControl` says
which, and widening it would change what existing documents look like.

**Reordering is not shaping, and does not need a shaper.** `TextShaping.Unshaped` reverses a
right-to-left run, because `ShapedRun` promises visual order and the renderer relies on it — so a
consumer who takes no HarfBuzz dependency still gets Hebrew and Arabic the right way round, unjoined.
That is the older half of the complaint in `empira/PDFsharp-1.5#144` and it is fixed in the core.

A layout engine that places each word itself has to order them, and two do. `XTextFormatter` hands
whole lines to `DrawString` for every alignment but one, so only justifying needed changing.
`src/PinataLayout.Rendering/ParagraphRenderer.cs` draws one show-text operator per leaf and needed the
most: **it walks each line twice**, once with `probing` set to learn how wide every leaf is without
drawing anything, then again for real with each leaf placed where the bidirectional algorithm says.

Both order a word by **the leftmost position any of its characters ends up at**, not by its first
character — a right-to-left word's first character is its rightmost. That is also what keeps an
English phrase inside a Hebrew sentence in its own order, where reversing the line turns it round.

Two things about the PinataLayout pass are load-bearing. **The second walk is still in the order the
leaves were written** — only the x changes — so the marked content stays in reading order, which
is what a structure tree is for; `TheMarksStayInTheOrderTheTextIsRead` asserts both orders at once.
And **a line with a tab in it is reordered one segment at a time** — the tabs stay put and the text
between them is ordered on its own — with the tab-width list replayed for the second walk, and
`RenderTab` drawing nothing while `probing`. While reordering, the underline, strikethrough and
hyperlink rules are drawn per leaf rather than per stretch, or one rectangle would run backwards
across the line.

`ParagraphFormat.TextDirection`, `XTextFormatter.TextDirection` and `XStringFormat.TextDirection`
all take `BidiParagraphDirection` — one type, not three saying the same thing.
`Drawing/Layout/BidirectionalLayoutTests.cs` and `src/PinataLayout.Rendering.Tests/BidirectionalParagraphTests.cs`
pin the two engines.

The character property tables are **generated and checked in** — `tools/UnicodeTableGenerator`,
deliberately outside `PdfPinata.slnx` so the build and CI never see it, run by hand on a Unicode
bump. Read its README before touching them; the short version is that `DerivedBidiClass.txt`'s
`@missing` lines live inside comments, are not all `Left_To_Right`, and are what make unassigned code
points in the Hebrew and Arabic blocks default to `R` and `AL`.

Everything is pinned to **Unicode 17.0.0**, and four things move together on a bump: the generated
bidi and script tables, the generated line-break tables (`LineBreakClass.g.cs` and
`LineBreakFlags.g.cs`), the gzipped conformance suites in `src/PdfPinata.Test/Assets/Unicode/` —
`BidiTest.txt.gz`, `BidiCharacterTest.txt.gz` and `LineBreakTest.txt.gz` — and the version asserted
in `UnicodePropertyTests`, which covers all of them. Bumping one without the others tests one
Unicode against another's expectations. The generator writes every table in one run; the line-break
rules themselves are code, so read the new UAX #14 against `LineBreakAlgorithm` as well — 17.0.0
added the class HH (the en dash is one), and Unicode 18 changes LB12a. **The SASLprep tables,
`Pdf.Security/SaslPrepTables.g.cs`, stay at Unicode 3.2 and are not part of a bump**: RFC 3454 fixes
that version, and a newer one would change which bytes a password stands for.
`tools/SaslPrepTableGenerator` writes them, and `docs/specs/pdf-2.0.md`, "AES-256", has the rest.

`BidiConformanceTests` runs `BidiTest.txt` and `BidiCharacterTest.txt` in full — 861,948 cases, about
two seconds — as one `[Test]` per suite rather than a test per case, because half a million test
cases is a denial of service on the runner rather than a test run. If a change to the algorithm
breaks something, that is what says so, and it reports the failing case in UAX #9's own rule terms.

`docs/specs/text-shaping-and-bidi.md` has the rest, including what is still missing: font fallback,
the measurement paths, and the DOM property.

**PinataLayout decides a line break between two runs of formatting by UAX #14.**
`ParagraphRenderer.IsJoinedTo` asks `LineBreakAlgorithm.IsBreakAllowedBetween` about the seam,
reading up to 32 code units of each leaf and, for a leaf of one character, as much of the leaf
beyond it — which is what tells a word-initial hyphen (LB20a) from one inside a word. A symbol is read as its
character, an image as U+FFFC, a field as a letter. A footnote reference, a bookmark, an empty
text and a symbol that draws nothing (a paragraph break inside a run) are *read through*: U+034F, a
CM, so never broken before, and the seam after them is decided by the nearest leaf before them that
has text — **walk past them, never read one as the context of another**, or two in a row become a
letter by LB10 and the character before them is lost. Three
things are deliberately not the default algorithm, and all are load-bearing. **A Thai, Lao, Khmer or
Myanmar letter is asked about as an ideograph** (`LineBreakTailoring.SouthEastAsianAsIdeographs`),
because LB1 makes it AL without a dictionary and would join every seam in a Thai paragraph. **A
Hangul syllable is asked about as a letter** (`HangulAsAlphabetic`), because Korean breaks at its
spaces and the default rules would break a word between two runs. And
**a boundary inside one run after a hyphen-minus is not a seam** and still breaks, though UAX #14
would join "44-1": breaking *inside* a run — at blanks, hyphens and zero-width spaces, never
between ideographs — is untouched, and moving it is the follow-up, because it moves where existing
documents break (`NoBreakSpaceAcrossRunsTests`' five-line citation is the pin).
`LineBreakConformanceTests` runs `LineBreakTest.txt`'s 19,338 cases as one `[Test]` with no
tailoring and nothing skipped, and reports a failure by the rule the suite names.
`docs/specs/line-breaking.md` has the rest.

`PdfPinata.Signing` is the one package that does **not** multi-target `netstandard2.1`, and the
one that carries a dependency the core deliberately refuses: `System.Security.Cryptography.Pkcs`,
which ships in the runtime but not in the reference pack and so needs a version-matched
`PackageReference` per leg. The core's own `Pdf.Signatures` namespace holds all the PDF machinery —
the placeholder, the byte range, the patching — and no cryptography at all, behind the `IPdfSigner`
seam. `docs/specs/digital-signatures.md` says why that split is where it is.

`PdfPinata.EInvoice` is the opposite kind of package: no dependency of its own, all three target
frameworks, and one class over machinery the core already had. `FacturXInvoice.AttachTo` names the
attachment `factur-x.xml`, relates it as `/Data`, claims PDF/A-3 and writes the XMP extension schema
that declares the four `fx:` properties the packet then uses. **That declaration is what only veraPDF
can check** — a packet writing `fx:DocumentType` without declaring it fails PDF/A for its metadata
rather than for its invoice — which is why `pdfa-3b-facturx` in the corpus is built through this
package rather than by hand, and why a change to what the packet says has to be validated rather than
unit-tested. The hook it writes through is *chained*, because `PdfDocument.CustomizeMetadata` is a
single property and assigning over it drops whatever the caller put there.
`docs/specs/pdf-a-conformance.md` has the rest.

`ImageSource` is a trap for the eye: the file is `src/PdfPinata/Drawing/ImageSource.cs` and it ships
in the **PdfPinata** assembly, but its namespace is `PinataLayout.DocumentObjectModel.Shapes`.
Registering it needs that `using`, from code that otherwise has nothing to do with PinataLayout.

## PDF object model and IO

`PdfItem` is the root of everything. Types derived from `PdfItem` but not from `PdfObject` are
simple types and **must be immutable** — `PdfName`, `PdfString`, `PdfInteger` and friends. `PdfObject`
adds identity and indirect references; `PdfDictionary`/`PdfArray` compose them.

`PdfReader.Open` takes a `PdfDocumentOpenMode` that decides far more than access: `Modify` reads
everything into memory and lets pages be inserted or deleted but not extracted, `Import` allows
extraction but no modification, `ReadOnly` preserves the original internal structure, and `Append`
is `Modify` that keeps the bytes and the numbers so a revision can be appended.

**That mode is now enforced where it is named, and it used to enforce nothing.** `CanModify`
returned `true` unconditionally with the real check commented out beside it, so the twelve
operations that guarded on it — the page-tree methods, `Save`, and the `Version`, `PageLayout` and
`PageMode` setters — read exactly like a mode check and let everything through. It is `!IsReadOnly`
now, so there is **one question, asked one way**: `EnsureCanModify` on `PdfDocument`, which
`PdfPages`, `XGraphics.FromPdfPage` and `PdfPageResizer` all go through, and whose message names
both the mode the document was opened with and the modes the operation needs. Two of the twelve went
the other way and are the ones to remember: **`Close` is deliberately unguarded**, because it writes
only when the document was constructed on an output stream and a document read by `PdfReader` never
is; and **`PageCount` lost the second way of counting** that sat behind the same dead guard.
**`InformationOnly` is gone from the enum**, and the four remaining members now state their values
with **3 left vacant** — the compiler inlines an enum constant at the call site, so letting `Append`
slide from 4 to 3 to close the gap would have silently redirected every already-compiled caller into
the removed mode's place. An old assembly passing 3 gets a value the enum does not define, which
`IsReadOnly` answers as read-only: exactly what `InformationOnly` always did. Add a new member after
`Append`, never into 3. `OpenModeEnforcementTests` is the matrix of four modes against nineteen
operations, and `docs/specs/open-mode-enforcement.md` has the rest.

**A revision can be described twice, and both halves have to be read.** A hybrid-reference file
(ISO 32000-1 7.5.8.4) marks every object it keeps in an object stream *free* in its classic
cross-reference table and names a cross-reference stream in the trailer's `/XRefStm` that says
where they really are — so ignoring that entry is not a tolerant reading, it is reading a document
the compressed objects are missing from, silently, because a dangling reference is null by design.
`ReadHybridCrossReferenceStream` reads it **after the table of that revision and before its
`/Prev`**, for its entries alone: entries already in the table win, and the stream's own trailer and
`/Prev` are dropped, because the classic trailers are the chain of revisions. Nothing here *writes*
one — `PdfTrailer.WriteObject` deletes `/XRefStm` — so saving a hybrid file produces an ordinary
one. `docs/specs/hybrid-reference-files.md` has the rest.

**Strings and names are byte strings, one char per byte.** `Lexer` reads with
`(char)stream.ReadByte()`, `PdfEncoders.RawEncoding` converts back, and `PdfWriter` asserts
`ch < 256` on the way out. Nothing in the name path re-decodes to Unicode, so a name written in a
legacy code page keeps its bytes across a read/write round trip. Do not "fix" this by decoding to
UTF-8 — it breaks the writer. `LexerNameEncodingTests` pins the invariant down.

There are two independent lexers, and a change to one usually belongs in the other:

- `Pdf.IO/Lexer.cs` + `Parser.cs` — the document body, reading from a `Stream`.
- `Pdf.Content/CLexer.cs` + `CParser.cs` — content streams, reading from a `byte[]`, with its own
  `Chars` and `CSymbol`. It is the older and rougher of the two; the document lexer usually has the
  guard the content lexer is missing.

`Parser` touches exactly one member of `PdfDocument`, `_irefTable`, and reaches it through
that table's own four members rather than through its backing `ObjectTable` dictionary. It still
needs *a* document — a `PdfObject` gets its number by looking itself up in one — but no longer the
one `PdfReader.Open` builds, so a test reaches it through `src/PdfPinata.Test/IO/ParserProbe.cs`:
a plain `new PdfDocument()`, a `MemoryStream` of hand-written bytes, and no `%PDF` header, no
cross-reference table, no trailer and no `startxref`. **That document is not empty**, though — its
information dictionary is object 1 before a byte is read, so a test writing its own objects numbers
them from two, or the entry it writes for object 1 is ignored in favour of the one already there.
`TolerantParsingTests` and `CrossReferenceStreamDecodingTests` are what the probe is for; the
`PdfReader.Open`-based tests beside them still cover the same logic through a whole file.

## PDF 2.0

**`document.Version >= 20` is the switch, and there is no other.** Nothing is 2.0 unless it was asked
for, and a change made for 2.0 must leave the output below it byte-identical. Do not add an option beside
the version, and do not key 2.0 output on the feature that raised it.

**A feature only 2.0 has raises the version, through `PdfVersionRequirements`**: `EncryptedAes256` by
name, a page's output intent, set or imported, a 2.0 structure type, a namespace of the caller's own and
a PDF/UA-2 claim. `/AF` does not, because PDF/A-3 has it at 1.7, and nothing a file came with does.
Raise it where the caller sets the feature. For a setting read only at save, raise it in
`PdfConformanceWriter.SettlePdf20`, which also refuses a PDF/A or PDF/UA-1 claim at 2.0. Both saves call
it, and then `PdfStructureBuilder.PlacePdf20Types`, **before anything is changed**, so a refused save
leaves the document as it was. Do not raise it later in a save: those checks have run by then.

**The version can be set last, after the pages are drawn, so nothing may ask it while drawing.** Three
places ask at the moment of writing or saving, and a new one should copy the nearest:

- As an entry is written: `/ProcSet` (`PdfResources.WriteDictionaryElement`) and a signature reference's
  `/DigestMethod`.
- In `PrepareForSave`: the 2.0 namespace and `/FENote`, structure destinations, `RequiredAppearances` and
  `StandardFontMetrics`. Each **takes its own work back at the next save**, because that one may be below
  2.0.
- As the save starts: a password alone means AES-256, and an RC4 level is refused (`PdfSecuritySettings`).

A full save also adds an XMP packet at 2.0. An incremental one does not, because a revision holds only
what the caller changed.

**What a file came with is kept**, deprecated or not, and typed or not. A file read as AES keeps its cipher
on a full save unless the caller asks for another. `docs/specs/pdf-2.0.md` has the decisions, the deprecation list and what is left out.

## The interactive layer

The part of a PDF a reader *does* something with. `docs/specs/interactive-layer-gaps.md` is the
inventory, and nine of its ten items are now closed; everything below is what a change in this area
has to know.

**An appearance-bearing annotation builds its own appearance.** `/Square`, `/Circle`, `/Line` and
`/FreeText` are drawn by a reader from `/AP` and from nothing else, so a well-formed one carrying a
rectangle and a colour rasterizes to nothing at all. Each class therefore draws itself — through
`XForm` and `XGraphics`, never by writing operators — and redraws from `OnAppearanceInvalidated`
whenever anything it is drawn from changes. **Asked for nothing, each one removes the appearance it
had** rather than writing an empty stream, or a border set back to zero stays on the page; a save at
PDF 2.0, which requires an appearance, then writes one that paints nothing. Tests for
these count pixels; asserting keys would pass on a document nobody can see.

**So does every field of variable text.** `PdfTextField` and, since #151, `PdfComboBoxField` and
`PdfListBoxField` draw into each of `Widgets` through `SetVariableTextAppearance`, which adds the
`/Tx BMC … EMC` bracket. Each draws in the size and colour its `/DA` names unless `Font`
or `ForeColor` is set, in the family that the `/DA` font's `/BaseFont` in the form's `/DR` names
(`DefaultAppearanceFont`, #353), and takes its background and border from each widget's `/MK` unless
`BackColor` or `BorderColor` is (`PdfAcroField.BackColorOf`/`BorderColorOf`) — an appearance hides
`/MK` from a reader, and those two properties answer only what was set on the object, so ignoring
`/MK` stripped the box from every field read from a file. **No field redraws on save**, text or
choice: a form read from a file keeps its own drawing until the caller changes the field, or calls
`PdfAcroField.RedrawAppearance` on it — the way to redraw after something the field reads but does
not own changes, such as an ancestor's `/V` it inherits (#340). Unlike a setter, which passes over a
drawing it cannot make, an explicit redraw throws when it cannot draw, and is refused where setting
the value is (`EnsureCanBeFilled`); a field kind that draws its own appearance overrides
`WhyAppearanceCannotBeDrawn` and `RenderOwnAppearance`. `PdfTextField` once had a `PrepareForSave`
override that redrew it, but nothing walks `/AcroForm` on save and it never ran; do not bring it
back without deciding to replace every appearance another program drew.
`/NeedAppearances` is no longer what makes a choice visible, and PDF/A forbids it. **Both lay their
text out as a viewer edits it** (#155): size and colour from `/DA` via `PdfAcroField`'s
`FontFromDefaultAppearance`/`ColorFromDefaultAppearance`, one line centred vertically two points in,
so the text does not move when the field takes the focus. A text field also wraps `MultiLine`, spreads
`Comb` over `MaxLength` cells, masks `Password` and honours `/Q`.

**Colours go into `/MK` as well as into the drawing** (#153). `BackColor` and `BorderColor` are on
`PdfAcroField` and write each widget's `/MK /BG` and `/BC` (plus `/BS`), and `Caption` on a push
button writes `/CA`. Only the key set is touched, so a widget keeps the `/MK` it came with. It
matters because the appearance stream is not what every viewer shows: pdf.js overlays its own inputs
styled from `/MK`, and **PDFium (Chrome, Edge) honours `/NeedAppearances` by discarding every drawn
appearance, buttons included** — which is why the `Forms` demo no longer sets it. Check it with
`pypdfium2` (`init_forms()`, `may_draw_forms=True`) and headless Firefox `--screenshot`; Ghostscript
alone shows only the appearance streams and hid both problems.

**`/Line` computes its own `/Rect`**, from `Start`, `End`, the width and how much the line endings
take — the opposite of `PdfSquareCircleAnnotation`, where the rectangle *is* the geometry. Assigning
`Rectangle` on one is overwritten rather than honoured. It also reads every property back out of the
dictionary, so it survives a round trip through the file, where `PdfSquareCircleAnnotation` keeps its
interior and border width in fields and does not.

**Both endpoints of a `/Line` are in default user space**, measured up from the bottom left, not the
top-left world space `XGraphics` draws in. `gfx.Transformer.WorldToDefaultPage` has an `XPoint`
overload for exactly this; the `XRect` one encloses rather than maps, so which corner a point became
is lost.

**A form field and its widget are always separate objects.** `PdfAcroField.AddWidget(page, rect)` is
the only way to put a field on a page, and it never merges the two dictionaries even though ISO
32000-1 12.7.3.1 allows it for a field with one widget — so a field that gains a second widget does
not change shape. `/Kids` holds **both** nested fields and widget annotations, and only the first
sort has a `/T`. **`Fields` lists the fields and `Widgets` the widgets**, both sorted by
`PdfAcroField.IsWidgetOnly` — walk whichever you mean, never the raw array as if it were one kind.
`PdfTextField` renders its value onto its `Widgets`, not onto the field. `AddWidget` on a field
read from a file *merged* with its widget separates the two first (`SeparateOwnWidget`); the field
keeps the keys in `FieldKeys` and everything else moves. **A check box's state is the field's
`/V`**; `Checked` sets each widget's `/AS` to it, or to `/Off` where the widget has no such
appearance. There is no longer a "twin widget" scheme that stored the state on the children.

**A field and an annotation are never made out of one another.** Type transformation points a
dictionary's reference at the new wrapper, so retyping a widget as a field took it away from
`page.Annotations`, and back again on the next read (#146). `PdfObject`'s transforming constructor
now throws when `Role` changes. A field **merged** with its widget is canonically the field;
`PdfAnnotation.FromDictionary` makes it one if nothing has yet and hands out
`PdfAcroField.WidgetView`, a `PdfWidgetAnnotation` built with the `PdfDictionary(viewed, View.Of)`
constructor, which shares the entries and the reference and takes neither over. Both halves are
load-bearing: which object a caller got used to depend on which collection was read first.
`docs/specs/field-and-widget-model.md` has the rest.

**A partial field name may not contain a period.** `Name = "name.full"` is refused, because a period
joins partial names into the path `Fields["name.full"]` looks a field up by — so writing one produces
a field that cannot be found. Nest the fields instead.

**The same collection is a form's `/Fields` and a field's `/Kids`, and `Add` writes `/Parent` for
the second.** ISO 32000-1 Table 220 requires the back-reference of a field that is the child of
another and forbids it of a root field, and the collection cannot tell which it is from the outside —
so `PdfAcroField.Fields` tells it, and `PdfAcroForm.Fields` leaves it unset. Every *lookup* walks
*down* from `/Fields`, which is why its absence went unnoticed; a reader assembling a field's full
name walks up. The one thing here that reads `/Parent` is **inheritance**: `/FT` and `/Ff` are
inheritable (Table 220), so `Flags` and the kind detection that picks a field's class both take the
field's own entry, or else the nearest ancestor's, through `PdfAcroField.InheritedFrom` — which
stops where a malformed chain first repeats. A file read from disk routinely says them once, on a
parent, and a child read on its own entries alone was a flagless `PdfGenericField`.

**A field's kind is written in `/Ff`, and the `Flags` setter puts those bits back.** `/Btn` is a push
button, a radio group or a check box by two bits and `/Ch` is a combo or a list box by one, so
assigning `Flags` outright would change the field's *type* behind the caller —
`new PdfComboBoxField(document) { Flags = Required }` used to write a list box, and only reopening
the file said so. `KindMask` and `KindFlags` are what each class declares; the other flags assign
normally, and `SetFlags` (internal) bypasses the whole thing because it only ever sets one bit.

**An appearance cannot be made of a rectangle under a point.** `XForm` throws below 1 in either
direction, so every class that draws its own appearance tests against 1 rather than against 0 and
removes the appearance instead. It bites a `/Line` most: a hairline lying flat is half its width
either side and no more.

**A text field's own appearance suppresses `/MK`.** An appearance is what a reader shows *in place
of* building one from the appearance characteristics, so `PdfTextField` removes `/AP` when it has no
background, no border and no value, and `BorderColor` exists so that a field which does draw itself
can still look like a field. `BackColor`, `ForeColor`, `Font` and `BorderColor` all redraw, as `Text`
does; they used to be read only when the value changed, which made them silent no-ops.

`PdfAcroForm.AddStandardFont` leaves `/Symbol` and `/ZapfDingbats` without an `/Encoding` — WinAnsi
would override the built-in one, and ZapfDingbats is how a check box draws its tick.

## Drawing

`XGraphics` is the drawing surface and holds an `IXGraphicsRenderer`; `XGraphicsPdfRenderer`
(`Drawing.Pdf/`) is the only implementation and emits content-stream operators. PinataLayout renders
through the same surface, so a layout fix lands in `PinataLayout.Rendering` and a drawing fix in
`Drawing.Pdf`.

Fonts are always embedded, with no setting to disable it. Both are subsetted, keeping
every glyph ID: TrueType by `Fonts.OpenType`, PostScript (CFF) outlines by `PinataLabs.Typography`. A weight or slant with no font file is
simulated by stroking or skewing.

**An image's two masks are alternatives, never a pair.** `PdfImage.InitializeNonJpeg` writes the
8-bit `/SMask` when any alpha is neither 0 nor 255 and the document is 1.4 or later, and the 1-bit
`/Mask` stencil only where that soft mask is *not* written — binary transparency, or a pre-1.4
document. Writing both is the shape this inherited from upstream and it made images disappear:
ISO 32000-1 Table 89 has `/SMask` override `/Mask`, and pdf.js obeys that, but Ghostscript and
macOS Quartz apply both, so the stencil's rounding of alpha at 128 threw away every pixel below it —
an image whose alpha lay wholly under 128 was embedded, referenced and invisible. That is
empira/PDFsharp#392, whose palette PNG was a red herring: both backends decode to BGRA whatever
the source format is, so this fork has no palette path to differ on. Judging this by the XObject's
keys is what hid it for so long — `TranslucentImageRenderingTests` rasterizes instead, and
`docs/specs/image-pixel-seam.md` has the measurements.

## Tagged output

**PinataLayout tags what it draws, and that is the default** — `PdfDocumentRenderer.TagContent` is `true`,
so every document it renders carries a structure tree. Two consequences bite immediately.
`PdfPage.Resize` refuses a tagged document, so code that renders through PinataLayout and then resizes has
to set `TagContent = false`. And a renderer that draws anything must say what it is drawing:
`Renderer.Tagger` hands out the scopes, content goes in `Tagger.Block`/`Container`/`Marks` and
decoration in `Tagger.Artifact`, and **anything inside an artifact scope is not tagged at all** — the
tagger counts depth and refuses, because a running head drawn by the paragraph renderer would otherwise
appear in the tree as a paragraph.

That refusal has a consequence worth knowing before you write a renderer: **`Tagger.Parent` is not
"the element I just opened".** A refused scope pushes nothing, so `Parent` still names what was
current before it — and a renderer that opened a scope and then wrote alternate text onto `Parent`
wrote it onto an unrelated element. Take the element from the `out` parameter of `Tagger.Block` /
`Tagger.Container` instead, and treat null as "not tagged".

`docs/specs/tagged-pdf-accessibility.md` has the rest, including why an element is keyed by its DOM
object rather than built per render pass.

## Multi-targeting

Every shipped package targets `netstandard2.1;net8.0;net10.0;net11.0` except `PdfPinata.Signing` and
`PdfPinata.ImageSharp4`, whose dependencies have no netstandard build. `netstandard2.1` exists
**for Unity**, whose scripting runtime cannot consume a `net8.0` assembly — check with the
maintainer before dropping it. Three consequences:

- **Flate data has two implementations.** `Pdf.Filters/ZlibCodec.cs` is the runtime's `ZLibStream`, and
  `ZlibCodec.SharpCompress.cs` replaces it on netstandard2.1, which has none; a change to one usually
  belongs in the other. No test project runs the netstandard2.1 leg, so `SharpCompressZlibCodecTests`
  compiles the second by link, and `-p:UseSharpCompress=true` runs a whole suite on it (use an
  `--artifacts-path` of its own). **Neither inflater reports a stream that is cut off**, which is
  what `EndNotingStream` is for.
- `Directory.Build.props` sets `LangVersion=latest` for every leg, or the netstandard2.1 leg would
  compile shared source as C# 8. This unlocks *syntax* only. Anything needing a BCL type
  netstandard2.1 lacks (`IsExternalInit` for records and `init`, `RequiredMemberAttribute`,
  `InlineArray`) still fails as a missing-predefined-type error, and has to be polyfilled.
- **Types** come from PolySharp, referenced in `Directory.Build.props` for the netstandard legs
  alone (the generator's netstandard2.0 included) with `PolySharpIncludeRuntimeSupportedAttributes`
  on, for `DynamicallyAccessedMembers`. It generates `internal` source for what each compilation
  lacks, so every assembly gets its own copy and the net8.0, net10.0 and net11.0 legs get nothing. **Members**
  — a throw helper, a span overload — PolySharp never supplies; those are C# 14 static extension
  members in `src/Polyfills/`, compiled into the netstandard2.1 leg only. Write shared source the
  modern way and add to one of the two, rather than fencing a line with `#if` or a pragma.

**Every leg is built with the .NET 11 SDK.** `global.json` pins `11.0.100`
and rolls forward to a later feature band, so every build — every leg, and CI and the release
workflows, which install the SDK `global.json` names — uses it, and `LangVersion=latest` means
C# 15 on every leg. `PdfPinata.Signing`'s net11.0 `System.Security.Cryptography.Pkcs` is `11.0.1`,
so no stable package depends on a prerelease one. Like `-f net8.0`, a
solution-wide `-f net11.0` fails with NETSDK1005, because the net10.0-only projects have no such
leg; run the six multi-targeted test projects one by one.

## Tests

`TestBackendSetup` is a `[ModuleInitializer]` that registers the Skia backend and Ghostscript for
the whole assembly — individual tests do not set up backends. `PdfPinata.ImageSharp4.Tests` has its
own, registering the ImageSharp 4.x backend instead, so a linked test that goes through a seam
exercises 4.x there. It configures Ghostscript too, and references Ghostscript.NativeAssets and
Magick.NET, for the one linked test that rasterizes a page (`ImageSharpGrayscaleJpegTests`).

`PinnedFontResolver` serves Liberation Sans (Arial metrics) from `Assets/Fonts` instead of the
machine's fonts, because glyph widths decide where a line wraps and therefore what a layout
assertion sees. A test needing its own font calls `PinnedFontResolver.Register` rather than
swapping the resolver out from under everything else running beside it.

`[Test, GoldenImage]` marks tests comparing against checked-in reference images; `GoldenImage` is a
`SkipAttribute` that skips with a reason when Ghostscript cannot rasterize on the current machine.
Anything that rasterizes is marked `[Rasterizing]` — ImageMagick drives one in-process Ghostscript,
so a second concurrent rasterization silently falls back to an executable that may not be installed.

TUnit runs everything in parallel unless told otherwise, and the four static seams a test may
change are each guarded by an attribute in `Helpers/` deriving from `NotInParallelAttribute`:
`[Rasterizing]`, `[ClockSensitive]` and `[GlyphOutlineSensitive]` carry no key, so each of their
tests runs alone, as the xUnit collections with parallelization disabled did; `[TextShaperSensitive]`
carries one, so its tests keep out of each other's way and nobody else's. Put a new test touching
one of those seams under the matching attribute.

Ghostscript comes from `Ghostscript.NativeAssets` on Windows. Linux and macOS shell out to the
system `gs`, so those tests need `apt-get install ghostscript` / `brew install ghostscript` locally.

Assertions use **AwesomeAssertions**, a FluentAssertions fork — the API is the same, the `using` is
not.

## Conventions

Commit subjects describe the behaviour change in plain prose, in the imperative, without a
conventional-commit prefix: *"Read a hex string by the digits in it rather than by what follows
them"*, *"Follow a composite glyph down to the glyphs it is really drawn from"*. Bodies explain what
was wrong and why the new way is right. Pure housekeeping does use `chore:` / `refactor:`.

Sources use file-scoped namespaces. `.editorconfig` enforces a final newline — a bulk conversion
once stripped it from 725 files, and every later diff touching the end of a file showed the damage.

`docs/specs/` holds design notes for this fork's features, each tied to an upstream issue number,
recording what was built and what was deliberately left out. Read the relevant one before extending
that feature area.

## Agent skills

### Issue tracker

GitHub Issues on **PinataLabs/PdfPinata** (the `upstream` remote), not the fork; pass
`-R PinataLabs/PdfPinata` to every `gh` call. See `docs/agents/issue-tracker.md`.

### Triage labels

The five default roles, each label named for its role (`needs-triage`, `needs-info`,
`ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context; design decisions live in `docs/specs/` rather than `docs/adr/`. See
`docs/agents/domain.md`.
