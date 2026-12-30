using System;
using System.Collections.Generic;
using System.Text;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Pdf.Structure;

namespace PdfPinata.Pdf.Extraction;

/// <summary>
/// Reads the text back out of a page: what it says and where on the page it says it.
/// </summary>
/// <remarks>
/// <para>
/// The page is read by the interpreter page rendering draws it with, so text is placed exactly where
/// it is drawn. What each code says is the font's to answer: its <c>/ToUnicode</c> map, else the
/// glyph name its encoding gives the code, else the font program's own name for the glyph.
/// </para>
/// <para>
/// <b>One run per show-text operator, not one box per glyph.</b> A per-glyph box is exact only when
/// every glyph's own advance is known, and reporting an approximate one is worse than reporting
/// none: a caller cannot tell the two apart. A run's origin and total width are exact, and are what
/// most callers actually want.
/// </para>
/// <para>
/// <b>Not layout analysis.</b> Runs come back in the order they were drawn, which is the order the
/// producer chose and need not be reading order. Grouping runs into columns, paragraphs and a
/// reading sequence — recursive XY-cut and its relatives — is a separate piece of work and is not
/// here.
/// </para>
/// </remarks>
public static class PdfTextExtractor
{
    /// <summary>
    /// Every run of text on the page, in the order it was drawn.
    /// </summary>
    public static IReadOnlyList<PdfTextRun> ExtractRuns(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        var collector = new RunCollector();
        PageRendering.Read(page, collector);
        return collector.Runs;
    }

    /// <summary>
    /// The text of the page, with a line break wherever the baseline moves, or for text in vertical
    /// writing the column.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A convenience over <see cref="ExtractRuns"/> and no cleverer than it: runs sharing a
    /// baseline are joined with a space when there is a gap between them and directly when there is
    /// not, and a new baseline starts a new line. That is right for ordinary running text and wrong
    /// for a two-column page, which is what the note about layout analysis above is warning of.
    /// </para>
    /// <para>
    /// <b>Runs <see cref="PdfTextRun.IsArtifact"/> are left out</b> — a running head or a folio is
    /// on the page and not part of what it says, and <see cref="ExtractRuns"/> still returns them
    /// for a caller who wants them anyway. And <b>a run whose <see cref="PdfTextRun.ActualText"/> is
    /// declared contributes that text once</b>, at the position of the first run of the sequence
    /// that declared it, rather than its own glyph text at every run the sequence spans — which is
    /// what turns a hyphenated word drawn as two runs back into one word.
    /// </para>
    /// </remarks>
    public static string ExtractText(PdfPage page)
    {
        var text = new StringBuilder();
        Line? line = null;
        var endOfPrevious = 0.0;
        var contributed = new HashSet<object>();

        foreach (var run in ExtractRuns(page))
        {
            var shown = ShownText(run, contributed);
            if (string.IsNullOrEmpty(shown))
                continue;

            AppendSeparator(text, run, ref line, endOfPrevious);
            text.Append(shown);
            endOfPrevious = Line.Along(run) + run.Width;
        }

        return text.ToString();
    }

    /// <summary>
    /// The text a run contributes to <see cref="ExtractText"/>, or null for one that contributes
    /// nothing.
    /// </summary>
    private static string ShownText(PdfTextRun run, HashSet<object> contributed)
    {
        if (run.IsArtifact)
            return null;

        if (run.ActualTextScope == null)
            return run.Text;

        // The sequence that declared this text may span several runs, and it is only the
        // first of them that gets to say it — the rest were already shown once, by it.
        return contributed.Add(run.ActualTextScope) ? run.ActualText : null;
    }

    /// <summary>
    /// Starts a new line when <paramref name="run"/> is on a new line, or puts a space before
    /// it when it is far enough along from the previous one.
    /// </summary>
    private static void AppendSeparator(StringBuilder text, PdfTextRun run, ref Line? line, double endOfPrevious)
    {
        var across = Line.Across(run);
        if (line is not { } current || current.IsVertical != run.IsVertical || Math.Abs(across - current.Position) > 0.5)
        {
            if (line != null)
                text.Append('\n');
            line = new Line(run.IsVertical, across);
        }
        else if (Line.Along(run) - endOfPrevious > run.FontSize * 0.2)
        {
            // A gap wider than a fifth of the type size is a space somebody drew by moving the
            // pen rather than by showing one.
            text.Append(' ');
        }
    }

    /// <summary>
    /// A line of text: a baseline across the page, or for vertical writing a column down it.
    /// </summary>
    /// <param name="IsVertical">Whether the line runs down the page.</param>
    /// <param name="Position">Where it is: the baseline's y, or the column's x.</param>
    private readonly record struct Line(bool IsVertical, double Position)
    {
        /// <summary>Where a run is across its line: its baseline's y, or its column's x.</summary>
        internal static double Across(PdfTextRun run) => run.IsVertical ? run.Origin.X : run.Origin.Y;

        /// <summary>
        /// How far along its line a run starts, in the direction its text is read: rightwards,
        /// or down the page for vertical writing.
        /// </summary>
        internal static double Along(PdfTextRun run) => run.IsVertical ? -run.Origin.Y : run.Origin.X;
    }

