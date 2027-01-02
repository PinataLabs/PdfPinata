using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.InteropServices;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Rendering;
using SkiaSharp;

namespace PdfPinata.Rendering.Skia;

/// <summary>
/// A <see cref="PageDevice"/> that draws onto an <see cref="SKCanvas"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each call's transform is put onto the canvas whole, after the matrix the canvas had when the
/// device was made. So a caller who has translated or scaled the canvas before rendering finds the
/// page drawn under that, and the device composes nothing of its own.
/// </para>
/// <para>
/// <see cref="Save"/> and <see cref="Restore"/> are the canvas's own. A render leaves the canvas's
/// save stack as it found it.
/// </para>
/// <para>
/// Dispose it when the render is done: it keeps a Skia path for each glyph outline it has drawn
/// and a Skia shader for each shading and pattern. It does not own the canvas.
/// </para>
/// <para>
/// A canvas that records, such as an <see cref="SKPictureRecorder"/>'s, keeps a copy of every
/// path drawn onto it. Over one, this device draws each path page rendering builds afresh, such
/// as a glyph past the outline budget or a path repeated through a form XObject, as a path of its
/// own, and the picture holds every one.
/// <see cref="SkiaPageRendering.ToSKPicture(PdfPinata.Pdf.PdfPage, PageRenderOptions)"/> draws
/// identical paths through one Skia path from their second draw, so the picture holds them at
/// most twice.
/// </para>
/// <para>
/// It draws every shader page rendering hands over: gradients as Skia's own, a mesh and a tiling
/// pattern's cell each as a picture that Skia repeats or does not.
/// </para>
/// <para>
/// A transparency group is a layer of the canvas. An isolated one begins empty. A group that is
/// not begins as a copy of what is under it, so that a blend mode inside it has that to blend
/// with, and is put back in place of what it was copied from, or between the two at the group's
/// alpha. A soft mask is drawn into a layer of its own and multiplied into the group's before
/// that is laid down.
/// </para>
/// <para>
/// A group whose <see cref="PageGroup.BlendingSpace"/> is gray is drawn through a colour filter
/// that turns every colour painted into it to the gray of its luminance before it is blended,
/// and so is everything inside it. A group that is only its space begins no layer.
/// </para>
/// <para>
/// Two kinds of group are composed from their content drawn more than once, which
/// <see cref="TryDrawGroup"/> is handed: a knockout group, and a group that is not isolated and
/// is laid down in a blend mode or through a soft mask. See <see cref="TryDrawGroup"/> for how,
/// and for what it leaves approximate.
/// </para>
/// </remarks>
[Experimental("PPEXP001")]
public sealed class SkiaPageDevice : PageDevice, IDisposable
{
    private readonly SKCanvas _canvas;
    private readonly SKMatrix _base;
    private readonly bool _antiAlias;

    // What turns a colour to gray in a group composed in gray. The grays of a soft mask are not
    // proofed, and those of a pattern's cell painted in such a group are where the cell is painted.
    private readonly Lazy<GrayFilters> _grays;
    private bool _unproofed;
    private readonly SKPaint _paint;
    private readonly Dictionary<PagePath, SKPath> _sharedPaths = [];

    // Recording only: the content of each unshared path drawn, by its hash, and the paths whose
    // content was drawn again, by that content. Null for a canvas that does not record.
    private readonly HashSet<int> _drawnContent;
    private readonly Dictionary<PagePath, SKPath> _repeatedPaths;
    private readonly Dictionary<PageShader, SKShader> _sharedShaders = [];

    // The shaders that paint where a tiling pattern's cell has shape, for the cells whose alpha
    // is not that.
    private readonly Dictionary<PageShader, SKShader> _sharedShapes = [];

    private readonly Stack<(int SaveCount, PageSoftMask Mask, SKRect? Bounds, bool Passed, SKColorFilter Outer)> _groups = new();

    // How the calls of the content being replayed are drawn, innermost last. Empty while the
    // content is drawn as it comes.
    private readonly Stack<Pass> _passes = new();

    // The blend modes the objects of a knockout group are painted in, one bit each, while a
    // Survey pass reads them.
    private uint _surveyed;

    // Which object of the content the pass in force is at, counted from 0, where the pass tells
    // one object from another. An index is how one pass names an object to another, as a Survey
    // names a group to compose apart and a pass with an Only names it again, so every pass over
    // the same content has to count the same calls in the same order. A call that returns
    // before StepsFor or TryDrawGroup counts it has to return in every pass alike, as TryPaint
    // does for a shader it cannot build in any.
    private int _object;

    // The objects of the knockout group being composed over what is under it that are groups
    // with that to blend with, each composed apart. Null where there are none.
    private List<(int Index, PageGroup Group)> _apart;

    // How many groups are being composed from their content, one inside another, and how many
    // more draws the device makes while it composes any.
    private int _composing;
    private long _replayDrawsLeft = MaximumReplayDraws;

    /// <summary>
    /// How many groups composed from their content may be open one inside another. Each holds up
    /// to four layers the size of the clip, and draws what is inside it more than once.
    /// </summary>
    internal const int MaximumComposingDepth = 2;

    /// <summary>
    /// How many draws the device makes inside groups it composes from their content. Past it
    /// such a group is declined, and page rendering composes it plainer and says so.
    /// </summary>
    internal const long MaximumReplayDraws = 1L << 22;

    /// <summary>
    /// How many objects of one knockout group that is not isolated are composed over what is
    /// under it apart from the rest, being groups that are not isolated either. Each has the
    /// knockout group's content replayed twice more. Past it such an object is composed on
    /// nothing, which is counted in <see cref="PageDevice.IncompleteReplays"/>.
    /// </summary>
    internal const int MaximumGroupsApart = 8;

    // The most samples one image may have, as the core limits one, so that a JPEG whose header
    // claims a vast size is refused before its pixels are allocated.
    private const long MaximumSamples = 1L << 28;

    private const float AntiAliasingMargin = 2;

    /// <summary>Initializes a device over a canvas.</summary>
    /// <param name="canvas">What to draw onto. Its current matrix is where the page's device space begins.</param>
    /// <param name="antiAlias">Whether fills, strokes, clips and images are drawn with smoothed edges.</param>
    /// <exception cref="ArgumentNullException"><paramref name="canvas"/> is null.</exception>
    public SkiaPageDevice(SKCanvas canvas, bool antiAlias = true)
        : this(canvas, antiAlias, recording: false, GraysOf(null))
    {
    }

    /// <summary>Initializes a device over a canvas, for a render whose colour management names an output.</summary>
    /// <param name="canvas">What to draw onto. Its current matrix is where the page's device space begins.</param>
    /// <param name="colorManagement">
    /// The colour management the page is rendered with, or null for none. It says what gray a
    /// colour painted into a gray group is. An output profile Skia cannot describe as three curves
    /// and a matrix is taken for sRGB there.
    /// </param>
    /// <param name="antiAlias">Whether fills, strokes, clips and images are drawn with smoothed edges.</param>
    /// <exception cref="ArgumentNullException"><paramref name="canvas"/> is null.</exception>
    public SkiaPageDevice(SKCanvas canvas, PageColorManagement colorManagement, bool antiAlias = true)
        : this(canvas, antiAlias, recording: false, GraysOf(colorManagement))
    {
    }

