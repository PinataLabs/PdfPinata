using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Actions;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   The structure destination a tagged PDF 2.0 document has beside each destination inside it
///   (ISO 32000-2 12.3.2.3), and which element it names. An element is known here by its
///   <c>/ID</c>, which survives the file.
/// </summary>
public class StructureDestinationTests
{
    private static readonly PdfRectangle Somewhere = new(new XRect(50, 700, 100, 20));

    // ── Who gets one ──────────────────────────────────────────────────────────────────────────────

    [Test]
    public void ALinkToAPageGoesByAnActionThatNamesThePageAndTheElement()
    {
        var document = TwoPages(out _);
        document.Pages[0].AddDocumentLink(Somewhere, 2, 600);

        var saved = document.Reopened();

        var link = saved.Pages[0].Annotations[0];
        link.Elements.ContainsKey("/Dest").Should().BeFalse("an annotation has a /Dest or an /A and never both");
        var action = link.Elements.GetDictionary("/A");
        action.Elements.GetName("/S").Should().Be("/GoTo");
        PageOf(action).Should().Be(saved.Pages[1].Reference.ObjectNumber, "a reader with no structure destinations goes by the page");
        ElementOf(action).Should().Be("body");
        foreach (var key in new[] { "/D", "/SD" })
        {
            var destination = action.Elements.GetArray(key);
            destination.Elements.GetName(1).Should().Be("/XYZ");
            destination.Elements.GetReal(3).Should().Be(600);
        }
    }

    [Test]
    public void AnOutlineEntryNamesTheElementItGoesTo()
    {
        var document = TwoPages(out _);
        document.Outlines.Add("Chapter", document.Pages[1]).Outlines.Add("Body", document.Pages[1]).Top = 600;

        var saved = document.Reopened();

        // Raw, because reading an entry through PdfDocument.Outlines turns its action into a /Dest.
        var chapter = saved.Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        chapter.Elements.ContainsKey("/Dest").Should().BeFalse();
        ElementOf(chapter.Elements.GetDictionary("/A")).Should().Be("heading");
        ElementOf(chapter.Elements.GetDictionary("/First").Elements.GetDictionary("/A")).Should().Be("body");
        saved.Outlines[0].DestinationPage.Should().BeSameAs(saved.Pages[1]);
    }

    [Test]
    public void ANamedDestinationHoldsBothAndTheLinkKeepsTheName()
    {
        var document = TwoPages(out _);
        document.NamedDestinations.Add("body", document.Pages[1], 600);
        document.Pages[0].AddNamedLink(Somewhere, "body");

        var saved = document.Reopened();

        var named = NamedIn(saved);
        ElementOf(named).Should().Be("body");
        PageOf(named).Should().Be(saved.Pages[1].Reference.ObjectNumber);
        named.Elements.ContainsKey("/S").Should().BeFalse("it is not an action");
        saved.Pages[0].Annotations[0].Elements.GetString("/Dest").Should().Be("body");
        saved.NamedDestinations.Resolve("body").Should().NotBeNull();
    }

    [Test]
    public void TheDestinationTheDocumentOpensAtNamesItsElement()
    {
        var document = TwoPages(out _);
        document.Internals.Catalog.Elements["/OpenAction"] = Destination(document.Pages[1], "/Fit");

        var action = document.Reopened().Internals.Catalog.Elements.GetDictionary("/OpenAction");

        action.Elements.GetName("/S").Should().Be("/GoTo");
        ElementOf(action).Should().Be("heading");
    }

    [Test]
    public void AGoToActionTheCallerMadeIsGivenOneAndSoIsTheActionAfterIt()
    {
        var document = TwoPages(out _);
        var after = GoTo(document, Destination(document.Pages[1], "/FitH", new PdfReal(600)));
        var action = GoTo(document, Destination(document.Pages[0], "/Fit"));
        action.Elements["/Next"] = after;
        var link = new PdfLinkAnnotation(document) { Rectangle = Somewhere };
        link.Elements["/A"] = action;
        document.Pages[0].Annotations.Add(link);

        var saved = document.Reopened().Pages[0].Annotations[0].Elements.GetDictionary("/A");

        ElementOf(saved).Should().Be("cover");
        ElementOf(saved.Elements.GetDictionary("/Next")).Should().Be("body");
    }

