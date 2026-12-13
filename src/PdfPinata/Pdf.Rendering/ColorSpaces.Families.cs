using System;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>The families that are resolved through another colour space.</summary>
internal static partial class ColorSpaces
{
    private const int MaximumNesting = 8;

    /// <summary>
    /// The space of an array that opens with the name of a family this file resolves, or null for
    /// any other family.
    /// </summary>
    /// <remarks>
    /// <c>/CalGray</c> and <c>/CalRGB</c> are <see cref="CalibratedColorSpace"/>: their white
    /// point, gamma and matrix are applied, and not through a profile, so colour management does
    /// not change them. A space that states its own calibration is not the output intent's
    /// colours. One whose dictionary cannot be read is reported and is the plain device space.
    /// </remarks>
    private static RenderColorSpace ResolveFamily(string family, PdfArray array, RenderContext context,
        Nesting open) => family switch
    {
        "/CalGray" or "/CalRGB" => ResolveCalibrated(family, array, context),
        "/Indexed" => ResolveIndexed(array, context, open),
        "/ICCBased" => ResolveIccBased(array, context, open),
        "/Separation" or "/DeviceN" => ResolveTintTransform(family, array, context, open),
        "/Lab" => ResolveLab(array, context),
        _ => null
    };

    /// <summary>
    /// <c>[/Lab dictionary]</c>. A <c>/Range</c> that is not two intervals is reported and taken
    /// as the default, -100 to 100 for both a* and b*.
    /// </summary>
    private static RenderColorSpace ResolveLab(PdfArray array, RenderContext context)
    {
        var dictionary = array.Elements.Count > 1 ? PdfReference.Dereference(array.Elements[1]) as PdfDictionary : null;
        var range = PdfFunction.Intervals(dictionary?.Elements["/Range"]);
        if (range?.Length != 4)
        {
            if (dictionary == null || !PdfItemValues.IsNull(dictionary.Elements["/Range"]))
                Invalid(context, "/Lab", "A Lab space is [/Lab dictionary], whose /Range is two intervals. It is read as -100 to 100 for both.");
            range = [-100, 100, -100, 100];
        }

        return context.Color.FromSrgb(new LabColorSpace(range[0], range[1], range[2], range[3]));
    }

    /// <summary>
    /// <c>[/Separation name alternate tintTransform]</c> or
    /// <c>[/DeviceN names alternate tintTransform attributes]</c>. A Separation of the colorant
    /// <c>/None</c> paints nothing, and so does one of either family that cannot be read, as a
    /// shading whose function cannot be read is not drawn.
    /// </summary>
    private static RenderColorSpace ResolveTintTransform(string family, PdfArray array, RenderContext context,
        Nesting open)
    {
        var componentCount = ComponentCountOf(family, array);
        if (array.Elements.Count < 4 || componentCount is < 1 or > PdfFunction.MaximumArity)
        {
            Invalid(context, family, family == "/Separation"
                ? "A Separation space is [/Separation name alternate tintTransform]. This one has too few entries. It paints nothing."
                : "A DeviceN space is [/DeviceN names alternate tintTransform], with 1 to 32 names. This one is not. It paints nothing.");
            return new PaintsNothingColorSpace(componentCount > 0 ? componentCount : -1);
        }

        if (family == "/Separation" && PdfItemValues.TryGetName(array.Elements[1], out var colorant)
                                    && colorant == "/None")
            return new PaintsNothingColorSpace(1);

        var alternate = ResolveNested(array.Elements[2], context, open,
            "What is coloured in the space it is the alternate of is not drawn.");
        if (alternate is UnsupportedColorSpace)
            return new PaintsNothingColorSpace(componentCount);

        // A device alternate may be drawn in a default that is a Separation or a DeviceN space, as
        // Ghostscript draws it; what is not allowed is an alternate the definition names as one.
        var namesADeviceSpace = PdfItemValues.TryGetName(PdfReference.Dereference(array.Elements[2]), out var named)
                                && context.Color.DeviceSpace(named) != null;
        if (!namesADeviceSpace && (alternate is IndexedColorSpace or PatternColorSpace or TintTransformColorSpace
                                   || alternate.PaintsNothing))
        {
            Invalid(context, family,
                "The alternate space is an Indexed, a Pattern, a Separation or a DeviceN space, which cannot be an alternate. It paints nothing.");
            return new PaintsNothingColorSpace(componentCount);
        }

        var tintTransform = context.Functions.Read(array.Elements[3], family);
        if (tintTransform == null)
            return new PaintsNothingColorSpace(componentCount);

        if (tintTransform.InputCount != componentCount || tintTransform.OutputCount != alternate.ComponentCount)
        {
            Invalid(context, family,
                "The tint transform takes a tint of each colorant and answers a colour of the alternate space. This one does not. It paints nothing.");
            return new PaintsNothingColorSpace(componentCount);
        }

        return new TintTransformColorSpace(family, componentCount, alternate, tintTransform, context);
    }

