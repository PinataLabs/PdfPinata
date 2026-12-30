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


// ReSharper disable RedundantNameQualifier because it is required for hybrid build

using System;
using System.Collections.Generic;

namespace PdfPinata.Drawing;

/// <summary>
/// Defines a Brush with a radial gradient: the first colour on a first circle, the second colour
/// on a second, and a blend between them. With one centre and a first radius of zero it is the
/// familiar spot of colour fading out to a ring.
/// </summary>
/// <remarks>
/// It is written as a type 3 (radial) shading pattern. Nothing is painted inside the first circle
/// or outside the second unless <see cref="XBaseGradientBrush.ExtendLeft"/> or
/// <see cref="XBaseGradientBrush.ExtendRight"/> says to, so a gradient filling a rectangle
/// usually wants <see cref="XBaseGradientBrush.ExtendRight"/> for its corners.
/// </remarks>
public sealed class XRadialGradientBrush : XBaseGradientBrush
{
    /// <summary>
    /// Initializes a new instance of the <see cref="XRadialGradientBrush"/> class.
    /// </summary>
    public XRadialGradientBrush(XPoint center1, XPoint center2, double r1, double r2, XColor color1, XColor color2) : base(color1, color2)
    {
        Center1 = center1;
        Center2 = center2;
        R1 = r1;
        R2 = r2;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XRadialGradientBrush"/> class.
    /// </summary>
    public XRadialGradientBrush(XPoint center, double r1, double r2, XColor color1, XColor color2) : base(color1, color2)
    {
        Center1 = center;
        Center2 = center;
        R1 = r1;
        R2 = r2;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XRadialGradientBrush"/> class that runs through
    /// a list of colour stops from one circle to another.
    /// </summary>
    /// <param name="center1">The centre of the circle at offset 0.</param>
    /// <param name="center2">The centre of the circle at offset 1.</param>
    /// <param name="r1">The radius of the circle at offset 0.</param>
    /// <param name="r2">The radius of the circle at offset 1.</param>
    /// <param name="stops">
    /// Two or more stops, in the order of their offsets. The list is copied. Before the first stop
    /// the gradient holds the first colour, and after the last stop it holds the last colour. Two
    /// stops at one offset make a hard edge. In a list of more than two stops every colour must be
    /// opaque.
    /// </param>
    /// <exception cref="ArgumentException">
    /// There are fewer than two stops, an offset is less than the one before it, or a list of more
    /// than two stops holds a colour that is not opaque.
    /// </exception>
    public XRadialGradientBrush(XPoint center1, XPoint center2, double r1, double r2, IEnumerable<XGradientStop> stops) : base(stops)
    {
        Center1 = center1;
        Center2 = center2;
        R1 = r1;
        R2 = r2;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XRadialGradientBrush"/> class that runs through
    /// a list of colour stops between two circles about one centre.
    /// </summary>
    /// <param name="center">The centre of both circles.</param>
    /// <param name="r1">The radius of the circle at offset 0.</param>
    /// <param name="r2">The radius of the circle at offset 1.</param>
    /// <param name="stops">
    /// The stops, as described on
    /// <see cref="XRadialGradientBrush(XPoint,XPoint,double,double,IEnumerable{XGradientStop})"/>.
    /// </param>
    /// <exception cref="ArgumentException">The stops are refused.</exception>
    public XRadialGradientBrush(XPoint center, double r1, double r2, IEnumerable<XGradientStop> stops)
        : this(center, center, r1, r2, stops)
    {
    }

    internal XPoint Center1, Center2;
    internal double R1, R2;
}
