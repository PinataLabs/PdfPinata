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
using PinataLayout.DocumentObjectModel.Internals;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.DocumentObjectModel.Shapes.Charts;

namespace PinataLayout.DocumentObjectModel.Visitors;

/// <summary>
/// Walks a document and flattens the formatting it finds: every value a document object leaves
/// unset is filled in from the style or parent object it would have inherited it from, so that
/// what comes out the other side can be rendered without consulting anything above it.
/// </summary>
/// <remarks>
/// The <c>Flatten…</c> methods below all take the object being flattened and the reference it
/// inherits from, and copy across only the values that are still null. A few are empty: they mark
/// a place where a type has nothing to inherit today but is visited alongside those that do.
/// </remarks>
public abstract class VisitorBase : DocumentObjectVisitor
{
    /// <summary>
    /// Initializes a new instance of the <see cref="VisitorBase"/> class.
    /// </summary>
    public VisitorBase()
    {
    }

    /// <summary>
    /// Visits a document object, and through it everything below it. Objects that cannot be
    /// visited are ignored.
    /// </summary>
    public override void Visit(DocumentObject documentObject)
    {
        (documentObject as IVisitable)?.AcceptVisitor(this, true);
    }

    /// <summary>
    /// Fills in every simple-valued [DV] member of <paramref name="target"/> left unset from
    /// <paramref name="reference"/> - the rule behind every Flatten* method in this class: if mine is
    /// null, take the reference's. Both must be the same DOM type, or a member the one declares and
    /// the other does not would silently fail to flatten.
    /// </summary>
    /// <remarks>
    /// Not used for a member whose copy needs more than that: a shared object needing its own clone
    /// and a reparented copy, a border needing per-side logic, and so on - those stay hand-written
    /// below, and are exactly the cases this rule does not cover. A member is read through
    /// <see cref="GV.ReadOnly"/> rather than <see cref="GV.GetNull"/>, because a Leaf member's boxed
    /// default is not null and would overwrite an unset target with it; skipping the copy whenever
    /// the reference is itself unset gets the same "left alone" result without ever reading that
    /// default at all.
    /// </remarks>
    protected internal static void FlattenSimpleValues(DocumentObject target, DocumentObject reference)
    {
        foreach (var vd in target.Meta.ValueDescriptors)
        {
            if (vd.IsSimpleValue && vd.IsNull(target) && !vd.IsNull(reference))
                vd.SetValue(target, vd.GetValue(reference, GV.ReadOnly));
        }
    }

    /// <summary>Fills in every paragraph format value left unset from <paramref name="refFormat"/>.</summary>
    protected void FlattenParagraphFormat(ParagraphFormat format, ParagraphFormat refFormat)
    {
        FlattenAllButTabStops(format, refFormat);

        if (NullIfEmpty(refFormat.tabStops) != null)
            FlattenTabStops(format.TabStops, refFormat.tabStops);
    }

    private void FlattenAllButTabStops(ParagraphFormat format, ParagraphFormat refFormat)
    {
        FlattenSimpleValues(format, refFormat);
        FlattenParagraphFont(format, refFormat);
        FlattenParagraphShading(format, refFormat);

        // Copied rather than shared, as the font and the shading above are: a format is flattened
        // more than once, and the second pass would otherwise write what it inherits back into the
        // format it inherited the borders from.
        format.borders = MergedBorders(NullIfEmpty(format.borders), refFormat.borders, format);

        if (refFormat.listInfo != null)
            FlattenListInfo(format.ListInfo, refFormat.listInfo);
    }

    /// <summary>
    /// Gives a paragraph format a copy of the font it inherits when it has none of its own, and
    /// otherwise fills in its font's unset values.
    /// </summary>
    private void FlattenParagraphFont(ParagraphFormat format, ParagraphFormat refFormat)
    {
        if (refFormat.font == null)
            return;

        format.font = AdoptOrFlattenFont(format.font, refFormat.font, format);
    }

    /// <summary>
    /// Gives a paragraph format a copy of the shading it inherits when it has none of its own, and
    /// otherwise fills in its shading's unset values.
    /// </summary>
    private void FlattenParagraphShading(ParagraphFormat format, ParagraphFormat refFormat)
    {
        if (NullIfEmpty(refFormat.shading) == null)
            return;

        if (NullIfEmpty(format.shading) == null)
        {
            format.shading = refFormat.shading.Clone();
            format.shading.parent = format;
        }
        else
        {
            FlattenShading(format.shading, refFormat.shading);
        }
    }

    /// <summary>
    /// An object's own paragraph format with every value left unset filled in from
    /// <paramref name="inherited"/>, or, when it has none of its own, a copy of that format
    /// belonging to <paramref name="owner"/>.
    /// </summary>
    /// <remarks>
    /// The copy is what keeps the object from sharing the format it inherits: filling in its
    /// values later must not reach back into a style or a parent.
    /// </remarks>
    private protected ParagraphFormat AdoptOrFlatten(ParagraphFormat own, ParagraphFormat inherited, DocumentObject owner)
    {
        if (own != null)
        {
            FlattenParagraphFormat(own, inherited);
            return own;
        }

        var format = inherited.Clone();
        format.parent = owner;
        return format;
    }

