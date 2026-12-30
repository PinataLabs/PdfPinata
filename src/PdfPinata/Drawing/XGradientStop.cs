using System;

namespace PdfPinata.Drawing;

/// <summary>A colour and the place along a gradient where it is that colour.</summary>
/// <remarks>
/// The colour and the alpha are each interpolated between stops, and not premultiplied as CSS does
/// it, so a fade to transparent black darkens on the way: give the transparent stop the colour of
/// its neighbour to fade without that.
/// </remarks>
public readonly record struct XGradientStop
{
    /// <summary>Initializes a new stop.</summary>
    /// <param name="color">The colour of the gradient at this stop.</param>
    /// <param name="offset">
    /// Where the stop is, from 0, the start of the gradient, to 1, its end.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The offset is not between 0 and 1.</exception>
    public XGradientStop(XColor color, double offset)
    {
        if (!(offset >= 0 && offset <= 1))
            throw new ArgumentOutOfRangeException(nameof(offset), offset,
                "The offset of a gradient stop is outside 0..1.");

        Color = color;
        Offset = offset;
    }

    /// <summary>The colour of the gradient at this stop.</summary>
    public XColor Color { get; }

    /// <summary>Where the stop is, from 0, the start of the gradient, to 1, its end.</summary>
    public double Offset { get; }
}
