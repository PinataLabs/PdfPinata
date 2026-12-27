using System;
using PdfPinata.Internal;

namespace PdfPinata.Pdf.Rendering;

internal static partial class PageImages
{
    private sealed partial class ImageReader
    {
        /// <summary>
        /// The samples of a JPEG of four components as they are stored: from the render's
        /// <see cref="PageJpegInkDecoder"/> where it has one that answers, and else from the
        /// device. Null when neither answers.
        /// </summary>
        private PageImageComponents DecodeStoredSamples(byte[] jpeg)
        {
            if (context.JpegInkDecoder is { } decoder)
            {
                try
                {
                    if (decoder.Decode(jpeg, MaximumSamples) is { } samples)
                        return samples;
                }
                catch (Exception ex) when (!Unrecoverable.Is(ex))
                {
                    Report(PageRenderProblem.UnsupportedImage,
                        $"The JPEG ink decoder failed, and the device is asked for the inks in its place: {ex.Message}");
                }
            }

            return device.DecodeComponents(PageImageCodec.Jpeg, jpeg);
        }

        /// <summary>
        /// Reports a <c>/ColorTransform</c> that says otherwise than the JPEG's own markers, which
        /// are all the device is handed and all it decodes by.
        /// </summary>
        /// <remarks>
        /// ISO 32000-1 Table 13 has an Adobe marker decide over <c>/ColorTransform</c>, which is
        /// ignored for a JPEG of one component, so neither is reported. Of three components with
        /// no Adobe marker, a decoder takes the samples out of YCbCr unless the components are
        /// named R, G and B and there is no JFIF marker, and a value saying otherwise is reported.
        /// Of four with no Adobe marker, a decoder reads the samples as CMYK. The standard has a
        /// value of 1 take them out of YCCK, and pdf.js does, but Ghostscript, MuPDF and PDFium
        /// all read them as CMYK whatever the value, as this does, and it is reported.
        /// </remarks>
        private void ReportColorTransform(PdfItem parameters, byte[] jpeg, string what)
        {
            if (parameters is not PdfDictionary dct
                || !PdfItemValues.TryGetInteger(dct.Elements["/ColorTransform"], out var transform))
                return;

            var markers = JpegMarkers.Read(jpeg);
            if (markers.HasAdobeMarker || markers.Components is not (3 or 4)
                || (transform != 0) == markers.IsTransformedWithoutAdobeMarker)
                return;

            Report(PageRenderProblem.UnsupportedFeature, markers.Components == 4
                ? what + "'s /ColorTransform 1 is not applied. The JPEG has no Adobe marker, so its four components are read as CMYK, as Ghostscript, MuPDF and PDFium read them."
                : what + "'s /ColorTransform is not applied. The JPEG is decoded as its own markers say.");
        }

        /// <summary>
        /// Whether a JPEG has an Adobe <c>APP14</c> marker among those before its first scan, of
        /// the full 12 bytes of data libjpeg-turbo needs to take it for one.
        /// </summary>
        private static bool HasAdobeMarker(ReadOnlySpan<byte> jpeg) => JpegMarkers.Read(jpeg).HasAdobeMarker;
    }

    /// <summary>
    /// What the markers before a JPEG's first scan say of how a decoder transforms its samples.
    /// Each marker is stepped over by its length, so this reads a few bytes of each and no data.
    /// </summary>
    private readonly struct JpegMarkers
    {
        /// <summary>Whether there is an Adobe <c>APP14</c> marker of the 12 bytes of data libjpeg-turbo needs to take it for one.</summary>
        internal bool HasAdobeMarker { get; private init; }

        private bool HasJfifMarker { get; init; }

        /// <summary>The number of components the frame header gives, or 0 where none comes before the first scan.</summary>
        internal int Components { get; private init; }

        private bool AreNamedRgb { get; init; }

        /// <summary>
        /// Whether libjpeg-turbo takes the samples out of YCbCr or YCCK where there is no Adobe
        /// marker: for three components, unless they are named R, G and B in a file with no JFIF
        /// marker, and never for four.
        /// </summary>
        internal bool IsTransformedWithoutAdobeMarker => Components == 3 && (HasJfifMarker || !AreNamedRgb);

        internal static JpegMarkers Read(ReadOnlySpan<byte> jpeg)
        {
            var markers = new JpegMarkers();
            if (jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
                return markers;

            var at = 2;
            while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF)
            {
                var marker = jpeg[at + 1];
                if (marker == 0xFF)
                {
                    // A fill byte before the marker.
                    at++;
                    continue;
                }

                if (marker is 0xDA or 0xD9)
                    break;

                var length = (jpeg[at + 2] << 8) | jpeg[at + 3];
                if (length < 2)
                    break;

                var data = jpeg.Slice(at + 4, Math.Min(length - 2, jpeg.Length - at - 4));
                if (marker == 0xEE && length >= 14 && data.StartsWith("Adobe"u8))
                    markers = markers with { HasAdobeMarker = true };
                else if (marker == 0xE0 && data.StartsWith("JFIF\0"u8))
                    markers = markers with { HasJfifMarker = true };
                else if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC)
                         && markers.Components == 0 && data.Length >= 6)
                {
                    markers = markers with
                    {
                        Components = data[5],
                        AreNamedRgb = data.Length >= 6 + 3 * 3 && data[6] == 'R' && data[9] == 'G' && data[12] == 'B',
                    };
                }

                at += 2 + length;
            }

            return markers;
        }
    }
}
