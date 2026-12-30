using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Drawing;

/// <summary>
/// Drawn content kept to mask other content with: where the mask is light, or opaque, what is
/// drawn under it shows, and where it is dark, or empty, it does not.
/// </summary>
/// <remarks>
/// A mask is recorded by drawing inside <see cref="XGraphics.BeginSoftMask"/> and applied with
/// <see cref="XGraphics.ApplySoftMask"/>, any number of times, on any page or form of the document
/// it was recorded in. It stays where it was recorded: the rectangle it was given, under the
/// transform in force then, measured from the top left corner of the page.
/// </remarks>
public sealed class XSoftMask
{
    internal XSoftMask(XSoftMaskKind kind) => Kind = kind;

    internal XSoftMaskKind Kind { get; }

    internal bool IsRecorded { get; private set; }

    internal SoftMaskGroup Group { get; private set; }

    internal void EndRecording(SoftMaskGroup group)
    {
        Group = group;
        IsRecorded = true;
    }
}

internal sealed class SoftMaskGroup(PdfFormXObject form, XSoftMaskKind kind, XMatrix toTopLeftPoints, bool hidesEverything)
{
    public PdfFormXObject Form => form;

    public XMatrix ToTopLeftPoints => toTopLeftPoints;

    public bool HidesEverything => hidesEverything;

    public PdfExtGState GraphicsState => field ??= PdfExtGState.ForSoftMask(form, kind);
}
