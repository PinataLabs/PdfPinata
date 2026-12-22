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
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Drawing;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Visitors;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.DocumentObjectModel.Internals;
using PdfPinata.Pdf.Structure;

namespace PinataLayout.Rendering;

/// <summary>
/// Renders a table to an XGraphics object.
/// </summary>
internal class TableRenderer : Renderer
{
  internal TableRenderer(XGraphics gfx, Table documentObject, FieldInfos fieldInfos)
    :
    base(gfx, documentObject, fieldInfos)
  {
    _table = documentObject;
  }

  internal TableRenderer(XGraphics gfx, RenderInfo renderInfo, FieldInfos fieldInfos)
    :
    base(gfx, renderInfo, fieldInfos)
  {
    _table = (Table)this.renderInfo.DocumentObject;
  }

  internal override LayoutInfo InitialLayoutInfo
  {
    get
    {
      var layoutInfo = new LayoutInfo
      {
        KeepTogether = _table.KeepTogether,
        KeepWithNext = false,
        MarginBottom = 0,
        MarginLeft = 0,
        MarginTop = 0,
        MarginRight = 0
      };
      return layoutInfo;
    }
  }


  private void InitRendering()
  {
    var formatInfo = (TableFormatInfo)renderInfo.FormatInfo;
    _bottomBorderMap = formatInfo.bottomBorderMap;
    _connectedRowsMap = formatInfo.connectedRowsMap;
    _formattedCells = formatInfo.formattedCells;

    _currRow = formatInfo.startRow;
    _startRow = formatInfo.startRow;
    _endRow = formatInfo.endRow;

    _mergedCells = formatInfo.mergedCells;
    _lastHeaderRow = formatInfo.lastHeaderRow;
    _startX = renderInfo.LayoutInfo.ContentArea.X;
    _startY = renderInfo.LayoutInfo.ContentArea.Y;
  }

  /// <summary>
  /// The cells drawn in this area, in the order they are drawn: the heading rows, which every area
  /// the table reaches repeats, and then the rows that fell to this one.
  /// </summary>
  private List<Cell> CellsToRender()
  {
    var cells = new List<Cell>();
    if (_lastHeaderRow >= 0)
    {
      foreach (var cell in _mergedCells)
      {
        if (cell.Row.Index <= _lastHeaderRow)
          cells.Add(cell);
      }
    }

    if (_startRow >= _table.Rows.Count)
      return cells;

    var cellIdx = _mergedCells.BinarySearch(_table[_startRow, 0], new CellComparer());
    while (cellIdx < _mergedCells.Count)
    {
      var cell = _mergedCells[cellIdx];
      if (cell.Row.Index > _endRow)
        break;

      cells.Add(cell);
      ++cellIdx;
    }

    return cells;
  }

  private void RenderCell(Cell cell)
  {
    var innerRect = GetInnerRect(CalcStartingHeight(), cell);

    using (Tagger.Enter(RowElementOf(cell)))
    using (Tagger.Container(Gfx, cell, IsHeaderCell(cell) ? PdfTag.TH : PdfTag.TD, out var element))
    {
      DescribeCell(cell, element);

      // Shading and borders are decoration and go out as artifacts; only what is in the cell is
      // content. A reader that announced every rule would be unusable on a bordered table.
      using (Tagger.Artifact(Gfx))
        RenderShading(cell, innerRect);

      RenderContent(cell, innerRect);

      using (Tagger.Artifact(Gfx))
        RenderBorders(cell, innerRect);
    }
  }

  /// <summary>
  /// Whether a cell heads its column rather than holding data.
  /// </summary>
  /// <remarks>
  /// The same test the renderer uses to decide which rows to repeat at the top of a continuation
  /// page, so the two cannot disagree: a row repeated as a heading is tagged as one.
  /// </remarks>
  private bool IsHeaderCell(Cell cell) => cell.Row.Index <= _lastHeaderRow;

  /// <summary>
  /// Writes what a reader needs in order to place a cell: which way its heading reaches, and how far
  /// it spans when it has been merged with its neighbours.
  /// </summary>
  /// <remarks>
  /// Without these a table reads as a stream of values with nothing to attach them to. The scope is
  /// what lets a reader say "Total: 49.20" instead of "49.20", and the spans are what stop a merged
  /// cell shifting every value after it into the wrong column.
  /// </remarks>
  /// <param name="cell">The cell being described.</param>
  /// <param name="element">
  /// The element opened for it, which is null when it was not tagged — inside a header or footer,
  /// for instance. Passed in rather than read from the tagger, because a refused scope leaves the
  /// enclosing element current and these entries would then describe that.
  /// </param>
  private void DescribeCell(Cell cell, PdfStructureElement element)
  {
    if (element == null)
      return;

    var columns = cell.MergedRightColumnIndex - cell.Column.Index + 1;
    var rows = cell.MergedBottomRowIndex - cell.Row.Index + 1;
    var header = IsHeaderCell(cell);

    if (!header && columns == 1 && rows == 1)
      return;

    var attributes = new PdfPinata.Pdf.PdfDictionary(element.Owner);
    attributes.Elements.SetName("/O", "/Table");

    if (header)
    {
      // /Column and not /Row: a heading row heads the columns beneath it. PinataLayout has no notion of
      // a heading column, so /Row never arises here — a table wanting one has to be tagged by hand.
      attributes.Elements.SetName("/Scope", "/Column");
    }

    if (columns > 1)
      attributes.Elements.SetInteger("/ColSpan", columns);

    if (rows > 1)
      attributes.Elements.SetInteger("/RowSpan", rows);

    element.Elements["/A"] = attributes;
  }