    /// <summary>
    /// An object's own font with every value left unset filled in from <paramref name="inherited"/>,
    /// or, when it has none of its own, a copy of that font belonging to <paramref name="owner"/>.
    /// An object that has a font and inherits none keeps its own as it is.
    /// </summary>
    private protected Font AdoptOrFlattenFont(Font own, Font inherited, DocumentObject owner)
    {
        if (own != null)
        {
            if (inherited != null)
                FlattenFont(own, inherited);
            return own;
        }

        var font = inherited.Clone();
        font.parent = owner;
        return font;
    }

    /// <summary>
    /// Gives formatted text the font of the style it names, or of the InvalidStyleName style when
    /// it names one that does not exist. Formatted text naming no style is left alone.
    /// </summary>
    private protected void FlattenStyleFont(FormattedText formattedText)
    {
        var styles = formattedText.Document.styles;
        var styleName = formattedText.style ?? "";

        var style = styles[styleName] ?? (styleName != "" ? styles["InvalidStyleName"] : null);
        if (style?.paragraphFormat?.font == null)
            return;

        formattedText.font = AdoptOrFlattenFont(formattedText.font, style.paragraphFormat.font, formattedText);
    }

    /// <summary>Gives a hyperlink the font of the Hyperlink style.</summary>
    private protected void FlattenStyleFont(Hyperlink hyperlink)
    {
        var styleFont = hyperlink.Document.Styles["Hyperlink"].Font;
        hyperlink.font = AdoptOrFlattenFont(hyperlink.font, styleFont, hyperlink);
    }

#pragma warning disable CA1822 // Protected on an unsealed public visitor: making it static would change the public API.
    /// <summary>Fills in every list value left unset from <paramref name="refListInfo"/>.</summary>
    protected void FlattenListInfo(ListInfo listInfo, ListInfo refListInfo) =>
        FlattenSimpleValues(listInfo, refListInfo);

    /// <summary>Fills in every font value left unset from <paramref name="refFont"/>.</summary>
    protected void FlattenFont(Font font, Font refFont) =>
        FlattenSimpleValues(font, refFont);

    /// <summary>Fills in every shading value left unset from <paramref name="refShading"/>.</summary>
    protected void FlattenShading(Shading shading, Shading refShading) =>
        FlattenSimpleValues(shading, refShading);
#pragma warning restore CA1822

#pragma warning disable CA1822 // Protected on an unsealed public visitor: making it static would change the public API.
    /// <summary>
    /// Returns a border with every value left unset filled in from the <see cref="Borders"/> collection
    /// holding it, creating the border first if there is none.
    /// </summary>
    protected Border FlattenedBorderFromBorders(Border border, Borders parentBorders)
    {
        border ??= new Border(parentBorders);

        border.visible ??= parentBorders.visible;

        border.style ??= parentBorders.style;

        if (border.width.IsNull)
            border.width = parentBorders.width;

        if (border.color.IsNull)
            border.color = parentBorders.color;

        return border;
    }

    /// <summary>
    /// Gives an object its own copy of the borders it inherits from the object that contains it.
    /// Handing out the container's own instance instead would leave every cell of a row, and every
    /// row of a table, holding one Borders object between them, so the next thing flattened onto
    /// any one of them would appear on all of them.
    /// </summary>
    protected Borders InheritedBorders(Borders refBorders, DocumentObject owner)
    {
        if (refBorders == null)
            return null;

        var borders = refBorders.Clone();
        borders.parent = owner;
        return borders;
    }

    /// <summary>
    /// Gives an object its own copy of the shading it inherits from the object that contains it,
    /// for the same reason <see cref="InheritedBorders"/> does so for borders.
    /// </summary>
    protected Shading InheritedShading(Shading refShading, DocumentObject owner)
    {
        if (refShading == null)
            return null;

        var shading = refShading.Clone();
        shading.parent = owner;
        return shading;
    }
#pragma warning restore CA1822

    /// <summary>
    /// The object, or null where it sets nothing, as when it was only read. Filling in an empty one
    /// is not the same as copying the inherited one, which alone brings what was cleared.
    /// </summary>
    private static T NullIfEmpty<T>(T value) where T : DocumentObject => value?.IsNull() == true ? null : value;

    /// <summary>
    /// Reading a side creates an empty <see cref="Border"/>, which counts as no border at all.
    /// </summary>
    private static bool IsSetOrCleared(Border border) => border?.IsNull() == false;

    /// <summary>Fills in every border value left unset from <paramref name="refBorders"/>.</summary>
    protected void FlattenBorders(Borders borders, Borders refBorders)
    {
        borders.diagonalUp = MergedDiagonal(borders.diagonalUp, borders, refBorders.diagonalUp, refBorders);
        borders.diagonalDown = MergedDiagonal(borders.diagonalDown, borders, refBorders.diagonalDown, refBorders);

        // Asked before the borders take what they inherit, which says nothing of what they set.
        var setsEverySide = borders.visible != null || borders.style != null || !borders.width.IsNull || !borders.color.IsNull;
        FlattenSimpleValues(borders, refBorders);

        borders.left = MergedSide(borders.left, borders, refBorders.left, setsEverySide);
        borders.right = MergedSide(borders.right, borders, refBorders.right, setsEverySide);
        borders.top = MergedSide(borders.top, borders, refBorders.top, setsEverySide);
        borders.bottom = MergedSide(borders.bottom, borders, refBorders.bottom, setsEverySide);
    }

