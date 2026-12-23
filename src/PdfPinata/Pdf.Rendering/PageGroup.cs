using System;
using System.Diagnostics.CodeAnalysis;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// How a group's colours are mixed with what lies under it: the sixteen blend modes of
/// ISO 32000-1 11.3.5, in the order the standard lists them.
/// </summary>
[Experimental("PPEXP001")]
public enum PageBlendMode
{
    /// <summary>The group covers what is under it. <c>/Compatible</c> is this too.</summary>
    Normal,

    /// <summary><c>/Multiply</c>.</summary>
    Multiply,

    /// <summary><c>/Screen</c>.</summary>
    Screen,

    /// <summary><c>/Overlay</c>.</summary>
    Overlay,

    /// <summary><c>/Darken</c>.</summary>
    Darken,

    /// <summary><c>/Lighten</c>.</summary>
    Lighten,

    /// <summary><c>/ColorDodge</c>.</summary>
    ColorDodge,

    /// <summary><c>/ColorBurn</c>.</summary>
    ColorBurn,

    /// <summary><c>/HardLight</c>.</summary>
    HardLight,

    /// <summary><c>/SoftLight</c>.</summary>
    SoftLight,

    /// <summary><c>/Difference</c>.</summary>
    Difference,

    /// <summary><c>/Exclusion</c>.</summary>
    Exclusion,

    /// <summary><c>/Hue</c>.</summary>
    Hue,

    /// <summary><c>/Saturation</c>.</summary>
    Saturation,

    /// <summary><c>/Color</c>.</summary>
    Color,

    /// <summary><c>/Luminosity</c>.</summary>
    Luminosity
}

/// <summary>Which number a soft mask takes from each point of the group it is drawn from.</summary>
[Experimental("PPEXP001")]
public enum PageSoftMaskKind
{
    /// <summary>The group's alpha.</summary>
    Alpha,

    /// <summary>
    /// The luminosity of the group drawn over <see cref="PageSoftMask.Backdrop"/>:
    /// 0.30 of red, 0.59 of green and 0.11 of blue.
    /// </summary>
    Luminosity
}

/// <summary>
/// A soft mask of the graphics state: a picture whose alpha or luminosity, at each point, is how
/// much of what is drawn under the mask is kept there.
/// </summary>
/// <remarks>
/// Immutable. The picture is placed where the content stood when it set the mask, whatever the
/// content has transformed since, which <see cref="Transform"/> already holds.
/// </remarks>
[Experimental("PPEXP001")]
public sealed class PageSoftMask
{
    private readonly byte[] _transfer;

    internal PageSoftMask(PageSoftMaskKind kind, PagePicture group, XMatrix transform, PagePaint backdrop, byte[] transfer)
    {
        Kind = kind;
        Group = group;
        Transform = transform;
        Backdrop = backdrop;
        _transfer = transfer;
    }

    /// <summary>Which number the mask takes from the group.</summary>
    public PageSoftMaskKind Kind { get; }

    /// <summary>What the mask is drawn from. Where it draws nothing, an alpha mask is 0.</summary>
    public PagePicture Group { get; }

    /// <summary>Maps the coordinates of <see cref="Group"/> to device space.</summary>
    public XMatrix Transform { get; }

    /// <summary>
    /// For <see cref="PageSoftMaskKind.Luminosity"/>, the opaque colour the group is drawn over,
    /// everywhere, so it is also what the mask is made from where the group draws nothing.
    /// </summary>
    public PagePaint Backdrop { get; }

    /// <summary>
    /// The transfer function as a table: the mask's value from 0 to 255 is the index, and the
    /// entry is the value to use in its place. Empty where the value is used as it is.
    /// </summary>
    public ReadOnlySpan<byte> Transfer => _transfer;

    internal PageSoftMask Under(XMatrix transform) =>
        new(Kind, Group, XMatrix.Multiply(Transform, transform), Backdrop, _transfer);
}

/// <summary>
/// The colour space a transparency group's colours are blended in (ISO 32000-1 11.6.6, the
/// <c>/CS</c> of a group).
/// </summary>
[Experimental("PPEXP001")]
public enum PageBlendingSpace
{
    /// <summary>The space the group is laid down into, which for a page is the device's.</summary>
    Inherited,

    /// <summary>
    /// Gray. Every colour painted into the group is turned to the gray of its luminance before it
    /// is blended, so the group is gray whatever is painted into it. In a render that proofs a
    /// press, <see cref="PageDevice.ProofsGrays"/> says whether the device proofs the gray or is
    /// handed colours that are proofed already.
    /// </summary>
    Gray
}

