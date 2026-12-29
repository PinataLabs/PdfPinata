# Proposal: rendering HTML and CSS to PDF

**Status: a proposal and research note. Nothing here is built.** Written 30 December 2026 against
PdfPinata `1293f150`. The projects it describes move quickly, so each finding names the version or
commit it was read at, and should be read as true on that date.

The goal is to render HTML, and later HTML with JavaScript, from .NET with full CSS fidelity for the
`print` and `screen` media, and to hand the result to PdfPinata as PDF. It should live outside the
core library, and lean on existing libraries where it can.

| item | what | status |
|---|---|---|
| 0 | Spike: a PeachBrackets canvas that writes through PdfPinata | proposed |
| 1 | Public API in PdfPinata for glyphs, font bytes, gradients and compositing | proposed; #662, in nine tickets |
| 2 | `PdfPinata.Html` preview package: print media, one call from HTML to pages | proposed |
| 3 | Conformance harness, links, outline, forms, tagging, PDF/A and PDF/UA | proposed |
| 4 | Closing CSS gaps, upstream | proposed |
| 5 | Screen media and raster output | proposed |
| 6 | JavaScript | proposed |

---

## Recommendation

**Do not write a CSS engine. Build `PdfPinata.Html` on PeachBrackets**, the HTML, CSS, SVG and MathML
engine inside PeachPDF, published as its own package with no PDF dependency. `PdfPinata.Html` supplies
a canvas that writes through PdfPinata, and a public API of its own that shows no PeachBrackets type.
Prove this with a short spike before committing to it.

The reason is size. A managed engine that paginates, does block, inline, float, table, flexbox, grid
and multi-column layout, implements CSS paged media, runs scripts through Jint and is checked against
web-platform-tests already exists, under BSD-3-Clause, behind a paint interface meant to be
implemented by others. Writing a second one is years of work to arrive where that one stands today.

This goes against the preference for AngleSharp. PeachBrackets does not use it. AngleSharp is the
right base if we write our own engine, and "Options considered" says what would make us do that.

If all that is wanted is HTML to PDF today, the cheapest answer is to use the PeachPDF package as it
is and open its output with PdfPinata to sign, merge or stamp it. `PdfPinata.Html` is worth building
for one PDF writer, one conformance story, and HTML drawn into a PdfPinata document alongside other
content.

---

## What has changed since this was refused

[`nice-to-have-inventory.md`](nice-to-have-inventory.md) records that converting HTML and CSS to PDF
"was assessed and refused", because "the libraries that win at it embed a browser". Both halves of
that were reasonable. What has changed is that managed engines with modern CSS and paged media now
exist without one ([PeachBrackets][pb-docs], [NetPdf][netpdf]), and the first is large and measured. The refusal of
*writing* an engine still stands, and this note agrees with it.

---

## PeachPDF and PeachBrackets

Read at [`f232677`][peach] (27 December 2026); latest release 0.10.2, 15 December 2026.

### Lineage and licence

The architecture document says the engine "originally derived from [HtmlRenderer][htmlrenderer]" and
has "since been substantially rewritten" ([architecture, Lineage][peach-arch]). PeachPDF is
BSD-3-Clause. It embeds a PDF writer derived from PdfSharpCore (MIT), a CSS parser adapted from ExCSS
(MIT), and glyph hinting and CFF code ported from FreeType under the FreeType licence, which carries an
acknowledgement requirement ([third-party licences][peach-tpl]).

### Pipeline

| stage | what does it |
|---|---|
| HTML parsing | MimeKit's `HtmlTokenizer`, with the engine's own tree construction after the HTML Standard ([architecture][peach-arch]) |
| DOM | its own, `PeachBrackets.Dom` |
| CSS parsing and cascade | its own, derived from ExCSS; typed computed style generated from a property list |
| Box tree and layout | `CssBox`, with separate block/inline, flex, grid, table and column engines |
| Pagination | fragmentation during layout with break tokens, producing an immutable fragment tree |
| Painting | the fragment tree onto `PeachDrawing.Core.Canvas`, an abstract class |
| Fonts, shaping, bidi, hyphenation | its own, `PeachDrawing.Text` |
| Images | `PeachImage` (MIT, by the same author) |
| PDF output | `PeachDrawing.PDF` |

The public surface is `HtmlDocument`: `LoadAsync`, `LayoutAsync`, `PaintPageAsync`
([PeachBrackets guide][pb-docs]). It also hands a host a format-neutral model of links, bookmarks and
form fields, and a structure tagging seam, `IStructureTagSink`. The canvas has backends for PDF, SVG,
a managed raster, Skia, Win2D and CoreGraphics, and the guide describes writing your own
([PeachDrawing.Core][pd-core]). This is the reuse point for us.

[The PeachBrackets page on peachpdf.net][pb-site] describes the same thing: the engine inside PeachPDF
"packaged on its own", pre-1.0, with a public API that "may change between releases".

### What it supports

From [the support matrix][peach-css] and the README: flexbox, grid, multi-column, tables, floats,
positioning, transforms (2D and 3D), gradients including conic, filters and blend modes, `@page` with
named pages and margin boxes, `string-set` and running elements, footnotes and page floats,
`break-*`, `@font-face`, container queries, shadow DOM, SVG, MathML, custom properties and
`calc()`. It tags output, claims PDF/UA-1 and UA-2 and PDF/A, and writes AcroForm fields. These are
the project's claims. This research did not render anything with it.

