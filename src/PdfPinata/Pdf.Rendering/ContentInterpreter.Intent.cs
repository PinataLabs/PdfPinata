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
    private void SetRenderingIntent(string name) => State.Intent = RenderingIntents.Of(name);
}
