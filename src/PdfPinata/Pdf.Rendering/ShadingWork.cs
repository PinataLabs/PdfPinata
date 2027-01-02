using System;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// How much work one render may spend reading shadings: evaluating their functions, making
/// their triangles and decoding the streams of both, counted across every shading of the page,
/// however often each is read. The tint transforms of Separation and DeviceN colour are
/// evaluated against one of their own, <see cref="RenderContext.TintWork"/>, so that neither can
/// spend what the other is drawn with.
/// </summary>
/// <remarks>
/// A limit on one shading does not bound a page, which may hold a thousand shadings that each
/// stay inside it, or paint one shading a thousand times that is read each time. The two
/// budgets stop different things. Once the work is spent, a shading being read is not drawn,
/// and none is read after it. Once the bytes are spent, no stream is decoded, so a function or
/// a mesh not yet read is not drawn; a shading that decodes nothing, or whose function was read
/// already, still is.
/// </remarks>
internal sealed class ShadingWork
{
    /// <summary>
    /// The work one render spends: about a second of calculator programs, or two million
    /// triangles. Far past a real page, whose functions are a few steps each.
    /// </summary>
    internal const long Maximum = 1L << 27;

    /// <summary>What a triangle of a mesh costs, against a step of a function.</summary>
    internal const int TriangleCost = 64;

    /// <summary>
    /// What a stop of a gradient costs. A render keeps its gradients, and a device may keep a table
    /// of a gradient's colours several times as long as its stops, so this bounds what both hold.
    /// </summary>
    internal const int StopCost = 256;

    /// <summary>What a place a function may jump at costs to look at, and again to keep.</summary>
    internal const int BreakpointCost = 16;

    /// <summary>
    /// The bytes one render decodes from the streams of functions and meshes, as much as it
    /// inflates of a page's content. Every sample table a render keeps was decoded against it,
    /// so it bounds what the render holds too: eight of the largest tables a function may have.
    /// </summary>
    internal const long MaximumBytes = 128L << 20;

    private long _left = Maximum;
    private long _bytesLeft = MaximumBytes;

    /// <summary>Whether the render has done all the work it may: no colour or triangle is made after it.</summary>
    internal bool IsSpent => _left < 0;

    /// <summary>Whether the render has decoded all it may: no stream is decoded after it.</summary>
    internal bool HasDecodedAll => _bytesLeft < 0;

    internal void Spend(long work) => _left -= work;

    /// <summary>
    /// A function's or a mesh's stream, with its filters undone as far as
    /// <paramref name="most"/> bytes, which are charged to the render.
    /// </summary>
    /// <returns>
    /// At most <paramref name="most"/> bytes, or null where the stream cannot be decoded or
    /// where the render has decoded all it may, which <paramref name="refused"/> then says.
    /// </returns>
    internal byte[] Decode(PdfDictionary stream, long most, out bool refused)
    {
        refused = HasDecodedAll;
        if (refused)
            return null;

        var limit = Math.Min(most, _bytesLeft);
        var read = PdfContentStreams.TryGetContent(stream, limit, tolerateDamage: false, out var content, out var truncated, out _, out var charge);
        _bytesLeft -= charge;
        if (!read)
            return null;

        // A stream with no filter is the file's own bytes, which are not cut by the decode.
        if (content.Length > limit)
        {
            truncated = true;
            Array.Resize(ref content, (int)limit);
        }

        // Cut short by what the render had left, not by what the stream may be.
        if (truncated && limit < most)
        {
            _bytesLeft = -1;
            refused = true;
            return null;
        }

        return content;
    }
}
