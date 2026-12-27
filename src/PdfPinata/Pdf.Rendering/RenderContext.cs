using System;
using System.Collections.Generic;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What one render keeps that every <see cref="ContentInterpreter"/> of it shares: the one that
/// draws the page, and each one that records content drawn apart, such as a tiling pattern's
/// cell.
/// </summary>
/// <remarks>
/// What is shared is what must be counted or kept once for the whole render: where problems are
/// reported, the limits on content that draws content, and everything read from the file so far.
/// What an interpreter has of its own is what belongs to where it draws: its device, its state
/// stack and its surface.
/// </remarks>
internal sealed class RenderContext
{
    /// <summary>
    /// How many shadings and how many tiling patterns a render keeps. One past it is read each
    /// time it is painted with, and its shader says it is not shared.
    /// </summary>
    internal const int MaximumShaders = 1024;

    /// <summary>How many colours one uncoloured tiling pattern is kept in.</summary>
    internal const int MaximumTints = 32;

    /// <summary>
    /// How deep the groups a render composes may nest, counting each soft mask being read as one.
    /// A device draws each on a layer the size of the clip, so this bounds the layers alive at once.
    /// </summary>
    internal const int MaximumGroupDepth = 8;

    /// <summary>
    /// How many calls a render replays out of soft masks. A mask is drawn again for everything
    /// painted under it, so a mask of many calls over a page of many objects is their product.
    /// </summary>
    internal const long MaximumSoftMaskWork = 1L << 24;

    private readonly RenderColorCache _colors;
    private readonly PdfPage _page;
    private ColorScope _scope;
    private ColorScope _unproofed;

    /// <param name="fonts">The fonts read so far.</param>
    /// <param name="glyphSources">The caller's glyph sources, or null.</param>
    /// <param name="colors">The profiles read so far, bound to the render's colour management, or null for a render that has none.</param>
    /// <param name="page">The page rendered, whose output intent colour is drawn through, or null.</param>
    internal RenderContext(RenderFontCache fonts, Func<PdfDictionary, PageGlyphSource> glyphSources,
        RenderColorCache colors = null, PdfPage page = null)
    {
        Fonts = fonts;
        GlyphSources = glyphSources;
        _colors = colors;
        _page = page;
        _scope = new ColorScope(colors == null ? RenderColor.None : new RenderColor(colors, page, Sink));
        Functions = new FunctionReader(Sink, ShadingWork);
    }

    internal DiagnosticSink Sink { get; } = new();

    /// <summary>What each device colour space is where the render is: on the page, or in a soft mask's group.</summary>
    internal RenderColor Color => _scope.Color;

    /// <summary>
    /// Has colour converted by <see cref="PageColorManagement.Unproofed"/> from here on, and answers
    /// what <see cref="Restore"/> puts back.
    /// </summary>
    internal ColorScope UseUnproofed()
    {
        var outer = _scope;
        if (_colors != null && !ReferenceEquals(_colors.Unproofed, _colors))
            _scope = _unproofed ??= new ColorScope(new RenderColor(_colors.Unproofed, _page, Sink));
        return outer;
    }

    internal void Restore(ColorScope outer) => _scope = outer;

    /// <summary>Every function the render reads, each once.</summary>
    internal FunctionReader Functions { get; }

    /// <summary>What reading shadings may cost the whole render.</summary>
    internal ShadingWork ShadingWork { get; } = new();

    /// <summary>
    /// What evaluating the tint transforms of Separation and DeviceN colour may cost the whole
    /// render: as much as <see cref="ShadingWork"/>, and apart from it, so that a page heavy in
    /// spot colours still draws its shadings, and one heavy in shadings its spot colours. Only
    /// its work is spent; the streams of tint transforms are decoded against
    /// <see cref="ShadingWork"/>, through <see cref="Functions"/>.
    /// </summary>
    internal ShadingWork TintWork { get; } = new();

    internal RenderFontCache Fonts { get; }

