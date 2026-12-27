using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Content;
using PdfPinata.Pdf.Content.Objects;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// One render of one page: reads its content, keeps the graphics state the content builds up, and
/// draws what it says onto a <see cref="PageDevice"/>.
/// </summary>
/// <remarks>
/// <para>
/// An instance is made for a render and not used again. A form XObject is drawn by the same
/// instance, so there is one state stack, one count of what the device has saved and one place
/// problems are reported.
/// </para>
/// <para>
/// Content that is drawn apart, which a tiling pattern's cell is, is run by an instance of its
/// own onto a <see cref="PictureRecorder"/>: <see cref="Record"/>. That instance has its own
/// device, state stack and surface, and shares the <see cref="RenderContext"/> of the render it
/// is part of.
/// </para>
/// <para>
/// <see cref="Execute"/> is the only place an operator is told from another. Colour spaces, glyph
/// outlines and images each have a class of their own that it calls
/// (<see cref="ColorSpaces"/>, <see cref="BuiltInGlyphSources"/>, <see cref="PageImages"/>), and a
/// new kind of any of them is added there: it changes what a call made from here answers, and
/// not which calls are made.
/// </para>
/// </remarks>
internal sealed partial class ContentInterpreter
{
    /// <summary>
    /// How many states content may save before a further <c>q</c> is only counted. Well past
    /// what a real page does, and there so that a page of nothing but <c>q</c> costs a counter
    /// and not a copy of the graphics state for each.
    /// </summary>
    internal const int MaximumSaveDepth = 256;

    /// <summary>
    /// How many faults are read past in one content stream before the rest of it is left unread.
    /// </summary>
    internal const int MaximumFaults = 64;

    /// <summary>
    /// How many bytes of content a render inflates, across the page's streams, every form's and every
    /// pattern cell's.
    /// Flate compresses a page's operators at ten to one or twenty to one, so this is hundreds of
    /// megabytes of compressed content for a legitimate page, well past the largest map or
    /// drawing seen; and it is not the bound on parsing it, which is what costs more per byte.
    /// What a stream inflates to beyond it is not read, and is reported.
    /// </summary>
    internal const long MaximumContentLength = 128L * 1024 * 1024;

    /// <summary>
    /// How many bytes of Type 3 glyph content a render runs, counted each time a glyph is drawn:
    /// 64 MiB, half of <see cref="MaximumContentLength"/>. A glyph's cost is the length of its
    /// decoded stream rather than its operator count, because one operator can carry a string
    /// of a million codes or an inline image, and running it walks every byte. It bounds a few
    /// bytes of text that show a long glyph a million times, and glyphs that show glyphs.
    /// </summary>
    internal const long MaximumGlyphContentBytes = 1L << 26;

    /// <summary>
    /// How many bytes of decoded images one render keeps to draw again: 1 GiB, which is one image
    /// of <see cref="PageImages.MaximumSamples"/>.
    /// </summary>
    internal const long MaximumImageBytesKept = PageImages.MaximumSamples * 4;

    /// <summary>
    /// The size, in bytes of samples, up to which an image is kept against
    /// <see cref="MaximumSmallImageBytesKept"/> and not <see cref="MaximumImageBytesKept"/>: 1 MiB,
    /// an image of 512 by 512.
    /// </summary>
    internal const long SmallImageBytes = 1L << 20;

    /// <summary>
    /// How many bytes of decoded images of at most <see cref="SmallImageBytes"/> one render keeps
    /// to draw again: 64 MiB, sixty-four of the largest.
    /// </summary>
    internal const long MaximumSmallImageBytesKept = 64L << 20;

    private readonly RenderContext _context;
    private readonly RenderColor _color;
    private readonly PaintRouter _device;
    private readonly PageView _view;
    private readonly RenderFontCache _fonts;
    private readonly Func<PdfDictionary, PageGlyphSource> _glyphSources;
    private readonly DiagnosticSink _sink;
    private readonly StateStack _states;
    private readonly Dictionary<object, ParsedContent> _formContent;
    private bool _needAppearancesReported;