    /// <summary>
    /// A side with every value left unset filled in from the inherited one, and then from what the
    /// borders say of every side. An inherited side that is only cleared is handed down as it is, to
    /// borders that say nothing of that side or of every side.
    /// </summary>
    private Border MergedSide(Border own, Borders borders, Border inherited, bool setsEverySide)
    {
        if (!IsSetOrCleared(inherited) || own is { holdsClear: true, IsOnlyCleared: true })
            return own;

        own ??= new Border(borders);
        if (inherited.IsOnlyCleared && (own.IsOnlyCleared || (own.IsNull() && !setsEverySide)))
        {
            own.fClear = own.holdsClear = true;
            return own;
        }

        FlattenBorder(own, inherited);
        return FlattenedBorderFromBorders(own, borders);
    }

    /// <summary>
    /// A diagonal with every value left unset filled in from the inherited one, and from nothing else:
    /// what the borders say of every side is not meant for it. One that is cleared, or belongs to
    /// borders that are cleared or hidden, inherits nothing.
    /// </summary>
    /// <remarks>
    /// This goes before the borders take their own unset values, or a cell would be hidden by a
    /// <see cref="Borders.Visible"/> it inherits together with the diagonal, which does not hide the
    /// diagonal of the object that sets both.
    /// </remarks>
    private static Border MergedDiagonal(Border own, Borders borders, Border inherited, Borders refBorders)
    {
        var isSet = IsSetOrCleared(own);
        if (own?.fClear == true || borders.BordersCleared || (!isSet && borders.visible == false))
            return own;

        var isCleared = refBorders.BordersCleared || inherited?.fClear == true;
        if (!isCleared && !IsSetOrCleared(inherited))
            return own;

        own ??= new Border(borders);
        if (!isCleared)
            FlattenSimpleValues(own, inherited);
        // Passed down, so that what is inherited from next does not bring the diagonal back. The
        // values a cleared diagonal still holds are not, and one set here is not cleared by it.
        else if (!isSet)
            own.fClear = true;
        return own;
    }

#pragma warning disable CA1822 // Protected on an unsealed public visitor: making it static would change the public API.
    /// <summary>Fills in every value of a single border left unset from <paramref name="refBorder"/>.</summary>
    protected void FlattenBorder(Border border, Border refBorder) =>
        FlattenSimpleValues(border, refBorder);

    /// <summary>
    /// Takes on the inherited tab stops when none have been set here, and drops any marked for removal.
    /// </summary>
    protected void FlattenTabStops(TabStops tabStops, TabStops refTabStops)
    {
        if (!tabStops.fClearAll)
            InheritTabStops(tabStops, refTabStops);

        DropCancelledTabStops(tabStops);

        // The TabStopCollection is complete as it is now.
        // Therefore, it must not inherit anything, i.e.:
        tabStops.fClearAll = true;
    }

    /// <summary>
    /// Takes out the tab stops that only block an inherited one, which the layout would set text to.
    /// </summary>
    private static void DropCancelledTabStops(TabStops tabStops)
    {
        for (var i = tabStops.Count - 1; i >= 0; i--)
        {
            if (!tabStops[i].AddTab)
                tabStops.RemoveObjectAt(i);
        }
    }

    /// <summary>
    /// Takes on the tab stops of an object that is not the last one inherited from. The collection is
    /// left open for more, so the stops cancelled there go along to block those still to come.
    /// </summary>
    private static void PassOnTabStops(TabStops tabStops, TabStops refTabStops)
    {
        if (tabStops.fClearAll)
            return;

        foreach (TabStop refTabStop in refTabStops)
        {
            if (!tabStops.TabStopExists(refTabStop.Position))
                tabStops.AddTabStop(refTabStop.Clone());
        }

        tabStops.fClearAll = refTabStops.fClearAll;
    }

    /// <summary>
    /// Adds each inherited tab stop that is to be added and is at a position not yet taken.
    /// </summary>
    private static void InheritTabStops(TabStops tabStops, TabStops refTabStops)
    {
        foreach (TabStop refTabStop in refTabStops)
        {
            if (tabStops.GetTabStopAt(refTabStop.Position) == null && refTabStop.AddTab)
                tabStops.AddTabStop(refTabStop.Position, refTabStop.Alignment, refTabStop.Leader);
        }
    }

    /// <summary>Fills in every page setup value left unset from <paramref name="refPageSetup"/>.</summary>
    protected void FlattenPageSetup(PageSetup pageSetup, PageSetup refPageSetup)
    {
        FlattenPageSize(pageSetup, refPageSetup);

        pageSetup.sectionStart ??= refPageSetup.sectionStart;
        pageSetup.orientation ??= refPageSetup.orientation;
        FlattenMargins(pageSetup, refPageSetup);
        pageSetup.oddAndEvenPagesHeaderFooter ??= refPageSetup.oddAndEvenPagesHeaderFooter;
        pageSetup.differentFirstPageHeaderFooter ??= refPageSetup.differentFirstPageHeaderFooter;
        pageSetup.mirrorMargins ??= refPageSetup.mirrorMargins;
        pageSetup.horizontalPageBreak ??= refPageSetup.horizontalPageBreak;
    }

