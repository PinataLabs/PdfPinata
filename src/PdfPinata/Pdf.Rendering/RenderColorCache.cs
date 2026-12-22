using System;
using System.Collections.Generic;
using PdfPinata.Internal;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The ICC profiles page rendering has read from one document, and the converters made of them,
/// kept so that each profile is read and each converter made once however many pages are
/// rendered. It is the document's, beside <see cref="RenderFontCache"/>, and under the same rule:
/// one page of a document is rendered at a time, so nothing here is locked.
/// </summary>
/// <remarks>
/// It is bound to one <see cref="PageColorManagement"/>. A render given another gets a new cache,
/// so a converter one engine made is never used for another.
/// </remarks>
internal sealed class RenderColorCache
{
    /// <summary>
    /// How many different profiles are kept for a document. One past it is read for each render
    /// that meets it.
    /// </summary>
    internal const int MaximumProfiles = 32;

    /// <summary>The largest profile read. Those shipped for presses are a megabyte or two.</summary>
    internal const int MaximumProfileBytes = 16 << 20;

    /// <summary>
    /// The most the lattices of a document's conversions keep together, some six or seven of CMYK. An
    /// image that would take them past it is converted exactly, which costs time and not memory.
    /// </summary>
    internal const int MaximumLatticeBytes = 16 << 20;

    // Streams are many where profiles are few: a writer that does not share objects embeds one
    // copy of sRGB for each image. A stream past this is decoded again each time it is met.
    private const int MaximumStreams = 4096;

    private readonly PdfDocument _document;
    private readonly Dictionary<object, ReadProfile> _byStream = new(ReferenceIdentity.Instance);
    private readonly List<ProfileConversions> _profiles = [];
    private readonly Dictionary<object, ReadProfile> _outputIntents = new(ReferenceIdentity.Instance);
    private ReadProfile? _defaultCmyk;
    private OutputCurves _outputCurves;
    private RenderColorCache _unproofed;

    /// <param name="management">What converts.</param>
    /// <param name="document">The document, or null for a page that has none, which has no output intent.</param>
    /// <exception cref="ArgumentException">The colour management's output profile is not of three components.</exception>
    internal RenderColorCache(PageColorManagement management, PdfDocument document)
    {
        Management = management;
        _document = document;

        if (management.OutputProfile is { } output)
        {
            if (output.ComponentCount != 3)
            {
                throw new ArgumentException(
                    $"The colour management's output profile has colours of {output.ComponentCount} components. A page is rendered to RGB, so it has to be an RGB profile.",
                    "colorManagement");
            }

            Srgb = new ProfileConversions(PageColorProfile.Read(PdfOutputIntents.SrgbProfile), "sRGB");
            WideRgb = new ProfileConversions(Rendering.WideRgb.Profile, "wide RGB");
        }
    }

    internal PageColorManagement Management { get; }

    /// <summary>The same for <see cref="PageColorManagement.Unproofed"/>, which is this where the colour management proofs nothing.</summary>
    internal RenderColorCache Unproofed
    {
        get
        {
            if (_unproofed == null)
            {
                var unproofed = Management.Unproofed ?? Management;
                _unproofed = ReferenceEquals(unproofed, Management) ? this : new RenderColorCache(unproofed, _document);
                _unproofed._unproofed = _unproofed;
            }

            return _unproofed;
        }
    }

    /// <summary>
    /// sRGB as a source: what the colour page rendering works out in sRGB itself is converted
    /// through where the colour management names an output profile. Null where it names none, and
    /// then the output is sRGB and nothing is read.
    /// </summary>
    internal ProfileConversions Srgb { get; }

    /// <summary>
    /// <see cref="Rendering.WideRgb"/> as a source: what CalGray, CalRGB and Lab colour is converted
    /// through where the colour management names an output profile. Null where it names none.
    /// </summary>
    internal ProfileConversions WideRgb { get; }

