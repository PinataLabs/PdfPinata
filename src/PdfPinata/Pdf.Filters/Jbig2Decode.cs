using System;
using System.IO;
using System.Linq;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Implements the JBIG2Decode filter: a bilevel image coded by ITU-T T.88 (ISO/IEC 14492), as
/// scanned documents very often are.
/// <para>
/// ISO 32000-1 7.4.7. The data is the segments of one page with no file header, and the global
/// segments that <c>/JBIG2Globals</c> in the parameters names are read before them. It is decoded
/// to rows of 1 bit a pixel, each padded to a whole byte. A black pixel is 0 and a white one 1,
/// as an image of <c>/DeviceGray</c> with a default <c>/Decode</c> expects.
/// </para>
/// <para>
/// Damaged data decodes as far as it goes: the segments before the damage are drawn and the rest
/// of the page is left as it was. Where a <see cref="DecodeLimit"/> is given,
/// <see cref="DecodeLimit.Damaged"/> says that it happened. Data that holds no page at all cannot
/// be decoded.
/// </para>
/// </summary>
public sealed class Jbig2Decode : Filter
{
    /// <summary>The most bytes of global segments read: 64 MiB.</summary>
    private const long MaximumGlobalsLength = 1L << 26;

    /// <summary>
    /// Not supported: this library decodes JBIG2 data and does not write it.
    /// </summary>
    public override byte[] Encode(byte[] data) =>
        throw new NotSupportedException("JBIG2Decode data is decoded by this library and is not encoded.");

    /// <summary>
    /// Decodes the specified data, with the parameters of ISO 32000-1 Table 12.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The data holds no page, or its page is larger than is decoded.
    /// </exception>
    public override byte[] Decode(byte[] data, FilterParms parms)
    {
        ArgumentNullException.ThrowIfNull(data);

        var limit = parms?.Limit;
        var result = Jbig2Decoder.Decode(data, GlobalsOf(parms?.DecodeParms), limit?.MaximumLength ?? long.MaxValue);
        if (limit != null)
        {
            limit.Truncated |= result.Truncated;
            limit.Damaged |= result.Problem != null;
            limit.Produced += result.Data.Length;
        }

        return result.Data;
    }

    /// <summary>
    /// The global segments <c>/JBIG2Globals</c> names, with their own filters undone; or null
    /// where the parameters name none.
    /// </summary>
    /// <remarks>
    /// Global segments are segments, never a page, so a stream of them coded with JBIG2Decode is
    /// refused rather than decoded: decoding it would read its own <c>/JBIG2Globals</c>, which can
    /// name the stream itself.
    /// </remarks>
    /// <exception cref="InvalidDataException">The global segments cannot be read.</exception>
    internal static byte[] GlobalsOf(PdfDictionary parms)
    {
        if (PdfReference.Dereference(parms?.Elements["/JBIG2Globals"]) is not PdfDictionary { Stream: { } stream } globalsStream)
            return null;

        var filter = PdfReference.Dereference(globalsStream.Elements["/Filter"]);
        if (filter == null)
            return stream.Value ?? [];

        if (IsJbig2(filter) || filter is PdfArray filters && filters.Elements.Any(each => IsJbig2(PdfReference.Dereference(each))))
            throw new InvalidDataException("The /JBIG2Globals of JBIG2Decode data are themselves coded with JBIG2Decode, which global segments cannot be.");

        var limit = new DecodeLimit(MaximumGlobalsLength) { TolerateDamage = true };
        byte[] globals;
        try
        {
            globals = Filtering.Decode(stream.Value ?? [], filter, globalsStream.Elements["/DecodeParms"], limit);
        }
        catch (NotImplementedException)
        {
            globals = null;
        }

        if (globals == null || limit.Truncated)
            throw new InvalidDataException("The /JBIG2Globals of JBIG2Decode data cannot be decoded, or are more than 64 MiB.");
        return globals;

        static bool IsJbig2(PdfItem item) => item is PdfName { Value: "/JBIG2Decode" };
    }
}