    /// <summary>
    /// Fills in the page width and height, whichever of them is unset: from the page's own format
    /// when it names one, and otherwise from <paramref name="refPageSetup"/>, which then also gives
    /// the format when both lengths are unset.
    /// </summary>
    private static void FlattenPageSize(PageSetup pageSetup, PageSetup refPageSetup)
    {
        if (pageSetup.pageWidth.IsNull && pageSetup.pageHeight.IsNull)
        {
            (pageSetup.pageWidth, pageSetup.pageHeight) = FormatOrInheritedPageSize(pageSetup, refPageSetup);
            // A page naming no format of its own takes the inherited one along with its lengths.
            pageSetup.pageFormat ??= refPageSetup.pageFormat;
        }
        // Otherwise fill in the one that is missing. The two arms used to fill in the other one: a
        // section given a height and no width had its height overwritten and its width left unset,
        // so the page came out no width at all - and the length the caller did set was the one
        // that was thrown away.
        else if (pageSetup.pageWidth.IsNull)
        {
            pageSetup.pageWidth = FormatOrInheritedPageSize(pageSetup, refPageSetup).Width;
        }
        else if (pageSetup.pageHeight.IsNull)
        {
            pageSetup.pageHeight = FormatOrInheritedPageSize(pageSetup, refPageSetup).Height;
        }
    }

    /// <summary>
    /// The page size of the page's own format when it names one, and otherwise the inherited
    /// page's lengths.
    /// </summary>
    private static (Unit Width, Unit Height) FormatOrInheritedPageSize(PageSetup pageSetup, PageSetup refPageSetup)
    {
        if (pageSetup.pageFormat == null)
            return (refPageSetup.pageWidth, refPageSetup.pageHeight);

        PageSetup.GetPageSize(pageSetup.PageFormat, out var width, out var height);
        return (width, height);
    }

    /// <summary>
    /// Fills in each margin and the header and footer distances that are unset.
    /// </summary>
    private static void FlattenMargins(PageSetup pageSetup, PageSetup refPageSetup)
    {
        pageSetup.topMargin = SetOrInherited(pageSetup.topMargin, refPageSetup.topMargin);
        pageSetup.bottomMargin = SetOrInherited(pageSetup.bottomMargin, refPageSetup.bottomMargin);
        pageSetup.leftMargin = SetOrInherited(pageSetup.leftMargin, refPageSetup.leftMargin);
        pageSetup.rightMargin = SetOrInherited(pageSetup.rightMargin, refPageSetup.rightMargin);
        pageSetup.headerDistance = SetOrInherited(pageSetup.headerDistance, refPageSetup.headerDistance);
        pageSetup.footerDistance = SetOrInherited(pageSetup.footerDistance, refPageSetup.footerDistance);
    }

    private static Unit SetOrInherited(Unit own, Unit inherited) => own.IsNull ? inherited : own;

    /// <summary>
    /// Flattens a header or footer. Empty: a header or footer inherits nothing of its own, its
    /// paragraphs being flattened against their styles like any others.
    /// </summary>
    protected void FlattenHeaderFooter(HeaderFooter headerFooter, bool isHeader)
    {
    }

    /// <summary>Flattens a fill format. Empty: a fill format has nothing to inherit.</summary>
    protected void FlattenFillFormat(FillFormat fillFormat)
    {
    }

    /// <summary>Fills in the line width when it is unset and <paramref name="refLineFormat"/> has one.</summary>
    protected void FlattenLineFormat(LineFormat lineFormat, LineFormat refLineFormat)
    {
        if (refLineFormat == null)
            return;

        if (lineFormat.width.IsNull)
            lineFormat.width = refLineFormat.width;
    }
#pragma warning restore CA1822

    /// <summary>
    /// Flattens a chart axis: the widths of its gridlines and its line, and the fonts of its title
    /// and its tick labels.
    /// </summary>
    /// <remarks>
    /// Its tick marks, tick spacing and scales are not flattened, because nothing above an axis has
    /// a value for them to inherit: left unset, <c>AxisMapper</c> leaves them unset too and the chart
    /// renderers choose - an outside tick mark, and a scale worked out from the data.
    /// </remarks>
    protected void FlattenAxis(Axis axis)
    {
        if (axis == null)
            return;

        var refLineFormat = new LineFormat { width = 0.15 };
        if ((axis.hasMajorGridlines ?? false) && axis.majorGridlines != null)
            FlattenLineFormat(axis.majorGridlines.lineFormat, refLineFormat);
        if ((axis.hasMinorGridlines ?? false) && axis.minorGridlines != null)
            FlattenLineFormat(axis.minorGridlines.lineFormat, refLineFormat);

        refLineFormat.width = 0.4;
        if (axis.lineFormat != null)
            FlattenLineFormat(axis.lineFormat, refLineFormat);

        var chart = axis.Parent as Chart;
        if (axis.title?.font != null)
            FlattenChartFont(axis.title.font, axis.title.style, chart);
        if (axis.tickLabels?.font != null)
            FlattenChartFont(axis.tickLabels.font, axis.tickLabels.style, chart);
    }

