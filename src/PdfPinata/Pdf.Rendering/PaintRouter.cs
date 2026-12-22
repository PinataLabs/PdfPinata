using System;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Turns a paint of the graphics state into the device call that draws it: the solid call for a
/// colour, the shader call for a shading or a pattern, and nothing for the pattern that paints
/// nothing.
/// </summary>
/// <remarks>
/// <para>
/// This is the only code that knows a device can be called two ways. The interpreter's paint
/// sites pass <see cref="GraphicsState.FillPaint"/> or <see cref="GraphicsState.StrokePaint"/> and
/// cannot get the choice wrong, because they cannot see it.
/// </para>
/// <para>
/// A shading's <c>/BBox</c> is lowered here to a save, a clip and a restore round the call, so
/// a device never hears of it. A device that answers false to a shader call is handed the solid
/// call in the shader's fallback colour, and the render reports
/// <see cref="PageRenderProblem.UnsupportedFeature"/>.
/// </para>
/// <para>
/// The blend mode and the soft mask of the graphics state are lowered here too. Each belongs to
/// one object at a time (ISO 32000-1 11.6.3), so a call painted under either is made inside a
/// group of its own, isolated and bounded by what the call draws, which the device lays down in
/// that mode through that mask. A device that declines the group is handed the call alone.
/// </para>
/// <para>
/// So is an alpha that is shape (<c>/AIS</c>), which a paint cannot say and a group can. It shows
/// only in a knockout group, so only there is the call made inside a group, which then carries
/// the alpha in the paint's place.
/// </para>
/// </remarks>
internal sealed class PaintRouter
{
    private readonly DiagnosticSink _sink;
    private readonly StateStack _states;
    private readonly RenderContext _context;

    internal PaintRouter(GuardedDevice device, StateStack states, RenderContext context)
    {
        Device = device;
        _states = states;
        _context = context;
        _sink = context.Sink;
    }

    /// <summary>The device, for what is no paint: saves, restores and decoding.</summary>
    internal GuardedDevice Device { get; }

    /// <summary>
    /// Whether the content being drawn is optional content that is switched off. Nothing is
    /// painted, no shader is handed over and no shader the device declines is reported, but a
    /// clip still reaches the device.
    /// </summary>
    internal bool Hidden
    {
        get => Device.Hidden;
        set => Device.Hidden = value;
    }

    /// <summary>
    /// Whether what is painted is an object of a knockout group, or is inside one: where an
    /// object's shape shows apart from its opacity.
    /// </summary>
    internal bool InKnockout { get; set; }

    /// <summary>
    /// What is told where each object painted lies, or null. The glyphs of a text object that
    /// may knock one another out are followed through it.
    /// </summary>
    internal TextGroup Followed { get; set; }

    /// <summary>
    /// Whether the page names a blending colour space it is not composed in, which is reported
    /// when the first thing on it is composed: painted at an alpha, in a blend mode or through a
    /// mask, an image under a soft mask, or laid down as a group. A page that composes nothing is the same in any space.
    /// It is the render's, so that what a pattern's cell or a soft mask composes is noted too,
    /// though each is drawn by an interpreter and a router of its own.
    /// </summary>
    internal bool HasForeignSpace
    {
        get => _context.PageHasForeignSpace;
        set => _context.PageHasForeignSpace = value;
    }

    internal void NoteComposed()
    {
        if (!HasForeignSpace)
            return;

        HasForeignSpace = false;
        _sink.Report(PageRenderProblem.UnsupportedFeature, "/CS",
            "The page's blending colour space is not applied. What the page composes is blended in the device's colour space.");
    }

    private void Note(RenderPaint paint)
    {
        if (HasForeignSpace && (paint.Color.Alpha < 1 || IsComposed))
            NoteComposed();
    }

    internal void Clip(PagePath path, XMatrix transform, XFillMode fillMode) => Device.Clip(path, transform, fillMode);

    internal void Fill(PagePath path, XMatrix transform, XFillMode fillMode, RenderPaint paint)
    {
        if (paint.IsNothing || Hidden)
            return;

        Note(paint);
        var grouped = IsGrouped && BeginObject(DeviceBounds.Of(path, transform, 0), ref paint);
        if (paint.Shaded == null)
        {
            Device.Fill(path, transform, fillMode, paint.Color);
        }
        else
        {
            var boxed = Begin(paint.Shaded);
            if (!Device.TryFill(path, transform, fillMode, ShaderOf(paint)) && Declined(paint, out var fallback))
                Device.Fill(path, transform, fillMode, fallback);
            End(boxed);
        }

        EndObject(grouped);
    }

    internal void Stroke(PagePath path, XMatrix transform, PageStroke stroke, RenderPaint paint)
    {
        if (paint.IsNothing || Hidden)
            return;

        Note(paint);
        var grouped = IsGrouped && BeginObject(DeviceBounds.Of(path, transform, FarthestReachOf(stroke)), ref paint);
        if (paint.Shaded == null)
        {
            Device.Stroke(path, transform, stroke, paint.Color);
        }
        else
        {
            var boxed = Begin(paint.Shaded);
            if (!Device.TryStroke(path, transform, stroke, ShaderOf(paint)) && Declined(paint, out var fallback))
                Device.Stroke(path, transform, stroke, fallback);
            End(boxed);
        }

        EndObject(grouped);
    }

