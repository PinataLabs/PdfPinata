namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What one render knows about colour: which object each device colour space is. Every
/// interpreter of a render shares it through <see cref="RenderContext.Color"/>.
/// </summary>
/// <remarks>
/// It is never null. A render with no colour management has <see cref="None"/>, whose three
/// spaces are the plain device spaces, so nothing that reads it asks whether colour is managed.
/// The plain spaces are reached through here alone, so that no call site can name "the
/// DeviceCMYK" and pass colour management by.
/// </remarks>
internal sealed class RenderColor
{
    internal static readonly RenderColor None = new();

    private RenderColor()
    {
        DeviceGray = new DeviceGrayColorSpace();
        DeviceRgb = new DeviceRgbColorSpace();
        DeviceCmyk = new DeviceCmykColorSpace();
    }

    internal RenderColorSpace DeviceGray { get; }

    internal RenderColorSpace DeviceRgb { get; }

    internal RenderColorSpace DeviceCmyk { get; }

    /// <summary>The device space of a name, or null for any other name.</summary>
    internal RenderColorSpace DeviceSpace(string name) => name switch
    {
        "/DeviceGray" => DeviceGray,
        "/DeviceRGB" => DeviceRgb,
        "/DeviceCMYK" => DeviceCmyk,
        _ => null
    };
}
