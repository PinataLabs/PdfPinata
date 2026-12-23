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

using PinataLayout.DocumentObjectModel.Internals;
using PinataLayout.DocumentObjectModel.Visitors;

namespace PinataLayout.DocumentObjectModel;

/// <summary>
/// Represents the collection of HeaderFooter objects.
/// </summary>
public partial class HeadersFooters : DocumentObject, IVisitable
{
  /// <summary>
  /// Initializes a new instance of the HeadersFooters class.
  /// </summary>
  public HeadersFooters()
  {
  }

  /// <summary>
  /// Initializes a new instance of the HeadersFooters class with the specified parent.
  /// </summary>
  public HeadersFooters(DocumentObject parent) : base(parent) { }

  #region Methods
  /// <summary>
  /// Creates a deep copy of this object.
  /// </summary>
  public new HeadersFooters Clone()
  {
    return (HeadersFooters)DeepCopy();
  }

  /// <summary>
  /// Sets the value of the specified member.
  /// </summary>
  public override void SetValue(string name, object val)
  {
    base.SetValue(name, val);
    Assigned(val as HeaderFooter);
  }

  private static HeaderFooter Assigned(HeaderFooter value)
  {
    value?.isAssigned = true;
    return value;
  }
  #endregion

  #region Properties
  /// <summary>
  /// Returns true if this collection contains headers, false otherwise.
  /// </summary>
  public bool IsHeader
  {
    get
    {
      var sec = (Section)parent;
      return sec.headers == this;
    }
  }

  /// <summary>
  /// Returns true if this collection contains footers, false otherwise.
  /// </summary>
  public bool IsFooter => !IsHeader;

  /// <summary>
  /// Determines whether a particular header or footer exists: whether one was assigned, or was asked
  /// for and given something. Asking for one and leaving it empty does not make it exist.
  /// </summary>
  public bool HasHeaderFooter(HeaderFooterIndex index)
  {
    return !IsNull(index.ToString());
  }

  /// <summary>
  /// Gets or sets the even page HeaderFooter of the HeadersFooters object.
  /// </summary>
  public HeaderFooter EvenPage
  {
    get
    {
      evenPage ??= new HeaderFooter(this);

      return evenPage;
    }
    set
    {
      SetParent(value);
      evenPage = Assigned(value);
    }
  }
  [DV]
  internal HeaderFooter evenPage;

  /// <summary>
  /// Gets or sets the first page HeaderFooter of the HeadersFooters object.
  /// </summary>
  public HeaderFooter FirstPage
  {
    get
    {
      firstPage ??= new HeaderFooter(this);

      return firstPage;
    }
    set
    {
      SetParent(value);
      firstPage = Assigned(value);
    }
  }
  [DV]
  internal HeaderFooter firstPage;

  /// <summary>
  /// Gets or sets the primary HeaderFooter of the HeadersFooters object.
  /// </summary>
  public HeaderFooter Primary
  {
    get
    {
      primary ??= new HeaderFooter(this);

      return primary;
    }
    set
    {
      SetParent(value);
      primary = Assigned(value);
    }
  }
  [DV]
  internal HeaderFooter primary;
  #endregion

  #region Internal
  /// <summary>
  /// Converts HeadersFooters into DDL.
  /// </summary>
  internal override void Serialize(Serializer serializer)
  {
    var hasPrimary = HasHeaderFooter(HeaderFooterIndex.Primary);
    var hasEvenPage = HasHeaderFooter(HeaderFooterIndex.EvenPage);
    var hasFirstPage = HasHeaderFooter(HeaderFooterIndex.FirstPage);

    // \primary...
    if (hasPrimary)
      Primary.Serialize(serializer, "primary");

    // \even... 
    if (hasEvenPage)
      EvenPage.Serialize(serializer, "evenpage");

    // \firstpage...
    if (hasFirstPage)
      FirstPage.Serialize(serializer, "firstpage");
  }

  /// <summary>
  /// Allows the visitor object to visit the document object and it's child objects.
  /// </summary>
  void IVisitable.AcceptVisitor(DocumentObjectVisitor visitor, bool visitChildren)
  {
    visitor.VisitHeadersFooters(this);

    if (!visitChildren)
      return;

    if (IsVisitedHere(primary))
      // ReSharper disable once ConditionIsAlwaysTrueOrFalse
      ((IVisitable)primary).AcceptVisitor(visitor, visitChildren);
    if (IsVisitedHere(evenPage))
      // ReSharper disable once ConditionIsAlwaysTrueOrFalse
      ((IVisitable)evenPage).AcceptVisitor(visitor, visitChildren);
    if (IsVisitedHere(firstPage))
      // ReSharper disable once ConditionIsAlwaysTrueOrFalse
      ((IVisitable)firstPage).AcceptVisitor(visitor, visitChildren);
  }

  /// <summary>
  /// Whether the header or footer is this section's own. One taken over from the section before was
  /// visited there, and a second visit would find what its tables inherited and take it for their own.
  /// </summary>
  private bool IsVisitedHere(HeaderFooter headerFooter) =>
    headerFooter != null && headerFooter.Parent == this && !headerFooter.IsNull();

  #endregion
}
