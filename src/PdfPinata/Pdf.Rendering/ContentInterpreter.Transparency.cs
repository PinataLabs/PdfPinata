using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

internal sealed partial class ContentInterpreter
{
    /// <summary>
    /// How many forms are looked through to learn whether a group's content may paint in a
    /// blend mode. A group whose forms run past it is taken to.
    /// </summary>
    internal const int MaximumFormsScannedForBlendModes = 256;

    private static readonly Dictionary<string, PageBlendMode> BlendModes = new()
    {
        ["/Normal"] = PageBlendMode.Normal,
        ["/Compatible"] = PageBlendMode.Normal,
        ["/Multiply"] = PageBlendMode.Multiply,
        ["/Screen"] = PageBlendMode.Screen,
        ["/Overlay"] = PageBlendMode.Overlay,
        ["/Darken"] = PageBlendMode.Darken,
        ["/Lighten"] = PageBlendMode.Lighten,
        ["/ColorDodge"] = PageBlendMode.ColorDodge,
        ["/ColorBurn"] = PageBlendMode.ColorBurn,
        ["/HardLight"] = PageBlendMode.HardLight,
        ["/SoftLight"] = PageBlendMode.SoftLight,
        ["/Difference"] = PageBlendMode.Difference,
        ["/Exclusion"] = PageBlendMode.Exclusion,
        ["/Hue"] = PageBlendMode.Hue,
        ["/Saturation"] = PageBlendMode.Saturation,
        ["/Color"] = PageBlendMode.Color,
        ["/Luminosity"] = PageBlendMode.Luminosity
    };

    /// <summary>
    /// A soft mask dictionary as it was read: everything of a <see cref="PageSoftMask"/> but
    /// where the content stood when it set it.
    /// </summary>
    internal sealed class ReadSoftMask(PageSoftMaskKind kind, PagePicture group, PagePaint backdrop, byte[] transfer)
    {
        /// <summary>How many groups a device has open at once while it draws the mask, the mask's own counted.</summary>
        internal int Depth => 1 + group.Depth;

        internal PageSoftMask At(XMatrix transform) => new(kind, group, transform, backdrop, transfer);
    }

    /// <summary>
    /// <c>/BM</c>: a name, or an array of names of which the first that is known is the mode.
    /// </summary>
    private void SetBlendMode(PdfItem item)
    {
        item = PdfReference.Dereference(item);
        if (item is PdfArray modes)
        {
            foreach (var mode in modes.Elements)
            {
                if (PdfItemValues.TryGetName(mode, out var listed) && BlendModes.TryGetValue(listed, out var known))
                {
                    State.BlendMode = known;
                    return;
                }
            }
        }
        else if (PdfItemValues.TryGetName(item, out var name) && BlendModes.TryGetValue(name, out var known))
        {
            State.BlendMode = known;
            return;
        }

        State.BlendMode = PageBlendMode.Normal;
        _sink.Report(PageRenderProblem.UnsupportedFeature, "/BM",
            "The blend mode is none this version knows. What is painted in it is drawn as Normal.");
    }

    /// <summary><c>/SMask</c>: <c>/None</c>, or a dictionary, which is placed by the transform in force now.</summary>
    private void SetSoftMask(PdfItem item)
    {
        item = PdfReference.Dereference(item);
        if (PdfItemValues.TryGetName(item, out var name) && name == "/None")
            State.SoftMask = null;
        else if (item is PdfDictionary dictionary)
            State.SoftMask = SoftMaskOf(dictionary)?.At(State.Ctm);
        else
            Invalid("/SMask", "A soft mask is /None or a dictionary.");
    }