    [Test]
    public void AGoToActionThatGoesByANameLeavesTheElementToTheNamedDestination()
    {
        var document = TwoPages(out _);
        document.NamedDestinations.Add("body", document.Pages[1], 600);
        var action = new PdfGoToAction(document);
        action.Elements["/D"] = new PdfString("body");
        document.Internals.Catalog.Elements["/OpenAction"] = action;

        var saved = document.Reopened();

        var opened = saved.Internals.Catalog.Elements.GetDictionary("/OpenAction");
        opened.Elements.GetString("/D").Should().Be("body");
        opened.Elements.ContainsKey("/SD").Should().BeFalse("the name leads to a dictionary that has one");
        ElementOf(NamedIn(saved)).Should().Be("body");
    }

    [Test, Timeout(5000)]
    public async Task ActionsInAnArrayThatHoldsItselfAreEachVisitedOnce()
    {
        var document = TwoPages(out _);
        var next = new PdfArray(document);
        document.Internals.AddObject(next);
        next.Elements.Add(next.Reference);
        next.Elements.Add(GoTo(document, Destination(document.Pages[1], "/FitH", new PdfReal(600))));
        var action = GoTo(document, Destination(document.Pages[0], "/Fit"));
        action.Elements["/Next"] = next.Reference;
        document.Internals.Catalog.Elements["/OpenAction"] = action;

        var saved = await Interruptibly.Run(() => document.Reopened());

        var opened = saved.Internals.Catalog.Elements.GetDictionary("/OpenAction");
        ElementOf(opened).Should().Be("cover");
        ElementOf(opened.Elements.GetArray("/Next").Elements.GetDictionary(1)).Should().Be("body");
    }

    [Test]
    public void AStructureDestinationOfTheCallersOwnIsLeftAlone()
    {
        var document = TwoPages(out var elements);
        var action = GoTo(document, Destination(document.Pages[1], "/Fit"));
        action.Elements["/SD"] = new PdfArray(document, elements["cover"].Reference, new PdfName("/FitB"));
        document.Internals.Catalog.Elements["/OpenAction"] = action;
        var link = new PdfLinkAnnotation(document) { Rectangle = Somewhere };
        link.Elements["/Dest"] = new PdfArray(document, elements["body"].Reference, new PdfName("/Fit"));
        document.Pages[0].Annotations.Add(link);

        var saved = document.Reopened();

        var opened = saved.Internals.Catalog.Elements.GetDictionary("/OpenAction");
        ElementOf(opened).Should().Be("cover");
        opened.Elements.GetArray("/SD").Elements.GetName(1).Should().Be("/FitB");
        IdOf(saved.Pages[0].Annotations[0].Elements.GetArray("/Dest")).Should().Be("body");
    }

    [Test]
    [Arguments(17, true)]
    [Arguments(20, false)]
    public void NothingChangesBelowPdf20OrInAnUntaggedDocument(int version, bool tagged)
    {
        PdfDocument document;
        if (tagged)
        {
            document = TwoPages(out _);
        }
        else
        {
            document = new PdfDocument();
            document.AddPage();
            document.AddPage();
        }

        document.Version = version;
        document.Pages[0].AddDocumentLink(Somewhere, 2, 600);
        document.Outlines.Add("Body", document.Pages[1]);
        document.NamedDestinations.Add("body", document.Pages[1], 600);

        var saved = document.Reopened();

        saved.Pages[0].Annotations[0].Elements.GetArray("/Dest").Should().NotBeNull();
        saved.Pages[0].Annotations[0].Elements.ContainsKey("/A").Should().BeFalse();
        saved.Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First")
            .Elements.GetArray("/Dest").Should().NotBeNull();
        saved.Internals.Catalog.Elements.GetDictionary("/Names").Elements.GetDictionary("/Dests")
            .Elements.GetArray("/Names").Elements.GetArray(1).Should().NotBeNull();
    }

