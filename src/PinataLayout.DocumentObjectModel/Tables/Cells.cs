#region Copyright
//
// Authors:
//   Stefan Lange (mailto:Stefan.Lange@pdfsharp.com)
//   Klaus Potzesny (mailto:Klaus.Potzesny@pdfsharp.com)
//   David Stephensen (mailto:David.Stephensen@pdfsharp.com)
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

namespace PinataLayout.DocumentObjectModel.Tables;

/// <summary>
/// Represents the collection of all cells of a row.
/// </summary>
public partial class Cells : DocumentObjectCollection
{
  /// <summary>
  /// Initializes a new instance of the Cells class.
  /// </summary>
  public Cells()
  {
  }

  /// <summary>
  /// Initializes a new instance of the Cells class with the specified parent.
  /// </summary>
  internal Cells(DocumentObject parent) : base(parent) { }

  #region Methods
  /// <summary>
  /// Creates a deep copy of this object.
  /// </summary>
  public new Cells Clone()
  {
    return (Cells)base.DeepCopy();
  }
  #endregion

  #region Properties
  /// <summary>
  /// Gets the table the cells collection belongs to.
  /// </summary>
  public Table Table => Row?.Table;

  /// <summary>
  /// Gets the row the cells collection belongs to.
  /// </summary>
  public Row Row => Parent as Row;

  /// <summary>
  /// Gets a cell by its index. The first cell has the index 0.
  /// </summary>
  public new Cell this[int index]
  {
    get
    {
      if (index < 0 || (Table != null && index >= Table.Columns.Count))
        throw new ArgumentOutOfRangeException(nameof(index));

      Resize(index);
      return base[index] as Cell;
    }
  }
  #endregion

  /// <summary>
  /// Resizes this cells' list if necessary.
  /// </summary>
  private void Resize(int index)
  {
    for (var currentIndex = Count; currentIndex <= index; currentIndex++)
      Add(new Cell());
  }

  #region Internal
  /// <summary>
  /// Converts Cells into DDL.
  /// </summary>
  internal override void Serialize(Serializer serializer)
  {
    RefuseContentPastTheLastColumn();
    var cells = Math.Min(Count, Table?.Columns.Count ?? Count);
    for (var cell = 0; cell < cells; cell++)
      this[cell].Serialize(serializer);
  }

  /// <summary>
  /// Throws if a cell past the last column of the table holds content, which there is no column to
  /// draw in or to write.
  /// </summary>
  internal void RefuseContentPastTheLastColumn()
  {
    if (Table == null)
      return;

    var columns = Table.Columns.Count;
    for (var index = columns; index < Count; index++)
    {
      if (base[index] is Cell { elements.Count: > 0 })
        throw new InvalidOperationException(
          $"The row at index {Row.Index} has {Count} cells, but the table has {columns} columns, and the cell at " +
          $"index {index} holds content. Add the missing columns with Columns.Add, or remove the cells past the last column.");
    }
  }

  #endregion
}