    // Recording, the canvas is an SKPictureRecorder's, which keeps every path drawn onto it.
    // A picture shares the points of one SKPath drawn twice, and not of two built alike, so
    // the device draws content it has drawn before through one SKPath, which the picture holds
    // anyway. Content drawn once is not kept, so a page of distinct glyphs costs no more.
    internal SkiaPageDevice(SKCanvas canvas, bool antiAlias, bool recording, Lazy<GrayFilters> grays)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _canvas = canvas;
        _base = canvas.TotalMatrix;
        _antiAlias = antiAlias;
        _grays = grays;
        _paint = new SKPaint { IsAntialias = antiAlias };
        if (recording)
        {
            _drawnContent = [];
            _repeatedPaths = new(SameContent.Instance);
        }
    }

    /// <inheritdoc />
    public override void Save() => _canvas.Save();

    /// <inheritdoc />
    public override void Restore() => _canvas.Restore();

    /// <inheritdoc />
    public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
    {
        SetMatrix(transform);
        var skPath = PathOf(path, fillMode, out var owned);
        using (owned)
            _canvas.ClipPath(skPath, SKClipOperation.Intersect, _antiAlias);
    }

    /// <inheritdoc />
    public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint)
    {
        foreach (var step in StepsFor(paint.Alpha))
        {
            SetMatrix(transform);
            ResetPaint(SKPaintStyle.Fill, paint.WithAlpha(step.Alpha), step.Blend);
            var skPath = PathOf(path, fillMode, out var owned);
            using (owned)
                _canvas.DrawPath(skPath, _paint);
        }
    }

    /// <inheritdoc />
    public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
    {
        foreach (var step in StepsFor(paint.Alpha))
        {
            SetMatrix(transform);
            ResetPaint(SKPaintStyle.Stroke, paint.WithAlpha(step.Alpha), step.Blend);
            DrawStroke(path, stroke);
        }
    }

    /// <inheritdoc />
    public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint)
    {
        ArgumentNullException.ThrowIfNull(image);

        // Skia paints an alpha-only image in the paint's colour, which is what a stencil mask is,
        // and multiplies any other image by the paint's alpha alone.
        var stencil = image.Format == PageImageFormat.Alpha8;
        foreach (var step in StepsFor(paint.Alpha, image.AlphaIsOpacity))
        {
            SetMatrix(transform);
            ResetPaint(SKPaintStyle.Fill, (stencil ? paint : new PagePaint(1, 1, 1)).WithAlpha(step.Alpha), step.Blend);

            // An image whose alpha is opacity has the shape of its whole rectangle.
            if (step.IsShape && image.AlphaIsOpacity)
                _canvas.DrawRect(0, 0, image.Width, image.Height, _paint);
            else
                DrawSamples(image);
        }
    }

    /// <inheritdoc />
    public override bool TryFill(PagePath path, XMatrix transform, XFillMode fillMode, PageShaderPaint paint) =>
        TryPaint(paint, transform, SKPaintStyle.Fill, path, fillMode, null, null);

    /// <inheritdoc />
    public override bool TryStroke(PagePath path, XMatrix transform, PageStroke stroke, PageShaderPaint paint) =>
        TryPaint(paint, transform, SKPaintStyle.Stroke, path, default, stroke, null);

    /// <inheritdoc />
    public override bool TryDrawStencil(PageImage mask, XMatrix transform, PageShaderPaint paint)
    {
        ArgumentNullException.ThrowIfNull(mask);
        return mask.Format == PageImageFormat.Alpha8 && TryPaint(paint, transform, SKPaintStyle.Fill, null, default, null, mask);
    }

    // A path filled or stroked, or a stencil, which Skia paints with the paint's shader as it
    // does with its colour, painted with a shader.
    private bool TryPaint(PageShaderPaint paint, XMatrix transform, SKPaintStyle style, PagePath path, XFillMode fillMode,
        PageStroke stroke, PageImage stencil)
    {
        using var shader = ShaderOf(paint, transform, shape: false, out var known);
        if (shader == null)
            return known;

        // A pattern's cell painted at an alpha has the shape of what it paints, drawn opaque.
        var translucent = paint.Shader is PageTiling { Cell.IsOpaque: false };
        SKShader shape = null;
        try
        {
            foreach (var step in StepsFor(paint.Alpha, translucent))
            {
                var with = shader;
                if (step.IsShape && translucent)
                    with = shape ??= ShaderOf(paint, transform, shape: true, out _) ?? shader;

                SetMatrix(transform);
                ResetPaint(style, with, step.Alpha, step.Blend);
                if (stencil != null)
                {
                    DrawSamples(stencil);
                }
                else if (style == SKPaintStyle.Stroke)
                {
                    DrawStroke(path, stroke);
                }
                else
                {
                    var skPath = PathOf(path, fillMode, out var owned);
                    using (owned)
                        _canvas.DrawPath(skPath, _paint);
                }
            }
        }
        finally
        {
            _paint.Shader = null;
            if (!ReferenceEquals(shape, shader))
                shape?.Dispose();
        }

        return true;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Declined: a knockout group, and a group that is not isolated and is laid down in a blend
    /// mode, both of which <see cref="TryDrawGroup"/> composes. A group that is not isolated and
    /// is laid down through a soft mask is begun here only where it was not offered whole, and is
    /// then too heavy where what is under it is partly transparent.
    /// </remarks>
    public override bool TryBeginGroup(PageGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.IsKnockout || (!group.IsIsolated && group.BlendMode != PageBlendMode.Normal) || !ComposesIn(group.BlendingSpace))
            return false;

        SKRect? bounds = group.Bounds is { } known ? SKRect.Inflate(Rect(known), AntiAliasingMargin, AntiAliasingMargin) : null;
        var saved = _canvas.SaveCount;
        _canvas.SetMatrix(_base);
        if (group.IsOnlyItsBlendingSpace)
        {
            // Its content drawn straight in its space is the group.
            bounds = null;
        }
        else if (group.IsIsolated)
        {
            using var paint = LaidDown(group.BlendMode, group.Alpha);
            SaveLayer(bounds, paint);
        }
        else if (group.SoftMask != null)
        {
            using var paint = LaidDown(PageBlendMode.Normal, group.Alpha);
            SaveLayerOverBackdrop(paint);
        }
        else
        {
            SaveLayerInPlaceOfBackdrop(group.Alpha);
        }

        // What is drawn into the group is drawn as it comes, whatever pass the group is in.
        var passed = _passes.Count > 0;
        if (passed)
            _passes.Push(default);
        _groups.Push((saved, group.SoftMask, bounds, passed, Enter(group)));
        return true;
    }

    /// <inheritdoc />
    /// <remarks>
    /// True of a device told of colour management that proofs a press and converts its own
    /// <see cref="PageColorManagement.OutputProfile"/>.
    /// </remarks>
    public override bool ProofsGrays => _grays.Value.IsProofed;

    private static bool ComposesIn(PageBlendingSpace space) => space is PageBlendingSpace.Inherited or PageBlendingSpace.Gray;

    // Turns every colour painted from here on to the gray of its luminance, for a group that is
    // composed in gray, and answers what was in force for Leave. A group that inherits its
    // space leaves the filter as it is, so a group inside a gray one is gray. So does a gray group
    // inside a gray one, whose grays go through the press where the outer one is laid down.
    private SKColorFilter Enter(PageGroup group)
    {
        var outer = _paint.ColorFilter;
        if (group.BlendingSpace == PageBlendingSpace.Gray && outer == null)
            _paint.ColorFilter = _unproofed ? _grays.Value.Unproofed : _grays.Value.Painted(group.Intent);
        return outer;
    }

    private void Leave(SKColorFilter outer) => _paint.ColorFilter = outer;

    // The gray of a colour as an ICC conversion of sRGB to a gray of the same tone curve gives
    // it, which is how Ghostscript turns a colour painted into a gray group: the luminance of
    // the linear colour under D50, 0.2225 of red, 0.7169 of green and 0.0606 of blue, put back
    // through the curve.
    private static readonly Lazy<SKColorFilter> Gray = new(() =>
    {
        const float Red = 0.2225f, Green = 0.7169f, Blue = 0.0606f;
        using var linear = SKColorFilter.CreateSrgbToLinearGamma();
        using var luminance = SKColorFilter.CreateColorMatrix(
        [
            Red, Green, Blue, 0, 0,
            Red, Green, Blue, 0, 0,
            Red, Green, Blue, 0, 0,
            0, 0, 0, 1, 0
        ]);
        using var curved = SKColorFilter.CreateLinearToSrgbGamma();
        using var inner = SKColorFilter.CreateCompose(luminance, linear);
        return SKColorFilter.CreateCompose(curved, inner);
    });

    // What a colour painted into a gray group becomes. Not disposed with a device, because a
    // picture the device recorded may be drawn after it.
    internal sealed class GrayFilters(PageColorManagement colorManagement)
    {
        private readonly SKColorFilter[] _printed = new SKColorFilter[4];

        // Its gray in the output.
        internal SKColorFilter Unproofed { get; } = GrayOf(colorManagement?.OutputProfile);

        internal bool IsProofed => !ReferenceEquals(Painted(PageRenderingIntent.RelativeColorimetric), Unproofed);

        // Its gray as a press prints it under an intent, where one is proofed. Relative colorimetric
        // decides whether one is, for every intent, because the colours are proofed before they get
        // here where IsProofed is false. It also stands in for an intent that has no conversion.
        internal SKColorFilter Painted(PageRenderingIntent intent)
        {
            if (_printed[(int)intent] is { } made)
                return made;

            if (intent != PageRenderingIntent.RelativeColorimetric && !IsProofed)
                return Unproofed;

            using var printed = PrintedGrays(colorManagement, intent);
            return _printed[(int)intent] = printed != null ? SKColorFilter.CreateCompose(printed, Unproofed)
                : intent == PageRenderingIntent.RelativeColorimetric ? Unproofed
                : Painted(PageRenderingIntent.RelativeColorimetric);
        }
    }

    // Made when the first gray group is.
    internal static Lazy<GrayFilters> GraysOf(PageColorManagement colorManagement) => new(() => new GrayFilters(colorManagement));

    // What a press prints of each gray of the output. Null where there is no press, and where the
    // colour management does not convert the output's own profile.
    private static SKColorFilter PrintedGrays(PageColorManagement colorManagement, PageRenderingIntent intent)
    {
        if (colorManagement?.OutputProfile is not { ComponentCount: 3 } output
            || ReferenceEquals(colorManagement.Unproofed ?? colorManagement, colorManagement))
            return null;

        var rgb = new float[3 * 256];
        try
        {
            if (colorManagement.CreateConverter(output, intent) is not { } converter)
                return null;

            converter.Convert([.. Enumerable.Range(0, rgb.Length).Select(index => index / 3 / 255f)], rgb);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }

        return SKColorFilter.CreateTable(Unchanged, Channel(0), Channel(1), Channel(2));

        byte[] Channel(int channel) => [.. Enumerable.Range(0, 256).Select(value => Byte(Math.Clamp(rgb[3 * value + channel], 0, 1)))];
    }

    // The gray of a colour in an output that is not sRGB: the luminance the output's own primaries
    // give it, put back through the output's own curve.
    private static SKColorFilter GrayOf(PageColorProfile outputProfile)
    {
        if (outputProfile is not { ComponentCount: 3 })
            return Gray.Value;

        using var icc = SKColorSpaceIccProfile.Create(outputProfile.Data.Span);
        using var space = icc == null ? null : SKColorSpace.CreateIcc(icc);
        if (space == null || space.IsSrgb || GrayEffect.Value is not { } effect
            || !space.GetNumericalTransferFunction(out var curve) || !space.ToColorSpaceXyz(out var toXyz))
            return Gray.Value;

        var back = curve.Invert();
        var y = toXyz.Values.AsSpan(3, 3);
        var uniforms = new SKRuntimeEffectUniforms(effect)
        {
            ["weights"] = new[] { y[0], y[1], y[2] },
            ["curve"] = Numbers(curve),
            ["back"] = Numbers(back)
        };
        return effect.ToColorFilter(uniforms) ?? Gray.Value;

        static float[] Numbers(SKColorSpaceTransferFn f) => [f.G, f.A, f.B, f.C, f.D, f.E, f.F];
    }

    // Skia's seven numbers of a curve: (a x + b)^g + e from d up, and c x + f below it.
    private static readonly Lazy<SKRuntimeEffect> GrayEffect = new(() =>
    {
        try
        {
            return SKRuntimeEffect.CreateColorFilter(
                """
                uniform float3 weights;
                uniform float curve[7];
                uniform float back[7];

                float decoded(float x) {
                    return x < curve[4] ? curve[3] * x + curve[6] : pow(max(curve[1] * x + curve[2], 0.0), curve[0]) + curve[5];
                }

                half4 main(half4 color) {
                    if (color.a <= 0.0) return color;
                    float3 rgb = float3(color.rgb) / color.a;
                    float y = dot(weights, float3(decoded(rgb.r), decoded(rgb.g), decoded(rgb.b)));
                    float gray = y < back[4] ? back[3] * y + back[6] : pow(max(back[1] * y + back[2], 0.0), back[0]) + back[5];
                    return half4(half3(clamp(gray, 0.0, 1.0) * color.a), color.a);
                }
                """, out _);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    });

    /// <inheritdoc />
    public override void EndGroup()
    {
        var (saved, mask, bounds, passed, outer) = _groups.Pop();
        if (passed)
            _passes.Pop();
        Leave(outer);

        try
        {
            if (mask != null)
                MultiplyBy(mask, bounds);
        }
        finally
        {
            _canvas.RestoreToCount(saved);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <b>A group that is not isolated</b> is drawn over a copy of what is under it, which gives
    /// its colour with that mixed in, and once more on nothing, which gives its alpha. The two
    /// together give the group's own colour, with what was under it taken out again
    /// (ISO 32000-1 11.4.8), and that is laid down in the blend mode and through the mask as an
    /// isolated group is.
    /// </para>
    /// <para>
    /// <b>In a knockout group</b> each object first erases what the group holds where the object
    /// has shape, and is then added to it. An object's shape is where it paints: an image under
    /// a soft mask has its whole rectangle, a pattern's cell what the cell paints, and a group
    /// what its content does, all at full strength however faint the paint. Only an alpha that
    /// is shape (<see cref="PageGroup.AlphaIsShape"/>, <see cref="PageImage.AlphaIsOpacity"/>
    /// false) erases in part. Where the group is not isolated, its objects are sorted by the
    /// blend mode each is painted in, and the objects of one mode are laid over the copy of what
    /// is under the group together, the others only erasing.
    /// </para>
    /// <para>
    /// <b>A group that is not isolated, in a knockout group that is not isolated either,</b>
    /// blends with what is under the knockout group and with nothing the knockout group has
    /// painted. It is composed apart over a copy of that backdrop.
    /// A knockout group composes <see cref="MaximumGroupsApart"/> of its objects that way. One
    /// past that is composed isolated, which is counted in <see cref="PageDevice.IncompleteReplays"/>,
    /// as is one in a knockout group nested deeper than <see cref="MaximumComposingDepth"/>. One
    /// composed apart whose alpha is shape is counted too: where it lies over what the knockout
    /// group painted before it, some of what is under both shows through. So is an object whose alpha
    /// is shape, painted in a blend mode: what it leaves of an object of that mode under it is mixed
    /// with it before the two are blended.
    /// </para>
    /// <para>
    /// What stays approximate, none of it reported: where two objects of a knockout group in
    /// different blend modes share an anti-aliased edge, the second blends with the first there;
    /// and an anti-aliased clip in force round a group that is not isolated and is laid down in a
    /// blend mode leaves that mode's mark along its edge.
    /// </para>
    /// <para>
    /// False for a group <see cref="TryBeginGroup"/> composes, for one nested in more than
    /// <see cref="MaximumComposingDepth"/> of its kind, and once the device has drawn
    /// <see cref="MaximumReplayDraws"/> inside such groups.
    /// </para>
    /// </remarks>
    public override bool TryDrawGroup(PageGroup group, PagePicture content, XMatrix transform)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(content);

        if (!ComposesIn(group.BlendingSpace))
            return false;

        var outer = Enter(group);
        try
        {
            return TryDrawGroupInItsSpace(group, content, transform);
        }
        finally
        {
            Leave(outer);
        }
    }

    private bool TryDrawGroupInItsSpace(PageGroup group, PagePicture content, XMatrix transform)
    {
        var pass = _passes.Count > 0 ? _passes.Peek() : default;
        var index = pass.CountsObjects ? _object++ : 0;
        switch (pass.Kind)
        {
            case PassKind.Survey:
                _surveyed |= 1u << (int)group.BlendMode;
                if (!group.IsIsolated && _apart is { Count: < MaximumGroupsApart })
                    _apart.Add((index, group));
                return true;

            case PassKind.Shape:
                DrawShape(group, content, transform);
                return true;

            case PassKind.Extent:
                if (index == pass.Only)
                    DrawExtent(group);
                return true;

            case PassKind.Knockout:
                DrawKnockoutObject(group, content, transform, pass, index);
                return true;

            default:
                return (group.IsKnockout || NeedsOwnColor(group)) && TryCompose(group, content, transform);
        }
    }

    private bool TryCompose(PageGroup group, PagePicture content, XMatrix transform)
    {
        var removes = NeedsOwnColor(group);
        if (_composing >= MaximumComposingDepth || _replayDrawsLeft <= 0 || (removes && BackdropBlenders.Value == null))
            return false;

        var saved = _canvas.SaveCount;
        _composing++;
        try
        {
            _canvas.Save();
            ClipToPixels(group.Bounds);
            _canvas.SetMatrix(_base);
            if (group.IsIsolated)
            {
                using var paint = LaidDown(group.BlendMode, group.Alpha);
                _canvas.SaveLayer(paint);
                DrawOnNothing(group, content, transform);
            }
            else if (!removes)
            {
                SaveLayerInPlaceOfBackdrop(group.Alpha);
                DrawOverBackdrop(group, content, transform);
            }
            else
            {
                using var paint = LaidDown(group.BlendMode, group.Alpha);
                SaveLayerOverBackdrop(paint);
                DrawOwnColor(group, content, transform);
            }

            if (group.SoftMask != null)
                MultiplyBy(group.SoftMask, null);
        }
        finally
        {
            _canvas.RestoreToCount(saved);
            _composing--;
        }

        return true;
    }

    // Whether a group has to be told apart from what was under it to be laid down: one that is
    // not isolated, where it is blended or masked on its way down.
    private static bool NeedsOwnColor(PageGroup group) =>
        !group.IsIsolated && (group.BlendMode != PageBlendMode.Normal || group.SoftMask != null);

    // Turns the layer just begun, which is a copy of what is under a group that is not isolated,
    // into the group's own colour and alpha, within the clip in force: the group drawn over a
    // second copy, with the alpha of the group drawn on nothing, less what of the copy shows
    // through that alpha.
    private void DrawOwnColor(PageGroup group, PagePicture content, XMatrix transform)
    {
        var (takeAlpha, remove) = BackdropBlenders.Value.Value;
        using var own = new SKPaint { Blender = remove };
        using var alpha = new SKPaint { Blender = takeAlpha };
        var copy = _canvas.SaveCount;
        _canvas.SetMatrix(_base);
        SaveLayerOverBackdrop(own);
        DrawOverBackdrop(group, content, transform);

        _canvas.SetMatrix(_base);
        _canvas.SaveLayer(alpha);
        DrawOnNothing(group, content, transform);
        _canvas.RestoreToCount(copy);
    }

    // What a group draws, on the layer just begun, which is empty.
    private void DrawOnNothing(PageGroup group, PagePicture content, XMatrix transform) =>
        Replay(content, transform, group.IsKnockout ? new Pass(PassKind.Knockout, null, false) : default);

    // What a group draws, on the layer just begun, which is a copy of what is under the group.
    private void DrawOverBackdrop(PageGroup group, PagePicture content, XMatrix transform)
    {
        if (!group.IsKnockout)
        {
            Replay(content, transform, default);
            return;
        }

        // Each object is composed with what is under the group and not with the objects before
        // it. The objects of one blend mode knock one another out on a layer of their own, which
        // the objects of the other modes only erase, and the layer is laid over the copy in that
        // mode. What each mode's layer keeps lies where no other's does.
        var outer = _apart;
        _apart = _composing < MaximumComposingDepth && BackdropBlenders.Value != null ? [] : null;
        try
        {
            _surveyed = 0;
            Replay(content, transform, new Pass(PassKind.Survey, null, true));
            var modes = _surveyed;
            if (_apart is { Count: 0 })
                _apart = null;

            for (var mode = PageBlendMode.Normal; mode <= PageBlendMode.Luminosity; mode++)
            {
                if ((modes & 1u << (int)mode) == 0)
                    continue;

                var saved = _canvas.SaveCount;
                _canvas.SetMatrix(_base);
                using (var paint = LaidDown(mode, 1))
                    _canvas.SaveLayer(paint);
                try
                {
                    Replay(content, transform, new Pass(PassKind.Knockout, mode, true));
                }
                finally
                {
                    _canvas.RestoreToCount(saved);
                }
            }

            if (_apart != null)
            {
                foreach (var (index, inner) in _apart)
                    DrawApart(content, transform, index, inner);
            }
        }
        finally
        {
            _apart = outer;
        }
    }

    // One object of a knockout group that is not isolated, itself a group that is not isolated:
    // it blends with what is under the knockout group (ISO 32000-1 11.4.6.2), so it is composed
    // over a copy of that, on a layer of its own that the objects after it erase.
    private void DrawApart(PagePicture content, XMatrix transform, int index, PageGroup inner)
    {
        var saved = _canvas.SaveCount;
        try
        {
            // An alpha that is shape leaves some of the objects under it. What it blends with
            // then holds them as well as what is under the knockout group, which no layer still has.
            if (inner.AlphaIsShape)
                NoteIncompleteReplay();

            _canvas.SetMatrix(_base);
            using (var paint = LaidDown(inner.BlendMode, inner.Alpha))
                SaveLayerOverBackdrop(paint);
            Replay(content, transform, new Pass(PassKind.Knockout, null, true, index));

            // The layer is still the copy wherever the clips the object is drawn under kept it
            // from being drawn, so only what lies inside them is kept. Not only what lies in the
            // object's shape: the layer already holds that in its alpha, and would take it twice.
            _canvas.SetMatrix(_base);
            using (var keep = new SKPaint { BlendMode = SKBlendMode.DstIn })
                _canvas.SaveLayer(keep);
            Replay(content, transform, new Pass(PassKind.Extent, null, false, index));
        }
        finally
        {
            _canvas.RestoreToCount(saved);
        }
    }

    private bool IsApart(int index)
    {
        if (_apart != null)
        {
            foreach (var (apart, _) in _apart)
            {
                if (apart == index)
                    return true;
            }
        }

        return false;
    }

    // One object of a knockout group that is itself a group: what the knockout group holds is
    // erased where the object has shape, and the object is added where it was.
    private void DrawKnockoutObject(PageGroup group, PagePicture content, XMatrix transform, Pass pass, int index)
    {
        if (pass.Only >= 0)
        {
            if (index == pass.Only)
                ComposeApart(group, content, transform);
            else if (index > pass.Only)
                Erase(group, content, transform);
            return;
        }

        Erase(group, content, transform);
        if (pass.Mode is { } only && only != group.BlendMode)
            return;

        if (pass.OverBackdrop && !group.IsIsolated)
        {
            if (IsApart(index))
                return;

            // Composed with what is under the knockout group, a group that is not isolated has
            // that to blend with, and here it is drawn on nothing.
            NoteIncompleteReplay();
        }

        // An alpha that is shape may leave part of an object under this one on the same layer, and
        // the two are then mixed before the layer is blended, where each ought to be blended first.
        if (pass.OverBackdrop && group.AlphaIsShape && group.BlendMode != PageBlendMode.Normal)
            NoteIncompleteReplay();

        var bounds = BoundsOf(group);
        var saved = _canvas.SaveCount;
        try
        {
            _canvas.SetMatrix(_base);
            using (var add = new SKPaint { Color = SKColors.White.WithAlpha(Byte(group.Alpha)), BlendMode = SKBlendMode.Plus })
                SaveLayer(bounds, add);
            DrawOnNothing(group, content, transform);
            if (group.SoftMask != null)
                MultiplyBy(group.SoftMask, bounds);
        }
        finally
        {
            _canvas.RestoreToCount(saved);
        }
    }

    // The layer in force is a copy of what is under the knockout group, and becomes the object's
    // own colour where the clip lets it be drawn.
    private void ComposeApart(PageGroup group, PagePicture content, XMatrix transform)
    {
        var saved = _canvas.SaveCount;
        _composing++;
        try
        {
            _canvas.Save();
            ClipToPixels(group.Bounds);
            DrawOwnColor(group, content, transform);
            if (group.SoftMask != null)
                MultiplyBy(group.SoftMask, null);
        }
        finally
        {
            _canvas.RestoreToCount(saved);
            _composing--;
        }
    }

    // Takes out of the layer in force as much as an object that is a group has shape.
    private void Erase(PageGroup group, PagePicture content, XMatrix transform)
    {
        var saved = _canvas.SaveCount;
        try
        {
            _canvas.SetMatrix(_base);
            using (var erase = new SKPaint { BlendMode = SKBlendMode.DstOut })
                SaveLayer(BoundsOf(group), erase);
            DrawShape(group, content, transform);
        }
        finally
        {
            _canvas.RestoreToCount(saved);
        }
    }

    // Where a group has shape, drawn opaque onto the layer in force: where anything in it is
    // painted at all, and only as much as its alpha and its mask where those are its shape.
    private void DrawShape(PageGroup group, PagePicture content, XMatrix transform)
    {
        var shape = new Pass(PassKind.Shape, null, false);
        if (!group.AlphaIsShape)
        {
            Replay(content, transform, shape);
            return;
        }

        var bounds = BoundsOf(group);
        var saved = _canvas.SaveCount;
        try
        {
            _canvas.SetMatrix(_base);
            using (var paint = LaidDown(PageBlendMode.Normal, group.Alpha))
                SaveLayer(bounds, paint);
            Replay(content, transform, shape);
            if (group.SoftMask != null)
                MultiplyBy(group.SoftMask, bounds);
        }
        finally
        {
            _canvas.RestoreToCount(saved);
        }
    }

    private void DrawExtent(PageGroup group)
    {
        var saved = _canvas.SaveCount;
        _canvas.Save();
        ClipToPixels(group.Bounds);
        _canvas.DrawColor(SKColors.White, SKBlendMode.Src);
        _canvas.RestoreToCount(saved);
    }

    private static SKRect? BoundsOf(PageGroup group) =>
        group.Bounds is { } known ? SKRect.Inflate(Rect(known), AntiAliasingMargin, AntiAliasingMargin) : null;

    private void Replay(PagePicture content, XMatrix transform, Pass pass)
    {
        var outer = _object;
        _object = 0;
        _passes.Push(pass);
        try
        {
            content.Replay(this, transform);
        }
        finally
        {
            _passes.Pop();
            _object = outer;
        }
    }

    /// <summary>How the calls of content being replayed are drawn.</summary>
    private enum PassKind
    {
        /// <summary>As they come.</summary>
        Paint,

        /// <summary>As the objects of a knockout group: each erases what is under it and is added.</summary>
        Knockout,

        /// <summary>Opaque, one over another and through no mask: where anything is painted at all.</summary>
        Shape,

        /// <summary>Not at all: the blend mode of each object is noted.</summary>
        Survey,

        /// <summary>Everywhere the clip lets one object be drawn, and none of the others.</summary>
        Extent
    }

    /// <param name="Kind">How the calls are drawn.</param>
    /// <param name="Mode">
    /// For <see cref="PassKind.Knockout"/>, the one blend mode whose objects are added, the
    /// others only erasing, or null where every object is.
    /// </param>
    /// <param name="OverBackdrop">Whether the objects are composed with what is under the knockout group.</param>
    /// <param name="Only">
    /// The one object the pass is for, counted from 0, or -1 where it is for all of them. A
    /// <see cref="PassKind.Knockout"/> pass then composes that object over the layer in force,
    /// passes over those before it and has those after it only erase.
    /// </param>
    private readonly record struct Pass(PassKind Kind, PageBlendMode? Mode, bool OverBackdrop, int Only = -1)
    {
        /// <summary>Whether the pass tells the objects of the content it replays from one another.</summary>
        public bool CountsObjects => Kind is PassKind.Knockout or PassKind.Survey || Only >= 0;
    }

    /// <param name="Blend">How the draw is laid onto the canvas.</param>
    /// <param name="Alpha">The alpha it is drawn at.</param>
    /// <param name="IsShape">Whether the draw is of where the object is, whatever it is painted with.</param>
    private readonly record struct Step(SKBlendMode Blend, double Alpha, bool IsShape = false);

    /// <summary>The draws one paint call makes, of which there are none, one or two.</summary>
    private readonly struct Steps(int count, Step first, Step second)
    {
        public Enumerator GetEnumerator() => new(count, first, second);

        public struct Enumerator(int count, Step first, Step second)
        {
            private int _next;

            public readonly Step Current => _next == 1 ? first : second;

            public bool MoveNext() => _next++ < count;
        }
    }

    private static readonly Step Erasing = new(SKBlendMode.DstOut, 1, IsShape: true);

    /// <summary>
    /// How a paint call at an alpha is drawn in the pass in force: once as it is; opaque for its
    /// shape; or, as an object of a knockout group, erasing what is under it and then added.
    /// </summary>
    /// <remarks>
    /// An object that replaces what is under it at an alpha leaves <c>(1 − shape) × under +
    /// shape × alpha × colour</c>, which erasing by the shape and adding at the alpha gives, the
    /// coverage of an anti-aliased edge counted in the shape. At an alpha of 1 that is what
    /// drawing it once gives, unless what it is painted with has an alpha of its own that is
    /// opacity: an image under a soft mask, or a pattern whose cell is partly transparent. The
    /// shape of those is drawn apart.
    /// </remarks>
    /// <param name="alpha">The alpha the call paints at.</param>
    /// <param name="hasOpacity">Whether what it paints with has an alpha of its own that is not its shape.</param>
    private Steps StepsFor(double alpha, bool hasOpacity = false)
    {
        var pass = _passes.Count > 0 ? _passes.Peek() : default;
        var index = pass.CountsObjects ? _object++ : 0;
        var steps = pass.Kind switch
        {
            PassKind.Survey => Surveyed(),
            PassKind.Extent => default,
            PassKind.Shape => new Steps(1, new Step(SKBlendMode.SrcOver, 1, IsShape: true), default),
            PassKind.Knockout when pass.Only >= 0 => index > pass.Only ? new Steps(1, Erasing, default) : default,
            PassKind.Knockout when pass.Mode is { } only && only != PageBlendMode.Normal => new Steps(1, Erasing, default),
            PassKind.Knockout when Byte(alpha) < 255 || hasOpacity => new Steps(2, Erasing, new Step(SKBlendMode.Plus, alpha)),
            _ => new Steps(1, new Step(SKBlendMode.SrcOver, alpha), default)
        };

        if (_composing > 0)
            _replayDrawsLeft--;
        return steps;
    }

    // A call that paints is an object painted as Normal.
    private Steps Surveyed()
    {
        _surveyed |= 1u << (int)PageBlendMode.Normal;
        return default;
    }

    private static SKPaint LaidDown(PageBlendMode mode, double alpha) =>
        new() { Color = SKColors.White.WithAlpha(Byte(alpha)), BlendMode = BlendModeOf(mode) };

    // A layer that begins as a copy of what is under it. Without bounds: SkiaSharp 4.156.4 draws
    // nothing of a layer begun this way with any.
    private void SaveLayerOverBackdrop(SKPaint paint) =>
        _canvas.SaveLayer(new SKCanvasSaveLayerRec { Paint = paint, Flags = SKCanvasSaveLayerRecFlags.InitializeWithPrevious });

    // A layer that begins as a copy of what is under it and is put back in its place: whole at
    // an alpha of 1, and otherwise between the two, so much of the layer and the rest of what
    // was there. Laid over what it was copied from it would count that twice wherever that is
    // partly transparent.
    private void SaveLayerInPlaceOfBackdrop(double alpha)
    {
        var share = Byte(alpha) / 255f;
        using var between = share < 1 ? SKBlender.CreateArithmetic(0, share, 1 - share, 0, false) : null;
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        if (between != null)
            paint.Blender = between;
        SaveLayerOverBackdrop(paint);
    }

    // Narrows the clip to whole pixels round a rectangle of device space, with a hard edge, so
    // that every layer begun inside is that small and is put back at full coverage.
    private void ClipToPixels(XRect? bounds)
    {
        if (bounds is not { } known)
            return;

        var pixels = _base.MapRect(SKRect.Inflate(Rect(known), AntiAliasingMargin, AntiAliasingMargin));
        _canvas.ResetMatrix();
        _canvas.ClipRect(
            new SKRect(MathF.Floor(pixels.Left), MathF.Floor(pixels.Top), MathF.Ceiling(pixels.Right), MathF.Ceiling(pixels.Bottom)),
            SKClipOperation.Intersect, antialias: false);
    }

    // The two blenders that tell a group's own colour from what was under it, or null where
    // SkiaSharp cannot compile them. A layer drawn over a copy of what is under the group is
    // first given the alpha of the group drawn on nothing, and is then put onto another copy,
    // which leaves the layer's colour less what of the copy shows through that alpha. A build of
    // Skia that throws at a runtime effect has none either, and a Lazy would throw it again at
    // every group.
    private static readonly Lazy<(SKBlender TakeAlpha, SKBlender Remove)?> BackdropBlenders = new(() =>
    {
        try
        {
            using var takeAlpha = SKRuntimeEffect.CreateBlender(
                "half4 main(half4 src, half4 dst) { return half4(dst.rgb, src.a); }", out _);
            using var remove = SKRuntimeEffect.CreateBlender(
                "half4 main(half4 src, half4 dst) { return half4(clamp(src.rgb - dst.rgb * (1.0 - src.a), half3(0.0), half3(src.a)), src.a); }",
                out _);
            return takeAlpha == null || remove == null ? null : (takeAlpha.ToBlender(), remove.ToBlender());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    });

    private void MultiplyBy(PageSoftMask mask, SKRect? bounds)
    {
        var saved = _canvas.SaveCount;
        _canvas.SetMatrix(_base);
        using var filter = MaskFilterOf(mask);
        using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn, ColorFilter = filter };
        SaveLayer(bounds, paint);

        // A mask's group is composed in its own space, whatever the group it masks is.
        var space = _paint.ColorFilter;
        _paint.ColorFilter = null;
        var outer = _unproofed;
        _unproofed = true;
        try
        {
            if (mask.Kind == PageSoftMaskKind.Luminosity)
                _canvas.DrawColor(Color(mask.Backdrop), SKBlendMode.Src);
            Replay(mask.Group, mask.Transform, default);
        }
        finally
        {
            _unproofed = outer;
            _paint.ColorFilter = space;
            _canvas.RestoreToCount(saved);
        }
    }

    private void SaveLayer(SKRect? bounds, SKPaint paint)
    {
        if (bounds == null)
            _canvas.SaveLayer(paint);
        else
            _canvas.SaveLayer(bounds.Value, paint);
    }

    private static readonly byte[] Unchanged = [.. Enumerable.Range(0, 256).Select(value => (byte)value)];

    private static SKColorFilter MaskFilterOf(PageSoftMask mask)
    {
        var transfer = mask.Transfer.IsEmpty
            ? null
            : SKColorFilter.CreateTable(mask.Transfer.ToArray(), Unchanged, Unchanged, Unchanged);
        if (mask.Kind != PageSoftMaskKind.Luminosity)
            return transfer;

        var luminosity = SKColorFilter.CreateColorMatrix(
        [
            0, 0, 0, 0, 0,
            0, 0, 0, 0, 0,
            0, 0, 0, 0, 0,
            0.30f, 0.59f, 0.11f, 0, 0
        ]);
        if (transfer == null)
            return luminosity;

        using (luminosity)
        using (transfer)
            return SKColorFilter.CreateCompose(transfer, luminosity);
    }

    private static SKBlendMode BlendModeOf(PageBlendMode mode) => mode switch
    {
        PageBlendMode.Multiply => SKBlendMode.Multiply,
        PageBlendMode.Screen => SKBlendMode.Screen,
        PageBlendMode.Overlay => SKBlendMode.Overlay,
        PageBlendMode.Darken => SKBlendMode.Darken,
        PageBlendMode.Lighten => SKBlendMode.Lighten,
        PageBlendMode.ColorDodge => SKBlendMode.ColorDodge,
        PageBlendMode.ColorBurn => SKBlendMode.ColorBurn,
        PageBlendMode.HardLight => SKBlendMode.HardLight,
        PageBlendMode.SoftLight => SKBlendMode.SoftLight,
        PageBlendMode.Difference => SKBlendMode.Difference,
        PageBlendMode.Exclusion => SKBlendMode.Exclusion,
        PageBlendMode.Hue => SKBlendMode.Hue,
        PageBlendMode.Saturation => SKBlendMode.Saturation,
        PageBlendMode.Color => SKBlendMode.Color,
        PageBlendMode.Luminosity => SKBlendMode.Luminosity,
        _ => SKBlendMode.SrcOver
    };

    // The path stroked with the paint as it is set, which is a colour's or a shader's.
    private void DrawStroke(PagePath path, PageStroke stroke)
    {
        _paint.StrokeWidth = (float)stroke.Width;
        _paint.StrokeCap = stroke.LineCap switch
        {
            XLineCap.Round => SKStrokeCap.Round,
            XLineCap.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Butt
        };
        _paint.StrokeJoin = stroke.LineJoin switch
        {
            XLineJoin.Round => SKStrokeJoin.Round,
            XLineJoin.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Miter
        };
        _paint.StrokeMiter = (float)stroke.MiterLimit;

        var skPath = PathOf(path, XFillMode.Winding, out var owned);
        using (owned)
        using (var dash = DashOf(stroke))
        {
            _paint.PathEffect = dash;
            _canvas.DrawPath(skPath, _paint);
            _paint.PathEffect = null;
        }
    }

    // The samples at the origin, under the matrix and with the paint as they are set.
    private void DrawSamples(PageImage image)
    {
        var stencil = image.Format == PageImageFormat.Alpha8;
        var info = stencil
            ? new SKImageInfo(image.Width, image.Height, SKColorType.Alpha8, SKAlphaType.Premul)
            : new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var skImage = SKImage.FromPixelCopy(info, image.Data.Span);
        if (skImage == null)
            throw new InvalidOperationException($"SkiaSharp could not make an image of {image.Width} by {image.Height} samples.");

        var sampling = _antiAlias
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
            : new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        _canvas.DrawImage(skImage, 0, 0, sampling, _paint);
    }

    /// <summary>
    /// Decodes a JPEG with <see cref="SKCodec"/>, which turns a CMYK or an Adobe-inverted JPEG to
    /// RGB itself.
    /// </summary>
    /// <remarks>
    /// SkiaSharp reads every JPEG of four components as inverted inks, with an Adobe marker or
    /// without one. A file without the marker stores its inks as they are, so its answer is made
    /// here of the samples as they are stored (<see cref="DecodeComponents"/>), and the inversion
    /// is undone as <see cref="PageDevice.DecodeImage"/> says it must be.
    /// <para>
    /// No file reaches the codec unless <see cref="JpegStructure"/> passes it, because the codec
    /// ends the process on a file libjpeg-turbo calls fatal.
    /// </para>
    /// </remarks>
    /// <param name="codec">What <paramref name="data"/> is encoded as.</param>
    /// <param name="data">The encoded bytes.</param>
    /// <returns>The samples, or null when they are not a JPEG SkiaSharp can decode.</returns>
    public override PageImage DecodeImage(PageImageCodec codec, ReadOnlyMemory<byte> data)
    {
        if (codec != PageImageCodec.Jpeg || data.IsEmpty)
            return null;

        if (!FourComponentJpeg.Is(data.Span, out var hasAdobeMarker, out _) || hasAdobeMarker)
        {
            var plain = DecodeSamples(data, out var plainWidth, out var plainHeight);
            return plain == null ? null : PageImage.FromRgba32(plainWidth, plainHeight, plain);
        }

        var pixels = StoredSamples(data, out var width, out var height);
        if (pixels == null)
            return null;

        for (var at = 0; at < pixels.Length; at += 4)
        {
            var white = 255 - pixels[at + 3];
            for (var channel = 0; channel < 3; channel++)
                pixels[at + channel] = (byte)((255 - pixels[at + channel]) * white / 255);

            pixels[at + 3] = 255;
        }

        return PageImage.FromRgba32(width, height, pixels);
    }

    /// <summary>
    /// The samples of a JPEG of four components as they are stored, which <see cref="SKCodec"/>
    /// has no way to answer and two decodes of copies of the file give back.
    /// </summary>
    /// <remarks>
    /// One copy has its black flattened and the other its three colours
    /// (<see cref="FourComponentJpeg"/>), so that Skia's product of each sample with black is a
    /// product with a constant. Each sample is then read to within one level of 255, because the
    /// constant is 128, or 127 for black in a YCCK file, and the product with it halves what it
    /// multiplies. The file's own decode is never made: its size is in the header and a JPEG has
    /// no alpha.
    /// </remarks>
    /// <param name="codec">What <paramref name="data"/> is encoded as.</param>
    /// <param name="data">The encoded bytes.</param>
    /// <returns>
    /// The samples, or null when they are not a JPEG of four components SkiaSharp can decode, or
    /// the file leaves none of a JPEG's four table identifiers free for the copies to use.
    /// </returns>
    public override PageImageComponents DecodeComponents(PageImageCodec codec, ReadOnlyMemory<byte> data)
    {
        if (codec != PageImageCodec.Jpeg || data.IsEmpty)
            return null;

        var samples = StoredSamples(data, out var width, out var height);
        return samples == null ? null : PageImageComponents.FromFourComponents(width, height, samples);
    }

    private static byte[] StoredSamples(ReadOnlyMemory<byte> data, out int width, out int height)
    {
        width = height = 0;
        if (!FourComponentJpeg.Is(data.Span, out _, out var isYcck))
            return null;

        var withoutBlack = FourComponentJpeg.WithComponentsFlattened(data.Span, 3, 1);
        var withoutColours = FourComponentJpeg.WithComponentsFlattened(data.Span, 0, 3);
        if (withoutBlack == null || withoutColours == null)
            return null;

        var samples = DecodeSamples(withoutBlack, out width, out height);
        var blacks = samples == null ? null : DecodeSamples(withoutColours, out _, out _);
        if (blacks == null || blacks.Length != samples.Length)
            return null;

        // Red, green and blue of the first copy are the three colours against a black of 128.
        // Any channel of the second is black against the constant the colours were flattened to.
        Span<byte> colour = stackalloc byte[256];
        Span<byte> black = stackalloc byte[256];
        for (var product = 0; product < 256; product++)
        {
            colour[product] = Multiplicand(product, 128);
            black[product] = Multiplicand(product, isYcck ? 127 : 128);
        }

        for (var at = 0; at < samples.Length; at += 4)
        {
            samples[at] = colour[samples[at]];
            samples[at + 1] = colour[samples[at + 1]];
            samples[at + 2] = colour[samples[at + 2]];
            samples[at + 3] = black[blacks[at]];
        }

        return samples;
    }

    // What Skia multiplied by a constant and divided by 255 to get a product.
    private static byte Multiplicand(int product, int constant) =>
        (byte)Math.Min(255, (product * 255 + constant / 2) / constant);

    private static byte[] DecodeSamples(ReadOnlyMemory<byte> data, out int width, out int height)
    {
        width = height = 0;
        if (!JpegStructure.IsWellFormed(data.Span))
            return null;

        using var skData = SKData.CreateCopy(data.Span);
        using var decoder = SKCodec.Create(skData);
        if (decoder == null || decoder.EncodedFormat != SKEncodedImageFormat.Jpeg)
            return null;

        var size = decoder.Info;
        if (size.Width < 1 || size.Height < 1 || (long)size.Width * size.Height > MaximumSamples)
            return null;

        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var pixels = new byte[info.BytesSize];
        var result = decoder.GetPixels(info, pixels);

        // A truncated JPEG still decodes the rows it has, and the rest are left as they were made.
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            return null;

        width = size.Width;
        height = size.Height;
        return pixels;
    }

    /// <summary>Frees the paths, the shaders and the paint the device made. The canvas is left alone.</summary>
    public void Dispose()
    {
        foreach (var path in _sharedPaths.Values)
            path.Dispose();
        _sharedPaths.Clear();
        if (_repeatedPaths != null)
        {
            foreach (var path in _repeatedPaths.Values)
                path.Dispose();
            _repeatedPaths.Clear();
            _drawnContent.Clear();
        }
        foreach (var shader in _sharedShaders.Values)
            shader.Dispose();
        _sharedShaders.Clear();
        foreach (var shader in _sharedShapes.Values)
            shader.Dispose();
        _sharedShapes.Clear();
        _paint.Dispose();
    }

    private void SetMatrix(XMatrix transform) => _canvas.SetMatrix(_base.PreConcat(Matrix(transform)));

    private static SKMatrix Matrix(XMatrix transform) => new(
        (float)transform.M11, (float)transform.M21, (float)transform.OffsetX,
        (float)transform.M12, (float)transform.M22, (float)transform.OffsetY,
        0, 0, 1);

    private void ResetPaint(SKPaintStyle style, SKShader shader, double alpha, SKBlendMode blend)
    {
        _paint.Style = style;
        _paint.Color = SKColors.Black.WithAlpha(Byte(alpha));
        _paint.Shader = shader;
        _paint.BlendMode = blend;
    }

    // The shader a call paints with, placed for the geometry the call draws: the canvas matrix
    // is the geometry's, so the shader's own space is taken through to the geometry's.
    // Null is nothing to draw with: either there is nothing to draw, or, where known is false,
    // the shader is of a kind this device does not draw.
    // With shape, it is the shader that paints opaque wherever a tiling pattern's cell paints
    // at all.
    private SKShader ShaderOf(PageShaderPaint paint, XMatrix geometry, bool shape, out bool known)
    {
        known = true;
        if (!geometry.HasInverse)
            return null;

        var kept = shape ? _sharedShapes : _sharedShaders;
        SKShader owned = null;
        if (!kept.TryGetValue(paint.Shader, out var shader))
        {
            shader = Build(paint.Shader, shape, out known);
            if (shader == null)
                return null;

            if (paint.Shader.IsShared)
                kept.Add(paint.Shader, shader);
            else
                owned = shader;
        }

        using (owned)
        {
            geometry.Invert();
            return shader.WithLocalMatrix(Matrix(XMatrix.Multiply(paint.Transform, geometry)));
        }
    }

    private SKShader Build(PageShader shader, bool shape, out bool known)
    {
        known = true;
        switch (shader)
        {
            case PageAxialShading axial:
                Stops(axial, false, out var colors, out var positions);
                return OverBackground(
                    SKShader.CreateLinearGradient(Point(axial.Start), Point(axial.End), colors, positions,
                        SKShaderTileMode.Clamp),
                    axial.Background);

            case PageRadialShading radial:
                return OverBackground(Radial(radial), radial.Background);

            case PageMeshShading mesh:
                return Mesh(mesh);

            case PageTiling tiling:
                return Tiling(tiling, shape);

            default:
                known = false;
                return null;
        }
    }

    // Skia extends a gradient past both ends or past neither. An end that is not extended is
    // given a second stop where its first is, transparent, and that is the one carried on.
    // Reversed, the stops run from the end to the start.
    private static void Stops(PageGradient gradient, bool reversed, out SKColor[] colors, out float[] positions)
    {
        var stops = gradient.Stops;
        var extendFirst = reversed ? gradient.ExtendEnd : gradient.ExtendStart;
        var extendLast = reversed ? gradient.ExtendStart : gradient.ExtendEnd;
        var before = extendFirst ? 0 : 1;
        colors = new SKColor[stops.Count + before + (extendLast ? 0 : 1)];
        positions = new float[colors.Length];
        for (var index = 0; index < stops.Count; index++)
        {
            var stop = stops[reversed ? stops.Count - 1 - index : index];
            colors[index + before] = Color(stop.Color);
            positions[index + before] = (float)(reversed ? 1 - stop.Offset : stop.Offset);
        }

        if (!extendFirst)
            colors[0] = colors[1].WithAlpha(0);
        if (!extendLast)
            (colors[^1], positions[^1]) = (colors[^2].WithAlpha(0), 1);
        if (colors.Length > MaximumUnevenStops)
            (colors, positions) = (Evenly(colors, positions), null);
    }

    // Skia looks through every stop for every few pixels it paints, unless the stops are evenly
    // spaced. And it takes stops for evenly spaced where each step is within 1/4096 of the mean,
    // which every step of a few thousand stops is.
    private const int MaximumUnevenStops = 512;

    // How many evenly spaced stops stand for each uneven one, so that a hard edge is as wide as a
    // small part of a stripe, and how many at most, because Skia copies them for every paint.
    private const int EvenStopsForEach = 16;
    private const int MaximumEvenStops = 1 << 16;

    private static SKColor[] Evenly(SKColor[] colors, float[] positions)
    {
        var even = new SKColor[Math.Min(MaximumEvenStops, EvenStopsForEach * colors.Length)];
        var stop = 0;
        for (var index = 0; index < even.Length; index++)
        {
            var position = (float)index / (even.Length - 1);
            while (stop + 2 < positions.Length && positions[stop + 1] <= position)
                stop++;

            SKColor from = colors[stop], to = colors[stop + 1];
            var length = positions[stop + 1] - positions[stop];
            var along = length > 0 ? Math.Clamp((position - positions[stop]) / length, 0, 1) : 1;
            even[index] = new SKColor(Between(from.Red, to.Red, along), Between(from.Green, to.Green, along),
                Between(from.Blue, to.Blue, along), Between(from.Alpha, to.Alpha, along));
        }

        // What is carried on past each end.
        (even[0], even[^1]) = (colors[0], colors[^1]);
        return even;
    }

    private static byte Between(byte from, byte to, float along) => (byte)MathF.Round(from + along * (to - from));

    // Two circles of the gradient may pass through one point. A PDF paints the later of them that
    // it paints at all, and Skia paints the later whether or not it lies past an end that is not
    // extended, which leaves a hole where the earlier one should show: the far side of the last
    // circle, where the circles are not one inside the other. So where an end is not extended the
    // gradient is laid over itself run backwards, which is the earlier circle at every point.
    private static SKShader Radial(PageRadialShading radial)
    {
        SKPoint start = Point(radial.StartCenter), end = Point(radial.EndCenter);
        float startRadius = (float)radial.StartRadius, endRadius = (float)radial.EndRadius;

        Stops(radial, false, out var colors, out var positions);
        var later = SKShader.CreateTwoPointConicalGradient(start, startRadius, end, endRadius, colors, positions,
            SKShaderTileMode.Clamp);
        if (later == null || radial.ExtendStart && radial.ExtendEnd)
            return later;

        Stops(radial, true, out colors, out positions);
        var earlier = SKShader.CreateTwoPointConicalGradient(end, endRadius, start, startRadius, colors, positions,
            SKShaderTileMode.Clamp);
        if (earlier == null)
            return later;

        using (later)
        using (earlier)
            return SKShader.CreateCompose(earlier, later, SKBlendMode.SrcOver);
    }

    // The shader over a colour, as one shader, so that a paint's alpha applies to the two once.
    private static SKShader OverBackground(SKShader shader, PagePaint? background)
    {
        if (shader == null || background == null)
            return shader;

        using (shader)
        using (var under = SKShader.CreateColor(Color(background.Value)))
            return SKShader.CreateCompose(under, shader, SKBlendMode.SrcOver);
    }

    private static SKShader Mesh(PageMeshShading mesh)
    {
        var points = mesh.Points;
        var bytes = mesh.Colors;
        if (points.Length < 3 || !(mesh.Bounds.Width > 0 && mesh.Bounds.Height > 0))
            return mesh.Background == null ? null : SKShader.CreateColor(Color(mesh.Background.Value));

        var vertices = new SKPoint[points.Length];
        var colors = new SKColor[points.Length];
        for (var index = 0; index < vertices.Length; index++)
        {
            vertices[index] = Point(points[index]);
            colors[index] = new SKColor(bytes[3 * index], bytes[3 * index + 1], bytes[3 * index + 2]);
        }

        var bounds = Rect(mesh.Bounds);
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(bounds);
        using (var paint = new SKPaint { Color = SKColors.White })
            canvas.DrawVertices(SKVertexMode.Triangles, vertices, colors, paint);
        using var picture = recorder.EndRecording();
        return OverBackground(PictureShader(picture, bounds, SKShaderTileMode.Decal, SKFilterMode.Linear), mesh.Background);
    }

    // The cell is drawn once, into a picture, by a device like this one, and Skia repeats it.
    private SKShader Tiling(PageTiling tiling, bool shape)
    {
        var tile = Rect(tiling.Tile);
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(tile);
        using (var cell = new SkiaPageDevice(canvas, _antiAlias, recording: true, _grays) { _unproofed = _unproofed || _paint.ColorFilter != null })
        {
            if (shape)
                cell._passes.Push(new Pass(PassKind.Shape, null, false));
            tiling.Cell.Replay(cell, XMatrix.Identity);
            if (cell.IncompleteReplays > 0)
                NoteIncompleteReplay();
        }
        using var picture = recorder.EndRecording();
        return PictureShader(picture, tile, SKShaderTileMode.Repeat, _antiAlias ? SKFilterMode.Linear : SKFilterMode.Nearest);
    }

    // Skia lays a picture shader's tile with its corner at the origin, wherever the tile is in
    // the picture, so it is moved back to where the picture has it.
    private static SKShader PictureShader(SKPicture picture, SKRect tile, SKShaderTileMode mode, SKFilterMode filter) =>
        SKShader.CreatePicture(picture, mode, mode, filter, SKMatrix.CreateTranslation(tile.Left, tile.Top), tile);

    private static SKColor Color(PagePaint paint) => new(Byte(paint.Red), Byte(paint.Green), Byte(paint.Blue));

    private static SKRect Rect(XRect rect) =>
        new((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height));

    private void ResetPaint(SKPaintStyle style, PagePaint paint, SKBlendMode blend)
    {
        _paint.Style = style;
        _paint.Color = new SKColor(Byte(paint.Red), Byte(paint.Green), Byte(paint.Blue), Byte(paint.Alpha));
        _paint.BlendMode = blend;
    }

    private static byte Byte(double unit) => (byte)Math.Round(unit * 255);

    private static SKPathEffect DashOf(PageStroke stroke)
    {
        var pattern = stroke.DashPattern;
        if (pattern.Count == 0)
            return null;

        var intervals = new float[pattern.Count];
        for (var i = 0; i < intervals.Length; i++)
            intervals[i] = (float)pattern[i];
        return SKPathEffect.CreateDash(intervals, (float)stroke.DashPhase);
    }

    // The path a call draws. A glyph outline is handed over again, so its path is kept until the
    // device is disposed; any other is made for this call, and handed back as owned to be freed.
    // While recording, a path whose content is drawn a second time is kept from then on, by that
    // content, so the picture holds it at most twice; content drawn once is freed as before.
    private SKPath PathOf(PagePath path, XFillMode fillMode, out SKPath owned)
    {
        ArgumentNullException.ThrowIfNull(path);
        owned = null;
        if (path.IsShared)
        {
            if (!_sharedPaths.TryGetValue(path, out var shared))
                _sharedPaths.Add(path, shared = Build(path));
            return WithFill(shared, fillMode);
        }

        if (_repeatedPaths != null && !_drawnContent.Add(SameContent.Instance.GetHashCode(path)))
        {
            if (!_repeatedPaths.TryGetValue(path, out var repeated))
                _repeatedPaths.Add(path, repeated = Build(path));
            return WithFill(repeated, fillMode);
        }

        owned = Build(path);
        return WithFill(owned, fillMode);
    }

    private static SKPath WithFill(SKPath skPath, XFillMode fillMode)
    {
        skPath.FillType = fillMode == XFillMode.Alternate ? SKPathFillType.EvenOdd : SKPathFillType.Winding;
        return skPath;
    }

    private static SKPath Build(PagePath path)
    {
        using var builder = new SKPathBuilder();
        var points = path.Points;
        var next = 0;
        foreach (var verb in path.Verbs)
        {
            switch (verb)
            {
                case PagePathVerb.MoveTo:
                    builder.MoveTo(Point(points[next++]));
                    break;
                case PagePathVerb.LineTo:
                    builder.LineTo(Point(points[next++]));
                    break;
                case PagePathVerb.CubicTo:
                    builder.CubicTo(Point(points[next]), Point(points[next + 1]), Point(points[next + 2]));
                    next += 3;
                    break;
                case PagePathVerb.Close:
                    builder.Close();
                    break;
            }
        }

        return builder.Detach();
    }

    private static SKPoint Point(XPoint point) => new((float)point.X, (float)point.Y);

    // Two paths are the same when their verbs and the bits of their points are, so that a NaN
    // matches itself and 0 does not match -0.
    private sealed class SameContent : IEqualityComparer<PagePath>
    {
        public static readonly SameContent Instance = new();

        public bool Equals(PagePath x, PagePath y) =>
            ReferenceEquals(x, y)
            || (x != null && y != null
                && MemoryMarshal.AsBytes(x.Verbs).SequenceEqual(MemoryMarshal.AsBytes(y.Verbs))
                && MemoryMarshal.AsBytes(x.Points).SequenceEqual(MemoryMarshal.AsBytes(y.Points)));

        public int GetHashCode(PagePath path)
        {
            var hash = new HashCode();
            hash.Add(path.Verbs.Length);
            foreach (var bits in MemoryMarshal.Cast<XPoint, long>(path.Points))
                hash.Add(bits);
            return hash.ToHashCode();
        }
    }
}