    /// <summary>
    /// The curves of the colour management's output profile, measured once. Null where the output
    /// is sRGB, by naming none or by naming a profile that is sRGB. A press's greys say nothing of
    /// the output's curves, so they are measured without the press.
    /// </summary>
    internal OutputCurves OutputCurves => !ReferenceEquals(Unproofed, this) ? Unproofed.OutputCurves
        : Srgb == null || Srgb.IsOutputSpace(this) ? null
        : _outputCurves ??= OutputCurves.Of(Srgb.For(PageRenderingIntent.RelativeColorimetric, this, out _));

    /// <summary>What the lattices of this document's conversions keep, which <see cref="MaximumLatticeBytes"/> bounds.</summary>
    internal int LatticeBytes { get; set; }

    /// <summary>
    /// The profile of the first entry of a page's <c>/OutputIntents</c> that has a
    /// <c>/DestOutputProfile</c> (ISO 32000-2 14.11.5), or of the catalog's where the page's name
    /// none (ISO 32000-1 14.11.5). Each array is read once, so pages that share one share the
    /// profile. Neither a profile nor a reason where neither names one.
    /// </summary>
    /// <param name="page">The page, or null for the document's alone.</param>
    internal ReadProfile OutputIntentOf(PdfPage page)
    {
        try
        {
            var read = OutputIntentIn(page?.Elements["/OutputIntents"]);
            return read.Profile != null || read.WhyNot != null
                ? read
                : OutputIntentIn(_document?.Catalog.Elements["/OutputIntents"]);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            return new ReadProfile("The output intents could not be read: " + ex.Message);
        }
    }

    private ReadProfile OutputIntentIn(PdfItem item)
    {
        if (PdfReference.Dereference(item) is not PdfArray intents)
            return default;

        var key = ReferenceIdentity.KeyOf(intents);
        if (!_outputIntents.TryGetValue(key, out var read))
        {
            read = ReadOutputIntent(intents);
            if (_outputIntents.Count < MaximumProfiles)
                _outputIntents.Add(key, read);
        }

        return read;
    }

    /// <summary>
    /// <see cref="PageColorManagement.DefaultCmykProfile"/>, asked for once. Neither a profile nor
    /// a reason where there is none.
    /// </summary>
    internal ReadProfile DefaultCmyk => _defaultCmyk ??= ReadDefaultCmyk();

    /// <summary>The profile of an ICCBased space's stream.</summary>
    /// <param name="stream">The profile stream.</param>
    /// <param name="isKept">
    /// False where the document already keeps <see cref="MaximumProfiles"/> others, so that the
    /// caller is the one to keep what this answers.
    /// </param>
    internal ReadProfile Of(PdfDictionary stream, out bool isKept) =>
        Of(ReferenceIdentity.KeyOf(stream), () => Read(stream, "/ICCBased"), out isKept);

    /// <summary>The profile a JPX image's <c>colr</c> box holds.</summary>
    /// <param name="image">The image dictionary, which the profile is kept under.</param>
    /// <param name="data">The profile's bytes.</param>
    /// <param name="isKept">As <see cref="Of(PdfDictionary, out bool)"/> answers it.</param>
    internal ReadProfile OfJpx(PdfDictionary image, ReadOnlyMemory<byte> data, out bool isKept) =>
        Of(ReferenceIdentity.KeyOf(image), () => PageColorProfile.TryRead(data, out var profile, out var whyNot)
            ? new ReadProfile(new ProfileConversions(profile, "/JPXDecode"))
            : new ReadProfile(whyNot), out isKept);

    private ReadProfile Of(object key, Func<ReadProfile> readProfile, out bool isKept)
    {
        isKept = true;
        if (_byStream.TryGetValue(key, out var read))
            return read;

        read = readProfile();
        if (read.Profile != null)
        {
            // Two streams of the same bytes, named in the same place, are one profile, and share its converters.
            var data = read.Profile.Profile.Data;
            var subject = read.Profile.Subject;
            var same = _profiles.Find(kept => kept.Subject == subject && kept.Profile.Data.Span.SequenceEqual(data.Span));
            if (same != null)
                read = new ReadProfile(same);
            else if (_profiles.Count < MaximumProfiles)
                _profiles.Add(read.Profile);
            else
            {
                isKept = false;
                read.Profile.IsKeptForOneRender = true;
            }
        }

        if (isKept && _byStream.Count < MaximumStreams)
            _byStream.Add(key, read);
        return read;
    }

