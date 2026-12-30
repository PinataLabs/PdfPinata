namespace PdfPinata.Drawing;

/// <summary>
/// What a soft mask reads from the content it was recorded from to decide how much of the masked
/// content shows. See <see cref="XGraphics.BeginSoftMask"/>.
/// </summary>
public enum XSoftMaskKind
{
    /// <summary>
    /// How light the recorded content is: white shows the masked content in full, black hides it,
    /// and a grey between them shows that share of it. Where nothing was recorded the mask is
    /// black. This is what CSS <c>mask-type: luminance</c> reads.
    /// </summary>
    Luminosity,

    /// <summary>
    /// How opaque the recorded content is, whatever its colour: the masked content shows in full
    /// where the recorded content is opaque, and not at all where nothing was recorded. This is
    /// what CSS <c>mask-type: alpha</c> reads.
    /// </summary>
    Alpha
}
