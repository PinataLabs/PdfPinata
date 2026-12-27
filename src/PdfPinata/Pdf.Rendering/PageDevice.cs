using System;
using System.Diagnostics.CodeAnalysis;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Rendering;

/// <summary>
/// What page rendering draws onto. Everything that is PDF has been resolved before a device is
/// called: operators, resources, colour spaces, fonts, glyph positions and image samples. A device
/// is handed geometry, paint and pixels, and nothing it has to look up.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every call carries its own transform</b>, which maps the coordinates of the path or image it
/// comes with straight to device space: the origin at the top left, y downwards, one unit a pixel
/// at the scale the <see cref="PageView"/> was made with. A device keeps no transform and composes
/// none. It sets the matrix it was handed and draws. A stroke is drawn <i>under</i> that matrix
/// and not after it, so that a pen under a transform that scales x and y differently comes out
/// as the ellipse the content asked for.
/// </para>
/// <para>
/// <b>The only state a device keeps is its clip, and the groups it has begun.</b> <see cref="Clip"/> narrows it, and
/// <see cref="Save"/> and <see cref="Restore"/> bracket it. Every <see cref="Save"/> is matched by
/// a <see cref="Restore"/> before <see cref="PageRendering.Render"/> returns, however unbalanced
/// the content's own <c>q</c> and <c>Q</c> are, so a device may map the two onto a canvas's own
/// save stack one for one.
/// </para>
/// <para>
/// <b>There is no member for a glyph.</b> A glyph is a <see cref="Fill"/>, a <see cref="Stroke"/>
/// or part of a <see cref="Clip"/> like any other path, already chosen, placed by the PDF's own
/// widths and split by text render mode. Its <see cref="PagePath"/> is the same instance each time
/// that glyph is drawn and says so through <see cref="PagePath.IsShared"/>, which is what a device
/// caches on. A font that has drawn more outline than page rendering keeps hands its other glyphs
/// over unshared, so a device that caches by <see cref="PagePath.IsShared"/> keeps no more of them
/// than page rendering does. A device that records rather than drawing pixels, such as one over a
/// Skia picture, keeps every path it is handed, unless it draws identical ones as one.
/// </para>
/// <para>
/// <b>An abstract class and not an interface</b>, so that it can grow. Shadings and patterns
/// arrived as <see cref="TryFill"/>, <see cref="TryStroke"/> and <see cref="TryDrawStencil"/>, and
/// blend modes, transparency groups and soft masks as <see cref="TryBeginGroup"/>,
/// <see cref="EndGroup"/> and <see cref="TryDrawGroup"/>: new <c>virtual</c> members whose base
/// body says the device cannot draw them, as <see cref="DecodeImage"/> and
/// <see cref="DecodeComponents"/> do, so that a device written before them goes on compiling and
/// drawing. An interface could only do that with a default member, which the netstandard2.1
/// runtime this library keeps for Unity does not take.
/// </para>
/// <para>
/// A device is never called from two threads at once. An exception it throws is recorded as
/// <see cref="PageRenderProblem.OperatorFailed"/> against the operator being drawn and is not
/// passed on, like any other reason an operator could not be carried out. A <see cref="Save"/>
/// that throws is not matched by a <see cref="Restore"/>.
/// </para>
/// </remarks>
[Experimental("PPEXP001")]
public abstract class PageDevice
{
    /// <summary>Saves the clip. Matched by exactly one <see cref="Restore"/>.</summary>
    public abstract void Save();

    /// <summary>Puts the clip back to what it was at the matching <see cref="Save"/>.</summary>
    public abstract void Restore();

    /// <summary>
    /// Narrows the clip to the part of it inside a path. The clip is never widened.
    /// </summary>
    /// <param name="path">The path, in its own coordinates. An empty path clips everything away.</param>
    /// <param name="transform">Maps the path's coordinates to device space.</param>
    /// <param name="fillMode">How the inside of the path is decided.</param>
    public abstract void Clip(PagePath path, XMatrix transform, XFillMode fillMode);

    /// <summary>Fills a path.</summary>
    /// <param name="path">The path, in its own coordinates. Never empty.</param>
    /// <param name="transform">Maps the path's coordinates to device space.</param>
    /// <param name="fillMode">How the inside of the path is decided.</param>
    /// <param name="paint">The colour and alpha to fill with.</param>
    public abstract void Fill(PagePath path, XMatrix transform, XFillMode fillMode, PagePaint paint);