  private static void EqualizeRoundedCornerBorders(Cell cell) {
    // If any of a corner relevant border is set, we want to copy its values to the second corner relevant border,
    // to ensure the innerWidth of the cell is the same, regardless of which border is used.
    // If set, we use the vertical borders as source for the values, otherwise we use the horizontal borders.
    var roundedCorner = cell.RoundedCorner;

    if (roundedCorner == RoundedCorner.None)
      return;

    var (primaryBorderType, secondaryBorderType) = CornerBorderTypes(roundedCorner);

    // If both borders don't exist, there's nothing to do and we should not create one by accessing it.
    if (!cell.Borders.HasBorder(primaryBorderType) && !cell.Borders.HasBorder(secondaryBorderType))
      return;

    // Get the borders. By using GV.ReadWrite we create the border, if not existing.
    var primaryBorder = (Border) cell.Borders.GetValue(primaryBorderType.ToString(), GV.ReadWrite);
    var secondaryBorder = (Border) cell.Borders.GetValue(secondaryBorderType.ToString(), GV.ReadWrite);

    if (primaryBorder.Visible)
      CopyBorder(primaryBorder, secondaryBorder);
    else if (secondaryBorder.Visible)
      CopyBorder(secondaryBorder, primaryBorder);
  }

  /// <summary>
  /// The two borders that meet at a rounded corner: the vertical one first, since it is the one
  /// the values are taken from when both are set, then the horizontal one.
  /// </summary>
  private static (BorderType Primary, BorderType Secondary) CornerBorderTypes(RoundedCorner roundedCorner) =>
    roundedCorner switch
    {
      RoundedCorner.TopLeft => (BorderType.Left, BorderType.Top),
      RoundedCorner.TopRight => (BorderType.Right, BorderType.Top),
      RoundedCorner.BottomLeft => (BorderType.Left, BorderType.Bottom),
      RoundedCorner.BottomRight => (BorderType.Right, BorderType.Bottom),
      _ => (BorderType.Top, BorderType.Top)
    };

  private static void CopyBorder(Border source, Border target)
  {
    target.Visible = source.Visible;
    target.Width = source.Width;
    target.Style = source.Style;
    target.Color = source.Color;
  }

  private void RenderShading(Cell cell, Rectangle innerRect)
  {
    var shadeRenderer = new ShadingRenderer(Gfx, cell.Shading);
    shadeRenderer.Render(innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height, cell.RoundedCorner);
  }

  /// <summary>
  /// Draws a cell's borders, leaving out every part of an edge that a cell drawn after it strokes
  /// the same way.
  /// </summary>
  /// <remarks>
  /// Every cell describes all four of its edges, so the edge between two cells is described twice,
  /// and stroking it twice is not harmless: a viewer blends the partly covered pixels along each
  /// side of a stroke, and blending them twice draws every edge inside a table heavier than the
  /// edges round it. It is the later cell that keeps the edge, because its shading is painted after
  /// the earlier cell's borders and runs right up to the edge - a stroke drawn before it would be
  /// left with its inner side painted over.
  /// </remarks>
  private void RenderBorders(Cell cell, Rectangle innerRect)
  {
    var mergedBorders = _mergedCells.GetEffectiveBorders(cell);
    var bordersRenderer = new BordersRenderer(mergedBorders, Gfx);

    RenderRoundedCorner(bordersRenderer, cell.RoundedCorner, innerRect,
      bordersRenderer.GetWidth(BorderType.Left), bordersRenderer.GetWidth(BorderType.Top),
      bordersRenderer.GetWidth(BorderType.Right), bordersRenderer.GetWidth(BorderType.Bottom));

    var edges = new List<(EdgeStretch Stretch, BorderStroke Stroke)>();
    foreach (var stretch in StretchesOf(cell, innerRect, bordersRenderer, CalcStartingHeight()))
    {
      if (stretch.Stroke is { } stroke)
        edges.Add((stretch, stroke));
    }

    foreach (var (_, stroke) in edges)
      ForgetStroke(cell, stroke);

    foreach (var ((type, left, top, length, pen, penType, leadingCorner, trailingCorner), stroke) in edges)
    {
      // A straight edge runs on across the corners at its ends, where the edges of the cells
      // beside it overlap it anyway, so only the part between them is looked for elsewhere.
      var between = (From: stroke.Start + leadingCorner, To: stroke.End - trailingCorner);

      foreach (var part in UncoveredPartsOf(stroke.Line, between))
      {
        var from = part.From <= between.From ? stroke.Start : part.From;
        var to = part.To >= between.To ? stroke.End : part.To;
        var (partLeft, partTop, partLength) = (from, to) == (stroke.Start, stroke.End)
          ? (left, top, length)
          : type is BorderType.Left or BorderType.Right
            ? (left, top + (from - stroke.Start), new XUnit(to - from))
            : (left + (from - stroke.Start), top, new XUnit(to - from));

        if (type is BorderType.Left or BorderType.Right)
          pen.RenderVertically(penType, partLeft, partTop, partLength);
        else
          pen.RenderHorizontally(penType, partLeft, partTop, partLength);
      }
    }

    RenderDiagonalBorders(mergedBorders, innerRect);
  }

  private void ForgetStroke(Cell cell, BorderStroke stroke)
  {
    if (_strokesToCome.TryGetValue(stroke.Line, out var onLine))
      onLine.RemoveAll(later => later.Cell == cell);
  }

