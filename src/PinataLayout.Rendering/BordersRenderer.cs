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
using System.Diagnostics;
using PinataLayout.DocumentObjectModel;
using PdfPinata.Drawing;
using PinataLayout.DocumentObjectModel.Internals;
using PinataLayout.DocumentObjectModel.Tables;

namespace PinataLayout.Rendering;

/// <summary>
/// Renders a single Border.
/// </summary>
internal class BordersRenderer
{
  internal BordersRenderer(Borders borders, XGraphics gfx)
  {
    Debug.Assert(borders.Document != null);
    this.gfx = gfx;
    this.borders = borders;
  }

  private Border GetBorder(BorderType type) => GetBorder(borders, type);

  private static Border GetBorder(Borders borders, BorderType type)
  {
    return (Border)borders.GetValue(type.ToString(), GV.ReadOnly);
  }

  private XColor GetColor(BorderType type)
  {
    var clr = Colors.Black;

    var border = GetBorder(type);
    if (border is { Color.IsEmpty: false })
      clr = border.Color;
    else if (!borders.Color.IsEmpty)
      clr = borders.Color;

    return ColorHelper.ToXColor(clr, borders);
  }

  private BorderStyle GetStyle(BorderType type)
  {
    var style = BorderStyle.Single;

    var border = GetBorder(type);
    if (border != null && !border.IsNull(nameof(border.Style)))
      style = border.Style;
    else if (!borders.IsNull(nameof(borders.Style)))
      style = borders.Style;

    return style;
  }

  internal XUnit GetWidth(BorderType type) => WidthOf(borders, type);

  /// <summary>
  /// How wide the border of <paramref name="type"/> is drawn. It needs no graphics, so a caller
  /// that only measures need not build a renderer to ask.
  /// </summary>
  internal static XUnit WidthOf(Borders borders, BorderType type)
  {
    if (borders == null)
      return 0;

    var border = GetBorder(borders, type);
    if (border != null)
      return GetOwnWidth(borders, border);

    // A diagonal is drawn only where it has been described for itself; the settings the
    // collection gives every edge are not meant for it.
    if (type is BorderType.DiagonalDown or BorderType.DiagonalUp)
      return 0;

    return GetSharedWidth(borders);
  }

  /// <summary>
  /// The width of a border described for itself: its own width, or - where it asks to be drawn
  /// without saying how wide - the collection's width, or half a point.
  /// </summary>
  private static XUnit GetOwnWidth(Borders borders, Border border)
  {
    var hidden = !border.IsNull(nameof(border.Visible)) && !border.Visible;
    if (hidden)
      return 0;

    if (!border.IsNull(nameof(border.Width)))
      return border.Width.Point;

    var asksToBeDrawn = !border.IsNull(nameof(border.Color)) || !border.IsNull(nameof(border.Style)) || border.Visible;
    if (asksToBeDrawn)
      return !borders.IsNull(nameof(borders.Width)) ? borders.Width.Point : 0.5;

    return 0;
  }

  /// <summary>
  /// The width of an edge with no border of its own, from what the collection says of every edge:
  /// its width, or half a point where it asks for borders without saying how wide.
  /// </summary>
  private static XUnit GetSharedWidth(Borders borders)
  {
    var hidden = !borders.IsNull(nameof(borders.Visible)) && !borders.Visible;
    if (hidden)
      return 0;

    if (!borders.IsNull(nameof(borders.Width)))
      return borders.Width.Point;

    var asksToBeDrawn = !borders.IsNull(nameof(borders.Color)) || !borders.IsNull(nameof(borders.Style)) || borders.Visible;
    if (asksToBeDrawn)
      return 0.5;

    return 0;
  }

  /// <summary>
  /// Renders the border top down.
  /// </summary>
  /// <param name="type">The type of the border.</param>
  /// <param name="left">The left position of the border.</param>
  /// <param name="top">The top position of the border.</param>
  /// <param name="height">The height on which to render the border.</param>
  internal void RenderVertically(BorderType type, XUnit left, XUnit top, XUnit height)
  {
    var borderWidth = GetWidth(type);
    if (borderWidth == 0)
      return;

    var (x, y) = StartOf(vertical: true, left, top, borderWidth);
    gfx.DrawLine(GetPen(type), x, y + height, x, y);
  }

  /// <summary>
  /// Renders the border top down.
  /// </summary>
  /// <param name="type">The type of the border.</param>
  /// <param name="left">The left position of the border.</param>
  /// <param name="top">The top position of the border.</param>
  /// <param name="width">The width on which to render the border.</param>
  internal void RenderHorizontally(BorderType type, XUnit left, XUnit top, XUnit width)
  {
    var borderWidth = GetWidth(type);
    if (borderWidth == 0)
      return;

    var (x, y) = StartOf(vertical: false, left, top, borderWidth);
    gfx.DrawLine(GetPen(type), x + width, y, x, y);
  }

  /// <summary>
  /// Where the centre line of a straight border starts: half its width in from the edge given,
  /// across the way it runs. <see cref="StrokeOf"/> reads it from here too, so that what it
  /// compares is what is drawn.
  /// </summary>
  private static (XUnit X, XUnit Y) StartOf(bool vertical, XUnit left, XUnit top, XUnit borderWidth) =>
    vertical ? (left + borderWidth / 2, top) : (left, top + borderWidth / 2);


