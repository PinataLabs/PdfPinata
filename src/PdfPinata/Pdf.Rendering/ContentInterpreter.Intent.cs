using PdfPinata.Pdf.Content.Objects;

namespace PdfPinata.Pdf.Rendering;

// The rendering intent.
internal sealed partial class ContentInterpreter
{
    /// <summary><c>ri</c>.</summary>
    private void SetRenderingIntent(COperator op)
    {
        if (Operands.NameFromEnd(op, 0) is { } name)
            SetRenderingIntent(name);
        else
            WrongOperands(op);
    }

    /// <summary>
    /// <c>ri</c>, and <c>/RI</c> of a graphics state dictionary: the one place the intent changes.
    /// A name that is no intent is the default (ISO 32000-1 8.6.5.8).
    /// </summary>
    /// <remarks>
    /// A colour is turned to RGB when it is set, and the intent that governs it is the one in
    /// force when it is painted. So a colour whose RGB depends on the intent is converted again
    /// here, from the components the state kept for that. No other colour keeps any, and the
    /// colours of content that paints in one locked colour are not its own to convert.
    /// An uncoloured tiling pattern in such a colour is painted again from the selection the state
    /// kept, which holds the resources it was selected under. A shading pattern is not converted
    /// again: Ghostscript draws its colours under no intent but the default, so there is no
    /// intent to follow.
    /// </remarks>
    private void SetRenderingIntent(string name)
    {
        var intent = RenderingIntents.Of(name);
        var state = State;
        if (intent == state.Intent)
            return;

        state.Intent = intent;
        if (_colorLock != null)
            return;

        if (state.FillComponents != null)
            state.FillColor = state.FillSpace.ToRgb(state.FillComponents, intent);
        if (state.StrokeComponents != null)
            state.StrokeColor = state.StrokeSpace.ToRgb(state.StrokeComponents, intent);
        if (state.FillPattern != null)
            state.FillColor = PaintTiling(state.FillPattern, intent);
        if (state.StrokePattern != null)
            state.StrokeColor = PaintTiling(state.StrokePattern, intent);
    }
}
