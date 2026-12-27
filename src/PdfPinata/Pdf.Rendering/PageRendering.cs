using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using PdfPinata.Internal;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Page rendering: interpreting the content of an existing page and drawing it onto a
/// <see cref="PageDevice"/>.
/// </summary>
[Experimental("PPEXP001")]
public static class PageRendering
{
    /// <summary>Draws a page onto a device.</summary>
    /// <param name="page">The page.</param>
    /// <param name="device">What to draw onto. It is drawn on and never cleared: a background is the caller's to paint.</param>
    /// <param name="view">Where the page lands on the device, or null for the whole crop box at 72 to the inch.</param>
    /// <param name="glyphSources">
    /// Asked for the glyph source of each font dictionary before this library's own sources are,
    /// or null. Answering null for a font leaves it to the library. This is how a caller supplies
    /// a kind of font the library does not read, and how a test sets text without a font file.
    /// Fonts read with it are kept for this call only.
    /// </param>
    /// <param name="annotations">
    /// Whether the normal appearance of each annotation is drawn after the page's content, as a
    /// viewer shows the page. True by default. Hidden and no-view annotations and popups are not
    /// drawn either way.
    /// </param>
    /// <param name="optionalContent">
    /// Which optional content (layers) is drawn: a configuration of the document and groups
    /// switched over it. Null draws the document's default configuration, <c>/D</c>. Content in a
    /// group that is off is not drawn. Hidden content still changes the graphics state, so what it
    /// does to the state is reported as visible content's is. What it would only paint, such as a
    /// shading, an image or a form, is not reported. Text is reported as visible text is.
    /// </param>
    /// <param name="colorManagement">
    /// What draws colour through ICC profiles, or null. With it, an ICCBased space is drawn through
    /// its profile, DeviceCMYK through the document's output intent or the colour management's
    /// default CMYK profile, and the rendering intent is honoured. The colours a device is handed
    /// are in the colour management's <see cref="PageColorManagement.OutputProfile"/>, which is
    /// sRGB unless it says otherwise. Null, the default, draws as a
    /// render always has: no profile is read, and DeviceCMYK is complement and multiply. A profile
    /// that cannot be applied is drawn that way too, and reported as
    /// <see cref="PageRenderProblem.UnsupportedColorProfile"/>.
    /// </param>
    /// <param name="jpxDecoder">
    /// What decodes JPEG 2000 (<c>/JPXDecode</c>) images, or null. Page rendering applies the
    /// image dictionary's colour space and masks to what it answers. Null, the default, leaves
    /// every JPX image out of the page and reports it as <see cref="PageRenderProblem.UnsupportedImage"/>.
    /// </param>
    /// <param name="jpegInkDecoder">
    /// What answers the inks of a CMYK JPEG as they are stored, or null. It is asked before
    /// <see cref="PageDevice.DecodeComponents"/>. Null, the default, asks the device alone.
    /// </param>
    /// <returns>What was left out of the page, and why. Never null.</returns>
    /// <remarks>
    /// <para>
    /// Nothing about the file throws. Content that cannot be drawn is skipped, the reason is in
    /// the result, and the rest of the page is drawn.
    /// </para>
    /// <para>
    /// <b>One page of a <see cref="PdfDocument"/> is rendered at a time.</b> The document reads
    /// its objects as they are asked for and keeps the fonts and the colour profiles page rendering
    /// has read, and none of that is safe to do from two threads. Pages of different documents render side by side.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> or <paramref name="device"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The <see cref="PageColorManagement.OutputProfile"/> of <paramref name="colorManagement"/> is
    /// not an RGB profile. It is a mistake in the colour management and not a defect in the file.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The page draws a font that has no font program and <c>GlobalFontSettings.FontResolver</c> is
    /// not set. Like the output profile, it is a mistake in how the library was set up and not a
    /// defect in the file.
    /// </exception>
    public static PageRenderResult Render(PdfPage page, PageDevice device, PageView view = null,
        Func<PdfDictionary, PageGlyphSource> glyphSources = null, bool annotations = true,
        PageOptionalContent optionalContent = null, PageColorManagement colorManagement = null,
        PageJpxDecoder jpxDecoder = null, PageJpegInkDecoder jpegInkDecoder = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(device);

        view ??= PageView.Of(page);

        // Fonts made with the caller's sources are not the document's: kept there, they would
        // be handed to a later render that asked for the library's own.
        var fonts = glyphSources == null && page.Owner != null ? page.Owner.RenderFontCache : new RenderFontCache();
        fonts.BeginPage();
        var colors = colorManagement == null ? null
            : page.Owner?.RenderColorCacheFor(colorManagement) ?? new RenderColorCache(colorManagement, null);
        var interpreter = new ContentInterpreter(page, device, view, fonts, glyphSources, optionalContent, colors, jpxDecoder,
            jpegInkDecoder);
        try
        {
            interpreter.RunPage(page, annotations);
        }
        catch (UnsetSeamException unset)
        {
            // Thrown as the seam threw it, so that the caller reads the seam's own message.
            ExceptionDispatchInfo.Capture(unset.Seam).Throw();
        }

        return interpreter.Result;
    }

    /// <summary>
    /// Reads a page's content into an observer, in user space, without drawing it. The page's
    /// annotations are not read. What the content gets wrong is read past, as a render reads past
    /// it, and is not reported.
    /// </summary>
    /// <remarks>
    /// A read does not use the document's <see cref="RenderFontCache"/>, which is not
    /// synchronised: text extraction and image placement may read the pages of one document on
    /// several threads at once, and did before they read through this interpreter. It takes a
    /// cache from the document's <see cref="PdfDocument.ReadFontCaches"/>, which no other read
    /// holds while it does, and gives it back after, unless the read ran out of memory, when what
    /// the cache holds is let go of with it.
    /// </remarks>
    internal static void Read(PdfPage page, ContentObserver observer)
    {
        var pool = page.Owner?.ReadFontCaches;
        var fonts = pool?.Take() ?? new RenderFontCache();
        try
        {
            fonts.BeginPage();
            new ContentInterpreter(observer, PageView.Of(page).Box, fonts).RunPage(page, includeAnnotations: false);
        }
        catch (Exception ex) when (Unrecoverable.Is(ex))
        {
            fonts = null;
            throw;
        }
        finally
        {
            if (fonts != null)
                pool?.Return(fonts);
        }
    }
}
