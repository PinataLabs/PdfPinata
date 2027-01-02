using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Content.Objects;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What a text object keeps between <c>BT</c> and <c>ET</c>: the two matrices, which are not
/// part of the graphics state and so are not saved by <c>q</c>, and the glyphs shown in a clip
/// mode.
/// </summary>
internal sealed class TextObject
{
    internal XMatrix TextMatrix = XMatrix.Identity;
    internal XMatrix LineMatrix = XMatrix.Identity;

    /// <summary>
    /// The outlines of the glyphs shown in a render mode that clips, in device space, or null
    /// until one is. The clip is narrowed to them all together when the text object ends.
    /// </summary>
    internal PagePathBuilder Clip;

    /// <summary>The points of the glyph outlines in <see cref="Clip"/>.</summary>
    internal long ClipPoints;

    /// <summary>
    /// The glyphs shown since one was painted at an alpha or in a blend mode, kept to be drawn
    /// as one knockout group, or null while none is kept.
    /// </summary>
    internal KeptObjects Group;

    /// <summary>Whether the text object has shown more glyphs than are kept, and keeps no more.</summary>
    internal bool GroupIsFull;

    /// <summary>
    /// Where the glyphs the text object painted while text knocks out, and kept none, lie. Those
    /// kept after them do not replace them.
    /// </summary>
    internal DeviceArea Painted = new();

    /// <summary>
    /// The most points of glyph outline one text object clips to, about 64 MB. Each glyph shown
    /// in a clip mode is copied into the clip, so a few bytes of text showing one glyph of 65,536
    /// points tens of thousands of times would otherwise be billions of points.
    /// </summary>
    internal const long MaximumClipPoints = 1 << 22;
}

/// <summary>
/// Objects that knock one another out, which are the glyphs of a text object (<c>/TK</c>,
/// ISO 32000-1 11.7.4.2) or the fill and the stroke of one operator (11.7.4.4): what they draw,
/// kept as a picture, and where each of them lies.
/// </summary>
/// <remarks>
/// Glyphs replace one another only where they overlap, so a text object none of whose glyphs
/// can share a pixel with another is drawn as it comes, which is most of them.
/// </remarks>
internal sealed class KeptObjects(PictureRecorder recorder, PageDevice live)
{
    /// <summary>
    /// How many objects are compared with one another to see whether any two overlap. Past it
    /// they are taken to.
    /// </summary>
    internal const int MaximumCompared = 1024;

    /// <summary>
    /// How many objects one text object keeps: each is a paint call, at most five calls of the
    /// picture, which keeps <see cref="PictureRecorder.MaximumGroupCalls"/>. A glyph of a Type 3
    /// font may be any number of calls, so those are held to what the picture keeps instead.
    /// </summary>
    internal const int MaximumObjects = PictureRecorder.MaximumGroupCalls / 8;

    private const int CallsOfAnObject = 5;

    // A glyph is filled, stroked where its bold is simulated, and stroked by its render mode.
    private const int ObjectsOfAGlyph = 3;

    private readonly List<XRect> _drawn = [];
    private DeviceArea _area = new();

    internal PictureRecorder Recorder { get; } = recorder;

    /// <summary>The device the calls went to before they were kept.</summary>
    internal PageDevice Live { get; } = live;

    /// <summary>What <see cref="PaintRouter.InKnockout"/> was before the glyphs were kept.</summary>
    internal bool WasInKnockout { get; init; }

    /// <summary>Whether the text object was itself drawn as an object of a knockout group.</summary>
    internal bool WasAnObject { get; init; }

    /// <summary>
    /// The glyphs that were followed before these, or null: those of the text object that shows
    /// the Type 3 glyph this text object is part of.
    /// </summary>
    internal KeptObjects WasFollowed { get; init; }

    /// <summary>Whether another glyph may be more than is kept.</summary>
    internal bool IsFull => Count >= MaximumObjects || Recorder.Room < ObjectsOfAGlyph * CallsOfAnObject;

    /// <summary>How many objects were painted.</summary>
    internal int Count { get; private set; }

    /// <summary>Whether two of the objects painted may share a pixel.</summary>
    internal bool Overlaps { get; private set; }

    /// <summary>Whether any object was painted in a blend mode, which blends with what is under the text.</summary>
    internal bool Blends { get; set; }

    /// <summary>Where the glyphs the text object painted before these were kept lie.</summary>
    internal DeviceArea Earlier { get; init; } = new();

