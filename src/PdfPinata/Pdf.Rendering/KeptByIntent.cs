using System.Collections.Generic;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What a render keeps of the objects it has read, an image's samples or a shading: once where
/// the rendering intent does not change it, and once for each intent where it does.
/// </summary>
/// <remarks>
/// Only colour drawn through a profile depends on the intent, so a render with no colour
/// management keeps one of each, as it did before there was an intent to ask about.
/// </remarks>
internal sealed class KeptByIntent<T> where T : class
{
    private const int AnyIntent = -1;

    private readonly Dictionary<(object Owner, int Intent), T> _kept = new(Keys.Instance);

    internal int Count => _kept.Count;

    /// <summary>Whether the object was kept for this intent or for all of them. What is kept may be null.</summary>
    internal bool TryGet(object owner, PageRenderingIntent intent, out T kept) =>
        _kept.TryGetValue((owner, AnyIntent), out kept) || _kept.TryGetValue((owner, (int)intent), out kept);

    /// <param name="owner">The object read, as <see cref="ReferenceIdentity.KeyOf"/> answers it.</param>
    /// <param name="intent">The intent it was read under, or null where it is the same under any.</param>
    /// <param name="kept">What was read, which may be null for an object that could not be.</param>
    internal void Keep(object owner, PageRenderingIntent? intent, T kept) =>
        _kept[(owner, intent is { } one ? (int)one : AnyIntent)] = kept;

    private sealed class Keys : IEqualityComparer<(object Owner, int Intent)>
    {
        internal static readonly Keys Instance = new();

        public bool Equals((object Owner, int Intent) x, (object Owner, int Intent) y) =>
            ReferenceEquals(x.Owner, y.Owner) && x.Intent == y.Intent;

        public int GetHashCode((object Owner, int Intent) key) =>
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Owner) * 31 + key.Intent;
    }
}