    /// <summary>
    /// Fills in a chart element's own font from the style it names or, naming none, from the
    /// chart's. Without it, a title given both a style and a font of its own reached the renderer
    /// as two fonts, and the second, mapped over the first, answered <c>false</c> for every bold
    /// and italic it had not set.
    /// </summary>
    private void FlattenChartFont(Font font, string styleName, Chart chart)
    {
        var refFont = !string.IsNullOrEmpty(styleName) && font.Document?.Styles[styleName] is { } style
            ? style.Font
            : chart?.format?.font;
        if (refFont != null)
            FlattenFont(font, refFont);
    }

#pragma warning disable CA1822 // Protected on an unsealed public visitor: making it static would change the public API.
    /// <summary>Flattens a plot area. Empty: a plot area has nothing to inherit.</summary>
    protected void FlattenPlotArea(PlotArea plotArea)
    {
    }

    /// <summary>Flattens a data label. Empty: a data label has nothing to inherit.</summary>
    protected void FlattenDataLabel(DataLabel dataLabel)
    {
    }
#pragma warning restore CA1822


    #region Chart

    internal override void VisitChart(Chart chart)
    {
        var document = chart.Document;
        chart.style ??= Style.DefaultParagraphName;
        var style = document.Styles[chart.style ?? ""] ?? document.Styles["InvalidStyleName"];
        chart.format = AdoptOrFlatten(chart.format, ParagraphFormatFromStyle(style), chart);


        FlattenLineFormat(chart.lineFormat, null);
        FlattenFillFormat(chart.fillFormat);

        FlattenAxis(chart.xAxis);
        FlattenAxis(chart.yAxis);
        FlattenAxis(chart.zAxis);

        FlattenPlotArea(chart.plotArea);

        FlattenDataLabel(chart.dataLabel);
    }

    #endregion

    #region Document

    internal override void VisitDocument(Document document)
    {
    }

    internal override void VisitDocumentElements(DocumentElements elements)
    {
    }

    #endregion

    #region Format

    internal override void VisitStyle(Style style)
    {
        var baseStyle = style.GetBaseStyle();
        if (baseStyle is not { paragraphFormat: not null })
            return;

        if (style.paragraphFormat == null)
            style.paragraphFormat = baseStyle.paragraphFormat;
        else
            FlattenParagraphFormat(style.paragraphFormat, baseStyle.paragraphFormat);
    }

    internal override void VisitStyles(Styles styles)
    {
    }

    #endregion

    #region Paragraph

    internal override void VisitFootnote(Footnote footnote)
    {
        var document = footnote.Document;

        ParagraphFormat format;

        var style = document.styles[footnote.style ?? ""];
        if (style != null)
        {
            format = ParagraphFormatFromStyle(style);
        }
        else
        {
            footnote.Style = "Footnote";
            format = ParagraphFormatFromStyle(document.styles[footnote.Style]);
        }

        footnote.format = AdoptOrFlatten(footnote.format, format, footnote);
    }

    internal override void VisitParagraph(Paragraph paragraph)
    {
        var document = paragraph.Document;

        var currentElementHolder = GetDocumentElementHolder(paragraph);
        var style = document.styles[paragraph.style ?? ""];
        var format = style != null
            ? ParagraphFormatFromStyle(style)
            : ParagraphFormatFromHolder(paragraph, currentElementHolder, document);

        paragraph.format = AdoptOrFlatten(paragraph.format, format, paragraph);

        // Where nothing it inherits from has tab stops, the cancelled ones are still there.
        if (paragraph.format.tabStops != null)
            DropCancelledTabStops(paragraph.format.tabStops);
    }

    /// <summary>
    /// The format a paragraph naming no existing style inherits from what holds it, giving the
    /// paragraph the style that goes with that format.
    /// </summary>
    private ParagraphFormat ParagraphFormatFromHolder(Paragraph paragraph, DocumentObject currentElementHolder, Document document)
    {
        switch (currentElementHolder)
        {
            case Cell cell:
                paragraph.style = cell.style;
                return cell.format;

            case HeaderFooter currHeaderFooter:
                return HeaderFooterParagraphFormat(paragraph, currHeaderFooter, document);

            case Footnote:
                paragraph.Style = "Footnote";
                return ParagraphFormatFromStyle(document.styles["Footnote"]);

            case TextArea textArea:
                paragraph.style = textArea.style;
                return textArea.format;

            default:
                paragraph.Style = (paragraph.style ?? "") != "" ? "InvalidStyleName" : "Normal";
                return ParagraphFormatFromStyle(document.styles[paragraph.Style]);
        }
    }

    /// <summary>
    /// Gives a paragraph in a header or footer the Header or Footer style, fills in its own format
    /// from the header's or footer's, and returns the style's format.
    /// </summary>
    private ParagraphFormat HeaderFooterParagraphFormat(Paragraph paragraph, HeaderFooter headerFooter, Document document)
    {
        var styleName = headerFooter.IsHeader ? "Header" : "Footer";
        paragraph.Style = styleName;
        var format = ParagraphFormatFromStyle(document.styles[styleName]);

        if (headerFooter.format != null)
            FlattenParagraphFormat(paragraph.Format, headerFooter.format);

        return format;
    }

    #endregion

    #region Section

