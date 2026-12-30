#region Copyright
//
// Authors:
//   Stefan Lange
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
using System.ComponentModel;

// ReSharper disable RedundantNameQualifier because it is required for hybrid build

namespace PdfPinata.Drawing;

/// <summary>
/// Defines a Brush with a linear gradient.
/// </summary>
public sealed class XLinearGradientBrush : XBaseGradientBrush
{
    /// <summary>
    /// Initializes a new instance of the <see cref="XLinearGradientBrush"/> class.
    /// </summary>
    public XLinearGradientBrush(XPoint point1, XPoint point2, XColor color1, XColor color2) : base(color1, color2)
    {
        Point1 = point1;
        Point2 = point2;
    }


    /// <summary>
    /// Initializes a new instance of the <see cref="XLinearGradientBrush"/> class.
    /// </summary>
    public XLinearGradientBrush(XRect rect, XColor color1, XColor color2, XLinearGradientMode linearGradientMode) : base(color1, color2)
    {
        SetRect(rect, linearGradientMode);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XLinearGradientBrush"/> class that runs through
    /// a list of colour stops along the line from one point to another.
    /// </summary>
    /// <param name="point1">The point at offset 0.</param>
    /// <param name="point2">The point at offset 1.</param>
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
    public XLinearGradientBrush(XPoint point1, XPoint point2, IEnumerable<XGradientStop> stops) : base(stops)
    {
        Point1 = point1;
        Point2 = point2;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XLinearGradientBrush"/> class that runs through
    /// a list of colour stops across a rectangle.
    /// </summary>
    /// <param name="rect">The rectangle whose edges or corners are at offsets 0 and 1.</param>
    /// <param name="stops">
    /// The stops, as described on <see cref="XLinearGradientBrush(XPoint,XPoint,IEnumerable{XGradientStop})"/>.
    /// </param>
    /// <param name="linearGradientMode">The direction the gradient runs in.</param>
    /// <exception cref="ArgumentException">
    /// The rectangle has no width or no height, or the stops are refused.
    /// </exception>
    public XLinearGradientBrush(XRect rect, IEnumerable<XGradientStop> stops, XLinearGradientMode linearGradientMode) : base(stops)
    {
        SetRect(rect, linearGradientMode);
    }

    private void SetRect(XRect rect, XLinearGradientMode linearGradientMode)
    {
        if (!Enum.IsDefined(linearGradientMode))
            throw new InvalidEnumArgumentException(nameof(linearGradientMode), (int)linearGradientMode, typeof(XLinearGradientMode));

        if (rect.Width == 0 || rect.Height == 0)
            throw new ArgumentException("Invalid rectangle.", nameof(rect));

        UseRect = true;
        Rect = rect;
        LinearGradientMode = linearGradientMode;
    }

    internal bool UseRect;
    internal XPoint Point1, Point2;
    internal XRect Rect;
    internal XLinearGradientMode LinearGradientMode;
}