    /// <summary>
    /// A soft mask dictionary, read the first time a <c>gs</c> sets it in this render and kept for
    /// the rest of it. Null where it cannot be read or is too deep to use here, which is
    /// reported, and nothing is then masked.
    /// </summary>
    /// <remarks>
    /// A mask kept from an earlier <c>gs</c> was read at the depth it was first set at, and may
    /// itself be drawn through masks kept before it. So its depth is counted again where it is
    /// used, or a chain of masks, each drawn through the last, would open a layer for every one.
    /// </remarks>
    private ReadSoftMask SoftMaskOf(PdfDictionary dictionary)
    {
        var key = ReferenceIdentity.KeyOf(dictionary);
        if (!_context.SoftMasks.TryGet(key, _resources.Defaults, default, out var read))
        {
            read = ReadMask(dictionary, out var settled);
            if (settled && _context.SoftMasks.Count < RenderContext.MaximumShaders)
                _context.SoftMasks.Keep(key, _resources.Defaults, null, read);
        }

        if (read != null && _context.GroupDepth + read.Depth > RenderContext.MaximumGroupDepth)
        {
            _sink.Report(PageRenderProblem.LimitReached, "/SMask",
                "The soft mask is drawn through more masks and groups, one inside another, than are composed. What is painted under it is drawn unmasked.");
            return null;
        }

        return read;
    }

    /// <param name="dictionary">The soft mask dictionary.</param>
    /// <param name="settled">
    /// False where the mask was not read because of where it was asked for, inside itself or too
    /// deep, and may be read from somewhere else.
    /// </param>
    private ReadSoftMask ReadMask(PdfDictionary dictionary, out bool settled)
    {
        const string Unmasked = " What is painted under it is drawn unmasked.";
        settled = true;

        var kind = dictionary.Elements.GetNameOrEmpty("/S");
        var form = dictionary.Elements.GetDictionary("/G");
        if (kind is not ("/Alpha" or "/Luminosity") || form == null || !TryReadMatrix(form, out var matrix)
            || !TryReadBox(form, out var box))
        {
            _sink.Report(PageRenderProblem.InvalidValue, "/SMask",
                "A soft mask has an /S of /Alpha or /Luminosity and a /G that is a form with a /BBox." + Unmasked);
            return null;
        }

        if (_context.GroupDepth >= RenderContext.MaximumGroupDepth || !_context.Forms.TryEnter(form))
        {
            settled = false;
            _sink.Report(PageRenderProblem.LimitReached, "/SMask",
                "The soft mask is drawn from itself, or masks, groups and forms are nested too deep or drawn too often." + Unmasked);
            return null;
        }

        _context.GroupDepth++;
        var outer = kind == "/Luminosity" ? _context.UseUnproofed() : null;
        try
        {
            var content = ContentOf("/SMask", form);
            if (content == null)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, "/SMask",
                    "The soft mask's content could not be decoded." + Unmasked);
                return null;
            }

