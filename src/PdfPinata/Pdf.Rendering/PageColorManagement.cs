using System;
using System.Diagnostics.CodeAnalysis;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// Turns colours of an ICC profile into the RGB a device paints. Page rendering decides which
/// profile a colour is in, which intent governs it, and what to do when this cannot answer. An
/// implementation does the arithmetic and nothing else.
/// </summary>
/// <remarks>
/// <para>
/// It is handed to <see cref="PageRendering.Render"/>. A render given none draws as it always
/// has: DeviceCMYK by complement and multiply, an ICCBased space in its alternate, and the
/// document's output intent not read.
/// </para>
/// <para>
/// One instance may serve renders of different documents on different threads, so it holds no
/// state a render changes. It is an abstract class and not an interface for the reason
/// <see cref="PageDevice"/> is: a later member arrives as a virtual with a body.
/// </para>
/// </remarks>
[Experimental("PPEXP001")]
public abstract class PageColorManagement
{
    /// <summary>A converter from a profile's colours to output RGB under an intent.</summary>
    /// <param name="source">The profile the colours are in.</param>
    /// <param name="intent">The rendering intent.</param>
    /// <returns>
    /// The converter, or null when the profile is of a kind this does not convert. Null and any
    /// exception mean the same to page rendering: the profile is not applied, the colour is drawn
    /// as it is without colour management, and the render reports
    /// <see cref="PageRenderProblem.UnsupportedColorProfile"/>. It is asked once for a profile and
    /// an intent of a document, not once for each colour.
    /// </returns>
    public abstract PageColorConverter CreateConverter(PageColorProfile source, PageRenderingIntent intent);

    /// <summary>
    /// The profile DeviceCMYK is drawn through in a document whose output intent is not a CMYK
    /// profile. Null, which is what this answers, leaves DeviceCMYK to complement and multiply.
    /// </summary>
    public virtual PageColorProfile DefaultCmykProfile => null;
}

/// <summary>
/// Converts colours of one profile under one intent. An instance does not change once made, and
/// is safe to call from any thread.
/// </summary>
[Experimental("PPEXP001")]
public abstract class PageColorConverter
{
    /// <summary>Converts a run of colours.</summary>
    /// <param name="components">
    /// The colours, one after another, each as many numbers as the profile has components, and
    /// every number from 0 to 1. For CMYK, 1 is full ink. Page rendering hands over at most 4096
    /// colours in a call.
    /// </param>
    /// <param name="rgb">
    /// Three numbers for each colour: red, green and blue as the device paints them, the meaning
    /// <see cref="PagePaint"/> gives them. A number outside 0 to 1 is held to it by the caller.
    /// </param>
    public abstract void Convert(ReadOnlySpan<float> components, Span<float> rgb);
}
