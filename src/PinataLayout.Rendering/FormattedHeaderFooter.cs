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
using System.Collections;
using PinataLayout.DocumentObjectModel;
using PdfPinata.Drawing;

namespace PinataLayout.Rendering;

/// <summary>
/// Represents a formatted header or footer.
/// </summary>
internal class FormattedHeaderFooter : IAreaProvider
{
    internal FormattedHeaderFooter(HeaderFooter headerFooter, DocumentRenderer documentRenderer, FieldInfos fieldInfos)
    {
        _headerFooter = headerFooter;
        _fieldInfos = fieldInfos;
        _documentRenderer = documentRenderer;
    }

    internal void Format(XGraphics gfx)
    {
        _isFirstArea = true;
        _formatter = new TopDownFormatter(this, _documentRenderer, _headerFooter.Elements);
        _formatter.FormatOnAreas(gfx, false);
    }

    Area IAreaProvider.GetNextArea()
    {
        return _isFirstArea ? new Rectangle(ContentRect.X, ContentRect.Y, ContentRect.Width, double.MaxValue) : null;
    }

    Area IAreaProvider.ProbeNextArea()
    {
        return null;
    }

    FieldInfos IAreaProvider.AreaFieldInfos => _fieldInfos;

    void IAreaProvider.StoreRenderInfos(ArrayList renderInfos)
    {
        _renderInfos = renderInfos;
    }

    bool IAreaProvider.IsAreaBreakBefore(LayoutInfo layoutInfo)
    {
        return false;
    }


    internal RenderInfo[] GetRenderInfos()
    {
        // Empty rather than null, unlike FormattedTextFrame: DocumentRenderer walks the answer
        // without testing it.
        if (_renderInfos == null)
            return [];

        return RenderInfo.ToArray(_renderInfos);
    }

    internal Rectangle ContentRect { get; set; }

    /// <summary>
    /// The top and bottom of what this lays out in the flow, where it was formatted, or null
    /// where nothing is in the flow. A shape positioned on the page takes no room from the body,
    /// so it is left out.
    /// </summary>
    internal (XUnit Top, XUnit Bottom)? FlowExtent()
    {
        (XUnit Top, XUnit Bottom)? extent = null;
        foreach (var renderInfo in GetRenderInfos())
        {
            var layoutInfo = renderInfo.LayoutInfo;
            if (!TopDownFormatter.IsPlacedAfterPreviousElement(layoutInfo))
                continue;

            XUnit top = layoutInfo.ContentArea.Y;
            XUnit bottom = top + layoutInfo.ContentArea.Height;
            extent = extent is { } sofar
                ? (Math.Min(sofar.Top, top), Math.Max(sofar.Bottom, bottom))
                : (top, bottom);
        }

        return extent;
    }

    /// <summary>
    /// How far a footer comes down from where it was formatted to sit at the bottom of its area.
    /// </summary>
    /// <remarks>
    /// One distance for the whole of it: moving each element to the same place instead lays them
    /// all on top of one another.
    /// </remarks>
    internal XUnit OffsetToBottomOf(Rectangle footerArea)
    {
        var renderInfos = GetRenderInfos();
        var firstLayoutInfo = renderInfos[0].LayoutInfo;
        XUnit formattedTop = firstLayoutInfo.ContentArea.Y - firstLayoutInfo.MarginTop;
        XUnit renderedTop = footerArea.Y + footerArea.Height - RenderInfo.GetTotalHeight(renderInfos);
        return renderedTop - formattedTop;
    }

    bool IAreaProvider.PositionVertically(LayoutInfo layoutInfo)
    {
        IAreaProvider formattedDoc = _documentRenderer.FormattedDocument;
        return formattedDoc.PositionVertically(layoutInfo);
    }

    bool IAreaProvider.PositionHorizontally(LayoutInfo layoutInfo)
    {
        IAreaProvider formattedDoc = _documentRenderer.FormattedDocument;
        return formattedDoc.PositionHorizontally(layoutInfo);
    }

    private readonly HeaderFooter _headerFooter;
    private readonly FieldInfos _fieldInfos;
    private TopDownFormatter _formatter;
    private ArrayList _renderInfos;
    private bool _isFirstArea;
    private readonly DocumentRenderer _documentRenderer;
}