  /// <summary>
  /// The stroke <see cref="RenderVertically"/> or <see cref="RenderHorizontally"/> would draw for
  /// the border of <paramref name="type"/> given the same position, or null where it draws none.
  /// Two borders answering equal strokes look the same on the page, so one of them can be left out.
  /// </summary>
  internal BorderStroke? StrokeOf(BorderType type, XUnit left, XUnit top, XUnit length)
  {
    var borderWidth = GetWidth(type);
    if (borderWidth == 0)
      return null;

    var vertical = type is BorderType.Left or BorderType.Right;
    var (x, y) = StartOf(vertical, left, top, borderWidth);
    return new BorderStroke(vertical, BorderStroke.Snap(x), BorderStroke.Snap(y), BorderStroke.Snap(length),
      borderWidth.Point, GetColor(type), GetStyle(type));
  }

  internal void RenderDiagonally(BorderType type, XUnit left, XUnit top, XUnit width, XUnit height)
  {
    var borderWidth = GetWidth(type);
    if (borderWidth == 0)
      return;

    var state = gfx.Save();
    gfx.IntersectClip(new XRect(left, top, width, height));

    if (type == BorderType.DiagonalDown)
      gfx.DrawLine(GetPen(type), left, top, left + width, top + height);
    else if (type == BorderType.DiagonalUp)
      gfx.DrawLine(GetPen(type), left, top + height, left + width, top);

    gfx.Restore(state);
  }

  internal void RenderRounded(RoundedCorner roundedCorner, XUnit x, XUnit y, XUnit width, XUnit height)
  {
    if (roundedCorner == RoundedCorner.None)
      return;

    // As source we use the vertical borders.
    // If not set originally, they have been set to the horizontal border values in TableRenderer.EqualizeRoundedCornerBorders().
    var borderType = BorderType.Top;
    if (roundedCorner is RoundedCorner.TopLeft or RoundedCorner.BottomLeft)
      borderType = BorderType.Left;
    if (roundedCorner is RoundedCorner.TopRight or RoundedCorner.BottomRight)
      borderType = BorderType.Right;

    var borderWidth = GetWidth(borderType);
    var borderPen = GetPen(borderType);

    if (borderWidth == 0)
      return;

    x -= borderWidth / 2;
    y -= borderWidth / 2;
    XUnit ellipseWidth = width * 2 + borderWidth;
    XUnit ellipseHeight = height * 2 + borderWidth;

    switch (roundedCorner) {
      case RoundedCorner.TopLeft:
        gfx.DrawArc(borderPen, new XRect(x, y, ellipseWidth, ellipseHeight), 180, 90);
        break;
      case RoundedCorner.TopRight:
        gfx.DrawArc(borderPen, new XRect(x - width, y, ellipseWidth, ellipseHeight), 270, 90);
        break;
      case RoundedCorner.BottomRight:
        gfx.DrawArc(borderPen, new XRect(x - width, y - height, ellipseWidth, ellipseHeight), 0, 90);
        break;
      case RoundedCorner.BottomLeft:
        gfx.DrawArc(borderPen, new XRect(x, y - height, ellipseWidth, ellipseHeight), 90, 90);
        break;
    }
  }

  private XPen GetPen(BorderType type)
  {
    var borderWidth = GetWidth(type);
    if (borderWidth == 0)
      return null;

    var pen = new XPen(GetColor(type), borderWidth);
    var style = GetStyle(type);
    switch (style)
    {
      case BorderStyle.DashDot:
        pen.DashStyle = XDashStyle.DashDot;
        break;

      case BorderStyle.DashDotDot:
        pen.DashStyle = XDashStyle.DashDotDot;
        break;

      case BorderStyle.DashLargeGap:
        pen.DashPattern = [3, 3];
        break;

      case BorderStyle.DashSmallGap:
        pen.DashPattern = [5, 1];
        break;

      case BorderStyle.Dot:
        pen.DashStyle = XDashStyle.Dot;
        break;

      case BorderStyle.Single:
      default:
        pen.DashStyle = XDashStyle.Solid;
        break;
    }
    return pen;
  }

  private readonly XGraphics gfx;
  private readonly Borders borders;
}

/// <summary>
/// A straight border as it is stroked: which way it runs, where it starts, how long it is and the
/// pen it is drawn with.
/// </summary>
/// <remarks>
/// The position is snapped to a thousandth of a point, because two cells reach the edge between
/// them by different arithmetic and the two answers differ in the last bits. Snapping cannot make
/// two strokes equal that look any different, and the rare pair it splits across a boundary is
/// only drawn twice, as every shared edge used to be.
/// </remarks>
internal readonly record struct BorderStroke(bool Vertical, double X, double Y, double Length, double Width, XColor Color, BorderStyle Style)
{
  internal static double Snap(XUnit value) => Math.Round(value.Point, 3);

  /// <summary>The line the stroke lies on and the pen it is drawn with.</summary>
  internal BorderLine Line => new(Vertical, Vertical ? X : Y, Width, Color, Style);

  /// <summary>Where along <see cref="Line"/> the stroke starts.</summary>
  internal double Start => Vertical ? Y : X;

  /// <summary>Where along <see cref="Line"/> the stroke ends.</summary>
  internal double End => Start + Length;
}

/// <summary>
/// A straight border without where along it a stroke starts and ends: two strokes on one line
/// look the same wherever they overlap.
/// </summary>
internal readonly record struct BorderLine(bool Vertical, double Across, double Width, XColor Color, BorderStyle Style);
