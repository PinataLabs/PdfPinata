using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Device calls, kept: what a tiling pattern's cell draws, recorded once and drawn wherever a
/// device wants it.
/// </summary>
/// <remarks>
/// Immutable and in balance: every save in it is restored in it. It holds no encoded PDF. Each
/// call is what a <see cref="PageDevice"/> would have been handed, in the coordinates of the
/// shader the picture belongs to.
/// </remarks>
[Experimental("PPEXP001")]
public sealed class PagePicture
{
    private readonly PictureCall[] _calls;

    internal PagePicture(PictureCall[] calls)
    {
        _calls = calls;

        long work = calls.Length;
        var depth = 0;
        var opaque = true;
        foreach (var call in calls)
        {
            opaque &= IsPaintedOpaque(call);
            if (call.Kind != PictureCallKind.Group)
                continue;

            work += call.Content.Work;
            depth = Math.Max(depth, 1 + call.Content.Depth);
            if (call.Group.SoftMask is { } mask)
            {
                work += mask.Group.Work;
                depth = Math.Max(depth, 2 + mask.Group.Depth);
            }
        }

        Work = work;
        Depth = depth;
        IsOpaque = opaque;
    }

    private static bool IsPaintedOpaque(PictureCall call) => call.Kind switch
    {
        <= PictureCallKind.Clip => true,
        PictureCallKind.Group => call.Group.Alpha >= 1 && call.Group.SoftMask == null && call.Content.IsOpaque,
        _ => call.Paint.Alpha >= 1 && call.Image is not { AlphaIsOpacity: true }
             && call.Shader is not PageTiling { Cell.IsOpaque: false }
    };

    /// <summary>
    /// Whether the picture is as opaque as it can be wherever it paints: nothing in it is painted
    /// at an alpha below 1, through a soft mask or from an image whose alpha is opacity. The alpha
    /// of such a picture is its shape (ISO 32000-1 11.3.3). Where this is false the two differ,
    /// which shows only where the picture is drawn as part of a knockout group.
    /// </summary>
    public bool IsOpaque { get; }

    /// <summary>
    /// How many groups a replay has open on the device at once at most: those of the picture, one
    /// inside another, and those a device opens to draw the soft mask of one of them.
    /// </summary>
    internal int Depth { get; }

    /// <summary>
    /// How many calls a replay makes: its own, those of the groups in it, and those of every soft
    /// mask one of them is laid down through, which a device replays in its turn. A device that
    /// composes a group from its content drawn more than once makes more, and bounds that itself.
    /// </summary>
    internal long Work { get; }

    /// <summary>Whether the picture paints nothing.</summary>
    public bool IsEmpty => Array.TrueForAll(_calls,
        call => call.Kind <= PictureCallKind.Clip || (call.Kind == PictureCallKind.Group && call.Content.IsEmpty));

    /// <summary>
    /// Makes every call of the picture on a device, in the order it was recorded, each transform
    /// followed by <paramref name="transform"/>.
    /// </summary>
    /// <param name="device">What to draw onto.</param>
    /// <param name="transform">Maps the picture's coordinates to the device's.</param>
    /// <returns>
    /// False where the picture paints with a shader the device answered false to, or holds a
    /// group the device would not compose as it is. A shader is drawn in one colour. A group is
    /// offered whole, through <see cref="PageDevice.TryDrawGroup"/>, and where the device answers
    /// false it is begun as it is, then without knockout, and then isolated, and where the device
    /// begins none of them its content is drawn straight onto what is under it.
    /// </returns>
    /// <remarks>
    /// The device has been restored as often as it was saved when this returns, and every group
    /// begun on it ended, whatever it threw.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is null.</exception>
    public bool Replay(PageDevice device, XMatrix transform)
    {
        ArgumentNullException.ThrowIfNull(device);

        var complete = true;
        var saves = 0;
        try
        {
            foreach (var call in _calls)
            {
                var placed = XMatrix.Multiply(call.Transform, transform);
                switch (call.Kind)
                {
                    case PictureCallKind.Save:
                        device.Save();
                        saves++;
                        break;

                    case PictureCallKind.Restore:
                        saves--;
                        device.Restore();
                        break;

                    case PictureCallKind.Clip:
                        device.Clip(call.Path, placed, call.FillMode);
                        break;

                    case PictureCallKind.Group:
                        var lost = call.Group.Under(transform).Draw(device, call.Content, placed, out var whole);
                        complete &= whole && lost == GroupLoss.None;
                        break;

                    default:
                        complete &= Paint(device, call, placed, transform);
                        break;
                }
            }
        }
        finally
        {
            while (saves-- > 0)
                device.Restore();
        }

        if (!complete)
            device.NoteIncompleteReplay();
        return complete;
    }

