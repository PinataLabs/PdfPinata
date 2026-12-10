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
    /// cell: see <see cref="PaintShapeInOneColour"/>. One that begins with <c>d0</c>, or with
    /// neither, paints in the colours it sets. The bounding box of <c>d1</c> is not clipped to. It
    /// is a promise about where the glyph paints, made so that a reader may cache it, and
    /// producers write it as zeros.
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

        var depth = _states.Depth;
        var colorsLocked = _colorsLocked;
        try
        {
            var content = ContentOf(streamName, charProc);
            if (content == null)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, streamName, "The glyph's content could not be decoded, and nothing of it is drawn.");
                return;
            }

            // Its operators and one for the glyph, so that a glyph of none shown a million times
            // is counted as well.
            var cost = content.Sequence.Count + 1L;
            if (cost > _context.GlyphOperatorsLeft)
            {
                _context.GlyphOperatorsLeft = 0;
                _sink.Report(PageRenderProblem.LimitReached, state.FontName,
                    $"The render has run the {MaximumGlyphOperators} operators of Type 3 glyphs it runs. The glyphs after them are not drawn.");
                return;
            }

            _context.GlyphOperatorsLeft -= cost;
            _states.Push();
            State.Ctm = glyphToDevice;
            if (BeginsWithD1(content.Sequence))
                PaintShapeInOneColour();
            RunStream(content, _resources.ForForm(font.Type3.Font), streamName, glyphToDevice);
        }
        finally
        {
            _colorsLocked = colorsLocked;
            _states.PopTo(depth);
            _context.Forms.Leave(charProc);
        }
    }

    /// <summary>
    /// Locks the colours for a glyph that is a shape, and makes the one it is painted in its
    /// stroking colour as well as its filling colour: the text's fill colour where the render mode
    /// fills, and its stroke colour where it only strokes. A shape is a mask painted in one
    /// colour, so a line it strokes is that colour too, as Ghostscript paints it.
    /// </summary>
    private void PaintShapeInOneColour()
    {
        var state = State;
        if (state.RenderMode is TextRenderMode.Stroke or TextRenderMode.StrokeClip)
        {
            state.FillSpace = state.StrokeSpace;
            state.FillColor = state.StrokeColor;
            state.FillAlpha = state.StrokeAlpha;
        }
        else
        {
            state.StrokeSpace = state.FillSpace;
            state.StrokeColor = state.FillColor;
            state.StrokeAlpha = state.FillAlpha;
        }

        _colorsLocked = true;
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