`MediaType` is `Print` or `Screen`, and decides two things at once: which `@media` rules match and
whether there are pages. `Screen` lays the document out as one continuous surface
([guide][pb-docs]). There is no option for screen styles on paged output, which a browser offers and
Playwright exposes ([`PdfAsync`][playwright]).

### How it is tested

A runner executes web-platform-tests reftests for CSS 2, flexbox, grid, tables, positioning,
backgrounds, colour, values, text, transforms, multi-column, lists and MathML, and CI fails when a
module passes fewer tests than a recorded floor ([testing][peach-test]). Floors at `f232677`, at WPT
commit `33926aca`, include: CSS 2 flow 1876, grid 944, CSS text 935, flexbox 606, transforms 577,
CSS 2 positioning 507, backgrounds 425 ([`wpt-floors.json`][peach-floors]). They are counts, not
rates; no published pass percentage was found. Reftests that need script are skipped unless the
scripting host is on.

### Activity, maintainers, limits

632 stars, 196 open issues, 1390 merged pull requests, about 650 commits since 1 October 2026. One
person leads it: 1700 commits, then an AI account with 368 and a second human with 117. Open issues at
this date are mostly edge cases, for example right-to-left inline boxes being placed out of order
([#2595, #2596][peach-issues]), tables ignoring `width: max-content` (#2605), and small table rows
splitting between lines at a page edge (#2618).

**It targets `net10.0` and `net11.0` only.** The 0.9 series still targets `net8.0` but receives
security and crash fixes alone ([0.10.0 release notes][peach-rel], [support policy][peach-support]).

### What to learn from it, and what it makes hard

Reuse: the fragment tree as the boundary between layout and paint; fragmentation decided during layout
rather than by slicing a tall page; WPT floors as a ratchet; a canvas contract with optional raster
fallback members that all default to "not supported".

Hard for us: it owns its whole text stack, so PdfPinata's shaping, bidi and fallback seams would be
unused. Its layout cannot be reached from outside; everything behind `HtmlDocument` is `internal`, so a
missing CSS feature is fixed upstream or in a fork of roughly 250,000 lines.

---

## The AngleSharp family

Read at AngleSharp [`d6f399d`][as] and AngleSharp.Css [`2b90b9c`][acss].

| package | latest stable | licence | targets | gives |
|---|---|---|---|---|
| [AngleSharp][as] | 1.11.4 | MIT | netstandard2.0, net8.0, net10.0, .NET Framework | HTML5 parser, DOM, selector matching |
| [AngleSharp.Css][acss] | 1.6.2 | MIT | same | CSS parser, CSSOM, cascade, computed style, media queries |
| [AngleSharp.Js][asjs] | 1.3.1 | MIT | same | Jint bound to the DOM, event loop |
| [AngleSharp.Io][asio] | 1.4.0 | MIT | same | loaders for HTTP and files, further requesters |

AngleSharp.Css is no longer a prerelease: it has had stable 1.x releases through late 2026, eight
of them since 1 November. Both main assemblies set `IsAotCompatible`. One maintainer wrote nearly all of
it.

**None of them lays anything out.** There is no box tree, no text measurement, no line breaking and no
pagination. The "render tree" AngleSharp.Css offers is the DOM with computed styles. Its own rule
documentation says "runtime behavior (rendering/layout) is outside scope" ([supported rules][acss-rules]),
and container query sizes that need layout have to be supplied by the host.

### How good the cascade is

`ComputeCurrentStyle` and `GetComputedStyle` were probed with a scratch program on 1.6.2 (Release,
`net10.0`), and the `@page` cases again on 1.7.0-beta.490.

Correct in the probes: inheritance; `em`, `rem` and viewport units; `var()` with fallbacks and cycles;
`calc()`, `min()`, `clamp()`; `@layer` order, unlayered precedence and `!important` reversal;
`:is`, `:where`, `:has`, `:nth-child(… of …)`; nesting; `@media` by device category and width;
`@supports`; a container query against a fixed width; a user-agent style sheet and presentational
hints; logical margins under `dir=rtl`; `oklch()`, `color-mix()`, grid shorthands.

Wrong or missing in the probes:

| probe | result on 1.6.2 |
|---|---|
| `all: unset` | ignored |
| `display: revert` | ignored; the previous author value stayed |
| `color: revert-layer` | ignored; the layered value was not restored |
| `page: chapter` | value comes back empty |
| `string-set` | dropped |
| `@page :first` with a margin box | selector and margin box both lost (fixed in the 1.7.0 beta) |
| `@page { size: A4 landscape }` | dropped unless unknown declarations are kept |
| a property nothing sets | absent from the computed style rather than its initial value |

Speed was not a concern: 10,000 elements against 2,000 selectors parsed in 155 ms and styled in
247 ms, allocating 30 MB; against 6,000 selectors, 282 ms and 346 ms. One run on one machine.

**Verdict.** It is a good general cascade that is improving fast, and it is not yet a print cascade.
The failures fall on exactly the paged media properties this work is about. [NetPdf][netpdf], a
managed HTML to PDF engine built on AngleSharp, carries a CSS preprocessor to recover declarations
AngleSharp.Css drops and has its own cascade resolver (`src/NetPdf.Css`). It pins the older 1.1.2, so
some of that is now unnecessary, but it is the best evidence of what building on the package involves.
An engine of ours would use AngleSharp for parsing, DOM and selectors, and should expect to own the
property layer: typed values, initial values, the CSS-wide keywords and every paged media property.
[ExCSS][excss] (MIT, netstandard2.0 and 2.1, 4.3.3) is a parser only, with no cascade.

---

## The rest of the landscape

### .NET

| project | licence | approach | note |
|---|---|---|---|
| [HtmlRenderer][htmlrenderer] | BSD-3 | managed, "HTML 4.01 and CSS level 2" | 1.6.1 (July 2026); `HtmlRenderer.PdfSharp` draws through PDFsharp 6 and `System.Drawing.Common`. PeachPDF's ancestor |
| [NetPdf][netpdf] | Apache-2.0 | managed engine on AngleSharp, HarfBuzz, SkiaSharp; own PDF writer | `net10.0`; 1.2.0; about 128,000 source lines; one maintainer, last commit 1 October 2026. No scripting, subgrid or forms ([matrix][netpdf-matrix]). No paint seam |
| [iText pdfHTML][itext] | AGPL or commercial | managed CSS layout | the licence rules it out as a dependency |
| [QuestPDF][questpdf] | dual, free under USD 1M revenue | C# layout API, no HTML | positions itself as the alternative to HTML conversion |
| [Aspose.HTML][aspose] | commercial | vendor's own headless engine | |
| [IronPDF][ironpdf] | commercial | embeds Chromium, per its vendor | |
| Select.HtmlToPdf | commercial | engine not verified | [package][selectpdf] says Windows only |
| [Puppeteer Sharp][puppeteer], [Playwright][playwright] | MIT | drive an installed or downloaded Chromium | the real competitor |
| [DinkToPdf][dinktopdf] over [wkhtmltopdf][wkhtml] | MIT over LGPL | QtWebKit | wkhtmltopdf is archived and [warns against untrusted HTML][wkhtml-status] |
| [Lite][lite] | MIT | experimental, AngleSharp plus SkiaSharp, for windows on screen | small |
| [Broiler.Browser][broiler] | Apache-2.0 | not examined | no stars at this date |

Chromium is improving at print: version 131 added `@page` margin boxes, though not `string-set`,
`target-counter` or footnotes ([Chrome][chrome-margins]). Embedding it is heavy to deploy and cannot
run in Blazor WebAssembly or in-process on Unity, which is why a managed engine is still wanted.

### Outside .NET

| engine | what to take from it |
|---|---|
| [WeasyPrint][weasy] (Python, BSD-3, v70.0) | a print engine of about 33,000 lines on top of Pango and fontTools. A plain pipeline: parse, cascade, formatting structure, layout into page boxes, stacking, draw ([architecture][weasy-arch]). Its [support page][weasy-support] is a model of honesty: flexbox "not deeply tested", grid "for simple cases", no 3D transforms. No JavaScript |
| [Prince][prince-js] (commercial) | the reference for print quality. Scripts are off by default; `Prince.registerPostLayoutFunc` allows another layout pass after a script reads the result |
| [Paged.js][pagedjs] (MIT), [Vivliostyle][vivliostyle] (AGPL) | paged media built in script on top of a browser |
| [Blitz][blitz] (Apache-2.0, beta) | the modular shape to copy: Stylo for style, Taffy for flex and grid, Parley for text, a swappable painter (`anyrender`) |
| [Servo][servo-wpt] | publishes WPT results per suite; a test with subtests scores the fraction passing |
| [Ladybird][ladybird] (BSD-2) | a from-scratch browser engine; useful to read, not to bind |
| [litehtml][litehtml] (BSD-3) | small layout engine that draws nothing and leaves painting to a `document_container` |

### Layout libraries for .NET

[TaffySharp][taffysharp] is a managed port of Taffy (flexbox, grid, block with floats), MIT, targeting
netstandard2.0 upwards, two months old with one author. [Yoga.Net][yoganet] is a managed port of Yoga,
MIT, `net8.0` upwards, last pushed April 2026, one author, described by its author as AI-ported.
Neither handles inline text, tables or fragmentation, which are the hard parts of this work.

---

## What "full CSS fidelity" means

CSS has no version number. The [CSS Snapshot 2026][snapshot] (22 June 2026) lists the modules that
make up its official definition and, separately, those less settled. Selectors 4, Fragmentation,
Display and Text are not in the official list, and Paged Media is a Working Draft. "Full" can only mean
a named set of modules at a measured pass rate.

Status is the latest published document per the [W3C API][w3c-api] on 30 December 2026. REC is
Recommendation; CR, Candidate Recommendation snapshot or draft; WD, Working Draft.

| tier | module | status |
|---|---|---|
| 1, a document at all | [CSS 2.2 visual formatting](https://www.w3.org/TR/CSS2/) (2.1 is the REC) | REC 2011 |
| 1 | [Cascade 4](https://www.w3.org/TR/css-cascade-4/), [5](https://www.w3.org/TR/css-cascade-5/) | CR |
| 1 | [Values 4](https://www.w3.org/TR/css-values-4/), [Variables](https://www.w3.org/TR/css-variables-1/) | WD, CR |
| 1 | [Selectors 4](https://www.w3.org/TR/selectors-4/) | WD |
| 1 | [Box 3](https://www.w3.org/TR/css-box-3/), [Sizing 3](https://www.w3.org/TR/css-sizing-3/), [Display 3](https://www.w3.org/TR/css-display-3/) | REC, WD, CR |
| 1 | [Inline 3](https://www.w3.org/TR/css-inline-3/), [Text 3](https://www.w3.org/TR/css-text-3/), [Text Decoration 3](https://www.w3.org/TR/css-text-decor-3/), [Fonts 4](https://www.w3.org/TR/css-fonts-4/) | WD, CR, CR, WD |
| 1 | [Backgrounds 3](https://www.w3.org/TR/css-backgrounds-3/), [Color 4](https://www.w3.org/TR/css-color-4/), [Images 3](https://www.w3.org/TR/css-images-3/) | CR |
| 1 | [Tables 3](https://www.w3.org/TR/css-tables-3/), [Positioned Layout 3](https://www.w3.org/TR/css-position-3/) | WD |
| 1 | [Fragmentation 3](https://www.w3.org/TR/css-break-3/), [Paged Media 3](https://www.w3.org/TR/css-page-3/) | CR, WD |
| 1 | [Media Queries 4](https://www.w3.org/TR/mediaqueries-4/), [Conditional 3](https://www.w3.org/TR/css-conditional-3/) | CR |
| 1 | [Lists 3](https://www.w3.org/TR/css-lists-3/), [Counter Styles](https://www.w3.org/TR/css-counter-styles-3/), [Content 3](https://www.w3.org/TR/css-content-3/) | WD, CR, WD |
| 2, what authors use | [Flexbox](https://www.w3.org/TR/css-flexbox-1/), [Grid 2](https://www.w3.org/TR/css-grid-2/), [Alignment](https://www.w3.org/TR/css-align-3/), [Multi-column](https://www.w3.org/TR/css-multicol-1/) | CR, CR, WD, CR |
| 2 | [Writing Modes 4](https://www.w3.org/TR/css-writing-modes-4/), [Logical Properties](https://www.w3.org/TR/css-logical-1/) | CR, WD |
| 2 | [Transforms 1](https://www.w3.org/TR/css-transforms-1/), [Compositing](https://www.w3.org/TR/compositing-1/), [Overflow 3](https://www.w3.org/TR/css-overflow-3/) | CR, CR, WD |
| 2 | [GCPM](https://www.w3.org/TR/css-gcpm-3/) (running headers, footnotes) | WD |
| 2 | [SVG 2](https://www.w3.org/TR/SVG2/) | CR |
| 3, long tail | [Masking](https://www.w3.org/TR/css-masking-1/), [Filter Effects](https://www.w3.org/TR/filter-effects-1/), [Shapes](https://www.w3.org/TR/css-shapes-1/), [Page Floats](https://www.w3.org/TR/css-page-floats-3/) | CR, WD, CR, FPWD |
| 3 | [Nesting](https://www.w3.org/TR/css-nesting-1/), [Containment 3](https://www.w3.org/TR/css-contain-3/), [Transforms 2](https://www.w3.org/TR/css-transforms-2/) | WD |
| 3 | [MathML Core](https://www.w3.org/TR/mathml-core/) | CR |

### Size, honestly

Browser engines are built by large teams over decades. One narrow measure: Chromium's rewrite of
block fragmentation alone, inside an existing engine, took
[roughly three years][ng-frag]. PeachBrackets is about 250,000 lines of C#, with about 66,000 more in
its text engine and 440,000 lines of tests across the repository. NetPdf reached about 128,000 and
still lacks subgrid, scripting and forms. No project outside the browsers claims complete CSS, and
neither should we.

### Conformance target and measurement

1. **Web-platform-tests reftests**, ratcheted by floor per directory. At [WPT `268d47f`][wpt] the
   useful directories hold, counting test files other than references and support files: `CSS2` 9257,
   `css-grid` 2734, `css-text` 2040, `css-flexbox` 1491, `css-break` 1416 (73 print),
   `css-writing-modes` 1416, `css-transforms` 951, `css-multicol` 739, `css-backgrounds` 703,
   `css-page` 286 (240 print), `css/printing` 42 (41 print). Some of these are script tests rather than
   reftests. A [print reftest][wpt-print] is compared page by page on a 5 by 3 inch page with half
   inch margins; an ordinary [reftest][wpt-reftest] in an 800 by 600 viewport. A renderer must count a
   blank match as a failure.
2. **Comparison with headless Chromium** on a corpus of real documents (invoices, reports,
   statements, books): page count, the page each heading lands on, box positions within a tolerance,
   and a raster diff. Chromium is a reference, not the specification; a disagreement is read against
   the text.
3. **Acid2.** WeasyPrint reports passing it ([support][weasy-support]). Acid3 is chiefly DOM and
   script and is not a target.
4. **A published support matrix**, and a diagnostic for every declaration ignored.

The proposed bar for 1.0: tier 1 complete per the matrix, its WPT floors no lower than the upstream
engine's, `css-page` print reftests passing above a rate set after Phase 3 measures the first one, and
no known crash or hang on the corpus.

---

## JavaScript later

A script needs a mutable DOM, scripts and modules run in document order before layout, an event loop
with microtasks and timers on a virtual clock, `fetch` and `XMLHttpRequest` under the host's resource
policy, `window` and `document`, and layout reads such as `getBoundingClientRect` and
`getComputedStyle`. The last is the hard one: a read during script execution forces style and layout
of a tree that is still changing, so layout must be repeatable, cheap enough to repeat, and free of
side effects on the DOM. It also needs limits on time, memory and statements, and a rule for when the
document is ready.

[Jint][jint] (BSD-2-Clause, 4.19.0, netstandard2.0 upwards) is the engine. AngleSharp.Js binds it to
AngleSharp's DOM with an event loop, and takes a factory that sets Jint's statement, time and memory
limits ([readme][asjs]). AngleSharp has no layout, so layout reads are not available from it.

PeachBrackets already has this in a separate package, `PeachBrackets.Scripting`: scripts run before
styling on a virtual clock, layout reads lay out a probe copy of the current tree, and a post-layout
hook allows another pass ([guide][peach-js]). Bindings are written by hand, so it stays AOT safe.

What we must do now: load and render are asynchronous; the public API takes a script host as an
option that is absent by default; resource loading goes through one interface that scripts will share;
and no API promises that a document is immutable between load and layout.

---

## Fit with PdfPinata

### What it already has

| need | what exists |
|---|---|
| Paths, fills, strokes, dashes, clipping, transforms, rounded rectangles | `XGraphics`, `XGraphicsPath`, `XPen.DashPattern` |
| Reusable and nested content | `XForm` |
| Two-colour linear and radial gradients | `XLinearGradientBrush`, `XRadialGradientBrush` |
| Images from raw pixels without a backend | implement `IImageSource`, then `XImage.FromImageSource` |
| Shaping, bidi, itemisation, line breaking | `ITextShaper` and `PdfPinata.HarfBuzz`; `src/PdfPinata/Text/` (UAX #9, #24, #14) |
| Fonts and fallback | `IFontResolver`, `InMemoryFontResolver`, `IFontFallback` |
| Links, outline, forms | `PdfPage.AddWebLink` and `AddDocumentLink`, outlines, AcroForm |
| Tagged output | `PdfStructureBuilder`, `XGraphics.BeginMarkedContent` and `BeginArtifact` |
| PDF/A, PDF/UA, signing, Factur-X | built, with veraPDF gating |

### What is missing

These are public API gaps. The repository has no `InternalsVisibleTo`, so each must be public.
They are tracked in #662, whose sub-issues #663 to #671 are the tickets and whose comment records
how each was decided. A conic gradient drawn as vector content is #672, apart from them.

1. **A font from bytes, per document.** A font enters only through `GlobalFontSettings.FontResolver`,
   which is process-wide and set once, and `XFontSource` is internal. A library that brings its own
   fonts cannot hand them over without taking the resolver from the application.
2. **Drawing positioned glyphs.** `XGraphics` draws strings. An engine that has already shaped its
   text needs glyph IDs, positions, and the characters each stands for, for `/ToUnicode`.
3. **Gradients with more than two stops**, and repeating gradients.
4. **Blend modes.** No write-side API sets `/BM`.
5. **Group opacity and isolated transparency groups**, and a soft mask from drawn content.
   `PdfExtGState.SoftMask` is public but `XGraphics` cannot apply a graphics state.

CSS also asks for things PDF has no operator for: blurred shadows, most filters, `backdrop-filter`,
some composite operators, and conic gradients short of mesh shadings. These are rasterised in the
adapter, where PeachDrawing's managed raster canvas is already a dependency. The core stays free of
imaging. Rounded-corner clipping, dashed and dotted borders and every border style are paths, which
the engine builds and PdfPinata draws.

### PinataLayout

**Build neither on it nor inside it.** PinataLayout is a word-processor flow model
([`layout-api-decision.md`](layout-api-decision.md)): a stream of paragraphs and tables down a page.
It has no floats, positioned boxes, flexbox, grid, margin collapsing or cascade. Mapping HTML onto its
object model would lose most of CSS, and growing it into a CSS engine would change what it is for every
present user. The two share what is below them: the PDF writer, images, tagging and conformance.

---

## Options considered

| option | for | against |
|---|---|---|
| A. Fork PeachPDF or HtmlRenderer | full control | HtmlRenderer is CSS 2 era, so forking it means writing most of an engine. Forking PeachBrackets means maintaining about 250,000 lines while upstream moves some 200 commits a month |
| B. **Depend on PeachBrackets, write a PdfPinata canvas** | most capability soonest; upstream fixes arrive free; public seam built for this; scripting and screen already exist | pre-1.0 API; one lead maintainer; `net10.0` and later only; a second text stack; no AngleSharp |
| C. New engine on AngleSharp and AngleSharp.Css | familiar libraries, permissive; we own every decision; could target netstandard2.1 | layout is all ours; the cascade has gaps in exactly the print properties |
| D. New engine, AngleSharp DOM and selectors, our own cascade | the cascade is typed and complete for print | as C, plus a property system; the largest of the managed options |
| E. Embed a browser | the best fidelity and JavaScript, days of work | a browser to deploy and patch; no Blazor WebAssembly or Unity; Chromium's paged media is partial. Already served by Playwright, so a package of ours adds little |
| F. Bind a native engine (Blitz, litehtml) | strong CSS in Blitz | native builds for every platform, an interop layer to own; Blitz is beta and has no paged media story that was found; litehtml is small in CSS terms |

**B is recommended.** What would change it:

- The spike fails: the canvas cannot be implemented through public members, output is materially
  worse than PeachPDF's own, or tagging or PDF/A cannot be completed through the seam. Then ask
  upstream, and if that fails, go to D.
- Upstream stalls for two release cycles, changes licence, or breaks the canvas contract repeatedly.
  Then pin and fork, or go to D.
- `netstandard2.1`, Unity or `net8.0` turns out to be required. B cannot serve them. Then D, using
  TaffySharp or a port of our own for flex and grid.
- Owning the engine is itself the goal. Then D, sized as below, taking AngleSharp for parsing, DOM and
  selectors and treating AngleSharp.Css as optional until its print gaps close.

---

## Architecture

### Stages and seams

```
load resources -> parse -> style -> box tree -> layout and fragmentation -> paint -> backend
|______________________ PeachBrackets ______________________________________________|  |_ ours _|
```

| seam | interface |
|---|---|
| resources | ours, one interface. **Nothing is read from disk or network unless the host allows it**, since HTML is often untrusted. PeachPDF's own default loader reads local files |
| fonts | ours: bytes the caller adds, then system fonts if the caller opts in |
| parse to layout | inside the engine |
| layout to paint | `PeachDrawing.Core.Canvas`: already a backend-neutral paint interface, with a raster backend for screen and reftests |
| paint to PDF | `PdfPinataCanvas`, ours |
| links, outline, forms, tags | the engine's neutral models, written by us as PdfPinata objects |
| script | the engine's script host, wrapped in an option of ours |

We do not add a display list of our own between PeachBrackets and PdfPinata. It would be a second
`Canvas` with no second producer. The engine can be replaced because **our public API exposes none of
its types**, and a test pins that.

The canvas has about 38 abstract members and `RenderContext` about a dozen. The PeachDrawing PDF, SVG
and Skia backends are worked examples.

If we go to D, the paint seam is ours and lives in a package with no PDF and no imaging dependency.
It should be a recorded display list per page rather than immediate calls, so it can be painted twice
and tested as data:

```csharp
public interface IPaintTarget
{
    void Save();
    void Restore();
    void Concat(in Matrix3x2 matrix);
    void Clip(PaintPath path, FillRule rule);
    void Fill(PaintPath path, Paint paint, FillRule rule);
    void Stroke(PaintPath path, Paint paint, in Stroke stroke);
    void Glyphs(PaintFont font, ReadOnlySpan<PaintGlyph> glyphs, Paint paint, string text);
    void Image(PaintImage image, in PaintRect destination, in PaintRect source);
    void BeginLayer(in LayerOptions options);   // opacity, blend, mask, filters
    void EndLayer();
    void BeginTag(StructureRef element);
    void EndTag();
    void Link(in PaintRect area, LinkTarget target);
}
```

### Packages

A repository of its own, for example `PinataLabs/PdfPinata.Html`, as `PinataLabs.Typography` is. Its
release cadence follows upstream rather than PdfPinata's lockstep versioning, and it keeps a
`net10.0`-only dependency out of this solution.

| package | depends on | licence of dependency |
|---|---|---|
| `PdfPinata.Html` | `PdfPinata`; `PeachBrackets` bound to one minor, `[0.10.2,0.11.0)` while pre-1.0; `PeachDrawing.*` and `PeachImage` through it; `MimeKit.Core` | BSD-3-Clause, MIT, and the FreeType licence inside `PeachDrawing.Text`, whose acknowledgement must ship in our notices |
| `PdfPinata.Html.Scripting` | `PeachBrackets.Scripting`, Jint | BSD-3-Clause, BSD-2-Clause |

Targets `net10.0;net11.0`, following the upstream engine. This departs from the four targets of the
core, as `PdfPinata.Signing` and `PdfPinata.ImageSharp4` already depart for their dependencies; Unity
and `net8.0` are not served. It must be trimmable and AOT safe, and be published in the Blazor
WebAssembly smoke test with fonts from bytes. PeachBrackets states that it is both.

Under D the split would be `PinataHtml.Engine`, `PinataHtml.Paint`, `PinataHtml.Skia`,
`PinataHtml.Scripting` and `PdfPinata.Html` as the adapter.

### API sketch

```csharp
var renderer = new HtmlDocumentRenderer(new HtmlRenderOptions
{
    Media = HtmlMedia.Print,
    PageSize = PageSize.A4,
    Fonts = fonts,          // bytes; system fonts only if asked for
    Resources = resources,  // default: data: URIs only
});

await renderer.RenderAsync(html, pdfDocument);            // appends pages
await renderer.DrawAsync(html, gfx, new XRect(...));      // a fragment into a rectangle
```

---

## Screen and print

Two questions are separate and the API should keep them apart: which media type queries match, and
whether the output is paged.

| | print | screen |
|---|---|---|
| `@media`, `media=` | `print` | `screen` |
| size that queries and `vw`/`vh` see | the page area | the viewport |
| flow | fragmented into pages | continuous |
| `@page`, margin boxes, `break-*`, footnotes | apply | ignored |
| `position: fixed` | repeats on every page | fixed to the viewport |
| output | PDF pages | one tall PDF page, or a bitmap |

PeachBrackets ties paging to the media type. "Screen styles on A4", which browser users ask for, needs
an upstream option that matches `screen` while keeping pages. Raise it in Phase 2. A very tall
single page must be bounded: PDF readers limit page size, and `PdfPage.UserUnit` is the escape.

---

## Roadmap

Sizes are engineer-weeks for one developer who knows PdfPinata. They are judgement, not measurement,
and Phase 0 exists to correct them.

| phase | work | exit criterion | tests | size |
|---|---|---|---|---|
| 0 | Spike. A throwaway canvas: rectangles, paths, clips, images, text. Ten real documents | each renders with selectable text and the page count PeachPDF gives; a list of canvas members PdfPinata cannot satisfy; a go or no-go | rasterise with Ghostscript and compare with PeachPDF's own output | 2 to 3 |
| 1 | PdfPinata API: the five gaps above | each gap has a public API that compiles on all four targets and is drawn correctly | Ghostscript rasterisation in `PdfPinata.Test`, veraPDF where conformance is touched | 4 to 8 |
| 2 | Preview package: whole canvas, print media, fonts and resources policy | the corpus renders; WPT floors for tier 1 within 2% of the engine's own raster backend on the same commit; AOT and Blazor publish clean | WPT runner over our PDF, rasterised; golden images; public surface test | 4 to 6 |
| 3 | Links, outline, AcroForm, tagging, PDF/A, PDF/UA | corpus documents claiming PDF/A-2b and UA-1 pass veraPDF; fields fill in a reader | extend `ConformanceCorpus`; structure tree assertions | 6 to 10 |
| 4 | CSS gaps found by WPT and Chromium comparison, fixed upstream | floors only rise; support matrix published | floors; Chromium comparison in CI, reported not gating | ongoing, budget 4 a quarter |
| 5 | Screen media, tall page and raster output | screen reftests run directly; screen-styles-on-paper decided | WPT screen reftests; golden images | 2 to 3 |
| 6 | Scripting package | script reftests run; limits enforced by default | upstream's scripting floors; hostile script tests | 2 to 4 |

The first vertical slice is Phase 0 followed by the text half of Phase 1: one paragraph, one styled
box and one image, from HTML to a PdfPinata page, with extractable text.

For comparison, option D to reach roughly what PeachBrackets does today is in the order of two to four
engineer-years, and that estimate has wide error. Its own slice would be: AngleSharp parse, a cascade
for twenty properties, block and inline layout with PdfPinata's line breaker, `@page` size and
margins, and the display list to PDF, about 12 to 16 weeks.

Following this repository's habits, rasterising tests are marked so they do not run concurrently, a
test run is judged by its exit code, and layout tests use pinned fonts, not the machine's.

---

## Risks

- **Bus factor and churn upstream.** One lead, pre-1.0, very fast change. Bind one minor, run the WPT
  and corpus gates on every bump, and keep upstream types out of our API.
- **Young code at this rate of change** may hold defects floors do not catch. The corpus is our check.
- **Two text stacks.** The same string may shape or break differently in `XGraphics` and in HTML on
  the same page.
- **Fidelity expectations.** "Full" will be read as "identical to Chrome". Publish the matrix first.
- **Untrusted input.** File and network access, resource exhaustion, deeply nested markup, fonts and
  images from the document. Deny by default; bound depth, time, pages and memory; fuzz the adapter.
- **Licence drift.** Re-check dependency licences on each bump.

## Open decisions for the maintainer

1. Is depending on a single-maintainer, pre-1.0 engine acceptable? If not, is the budget for D real?
2. Is `net10.0` and later acceptable for HTML, with no Unity and no `net8.0`?
3. A separate repository, or a project in this solution?
4. Approve the five additions to the core's public API, which are useful without HTML too?
5. Should we contribute upstream, and talk to PeachPDF's author before starting?
6. Is the name `PdfPinata.Html` right, given it versions apart from the other packages?
7. Which documents go in the corpus, and what is the first customer use: invoices and reports, or
   arbitrary web pages? The second needs much more.

## Non-goals

- Matching a browser pixel for pixel, or rendering arbitrary web sites.
- A browser: navigation, user interaction, media playback, a UI control.
- Quirks mode beyond what the engine already does.
- A CSS engine inside `PdfPinata`, or HTML support in PinataLayout.
- Converting existing PDF back to HTML.

## Not verified

- No PeachPDF, PeachBrackets or NetPdf output was rendered or judged. Their support claims and WPT
  floors are theirs.
- WPT pass rates for PeachBrackets; only floor counts were found.
- Whether a canvas written outside the PeachPDF repository can do everything its own PDF canvas does.
  Phase 0 answers it.
- PeachBrackets under trimming, AOT and Blazor WebAssembly, beyond the project's statement.
- The engines inside Select.HtmlToPdf and Aspose.HTML, and Prince's CSS coverage.
- The quality of TaffySharp and Yoga.Net.
- AngleSharp.Css beyond the probes listed; they are a sample, not a conformance run.

---

## References

All read on 30 December 2026.

[peach]: https://github.com/jhaygood86/PeachPDF/tree/f232677570784f0dc8fdd4698c35da71202e6c37
[peach-arch]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/architecture.md
[peach-css]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/html-css-support.md
[peach-test]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/testing.md
[peach-floors]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/src/harness/PeachBrackets.WptRunner/wpt/wpt-floors.json
[peach-tpl]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/THIRD-PARTY-LICENSES.md
[peach-js]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/peachbrackets-scripting.md
[peach-support]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/support.md
[peach-rel]: https://github.com/jhaygood86/PeachPDF/releases/tag/v0.10.0
[peach-issues]: https://github.com/jhaygood86/PeachPDF/issues
[pb-docs]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/peachbrackets.md
[pd-core]: https://github.com/jhaygood86/PeachPDF/blob/f232677570784f0dc8fdd4698c35da71202e6c37/docs/peachdrawing-core.md
[pb-site]: https://peachpdf.net/peachbrackets.html
[as]: https://github.com/AngleSharp/AngleSharp/tree/d6f399da5d62fd56a76dfbb87b5dde64360c3ab8
[acss]: https://github.com/AngleSharp/AngleSharp.Css/tree/2b90b9c82cdcebcf0ac5b9901e7df4780a42e8a7
[acss-rules]: https://github.com/AngleSharp/AngleSharp.Css/blob/2b90b9c82cdcebcf0ac5b9901e7df4780a42e8a7/docs/general/07-Supported-At-Rules.md
[asjs]: https://github.com/AngleSharp/AngleSharp.Js
[asio]: https://github.com/AngleSharp/AngleSharp.Io
[excss]: https://github.com/TylerBrinks/ExCSS
[jint]: https://github.com/sebastienros/jint
[htmlrenderer]: https://github.com/ArthurHub/HTML-Renderer
[netpdf]: https://github.com/raroche/NetPdf/tree/83e7ff32f483f2579bddc2ff35287516281a9538
[netpdf-matrix]: https://github.com/raroche/NetPdf/blob/83e7ff32f483f2579bddc2ff35287516281a9538/docs/compatibility-matrix.md
[itext]: https://github.com/itext/itext-pdfhtml-dotnet
[questpdf]: https://github.com/QuestPDF/QuestPDF
[aspose]: https://www.nuget.org/packages/Aspose.HTML
[ironpdf]: https://ironpdf.com/ai-info/
[selectpdf]: https://www.nuget.org/packages/Select.HtmlToPdf
[puppeteer]: https://github.com/hardkoded/puppeteer-sharp
[playwright]: https://playwright.dev/dotnet/docs/api/class-page#page-pdf
[dinktopdf]: https://github.com/rdvojmoc/DinkToPdf
[wkhtml]: https://github.com/wkhtmltopdf/wkhtmltopdf
[wkhtml-status]: https://wkhtmltopdf.org/status.html
[lite]: https://github.com/danisss9/Lite
[broiler]: https://github.com/Broiler-Platform/Broiler.Browser
[chrome-margins]: https://developer.chrome.com/blog/print-margins
[weasy]: https://github.com/Kozea/WeasyPrint/tree/8768b45413b28d4e443355780c6d1e0f00d51e9d
[weasy-arch]: https://doc.courtbouillon.org/weasyprint/stable/going_further.html
[weasy-support]: https://doc.courtbouillon.org/weasyprint/stable/api_reference.html
[prince-js]: https://www.princexml.com/doc/javascript/
[pagedjs]: https://github.com/pagedjs/pagedjs
[vivliostyle]: https://github.com/vivliostyle/vivliostyle.js
[blitz]: https://github.com/DioxusLabs/blitz
[servo-wpt]: https://servo.org/wpt/
[ladybird]: https://github.com/LadybirdBrowser/ladybird
[litehtml]: https://github.com/litehtml/litehtml
[taffysharp]: https://github.com/HanJaeJoon/TaffySharp
[yoganet]: https://github.com/chenrensong/Yoga.Net
[snapshot]: https://www.w3.org/TR/css-2026/
[w3c-api]: https://api.w3.org/
[ng-frag]: https://developer.chrome.com/docs/chromium/renderingng-fragmentation
[wpt]: https://github.com/web-platform-tests/wpt/tree/268d47fe0e5c674060fc32e088cf956d754715b0
[wpt-print]: https://web-platform-tests.org/writing-tests/print-reftests.html
[wpt-reftest]: https://web-platform-tests.org/writing-tests/reftests.html

Sources, by the names used above:

- PeachPDF: [repository][peach], [architecture][peach-arch], [CSS support][peach-css], [testing][peach-test], [WPT floors][peach-floors], [licences][peach-tpl], [PeachBrackets][pb-docs], [PeachDrawing.Core][pd-core], [scripting][peach-js], [site][pb-site]
- AngleSharp: [AngleSharp][as], [AngleSharp.Css][acss], [AngleSharp.Js][asjs], [AngleSharp.Io][asio]
- Specifications: [CSS Snapshot 2026][snapshot], [W3C API][w3c-api], and the module links in the table
- Testing: [web-platform-tests][wpt], [print reftests][wpt-print], [reftests][wpt-reftest]
- Package versions and licences: `https://www.nuget.org/packages/<id>` for each package named
