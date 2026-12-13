using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Decodes the JPEG 2000 data of a <c>/JPXDecode</c> image to its components, and reports the
/// colour boxes of a JP2 or JPX file without applying them. Page rendering applies ISO 32000-1
/// 8.9.5 itself: whether the image dictionary's <c>/ColorSpace</c> overrides the file's colour,
/// whether the palette applies, and which channel is the soft mask.
/// </summary>
/// <remarks>
/// <para>
/// It is handed to <see cref="PageRendering.Render"/>. A render given none reports each JPX image
/// as <see cref="PageRenderProblem.UnsupportedImage"/> and draws the rest of the page.
/// </para>
/// <para>
/// One instance may serve renders on several threads at once, so it holds no state a decode
/// changes. It is an abstract class and not an interface for the reason
/// <see cref="PageDevice"/> is: a later member arrives as a virtual with a body.
/// </para>
/// </remarks>
[Experimental("PPEXP001")]
public abstract class PageJpxDecoder
{
    /// <summary>Decodes one image.</summary>
    /// <param name="data">
    /// The image stream with its other filters undone: a raw codestream, which starts with
    /// <c>FF 4F</c>, or a JP2 or JPX file, which starts with the signature box.
    /// </param>
    /// <param name="request">The limits of the decode, and how far its resolution may be reduced.</param>
    /// <returns>
    /// The components and colour boxes. Null and any exception mean the same to page rendering:
    /// the image is not drawn, and the render reports <see cref="PageRenderProblem.UnsupportedImage"/>
    /// with the exception's message.
    /// </returns>
    public abstract PageJpxImage Decode(ReadOnlyMemory<byte> data, PageJpxRequest request);
}

/// <summary>What page rendering asks of one decode.</summary>
[Experimental("PPEXP001")]
public sealed class PageJpxRequest
{
    /// <param name="maximumReduction">See <see cref="MaximumReduction"/>.</param>
    /// <param name="maximumSamples">See <see cref="MaximumSamples"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is negative, or the sample count is 0.</exception>
    public PageJpxRequest(int maximumReduction, long maximumSamples)
    {
        if (maximumReduction < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumReduction), maximumReduction, "A reduction is not negative.");
        if (maximumSamples < 1)
            throw new ArgumentOutOfRangeException(nameof(maximumSamples), maximumSamples, "At least one sample is allowed.");

        MaximumReduction = maximumReduction;
        MaximumSamples = maximumSamples;
    }

    /// <summary>
    /// The most resolution levels the decoder may discard, each of which halves the width and the
    /// height, rounding up. Page rendering asks for as many as leave the image no smaller than it
    /// is drawn. A decoder may discard fewer, down to none, and page rendering reads what it did
    /// from the size it answers.
    /// </summary>
    public int MaximumReduction { get; }

    /// <summary>The most samples the components may hold together, at the resolution decoded.</summary>
    public long MaximumSamples { get; }
}

/// <summary>
/// A JPEG 2000 image as a <see cref="PageJpxDecoder"/> answers it: the codestream's components
/// with no colour conversion and no palette applied, and the colour boxes of a JP2 or JPX file as
/// they were found. A raw codestream has no boxes, so every list is empty and there is no palette.
/// </summary>
[Experimental("PPEXP001")]
public sealed class PageJpxImage
{
    /// <param name="width">The width of the image area on the reference grid, at the resolution decoded.</param>
    /// <param name="height">The height of the image area, at the resolution decoded.</param>
    /// <param name="components">The components, in codestream order.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is less than 1.</exception>
    /// <exception cref="ArgumentException">There are no components.</exception>
    public PageJpxImage(int width, int height, IReadOnlyList<PageJpxComponent> components)
    {
        if (width < 1)
            throw new ArgumentOutOfRangeException(nameof(width), width, "An image is at least one sample wide.");
        if (height < 1)
            throw new ArgumentOutOfRangeException(nameof(height), height, "An image is at least one sample high.");
        if (components == null || components.Count == 0)
            throw new ArgumentException("An image has at least one component.", nameof(components));

        Width = width;
        Height = height;
        Components = components;
    }

    /// <summary>The width of the image area, at the resolution decoded.</summary>
    public int Width { get; }

    /// <summary>The height of the image area, at the resolution decoded.</summary>
    public int Height { get; }

    /// <summary>The components, in codestream order.</summary>
    public IReadOnlyList<PageJpxComponent> Components { get; }

    /// <summary>
    /// The image area's left edge on the reference grid (<c>XOsiz</c>), at the resolution decoded.
    /// A component's sample for column x of the image is at
    /// <c>floor((OriginX + x) / HorizontalSeparation) - ceil(OriginX / HorizontalSeparation)</c>.
    /// </summary>
    public int OriginX { get; init; }

