using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A colour space, resolved once when the content selects it and then asked to turn each colour
/// set in it into RGB.
/// </summary>
/// <remarks>
/// A new kind of colour space is a new class derived from this one and a branch in
/// <see cref="ColorSpaces"/>. The operators that set colour ask a space only for
/// <see cref="ComponentCount"/> and <see cref="ToRgb"/>, so they do not change.
/// </remarks>
internal abstract class RenderColorSpace
{
    /// <summary>
    /// How many numbers a colour in this space is, or -1 where that is not known, in which case
    /// however many are given are passed on.
    /// </summary>
    internal abstract int ComponentCount { get; }

    /// <summary>
    /// The components of the colour selecting the space sets (ISO 32000-1 8.6.3): every one 0
    /// unless the space says otherwise.
    /// </summary>
    internal virtual double[] InitialComponents => new double[Math.Max(ComponentCount, 0)];

    /// <summary>The colour selecting the space sets: <see cref="InitialComponents"/> as RGB.</summary>
    internal PagePaint InitialColor(PageRenderingIntent intent) => ToRgb(InitialComponents, intent);

    /// <summary>
    /// Whether painting in the space leaves the page as it was: a Separation of the colorant
    /// <c>/None</c> (ISO 32000-1 8.6.6.4), or a Separation or DeviceN that cannot be read.
    /// </summary>
    internal virtual bool PaintsNothing => false;

    /// <summary>
    /// The space whose colours these are: this one, or the one an ICCBased space is drawn in.
    /// What a reader of samples asks of a space's kind, it asks of this.
    /// </summary>
    internal virtual RenderColorSpace DrawnIn => this;

    /// <summary>
    /// The space the file names: this one, or the one that this converts into an output other than sRGB.
    /// </summary>
    internal virtual RenderColorSpace Named => this;

    /// <summary>
    /// Whether the RGB a device decodes a JPEG in this space to is its colour. Where it is not,
    /// that RGB is the JPEG's components, each to be taken through the space.
    /// </summary>
    internal virtual bool IsColourOfItsDecodedJpeg => true;

    /// <summary>
    /// Whether the rendering intent changes what <see cref="ToRgb"/> answers: true of a space
    /// drawn through a profile, and of an Indexed, Separation or DeviceN space over one. A colour
    /// set in such a space keeps its components, so that it is converted again when the intent
    /// changes, and a shading or an image in one is kept for each intent it is drawn under.
    /// </summary>
    internal virtual bool IsIntentSensitive => false;

    /// <summary>
    /// The conversion that takes this space's own components a run at a time, or null where it
    /// has none: every space not drawn through a profile, and a profile that cannot be applied.
    /// An image asks once and hands over its samples in batches, in place of one
    /// <see cref="ToRgb"/> for each.
    /// </summary>
    internal virtual ColorConversion BatchFor(PageRenderingIntent intent) => null;

    /// <summary>
    /// The least and the most a component may be: what an image's samples and an Indexed
    /// table's bytes are spread over when nothing says otherwise.
    /// </summary>
    internal virtual (double Low, double High) RangeOf(int component) => (0, 1);

    /// <summary>
    /// The colour as RGB. Never throws: the components are whatever the content gave, as many as
    /// <see cref="ComponentCount"/> where that is known, and may be out of range.
    /// </summary>
    /// <param name="components">The colour.</param>
    /// <param name="intent">
    /// The rendering intent the colour is painted under. It is an argument and not something a
    /// space keeps, because a space outlives the <c>ri</c> that changes it.
    /// </param>
    internal abstract PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent);
}

internal sealed class DeviceGrayColorSpace : RenderColorSpace
{
    internal override int ComponentCount => 1;

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent) =>
        new(components[0], components[0], components[0]);
}

internal sealed class DeviceRgbColorSpace : RenderColorSpace
{
    internal override int ComponentCount => 3;

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent) =>
        new(components[0], components[1], components[2]);
}

/// <summary>
/// DeviceCMYK, turned to RGB by complement and multiply. No profile is applied: the same four
/// numbers are a different colour on every press, and this does not try to choose one.
/// </summary>
internal sealed class DeviceCmykColorSpace : RenderColorSpace
{
    internal override int ComponentCount => 4;

    /// <summary>Black is no ink but the black, where every other space starts at zero.</summary>
    internal override double[] InitialComponents => [0, 0, 0, 1];

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        var white = 1 - Unit(components[3]);
        return new PagePaint((1 - Unit(components[0])) * white, (1 - Unit(components[1])) * white,
            (1 - Unit(components[2])) * white);
    }

    private static double Unit(double value) => value > 0 ? Math.Min(value, 1) : 0;
}

/// <summary>
/// <c>/Pattern</c>, or <c>[/Pattern base]</c>. A colour in it is the name of a pattern, after as
/// many numbers as the underlying space takes where there is one: the colour an uncoloured tiling
/// pattern is painted in.
/// </summary>
/// <remarks>
/// The operators that set colour do not ask this space for RGB. <c>scn</c> resolves the pattern
/// it names, and until it has, the colour is the pattern that paints nothing
/// (ISO 32000-1 8.6.3).
/// </remarks>
internal sealed class PatternColorSpace : RenderColorSpace
{
    internal static readonly PatternColorSpace Plain = new(null);

    internal PatternColorSpace(RenderColorSpace underlying, RenderColorSpace unproofed = null)
    {
        Underlying = underlying;
        Unproofed = unproofed;
    }

    /// <summary>The space an uncoloured pattern's colour is given in, or null where there is none.</summary>
    internal RenderColorSpace Underlying { get; }

    /// <summary>
    /// <see cref="Underlying"/> converted by <see cref="PageColorManagement.Unproofed"/>, or null
    /// where it is converted so already.
    /// </summary>
    internal RenderColorSpace Unproofed { get; }

    internal override int ComponentCount => Underlying?.ComponentCount ?? 0;

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent) => default;
}

/// <summary>
/// A space this version cannot resolve. It takes as many components as its family has, so that
/// the colours set in it are read as what they are, and answers one fallback colour for all of
/// them.
/// </summary>
internal sealed class UnsupportedColorSpace : RenderColorSpace
{
    private readonly PagePaint _fallback;

    internal UnsupportedColorSpace(int componentCount, PagePaint fallback)
    {
        ComponentCount = componentCount;
        _fallback = fallback;
    }

    internal override int ComponentCount { get; }

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent) => _fallback;
}

/// <summary>
/// A space whose colours leave the page as it was: a Separation of the colorant <c>/None</c>, or
/// a Separation or DeviceN that cannot be read. It takes as many components as its family has,
/// so that the colours set in it are read as what they are.
/// </summary>
internal sealed class PaintsNothingColorSpace(int componentCount) : RenderColorSpace
{
    internal override int ComponentCount => componentCount;

    internal override bool PaintsNothing => true;

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent) => new(0, 0, 0);
}