  /// <summary>
  /// The parts of <paramref name="span"/> along <paramref name="line"/> that no cell still to come
  /// strokes, from start to end.
  /// </summary>
  private IEnumerable<(double From, double To)> UncoveredPartsOf(BorderLine line, (double From, double To) span)
  {
    // Two cells reach a point on an edge by different arithmetic; a part shorter than this is
    // where they disagree, not a gap.
    const double tolerance = 0.01;

    var from = span.From;
    if (_strokesToCome.TryGetValue(line, out var later))
    {
      foreach (var (_, start, end) in later.OrderBy(part => part.Start))
      {
        if (end <= from + tolerance)
          continue;
        if (start >= span.To - tolerance)
          break;
        if (start > from + tolerance)
          yield return (from, start);

        from = end;
        if (from >= span.To - tolerance)
          yield break;
      }
    }

    yield return (from, span.To);
  }

  /// <summary>
  /// The straight edges of a cell, in the order they are drawn, each with where it starts and how
  /// far it runs. An edge meeting a rounded corner is left out: the arc stands in for it.
  /// </summary>
  private static IEnumerable<(BorderType Type, XUnit Left, XUnit Top, XUnit Length)> StraightEdgesOf(
    Cell cell, Rectangle innerRect, BordersRenderer bordersRenderer)
  {
    var leftPos = innerRect.X;
    XUnit rightPos = leftPos + innerRect.Width;
    var topPos = innerRect.Y;
    XUnit bottomPos = innerRect.Y + innerRect.Height;
    var bottomWidth = bordersRenderer.GetWidth(BorderType.Bottom);
    var leftWidth = bordersRenderer.GetWidth(BorderType.Left);
    var topWidth = bordersRenderer.GetWidth(BorderType.Top);
    var rightWidth = bordersRenderer.GetWidth(BorderType.Right);
    var corner = cell.RoundedCorner;

    if (corner is not (RoundedCorner.TopRight or RoundedCorner.BottomRight))
      yield return (BorderType.Right, rightPos, topPos, bottomPos + bottomWidth - topPos);

    if (corner is not (RoundedCorner.TopLeft or RoundedCorner.BottomLeft))
      yield return (BorderType.Left, leftPos - leftWidth, topPos, bottomPos + bottomWidth - topPos);

    if (corner is not (RoundedCorner.BottomLeft or RoundedCorner.BottomRight))
      yield return (BorderType.Bottom, leftPos - leftWidth, bottomPos, rightPos + rightWidth + leftWidth - leftPos);

    if (corner is not (RoundedCorner.TopLeft or RoundedCorner.TopRight))
      yield return (BorderType.Top, leftPos - leftWidth, topPos - topWidth, rightPos + rightWidth + leftWidth - leftPos);
  }

  /// <summary>
  /// The straight edges of a cell cut where a cell across them starts part way along, each
  /// stretch with the pen it is drawn with.
  /// </summary>
  private IEnumerable<EdgeStretch> StretchesOf(Cell cell, Rectangle innerRect, BordersRenderer bordersRenderer, XUnit startingHeight)
  {
    foreach (var (type, left, top, length) in StraightEdgesOf(cell, innerRect, bordersRenderer))
    {
      var vertical = type is BorderType.Left or BorderType.Right;
      var leadingCorner = vertical ? 0 : bordersRenderer.GetWidth(BorderType.Left).Point;
      var trailingCorner = vertical ? bordersRenderer.GetWidth(BorderType.Bottom).Point : bordersRenderer.GetWidth(BorderType.Right).Point;
      var end = (vertical ? top : left) + length;

      var stretch = new EdgeStretch(type, left, top, length, bordersRenderer, type, leadingCorner, trailingCorner);
      foreach (var (neighbor, from) in NeighborsStartingAlong(cell, type, startingHeight))
      {
        yield return stretch with { Length = from - (vertical ? stretch.Top : stretch.Left), TrailingCorner = 0 };

        var pen = new BordersRenderer(_mergedCells.GetEffectiveBorders(neighbor), Gfx);
        var penType = type switch
        {
          BorderType.Left => BorderType.Right,
          BorderType.Right => BorderType.Left,
          BorderType.Top => BorderType.Bottom,
          _ => BorderType.Top
        };

        var inwardShift = bordersRenderer.GetWidth(type) - pen.GetWidth(penType);
        stretch = vertical
          ? new EdgeStretch(type, left + inwardShift, from, end - from, pen, penType, 0, trailingCorner)
          : new EdgeStretch(type, from, top + inwardShift, end - from, pen, penType, 0, trailingCorner);
      }

      yield return stretch;
    }
  }

  /// <summary>
  /// The cells across a side of <paramref name="cell"/> that start part way along it, in order,
  /// each with where it starts.
  /// </summary>
  private IEnumerable<(Cell Neighbor, XUnit From)> NeighborsStartingAlong(Cell cell, BorderType side, XUnit startingHeight)
  {
    if (side is BorderType.Left or BorderType.Right)
    {
      var column = side == BorderType.Left ? cell.Column.Index - 1 : cell.MergedRightColumnIndex + 1;
      if (column < 0 || column >= _table.Columns.Count)
        yield break;

      for (var row = cell.Row.Index + 1; row <= cell.MergedBottomRowIndex; ++row)
      {
        if (_mergedCells.GetCoveringCell(_table[row, column]) is { } neighbor && neighbor.Row.Index == row)
          yield return (neighbor, InnerTopOfRow(startingHeight, row));
      }
    }
    else
    {
      var row = side == BorderType.Top ? cell.Row.Index - 1 : cell.MergedBottomRowIndex + 1;
      if (row < 0 || row >= _table.Rows.Count)
        yield break;

      for (var column = cell.Column.Index + 1; column <= cell.MergedRightColumnIndex; ++column)
      {
        if (_mergedCells.GetCoveringCell(_table[row, column]) is { } neighbor && neighbor.Column.Index == column)
          yield return (neighbor, InnerLeftOfColumn(column));
      }
    }
  }