    private static ReadProfile Read(PdfDictionary stream, string subject)
    {
        if (!PdfContentStreams.TryGetContent(stream, MaximumProfileBytes, tolerateDamage: false, out var bytes,
                out var truncated, out _, out _))
            return new ReadProfile("The profile's stream could not be decoded.");

        if (truncated)
            return new ReadProfile($"The profile is larger than {MaximumProfileBytes >> 20} MiB, and is not read.");

        return PageColorProfile.TryRead(bytes, out var profile, out var whyNot)
            ? new ReadProfile(new ProfileConversions(profile, subject))
            : new ReadProfile(whyNot);
    }

    /// <remarks>
    /// The profile is kept by its stream as an ICCBased one is, so arrays of many pages that name one
    /// stream, or streams of the same bytes, share its converters.
    /// </remarks>
    private ReadProfile ReadOutputIntent(PdfArray intents)
    {
        foreach (var item in intents.Elements)
        {
            if (PdfReference.Dereference(item) is PdfDictionary intent
                && PdfReference.Dereference(intent.Elements["/DestOutputProfile"]) is PdfDictionary stream)
                return Of(ReferenceIdentity.KeyOf(stream), () => Read(stream, "/OutputIntents"), out _);
        }

        return default;
    }

    private ReadProfile ReadDefaultCmyk()
    {
        try
        {
            var profile = Management.DefaultCmykProfile;
            if (profile == null)
                return default;

            return profile.ComponentCount == 4
                ? new ReadProfile(new ProfileConversions(profile, "DefaultCmyk"))
                : new ReadProfile($"The default CMYK profile's colours have {profile.ComponentCount} components, not 4.");
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            return new ReadProfile("The colour management could not say what its default CMYK profile is: " + ex.Message);
        }
    }
}

/// <summary>What reading a profile came to: the profile, or why there is none to draw through, or neither where nothing was named.</summary>
internal readonly struct ReadProfile
{
    internal ReadProfile(ProfileConversions profile) => Profile = profile;

    internal ReadProfile(string whyNot) => WhyNot = whyNot;

    internal ProfileConversions Profile { get; }

    internal string WhyNot { get; }
}

/// <summary>
/// One profile of one document and the converters made of it, one for each rendering intent it
/// has been drawn under.
/// </summary>
internal sealed class ProfileConversions
{
    private readonly Slot[] _byIntent = new Slot[4];
    private bool? _isOutputSpace;

    /// <param name="profile">The profile.</param>
    /// <param name="subject">What a report about it is about: where the document names it.</param>
    internal ProfileConversions(PageColorProfile profile, string subject)
    {
        Profile = profile;
        Subject = subject;
    }

    internal PageColorProfile Profile { get; }

    internal string Subject { get; }

    internal int ComponentCount => Profile.ComponentCount;

    /// <summary>
    /// Whether the document keeps no more profiles and this one lasts a render. Its conversions
    /// then convert every image exactly, because a lattice of theirs would be counted against the
    /// document's after it was gone.
    /// </summary>
    internal bool IsKeptForOneRender { get; set; }

    /// <summary>
    /// The conversion under an intent, made the first time it is asked for. Null where the colour
    /// management has none, answered none or threw, or where the one it made has since thrown,
    /// and then <paramref name="failure"/> says why. This is the one place page rendering asks a
    /// <see cref="PageColorManagement"/> for a converter.
    /// </summary>
    internal ColorConversion For(PageRenderingIntent intent, RenderColorCache cache, out string failure)
    {
        ref var slot = ref _byIntent[(int)intent];
        if (!slot.Asked)
        {
            slot.Asked = true;
            try
            {
                if (cache.Management.CreateConverter(Profile, intent) is { } converter)
                    slot.Conversion = new ColorConversion(converter, ComponentCount, IsKeptForOneRender ? null : cache);
                else
                    slot.Failure = "The colour management has no conversion for the profile.";
            }
            catch (Exception ex) when (!Unrecoverable.Is(ex))
            {
                slot.Failure = "The colour management could not read the profile: " + ex.Message;
            }
        }

        failure = slot.Failure ?? slot.Conversion.Failure;
        return failure == null ? slot.Conversion : null;
    }

