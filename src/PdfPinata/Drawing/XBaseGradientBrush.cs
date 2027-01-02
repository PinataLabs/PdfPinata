#region Copyright
//
// Authors:
//   Ben Askren
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfSharp.com
// http://sourceforge.net/projects/pdfsharp
//
// Permission is hereby granted, free of charge, to any person obtaining a
// copy of this software and associated documentation files (the "Software"),
// to deal in the Software without restriction, including without limitation
// the rights to use, copy, modify, merge, publish, distribute, sublicense,
// and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included
// in all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
// THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.
#endregion



using System;
using System.Collections.Generic;
using System.Globalization;

// ReSharper disable RedundantNameQualifier because it is required for hybrid build
namespace PdfPinata.Drawing;

/// <summary>The state gradient brushes have in common: the colour stops and the transform.</summary>
public class XBaseGradientBrush : XBrush
{
    /// <summary>Initializes a new gradient brush running between the two given colours.</summary>
    protected XBaseGradientBrush(XColor color1, XColor color2)
    {
        Stops = [new XGradientStop(color1, 0), new XGradientStop(color2, 1)];
    }

    private protected XBaseGradientBrush(IEnumerable<XGradientStop> stops)
    {
        ArgumentNullException.ThrowIfNull(stops);
        Stops = [..stops];

        if (Stops.Length < 2)
            throw new ArgumentException(
                $"A gradient needs at least two stops, and the list has {Stops.Length}.", nameof(stops));

        for (var index = 1; index < Stops.Length; index++)
        {
            if (Stops[index].Offset < Stops[index - 1].Offset)
                throw new ArgumentException(string.Format(CultureInfo.InvariantCulture,
                    "The offsets of a gradient's stops go backwards: stop {0} is at {1}, after {2}.",
                    index, Stops[index].Offset, Stops[index - 1].Offset), nameof(stops));
        }
    }

    /// <summary>
    /// Gets or sets whether the gradient goes on past its start in its first stop's colour.
    /// </summary>
    /// <remarks>
    /// The start is the first point of an <see cref="XLinearGradientBrush"/>, or the first circle
    /// of an <see cref="XRadialGradientBrush"/>. Left false, nothing is painted before it, which
    /// for a radial gradient whose first radius is not zero is a hole in the middle. The name is
    /// the one PdfPinata gives it; it is written as the first half of the shading's
    /// <c>/Extend</c>. An <see cref="XConicGradientBrush"/> has no use for it: its end colours
    /// always hold.
    /// </remarks>
    public bool ExtendLeft { get; set; }

    /// <summary>
    /// Gets or sets whether the gradient goes on past its end in its last stop's colour.
    /// </summary>
    /// <remarks>
    /// The end is the second point of an <see cref="XLinearGradientBrush"/>, or the second circle
    /// of an <see cref="XRadialGradientBrush"/>. Left false, nothing is painted beyond it, so a
    /// radial gradient filling a rectangle leaves the corners outside its outer circle unpainted;
    /// set it to give them the last stop's colour. It has no effect on an
    /// <see cref="XConicGradientBrush"/>.
    /// </remarks>
    public bool ExtendRight { get; set; }

    /// <summary>
    /// Gets or sets whether the list of stops repeats over and over, as in the CSS functions
    /// <c>repeating-linear-gradient</c>, <c>repeating-radial-gradient</c> and
    /// <c>repeating-conic-gradient</c>. The default is false.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One period runs from the first stop's offset to the last stop's offset, and it repeats in
    /// both directions, so the gradient covers everything it fills or strokes.
    /// <see cref="ExtendLeft"/> and <see cref="ExtendRight"/> then have no effect. A radial gradient
    /// repeats inwards until the radius is zero. Where one circle of a radial gradient is not inside
    /// the other, the circles cover only a cone or a strip, and nothing is painted outside it.
    /// </para>
    /// <para>
    /// The repeats are written out as far as the bounds of the shape being drawn, or, for text and
    /// cardinal splines, the edges of the page or form, up to 1000 of them. While a soft mask is
    /// recorded, the bounds given to <see cref="XGraphics.BeginSoftMask"/> take the place of the page,
    /// because the mask may be applied on another one. The gradient is painted in one colour, the average of what a period would paint, where that would take more; where
    /// the first and last stops are at one offset; where the two points, or the two circles, are one;
    /// and where one circle touches the other from inside and the bounds of the shape reach the line
    /// both touch, towards which the periods thin without end. CSS does the same, but averages
    /// premultiplied colours, so the two differ where stops differ in alpha. A change to the size of
    /// the page after drawing on it does not add repeats.
    /// </para>
    /// <para>
    /// An <see cref="XConicGradientBrush"/> repeats its period round the turn in both directions.
    /// It is painted in the average colour where the period is zero, where the turn would hold more
    /// than 1000 of them, or where they would cut the turn into more than 20,000 stretches. The rest
    /// of these remarks is about linear and radial gradients.
    /// </para>
    /// <para>
    /// Chrome and Edge sample a shading at 256 points along everything it covers, so a short period
    /// over a long shape shows there with uneven stripes.
    /// </para>
    /// </remarks>
    public bool Repeat { get; set; }

    /// <summary>
    /// Gets or sets an XMatrix that defines a local geometric transform for this gradient. It is
    /// applied to the gradient's points, radii and angles before the transform of the graphics the
    /// gradient is drawn with.
    /// </summary>
    public XMatrix Transform
    {
        get => Matrix;
        set => Matrix = value;
    }

    /// <summary>
    /// Translates the brush with the specified offset.
    /// </summary>
    public void TranslateTransform(double dx, double dy)
    {
        Matrix.TranslatePrepend(dx, dy);
    }

    /// <summary>
    /// Translates the brush with the specified offset.
    /// </summary>
    public void TranslateTransform(double dx, double dy, XMatrixOrder order)
    {
        Matrix.Translate(dx, dy, order);
    }

    /// <summary>
    /// Scales the brush with the specified scalars.
    /// </summary>
    public void ScaleTransform(double sx, double sy)
    {
        Matrix.ScalePrepend(sx, sy);
    }

    /// <summary>
    /// Scales the brush with the specified scalars.
    /// </summary>
    public void ScaleTransform(double sx, double sy, XMatrixOrder order)
    {
        Matrix.Scale(sx, sy, order);
    }

    /// <summary>
    /// Rotates the brush with the specified angle.
    /// </summary>
    public void RotateTransform(double angle)
    {
        Matrix.RotatePrepend(angle);
    }

    /// <summary>
    /// Rotates the brush with the specified angle.
    /// </summary>
    public void RotateTransform(double angle, XMatrixOrder order)
    {
        Matrix.Rotate(angle, order);
    }

    /// <summary>
    /// Multiply the brush transformation matrix with the specified matrix.
    /// </summary>
    public void MultiplyTransform(XMatrix matrix)
    {
        Matrix.Prepend(matrix);
    }

    /// <summary>
    /// Multiply the brush transformation matrix with the specified matrix.
    /// </summary>
    public void MultiplyTransform(XMatrix matrix, XMatrixOrder order)
    {
        Matrix.Multiply(matrix, order);
    }

    /// <summary>
    /// Resets the brush transformation matrix with identity matrix.
    /// </summary>
    public void ResetTransform()
    {
        Matrix = new XMatrix();
    }

    internal readonly XGradientStop[] Stops;
    internal XMatrix Matrix;

}
