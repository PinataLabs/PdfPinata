using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace PdfPinata.Rendering.ImagePastel;

/// <summary>
/// The fewest resolution levels any component of any tile of a JPEG 2000 codestream has, which is
/// how many a decode may discard. ImagePastel refuses to discard more than a tile-component has,
/// and does not say how many that is.
/// </summary>
/// <remarks>
/// Read from the COD and COC markers (ITU-T T.800 A.6.1, A.6.2) of the main header and of every
/// tile-part header. No packet is read: a tile-part's length says where the next one starts.
/// </remarks>
internal static class CodestreamLevels
{
    private const int Siz = 0xFF51;
    private const int Cod = 0xFF52;
    private const int Coc = 0xFF53;
    private const int Sot = 0xFF90;
    private const int Sod = 0xFF93;
    private const int Eoc = 0xFFD9;

    /// <summary>
    /// The fewest decomposition levels, the main header's own where the tile-parts cannot be read,
    /// or 0 where that cannot be read either.
    /// </summary>
    /// <param name="data">A raw codestream, or a JP2 or JPX file, whose first codestream is read.</param>
    internal static int Fewest(ReadOnlySpan<byte> data)
    {
        var start = data.IndexOf((ReadOnlySpan<byte>)[0xFF, 0x4F, 0xFF, 0x51]);
        if (start < 0)
            return 0;

        var codestream = data.Slice(start);
        var components = 0;
        var main = new CodingStyles();
        var tileParts = 2;
        for (var at = tileParts; TryReadMarker(codestream, ref at, out var marker, out var segment) && marker is not (Sot or Eoc); tileParts = at)
        {
            if (marker == Siz && segment.Length >= 36)
                components = BinaryPrimitives.ReadUInt16BigEndian(segment.Slice(34));
            else if (!main.TryRead(marker, segment, components))
                return 0;
        }

        if (components == 0 || main.Default == null)
            return 0;

        var ascending = Enumerable.Range(0, components).OrderBy(component => main.Of(component)).ToArray();
        return FewestOfTiles(codestream, tileParts, main, ascending) ?? main.Of(ascending[0]).Value;
    }

    /// <summary>The fewest levels of the tiles the codestream holds, or null where it holds none or a tile-part is malformed.</summary>
    /// <param name="codestream">The codestream.</param>
    /// <param name="at">Where its first tile-part starts.</param>
    /// <param name="main">What the main header says.</param>
    /// <param name="ascending">The components, the ones of the fewest levels in the main header first.</param>
    private static int? FewestOfTiles(ReadOnlySpan<byte> codestream, int at, CodingStyles main, int[] ascending)
    {
        // Null for a tile whose headers say nothing of their own.
        var tiles = new Dictionary<int, CodingStyles>();
        while (at < codestream.Length)
        {
            var start = at;
            if (!TryReadMarker(codestream, ref at, out var marker, out var segment))
                return null;
            if (marker == Eoc)
                break;
            if (marker != Sot || segment.Length != 8)
                return null;

            var tile = BinaryPrimitives.ReadUInt16BigEndian(segment);
            var length = BinaryPrimitives.ReadUInt32BigEndian(segment.Slice(2));
            tiles.TryGetValue(tile, out var own);
            while (true)
            {
                if (!TryReadMarker(codestream, ref at, out marker, out segment))
                    return null;
                if (marker == Sod)
                    break;
                if (marker is Cod or Coc && !(own ??= new CodingStyles()).TryRead(marker, segment, ascending.Length))
                    return null;
            }

            tiles[tile] = own;

            // T.800 A.4.2: a length of 0 is a tile-part that runs to the end of the codestream.
            var end = length == 0 ? codestream.Length : start + (long)length;
            if (end < at)
                return null;
            at = (int)Math.Min(end, codestream.Length);
        }

        return tiles.Count == 0 ? null : tiles.Values.Min(own => FewestOfTile(own, main, ascending));
    }

    private static int FewestOfTile(CodingStyles own, CodingStyles main, int[] ascending)
    {
        if (own == null)
            return main.Of(ascending[0]).Value;

        // A tile's COC comes before its COD, and that before anything the main header says. Of the
        // components with no COC in the tile, the first has the fewest levels, so the rest are not
        // looked at: a file may have thousands of tiles and of components.
        var fewest = own.OfComponent.Count == 0 ? int.MaxValue : own.OfComponent.Values.Min();
        foreach (var component in ascending)
        {
            if (!own.OfComponent.ContainsKey(component))
                return Math.Min(fewest, (own.Default ?? main.Of(component)).Value);
        }

        return fewest;
    }

    /// <summary>Reads the marker at a position and its segment, if it has one, and moves past them. False where the data is not that.</summary>
    private static bool TryReadMarker(ReadOnlySpan<byte> codestream, ref int at, out int marker, out ReadOnlySpan<byte> segment)
    {
        marker = 0;
        segment = default;
        var rest = codestream.Slice(at);
        if (rest.Length < 2)
            return false;

        marker = BinaryPrimitives.ReadUInt16BigEndian(rest);
        if (marker < 0xFF00)
            return false;

        // T.800 Table A.1: these stand alone, with no length.
        if (marker is Sod or Eoc or >= 0xFF30 and <= 0xFF3F)
        {
            at += 2;
            return true;
        }

        if (rest.Length < 4)
            return false;
        var length = BinaryPrimitives.ReadUInt16BigEndian(rest.Slice(2));
        if (length < 2 || length > rest.Length - 2)
            return false;

        segment = rest.Slice(4, length - 2);
        at += 2 + length;
        return true;
    }

    /// <summary>The levels one header gives, or the headers of one tile's tile-parts together.</summary>
    private sealed class CodingStyles
    {
        /// <summary>The COD's levels, for every component with no COC, or null where there is no COD.</summary>
        public int? Default { get; private set; }

        /// <summary>Each COC's levels by its component.</summary>
        public Dictionary<int, int> OfComponent { get; } = [];

        public int? Of(int component) => OfComponent.TryGetValue(component, out var levels) ? levels : Default;

        /// <summary>Reads a COD or a COC and passes over any other marker. False where it is malformed.</summary>
        public bool TryRead(int marker, ReadOnlySpan<byte> segment, int components)
        {
            switch (marker)
            {
                case Cod:
                    if (segment.Length < 6)
                        return false;
                    Default = segment[5];
                    return true;
                case Coc:
                    var levels = components < 257 ? 2 : 3;
                    if (segment.Length <= levels)
                        return false;
                    var component = components < 257 ? segment[0] : BinaryPrimitives.ReadUInt16BigEndian(segment);
                    OfComponent[component] = segment[levels];
                    return component < components;
                default:
                    return true;
            }
        }
    }
}
