using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The resources the names in a content stream are looked up in: a page's, or a form XObject's.
/// </summary>
internal sealed class ResourceScope
{
    private readonly PdfDictionary _resources;
    private readonly ResourceScope _parent;
    private DefaultSpaces _defaults;

    private ResourceScope(PdfDictionary resources, ResourceScope parent)
    {
        _resources = resources;
        _parent = parent;
    }

    /// <summary>The resources of a page, which may be none.</summary>
    internal static ResourceScope OfPage(PdfPage page) =>
        new(page.Elements.GetDictionary(PdfPage.InheritablePageKeys.Resources), null);

    /// <summary>
    /// The resources of a form drawn from this scope: its own where it has them, and otherwise
    /// those of whatever drew it, which is how forms were written before they carried their own.
    /// </summary>
    internal ResourceScope ForForm(PdfDictionary form)
    {
        var own = form.Elements.GetDictionary(PdfPage.InheritablePageKeys.Resources);
        return own == null ? this : new ResourceScope(own, this);
    }

    /// <summary>
    /// What device colour is drawn in here (ISO 32000-1 8.6.5.6): for each of
    /// <c>/DefaultGray</c>, <c>/DefaultRGB</c> and <c>/DefaultCMYK</c>, the definition these
    /// resources name, or else the one the scope that drew them has.
    /// </summary>
    /// <remarks>
    /// The standard names the current resource dictionary alone. A form whose own resources name
    /// no default is drawn in the page's here because Ghostscript draws it so.
    /// </remarks>
    internal DefaultSpaces Defaults => _defaults ??= ReadDefaults();

    /// <summary>The dictionary a name stands for in a category such as <c>/Font</c>, or null.</summary>
    internal PdfDictionary Lookup(string category, string name) =>
        _resources?.Elements.GetDictionary(category)?.Elements.GetDictionary(name);

    /// <summary>
    /// What a name stands for in a category whose entries need not be dictionaries, such as
    /// <c>/ColorSpace</c>, where one may be a name or an array. Null when there is none.
    /// </summary>
    internal PdfItem LookupItem(string category, string name)
    {
        var item = PdfReference.Dereference(_resources?.Elements.GetDictionary(category)?.Elements[name]);
        return PdfItemValues.IsNull(item) ? null : item;
    }

    private DefaultSpaces ReadDefaults()
    {
        var inherited = _parent?.Defaults ?? DefaultSpaces.None;
        var gray = LookupItem("/ColorSpace", "/DefaultGray");
        var rgb = LookupItem("/ColorSpace", "/DefaultRGB");
        var cmyk = LookupItem("/ColorSpace", "/DefaultCMYK");
        return gray == null && rgb == null && cmyk == null
            ? inherited
            : new DefaultSpaces(gray ?? inherited.Gray, rgb ?? inherited.Rgb, cmyk ?? inherited.Cmyk);
    }
}

/// <summary>
/// The definitions of the colour spaces a scope draws DeviceGray, DeviceRGB and DeviceCMYK in,
/// each null where the device space is drawn as itself. Two are equal when they hold the same
/// definitions, so that an image or a shading read under one serves a draw under the other.
/// </summary>
internal sealed record DefaultSpaces(PdfItem Gray, PdfItem Rgb, PdfItem Cmyk)
{
    internal static readonly DefaultSpaces None = new(null, null, null);

    /// <summary>The definition that stands in for the device space of a number of components, or null.</summary>
    internal PdfItem For(int componentCount) => componentCount switch
    {
        1 => Gray,
        3 => Rgb,
        4 => Cmyk,
        _ => null
    };
}
