using System;
using PdfPinata.Drawing;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.Content.Objects;

namespace PdfPinata.Pdf.Rendering;

// XObjects, inline images and the parameters of a graphics state dictionary.
internal sealed partial class ContentInterpreter
{
    private (COperator Op, int Index) _inlineProperties;

    /// <summary><c>Do</c>.</summary>
    private void DrawXObject(COperator op)
    {
        var name = Operands.NameFromEnd(op, 0);
        if (name == null)
        {
            WrongOperands(op);
            return;
        }

        // Nothing it draws is painted, and a form's own state is its own.
        if (_device.Hidden)
            return;

        var xObject = _resources.Lookup("/XObject", name);
        if (xObject == null)
        {
            _sink.Report(PageRenderProblem.MissingResource, name, "The resources hold no XObject of that name.");
            return;
        }

        if (IsHidden(xObject.Elements.GetDictionary("/OC")))
            return;

        switch (xObject.Elements.GetNameOrEmpty("/Subtype"))
        {
            case "/Form":
                DrawForm(name, xObject);
                break;

            case "/Image" when _observer != null:
                _observer.DrawImage(name, xObject, State.Ctm);
                break;

            case "/Image":
                DrawImage(ImageOf(xObject, name));
                break;

            default:
                _sink.Report(PageRenderProblem.UnsupportedFeature, name, "The XObject is neither a form nor an image.");
                break;
        }
    }

    /// <summary>
    /// Draws a form XObject: saves, applies its <c>/Matrix</c>, clips to its <c>/BBox</c>, runs
    /// its content with its own resources, as a group where it is one, and restores.
    /// </summary>
    private void DrawForm(string name, PdfDictionary form)
    {
        if (!TryReadMatrix(form, out var matrix))
        {
            _sink.Report(PageRenderProblem.InvalidValue, name, "The form's /Matrix is not six numbers. The form is not drawn.");
            return;
        }

        var transform = XMatrix.Multiply(matrix, State.Ctm);
        if (!IsFinite(transform))
        {
            _sink.Report(PageRenderProblem.InvalidValue, name, "The form's /Matrix is too large to draw under. The form is not drawn.");
            return;
        }

        // Asked before the content is decoded, so that a form drawn past the limit costs nothing.
        if (!_context.Forms.TryEnter(form))
        {
            _sink.Report(PageRenderProblem.LimitReached, name,
                "The form draws itself, or forms are nested too deep or drawn too often. It is not drawn again.");
            return;
        }

        var depth = _states.Depth;
        try
        {
            var content = ContentOf(name, form);
            if (content == null)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, name, "The form's content could not be decoded, and nothing of it is drawn.");
                return;
            }

