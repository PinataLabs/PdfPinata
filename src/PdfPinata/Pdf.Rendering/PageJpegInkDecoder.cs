using System;
using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Decodes a <c>/DCTDecode</c> JPEG of four components to its inks as they are stored, so that
/// page rendering can apply the image's <c>/Decode</c> array, colour key and colour space to the
/// exact samples.
/// </summary>
/// <remarks>
/// <para>
/// It is handed to <see cref="PageRendering.Render"/>, and is asked before
/// <see cref="PageDevice.DecodeComponents"/>, only where that member would be asked. A render
/// given none asks the device alone.
/// </para>
/// <para>
/// One instance may serve renders on several threads at once, so it holds no state a decode
/// changes. It is an abstract class and not an interface for the reason
/// <see cref="PageDevice"/> is: a later member arrives as a virtual with a body.
/// </para>
/// </remarks>
[Experimental("PPEXP001")]
public abstract class PageJpegInkDecoder
{
    /// <summary>Decodes one image.</summary>
    /// <param name="data">The encoded bytes, a complete JPEG file.</param>
    /// <param name="maximumSamples">The most samples the image may have: its width times its height.</param>
    /// <returns>
    /// The samples as a <c>/DCTDecode</c> filter puts them out: after the transform out of YCCK,
    /// where the JPEG's own markers say it is in it, and with an Adobe inversion left in. Null
    /// says the decoder declines the file, and an exception that it failed. Either way the device
    /// is asked, as in a render with no decoder, and an exception is also reported.
    /// </returns>
    public abstract PageImageComponents Decode(ReadOnlyMemory<byte> data, long maximumSamples);
}
