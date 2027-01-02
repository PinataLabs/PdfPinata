using System.Collections.Generic;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What reads a page's content through the interpreter rather than drawing it: text extraction and
/// image placement. <see cref="PageRendering.Read"/> runs a page under one.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="PageDevice"/> is handed geometry with every PDF question already answered, so it
/// never sees a character code, a resource name or a marked-content tag. Those are what a reader
/// reports, so an observer is handed them instead, in user space.
/// </para>
/// <para>
/// While an observer reads, the interpreter asks for no glyph outline, decodes no image, reads no
/// shading, records no pattern cell and draws no annotation, and takes no notice of optional
/// content. Everything else runs as it does for a render.
/// </para>
/// </remarks>
internal abstract class ContentObserver
{
    /// <summary>One <c>Tj</c>, <c>TJ</c>, <c>'</c> or <c>"</c>, in any render mode.</summary>
    internal virtual void ShowText(ShownText shown)
    {
    }

    /// <summary>A <c>Do</c> of an image XObject.</summary>
    /// <param name="name">The name the resources give it.</param>
    /// <param name="image">The image XObject.</param>
    /// <param name="transform">The transform it is drawn under, which maps the unit square to user space.</param>
    internal virtual void DrawImage(string name, PdfDictionary image, XMatrix transform)
    {
    }

    /// <summary>A path that is filled, stroked or both, whatever it is painted with.</summary>
    /// <param name="path">The path.</param>
    /// <param name="transform">What maps it to user space.</param>
    internal virtual void PaintPath(PagePath path, XMatrix transform)
    {
    }

    /// <summary>
    /// A <c>BMC</c> or <c>BDC</c>, matched by exactly one <see cref="EndMarkedContent"/> before the
    /// content stream it is in ends.
    /// </summary>
    /// <param name="tag">The tag, such as <c>/Span</c>, or null where the operator names none.</param>
    /// <param name="actualText">The property list's <c>/ActualText</c>, or null.</param>
    /// <param name="mcid">The property list's <c>/MCID</c>, or null.</param>
    internal virtual void BeginMarkedContent(string tag, string actualText, int? mcid)
    {
    }

    /// <summary>The end of the innermost sequence <see cref="BeginMarkedContent"/> opened.</summary>
    internal virtual void EndMarkedContent()
    {
    }

    /// <summary>
    /// A <c>Do</c> of a form XObject, before its content is read. What is reported until the
    /// matching <see cref="EndForm"/> is in that form's content stream, or in a form it draws.
    /// </summary>
    /// <param name="form">The form XObject.</param>
    internal virtual void BeginForm(PdfDictionary form)
    {
    }

    /// <summary>The end of the content of the innermost form <see cref="BeginForm"/> opened.</summary>
    internal virtual void EndForm()
    {
    }
}

/// <summary>What one show-text operator showed, and where.</summary>
/// <param name="Font">The font selected.</param>
/// <param name="FontName">The resource name it was selected by.</param>
/// <param name="FontSize">The size <c>Tf</c> set, in text space.</param>
/// <param name="Rise">The text rise, in text space.</param>
/// <param name="RenderMode">The text render mode.</param>
/// <param name="TextToUser">The text matrix times the CTM where the text began.</param>
/// <param name="Advance">
/// How far the text moved the pen along its line, in text space: widths, spacing, horizontal scaling
/// and the adjustments of a <c>TJ</c> array.
/// </param>
/// <param name="Codes">The codes shown, in order. Valid only during the call.</param>
internal readonly record struct ShownText(RenderFont Font, string FontName, double FontSize, double Rise,
    TextRenderMode RenderMode, XMatrix TextToUser, double Advance, IReadOnlyList<int> Codes);

/// <summary>The device an observer's read draws onto, which draws nothing.</summary>
internal sealed class NoDevice : PageDevice
{
    internal static readonly NoDevice Instance = new();

    public override void Save()
    {
    }

    public override void Restore()
    {
    }

    public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
    {
    }

    public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint)
    {
    }

    public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
    {
    }

    public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint)
    {
    }
}