    /// <summary>The image area's top edge on the reference grid (<c>YOsiz</c>), at the resolution decoded.</summary>
    public int OriginY { get; init; }

    /// <summary>The colour specification (<c>colr</c>) boxes, in file order.</summary>
    public IReadOnlyList<PageJpxColorSpecification> ColorSpecifications { get; init; } = [];

    /// <summary>The palette (<c>pclr</c>) box, or null.</summary>
    public PageJpxPalette Palette { get; init; }

    /// <summary>
    /// The component mapping (<c>cmap</c>) box: where each channel's values come from, one entry
    /// for each channel. Empty where the file has none.
    /// </summary>
    public IReadOnlyList<PageJpxComponentMapping> ComponentMappings { get; init; } = [];

    /// <summary>The channel definition (<c>cdef</c>) box's entries. Empty where the file has none.</summary>
    public IReadOnlyList<PageJpxChannelDefinition> ChannelDefinitions { get; init; } = [];
}

/// <summary>One decoded component of a JPEG 2000 image.</summary>
[Experimental("PPEXP001")]
public sealed class PageJpxComponent
{
    /// <param name="width">The width in samples.</param>
    /// <param name="height">The height in samples.</param>
    /// <param name="horizontalSeparation">One sample for this many columns of the reference grid (<c>XRsiz</c>).</param>
    /// <param name="verticalSeparation">One sample for this many rows of the reference grid (<c>YRsiz</c>).</param>
    /// <param name="bitDepth">The bit depth, from 1 to 16.</param>
    /// <param name="isSigned">Whether the samples are signed.</param>
    /// <param name="samples">The samples, <paramref name="width"/> to a row, the top row first.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of its range.</exception>
    /// <exception cref="ArgumentException"><paramref name="samples"/> is not one for each position.</exception>
    public PageJpxComponent(int width, int height, int horizontalSeparation, int verticalSeparation, int bitDepth,
        bool isSigned, ReadOnlyMemory<int> samples)
    {
        if (width < 1 || height < 1)
            throw new ArgumentOutOfRangeException(width < 1 ? nameof(width) : nameof(height), "A component is at least one sample wide and high.");
        if (horizontalSeparation < 1 || verticalSeparation < 1)
            throw new ArgumentOutOfRangeException(horizontalSeparation < 1 ? nameof(horizontalSeparation) : nameof(verticalSeparation), "A separation is at least 1.");
        if (bitDepth is < 1 or > 16)
            throw new ArgumentOutOfRangeException(nameof(bitDepth), bitDepth, "A bit depth is from 1 to 16.");
        if (samples.Length != (long)width * height)
            throw new ArgumentException($"A component of {width} by {height} has {(long)width * height} samples, and {samples.Length} were given.", nameof(samples));

        Width = width;
        Height = height;
        HorizontalSeparation = horizontalSeparation;
        VerticalSeparation = verticalSeparation;
        BitDepth = bitDepth;
        IsSigned = isSigned;
        Samples = samples;
    }

    /// <summary>The width in samples.</summary>
    public int Width { get; }

    /// <summary>The height in samples.</summary>
    public int Height { get; }

    /// <summary>One sample for this many columns of the reference grid.</summary>
    public int HorizontalSeparation { get; }

    /// <summary>One sample for this many rows of the reference grid.</summary>
    public int VerticalSeparation { get; }

    /// <summary>The bit depth, from 1 to 16.</summary>
    public int BitDepth { get; }

    /// <summary>
    /// Whether the samples are signed: from -2^(depth-1) to 2^(depth-1)-1, where unsigned ones are
    /// from 0 to 2^depth-1.
    /// </summary>
    public bool IsSigned { get; }

    /// <summary>The samples, <see cref="Width"/> to a row, the top row first.</summary>
    public ReadOnlyMemory<int> Samples { get; }
}

/// <summary>One colour specification (<c>colr</c>) box: an enumerated colour space or an ICC profile.</summary>
[Experimental("PPEXP001")]
public sealed class PageJpxColorSpecification
{
    /// <param name="enumeratedColorSpace">The enumerated colour space, or 0 where the box gives a profile or anything else.</param>
    /// <param name="iccProfile">The ICC profile, or empty.</param>
    /// <param name="precedence">The precedence. Zero in a JP2 file.</param>
    public PageJpxColorSpecification(uint enumeratedColorSpace, ReadOnlyMemory<byte> iccProfile, int precedence)
    {
        EnumeratedColorSpace = enumeratedColorSpace;
        IccProfile = iccProfile;
        Precedence = precedence;
    }

    /// <summary>The enumerated colour space: 16 sRGB, 17 greyscale, 18 sYCC, 12 CMYK, 14 CIELab and so on, or 0.</summary>
    public uint EnumeratedColorSpace { get; }