    // ── Which element ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    ///   The page is A4, 842 points high. The heading's baseline is at 742 and the body's two lines
    ///   are at 592 and 572, all in 12 point.
    /// </summary>
    [Test]
    [Arguments(842, "heading")]
    [Arguments(742, "heading")]
    [Arguments(735, "body")]
    [Arguments(592, "body")]
    [Arguments(580, "body")]
    public void TheElementIsTheOneAtThePlaceOrTheFirstBelowIt(double top, string expected)
    {
        var document = TwoPages(out _);
        document.Pages[0].AddDocumentLink(Somewhere, 2, top);

        ElementOf(ActionOf(document)).Should().Be(expected);
    }

    [Test]
    public void OfTwoColumnsTheElementIsTheOneTheLeftEdgeIsIn()
    {
        var document = Tagged(out var root);
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            Draw(gfx, Element(document, root, "left"), "Left", 50, 100);
            Draw(gfx, Element(document, root, "right"), "Right", 300, 100);
        }

        ElementAt(document, Destination(page, "/XYZ", new PdfReal(300), new PdfReal(800), new PdfReal(0)))
            .Should().Be("right");
        ElementAt(document, Destination(page, "/XYZ", PdfNull.Value, new PdfReal(800), new PdfReal(0)))
            .Should().Be("left", "the first of a line is where reading it starts");
        ElementAt(document, Destination(page, "/FitV", new PdfReal(290))).Should().Be("right");
        ElementAt(document, Destination(page, "/FitR", new PdfReal(290), new PdfReal(0), new PdfReal(500), new PdfReal(800)))
            .Should().Be("right");
    }

    [Test]
    public void APictureAPathAndAGroupAreContentAndAnArtifactIsNot()
    {
        var document = Tagged(out var root);
        var page = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            using (gfx.BeginArtifact())
                gfx.DrawRectangle(XBrushes.Gray, 0, 0, 500, 10);
            using (gfx.BeginMarkedContent(Element(document, root, "filled")))
                gfx.DrawRectangle(XBrushes.Gray, 50, 50, 100, 50);
            using (gfx.BeginMarkedContent(Element(document, root, "stroked")))
                gfx.DrawLine(XPens.Black, 50, 150, 200, 150);
            using (gfx.BeginMarkedContent(Element(document, root, "gradient")))
                gfx.DrawRectangle(new XLinearGradientBrush(new XRect(50, 200, 100, 50), XColors.Red, XColors.Blue,
                    XLinearGradientMode.Horizontal), 50, 200, 100, 50);
            using (gfx.BeginTransparencyGroup(new XRect(0, 300, 500, 100), 0.5))
                Draw(gfx, Element(document, root, "grouped"), "Grouped", 50, 350);
            using (gfx.BeginMarkedContent(Element(document, root, "picture")))
            using (var image = XImage.FromStream(() => PngStream()))
                gfx.DrawImage(image, 50, 400, 100, 50);
        }

        string At(double down) => ElementAt(document, Destination(page, "/FitH", new PdfReal(page.Height.Point - down)));

        At(0).Should().Be("filled");
        At(110).Should().Be("stroked");
        At(160).Should().Be("gradient");
        At(260).Should().Be("grouped");
        At(370).Should().Be("picture");
    }

    [Test]
    public void APageGoesToWhatBeginsOnItRatherThanToWhatGoesOnFromThePageBefore()
    {
        var document = Tagged(out var root);
        var running = Element(document, root, "running");
        var next = Element(document, root, "next");
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            Draw(gfx, running, "Begins here", 50, 100);
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            Draw(gfx, running, "and ends here.", 50, 100);
            Draw(gfx, next, "Next", 50, 200);
        }
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            Draw(gfx, next, "goes on.", 50, 100);

        ElementAt(document, Destination(document.Pages[1], "/Fit")).Should().Be("next");
        ElementAt(document, Destination(document.Pages[1], "/FitH", new PdfReal(800))).Should()
            .Be("running", "a place on the page is in the element that is there, wherever that began");
        ElementAt(document, Destination(document.Pages[2], "/Fit")).Should().Be("next", "nothing begins there");
    }

    public static IEnumerable<Func<(string, Action<PdfDocument, PdfStructureElement, XGraphics>, bool)>> Beginnings()
    {
        yield return () => ("in groups on both pages", DrawGrouped, true);
        yield return () => ("in a group, and goes on outside one", DrawGrouped, false);
        yield return () => ("with an element inside it", (document, running, gfx) =>
            Draw(gfx, document.Structure.CreateElement(PdfTag.Span, running), "Begins here", 50, 100), false);
    }

    [Test]
    [MethodDataSource(nameof(Beginnings))]
    public void AnElementBeginsWhereTheFirstOfItsContentIsHoweverThatIsHeld(
        string begins, Action<PdfDocument, PdfStructureElement, XGraphics> begin, bool goesOnInAGroup)
    {
        var document = Tagged(out var root);
        var running = Element(document, root, "running");
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            begin(document, running, gfx);
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            if (goesOnInAGroup)
                DrawGrouped(document, running, gfx);
            else
                Draw(gfx, running, "and ends here.", 50, 100);
            Draw(gfx, Element(document, root, "next"), "Next", 50, 200);
        }

        ElementAt(document, Destination(document.Pages[1], "/Fit")).Should().Be("next", begins);
    }

    // ── No element to name ────────────────────────────────────────────────────────────────────────

    [Test]
    public void ADestinationWithNothingTaggedAtItOrBelowItKeepsItsPageAlone()
    {
        var document = TwoPages(out _);
        document.AddPage();
        document.Structure.RegisterPage(document.Pages[2]);
        document.Pages[0].AddDocumentLink(Somewhere, 2, 20);
        document.Outlines.Add("Blank", document.Pages[2]);
        document.NamedDestinations.Add("blank", document.Pages[2]);

        var bytes = Saved.Bytes(document);
        var saved = Saved.Open(bytes);

        saved.Pages[0].Annotations[0].Elements.GetArray("/Dest").Should().NotBeNull();
        saved.Outlines[0].Elements.GetArray("/Dest").Should().NotBeNull();
        KeysNamed(saved, "/SD").Should().Be(0);
    }

    [Test]
    public void AnElementTakenOutOfTheTreeIsNotNamed()
    {
        var document = TwoPages(out var elements);
        document.Pages[0].AddDocumentLink(Somewhere, 2);
        Parent(elements["heading"]).Elements.GetArray("/K").Elements.Remove(elements["heading"].Reference);

        ElementOf(ActionOf(document)).Should().Be("body");
    }

    [Test]
    public void APdfUa2ClaimRefusesADestinationThatNamesNoElement()
    {
        Refusing(document => document.Pages[0].AddDocumentLink(Somewhere, 2, 20), "An annotation on page 1*PDF/UA-2*");
        Refusing(document => document.Outlines.Add("Foot", document.Pages[1]).Top = 20, "The outline entry 'Foot'*");
        Refusing(document => document.NamedDestinations.Add("foot", document.Pages[1], 20), "The named destination 'foot'*");
        Refusing(document => document.Pages[0].AddNamedLink(Somewhere, "nowhere"), "An annotation on page 1*'nowhere'*does not name*");
        Refusing(document => document.Internals.Catalog.Elements["/OpenAction"] =
            Destination(document.Pages[1], "/FitH", new PdfReal(20)), "/OpenAction*");

        static void Refusing(Action<PdfDocument> add, string message)
        {
            var document = TwoPages(out _);
            document.Info.Title = "Refused";
            document.Structure.Language = "en-GB";
            document.Options.UAConformance = PdfUAConformance.PdfUA2;
            add(document);

            var saving = () => Saved.Bytes(document);

            saving.Should().Throw<InvalidOperationException>().WithMessage(message);
        }
    }

    // ── Saving again ──────────────────────────────────────────────────────────────────────────────

    [Test]
    public void ALinkWrittenBelowPdf20FirstIsGivenOneByTheNextSave()
    {
        var document = TwoPages(out _);
        document.Info.Title = "Saved twice";
        document.Structure.Language = "en-GB";
        var made = document.Pages[0].AddDocumentLink(Somewhere, 2);
        made.Contents = "To the second page";
        document.Structure.AddAnnotation(document.Structure.CreateElement(PdfTag.Link), document.Pages[0], made);
        document.Version = 17;
        Saved.Bytes(document);

        document.Version = 20;
        document.Options.UAConformance = PdfUAConformance.PdfUA2;
        var link = document.Reopened().Pages[0].Annotations[0];

        link.Elements.ContainsKey("/Dest").Should().BeFalse();
        ElementOf(link.Elements.GetDictionary("/A")).Should().Be("heading");
    }

    [Test]
    public void ASecondSaveStartsFromWhatTheCallerSaid()
    {
        var document = TwoPages(out var elements);
        document.Pages[0].AddDocumentLink(Somewhere, 2);
        document.Outlines.Add("Chapter", document.Pages[1]);
        document.NamedDestinations.Add("chapter", document.Pages[1]);
        var opening = document.Internals.Catalog.Elements["/OpenAction"] = Destination(document.Pages[1], "/Fit");
        Saved.Bytes(document);

        Parent(elements["heading"]).Elements.GetArray("/K").Elements.Remove(elements["heading"].Reference);
        var again = document.Reopened();
        ElementOf(again.Pages[0].Annotations[0].Elements.GetDictionary("/A")).Should().Be("body");
        ElementOf(NamedIn(again)).Should().Be("body");
        ElementOf(again.Internals.Catalog.Elements.GetDictionary("/OpenAction")).Should().Be("body");

        document.Version = 17;
        var lowered = document.Reopened();
        KeysNamed(lowered, "/SD").Should().Be(0);
        lowered.Pages[0].Annotations[0].Elements.GetArray("/Dest").Should().NotBeNull();
        lowered.Pages[0].Annotations[0].Elements.ContainsKey("/A").Should().BeFalse();
        lowered.Internals.Catalog.Elements.GetArray("/OpenAction").Should().NotBeNull();
        document.Internals.Catalog.Elements["/OpenAction"].Should().BeSameAs(opening);
    }

    // ── A file that has them ──────────────────────────────────────────────────────────────────────

    [Test]
    public void AnOutlineReadFromAFileKeepsItsStructureDestination()
    {
        var document = TwoPages(out _);
        document.Outlines.Add("Chapter", document.Pages[1]);
        var read = document.Reopened();

        read.Outlines[0].DestinationPage.Should().BeSameAs(read.Pages[1]);

        var again = read.Reopened().Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        ElementOf(again.Elements.GetDictionary("/A")).Should().Be("heading");
    }

    [Test]
    public void AnOutlineReadFromAFileAndSentElsewhereForgetsIt()
    {
        var document = TwoPages(out _);
        document.Outlines.Add("Chapter", document.Pages[1]);
        var read = document.Reopened();

        read.Outlines[0].Top = 300;

        var again = read.Reopened().Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        again.Elements.ContainsKey("/A").Should().BeFalse();
        again.Elements.GetArray("/Dest").Elements.GetReal(3).Should().Be(300);
    }

    [Test]
    public void AnOutlineEntryThatNamesAnElementAndNoPageIsReadAndWrittenBack()
    {
        var document = TwoPages(out var elements);
        var entry = new PdfOutline { Title = "Body" };
        document.Outlines.Add(entry);
        entry.Elements["/Dest"] = new PdfArray(document, elements["body"].Reference, new PdfName("/Fit"));
        var read = document.Reopened();

        read.Outlines[0].DestinationPage.Should().BeNull("an element is not a page");

        var again = read.Reopened().Internals.Catalog.Elements.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        IdOf(again.Elements.GetArray("/Dest")).Should().Be("body");
    }

    public static IEnumerable<Func<(string, Action<PdfDocument, PdfDocument>)>> Imports()
    {
        yield return () => ("AddPage", (target, source) =>
        {
            target.AddPage(source.Pages[0]);
            target.AddPage(source.Pages[1]);
        });
        yield return () => ("a deep copy", (target, source) =>
        {
            target.AddPage(source.Pages[0], AnnotationCopyingType.DeepCopy);
            target.AddPage(source.Pages[1], AnnotationCopyingType.DeepCopy);
        });
        yield return () => ("InsertRange", (target, source) => target.Pages.InsertRange(0, source, 0, 2));
    }

    [Test]
    [MethodDataSource(nameof(Imports))]
    public void AnImportedLinkGoesToItsPageAndBringsNoneOfTheTreeItLeft(
        string path, Action<PdfDocument, PdfDocument> import)
    {
        var document = TwoPages(out var elements);
        document.Pages[0].AddDocumentLink(Somewhere, 2, 600);
        document.NamedDestinations.Add("body", document.Pages[1], 600);
        document.Pages[0].AddNamedLink(Somewhere, "body");
        var direct = new PdfLinkAnnotation(document) { Rectangle = Somewhere };
        direct.Elements["/Dest"] = new PdfArray(document, elements["body"].Reference, new PdfName("/Fit"));
        document.Pages[0].Annotations.Add(direct);
        var target = new PdfDocument();

        import(target, document.Reopened(PdfDocumentOpenMode.Import));
        var saved = target.Reopened();

        var links = saved.Pages[0].Annotations;
        links.Count.Should().Be(3, path);
        var action = links[0].Elements.GetDictionary("/A");
        PageOf(action).Should().Be(saved.Pages[1].Reference.ObjectNumber);
        ((PdfReference)links[1].Elements.GetArray("/Dest").Elements[0]).ObjectNumber.Should()
            .Be(saved.Pages[1].Reference.ObjectNumber);
        ((PdfReference)links[2].Elements.GetArray("/Dest").Elements[0]).ObjectNumber.Should()
            .Be(saved.Pages[1].Reference.ObjectNumber, "the page the element is on is where the link went");
        KeysNamed(saved, "/SD").Should().Be(0);
        saved.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Count(item => item.Elements.GetName("/Type") is "/StructElem" or "/StructTreeRoot").Should().Be(0);
    }

    public static IEnumerable<Func<(string, Action<PdfDocument, PdfStructureElement, XGraphics>)>> Contents()
    {
        yield return () => ("a mark in a group", DrawGrouped);
        yield return () => ("an element inside it", (document, target, gfx) =>
            Draw(gfx, document.Structure.CreateElement(PdfTag.Span, target), "Inside", 50, 100));
        yield return () => ("an annotation", (document, target, gfx) =>
        {
            var note = document.Pages[1].AddWebLink(Somewhere, "https://example.com");
            document.Structure.AddAnnotation(target, document.Pages[1], note);
        });
    }

    [Test]
    [MethodDataSource(nameof(Contents))]
    public void AnImportedLinkToAnElementThatStatesNoPageGoesToThePageOfItsContent(
        string content, Action<PdfDocument, PdfStructureElement, XGraphics> draw)
    {
        var document = Tagged(out var root);
        var target = Element(document, root, "target");
        var first = document.AddPage();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            draw(document, target, gfx);
        target.Elements.ContainsKey("/Pg").Should().BeFalse();
        var link = new PdfLinkAnnotation(document) { Rectangle = Somewhere };
        link.Elements["/Dest"] = new PdfArray(document, target.Reference, new PdfName("/Fit"));
        first.Annotations.Add(link);
        var source = document.Reopened(PdfDocumentOpenMode.Import);
        var imported = new PdfDocument();

        imported.AddPage(source.Pages[0]);
        imported.AddPage(source.Pages[1]);
        var saved = imported.Reopened();

        saved.Pages[0].Annotations.Count.Should().Be(1, content);
        var destination = saved.Pages[0].Annotations[0].Elements.GetArray("/Dest");
        ((destination.Elements[0] as PdfReference)?.ObjectNumber).Should()
            .Be(saved.Pages[1].Reference.ObjectNumber, "the page of " + content + " is where the link went");
    }

    [Test, Timeout(5000)]
    public async Task AnImportedLinkToAnElementInsideItselfIsReadOnce()
    {
        var document = TwoPages(out var elements);
        var link = new PdfLinkAnnotation(document) { Rectangle = Somewhere };
        link.Elements["/Dest"] = new PdfArray(document, elements["body"].Reference, new PdfName("/Fit"));
        document.Pages[0].Annotations.Add(link);
        var source = document.Reopened(PdfDocumentOpenMode.Import);
        var element = (PdfDictionary)((PdfReference)source.Pages[0].Annotations[0].Elements.GetArray("/Dest").Elements[0]).Value;
        var kids = new PdfArray(source);
        source.Internals.AddObject(kids);
        kids.Elements.Add(kids.Reference);
        kids.Elements.Add(element.Reference);
        element.Elements["/K"] = kids.Reference;
        var imported = new PdfDocument();

        await Interruptibly.Run(() =>
        {
            imported.AddPage(source.Pages[0]);
            imported.AddPage(source.Pages[1]);
        });

        var destination = imported.Reopened().Pages[0].Annotations[0].Elements.GetArray("/Dest");
        ((destination.Elements[0] as PdfReference)?.ObjectNumber).Should().NotBeNull("the element still states its page");
    }

    // ── Fixtures ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>A tagged PDF 2.0 document: a cover, then a page with a heading and a body of two lines.</summary>
    private static PdfDocument TwoPages(out Dictionary<string, PdfStructureElement> elements)
    {
        var document = Tagged(out var root);
        var made = new[] { "cover", "heading", "body" }.ToDictionary(id => id, id => Element(document, root, id));
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
            Draw(gfx, made["cover"], "Cover", 50, 100);
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            Draw(gfx, made["heading"], "Heading", 50, 100);
            using (gfx.BeginMarkedContent(made["body"]))
            {
                gfx.DrawString("The first line", new XFont("Arial", 12), XBrushes.Black, 50, 250);
                gfx.DrawString("and the second.", new XFont("Arial", 12), XBrushes.Black, 50, 270);
            }
        }

        elements = made;
        return document;
    }

    private static PdfDocument Tagged(out PdfStructureElement root)
    {
        var document = new PdfDocument { Version = 20 };
        root = document.Structure.CreateElement(PdfTag.Document);
        return document;
    }

    private static PdfStructureElement Element(PdfDocument document, PdfStructureElement root, string id)
    {
        var element = document.Structure.CreateElement(PdfTag.P, root);
        element.Id = id;
        return element;
    }

    private static void Draw(XGraphics gfx, PdfStructureElement element, string text, double x, double y)
    {
        using (gfx.BeginMarkedContent(element))
            gfx.DrawString(text, new XFont("Arial", 12), XBrushes.Black, x, y);
    }

    private static void DrawGrouped(PdfDocument document, PdfStructureElement element, XGraphics gfx)
    {
        using (gfx.BeginTransparencyGroup(new XRect(0, 50, 500, 100), 0.5))
            Draw(gfx, element, "Grouped", 50, 100);
    }

    private static System.IO.MemoryStream PngStream() => new(Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="));

    private static PdfArray Destination(PdfPage page, string type, params PdfItem[] where) =>
        new(page.Owner, [page.Reference, new PdfName(type), .. where]);

    private static PdfGoToAction GoTo(PdfDocument document, PdfArray destination)
    {
        var action = new PdfGoToAction(document);
        action.Elements["/D"] = destination;
        return action;
    }

    /// <summary>The element a destination is given, by saving a document that opens at it.</summary>
    private static string ElementAt(PdfDocument document, PdfArray destination)
    {
        document.Internals.Catalog.Elements["/OpenAction"] = destination;
        return ElementOf(document.Reopened().Internals.Catalog.Elements.GetDictionary("/OpenAction"));
    }

    private static PdfDictionary ActionOf(PdfDocument document) =>
        document.Reopened().Pages[0].Annotations[0].Elements.GetDictionary("/A");

    private static PdfDictionary NamedIn(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/Names").Elements.GetDictionary("/Dests")
            .Elements.GetArray("/Names").Elements.GetDictionary(1);

    private static string ElementOf(PdfDictionary holder) => IdOf(holder.Elements.GetArray("/SD"));

    private static string IdOf(PdfArray destination) =>
        ((PdfDictionary)((PdfReference)destination.Elements[0]).Value).Elements.GetString("/ID");

    private static int PageOf(PdfDictionary holder) =>
        ((PdfReference)holder.Elements.GetArray("/D").Elements[0]).ObjectNumber;

    private static PdfDictionary Parent(PdfStructureElement element) =>
        (PdfDictionary)((PdfReference)element.Elements["/P"]).Value;

    private static int KeysNamed(PdfDocument document, string key)
    {
        return document.Internals.GetAllObjects().Sum(Count);

        int Count(PdfItem item) => item switch
        {
            PdfDictionary dictionary => (dictionary.Elements.ContainsKey(key) ? 1 : 0) + dictionary.Elements.Values.Sum(Count),
            PdfArray array => array.Elements.Sum(Count),
            _ => 0
        };
    }
}