    /// <summary>Strokes a path.</summary>
    /// <param name="path">The path, in its own coordinates. Never empty.</param>
    /// <param name="transform">
    /// Maps the path's coordinates to device space, and the pen with them: the width and the
    /// dashes of <paramref name="stroke"/> are lengths in the path's coordinates.
    /// </param>
    /// <param name="stroke">The line state.</param>
    /// <param name="paint">The colour and alpha to stroke with.</param>
    public abstract void Stroke(PagePath path, XMatrix transform, PageStroke stroke, PagePaint paint);

    /// <summary>Draws an image.</summary>
    /// <param name="image">The decoded samples, every mask already applied to them.</param>
    /// <param name="transform">
    /// Maps the image's sample coordinates to device space: (0, 0) is the top left of the first
    /// row, and (<see cref="PageImage.Width"/>, <see cref="PageImage.Height"/>) the bottom right of
    /// the last. The unit square a PDF draws an image in, and its upward y, are already in it, so
    /// a device draws the samples at the origin under this matrix and turns nothing over.
    /// </param>
    /// <param name="paint">
    /// For <see cref="PageImageFormat.Rgba32"/> only the alpha is read, and it multiplies the
    /// image's own. For <see cref="PageImageFormat.Alpha8"/>, which is a stencil mask, it is the
    /// colour the covered samples are painted in.
    /// </param>
    public abstract void DrawImage(PageImage image, XMatrix transform, PagePaint paint);

    /// <summary>
    /// Decodes image data this library has no decoder for, because it carries no imaging
    /// dependency. What it answers is colour already: a codec turns a CMYK JPEG to RGB itself. The
    /// library applies the image's masks to that, so what <see cref="DrawImage"/> is handed is
    /// always finished samples, whichever way they were decoded.
    /// </summary>
    /// <remarks>
    /// <b>A JPEG's colours are answered with any Adobe inversion already undone.</b> A JPEG of four
    /// components with an Adobe <c>APP14</c> marker stores its inks inverted, as Photoshop writes
    /// them, and a codec such as SkiaSharp's or libjpeg's reads them back the right way round. A
    /// PDF that embeds such a JPEG says <c>/Decode [1 0 1 0 1 0 1 0]</c> to do the same, so that
    /// <c>/Decode</c> is taken as already applied. Where the marker and that <c>/Decode</c> do not
    /// come together, or the <c>/Decode</c> is anything else, the device's RGB cannot be what the
    /// file says, and the image is drawn as the device answers it and reported as
    /// <see cref="PageRenderProblem.UnsupportedFeature"/>. A device must therefore not leave the
    /// inversion in.
    /// <para>
    /// An image in a colour space of four components whose RGB is not exactly what its file means
    /// is asked of <see cref="DecodeComponents"/> first, and reaches this member only where that
    /// answered null. A device that answers there is asked for no RGB of such an image, and none
    /// of the above is reported of it. Where the RGB is exact, as it is for a DeviceCMYK image
    /// with no colour management, no colour key and the <c>/Decode</c> its markers ask for, this
    /// member alone is asked, because it is the cheaper answer.
    /// </para>
    /// </remarks>
    /// <param name="codec">What <paramref name="data"/> is encoded as.</param>
    /// <param name="data">The encoded bytes, a complete file of that format.</param>
    /// <returns>
    /// The samples as <see cref="PageImageFormat.Rgba32"/>, or null when the device cannot decode
    /// them. Null is what this base implementation answers, and the image is then skipped and
    /// reported as <see cref="PageRenderProblem.UnsupportedImage"/>.
    /// </returns>
    public virtual PageImage DecodeImage(PageImageCodec codec, ReadOnlyMemory<byte> data) => null;