  /// <summary>
  /// Every straight edge <paramref name="cells"/> will draw, by the line it lies on.
  /// </summary>
  private Dictionary<BorderLine, List<(Cell Cell, double Start, double End)>> StrokesOf(List<Cell> cells)
  {
    var strokes = new Dictionary<BorderLine, List<(Cell, double, double)>>();
    var startingHeight = CalcStartingHeight();
    foreach (var cell in cells)
    {
      var bordersRenderer = new BordersRenderer(_mergedCells.GetEffectiveBorders(cell), Gfx);
      var innerRect = GetInnerRect(startingHeight, cell);

      foreach (var stretch in StretchesOf(cell, innerRect, bordersRenderer, startingHeight))
      {
        if (stretch.Stroke is not { } stroke)
          continue;

        if (!strokes.TryGetValue(stroke.Line, out var onLine))
          strokes[stroke.Line] = onLine = [];
        onLine.Add((cell, stroke.Start, stroke.End));
      }
    }

    return strokes;
  }

  private static void RenderRoundedCorner(BordersRenderer bordersRenderer, RoundedCorner corner, Rectangle innerRect,
    XUnit leftWidth, XUnit topWidth, XUnit rightWidth, XUnit bottomWidth)
  {
    switch (corner)
    {
      case RoundedCorner.TopLeft:
        bordersRenderer.RenderRounded(corner, innerRect.X, innerRect.Y, innerRect.Width + rightWidth, innerRect.Height + bottomWidth);
        break;
      case RoundedCorner.TopRight:
        bordersRenderer.RenderRounded(corner, innerRect.X - leftWidth, innerRect.Y, innerRect.Width + leftWidth, innerRect.Height + bottomWidth);
        break;
      case RoundedCorner.BottomLeft:
        bordersRenderer.RenderRounded(corner, innerRect.X, innerRect.Y - topWidth, innerRect.Width + rightWidth, innerRect.Height + topWidth);
        break;
      case RoundedCorner.BottomRight:
        bordersRenderer.RenderRounded(corner, innerRect.X - leftWidth, innerRect.Y - topWidth, innerRect.Width + leftWidth, innerRect.Height + topWidth);
        break;
    }
  }

  private void RenderDiagonalBorders(Borders mergedBorders, Rectangle innerRect)
  {
    var bordersRenderer = new BordersRenderer(mergedBorders, Gfx);
    bordersRenderer.RenderDiagonally(BorderType.DiagonalDown, innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height);
    bordersRenderer.RenderDiagonally(BorderType.DiagonalUp, innerRect.X, innerRect.Y, innerRect.Width, innerRect.Height);
  }

  private void RenderContent(Cell cell, Rectangle innerRect)
  {
    var formattedCell = _formattedCells[cell];
    var renderInfos = formattedCell.GetRenderInfos();

    if (renderInfos == null)
      return;

    var verticalAlignment = cell.VerticalAlignment;
    var contentHeight = formattedCell.ContentHeight;
    XUnit targetX = innerRect.X + cell.Column.LeftPadding;

    XUnit targetY;
    if (verticalAlignment == VerticalAlignment.Bottom)
    {
      targetY = innerRect.Y + innerRect.Height;
      targetY -= cell.Row.BottomPadding;
      targetY -= contentHeight;
    }
    else if (verticalAlignment == VerticalAlignment.Center)
    {
      targetY = innerRect.Y + cell.Row.TopPadding;
      targetY += innerRect.Y + innerRect.Height - cell.Row.BottomPadding;
      targetY -= contentHeight;
      targetY /= 2;
    }
    else
    {
      targetY = innerRect.Y + cell.Row.TopPadding;
    }

    RenderByInfos(targetX, targetY, renderInfos);
  }



  private Rectangle GetInnerRect(XUnit startingHeight, Cell cell)
  {
    var borders = _mergedCells.GetEffectiveBorders(cell);
    var formattedCell = _formattedCells[cell];
    var width = formattedCell.InnerWidth;

    var y = InnerTopOfRow(startingHeight, cell.Row.Index);

    var upperBorderPos = _bottomBorderMap[cell.Row.Index];
    var lowerBorderPos = _bottomBorderMap[cell.MergedBottomRowIndex + 1];

    XUnit height = lowerBorderPos - upperBorderPos;
    height -= BordersRenderer.WidthOf(borders, BorderType.Bottom);

    return new Rectangle(InnerLeftOfColumn(cell.Column.Index), y, width, height);
  }

  /// <summary>
  /// Where the cells of a row start down the page: the top of their inner rectangles.
  /// </summary>
  private XUnit InnerTopOfRow(XUnit startingHeight, int row)
  {
    var y = _startY;
    if (row > _lastHeaderRow)
      y += startingHeight;
    else
      y += CalcMaxTopBorderWidth(0);

    y += _bottomBorderMap[row];
    if (row > _lastHeaderRow)
      y -= _bottomBorderMap[_startRow];

    return y;
  }

  /// <summary>
  /// Where the cells of a column start across the page: the left of their inner rectangles.
  /// </summary>
  private XUnit InnerLeftOfColumn(int column)
  {
    var x = _startX;
    for (var clmIdx = 0; clmIdx < column; ++clmIdx)
    {
      x += _table.Columns[clmIdx].Width;
    }
    x += LeftBorderOffset;

    return x;
  }

  internal override void Render()
  {
    InitRendering();

    var cells = CellsToRender();
    _strokesToCome = StrokesOf(cells);

    Tagger.EndList();
    using (Tagger.Container(Gfx, _table, PdfTag.Table, out var element))
    {
      DescribeTable(element);

      foreach (var cell in cells)
        RenderCell(cell);
    }
  }