            var entered = _context.Forms.Entered;
            if (!TryRunForm(name, form, content, transform, whole: true))
            {
                _states.PopTo(depth);
                _context.Forms.RewindTo(entered);
                TryRunForm(name, form, content, transform, whole: false);
            }
        }
        finally
        {
            _states.PopTo(depth);
            _context.Forms.Leave(form);
        }
    }

    /// <summary>
    /// Runs a form under a transform, clipped to its <c>/BBox</c>, as the group it is.
    /// </summary>
    /// <param name="name">The name the form was drawn by, for what is reported of it.</param>
    /// <param name="form">The form XObject.</param>
    /// <param name="content">The form's content, parsed.</param>
    /// <param name="transform">Form space to device space.</param>
    /// <param name="whole">
    /// Whether a group that a device composes from its content drawn more than once is recorded
    /// and offered whole. Where it is not, the group is begun on the device and drawn into it.
    /// </param>
    /// <returns>
    /// False where the group was recorded and nothing of it was drawn: it draws more than is
    /// kept, which is reported, or the device begins no group. The caller runs the form again
    /// without recording it.
    /// </returns>
    private bool TryRunForm(string name, PdfDictionary form, ParsedContent content, XMatrix transform, bool whole)
    {
        _states.Push();
        State.Ctm = transform;

        var boxed = TryReadBox(form, out var box);
        var group = FormGroupOf(form, boxed ? DeviceBounds.Of(box.X, box.Y, box.X + box.Width, box.Y + box.Height, transform) : null);
        var recorder = whole && group != null ? BeginRecording(group) : null;
        var live = recorder == null ? null : _device.Device.Redirect(recorder);
        try
        {
            if (boxed)
            {
                var clip = new PagePathBuilder();
                clip.AddRectangle(box.X, box.Y, box.Width, box.Height);
                _device.Clip(clip.ToPath(), State.Ctm, XFillMode.Winding);
            }
            else
            {
                _sink.Report(PageRenderProblem.InvalidValue, name, "The form has no /BBox of four numbers. It is drawn without being clipped to one.");
            }

            var begun = BeginFormGroup(group, recorder != null);
            _observer?.BeginForm(form);
            try
            {
                RunStream(content, _resources.ForForm(form), _sink.Stream + name, transform);
            }
            finally
            {
                _observer?.EndForm();
                EndFormGroup(begun);
            }
        }
        finally
        {
            if (recorder != null)
                _device.Device.Redirect(live);
        }

        if (recorder == null)
            return true;

        if (recorder.Overflowed)
        {
            _sink.Report(PageRenderProblem.LimitReached, "/Group",
                "The transparency group draws more than is kept to compose it whole. It is composed as it is drawn.");
            return false;
        }

        return TryDrawRecorded(group, recorder.ToPicture());
    }

    /// <summary>
    /// A form's content, decoded and parsed the first time the form is drawn in this render and
    /// kept for the rest of it. Null where it cannot be decoded.
    /// </summary>
    /// <remarks>
    /// Forms that each draw the next twice reach the last of them thousands of times, well
    /// inside the limits of <see cref="FormVisits"/>, and reading its stream again each time is
    /// what made such a page slow.
    /// </remarks>
    private ParsedContent ContentOf(string name, PdfDictionary form)
    {
        var key = ReferenceIdentity.KeyOf(form);
        if (!_formContent.TryGetValue(key, out var content))
        {
            var readable = PdfContentStreams.TryGetContent(form, Math.Max(0, _context.ContentBytesLeft), tolerateDamage: true,
                out var bytes, out var truncated, out var damaged, out var charge);
            _context.ContentBytesLeft -= charge;
            if (readable)
            {
                if (truncated)
                {
                    _sink.Report(PageRenderProblem.UnreadableContent, name,
                        $"The content a render inflates is capped at {MaximumContentLength} bytes, and this form's was cut short.");
                }

                if (damaged)
                {
                    _sink.Report(PageRenderProblem.InvalidValue, name,
                        "The content is damaged, and is drawn only as far as the damage.");
                }

                content = ParsedContent.Of(bytes);
            }
            else
            {
                content = null;
            }

            _formContent[key] = content;
        }

        return content;
    }

    /// <summary>
    /// An image XObject's samples, decoded the first time it is drawn in this render and kept for
    /// the rest of it. Null where it cannot be decoded, which is reported the first time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A page that draws one image many times, as a tiled background does, decodes it once. A few
    /// kilobytes of Flate can stand for an image of 2^28 samples, which costs seconds and a
    /// gigabyte to decode, so decoding it again for each <c>Do</c> is a cost the file chooses. A
    /// stencil mask is kept too: what is decoded is its coverage, and the colour it is painted in
    /// is the fill colour at each draw.
    /// </para>
    /// <para>
    /// The samples kept are bounded by <see cref="MaximumImageBytesKept"/>, so that a page of many
    /// large images drawn once each does not hold all of them to the end of the render. One that
    /// does not fit is decoded at each draw, as every image was before. An image of at most
    /// <see cref="SmallImageBytes"/> is kept against a budget of its own,
    /// <see cref="MaximumSmallImageBytesKept"/>, so that large images that have filled the first
    /// do not make a tile of one sample decode at each of its thousand draws.
    /// </para>
    /// <para>
    /// A JPX image is decoded no larger than it is drawn, which <see cref="PageImages.JpxReductionFor"/>
    /// works out from the current transform, and what is kept of it serves a later draw only as
    /// large again or smaller. A larger draw decodes it again and keeps that instead.
    /// </para>
    /// <para>
    /// An image whose <c>/ColorSpace</c> names a space of the resources is not kept: two forms can
    /// draw it with different resources, and so in different colours. One in a device space is
    /// kept apart for each set of default colour spaces it is drawn under, for the same reason.
    /// </para>
    /// <para>
    /// An image in a space drawn through a profile is kept for each rendering intent it is drawn
    /// under, its own <c>/Intent</c> or else the graphics state's. Every other image is kept once.
    /// </para>
    /// </remarks>
    private PageImage ImageOf(PdfDictionary image, string name)
    {
        var key = ReferenceIdentity.KeyOf(image);

        // Only a render with colour management has colours the intent changes, so only it reads
        // the image's own /Intent before it knows whether the image is kept.
        var intent = _color.IsManaged ? PageImages.IntentOf(image, State.Intent) : default;

        // A recorded cell or group may be drawn larger than it is recorded, so it is decoded whole.
        var reduction = _isRecording ? 0 : PageImages.JpxReductionFor(image, State.Ctm);
        var isKept = _context.Images.TryGet(key, _resources.Defaults, intent, out var kept);
        if (isKept && (kept.Reduction <= reduction || reduction <= kept.FailsAt))
            return kept.Samples;

        var samples = PageImages.ReadXObject(image, name, _resources, _device.Device, _context, intent, reduction,
            out var isIntentSensitive, out var reduced);

        // A larger draw that could not be decoded draws the smaller one that could, and is not tried
        // again at its size or larger. A failed read does not say whether the intent matters, so the
        // samples stay where they were kept.
        if (samples == null && isKept && kept.Samples != null)
        {
            _context.Images.Keep(key, _resources.Defaults, kept.Under, kept with { FailsAt = Math.Max(kept.FailsAt, reduction) });
            return kept.Samples;
        }

        if (!PageImages.NamesAResourceSpace(image)
            && TryReserveImageBytes(samples?.Data.Length ?? 0, isKept ? kept.Samples?.Data.Length ?? 0 : 0))
        {
            // An image the intent does not change is kept once, and one it does once for each intent,
            // so what is replaced is always what was found.
            PageRenderingIntent? under = isIntentSensitive ? intent : null;
            _context.Images.Keep(key, _resources.Defaults, under, new KeptImage(samples, reduced, under));
        }

        return samples;
    }

    /// <summary>
    /// Whether the budget of kept samples has room for an image of so many bytes, taking it if so,
    /// with the bytes of the image it replaces given back first.
    /// </summary>
    private bool TryReserveImageBytes(int bytes, int replacing)
    {
        Count(replacing, -1);
        if (bytes <= SmallImageBytes
                ? _context.SmallImageBytesKept + bytes <= MaximumSmallImageBytesKept
                : _context.ImageBytesKept + bytes <= MaximumImageBytesKept)
        {
            Count(bytes, 1);
            return true;
        }

        Count(replacing, 1);
        return false;

        void Count(int count, int sign)
        {
            if (count <= SmallImageBytes)
                _context.SmallImageBytesKept += sign * count;
            else
                _context.ImageBytesKept += sign * count;
        }
    }

    /// <summary><c>BDC</c>: opens a sequence, hidden where it is in optional content that is switched off.</summary>
    private void BeginMarkedContent(COperator op)
    {
        var hidden = Operands.NameFromEnd(op, 1) == "/OC" && Operands.NameFromEnd(op, 0) is { } name
                     && IsHidden(_resources.Lookup("/Properties", name));
        if (_observer != null)
            ObserveMarkedContent(op);
        PushMarkedContent(hidden);
    }

    /// <summary><c>BMC</c>: opens a sequence that has no properties.</summary>
    private void BeginUnmarkedContent(COperator op)
    {
        _observer?.BeginMarkedContent(Operands.NameFromEnd(op, 0), null, null);
        PushMarkedContent(hidden: false);
    }

    /// <summary>
    /// Tells the observer of a <c>BDC</c>, with the <c>/ActualText</c> and <c>/MCID</c> of its
    /// property list whichever way the content gives it.
    /// </summary>
    private void ObserveMarkedContent(COperator op)
    {
        var (inline, at) = _inlineProperties;
        if (op.Operands.Count >= 2 && op.Operands[0] is CName tag)
        {
            var properties = Operands.NameFromEnd(op, 0) is { } name ? _resources.Lookup("/Properties", name) : null;
            var actualText = properties != null && properties.Elements.TryGetString("/ActualText", out var declared) ? declared : null;
            int? mcid = properties != null && PdfItemValues.TryGetNumber(properties.Elements["/MCID"], out var id) ? (int)id : null;
            _observer.BeginMarkedContent(tag.Name, actualText, mcid);
        }
        else if (inline != null && at == _sink.OperatorIndex - 1 && inline.Operands.Count >= 2
                 && inline.Operands[0] is CName inlineTag && inline.Operands[1] is CString dictionary)
        {
            var (actualText, mcid) = InlineMarkedContentProperties.Read(dictionary.Value);
            _observer.BeginMarkedContent(inlineTag.Name, actualText, mcid);
        }
        else
        {
            _observer.BeginMarkedContent(op.Operands.Count > 0 ? Operands.NameFromEnd(op, op.Operands.Count - 1) : null, null, null);
        }
    }

    private void PushMarkedContent(bool hidden)
    {
        _marked.Push(hidden);
        if (hidden)
            _hiddenMarks++;
        _device.Hidden = _hiddenMarks > 0;
    }

    /// <summary><c>EMC</c>. One with no sequence open in the stream is reported and does nothing.</summary>
    private void EndMarkedContent(bool report)
    {
        if (_marked.Count == 0)
        {
            if (report)
                _sink.Report(PageRenderProblem.OperatorOutOfPlace, "EMC", "A marked-content sequence is ended where none is open.");
            return;
        }

        _observer?.EndMarkedContent();
        if (_marked.Pop())
            _hiddenMarks--;
        _device.Hidden = _hiddenMarks > 0;
    }

    /// <summary>
    /// Whether content belongs to optional content the render switches off.
    /// </summary>
    /// <param name="membership">What an <c>/OC</c> names, or null where there is none.</param>
    private bool IsHidden(PdfDictionary membership)
    {
        if (membership == null || _observer != null)
            return false;

        // Never throws, so neither a content operator nor an annotation can be undone by a
        // malformed /OCProperties. Once reading it fails the document is taken to have none, and
        // that answer is kept, so the failure is reported once and the read not repeated.
        try
        {
            if (_context.OptionalContent == null)
            {
                _context.OptionalContent = OptionalContent.Of(_context.Document, _context.OptionalContentSelection,
                    out var problem);
                if (problem != null)
                    _sink.Report(PageRenderProblem.InvalidValue, "/OC", problem);
            }

            return _context.OptionalContent.Hides(membership);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex) && ex is not UnsetSeamException)
        {
            _context.OptionalContent = OptionalContent.Of(null, null, out _);
            _sink.Report(PageRenderProblem.InvalidValue, "/OC",
                "The document's optional content could not be read. Nothing is taken to be hidden. " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// A form's <c>/Matrix</c>: the identity where it has none, and false where it is not six
    /// numbers. It is an array in a file and a literal in a form this library has just made.
    /// </summary>
    private static bool TryReadMatrix(PdfDictionary form, out XMatrix matrix)
    {
        matrix = XMatrix.Identity;
        if (PdfItemValues.IsNull(form.Elements["/Matrix"]))
            return true;

        try
        {
            matrix = form.Elements.GetMatrix("/Matrix");
            return IsFinite(matrix);
        }
        catch (InvalidCastException)
        {
            return false;
        }
    }

    private static bool TryReadBox(PdfDictionary form, out XRect box)
    {
        var stated = PdfPageResizer.RectangleOf(form, "/BBox");
        if (stated == null || !double.IsFinite(stated.X1 + stated.Y1 + stated.X2 + stated.Y2))
        {
            box = default;
            return false;
        }

        box = new XRect(Math.Min(stated.X1, stated.X2), Math.Min(stated.Y1, stated.Y2),
            Math.Abs(stated.X2 - stated.X1), Math.Abs(stated.Y2 - stated.Y1));
        return true;
    }

    /// <summary><c>BI</c>, which the parser reads with its data up to <c>EI</c> as one operator.</summary>
    private void DrawInlineImage(COperator op)
    {
        if (op is CInlineImage image && !_device.Hidden && _observer == null)
            DrawImage(PageImages.ReadInline(image, _resources, _device.Device, _context, State.Intent));
    }

    /// <summary>
    /// Draws an image in the unit square a PDF draws every image in. Null is an image that could
    /// not be decoded and has been reported.
    /// </summary>
    private void DrawImage(PageImage image)
    {
        if (image == null)
            return;

        // Sample coordinates, rows from the top, to the unit square with y upwards.
        var samplesToUser = new XMatrix(1.0 / image.Width, 0, 0, -1.0 / image.Height, 0, 1);
        var transform = XMatrix.Multiply(samplesToUser, State.Ctm);
        if (IsFinite(transform))
            _device.DrawImage(image, transform, State.FillPaint);
    }

    /// <summary><c>gs</c>.</summary>
    private void SetExtGState(COperator op)
    {
        var name = Operands.NameFromEnd(op, 0);
        if (name == null)
        {
            WrongOperands(op);
            return;
        }

        var parameters = _resources.Lookup("/ExtGState", name);
        if (parameters == null)
        {
            _sink.Report(PageRenderProblem.MissingResource, name, "The resources hold no graphics state dictionary of that name.");
            return;
        }

        var elements = parameters.Elements;
        if (PdfItemValues.TryGetNumber(elements["/LW"], out var width))
            SetLineWidth(width, "/LW");
        if (PdfItemValues.TryGetNumber(elements["/LC"], out var cap))
            SetLineCap(cap, "/LC");
        if (PdfItemValues.TryGetNumber(elements["/LJ"], out var join))
            SetLineJoin(join, "/LJ");
        if (PdfItemValues.TryGetNumber(elements["/ML"], out var limit))
            SetMiterLimit(limit, "/ML");
        if (elements.GetArray("/D") is { } dash)
            SetDashOf(dash);
        if (PdfItemValues.TryGetNumber(elements["/CA"], out var strokeAlpha))
            State.StrokeAlpha = new PagePaint(0, 0, 0, strokeAlpha).Alpha;
        if (PdfItemValues.TryGetNumber(elements["/ca"], out var fillAlpha))
            State.FillAlpha = new PagePaint(0, 0, 0, fillAlpha).Alpha;
        if (elements.GetArray("/Font") is { } font)
            SetFontOf(font, name);
        if (PdfItemValues.TryGetName(PdfReference.Dereference(elements["/RI"]), out var intent))
            SetRenderingIntent(intent);

        if (_observer != null)
            return;

        if (PdfItemValues.TryGetBoolean(elements["/AIS"], out var alphaIsShape))
            State.AlphaIsShape = alphaIsShape;
        if (PdfItemValues.TryGetBoolean(elements["/TK"], out var textKnockout))
            State.TextKnockout = textKnockout;
        if (!PdfItemValues.IsNull(elements["/BM"]))
            SetBlendMode(elements["/BM"]);
        if (!PdfItemValues.IsNull(elements["/SMask"]))
            SetSoftMask(elements["/SMask"]);
    }

    /// <summary><c>/D</c>: an array of the dash pattern and the phase.</summary>
    private void SetDashOf(PdfArray dash)
    {
        if (dash.Elements.Count != 2 || PdfReference.Dereference(dash.Elements[0]) is not PdfArray lengths
                                     || !PdfItemValues.TryGetNumber(dash.Elements[1], out var phase))
        {
            Invalid("/D", "A dash is an array of lengths and a phase.");
            return;
        }

        var pattern = new double[lengths.Elements.Count];
        for (var index = 0; index < pattern.Length; index++)
        {
            if (!PdfItemValues.TryGetNumber(lengths.Elements[index], out pattern[index]))
            {
                Invalid("/D", "A dash is an array of lengths and a phase.");
                return;
            }
        }

        SetDash(pattern, phase, "/D");
    }

    /// <summary><c>/Font</c>: an array of a font dictionary and a size, as <c>Tf</c> names them.</summary>
    private void SetFontOf(PdfArray font, string name)
    {
        if (font.Elements.Count != 2 || PdfReference.Dereference(font.Elements[0]) is not PdfDictionary dictionary
                                     || !PdfItemValues.TryGetNumber(font.Elements[1], out var size))
        {
            Invalid("/Font", "A font in a graphics state dictionary is an array of a font and a size.");
            return;
        }

        State.FontName = name;
        State.FontSize = size;
        State.Font = _fonts.For(dictionary, _glyphSources);
    }
}