            // The content is recorded as it is drawn, whatever the /K of the mask's own group
            // says, which is what Ghostscript does. A knockout group inside it knocks out.
            var group = Record(_context, content, _resources.ForForm(form), _sink.Stream + "/SMask",
                matrix, box, lockedColor: null);
            return kind == "/Luminosity"
                ? new ReadSoftMask(PageSoftMaskKind.Luminosity, group, BackdropOf(dictionary, form), TransferOf(dictionary))
                : new ReadSoftMask(PageSoftMaskKind.Alpha, group, default, TransferOf(dictionary));
        }
        finally
        {
            if (outer != null)
                _context.Restore(outer);
            _context.GroupDepth--;
            _context.Forms.Leave(form);
        }
    }

    /// <summary>
    /// <c>/BC</c>: the colour a luminosity mask's group is drawn over, in the group's <c>/CS</c>.
    /// Black where there is none, whatever black is in that space.
    /// </summary>
    private PagePaint BackdropOf(PdfDictionary dictionary, PdfDictionary form)
    {
        var stated = form.Elements.GetDictionary("/Group")?.Elements["/CS"];
        var space = PdfItemValues.IsNull(stated) ? null : ColorSpaces.Resolve(stated, _context);
        if (PdfItemValues.IsNull(dictionary.Elements["/BC"]))
            return space?.InitialColor(State.Intent) ?? new PagePaint(0, 0, 0);

        var components = PdfFunction.Numbers(dictionary.Elements["/BC"]);
        space ??= components?.Length switch
        {
            1 => _context.Color.DeviceGray,
            3 => _context.Color.DeviceRgb,
            4 => _context.Color.DeviceCmyk,
            _ => null
        };

        if (components == null || space == null || space.ComponentCount != components.Length)
        {
            _sink.Report(PageRenderProblem.InvalidValue, "/BC",
                "A soft mask's backdrop is a colour of its group's colour space. Black is used.");
            return new PagePaint(0, 0, 0);
        }

        return space.ToRgb(components, State.Intent);
    }

    /// <summary>
    /// <c>/TR</c> as a table of 256, or null where the mask's values are used as they are:
    /// <c>/Identity</c>, none, and a function that cannot be read, which is reported.
    /// </summary>
    private byte[] TransferOf(PdfDictionary dictionary)
    {
        var item = PdfReference.Dereference(dictionary.Elements["/TR"]);
        if (PdfItemValues.IsNull(item) || PdfItemValues.TryGetName(item, out _))
            return null;

        var function = _context.Functions.Read(item, "/TR");
        if (function == null)
            return null;

        if (function.InputCount != 1 || function.OutputCount != 1)
        {
            _sink.Report(PageRenderProblem.InvalidValue, "/TR",
                "A soft mask's transfer function takes one number and gives one. The mask is used as it is.");
            return null;
        }

        var table = new byte[256];
        Span<double> input = stackalloc double[1];
        Span<double> output = stackalloc double[1];
        for (var value = 0; value < table.Length; value++)
        {
            input[0] = value / 255.0;
            function.Evaluate(input, output);
            table[value] = (byte)Math.Round(new PagePaint(0, 0, 0, output[0]).Alpha * 255);
        }

        return table;
    }

    /// <summary>
    /// A form that is a transparency group, as it is to be composed where it is drawn now.
    /// </summary>
    /// <param name="Asked">How the group is laid down, or null where it needs no group on the device.</param>
    /// <param name="HasForeignSpace">Whether its blending colour space is one the group is not composed in.</param>
    private sealed record FormGroup(PageGroup Asked, bool HasForeignSpace);

    /// <summary>What <see cref="BeginFormGroup"/> began, for <see cref="EndFormGroup"/> to end.</summary>
    /// <param name="OnDevice">Whether a group was begun on the device.</param>
    /// <param name="Counted">Whether the group counts towards <see cref="RenderContext.GroupDepth"/>.</param>
    /// <param name="WasInKnockout">What <see cref="_inKnockout"/> was before the group.</param>
    /// <param name="WasUnderKnockout">What <see cref="PaintRouter.InKnockout"/> was before the group.</param>
    /// <param name="OuterColor">What <see cref="UseGroupColor"/> answered.</param>
    private readonly record struct BegunGroup(bool OnDevice, bool Counted, bool WasInKnockout, bool WasUnderKnockout,
        RenderContext.ColorScope OuterColor = null);

    // Whether the content being drawn is the content of a knockout group, where every group is
    // one object of it and is composed as one, however plain.
    private bool _inKnockout;

    // How many groups this interpreter is recording to offer whole. What is drawn inside one is
    // recorded with it, groups included.
    private int _groupsRecording;

    /// <summary>
    /// Reads how a form that is a transparency group is to be composed, from its <c>/Group</c>
    /// and from the alpha, the blend mode and the soft mask in force. Null where the form is no
    /// transparency group.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A group is drawn on its own from a graphics state with both alphas at 1, the blend mode
    /// Normal and no soft mask, and is then laid down once in the blend mode, at the nonstroking
    /// alpha and through the soft mask in force where it is drawn (ISO 32000-1 11.6.6).
    /// </para>
    /// <para>
    /// <b>Most groups need no layer.</b> One laid down opaque, as Normal and unmasked is the same
    /// picture as its content drawn straight onto the page, unless it knocks out, or is isolated
    /// and paints in a blend mode, which would then find nothing to blend with, or is an object
    /// of a knockout group, which replaces what is under it as one thing. A producer such as
    /// cairo makes every form a group, so that case is the common one and costs nothing.
    /// </para>
    /// <para>
    /// <b>Isolation is asked for only where it shows.</b> It only changes what a blend mode
    /// inside the group blends with, so a group that paints in none is handed over as isolated
    /// whatever it says, which a device composes exactly and for less.
    /// </para>
    /// </remarks>
    /// <param name="form">The form.</param>
    /// <param name="bounds">The form's <c>/BBox</c> in device space, or null where it has none.</param>
    private FormGroup FormGroupOf(PdfDictionary form, XRect? bounds)
    {
        var attributes = form.Elements.GetDictionary("/Group");
        if (_observer != null || attributes == null || attributes.Elements.GetNameOrEmpty("/S") != "/Transparency")
            return null;

        var state = State;
        var knocksOut = PdfItemValues.TryGetBoolean(attributes.Elements["/K"], out var knockout) && knockout;
        var isolated = PdfItemValues.TryGetBoolean(attributes.Elements["/I"], out var stated) && stated;
        var blends = UsesBlendModes(form);

        // Read before the group is begun: a lazy reference in /CS can throw, and a group the
        // device began would then never be ended.
        var named = isolated ? BlendingSpaceOf(attributes) : NamedSpace.None;
        var space = named == NamedSpace.Gray ? PageBlendingSpace.Gray : PageBlendingSpace.Inherited;

        var straight = !knocksOut && !_inKnockout && state.FillAlpha >= 1 && state.BlendMode == PageBlendMode.Normal
                       && state.SoftMask == null && !(isolated && blends);
        if (straight && space == PageBlendingSpace.Inherited)
            return new FormGroup(null, false);

        // A group that would be drawn straight but for its space needs no layer for that.
        var shaped = state.AlphaIsShape && _device.InKnockout && (state.FillAlpha < 1 || state.SoftMask != null);
        return new FormGroup(
            new PageGroup(state.BlendMode, state.FillAlpha, !straight && (isolated || !blends), knocksOut, state.SoftMask,
                bounds, shaped, space, state.Intent),
            named == NamedSpace.Other);
    }

    /// <summary>
    /// Begins recording a group that is offered to the device whole, and answers what records
    /// it. Null where the group is drawn into as it is begun: one a device composes from content
    /// drawn once, one that is nested too deep, which is reported when it is begun, and any group
    /// inside content that is being recorded already, which is recorded with it.
    /// </summary>
    private PictureRecorder BeginRecording(FormGroup group)
    {
        if (group.Asked?.IsComposedFromItsContent != true || _isRecording || _groupsRecording > 0
            || _context.GroupDepth >= RenderContext.MaximumGroupDepth)
            return null;

        // The render's decoder is this interpreter's guard, which is about to send every call to
        // the recorder, so the recorder decodes through what the guard sends them to now.
        return new PictureRecorder(_device.Device.Target, PictureRecorder.MaximumGroupCalls);
    }

    /// <summary>
    /// Begins a form's group, and puts the graphics state to what a group is drawn from.
    /// </summary>
    /// <remarks>
    /// Where the device begins no group at all, the state is left as it was and the content is
    /// drawn piece by piece, each piece at the alpha, in the mode and under the mask.
    /// </remarks>
    /// <param name="group">The group, or null where the form is none.</param>
    /// <param name="recorded">Whether the content is being recorded, to be offered whole when it ends.</param>
    private BegunGroup BeginFormGroup(FormGroup group, bool recorded)
    {
        var before = new BegunGroup(false, false, _inKnockout, _device.InKnockout);
        if (group == null)
            return before;

        var asked = group.Asked;
        var inItsSpace = true;
        if (asked != null)
        {
            if (recorded)
            {
                _groupsRecording++;
                _context.GroupDepth++;
            }
            else if (!TryCompose(asked, out inItsSpace))
            {
                return before;
            }
            else if (group.HasForeignSpace)
            {
                ReportForeignSpace();
            }

            if (_device.Followed is { } followed)
                followed.Blends |= asked.BlendMode != PageBlendMode.Normal;
            _inKnockout = asked.IsKnockout;
            _device.InKnockout |= asked.IsKnockout;
        }

        var state = State;
        state.FillAlpha = state.StrokeAlpha = 1;
        state.BlendMode = PageBlendMode.Normal;
        state.SoftMask = null;
        return new BegunGroup(asked != null && !recorded, asked != null, before.WasInKnockout, before.WasUnderKnockout,
            asked != null && inItsSpace ? UseGroupColor(asked) : null);
    }

    // In a proof, what a press prints of a gray group is its grays and not the colours they were
    // made of, so those are not proofed where the device proofs the grays. Null where colour is
    // converted as it was.
    private RenderContext.ColorScope UseGroupColor(PageGroup group)
    {
        if (group.BlendingSpace != PageBlendingSpace.Gray || !_device.Device.ProofsGrays)
            return null;

        var before = _context.Color;
        var outer = _context.UseUnproofed();
        if (ReferenceEquals(before, _context.Color))
            return null;

        SelectColorsAgain();
        return outer;
    }

    /// <summary>
    /// Selects the colours in force again, converted as colour is from here on: a group starts with
    /// the colours set before it, or with the one its content is locked to.
    /// </summary>
    private void SelectColorsAgain()
    {
        if (_colorLock != null)
        {
            SelectLockedColorAgain(_colorLock);
            return;
        }

        SelectColorAgain(false, State.FillSpace, State.FillSelection, State.FillComponents);
        SelectColorAgain(true, State.StrokeSpace, State.StrokeSelection, State.StrokeComponents);
    }

    // A cell was given its colour converted both ways. A glyph is locked to the text's fill colour,
    // which the state still holds the selection of.
    private void SelectLockedColorAgain(ColorLock locked)
    {
        var state = State;
        if (locked.Given is { } given)
        {
            state.FillColor = state.StrokeColor = given.Unproofed ?? given.Paint;
            return;
        }

        var intent = state.Intent;
        _colorLock = null;
        state.Intent = locked.Intent;
        try
        {
            SelectColorAgain(false, state.FillSpace, state.FillSelection, state.FillComponents);
            state.StrokeColor = state.FillColor;
        }
        finally
        {
            state.Intent = intent;
            _colorLock = locked;
        }
    }

    private void SelectColorAgain(bool stroking, RenderColorSpace space, ColorSelection selection, double[] components)
    {
        // Neither has colours to convert, and one that cannot be read has been reported.
        if (space.PaintsNothing || space is UnsupportedColorSpace)
            return;

        space = ColorSpaces.ResolveName(selection.Space, selection.Resources, _context);
        if (space is not PatternColorSpace patternSpace)
        {
            if (components != null)
                SetColor(stroking, space, components);
            return;
        }

        if (selection.Pattern is not { } pattern)
        {
            SetColor(stroking, space, RenderPaint.Nothing);
            return;
        }

        var outer = (_resources, _streamSpace);
        (_resources, _streamSpace) = (pattern.Resources, pattern.StreamSpace);
        try
        {
            SetPatternColor(pattern.Operator, stroking, patternSpace);
        }
        finally
        {
            (_resources, _streamSpace) = outer;
        }
    }

    private void ReportForeignSpace() =>
        _sink.Report(PageRenderProblem.UnsupportedFeature, "/CS",
            "A transparency group's blending colour space is not applied. The group is composed in the space it is laid down into.");

    /// <summary>What a group's <c>/CS</c> names, as far as how the group is composed goes.</summary>
    private enum NamedSpace
    {
        /// <summary>Nothing, or a space that cannot be read, which is reported.</summary>
        None,

        /// <summary>DeviceRGB, CalRGB or an ICCBased space of three components: the device's own.</summary>
        Rgb,

        /// <summary>DeviceGray, CalGray or an ICCBased space of one component.</summary>
        Gray,

        /// <summary>
        /// Any other: DeviceCMYK and an ICCBased space of four components, which are not composed
        /// in, and a space no group may be composed in, such as Indexed, Separation or Lab.
        /// </summary>
        Other
    }

    // What a group's /CS names, told by family and not by how many components it has: an
    // Indexed space has one and is no gray. Only an isolated group, and a page's, is composed in
    // a space of its own (ISO 32000-1 11.6.6). A /CS that cannot be read, such as a lazy
    // reference whose object the file does not hold as it says, is reported, and the group is
    // composed as though it named none, as it was before the space was read at all.
    private NamedSpace BlendingSpaceOf(PdfDictionary attributes)
    {
        try
        {
            var stated = attributes.Elements["/CS"];
            if (PdfItemValues.IsNull(stated))
                return NamedSpace.None;

            return ColorSpaces.Resolve(stated, _context).Named switch
            {
                DeviceGrayColorSpace or CalibratedColorSpace { ComponentCount: 1 } or IccBasedColorSpace { ComponentCount: 1 }
                    or ManagedColorSpace { ComponentCount: 1 } => NamedSpace.Gray,
                DeviceRgbColorSpace or CalibratedColorSpace { ComponentCount: 3 } or IccBasedColorSpace { ComponentCount: 3 }
                    or ManagedColorSpace { ComponentCount: 3 } => NamedSpace.Rgb,
                _ => NamedSpace.Other
            };
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex) && ex is not UnsetSeamException)
        {
            _sink.Report(PageRenderProblem.InvalidValue, "/CS",
                "A transparency group's blending colour space cannot be read. The group is composed in the space it is laid down into. "
                + ex.Message);
            return NamedSpace.None;
        }
    }

    /// <summary>
    /// Begins the page's own group where its <c>/Group</c> names a gray blending space, which
    /// everything on the page is then composed in. Any other space but RGB, such as DeviceCMYK,
    /// is not composed in, and is reported once something on the page is composed at all.
    /// </summary>
    /// <remarks>
    /// It is read outside any operator, so what cannot be read is reported here and the page is
    /// drawn as though it named no space.
    /// </remarks>
    /// <param name="page">The page.</param>
    /// <param name="outerColor">What <see cref="UseGroupColor"/> answered.</param>
    /// <returns>Whether a group was begun on the device, which <see cref="EndPageGroup"/> ends.</returns>
    private bool BeginPageGroup(PdfPage page, out RenderContext.ColorScope outerColor)
    {
        outerColor = null;
        if (_observer != null)
            return false;

        PdfDictionary attributes;
        try
        {
            attributes = page.Elements.GetDictionary("/Group");
            if (attributes == null || attributes.Elements.GetNameOrEmpty("/S") != "/Transparency")
                return false;
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex) && ex is not UnsetSeamException)
        {
            _sink.Report(PageRenderProblem.InvalidValue, "/Group",
                "The page's transparency group cannot be read. The page is composed in the device's colour space. " + ex.Message);
            return false;
        }

        var named = BlendingSpaceOf(attributes);
        _device.HasForeignSpace = named == NamedSpace.Other;
        if (named != NamedSpace.Gray)
            return false;

        var asked = new PageGroup(PageBlendMode.Normal, 1, isIsolated: false, isKnockout: false, null, null,
            blendingSpace: PageBlendingSpace.Gray);
        if (_device.Device.TryBeginGroup(asked))
        {
            outerColor = UseGroupColor(asked);
            return true;
        }

        ReportForeignSpace();
        return false;
    }

    private void EndPageGroup(bool begun, RenderContext.ColorScope outerColor)
    {
        _device.HasForeignSpace = false;
        if (outerColor != null)
            _context.Restore(outerColor);
        if (begun)
            _device.Device.EndGroup();
    }

    private void EndFormGroup(BegunGroup begun)
    {
        _inKnockout = begun.WasInKnockout;
        _device.InKnockout = begun.WasUnderKnockout;
        if (begun.OuterColor != null)
            _context.Restore(begun.OuterColor);
        if (!begun.Counted)
            return;

        if (begun.OnDevice)
            _device.Device.EndGroup();
        else
            _groupsRecording--;
        _context.GroupDepth--;
    }

    /// <summary>
    /// Whether what one operator fills and strokes has to be composed as one object to look as it
    /// should: the stroke replaces the fill under it, and the two are then laid down together
    /// (ISO 32000-1 11.7.4.4).
    /// </summary>
    /// <remarks>
    /// False where the fill painted and then the stroke is the same picture: where the stroke is
    /// opaque and Normal, whatever the fill is, and in a knockout group, where each replaces what
    /// is under it already.
    /// </remarks>
    private bool FillAndStrokeIsComposed
    {
        get
        {
            var state = State;
            if (_inKnockout || _observer != null || _device.Hidden || state.FillPaint.IsNothing || state.StrokePaint.IsNothing)
                return false;

            return state.BlendMode != PageBlendMode.Normal || state.SoftMask != null || state.StrokeAlpha < 1
                   || state.StrokePaint.Shaded?.Shader is PageTiling { Cell.IsOpaque: false };
        }
    }

    /// <summary>
    /// Draws what one operator fills and strokes as one object: a knockout group of the two.
    /// </summary>
    /// <remarks>
    /// The standard has each painted in the blend mode and through the soft mask in a group that is
    /// not isolated. An isolated group of the two painted plainly, which is then laid down in that
    /// mode and through that mask, is the same picture, because only one of them is left at any
    /// point, and a device composes it for less. An alpha or a mask that is shape is the exception: it
    /// says how much of the fill the stroke replaces, so both may be left, and each keeps the mask
    /// and the mode.
    /// </remarks>
    /// <param name="paint">Fills and strokes.</param>
    /// <returns>
    /// False where the device does not compose such a group, which is reported. Nothing is drawn
    /// then, and the caller paints the two one over the other.
    /// </returns>
    private bool TryPaintAsOneObject(Action paint)
    {
        var state = State;
        var (mode, mask) = (state.BlendMode, state.SoftMask);
        var (groupMode, groupMask) = state.AlphaIsShape ? (PageBlendMode.Normal, null) : (mode, mask);
        var kept = KeepObjects(new DeviceArea());
        if (!state.AlphaIsShape)
            (state.BlendMode, state.SoftMask) = (PageBlendMode.Normal, null);
        try
        {
            paint();
        }
        finally
        {
            (state.BlendMode, state.SoftMask) = (mode, mask);
            LeaveObjects(kept);
        }

        var workLeft = _context.SoftMaskWorkLeft;
        if (groupMask != null && !_device.TrySpend(groupMask))
            groupMask = null;

        // What is blended in the group is blended with what is under the group.
        var isIsolated = !state.AlphaIsShape || mode == PageBlendMode.Normal;
        _device.NoteComposed();
        var asked = new PageGroup(groupMode, 1, isIsolated, isKnockout: true, groupMask, kept.Bounds);
        if (_device.Device.TryDrawGroup(asked, kept.Recorder.ToPicture(), XMatrix.Identity))
        {
            kept.WasFollowed?.Add(kept.Bounds, mode != PageBlendMode.Normal);
            return true;
        }

        _context.SoftMaskWorkLeft = workLeft;
        _sink.Report(PageRenderProblem.UnsupportedFeature, "/K",
            "The device does not compose what one operator fills and strokes as one object. The stroke is laid over the fill.");
        return false;
    }

    /// <summary>
    /// Draws a group that was recorded: whole where the device takes it so, and otherwise as a
    /// group begun on the device, as asked or plainer, with the picture drawn into it.
    /// </summary>
    /// <returns>
    /// False where the device begins no group at all. Nothing is drawn then, and the caller runs
    /// the form again from the graphics state it is drawn in, which reports it.
    /// </returns>
    private bool TryDrawRecorded(FormGroup group, PagePicture content)
    {
        // A group that paints nothing, as one in optional content that is switched off, leaves
        // what is under it as it was, in whatever mode it would have been laid down.
        if (content.IsEmpty)
            return true;

        var asked = group.Asked;
        if (asked.SoftMask != null && !_device.TrySpend(asked.SoftMask))
            asked = asked.WithoutSoftMask();

        var device = _device.Device;
        _device.NoteComposed();
        _context.GroupDepth++;
        try
        {
            if (device.TryDrawGroup(asked, content, XMatrix.Identity))
            {
            }
            else if (asked.BlendingSpace != PageBlendingSpace.Inherited
                     && device.TryDrawGroup(asked.WithoutBlendingSpace(), content, XMatrix.Identity))
            {
                ReportForeignSpace();
            }
            else
            {
                var lost = asked.BeginOn(device);
                if (lost == GroupLoss.Everything)
                    return false;

                Report(lost);
                try
                {
                    if (!content.Replay(device, XMatrix.Identity))
                    {
                        _sink.Report(PageRenderProblem.UnsupportedFeature, "/Group",
                            "A transparency group holds a group the device composed plainer than it asks, or a shader it drew in one colour.");
                    }
                }
                finally
                {
                    device.EndGroup();
                }
            }
        }
        finally
        {
            _context.GroupDepth--;
        }

        if (group.HasForeignSpace)
            ReportForeignSpace();
        return true;
    }

    /// <summary>
    /// Begins a group on the device: as asked, or else without knockout, or else isolated, each
    /// of which is reported for what it leaves out.
    /// </summary>
    /// <param name="asked">The group.</param>
    /// <param name="inItsSpace">Whether the device composes it in the space it asks for.</param>
    private bool TryCompose(PageGroup asked, out bool inItsSpace)
    {
        inItsSpace = false;
        if (_context.GroupDepth >= RenderContext.MaximumGroupDepth)
        {
            _sink.Report(PageRenderProblem.LimitReached, "/Group",
                "Transparency groups are nested deeper than are composed. What this one draws is drawn piece by piece.");
            return false;
        }

        if (asked.SoftMask != null && !_device.TrySpend(asked.SoftMask))
            asked = asked.WithoutSoftMask();

        _device.NoteComposed();
        var lost = asked.BeginOn(_device.Device);
        if (lost == GroupLoss.Everything && asked.IsOnlyItsBlendingSpace)
        {
            ReportForeignSpace();
            return false;
        }

        Report(lost);
        if (lost == GroupLoss.Everything)
            return false;

        _context.GroupDepth++;
        inItsSpace = !lost.HasFlag(GroupLoss.Space);
        return true;
    }

    private void Report(GroupLoss lost)
    {
        if (lost == GroupLoss.Everything)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/Group",
                "The device does not compose transparency groups. What the form draws is drawn piece by piece, each at the alpha the group is drawn at.");
            return;
        }

        if (lost.HasFlag(GroupLoss.Space))
            ReportForeignSpace();

        if (lost.HasFlag(GroupLoss.Knockout))
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/K",
                "The device does not compose knockout groups. What the group draws is laid one thing over another.");
        }

        if (lost.HasFlag(GroupLoss.Backdrop))
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/Group",
                "The device composes this group only as an isolated one. A blend mode inside it finds nothing under the group to blend with.");
        }
    }

    /// <summary>
    /// Whether a form's content may paint in a blend mode other than Normal, as far as the
    /// graphics state dictionaries of its resources, and of the forms those name, say.
    /// </summary>
    /// <remarks>
    /// It errs towards true: a form with no resources of its own, which draws with those of
    /// whatever draws it, and one whose forms run past
    /// <see cref="MaximumFormsScannedForBlendModes"/>, are both taken to. The glyphs of a Type 3
    /// font and the cell of a pattern are not looked into.
    /// </remarks>
    private bool UsesBlendModes(PdfDictionary form)
    {
        var key = ReferenceIdentity.KeyOf(form);
        if (!_context.BlendModeUse.TryGetValue(key, out var uses))
        {
            var seen = new HashSet<object>(ReferenceIdentity.Instance) { key };
            uses = UsesBlendModes(form, seen);
            _context.BlendModeUse[key] = uses;
        }

        return uses;
    }

    private static bool UsesBlendModes(PdfDictionary form, HashSet<object> seen)
    {
        var resources = form.Elements.GetDictionary(PdfPage.InheritablePageKeys.Resources);
        if (resources == null)
            return true;

        if (resources.Elements.GetDictionary("/ExtGState") is { } states)
        {
            foreach (var item in states.Elements.Values)
            {
                if (PdfReference.Dereference(item) is PdfDictionary state && NamesABlendMode(state.Elements["/BM"]))
                    return true;
            }
        }

        if (resources.Elements.GetDictionary("/XObject") is { } xObjects)
        {
            foreach (var item in xObjects.Elements.Values)
            {
                if (PdfReference.Dereference(item) is not PdfDictionary inner
                    || inner.Elements.GetNameOrEmpty("/Subtype") != "/Form" || !seen.Add(ReferenceIdentity.KeyOf(inner)))
                    continue;

                if (seen.Count > MaximumFormsScannedForBlendModes || UsesBlendModes(inner, seen))
                    return true;
            }
        }

        return false;
    }

    private static bool NamesABlendMode(PdfItem item)
    {
        item = PdfReference.Dereference(item);
        if (item is PdfArray modes)
            return modes.Elements.Count > 0;

        return PdfItemValues.TryGetName(item, out var name) && name is not ("/Normal" or "/Compatible");
    }
}