    // Everything this instance draws into, with its transform to the device: the page's box, or
    // the box of content that is recorded. It is what sh paints, under whatever the clip leaves.
    private readonly PagePath _surface;
    private readonly XMatrix _surfaceTransform;

    // Set for the cell of an uncoloured tiling pattern, whose colour is the one it is painted
    // in: every operator that sets a colour is passed over (ISO 32000-1 8.7.3.3). Set too while
    // a Type 3 glyph that begins with d1 is drawn, which is painted in the text's colour. Null
    // for content that paints in the colours it sets.
    private ColorLock _colorLock;

    // Whether this instance records. What it draws is then placed on a device later, under a
    // transform not known here, so nothing is judged by its size in pixels.
    private readonly bool _isRecording;

    // What reads the content in place of drawing it, or null for a render. While there is one,
    // nothing is asked for that only drawing needs: see ContentObserver.
    private readonly ContentObserver _observer;

    // The marked-content sequences open in the stream being drawn, innermost last, each whether it
    // is optional content that is switched off, and how many of them are.
    private Stack<bool> _marked = new();
    private int _hiddenMarks;

    // What belongs to the content stream being drawn. A form XObject has its own of each, and
    // RunStream puts the caller's back when the form ends.
    private ResourceScope _resources;

    // The default coordinate space of the stream being drawn, as a transform to the device: the
    // space a pattern's /Matrix is over, whatever cm has done since the stream began.
    private XMatrix _streamSpace;
    private PathInProgress _path = new();
    private XFillMode? _pendingClip;
    private TextObject _text;
    private int _compatibilityDepth;
    private int _floor;
    private int _uncountedSaves;

    internal ContentInterpreter(PdfPage page, PageDevice device, PageView view, RenderFontCache fonts,
        Func<PdfDictionary, PageGlyphSource> glyphSources, PageOptionalContent optionalContent = null,
        RenderColorCache colors = null, PageJpxDecoder jpxDecoder = null, PageJpegInkDecoder jpegInkDecoder = null)
        : this(new RenderContext(fonts, glyphSources, colors, page)
            {
                OptionalContentSelection = optionalContent, JpxDecoder = jpxDecoder, JpegInkDecoder = jpegInkDecoder
            }, device,
            view.Transform, view.Box, lockedColor: null, isRecording: false)
    {
        _view = view;
    }

    /// <summary>An interpreter that reads a page into an observer, in user space, and draws nothing.</summary>
    internal ContentInterpreter(ContentObserver observer, XRect box, RenderFontCache fonts)
        : this(new RenderContext(fonts, null) { Observer = observer }, NoDevice.Instance,
            XMatrix.Identity, box, lockedColor: null, isRecording: false)
    {
    }

    /// <param name="context">The render.</param>
    /// <param name="device">What is drawn onto.</param>
    /// <param name="space">The content's default space, as a transform to the device.</param>
    /// <param name="surface">What the content is clipped to, in its default space.</param>
    /// <param name="lockedColor">The one colour the content paints in, whatever it sets, or null for the colours it sets.</param>
    /// <param name="isRecording">Whether the device records.</param>
    private ContentInterpreter(RenderContext context, PageDevice device, XMatrix space, XRect surface,
        LockedColor? lockedColor, bool isRecording)
    {
        _context = context;
        _color = context.Color;
        _sink = context.Sink;
        _fonts = context.Fonts;
        _glyphSources = context.GlyphSources;
        _formContent = context.FormContent;
        _isRecording = isRecording;

        var initial = GraphicsState.Initial(space, _color);
        if (lockedColor is { } locked)
        {
            _colorLock = new ColorLock(locked, initial.Intent);
            initial.FillColor = initial.StrokeColor = locked.Paint;
            initial.FillComponents = initial.StrokeComponents = null;
        }

        _observer = context.Observer;
        if (_observer != null)
            _shownCodes = [];

        var guarded = new GuardedDevice(device, _sink);
        context.Decoder ??= guarded;
        _states = new StateStack(guarded, initial);
        _device = new PaintRouter(guarded, _states, context);

        var box = new PagePathBuilder();
        box.AddRectangle(surface.X, surface.Y, surface.Width, surface.Height);
        _surface = box.ToPath();
        _surfaceTransform = initial.Ctm;
    }