    private static bool Paint(PageDevice device, PictureCall call, XMatrix placed, XMatrix transform)
    {
        var shader = call.Shader;
        var drawn = true;
        if (shader != null)
        {
            var paint = new PageShaderPaint(shader, XMatrix.Multiply(call.ShaderTransform, transform), call.Paint.Alpha);
            drawn = call.Kind switch
            {
                PictureCallKind.Fill => device.TryFill(call.Path, placed, call.FillMode, paint),
                PictureCallKind.Stroke => device.TryStroke(call.Path, placed, call.Stroke, paint),
                _ => device.TryDrawStencil(call.Image, placed, paint)
            };

            if (drawn || shader.Fallback == null)
                return drawn;
        }

        var solid = shader == null ? call.Paint : shader.Fallback.Value.WithAlpha(call.Paint.Alpha);
        switch (call.Kind)
        {
            case PictureCallKind.Fill:
                device.Fill(call.Path, placed, call.FillMode, solid);
                break;

            case PictureCallKind.Stroke:
                device.Stroke(call.Path, placed, call.Stroke, solid);
                break;

            default:
                device.DrawImage(call.Image, placed, solid);
                break;
        }

        return drawn;
    }

    /// <summary>
    /// The colour the picture is on the whole: the mean of what it paints with, each call counted
    /// once, or null where it paints nothing.
    /// </summary>
    internal PagePaint? MeanColor
    {
        get
        {
            double red = 0, green = 0, blue = 0;
            var count = 0;
            AddColors(ref red, ref green, ref blue, ref count);
            return count == 0 ? null : new PagePaint(red / count, green / count, blue / count);
        }
    }

    private void AddColors(ref double red, ref double green, ref double blue, ref int count)
    {
        foreach (var call in _calls)
        {
            if (call.Kind == PictureCallKind.Group)
                call.Content.AddColors(ref red, ref green, ref blue, ref count);
            if (call.Kind <= PictureCallKind.Group)
                continue;

            var color = call.Shader == null ? call.Paint : call.Shader.Fallback;
            if (color == null)
                continue;

            red += color.Value.Red;
            green += color.Value.Green;
            blue += color.Value.Blue;
            count++;
        }
    }
}

internal enum PictureCallKind : byte
{
    Save,
    Restore,
    Clip,

    /// <summary>A transparency group, with what it draws as a picture of its own.</summary>
    Group,
    Fill,
    Stroke,
    Image
}

/// <summary>One call of a <see cref="PagePicture"/>, with what the device was handed.</summary>
internal sealed class PictureCall(PictureCallKind kind)
{
    internal PictureCallKind Kind { get; } = kind;
    internal PagePath Path { get; init; }
    internal PageImage Image { get; init; }
    internal XMatrix Transform { get; init; } = XMatrix.Identity;
    internal XFillMode FillMode { get; init; }
    internal PageStroke Stroke { get; init; }

    /// <summary>The colour, or for a shader only the alpha.</summary>
    internal PagePaint Paint { get; init; }

    /// <summary>Null where <see cref="Paint"/> is all there is.</summary>
    internal PageShader Shader { get; init; }

    internal XMatrix ShaderTransform { get; init; }

    /// <summary>Null but for a <see cref="PictureCallKind.Group"/>.</summary>
    internal PageGroup Group { get; init; }

    /// <summary>
    /// What a <see cref="PictureCallKind.Group"/> draws, in coordinates <see cref="Transform"/>
    /// maps to the picture's. Null for any other call.
    /// </summary>
    internal PagePicture Content { get; init; }
}

/// <summary>
/// A device that draws nothing and keeps every call it is given as a <see cref="PagePicture"/>.
/// </summary>
/// <remarks>
/// It answers true to every shader and every group, so what it records is what the content asked for and not what
/// some device could draw. <see cref="PagePicture.Replay"/> settles that against the device it is
/// replayed on.
/// </remarks>
internal sealed class PictureRecorder : PageDevice
{
    /// <summary>
    /// The most calls one picture keeps. Past it the rest of the content is not recorded, but for
    /// the restores and group ends that keep the picture in balance.
    /// </summary>
    internal const int MaximumCalls = 1 << 16;

    /// <summary>
    /// The most calls kept of a transparency group that is recorded to be composed whole. One that
    /// draws more is composed as it is drawn.
    /// </summary>
    internal const int MaximumGroupCalls = 1 << 18;

    private static readonly PictureCall SaveCall = new(PictureCallKind.Save);
    private static readonly PictureCall RestoreCall = new(PictureCallKind.Restore);

    private readonly Stack<(List<PictureCall> Outer, PageGroup Group)> _groups = new();
    private readonly PageDevice _decoder;
    private readonly long _capacity;
    private List<PictureCall> _calls = [];
    private long _count;
    private int _unrecordedSaves;
    private int _unrecordedGroups;