    internal void DrawImage(PageImage image, XMatrix transform, RenderPaint paint)
    {
        if (Hidden)
            return;

        // Only a stencil mask is painted with the fill colour. Any other image takes its alpha.
        var stencil = image.Format == PageImageFormat.Alpha8;
        if (stencil && paint.IsNothing)
            return;

        if (HasForeignSpace && image.AlphaIsOpacity)
            NoteComposed();

        // An alpha that is shape takes the image's own with it (ISO 32000-1 11.6.4.3).
        if (_states.Current.AlphaIsShape)
            image = image.WithAlphaAsOpacity(false);

        Note(paint);
        var grouped = IsGrouped && BeginObject(DeviceBounds.Of(0, 0, image.Width, image.Height, transform), ref paint);
        if (!stencil)
        {
            Device.DrawImage(image, transform, new PagePaint(0, 0, 0, paint.Color.Alpha));
        }
        else if (paint.Shaded == null)
        {
            Device.DrawImage(image, transform, paint.Color);
        }
        else
        {
            var boxed = Begin(paint.Shaded);
            if (!Device.TryDrawStencil(image, transform, ShaderOf(paint)) && Declined(paint, out var fallback))
                Device.DrawImage(image, transform, fallback);
            End(boxed);
        }

        EndObject(grouped);
    }

    /// <summary>Whether the graphics state has a blend mode or a soft mask to paint under.</summary>
    private bool IsComposed => _states.Current.BlendMode != PageBlendMode.Normal || _states.Current.SoftMask != null;

    /// <summary>
    /// Whether an object may be painted in a group of its own, or is followed: whether where it
    /// lies is worth working out. False for nearly everything painted.
    /// </summary>
    private bool IsGrouped => IsComposed || Followed != null || (InKnockout && _states.Current.AlphaIsShape);

    /// <summary>
    /// How far from its path a pen can paint: a miter reaches its limit times half the width,
    /// and a square cap less than one and a half times it.
    /// </summary>
    private static double FarthestReachOf(PageStroke stroke) => stroke.Width / 2 * Math.Max(stroke.MiterLimit, 1.5);

    /// <summary>
    /// Begins the group one object is painted in, and answers whether there is one to end.
    /// </summary>
    /// <param name="bounds">Where the object lies in device space, or null where that is not known.</param>
    /// <param name="paint">
    /// What the object is painted with. Where its alpha is shape, the group carries the alpha and
    /// this is put to an alpha of 1.
    /// </param>
    private bool BeginObject(XRect? bounds, ref RenderPaint paint)
    {
        var state = _states.Current;
        Followed?.Add(bounds, state.BlendMode != PageBlendMode.Normal);

        var alpha = paint.Color.Alpha;
        var shaped = InKnockout && state.AlphaIsShape && (alpha < 1 || state.SoftMask != null);
        if (!IsComposed && !shaped)
            return false;

        var mask = state.SoftMask;
        if (mask != null && !TrySpend(mask))
            mask = null;

        shaped &= alpha < 1 || mask != null;
        if (state.BlendMode == PageBlendMode.Normal && mask == null && !shaped)
            return false;

        if (Device.TryBeginGroup(new PageGroup(state.BlendMode, shaped ? alpha : 1, isIsolated: true, isKnockout: false, mask,
                bounds, shaped)))
        {
            if (shaped)
                paint = paint.WithAlpha(1);
            return true;
        }

        if (state.BlendMode != PageBlendMode.Normal)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/BM",
                "The device does not compose transparency. What is painted in a blend mode is drawn as Normal.");
        }

        if (mask != null)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/SMask",
                "The device does not compose transparency. What is painted under a soft mask is drawn unmasked.");
        }

        return false;
    }

    private void EndObject(bool grouped)
    {
        if (grouped)
            Device.EndGroup();
    }

    /// <summary>
    /// Charges the render for drawing a soft mask once more. False, which is reported, where it
    /// has drawn as much out of soft masks as it draws.
    /// </summary>
    internal bool TrySpend(PageSoftMask mask)
    {
        var work = mask.Group.Work + 1;
        if (work > _context.SoftMaskWorkLeft)
        {
            _context.SoftMaskWorkLeft = 0;
            _sink.Report(PageRenderProblem.LimitReached, "/SMask",
                "The render has drawn as much out of soft masks as it draws. What is painted under one from here on is drawn unmasked.");
            return false;
        }

        _context.SoftMaskWorkLeft -= work;
        return true;
    }

    private static PageShaderPaint ShaderOf(RenderPaint paint) =>
        new(paint.Shaded.Shader, paint.Shaded.ToDevice, paint.Color.Alpha);

    private bool Begin(ShadedPaint shaded)
    {
        if (shaded.Box == null)
            return false;

        Device.Save();
        Device.Clip(shaded.Box, shaded.ToDevice, XFillMode.Winding);
        return true;
    }

    private void End(bool boxed)
    {
        if (boxed)
            Device.Restore();
    }

    /// <summary>
    /// Reports a shader the device would not draw, and answers whether there is a colour to draw
    /// in its place.
    /// </summary>
    private bool Declined(RenderPaint paint, out PagePaint fallback)
    {
        var shader = paint.Shaded.Shader;
        _sink.Report(PageRenderProblem.UnsupportedFeature, _sink.Operator == "sh" ? "sh" : "/Pattern",
            "The device does not draw shadings or patterns. What one paints is drawn in a single colour that stands for it.");

        fallback = shader.Fallback.GetValueOrDefault().WithAlpha(paint.Color.Alpha);
        return shader.Fallback != null;
    }
}