  /// <summary>
  /// Writes the table's summary onto its element, once.
  /// </summary>
  /// <remarks>
  /// Header cells and their scope let a reader walk a table one cell at a time. The summary is what
  /// tells it, before it starts, whether the table is worth walking — so it is the one thing here
  /// that has to come from the caller, and <see cref="Table.Summary"/> is where they put it.
  /// </remarks>
  /// <param name="element">
  /// The element opened for the table, which is null when it was not tagged. Passed in for the same
  /// reason as in <see cref="DescribeCell"/>.
  /// </param>
  private void DescribeTable(PdfStructureElement element)
  {
    if (element == null || _table.IsNull(nameof(_table.Summary)))
      return;

    element.Elements.SetString("/Summary", _table.Summary);
  }

  /// <summary>
  /// The row a cell belongs to, as an element of the tree.
  /// </summary>
  /// <remarks>
  /// Cells are drawn out of a flat list rather than row by row — the list is in row-major order, so
  /// asking for the row of each cell in turn builds the rows in the order a reader wants them, and
  /// asking twice for the same row hands back the one already built. That last part is what carries
  /// a table over a page boundary: the heading rows are drawn again at the top of every page the
  /// table continues onto, and they have to stay the same rows.
  /// </remarks>
  private PdfStructureElement RowElementOf(Cell cell) =>
    Tagger.Element(cell.Row, PdfTag.TR, Tagger.Parent);

  private void InitFormat(FormatInfo previousFormatInfo)
  {
    var prevTableFormatInfo = (TableFormatInfo)previousFormatInfo;
    var tblRenderInfo = new TableRenderInfo
    {
      table = _table
    };

    // Equalize the two borders, that are used to determine a rounded corner's border.
    // This way the innerWidth of the cell, which is got by the saved _formattedCells, is the same regardless of which corner relevant border is set.
    foreach (Row row in _table.Rows)
    foreach (Cell cell in row.Cells)
      EqualizeRoundedCornerBorders(cell);

    renderInfo = tblRenderInfo;

    if (prevTableFormatInfo != null)
    {
      _mergedCells = prevTableFormatInfo.mergedCells;
      _formattedCells = prevTableFormatInfo.formattedCells;
      _bottomBorderMap = prevTableFormatInfo.bottomBorderMap;
      _lastHeaderRow = prevTableFormatInfo.lastHeaderRow;
      _connectedRowsMap = prevTableFormatInfo.connectedRowsMap;
      _startRow = prevTableFormatInfo.endRow + 1;
    }
    else
    {
      _mergedCells = new MergedCellList(_table);
      FormatCells();
      CalcLastHeaderRow();
      CreateConnectedRows();
      CreateBottomBorderMap();
      if (_doHorizontalBreak)
      {
        CalcLastHeaderColumn();
        CreateConnectedColumns();
      }
      _startRow = _lastHeaderRow + 1;
    }
    ((TableFormatInfo)tblRenderInfo.FormatInfo).mergedCells = _mergedCells;
    ((TableFormatInfo)tblRenderInfo.FormatInfo).formattedCells = _formattedCells;
    ((TableFormatInfo)tblRenderInfo.FormatInfo).bottomBorderMap = _bottomBorderMap;
    ((TableFormatInfo)tblRenderInfo.FormatInfo).connectedRowsMap = _connectedRowsMap;
    ((TableFormatInfo)tblRenderInfo.FormatInfo).lastHeaderRow = _lastHeaderRow;
  }

  private void FormatCells()
  {
    _formattedCells = new SortedList<Cell, FormattedCell>(new CellComparer());
    foreach (var cell in _mergedCells)
    {
      var formattedCell = new FormattedCell(cell, DocumentRenderer, _mergedCells.GetEffectiveBorders(cell), fieldInfos, 0, 0);
      formattedCell.Format(Gfx);
      _formattedCells.Add(cell, formattedCell);
    }
  }

  /// <summary>
  /// Formats (measures) the table.
  /// </summary>
  /// <param name="area">The area on which to fit the table.</param>
  /// <param name="previousFormatInfo"></param>
  internal override void Format(Area area, FormatInfo previousFormatInfo)
  {
    PrepareFormat(previousFormatInfo);

    var isEmpty = ProbeRows(area, StartingOffset(), out var currentHeight, out var startingHeight);
    if (!isEmpty)
    {
      var formatInfo = (TableFormatInfo)renderInfo.FormatInfo;
      formatInfo.startRow = _startRow;
      formatInfo.isEnding = _currRow >= _table.Rows.Count - 1;
      formatInfo.endRow = _currRow;
    }
    FinishLayoutInfo(area, currentHeight, startingHeight);
  }

  /// <summary>
  /// Sets the renderer up to lay the table out on an area, going on from where the previous area left it.
  /// </summary>
  private void PrepareFormat(FormatInfo previousFormatInfo)
  {
    if (DocumentRelations.GetParent(_table) is DocumentElements elements
        && DocumentRelations.GetParent(elements) is Section section)
      _doHorizontalBreak = section.PageSetup.HorizontalPageBreak;

    renderInfo = new TableRenderInfo();
    InitFormat(previousFormatInfo);
  }

