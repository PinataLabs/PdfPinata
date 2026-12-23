using System.Collections.Generic;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Turns what content names as a colour space into a <see cref="RenderColorSpace"/>. A new kind
/// of colour space is added here and nowhere in the interpreter.
/// </summary>
internal static partial class ColorSpaces
{
    /// <summary>
    /// The space the operand of <c>cs</c> or <c>CS</c> names: one of the device spaces,
    /// <c>/Pattern</c>, or an entry of the <c>/ColorSpace</c> resources.
    /// </summary>
    /// <returns>The space, or null when the resources hold nothing by that name, which is reported.</returns>
    internal static RenderColorSpace ResolveName(string name, ResourceScope resources, RenderContext context)
    {
        var device = Device(name, resources, context);
        if (device != null)
            return device;

        if (name == "/Pattern")
            return PatternColorSpace.Plain;

        var definition = resources.LookupItem("/ColorSpace", name);
        if (definition == null)
        {
            context.Sink.Report(PageRenderProblem.MissingResource, name, "The resources hold no colour space of that name.");
            return null;
        }

        return ResolveNested(definition, context, new Nesting([], resources));
    }

    /// <summary>
    /// The space a definition describes: the value of a <c>/ColorSpace</c> resource or of an
    /// image's or a shading's <c>/ColorSpace</c>, which is a name or an array that opens with the
    /// family's name. A device space in it is drawn in the default the resources name for it.
    /// </summary>
    /// <returns>
    /// The space. Never null: a definition this version cannot resolve is reported and answered
    /// as an <see cref="UnsupportedColorSpace"/>.
    /// </returns>
    internal static RenderColorSpace Resolve(PdfItem definition, ResourceScope resources, RenderContext context) =>
        ResolveNested(definition, context, new Nesting([], resources));

    /// <summary>
    /// As <see cref="Resolve(PdfItem, ResourceScope, RenderContext)"/>, where a device space is
    /// itself: a transparency group's <c>/CS</c>, which is the space it is composed in and not
    /// colour that is painted.
    /// </summary>
    internal static RenderColorSpace Resolve(PdfItem definition, RenderContext context) =>
        ResolveNested(definition, context, new Nesting([], null));

    /// <summary>
    /// The space colour in a device space is drawn in: the default the resources name for it
    /// (ISO 32000-1 8.6.5.6), or else the device space itself. Null for a name that is not a
    /// device space's.
    /// </summary>
    /// <param name="name">The name, such as <c>/DeviceRGB</c>.</param>
    /// <param name="resources">Where the defaults are named, or null where none apply.</param>
    /// <param name="context">The render.</param>
    internal static RenderColorSpace Device(string name, ResourceScope resources, RenderContext context)
    {
        var device = context.Color.DeviceSpace(name);
        var definition = device == null ? null : resources?.Defaults.For(device.ComponentCount);
        return definition == null ? device : DefaultFor(definition, device, context);
    }

    /// <summary>
    /// The space a default's definition describes, read once a render. A device name in the
    /// definition is the device space itself, so a default never stands in for itself. One that
    /// cannot stand in for the device space, because it has another number of components or is a
    /// space no colour can be given in directly, is reported and passed over (ISO 32000-1 8.6.5.6),
    /// as Ghostscript passes it over.
    /// </summary>
    private static RenderColorSpace DefaultFor(PdfItem definition, RenderColorSpace device, RenderContext context)
    {
        if (!context.DefaultSpaces.TryGetValue(definition, out var space))
        {
            space = ResolveNested(definition, context, new Nesting([], null), "The device space is drawn in its place.");
            if (space is not UnsupportedColorSpace && !CanStandIn(space, device))
            {
                context.Sink.Report(PageRenderProblem.InvalidValue, device.ComponentCount switch
                    {
                        1 => "/DefaultGray",
                        3 => "/DefaultRGB",
                        _ => "/DefaultCMYK"
                    },
                    "A default colour space has as many components as the device space it stands in for, and is not an Indexed or a Pattern space or one that paints nothing. This one is not. The device space is drawn in its place.");
            }

            context.DefaultSpaces.Add(definition, space);
        }

        return CanStandIn(space, device) ? space : device;
    }

    private static bool CanStandIn(RenderColorSpace space, RenderColorSpace device) =>
        space is not (UnsupportedColorSpace or IndexedColorSpace or PatternColorSpace)
        && !space.PaintsNothing && space.ComponentCount == device.ComponentCount;

    /// <summary>What resolving a definition carries into the spaces it is defined in terms of.</summary>
    /// <param name="Arrays">
    /// The arrays being resolved, outermost first: an Indexed space resolves its base and an
    /// ICCBased one its alternate, so a definition that names itself would otherwise never end.
    /// </param>
    /// <param name="Resources">Where the defaults that stand in for a device space are named, or null where none apply.</param>
    private readonly record struct Nesting(List<PdfItem> Arrays, ResourceScope Resources);

