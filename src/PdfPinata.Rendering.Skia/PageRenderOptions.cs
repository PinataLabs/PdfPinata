using PdfPinata.Drawing;
using PdfPinata.Pdf.Rendering;
using SkiaSharp;

namespace PdfPinata.Rendering.Skia;

/// <summary>How a page is rendered: which box, at what scale, which part of it, and onto what.</summary>
public sealed class PageRenderOptions
{
    /// <summary>
    /// How many pixels a point is drawn as. 1, the default, is 72 to the inch; 300 to the inch is
    /// 300 / 72.
    /// </summary>
    public double Scale { get; init; } = 1;

    /// <summary>Which of the page's boxes is drawn. The default is the effective crop box, which is what a viewer shows.</summary>
    public PageBox Box { get; init; } = PageBox.Crop;

    /// <summary>
    /// The rectangle to draw, in points from the top left of the page as displayed: after the
    /// box, <c>/Rotate</c> and <c>/UserUnit</c> are applied. Null, the default, draws the whole box.
    /// A region may reach outside the page, where only the background is drawn.
    /// </summary>
    public XRect? Region { get; init; }

    /// <summary>
    /// What the region is painted with before the page is drawn. White by default.
    /// <see cref="SKColors.Transparent"/> paints nothing. It is an sRGB colour. A bitmap or an
    /// image made in another output profile has it converted to that profile. A canvas or a
    /// picture is painted with its numbers as they are.
    /// </summary>
    public SKColor Background { get; init; } = SKColors.White;

    /// <summary>
    /// Whether the normal appearance of each annotation is drawn over the page, as a viewer shows
    /// it. On by default. Hidden and no-view annotations and popups are never drawn.
    /// </summary>
    public bool Annotations { get; init; } = true;

    /// <summary>
    /// Which optional content (layers) is drawn: a configuration of the document, and groups
    /// switched on or off over it. Null, the default, draws the document's default configuration
    /// as a viewer opens it. Content in a group that is off is not drawn.
    /// </summary>
    public PageOptionalContent OptionalContent { get; init; }

    /// <summary>
    /// What draws ICCBased colour, DeviceCMYK and the document's output intent through their ICC
    /// profiles: <c>IccColorManagement.Default</c> of the PdfPinata.Rendering.ImagePastel
    /// package, or a caller's own. Null, the default, draws DeviceCMYK by complement and multiply
    /// and an ICCBased space in its alternate, and reads no profile.
    /// </summary>
    /// <remarks>
    /// It also says which RGB space the page is rendered to, as its
    /// <see cref="PageColorManagement.OutputProfile"/>: sRGB unless it names another, such as
    /// <c>new IccColorManagement(IccColorManagement.Fogra39Coated, IccColorManagement.DisplayP3)</c>.
    /// A bitmap or an image is tagged with that profile.
    /// </remarks>
    public PageColorManagement ColorManagement { get; init; }

    /// <summary>
    /// What decodes JPEG 2000 (<c>/JPXDecode</c>) images: <c>JpxDecoder.Default</c> of the
    /// PdfPinata.Rendering.ImagePastel package, or a caller's own. Null, the default, leaves JPX
    /// images out of the page and lists them in the result. It is independent of
    /// <see cref="ColorManagement"/>: a JPX image is drawn in its own colours with either.
    /// </summary>
    public PageJpxDecoder JpxDecoder { get; init; }

    /// <summary>
    /// What reads the inks a CMYK JPEG stores: <c>JpegInkDecoder.Default</c> of the
    /// PdfPinata.Rendering.ImagePastel package, or a caller's own. Null, the default, leaves the
    /// device to work them out, to within one or two levels of 255. It is asked only where the
    /// inks are needed: for a colour profile, colorants, a colour key, or a <c>/Decode</c> other
    /// than the one the JPEG's markers ask for.
    /// </summary>
    public PageJpegInkDecoder JpegInkDecoder { get; init; }

    /// <summary>Whether edges are smoothed. On by default.</summary>
    public bool AntiAlias { get; init; } = true;
}