  /// <summary>
  /// Whether an area has room for the first line the table sets on it: the line each cell of the
  /// row at the top starts with, below the top border, the heading rows and the row's top padding.
  /// </summary>
  internal bool HoldsItsFirstLine(Area area, FormatInfo previousFormatInfo)
  {
    PrepareFormat(previousFormatInfo);
    if (_startRow >= _table.Rows.Count)
      return true;

    var connectedRowsFitWhole = _bottomBorderMap[_connectedRowsMap[_startRow] + 1] - StartingOffset() <= area.Height;
    if (connectedRowsFitWhole)
      return true;

    var rowTop = CalcStartingHeight() + _table.Rows[_startRow].TopPadding.Point;
    if (rowTop > area.Height)
      return false;

    foreach (var (cell, formattedCell) in _formattedCells)
    {
      if (cell.Row.Index == _startRow && !formattedCell.HoldsItsFirstLine(area.Lower(rowTop)))
        return false;
    }

    return true;
  }

  /// <summary>
  /// The offset the row bottoms are measured from: below the repeated header rows when the table
  /// continues from a previous area, above the top border otherwise.
  /// </summary>
  private XUnit StartingOffset()
  {
    // Don't take any Rows higher then MaxElementHeight
    var topHeight = CalcStartingHeight();
    if (_startRow > _lastHeaderRow + 1 &&
        _startRow < _table.Rows.Count)
      return _bottomBorderMap[_startRow] - topHeight;
    return -CalcMaxTopBorderWidth(0);
  }

  /// <summary>
  /// Advances <c>_currRow</c> over the rows that fit into the area, and answers whether not even
  /// the first of them does.
  /// </summary>
  private bool ProbeRows(Area area, XUnit offset, out XUnit currentHeight, out XUnit startingHeight)
  {
    var probeRow = _startRow;
    currentHeight = 0;
    startingHeight = 0;

    while (probeRow < _table.Rows.Count)
    {
      var firstProbe = probeRow == _startRow;
      probeRow = _connectedRowsMap[probeRow];
      // Don't take any Rows higher then MaxElementHeight
      XUnit probeHeight = _bottomBorderMap[probeRow + 1] - offset;
      if (firstProbe && probeHeight > MaxElementHeight - Tolerance)
        probeHeight = MaxElementHeight - Tolerance;

      if (probeHeight > area.Height)
      {
        // The height for the first new row(s) + headerrows not fitting leaves the area empty.
        return startingHeight == 0;
      }

      //The height for the first new row(s) + headerrows:
      if (startingHeight == 0)
        startingHeight = probeHeight;

      _currRow = probeRow;
      currentHeight = probeHeight;
      ++probeRow;
    }
    return false;
  }

  private void FinishLayoutInfo(Area area, XUnit currentHeight, XUnit startingHeight)
  {
    var layoutInfo = renderInfo.LayoutInfo;
    layoutInfo.StartingHeight = startingHeight;
    //REM: Trailing height would have to be calculated in case tables had a keep with next property.
    layoutInfo.TrailingHeight = 0;
    if (_currRow >= 0)
    {
      layoutInfo.ContentArea = new Rectangle(area.X, area.Y, 0, currentHeight);
      var width = LeftBorderOffset;
      foreach (Column clm in _table.Columns)
      {
        width += clm.Width;
      }
      layoutInfo.ContentArea.Width = width;
    }
    layoutInfo.MinWidth = layoutInfo.ContentArea.Width;

    if (!_table.Rows.IsNull(nameof(_table.Rows.LeftIndent)))
      layoutInfo.Left = _table.Rows.LeftIndent.Point;

    else if (_table.Rows.Alignment == RowAlignment.Left)
    {
      if (_table.Columns.Count > 0) // Errors in Wiki syntax can lead to tables w/o columns ...
      {
        var leftOffset = LeftBorderOffset;
        leftOffset += _table.Columns[0].LeftPadding;
        layoutInfo.Left = -leftOffset;
      }
    }

    switch (_table.Rows.Alignment)
    {
      case RowAlignment.Left:
        layoutInfo.HorizontalAlignment = ElementAlignment.Near;
        break;

      case RowAlignment.Right:
        layoutInfo.HorizontalAlignment = ElementAlignment.Far;
        break;

      case RowAlignment.Center:
        layoutInfo.HorizontalAlignment = ElementAlignment.Center;
        break;
    }
  }

  private XUnit LeftBorderOffset
  {
    get
    {
      if (field >= 0)
        return field;

      if (_table.Rows.Count > 0 && _table.Columns.Count > 0)
      {
        var borders = _mergedCells.GetEffectiveBorders(_table[0, 0]);
        field = BordersRenderer.WidthOf(borders, BorderType.Left);
      }
      else
      {
        field = 0;
      }
      return field;
    }
  } = -1;

  /// <summary>
  /// Calcs either the height of the header rows or the height of the uppermost top border.
  /// </summary>
  /// <returns></returns>
  private XUnit CalcStartingHeight()
  {
    XUnit height = 0;
    if (_lastHeaderRow >= 0)
    {
      height = _bottomBorderMap[_lastHeaderRow + 1];
      height += CalcMaxTopBorderWidth(0);
    }
    else
    {
      if (_table.Rows.Count > _startRow)
        height = CalcMaxTopBorderWidth(_startRow);
    }

    return height;
  }


  private void CalcLastHeaderColumn()
  {
    _lastHeaderColumn = -1;
    foreach (Column clm in _table.Columns)
    {
      if (clm.HeadingFormat)
        _lastHeaderColumn = clm.Index;
      else break;
    }
    if (_lastHeaderColumn >= 0)
      _lastHeaderRow = CalcLastConnectedColumn(_lastHeaderColumn);

    // Ignore heading format if all the table is heading:
    if (_lastHeaderRow == _table.Rows.Count - 1)
      _lastHeaderRow = -1;

  }

