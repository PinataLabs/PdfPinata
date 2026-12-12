using System;
using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// The samples of an image as its file stores them, before any colour is made of them: what
/// <see cref="PageDevice.DecodeComponents"/> answers. Rows from the top, no padding between rows,
/// one byte a component.
/// </summary>
/// <remarks>
/// It is not a <see cref="PageImage"/> and a device is never asked to draw one. Page rendering
/// takes each sample through the image's <c>/Decode</c> array, its colour key and its colour
/// space, and what <see cref="PageDevice.DrawImage"/> is handed is the colour that comes of it.
/// </remarks>
[Experimental("PPEXP001")]
public sealed class PageImageComponents
{
    private PageImageComponents(int width, int height, int componentCount, ReadOnlyMemory<byte> data)
    {
        Width = width;
        Height = height;
        ComponentCount = componentCount;
        Data = data;
    }

    /// <summary>The width in samples. At least 1.</summary>
    public int Width { get; }

    /// <summary>The height in samples. At least 1.</summary>
    public int Height { get; }

    /// <summary>How many components a sample has. Four is the only number there is a factory for.</summary>
    public int ComponentCount { get; }

    /// <summary>
    /// The samples: <see cref="Width"/> times <see cref="Height"/> of them,
    /// <see cref="ComponentCount"/> bytes each, in the order the file's components are in.
    /// </summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>The samples of an image of four components.</summary>
    /// <param name="width">The width in samples.</param>
    /// <param name="height">The height in samples.</param>
    /// <param name="data">Four bytes a sample, one for each component in the file's order, rows from the top.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is less than 1.</exception>
    /// <exception cref="ArgumentException"><paramref name="data"/> is not four bytes for every sample.</exception>
    public static PageImageComponents FromFourComponents(int width, int height, ReadOnlyMemory<byte> data)
    {
        if (width < 1)
            throw new ArgumentOutOfRangeException(nameof(width), width, "An image is at least one sample wide.");
        if (height < 1)
            throw new ArgumentOutOfRangeException(nameof(height), height, "An image is at least one sample high.");
        if (data.Length != (long)width * height * 4)
        {
            throw new ArgumentException(
                $"An image of {width} by {height} samples of four components takes {(long)width * height * 4} bytes, and {data.Length} were given.",
                nameof(data));
        }

        return new PageImageComponents(width, height, 4, data);
    }
}