    /// <summary>
    /// Decodes image data of four components to its samples as they are stored, with no colour
    /// made of them. RGB is not enough for such an image: a codec that answers it has multiplied
    /// the inks together, and the image's <c>/Decode</c> array, its colour key and its colour
    /// space, which may be a colour profile or the colorants of a press, are all said of the inks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>As stored is what a PDF's <c>/DCTDecode</c> filter puts out</b>: the samples after the
    /// transform out of YCCK, where the JPEG's own markers say it is in it, and with an Adobe
    /// inversion left in. That is the opposite of what <see cref="DecodeImage"/> asks, because
    /// here the image's own <c>/Decode</c> is still to be applied, and a PDF that embeds a JPEG
    /// with inverted inks inverts them back with it. The device is handed the JPEG alone, so a
    /// <c>/ColorTransform</c> among the image's <c>/DecodeParms</c> does not reach it.
    /// </para>
    /// <para>
    /// It is asked only of a JPEG whose image is in a colour space of four components, before
    /// <see cref="DecodeImage"/>, and only where that member's RGB would not be what the file
    /// means: a colour profile, colorants, a colour key, or a <c>/Decode</c> other than the one
    /// the JPEG's markers ask for. Where it answers, <see cref="DecodeImage"/> is not asked. Where
    /// it answers null, the image is drawn from <see cref="DecodeImage"/>'s RGB with the limits
    /// that member's remarks set out. A render given a <see cref="PageJpegInkDecoder"/> asks it
    /// first, and this member only where it answered nothing.
    /// </para>
    /// </remarks>
    /// <param name="codec">What <paramref name="data"/> is encoded as.</param>
    /// <param name="data">The encoded bytes, a complete file of that format.</param>
    /// <returns>
    /// The samples, or null when the device cannot answer them or the data is not of four
    /// components. Null is what this base implementation answers.
    /// </returns>
    public virtual PageImageComponents DecodeComponents(PageImageCodec codec, ReadOnlyMemory<byte> data) => null;

    /// <summary>Fills a path with a shader: a shading or a pattern in place of one colour.</summary>
    /// <param name="path">The path, in its own coordinates. Never empty.</param>
    /// <param name="transform">Maps the path's coordinates to device space.</param>
    /// <param name="fillMode">How the inside of the path is decided.</param>
    /// <param name="paint">The shader, with its own transform to device space, and the alpha.</param>
    /// <returns>
    /// True when the fill was drawn. False, which is what this base implementation answers, says
    /// the device cannot draw this shader and has drawn nothing. The path is then filled through
    /// <see cref="Fill"/> in one colour that stands for the shader, and the render reports
    /// <see cref="PageRenderProblem.UnsupportedFeature"/>.
    /// </returns>
    public virtual bool TryFill(PagePath path, XMatrix transform, XFillMode fillMode, PageShaderPaint paint) => false;

    /// <summary>Strokes a path with a shader.</summary>
    /// <param name="path">The path, in its own coordinates. Never empty.</param>
    /// <param name="transform">
    /// Maps the path's coordinates to device space, and the pen with them, as in <see cref="Stroke"/>.
    /// The shader is under its own transform and not this one.
    /// </param>
    /// <param name="stroke">The line state.</param>
    /// <param name="paint">The shader, with its own transform to device space, and the alpha.</param>
    /// <returns>True when the stroke was drawn, as <see cref="TryFill"/> answers.</returns>
    public virtual bool TryStroke(PagePath path, XMatrix transform, PageStroke stroke, PageShaderPaint paint) => false;

    /// <summary>Paints a stencil mask with a shader where the mask is covered.</summary>
    /// <param name="mask">The mask. Always <see cref="PageImageFormat.Alpha8"/>.</param>
    /// <param name="transform">Maps the mask's sample coordinates to device space, as in <see cref="DrawImage"/>.</param>
    /// <param name="paint">The shader, with its own transform to device space, and the alpha.</param>
    /// <returns>True when the mask was drawn, as <see cref="TryFill"/> answers.</returns>
    public virtual bool TryDrawStencil(PageImage mask, XMatrix transform, PageShaderPaint paint) => false;

    /// <summary>
    /// Begins a transparency group: everything drawn until the matching <see cref="EndGroup"/> is
    /// drawn apart from what is under it, and laid onto that once, as a whole.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A device that draws onto layers begins one here. The group is drawn on nothing where it is
    /// isolated, and otherwise over a copy of what is under it, so that a blend mode used inside
    /// it has that to blend with. Inside it every call is as it would be outside: each fill is
    /// laid over the last at its own alpha.
    /// </para>
    /// <para>
    /// The clip in force bounds the group. Every <see cref="Save"/> made inside it is restored
    /// before <see cref="EndGroup"/>, and groups nest.
    /// </para>
    /// <para>
    /// A device that begins groups has to decline one whose <see cref="PageGroup.BlendingSpace"/>
    /// it does not compose in. It is then asked for the same group in
    /// <see cref="PageBlendingSpace.Inherited"/>. A group for which
    /// <see cref="PageGroup.IsOnlyItsBlendingSpace"/> is true needs no layer: what is painted
    /// until <see cref="EndGroup"/> is painted in that space, straight onto what is under it.
    /// </para>
    /// </remarks>
    /// <param name="group">How the group is to be laid down when it ends.</param>
    /// <returns>
    /// True when the group has begun. False, which is what this base implementation answers, says
    /// the device cannot compose this group and has begun nothing: <see cref="EndGroup"/> is then
    /// not called for it. Page rendering asks again for a plainer group, without knockout and
    /// then isolated, and where that is declined too it draws the content straight onto what is
    /// under it. Either way the render reports <see cref="PageRenderProblem.UnsupportedFeature"/>.
    /// </returns>
    public virtual bool TryBeginGroup(PageGroup group) => false;

