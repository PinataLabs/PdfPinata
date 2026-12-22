using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Content.Objects;

namespace PdfPinata.Pdf.Rendering;

/// <summary>The eight text render modes, as <c>Tr</c> numbers them.</summary>
internal enum TextRenderMode
{
    Fill = 0,
    Stroke = 1,
    FillStroke = 2,
    Invisible = 3,
    FillClip = 4,
    StrokeClip = 5,
    FillStrokeClip = 6,
    Clip = 7
}

/// <summary>
/// Everything <c>q</c> saves and <c>Q</c> puts back: the transform, the colours, the line state,
/// the text state, and the blend mode and soft mask. The clip is the one part of the graphics state that is not here. The
/// device keeps it, and <see cref="StateStack"/> saves and restores the two together.
/// </summary>
/// <remarks>
/// Every field is a value or an immutable object, so a copy is a copy of the fields.
/// </remarks>
internal sealed class GraphicsState
{
    /// <summary>
    /// Maps user space to device space. It starts as the <see cref="PageView"/>'s transform, so
    /// there is no second matrix to remember to apply.
    /// </summary>
    internal XMatrix Ctm;

    internal RenderColorSpace FillSpace;
    internal RenderColorSpace StrokeSpace;

    /// <summary>
    /// What fills are painted with: a colour as RGB or a pattern, resolved when it was set and
    /// not each time it is painted with.
    /// </summary>
    internal RenderPaint FillColor;

    internal RenderPaint StrokeColor;

    /// <summary>
    /// The components <see cref="FillColor"/> was set by, kept only where the rendering intent
    /// changes what they come to (<see cref="RenderColorSpace.IsIntentSensitive"/>), so that the
    /// colour can be converted again when the intent changes. Null otherwise, and never written to
    /// once set, so a copy of the state shares it.
    /// </summary>
    internal double[] FillComponents;

    internal double[] StrokeComponents;

    /// <summary>
    /// The uncoloured tiling pattern <see cref="FillColor"/> was selected as, kept only where the
    /// colour it is painted in depends on the rendering intent, so that it can be painted again
    /// when the intent changes. Null otherwise.
    /// </summary>
    internal TilingSelection FillPattern;

    internal TilingSelection StrokePattern;

    /// <summary>
    /// What <see cref="FillSpace"/> and <see cref="FillColor"/> were selected by, so that they can
    /// be selected again where colour is converted another way.
    /// </summary>
    internal ColorSelection FillSelection = ColorSelection.Initial;

    internal ColorSelection StrokeSelection = ColorSelection.Initial;

    /// <summary>The rendering intent, which <c>ri</c> and a graphics state dictionary's <c>/RI</c> set.</summary>
    internal PageRenderingIntent Intent;

    /// <summary><c>/ca</c>.</summary>
    internal double FillAlpha = 1;

    /// <summary><c>/CA</c>.</summary>
    internal double StrokeAlpha = 1;

    /// <summary><c>/BM</c>.</summary>
    internal PageBlendMode BlendMode;

    /// <summary>
    /// <c>/SMask</c>, placed by the transform in force when it was set, or null for none.
    /// </summary>
    internal PageSoftMask SoftMask;

    /// <summary>
    /// <c>/AIS</c>: whether the alphas and the soft mask say where an object is and not how
    /// opaque it is, which shows only in a knockout group.
    /// </summary>
    internal bool AlphaIsShape;

    /// <summary>
    /// <c>/TK</c>: whether the glyphs of one text object replace one another where they overlap,
    /// which shows only where they are painted at an alpha or in a blend mode.
    /// </summary>
    internal bool TextKnockout = true;

    internal PageStroke Stroke = PageStroke.Initial;

    /// <summary>The font <c>Tf</c> selected, or null when it named none the resources hold.</summary>
    internal RenderFont Font;

    /// <summary>The name <c>Tf</c> selected the font by, or null before any <c>Tf</c>.</summary>
    internal string FontName;

    internal double FontSize;
    internal double CharacterSpacing;
    internal double WordSpacing;

    /// <summary><c>Tz</c> as a factor: 1 where the operand is 100.</summary>
    internal double HorizontalScaling = 1;

    internal double Leading;
    internal double Rise;
    internal TextRenderMode RenderMode;

    internal RenderPaint FillPaint => FillColor.WithAlpha(FillAlpha);

    internal RenderPaint StrokePaint => StrokeColor.WithAlpha(StrokeAlpha);

    private GraphicsState()
    {
    }

    /// <summary>
    /// The state content starts in (ISO 32000-1 8.4.1): black in DeviceGray, which under colour
    /// management may be the black of the document's output intent.
    /// </summary>
    internal static GraphicsState Initial(XMatrix ctm, RenderColor color)
    {
        var gray = color.DeviceGray;
        var state = new GraphicsState { Ctm = ctm, FillSpace = gray, StrokeSpace = gray };
        state.FillColor = state.StrokeColor = gray.InitialColor(state.Intent);
        if (gray.IsIntentSensitive)
            state.FillComponents = state.StrokeComponents = gray.InitialComponents;
        return state;
    }

    internal GraphicsState Copy() => (GraphicsState)MemberwiseClone();
}

/// <summary>What a colour space, and a pattern in it, were named by.</summary>
/// <param name="Space">The space's name.</param>
/// <param name="Resources">The resources the space was named under, or null where it is a device space that none stand in for.</param>
/// <param name="Pattern">The pattern selected in the space, or null for none.</param>
internal sealed record ColorSelection(string Space, ResourceScope Resources, PatternSelection Pattern = null)
{
    internal static readonly ColorSelection Initial = new("/DeviceGray", null);
}

/// <summary>The <c>scn</c> or <c>SCN</c> that selected a pattern.</summary>
/// <param name="Operator">The operator.</param>
/// <param name="Resources">The resources it was run under.</param>
/// <param name="StreamSpace">The space the stream it is in began in.</param>
internal sealed record PatternSelection(COperator Operator, ResourceScope Resources, XMatrix StreamSpace);

/// <summary>
/// The stack <c>q</c> and <c>Q</c> work on, and the device's own, as one thing: every push saves
/// the device and every pop restores it.
/// </summary>
/// <remarks>
/// Nothing else calls <see cref="PageDevice.Save"/> or <see cref="PageDevice.Restore"/>. That is
/// what makes the balance a device is promised hold whatever the content does: the two depths
/// cannot come apart, and the render ends by popping to nothing.
/// </remarks>
internal sealed class StateStack
{
    private readonly PageDevice _device;
    private readonly List<GraphicsState> _saved = [];

    internal StateStack(PageDevice device, GraphicsState initial)
    {
        _device = device;
        Current = initial;
    }

    /// <summary>The graphics state in force.</summary>
    internal GraphicsState Current { get; private set; }

    /// <summary>How many states are saved.</summary>
    internal int Depth => _saved.Count;

    /// <summary>Puts a state in force in place of the current one, without touching the device.</summary>
    internal void Replace(GraphicsState state) => Current = state;

    internal void Push()
    {
        _saved.Add(Current);
        Current = Current.Copy();
        _device.Save();
    }

    /// <summary>Pops down to a depth, restoring the device once for each state popped.</summary>
    internal void PopTo(int depth)
    {
        while (_saved.Count > depth)
        {
            Current = _saved[^1];
            _saved.RemoveAt(_saved.Count - 1);
            _device.Restore();
        }
    }
}