    /// <param name="decoder">The device asked to decode what this one is asked to, and whether it proofs grays, or null for none.</param>
    /// <param name="capacity">The most calls the picture keeps, those of the groups in it counted.</param>
    internal PictureRecorder(PageDevice decoder = null, int capacity = MaximumCalls)
    {
        _decoder = decoder;
        _capacity = capacity;
    }

    /// <summary>Whether content was left out because the picture was full.</summary>
    internal bool Overflowed { get; private set; }

    /// <summary>How many more calls are kept.</summary>
    internal long Room => _capacity - _count;

    /// <summary>
    /// Where the picture has got to, for <see cref="ReturnTo"/>. Taken where every group begun has
    /// been ended.
    /// </summary>
    internal (int Calls, long Count) Position => (_calls.Count, _count);

    /// <summary>
    /// Drops every call kept since <paramref name="position"/> was taken, each save and group
    /// among which has been ended.
    /// </summary>
    internal void ReturnTo((int Calls, long Count) position)
    {
        _calls.RemoveRange(position.Calls, _calls.Count - position.Calls);
        _count = position.Count;
        Overflowed = false;
    }

    /// <summary>The picture. Every group begun has been ended.</summary>
    internal PagePicture ToPicture() => new(_calls.ToArray());

    public override void Save()
    {
        if (IsFull())
            _unrecordedSaves++;
        else
            Add(SaveCall);
    }

    public override void Restore()
    {
        if (_unrecordedSaves > 0)
            _unrecordedSaves--;
        else
            _calls.Add(RestoreCall);
    }

    // What a group draws is kept as a picture of its own, so that a device can draw it more
    // than once to compose it.
    public override bool TryBeginGroup(PageGroup group)
    {
        if (IsFull())
        {
            _unrecordedGroups++;
        }
        else
        {
            _count++;
            _groups.Push((_calls, group));
            _calls = [];
        }

        return true;
    }

    public override void EndGroup()
    {
        if (_unrecordedGroups > 0)
        {
            _unrecordedGroups--;
            return;
        }

        var content = ToPicture();
        (_calls, var group) = _groups.Pop();
        _calls.Add(new PictureCall(PictureCallKind.Group) { Group = group, Content = content });
    }

    public override bool TryDrawGroup(PageGroup group, PagePicture content, XMatrix transform)
    {
        if (_count + content.Work >= _capacity)
        {
            Overflowed = true;
            return true;
        }

        _count += content.Work;
        return Add(new PictureCall(PictureCallKind.Group) { Group = group, Content = content, Transform = transform });
    }

    public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
    {
        if (!IsFull())
            Add(new PictureCall(PictureCallKind.Clip) { Path = path, Transform = transform, FillMode = fillMode });
    }

    public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint) =>
        Add(new PictureCall(PictureCallKind.Fill) { Path = path, Transform = transform, FillMode = fillMode, Paint = paint });

    public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint) =>
        Add(new PictureCall(PictureCallKind.Stroke) { Path = path, Transform = transform, Stroke = stroke, Paint = paint });

    public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint) =>
        Add(new PictureCall(PictureCallKind.Image) { Image = image, Transform = transform, Paint = paint });

    public override bool ProofsGrays => _decoder is { ProofsGrays: true };

    public override PageImage DecodeImage(PageImageCodec codec, ReadOnlyMemory<byte> data) =>
        _decoder?.DecodeImage(codec, data);

    public override PageImageComponents DecodeComponents(PageImageCodec codec, ReadOnlyMemory<byte> data) =>
        _decoder?.DecodeComponents(codec, data);

    public override bool TryFill(PagePath path, XMatrix transform, XFillMode fillMode, PageShaderPaint paint) =>
        Add(new PictureCall(PictureCallKind.Fill)
        {
            Path = path, Transform = transform, FillMode = fillMode, Paint = AlphaOf(paint), Shader = paint.Shader,
            ShaderTransform = paint.Transform
        });

    public override bool TryStroke(PagePath path, XMatrix transform, PageStroke stroke, PageShaderPaint paint) =>
        Add(new PictureCall(PictureCallKind.Stroke)
        {
            Path = path, Transform = transform, Stroke = stroke, Paint = AlphaOf(paint), Shader = paint.Shader,
            ShaderTransform = paint.Transform
        });

    public override bool TryDrawStencil(PageImage mask, XMatrix transform, PageShaderPaint paint) =>
        Add(new PictureCall(PictureCallKind.Image)
        {
            Image = mask, Transform = transform, Paint = AlphaOf(paint), Shader = paint.Shader,
            ShaderTransform = paint.Transform
        });

    private static PagePaint AlphaOf(PageShaderPaint paint) => new(0, 0, 0, paint.Alpha);

    private bool Add(PictureCall call)
    {
        if (!IsFull())
        {
            _count++;
            _calls.Add(call);
        }

        return true;
    }

    private bool IsFull()
    {
        if (_count < _capacity)
            return false;

        Overflowed = true;
        return true;
    }
}
