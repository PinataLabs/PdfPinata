using System;
using System.Collections.Generic;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What one render knows about colour: which object each device colour space is, and which an
/// ICCBased space's profile makes it. Every interpreter of a render shares it through
/// <see cref="RenderContext.Color"/>.
/// </summary>
/// <remarks>
/// <para>
/// It is never null. A render with no colour management has <see cref="None"/>, whose three
/// spaces are the plain device spaces, so nothing that reads it asks whether colour is managed.
/// The plain spaces are reached through here alone, so that no call site can name "the
/// DeviceCMYK" and pass colour management by.
/// </para>
/// <para>
/// With colour management, each device space is decided the first time content names it
/// (ISO 32000-1 14.11.5). DeviceCMYK is drawn through the output intent where that is a CMYK
/// profile, or else through <see cref="PageColorManagement.DefaultCmykProfile"/>, or else
/// plainly. DeviceRGB and DeviceGray are drawn through the output intent where it has as many
/// components and is not the RGB a device paints already, and plainly otherwise. The output intent
/// is the page's own where it names one (ISO 32000-2 14.11.5), and the document's otherwise.
/// </para>
/// <para>
/// These are the device spaces themselves. Where the resources name a <c>/DefaultGray</c>,
/// <c>/DefaultRGB</c> or <c>/DefaultCMYK</c>, colour in a device space is drawn in that instead,
/// and <see cref="ColorSpaces.Device"/> is what answers it.
/// </para>
/// <para>
/// What a profile cannot do is a fact about the document, kept in its
/// <see cref="RenderColorCache"/>. That the caller has been told is a fact about this render,
/// kept here, so each render reports a profile once.
/// </para>
/// </remarks>
internal sealed class RenderColor
{
    private static readonly RenderColorSpace PlainGray = new DeviceGrayColorSpace();
    private static readonly RenderColorSpace PlainRgb = new DeviceRgbColorSpace();
    private static readonly RenderColorSpace PlainCmyk = new DeviceCmykColorSpace();

    internal static readonly RenderColor None = new();

    private readonly RenderColorCache _cache;
    private readonly PdfPage _page;
    private readonly DiagnosticSink _sink;
    private readonly HashSet<object> _reported;
    private readonly Dictionary<object, ReadProfile> _unkept;
    private readonly HashSet<object> _overLimit;
    private RenderColorSpace _deviceGray;
    private RenderColorSpace _deviceRgb;
    private RenderColorSpace _deviceCmyk;
    private RenderColorSpace _srgbGray;
    private RenderColorSpace _srgbRgb;
    private RenderColorSpace _srgbCmyk;

    private RenderColor()
    {
        _deviceGray = PlainGray;
        _deviceRgb = PlainRgb;
        _deviceCmyk = PlainCmyk;
    }

    /// <param name="cache">The document's profiles, bound to the colour management of this render.</param>
    /// <param name="page">The page rendered, whose output intent is used, or null for the document's.</param>
    /// <param name="sink">Where a profile that is not applied is reported.</param>
    internal RenderColor(RenderColorCache cache, PdfPage page, DiagnosticSink sink)
    {
        _cache = cache;
        _page = page;
        _sink = sink;
        _reported = new HashSet<object>(ReferenceIdentity.Instance);
        _unkept = new Dictionary<object, ReadProfile>(ReferenceIdentity.Instance);
        _overLimit = new HashSet<object>(ReferenceIdentity.Instance);
    }

    /// <summary>Whether the render was given colour management, so that a colour may depend on the rendering intent.</summary>
    internal bool IsManaged => _cache != null;

    internal RenderColorSpace DeviceGray => _deviceGray ??= DeviceSpaceOf(1);

    internal RenderColorSpace DeviceRgb => _deviceRgb ??= DeviceSpaceOf(3);

    internal RenderColorSpace DeviceCmyk => _deviceCmyk ??= DeviceSpaceOf(4);

    internal static RenderColorSpace Plain(int componentCount) => componentCount switch
    {
        1 => PlainGray,
        3 => PlainRgb,
        _ => PlainCmyk
    };

    internal RenderColorSpace Unmanaged(int componentCount)
    {
        if (!ConvertsSrgb)
            return Plain(componentCount);

        return componentCount switch
        {
            1 => _srgbGray ??= new SrgbChainColorSpace(PlainGray, _cache.Srgb, this),
            3 => _srgbRgb ??= new ManagedColorSpace(_cache.Srgb, PlainRgb, this),
            _ => _srgbCmyk ??= new SrgbChainColorSpace(PlainCmyk, _cache.Srgb, this)
        };
    }

    /// <summary>A CalGray, CalRGB or Lab space as this render's output draws it.</summary>
    internal RenderColorSpace FromCie(CieColorSpace space) =>
        ConvertsSrgb ? new CieToOutputColorSpace(space, new SrgbChainColorSpace(space, _cache.Srgb, this), this) : space;

    /// <summary>
    /// Whether a press is between a colour and the output, whose gamut each intent maps in its own
    /// way. An output alone is a matrix, and draws the same under each.
    /// </summary>
    internal bool IsProofed => !ReferenceEquals(_cache.Unproofed, _cache);

    /// <summary>The intent a colour page rendering works out itself is converted to the output under.</summary>
    internal PageRenderingIntent IntentToOutput(PageRenderingIntent painted) =>
        IsProofed ? painted : PageRenderingIntent.RelativeColorimetric;

