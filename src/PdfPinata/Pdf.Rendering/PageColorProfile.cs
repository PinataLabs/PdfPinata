using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// An ICC profile that has been looked at: it is long enough to have a header, says it is a
/// profile, and says how many components its colours have. Nothing more is promised of it.
/// </summary>
[Experimental("PPEXP001")]
public sealed class PageColorProfile
{
    private const int HeaderLength = 128;

    private PageColorProfile(ReadOnlyMemory<byte> data, int componentCount)
    {
        Data = data;
        ComponentCount = componentCount;
    }

    /// <summary>The profile's bytes. In a PDF, its stream after the filters are undone.</summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>
    /// 1 for a profile of Gray colours, 3 for RGB and 4 for CMYK. A profile of any other colours
    /// is not a <see cref="PageColorProfile"/>.
    /// </summary>
    public int ComponentCount { get; }

    /// <summary>Reads a profile's header.</summary>
    /// <param name="data">The profile. It is kept and not copied, so it must not change afterwards.</param>
    /// <param name="profile">The profile, or null.</param>
    /// <param name="whyNot">Why the bytes are not a profile page rendering draws through, in plain words, or null.</param>
    /// <returns>False when the bytes are not an ICC profile of Gray, RGB or CMYK colours.</returns>
    public static bool TryRead(ReadOnlyMemory<byte> data, out PageColorProfile profile, out string whyNot)
    {
        profile = null;
        var header = data.Span;
        if (header.Length < HeaderLength || !header.Slice(36, 4).SequenceEqual("acsp"u8))
        {
            whyNot = "It is not an ICC profile: it has no header that says it is one.";
            return false;
        }

        var size = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (size < HeaderLength || size > header.Length)
        {
            whyNot = "The profile says it is " + size + " bytes long, and " + header.Length + " bytes of it are there.";
            return false;
        }

        var profileClass = header.Slice(12, 4);
        if (profileClass.SequenceEqual("link"u8) || profileClass.SequenceEqual("abst"u8))
        {
            whyNot = "The profile is a device link or an abstract profile, which describes no device's colours.";
            return false;
        }

        var space = header.Slice(16, 4);
        var componentCount = space.SequenceEqual("GRAY"u8) ? 1
            : space.SequenceEqual("RGB "u8) ? 3
            : space.SequenceEqual("CMYK"u8) ? 4
            : 0;
        if (componentCount == 0)
        {
            whyNot = "The profile's colours are neither Gray, RGB nor CMYK.";
            return false;
        }

        whyNot = null;
        profile = new PageColorProfile(data, componentCount);
        return true;
    }

    /// <summary>Reads a profile's header, for a profile of the caller's own.</summary>
    /// <param name="data">The profile. It is kept and not copied, so it must not change afterwards.</param>
    /// <exception cref="ArgumentException">Where <see cref="TryRead"/> answers false.</exception>
    public static PageColorProfile Read(ReadOnlyMemory<byte> data) =>
        TryRead(data, out var profile, out var whyNot) ? profile : throw new ArgumentException(whyNot, nameof(data));
}