    internal Func<PdfDictionary, PageGlyphSource> GlyphSources { get; }

    /// <summary>
    /// Counts forms and pattern cells together: either may draw the other. The annotations are
    /// given a new one, so that a page whose content spent its budget still shows them.
    /// </summary>
    internal FormVisits Forms { get; set; } = new();

    /// <summary>
    /// Each form's or cell's content as it was read the first time it was drawn, or null where it
    /// could not be decoded. A form drawn a thousand times on a page is decoded and parsed once.
    /// </summary>
    internal Dictionary<object, ContentInterpreter.ParsedContent> FormContent { get; } = new(ReferenceIdentity.Instance);

    /// <summary>
    /// Each image XObject's samples as they were decoded the first time it was drawn, or null where
    /// they could not be, with the resolution levels a JPX image lost. See <c>ContentInterpreter.ImageOf</c>.
    /// </summary>
    internal KeptByIntent<KeptImage> Images => _scope.Images;

    /// <summary>
    /// How many bytes of samples <see cref="Images"/> holds of images larger than
    /// <see cref="ContentInterpreter.SmallImageBytes"/>.
    /// </summary>
    internal long ImageBytesKept { get; set; }

    /// <summary>How many bytes of samples <see cref="Images"/> holds of the smaller images.</summary>
    internal long SmallImageBytesKept { get; set; }

    internal PdfDocument Document { get; set; }

    /// <summary>
    /// How many more bytes of content the render inflates, across the page, its forms and its
    /// pattern cells. See <see cref="ContentInterpreter.MaximumContentLength"/>.
    /// </summary>
    internal long ContentBytesLeft { get; set; } = ContentInterpreter.MaximumContentLength;

    /// <summary>
    /// How many more bytes of Type 3 glyph content the render runs. See
    /// <see cref="ContentInterpreter.MaximumGlyphContentBytes"/>.
    /// </summary>
    internal long GlyphContentBytesLeft { get; set; } = ContentInterpreter.MaximumGlyphContentBytes;

    /// <summary>How many groups are being composed, and soft masks read, one inside another.</summary>
    internal int GroupDepth { get; set; }

    /// <summary>See <see cref="PaintRouter.HasForeignSpace"/>.</summary>
    internal bool PageHasForeignSpace { get; set; }

    /// <summary>How many more calls the render replays out of soft masks.</summary>
    internal long SoftMaskWorkLeft { get; set; } = MaximumSoftMaskWork;

    /// <summary>
    /// Each soft mask dictionary as it was read the first time a <c>gs</c> set it, or null where
    /// it could not be, apart for each set of default colour spaces it was set under. No more than
    /// <see cref="MaximumShaders"/> are kept.
    /// </summary>
    internal KeptByIntent<ContentInterpreter.ReadSoftMask> SoftMasks { get; } = new();

    /// <summary>
    /// What each definition named as <c>/DefaultGray</c>, <c>/DefaultRGB</c> or <c>/DefaultCMYK</c>
    /// resolved to, the first time it stood in for a device space.
    /// </summary>
    internal Dictionary<object, RenderColorSpace> DefaultSpaces => _scope.DefaultSpaces;

    /// <summary>Whether each form's content may paint in a blend mode, as far as its resources say.</summary>
    internal Dictionary<object, bool> BlendModeUse { get; } = new(ReferenceIdentity.Instance);

    /// <summary>Which optional content the caller switched on or off, or null for the document's own default.</summary>
    internal PageOptionalContent OptionalContentSelection { get; init; }

    /// <summary>Read from the document the first time content asks about a group.</summary>
    internal OptionalContent OptionalContent { get; set; }

    /// <summary>What decodes JPX images, or null for a render that draws none.</summary>
    internal PageJpxDecoder JpxDecoder { get; init; }

    /// <summary>What answers a CMYK JPEG's inks before the device is asked, or null.</summary>
    internal PageJpegInkDecoder JpegInkDecoder { get; init; }


