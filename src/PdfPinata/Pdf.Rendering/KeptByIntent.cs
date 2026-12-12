using System.Collections.Generic;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What a render keeps of the objects it has read, an image's samples, a shading or a soft mask: once where
/// the rendering intent does not change it, and once for each intent where it does, and apart for
/// each set of <see cref="DefaultSpaces"/> it is drawn under.
/// </summary>
/// <remarks>
/// Only colour drawn through a profile depends on the intent, so a render with no colour
/// management keeps one of each, as it did before there was an intent to ask about.
/// </remarks>
internal sealed class KeptByIntent<T> where T : class
{
    private const int AnyIntent = -1;

    private readonly Dictionary<(object Owner, DefaultSpaces Defaults, int Intent), T> _kept = new(Keys.Instance);

    internal int Count => _kept.Count;

    /// <summary>Whether the object was kept for these defaults and this intent or for all intents. What is kept may be null.</summary>
    internal bool TryGet(object owner, DefaultSpaces defaults, PageRenderingIntent intent, out T kept) =>
        _kept.TryGetValue((owner, defaults, AnyIntent), out kept) || _kept.TryGetValue((owner, defaults, (int)intent), out kept);

    /// <param name="owner">The object read, as <see cref="ReferenceIdentity.KeyOf"/> answers it.</param>
    /// <param name="defaults">The default colour spaces of the resources it was read from.</param>
    /// <param name="intent">The intent it was read under, or null where it is the same under any.</param>
    /// <param name="kept">What was read, which may be null for an object that could not be.</param>
    internal void Keep(object owner, DefaultSpaces defaults, PageRenderingIntent? intent, T kept) =>
        _kept[(owner, defaults, intent is { } one ? (int)one : AnyIntent)] = kept;

    private sealed class Keys : IEqualityComparer<(object Owner, DefaultSpaces Defaults, int Intent)>
    {
        internal static readonly Keys Instance = new();

        public bool Equals((object Owner, DefaultSpaces Defaults, int Intent) x, (object Owner, DefaultSpaces Defaults, int Intent) y) =>
            ReferenceEquals(x.Owner, y.Owner) && x.Defaults.Equals(y.Defaults) && x.Intent == y.Intent;

        public int GetHashCode((object Owner, DefaultSpaces Defaults, int Intent) key) =>
            (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Owner) * 31 + key.Defaults.GetHashCode()) * 31 + key.Intent;
    }
}
