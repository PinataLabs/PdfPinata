# Spec — the conformance rules nothing checks, and the levels nothing can claim

What is left of gap **G4** after PDF/A, XMP, the output intent, attachments and the e-invoice helper
shipped. `docs/specs/pdf-a-conformance.md` is the note for what was built and
`docs/specs/verapdf-validation.md` for how it is validated; this one is for the two things neither
covers.

| item | what | status |
|---|---|---|
| 1 | `PdfPageWalk` — the pruner's resource walk lifted into a base class; `PdfPageResourceUsage` is its second caller | done |
| 2 | Transparency and JPXDecode refused under PDF/A-1; `/Interpolate true` refused under every part | done |
| 3 | A colour space the output intent does not describe is refused, judged by component count over the whole document | done |
| 4 | `PdfAConformance.PdfA1A` / `PdfA2A` / `PdfA3A` — the `A` levels, requiring a tagged document that passes `PdfUaValidator` | done, and veraPDF passes all three |
| 5 | `PdfUAConformance.PdfUA2` — `pdfuaid:part 2`, `rev 2024`, PDF 2.0 namespace, `/FENote`, `/ListNumbering` | done, and veraPDF passes it |
| 6 | Every link annotation carries `/F` with Print set — the flags PDF/A and PDF/UA-2 require and the writer never wrote | done, found by veraPDF |
| 7 | A Factur-X invoice attaching to a prior PDF/A-3a claim keeps it rather than downgrading it | done, found on the way |
| 8 | A page whose content walk gives up is unchecked rather than refused; per-page colour-space judgement | not done, **deliberately** |
| 9 | A structure destination (`/SD`) beside every page destination of a tagged PDF 2.0 document, #746 | done, see "Structure destinations" |

Covered by `src/PdfPinata.Test/IO/ResourceConformanceRulesTests.cs`,
`src/PdfPinata.Test/Annotations/LinkAnnotationConformanceTests.cs`, the `A`-level and PDF/UA-2 tests in
`src/PinataLayout.Rendering.Tests/PdfUaConformanceTests.cs`, and `EInvoiceTests`. The corpus grew from six
documents to nine gated ones — `pdfa-1a`, `pdfa-2a`, `pdfa-3a` — and `pdfua-2` is now the thirteenth.
All thirteen conform.

**The claim raises the version to 2.0, and the version is what decides the tags.** The namespace and
`/FENote` are written for any tagged document at `Version >= 20`, claiming or not, and for none below
it. The claim reaches them by raising the version in `PdfConformanceWriter.SettlePdf20`, which a save
calls before it changes anything. The other two rules, `pdfuaid:rev` and `/ListNumbering`, do not depend on
the version. A PDF/A-1, 2 or 3 claim is refused on a document at PDF 2.0 and beside a PDF/UA-2 claim,
because those parts are defined on PDF 1.4 and 1.7. Both are checked in
`PdfConformanceWriter.CheckVersionAgainstProfile`, which a save runs before it changes the structure
tree, so a document refused at PDF 2.0 can be set to 1.7 and saved with its PDF 1.7 tags.

## Structure destinations

ISO 14289-2 clause 8.8 wants every destination inside a PDF/UA-2 document to be a *structure
destination*: a destination array with a structure element where the page would be. This library wrote
page destinations alone, and for a time did so on purpose, because what `/SD` holds was thought to be
undecided.