  private void CalcLastHeaderRow()
  {
    _lastHeaderRow = -1;
    foreach (Row row in _table.Rows)
    {
      if (row.HeadingFormat)
        _lastHeaderRow = row.Index;
      else break;
    }
    if (_lastHeaderRow >= 0)
      _lastHeaderRow = CalcLastConnectedRow(_lastHeaderRow);

    CheckHeadingRowsFormAnUnbrokenRun();

    //Ignore heading format if all the table is heading:
    if (_lastHeaderRow == _table.Rows.Count - 1)
      _lastHeaderRow = -1;

  }

  /// <summary>
  /// Refuses a row marked as a heading which is not part of the heading, rather than discarding it.
  /// </summary>
  /// <remarks>
  /// A heading repeats at the top of every page the table continues onto, so it can only be the
  /// rows at the top of the table. A row marked anywhere else was silently ignored, which left a
  /// document that asked for a repeating heading looking exactly like one that never asked.
  /// Called before the whole-table heading is discarded, so a table that is entirely heading -
  /// which repeats nothing, having nothing to head - is not refused for it.
  /// </remarks>
  private void CheckHeadingRowsFormAnUnbrokenRun()
  {
    for (var index = _lastHeaderRow + 1; index < _table.Rows.Count; ++index)
    {
      if (!_table.Rows[index].HeadingFormat)
        continue;

      throw new InvalidOperationException(
        "Row " + index + " of the table is marked with HeadingFormat but cannot be part of the " +
        "heading. Heading rows repeat at the top of every page the table continues onto, so they " +
        "must form an unbroken run beginning at the first row. Mark every row from row 0 to row " +
        index + " as well, or clear HeadingFormat on row " + index + ".");
    }
  }

  private void CreateConnectedRows()
  {
    _connectedRowsMap = new SortedList<int, int>();

    // The cells are in row order and a row is connected at least as far as the row above it, so one
    // pass serves every row. Asking CalcLastConnectedRow for each would walk the table once a row.
    var cellIdx = 0;
    var lastConnectedRow = -1;
    foreach (var cell in _mergedCells)
    {
      var row = cell.Row.Index;
      if (_connectedRowsMap.ContainsKey(row))
        continue;

      lastConnectedRow = Math.Max(lastConnectedRow, row);
      for (; cellIdx < _mergedCells.Count && _mergedCells[cellIdx].Row.Index <= lastConnectedRow; ++cellIdx)
        lastConnectedRow = Math.Max(lastConnectedRow, LastRowConnectedBy(_mergedCells[cellIdx]));

      _connectedRowsMap[row] = lastConnectedRow;
    }
  }

  private void CreateConnectedColumns()
  {
    _connectedColumnsMap = new SortedList<int, int>();
    foreach (var cell in _mergedCells)
    {
      if (_connectedColumnsMap.ContainsKey(cell.Column.Index))
        continue;

      var lastConnectedColumn = CalcLastConnectedColumn(cell.Column.Index);
      _connectedColumnsMap[cell.Column.Index] = lastConnectedColumn;
    }
  }

  private void CreateBottomBorderMap()
  {
    _bottomBorderMap = new SortedList<int, XUnit> { { 0, XUnit.FromPoint(0) } };

    // The cells that cover the row below the position found last. Looking for them in the whole
    // table instead would walk it once a row.
    var openCells = new List<Cell>();
    var cellIdx = 0;
    while (!_bottomBorderMap.ContainsKey(_table.Rows.Count))
    {
      var row = _bottomBorderMap.Keys[_bottomBorderMap.Count - 1];
      openCells.RemoveAll(cell => cell.MergedBottomRowIndex < row);
      for (; cellIdx < _mergedCells.Count && _mergedCells[cellIdx].Row.Index <= row; ++cellIdx)
        openCells.Add(_mergedCells[cellIdx]);

      CreateNextBottomBorderPosition(row, openCells);
    }
  }

  /// <summary>
  /// Calculates the top border width for the first row that is rendered or formatted.
  /// </summary>
  /// <param name="row">The row index.</param>
  private XUnit CalcMaxTopBorderWidth(int row)
  {
    XUnit maxWidth = 0;
    if (_table.Rows.Count <= row)
      return maxWidth;

    var cellIdx = _mergedCells.BinarySearch(_table[row, 0], new CellComparer());
    while (cellIdx < _mergedCells.Count)
    {
      var rowCell = _mergedCells[cellIdx];
      if (rowCell.Row.Index > row)
        break;

      if (!rowCell.IsNull(nameof(rowCell.Borders)))
      {
        var width = BordersRenderer.WidthOf(rowCell.Borders, BorderType.Top);
        if (width > maxWidth)
          maxWidth = width;
      }
      ++cellIdx;
    }
    return maxWidth;
  }

  /// <summary>
  /// Creates the next bottom border position.
  /// </summary>
  /// <param name="lastBorderRow">The row below the position created last.</param>
  /// <param name="openCells">The cells that cover that row.</param>
  private void CreateNextBottomBorderPosition(int lastBorderRow, List<Cell> openCells)
  {
    var lastPos = _bottomBorderMap[lastBorderRow];
    var minMergedCell = GetMinMergedCell(lastBorderRow, openCells);
    var minMergedFormattedCell = _formattedCells[minMergedCell];
    XUnit maxBottomBorderPosition = lastPos + minMergedFormattedCell.InnerHeight;
    maxBottomBorderPosition += CalcBottomBorderWidth(minMergedCell);

    var mergedIndexPlusDown = minMergedCell.MergedBottomRowIndex;
    foreach (var cell in openCells)
    {
      if (cell.MergedBottomRowIndex != mergedIndexPlusDown)
        continue;

      var formattedCell = _formattedCells[cell];
      var topBorderPos = _bottomBorderMap[cell.Row.Index];
      XUnit bottomBorderPos = topBorderPos + formattedCell.InnerHeight;
      bottomBorderPos += CalcBottomBorderWidth(cell);
      if (bottomBorderPos > maxBottomBorderPosition)
        maxBottomBorderPosition = bottomBorderPos;
    }
    _bottomBorderMap.Add(mergedIndexPlusDown + 1, maxBottomBorderPosition);
  }

