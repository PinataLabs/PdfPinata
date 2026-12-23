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

    /// <summary>
    /// The RGB profile every converter this makes answers in, and so the space of the numbers a
    /// device paints. Null, which is what this answers, is sRGB.
    /// </summary>
    /// <remarks>
    /// With a profile here, page rendering asks this to convert the colour it works out in sRGB
    /// itself as well: DeviceRGB and DeviceGray that no output intent stands behind, and DeviceCMYK
    /// by complement and multiply. CalGray, CalRGB and Lab colour is handed over in an RGB profile
    /// of page rendering's own, a matrix with no curves that is wide enough to hold it. Where
    /// <see cref="CreateConverter"/> has no conversion of that profile, nothing is reported and the
    /// colour is held to sRGB and converted from there. This is read once for a document, and
    /// <see cref="PageRendering.Render"/> throws <see cref="ArgumentException"/> for a profile
    /// that is not of three components.
    /// </remarks>
    public virtual PageColorProfile OutputProfile => null;

    /// <summary>
    /// What converts a colour that is never printed. This itself, which is what this answers, unless
    /// the converters this makes show a page as a press would print it: then it is the colour
    /// management that converts into the same <see cref="OutputProfile"/> without that press.
    /// </summary>
    /// <remarks>
    /// The group a luminosity soft mask is drawn from is converted by it, because a mask says how
    /// much of a colour is laid down and is not one: a press's black is not black on a display, and
    /// what the mask hides would show through it. So is colour painted into a group that is composed
    /// in gray, because what is printed is the gray made of it. It is read once for a document. Colour management
    /// that proofs names an <see cref="OutputProfile"/> even where that is sRGB, because DeviceRGB is
    /// painted unconverted where none is named.
    /// </remarks>
    public virtual PageColorManagement Unproofed => this;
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
    /// Three numbers for each colour: red, green and blue of
    /// <see cref="PageColorManagement.OutputProfile"/>, or of sRGB where that is null, which is
    /// how the device paints them. A number outside 0 to 1 is held to it by the caller.
    /// </param>
    public abstract void Convert(ReadOnlySpan<float> components, Span<float> rgb);
}