/// <summary>
/// How a transparency group is laid onto what is under it, once everything in it is drawn.
/// </summary>
/// <remarks>
/// Immutable. One object painted in a blend mode or under a soft mask is handed over as a group of
/// that one object, so a device has one thing to compose and not two.
/// </remarks>
[Experimental("PPEXP001")]
public sealed class PageGroup
{
    internal PageGroup(PageBlendMode blendMode, double alpha, bool isIsolated, bool isKnockout, PageSoftMask softMask,
        XRect? bounds, bool alphaIsShape = false, PageBlendingSpace blendingSpace = PageBlendingSpace.Inherited,
        PageRenderingIntent intent = PageRenderingIntent.RelativeColorimetric)
    {
        AlphaIsShape = alphaIsShape;
        BlendingSpace = blendingSpace;
        Intent = intent;
        BlendMode = blendMode;
        Alpha = alpha;
        IsIsolated = isIsolated;
        IsKnockout = isKnockout;
        SoftMask = softMask;
        Bounds = bounds;
    }

    /// <summary>How the group's colours are mixed with what is under it.</summary>
    public PageBlendMode BlendMode { get; }

    /// <summary>The constant alpha the whole group is laid down at, from 0 to 1.</summary>
    public double Alpha { get; }

    /// <summary>
    /// Whether the group is drawn on nothing. False is a group whose own content is blended with
    /// what was under it when it began, which only differs where that content uses a blend mode.
    /// </summary>
    public bool IsIsolated { get; }

    /// <summary>
    /// Whether each thing drawn in the group replaces what the group drew before it, where a
    /// group otherwise draws one thing over another.
    /// </summary>
    public bool IsKnockout { get; }

    /// <summary>The mask the group is laid down through, or null for none.</summary>
    public PageSoftMask SoftMask { get; }

    /// <summary>
    /// A rectangle of device space that nothing in the group is drawn outside of, or null where
    /// none is known. A device may make its layer that small. The clip bounds the group as well.
    /// </summary>
    public XRect? Bounds { get; }

    /// <summary>
    /// Whether <see cref="Alpha"/> and <see cref="SoftMask"/> say where the group is and not how
    /// opaque it is: the <c>/AIS</c> of the graphics state (ISO 32000-1 11.6.4.3). It shows only
    /// where the group is an object of a knockout group. There, a group whose alpha is opacity
    /// replaces what is under it wherever it paints and lets what is under the knockout group
    /// show through it, and one whose alpha is shape replaces only so much of what is under it,
    /// as if it were painted over that. A device that takes it for false draws every other group
    /// as it should.
    /// </summary>
    public bool AlphaIsShape { get; }

    /// <summary>
    /// The space the colours painted into the group are blended in. A device that does not
    /// compose in it declines the group, in <see cref="PageDevice.TryBeginGroup"/> and in
    /// <see cref="PageDevice.TryDrawGroup"/>, and is asked again for the same group in
    /// <see cref="PageBlendingSpace.Inherited"/>, which the render reports.
    /// </summary>
    public PageBlendingSpace BlendingSpace { get; }

    /// <summary>
    /// The rendering intent the group's colours leave its <see cref="BlendingSpace"/> under: the
    /// one in force where the group is painted, and the default for a page's own group
    /// (ISO 32000-1 11.7.5.3). A device that <see cref="PageDevice.ProofsGrays"/> proofs them under it.
    /// </summary>
    public PageRenderingIntent Intent { get; }

    /// <summary>
    /// Whether the group changes nothing but the space its content is blended in: it is not
    /// isolated and is laid down whole, as Normal and unmasked, so its content drawn straight
    /// in that space is the same picture.
    /// </summary>
    public bool IsOnlyItsBlendingSpace =>
        BlendingSpace != PageBlendingSpace.Inherited && !IsIsolated && !IsKnockout && Alpha >= 1
        && BlendMode == PageBlendMode.Normal && SoftMask == null;

    internal PageGroup With(bool isIsolated, bool isKnockout) =>
        new(BlendMode, Alpha, isIsolated, isKnockout, SoftMask, Bounds, AlphaIsShape, BlendingSpace, Intent);

    internal PageGroup WithoutSoftMask() =>
        new(BlendMode, Alpha, IsIsolated, IsKnockout, null, Bounds, AlphaIsShape, BlendingSpace, Intent);

    internal PageGroup WithoutBlendingSpace() =>
        new(BlendMode, Alpha, IsIsolated, IsKnockout, SoftMask, Bounds, AlphaIsShape);

