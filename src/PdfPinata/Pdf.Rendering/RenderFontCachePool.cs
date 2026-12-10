using System.Threading;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The font caches text extraction and image placement read one document's pages with. Each read
/// takes one, which no other read holds while it does, and gives it back when it is done: so
/// reads one after another share what was read from the fonts, and reads at the same time each
/// have a cache of their own.
/// </summary>
/// <remarks>
/// A cache may come to hold <see cref="RenderFontCache.DataByteBudget"/> and
/// <see cref="RenderFontCache.OutlineByteBudget"/>, about 160 MB, so no more than
/// <see cref="Capacity"/> are kept between reads. A burst of reads at once still builds a cache
/// for each, and those past the capacity are let go of as their reads end.
/// </remarks>
internal sealed class RenderFontCachePool
{
    /// <summary>The most caches kept between reads.</summary>
    internal const int Capacity = 4;

    private readonly RenderFontCache[] _kept = new RenderFontCache[Capacity];
    private volatile bool _closed;

    // Read through a property so each read is seen as a fresh read of the volatile field.
    private bool IsClosed => _closed;

    /// <summary>How many caches are kept, waiting for a read.</summary>
    internal int Count
    {
        get
        {
            var count = 0;
            for (var index = 0; index < _kept.Length; index++)
            {
                if (Volatile.Read(ref _kept[index]) != null)
                    count++;
            }

            return count;
        }
    }

    /// <summary>A kept cache, or a new one where none is.</summary>
    internal RenderFontCache Take()
    {
        for (var index = 0; index < _kept.Length; index++)
        {
            if (Interlocked.Exchange(ref _kept[index], null) is { } cache)
                return cache;
        }

        return new RenderFontCache();
    }

    /// <summary>Keeps a cache for the next read, or lets go of it where the pool is full or closed.</summary>
    internal void Return(RenderFontCache cache)
    {
        if (IsClosed)
            return;

        for (var index = 0; index < _kept.Length; index++)
        {
            if (Interlocked.CompareExchange(ref _kept[index], cache, null) == null)
                break;
        }

        // A close that ran on another thread while the cache was being put back did not see it.
        if (IsClosed)
            Close();
    }

    /// <summary>Lets go of every cache, and of every cache a read still holds when it gives it back.</summary>
    internal void Close()
    {
        _closed = true;
        for (var index = 0; index < _kept.Length; index++)
            Volatile.Write(ref _kept[index], null);
    }
}