    /// <summary>
    /// Whether a Gray or an RGB profile's colours are already the RGB a device paints: sRGB, or a
    /// gray of sRGB's curve. Such a profile is drawn as the plain device space, which costs
    /// nothing, where every colour of another goes through its converter. Worked out once.
    /// </summary>
    /// <remarks>
    /// It is measured and not read off the profile's description: a lattice of colours through
    /// the relative colorimetric converter, each answered within one level of 255 of itself. The
    /// one intent decides for all four.
    /// </remarks>
    internal bool IsOutputSpace(RenderColorCache cache)
    {
        _isOutputSpace ??= ComponentCount != 4
                           && For(PageRenderingIntent.RelativeColorimetric, cache, out _) is { } conversion
                           && conversion.IsIdentity();
        return _isOutputSpace.Value;
    }

    private struct Slot
    {
        internal bool Asked;
        internal ColorConversion Conversion;
        internal string Failure;
    }
}

/// <summary>
/// A converter as page rendering uses it: what the colour management made, with what it should
/// not have to care about. A colour asked for again is remembered, a converter that throws is not
/// asked again, and an image of more samples than a <see cref="ColorLattice"/> has points is
/// answered from one, sampled the first time it pays and kept for every image after.
/// </summary>
/// <remarks>
/// FOGRA39's converter costs about 200 nanoseconds a colour, so a CMYK image of twelve million
/// samples took some two and a half seconds of it. Its lattice costs about 50 milliseconds to
/// sample, 2.3 MB to keep and some 40 nanoseconds a sample, and is within 3 levels of 255 of the
/// converter. Fills, palettes, shadings and images of fewer samples are converted exactly, and so
/// is a sample at the edge of an output that is not sRGB.
/// <c>page-rendering.md</c>, item 14, has the measurements.
/// </remarks>
internal sealed class ColorConversion
{
    /// <summary>The most colours handed to a converter in one call.</summary>
    internal const int BatchSize = 4096;

    private const int MemoSize = 4096;
    private const int MemoKeyLength = 4;

    private readonly PageColorConverter _converter;
    private readonly RenderColorCache _cache;
    private ColorLattice _lattice;
    private bool _isLatticeRefused;

    // A page sets the same few colours over and over, and a shading samples neighbours that
    // round to the same floats. Each slot holds the last colour that hashed to it.
    private float[] _memoKeys;
    private PagePaint[] _memoColors;
    private bool[] _memoUsed;

    internal ColorConversion(PageColorConverter converter, int componentCount, RenderColorCache cache)
    {
        _converter = converter;
        ComponentCount = componentCount;
        _cache = cache;
    }

    internal int ComponentCount { get; }

    /// <summary>Why the converter is no longer asked, once it has thrown. Null until then.</summary>
    internal string Failure { get; private set; }

    /// <summary>One colour: what an operator sets, a palette entry, a shading's sample.</summary>
    /// <returns>False where the converter threw, now or before.</returns>
    internal bool TryOne(ReadOnlySpan<double> components, out PagePaint color)
    {
        Span<float> key = stackalloc float[MemoKeyLength];
        key.Clear();
        var hash = 0u;
        for (var index = 0; index < ComponentCount; index++)
        {
            if (index < components.Length)
                key[index] = Unit(components[index]);
            hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(key[index])) * 0x9E3779B1;
        }

        var slot = (int)(hash >> 20);
        var at = slot * MemoKeyLength;
        if (_memoUsed != null && _memoUsed[slot] && key.SequenceEqual(_memoKeys.AsSpan(at, MemoKeyLength)))
        {
            color = _memoColors[slot];
            return true;
        }