    /// <summary>
    /// Turns what the interpreter shows into runs, keeping the marked-content sequences open
    /// around each.
    /// </summary>
    /// <remarks>
    /// The interpreter keeps the graphics and text state, follows forms within its limits, reads
    /// each font, and pairs every sequence it opens with one end before the stream it is in ends.
    /// A form's content is read inside the sequences open where it is drawn, so an artifact stays
    /// an artifact.
    /// </remarks>
    private sealed class RunCollector : ContentObserver
    {
        private readonly StringBuilder _text = new();
        private MarkedContentScope _innermost;
        private readonly Stack<PdfDictionary> _forms = new();

        public List<PdfTextRun> Runs { get; } = [];

        internal override void ShowText(ShownText shown)
        {
            if (shown.RenderMode == TextRenderMode.Invisible)
                return;

            _text.Clear();
            foreach (var code in shown.Codes)
                _text.Append(shown.Font.TextOf(code));
            if (_text.Length == 0)
                return;

            var matrix = shown.TextToUser;
            var scale = Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
            var origin = matrix.Transform(new XPoint(0, shown.Rise));
            var isVertical = shown.Font.IsVertical;

            // Down the page the pen moves by a negative advance, along text space's y.
            var width = isVertical
                ? Math.Abs(shown.Advance) * Math.Sqrt(matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22)
                : shown.Advance * scale;
            var tag = _innermost?.Tag;
            var declaring = _innermost?.Declaring;
            Runs.Add(new PdfTextRun(_text.ToString(), origin, width, shown.FontSize * scale,
                shown.FontName, string.IsNullOrEmpty(tag) ? null : new PdfTag(tag), declaring?.ActualText,
                _innermost?.Mcid, _innermost?.McidForm, declaring, _innermost?.IsArtifact ?? false,
                isVertical));
        }

        internal override void BeginMarkedContent(string tag, string actualText, int? mcid)
        {
            if (_depth == MaximumMarkedContentDepth)
            {
                _uncapped++;
                return;
            }

            _innermost = new MarkedContentScope(_innermost, tag, actualText, mcid,
                _forms.Count > 0 ? _forms.Peek() : null);
            _depth++;
        }

        internal override void BeginForm(PdfDictionary form) => _forms.Push(form);

        internal override void EndForm() => _forms.Pop();

        // A sequence opened past the cap was only counted, so its end closes nothing tracked.
        internal override void EndMarkedContent()
        {
            if (_uncapped > 0)
            {
                _uncapped--;
                return;
            }

            if (_innermost == null)
                return;

            _innermost = _innermost.Outer;
            _depth--;
        }

        private const int MaximumMarkedContentDepth = 1024;
        private int _depth;
        private int _uncapped;
    }

    /// <summary>
    /// One open <c>BDC</c> or <c>BMC</c> sequence, as far as extraction cares what it says, and
    /// what it inherits from the sequences it is inside. The identity of the instance that
    /// declares <c>/ActualText</c> is what <see cref="PdfTextRun.ActualTextScope"/> hands back: a run
    /// inside that sequence, not a copy of what it says.
    /// </summary>
    private sealed class MarkedContentScope
    {
        private const string ArtifactTagName = "/Artifact";

        internal MarkedContentScope(MarkedContentScope outer, string tag, string actualText, int? mcid,
            PdfDictionary form)
        {
            McidForm = mcid == null ? null : form;
            Outer = outer;
            Tag = tag;
            ActualText = actualText;
            Mcid = mcid;
            Declaring = actualText != null ? this : outer?.Declaring;
            IsArtifact = tag == ArtifactTagName || (outer?.IsArtifact ?? false);
        }

        internal MarkedContentScope Outer { get; }
        internal string Tag { get; }
        internal string ActualText { get; }
        internal int? Mcid { get; }

        /// <summary>
        /// The form whose content <see cref="Mcid"/> is numbered in, or null for the page's own
        /// and where there is no identifier.
        /// </summary>
        internal PdfDictionary McidForm { get; }

        /// <summary>
        /// The innermost sequence, this one or one it is inside, that declares <c>/ActualText</c>:
        /// a plain span inside a sequence that declares substitute text still reports that text.
        /// </summary>
        internal MarkedContentScope Declaring { get; }

        /// <summary>
        /// Whether this or any sequence it is inside is an artifact. An artifact is not a container
        /// its contents can opt out of: glyphs inside a structural sequence nested in one are still
        /// furniture, whatever the nearer tag claims to be.
        /// </summary>
        internal bool IsArtifact { get; }
    }
}
