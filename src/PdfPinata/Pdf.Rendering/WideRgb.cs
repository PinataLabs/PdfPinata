using System;
using System.Buffers.Binary;
using System.Text;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// An RGB space with no curve, wide enough to hold XYZ, and the ICC profile that says what it is.
/// It is how the core hands an XYZ to a colour management, whose converters take the colours of a
/// Gray, an RGB or a CMYK profile, each component from 0 to 1.
/// </summary>
/// <remarks>
/// A component is (u + S) / 16, where u is X, Y or Z as a share of the D50 white's and S is the
/// sum of the three shares. Adding S lets a share be below 0, which the red of Display P3 is in Z:
/// held to 0, it would have 4 levels of 255 of blue in it. The 16 leaves room above white, because
/// how far out a colour is decides what the output holds of its other channels, and Lab with a*
/// and b* from -128 to 127 reaches 11.8. What this cannot hold is Lab of an L* below 35 whose a*
/// and b* are farther out than any real colour's, which no output holds either.
/// </remarks>
internal static class WideRgb
{
    private const double Room = 16;

    private const int HeaderLength = 128;
    private const int TagEntryLength = 12;

    private static readonly Lazy<PageColorProfile> LazyProfile = new(() => PageColorProfile.Read(ProfileBytes()));

    internal static PageColorProfile Profile => LazyProfile.Value;

    /// <summary>The components of an XYZ under the D50 white.</summary>
    internal static void FromXyz(double x, double y, double z, Span<double> rgb)
    {
        x /= XyzToSrgb.WhiteX;
        y /= XyzToSrgb.WhiteY;
        z /= XyzToSrgb.WhiteZ;
        var sum = x + y + z;
        rgb[0] = (x + sum) / Room;
        rgb[1] = (y + sum) / Room;
        rgb[2] = (z + sum) / Room;
    }

    // A version 2 display profile of a matrix and three curves with no entries, which are straight
    // lines (ICC.1:2001-04 6.3.2.2 and 6.5.3).
    private static byte[] ProfileBytes()
    {
        var text = Encoding.ASCII.GetBytes("Wide linear RGB\0");
        var description = new byte[12 + text.Length + 78];
        Encoding.ASCII.GetBytes("desc", description);
        BinaryPrimitives.WriteInt32BigEndian(description.AsSpan(8), text.Length);
        text.CopyTo(description, 12);

        var copyright = new byte[8 + text.Length];
        Encoding.ASCII.GetBytes("text", copyright);
        text.CopyTo(copyright, 8);

        var curve = new byte[12];
        Encoding.ASCII.GetBytes("curv", curve);

        // FromXyz undone: a component adds Room to its own share and takes a quarter of it from all
        // three, because the three components add up to four times the sum of the shares.
        const double fromAll = Room / 4;
        (string Signature, byte[] Data)[] tags =
        [
            ("desc", description),
            ("cprt", copyright),
            ("wtpt", Xyz(1, 1, 1)),
            ("rXYZ", Xyz(Room - fromAll, -fromAll, -fromAll)),
            ("gXYZ", Xyz(-fromAll, Room - fromAll, -fromAll)),
            ("bXYZ", Xyz(-fromAll, -fromAll, Room - fromAll)),
            ("rTRC", curve),
            ("gTRC", curve),
            ("bTRC", curve)
        ];

        var length = HeaderLength + 4 + tags.Length * TagEntryLength;
        foreach (var (_, data) in tags)
            length += Padded(data.Length);

        var profile = new byte[length];
        var header = profile.AsSpan(0, HeaderLength);
        BinaryPrimitives.WriteInt32BigEndian(header, length);
        header[8] = 2;
        header[9] = 0x10;
        Encoding.ASCII.GetBytes("mntrRGB XYZ ", header.Slice(12));
        BinaryPrimitives.WriteInt16BigEndian(header.Slice(24), 2000);
        BinaryPrimitives.WriteInt16BigEndian(header.Slice(26), 1);
        BinaryPrimitives.WriteInt16BigEndian(header.Slice(28), 1);
        Encoding.ASCII.GetBytes("acsp", header.Slice(36));
        Xyz(1, 1, 1).AsSpan(8).CopyTo(header.Slice(68));

        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(HeaderLength), tags.Length);
        var entry = HeaderLength + 4;
        var at = entry + tags.Length * TagEntryLength;
        foreach (var (signature, data) in tags)
        {
            Encoding.ASCII.GetBytes(signature, profile.AsSpan(entry));
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(entry + 4), at);
            BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(entry + 8), data.Length);
            data.CopyTo(profile, at);
            entry += TagEntryLength;
            at += Padded(data.Length);
        }

        return profile;
    }

    /// <summary>An XYZ tag's data, given as shares of the D50 white.</summary>
    private static byte[] Xyz(double x, double y, double z)
    {
        var data = new byte[20];
        Encoding.ASCII.GetBytes("XYZ ", data);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), Fixed(x * XyzToSrgb.WhiteX));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(12), Fixed(y * XyzToSrgb.WhiteY));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16), Fixed(z * XyzToSrgb.WhiteZ));
        return data;
    }

    private static int Fixed(double value) => (int)Math.Round(value * 65536);

    private static int Padded(int length) => (length + 3) & ~3;
}
