using System;
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Drawing;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// JPEG 2000 (<c>/JPXDecode</c>) images: decoded by the render's <see cref="PageJpxDecoder"/> to
/// their components, and made samples here by ISO 32000-1 8.9.5.
/// </summary>
/// <remarks>
/// <para>
/// An image dictionary's <c>/ColorSpace</c> overrides the colour the file gives. The components
/// are read in it as they are, so an Indexed space reads them as indices and the file's palette is
/// not applied. With no <c>/ColorSpace</c>, the palette and the channel definitions are applied,
/// and the colour is the file's: the <c>colr</c> box of the highest precedence that can be drawn,
/// or else the device space of the number of colour channels. An embedded ICC profile is drawn
/// through the render's colour management where it has one.
/// </para>
/// <para>
/// With <c>/SMaskInData</c> 1 or 2 the file's opacity channel is the soft mask, unless the image
/// also has an <c>/SMask</c>, which is drawn instead. Colours stored multiplied by their opacity,
/// which <c>/SMaskInData</c> 2 or the channel definition says, are divided by it first.
/// <c>/Decode</c> is ignored, as 8.9.5 says.
/// </para>
/// </remarks>
internal static partial class PageImages
{
    /// <summary>How an image's data is still encoded once every filter the core decodes is undone.</summary>
    private enum Codec
    {
        None,
        Jpeg,
        Jpx
    }

    /// <summary>
    /// How many resolution levels a JPX image may lose and still be no smaller than it is drawn
    /// under <paramref name="transform"/>, which maps the unit square to device pixels. 0 for any
    /// other image.
    /// </summary>
    internal static int JpxReductionFor(PdfDictionary image, XMatrix transform)
    {
        if (!IsJpx(image)
            || !PdfItemValues.TryGetNumber(image.Elements["/Width"], out var width)
            || !PdfItemValues.TryGetNumber(image.Elements["/Height"], out var height))
            return 0;

        var drawnWidth = Math.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12);
        var drawnHeight = Math.Sqrt(transform.M21 * transform.M21 + transform.M22 * transform.M22);
        if (!double.IsFinite(drawnWidth) || !double.IsFinite(drawnHeight) || !(width >= 1) || !(height >= 1))
            return 0;

