using System;
using System.Collections.Generic;

namespace PdfPinata.Drawing;

/// <summary>
/// Defines a Brush with a conic gradient: colours that change with the angle about a centre, as a
/// colour wheel or a pie does. The counterpart of the CSS function <c>conic-gradient</c>.
/// </summary>
/// <remarks>
/// <para>
/// Offsets from 0 to 1 are fractions of one full turn, clockwise on the page from the start angle.
/// Before the first stop and after the last the end colours hold, so
/// <see cref="XBaseGradientBrush.ExtendLeft"/> and <see cref="XBaseGradientBrush.ExtendRight"/>
/// have no effect. The gradient has no radius: it paints everything that is filled or stroked.
/// </para>
/// <para>
/// The start angle is measured in degrees, clockwise from the positive x axis, as
/// <see cref="XGraphics.DrawPie(XBrush,XRect,double,double)"/> measures it. CSS counts from straight
/// up, so CSS <c>from A</c> is a start angle of <c>A - 90</c>.
/// </para>
/// <para>
/// It is written as a type 4 shading, a mesh of triangular wedges about the centre, so a viewer
/// draws it without rasterizing anything. Each wedge spans at most 10 degrees and at most two
/// steps of 255 in any component.
/// </para>
/// </remarks>
public sealed class XConicGradientBrush : XBaseGradientBrush
{
    /// <summary>
    /// Initializes a new instance of the <see cref="XConicGradientBrush"/> class.
    /// </summary>
    /// <param name="center">The point the colours turn about.</param>
    /// <param name="startAngle">The angle of offset 0, in degrees clockwise from the positive x axis.</param>
    /// <param name="color1">The colour at offset 0.</param>
    /// <param name="color2">The colour at offset 1, one turn later.</param>
    /// <exception cref="ArgumentException">The centre or the angle is not a finite number.</exception>
    public XConicGradientBrush(XPoint center, double startAngle, XColor color1, XColor color2) : base(color1, color2)
    {
        Center = Finite(center);
        StartAngle = Finite(startAngle);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XConicGradientBrush"/> class that runs through
    /// a list of colour stops round the centre.
    /// </summary>
    /// <param name="center">The point the colours turn about.</param>
    /// <param name="startAngle">The angle of offset 0, in degrees clockwise from the positive x axis.</param>
    /// <param name="stops">
    /// Two or more stops, in the order of their offsets. The list is copied. Two stops at one offset
    /// make a hard edge.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The centre or the angle is not a finite number, there are fewer than two stops, or an offset
    /// is less than the one before it.
    /// </exception>
    public XConicGradientBrush(XPoint center, double startAngle, IEnumerable<XGradientStop> stops) : base(stops)
    {
        Center = Finite(center);
        StartAngle = Finite(startAngle);
    }

    internal readonly XPoint Center;
    internal readonly double StartAngle;

    private static XPoint Finite(XPoint center) =>
        double.IsFinite(center.X) && double.IsFinite(center.Y)
            ? center
            : throw new ArgumentException("The centre of a conic gradient must be finite numbers.", nameof(center));

    private static double Finite(double startAngle) =>
        double.IsFinite(startAngle)
            ? startAngle
            : throw new ArgumentException("The start angle of a conic gradient must be a finite number.",
                nameof(startAngle));
}
