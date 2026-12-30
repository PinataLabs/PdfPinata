namespace PdfPinata.Drawing;

/// <summary>
/// How what is drawn is mixed with what is already beneath it: the sixteen blend modes of
/// ISO 32000-1 11.3.5, in the order the standard lists them. See <see cref="XGraphics.BlendMode"/>.
/// </summary>
/// <remarks>
/// In the formulas the source is what is being drawn and the backdrop is what is beneath it, each
/// colour component running from 0, dark, to 1, light.
/// </remarks>
public enum XBlendMode
{
    /// <summary>What is drawn covers what is beneath it. The default.</summary>
    Normal,

    /// <summary>Source times backdrop, so the result is never lighter than either.</summary>
    Multiply,

    /// <summary>The complements multiplied and complemented, so the result is never darker than either.</summary>
    Screen,

    /// <summary><see cref="Multiply"/> where the backdrop is dark and <see cref="Screen"/> where it is light.</summary>
    Overlay,

    /// <summary>The darker of source and backdrop, component by component.</summary>
    Darken,

    /// <summary>The lighter of source and backdrop, component by component.</summary>
    Lighten,

    /// <summary>The backdrop lightened to reflect the source.</summary>
    ColorDodge,

    /// <summary>The backdrop darkened to reflect the source.</summary>
    ColorBurn,

    /// <summary><see cref="Multiply"/> where the source is dark and <see cref="Screen"/> where it is light.</summary>
    HardLight,

    /// <summary>A gentler <see cref="HardLight"/>, like a diffused light on the backdrop.</summary>
    SoftLight,

    /// <summary>The difference between source and backdrop.</summary>
    Difference,

    /// <summary>Like <see cref="Difference"/> with less contrast.</summary>
    Exclusion,

    /// <summary>The hue of the source with the saturation and luminosity of the backdrop.</summary>
    Hue,

    /// <summary>The saturation of the source with the hue and luminosity of the backdrop.</summary>
    Saturation,

    /// <summary>The hue and saturation of the source with the luminosity of the backdrop.</summary>
    Color,

    /// <summary>The luminosity of the source with the hue and saturation of the backdrop.</summary>
    Luminosity
}