    /// <summary>
    /// Whether an object may lie over a glyph painted before these were kept, which it ought to
    /// replace and cannot.
    /// </summary>
    internal bool OverlapsEarlier { get; private set; }

    /// <summary>A rectangle of device space every object lies in, or null where one of them has none.</summary>
    internal XRect? Bounds => _area.Bounds;

    /// <summary>
    /// Notes one more object, by the rectangle of device space it lies in and whether it is
    /// painted in a blend mode.
    /// </summary>
    internal void Add(XRect? drawn, bool blends)
    {
        Count++;
        Blends |= blends;
        OverlapsEarlier |= Earlier.Overlaps(drawn);
        _area.Add(drawn);
        if (drawn is not { } bounds)
        {
            Overlaps = true;
            return;
        }

        if (Overlaps)
            return;

        if (_drawn.Count >= MaximumCompared)
        {
            Overlaps = true;
            return;
        }

        foreach (var other in _drawn)
        {
            if (bounds.Left < other.Right && other.Left < bounds.Right && bounds.Top < other.Bottom && other.Top < bounds.Bottom)
            {
                Overlaps = true;
                return;
            }
        }

        _drawn.Add(bounds);
    }
}

/// <summary>A rectangle of device space that grows to hold each rectangle added to it.</summary>
internal struct DeviceArea()
{
    private double _left = double.PositiveInfinity, _top = double.PositiveInfinity;
    private double _right = double.NegativeInfinity, _bottom = double.NegativeInfinity;
    private bool _isUnbounded;

    private readonly bool IsEmpty => !_isUnbounded && _left > _right;

    /// <summary>The rectangle, or null where nothing was added or one of them was no rectangle.</summary>
    internal readonly XRect? Bounds =>
        _isUnbounded || IsEmpty ? null : new XRect(_left, _top, _right - _left, _bottom - _top);

    /// <summary>Adds a rectangle, or null for one that is not known, which may be anywhere.</summary>
    internal void Add(XRect? rect)
    {
        if (rect is not { } known)
        {
            _isUnbounded = true;
            return;
        }

        _left = Math.Min(_left, known.Left);
        _top = Math.Min(_top, known.Top);
        _right = Math.Max(_right, known.Right);
        _bottom = Math.Max(_bottom, known.Bottom);
    }

    /// <summary>Whether a rectangle, or one that is not known, may share a pixel with the area.</summary>
    internal readonly bool Overlaps(XRect? rect) =>
        !IsEmpty && (_isUnbounded || rect is not { } known
                     || (known.Left < _right && _left < known.Right && known.Top < _bottom && _top < known.Bottom));
}

// Text state, text positioning and text showing.
internal sealed partial class ContentInterpreter
{
    // The line state last taken to a glyph's space, so that a run of glyphs set at one size
    // shares one.
    private PageStroke _glyphStrokeOf;
    private PageStroke _glyphStroke;
    private double _glyphStrokeScale;

    // How far the operator being shown has moved the pen, and for an observer the codes it showed.
    private double _shownAdvance;
    private List<int> _shownCodes;

    /// <summary><c>BT</c>.</summary>
    private void BeginText()
    {
        if (_text != null)
        {
            _sink.Report(PageRenderProblem.OperatorOutOfPlace, "BT", "A text object is begun inside another.");
            EndText();
        }

        _text = new TextObject();
    }

    /// <summary><c>ET</c>.</summary>
    private void EndTextObject()
    {
        if (_text == null)
            _sink.Report(PageRenderProblem.OperatorOutOfPlace, "ET", "A text object is ended where none is begun.");
        else
            EndText();
    }

    /// <summary>
    /// Ends the text object, narrowing the clip to the glyphs it showed in a render mode that
    /// clips.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The clip is narrowed only where at least one glyph had an outline. A text object that set
    /// a clip mode and showed nothing, or whose font has no glyphs this version can draw, would
    /// otherwise clip away everything that follows it, and a font that cannot be drawn must not
    /// cost the rest of the page.
    /// </para>
    /// <para>
    /// The glyphs are one path, clipped by nonzero winding, which is the union of them where
    /// their contours wind the same way, as the outlines of one font do.
    /// </para>
    /// </remarks>
    private void EndText()
    {
        EndTextGroup(_text);
        var clip = _text.Clip?.ToPath();
        _text = null;
        if (clip is { IsEmpty: false })
            _device.Clip(clip, XMatrix.Identity, XFillMode.Winding);
    }