**It is decided.** [pdf-issues#162](https://github.com/pdf-association/pdf-issues/issues/162) is
closed and ISO-approved, and the
[published text](https://pdf-issues.pdfa.org/32000-2-2020/clause12.html) says that the dictionary of a
named destination may hold an `/SD` as a go-to action does.
[pdf-issues#140](https://github.com/pdf-association/pdf-issues/issues/140), also approved, keeps a
structure destination out of `/D`, and says a reader should take `/SD` before `/D`. ISO 32000-2
itself was not read.

**What veraPDF 1.30.2 asks.** Ten documents written by hand, alike but for their destinations, were
checked with the PDF/UA-2 profile before any library code was written:

| destination | verdict |
|---|---|
| Link or outline entry, `/A` with `/D` and `/SD` | passes |
| `/A` with a name as its `/D` and no `/SD`, where the named destination has one | passes |
| Named destination, `<</D … /SD …>>` | passes |
| `/Dest` with a structure element as its first item | passes |
| `/OpenAction`, a go-to action with `/SD` | passes |
| `/A` with `/SD 7` | **passes** |
| `/Dest` to a page | fails 8.8, test 1 |
| `/A` with `/D` alone | fails 8.8, test 2 |
| Named destination to a page | fails 8.8, test 1 |
| `/OpenAction` to a page | fails 8.8, test 1 |

Three more were checked later, for an action whose `/D` is a name: a string in `/A` and in `/OpenAction`,
and a name object in `/A` that the catalog's PDF 1.1 `/Dests` defines. Each passes when the named
destination's dictionary has an `/SD`. The same files fail 8.8, test 2, with that `/SD` taken out.

The sixth row is why veraPDF is half of the proof: it looks for the entry and not at where it leads.
`StructureDestinationTests`, in `PdfPinata.Test` and in `PinataLayout.Rendering.Tests`, check the
element.

**What is written, and when.** Every tagged document at `Version >= 20`, claiming or not, as the
namespace and `/FENote` are. An untagged document and one below 2.0 are written as before.

- `/Dest [page …]` on a link or an outline entry becomes `/A <</S /GoTo /D […] /SD […]>>`, because
  `/Dest` holds one destination and may not stand beside `/A`. An array under `/OpenAction` becomes
  the same action. A reader that does not know `/SD` still goes to the page.
- A named destination becomes `<</D […] /SD […]>>`. A link to a name is not changed.
- A go-to action whose `/D` is a destination array gets an `/SD`, in `/AA` and along `/Next` too.
- A go-to action whose `/D` is a name gets none of its own. The name leads to the named destination's
  dictionary, and the `/SD` is there, which is where pdf-issues#162 puts it and where veraPDF looks.
- An `/SD`, or an element as the first item of `/Dest`, that the caller or the file wrote is left alone.

**Which element.** The page's content is read for where each element paints, and nothing in an
artifact or outside the tree counts.

- A destination with a top goes to the topmost line of tagged content at that height or below it and,
  where the destination has a left, right of it. On that line, the first in the order of the content.
- A destination with no top is the page itself. It goes to the first element that *begins* there, and
  only where none does to one that goes on from an earlier page, because a reader that goes by the
  element goes to where the element begins. An element begins on the page of its first content item,
  which may be in a transparency group or in an element inside it. Its own `/Pg` does not say: it is
  absent when all its content is in groups.
- Where there is nothing, there is no `/SD`. The nearest element above, or on the next page, would be a
  place nobody asked for. Under a PDF/UA-2 claim the save throws and names the destination. It throws
  for a link to a name that the document does not have, too.

**A second save starts from what the caller said.** `TakeBack` undoes the last save's changes before
anything is prepared, so an element removed since is not named again, and a document set back to 1.7 is
written with its `/Dest`.

**An imported page leaves its structure destinations behind**, as it does its `/StructParents`: they
name elements of a tree that is not imported. The `/SD` of a go-to action goes, and its `/D` stays. A
`/Dest` that names an element goes to the page the element begins on, if that page is imported too.

**The cost** is one reading of each page that a destination goes to, however many go there. On a
PinataLayout document with a heading and a link on each page, one Release run each, the first save at
2.0 took 528 ms against 455 ms at 1.7 for 509 pages, and 4.9 s against 2.0 s for 2,033.

**Limits.**

- A destination below the last tagged content of its page, or in a running head or foot where nothing
  tagged is below it, has no element. PDF/UA-2 refuses it.
- The height of a line of text is taken from the font size, not from the font's own box.
- No reader that goes by `/SD` was tried.

## Problem Statement

**Four archival rules are real, and none of them is checked.** A document may claim PDF/A-1 and paint
with transparency; it may claim PDF/A-1 and carry a JPEG 2000 image; it may claim any profile at all
and set an image to interpolate; and it may hold RGB and CMYK content together while naming an output
intent that describes only one of them. Each is a genuine requirement of the standard, each is
something this library can produce, and each passes a save without a word.

The conformance writer says so in its own comments rather than implying it by silence, which is
honest, and the reason is the same in all four cases: answering the question means **walking every
page's resources**, and nothing does that walk. Transparency can be answered for one form XObject and
not for a page. JPEG 2000 means looking at every image. Colour space means looking at every colour
space in use, not the one the document was configured with.

So a caller learns from veraPDF, or from their customer, what a successful save did not tell them.

**And three profiles cannot be claimed at all.** The archival enum offers the `B` levels only —
conformance to the *look* of the document. The `A` levels, which additionally require the document to
be tagged, are absent, and so is PDF/UA-2. This was the right scope when nothing produced a structure
tree. Tagged output shipped months ago and is on by default for everything MigraDoc renders, so the
library now routinely produces documents that would satisfy PDF/A-2a and has no way to say so.

The two halves are one spec because they share the missing piece and because they are validated the
same way.

## Solution

**One walk, built once, that four rules ask questions of.** The traversal already exists: the resource
pruner reads a page's content stream, follows every resource it names, descends into nested form
XObjects and into the soft masks hanging off graphics states, and stops at a sane depth. It walks a
page's resources to decide what to throw away. The same walk can say what a page *uses*, and the four
unenforced rules are all questions about what a page uses.

So the walk is lifted out of the pruner into something both callers use, and the pruner keeps
behaving exactly as it does today. Then each rule is a question asked of the result, refused at save
with the message style the conformance writer already uses — naming the rule, naming the profile, and
naming what to do about it.

**And the enums grow.** An `A` level claim is the archival rules of its part plus the tagging rules
the accessibility validator already enforces. Both axes exist and both already refuse what they can
check, so claiming PDF/A-2a is claiming both at once and being held to both.

Every new claim gets a document in the conformance corpus, so it is validated by veraPDF in CI rather
than asserted by its author.

## User Stories

1. As a developer claiming PDF/A-1, I want a save to refuse when the document paints with
   transparency, so that I find out from my own build rather than from a validator weeks later.
2. As a developer claiming PDF/A-1, I want a save to refuse a JPEG 2000 image, so that a picture
   chosen for its compression does not quietly void the claim.
3. As a developer claiming any archival profile, I want a save to refuse an image set to interpolate,
   so that a display hint does not cost me conformance.
4. As a developer whose document mixes RGB and CMYK, I want a save to refuse when the output intent
   describes only one of them, so that the colours in my archive mean something in fifty years.
5. As a developer, I want each of those refusals to name the rule and the profile, so that I can
   decide whether to fix the document or to claim a later profile that permits it.
6. As a developer, I want the refusal to happen at save rather than at the claim for these four rules,
   so that I can claim a profile before I have drawn the pages.
7. As a developer, I want the rules that *can* be settled at the moment of the claim to keep being
   settled there, so that the recent improvement in when I find out is not undone.
8. As a developer of an archive, I want to claim PDF/A-2a, so that my documents are archival and
   accessible under one claim rather than two.
9. As a developer, I want to claim PDF/A-1a, so that the oldest and strictest archival profile is
   available to a tagged document.
10. As a developer sending hybrid e-invoices, I want to claim PDF/A-3a, so that an invoice can carry
    its XML and be accessible at the same time.
11. As a developer, I want to claim PDF/UA-2, so that I can meet the current accessibility standard
    rather than only its predecessor.
12. As a developer claiming an `A` level on an untagged document, I want to be refused with a message
    that tells me tagging is what is missing, so that the fix is obvious.
13. As a developer, I want an `A` level claim to be held to every rule its `B` sibling is held to, so
    that the stronger claim is genuinely stronger.
14. As a procurement officer, I want the library's claims to have been validated by an independent
    tool, so that a claim in a tender response is evidence rather than assertion.
15. As a maintainer, I want each new claim to add a document to the conformance corpus, so that a
    regression in it fails the build rather than a customer's ingestion.
16. As a maintainer, I want one walk of a page's resources rather than two, so that the pruner and the
    conformance rules cannot disagree about what a page uses.
17. As a maintainer, I want the pruner's behaviour to be unchanged by the extraction of that walk, so
    that a refactoring does not become a feature change.
18. As a maintainer, I want the walk to be depth-limited as it already is, so that a malformed
    document cannot make the writer run away.
19. As a maintainer, I want new enum members appended and never inserted, so that an assembly compiled
    against the old enum does not silently land in a different profile.
20. As a developer with a document that legitimately uses transparency, I want the refusal to point at
    PDF/A-2, so that I learn the cheapest way out.
21. As a developer, I want a document that claims nothing to be unaffected by all of this, so that the
    common path costs nothing.
22. As a maintainer, I want the four rules to be listed somewhere as enforced once they are, so that
    the comments admitting they are not stop being true and stop being there.

## Implementation Decisions

**The walk is lifted, not duplicated.** The resource pruner's traversal becomes a shared walk over a
page that reports what the page uses; the pruner is then one caller of it and the conformance rules
are another. It already handles the things a second implementation would get wrong: resources named
by a content stream rather than merely present in the dictionary, nested form XObjects with resource
dictionaries of their own, soft masks reached through graphics state parameter dictionaries, and a
depth limit for documents that nest without end.

**The walk reports; it does not judge.** It answers what images, XObjects, colour spaces and graphics
state entries a page uses. Every conformance rule is then a question asked of that answer, written
with the other conformance rules rather than inside the walk. A walk that knew about PDF/A would have
to be changed for every future rule.

**These four are save-time rules, not claim-time rules.** The recent move of what can be settled early
to the moment of the claim stands and is not disturbed: a claim is refused immediately when the
document as it stands already breaks it. What a page will contain is not knowable when the claim is
made, so resource rules are enforced where they always could be — at save, before the bytes go out.

**Which rule applies to which profile is part of the rule, not part of the walk.** Transparency and
JPEG 2000 are refused for PDF/A-1 and permitted by later parts. Interpolation is refused by all of
them. The colour space question applies wherever an output intent is required.

**Both conformance enums grow by appending.** The archival enum gains its `A` levels and the
accessibility enum gains its second part. Members are added **after** the existing ones and no
existing value moves — the same lesson the open-mode enum recorded, for the same reason: the compiler
inlines an enum constant at the call site, so renumbering silently redirects callers compiled against
the old assembly.

**An `A` level claim is the conjunction of two sets of rules that already exist.** The archival rules
of that part, and the tagging rules the accessibility validator already holds a document to. The
implementation is a claim that requires both rather than a third set of rules written out again.

**An `A` level claim on an untagged document is refused at the claim**, because that is settleable
immediately: a document with no structure tree cannot become tagged by being saved.

**Every new claim gets a corpus document.** The corpus exists so that a claim is validated by an
outside tool rather than by the author of the claim, and a new claim without one is a claim nobody has
checked. The corpus documents each make a claim on purpose, because flavour detection is automatic and
a file claiming nothing is held to the fallback flavour.

**The admissions in the conformance writer's comments are deleted as each rule lands.** They are
accurate today and become a lie the moment the rule is enforced.

## Testing Decisions

**What makes a good test here.** Build a document that breaks the rule, claim the profile, save, and
assert that the save was refused and that the message names the rule. Build the same document without
the offending feature and assert the save succeeds. Both are entirely external: the caller sets an
option, calls save, and either gets bytes or gets told why not. A test that reaches into the walk and
asserts what it found is testing the mechanism, and the mechanism is expected to move when the pruner
is next touched.

**Modules tested.** `PdfPinata.Test` for the rules and the refusals, using the existing helper that
builds a document claiming a profile. `ConformanceCorpus` for the new claims, which is not a test
project but is the gate: it writes one document per claim, and the validation script runs the same way
locally and in CI and fails the build on a regression.

**Prior art.** The existing conformance tests for refusal-shaped assertions — claim, save, expect a
throw naming the rule. The stream-length and CID font tests for what a corpus finding turns into once
it is pinned. The pruner's own tests for the walk: extracting it must leave them passing untouched,
and if they need changing, the extraction changed behaviour and has gone wrong.

**Cases that must exist.**

- A PDF/A-1 claim over a page drawn with transparency is refused; the same page under PDF/A-2 is not.
- A PDF/A-1 claim over a JPEG 2000 image is refused; under PDF/A-2 it is not.
- An interpolated image is refused under every archival profile.
- A document mixing device colour spaces against its output intent is refused.
- Transparency reached only through a nested form XObject is still found — the case a shallower walk
  would miss and the reason the walk is the pruner's rather than a new one.
- Transparency reached only through a soft mask on a graphics state is still found.
- Each new `A` level and PDF/UA-2 can be claimed, saved and reopened.
- An `A` level claimed on an untagged document is refused at the claim, naming tagging.
- A document claiming nothing saves unchanged in every one of these cases.
- The pruner's existing behaviour is unchanged.

**Validation.** Six corpus documents conform today; each new claim adds one and all of them must
conform. That is the only test in this repository that is not written by the same people who wrote the
feature, which is precisely why the claims go through it.

## Out of Scope

- **Validating a document this library did not produce.** The conformance machinery refuses to write
  what breaks a rule; it is not a validator, and turning it into one is a different product.
- **Fixing a document that breaks a rule.** Refusing is the contract. Silently flattening transparency
  or re-encoding an image would produce a document the caller did not ask for.
- **Every remaining rule of every profile.** The four here are the ones the code admits to skipping.
  Others exist, and veraPDF remains the authority.
- **PDF/A-4.** A later part with its own rules and a different relationship to PDF 2.0. Nothing here
  is aimed at it.
- **Changing what the corpus documents draw.** They exist to make claims, not to be pretty.

## Further Notes

The four unenforced rules were listed as one item — "the page-resource walk" — because they are one
piece of work wearing four hats. The fourth of them, the colour space question, is easy to miss: it is
recorded in a different comment from the other three and it is the one a mixed-mode document hits in
practice.

There is a pleasing economy in where the walk comes from. The pruner exists to make files smaller, was
written for a completely different reason, and turns out to have solved the hard part of a conformance
problem years before the conformance problem was stated. Using it is cheaper than writing a second
walk, and it also means the answer to "what does this page use" cannot differ between the code that
throws things away and the code that judges what is left.