    private GraphicsState State => _states.Current;

    /// <summary>What the content is locked to painting in.</summary>
    /// <param name="Given">The colour a pattern's cell was given, or null for a glyph, which paints in the text's fill colour.</param>
    /// <param name="Intent">The rendering intent the colour was converted under, which <c>ri</c> in the content does not change. Read for a glyph alone.</param>
    private sealed record ColorLock(LockedColor? Given, PageRenderingIntent Intent);

    /// <summary>What the render left out.</summary>
    internal PageRenderResult Result => _sink.ToResult();

    /// <summary>
    /// Draws a page: clips to the box the view draws, then runs the page's content. Whatever the
    /// content does, and whatever is thrown, the device has been restored as often as it was
    /// saved when this returns.
    /// </summary>
    internal void RunPage(PdfPage page, bool includeAnnotations)
    {
        var hasPageGroup = false;
        RenderContext.ColorScope outerColor = null;
        try
        {
            BeginPage();
            hasPageGroup = BeginPageGroup(page, out outerColor);

            if (_view is { BoxIsAssumed: true })
            {
                _sink.Report(PageRenderProblem.InvalidValue, "page",
                    "The page states no box with any area. It is drawn as a US Letter page.");
            }

            _context.Document = page.Owner;
            var readable = PdfContentStreams.TryGetReadablePageContent(page, _context.ContentBytesLeft, out var content,
                out var unreadable, out var truncated, out var damaged, out var charged);
            _context.ContentBytesLeft -= charged;
            if (!readable)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, "page",
                    "The page's content could not be decoded, and nothing of it is drawn.");
            }
            else
            {
                if (unreadable > 0)
                {
                    _sink.Report(PageRenderProblem.UnreadableContent, "page",
                        $"{unreadable} of the streams the page's content is written in could not be decoded. What the others say is drawn.");
                }

                if (truncated)
                {
                    _sink.Report(PageRenderProblem.UnreadableContent, "page",
                        $"The page's content inflates to more than {MaximumContentLength} bytes. Only the start of it is drawn.");
                }

                if (damaged)
                {
                    _sink.Report(PageRenderProblem.InvalidValue, "page",
                        "The page's content is damaged, and is drawn only as far as the damage.");
                }

                RunStream(ParsedContent.Of(content), ResourceScope.OfPage(page), "page", _surfaceTransform);
            }