  /// <summary>
  /// Calculates bottom border width of a cell.
  /// </summary>
  /// <param name="cell">The cell the bottom border of the row that is probed.</param>
  /// <returns>The calculated border width.</returns>
  private XUnit CalcBottomBorderWidth(Cell cell)
  {
    var borders = _mergedCells.GetEffectiveBorders(cell);
    if (borders == null)
      return 0;

    return BordersRenderer.WidthOf(borders, BorderType.Bottom);
  }

  /// <summary>
  /// Gets the first cell in the given row that is merged down minimally.
  /// </summary>
  /// <param name="row">The row to probe.</param>
  /// <param name="openCells">The cells that cover the row.</param>
  /// <returns>The first cell with minimal vertical merge.</returns>
  private Cell GetMinMergedCell(int row, List<Cell> openCells)
  {
    var minMerge = _table.Rows.Count;
    Cell minCell = null;
    foreach (var cell in openCells)
    {
      var lastRowIndex = cell.MergedBottomRowIndex;
      if (lastRowIndex < row)
        continue;

      // Perfect match: non-merged cell in the desired row.
      if (cell.Row.Index == row && lastRowIndex == row)
        return cell;

      if (lastRowIndex - row < minMerge)
      {
        minMerge = lastRowIndex - row;
        minCell = cell;
      }
    }
    return minCell;
  }


  /// <summary>
  /// Calculates the last row that is connected with the given row.
  /// </summary>
  /// <param name="row">The row that is probed for downward connection.</param>
  /// <returns>The last row that is connected with the given row.</returns>
  private int CalcLastConnectedRow(int row)
  {
    var lastConnectedRow = row;
    foreach (var cell in _mergedCells)
    {
      if (cell.Row.Index <= lastConnectedRow)
        lastConnectedRow = Math.Max(lastConnectedRow, LastRowConnectedBy(cell));
    }
    return lastConnectedRow;
  }

  /// <summary>
  /// The last row a cell connects its own row with, by reaching down to it or by its row asking to
  /// be kept with it.
  /// </summary>
  /// <remarks>
  ///   A row can ask to be kept with more rows than follow it: a table built a row at a time
  ///   does not know, while it is being built, how many more rows there are going to be. There
  ///   is nothing below the last row to keep it with, so the answer stops there. The request is
  ///   cut down to the rows that follow before it is added to the index, so that a row asking to
  ///   be kept with <see cref="int.MaxValue"/> more is read as asking for all of them rather than
  ///   wrapping round to none.
  /// </remarks>
  private int LastRowConnectedBy(Cell cell)
  {
    var row = cell.Row;
    return row.Index + Math.Min(Math.Max(row.KeepWith, cell.MergeDown), _table.Rows.Count - 1 - row.Index);
  }

  /// <summary>
  /// Calculates the last column that is connected with the specified column.
  /// </summary>
  /// <param name="column">The column that is probed for downward connection.</param>
  /// <returns>The last column that is connected with the given column.</returns>
  /// <remarks>
  ///   As with <see cref="LastRowConnectedBy"/>, a column can ask to be kept with more columns
  ///   than stand to the right of it, and there is nothing beyond the last one to keep it with.
  /// </remarks>
  private int CalcLastConnectedColumn(int column)
  {
    var lastConnectedColumn = column;
    var lastColumn = _table.Columns.Count - 1;
    foreach (var cell in _mergedCells)
    {
      var index = cell.Column.Index;
      if (index > lastConnectedColumn)
        continue;

      var rightConnection = Math.Min(Math.Max(cell.Column.KeepWith, cell.MergeRight), lastColumn - index);
      if (lastConnectedColumn < index + rightConnection)
        lastConnectedColumn = index + rightConnection;
    }
    return lastConnectedColumn;
  }


  private readonly Table _table;
  private MergedCellList _mergedCells;
  private SortedList<Cell, FormattedCell> _formattedCells;
  private SortedList<int, XUnit> _bottomBorderMap;
  private SortedList<int, int> _connectedRowsMap;
  private SortedList<int, int> _connectedColumnsMap;

  private int _lastHeaderRow;
  private int _lastHeaderColumn;
  private int _startRow;
  private int _currRow;
  private int _endRow = -1;

  private bool _doHorizontalBreak;
  private XUnit _startX;
  private XUnit _startY;

  /// <summary>
  /// The edges of the cells in this area not yet drawn, which a cell drawn before them leaves to
  /// them. See <see cref="RenderBorders"/>.
  /// </summary>
  private Dictionary<BorderLine, List<(Cell Cell, double Start, double End)>> _strokesToCome = [];

  /// <summary>
  /// A stretch of one straight edge of a cell, drawn with <see cref="Pen"/>'s border of
  /// <see cref="PenType"/>. The corners are how far it runs on across the edges meeting its ends.
  /// </summary>
  private readonly record struct EdgeStretch(BorderType Type, XUnit Left, XUnit Top, XUnit Length,
    BordersRenderer Pen, BorderType PenType, double LeadingCorner, double TrailingCorner)
  {
    internal BorderStroke? Stroke => Pen.StrokeOf(PenType, Left, Top, Length);
  }

}