    /// <summary>
    /// The text object in force. Text positioned or shown outside one is reported and set in one
    /// begun for it, which is what viewers do with it.
    /// </summary>
    private TextObject TextFor(COperator op)
    {
        if (_text == null)
        {
            _sink.Report(PageRenderProblem.OperatorOutOfPlace, op.Name, "Text is positioned or shown outside a text object.");
            _text = new TextObject();
        }

        return _text;
    }

    /// <summary><c>Tf</c>.</summary>
    private void SetFont(COperator op)
    {
        var name = Operands.NameFromEnd(op, 1);
        if (name == null || !Operands.TryNumber(op, out var size))
        {
            WrongOperands(op);
            return;
        }

        State.FontName = name;
        State.FontSize = size;
        var font = _resources.Lookup("/Font", name);
        if (font == null)
        {
            State.Font = null;
            _sink.Report(PageRenderProblem.MissingResource, name, "The resources hold no font of that name. Text set in it is not drawn.");
            return;
        }

        State.Font = _fonts.For(font, _glyphSources);
    }

    /// <summary><c>Tc</c>, <c>Tw</c>, <c>Tz</c>, <c>TL</c> and <c>Ts</c>: one number each.</summary>
    private void SetTextState(COperator op)
    {
        if (!ReadNumber(op, out var value))
            return;

        switch (op.OpCode.OpCodeName)
        {
            case OpCodeName.Tc: State.CharacterSpacing = value; break;
            case OpCodeName.Tw: State.WordSpacing = value; break;
            case OpCodeName.Tz: State.HorizontalScaling = value / 100; break;
            case OpCodeName.TL: State.Leading = value; break;
            default: State.Rise = value; break;
        }
    }

    /// <summary><c>Tr</c>.</summary>
    private void SetRenderMode(COperator op)
    {
        if (!ReadNumber(op, out var mode))
            return;

        // A mode is one of eight whole numbers, so a real that is not exactly one of them is none.
        if (mode is 0 or 1 or 2 or 3 or 4 or 5 or 6 or 7)
            State.RenderMode = (TextRenderMode)(int)mode;
        else
            Invalid("Tr", "A text render mode is a whole number from 0 to 7.");
    }

    /// <summary><c>Td</c> and <c>TD</c>.</summary>
    private void MoveText(COperator op, bool setLeading)
    {
        Span<double> t = stackalloc double[2];
        if (!Read(op, t))
            return;

        if (setLeading)
            State.Leading = -t[1];
        MoveLine(TextFor(op), t[0], t[1]);
    }

    /// <summary><c>T*</c>, and the move to the next line that <c>'</c> and <c>"</c> begin with.</summary>
    private void NextLine(COperator op) => MoveLine(TextFor(op), 0, -State.Leading);

    private static void MoveLine(TextObject text, double x, double y) =>
        text.TextMatrix = text.LineMatrix = XMatrix.Multiply(new XMatrix(1, 0, 0, 1, x, y), text.LineMatrix);

    /// <summary><c>Tm</c>.</summary>
    private void SetTextMatrix(COperator op)
    {
        Span<double> m = stackalloc double[6];
        if (!Read(op, m))
            return;

        var text = TextFor(op);
        text.TextMatrix = text.LineMatrix = new XMatrix(m[0], m[1], m[2], m[3], m[4], m[5]);
    }

    /// <summary><c>"</c>: word spacing, character spacing, then as <c>'</c>.</summary>
    private void SetSpacingAndShowText(COperator op)
    {
        Span<double> spacing = stackalloc double[2];
        if (Operands.FromEnd(op, 0) is not CString || !Operands.TryNumbers(op, spacing, 1))
        {
            WrongOperands(op);
            return;
        }

        State.WordSpacing = spacing[0];
        State.CharacterSpacing = spacing[1];
        NextLine(op);
        ShowText(op);
    }

