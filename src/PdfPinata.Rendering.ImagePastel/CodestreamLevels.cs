using System;

namespace PdfPinata.Rendering.ImagePastel;

/// <summary>
/// How many resolution levels a JPEG 2000 codestream's main header says every component has,
/// which is how many a decode may discard. ImagePastel refuses to discard more than a
/// tile-component has, and does not say how many that is.
/// </summary>
/// <remarks>
/// Only the main header is read: its COD and COC markers (ITU-T T.800 A.6.1, A.6.2), up to the
/// first tile-part. A tile-part may say fewer, and then the decode refuses the reduction and is
/// done again with none.
/// </remarks>
internal static class CodestreamLevels
{
    private const int Cod = 0xFF52;
    private const int Coc = 0xFF53;
    private const int Siz = 0xFF51;
    private const int Sot = 0xFF90;

    /// <summary>The fewest decomposition levels the main header gives a component, or 0 where it cannot be read.</summary>
    /// <param name="data">A raw codestream, or a JP2 or JPX file, whose first codestream is read.</param>
    internal static int MainHeaderMinimum(ReadOnlySpan<byte> data)
    {
        var start = data.IndexOf((ReadOnlySpan<byte>)[0xFF, 0x4F, 0xFF, 0x51]);
        if (start < 0)
            return 0;

        var codestream = data.Slice(start);
        var at = 2;
        var components = 0;
        var minimum = int.MaxValue;
        while (at + 4 <= codestream.Length)
        {
            var marker = codestream[at] << 8 | codestream[at + 1];
            var length = codestream[at + 2] << 8 | codestream[at + 3];
            if (marker == Sot || length < 2 || at + 2 + length > codestream.Length)
                break;

            var segment = codestream.Slice(at + 4, length - 2);
            switch (marker)
            {
                case Siz when segment.Length >= 36:
                    components = segment[34] << 8 | segment[35];
                    break;
                case Cod when segment.Length >= 6:
                    minimum = Math.Min(minimum, segment[5]);
                    break;
                case Coc when components > 0:
                    var levels = components < 257 ? 2 : 3;
                    if (segment.Length > levels)
                        minimum = Math.Min(minimum, segment[levels]);
                    break;
            }

            at += 2 + length;
        }

        return minimum == int.MaxValue ? 0 : minimum;
    }
}