    /// <summary>
    /// Begins the group on a device: as it is, or else without knockout, or else isolated and
    /// without knockout, whichever the device takes first.
    /// </summary>
    /// <returns>What the group the device began leaves out of this one.</returns>
    internal GroupLoss BeginOn(PageDevice device)
    {
        if (device.TryBeginGroup(this))
            return GroupLoss.None;

        if (IsKnockout && device.TryBeginGroup(With(IsIsolated, isKnockout: false)))
            return GroupLoss.Knockout;

        if (BlendingSpace != PageBlendingSpace.Inherited)
        {
            // Drawn straight, what is left of a group that was only its space is its content.
            if (IsOnlyItsBlendingSpace)
                return GroupLoss.Everything;

            var rest = WithoutBlendingSpace().BeginOn(device);
            return rest == GroupLoss.Everything ? rest : rest | GroupLoss.Space;
        }

        if (!IsIsolated && device.TryBeginGroup(With(isIsolated: true, isKnockout: false)))
            return IsKnockout ? GroupLoss.Knockout | GroupLoss.Backdrop : GroupLoss.Backdrop;

        return GroupLoss.Everything;
    }

    /// <summary>
    /// Whether a device has to draw what the group draws more than once to compose it: a knockout
    /// group, and one that is not isolated and is laid down in a blend mode or through a mask.
    /// Page rendering records such a group and offers it through <see cref="PageDevice.TryDrawGroup"/>.
    /// </summary>
    internal bool IsComposedFromItsContent =>
        IsKnockout || (!IsIsolated && (BlendMode != PageBlendMode.Normal || SoftMask != null));

    /// <summary>
    /// Draws a group whose content is a picture: whole where the device takes it so, and
    /// otherwise begun as <see cref="BeginOn"/> begins it, replayed and ended.
    /// </summary>
    /// <param name="device">What to draw onto.</param>
    /// <param name="content">What the group draws.</param>
    /// <param name="transform">Maps the content's coordinates to the device's.</param>
    /// <param name="complete">False where the content holds something the device drew plainer than it asks.</param>
    /// <returns>What the device left out of this group.</returns>
    internal GroupLoss Draw(PageDevice device, PagePicture content, XMatrix transform, out bool complete)
    {
        complete = true;
        if (device.TryDrawGroup(this, content, transform))
            return GroupLoss.None;

        if (BlendingSpace != PageBlendingSpace.Inherited && IsComposedFromItsContent
            && device.TryDrawGroup(WithoutBlendingSpace(), content, transform))
            return GroupLoss.Space;

        var lost = BeginOn(device);
        try
        {
            complete = content.Replay(device, transform);
        }
        finally
        {
            if (lost != GroupLoss.Everything)
                device.EndGroup();
        }

        return lost;
    }

    /// <summary>The group as it is under a transform that follows its own.</summary>
    internal PageGroup Under(XMatrix transform)
    {
        XRect? bounds = null;
        if (Bounds is { } known)
            bounds = DeviceBounds.Of(known.X, known.Y, known.X + known.Width, known.Y + known.Height, transform);
        return new PageGroup(BlendMode, Alpha, IsIsolated, IsKnockout, SoftMask?.Under(transform), bounds, AlphaIsShape, BlendingSpace, Intent);
    }
}

/// <summary>What a device left out of a group it was asked for.</summary>
[Flags]
internal enum GroupLoss
{
    None = 0,

    /// <summary>The group was begun as one that does not knock out.</summary>
    Knockout = 1,

    /// <summary>The group was begun isolated, so its content has nothing under it to blend with.</summary>
    Backdrop = 2,

    /// <summary>No group was begun.</summary>
    Everything = 4,

    /// <summary>The group was begun in the space it is laid down into, and not in its own.</summary>
    Space = 8
}

/// <summary>The rectangle of device space a rectangle of some other space lands in.</summary>
internal static class DeviceBounds
{
    /// <returns>The rectangle, or null where the transform takes it somewhere that is not finite.</returns>
    internal static XRect? Of(double left, double top, double right, double bottom, XMatrix transform)
    {
        Span<XPoint> corners =
        [
            transform.Transform(new XPoint(left, top)), transform.Transform(new XPoint(right, top)),
            transform.Transform(new XPoint(left, bottom)), transform.Transform(new XPoint(right, bottom))
        ];

        double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity;
        double x1 = double.NegativeInfinity, y1 = double.NegativeInfinity;
        foreach (var corner in corners)
        {
            x0 = Math.Min(x0, corner.X);
            y0 = Math.Min(y0, corner.Y);
            x1 = Math.Max(x1, corner.X);
            y1 = Math.Max(y1, corner.Y);
        }

        return double.IsFinite(x0 + y0 + x1 + y1) ? new XRect(x0, y0, x1 - x0, y1 - y0) : null;
    }

    /// <summary>
    /// The rectangle a path is drawn inside, each point of it moved out by
    /// <paramref name="grow"/> in the path's own coordinates, which is what a pen adds.
    /// </summary>
    internal static XRect? Of(PagePath path, XMatrix transform, double grow) =>
        path.Extent is { } extent
            ? Of(extent.Left - grow, extent.Top - grow, extent.Right + grow, extent.Bottom + grow, transform)
            : null;
}
