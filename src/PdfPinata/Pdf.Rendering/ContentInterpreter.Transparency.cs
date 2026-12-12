using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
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
        try
        {
            var content = ContentOf("/SMask", form);
            if (content == null)
            {
                _sink.Report(PageRenderProblem.UnreadableContent, "/SMask",
                    "The soft mask's content could not be decoded." + Unmasked);
                return null;
            }

            var group = Record(_context, content, _resources.ForForm(form), _sink.Stream + "/SMask",
                matrix, box, lockedColor: null);
            return kind == "/Luminosity"
                ? new ReadSoftMask(PageSoftMaskKind.Luminosity, group, BackdropOf(dictionary, form), TransferOf(dictionary))
                : new ReadSoftMask(PageSoftMaskKind.Alpha, group, default, TransferOf(dictionary));
        }
        finally
        {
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
            1 => _color.DeviceGray,
            3 => _color.DeviceRgb,
            4 => _color.DeviceCmyk,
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
    /// Begins a form that is a transparency group, and answers whether a group was begun on the
    /// device, which <see cref="EndFormGroup"/> is then to end.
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
    /// and paints in a blend mode, which would then find nothing to blend with. A producer such
    /// as cairo makes every form a group, so that case is the common one and costs nothing.
    /// </para>
    /// <para>
    /// <b>Isolation is asked for only where it shows.</b> It only changes what a blend mode
    /// inside the group blends with, so a group that paints in none is handed over as isolated
    /// whatever it says, which a device composes exactly and for less.
    /// </para>
    /// <para>
    /// Where the device begins no group at all, the state is left as it was and the content is
    /// drawn piece by piece, each piece at the alpha, in the mode and under the mask.
    /// </para>
    /// </remarks>
    private bool BeginFormGroup(PdfDictionary form)
    {
        var attributes = form.Elements.GetDictionary("/Group");
        if (_observer != null || attributes == null || attributes.Elements.GetNameOrEmpty("/S") != "/Transparency")
            return false;

        var state = State;
        var knocksOut = PdfItemValues.TryGetBoolean(attributes.Elements["/K"], out var knockout) && knockout;
        var isolated = PdfItemValues.TryGetBoolean(attributes.Elements["/I"], out var stated) && stated;
        var blends = UsesBlendModes(form);

        var straight = !knocksOut && state.FillAlpha >= 1 && state.BlendMode == PageBlendMode.Normal
                       && state.SoftMask == null && !(isolated && blends);

        // Read before the group is begun: a lazy reference in /CS can throw, and a group the
        // device began would then never be ended.
        var foreignSpace = !straight && BlendsOutsideRgb(attributes);
        if (!straight && !TryCompose(new PageGroup(state.BlendMode, state.FillAlpha, isolated || !blends, knocksOut,
                state.SoftMask, bounds: null)))
            return false;

        if (foreignSpace)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/CS",
                "A transparency group's blending colour space is not applied. The group is composed in RGB.");
        }

        state.FillAlpha = state.StrokeAlpha = 1;
        state.BlendMode = PageBlendMode.Normal;
        state.SoftMask = null;
        return !straight;
    }

    // A group is composed in the device's RGB, so one whose /CS is gray or CMYK blends and
    // averages in a space other than its own.
    private bool BlendsOutsideRgb(PdfDictionary attributes)
    {
        var stated = attributes.Elements["/CS"];
        return !PdfItemValues.IsNull(stated) && ColorSpaces.Resolve(stated, _context).ComponentCount != 3;
    }

    private void EndFormGroup(bool composed)
    {
        if (!composed)
            return;

        _device.Device.EndGroup();
        _context.GroupDepth--;
    }

    /// <summary>
    /// Begins a group on the device: as asked, or else without knockout, or else isolated, each
    /// of which is reported for what it leaves out.
    /// </summary>
    private bool TryCompose(PageGroup asked)
    {
        if (_context.GroupDepth >= RenderContext.MaximumGroupDepth)
        {
            _sink.Report(PageRenderProblem.LimitReached, "/Group",
                "Transparency groups are nested deeper than are composed. What this one draws is drawn piece by piece.");
            return false;
        }

        if (asked.SoftMask != null && !_device.TrySpend(asked.SoftMask))
            asked = new PageGroup(asked.BlendMode, asked.Alpha, asked.IsIsolated, asked.IsKnockout, null, null);

        var lost = asked.BeginOn(_device.Device);
        if (lost == GroupLoss.Everything)
        {
            _sink.Report(PageRenderProblem.UnsupportedFeature, "/Group",
                "The device does not compose transparency groups. What the form draws is drawn piece by piece, each at the alpha the group is drawn at.");
            return false;
        }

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

        _context.GroupDepth++;
        return true;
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