    private static RenderColorSpace ResolveIndexed(PdfArray array, RenderContext context, Nesting open)
    {
        if (array.Elements.Count < 4)
        {
            Invalid(context, "/Indexed", "An Indexed space is [/Indexed base hival lookup]. This one has too few entries.");
            return new UnsupportedColorSpace(1, Fallback);
        }

        var baseSpace = ResolveNested(array.Elements[1], context, open);

        // An unsupported base has been reported already, and what it cannot colour no table can.
        if (baseSpace is UnsupportedColorSpace)
            return new UnsupportedColorSpace(1, Fallback);

        if (baseSpace is IndexedColorSpace || baseSpace.ComponentCount < 1)
        {
            Invalid(context, "/Indexed", "An Indexed space cannot be based on an Indexed or a Pattern space.");
            return new UnsupportedColorSpace(1, Fallback);
        }

        var table = TableOf(PdfReference.Dereference(array.Elements[3]));
        if (table == null)
        {
            Invalid(context, "/Indexed", "The lookup table is neither a string nor a stream that can be read. It is taken as empty.");
            table = [];
        }

        var entrySize = baseSpace.ComponentCount;
        int highValue;
        if (PdfItemValues.TryGetNumber(array.Elements[2], out var number) && !double.IsNaN(number))
        {
            highValue = (int)Math.Clamp(number, 0, IndexedColorSpace.MaximumHighValue);
        }
        else
        {
            Invalid(context, "/Indexed", "The highest index is not a number. It is taken from the length of the lookup table.");
            highValue = Math.Clamp(table.Length / entrySize - 1, 0, IndexedColorSpace.MaximumHighValue);
        }

        if (table.Length < (highValue + 1) * entrySize)
        {
            Invalid(context, "/Indexed", "The lookup table is shorter than the highest index needs. What it lacks is taken as zero bytes, the low end of each component's range.");
        }

        return new IndexedColorSpace(baseSpace, highValue, table);
    }

    private static byte[] TableOf(PdfItem lookup)
    {
        if (PdfItemValues.TryGetBytes(lookup, out var bytes))
            return bytes;
        return lookup is PdfDictionary stream && PdfContentStreams.TryGetContent(stream, out var content)
            ? content
            : null;
    }

    private static RenderColorSpace ResolveIccBased(PdfArray array, RenderContext context, Nesting open)
    {
        var profile = array.Elements.Count > 1 ? PdfReference.Dereference(array.Elements[1]) as PdfDictionary : null;
        if (profile == null)
        {
            Invalid(context, "/ICCBased", "An ICCBased space is [/ICCBased profile], and the profile is a stream. This one has none.");
            return new UnsupportedColorSpace(-1, Fallback);
        }

        var stand = StandInFor(profile, ComponentCountOf("/ICCBased", array), context, open);
        if (stand == null)
        {
            Invalid(context, "/ICCBased", "The profile's /N is not 1, 3 or 4, and it names no alternate that can be used.");
            return new UnsupportedColorSpace(-1, Fallback);
        }

        return new IccBasedColorSpace(context.Color.IccBased(profile, stand) ?? stand);
    }

    /// <summary>
    /// What an ICCBased space is drawn in where its profile is not applied: the alternate, so
    /// long as it can stand in for the profile, or else the device space of <c>/N</c>. Null where
    /// there is neither.
    /// </summary>
    private static RenderColorSpace StandInFor(PdfDictionary profile, int componentCount, RenderContext context,
        Nesting open)
    {
        var alternate = profile.Elements["/Alternate"];
        if (!PdfItemValues.IsNull(alternate))
        {
            var space = ResolveNested(alternate, context, open with { Resources = null },
                "The profile's /N is used in its place when it names a device space.");
            if (space is not UnsupportedColorSpace)
            {
                if (space is IndexedColorSpace || componentCount > 0 && space.ComponentCount != componentCount)
                    Invalid(context, "/ICCBased", "The alternate space cannot stand in for the profile. It is ignored.");
                else
                    return space;
            }
        }

        return componentCount switch
        {
            1 => context.Color.DeviceGray,
            3 => context.Color.DeviceRgb,
            4 => context.Color.DeviceCmyk,
            _ => null
        };
    }

    private static void Invalid(RenderContext context, string family, string message) =>
        context.Sink.Report(PageRenderProblem.InvalidValue, family, message);
}
