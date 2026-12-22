using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// A space whose colours this core works out as CIE XYZ: CalGray, CalRGB and Lab. Drawn on its own
/// it answers sRGB, held to sRGB. Drawn to a wider output it is asked for the XYZ, through
/// <see cref="CieToOutputColorSpace"/>.
/// </summary>
internal abstract class CieColorSpace : RenderColorSpace
{
    internal override bool IsColourOfItsDecodedJpeg => false;

    /// <summary>The colour as XYZ under the D50 white, whose Y is 1. Held to no gamut.</summary>
    internal abstract (double X, double Y, double Z) ToXyz(ReadOnlySpan<double> components);
}