    /// <summary>
    /// <c>Tj</c>, <c>TJ</c> and the showing half of <c>'</c> and <c>"</c>: sets the last operand,
    /// which is a string, or an array of strings and of the adjustments between them.
    /// </summary>
    private void ShowText(COperator op)
    {
        var shown = Operands.FromEnd(op, 0);
        if (shown is not CString && shown is not CArray)
        {
            WrongOperands(op);
            return;
        }

        var text = TextFor(op);
        var font = State.Font;
        if (font == null)
        {
            // A font the resources do not hold was reported when it was selected. Without its
            // widths there is nothing to place the text by, nor what follows it on the line.
            if (State.FontName == null)
                _sink.Report(PageRenderProblem.OperatorOutOfPlace, op.Name, "Text is shown before any font is selected.");
            return;
        }

        if (font.EncodingNote != null)
            _sink.Report(PageRenderProblem.UnsupportedFeature, State.FontName, font.EncodingNote);

        // Invisible text asks for no outlines, so a font that has none is no loss to it: the
        // text under a scanned page is drawn this way, and is no problem to report.
        if (!font.HasGlyphs && State.RenderMode != TextRenderMode.Invisible)
            _sink.Report(PageRenderProblem.UnsupportedFont, State.FontName, font.UnsupportedReason);

        var start = text.TextMatrix;
        _shownAdvance = 0;
        _shownCodes?.Clear();
        KeepTextGroup(text, font);
        ShowStrings(text, font, shown);

        if (_observer != null)
        {
            var state = State;
            _observer.ShowText(new ShownText(font, state.FontName, state.FontSize, state.Rise, state.RenderMode,
                XMatrix.Multiply(start, state.Ctm), _shownAdvance, _shownCodes));
        }
    }

    /// <summary>
    /// The operators that end what a text object keeps to knock out: those that save or restore
    /// the device, or draw something that is no glyph of it. A text object's own end does too.
    /// </summary>
    private static bool EndsTextGroup(OpCodeName name) => name is OpCodeName.q or OpCodeName.Q
        or OpCodeName.f or OpCodeName.F or OpCodeName.fx or OpCodeName.B or OpCodeName.Bx or OpCodeName.b or OpCodeName.bx
        or OpCodeName.S or OpCodeName.s or OpCodeName.n or OpCodeName.Do or OpCodeName.BI or OpCodeName.sh;

    /// <summary>
    /// Begins keeping the glyphs a text object shows, from the first that is painted at an alpha
    /// or in a blend mode while text knocks out, so that they can be drawn as one knockout group
    /// when the text object ends.
    /// </summary>
    /// <remarks>
    /// Each thing a glyph of a Type 3 font paints is an object of that group, so that it replaces
    /// what the same glyph painted under it as well as the glyphs before it, which is how
    /// Ghostscript draws it. Such a glyph may both fill and stroke, whatever the render mode.
    /// </remarks>
    private void KeepTextGroup(TextObject text, RenderFont font)
    {
        if (text.Group != null)
            return;

        var state = State;
        var mode = state.RenderMode;
        var paints = font.Type3 != null && mode is not (TextRenderMode.Invisible or TextRenderMode.Clip);
        var fills = paints || mode is TextRenderMode.Fill or TextRenderMode.FillStroke or TextRenderMode.FillClip or TextRenderMode.FillStrokeClip;
        var strokes = paints || mode is TextRenderMode.Stroke or TextRenderMode.FillStroke or TextRenderMode.StrokeClip or TextRenderMode.FillStrokeClip;
        var composed = state.BlendMode != PageBlendMode.Normal || (fills && state.FillAlpha < 1) || (strokes && state.StrokeAlpha < 1)
                       || ((fills || strokes) && state.SoftMask != null);
        if (!composed || !state.TextKnockout || text.GroupIsFull || _observer != null || !font.HasGlyphs
            || _device.Hidden)
            return;

        if (_context.GroupDepth >= RenderContext.MaximumGroupDepth)
        {
            _sink.Report(PageRenderProblem.LimitReached, "/TK",
                "Transparency groups are nested deeper than are composed. The glyphs of this text object are laid one over another.");
            return;
        }

        text.Group = KeepObjects(text.Painted);
    }

    /// <summary>
    /// Sends the device's calls to a picture from here to <see cref="LeaveObjects"/>, as the
    /// objects of a knockout group.
    /// </summary>
    /// <param name="earlier">Where what is already drawn, and the objects ought to replace, lies.</param>
    private KeptObjects KeepObjects(DeviceArea earlier)
    {
        // The recorder decodes through what the guard sends its calls to now, as a group's does.
        var guard = _device.Device;
        var recorder = new PictureRecorder(guard.Target, PictureRecorder.MaximumGroupCalls);
        var kept = new KeptObjects(recorder, guard.Redirect(recorder))
        {
            Earlier = earlier, WasInKnockout = _device.InKnockout, WasAnObject = _inKnockout, WasFollowed = _device.Followed
        };
        _device.Followed = kept;
        _device.InKnockout = _inKnockout = true;
        return kept;
    }

