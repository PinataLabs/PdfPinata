using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// <c>[/Separation name alternate tintTransform]</c> and
/// <c>[/DeviceN names alternate tintTransform attributes]</c> (ISO 32000-1 8.6.6.4 and 8.6.6.5):
/// each colour is a tint of each colorant, drawn as the tint transform maps the tints into the
/// alternate space.
/// </summary>
/// <remarks>
/// A device that draws RGB has no plate for any colorant, so the alternate is always what is
/// drawn, as Ghostscript draws it. That is also why <c>/All</c> needs nothing of its own, and why
/// a DeviceN's <c>/NChannel</c> attributes are not read: they say how to reach a colorant a
/// device has. Each evaluation of the tint transform is charged to the render's
/// <see cref="RenderContext.TintWork"/>; once that is spent, a colour is black, and each is
/// reported.
/// </remarks>
internal sealed class TintTransformColorSpace : RenderColorSpace
{
    private readonly string _family;
    private readonly RenderColorSpace _alternate;
    private readonly PdfFunction _tintTransform;
    private readonly ShadingWork _work;
    private readonly DiagnosticSink _sink;

    /// <param name="family"><c>/Separation</c> or <c>/DeviceN</c>, which a report is about.</param>
    /// <param name="componentCount">How many colorants there are.</param>
    /// <param name="alternate">The space the tint transform maps into.</param>
    /// <param name="tintTransform">
    /// A function of <paramref name="componentCount"/> inputs and as many outputs as the
    /// alternate takes.
    /// </param>
    /// <param name="context">The render whose work the tint transform is charged to.</param>
    internal TintTransformColorSpace(string family, int componentCount, RenderColorSpace alternate,
        PdfFunction tintTransform, RenderContext context)
    {
        _family = family;
        ComponentCount = componentCount;
        _alternate = alternate;
        _tintTransform = tintTransform;
        _work = context.TintWork;
        _sink = context.Sink;
    }

    internal override int ComponentCount { get; }

    internal override bool IsColourOfItsDecodedJpeg => false;

    internal override bool IsIntentSensitive => _alternate.IsIntentSensitive;

    /// <summary>
    /// Whether the render has spent its tint work, so that every colour answered is black and
    /// reported, and is not one to keep.
    /// </summary>
    internal bool IsSpent => _work.IsSpent;

    /// <summary>Every colorant at its full tint (ISO 32000-1 8.6.6.4).</summary>
    internal override double[] InitialComponents
    {
        get
        {
            var full = new double[ComponentCount];
            Array.Fill(full, 1);
            return full;
        }
    }

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        _work.Spend(_tintTransform.Cost);
        if (_work.IsSpent)
        {
            _sink.Report(PageRenderProblem.LimitReached, _family,
                "The tint transforms of the page's colours cost more to work out than one render spends on them. What is coloured in this space past it is drawn in black.");
            return new PagePaint(0, 0, 0);
        }

        Span<double> alternate = stackalloc double[_tintTransform.OutputCount];
        _tintTransform.Evaluate(components, alternate);
        return _alternate.ToRgb(alternate, intent);
    }
}
