using System;
using System.IO;
using System.Numerics;
using PdfPinata.Pdf.Rendering;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.Metadata.Profiles.Icc;

namespace PdfPinata.Rendering.ImagePastel;

/// <summary>
/// Colour management for page rendering by PinataLabs.ImagePastel's ICC engine: ICCBased colour,
/// DeviceCMYK and a document's output intent are converted through their profiles to sRGB, or to
/// the RGB profile the caller names as the output.
/// </summary>
/// <remarks>
/// <para>
/// Hand one to a render, as <c>PageRenderOptions.ColorManagement</c> of PdfPinata.Rendering.Skia
/// or as the <c>colorManagement</c> argument of <see cref="PageRendering.Render"/>. It is opt-in
/// because it is not free: a page of a CMYK image of twelve million samples took some one and a
/// half seconds to render with it, where it took half a second without.
/// </para>
/// <para>
/// An instance holds no state a render changes, so one serves any number of renders on any
/// number of threads. Page rendering keeps the converters this makes with the document they were
/// made for.
/// </para>
/// </remarks>
public sealed class IccColorManagement : PageColorManagement
{
    private static readonly Lazy<PageColorProfile> Fogra39 = new(ReadFogra39);
    private static readonly Lazy<PageColorProfile> P3 = new(() => PageColorProfile.Read(IccProfileFactory.CreateDisplayP3().ToByteArray()));
    private static readonly Lazy<PageColorProfile> Adobe = new(() => PageColorProfile.Read(IccProfileFactory.CreateAdobeRgbCompatible().ToByteArray()));

    /// <summary>
    /// DeviceCMYK through <see cref="Fogra39Coated"/> where the document names no CMYK output
    /// intent, with black point compensation.
    /// </summary>
    public static IccColorManagement Default { get; } = new();

    /// <summary>
    /// The FOGRA39L profile this package carries: offset printing on coated paper, the press
    /// condition most European print work is prepared for.
    /// </summary>
    public static PageColorProfile Fogra39Coated => Fogra39.Value;

    /// <summary>
    /// Display P3 as an output profile: P3's primaries, a D65 white and sRGB's curve, which is
    /// what a wide-gamut display of a phone or a laptop shows.
    /// </summary>
    public static PageColorProfile DisplayP3 => P3.Value;

    /// <summary>An output profile compatible with Adobe RGB (1998).</summary>
    public static PageColorProfile AdobeRgb => Adobe.Value;

    /// <summary>As <see cref="Default"/>.</summary>
    public IccColorManagement()
        : this(Fogra39Coated)
    {
    }

    /// <param name="defaultCmykProfile">
    /// What DeviceCMYK means in a document whose output intent does not say: the profile of the
    /// press the caller has in mind. Null is no profile, and then DeviceCMYK with no CMYK output
    /// intent is drawn as it is with no colour management, by complement and multiply.
    /// </param>
    /// <param name="blackPointCompensation">
    /// Whether the darkest colour of a profile is drawn as the darkest sRGB has, which is how
    /// Acrobat and Ghostscript draw. Off, a press's black is the dark grey its ink measures.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="defaultCmykProfile"/> is not a CMYK profile.</exception>
    public IccColorManagement(PageColorProfile defaultCmykProfile, bool blackPointCompensation = true)
        : this(defaultCmykProfile, null, blackPointCompensation)
    {
    }

    /// <summary>Colour management that answers in an RGB space other than sRGB.</summary>
    /// <param name="defaultCmykProfile">
    /// What DeviceCMYK means in a document whose output intent does not say, or null for no profile.
    /// </param>
    /// <param name="outputProfile">
    /// The RGB profile the page's colours are converted to, such as <see cref="DisplayP3"/> or
    /// <see cref="AdobeRgb"/>: the space of the pixels a render makes. Null is sRGB.
    /// </param>
    /// <param name="blackPointCompensation">
    /// Whether the darkest colour of a profile is drawn as the darkest the output has.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="defaultCmykProfile"/> is not a CMYK profile, or <paramref name="outputProfile"/>
    /// is not an RGB one.
    /// </exception>
    public IccColorManagement(PageColorProfile defaultCmykProfile, PageColorProfile outputProfile,
        bool blackPointCompensation = true)
    {
        if (defaultCmykProfile is { ComponentCount: not 4 })
            throw new ArgumentException("The default CMYK profile's colours have " + defaultCmykProfile.ComponentCount + " components, not 4.", nameof(defaultCmykProfile));
        if (outputProfile is { ComponentCount: not 3 })
            throw new ArgumentException("The output profile's colours have " + outputProfile.ComponentCount + " components, not 3. A page is rendered to RGB.", nameof(outputProfile));

        DefaultCmykProfile = defaultCmykProfile;
        OutputProfile = outputProfile;
        BlackPointCompensation = blackPointCompensation;
    }

