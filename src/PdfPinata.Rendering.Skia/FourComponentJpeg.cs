using System;

namespace PdfPinata.Rendering.Skia;

/// <summary>
/// Reads the headers of a JPEG of four components, and makes copies of it in which some
/// components' samples are a constant.
/// </summary>
/// <remarks>
/// SkiaSharp's codec answers RGB alone, and of a JPEG of four components it answers each of the
/// first three samples multiplied by the fourth (<c>R = c * k / 255</c>, and so on), whatever the
/// file's markers say. The samples cannot be read back from that product, but a copy whose black
/// samples are a constant, and another whose other three are, can: a quantisation table of zeros
/// makes a component's samples 128 whatever they were, and the header is all that changes. The
/// zero table goes in just before the first scan, under an identifier the file never defines,
/// before that scan or between two later ones, because a decoder takes each table as it stands
/// when a scan starts, and a table the file defined later than the copy's would overwrite it.
/// <para>
/// What comes back is the samples as libjpeg-turbo hands them to Skia: after the transform out of
/// YCCK where an Adobe marker says the file is in it, and with nothing inverted. Flattening the
/// first three components of such a file leaves 127 and not 128 in their place, because the
/// transform's last step takes each from 255.
/// </para>
/// </remarks>
internal static class FourComponentJpeg
{
    /// <summary>
    /// Whether <paramref name="jpeg"/> has four components, and what the markers before its first
    /// scan say of them.
    /// </summary>
    /// <param name="jpeg">The file.</param>
    /// <param name="hasAdobeMarker">
    /// Whether there is an Adobe <c>APP14</c> marker libjpeg-turbo takes for one: of its full
    /// length of 12 bytes of data, whose last is the transform.
    /// </param>
    /// <param name="isYcck">
    /// Whether libjpeg-turbo transforms the samples out of YCCK: the marker names a transform
    /// other than 0, which is none.
    /// </param>
    internal static bool Is(ReadOnlySpan<byte> jpeg, out bool hasAdobeMarker, out bool isYcck)
    {
        var isFourComponents = Read(jpeg, out var header);
        hasAdobeMarker = header.HasAdobeMarker;
        isYcck = header.IsYcck;
        return isFourComponents;
    }

    /// <summary>
    /// Copies <paramref name="jpeg"/> with the quantisation table of some of its components
    /// replaced by zeros.
    /// </summary>
    /// <param name="jpeg">A JPEG for which <see cref="Is"/> answered true.</param>
    /// <param name="first">The zero-based index of the first component to flatten, in the frame header's order.</param>
    /// <param name="count">How many components to flatten.</param>
    /// <returns>The copy, or null when the file defines or uses all four table identifiers a JPEG may have.</returns>
    internal static byte[] WithComponentsFlattened(ReadOnlySpan<byte> jpeg, int first, int count)
    {
        if (!Read(jpeg, out var header))
            return null;

        var free = -1;
        for (var id = 0; id < 4; id++)
        {
            if ((header.Tables & (1 << id)) == 0)
            {
                free = id;
                break;
            }
        }

        if (free < 0)
            return null;

        // The segment: marker, length of 67, the table's precision and identifier, 64 zero bytes.
        const int tableSegment = 69;
        var scan = header.Scan;
        var copy = new byte[jpeg.Length + tableSegment];
        jpeg[..scan].CopyTo(copy);
        copy[scan] = 0xFF;
        copy[scan + 1] = 0xDB;
        copy[scan + 2] = 0;
        copy[scan + 3] = 67;
        copy[scan + 4] = (byte)free;
        jpeg[scan..].CopyTo(copy.AsSpan(scan + tableSegment));
        for (var component = first; component < first + count; component++)
            copy[header.Frame + 10 + 3 * component + 2] = (byte)free;
        return copy;
    }

    private struct Header
    {
        /// <summary>The offset of the frame header's marker.</summary>
        internal int Frame;

        /// <summary>The offset of the first scan's marker.</summary>
        internal int Scan;

        /// <summary>Which of the four quantisation table identifiers the components use or the file defines, as bits.</summary>
        internal int Tables;

        internal bool HasAdobeMarker;

        internal bool IsYcck;
    }

    private static bool Read(ReadOnlySpan<byte> jpeg, out Header header)
    {
        header = new Header { Frame = -1, Scan = -1 };
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            return false;

        var at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF)
        {
            var marker = jpeg[at + 1];
            if (marker == 0xFF)
            {
                at++;
                continue;
            }

            if (marker == 0xD9)
                break;

            if (marker == 0xDA)
            {
                header.Scan = at;
                break;
            }

            var length = (jpeg[at + 2] << 8) | jpeg[at + 3];
            if (length < 2 || at + 2 + length > jpeg.Length)
                return false;

            if (marker == 0xEE && length >= 14 && jpeg.Slice(at + 4, 5).SequenceEqual("Adobe"u8))
            {
                header.HasAdobeMarker = true;
                header.IsYcck = jpeg[at + 15] != 0;
            }

            if (marker == 0xDB)
                header.Tables |= TablesDefined(jpeg.Slice(at + 4, length - 2));

            var isFrame = marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
            if (isFrame && header.Frame < 0)
            {
                if (length < 8 || jpeg[at + 9] != 4 || length < 8 + 3 * 4)
                    return false;

                header.Frame = at;
                for (var component = 0; component < 4; component++)
                    header.Tables |= 1 << (jpeg[at + 10 + 3 * component + 2] & 3);
            }

            at += 2 + length;
        }

        if (header.Frame < 0 || header.Scan < header.Frame)
            return false;

        header.Tables |= TablesDefinedBetweenScans(jpeg[header.Scan..]);
        return true;
    }

    // The identifiers of the tables defined from the first scan to the end of the image, as bits.
    // Every segment is stepped over by its length, a scan's header included, and a scan's data by
    // looking for the next marker: in it a zero or a restart marker follows every 0xFF.
    private static int TablesDefinedBetweenScans(ReadOnlySpan<byte> scans)
    {
        var defined = 0;
        var at = 0;
        while (at + 4 <= scans.Length)
        {
            var marker = scans[at + 1];
            if (scans[at] != 0xFF || marker is 0x00 or 0xFF or >= 0xD0 and <= 0xD7)
            {
                var next = scans[(at + 1)..].IndexOf((byte)0xFF);
                if (next < 0)
                    break;

                at += 1 + next;
                continue;
            }

            if (marker == 0xD9)
                break;

            var length = (scans[at + 2] << 8) | scans[at + 3];
            if (length < 2 || at + 2 + length > scans.Length)
                break;

            if (marker == 0xDB)
                defined |= TablesDefined(scans.Slice(at + 4, length - 2));

            at += 2 + length;
        }

        return defined;
    }

    // The identifiers of the tables a definition's segment holds, as bits.
    private static int TablesDefined(ReadOnlySpan<byte> tables)
    {
        var defined = 0;
        for (var table = 0; table < tables.Length;)
        {
            defined |= 1 << (tables[table] & 3);
            table += tables[table] >> 4 == 0 ? 65 : 129;
        }

        return defined;
    }
}