    /// <summary>
    /// Ends the group the last unmatched <see cref="TryBeginGroup"/> began and lays it down:
    /// through its soft mask, at its alpha, in its blend mode.
    /// </summary>
    public virtual void EndGroup()
    {
    }

    /// <summary>
    /// Draws a transparency group whose content is handed over whole, as a picture the device may
    /// draw as often as composing the group takes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two kinds of group cannot be composed from content drawn once, and page rendering records
    /// them and offers them here before it begins them through <see cref="TryBeginGroup"/>: a
    /// knockout group, and a group that is not isolated and is laid down in a blend mode or
    /// through a soft mask, whose own colour has to be told apart from what was under it
    /// (ISO 32000-1 11.4.8). Every group a <see cref="PagePicture"/> holds is offered here too.
    /// </para>
    /// <para>
    /// <b>In a knockout group each object replaces what the group drew before it</b>, where the
    /// object has shape, and is composed with what was under the group and not with the objects
    /// before it (ISO 32000-1 11.4.6.2). An object is one call of <paramref name="content"/> that
    /// paints, or one group it holds: <see cref="PagePicture.Replay"/> makes the first on the
    /// device as a paint call and offers the second through this member, so a device that keeps
    /// count of the groups it is inside can tell them. An object's shape is where it paints at
    /// all, whatever its alpha.
    /// </para>
    /// <para>The clip in force bounds the group, as it does one begun through <see cref="TryBeginGroup"/>.</para>
    /// </remarks>
    /// <param name="group">How the group is to be composed and laid down.</param>
    /// <param name="content">What the group draws.</param>
    /// <param name="transform">Maps the coordinates of <paramref name="content"/> to device space.</param>
    /// <returns>
    /// True when the group was drawn. False, which is what this base implementation answers, says
    /// the device has drawn nothing: the group is then begun through <see cref="TryBeginGroup"/>,
    /// its content replayed and the group ended.
    /// </returns>
    public virtual bool TryDrawGroup(PageGroup group, PagePicture content, XMatrix transform) => false;

    /// <summary>
    /// Whether the device turns the grays of a group in <see cref="PageBlendingSpace.Gray"/> to what
    /// the proofed press prints of them. False, which is what this base implementation answers, has
    /// page rendering proof the colours painted into the group instead, before the device makes
    /// them gray.
    /// </summary>
    /// <remarks>
    /// Where this is true, what is painted into such a group is converted by
    /// <see cref="PageColorManagement.Unproofed"/>, so the device has to compose the group in gray
    /// or not at all, and to proof each gray once however the groups nest. It is read as each such
    /// group begins, and makes no difference to a render that proofs no press.
    /// </remarks>
    public virtual bool ProofsGrays => false;

    /// <summary>
    /// How many times a <see cref="PagePicture"/> drawn onto this device left out part of what it
    /// holds: a group begun plainer than it asked, or a shader drawn in one colour.
    /// </summary>
    /// <remarks>
    /// A device replays a pattern's cell, a soft mask or a group's content inside its own
    /// <see cref="TryFill"/>, <see cref="EndGroup"/> or <see cref="TryDrawGroup"/>, whose answers
    /// say nothing of the picture, so this count is how page
    /// rendering learns of it and reports <see cref="PageRenderProblem.UnsupportedFeature"/>.
    /// </remarks>
    protected internal int IncompleteReplays { get; private set; }

    /// <summary>
    /// Counts one more <see cref="IncompleteReplays"/>. <see cref="PagePicture.Replay"/> calls it on
    /// the device it draws onto. A device that replays a picture onto another device of its own,
    /// such as one recording a cell, calls it when that device's count has grown.
    /// </summary>
    protected internal void NoteIncompleteReplay() => IncompleteReplays++;
}