        Span<float> rgb = stackalloc float[3];
        if (!TryRun(key.Slice(0, ComponentCount), rgb))
        {
            color = default;
            return false;
        }

        color = new PagePaint(rgb[0], rgb[1], rgb[2]);
        _memoKeys ??= new float[MemoSize * MemoKeyLength];
        _memoColors ??= new PagePaint[MemoSize];
        _memoUsed ??= new bool[MemoSize];
        key.CopyTo(_memoKeys.AsSpan(at, MemoKeyLength));
        _memoColors[slot] = color;
        _memoUsed[slot] = true;
        return true;
    }

    /// <summary>A run of colours, at most <see cref="BatchSize"/> of them, each from 0 to 1.</summary>
    /// <param name="components">The colours, one after another.</param>
    /// <param name="rgb">Three numbers for each, which may be outside 0 to 1 and are the caller's to hold to it.</param>
    /// <returns>False where the converter threw, now or before, and what <paramref name="rgb"/> holds is not colour.</returns>
    internal bool TryRun(ReadOnlySpan<float> components, Span<float> rgb)
    {
        if (Failure != null)
            return false;

        try
        {
            _converter.Convert(components, rgb);
            return true;
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            Failure = "The colour management could not convert a colour: " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// A run of an image's colours, as <see cref="TryRun"/> takes them: through the lattice where
    /// the image has more samples than it has points, and exactly where it has fewer or where the
    /// document's lattices keep all they may.
    /// </summary>
    /// <param name="components">The colours, one after another.</param>
    /// <param name="rgb">Three numbers for each.</param>
    /// <param name="imageSamples">How many samples the whole image has.</param>
    /// <returns>As <see cref="TryRun"/> answers, and false too where the converter threw while the lattice was sampled.</returns>
    internal bool TryRunImage(ReadOnlySpan<float> components, Span<float> rgb, long imageSamples)
    {
        var points = ColorLattice.PointsFor(ComponentCount);
        if (Failure != null || points == 0 || imageSamples <= points || Lattice() is not { } lattice)
            return TryRun(components, rgb);

        return lattice.Run(components, rgb);
    }

    /// <summary>
    /// The lattice, sampled the first time it is asked for. Null where the document's lattices
    /// keep all they may, or where the converter threw.
    /// </summary>
    private ColorLattice Lattice()
    {
        if (_lattice != null || _isLatticeRefused || _cache == null)
            return _lattice;

        var curves = _cache.OutputCurves;
        var bytes = ColorLattice.BytesFor(ComponentCount, isOutputSrgb: curves == null);
        _isLatticeRefused = _cache.LatticeBytes + bytes > RenderColorCache.MaximumLatticeBytes;
        if (!_isLatticeRefused && (_lattice = ColorLattice.Sample(this, curves)) != null)
            _cache.LatticeBytes += bytes;
        return _lattice;
    }

    /// <summary>Whether a lattice of colours comes back as itself, within one level of 255.</summary>
    internal bool IsIdentity()
    {
        var steps = ComponentCount == 1 ? 17 : 5;
        var count = ComponentCount == 1 ? steps : steps * steps * steps;
        Span<float> components = stackalloc float[count * ComponentCount];
        for (var index = 0; index < count; index++)
        {
            for (int component = 0, rest = index; component < ComponentCount; component++, rest /= steps)
                components[index * ComponentCount + component] = rest % steps / (float)(steps - 1);
        }

        Span<float> rgb = stackalloc float[count * 3];
        if (!TryRun(components, rgb))
            return false;

        for (var index = 0; index < count; index++)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var expected = components[index * ComponentCount + (ComponentCount == 1 ? 0 : channel)];

                // Written so that an answer that is not a number is not the identity.
                if (!(Math.Abs(rgb[index * 3 + channel] - expected) <= 1f / 255))
                    return false;
            }
        }

        return true;
    }

    /// <summary>A component as a converter is handed it: held between 0 and 1, and 0 where it is not a number.</summary>
    internal static float Unit(double value) => value > 0 ? (float)Math.Min(value, 1) : 0;
}
