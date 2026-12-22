using System;
using System.Collections.Generic;
using PdfPinata.Pdf.Rendering;
using PinataLabs.ImagePastel;
using PinataLabs.ImagePastel.Formats.Jpeg2000;

namespace PdfPinata.Rendering.ImagePastel;

/// <summary>
/// JPEG 2000 (<c>/JPXDecode</c>) images for page rendering, decoded by PinataLabs.ImagePastel's
/// managed JPEG 2000 decoder.
/// </summary>
/// <remarks>
/// <para>
/// Hand one to a render, as <c>PageRenderOptions.JpxDecoder</c> of PdfPinata.Rendering.Skia or as
/// the <c>jpxDecoder</c> argument of <see cref="PageRendering.Render"/>. It answers the components
/// and the colour boxes as the file holds them, and page rendering applies the image dictionary's
/// colour space and masks to them. It is independent of <see cref="IccColorManagement"/>: a JPX
/// image with an ICC profile is drawn through it only where the render has that too.
/// </para>
/// <para>
/// An instance holds no state, so one serves any number of renders on any number of threads.
/// </para>
/// </remarks>
public sealed class JpxDecoder : PageJpxDecoder
{
    /// <summary>The decoder, with at most 1 GiB allocated for one image.</summary>
    public static JpxDecoder Default { get; } = new();

    /// <summary>As <see cref="Default"/>.</summary>
    public JpxDecoder()
        : this(1L << 30)
    {
    }

    /// <param name="maximumMemoryBytes">
    /// The most bytes the decoder allocates for one image, its output and working buffers
    /// together. An image that would need more is not drawn, and is reported.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maximumMemoryBytes"/> is less than 1.</exception>
    public JpxDecoder(long maximumMemoryBytes)
    {
        if (maximumMemoryBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(maximumMemoryBytes), maximumMemoryBytes, "At least one byte is allowed.");
        MaximumMemoryBytes = maximumMemoryBytes;
    }

    /// <summary>The most bytes the decoder allocates for one image.</summary>
    public long MaximumMemoryBytes { get; }

    /// <inheritdoc />
    /// <remarks>
    /// Throws what the decoder throws for data it cannot read: <see cref="InvalidImageContentException"/>
    /// for a malformed codestream, <see cref="NotSupportedException"/> for a feature it does not
    /// decode, and an <see cref="PinataLabs.ImagePastel.Memory.InvalidMemoryOperationException"/> past a limit. Page
    /// rendering reports each and draws the rest of the page.
    /// </remarks>
    public override PageJpxImage Decode(ReadOnlyMemory<byte> data, PageJpxRequest request)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        var isCodestream = data.Length >= 2 && data.Span[0] == 0xFF && data.Span[1] == 0x4F;
        var reduction = request.MaximumReduction == 0 ? 0 : Math.Min(request.MaximumReduction, CodestreamLevels.Fewest(data.Span));
        Jpeg2000RawImage image;
        try
        {
            image = Decode(data.Span, isCodestream, reduction, request.MaximumSamples);
        }
        catch (InvalidImageContentException) when (reduction > 0)
        {
            // Where the tile-part headers could not be read, a tile may have fewer levels than the
            // main header says, and then no reduction is the one every tile has.
            image = Decode(data.Span, isCodestream, 0, request.MaximumSamples);
        }

        return Converted(image);
    }

    private Jpeg2000RawImage Decode(ReadOnlySpan<byte> data, bool isCodestream, int reduction, long maximumSamples)
    {
        var options = new Jpeg2000RawDecoderOptions
        {
            DiscardLevels = reduction,
            MaxSamples = maximumSamples,
            MaxMemoryBytes = MaximumMemoryBytes
        };
        return isCodestream ? Jpeg2000RawDecoder.DecodeCodestream(data, options) : Jpeg2000RawDecoder.DecodeJp2(data, options);
    }

    private static PageJpxImage Converted(Jpeg2000RawImage image)
    {
        var components = new PageJpxComponent[image.Components.Count];
        for (var index = 0; index < components.Length; index++)
        {
            var component = image.Components[index];
            components[index] = new PageJpxComponent(component.Width, component.Height, component.HorizontalSeparation,
                component.VerticalSeparation, component.BitDepth, component.IsSigned, component.Samples);
        }

        var metadata = image.ColorMetadata;
        var specifications = new List<PageJpxColorSpecification>();
        foreach (var specification in metadata.ColorSpecifications)
        {
            switch (specification.Method)
            {
                case Jpeg2000ColorMethod.Enumerated:
                    specifications.Add(new PageJpxColorSpecification(specification.EnumeratedColorSpace, default, specification.Precedence)
                    {
                        EnumeratedParameters = specification.Data
                    });
                    break;
                case Jpeg2000ColorMethod.RestrictedIcc or Jpeg2000ColorMethod.AnyIcc:
                    specifications.Add(new PageJpxColorSpecification(0, specification.Data, specification.Precedence));
                    break;
                case Jpeg2000ColorMethod.Vendor:
                    specifications.Add(new PageJpxColorSpecification(0, default, specification.Precedence)
                    {
                        VendorColorSpace = specification.Data
                    });
                    break;
            }
        }

        var mappings = new PageJpxComponentMapping[metadata.ComponentMappings.Count];
        for (var index = 0; index < mappings.Length; index++)
        {
            var mapping = metadata.ComponentMappings[index];
            mappings[index] = new PageJpxComponentMapping(mapping.Component, mapping.IsPaletteMapped ? mapping.PaletteColumn : -1);
        }

        var definitions = new PageJpxChannelDefinition[metadata.ChannelDefinitions.Count];
        for (var index = 0; index < definitions.Length; index++)
        {
            var definition = metadata.ChannelDefinitions[index];
            definitions[index] = new PageJpxChannelDefinition(definition.Channel, (PageJpxChannelType)definition.Type, definition.Association);
        }

        var palette = metadata.Palette;
        return new PageJpxImage(image.Width, image.Height, components)
        {
            OriginX = image.OriginX,
            OriginY = image.OriginY,
            ColorSpecifications = specifications,
            Palette = palette == null ? null : new PageJpxPalette(palette.EntryCount, palette.BitDepths, palette.Entries)
            {
                IsSigned = palette.IsSigned
            },
            ComponentMappings = mappings,
            ChannelDefinitions = definitions
        };
    }
}
