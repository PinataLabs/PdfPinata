using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The four rendering intents (ISO 32000-1 8.6.5.8): how a colour outside what the output can show
/// is brought inside it. The first is the default.
/// </summary>
[Experimental("PPEXP001")]
public enum PageRenderingIntent
{
    /// <summary>Colours the output can show are kept, relative to its white. The default.</summary>
    RelativeColorimetric,

    /// <summary>Colours the output can show are kept exactly, the white of the source included.</summary>
    AbsoluteColorimetric,

    /// <summary>Every colour is moved so that the relations between them are kept.</summary>
    Perceptual,

    /// <summary>Saturation is kept at the cost of hue and lightness.</summary>
    Saturation
}

internal static class RenderingIntents
{
    /// <summary>
    /// The intent a name stands for. A name that is none of the four is the default, as the
    /// standard says of an intent a reader does not recognise.
    /// </summary>
    internal static PageRenderingIntent Of(string name) => name switch
    {
        "/AbsoluteColorimetric" => PageRenderingIntent.AbsoluteColorimetric,
        "/Perceptual" => PageRenderingIntent.Perceptual,
        "/Saturation" => PageRenderingIntent.Saturation,
        _ => PageRenderingIntent.RelativeColorimetric
    };
}
