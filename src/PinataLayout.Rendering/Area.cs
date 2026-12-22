#region Copyright

//
// Authors:
//   Klaus Potzesny (mailto:Klaus.Potzesny@pdfsharp.com)
//
// Copyright (c) 2001-2009 empira Software GmbH, Cologne (Germany)
//
// http://www.PdfPinata.com
// http://www.migradoc.com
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
using PdfPinata.Drawing;

namespace PinataLayout.Rendering;

/// <summary>
/// Abstract base class for all areas to render in.
/// </summary>
public abstract class Area
{
    internal Area()
    {
    }

    /// <summary>
    /// Gets the left boundary of the area.
    /// </summary>
    public abstract XUnit X { get; set; }

    /// <summary>
    /// Gets the top boundary of the area.
    /// </summary>
    public abstract XUnit Y { get; set; }

    /// <summary>
    /// Gets the largest fitting rect with the given y position and height.
    /// </summary>
    /// <param name="yPosition">Top bound of the searched rectangle.</param>
    /// <param name="height">Height of the searched rectangle.</param>
    /// <returns>
    /// The largest clear rectangle of that height whose top is at that position. Where something
    /// stands across the whole width there, the first clear one below it, whose <see cref="Y"/> is
    /// then greater than the position asked about. <c>null</c> where the area has no room for one at
    /// that position or below it.
    /// </returns>
    /// <remarks>
    /// <b>Null means "there is no room left on this area for a line of that height"</b>, and nothing
    /// else. A band something stands across is not that: there may be room below, so the answer is
    /// where, and a caller laying out a line has to move the line there.
    /// <para>
    /// A caller that receives null must move on rather than fail. In the formatting phase that means
    /// asking for a new area; in the rendering phase, where the line has already been placed, it
    /// means falling back to the area's own bounds.
    /// </para>
    /// </remarks>
    internal abstract Rectangle GetFittingRect(XUnit yPosition, XUnit height);

    /// <summary>
    /// Gets or sets the height of the smallest rectangle containing the area.
    /// </summary>
    public abstract XUnit Height { get; set; }

    /// <summary>
    /// Gets or sets the width of the smallest rectangle containing the area.
    /// </summary>
    public abstract XUnit Width { get; set; }

    /// <summary>
    /// Returns the union of this area snd the given one.
    /// </summary>
    /// <param name="area">The area to unite with.</param>
    /// <returns>The union of the two areas.</returns>
    internal abstract Area Unite(Area area);

    /// <summary>
    /// Lowers the area and makes it smaller.
    /// </summary>
    /// <param name="verticalOffset">The measure of lowering.</param>
    /// <returns>The lowered Area.</returns>
    internal abstract Area Lower(XUnit verticalOffset);

    /// <summary>
    /// Raises the area's bottom, leaving its top where it is.
    /// </summary>
    /// <remarks>
    /// The other half of <see cref="Lower"/>, which moves the top and leaves the bottom. This is what
    /// sets room aside at the foot of a page: the content already placed keeps its position and
    /// everything laid out afterwards has less room to run into.
    /// </remarks>
    /// <param name="verticalOffset">How much to take off the bottom.</param>
    internal abstract Area Shorten(XUnit verticalOffset);
}

internal class Rectangle : Area
{
    /// <summary>
    /// Initializes a new rectangle object.
    /// </summary>
    /// <param name="x">Left bound of the rectangle.</param>
    /// <param name="y">Upper bound of the rectangle.</param>
    /// <param name="width">Width of the rectangle.</param>
    /// <param name="height">Height of the rectangle.</param>
    internal Rectangle(XUnit x, XUnit y, XUnit width, XUnit height)
    {
        this.x = x;
        this.y = y;
        this.width = width;
        this.height = height;
    }

    /// <summary>
    /// Initializes a new Rectangle by copying its values.
    /// </summary>
    /// <param name="rect">The rectangle to copy.</param>
    internal Rectangle(Rectangle rect)
    {
        x = rect.x;
        y = rect.y;
        width = rect.width;
        height = rect.height;
    }

    /// <summary>
    /// Gets the largest fitting rect with the given y position and height.
    /// </summary>
    /// <param name="yPosition">Top bound of the searched rectangle.</param>
    /// <param name="fittingHeight">Height of the searched rectangle.</param>
    /// <returns>The largest fitting rect with the given y position and height</returns>
    internal override Rectangle GetFittingRect(XUnit yPosition, XUnit fittingHeight)
    {
        // Null past the bottom, which is the only way a rectangle can have nowhere to put a line.
        // The callers honour it: see the remarks on Area.GetFittingRect.
        return yPosition + fittingHeight > y + height + Renderer.Tolerance
            ? null
            : new Rectangle(x, yPosition, width, fittingHeight);
    }

    /// <summary>
    /// Gets or sets the left boundary of the rectangle.
    /// </summary>
    public override XUnit X
    {
        get => x;
        set => x = value;
    }

    private XUnit x;

    /// <summary>
    /// Gets or sets the top boundary of the rectangle.
    /// </summary>
    public override XUnit Y
    {
        get => y;
        set => y = value;
    }

    private XUnit y;

    /// <summary>
    /// Gets or sets the top boundary of the rectangle.
    /// </summary>
    public override XUnit Width
    {
        get => width;
        set => width = value;
    }

    private XUnit width;

    /// <summary>
    /// Gets or sets the height of the rectangle.
    /// </summary>
    public override XUnit Height
    {
        get => height;
        set => height = value;
    }

    private XUnit height;

    /// <summary>
    /// Returns the union of the rectangle and the given area.
    /// </summary>
    /// <param name="area">The area to unite with.</param>
    /// <returns>The union of the two areas.</returns>
    internal override Area Unite(Area area)
    {
        if (area == null)
            return this;
        //This implementation is of course not correct, but it works for our purposes.
        XUnit minTop = Math.Min(y, area.Y);
        XUnit minLeft = Math.Min(x, area.X);
        XUnit maxRight = Math.Max(x + width, area.X + area.Width);
        XUnit maxBottom = Math.Max(y + height, area.Y + area.Height);
        return new Rectangle(minLeft, minTop, maxRight - minLeft, maxBottom - minTop);
    }

    internal override Area Lower(XUnit verticalOffset)
    {
        return new Rectangle(x, y + verticalOffset, width, height - verticalOffset);
    }

    internal override Area Shorten(XUnit verticalOffset)
    {
        return new Rectangle(x, y, width, height - verticalOffset);
    }
}