    internal override void VisitHeaderFooter(HeaderFooter headerFooter)
    {
        var document = headerFooter.Document;
        string styleString;
        if (headerFooter.IsHeader)
            styleString = "Header";
        else
            styleString = "Footer";

        ParagraphFormat format;
        var style = document.styles[headerFooter.style ?? ""];
        if (style != null)
        {
            format = ParagraphFormatFromStyle(style);
        }
        else
        {
            format = ParagraphFormatFromStyle(document.styles[styleString]);
            headerFooter.Style = styleString;
        }

        headerFooter.format = AdoptOrFlatten(headerFooter.format, format, headerFooter);
    }

    internal override void VisitHeadersFooters(HeadersFooters headersFooters)
    {
    }

    internal override void VisitSection(Section section)
    {
        var prevSec = section.PreviousSection();
        var prevPageSetup = PageSetup.DefaultPageSetup;
        if (prevSec != null)
        {
            prevPageSetup = prevSec.pageSetup;
            // The previous section's collection is asked for only when something is taken from it:
            // asking creates one, empty, on a section that had none.
            InheritHeadersFooters(section.Headers, () => prevSec.Headers);
            InheritHeadersFooters(section.Footers, () => prevSec.Footers);
        }

        if (section.pageSetup == null)
            section.pageSetup = prevPageSetup;
        else
            FlattenPageSetup(section.pageSetup, prevPageSetup);
    }

    /// <summary>
    /// Takes on each of the previous section's headers, or footers, that this section does not set.
    /// </summary>
    private static void InheritHeadersFooters(HeadersFooters headersFooters, Func<HeadersFooters> previous)
    {
        if (!headersFooters.HasHeaderFooter(HeaderFooterIndex.Primary))
            headersFooters.primary = previous().primary;
        if (!headersFooters.HasHeaderFooter(HeaderFooterIndex.EvenPage))
            headersFooters.evenPage = previous().evenPage;
        if (!headersFooters.HasHeaderFooter(HeaderFooterIndex.FirstPage))
            headersFooters.firstPage = previous().firstPage;
    }

    internal override void VisitSections(Sections sections)
    {
    }

    #endregion

    #region Shape

    internal override void VisitTextFrame(TextFrame textFrame)
    {
        if (textFrame.height.IsNull)
            textFrame.height = Unit.FromInch(1);
        if (textFrame.width.IsNull)
            textFrame.width = Unit.FromInch(1);
    }

    #endregion

    #region Table

    internal override void VisitCell(Cell cell)
    {
        // format, shading and borders are already processed.
    }

    internal override void VisitColumns(Columns columns)
    {
        foreach (Column col in columns)
        {
            if (col.width.IsNull)
                col.width = columns.width;

            if (col.width.IsNull)
                col.width = "2.5cm";
        }
    }

    internal override void VisitRow(Row row)
    {
        foreach (Cell cell in row.Cells)
        {
            cell.verticalAlignment ??= row.verticalAlignment;
        }
    }

    internal override void VisitRows(Rows rows)
    {
        foreach (Row row in rows)
        {
            if (row.height.IsNull)
                row.height = rows.height;
            row.heightRule ??= rows.heightRule;
            row.verticalAlignment ??= rows.verticalAlignment;
        }
    }

    /// <summary>
    /// Returns a paragraph format object initialized by the given style.
    /// It differs from style.ParagraphFormat if style is a character style.
    /// </summary>
    private ParagraphFormat ParagraphFormatFromStyle(Style style)
    {
        if (style.Type == StyleType.Character)
        {
            var doc = style.Document;
            // Made on first use, so a style that sets nothing has none.
            var format = style.paragraphFormat?.Clone() ?? new ParagraphFormat();
            FlattenParagraphFormat(format, doc.Styles.Normal.ParagraphFormat);
            return format;
        }
        return style.paragraphFormat;
    }

    internal override void VisitTable(Table table)
    {
        var document = table.Document;

        foreach (Row row in table.Rows)
            row.Cells.RefuseContentPastTheLastColumn();

        if (table.leftPadding.IsNull)
            table.leftPadding = Unit.FromMillimeter(1.2);
        if (table.rightPadding.IsNull)
            table.rightPadding = Unit.FromMillimeter(1.2);

        if (!TryStyledFormat(document, table.style, out var format))
        {
            table.Style = "Normal";
            format = document.styles.Normal.paragraphFormat;
        }

        table.format = OwnFormat(table.format, format, table, null);

        DropEmptyBorders(table);
        HoldClearedSides(table);
        GiveFarCellsTheMergedCellsBorders(table);

        var columns = table.Columns.Count;
        for (var idxclm = 0; idxclm < columns; idxclm++)
            FlattenColumn(table, table.Columns[idxclm]);

        var rows = table.Rows.Count;
        for (var idxrow = 0; idxrow < rows; idxrow++)
            FlattenRow(table, table.Rows[idxrow]);
    }

    /// <summary>Takes away the borders of each column, row and cell that set nothing.</summary>
    /// <remarks>
    /// This goes before the far cells are given anything. The far cell of a merged cell whose side is
    /// only cleared is given empty borders, and those are to be filled in.
    /// </remarks>
    private static void DropEmptyBorders(Table table)
    {
        foreach (Column column in table.Columns)
            column.borders = NullIfEmpty(column.borders);

        foreach (Row row in table.Rows)
        {
            row.borders = NullIfEmpty(row.borders);
            foreach (Cell cell in row.Cells)
                cell.borders = NullIfEmpty(cell.borders);
        }
    }