    /// <summary>What reads the content in place of drawing it, or null for a render.</summary>
    internal ContentObserver Observer { get; init; }

    /// <summary>The device the page is drawn onto, which decodes for content that is recorded too.</summary>
    internal PageDevice Decoder { get; set; }

    /// <summary>
    /// A shading dictionary as it was read the first time it was painted with, which may be null
    /// for one that could not be read. One whose colours depend on the rendering intent is read
    /// once for each intent it is painted under, and one painted from resources that name other
    /// default colour spaces is read again for them.
    /// </summary>
    internal ReadShading ShadingOf(PdfDictionary shading, string subject, ResourceScope resources,
        PageRenderingIntent intent)
    {
        var key = ReferenceIdentity.KeyOf(shading);
        if (_scope.Shadings.TryGet(key, resources.Defaults, intent, out var read))
            return read;

        var kept = _scope.Shadings.Count < MaximumShaders;
        read = Shadings.Read(shading, kept, this, subject, resources, intent);
        if (kept)
            _scope.Shadings.Keep(key, resources.Defaults, read is { IsIntentSensitive: true } ? intent : null, read);
        return read;
    }

    /// <summary>
    /// The tiling a pattern was recorded as in a colour, with its cell's default colour spaces,
    /// or null where it has not been.
    /// </summary>
    internal PageTiling TilingOf(PdfDictionary pattern, LockedColor? tint, DefaultSpaces defaults)
    {
        if (_scope.Tilings.TryGetValue(ReferenceIdentity.KeyOf(pattern), out var tints))
        {
            foreach (var (kept, keptDefaults, tiling) in tints)
            {
                if (Nullable.Equals(kept, tint) && keptDefaults.Equals(defaults))
                    return tiling;
            }
        }

        return null;
    }

    /// <summary>Whether a tiling recorded now for a pattern in a colour would be kept.</summary>
    internal bool KeepsTiling(PdfDictionary pattern) =>
        _scope.Tilings.TryGetValue(ReferenceIdentity.KeyOf(pattern), out var tints)
            ? tints.Count < MaximumTints
            : _scope.Tilings.Count < MaximumShaders;

    internal void Keep(PdfDictionary pattern, LockedColor? tint, DefaultSpaces defaults, PageTiling tiling)
    {
        var key = ReferenceIdentity.KeyOf(pattern);
        if (!_scope.Tilings.TryGetValue(key, out var tints))
            _scope.Tilings.Add(key, tints = []);
        tints.Add((tint, defaults, tiling));
    }

    /// <summary>What converts colour, and all the render has kept that holds colour it converted.</summary>
    internal sealed class ColorScope(RenderColor color)
    {
        internal RenderColor Color { get; } = color;

        internal KeptByIntent<ReadShading> Shadings { get; } = new();

        internal Dictionary<object, List<(LockedColor? Tint, DefaultSpaces Defaults, PageTiling Tiling)>> Tilings { get; } = new(ReferenceIdentity.Instance);

        internal KeptByIntent<KeptImage> Images { get; } = new();

        internal Dictionary<object, RenderColorSpace> DefaultSpaces { get; } = new(ReferenceIdentity.Instance);
    }
}

/// <summary>An image's samples as kept for a render, or null where it could not be read.</summary>
/// <param name="Samples">The samples.</param>
/// <param name="Reduction">
/// How many resolution levels a JPX image was decoded without, which serves a later draw only as
/// large again or smaller; 0 for any other image.
/// </param>
/// <param name="Under">The rendering intent it is kept for, or null where it is kept for all.</param>
/// <param name="FailsAt">
/// The fewest levels a decode of it at a larger size has failed at, so that a draw needing as many
/// or more is not tried again and draws these samples; -1 where none has.
/// </param>
internal sealed record KeptImage(PageImage Samples, int Reduction, PageRenderingIntent? Under, int FailsAt = -1);
