using System;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Content.Objects;

namespace PdfPinata.Pdf.Rendering;

// The glyphs of Type 3 fonts, which are content streams.
internal sealed partial class ContentInterpreter
{
    /// <summary>
    /// Draws one glyph of a Type 3 font: runs its <c>/CharProcs</c> stream as a form is run, under
    /// <c>/FontMatrix</c> and the text's own placement, with the font's <c>/Resources</c> or, where
    /// it has none, those of the stream showing the text (ISO 32000-1 9.6.5).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A glyph that begins with <c>d1</c> is a shape painted in the text's colour, and the
    /// colour operators in it are passed over, as they are in an uncoloured tiling pattern's
    /// cell: see <see cref="PaintInTheFillColour"/>. One that begins with <c>d0</c>, or with
    /// neither, paints in the colours it sets. The bounding box of <c>d1</c> is not clipped to. It
    /// is a promise about where the glyph paints, made so that a reader may cache it.
    /// </para>
    /// <para>
    /// The glyph paints as its stream says, whichever of filling and stroking the render mode
    /// asks for, as pdf.js draws it. It is not added to the clip: a glyph may paint
    /// images and shadings as well as paths, and has no outline to clip to. So the modes that
    /// clip draw what they would draw without clipping, and mode 7, which only clips, draws
    /// nothing; both are reported.
    /// </para>
    /// </remarks>
    private void DrawType3Glyph(TextObject text, RenderFont font, int code, double x, double y)
    {
        var state = State;

        // The glyph's stream would start with nothing hidden, so the hidden content it is shown
        // from has to be honoured here.
        if (_device.Hidden)
            return;

        if (state.RenderMode >= TextRenderMode.FillClip)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, state.FontName,
                "Type 3 glyphs are not added to the clip. A render mode that only clips draws nothing; the others draw as if they did not clip.");
            if (state.RenderMode == TextRenderMode.Clip)
                return;
        }

        PdfDictionary charProc;
        string glyphName;
        try
        {
            charProc = font.CharProcOf(code, out glyphName);
        }
        catch (FontDataNotReadException ex)
        {
            _sink.Report(PageRenderProblem.LimitReached, state.FontName, ex.Message);
            return;
        }

        if (charProc == null)
        {
            _sink.Report(PageRenderProblem.MissingGlyph, state.FontName, "The font's /CharProcs has no glyph for a code the text shows.");
            return;
        }

        var glyphToDevice = XMatrix.Multiply(XMatrix.Multiply(font.Type3.FontMatrix, TextToUser(text, x, y)), state.Ctm);
        if (!IsFinite(glyphToDevice))
        {
            _sink.Report(PageRenderProblem.InvalidValue, state.FontName,
                "The Type 3 font's /FontMatrix is too large to draw a glyph under. The glyph is not drawn.");
            return;
        }

        var streamName = _sink.Stream + state.FontName + "/" + glyphName;
        if (!_context.Forms.TryEnterGlyph(charProc))
        {
            _sink.Report(PageRenderProblem.LimitReached, state.FontName,
                "A glyph draws itself, or glyphs and forms are nested too deep. It is not drawn again inside itself.");
            return;
        }

        try
        {
            var content = ContentOf(streamName, charProc);
            if (content == null)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, state.FontName,
                    "A glyph's content could not be decoded, and nothing of it is drawn.");
                return;
            }

            // Its bytes and one for the glyph, so that an empty glyph shown a million times is
            // counted as well.
            var cost = content.Length + 1L;
            if (cost > _context.GlyphContentBytesLeft)
            {
                _context.GlyphContentBytesLeft = 0;
                _sink.Report(PageRenderProblem.LimitReached, state.FontName,
                    $"The render has run the {MaximumGlyphContentBytes} bytes of Type 3 glyph content it runs. The glyphs after them are not drawn.");
                return;
            }

            _context.GlyphContentBytesLeft -= cost;
            var resources = _resources.ForForm(font.Type3.Font);
            if (text.Group == null || !TryKeepType3Glyph(text, content, resources, streamName, glyphToDevice))
                RunType3Glyph(content, resources, streamName, glyphToDevice);
        }
        finally
        {
            _context.Forms.Leave(charProc);
        }
    }

    /// <summary>
    /// Runs a glyph into the group its text object keeps. False where it draws more than there is
    /// room for: nothing of it is kept then, those kept before it are drawn, and the caller runs
    /// it again onto the device.
    /// </summary>
    private bool TryKeepType3Glyph(TextObject text, ParsedContent content, ResourceScope resources, string streamName, XMatrix glyphToDevice)
    {
        var recorder = text.Group.Recorder;
        var before = recorder.Position;
        var entered = _context.Forms.Entered;
        _context.GroupDepth++;
        try
        {
            RunType3Glyph(content, resources, streamName, glyphToDevice);
        }
        finally
        {
            _context.GroupDepth--;
        }

        if (!recorder.Overflowed)
            return true;

        recorder.ReturnTo(before);
        _context.Forms.RewindTo(entered);
        EndFullTextGroup(text);
        return false;
    }

    private void RunType3Glyph(ParsedContent content, ResourceScope resources, string streamName, XMatrix glyphToDevice)
    {
        var depth = _states.Depth;
        var colorLock = _colorLock;
        try
        {
            _states.Push();
            State.Ctm = glyphToDevice;
            if (BeginsWithD1(content.Sequence))
                PaintInTheFillColour();
            RunStream(content, resources, streamName, glyphToDevice);
        }
        finally
        {
            _colorLock = colorLock;
            _states.PopTo(depth);
        }
    }

    /// <summary>
    /// Locks the colours for a glyph that is a shape, and makes the text's fill colour its
    /// stroking colour as well. A shape is a mask painted in one colour, so a line it strokes is
    /// that colour too, and so is the whole glyph in a render mode that only strokes: that is how
    /// Ghostscript paints it.
    /// </summary>
    private void PaintInTheFillColour()
    {
        var state = State;
        state.StrokeSpace = state.FillSpace;
        state.StrokeSelection = state.FillSelection;
        state.StrokeColor = state.FillColor;
        state.StrokeAlpha = state.FillAlpha;
        _colorLock ??= new ColorLock(null, state.Intent);
    }

    /// <summary>Whether a glyph's first operator is <c>d1</c>, which makes it a shape painted in the text's colours.</summary>
    private static bool BeginsWithD1(CSequence sequence)
    {
        for (var index = 0; index < sequence.Count; index++)
        {
            if (sequence[index] is COperator op)
                return op.OpCode.OpCodeName == OpCodeName.d1;
        }

        return false;
    }
}