    /// <summary>
    /// Has a side that a row or a column clears stay cleared in its cells, whatever the table or the
    /// other of the two sets for that side.
    /// </summary>
    private static void HoldClearedSides(Table table)
    {
        foreach (Column column in table.Columns)
        {
            HoldClearedSides(column.borders);
            HoldClearedSides(column.format?.borders);
        }

        foreach (Row row in table.Rows)
        {
            HoldClearedSides(row.borders);
            HoldClearedSides(row.format?.borders);
        }
    }

    private static void HoldClearedSides(Borders borders)
    {
        if (borders == null)
            return;

        foreach (var side in new[] { borders.left, borders.right, borders.top, borders.bottom })
        {
            if (side is { IsOnlyCleared: true })
                side.holdsClear = true;
        }
    }

    /// <summary>
    /// A cell merged right or down is drawn to the far side of the last cell it covers, with that
    /// cell's right or bottom border. Each setting the far cell leaves unset is filled from the
    /// merged cell's own border, and then, where the far cell sets something on that side, from what
    /// it says of every side and what the merged cell does.
    /// </summary>
    /// <remarks>
    /// This goes before anything is inherited, while the far cell's borders still hold only what it
    /// sets itself: what it inherits does not come before the merged cell's own borders.
    /// </remarks>
    private void GiveFarCellsTheMergedCellsBorders(Table table)
    {
        for (var idxrow = 0; idxrow < table.Rows.Count; idxrow++)
        {
            for (var idxclm = 0; idxclm < table.Columns.Count; idxclm++)
            {
                var cell = table[idxrow, idxclm];
                if (cell.mergeRight > 0)
                    GiveFarCellTheSide(cell, table[idxrow, cell.MergedRightColumnIndex], borders => borders.right, borders => borders.Right);
                if (cell.mergeDown > 0)
                    GiveFarCellTheSide(cell, table[cell.MergedBottomRowIndex, idxclm], borders => borders.bottom, borders => borders.Bottom);
            }
        }
    }

    /// <param name="cell">The merged cell.</param>
    /// <param name="farCell">The last cell it covers, which is itself where the merge reaches past the table.</param>
    /// <param name="sideOf">The side, or null where there is none.</param>
    /// <param name="madeSideOf">The side, made where there is none.</param>
    private void GiveFarCellTheSide(Cell cell, Cell farCell, Func<Borders, Border> sideOf, Func<Borders, Border> madeSideOf)
    {
        if (farCell == cell)
            return;

        // Read before the merged cell's side is copied, which may make one.
        var farSide = farCell.borders == null ? null : sideOf(farCell.borders);
        if (farSide != null && (farSide.IsNull() || farSide.IsOnlyCleared))
            farSide = null;

        if (cell.borders != null && sideOf(cell.borders) is { } side && !side.IsNull())
            FlattenBorder(madeSideOf(farCell.borders ??= new Borders(farCell)), side);

        // A hidden side is left alone: given a width, it would no longer remove the line it shares with
        // the cell beyond it.
        if (farSide == null || farSide.visible == false)
            return;

        FillFromEverySide(farSide, farCell.borders);
        if (cell.borders != null)
            FillFromEverySide(farSide, cell.borders);
    }

    private static void FillFromEverySide(Border side, Borders borders)
    {
        // Not Visible, which hides only the sides that set nothing.
        side.style ??= borders.style;
        if (side.width.IsNull)
            side.width = borders.width;
        if (side.color.IsNull)
            side.color = borders.color;
    }

    private void FlattenColumn(Table table, Column column)
    {
        if (!TryStyledFormat(table.Document, column.style, out var colFormat))
        {
            column.style = table.style;
            colFormat = table.Format;
        }

        column.format = OwnFormat(column.format, colFormat, column, table.format.shading);

        if (column.leftPadding.IsNull)
            column.leftPadding = table.leftPadding;
        if (column.rightPadding.IsNull)
            column.rightPadding = table.rightPadding;

        column.shading = MergedShading(column.shading, table.shading, column);
        column.borders = MergedBorders(column.borders, table.borders, column);
    }

    private void FlattenRow(Table table, Row row)
    {
        var rowHasStyle = TryStyledFormat(table.Document, row.style, out var rowFormat);
        if (!rowHasStyle)
        {
            row.style = table.style;
            rowFormat = table.Format;
        }

        // The cells go first: they take the row's shading and borders as the row itself states them,
        // before the row has inherited the table's.
        var columns = table.Columns.Count;
        for (var idxclm = 0; idxclm < columns; idxclm++)
            FlattenCell(table, row, rowHasStyle, rowFormat, table.Columns[idxclm], row[idxclm]);

        row.format = OwnFormat(row.format, rowFormat, row, table.format.shading);

        if (row.topPadding.IsNull)
            row.topPadding = table.topPadding;
        if (row.bottomPadding.IsNull)
            row.bottomPadding = table.bottomPadding;

        row.shading = MergedShading(row.shading, table.shading, row);
        row.borders = MergedBorders(row.borders, table.borders, row);
    }