            if (includeAnnotations)
                DrawAnnotations(page);
        }
        finally
        {
            _states.PopTo(1);
            EndPageGroup(hasPageGroup, outerColor);
            _states.PopTo(0);
        }
    }

    /// <summary>Saves the device's state and clips to the box the view draws.</summary>
    private void BeginPage()
    {
        _states.Push();
        _device.Clip(_surface, _surfaceTransform, XFillMode.Winding);
    }

    /// <summary>
    /// Runs a content stream apart from the device, from a graphics state of its own, and
    /// answers what it drew as a picture. A tiling pattern's cell is recorded by this, and a
    /// transparency group is content of the same kind.
    /// </summary>
    /// <param name="context">The render the content is part of.</param>
    /// <param name="content">The content.</param>
    /// <param name="resources">What its names are looked up in.</param>
    /// <param name="streamName">What its problems are reported against.</param>
    /// <param name="space">
    /// The content's default space as a transform, and the space the picture's coordinates are in
    /// where that is the identity. The content starts from the initial graphics state under it.
    /// </param>
    /// <param name="box">What the content is clipped to, in its default space.</param>
    /// <param name="lockedColor">The one colour the content paints in, whatever it sets, or null for the colours it sets.</param>
    internal static PagePicture Record(RenderContext context, ParsedContent content, ResourceScope resources,
        string streamName, XMatrix space, XRect box, LockedColor? lockedColor)
    {
        var recorder = new PictureRecorder(context.Decoder);
        var nested = new ContentInterpreter(context, recorder, space, box, lockedColor, isRecording: true);
        try
        {
            nested.BeginPage();
            nested.RunStream(content, resources, streamName, nested._surfaceTransform);
        }
        finally
        {
            nested._states.PopTo(0);
        }

        if (recorder.Overflowed)
        {
            context.Sink.Report(PageRenderProblem.LimitReached, streamName,
                "The content draws more than one picture keeps. What comes after the limit is not drawn.");
        }

        return recorder.ToPicture();
    }

    /// <summary>
    /// Runs one content stream, the page's or a form's, to its end. What the stream saves and
    /// leaves unrestored is restored when it ends, so a stream cannot leave anything on the stack
    /// of whatever drew it, and a <c>Q</c> in it cannot reach past where it began.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <param name="resources">What its names are looked up in.</param>
    /// <param name="streamName">What its problems are reported against.</param>
    /// <param name="space">The stream's default coordinate space, as a transform to the device.</param>
    private void RunStream(ParsedContent content, ResourceScope resources, string streamName, XMatrix space)
    {
        var faults = content.Faults;
        var sequence = content.Sequence;

        var outer = (_resources, _streamSpace, _path, _pendingClip, _text, _compatibilityDepth, _floor,
            _uncountedSaves, _sink.Stream, _sink.OperatorIndex, _sink.Operator);
        _resources = resources;
        _streamSpace = space;
        _path = new PathInProgress();
        _pendingClip = null;
        _text = null;
        _inlineProperties = default;
        _compatibilityDepth = 0;
        _floor = _states.Depth;
        _uncountedSaves = 0;
        var outerMarked = _marked;
        _marked = new Stack<bool>();

        // A stream of its own is not part of the marked content it is drawn from: a form is
        // not entered while that is hidden, and a pattern cell or soft mask is its own content.
        // So it starts with no sequence open and nothing hidden, whatever drew it.
        var outerHiddenMarks = _hiddenMarks;
        _hiddenMarks = 0;
        _device.Hidden = false;
        _sink.Stream = streamName;
        _sink.Operator = null;

        try
        {
            var nextFault = 0;

            // Indexed and not enumerated: the generic enumerator of a CSequence throws.
            for (var index = 0; index < sequence.Count; index++)
            {
                _sink.OperatorIndex = index;
                ReportFaults(faults, ref nextFault, index);
                if (sequence[index] is not COperator op)
                    continue;

                _sink.Operator = op.Name;
                ExecuteGuarded(op);
            }

            _sink.OperatorIndex = sequence.Count;
            _sink.Operator = null;
            ReportFaults(faults, ref nextFault, int.MaxValue);
            if (content.LeftUnread)
            {
                _sink.Report(PageRenderProblem.LimitReached, streamName,
                    "Too much of the content stream could not be read. What follows the last fault is not drawn.");
            }

            // A text object the content never ended still clips, as it would have at its ET.
            if (_text != null)
                EndText();

            if (_marked.Count > 0)
            {
                _sink.Report(PageRenderProblem.OperatorOutOfPlace, "BDC",
                    "A marked-content sequence is never ended. It is ended where the content stream ends.");
            }
        }
        finally
        {
            // Left open only by something thrown past the stream, which draws no more.
            if (_text?.Group != null)
                LeaveTextGroup(_text);

            while (_marked.Count > 0)
                EndMarkedContent(report: false);
            _marked = outerMarked;
            _hiddenMarks = outerHiddenMarks;
            _device.Hidden = _hiddenMarks > 0;
            _states.PopTo(_floor);
            (_resources, _streamSpace, _path, _pendingClip, _text, _compatibilityDepth, _floor,
                _uncountedSaves, _sink.Stream, _sink.OperatorIndex, _sink.Operator) = outer;
        }
    }

    /// <summary>
    /// A content stream as the parser read it: its operators, and the faults read past on the way.
    /// Nothing that draws it changes it, so one reading serves every time a form is drawn.
    /// </summary>
    internal sealed class ParsedContent
    {
        private ParsedContent(CSequence sequence, List<ContentFault> faults, bool leftUnread, int length)
        {
            Sequence = sequence;
            Length = length;
            Faults = faults;
            LeftUnread = leftUnread;
        }

        internal CSequence Sequence { get; }

        /// <summary>How many bytes the content decoded to.</summary>
        internal int Length { get; }

        internal List<ContentFault> Faults { get; }

        /// <summary>Whether the reading stopped at <see cref="MaximumFaults"/>, short of the end.</summary>
        internal bool LeftUnread { get; }

        internal static ParsedContent Of(byte[] content)
        {
            var faults = new List<ContentFault>();
            var sequence = ContentReader.ReadPastFaults(content, faults, MaximumFaults, out var leftUnread);
            return new ParsedContent(sequence, faults, leftUnread, content.Length);
        }
    }

    /// <summary>
    /// Reports the faults the parser met before the operator about to be drawn, so that they
    /// come in the order of the content and each is told at the operator that follows it.
    /// </summary>
    private void ReportFaults(List<ContentFault> faults, ref int next, int operatorIndex)
    {
        for (; next < faults.Count && faults[next].OperatorIndex <= operatorIndex; next++)
        {
            var fault = faults[next];
            if (fault.UnknownOperator == null)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, _sink.Stream, fault.Message);
            }
            else if (_compatibilityDepth == 0)
            {
                // Between BX and EX a name that is no operator is what the content expects of a
                // reader that does not know it.
                _sink.Report(PageRenderProblem.UnknownOperator, fault.UnknownOperator, fault.Message);
            }
        }
    }

    /// <summary>
    /// Draws one operator, and records whatever it throws against it rather than passing it on:
    /// a malformed file may make an operator fail in a way none of its own checks foresaw, and
    /// the page is still drawn but for that operator. Two things are passed on: being out of
    /// memory, which says nothing about the file, and <see cref="UnsetSeamException"/>. What the
    /// device throws never gets this far: <see cref="GuardedDevice"/> has recorded it.
    /// </summary>
    private void ExecuteGuarded(COperator op)
    {
        try
        {
            Execute(op);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex) && ex is not UnsetSeamException)
        {
            _sink.Report(PageRenderProblem.OperatorFailed, op.Name, ex.Message);
        }
    }

    /// <summary>The one place an operator is told from another.</summary>
    private void Execute(COperator op)
    {
        if (_text?.Group != null && EndsTextGroup(op.OpCode.OpCodeName))
            EndTextGroup(_text);

        switch (op.OpCode.OpCodeName)
        {
            // The graphics state.
            case OpCodeName.q: Save(); break;
            case OpCodeName.Q: Restore(); break;
            case OpCodeName.cm: Concatenate(op); break;
            case OpCodeName.w: SetLineWidth(op); break;
            case OpCodeName.J: SetLineCap(op); break;
            case OpCodeName.j: SetLineJoin(op); break;
            case OpCodeName.M: SetMiterLimit(op); break;
            case OpCodeName.d: SetDash(op); break;
            case OpCodeName.gs: SetExtGState(op); break;

            // Colour.
            case OpCodeName.g: SetColor(op, false, "/DeviceGray"); break;
            case OpCodeName.G: SetColor(op, true, "/DeviceGray"); break;
            case OpCodeName.rg: SetColor(op, false, "/DeviceRGB"); break;
            case OpCodeName.RG: SetColor(op, true, "/DeviceRGB"); break;
            case OpCodeName.k: SetColor(op, false, "/DeviceCMYK"); break;
            case OpCodeName.K: SetColor(op, true, "/DeviceCMYK"); break;
            case OpCodeName.cs: SetColorSpace(op, false); break;
            case OpCodeName.CS: SetColorSpace(op, true); break;
            case OpCodeName.sc:
            case OpCodeName.scn: SetColorInSpace(op, false); break;
            case OpCodeName.SC:
            case OpCodeName.SCN: SetColorInSpace(op, true); break;

            // Paths.
            case OpCodeName.m: MoveTo(op); break;
            case OpCodeName.l: LineTo(op); break;
            case OpCodeName.c: CurveTo(op); break;
            case OpCodeName.v: CurveFromCurrentPoint(op); break;
            case OpCodeName.y: CurveToEndPoint(op); break;
            case OpCodeName.h: _path.Close(); break;
            case OpCodeName.re: Rectangle(op); break;
            case OpCodeName.f:
            case OpCodeName.F: Paint(fill: XFillMode.Winding, stroke: false, close: false); break;
            case OpCodeName.fx: Paint(fill: XFillMode.Alternate, stroke: false, close: false); break;
            case OpCodeName.B: Paint(fill: XFillMode.Winding, stroke: true, close: false); break;
            case OpCodeName.Bx: Paint(fill: XFillMode.Alternate, stroke: true, close: false); break;
            case OpCodeName.b: Paint(fill: XFillMode.Winding, stroke: true, close: true); break;
            case OpCodeName.bx: Paint(fill: XFillMode.Alternate, stroke: true, close: true); break;
            case OpCodeName.S: Paint(fill: null, stroke: true, close: false); break;
            case OpCodeName.s: Paint(fill: null, stroke: true, close: true); break;
            case OpCodeName.n: Paint(fill: null, stroke: false, close: false); break;
            case OpCodeName.W: _pendingClip = XFillMode.Winding; break;
            case OpCodeName.Wx: _pendingClip = XFillMode.Alternate; break;

            // Text.
            case OpCodeName.BT: BeginText(); break;
            case OpCodeName.ET: EndTextObject(); break;
            case OpCodeName.Tf: SetFont(op); break;
            case OpCodeName.Tc:
            case OpCodeName.Tw:
            case OpCodeName.Tz:
            case OpCodeName.TL:
            case OpCodeName.Ts: SetTextState(op); break;
            case OpCodeName.Tr: SetRenderMode(op); break;
            case OpCodeName.Td: MoveText(op, setLeading: false); break;
            case OpCodeName.TD: MoveText(op, setLeading: true); break;
            case OpCodeName.Tm: SetTextMatrix(op); break;
            case OpCodeName.Tx: NextLine(op); break;
            case OpCodeName.Tj:
            case OpCodeName.TJ: ShowText(op); break;
            case OpCodeName.QuoteSingle: NextLine(op); ShowText(op); break;
            case OpCodeName.QuoteDbl: SetSpacingAndShowText(op); break;

            // XObjects and inline images.
            case OpCodeName.Do: DrawXObject(op); break;
            case OpCodeName.BI: DrawInlineImage(op); break;

            case OpCodeName.sh:
                // A shading in hidden content paints nothing, so it is not read and nothing is reported.
                if (!_device.Hidden && _observer == null)
                    PaintShading(op);
                break;

            case OpCodeName.BMC: BeginUnmarkedContent(op); break;
            case OpCodeName.BDC: BeginMarkedContent(op); break;
            case OpCodeName.EMC: EndMarkedContent(report: true); break;
            case OpCodeName.Dictionary: _inlineProperties = (op, _sink.OperatorIndex); break;

            case OpCodeName.BX: _compatibilityDepth++; break;
            case OpCodeName.EX: _compatibilityDepth = Math.Max(0, _compatibilityDepth - 1); break;

            case OpCodeName.ri: SetRenderingIntent(op); break;

            // Everything else says nothing about what is drawn: the rest of marked content, the
            // flatness, and the glyph metrics of a Type 3 font.
        }
    }

    /// <summary><c>q</c>.</summary>
    private void Save()
    {
        if (_states.Depth - _floor >= MaximumSaveDepth)
        {
            _uncountedSaves++;
            _sink.Report(PageRenderProblem.LimitReached, "q",
                "More graphics states are saved than are kept. The states saved past the limit are not restored.");
            return;
        }

        _states.Push();
    }

    /// <summary><c>Q</c>.</summary>
    private void Restore()
    {
        // A q that was only counted is undone by the Q that pairs with it, which is the next.
        if (_uncountedSaves > 0)
        {
            _uncountedSaves--;
            return;
        }

        if (_states.Depth <= _floor)
        {
            _sink.Report(PageRenderProblem.OperatorOutOfPlace, "Q", "A graphics state is restored where none is saved.");
            return;
        }

        _states.PopTo(_states.Depth - 1);
    }

    /// <summary><c>cm</c>.</summary>
    private void Concatenate(COperator op)
    {
        Span<double> m = stackalloc double[6];
        if (!Read(op, m))
            return;

        var ctm = XMatrix.Multiply(new XMatrix(m[0], m[1], m[2], m[3], m[4], m[5]), State.Ctm);
        if (!IsFinite(ctm))
        {
            _sink.Report(PageRenderProblem.InvalidValue, "cm", "The transform is too large to draw under, and is left as it was.");
            return;
        }

        State.Ctm = ctm;
    }

    /// <summary><c>w</c>.</summary>
    private void SetLineWidth(COperator op)
    {
        if (ReadNumber(op, out var width))
            SetLineWidth(width, "w");
    }

    private void SetLineWidth(double width, string subject)
    {
        if (width < 0)
            Invalid(subject, "A line width is not negative.");
        else
            State.Stroke = State.Stroke.WithWidth(width);
    }

    /// <summary><c>J</c>.</summary>
    private void SetLineCap(COperator op)
    {
        if (ReadNumber(op, out var cap))
            SetLineCap(cap, "J");
    }

    private void SetLineCap(double cap, string subject)
    {
        if (cap is 0 or 1 or 2)
            State.Stroke = State.Stroke.WithLineCap((XLineCap)(int)cap);
        else
            Invalid(subject, "A line cap is 0, 1 or 2.");
    }

    /// <summary><c>j</c>.</summary>
    private void SetLineJoin(COperator op)
    {
        if (ReadNumber(op, out var join))
            SetLineJoin(join, "j");
    }

    private void SetLineJoin(double join, string subject)
    {
        if (join is 0 or 1 or 2)
            State.Stroke = State.Stroke.WithLineJoin((XLineJoin)(int)join);
        else
            Invalid(subject, "A line join is 0, 1 or 2.");
    }

    /// <summary><c>M</c>.</summary>
    private void SetMiterLimit(COperator op)
    {
        if (ReadNumber(op, out var limit))
            SetMiterLimit(limit, "M");
    }

    private void SetMiterLimit(double limit, string subject)
    {
        if (limit < 1)
            Invalid(subject, "A miter limit is at least 1.");
        else
            State.Stroke = State.Stroke.WithMiterLimit(limit);
    }

    /// <summary><c>d</c>.</summary>
    private void SetDash(COperator op)
    {
        if (Operands.FromEnd(op, 1) is not CArray array || !Operands.TryNumber(op, out var phase))
        {
            WrongOperands(op);
            return;
        }

        var pattern = new double[array.Count];
        for (var index = 0; index < pattern.Length; index++)
        {
            if (!CNumber.TryGetValue(array[index], out pattern[index]))
            {
                WrongOperands(op);
                return;
            }
        }

        SetDash(pattern, phase, "d");
    }

    private void SetDash(double[] pattern, double phase, string subject)
    {
        if (!Array.TrueForAll(pattern, length => length >= 0 && double.IsFinite(length)))
            Invalid(subject, "The lengths of a dash pattern are not negative.");
        else
            State.Stroke = State.Stroke.WithDash(pattern, phase);
    }

    /// <summary>The space a device space's colour is drawn in here, which the resources may name a default for.</summary>
    private RenderColorSpace Device(string name) => ColorSpaces.Device(name, _resources, _context);

    /// <summary><c>g</c>, <c>G</c>, <c>rg</c>, <c>RG</c>, <c>k</c> and <c>K</c>: a space and a colour in it at once.</summary>
    private void SetColor(COperator op, bool stroking, string name)
    {
        var space = Device(name);
        Span<double> components = stackalloc double[space.ComponentCount];
        if (!Read(op, components))
            return;

        SetColor(stroking, space, components);
        Selected(stroking, new ColorSelection(name, _resources));
    }

    private void Selected(bool stroking, ColorSelection selection)
    {
        if (_colorLock != null)
            return;

        if (stroking)
            State.StrokeSelection = selection;
        else
            State.FillSelection = selection;
    }

    /// <summary>A colour of a space, by its components.</summary>
    private void SetColor(bool stroking, RenderColorSpace space, ReadOnlySpan<double> components) =>
        SetColor(stroking, space, space.ToRgb(components, State.Intent),
            space.IsIntentSensitive ? components.ToArray() : null);

    /// <summary>Where every operator that sets a colour ends.</summary>
    /// <param name="stroking">Whether it is the stroking colour.</param>
    /// <param name="space">The space the colour is in.</param>
    /// <param name="color">The colour.</param>
    /// <param name="components">What <see cref="GraphicsState.FillComponents"/> is to hold: null unless the intent changes the colour.</param>
    /// <param name="pattern">What <see cref="GraphicsState.FillPattern"/> is to hold: null unless the intent changes the pattern's colour.</param>
    private void SetColor(bool stroking, RenderColorSpace space, RenderPaint color, double[] components = null,
        TilingSelection pattern = null)
    {
        if (_colorLock != null)
            return;

        if (space.PaintsNothing)
            color = RenderPaint.Nothing;

        if (stroking)
        {
            State.StrokeSpace = space;
            State.StrokeColor = color;
            State.StrokeComponents = components;
            State.StrokePattern = pattern;
        }
        else
        {
            State.FillSpace = space;
            State.FillColor = color;
            State.FillComponents = components;
            State.FillPattern = pattern;
        }
    }

    /// <summary><c>cs</c> and <c>CS</c>.</summary>
    private void SetColorSpace(COperator op, bool stroking)
    {
        var name = Operands.NameFromEnd(op, 0);
        if (name == null)
        {
            WrongOperands(op);
            return;
        }

        // A name the resources do not hold has been reported, and leaves the colour as it was.
        var space = ColorSpaces.ResolveName(name, _resources, _context);
        if (space == null)
            return;

        if (space is PatternColorSpace)
            SetColor(stroking, space, RenderPaint.Nothing);
        else
            SetColor(stroking, space, space.InitialComponents);
        Selected(stroking, new ColorSelection(name, _resources));
    }

    /// <summary><c>sc</c>, <c>SC</c>, <c>scn</c> and <c>SCN</c>.</summary>
    private void SetColorInSpace(COperator op, bool stroking)
    {
        var space = stroking ? State.StrokeSpace : State.FillSpace;
        if (space is PatternColorSpace patternSpace)
        {
            SetPatternColor(op, stroking, patternSpace);
            return;
        }

        // scn may end in the name of a pattern, which is no component.
        var skip = Operands.FromEnd(op, 0) is CName ? 1 : 0;
        var count = space.ComponentCount < 0 ? op.Operands.Count - skip : space.ComponentCount;
        var components = new double[Math.Max(count, 0)];
        if (!Operands.TryNumbers(op, components, skip))
        {
            WrongOperands(op);
            return;
        }

        SetColor(stroking, space, components);
    }

    /// <summary>Reads the last operands as numbers, or reports the operator and answers false.</summary>
    private bool Read(COperator op, Span<double> into)
    {
        if (Operands.TryNumbers(op, into))
            return true;

        WrongOperands(op);
        return false;
    }

    private bool ReadNumber(COperator op, out double value)
    {
        if (Operands.TryNumber(op, out value))
            return true;

        WrongOperands(op);
        return false;
    }

    private void WrongOperands(COperator op) =>
        _sink.Report(PageRenderProblem.WrongOperands, op.Name,
            "The operator was given too few operands, or operands of the wrong kind, and is skipped.");

    private void Invalid(string subject, string message) =>
        _sink.Report(PageRenderProblem.InvalidValue, subject, message + " The value is left as it was.");

    private static bool IsFinite(XMatrix matrix) =>
        double.IsFinite(matrix.M11) && double.IsFinite(matrix.M12) && double.IsFinite(matrix.M21)
        && double.IsFinite(matrix.M22) && double.IsFinite(matrix.OffsetX) && double.IsFinite(matrix.OffsetY);
}