        // Past the level where the image is one sample square, nothing more is lost.
        var reduction = 0;
        while (reduction < 32
               && (width > Math.Pow(2, reduction) || height > Math.Pow(2, reduction))
               && Math.Ceiling(width / Math.Pow(2, reduction + 1)) >= drawnWidth
               && Math.Ceiling(height / Math.Pow(2, reduction + 1)) >= drawnHeight)
            reduction++;
        return reduction;
    }

    /// <summary>Whether an image's last filter is <c>/JPXDecode</c>.</summary>
    private static bool IsJpx(PdfDictionary image)
    {
        var filter = PdfReference.Dereference(image.Elements["/Filter"]);
        if (filter is PdfArray array)
            filter = array.Elements.Count > 0 ? PdfReference.Dereference(array.Elements[array.Elements.Count - 1]) : null;
        return PdfItemValues.TryGetName(filter, out var name) && name == "/JPXDecode";
    }

    /// <summary>Where a channel's values come from: a component, through a palette column or not.</summary>
    private readonly record struct JpxSource(int Component, int PaletteColumn);

    private sealed partial class ImageReader
    {
        private const uint EnumeratedCmyk = 12;
        private const uint EnumeratedCielab = 14;
        private const uint EnumeratedSrgb = 16;
        private const uint EnumeratedGray = 17;
        private const uint EnumeratedSycc = 18;

        /// <summary>How many resolution levels the JPX image read had lost.</summary>
        internal int Reduced { get; private set; }

        private PageImage ReadJpx(PdfDictionary image, byte[] encoded, int width, int height)
        {
            if (PdfItemValues.TryGetBoolean(image.Elements["/ImageMask"], out var isStencil) && isStencil)
            {
                Report(PageRenderProblem.UnsupportedImage, "The stencil mask is JPEG 2000, which a stencil cannot be.");
                return null;
            }

            RenderColorSpace space = null;
            var isIndexed = false;
            if (!PdfItemValues.IsNull(PdfReference.Dereference(image.Elements["/ColorSpace"])))
            {
                space = ColorSpaceOf(image, out isIndexed);
                if (space == null)
                    return null;
            }

            if (!TryUnfilter(image, encoded, ImageSamples.LengthOf(width, height, 4, 16), "The image", out var data, out _)
                || DecodeJpx(data, _reduction, "The image") is not { } decoded)
                return null;

            // A decoder may lose fewer levels than it was allowed: the size it answers says how many.
            while (Reduced < _reduction
                   && ((width - 1 >> Reduced) + 1 > decoded.Width || (height - 1 >> Reduced) + 1 > decoded.Height))
                Reduced++;

            var smaskInData = PdfItemValues.TryGetInteger(image.Elements["/SMaskInData"], out var value) ? value : 0;
            var usesOpacity = smaskInData is 1 or 2 && PdfReference.Dereference(image.Elements["/SMask"]) is not PdfDictionary;
            if (smaskInData is 1 or 2 && !usesOpacity)
                Report(PageRenderProblem.InvalidValue, "The image has an /SMask and an /SMaskInData. The /SMask is drawn, and the opacity in the image is not.");

            if (!TryPlan(image, decoded, space, smaskInData, out var plan))
                return null;

            IsIntentSensitive = plan.Space is { IsIntentSensitive: true };
            var count = plan.Space.ComponentCount;
            var samples = Pack(decoded, plan, isIndexed, usesOpacity, smaskInData == 2, ColourKeyOf(image, count), out var alpha);
            if (samples == null)
                return null;

            var decode = plan.Decode;
            if (decode == null)
            {
                decode = new double[count * 2];
                for (var component = 0; component < count; component++)
                {
                    (decode[component * 2], decode[component * 2 + 1]) =
                        isIndexed ? (0, samples.MaxValue) : plan.Space.RangeOf(component);
                }
            }

            var rgba = Colourise(samples, plan.Space, decode, null);
            if (alpha != null)
                MultiplyAlpha(rgba, alpha);
            return Masked(image, rgba, decoded.Width, decoded.Height, plan.Space, usesOpacity);
        }

        /// <summary>
        /// A JPX <c>/SMask</c> as alpha: its first channel, decoded no larger than the image it
        /// masks is drawn.
        /// </summary>
        private byte[] ReadJpxSoftMask(byte[] data, out int width, out int height)
        {
            width = height = 0;
            if (DecodeJpx(data, _reduction, "The /SMask") is not { } decoded)
                return null;

            width = decoded.Width;
            height = decoded.Height;
            var plan = new JpxPlan(RenderColor.Plain(1), [new JpxSource(0, -1)], null, false);
            var samples = Pack(decoded, plan, false, false, false, null, out _);
            if (samples == null)
                return null;

            var alpha = new byte[(long)width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                    alpha[(long)y * width + x] = (byte)(samples.Read(x, y, 0) * 255 / samples.MaxValue);
            }

            return alpha;
        }

        /// <summary>
        /// The image as the render's decoder answers it, or null when there is no decoder, it did
        /// not decode the data, or it answered more than <see cref="MaximumSamples"/>, each reported.
        /// </summary>
        private PageJpxImage DecodeJpx(byte[] data, int maximumReduction, string what)
        {
            if (context.JpxDecoder is not { } decoder)
            {
                Report(PageRenderProblem.UnsupportedImage,
                    what + " is encoded with /JPXDecode, and the render has no JPX decoder. PdfPinata.Rendering.ImagePastel supplies one.");
                return null;
            }

            PageJpxImage decoded;
            try
            {
                decoded = decoder.Decode(data, new PageJpxRequest(maximumReduction, MaximumSamples));
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                Report(PageRenderProblem.UnsupportedImage, $"{what}'s /JPXDecode data cannot be decoded: {ex.Message}");
                return null;
            }

            if (decoded == null)
            {
                Report(PageRenderProblem.UnsupportedImage, what + " is JPEG 2000, and the JPX decoder did not decode it.");
                return null;
            }

            var total = (long)decoded.Width * decoded.Height;
            foreach (var component in decoded.Components)
                total = Math.Max(total, (long)component.Width * component.Height);
            if (total > MaximumSamples)
            {
                Report(PageRenderProblem.LimitReached,
                    $"{what} is JPEG 2000 of {decoded.Width} by {decoded.Height} samples, more than the {MaximumSamples} drawn.");
                return null;
            }

            return decoded;
        }

        // ----- Which channels are which colours ----------------------------------------------

        /// <summary>The space a JPX image is drawn in, and where each of its colours and its opacity come from.</summary>
        private sealed record JpxPlan(RenderColorSpace Space, JpxSource[] Colours, JpxSource? Opacity, bool IsPremultiplied)
        {
            internal bool IsSycc { get; init; }

            /// <summary>What the least and the most sample of each colour stand for, or null for the space's ranges.</summary>
            internal double[] Decode { get; init; }
        }

        private bool TryPlan(PdfDictionary image, PageJpxImage decoded, RenderColorSpace space, int smaskInData,
            out JpxPlan plan)
        {
            plan = null;
            var overridden = space != null;

            // The file's palette and mapping make its channels; a /ColorSpace reads the components as they are.
            if (!TryChannelsOf(decoded, overridden, out var channels))
                return false;

            var definitions = decoded.ChannelDefinitions;
            var colourChannels = new List<(int Channel, int Association)>();
            int? opacity = null;
            var isPremultiplied = false;
            if (definitions.Count > 0)
            {
                foreach (var definition in definitions)
                {
                    if (definition.Channel < 0 || definition.Channel >= channels.Length)
                        continue;

                    if (definition.Type is PageJpxChannelType.Opacity or PageJpxChannelType.PremultipliedOpacity)
                    {
                        if (opacity == null)
                        {
                            opacity = definition.Channel;
                            isPremultiplied = definition.Type == PageJpxChannelType.PremultipliedOpacity;
                        }
                    }
                    else if (definition.Type == PageJpxChannelType.Color && definition.Association is >= 1 and < 65535)
                    {
                        colourChannels.Add((definition.Channel, definition.Association));
                    }
                }
            }

            // A colour's association is its place in the colour space.
            var colours = colourChannels.OrderBy(colour => colour.Association).Select(colour => colour.Channel).ToList();

            var withOpacity = smaskInData is 1 or 2;
            if (!overridden)
            {
                var count = colours.Count > 0 ? colours.Count
                    : withOpacity && opacity == null && channels.Length is 2 or 4 ? channels.Length - 1
                    : channels.Length - (opacity != null ? 1 : 0);
                space = FileSpaceOf(image, decoded, count, isExact: colours.Count > 0, out var isSycc, out var lab);
                if (space == null)
                    return false;

                plan = Planned(space, channels, colours, opacity, isPremultiplied, withOpacity);
                if (plan == null)
                    return false;

                plan = plan with { IsSycc = isSycc };
                if (lab != null)
                {
                    var decode = lab.Decode(plan.Colours.Select(colour => JpxChannelReader.DepthOf(decoded, colour)).ToArray());
                    plan = plan with { Space = context.Color.FromSrgb(new LabColorSpace(decode[2], decode[3], decode[4], decode[5])), Decode = decode };
                }

                return true;
            }

            // A /ColorSpace reads the colours in the order they are encoded, whatever cdef says of them.
            plan = Planned(space, channels, [], opacity, isPremultiplied, withOpacity);
            return plan != null;
        }

        private JpxPlan Planned(RenderColorSpace space, JpxSource[] channels, List<int> colourChannels, int? opacity,
            bool isPremultiplied, bool withOpacity)
        {
            var count = space.ComponentCount;

            // With no channel definitions, or with a /ColorSpace, the colours are the first channels
            // that are not the opacity, in order.
            var colours = new List<JpxSource>();
            if (colourChannels.Count >= count)
            {
                for (var index = 0; index < count; index++)
                    colours.Add(channels[colourChannels[index]]);
            }
            else
            {
                for (var channel = 0; channel < channels.Length && colours.Count < count; channel++)
                {
                    if (channel != opacity)
                        colours.Add(channels[channel]);
                }
            }

            if (colours.Count < count)
            {
                Report(PageRenderProblem.UnsupportedImage,
                    $"The image is JPEG 2000 of {channels.Length} channels, and its colour space needs {count} colours.");
                return null;
            }

            JpxSource? alpha = null;
            if (withOpacity)
            {
                if (opacity != null)
                    alpha = channels[opacity.Value];
                else if (channels.Length > count)
                    alpha = channels[count];
                else
                    Report(PageRenderProblem.InvalidValue, "The image's /SMaskInData asks for the opacity in its data, and it has none.");
            }

            return new JpxPlan(space, [.. colours], alpha, isPremultiplied);
        }

        /// <summary>
        /// The image's channels: each component as it is where the file maps none, or where a
        /// <c>/ColorSpace</c> overrides the file, and otherwise each entry of the mapping, through
        /// the palette where it names a column.
        /// </summary>
        private bool TryChannelsOf(PageJpxImage decoded, bool overridden, out JpxSource[] channels)
        {
            var components = decoded.Components.Count;
            if (overridden || decoded.ComponentMappings.Count == 0)
            {
                channels = new JpxSource[components];
                for (var component = 0; component < components; component++)
                    channels[component] = new JpxSource(component, -1);
                return true;
            }

            channels = new JpxSource[decoded.ComponentMappings.Count];
            var columns = decoded.Palette?.BitDepths.Count ?? 0;
            for (var index = 0; index < channels.Length; index++)
            {
                var mapping = decoded.ComponentMappings[index];
                if (mapping.Component < 0 || mapping.Component >= components || mapping.PaletteColumn >= columns)
                {
                    Report(PageRenderProblem.InvalidValue, "The image's JPEG 2000 component mapping names a component or a palette column it does not have.");
                    return false;
                }

                channels[index] = new JpxSource(mapping.Component, Math.Max(-1, mapping.PaletteColumn));
            }

            return true;
        }

        /// <summary>
        /// The colour space the file gives, for an image with no <c>/ColorSpace</c>: the
        /// <c>colr</c> box of the highest precedence that is drawn, the first of equal ones, or
        /// else the device space of the number of colours.
        /// </summary>
        /// <param name="image">The image dictionary.</param>
        /// <param name="decoded">The decoded image.</param>
        /// <param name="colours">The channels that are not the opacity.</param>
        /// <param name="isExact">
        /// Whether the channel definitions say those are all colours. Where they do not, a box may
        /// name fewer, and the channels past them are not drawn (ITU-T T.800 I.5.3.6).
        /// </param>
        /// <param name="isSycc">Whether the space is sYCC, whose samples are turned to RGB.</param>
        /// <param name="lab">
        /// For CIELab, the box's ranges and offsets, which make the space and say what the samples
        /// stand for once their depths are known; otherwise null.
        /// </param>
        private RenderColorSpace FileSpaceOf(PdfDictionary image, PageJpxImage decoded, int colours, bool isExact,
            out bool isSycc, out JpxCieLab lab)
        {
            isSycc = false;
            lab = null;
            bool Fits(int count) => isExact ? count == colours : count <= colours;

            foreach (var specification in decoded.ColorSpecifications.OrderByDescending(specification => specification.Precedence))
            {
                if (!specification.VendorColorSpace.IsEmpty)
                {
                    Report(PageRenderProblem.UnsupportedFeature,
                        $"The image's JPEG 2000 colour box gives a vendor colour space, {VendorOf(specification.VendorColorSpace.Span)}, which is not drawn, and the next box is tried.");
                    continue;
                }

                if (!specification.IccProfile.IsEmpty)
                {
                    if (!PageColorProfile.TryRead(specification.IccProfile, out var profile, out var whyNot))
                    {
                        Report(PageRenderProblem.UnsupportedColorProfile, "The image's JPEG 2000 ICC profile is not drawn through. " + whyNot);
                        continue;
                    }

                    if (!Fits(profile.ComponentCount) || DeviceSpaceOf(profile.ComponentCount) is not { } stand)
                        continue;
                    return context.Color.JpxProfile(image, specification.IccProfile, stand) ?? stand;
                }

                switch (specification.EnumeratedColorSpace)
                {
                    case EnumeratedSrgb when Fits(3):
                        return context.Color.Unmanaged(3);
                    case EnumeratedGray when Fits(1):
                        return context.Color.Unmanaged(1);
                    case EnumeratedSycc when Fits(3):
                        isSycc = true;
                        return context.Color.Unmanaged(3);
                    case EnumeratedCmyk when Fits(4):
                        return context.Color.DeviceCmyk;
                    case EnumeratedCielab when Fits(3):
                        lab = JpxCieLab.Of(specification.EnumeratedParameters.Span, out var isRead);
                        if (!isRead)
                            Report(PageRenderProblem.InvalidValue, "The image's JPEG 2000 CIELab parameters are not seven numbers of four bytes, and its defaults are drawn.");

                        // Three colours for now: the Lab space is made once the depths of its channels are known.
                        return RenderColor.Plain(3);
                }

                if (specification.EnumeratedColorSpace is not (EnumeratedSrgb or EnumeratedGray or EnumeratedSycc or EnumeratedCmyk or EnumeratedCielab))
                {
                    Report(PageRenderProblem.UnsupportedFeature,
                        $"The image's JPEG 2000 colour space {specification.EnumeratedColorSpace} is not drawn, and the image is drawn in the device space of its {colours} colours.");
                }
            }

            if (DeviceSpaceOf(colours) is { } device)
                return device;

            Report(PageRenderProblem.UnsupportedImage,
                $"The image is JPEG 2000 of {colours} colours and names no colour space, so it is not drawn.");
            return null;
        }

        /// <summary>A vendor colour space's UUID, in the form it is written, or what of it the box holds.</summary>
        private static string VendorOf(ReadOnlySpan<byte> data)
        {
            var hex = BitConverter.ToString(data.Slice(0, Math.Min(16, data.Length)).ToArray()).Replace("-", "").ToLowerInvariant();
            return hex.Length < 32 ? hex : $"{hex.Substring(0, 8)}-{hex.Substring(8, 4)}-{hex.Substring(12, 4)}-{hex.Substring(16, 4)}-{hex.Substring(20)}";
        }

        /// <summary>The device space of so many components, or null for a count that has none.</summary>
        private RenderColorSpace DeviceSpaceOf(int components) => components switch
        {
            1 => context.Color.DeviceGray,
            3 => context.Color.DeviceRgb,
            4 => context.Color.DeviceCmyk,
            _ => null
        };

        // ----- Samples -----------------------------------------------------------------------

        /// <summary>
        /// The colours as samples of 8 bits, or of 16 where a colour is deeper than 8, on the
        /// image's own grid: a component sampled more coarsely is read at the nearest sample.
        /// Signed samples are moved up to start at 0. An Indexed space reads the values as they
        /// are, as indices; every other is scaled to the depth written. The opacity, where it is
        /// used, is answered as alpha, and divided out of colours stored multiplied by it. A colour
        /// key is compared with each colour's value at its own depth, before it is scaled, and a
        /// sample it covers is clear in the alpha.
        /// </summary>
        private static ImageSamples Pack(PageJpxImage decoded, JpxPlan plan, bool isIndexed, bool usesOpacity,
            bool smaskSaysPremultiplied, int[] colourKey, out byte[] alpha)
        {
            alpha = null;
            var width = decoded.Width;
            var height = decoded.Height;
            var colours = plan.Colours;
            var readers = new JpxChannelReader[colours.Length];
            var deepest = 1;
            for (var index = 0; index < colours.Length; index++)
            {
                readers[index] = new JpxChannelReader(decoded, colours[index]);
                deepest = Math.Max(deepest, readers[index].Depth);
            }

            var opacity = usesOpacity && plan.Opacity is { } source ? new JpxChannelReader(decoded, source) : null;
            var divides = opacity != null && (plan.IsPremultiplied || smaskSaysPremultiplied);
            var bits = isIndexed || deepest <= 8 ? 8 : 16;
            var maximum = (1 << bits) - 1;
            var bytes = bits / 8;
            var data = new byte[(long)width * height * colours.Length * bytes];
            if (opacity != null || colourKey != null)
                alpha = new byte[(long)width * height];

            Span<double> unit = stackalloc double[colours.Length];
            Span<int> values = stackalloc int[colours.Length];
            var at = 0L;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    for (var index = 0; index < colours.Length; index++)
                        values[index] = readers[index].Value(x, y);

                    var opaque = opacity?.Unit(x, y) ?? 1.0;
                    if (alpha != null)
                        alpha[(long)y * width + x] = colourKey != null && IsKeyedOut(values, colourKey) ? (byte)0 : ToByte(opaque);

                    for (var index = 0; index < colours.Length; index++)
                    {
                        if (isIndexed)
                        {
                            unit[index] = Math.Min(values[index], maximum);
                            continue;
                        }

                        var colour = (double)values[index] / readers[index].Maximum;
                        unit[index] = divides ? opaque > 0 ? Math.Min(1, colour / opaque) : 0 : colour;
                    }

                    if (plan.IsSycc)
                        ToRgb(unit);

                    for (var index = 0; index < colours.Length; index++)
                    {
                        var written = isIndexed ? (int)unit[index] : (int)Math.Round(Math.Clamp(unit[index], 0, 1) * maximum);
                        if (bytes == 2)
                            data[at++] = (byte)(written >> 8);
                        data[at++] = (byte)written;
                    }
                }
            }

            return new ImageSamples(data, width, height, colours.Length, bits);
        }

        /// <summary>sYCC to sRGB, in place: the YCbCr of ITU-R BT.601 at full range.</summary>
        private static void ToRgb(Span<double> ycc)
        {
            var luma = ycc[0];
            var blue = ycc[1] - 0.5;
            var red = ycc[2] - 0.5;
            ycc[0] = luma + 1.402 * red;
            ycc[1] = luma - 0.344136 * blue - 0.714136 * red;
            ycc[2] = luma + 1.772 * blue;
        }
    }

    /// <summary>
    /// The ranges and offsets of a CIELab colour box (ITU-T T.801 M.11.7.4): a sample s of n bits
    /// stands for (s - offset) * range / (2^n - 1). With no parameters they are T.801's defaults,
    /// which put L* from 0 to 100, a* from -85.3 to 84.7 and b* from -75.3 to 124.7 at 8 bits.
    /// </summary>
    /// <remarks>
    /// The illuminant is not read. Lab is drawn relative to the white it names, as
    /// <see cref="LabColorSpace"/> draws a PDF Lab space whatever its <c>/WhitePoint</c>.
    /// </remarks>
    private sealed class JpxCieLab
    {
        private readonly long[] _ranges = [100, 170, 200];
        private readonly double[] _offsets;

        private JpxCieLab(double[] offsets) => _offsets = offsets;

        /// <summary>The box's parameters, or the defaults where it has none or they cannot be read, which <paramref name="isRead"/> says.</summary>
        internal static JpxCieLab Of(ReadOnlySpan<byte> parameters, out bool isRead)
        {
            isRead = parameters.Length is 0 or >= 24;
            if (parameters.Length < 24)
                return new JpxCieLab(null);

            var lab = new JpxCieLab(new double[3]);
            for (var component = 0; component < 3; component++)
            {
                lab._ranges[component] = ReadUInt32(parameters, component * 8);
                lab._offsets[component] = ReadUInt32(parameters, component * 8 + 4);
            }

            return lab;
        }

        /// <summary>The least and the most L*, a* and b* each stand for, read at these depths.</summary>
        internal double[] Decode(int[] depths)
        {
            var decode = new double[6];
            for (var component = 0; component < 3; component++)
            {
                var depth = depths[component];
                var offset = _offsets?[component] ?? component switch
                {
                    0 => 0,
                    1 => Math.Pow(2, depth - 1),
                    _ => Math.Pow(2, depth - 2) + Math.Pow(2, depth - 3)
                };
                var low = -offset * _ranges[component] / ((1 << depth) - 1);
                (decode[component * 2], decode[component * 2 + 1]) = (low, low + _ranges[component]);
            }

            return decode;
        }

        private static long ReadUInt32(ReadOnlySpan<byte> data, int at) =>
            (long)data[at] << 24 | (long)data[at + 1] << 16 | (long)data[at + 2] << 8 | data[at + 3];
    }

    /// <summary>
    /// Reads one channel of a decoded JPX image at a position of the image's grid: the component
    /// sample that covers it, moved up from signed, and through the palette where the channel
    /// names a column of it, moved up from signed where the column is.
    /// </summary>
    private sealed class JpxChannelReader
    {
        private readonly ReadOnlyMemory<int> _samples;
        private readonly int[] _columns;
        private readonly int[] _rows;
        private readonly int _componentWidth;
        private readonly int _offset;
        private readonly int _componentMaximum;
        private readonly PageJpxPalette _palette;
        private readonly int _column;
        private readonly long _paletteOffset;
        private readonly int _shift;

        internal JpxChannelReader(PageJpxImage image, JpxSource source)
        {
            var component = image.Components[source.Component];
            _samples = component.Samples;
            _componentWidth = component.Width;
            _columns = Positions(image.Width, image.OriginX, component.HorizontalSeparation, component.Width);
            _rows = Positions(image.Height, image.OriginY, component.VerticalSeparation, component.Height);
            _offset = component.IsSigned ? 1 << (component.BitDepth - 1) : 0;
            _componentMaximum = (1 << component.BitDepth) - 1;
            Depth = DepthOf(image, source);
            if (source.PaletteColumn >= 0 && image.Palette is { } palette)
            {
                _palette = palette;
                _column = source.PaletteColumn;

                // A column deeper than 31 bits is answered as its top 31, and a signed one is moved up to start at 0.
                var stored = Math.Min(palette.BitDepths[_column], 31);
                _shift = Math.Max(0, stored - 16);
                if (_column < palette.IsSigned.Count && palette.IsSigned[_column])
                    _paletteOffset = 1L << (stored - 1);
            }
        }

        /// <summary>The channel's bit depth, at most 16: its palette column's where it has one, or else its component's.</summary>
        internal int Depth { get; }

        /// <summary>The most a value is, 2^<see cref="Depth"/> - 1.</summary>
        internal int Maximum => (1 << Depth) - 1;

        /// <summary>The bit depth a channel is read at, as <see cref="Depth"/>.</summary>
        internal static int DepthOf(PageJpxImage image, JpxSource source) =>
            source.PaletteColumn >= 0 && image.Palette is { } palette
                ? Math.Clamp(palette.BitDepths[source.PaletteColumn], 1, 16)
                : image.Components[source.Component].BitDepth;

        /// <summary>The value at a position, from 0 to 2^<see cref="Depth"/> - 1.</summary>
        internal int Value(int x, int y)
        {
            var value = Math.Clamp(_samples.Span[_rows[y] * _componentWidth + _columns[x]] + _offset, 0, _componentMaximum);
            if (_palette == null)
                return value;

            var entry = Math.Min(value, _palette.EntryCount - 1);
            var columns = _palette.BitDepths.Count;
            return (int)Math.Clamp(_palette.Entries.Span[entry * columns + _column] + _paletteOffset >> _shift, 0, Maximum);
        }

        /// <summary>The value at a position, from 0 to 1.</summary>
        internal double Unit(int x, int y) => (double)Value(x, y) / Maximum;

        /// <summary>
        /// For each position of the image along one direction, the index of the component sample
        /// that covers it (ITU-T T.800 B.2): the component starts at ceil(origin / separation) on
        /// the reference grid.
        /// </summary>
        private static int[] Positions(int count, int origin, int separation, int samples)
        {
            var positions = new int[count];
            var first = (origin + separation - 1) / separation;
            for (var index = 0; index < count; index++)
                positions[index] = Math.Clamp((origin + index) / separation - first, 0, samples - 1);
            return positions;
        }
    }
}
