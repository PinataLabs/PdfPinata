# Spec — tagged PDF and PDF/UA accessible output

What accessible output covers, and what it deliberately leaves out.
Gap **G2** of the competitive gap analysis. **All three stages are built.**

| item | what | stage | status |
|---|---|---|---|
| 1 | `PdfPinata.Pdf.Structure` — structure tree, role map, parent tree | A | done |
| 2 | `XGraphics.BeginMarkedContent` / `BeginArtifact`, and `BDC`/`EMC` emission | A | done |
| 3 | Catalog `/MarkInfo`, `/Lang` | A | done |
| 3b | `/ViewerPreferences /DisplayDocTitle`, and requiring a title | A | done, on a PDF/UA claim |
| 4 | MigraDoc tags its own output — headings, tables, lists, figures, links | B | done, **and it is the default** |
| 5 | `Image.AlternativeText`, `Table.Summary` on the DOM | B | done, **on `Shape`, not `Image`** |
| 6 | PDF/UA-1 identifier in XMP, `/Tabs /S`, a pre-save validator | C | done |
| 6b | `/ActualText` at a hyphenation break | C | done |
| 6c | `/ActualText` for ligatures | C | done |
| 7 | veraPDF in CI | C | done, **and it gates** |
| 8 | Heading levels may not skip | C | done |
| 9 | A note's `/ID` may be chosen | C | done, `Footnote.Identifier` |
| 10 | No two MCIDs nested one inside the other | C | done |
| 11 | Marked content inside a transparency group, named by `/Stm` | A | done (#671) |

Covered by `src/PdfPinata.Test/IO/TaggedPdfTests.cs` for Stage A, and
`src/PinataLayout.Rendering.Tests/TaggedOutputTests.cs` and `PdfUaConformanceTests.cs` for B and C.

```csharp
// Stage B: nothing asked for, and the document comes out described.
var renderer = new PdfDocumentRenderer(true) { Document = document, Language = "en-GB" };
renderer.RenderDocument();
renderer.PdfDocument.Info.Title = "Statement of account";
renderer.PdfDocument.Options.UAConformance = PdfUAConformance.PdfUA1;   // and be held to it
renderer.Save("statement.pdf");
```

```csharp
// Stage A, still there for a page drawn by hand.
using (gfx.BeginMarkedContent(PdfTag.H1))
    gfx.DrawString("Invoice", headingFont, XBrushes.Black, 40, 60);

using (gfx.BeginArtifact())                       // running heads, folios, rules
    gfx.DrawString("Page 3 of 9", smallFont, XBrushes.Gray, 500, 800);
```

For a page drawn by hand, asking for `PdfDocument.Structure` is what makes a document tagged, and one
that never does is written exactly as it was before — no tree, no `/MarkInfo`, and not one extra byte,
which the first test pins. **For MigraDoc that is now the other way round**: see the break below.

## What Stage A settled that the proposal had not

**A container element holds both its own marks and its child elements.** Opening a scope inside
another gives the outer element a `/K` of `[mcid, childRef]` rather than `[childRef]`. That is
correct and it is what the standard intends: the identifier covers anything drawn directly in the
section and outside the heading. It is worth knowing before reading a `/K` array, because the first
entry is often an integer and code that assumes a dictionary there finds null.

**The marked-content scope is a `using`, and that is load-bearing rather than stylistic.** An
unbalanced `BDC` corrupts every mark after it on the page, so an early return or a throw mid-paragraph
must not be able to leave one open. There is a test that throws inside a scope and then asserts the
`BDC` and `EMC` counts still match.

**`BDC` is always emitted in graphic mode.** A marked-content sequence opened between `BT` and `ET`
nests inside the text object instead of containing it. `BeginGraphicMode` is called first, always.

## What Stages B and C settled that the proposal had not

**Tagging MigraDoc is on by default, and `PdfPage.Resize` is the cost.** The proposal called the
default flip "the break worth taking" and did not say what it breaks. `PdfDocumentRenderer.TagContent`
defaults to `true`, so every document rendered through MigraDoc now carries a structure tree — and
`src/PdfPinata/Pdf.Advanced/PdfPageResizer.cs` refuses a tagged document outright, because resizing
moves a page's content into a form XObject and leaves every identifier in the tree pointing at content
that is no longer where the tree says it is. That refusal used to be an edge case for files other
people made. It is now the common path, and code that rendered a MigraDoc document and then resized
its pages has to set `TagContent = false`. Making the tree survive a resize is the right answer and it
is not this piece of work; refusing loudly is better than breaking invisibly, which is what
`page-resize.md` already says and now means far more often.

**An artifact is not a container its contents can opt out of.** A running head is drawn by the same
paragraph renderer as body text, and that renderer tags what it draws — so the first working version
put the header's paragraphs in the tree as paragraphs, inside an `/Artifact` sequence saying they were
not content. A reader following the tree would have read the running head aloud on every page: the
exact failure the artifact scope exists to prevent, produced by the code that opens it. So the tagger
counts artifact depth and refuses to build any element at all while it is inside one. It is the single
thing most worth knowing before adding a renderer to this.

**A refused scope is the trap the artifact rule sets.** `Tagger.Block` and `Tagger.Container` hand
back `StructureTagger.Nothing` and push nothing when tagging is refused — which, per the rule above,
is what happens inside an artifact. `Tagger.Parent` (named `Current` at the time this was found) then
still names whatever was current *before* the artifact opened, because `Artifact` deliberately does
not change the current element. So a renderer that opened a scope and then read that property to find
"the element I just opened" got an unrelated one, and wrote its metadata onto that: an image with
alternate text in a running head put "The company logo." onto the body of the page, and a table with a
summary in a header put its `/Summary` on an enclosing element. Three renderers did this. The fix is
to stop inferring the element: `Block` and `Container` have overloads handing it back, `null` when
nothing was opened, and `DescribeCell`/`DescribeTable` take it as a parameter. **A renderer with
something to write onto an element must never read `Parent` for it** — see
`docs/specs/structure-tagger-interface.md` for the rename that made the two questions two names.

**Nor may anything inside an artifact end a list.** A renderer that tags something other than a list
item calls `Tagger.EndList()` first, and asks before it opens its scope — so it cannot know the scope
will be refused. A running head's paragraph therefore split every list a page break fell in, and a
title in an undescribed chart split the list around the chart (#227). `EndList` does nothing inside
an artifact now: what is drawn there is not in the tree, and does not stand between the items either
side of it. For the same reason an image or a chart ends the list only when it is a figure, in
`ShapeRenderer.BeginFigureOrArtifact`, the one scope both of them open.

**`CanTag` has to ask whether a page has been begun.** `_document` is assigned by `BeginPage`, and
everything the tagger builds is built against it — but nothing obliges a caller to begin a page.
`DocumentRenderer.RenderObject` draws one object onto a surface the caller owns and never does. On
that path tagging looked possible (enabled, and a real page to mark), so a list paragraph reached
`_document.Structure.CreateElement` with `_document` still null and threw `NullReferenceException`
at the caller. `Element` had its own null check and the other two entry points did not, which is the
shape of the mistake: the condition belongs in the one test they all ask, not in whichever of them
somebody remembered. `BeginPage` keeps its own test, since it is the method that begins the page.

**An element belongs to a document object, not to a render pass.** A paragraph broken over a page
boundary is drawn by two renderers, and a table's heading row is drawn again at the top of every page
the table continues onto. Keyed by the DOM object and reused, those come out as one paragraph and one
heading row; built per pass they would come out as two paragraphs and five heading rows, and a reader
would announce them as such. That is why `StructureTagger` is a class with a dictionary in it rather
than a few calls scattered through the renderers.

**That forced a fix in Stage A's plumbing.** An element pointing at marks on two pages cannot use a
bare integer in `/K`, which is read against the element's own `/Pg` and so can only ever mean one page.
`PdfStructureElement.ContentItem` now switches to a marked-content reference — `<</Type /MCR /Pg …
/MCID …>>` — the moment a second page turns up. Stage A never hit this because a hand-tagged scope
opens and closes on one page; nothing automatic can avoid it.

**Structural nesting is not drawing nesting.** A table is rows and cells; it is drawn as shading, then
content, then borders, cell by cell out of a flat list. So the tree is built by naming a parent rather
than by nesting `using` blocks, which is why `XGraphics` grew
`BeginMarkedContent(PdfStructureElement)` beside the overload that takes a tag.

**An empty artifact scope is worth taking back.** Automatic tagging wraps the decoration of every
paragraph — its shading and its borders — in an artifact scope, and the overwhelming majority of
paragraphs have neither. An empty `/Artifact BMC EMC` pair per paragraph would have been the largest
single thing tagging added to a document and would have meant nothing, so
`XGraphicsPdfRenderer.EndArtifact` rewinds the content when nothing at all was written between the
ends. The test is exact — if even the `ET` that closes a text object was appended, the pair stands —
and it is deliberately not done for a structural scope, whose identifier is already in the tree.

**Tagging moves the operands and not the glyphs.** A `BDC` is always written in graphic mode, so
tagging ends the text object before each scope and starts a new one after it, and every `Td` in a
fresh text object is measured from the origin instead of from the line before. The layout pin in
`src/PdfPinata.Test/Rendering/MigraDocLayoutPinTests.cs` therefore does two things now: it renders the
corpus untagged and demands the historical bytes exactly, and it renders it tagged and demands the
same glyph runs in the same order on the same pages. Re-capturing the baseline with marks in it would
have recorded whatever the new code did and called it correct.

**The alternate text decides whether an image is tagged at all**, rather than being an optional extra
on a figure that is tagged regardless. Described, an image is a `/Figure`; undescribed, it is drawn as
an artifact. That is the right way round: an undescribed figure announces to a reader that something is
there and then cannot say what, which leaves them knowing only that they have missed something, whereas
decoration honestly marked as decoration is passed over in silence — and for the rule above a
letterhead that is also the truth. Nothing guesses at a description.

**A broken word is one `/Span`, not one hyphen marked as noise.** The page says "demon-" and
"strate" and the word is neither. There are two ways to say so, and the difference matters. Marking
just the hyphen with an empty `/ActualText` says "ignore this glyph" and leaves the two fragments to
be rejoined by whatever a reader does at a line break — which is usually to insert a space, so the
word comes back as "demon strate". Putting the whole word on a `/Span` covering both fragments says
what the word is, and nothing has to be inferred. ISO 32000-1 describes exactly this case, so the
second is also the endorsed reading.

That forces the replacement onto the structure element rather than onto the marked-content sequence.
The fragments are separated by a line break and sometimes by a page break, so there is no one sequence
to carry it, and putting the word on each of two sequences would say it twice. The consequence is that
a reader has to walk the tree to see it — a tool that only reads BDC property lists will not — and for
an accessibility feature that is the right trade.

**The page-break case is the one that needed real work, and it is not exotic.** A paragraph split at a
hyphen has the hyphen drawn by one renderer on one page and the rest of the word drawn by another
renderer on the next. The second renderer has no line ending in a soft hyphen and would never learn
that its first leaves finish a word begun elsewhere, so it left the tail outside the span — and a span
saying "demonstrate" with the tail still outside it extracts as "demonstratestrate", which is worse
than doing nothing at all. `FindBrokenWords` therefore looks in two places: at every line's end, and
before the first line's start. `AWordBrokenAcrossAPageIsStillOneWord` fails with one mark instead of
two if that second look is removed.

**A footnote is tagged where it is cited, not where it is drawn.** A footnote reaches the page from two
renderers: `ParagraphRenderer` draws the raised mark in the middle of a line, and `FootnoteRenderer`
draws the note itself in a band at the foot of the page. Where the `/Note` is created decides where a
screen reader hears it, and drawing order would put every note after all the body text of the page,
severed from the sentence that cited it — which is the reading order a structure tree exists to
correct. So the element is built at the citation, as a sibling of the `/Reference` and a child of the
paragraph, and `FootnoteRenderer` asks the tagger for the same element later and fills it in.

Both are inline-level structure types, which is exactly where ISO 32000-1 puts them: `/Reference` is
the pointer, `/Note` is what it points at. Three elements are keyed by one `Footnote` — the reference,
the note, and the `/Lbl` for the note's own mark in the gutter — which is what the tagger's slots are
for, and the key has to be the DOM object because a paragraph split across a page break is drawn by a
renderer built afresh per page.

**The `/Note` holds no marks of its own.** It is entered rather than marked: its content is drawn by
paragraph renderers that mark what they draw, and a `/Note` carrying marks directly as well would
claim that some of the page belongs to the note rather than to the label and paragraphs inside it.
Two marks are its own — the `/Lbl` in the gutter — and the separator rule above the block is an
artifact, because it says where the body text stops and carries nothing to read out.

**A note keeps its lists to itself, and leaves the body's alone (#262).** The note is drawn at the foot
of the page, which is where the page breaks — between the last list item on one page and the first on
the next. Unlike a running head it is content, so its paragraphs are tagged, and a paragraph that is
not a list item calls `EndList` before it asks to be: a footnote cited anywhere on a page ended the
list the body was in the middle of, and the item at the top of the next page opened a second `/L`.
Making the note an artifact would hide it from the tree, so `FootnoteRenderer` enters it with
`Tagger.EnterAside` instead, which sets the body's list frames aside on the way in and puts them back
on the way out. The note starts with no list open — a list inside it is an `/L` of its own under the
`/Note` — and whatever it opens or ends is gone with it. The `/Note` itself is still built where it
was cited.

**A note carries an `/ID`, and PDF/UA is held to it.** ISO 14289-1 7.9 requires one of every `/Note`,
and the reason is the shape of the feature: a note exists to be pointed at from the mark that cited
it, and an element with no identifier cannot be pointed at. That needed machinery the codebase did not
have — `PdfStructureElement.Id`, and the structure tree root's `/IDTree`, which ISO 32000-1 requires
the moment any element carries an identifier. The index is built by walking the tree at save time
rather than by recording identifiers as they are handed out, so that one a caller set themselves is
indexed exactly like one the tagger generated; a registration call beside the property is a call
somebody forgets, and forgetting it writes an element nothing can look up. Two elements under one
identifier is refused rather than resolved, because which of them a reader should land on is a
question about the document.

**A cluster says what it stands for, in a sequence inside the text object.** `ShapedGlyph.Cluster`
says which characters a glyph came from. Where the glyphs of a cluster and its characters do not pair
off, one glyph for one character, or `/ToUnicode` has the glyph as another, `/Span <</ActualText …>> BDC … EMC` goes around the cluster's
glyphs. It is what assistive technology reads, and it is what a text extractor needs as well. The
characters are answered from `TextShaping.CharactersOf`, as `/ToUnicode` is, one implementation,
because two would eventually disagree and the document would then say one thing to an extractor and
another to a screen reader.

That sequence deliberately stays **inside** the text object, which is the opposite of what
`BeginMarkedContent` does. A structural sequence carries an `/MCID` and has to be able to contain a
whole text object, so it is written in graphic mode; this one carries no identifier, is not a structure
element, and has to wrap the glyphs of one cluster because what it claims is true of them alone.
Ending the text object around each cluster would also send the pen back to the origin, which is the
trap the tagging path already documents.

**A run with no such cluster in it is written byte for byte as before**, which is every run of every
document produced before there was a shaper and nearly every Latin run since. That guard is what kept
the existing goldens and the untagged layout pin where they were.

**This used to be done for a ligature alone, and that was wrong (#685).** The test was fewer glyphs
than characters, on the reasoning that Devanagari `कि` is two characters drawn with two glyphs, so
nothing swallowed anything and `/ToUnicode` already said what each glyph stood for. It did not.
`/ToUnicode` speaks for one glyph at a time and a cluster is the finest thing a shaper reports, so
each of the two glyphs was given *both* characters and every reader read the syllable twice: `किताब`
came back as `किकिताब`. An Arabic letter drawn as a base and its dots, one character and two glyphs,
was read twice in the same way. Now any cluster of more than one glyph, or of more than one character,
is wrapped. The cost is the one the old rule avoided: a marked-content sequence and a show-text
operator for most syllables of a page of Hindi, where the run used to be a single `Tj`.

**One character is one code point, not one `char` (#720).** An emoji that is one glyph used to be
wrapped, because its surrogate pair counted as two. `/ToUnicode` already said the same, and PDFium on
Linux drops a surrogate pair from `/ActualText`, so the emoji was lost when copied. An emoji sequence
of several characters is still wrapped, and is still lost there.

**One glyph for one character is wrapped too where `/ToUnicode` has the glyph as another character
(#719).** Two letters can share a glyph, and the map has room for one of them. Spaces are left alone:
a face draws U+0020 and U+00A0 with one glyph, and a reader shows no difference.

Giving the characters to the first glyph and none to the rest was the other way, and is not open to
us. `/ToUnicode` is keyed by glyph and not by occurrence, and the same glyph stands for different
characters in different clusters.

Whole clusters are stepped over rather than single glyphs, so that what comes back is always a
cluster's first glyph: reported from the middle of one, the span would cover a cluster's tail and
leave its head outside, saying of some of the glyphs what is only true of all of them together.

**Two things about readers shape where the sequences go.** Both were measured, on PDFium and poppler:

- *No cluster is named inside a sequence that has an `/ActualText` of its own.* PDFium, poppler and
  this library's extractor each misread one declaration inside another. The outer one already speaks
  for everything in it, so `XGraphicsPdfRenderer.NamesClusters` leaves the clusters alone there.
- *A lone space between two named clusters goes inside the first one's sequence*, with a space added
  to its `/ActualText`. PDFium drops a space that is all an operator shows between two sequences, so
  `में किताबें` was copied as one word. A sequence around the space alone did not help. This is for
  text that runs from left to right; the space survives in Arabic as it is.

**The order of Arabic in a viewer is the viewer's own.** With vowel marks, PDFium and poppler give
each letter and mark once, and put some of them in another order, or add a space or a line break
where a mark is raised. Nothing in the content stream was found to change that.

**A joining control is not counted**, and this is the case that bites. U+200C and U+200D are zero
width by definition and `TextShaping.Unshaped` draws no glyph for either, so a cluster spanning a
letter and a joining control is one letter that was told how to join. Counting it wrapped most of a
word of Arabic in sequences with nothing to say, and cut a run that had been one show-text operator
since before there was a shaper. So the controls are removed before the count is taken and before the
text is written: a reader told that a glyph spells "letter, zero-width joiner" is being told about a
character nothing on the page stands for. It is also the one place `/ActualText` and `/ToUnicode` part
company on purpose: extraction keeps the joiner, because a joiner that was in the source belongs in
the copy, and `/ActualText` drops it, because it describes what is on the page. Two answers to
different questions, not two implementations drifting apart — `TextShaping.CharactersOf` still answers
both and the divergence is recorded on it. A reader that prefers `/ActualText`, as this library's own
extractor does, therefore loses a joiner that is inside a named cluster, and keeps one that is not.

**A defect fell out of this.** `CLexer.ScanDictionary` ended a dictionary at the first `>` it saw,
assuming the next character was the second of a `>>`. That holds for `<</MCID 0>>` and fails for
`<</ActualText <FEFF0066>>>`, where the hex string's own `>` comes first — so the rest of the
dictionary was read as operators and the stray `>` stopped the whole content stream. This library
could not read the content it had just written. It now balances the nesting and steps over the hex
strings, literal strings and comments a dictionary may hold — a comment is legal wherever whitespace
is, and a `>>` inside one closes nothing — and `CLexerTests` pins each of those and the plain case,
which every tagged page is full of.

**`AlternativeText` went on `Shape`, not on `Image`.** A chart needs one for the same reason and to the
same effect: to a reader who cannot see it, axis labels read out in drawing order say nothing about the
shape they describe. `TextFrame` inherits it and ignores it, because a text frame holds paragraphs and
tables that describe themselves.

## Still to do

- **Reading `/ActualText` back.** `PdfPinata.Pdf.Extraction.PdfTextExtractor` ignores marked
  content entirely, so this library still extracts its own hyphenated word as two fragments — and now
  its own ligature spans as well, though `/ToUnicode` covers the ligature case for it and nothing
  covers the hyphenated one. Honouring the tree means resolving the page's `/StructParents` through
  the parent tree to reach the element, and it is the natural next piece of
  `docs/specs/text-extraction.md` rather than of this — tagged extraction is listed there as the
  reason to have an extractor here at all.
- **veraPDF is in CI and it gates** — `docs/specs/verapdf-validation.md`. The tagged corpus document
  passes **all 106 of its PDF/UA-1 rules**. The one rule it first failed was a missing `/CIDToGIDMap`
  on a Type 2 CIDFont — a font dictionary rather than anything structural, and it failed the archival
  documents too; `PdfCIDFont.PrepareForSave` now writes `/Identity` and `CidFontConformanceTests` pins
  it. Nothing about the structure tree ever failed, which includes the `/Lbl` and body paragraphs
  nested inside an inline-level `/Note` that the footnote work produces: veraPDF does not object to
  it. That is the outside opinion the tagging was missing, and a failure is now a regression rather
  than a backlog. It **also warned `Nested MCID` four times** without failing a rule; that has since
  been looked into and fixed — see below — and the corpus now validates with no warnings at all.
- **Nested lists.** MigraDoc has no list object — a list is however many consecutive paragraphs happen
  to carry a `ListInfo`, so the tagger reads a run of one kind as one `/L` and a change of kind as a
  new one. That matches what the page looks like and cannot see a nested list as nested, because
  nothing in the DOM says it is. **Since built**: `ListInfo.NestingLevel` says how deep an item is, and
  the tagger nests a deeper item's list inside the previous item's `/LBody`. See
  [nested-lists.md](nested-lists.md).
- **A link in a running header** is not reachable from the tree, because the header is an artifact and
  nothing inside one is tagged. `PdfUaValidator` reports it rather than hiding it, naming the page.
  **This is where it stays.** The two rules genuinely conflict, and refusing is better than writing a
  document that claims PDF/UA and quietly contains a link only a reader hit-testing rectangles can
  find. Whoever put it in the header is the only one who can decide whether it belongs there.
  `HeaderLinkTests` pins the refusal, and that the same link in the body is fine.

---

## Heading levels, and why the walk is its own

ISO 14289-1 7.4.2 wants heading levels to descend one at a time. They are the outline a reader lets
somebody jump around by, so `/H1` followed by `/H3` leaves a hole in it: a section three levels deep
with nothing two levels deep containing it. A document claiming PDF/UA-1 is refused for one.

**Coming back up any distance is not a skip.** `/H3` to `/H1` closes two sections rather than
inventing one, and a rule written as "the level may not change by more than one" would refuse it
wrongly. A document *opening* at `/H2` is a skip, because there is nothing before it.

The rule needs the tree in reading order, and the walk the other rules share does not give it: it
pushes each element's kids onto a stack, so siblings come back off it backwards. That costs the other
rules nothing, because none of them cares what came before, so the ordered walk is this rule's own
rather than a change to theirs.

From MigraDoc the level is `ParagraphFormat.OutlineLevel`, which a heading style sets — so the
message names it, because it is nearly always the styles that need fixing rather than anything that
draws. The mistake is reaching for `Heading3` because of how it looks.

## A note's identifier

`Footnote.Identifier` on the DOM, beside `Table.Summary` and `Shape.AlternativeText`, and on the DOM
for the same reason they are: it is something only the author knows.

Left unset the renderer generates one — `note1`, `note2`, in citation order — which is what nearly
every document wants and stays the default. It is the wrong answer when the identifier has to mean
something outside the document, because something else refers to it, and until this there was no way
to say so: nothing exposed the structure element to the caller.

**The counter advances whether or not the name came from it**, so naming one note does not renumber
the notes around it. Two notes under one name are refused as they always were, including when a
caller reaches for `note2` and the second note is about to be given it — the prefix makes that
collision visible rather than preventing it.

## Marked content is suspended, never nested

A marked-content sequence carrying an MCID is a content item of **exactly one** structure element.
Nest two and the inner glyphs belong to both: a footnote mark inside the paragraph citing it was
claimed by the `/Reference` and by the `/P`, a hyperlink by the `/Link` and by the `/P`, a list label
by the `/Lbl` and by the `/LBody`. Nothing in the file says which should read them. veraPDF warned
`Nested MCID` about exactly this, four times on the corpus document, without failing a rule.

The open sequence is now closed before a nested one opens and reopened after it. That works because
an element may own as many content items as it likes — already how a paragraph broken over two pages
is one paragraph and not two — so the text before a link and the text after it are two items of one
element. **Resuming is the load-bearing half**: without it everything the paragraph drew after its
link would be outside the structure tree, which is a failure rather than a warning.

A sequence resumed and then closed with nothing drawn in it is taken back rather than written empty,
and its identifier is given back with it, or the tree names marks the content stream does not hold.
Two things there are easy to get wrong and both were got wrong first:

- **The identifier is checked, not the last kid dropped.** Kids hold child elements as well as
  content items, and a note that has since acquired a `/Lbl` and a `/P` loses them instead.
- **Only a resumed sequence may be taken back.** One the caller opened is their statement that
  something on the page belongs to that element, and dropping it silently is how a scope that never
  opened comes to look like a balanced one — which is what
  `AMarkedContentSequenceIsClosedEvenWhenTheDrawingThrows` exists to catch.

## Marked content inside a transparency group

`XGraphics.BeginTransparencyGroup` sends what is drawn to a form XObject. `BeginMarkedContent` and
`BeginArtifact` work inside it (#671), so a layout engine that fades an element as a whole can still
say what the element is. `ApplySoftMask` sends what is drawn to a form in the same way, and
everything below about a group is true of an applied mask too. "Soft masks", further down, has what
differs.

```csharp
using (gfx.BeginMarkedContent(PdfTag.Paragraph))
{
    gfx.DrawString("Before, ", font, brush, 40, 60);

    using (gfx.BeginTransparencyGroup(bounds, 0.5))
    using (gfx.BeginMarkedContent(PdfTag.Span))
        gfx.DrawString("faded, ", font, brush, 90, 60);

    gfx.DrawString("and after.", font, brush, 140, 60);
}
```

**A mark is numbered in the content stream that holds it.** ISO 32000-1 14.7.4.2 makes an MCID
unique within its content stream, and Table 324 names a mark in a form by a marked-content reference
whose `/Stm` is the form. So `PdfStructureBuilder` files marks under a page or under a form, in one
dictionary with one key counter. A form with marks gets a `/StructParents` and a run of its own in
the parent tree, and counts from zero as a page does. The reference always carries a `/Pg` of its
own. The page is brought into the tree as well, even when every mark on it is in a form, because it
still needs `/StructParents` and `/Tabs /S`.

**A form joins the tree whole or mark by mark, never both.** The standard allows two ways. A `Do`
inside a sequence makes the whole form that element's content, and then the form may hold no marks.
Or the form holds marks, and then its `Do` should be inside no sequence. That decides where the `Do`
of a group goes:

- A group with no marks in it is painted inside the sequence that is open, as it was before #671.
  The output for such a group has not changed.
- A group that holds marks is painted outside every sequence.

**The switch is made late, when the first scope opens in the group.** Until then nothing differs.
At that moment three things happen, in `XGraphicsPdfRenderer.SuspendMarkedContent` and
`EndRedirect`:

1. The sequence open around the group ends where it is. That is in the outer content, which is not
   the content being written. If it held nothing when the group opened, it is taken back instead,
   whoever opened it: everything in its scope so far was drawn in the group, and the element starts
   there. The tree is asked first, and the sequence stays and is ended if the tree keeps the mark.
2. What each form in between has drawn so far becomes a sequence of the same element in that form,
   outermost first. A form that has drawn nothing gets none.
3. After each form is painted, the element goes on outside it in a new sequence, which is taken back
   if nothing is drawn in it.

So one structural sequence at most is open across the page and every form. The renderer keeps it as
`OpenSequence`: the stretch it is part of, its identifier, the form, the content and where it began.
The renderer also hands out the identifiers now, because it is what knows which stream is being
written. `XGraphics` keeps the stack of elements.

**A drawing reads as it would with its groups taken out.** A group changes how a thing is painted
and never where it stands in the document. What an element draws from where its scope opens, or
goes on after a nested scope, to the next nested scope is one *stretch*, a `PdfContentStretch`. On a
page alone a stretch is one sequence and one content item, added last among the element's kids when
it opens. A group cuts a stretch into several sequences: on the page, in the form, on the page
again. Steps 2 and 3 above add to the stretch that is open when they happen, so its content items
stand together where its first was added, each right after the one before. A child element or an
annotation the element gains while the stretch is open therefore reads after all of it:

```csharp
using (gfx.BeginMarkedContent(paragraph))
{
    gfx.DrawString("Please ", font, brush, 40, 60);
    using (gfx.BeginTransparencyGroup(bounds, 0.5))
    {
        gfx.DrawString("read ", font, brush, 80, 60);
        var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
        using (gfx.BeginMarkedContent(link))
            gfx.DrawString("the terms", font, brush, 110, 60);
        gfx.DrawString(" first.", font, brush, 170, 60);
    }
}
```

The paragraph's kids are the item on the page, the item in the form for "read ", the link, and the
item for " first.". As first written, each item was added last when its sequence opened, which is
only when the link's scope opens: "read " then came after the link, and the tree read "Please the
terms read first." veraPDF passes such a file. The stretch finds a kid by which object it is and
never by where it stood, so nothing added to the element meanwhile moves it.

`TransparencyGroupReadingOrderTests` holds the rule: each case is drawn with groups, with applied
masks and with neither, and has to read the same each time. So do 250 seeded random drawings of
nested scopes, elements made ahead of their scopes, annotations, artifacts, saved states, groups
and applied masks in one another, and masks recorded on the way.

**A sequence that is taken back gives its content item back wherever the item stands.** After a
nested scope closes, the outer element's next sequence opens and is taken back if nothing is drawn
in it. The element used to be asked for its last kid only, and the operator was removed whatever it
answered. An element given a child in between, a paragraph given a link by `CreateElement`, kept
the item while the page lost the sequence: the tree named a mark that was not there (#691). That
happens without any group, and a group made it easier to reach. The item is now the stretch's own
and is found among the kids, and the tree is asked before the operator is removed. The tree keeps a
mark in two cases. Its identifier is no longer the last handed out in its content stream, which
flattening a form field between the two can cause: removing it would renumber a mark that is
already written. Or its content item is no longer among the element's kids, because the caller took
it out of `/K`: the stretch has nothing of its own left to give back. In both the sequence stays,
empty. A document with no group is written as before except where it held stray items: they are
gone, and each identifier after one is lower by the number of them before it on its page.

**An element's `/ActualText` goes on its first sequence that paints something.** That is text, a
path, an image, a form or a group, wherever it is: on the page, in a group or in a group nested in
another. Every other sequence of the element says `/ActualText ()`, so the text is read once. A
sequence that holds only state operators does not count, and nor does a comment, an empty artifact,
a mask being recorded, or a group that holds nothing but those. An extractor of the content stream
alone, `PdfTextExtractor` among them, reads glyphs, so text left on a sequence with none was lost
(#692). A sequence still counts when it paints no text, so a word whose first sequence holds only a
rule and whose glyphs come after a nested scope is not read from the content stream. The element
keeps its `/ActualText` in the tree in every case.

The renderer does not read the content back to know. `XGraphicsPdfRenderer` sets a flag where it
writes an operator that paints, and keeps one for each content stream being written. A sequence is
opened with the text, and gives it up when it ends having painted nothing: the text in its opening
operator becomes `()`, and the element's next sequence is opened with it. So a document whose first
sequence paints is written as it was. An element that paints nothing at all has its text put back
on its first sequence when the `XGraphics` is disposed, because only then is that known. Giving the
text up moves what was written after it in the same content, and the only position kept there is
where an open artifact began. `ActualTextPlacementTests` pins all of this.

**A sequence on the page that holds nothing when a group opens is taken back.** What the element
draws is then all in the group. A sequence counts as holding nothing by what it held when the group
opened, because opening a group may write a `q` or a `cm` into it afterwards.
`ActualTextGoesWithTheFirstThingAnElementDrawsWhenThatIsInAGroup` pins it.

**Disposing the `XGraphics` with a group open ends the sequence left open in the group and opens
none after it.** Nothing would be left to close one on the page. An artifact left open in the group
is ended there too, and one open around the group is not: `Redirection.ArtifactFloor` says which
are the form's. What is left open on the page, or on an `XForm`, is ended the same way (#693).
`EndWhatIsOpen` does it for both. It ends the innermost sequence first, and each sequence knows how
many states were saved when it began, so a `Save` or a clip opened inside one is restored before its
`EMC`, and one opened around it after. It does not refuse, because disposal often runs while an
exception is on its way out and a second one would hide the first. Disposing a scope after that does
nothing, whether the graphics was disposed or the document saved with the graphics still open.

**What becomes of marks is a property of the redirection.** `BeginRedirect` takes a
`RedirectedMarks` and has no default for it, so whatever redirects cannot compile without choosing.
`Tagged` is a form painted once as content of the page. `Dropped` is a form that is never painted:
a scope opened in it does nothing, so it leaves no element, no content item and no parent tree
entry. `Refused` is a form that is not content at all, and `XGraphics` throws. The three are in
order of strictness, and a redirection opened inside another takes the stricter answer of the two.

| Redirection | Marks | Why |
|---|---|---|
| `BeginTransparencyGroup` | `Tagged` | Content of the page, painted once. |
| The same with no width or no height | `Dropped` | Never painted. |
| `ApplySoftMask` | `Tagged` | Content of the page, painted once, through the mask. |
| The same with a mask that hides everything, from PDF 1.4 | `Dropped` | Never painted. |
| `BeginSoftMask` | `Refused` | A mask is not content: it says where content shows. |

**An artifact in a group is written in the group and joins nothing.** Marked content is refused in a
group or an applied mask while an artifact is open, whether the artifact is inside the scope or
around it, because nothing inside an artifact is content. Outside a group `XGraphics` does not check this, as before;
PinataLayout's tagger does.

**Scopes close in the order they opened.** A group or a soft mask scope cannot be closed while a
scope or an artifact opened inside it is open, and a scope cannot be closed while a group or a soft
mask scope opened inside it is open. Both throw and say which to dispose first.

**A form left with no marks is a form like any other.** When its last sequence is taken back, the
builder forgets the form and removes its `/StructParents`. Its key is not used again, which
`/ParentTreeNextKey` allows.

**Reading it back takes the stream as well as the number.** `PdfTextRun.MarkedContentStream` is the
form whose content holds the sequence `MarkedContentId` names, and null for the page's own content.
The pair is the key into the tree. `PdfTextExtractor` learns the form from two new hooks on
`ContentObserver`, `BeginForm` and `EndForm`.

The readers of the tree were checked. `PdfUaValidator`, `PdfStructureAnnotationRemover` and
`PdfStructureFlattenTagger` tell a marked-content reference by its `/Type` and needed no change.
`PdfPage.Resize` refuses a tagged document as before.

### Soft masks

`BeginSoftMask` and `ApplySoftMask` (#668) are two more redirections, and they answer differently.

**What is drawn through an applied mask is tagged as a group's content is.** `ApplySoftMask`
composes its content as a transparency group and paints it once, through the mask. So its form
holds marks, has a `/StructParents`, and is named by `/Stm`, by the same code. The mask is set
between the `q` and `Q` that hold the `Do`, with a `cm` either side of the `gs` where the mask was
recorded under another transform. All of that is written where the group's `Do` is written, after
the sequence open around the scope has ended and before the element's next one opens, so none of it
lies in a sequence when the form holds marks.
`TheMaskIsSetAndItsContentPaintedOutsideEverySequenceWhenTheContentHoldsMarks` pins it.

**A mask that hides everything decides once whether its content is painted.** A mask with nothing
recorded in it, or with no area, hides what it is applied to. From PDF 1.4 that content is not
painted, and its marks are `Dropped`. Before PDF 1.4 there is no mask, the content is painted with
none, and its marks are `Tagged`. The version is read when the scope opens and the answer is kept
for when it ends: `PdfDocument.Version` can be set in between, and an answer read twice could paint
content whose marks were dropped, or keep marks for content that is not painted. A version set
after the scope has ended changes neither, because the page already says what was painted.

**While a mask is recorded, a mark is refused at any depth.** A group or an applied mask opened in a
recording is part of the mask, and the stricter answer reaches it by the rule above: the refusal is
the renderer's `RedirectedMarks`, and `XGraphics` asks it, where #668 kept a flag on the graphics
state stack. Both overloads of `BeginMarkedContent` and `BeginArtifact` throw, open nothing, and
the recording goes on. This is criterion 6 of #671.

**A recording takes nothing from the element open around it.** Its form is not painted where it is
recorded, so the element's sequence is not ended for it, and since no mark can open in it, nothing
it holds is ever wrapped as a sequence of that element. That is also why the clip a recording
writes at the start of its own content, counted in `Redirection.OpeningLength`, never meets the
sequence `SuspendMarkedContent` puts at the start of a form: that method only reaches forms a mark
has opened in.

`SoftMaskTaggingTests` has the cases, and the reading order of a drawing through applied masks is
held by `TransparencyGroupReadingOrderTests` with the groups.

The proof is in two places. `TransparencyGroupTaggingTests` saves each case, reopens it and joins the
tree to the extractor's runs through `/Stm`. The corpus document `pdfua-1-tagged-group` passes all
106 PDF/UA-1 rules in veraPDF with no warning. The same document with one string in the group left
untagged fails rule 7.1, test 3, so veraPDF does read into the form.

Two things are left as they were:

- **A group on an `XForm` refuses marked content**, as the form itself does. A form drawn by
  `DrawImage` may be painted more than once, and a form painted more than once may only join the
  tree whole.
- **PinataLayout draws no group**, so its tagger is unchanged.

**Importing a page leaves every key into the parent tree behind (#688).** The structure tree is not
imported, so a `/StructParent` or `/StructParents` that came along would name whatever the importing
document files under that number. `PdfObject.RemoveStructureKeys` takes both off each form, image and
annotation as it is cloned, at any depth, for a page import and for a page drawn through `XPdfForm`.

- It changes the clone and never the source.
- It changes a clone once, when it is made. Imports from one document share their clones, and one
  tagged here since the first import keeps its new key through the next.
- It leaves every other dictionary alone. A `/PieceInfo` entry, for example, may use either name for
  data of its own.
- The marks in the imported content stay. Without a parent tree entry they name no element.

---

## The defect

The library cannot say what anything on a page *is*. A heading and a caption are both a `Tj` in a
content stream, and a screen reader has nothing to go on but their position.

The names are in the source and nothing stands behind them:

- `Pdf.Advanced/PdfCatalog.cs` declares `StructTreeRoot`, `MarkInfo` and `OutputIntent` as key-name
  constants. Nothing constructs any of them.
- `Pdf.Content.Objects/Operators.cs` has `BDC`, `BMC` and `EMC` in the operator table — because the
  content-stream **reader** must cope with files that contain them. `Drawing.Pdf/XGraphicsPdfRenderer.cs`
  never emits one.
- No MCID, no `/StructParents`, no `/Alt`, no `/Lang`, no role map.

Meanwhile `docs/specs/page-resize.md` already lists "tagged documents are refused" as a guard — the
codebase knows tagged PDFs exist and treats them as something other people make.

## Why this is worth eight weeks

Two reasons, and only one of them is competitive.

**Regulation is pulling in one direction, and it is worth being exact about how far.** The European
Accessibility Act (Directive (EU) 2019/882) took effect on 28 June 2025, with the transition window
for existing products closing 28 June 2030. It is harmonised through EN 301 549, which incorporates
WCAG 2.1 AA; for documents that means tagged PDFs.

It does **not** follow that every PDF anyone generates is now covered. The EAA applies to the
products and services it lists — among them e-commerce, e-books, banking and transport services — and
to the documentation that goes with them, rather than to invoices, contracts and reports at large.
The broader driver for those is public-sector procurement: EN 301 549 is what EU public bodies buy
against under Directive (EU) 2016/2102, and national implementations are what decide any given case.

The conclusion for this library is the same either way and needs no exaggeration to stand up: a .NET
PDF library that cannot emit a tagged PDF is unusable for a customer whose own obligation is any of
the above, and cannot be adopted by anyone who might later acquire one.

**Everyone else already ships it.** Not just the paid libraries — *PDFKit*, a free JavaScript library,
advertises "marked content, logical structure, Tagged PDF, PDF/UA". QuestPDF ships it. This is table
stakes, not a differentiator, and the differentiator is item 4: making it **automatic**.

---

## Stage A — the plumbing and a manual API

### The structure tree

A parallel tree beside the page tree, describing the document as a document rather than as marks:

```text
Catalog
 ├─ /MarkInfo <</Marked true>>
 ├─ /Lang (en-GB)
 └─ /StructTreeRoot ──► /Type /StructTreeRoot
                         ├─ /RoleMap  <</Caption /P>>        ← custom → standard
                         ├─ /ParentTree ──► number tree      ← MCID → StructElem
                         └─ /K [ ──► /StructElem /S /Document
                                       ├─ /StructElem /S /H1 ──► /K [ 0 ]        ← MCID 0
                                       ├─ /StructElem /S /P  ──► /K [ 1, 2 ]
                                       └─ /StructElem /S /Figure /Alt (…) ──► …
                                    ]
```

Each leaf points at a **marked-content identifier** — an integer — and the page's content stream wraps
the corresponding marks in `BDC`/`EMC` carrying the same number. The `/ParentTree` is the reverse
index, letting a reader go from a mark back to its meaning. It is a number tree, and
`Pdf.Advanced/PdfNumberTreeNode.cs` **already exists** — a real head start on the fiddliest part.

New namespace `PdfPinata.Pdf.Structure`: `PdfStructureTreeRoot`, `PdfStructElement`,
`PdfMarkedContentReference`, `PdfObjectReference` (for annotations, which are structure content but not
marks), and a `PdfTag` enumeration of the standard structure types.

### The drawing API

```csharp
using (gfx.BeginMarkedContent(PdfTag.H1))
    gfx.DrawString("Invoice", headingFont, XBrushes.Black, 40, 60);

using (gfx.BeginArtifact(ArtifactType.Pagination))   // running heads, folios, rules
    gfx.DrawString("Page 3 of 9", smallFont, XBrushes.Grey, 500, 800);
```

Two operations, and the second matters as much as the first. **Everything on the page is either
content or an artifact.** A page number that is neither is a PDF/UA failure, so the artifact scope is
not a convenience — it is half the rule.

`XGraphicsPdfRenderer` emits `/H1 <</MCID 0>> BDC … EMC`, allocates MCIDs per page, and writes
`/StructParents` on the page. The scopes nest, so the renderer needs a stack, and it must interact
correctly with the graphics-state stack that `Drawing/GraphicsStateStack.cs` already keeps — a `q`/`Q`
pair may not straddle a `BDC`/`EMC` pair.

### The document-level keys

`/MarkInfo <</Marked true>>`, `/Lang` on the catalog and overridable per structure element,
`/ViewerPreferences <</DisplayDocTitle true>>`, and a document title in the info dictionary. PDF/UA
requires all four, and the last two are the ones everybody forgets.

---

## Stage B — MigraDoc tags its own output

This is where the value is. Hand-tagging is a feature; **not having to** is the product.

`PinataLayout.Rendering` knows the semantics already — it is rendering a `Paragraph` with a `Heading1`
style, it just throws that away on the way to the page. The mapping:

The mapping, as built:

| DOM | structure type | notes |
|---|---|---|
| `Section` | `/Sect` | one per section, under a single `/Document` |
| `Paragraph` | `/P` | `/H1`…`/H6` from `Format.OutlineLevel`, which is what a heading style sets; MigraDoc's levels 7–9 land on `/H6` |
| `Table` | `/Table` → `/TR` → `/TH` \| `/TD` | heading rows become `/TH` with `/Scope /Column`; a merged cell gets `/ColSpan` and `/RowSpan`; `Table.Summary` becomes `/Summary` |
| `ListInfo` | `/L` → `/LI` → `/Lbl` + `/LBody` | the bullet or number is the `/Lbl`; a run of consecutive paragraphs of one list type is one `/L` |
| `Image` | `/Figure` with `/Alt`, or **artifact** | which one is decided by `Shape.AlternativeText` |
| `Chart` | `/Figure` with `/Alt`, or **artifact** | the same, and for the same reason |
| `Hyperlink` | `/Link` with an `/OBJR` per annotation | one element however many lines the text runs over; the annotation also gets `/Contents` |
| a word broken at a soft hyphen | `/Span` with `/ActualText` | one element over both fragments and the hyphen between them, across a page break if that is where it falls |
| `TextFrame` | `/Sect` | it holds paragraphs and tables that describe themselves |
| `HeaderFooter` | **artifact** | never content, and nothing inside one is tagged either |
| Cell borders and shading, paragraph borders and shading, shape fills and outlines | **artifact** | decoration |
| `Footnote` | `/Reference` + `/Note` → `/Lbl` + `/P` | both inside the paragraph that cited it, so the note reads where it is cited rather than where it is drawn; the `/Note` carries the `/ID` PDF/UA requires, and the separator rule above the block is an artifact |
| a glyph standing for several characters | `/Span` with `/ActualText`, in the content stream | a marked-content sequence inside the text object rather than a structure element, because it is true of one glyph; written only where a cluster's glyphs are fewer than its characters, so a base and the marks on it are left alone; joining controls are not counted and not written |

`Row.HeadingFormat` means the header/body distinction was already modelled, which is lucky — table
tagging is otherwise the hardest part, because `/TH` scope and the header/data association is what
actually makes a table navigable.

Item 5 adds two DOM properties. `Table.Summary` is where the proposal put it; `AlternativeText` went on
`Shape` rather than on `Image`, so that a chart gets one too. Both are generated properties, so the
source generator under `PinataLayout.DocumentObjectModel.Generators` carries the cost.

**The break, taken:** `PdfDocumentRenderer.TagContent` and `DocumentRenderer.TagContent` default to
`true`. An untagged document is the thing you ask for. What that costs is set out under "What Stages B
and C settled" above — chiefly that `PdfPage.Resize` refuses a tagged document, and MigraDoc output now
is one.

---

## Stage C — PDF/UA conformance

Tagging a document and *conforming* are not the same, and the gap is mostly rules that are cheap to
check and easy to violate. `PdfDocumentOptions.UAConformance = PdfUAConformance.PdfUA1` is the claim,
and it is enforced rather than stamped on.

Two of these the writer settles rather than demands, because there is only one right answer and
refusing over it would teach nobody anything: `/ViewerPreferences <</DisplayDocTitle true>>` follows
from the claim, and `/Tabs /S` follows from a page being tagged at all — so the second is written for
every tagged page whether or not any claim is made.

Everything else `PdfUaValidator` throws over, naming the rule, before a byte is written:

| rule | checked |
|---|---|
| The document is tagged | yes |
| A title, in the information dictionary | yes |
| `/ViewerPreferences /DisplayDocTitle` | yes — and set, so it only fires on a hand-built document |
| A natural language on the catalog | yes |
| Every page in the tree, with `/StructParents` | yes |
| `/Tabs /S` on every page | yes — and set, as above |
| Every `/Figure` has `/Alt` or `/ActualText` | yes |
| Every `/Note` has an `/ID` | yes |
| No two elements share an `/ID` | yes — the builder refuses it too, while assembling the `/IDTree`, and runs first; this is so a caller can find out by asking rather than by saving |
| Every link annotation has `/Contents` | yes |
| Every link annotation reachable from the tree | yes |
| No content outside the structure tree | **no** — needs a content-stream pass |
| No structure element with no content | **no** |
| Headings do not skip a level | **no** |
| `/ActualText` where the marks and the text disagree | **no** — written at every hyphenation break and around every cluster that is not one glyph for one character, but nothing checks that one is missing |
| Fonts embedded, every glyph reachable through `/ToUnicode` | not checked, and true of everything this library writes |

The PDF/UA-1 identifier goes into the XMP packet that `docs/specs/pdf-a-conformance.md` built —
`pdfuaid:part 1`, and no `pdfuaid:conformance`, because UA-1 has parts and no levels where PDF/A has
both. It is the only place a PDF/UA claim can be made: unlike PDF/A there is no dictionary entry for
it, so a document with a perfect tree and no identifier claims nothing at all. The two claims are
independent and a document may carry both.

A validator that runs after the file is written tells somebody who is no longer in a position to do
anything about it, which is why this one runs during `PrepareForSave`. It is also public, so a caller
may ask the question at a moment of their own choosing.

---

## What this deliberately does not cover

- **PDF/UA-2 (ISO 14289-2:2024).** Built since, and described in `docs/specs/conformance-completeness.md`.
- **Automatic alt text.** If the caller does not supply `AlternativeText`, the image is an artifact or
  the build fails — it is not the library's business to invent a description.
- **Retro-tagging an imported page.** Untagged content coming in through `XPdfForm` or page import
  stays untagged, and a document mixing the two is honestly reported as non-conforming rather than
  quietly labelled.
- **Reading order different from drawing order.** The structure tree defines reading order, so this
  falls out for MigraDoc. For hand-drawn pages the caller controls it by scope order and is on their
  own.
- **Flattening a form** is covered: `PdfAcroForm.Flatten()` re-tags what it draws
  (`docs/specs/form-flattening.md`, section 11). Each appearance becomes a marked-content sequence and
  the widget's `/Form` element becomes a `/Span` naming it.
- **Making the structure tree survive `PdfPage.Resize`.** The proposal guessed that it would survive
  untouched, because the marks move into the form XObject along with the content. That guess is wrong
  in the way that matters: the identifiers move with them, but the page's `/StructParents` indexes the
  *page's* marks, and marks inside a form XObject are indexed by the form's own `/StructParents`
  instead. So the mapping has to be rebuilt, not merely preserved. `PdfPageResizer` goes on refusing,
  which is now the common path rather than an edge case — see above.

## Tests

`PinataLayout.Rendering.Tests` is the right home, as the proposal said: it covers MigraDoc's own
layout, links the content-stream readers out of `src/PdfPinata.Test/Helpers`, and **deliberately
rasterizes nothing**, so it needs neither Ghostscript nor ImageMagick. Structure assertions are exactly
that shape — save, reopen, walk `/StructTreeRoot`, assert the tree — and `Helpers/Structure.cs` is what
turns a walk of `/K` into something a test can say a sentence about.

Two of them are worth pointing at. `ARunningHeadIsFurnitureAndNotSomethingToReadOut` counts the whole
tree rather than looking for the header in it, because the bug it caught was the header being present
and correct-looking. `TaggingDrawsTheSameTextInTheSameOrder`, over in `PdfPinata.Test`, is the other
half of the layout pin: see above for why it compares glyph runs and not bytes.

Stage C's outside opinion is now **veraPDF as a container step**, run by `verapdf-check.ps1` in CI and
on a developer's machine alike — `docs/specs/verapdf-validation.md`. The Java dependency it was going
to cost turned out to cost nothing beyond Docker, which is what running it in a container was for.

## Related

- `docs/specs/cross-reference-streams.md` — land it first; tagging multiplies the object count.
- `docs/specs/pdf-a-conformance.md` — builds the XMP writer Stage C needs.
- Optional content groups become near-free once the marked-content machinery here exists.
