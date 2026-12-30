using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.AcroForms;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Structure;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Drawing;

/// <summary>
///   The order the structure tree reads in when a transparency group or an applied soft mask
///   comes between an element and what it draws. One rule covers it: a drawing reads as the same
///   drawing reads with those scopes taken out. Either changes how a thing is painted and never
///   where it stands in the document, so each test draws three times, with groups, with applied
///   masks and with neither, and compares what the tree says. The file is saved and read back
///   first.
/// </summary>
public class TransparencyGroupReadingOrderTests
{
    internal static readonly XRect Bounds = new(0, 0, 600, 850);

    [Test]
    public void TextDrawnInAGroupBeforeAChildMadeThereIsReadBeforeThatChild()
    {
        var reading = ReadingWithAndWithoutScopes((gfx, document, group) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "Please ");
                using (group())
                {
                    Say(gfx, "read ");
                    var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                    using (gfx.BeginMarkedContent(link))
                        Say(gfx, "the terms");
                    Say(gfx, " first.");
                }
            }
        });

        reading.Should().Be("P( 'Please read ' Link( 'the terms' ) ' first.' )");
    }

    [Test]
    public void TextDrawnInAGroupIsReadBeforeAChildMadeBeforeTheGroup()
    {
        var reading = ReadingWithAndWithoutScopes((gfx, document, group) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "one ");
                var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                using (group())
                {
                    Say(gfx, "two ");
                    using (gfx.BeginMarkedContent(link))
                        Say(gfx, "three");
                }
            }
        });

        reading.Should().Be("P( 'one two ' Link( 'three' ) )");
    }

    // The paragraph's sequence on the page holds nothing when the link opens and is taken back.
    // What the paragraph drew in the group takes its place, before the link.
    [Test]
    public void TextAnElementDrawsOnlyInAGroupIsReadBeforeAChildMadeBeforeTheGroup()
    {
        var reading = ReadingWithAndWithoutScopes((gfx, document, group) =>
        {
            var heading = document.Structure.CreateElement(PdfTag.H1);
            using (gfx.BeginMarkedContent(heading))
                Say(gfx, "zero ");

            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                using (group())
                {
                    Say(gfx, "one ");
                    using (gfx.BeginMarkedContent(link))
                        Say(gfx, "two");
                }
            }
        });

        reading.Should().Be("H1( 'zero ' ) P( 'one ' Link( 'two' ) )");
    }

    [Test]
    public void TextDrawnInAGroupIsReadBeforeAnAnnotationJoinedThere()
    {
        var reading = ReadingWithAndWithoutScopes((gfx, document, group) =>
        {
            var link = document.Structure.CreateElement(PdfTag.Link);
            using (gfx.BeginMarkedContent(link))
            using (group())
            {
                Say(gfx, "a ");
                var annotation = gfx.PdfPage.AddWebLink(new PdfRectangle(new XPoint(1, 1), new XSize(5, 5)), "https://example.org/");
                annotation.Contents = "1";
                document.Structure.AddAnnotation(link, gfx.PdfPage, annotation);
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, "b ");
                Say(gfx, "c");
            }
        });

        reading.Should().Be("Link( 'a ' @1 Span( 'b ' ) 'c' )");
    }

    // What the paragraph draws after the span is one stretch of it, in the group and then on the
    // page. The link is made while that stretch is open, so it reads after all of it.
    [Test]
    public void WhatAnElementGoesOnToDrawAfterAGroupIsReadBeforeAChildMadeInTheGroup()
    {
        var reading = ReadingWithAndWithoutScopes((gfx, document, group) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "a ");
                PdfStructureElement link;
                using (group())
                {
                    using (gfx.BeginMarkedContent(PdfTag.Span))
                        Say(gfx, "b ");
                    Say(gfx, "c ");
                    link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                }

                Say(gfx, "d ");
                using (gfx.BeginMarkedContent(link))
                    Say(gfx, "e");
            }
        });

        reading.Should().Be("P( 'a ' Span( 'b ' ) 'c d ' Link( 'e' ) )");
    }

    [Test]
    public void TextInAGroupInsideAGroupIsReadWhereItWasDrawn()
    {
        var reading = ReadingWithAndWithoutScopes((gfx, document, group) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "a ");
                using (group())
                {
                    Say(gfx, "b ");
                    var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                    using (group())
                    {
                        Say(gfx, "c ");
                        using (gfx.BeginMarkedContent(link))
                            Say(gfx, "d ");
                        Say(gfx, "e ");
                    }

                    Say(gfx, "f ");
                }

                Say(gfx, "g");
            }
        });

        reading.Should().Be("P( 'a b c ' Link( 'd ' ) 'e f g' )");
    }

    // The paragraph goes on after the group in a sequence that then holds nothing: the link opens
    // at once. The sequence is taken back, and the tree has to let its item go with it although
    // the link now stands after it among the paragraph's kids.
    [Test]
    public void ASequenceLeftEmptyAfterAGroupIsTakenBackFromTheTreeAsFromThePage()
    {
        var saved = Drawn(Scope.Group, (gfx, document, group) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "a ");
                using (group())
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, "b ");

                var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                using (gfx.BeginMarkedContent(link))
                    Say(gfx, "c");
            }
        });

        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        TreeText(saved).Should().Be("P( 'a ' Span( 'b ' ) Link( 'c' ) )");
    }

    // The same without any group (#691): the span closes, the paragraph is resumed, and the link
    // is made before anything is drawn in the resumed sequence.
    [Test]
    public void ASequenceResumedOnThePageAndLeftEmptyIsTakenBackFromTheTreeAsFromThePage()
    {
        var saved = Drawn(Scope.None, (gfx, document, _) =>
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "a ");
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, "b ");

                var link = document.Structure.CreateElement(PdfTag.Link, paragraph);
                using (gfx.BeginMarkedContent(link))
                    Say(gfx, "c");
            }
        });

        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        MarksIn(Latin1(PageContent.Of(saved.Pages[0]))).Should().Equal([0, 1, 2], "no number is left out");
        TreeText(saved).Should().Be("P( 'a ' Span( 'b ' ) Link( 'c' ) )");
    }

    // Flattening a form numbers a mark on the page that this graphics did not draw. The resumed
    // sequence is then no longer the last mark of the page, and taking it back would hand its
    // number to the next mark while the flattened field keeps the number after. It stays, empty.
    [Test]
    public void AnEmptySequenceThatIsNoLongerTheLastMarkOfItsPageIsLeftInPlace()
    {
        var document = new PdfDocument();
        var page = document.AddPage();
        var field = new PdfTextField(document) { Name = "name" };
        document.GetOrCreateAcroForm().Fields.Add(field);
        var widget = field.AddWidget(page, new PdfRectangle(new XRect(60, 700, 200, 20)));
        field.Text = "Ada";
        document.Structure.AddAnnotation(document.Structure.CreateElement(new PdfTag("/Form")), page, widget);

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var paragraph = document.Structure.CreateElement(PdfTag.P);
            using (gfx.BeginMarkedContent(paragraph))
            {
                Say(gfx, "a ");
                using (gfx.BeginMarkedContent(PdfTag.Span))
                    Say(gfx, "b ");

                document.AcroForm.Flatten();
                using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.Link, paragraph)))
                    Say(gfx, "c");
            }
        }

        var saved = Saved.Open(Saved.Bytes(document));

        TheTreeNamesTheMarksInTheContentAndNoOther(saved);
        MarksIn(Latin1(PageContent.Of(saved.Pages[0]))).Order().Should().Equal(0, 1, 2, 3, 4);
    }

    // Seeded, so a failure names a drawing that can be made again. Each seed is one random
    // drawing of nested scopes, elements made ahead of their scopes, annotations, artifacts,
    // saved states, and groups and applied masks in one another, on one page or two. A mask is
    // recorded here and there as well, in an open element or outside one. What it records is no
    // content, so the drawing without scopes leaves it out.
    [Test]
    public void ARandomDrawingReadsWithItsGroupsAndMasksAsItReadsWithoutThem()
    {
        var failures = new List<string>();
        for (var seed = 0; seed < 250; seed++)
        {
            var failure = RandomDrawing.Compare(seed);
            if (failure != null)
                failures.Add(failure);
        }

        failures.Count.Should().Be(0, "every drawing reads the same and names the marks its content holds; the first that "
            + "does not is {0}", failures.FirstOrDefault());
    }

    /// <summary>
    ///   Draws three times, with <c>group()</c> opening a transparency group, applying a soft
    ///   mask and opening nothing, checks each file and that they read the same, and answers that
    ///   reading.
    /// </summary>
    private static string ReadingWithAndWithoutScopes(Action<XGraphics, PdfDocument, Func<IDisposable>> draw)
    {
        var flat = Drawn(Scope.None, draw);
        TheTreeNamesTheMarksInTheContentAndNoOther(flat);
        var reading = TreeText(flat);

        foreach (var scope in (Scope[])[Scope.Group, Scope.Mask])
        {
            var scoped = Drawn(scope, draw);

            TheTreeNamesTheMarksInTheContentAndNoOther(scoped);
            FormsOf(scoped.Pages[0]).Should().NotBeEmpty("the drawing is meant to hold a {0}", scope);
            TreeText(scoped).Should().Be(reading, "a {0} does not move what is drawn in it to another place in the document", scope);
        }

        return reading;
    }

    /// <summary>What <c>group()</c> opens in a drawing.</summary>
    private enum Scope
    {
        None,
        Group,
        Mask
    }

    private static PdfDocument Drawn(Scope scope, Action<XGraphics, PdfDocument, Func<IDisposable>> draw)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            var mask = scope == Scope.Mask ? Recorded(gfx) : null;
            draw(gfx, document, () => scope switch
            {
                Scope.Group => gfx.BeginTransparencyGroup(Bounds, 0.5),
                Scope.Mask => gfx.ApplySoftMask(mask),
                _ => null
            });
        }

        return Saved.Open(Saved.Bytes(document));
    }

    /// <summary>A mask that shows everything inside <see cref="Bounds"/>.</summary>
    internal static XSoftMask Recorded(XGraphics gfx)
    {
        using (gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out var mask))
        {
            gfx.DrawRectangle(XBrushes.White, Bounds);
            return mask;
        }
    }

    private static readonly XFont Font = new("Arial", 9);

    internal static void Say(XGraphics gfx, string text) => gfx.DrawString(text, Font, XBrushes.Black, 20, 40);

    /// <summary>
    ///   The document as its structure tree reads: each element as its type and, in brackets, its
    ///   kids in order. A run of content items of one element is the text they mark, joined, since
    ///   how many items a stretch of text is cut into is not what it says. An annotation is
    ///   <c>@</c> and its <c>/Contents</c>. An item that marks no text is left out.
    /// </summary>
    internal static string TreeText(PdfDocument document)
    {
        var runs = Enumerable.Range(0, document.PageCount).Select(index => document.Pages[index])
            .ToDictionary(page => (PdfDictionary)page, page => PdfTextExtractor.ExtractRuns(page));
        var reading = new StringBuilder();

        // A drawing that marks nothing has no tree.
        if (document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot") is { } root)
            Read(root);

        return reading.ToString().TrimEnd();

        void Read(PdfDictionary parent)
        {
            var text = new StringBuilder();
            var kids = parent.Elements.GetArray("/K");
            for (var index = 0; kids != null && index < kids.Elements.Count; index++)
            {
                if (kids.Elements[index] is PdfPinata.Pdf.PdfInteger mcid)
                {
                    text.Append(TextOf(parent.Elements.GetDictionary("/Pg"), null, mcid.Value));
                    continue;
                }

                var kid = kids.Elements.GetDictionary(index);
                switch (kid.Elements.GetName("/Type"))
                {
                    case "/MCR":
                        text.Append(TextOf(kid.Elements.GetDictionary("/Pg") ?? parent.Elements.GetDictionary("/Pg"),
                            kid.Elements.GetDictionary("/Stm"), kid.Elements.GetInteger("/MCID")));
                        break;

                    case "/OBJR":
                        Flush(text);
                        reading.Append('@').Append(kid.Elements.GetDictionary("/Obj").Elements.GetString("/Contents")).Append(' ');
                        break;

                    default:
                        Flush(text);
                        reading.Append(kid.Elements.GetName("/S")[1..]).Append("( ");
                        Read(kid);
                        reading.Append(") ");
                        break;
                }
            }

            Flush(text);
        }

        void Flush(StringBuilder text)
        {
            if (text.Length > 0)
                reading.Append('\'').Append(text).Append("' ");
            text.Clear();
        }

        string TextOf(PdfDictionary page, PdfDictionary stream, int mcid) =>
            string.Concat(runs[page]
                .Where(run => !run.IsArtifact && run.MarkedContentId == mcid && run.MarkedContentStream == stream)
                .Select(run => run.Text));
    }

    /// <summary>
    ///   Asserts that the content items of the tree and the marked-content identifiers written in
    ///   the page and its forms are the same marks: none the tree names is missing from the
    ///   content, none in the content is missing from the tree, and none is named twice.
    /// </summary>
    internal static void TheTreeNamesTheMarksInTheContentAndNoOther(PdfDocument document)
    {
        var written = new List<string>();
        for (var index = 0; index < document.PageCount; index++)
        {
            var page = document.Pages[index];
            written.AddRange(MarksIn(Latin1(PageContent.Of(page))).Select(mcid => Name(page, mcid)));
            foreach (var form in FormsUnder(page))
                written.AddRange(MarksIn(Latin1(form.Stream.UnfilteredValue)).Select(mcid => Name(form, mcid)));
        }

        var named = new List<string>();
        if (document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot") is { } root)
            Collect(root);

        written.Should().OnlyHaveUniqueItems("an identifier names one sequence of its content stream");
        named.Order().Should().Equal(written.Order());

        void Collect(PdfDictionary parent)
        {
            var kids = parent.Elements.GetArray("/K");
            for (var index = 0; kids != null && index < kids.Elements.Count; index++)
            {
                if (kids.Elements[index] is PdfPinata.Pdf.PdfInteger mcid)
                {
                    named.Add(Name(parent.Elements.GetDictionary("/Pg"), mcid.Value));
                    continue;
                }

                var kid = kids.Elements.GetDictionary(index);
                var type = kid.Elements.GetName("/Type");
                if (type == "/MCR")
                    named.Add(Name(kid.Elements.GetDictionary("/Stm") ?? kid.Elements.GetDictionary("/Pg")
                        ?? parent.Elements.GetDictionary("/Pg"), kid.Elements.GetInteger("/MCID")));
                else if (type != "/OBJR")
                    Collect(kid);
            }
        }

        static string Name(PdfDictionary stream, int mcid) => $"{stream.Reference.ObjectNumber:D6} {mcid:D4}";
    }

    internal static List<int> MarksIn(string content) =>
        [..Regex.Matches(content, @"/MCID (\d+)").Select(match => int.Parse(match.Groups[1].Value))];

    private static IEnumerable<PdfDictionary> FormsUnder(PdfDictionary pageOrForm)
    {
        foreach (var form in FormsOf(pageOrForm))
        {
            yield return form;
            foreach (var inner in FormsUnder(form))
                yield return inner;
        }
    }

    internal static PdfDictionary[] FormsOf(PdfDictionary pageOrForm)
    {
        var xObjects = pageOrForm.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
        return xObjects == null
            ? []
            : [..xObjects.Elements.KeyNames.Select(name => xObjects.Elements.GetDictionary(name.Value))
                .Where(xObject => xObject.Elements.GetName("/Subtype") == "/Form")];
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);

    /// <summary>
    ///   One drawing made from a seed, twice over: every choice comes from the seed and none from
    ///   whether groups and masks are opened, so the two drawings differ in those scopes alone.
    /// </summary>
    private sealed class RandomDrawing
    {
        private readonly Random _random;
        private readonly bool _withGroups;
        private readonly PdfDocument _document = new();
        private readonly List<string> _steps = [];
        private readonly List<PdfStructureElement> _made = [];
        private readonly Stack<PdfStructureElement> _open = new();
        private XGraphics _gfx;
        private XSoftMask _mask;
        private int _words;
        private int _annotations;
        private int _openArtifacts;
        private int _stepsLeft;

        private RandomDrawing(int seed, bool withGroups)
        {
            _random = new Random(seed);
            _withGroups = withGroups;
        }

        /// <summary>Answers null when the two drawings read the same, and else what differs.</summary>
        public static string Compare(int seed)
        {
            var grouped = new RandomDrawing(seed, withGroups: true);
            var flat = new RandomDrawing(seed, withGroups: false);
            try
            {
                var withGroups = grouped.Draw();
                var without = flat.Draw();
                TheTreeNamesTheMarksInTheContentAndNoOther(withGroups);

                var reading = TreeText(withGroups);
                var expected = TreeText(without);
                return reading == expected
                    ? null
                    : $"seed {seed}\n  with groups: {reading}\n  without:     {expected}\n  drawing: {string.Join(" ", grouped._steps)}";
            }
            catch (Exception exception)
            {
                return $"seed {seed}: {exception.GetType().Name}: {exception.Message}\n  drawing: {string.Join(" ", grouped._steps)}";
            }
        }

        private PdfDocument Draw()
        {
            var pages = _random.Next(1, 3);
            for (var page = 0; page < pages; page++)
            {
                _stepsLeft = _random.Next(6, 30);
                using (_gfx = XGraphics.FromPdfPage(_document.AddPage()))
                {
                    while (_stepsLeft > 0)
                        Step(0);
                }

                _steps.Add("page;");
            }

            return Saved.Open(Saved.Bytes(_document));
        }

        private void Body(int depth)
        {
            for (var steps = _random.Next(0, 5); steps > 0; steps--)
                Step(depth + 1);
        }

        private void Step(int depth)
        {
            _stepsLeft--;
            var choice = depth > 6 ? 0 : _random.Next(100);
            var mayMark = _openArtifacts == 0;

            if (choice < 26)
                Text();
            else if (choice < 44)
                Group(depth);
            else if (choice < 48)
                Recording();
            else if (choice < 72 && mayMark)
                Mark(depth);
            else if (choice < 78)
                Artifact(depth);
            else if (choice < 84)
                SavedState(depth);
            else if (choice < 92 && mayMark)
                Make();
            else if (choice < 97 && mayMark && _open.Count > 0)
                Annotate();
            else
                Text();
        }

        private void Text()
        {
            var word = "w" + _words++ + " ";
            _steps.Add(word.Trim());
            Say(_gfx, word);
        }

        private void Group(int depth)
        {
            var masked = _random.Next(3) == 0;
            var opacity = _random.Next(3) == 0 ? 1 : 0.5;
            var isolated = _random.Next(2) == 0;
            _steps.Add(masked ? "mask{" : "group{");
            using (!_withGroups ? null
                : masked ? _gfx.ApplySoftMask(Mask(), isolated)
                : _gfx.BeginTransparencyGroup(Bounds, opacity, isolated))
                Body(depth);
            _steps.Add("}");
        }

        // One mask for the document, recorded where it is first wanted: on the page, in a group
        // or in another recording.
        private XSoftMask Mask() => _mask ??= Recorded(_gfx);

        // What a recording holds comes from a sequence of its own, so that the drawing without
        // scopes, which skips it, makes every later choice as the drawing with them does.
        private void Recording()
        {
            var recorded = new Random(_random.Next());
            _steps.Add("record;");
            if (!_withGroups)
                return;

            using (_gfx.BeginSoftMask(Bounds, XSoftMaskKind.Alpha, out _))
                Record(recorded, 0);
        }

        private void Record(Random recorded, int depth)
        {
            for (var steps = recorded.Next(1, 5); steps > 0; steps--)
            {
                switch (depth > 2 ? 0 : recorded.Next(5))
                {
                    case 0:
                        Say(_gfx, "masked ");
                        break;

                    case 1:
                        using (_gfx.BeginTransparencyGroup(Bounds, 0.5))
                            Record(recorded, depth + 1);
                        break;

                    case 2:
                        using (_gfx.ApplySoftMask(Mask()))
                            Record(recorded, depth + 1);
                        break;

                    case 3:
                        using (_gfx.BeginSoftMask(Bounds, XSoftMaskKind.Luminosity, out _))
                            Record(recorded, depth + 1);
                        break;

                    default:
                        MarksAreRefused();
                        break;
                }
            }
        }

        // With an element the drawing already has, so that the attempt adds none to the tree.
        private void MarksAreRefused()
        {
            List<Action> attempts = [() => _gfx.BeginMarkedContent(PdfTag.P), () => _gfx.BeginArtifact()];
            if (_made.Count > 0)
                attempts.Add(() => _gfx.BeginMarkedContent(_made[0]));

            foreach (var attempt in attempts)
            {
                try
                {
                    attempt();
                }
                catch (InvalidOperationException refusal) when (refusal.Message.Contains("soft mask is being recorded"))
                {
                    continue;
                }

                throw new InvalidOperationException("A mark was opened while a soft mask was recorded.");
            }
        }

        private void Mark(int depth)
        {
            var how = _random.Next(4);
            var again = _made.Count > 0 ? _made[_random.Next(_made.Count)] : null;
            var parent = _open.Count > 0 && _random.Next(3) > 0 ? _open.Peek() : null;

            PdfStructureElement element;
            IDisposable scope;
            if (how == 0 && _open.Count > 0)
            {
                // The overload that makes the element puts it last among the kids of the one open.
                var around = _open.Peek();
                scope = _gfx.BeginMarkedContent(PdfTag.Span);
                element = (PdfStructureElement)((PdfReference)around.Elements.GetArray("/K").Elements[^1]).Value;
                _made.Add(element);
                _steps.Add($"span#{_made.Count - 1}{{");
            }
            else if (how == 1 && again != null)
            {
                element = again;
                _steps.Add($"again#{_made.IndexOf(again)}{{");
                scope = _gfx.BeginMarkedContent(element);
            }
            else
            {
                element = New(parent);
                _steps.Add("{");
                scope = _gfx.BeginMarkedContent(element);
            }

            using (scope)
            {
                _open.Push(element);
                Body(depth);
                _open.Pop();
            }

            _steps.Add("}");
        }

        private void Make()
        {
            var where = _random.Next(3);
            var other = _made.Count > 0 ? _made[_random.Next(_made.Count)] : null;
            if (where == 0 && _open.Count > 0)
                New(_open.Peek());
            else if (where == 1)
                New(other);
            else
                New(null);
        }

        private PdfStructureElement New(PdfStructureElement parent)
        {
            var element = _document.Structure.CreateElement(parent == null ? PdfTag.P : PdfTag.Span, parent);
            _made.Add(element);
            _steps.Add($"make#{_made.Count - 1}" + (parent == null ? "" : $"under#{_made.IndexOf(parent)}"));
            return element;
        }

        private void Annotate()
        {
            var annotation = _gfx.PdfPage.AddWebLink(new PdfRectangle(new XPoint(1, 1), new XSize(5, 5)), "https://example.org/");
            annotation.Contents = (_annotations++).ToString();
            _document.Structure.AddAnnotation(_open.Peek(), _gfx.PdfPage, annotation);
            _steps.Add("@" + annotation.Contents);
        }

        private void Artifact(int depth)
        {
            _steps.Add("artifact{");
            using (_gfx.BeginArtifact())
            {
                _openArtifacts++;
                Body(depth);
                _openArtifacts--;
            }

            _steps.Add("}");
        }

        private void SavedState(int depth)
        {
            _steps.Add("save{");
            var state = _gfx.Save();
            if (_random.Next(2) == 0)
                _gfx.TranslateTransform(1, 1);
            Body(depth);
            _gfx.Restore(state);
            _steps.Add("}");
        }
    }
}
