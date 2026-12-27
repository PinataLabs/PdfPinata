using System;
using PdfPinata.Pdf.Rendering;
using PinataLabs.ImagePastel.Formats.Jpeg;

namespace PdfPinata.Rendering.ImagePastel;

/// <summary>
/// The inks of a CMYK JPEG for page rendering, as the file stores them, decoded by
/// PinataLabs.ImagePastel's managed JPEG decoder.
/// </summary>
/// <remarks>
/// <para>
/// Hand one to a render, as <c>PageRenderOptions.JpegInkDecoder</c> of PdfPinata.Rendering.Skia or
/// as the <c>jpegInkDecoder</c> argument of <see cref="PageRendering.Render"/>. A device that
/// works the inks out from RGB is within a level or two of them, so a colour key whose edge is a
/// sample's own value can take that sample for one on the other side.
/// </para>
/// <para>
/// An instance holds no state, so one serves any number of renders on any number of threads.
/// </para>
/// </remarks>
public sealed class JpegInkDecoder : PageJpegInkDecoder
{
    /// <summary>The decoder.</summary>
    public static JpegInkDecoder Default { get; } = new();

    /// <inheritdoc />
    /// <remarks>
    /// Answers null for a JPEG that is not of four components, and throws what the decoder throws
    /// for data it cannot read. A subsampled component is interpolated, as libjpeg-turbo
    /// interpolates it, so that these JPEGs are smoothed as the page's others are.
    /// </remarks>
    public override PageImageComponents Decode(ReadOnlyMemory<byte> data, long maximumSamples)
    {
        var image = JpegRawDecoder.Decode(data.Span, new JpegRawDecoderOptions
        {
            SmoothUpsampling = true,
            MaxSamples = maximumSamples > long.MaxValue / 4 ? long.MaxValue : maximumSamples * 4
        });
        return image.ComponentCount == 4
            ? PageImageComponents.FromFourComponents(image.Width, image.Height, image.Samples)
            : null;
    }
}