    private void FlattenCell(Table table, Row row, bool rowHasStyle, ParagraphFormat rowFormat, Column column, Cell cell)
    {
        if (TryStyledFormat(table.Document, cell.style, out var cellFormat))
        {
            cell.format = AdoptOrFlatten(cell.format, cellFormat, cell);
        }
        else
        {
            FlattenUnstyledCellFormat(row, rowHasStyle, rowFormat, column, cell);
        }

        cell.format.shading = NullIfEmpty(cell.format.shading) ?? table.format.shading;

        // Each cell takes a copy of what it inherits rather than the row's or the column's own
        // object: the column is flattened onto the cell straight after the row is, and writing
        // that into the row's borders would give it to every other cell of the row as well.
        cell.shading = MergedShading(cell.shading, row.shading, cell);
        cell.shading = MergedShading(cell.shading, column.shading, cell);
        cell.borders = MergedBorders(cell.borders, row.borders, cell);
        cell.borders = MergedBorders(cell.borders, column.borders, cell);
    }

    /// <summary>
    /// Fills in the format of a cell naming no existing style: from the row's own format, then from
    /// the row's style when it has one and otherwise from the column, whose style the cell takes.
    /// </summary>
    private void FlattenUnstyledCellFormat(Row row, bool rowHasStyle, ParagraphFormat rowFormat, Column column, Cell cell)
    {
        if (row.format != null)
        {
            FlattenAllButTabStops(cell.Format, row.format);
            if (row.format.tabStops != null)
                PassOnTabStops(cell.format.TabStops, row.format.tabStops);
        }

        if (rowHasStyle)
        {
            cell.style = row.style;
            FlattenParagraphFormat(cell.Format, rowFormat);
        }
        else
        {
            cell.style = column.style;
            FlattenParagraphFormat(cell.Format, column.format);
        }
    }

    /// <summary>
    /// Gives the paragraph format of the named style, when there is a style of that name.
    /// </summary>
    /// <remarks>
    /// Answers whether the style exists rather than whether the format does: a style's format is
    /// made on first use, so a style that exists can still have none yet.
    /// </remarks>
    private bool TryStyledFormat(Document document, string styleName, out ParagraphFormat format)
    {
        var style = document.styles[styleName ?? ""];
        format = style != null ? ParagraphFormatFromStyle(style) : null;
        return style != null;
    }

    /// <summary>
    /// An object's own paragraph format with every value left unset filled in from
    /// <paramref name="inherited"/>, or a copy of that format when the object has none of its own.
    /// A newly made copy with no shading takes <paramref name="fallbackShading"/> - the table's, for
    /// its rows and columns.
    /// </summary>
    private ParagraphFormat OwnFormat(ParagraphFormat own, ParagraphFormat inherited, DocumentObject owner, Shading fallbackShading)
    {
        var format = AdoptOrFlatten(own, inherited, owner);
        if (own == null)
            format.shading = NullIfEmpty(format.shading) ?? fallbackShading;
        return format;
    }

    /// <summary>
    /// An object's own shading filled in from what it inherits, or its own copy of that when it has none.
    /// </summary>
    private Shading MergedShading(Shading own, Shading inherited, DocumentObject owner)
    {
        if (own == null)
            return InheritedShading(inherited, owner);

        if (inherited != null)
            FlattenShading(own, inherited);
        return own;
    }

    /// <summary>
    /// An object's own borders filled in from what it inherits, or its own copy of them when it has none.
    /// </summary>
    private Borders MergedBorders(Borders own, Borders inherited, DocumentObject owner)
    {
        if (own == null)
            return InheritedBorders(inherited, owner);

        if (inherited != null)
            FlattenBorders(own, inherited);
        return own;
    }

    #endregion


    internal override void VisitLegend(Legend legend)
    {
        ParagraphFormat parentFormat;
        if (legend.style != null)
        {
            var style = legend.Document.Styles[legend.Style];
            if (style == null)
                style = legend.Document.Styles["InvalidStyleName"];

            parentFormat = ParagraphFormatFromStyle(style);
        }
        else
        {
            var textArea = (TextArea)GetDocumentElementHolder(legend);
            legend.style = textArea.style;
            parentFormat = textArea.format;
        }

        legend.format = AdoptOrFlatten(legend.format, parentFormat, legend);
    }

    internal override void VisitTextArea(TextArea textArea)
    {
        if (textArea?.elements == null)
            return;

        ParagraphFormat parentFormat;

        if (textArea.style != null)
        {
            var style = textArea.Document.Styles[textArea.Style];
            if (style == null)
                style = textArea.Document.Styles["InvalidStyleName"];

            parentFormat = ParagraphFormatFromStyle(style);
        }
        else
        {
            var chart = (Chart)textArea.parent;
            parentFormat = chart.format;
            textArea.style = chart.style;
        }

        textArea.format = AdoptOrFlatten(textArea.format, parentFormat, textArea);

        FlattenFillFormat(textArea.fillFormat);
        FlattenLineFormat(textArea.lineFormat, null);
    }


    private static DocumentObject GetDocumentElementHolder(DocumentObject docObj)
    {
        var docEls = (DocumentElements)docObj.parent;
        return docEls.parent;
    }
}
