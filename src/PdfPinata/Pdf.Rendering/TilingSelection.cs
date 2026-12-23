using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What <c>scn</c> selected when it named an uncoloured tiling pattern: the pattern, as far as
/// it has been read, and the colour it was given, so that the pattern can be painted again in
/// that colour under another rendering intent.
/// </summary>
/// <param name="Name">The pattern's name, which problems are reported under.</param>
/// <param name="Pattern">The pattern dictionary.</param>
/// <param name="Space">The pattern space it was selected in, which is over the space the colour is in.</param>
/// <param name="Tint">The colour's components, which are never written to.</param>
/// <param name="ToDevice">The pattern's matrix over the space the stream began in.</param>
/// <param name="Box">The pattern's <c>/BBox</c>.</param>
/// <param name="XStep">The horizontal step, which is positive.</param>
/// <param name="YStep">The vertical step, which is positive.</param>
/// <param name="Resources">
/// The resources the pattern was selected under, which its cell reads from where it holds none of
/// its own. They are kept because the form that held them may have ended by the time the intent changes.
/// </param>
internal sealed record TilingSelection(string Name, PdfDictionary Pattern, PatternColorSpace Space, double[] Tint,
    XMatrix ToDevice, XRect Box, double XStep, double YStep, ResourceScope Resources);