    /// <inheritdoc />
    public override PageColorProfile DefaultCmykProfile { get; }

    /// <inheritdoc />
    public override PageColorProfile OutputProfile { get; }

    /// <summary>Whether a profile's darkest colour is drawn as the darkest the output has.</summary>
    public bool BlackPointCompensation { get; }

    /// <inheritdoc />
    /// <remarks>
    /// Throws what the engine throws for a profile it finds corrupt or does not support, a
    /// device link among them. Page rendering takes that as the profile not being applied.
    /// </remarks>
    public override PageColorConverter CreateConverter(PageColorProfile source, PageRenderingIntent intent)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));

        var options = new IccColorTransformOptions
        {
            RenderingIntent = intent switch
            {
                PageRenderingIntent.AbsoluteColorimetric => IccRenderingIntent.AbsoluteColorimetric,
                PageRenderingIntent.Perceptual => IccRenderingIntent.Perceptual,
                PageRenderingIntent.Saturation => IccRenderingIntent.Saturation,
                _ => IccRenderingIntent.MediaRelativeColorimetric
            },
            BlackPointCompensation = BlackPointCompensation
        };

        // A null target is sRGB, which the engine describes itself. The output is parsed for each
        // converter, which is once for a profile and an intent of a document, so that no parsed
        // profile is shared between threads.
        var target = OutputProfile == null ? null : new IccProfile(OutputProfile.Data.ToArray());
        return new Converter(new IccColorTransform(new IccProfile(source.Data.ToArray()), target, options), source.ComponentCount);
    }

    private static PageColorProfile ReadFogra39()
    {
        using var resource = typeof(IccColorManagement).Assembly
            .GetManifestResourceStream("PdfPinata.Rendering.ImagePastel.FOGRA39L_coated.icc");
        var bytes = new MemoryStream();
        resource.CopyTo(bytes);
        return PageColorProfile.Read(bytes.ToArray());
    }

    /// <summary>
    /// One transform of the engine, handed page rendering's interleaved numbers as the vectors
    /// the engine takes: red, green and blue in X, Y and Z, a grey in all three, and the four
    /// inks in X, Y, Z and W.
    /// </summary>
    private sealed class Converter(IccColorTransform transform, int componentCount) : PageColorConverter
    {
        private const int ChunkSize = 256;

        public override void Convert(ReadOnlySpan<float> components, Span<float> rgb)
        {
            Span<Vector4> chunk = stackalloc Vector4[ChunkSize];
            var count = components.Length / componentCount;
            for (var first = 0; first < count; first += ChunkSize)
            {
                var colors = chunk.Slice(0, Math.Min(ChunkSize, count - first));
                for (var index = 0; index < colors.Length; index++)
                {
                    var from = components.Slice((first + index) * componentCount, componentCount);
                    colors[index] = componentCount switch
                    {
                        1 => new Vector4(from[0], from[0], from[0], 1),
                        3 => new Vector4(from[0], from[1], from[2], 1),
                        _ => new Vector4(from[0], from[1], from[2], from[3])
                    };
                }

                transform.Transform(colors);

                for (var index = 0; index < colors.Length; index++)
                {
                    var to = rgb.Slice((first + index) * 3, 3);
                    to[0] = colors[index].X;
                    to[1] = colors[index].Y;
                    to[2] = colors[index].Z;
                }
            }
        }
    }
}