    /// <summary>
    /// The bytes that follow the enumerated colour space in the box, as they are: for CIELab (14),
    /// the range and offset of L*, a* and b* and the illuminant (ITU-T T.801 M.11.7.4). Empty where
    /// there are none, and then CIELab's are the defaults T.801 gives.
    /// </summary>
    public ReadOnlyMemory<byte> EnumeratedParameters { get; init; }

    /// <summary>
    /// A vendor colour method's bytes (method 4, JPX only), as they are: a UUID of 16 bytes, then
    /// what that vendor defines. Empty for every other method. Page rendering reads none, reports
    /// the box and passes it over.
    /// </summary>
    public ReadOnlyMemory<byte> VendorColorSpace { get; init; }

    /// <summary>The ICC profile the box holds, or empty.</summary>
    public ReadOnlyMemory<byte> IccProfile { get; }

    /// <summary>The precedence: of several boxes, the highest is the one to use.</summary>
    public int Precedence { get; }
}

/// <summary>The palette (<c>pclr</c>) box: a table that maps one index to several columns.</summary>
[Experimental("PPEXP001")]
public sealed class PageJpxPalette
{
    /// <param name="entryCount">The number of entries.</param>
    /// <param name="bitDepths">Each column's bit depth.</param>
    /// <param name="entries">The entries, a value for each column, entry 0 first.</param>
    /// <exception cref="ArgumentException">The entries are not one value for each column of each entry.</exception>
    public PageJpxPalette(int entryCount, IReadOnlyList<int> bitDepths, ReadOnlyMemory<int> entries)
    {
        if (entryCount < 1 || bitDepths == null || bitDepths.Count == 0 || entries.Length != (long)entryCount * bitDepths.Count)
            throw new ArgumentException("A palette has at least one entry and one column, and a value for each column of each entry.", nameof(entries));

        EntryCount = entryCount;
        BitDepths = bitDepths;
        Entries = entries;
    }

    /// <summary>The number of entries.</summary>
    public int EntryCount { get; }

    /// <summary>Each column's bit depth.</summary>
    public IReadOnlyList<int> BitDepths { get; }

    /// <summary>
    /// The entries, <see cref="BitDepths"/>'s count of values to each, entry 0 first. A signed
    /// column's values are as signed, from -2^(depth-1) to 2^(depth-1)-1.
    /// </summary>
    public ReadOnlyMemory<int> Entries { get; }

    /// <summary>Whether each column is signed. Empty, the default, where none is.</summary>
    /// <exception cref="ArgumentException">The list is neither empty nor one for each column.</exception>
    public IReadOnlyList<bool> IsSigned
    {
        get;
        init => field = value == null || value.Count == 0 || value.Count == BitDepths.Count
            ? value ?? []
            : throw new ArgumentException($"A palette of {BitDepths.Count} columns says whether each is signed, and {value.Count} were given.", nameof(value));
    } = [];
}

/// <summary>One entry of the component mapping (<c>cmap</c>) box: where one channel's values come from.</summary>
[Experimental("PPEXP001")]
public readonly struct PageJpxComponentMapping
{
    /// <param name="component">The component the channel reads.</param>
    /// <param name="paletteColumn">The palette column that gives its values, or -1 where they are the component's own.</param>
    public PageJpxComponentMapping(int component, int paletteColumn)
    {
        Component = component;
        PaletteColumn = paletteColumn;
    }

    /// <summary>The component the channel reads.</summary>
    public int Component { get; }

    /// <summary>The palette column that gives the channel's values, or -1 where they are the component's own.</summary>
    public int PaletteColumn { get; }
}

/// <summary>One entry of the channel definition (<c>cdef</c>) box.</summary>
[Experimental("PPEXP001")]
public readonly struct PageJpxChannelDefinition
{
    /// <param name="channel">The channel: a component, or an entry of the component mapping where the file has a palette.</param>
    /// <param name="type">What the channel is.</param>
    /// <param name="association">0 for the whole image, 1 to n for the colour space's nth colour, or 65535 for none.</param>
    public PageJpxChannelDefinition(int channel, PageJpxChannelType type, int association)
    {
        Channel = channel;
        Type = type;
        Association = association;
    }

    /// <summary>The channel.</summary>
    public int Channel { get; }

    /// <summary>What the channel is.</summary>
    public PageJpxChannelType Type { get; }

    /// <summary>0 for the whole image, 1 to n for the colour space's nth colour, or 65535 for none.</summary>
    public int Association { get; }
}

/// <summary>What a channel of a JPEG 2000 image is.</summary>
[Experimental("PPEXP001")]
public enum PageJpxChannelType
{
    /// <summary>A colour.</summary>
    Color = 0,

    /// <summary>Opacity, with the colours stored as they are.</summary>
    Opacity = 1,

    /// <summary>Opacity, with the colours stored multiplied by it.</summary>
    PremultipliedOpacity = 2,

    /// <summary>Not said.</summary>
    Unspecified = 65535
}
