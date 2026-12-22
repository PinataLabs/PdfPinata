using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Internal;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The caller's device as the interpreter calls it: whatever the device throws is recorded
/// against the operator being drawn and goes no further, and a <see cref="Restore"/> reaches the
/// device only where the <see cref="Save"/> it matches did.
/// </summary>
/// <remarks>
/// Every call the interpreter makes to a device goes through this, by way of
/// <see cref="PaintRouter"/>, so that there is one place a device's exception is caught rather
/// than a guard to remember at each call. A page is drawn but
/// for what the device could not draw, as it is drawn but for what the file got wrong. Being out
/// of memory is passed on, as it is everywhere.
/// </remarks>
internal sealed class GuardedDevice : PageDevice
{
    private PageDevice _device;
    private readonly DiagnosticSink _sink;

    /// <summary>For each save the interpreter made, whether the device made it.</summary>
    private readonly Stack<bool> _saved = new();

    internal GuardedDevice(PageDevice device, DiagnosticSink sink)
    {
        _device = device;
        _sink = sink;
    }

    /// <summary>
    /// Sends every call to another device from here on, and answers the one they went to, which
    /// the caller puts back the same way. A group that is composed whole is recorded through this.
    /// </summary>
    /// <remarks>
    /// A device that records in this one's place and is asked to decode asks <see cref="Target"/>
    /// as it was before, and never this guard, which would only ask the recorder again.
    /// </remarks>
    internal PageDevice Redirect(PageDevice device)
    {
        var before = _device;
        _device = device;
        return before;
    }

    /// <summary>The device every call goes to now.</summary>
    internal PageDevice Target => _device;

    /// <summary>
    /// Whether the content being drawn is in optional content that is switched off. Nothing is
    /// painted while it is, but a clip still reaches the device and the interpreter keeps its
    /// graphics state, because ISO 32000-1 8.11.3.2 has hidden content change the state as
    /// visible content does.
    /// </summary>
    internal bool Hidden { get; set; }

    public override void Save()
    {
        var saved = false;
        try
        {
            _device.Save();
            saved = true;
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }

        _saved.Push(saved);
    }

    public override void Restore()
    {
        // A save the device threw at left it nothing to restore.
        if (_saved.Count == 0 || !_saved.Pop())
            return;

        try
        {
            _device.Restore();
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }
    }

    public override void Clip(PagePath path, XMatrix transform, XFillMode fillMode)
    {
        try
        {
            _device.Clip(path, transform, fillMode);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }
    }

    public override void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint)
    {
        if (Hidden)
            return;

        try
        {
            _device.Fill(path, transform, fillMode, paint);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }
    }

    public override void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint)
    {
        if (Hidden)
            return;

        try
        {
            _device.Stroke(path, transform, stroke, paint);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }
    }

    public override void DrawImage(PageImage image, XMatrix transform, PagePaint paint)
    {
        if (Hidden)
            return;

        try
        {
            _device.DrawImage(image, transform, paint);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }
    }

    public override PageImage DecodeImage(PageImageCodec codec, ReadOnlyMemory<byte> data)
    {
        try
        {
            return _device.DecodeImage(codec, data);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return null;
        }
    }

    public override PageImageComponents DecodeComponents(PageImageCodec codec, ReadOnlyMemory<byte> data)
    {
        try
        {
            return _device.DecodeComponents(codec, data);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return null;
        }
    }

    // A shader call that throws has begun to draw, so it answers true: nothing is drawn a second
    // time in a fallback colour.
    public override bool TryFill(PagePath path, XMatrix transform, XFillMode fillMode, PageShaderPaint paint)
    {
        var incomplete = _device.IncompleteReplays;
        try
        {
            return _device.TryFill(path, transform, fillMode, paint);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return true;
        }
        finally
        {
            ReportIncompleteReplays(incomplete);
        }
    }

    public override bool TryStroke(PagePath path, XMatrix transform, PageStroke stroke, PageShaderPaint paint)
    {
        var incomplete = _device.IncompleteReplays;
        try
        {
            return _device.TryStroke(path, transform, stroke, paint);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return true;
        }
        finally
        {
            ReportIncompleteReplays(incomplete);
        }
    }

    public override bool TryDrawStencil(PageImage mask, XMatrix transform, PageShaderPaint paint)
    {
        var incomplete = _device.IncompleteReplays;
        try
        {
            return _device.TryDrawStencil(mask, transform, paint);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return true;
        }
        finally
        {
            ReportIncompleteReplays(incomplete);
        }
    }

    public override bool TryBeginGroup(PageGroup group)
    {
        try
        {
            return _device.TryBeginGroup(group);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return false;
        }
    }

    public override bool ProofsGrays
    {
        get
        {
            try
            {
                return _device.ProofsGrays;
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                Report(ex);
                return false;
            }
        }
    }

    public override void EndGroup()
    {
        var incomplete = _device.IncompleteReplays;
        try
        {
            _device.EndGroup();
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
        }
        finally
        {
            ReportIncompleteReplays(incomplete);
        }
    }

    // A group that throws has begun to draw, so it answers true: its content is not drawn again.
    public override bool TryDrawGroup(PageGroup group, PagePicture content, XMatrix transform)
    {
        var incomplete = _device.IncompleteReplays;
        try
        {
            return _device.TryDrawGroup(group, content, transform);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Report(ex);
            return true;
        }
        finally
        {
            ReportIncompleteReplays(incomplete);
        }
    }

    // A pattern's cell or a soft mask is replayed inside the call that draws through it, and the
    // call's own answer says nothing of what the replay left out.
    private void ReportIncompleteReplays(int before)
    {
        if (_device.IncompleteReplays != before)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/Group",
                "A pattern's cell, a soft mask or a group holds a group the device composed plainer than it asks, or a shader it drew in one colour.");
        }
    }

    private void Report(Exception ex) =>
        _sink.Report(PageRenderProblem.OperatorFailed, _sink.Operator ?? _sink.Stream, ex.Message);
}