    /// <param name="definition">The definition.</param>
    /// <param name="context">The render: where a problem is reported, and what reads a tint transform.</param>
    /// <param name="open">The resolution this one is part of.</param>
    /// <param name="consequence">What an unsupported space is reported to cost the colour it stands for.</param>
    private static RenderColorSpace ResolveNested(PdfItem definition, RenderContext context, Nesting open,
        string consequence = DrawnInBlack)
    {
        definition = PdfReference.Dereference(definition);
        if (PdfItemValues.TryGetName(definition, out var name))
            return Device(name, open.Resources, context) ?? (name == "/Pattern" ? PatternColorSpace.Plain : Unsupported(name, -1, context, consequence));

        if (definition is not PdfArray array || array.Elements.Count == 0
            || !PdfItemValues.TryGetName(array.Elements[0], out var family))
        {
            context.Sink.Report(PageRenderProblem.UnsupportedColorSpace, "",
                "A colour space is neither a name nor an array that opens with one.");
            return new UnsupportedColorSpace(-1, Fallback);
        }

        if (family == "/Pattern")
            return PatternOver(array, open.Resources, context);

        if (open.Arrays.Count >= MaximumNesting || open.Arrays.Exists(item => ReferenceEquals(item, array)))
        {
            context.Sink.Report(PageRenderProblem.InvalidValue, family,
                "A colour space is defined in terms of itself, or nested too deeply to follow. It is drawn in black.");
            return new UnsupportedColorSpace(ComponentCountOf(family, array), Fallback);
        }

        open.Arrays.Add(array);
        try
        {
            return ResolveFamily(family, array, context, open) ?? Device(family, open.Resources, context)
                   ?? Unsupported(family, ComponentCountOf(family, array), context, consequence);
        }
        finally
        {
            open.Arrays.RemoveAt(open.Arrays.Count - 1);
        }
    }

    /// <summary>
    /// <c>[/Pattern base]</c>: the space of an uncoloured tiling pattern's colour. A base that is
    /// itself a pattern space is none, which also keeps a definition from naming itself.
    /// </summary>
    private static PatternColorSpace PatternOver(PdfArray definition, ResourceScope resources, RenderContext context)
    {
        if (definition.Elements.Count < 2)
            return PatternColorSpace.Plain;

        var underlying = PdfReference.Dereference(definition.Elements[1]);
        var named = PdfItemValues.TryGetName(underlying, out var name) ? name
            : underlying is PdfArray inner && inner.Elements.Count > 0
              && PdfItemValues.TryGetName(inner.Elements[0], out var family) ? family : null;
        if (named == "/Pattern")
        {
            context.Sink.Report(PageRenderProblem.InvalidValue, "/Pattern",
                "A pattern colour space is not over another pattern colour space. It is read as having no underlying space.");
            return PatternColorSpace.Plain;
        }

        var space = Resolve(underlying, resources, context);
        var proofed = context.Color;
        var outer = context.UseUnproofed();
        try
        {
            return new PatternColorSpace(space,
                ReferenceEquals(proofed, context.Color) ? null : Resolve(underlying, resources, context));
        }
        finally
        {
            context.Restore(outer);
        }
    }

    /// <summary>What an unsupported space draws in: black, which is what colour starts as.</summary>
    private static PagePaint Fallback => new(0, 0, 0);

    private const string DrawnInBlack = "What it colours is drawn in black.";

    private static UnsupportedColorSpace Unsupported(string family, int componentCount, RenderContext context,
        string consequence = DrawnInBlack)
    {
        context.Sink.Report(PageRenderProblem.UnsupportedColorSpace, family,
            "This colour space is not resolved yet. " + consequence);
        return new UnsupportedColorSpace(componentCount, Fallback);
    }

    /// <summary>
    /// How many numbers a colour of a family takes, so that an <c>sc</c> in a space that cannot
    /// be resolved is still read as a colour of that space and not reported as malformed.
    /// </summary>
    private static int ComponentCountOf(string family, PdfArray definition)
    {
        switch (family)
        {
            case "/Indexed":
            case "/Separation":
            case "/CalGray":
                return 1;

            case "/Lab":
            case "/CalRGB":
                return 3;

            case "/ICCBased":
                var profile = definition.Elements.Count > 1
                    ? PdfReference.Dereference(definition.Elements[1]) as PdfDictionary
                    : null;
                return profile != null && PdfItemValues.TryGetInteger(profile.Elements["/N"], out var n)
                                       && n is 1 or 3 or 4
                    ? n
                    : -1;

            case "/DeviceN":
                return definition.Elements.Count > 1
                       && PdfReference.Dereference(definition.Elements[1]) is PdfArray names
                    ? names.Elements.Count
                    : -1;

            default:
                return -1;
        }
    }
}
