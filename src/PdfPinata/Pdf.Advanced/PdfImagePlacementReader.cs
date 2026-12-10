using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Rendering;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// Reads the content of a page to find the images it draws and the transform it draws each of
/// them under.
/// <para>
/// The transform is what says which way up an image is stored, and it is not written beside the
/// image: it is built up along the way by the content, from the matrices concatenated before
/// the image is drawn and from those of any forms the drawing happens inside. So the page is read
/// through by the interpreter page rendering draws it with, which keeps the graphics state as the
/// content does and decodes no image.
/// </para>
/// </summary>
internal sealed class PdfImagePlacementReader : ContentObserver
{
    private readonly List<PdfImagePlacement> _placements = [];

    /// <summary>
    /// The images the page draws, in the order the content draws them. An inline image has no
    /// name and no object of its own, and is not among them.
    /// </summary>
    internal static IList<PdfImagePlacement> Read(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        var reader = new PdfImagePlacementReader();
        PageRendering.Read(page, reader);
        return reader._placements;
    }

    internal override void DrawImage(string name, PdfDictionary image, XMatrix transform) =>
        _placements.Add(new PdfImagePlacement(name, image, transform));
}
