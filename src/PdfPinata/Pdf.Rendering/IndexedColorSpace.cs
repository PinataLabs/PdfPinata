using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// <c>[/Indexed base hival lookup]</c> (ISO 32000-1 8.6.6.3): a colour is one number, an index
/// into a table of colours of the base space.
/// </summary>
/// <remarks>
/// An index is rounded to the nearest whole number and held between 0 and the highest index, and
/// what a table that is too short lacks is read as zero bytes, so every index has an answer. A
/// byte is spread over its component's range, which for a Lab base is not 0 to 1, so a missing
/// byte is the low end of that range and not 0: a* and b* at the bottom of a Lab base's
/// <c>/Range</c>, not neutral. An image reads
/// its samples through <see cref="Lookup"/>, which takes the integer a sample already is.
/// </remarks>
internal sealed class IndexedColorSpace : RenderColorSpace
{
    /// <summary>The most entries a table can have: an index is a byte.</summary>
    internal const int MaximumHighValue = 255;

    private readonly RenderColorSpace _base;
    private readonly byte[] _table;

    // One for each rendering intent it has been asked in, and the first alone unless the base's
    // colours depend on the intent.
    private readonly PagePaint[][] _palettes = new PagePaint[4][];

    internal IndexedColorSpace(RenderColorSpace baseSpace, int highValue, byte[] table)
    {
        _base = baseSpace;
        HighValue = highValue;
        _table = table;
    }

    /// <summary>The highest index there is an entry for, 0 to 255.</summary>
    internal int HighValue { get; }

    internal override int ComponentCount => 1;

    internal override bool PaintsNothing => _base.PaintsNothing;

    internal override bool IsIntentSensitive => _base.IsIntentSensitive;

    /// <summary>The space the table's colours are in.</summary>
    internal RenderColorSpace Base => _base;

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent) =>
        Lookup(EntryOf(components[0]), intent);

    /// <summary>The components in <see cref="Base"/> of the entry a colour in this space names.</summary>
    internal void BaseComponents(double index, Span<double> into) => Entry(EntryOf(index), into);

    private int EntryOf(double index) =>
        double.IsNaN(index) ? 0 : (int)Math.Round(Math.Clamp(index, 0, HighValue), MidpointRounding.AwayFromZero);

    /// <summary>The colour at an index, which may be any integer: one outside the table is held to its ends.</summary>
    internal PagePaint Lookup(int index, PageRenderingIntent intent)
    {
        var palette = _palettes[_base.IsIntentSensitive ? (int)intent : 0] ??= BuildPalette(intent);
        return palette[Math.Clamp(index, 0, HighValue)];
    }

    private PagePaint[] BuildPalette(PageRenderingIntent intent)
    {
        var palette = new PagePaint[HighValue + 1];
        if (_base.BatchFor(intent) is { } conversion && TryConvert(conversion, palette))
            return palette;

        var components = new double[_base.ComponentCount];
        for (var entry = 0; entry < palette.Length; entry++)
        {
            Entry(entry, components);
            palette[entry] = _base.ToRgb(components, intent);
        }

        return palette;
    }

    /// <summary>The whole table through a profile's conversion in one run, which is at most 256 colours.</summary>
    private bool TryConvert(ColorConversion conversion, PagePaint[] palette)
    {
        var count = conversion.ComponentCount;
        Span<double> entry = stackalloc double[count];
        Span<float> components = stackalloc float[palette.Length * count];
        for (var index = 0; index < palette.Length; index++)
        {
            Entry(index, entry);
            for (var component = 0; component < count; component++)
                components[index * count + component] = ColorConversion.Unit(entry[component]);
        }

        Span<float> rgb = stackalloc float[palette.Length * 3];
        if (!conversion.TryRun(components, rgb))
            return false;

        for (var index = 0; index < palette.Length; index++)
            palette[index] = new PagePaint(rgb[index * 3], rgb[index * 3 + 1], rgb[index * 3 + 2]);
        return true;
    }

    private void Entry(int entry, Span<double> into)
    {
        for (var component = 0; component < into.Length; component++)
        {
            var at = entry * into.Length + component;
            var (low, high) = _base.RangeOf(component);
            into[component] = low + (at < _table.Length ? _table[at] : 0) * (high - low) / 255;
        }
    }
}