    /// <summary>
    /// The conversion of <see cref="WideRgb"/> into the output, or null where the colour management
    /// has none, which is not reported.
    /// </summary>
    internal ColorConversion WideRgbConversion(PageRenderingIntent painted) => _cache.WideRgb.For(IntentToOutput(painted), _cache, out _);

    private bool ConvertsSrgb => _cache?.Srgb is { } srgb && !srgb.IsOutputSpace(_cache);

    /// <summary>
    /// The device space of a name itself, or null for any other name. What content painting in it
    /// is drawn in is <see cref="ColorSpaces.Device"/>, which reads the resources' defaults.
    /// </summary>
    internal RenderColorSpace DeviceSpace(string name) => name switch
    {
        "/DeviceGray" => DeviceGray,
        "/DeviceRGB" => DeviceRgb,
        "/DeviceCMYK" => DeviceCmyk,
        _ => null
    };

    /// <summary>The space an ICCBased space's profile makes it.</summary>
    /// <param name="stream">The profile stream.</param>
    /// <param name="stand">What the space is drawn in without its profile: its alternate, or the device space of its <c>/N</c>.</param>
    /// <returns>
    /// A space drawn through the profile; the plain device space where the profile's colours are
    /// already the RGB a device paints; or null where the profile is not applied, which is this
    /// render having no colour management or the profile being unusable, and that is reported.
    /// </returns>
    internal RenderColorSpace IccBased(PdfDictionary stream, RenderColorSpace stand) =>
        _cache == null ? null : Profiled(ReferenceIdentity.KeyOf(stream), "/ICCBased", InItsAlternate,
            (out bool isKept) => _cache.Of(stream, out isKept), stand);

    /// <summary>The space a JPX image's embedded ICC profile makes it, as <see cref="IccBased"/> answers.</summary>
    /// <param name="image">The image dictionary, which the profile is kept under.</param>
    /// <param name="profile">The profile the image's <c>colr</c> box holds.</param>
    /// <param name="stand">What the image is drawn in without its profile: the device space of its number of components.</param>
    internal RenderColorSpace JpxProfile(PdfDictionary image, ReadOnlyMemory<byte> profile, RenderColorSpace stand) =>
        _cache == null ? null : Profiled(ReferenceIdentity.KeyOf(image), "/JPXDecode", ByItsComponents,
            (out bool isKept) => _cache.OfJpx(image, profile, out isKept), stand);

    private delegate ReadProfile ReadKept(out bool isKept);

    private RenderColorSpace Profiled(object key, string subject, string consequence, ReadKept readProfile,
        RenderColorSpace stand)
    {
        if (_overLimit.Contains(key))
            return null;

        if (!_unkept.TryGetValue(key, out var read))
        {
            read = readProfile(out var isKept);
            if (!isKept)
            {
                if (_unkept.Count >= RenderColorCache.MaximumProfiles)
                {
                    _overLimit.Add(key);
                    _sink.Report(PageRenderProblem.LimitReached, subject,
                        "The page draws through more ICC profiles than one render applies. Those past the limit are not applied." + consequence);
                    return null;
                }

                _unkept.Add(key, read);
            }
        }

        if (read.Profile is not { } profile)
        {
            ReportOnce(key, subject, read.WhyNot + consequence);
            return null;
        }

        if (profile.ComponentCount != stand.ComponentCount)
        {
            ReportOnce(key, subject,
                $"The profile's colours have {profile.ComponentCount} components, and the colour space {stand.ComponentCount}." + consequence);
            return null;
        }

        return profile.IsOutputSpace(_cache) ? Plain(profile.ComponentCount) : new ManagedColorSpace(profile, stand, this);
    }

    /// <summary>
    /// The conversion of a profile under an intent, or null where there is none, which is
    /// reported the first time this render meets it.
    /// </summary>
    internal ColorConversion ConversionOf(ProfileConversions profile, PageRenderingIntent intent)
    {
        var conversion = profile.For(intent, _cache, out var failure);
        if (conversion == null)
        {
            ReportOnce(profile, profile.Subject, failure + profile.Subject switch
            {
                "/ICCBased" => InItsAlternate,
                "/JPXDecode" => ByItsComponents,
                "/OutputIntents" => " Device colour of as many components is drawn as it is with no colour management.",
                "sRGB" => " Colour worked out in sRGB is drawn as sRGB numbers.",
                _ => Plainly
            });
        }

        return conversion;
    }

    private RenderColorSpace DeviceSpaceOf(int componentCount)
    {
        var profile = Named(_cache.OutputIntentOf(_page), "/OutputIntents", " The page is drawn as one that has no output intent.")
            is { } intent && intent.ComponentCount == componentCount
                ? intent
                : componentCount == 4 ? Named(_cache.DefaultCmyk, "DefaultCmyk", Plainly) : null;

        if (profile == null)
            return Unmanaged(componentCount);

        return profile.IsOutputSpace(_cache)
            ? Plain(componentCount)
            : new ManagedColorSpace(profile, Unmanaged(componentCount), this);
    }

    private ProfileConversions Named(ReadProfile read, string subject, string consequence)
    {
        if (read.WhyNot != null)
            ReportOnce(subject, subject, read.WhyNot + consequence);
        return read.Profile;
    }

    private void ReportOnce(object key, string subject, string message)
    {
        if (_reported.Add(key))
            _sink.Report(PageRenderProblem.UnsupportedColorProfile, subject, message);
    }

    private const string InItsAlternate = " The space is drawn in its alternate, or in the device space of its /N.";
    private const string ByItsComponents = " The image is drawn in the device space of its number of components.";
    private const string Plainly = " DeviceCMYK is drawn by complement and multiply.";
}