    /// <summary>Sends the device's calls where they went before the objects were kept.</summary>
    private void LeaveObjects(KeptObjects kept)
    {
        _device.Device.Redirect(kept.Live);
        _device.Followed = kept.WasFollowed;
        _device.InKnockout = kept.WasInKnockout;
        _inKnockout = kept.WasAnObject;
    }

    /// <summary>Sends the device's calls where they went before a text object's glyphs were kept.</summary>
    private KeptObjects LeaveTextGroup(TextObject text)
    {
        var group = text.Group;
        text.Group = null;
        LeaveObjects(group);
        if (group.Count > 0)
            group.WasFollowed?.Add(group.Bounds, group.Blends);
        return group;
    }

    /// <summary>
    /// Draws the glyphs a text object kept: as they came where no two of them can overlap, and
    /// otherwise as one knockout group, each glyph replacing those before it (ISO 32000-1
    /// 11.7.4.2). The group is not isolated where a glyph blends, which it does with what is
    /// under the text.
    /// </summary>
    private void EndTextGroup(TextObject text)
    {
        if (text.Group == null)
            return;

        var group = LeaveTextGroup(text);
        if (group.Count > 0)
            text.Painted.Add(group.Bounds);

        if (group.OverlapsEarlier)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/TK",
                "Glyphs painted at an alpha, in a blend mode or through a soft mask lie over glyphs the text object painted before them, which they do not knock out.");
        }

        if (group.Recorder.Overflowed)
        {
            _sink.Report(PageRenderProblem.LimitReached, "/TK",
                "The glyphs of a text object that knock one another out draw more than is kept. What comes after the limit is not drawn.");
        }

        var content = group.Recorder.ToPicture();
        if (content.IsEmpty)
            return;

        // What was kept was painted while it was visible, whatever is hidden where it ends.
        var device = _device.Device;
        var hidden = device.Hidden;
        device.Hidden = false;
        _context.GroupDepth++;
        try
        {
            var asked = new PageGroup(PageBlendMode.Normal, 1, isIsolated: !group.Blends, isKnockout: true, null, group.Bounds);
            if (group.Overlaps && device.TryDrawGroup(asked, content, XMatrix.Identity))
                return;

            if (group.Overlaps)
            {
                _sink.Report(PageRenderProblem.UnsupportedFeature, "/TK",
                    "The device does not compose a text object whose glyphs knock one another out. They are laid one over another.");
            }

            if (!content.Replay(device, XMatrix.Identity))
            {
                _sink.Report(PageRenderProblem.UnsupportedFeature, "/Group",
                    "A text object holds a group the device composed plainer than it asks, or a shader it drew in one colour.");
            }
        }
        finally
        {
            _context.GroupDepth--;
            device.Hidden = hidden;
        }
    }

    /// <summary>Draws the glyphs a text object kept, and has it keep no more, which is reported.</summary>
    private void EndFullTextGroup(TextObject text)
    {
        EndTextGroup(text);
        text.GroupIsFull = true;
        _sink.Report(PageRenderProblem.LimitReached, "/TK",
            "The text object shows more glyphs than are kept to knock one another out. Those after the limit are laid one over another.");
    }

    private void ShowStrings(TextObject text, RenderFont font, CObject shown)
    {
        if (shown is CString single)
        {
            ShowString(text, font, single.Value);
            return;
        }

        var array = (CArray)shown;
        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is CString part)
            {
                ShowString(text, font, part.Value);
            }
            else if (CNumber.TryGetValue(array[index], out var adjustment))
            {
                // Thousandths of text space, taken off the position: a positive number closes
                // the text up. Down the page in vertical writing, where horizontal scaling has no part.
                if (font.IsVertical)
                    AdvanceDown(text, -adjustment / 1000 * State.FontSize);
                else
                    Advance(text, -adjustment / 1000 * State.FontSize * State.HorizontalScaling);
            }
        }
    }

    /// <summary>
    /// Sets one string: splits it into codes, draws each glyph where the text matrix has it, and
    /// advances by the PDF's own width for the code, the spacing the text state adds and the
    /// horizontal scaling.
    /// </summary>
    /// <remarks>
    /// Where the page has read all the font data it may and the font's widths are not kept, where
    /// the code would advance to is not known, so the rest of the string is not set.
    /// </remarks>
    /// <param name="text">The text object.</param>
    /// <param name="font">The font selected.</param>
    /// <param name="shown">The string, one character for each byte of it.</param>
    private void ShowString(TextObject text, RenderFont font, string shown)
    {
        var state = State;
        var draws = _observer == null && state.RenderMode != TextRenderMode.Invisible && font.HasGlyphs;

        try
        {
            // Bytes left over at the end, too few for the code they begin, are no code and are dropped.
            var codes = font.Codes;
            if (codes.Note != null)
                _sink.Report(PageRenderProblem.LimitReached, state.FontName, codes.Note);
            if (font.CMapNote is { } unread)
                _sink.Report(PageRenderProblem.LimitReached, state.FontName, unread);
            for (int at = 0, length; (length = codes.Next(shown, at, out var code)) > 0; at += length)
            {
                _shownCodes?.Add(code);

                // Word spacing is added after the single byte 32 and after nothing else: not after
                // a longer code that happens to be 32 (ISO 32000-1 9.3.3).
                var spacing = state.CharacterSpacing + (length == 1 && code == 32 ? state.WordSpacing : 0);

                if (font.IsVertical)
                {
                    // The glyph is placed with its position vector on the pen and the pen moves down
                    // (ISO 32000-1 9.7.4.3). Horizontal scaling plays no part in the advance.
                    var (advance, x, y) = font.VerticalMetricsOf(code);
                    if (draws)
                        DrawGlyph(text, font, code, -x, -y);
                    AdvanceDown(text, advance * state.FontSize + spacing);
                    continue;
                }

                // Drawing advances a code nothing gives a width by nothing. Extraction estimates
                // it, as it always has, or a word split across runs would read with a space in it.
                if (!font.TryGetWidth(code, out var width) && _observer != null)
                    width = RenderFont.EstimatedWidth;
                if (draws)
                    DrawGlyph(text, font, code, 0, 0);
                Advance(text, (width * state.FontSize + spacing) * state.HorizontalScaling);
            }
        }
        catch (FontDataNotReadException ex)
        {
            _sink.Report(PageRenderProblem.LimitReached, state.FontName, ex.Message);
        }
    }

    private void Advance(TextObject text, double x)
    {
        _shownAdvance += x;
        text.TextMatrix = XMatrix.Multiply(new XMatrix(1, 0, 0, 1, x, 0), text.TextMatrix);
    }

    private void AdvanceDown(TextObject text, double y)
    {
        _shownAdvance += y;
        text.TextMatrix = XMatrix.Multiply(new XMatrix(1, 0, 0, 1, 0, y), text.TextMatrix);
    }

    /// <summary>
    /// Draws one glyph by the text render mode: filled, stroked, added to the clip, or any of
    /// those together.
    /// </summary>
    /// <remarks>
    /// A glyph whose outline is a line, of a font program of PaintType 2, is stroked where a mode
    /// fills and does not stroke: in the fill colour, with the font's own pen and the line state's
    /// caps and joins. A mode that fills and strokes fills its outline and strokes it with the line
    /// state, as it does any glyph's. Both are what Ghostscript draws. A glyph of a face that stands
    /// in for the font is placed by its <see cref="GlyphFit"/>, and where bold is simulated a mode
    /// that fills also strokes it in the fill colour, as this library writes a simulated bold.
    /// </remarks>
    /// <param name="text">The text object.</param>
    /// <param name="font">The font selected.</param>
    /// <param name="code">The code.</param>
    /// <param name="x">How far the glyph's origin is from the pen, across, in text space before the type size.</param>
    /// <param name="y">How far it is up. Both are 0 but in vertical writing.</param>
    private void DrawGlyph(TextObject text, RenderFont font, int code, double x, double y)
    {
        if (font.Type3 != null)
        {
            DrawType3Glyph(text, font, code, x, y);
            return;
        }

        var state = State;
        PagePath outline;
        string why;
        double centrelineWidth = 0;
        var isCentreline = false;
        GlyphFit fit;
        try
        {
            outline = font.OutlineOf(code, out why, out fit);
            isCentreline = outline != null && state.RenderMode is TextRenderMode.Fill or TextRenderMode.FillClip
                && font.TryGetCentrelineWidth(out centrelineWidth);
        }
        catch (FontDataNotReadException ex)
        {
            // Reported apart from a missing glyph: the two are merged by font, and one would hide the other.
            _sink.Report(PageRenderProblem.LimitReached, state.FontName, ex.Message);
            return;
        }

        if (outline == null)
        {
            _sink.Report(PageRenderProblem.MissingGlyph, state.FontName, why);
            return;
        }

        // The outline is in text space before the type size: this takes it to user space.
        var glyphToUser = XMatrix.Multiply(fit.Placement, TextToUser(text, x, y));
        var glyphToDevice = XMatrix.Multiply(glyphToUser, state.Ctm);
        if (outline.IsEmpty || !IsFinite(glyphToDevice))
            return;

        if (text.Group is { IsFull: true })
            EndFullTextGroup(text);

        var mode = state.RenderMode;
        if (text.Group == null && state.TextKnockout && mode is not (TextRenderMode.Invisible or TextRenderMode.Clip)
            && _observer == null && !_device.Hidden)
        {
            NotePainted(text, outline, glyphToDevice, mode);
        }

        if (mode is not (TextRenderMode.FillStroke or TextRenderMode.FillStrokeClip) || !FillAndStrokeIsComposed
            || !TryPaintGlyphAsOneObject(outline, glyphToUser, glyphToDevice, fit))
        {
            PaintGlyph(outline, glyphToUser, glyphToDevice, fit, isCentreline ? centrelineWidth : null);
        }

        if (mode >= TextRenderMode.FillClip)
            AddToClip(text, outline, glyphToDevice);
    }

    private bool TryPaintGlyphAsOneObject(PagePath outline, XMatrix glyphToUser, XMatrix glyphToDevice, GlyphFit fit) =>
        TryPaintAsOneObject(() => PaintGlyph(outline, glyphToUser, glyphToDevice, fit, null));

    /// <summary>Fills and strokes a glyph, as the text render mode says.</summary>
    /// <param name="outline">The outline.</param>
    /// <param name="glyphToUser">What takes the outline to user space.</param>
    /// <param name="glyphToDevice">What takes it to device space.</param>
    /// <param name="fit">How a face that stands in for the font is fitted to it.</param>
    /// <param name="centrelineWidth">The font's own pen where the outline is a line to stroke in place of a fill, or null.</param>
    private void PaintGlyph(PagePath outline, XMatrix glyphToUser, XMatrix glyphToDevice, GlyphFit fit, double? centrelineWidth)
    {
        var state = State;
        var mode = state.RenderMode;
        if (mode is TextRenderMode.Fill or TextRenderMode.FillStroke or TextRenderMode.FillClip
            or TextRenderMode.FillStrokeClip)
        {
            // The outline is handed over as it is, the instance this glyph always has, so that
            // a device can keep what it builds from it.
            if (centrelineWidth is { } width)
            {
                var pen = new PageStroke(width, state.Stroke.LineCap, state.Stroke.LineJoin, state.Stroke.MiterLimit, [], 0);
                _device.Stroke(outline, glyphToDevice, pen, state.FillPaint);
            }
            else
            {
                _device.Fill(outline, glyphToDevice, XFillMode.Winding, state.FillPaint);
                if (fit.BoldStroke > 0)
                {
                    var pen = new PageStroke(fit.BoldStroke, state.Stroke.LineCap, state.Stroke.LineJoin, state.Stroke.MiterLimit, [], 0);
                    _device.Stroke(outline, glyphToDevice, pen, state.FillPaint);
                }
            }
        }

        if (mode is TextRenderMode.Stroke or TextRenderMode.FillStroke or TextRenderMode.StrokeClip
            or TextRenderMode.FillStrokeClip)
        {
            StrokeGlyph(outline, glyphToUser, glyphToDevice);
        }
    }

    /// <summary>
    /// Notes where a glyph painted outside a kept group lies, so that glyphs kept after it that
    /// lie over it can be reported: they ought to replace it, and it is already drawn.
    /// </summary>
    private void NotePainted(TextObject text, PagePath outline, XMatrix glyphToDevice, TextRenderMode mode)
    {
        if (DeviceBounds.Of(outline, glyphToDevice, 0) is not { } bounds)
            return;

        if (mode is TextRenderMode.Stroke or TextRenderMode.FillStroke or TextRenderMode.StrokeClip or TextRenderMode.FillStrokeClip)
        {
            var ctm = State.Ctm;
            var stroke = State.Stroke;
            var reach = stroke.Width / 2 * Math.Max(stroke.MiterLimit, 1.5) * Math.Sqrt(Math.Abs(ctm.M11 * ctm.M22 - ctm.M12 * ctm.M21));
            if (double.IsFinite(reach))
                bounds.Inflate(reach, reach);
        }

        text.Painted.Add(bounds);
    }

    /// <summary>
    /// What takes a glyph placed <paramref name="x"/> and <paramref name="y"/> from the pen, in
    /// text space before the type size, to user space: the type size, the horizontal scaling, the
    /// rise and the text matrix.
    /// </summary>
    private XMatrix TextToUser(TextObject text, double x, double y)
    {
        var state = State;
        return XMatrix.Multiply(
            new XMatrix(state.FontSize * state.HorizontalScaling, 0, 0, state.FontSize,
                x * state.FontSize * state.HorizontalScaling, y * state.FontSize + state.Rise),
            text.TextMatrix);
    }

    /// <summary>
    /// Adds a glyph to the text object's clip, unless that would take it past
    /// <see cref="TextObject.MaximumClipPoints"/>, which is reported once for the text object and
    /// leaves that glyph and those after it out of the clip.
    /// </summary>
    private void AddToClip(TextObject text, PagePath outline, XMatrix glyphToDevice)
    {
        if (text.ClipPoints < 0)
            return;

        if (outline.Points.Length > TextObject.MaximumClipPoints - text.ClipPoints)
        {
            text.ClipPoints = -1;
            _sink.Report(PageRenderProblem.LimitReached, "Tr",
                "The glyphs a text object clips to have too many points. Those after the limit are left out of the clip.");
            return;
        }

        text.ClipPoints += outline.Points.Length;
        (text.Clip ??= new PagePathBuilder()).Append(outline, glyphToDevice);
    }

    /// <summary>
    /// Strokes a glyph's outline. The line width is a length in user space and the outline is in
    /// its own, so one of the two has to be taken to the other.
    /// </summary>
    /// <remarks>
    /// Where the outline's space is user space scaled the same in every direction, which is all
    /// text not stretched by <c>Tz</c> or by a text matrix that scales x and y differently, the
    /// line state is taken to the outline's space: a pen that is a circle in one is a circle
    /// in the other. The outline is then handed over as it is, the instance this glyph always
    /// has, as a filled glyph is. Elsewhere the pen is an ellipse in the outline's space, which
    /// a <see cref="PageStroke"/> cannot say, so the outline is copied into user space and is
    /// not an instance a device has seen before.
    /// </remarks>
    private void StrokeGlyph(PagePath outline, XMatrix glyphToUser, XMatrix glyphToDevice)
    {
        var state = State;
        if (TryGetUniformScale(glyphToUser, out var scale))
        {
#pragma warning disable S1244 // Exact on purpose: the line state kept is the one for this very scale.
            if (!ReferenceEquals(_glyphStrokeOf, state.Stroke) || _glyphStrokeScale != scale)
#pragma warning restore S1244
            {
                _glyphStrokeOf = state.Stroke;
                _glyphStrokeScale = scale;
                _glyphStroke = state.Stroke.InUnitsOf(scale);
            }

            if (_glyphStroke != null)
            {
                _device.Stroke(outline, glyphToDevice, _glyphStroke, state.StrokePaint);
                return;
            }
        }

        _device.Stroke(outline.Transformed(glyphToUser), state.Ctm, state.Stroke, state.StrokePaint);
    }

    /// <summary>
    /// Whether a matrix scales every direction by the same amount, turned or mirrored or not,
    /// and by how much.
    /// </summary>
    private static bool TryGetUniformScale(XMatrix matrix, out double scale)
    {
        // The images of the two axes: the same length, and at right angles.
        var x = matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12;
        var y = matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22;
        var across = matrix.M11 * matrix.M21 + matrix.M12 * matrix.M22;
        var tolerance = Math.Max(x, y) * 1e-9;

        scale = Math.Sqrt(x);
        return scale > 0 && double.IsFinite(scale) && Math.Abs(x - y) <= tolerance && Math.Abs(across) <= tolerance;
    }
}
