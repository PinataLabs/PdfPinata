using System;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Colour drawn through an ICC profile: an ICCBased space whose profile the render's colour
/// management converts, or a device space the document's output intent or the default CMYK
/// profile stands behind.
/// </summary>
/// <remarks>
/// Where there is no conversion for an intent, because the colour management had none or the one
/// it made threw, the colour is drawn in the space this one stands for, which is how it is drawn
/// with no colour management, and the render says so once.
/// </remarks>
/// <param name="profile">The profile.</param>
/// <param name="fallback">The space it stands for: the plain device space, or an ICCBased space's alternate.</param>
/// <param name="color">The render, which makes the conversions and reports where there is none.</param>
internal sealed class ManagedColorSpace(ProfileConversions profile, RenderColorSpace fallback, RenderColor color)
    : RenderColorSpace
{
    internal override int ComponentCount => profile.ComponentCount;

    /// <summary>Managed DeviceCMYK starts at black as DeviceCMYK does, and the black is the profile's.</summary>
    internal override double[] InitialComponents => fallback.InitialComponents;

    internal override bool IsIntentSensitive => true;

    internal override bool IsColourOfItsDecodedJpeg => false;

    internal override ColorConversion BatchFor(PageRenderingIntent intent) => color.ConversionOf(profile, intent);

    internal override PagePaint ToRgb(ReadOnlySpan<double> components, PageRenderingIntent intent)
    {
        if (BatchFor(intent) is { } conversion)
        {
            if (conversion.TryOne(components, out var converted))
                return converted;

            // It threw just now, which the render is told by asking again.
            BatchFor(intent);
        }

        return fallback.ToRgb(components, intent);
    }
}
