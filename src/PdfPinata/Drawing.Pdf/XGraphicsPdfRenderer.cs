#region Copyright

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
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PdfPinata.Fonts;
using PdfPinata.Fonts.OpenType;
using PdfPinata.Internal;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Internal;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Structure;

// ReSharper disable RedundantNameQualifier
// ReSharper disable CompareOfFloatsByEqualityOperator

namespace PdfPinata.Drawing.Pdf;

/// <summary>
/// Represents a drawing surface for PdfPages.
/// </summary>
internal class XGraphicsPdfRenderer : IXGraphicsRenderer
{
    public XGraphicsPdfRenderer(PdfPage page, XGraphics gfx, XGraphicsPdfPageOptions options)
    {
        Page = page;
        ColorMode = page._document.Options.ColorMode;
        PageOptions = options;
        _gfx = gfx;
        _content = new StringBuilder();
        page.RenderContent.PdfRenderer = this;
        _gfxState = new PdfGraphicsState(this);
    }

    public XGraphicsPdfRenderer(XForm form, XGraphics gfx)
    {
        Form = form;
        ColorMode = form.Owner.Options.ColorMode;
        _gfx = gfx;
        _content = new StringBuilder();
        form.PdfRenderer = this;
        _gfxState = new PdfGraphicsState(this);
    }

    /// <summary>
    /// Gets the content created by this renderer.
    /// </summary>
    private string GetContent()
    {
        EndPage();
        RestoreActualTextOfWhatPaintedNothing();
        return _content.ToString();
    }

    public XGraphicsPdfPageOptions PageOptions { get; }

    /// <summary>
    /// Whether the content has been handed to the page or form. Disposing the <see cref="XGraphics"/>
    /// does that, and so does saving the document while it is open.
    /// </summary>
    internal bool IsClosed => _gfx == null;

    public void Close()
    {
        // Nothing is left to close a sequence opened now, so an element whose scope the caller
        // left open in a form does not go on outside it.
        while (_redirection != null)
            EndRedirect(resumeMarkedContent: false);

        if (Page != null)
        {
            var content2 = Page.RenderContent;
            content2.CreateStream(PdfEncoders.RawEncoding.GetBytes(GetContent()));
            // Nothing drawn leaves the page as it was: no empty stream beside its content, and
            // that content not wrapped in a q and Q there is nothing after to protect it from.
            Page.Contents.FinishRenderContent(content2);

            _gfx = null;
            Page.RenderContent.PdfRenderer = null;
            Page.RenderContent = null;
            Page = null;
        }
        else if (Form != null)
        {
            Form._pdfForm.CreateStream(PdfEncoders.RawEncoding.GetBytes(GetContent()));
            _gfx = null;
            Form.PdfRenderer = null;
            Form = null;
        }
    }

    // --------------------------------------------------------------------------------------------

    #region Drawing

    // ----- DrawLine -----------------------------------------------------------------------------

    /// <summary>
    /// Strokes a single connection of two points.
    /// </summary>
    public void DrawLine(XPen pen, double x1, double y1, double x2, double y2)
    {
        DrawLines(pen, [new(x1, y1), new(x2, y2)]);
    }

    // ----- DrawLines ----------------------------------------------------------------------------

    /// <summary>
    /// Strokes a series of connected points.
    /// </summary>
    public void DrawLines(XPen pen, XPoint[] points)
    {
        ArgumentNullException.ThrowIfNull(pen);
        ArgumentNullException.ThrowIfNull(points);

        var count = points.Length;
        if (count == 0)
            return;

        Realize(pen, BoundsOf(points));

        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", points[0].X, points[0].Y);
        for (var idx = 1; idx < count; idx++)
            AppendFormatPoint("{0:" + format + "} {1:" + format + "} l\n", points[idx].X, points[idx].Y);
        Paint("S\n");
    }

    // ----- DrawBezier ---------------------------------------------------------------------------

    public void DrawBezier(XPen pen, double x1, double y1, double x2, double y2, double x3, double y3, double x4,
        double y4)
    {
        DrawBeziers(pen, [new(x1, y1), new(x2, y2), new(x3, y3), new(x4, y4)]);
    }

    // ----- DrawBeziers --------------------------------------------------------------------------

    public void DrawBeziers(XPen pen, XPoint[] points)
    {
        ArgumentNullException.ThrowIfNull(pen);
        ArgumentNullException.ThrowIfNull(points);

        var count = points.Length;
        if (count == 0)
            return;

        if ((count - 1) % 3 != 0)
            throw new ArgumentException("Invalid number of points for bezier curves. Number must fulfil 4+3n.",
                nameof(points));

        Realize(pen, BoundsOf(points));

        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", points[0].X, points[0].Y);
        for (var idx = 1; idx < count; idx += 3)
            AppendFormat3Points(
                "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
                format + "} c\n",
                points[idx].X, points[idx].Y,
                points[idx + 1].X, points[idx + 1].Y,
                points[idx + 2].X, points[idx + 2].Y);

        AppendStrokeFill(pen, null, XFillMode.Alternate, false);
    }

    // ----- DrawCurve ----------------------------------------------------------------------------

    public void DrawCurve(XPen pen, XPoint[] points, double tension)
    {
        ArgumentNullException.ThrowIfNull(pen);
        ArgumentNullException.ThrowIfNull(points);

        var count = points.Length;
        if (count == 0)
            return;
        if (count < 2)
            throw new ArgumentException("Not enough points", nameof(points));

        // See http://pubpages.unh.edu/~cs770/a5/cardinal.html  // Link is down...
        tension /= 3;

        Realize(pen);

        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", points[0].X, points[0].Y);
        if (count == 2)
        {
            // Just draws a line.
            AppendCurveSegment(points[0], points[0], points[1], points[1], tension);
        }
        else
        {
            AppendCurveSegment(points[0], points[0], points[1], points[2], tension);
            for (var idx = 1; idx < count - 2; idx++)
                AppendCurveSegment(points[idx - 1], points[idx], points[idx + 1], points[idx + 2], tension);
            AppendCurveSegment(points[count - 3], points[count - 2], points[count - 1], points[count - 1], tension);
        }

        AppendStrokeFill(pen, null, XFillMode.Alternate, false);
    }

    // ----- DrawArc ------------------------------------------------------------------------------

    public void DrawArc(XPen pen, double x, double y, double width, double height, double startAngle, double sweepAngle)
    {
        ArgumentNullException.ThrowIfNull(pen);

        Realize(pen, BoundsOf(x, y, width, height));

        AppendPartialArc(x, y, width, height, startAngle, sweepAngle, PathStart.MoveTo1st, new XMatrix());
        AppendStrokeFill(pen, null, XFillMode.Alternate, false);
    }

    // ----- DrawRectangle ------------------------------------------------------------------------

    public void DrawRectangle(XPen pen, XBrush brush, double x, double y, double width, double height)
    {
        if (NeedASoftMaskEach(pen, brush))
        {
            DrawRectangle(null, brush, x, y, width, height);
            DrawRectangle(pen, null, x, y, width, height);
            return;
        }

        if (pen == null && brush == null)
            throw new ArgumentNullException(nameof(pen));

        const string format = Config.SignificantFigures3;

        Realize(pen, brush, BoundsOf(x, y, width, height));
        AppendFormatRect("{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} re\n", x,
            y + height, width, height);

        if (pen != null && brush != null)
            Paint("B\n");
        else if (pen != null)
            Paint("S\n");
        else
            Paint("f\n");
    }

    // ----- DrawRectangles -----------------------------------------------------------------------

    public void DrawRectangles(XPen pen, XBrush brush, XRect[] rects)
    {
        var count = rects.Length;
        for (var idx = 0; idx < count; idx++)
        {
            var rect = rects[idx];
            DrawRectangle(pen, brush, rect.X, rect.Y, rect.Width, rect.Height);
        }
    }

    // ----- DrawRoundedRectangle -----------------------------------------------------------------

    public void DrawRoundedRectangle(XPen pen, XBrush brush, double x, double y, double width, double height,
        double ellipseWidth, double ellipseHeight)
    {
        var path = new XGraphicsPath();
        path.AddRoundedRectangle(x, y, width, height, ellipseWidth, ellipseHeight);
        DrawPath(pen, brush, path);
    }

    // ----- DrawEllipse --------------------------------------------------------------------------

    public void DrawEllipse(XPen pen, XBrush brush, double x, double y, double width, double height)
    {
        if (NeedASoftMaskEach(pen, brush))
        {
            DrawEllipse(null, brush, x, y, width, height);
            DrawEllipse(pen, null, x, y, width, height);
            return;
        }

        Realize(pen, brush, BoundsOf(x, y, width, height));

        // Useful information is here http://home.t-online.de/home/Robert.Rossmair/ellipse.htm (note: link was dead on November 2, 2015)
        // or here http://www.whizkidtech.redprince.net/bezier/circle/
        // Deeper but more difficult: http://www.tinaja.com/cubic01.asp
        var rect = new XRect(x, y, width, height);
        var δx = rect.Width / 2;
        var δy = rect.Height / 2;
        var fx = δx * Const.κ;
        var fy = δy * Const.κ;
        var x0 = rect.X + δx;
        var y0 = rect.Y + δy;

        // Approximate an ellipse by drawing four cubic splines.
        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", x0 + δx, y0);
        AppendFormat3Points(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} c\n",
            x0 + δx, y0 + fy, x0 + fx, y0 + δy, x0, y0 + δy);
        AppendFormat3Points(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} c\n",
            x0 - fx, y0 + δy, x0 - δx, y0 + fy, x0 - δx, y0);
        AppendFormat3Points(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} c\n",
            x0 - δx, y0 - fy, x0 - fx, y0 - δy, x0, y0 - δy);
        AppendFormat3Points(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} c\n",
            x0 + fx, y0 - δy, x0 + δx, y0 - fy, x0 + δx, y0);
        AppendStrokeFill(pen, brush, XFillMode.Winding, true);
    }

    // ----- DrawPolygon --------------------------------------------------------------------------

    public void DrawPolygon(XPen pen, XBrush brush, XPoint[] points, XFillMode fillmode)
    {
        if (NeedASoftMaskEach(pen, brush))
        {
            DrawPolygon(null, brush, points, fillmode);
            DrawPolygon(pen, null, points, fillmode);
            return;
        }

        Realize(pen, brush, BoundsOf(points));

        var count = points.Length;
        if (points.Length < 2)
            throw new ArgumentException(PSSR.PointArrayAtLeast(2), nameof(points));

        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", points[0].X, points[0].Y);
        for (var idx = 1; idx < count; idx++)
            AppendFormatPoint("{0:" + format + "} {1:" + format + "} l\n", points[idx].X, points[idx].Y);

        AppendStrokeFill(pen, brush, fillmode, true);
    }

    // ----- DrawPie ------------------------------------------------------------------------------

    public void DrawPie(XPen pen, XBrush brush, double x, double y, double width, double height,
        double startAngle, double sweepAngle)
    {
        if (NeedASoftMaskEach(pen, brush))
        {
            DrawPie(null, brush, x, y, width, height, startAngle, sweepAngle);
            DrawPie(pen, null, x, y, width, height, startAngle, sweepAngle);
            return;
        }

        Realize(pen, brush, BoundsOf(x, y, width, height));

        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", x + width / 2, y + height / 2);
        AppendPartialArc(x, y, width, height, startAngle, sweepAngle, PathStart.LineTo1st, new XMatrix());
        AppendStrokeFill(pen, brush, XFillMode.Alternate, true);
    }

    // ----- DrawClosedCurve ----------------------------------------------------------------------

    public void DrawClosedCurve(XPen pen, XBrush brush, XPoint[] points, double tension, XFillMode fillmode)
    {
        if (NeedASoftMaskEach(pen, brush))
        {
            DrawClosedCurve(null, brush, points, tension, fillmode);
            DrawClosedCurve(pen, null, points, tension, fillmode);
            return;
        }

        var count = points.Length;
        if (count == 0)
            return;
        if (count < 2)
            throw new ArgumentException("Not enough points.", nameof(points));

        // Simply tried out. Not proofed why it is correct.
        tension /= 3;

        Realize(pen, brush);

        const string format = Config.SignificantFigures4;
        AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", points[0].X, points[0].Y);
        if (count == 2)
        {
            // Just draw a line.
            AppendCurveSegment(points[0], points[0], points[1], points[1], tension);
        }
        else
        {
            AppendCurveSegment(points[count - 1], points[0], points[1], points[2], tension);
            for (var idx = 1; idx < count - 2; idx++)
                AppendCurveSegment(points[idx - 1], points[idx], points[idx + 1], points[idx + 2], tension);
            AppendCurveSegment(points[count - 3], points[count - 2], points[count - 1], points[0], tension);
            AppendCurveSegment(points[count - 2], points[count - 1], points[0], points[1], tension);
        }

        AppendStrokeFill(pen, brush, fillmode, true);
    }

    // ----- DrawPath -----------------------------------------------------------------------------

    public void DrawPath(XPen pen, XBrush brush, XGraphicsPath path)
    {
        if (NeedASoftMaskEach(pen, brush))
        {
            DrawPath(null, brush, path);
            DrawPath(pen, null, path);
            return;
        }

        if (pen == null && brush == null)
            throw new ArgumentNullException(nameof(pen));

        Realize(pen, brush, BoundsOf(path.CorePath.PathPoints));
        AppendPath(path.CorePath);
        AppendStrokeFill(pen, brush, path.FillMode, false);
    }

    // ----- DrawString ---------------------------------------------------------------------------

    public void DrawString(string s, XFont font, XPen pen, XBrush brush, XRect rect, XStringFormat format)
    {
        // Filtered before anything at all reads it: a tab becomes the space MeasureString has
        // always measured it as, and every other character below 32 is dropped rather than looked
        // up in the cmap and drawn as the box the face keeps at .notdef. The width measured for
        // alignment below, the shaping, the glyphs embedded, what /ToUnicode says they mean and the
        // WinAnsi branch's bytes all read this one local, so measuring and drawing cannot disagree
        // about which characters there were. See TextNormalization - and note that \n is dropped
        // here rather than split on: this draws one line, and XTextFormatter draws several.
        s = TextNormalization.NormalizeLine(s);

        // A string of nothing but control characters is now nothing. Without this the renderer
        // would still realize a font, move the pen and write an empty Tj.
        if (s.Length == 0)
            return;

        // Measured through the same format the text is drawn with: alignment and the underline and
        // strikeout rules are all placed from this width.
        var width = _gfx.MeasureString(s, font, format).Width;

        // The descriptor is the one the measuring path uses, from the same cache,
        // because measuring and drawing shaping the string differently is the one thing that must
        // not happen.
        ShapedText shaped = null;
        if (font.Unicode)
        {
            var shapingDescriptor = FontDescriptorCache.GetOrCreateDescriptorFor(font) as OpenTypeDescriptor;
            shaped = TextShaping.ShapeText(s.AsSpan(), font, shapingDescriptor, format.TextDirection);
        }

        DrawShapedText(s, shaped, font, pen, brush, rect, format, width);
    }

    internal void DrawShapedRun(ShapedRun run, string text, XFont font, XBrush brush, XPoint origin,
        double characterSpacing)
    {
        // As Tc is written, so that what is taken back below is what the Tc gives.
        characterSpacing = Math.Round(characterSpacing, 3, MidpointRounding.AwayFromZero);
        var format = XStringFormats.Default;
        if (characterSpacing != 0 && font.Size > 0)
        {
            format.CharacterSpacing = characterSpacing;
            run = WithoutSpacingInsideLetters(run, text, characterSpacing * run.UnitsPerEm / font.Size);
        }

        var width = run.WidthAt(font.Size)
                    + run.Glyphs.Count * (format.CharacterSpacing + FontHelper.BoldSimulationSpacing(font));

        DrawShapedText(text, ShapedText.Of(run, font, text.Length), font, null, brush,
            new XRect(origin.X, origin.Y, 0, 0), format, width);
    }

    /// <summary>
    /// A run that, shown with a <c>Tc</c> of <paramref name="spacing"/> design units, has that space
    /// after each of its letters and none inside one.
    /// </summary>
    /// <remarks>
    /// <c>Tc</c> is added after every glyph, a mark that does not advance included, and would move a
    /// mark off its base. So each glyph with more of its letter to come has the spacing taken out of
    /// its advance.
    /// </remarks>
    private static ShapedRun WithoutSpacingInsideLetters(ShapedRun run, string text, double spacing)
    {
        var glyphs = new ShapedGlyph[run.Glyphs.Count];
        for (var idx = 0; idx < glyphs.Length; idx++)
        {
            var glyph = run.Glyphs[idx];
            glyphs[idx] = idx + 1 < glyphs.Length && IsSameLetter(run, idx, text)
                ? new ShapedGlyph(glyph.GlyphId, glyph.Cluster, glyph.Advance - spacing, glyph.OffsetX, glyph.OffsetY)
                : glyph;
        }

        return new ShapedRun(glyphs, run.UnitsPerEm, run.Direction);
    }

    /// <summary>
    /// Whether the glyph at <paramref name="index"/> and the one after it belong to one letter: to
    /// one cluster, or to two of which the later in the text only adds to the one before it.
    /// </summary>
    private static bool IsSameLetter(ShapedRun run, int index, string text)
    {
        var cluster = run.Glyphs[index].Cluster;
        var next = run.Glyphs[index + 1].Cluster;
        return cluster == next || AddsToTheLetterBefore(text, Math.Max(cluster, next));
    }

    private static bool AddsToTheLetterBefore(string text, int index) =>
        Text.UnicodeProperties.IsJoiningControl(text[index])
        || CharUnicodeInfo.GetUnicodeCategory(text, index) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>
    /// Everything about drawing a line of text that follows the shaping of it. The clusters of
    /// <c>shaped</c> index into <c>s</c>, and <c>shaped</c> is null for a font that is not encoded
    /// as Unicode.
    /// </summary>
    private void DrawShapedText(string s, ShapedText shaped, XFont font, XPen pen, XBrush brush, XRect rect,
        XStringFormat format, double width)
    {
        var lineSpace = font.GetHeight();

        var italicSimulation = (font.GlyphTypeface.StyleSimulations & XStyleSimulations.ItalicSimulation) != 0;
        var boldSimulation = FontHelper.BoldSimulationOf(font);
        var underline = DecorationOf(format.Underline, font.Style, XFontStyle.Underline);
        var strikeout = DecorationOf(format.Strikeout, font.Style, XFontStyle.Strikeout);

        // A face with no bold file has its boldness simulated by stroking, and a string that fell
        // back may be part simulated and part not - so the stroking colour and width have to be
        // ready if any segment needs them, and only the mode and spacing then vary per segment. The
        // stroke width is the first simulating face's, since one string has one stroke.
        // Identical to boldSimulation whenever the string is all one face, which is every string
        // that needed no fallback - so the common path realizes exactly what it always did.
        var anySimulation = boldSimulation;
        if (shaped != null)
            anySimulation ??= FirstSegmentBoldSimulation(shaped);

        // The same arithmetic XGraphicsPath.AddString places its glyphs by, so that a string added
        // to a path lands where the same string drawn here lands.
        var origin = TextOrigin.For(rect, width, font, format, Gfx.PageDirection == XPageDirection.Downwards);

        // How far the glyphs lean, as the tangent of the angle. Italic simulation contributes a
        // fixed lean and the caller may ask for one of their own; two shears compose by adding
        // their tangents, so the two are one number from here on.
        var skew = SkewOf(italicSimulation, format.ObliqueAngle);

        // A gradient that fills text with a pen round it is refused where the brush is realized.
        if (brush is XSolidBrush && NeedASoftMaskEach(pen, brush))
        {
            ShowText(s, shaped, font, pen, brush, format, anySimulation, origin, skew, TextPass.Fill);

            // Text knockout would take the fill away from under the stroke in one text object.
            BeginGraphicMode();
            ShowText(s, shaped, font, pen, brush, format, anySimulation, origin, skew, TextPass.Stroke);
        }
        else
        {
            ShowText(s, shaped, font, pen, brush, format, anySimulation, origin, skew, TextPass.Only);
        }

        DrawTextRules(s, font, pen, brush, format, underline, strikeout, origin, width, lineSpace,
            _gfxState.RealizedFont);
    }

    /// <summary>
    /// Shows a string once, with the paints <paramref name="pass"/> asks for.
    /// </summary>
    private void ShowText(string s, ShapedText shaped, XFont font, XPen pen, XBrush brush, XStringFormat format,
        XBoldSimulation simulation, XPoint origin, double skew, TextPass pass)
    {
        Realize(font, brush, pen, simulation, format, pass);

        var realizedFont = _gfxState.RealizedFont;
        Debug.Assert(realizedFont != null);

        var text = ShowTextOperation(s, shaped, font, brush, pen, format, realizedFont, pass);

        // The same characters a second time, which copying and reading aloud must not repeat.
        if (pass == TextPass.Stroke)
            text = "/Span <</ActualText ()>> BDC\n" + text + "\nEMC";

        // Map absolute position to PDF world space.
        AppendShowText(WorldToView(origin), skew, text);
        _painted = true;
    }

    /// <summary>
    /// The decoration a string is drawn with. The format's decoration wins; leaving it at None
    /// keeps whatever the font's style asks for, which is where underlining lived before the
    /// format could carry it.
    /// </summary>
    private static XTextDecoration DecorationOf(XTextDecoration asked, XFontStyle style, XFontStyle styleFlag)
    {
        if (asked != XTextDecoration.None)
            return asked;

        return (style & styleFlag) != 0 ? XTextDecoration.Single : XTextDecoration.None;
    }

    /// <summary>
    /// How the first face of a shaped string to have its boldness simulated by stroking does it,
    /// or null when none of them does.
    /// </summary>
    private static XBoldSimulation FirstSegmentBoldSimulation(ShapedText shaped)
    {
        for (var idx = 0; idx < shaped.Segments.Count; idx++)
        {
            var simulation = FontHelper.BoldSimulationOf(shaped.Segments[idx].Font);
            if (simulation != null)
                return simulation;
        }

        return null;
    }

    /// <summary>
    /// The whole show-text operation, its operator included: usually a Tj, but a TJ array when
    /// the words have to be spaced out by hand. See PdfGraphicsState.NeedsWordSpacingByHand.
    /// </summary>
    /// <remarks>
    /// Also records on the realized font which glyphs are drawn, so that they are embedded and
    /// described by /ToUnicode.
    /// </remarks>
    private string ShowTextOperation(string s, ShapedText shaped, XFont font, XBrush brush, XPen pen,
        XStringFormat format, PdfFont realizedFont, TextPass pass)
    {
        if (!font.Unicode)
        {
            realizedFont.AddChars(s);
            var bytes = PdfEncoders.WinAnsiEncoding.GetBytes(s);
            return PdfEncoders.ToStringLiteral(bytes, false, null) + " Tj";
        }

        // Shaped before the font was realized. Asked of the shaping seam rather than looked up
        // one character at a time, so that the glyphs drawn are the glyphs MeasureString
        // measured. With no shaper registered this is the same cmap lookup per character it has
        // always been - except that a right-to-left run comes back in the order it is drawn
        // rather than the order it was written.
        if (!shaped.IsAllOneFont(font))
            return FallenBackTextOperators(s, shaped, font, brush, pen, format, pass);

        // The glyphs the run really drew, rather than the ones the characters would have been
        // looked up as. This is what decides both which glyphs are embedded and what /ToUnicode
        // says they mean, and a shaper's choices have to reach it or the page draws a glyph the
        // file neither carries nor describes.
        foreach (var segment in shaped.Segments)
            realizedFont.AddShapedRun(segment.Run, segment.TextIn(s));

        return ShowTextOperators(s, shaped, font, format, NamesClusters(pass) ? realizedFont.CMapInfo : null);
    }

    /// <summary>
    /// Moves to where the text starts, leaning the text matrix as far as it has to, and writes the
    /// show-text operation there.
    /// </summary>
    /// <param name="pos">Where the text starts, in PDF world space.</param>
    /// <param name="skew">How far the glyphs lean, as the tangent of the angle.</param>
    /// <param name="text">The show-text operation, its operator included.</param>
    private void AppendShowText(XPoint pos, double skew, string text)
    {
        const string format2 = Config.SignificantFigures4;

        // Rounded to what is written, so that the lean Td is corrected for is the one in the file.
        skew = AsWritten(skew);

#pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (skew == _gfxState.RealizedTextSkew)
#pragma warning restore S1244
        {
            // The text matrix already leans the right amount, so moving to the next position is
            // all that is needed - and Td is shorter than Tm.
            var offset = MoveTextTo(pos, skew);
            AppendFormatArgs("{0:" + format2 + "} {1:" + format2 + "} Td {2}\n", offset.X, offset.Y, text);
            return;
        }

        // Only Tm can set the lean, and it sets the position absolutely while it is there.
        pos = new XPoint(AsWritten(pos.X), AsWritten(pos.Y));
        var m = new XMatrix(1, 0, skew, 1, pos.X, pos.Y);
        AppendFormatArgs(
            "{0:" + format2 + "} {1:" + format2 + "} {2:" + format2 + "} {3:" + format2 + "} {4:" + format2 +
            "} {5:" + format2 + "} Tm\n{6}\n",
            m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY, text);
        _gfxState.RealizedTextSkew = skew;
        _gfxState.RealizedTextPosition = pos;
    }

    /// <summary>
    /// Draws the underline and the strikeout rule of a string just drawn, whichever it has, from
    /// the <paramref name="origin"/> the string starts at in world coordinates.
    /// </summary>
    private void DrawTextRules(string s, XFont font, XPen pen, XBrush brush, XStringFormat format,
        XTextDecoration underline, XTextDecoration strikeout, XPoint origin, double width, double lineSpace,
        PdfFont realizedFont)
    {
        if (underline == XTextDecoration.None && strikeout == XTextDecoration.None)
            return;

        // The rules are rectangles drawn in graphics mode, so they do not go through the text
        // matrix and have to be moved by the text rise themselves. Raising text moves it up the
        // page, which is towards smaller y only when y runs downwards.
        var rise = Gfx.PageDirection == XPageDirection.Downwards ? -format.TextRise : format.TextRise;

        // Built only where there is a rule to draw, which is almost never - every string drawn
        // otherwise paid for a brush nothing used.
        var ruleBrush = RuleBrushFor(brush, pen, format);
        var metrics = realizedFont.FontDescriptor.Descriptor;

        if (underline != XTextDecoration.None)
        {
            var underlinePosition = lineSpace * metrics.UnderlinePosition / font.CellSpace;
            var underlineThickness = lineSpace * metrics.UnderlineThickness / font.CellSpace;
            var underlineRectY = RuleTop(origin.Y, underlinePosition, underlineThickness);
            DrawTextRule(underline, s, font, format, ruleBrush, origin.X, underlineRectY + rise, width, underlineThickness);
        }

        if (strikeout == XTextDecoration.None)
            return;

        var strikeoutPosition = lineSpace * metrics.StrikeoutPosition / font.CellSpace;
        var strikeoutSize = lineSpace * metrics.StrikeoutSize / font.CellSpace;
        var strikeoutRectY = RuleTop(origin.Y, strikeoutPosition, strikeoutSize);
        DrawTextRule(strikeout, s, font, format, ruleBrush, origin.X, strikeoutRectY + rise, width, strikeoutSize);
    }

    /// <summary>
    /// Where the top of a rule lies, given the baseline and the font's position and thickness for
    /// the rule, which are measured up from the baseline.
    /// </summary>
    private double RuleTop(double baseline, double position, double thickness)
    {
        return Gfx.PageDirection == XPageDirection.Downwards
            ? baseline - position
            : baseline + position - thickness;
    }

    /// <summary>
    /// What an underline or strikeout rule is painted with.
    /// </summary>
    /// <remarks>
    /// A colour asked for outright wins. Failing that the rule follows the text, which is the brush
    /// filling it, or the pen outlining it when there is no brush - and a pen carrying a brush of
    /// its own leaves its Color empty, so that has to be looked at before the colour is.
    /// </remarks>
    private static XBrush RuleBrushFor(XBrush brush, XPen pen, XStringFormat format)
    {
        if (!format.DecorationColor.IsEmpty)
            return new XSolidBrush(format.DecorationColor);

        if (brush != null)
            return brush;

        return pen.Brush ?? new XSolidBrush(pen.Color);
    }

    /// <summary>
    /// Draws the rule that underlines or strikes out a run of text.
    /// </summary>
    /// <param name="decoration">Which rule to draw, and whether it skips the spaces between words.</param>
    /// <param name="s">The run of text the rule goes under or through.</param>
    /// <param name="font">The font the run is set in, used to measure the words.</param>
    /// <param name="format">The string format the run was drawn with, which decides where it starts.</param>
    /// <param name="brush">The brush the rule is painted with.</param>
    /// <param name="x">Where the run starts, in world coordinates.</param>
    /// <param name="top">Where the top of the rule sits, in world coordinates.</param>
    /// <param name="width">How wide the run is.</param>
    /// <param name="thickness">How thick the rule is, from the font's own metrics.</param>
    private void DrawTextRule(XTextDecoration decoration, string s, XFont font, XStringFormat format,
        XBrush brush, double x, double top, double width, double thickness)
    {
        if (decoration == XTextDecoration.Words)
        {
            // Under the words and not under the spaces between them, so the run has to be broken
            // up and each piece measured to find out where it starts.
            foreach (var (wordX, wordWidth) in WordRunsOf(s, font, format, x))
                DrawTextRule(XTextDecoration.Single, null, font, format, brush, wordX, top, wordWidth, thickness);
            return;
        }

        var dashStyle = DashStyleOf(decoration);
        if (dashStyle == XDashStyle.Solid)
        {
            // Filled rather than stroked, which is how this has always been drawn and what every
            // document made with it looks like.
            DrawRectangle(null, brush, x, top, width, thickness);
            return;
        }

        // A broken rule has to be stroked, since a rectangle cannot be dotted. The pen is as thick
        // as the rule and runs down the middle of where the rectangle would have been.
        var colour = brush is XSolidBrush solid ? solid.Color : XColors.Black;
        var pen = new XPen(colour, thickness) { DashStyle = dashStyle };
        var middle = top + thickness / 2;
        DrawLine(pen, x, middle, x + width, middle);
    }

    private static XDashStyle DashStyleOf(XTextDecoration decoration)
    {
        return decoration switch
        {
            XTextDecoration.Dotted => XDashStyle.Dot,
            XTextDecoration.Dash => XDashStyle.Dash,
            XTextDecoration.DotDash => XDashStyle.DashDot,
            XTextDecoration.DotDotDash => XDashStyle.DashDotDot,
            _ => XDashStyle.Solid
        };
    }

    /// <summary>
    /// Where each run of non-blank characters in <paramref name="s"/> starts and how wide it is,
    /// measured through the same format the text is drawn with.
    /// </summary>
    /// <remarks>
    /// Each stretch of the string - blank or not - is measured once and the widths added up, which
    /// is exact rather than close enough: a glyph advances by its own width plus the character
    /// spacing, and a space by the word spacing on top, so the width of a run really is the sum of
    /// the widths of its parts. Measuring each word's prefix from the start of the string instead
    /// would answer the same and cost a measurement of the whole string per word.
    /// </remarks>
    private IEnumerable<(double X, double Width)> WordRunsOf(string s, XFont font, XStringFormat format, double x)
    {
        var idx = 0;
        while (idx < s.Length)
        {
            var blankStart = idx;
            idx = EndOfRun(s, idx, whiteSpace: true);
            if (idx > blankStart)
                x += _gfx.MeasureString(s.Substring(blankStart, idx - blankStart), font, format).Width;
            if (idx == s.Length)
                yield break;

            var wordStart = idx;
            idx = EndOfRun(s, idx, whiteSpace: false);

            var width = _gfx.MeasureString(s.Substring(wordStart, idx - wordStart), font, format).Width;
            yield return (x, width);
            x += width;
        }
    }

    /// <summary>
    /// Where the run of blank (or of non-blank) characters starting at <paramref name="idx"/> ends.
    /// </summary>
    private static int EndOfRun(string s, int idx, bool whiteSpace)
    {
        while (idx < s.Length && char.IsWhiteSpace(s[idx]) == whiteSpace)
            idx++;
        return idx;
    }

    /// <summary>
    /// How far text leans to the right, as the tangent of the angle, given whether the font is
    /// having its italic drawn on for it and what the caller asked for on top of that.
    /// </summary>
    /// <remarks>
    /// Italic simulation contributes sin(20°) rather than tan(20°). That is what PDFsharp has
    /// always skewed by and what every document built with it looks like, so it is left alone; a
    /// caller asking for an angle gets its tangent, which is the skew that angle actually means
    /// and what PDFKit's oblique produces. The two add because shearing by a and then by b is
    /// shearing by a + b.
    /// </remarks>
    private static double SkewOf(bool italicSimulation, double obliqueAngle)
    {
        var skew = italicSimulation ? Const.ItalicSkewAngleSinus : 0;
        if (obliqueAngle != 0)
            skew += Math.Tan(obliqueAngle * Math.PI / 180);
        return skew;
    }

    // ----- DrawImage ----------------------------------------------------------------------------

    public void DrawImage(XImage image, double x, double y, double width, double height)
    {
        const string format = Config.SignificantFigures4;

        var name = Realize(image);
        if (image is XForm form)
        {
            DrawForm(form, name, x, y, width, height);
            return;
        }

        var imageY = _gfx.PageDirection == XPageDirection.Downwards ? y + height : y;
        AppendFormatImage(
            "q {2:" + format + "} 0 0 {3:" + format + "} {0:" + format + "} {1:" + format + "} cm {4} Do Q\n",
            x, imageY, width, height, name);
    }

    /// <summary>
    /// Draws a form, finished and registered first, scaled from its own size to the one asked for.
    /// </summary>
    private void DrawForm(XForm form, string name, double x, double y, double width, double height)
    {
        const string format = Config.SignificantFigures4;

        BeginPage();

        form.Finish();

        Owner.FormTable.GetForm(form);

        var cx = width / form.PointWidth;
        var cy = height / form.PointHeight;

        if (cx == 0 || cy == 0)
            return;

        // A form XObject inherits the graphics state in force at Do, colours included. An imported
        // page was written as page content, where a viewer starts in black and with a solid line one
        // unit wide, so one that names no colour or line style relies on that default and would
        // otherwise be drawn in whatever the caller last painted with. The defaults are set inside
        // the q, so the Q puts the caller's state back. A template drawn here (XForm) sets what it
        // strokes and fills with itself, all but overprint, which its content takes to be off: it
        // writes nothing of it until a pen or brush asks for it.
        var defaultPaint = form is XPdfForm
            ? "0 g 0 G " + _gfxState.DefaultStrokeStateOperators()
            : _gfxState.DefaultOverprintOperators();

        // The text state is inherited as well, and the content of either sort of form takes it to
        // be at its defaults and writes only what differs.
        var defaultTextState = _gfxState.DefaultTextStateOperators();

        if (_gfx.PageDirection != XPageDirection.Downwards)
        {
            var defaultScaling = _gfxState.HasDefaultHorizontalScaling ? "" : "100 Tz ";

            // No MediaBox offset here, unlike Downwards: Upwards is obsolete and was never finished.
            AppendFormatImage(
                "q {2:" + format + "} 0 0 {3:" + format + "} {0:" + format + "} {1:" + format +
                "} cm " + defaultPaint + defaultScaling + defaultTextState + "{4} Do Q\n",
                x, y, cx, cy, name);
            return;
        }

        // If we have an XPdfForm, then we take the MediaBox into account.
        var xDraw = x;
        var yDraw = y;
        if (form is XPdfForm xForm)
        {
            // Yes, it is an XPdfForm - adjust the position where the page will be drawn.
            xDraw -= xForm.Page.MediaBox.X1;
            yDraw += xForm.Page.MediaBox.Y1;
        }

        AppendFormatImage(
            "q {2:" + format + "} 0 0 {3:" + format + "} {0:" + format + "} {1:" + format +
            "} cm " + defaultPaint + "100 Tz " + defaultTextState + "{4} Do Q\n",
            xDraw, yDraw + height, cx, cy, name);
    }

    /// <summary>
    /// Draws the part of an image that <paramref name="srcRect"/> names, measured in
    /// <paramref name="srcUnit"/> from the image's top left corner, scaled to fill
    /// <paramref name="destRect"/>.
    /// </summary>
    /// <remarks>
    /// PDF has no operator that draws part of an image, so the whole image is drawn, scaled and
    /// moved so that the part asked for lands on the destination, and clipped to the destination
    /// so that nothing else shows. Asked for the whole image, this is the plain overload exactly,
    /// with no clip written.
    /// </remarks>
    public void DrawImage(XImage image, XRect destRect, XRect srcRect, XGraphicsUnit srcUnit)
    {
        if (!Enum.IsDefined(srcUnit))
            throw new ArgumentException("The unit is not a member of XGraphicsUnit.", nameof(srcUnit));

        var srcX = new XUnit(srcRect.X, srcUnit).Point;
        var srcY = new XUnit(srcRect.Y, srcUnit).Point;
        var srcWidth = new XUnit(srcRect.Width, srcUnit).Point;
        var srcHeight = new XUnit(srcRect.Height, srcUnit).Point;

        var imageWidth = image.PointWidth;
        var imageHeight = image.PointHeight;

        if (IsAbout(srcX, 0) && IsAbout(srcY, 0) && IsAbout(srcWidth, imageWidth) && IsAbout(srcHeight, imageHeight))
        {
            DrawImage(image, destRect.X, destRect.Y, destRect.Width, destRect.Height);
            return;
        }

        // No part of the image, or not a number: there is nothing to scale to the destination.
        if (!(srcWidth > 0) || !(srcHeight > 0))
            return;

        var scaleX = destRect.Width / srcWidth;
        var scaleY = destRect.Height / srcHeight;

        BeginPage();
        BeginGraphicMode();
        RealizeTransform();
        SaveState();

        // Restored whatever happens, or a failed image would leave everything after it on the page
        // clipped to where the image was to go.
        try
        {
            var clip = new XGraphicsPath();
            clip.AddRectangle(destRect);
            _gfxState.SetAndRealizeClipPath(clip);

            DrawImage(image, destRect.X - srcX * scaleX, destRect.Y - srcY * scaleY,
                imageWidth * scaleX, imageHeight * scaleY);
        }
        finally
        {
            BeginGraphicMode();
            RestoreState();
        }

        static bool IsAbout(double value, double expected) =>
            Math.Abs(value - expected) <= 1e-6 * Math.Max(1, Math.Abs(expected));
    }

    #endregion

    // --------------------------------------------------------------------------------------------

    #region Save and Restore

    /// <summary>
    /// Clones the current graphics state and push it on a stack.
    /// </summary>
    /// <remarks>
    /// The line below is one of the two synchronization points between the two graphics state stacks
    /// — this renderer's <c>_gfxStateStack</c> of realized PDF content-stream state, and
    /// <see cref="XGraphics"/>'s own stack of <see cref="InternalGraphicsState"/> holding the
    /// caller-facing transform and handle validity. Naming the current frame's owner is what lets
    /// the matching <see cref="Restore(XGraphicsState)"/> find the frame to pop back to. It happens
    /// exactly once per save, immediately before <see cref="SaveState"/> pushes, and it is sound only
    /// because <c>XGraphics.Save</c> pushes onto its own stack before calling in here: a handle that
    /// is not on that stack is refused by <see cref="GraphicsStateStack"/> and never reaches us.
    /// Anything that pushes onto one stack has to push onto the other.
    /// </remarks>
    public void Save(XGraphicsState state)
    {
        // Before saving, the current transformation matrix must be completely realized.
        BeginGraphicMode();
        RealizeTransform();
        // Associate the XGraphicsState with the current PdfGraphicsState.
        _gfxState.InternalState = state.InternalState;
        SaveState();
    }

    public void Restore(XGraphicsState state)
    {
        BeginGraphicMode();
        RestoreState(state.InternalState);
    }

    /// <summary>
    /// Saves the current graphics state for a container, the same way <see cref="Save"/> does.
    /// </summary>
    /// <remarks>
    /// The line below is the other synchronization point between the two graphics state stacks; see
    /// <see cref="Save"/> for what it depends on. A container is saved and restored exactly as a
    /// state is — the only difference above this seam is which token the caller hands back.
    /// </remarks>
    public void BeginContainer(XGraphicsContainer container, XRect dstrect, XRect srcrect, XGraphicsUnit unit)
    {
        // Before saving, the current transformation matrix must be completely realized.
        BeginGraphicMode();
        RealizeTransform();
        // Associate the XGraphicsContainer with the current PdfGraphicsState.
        _gfxState.InternalState = container.InternalState;
        SaveState();
    }

    public void EndContainer(XGraphicsContainer container)
    {
        BeginGraphicMode();
        RestoreState(container.InternalState);
    }

    #endregion

    // --------------------------------------------------------------------------------------------

    #region Transformation

    public XMatrix Transform
    {
        get
        {
            if (_gfxState.UnrealizedCtm.IsIdentity)
                return _gfxState.EffectiveCtm;
            return _gfxState.UnrealizedCtm * _gfxState.RealizedCtm;
        }
    }

    public void AddTransform(XMatrix value, XMatrixOrder matrixOrder)
    {
        _gfxState.AddTransform(value, matrixOrder);
    }

    #endregion

    // --------------------------------------------------------------------------------------------

    #region Clipping

    public void SetClip(XGraphicsPath path, XCombineMode combineMode)
    {
        if (path == null)
            throw new NotImplementedException("SetClip with no path.");

        // Ensure that the graphics state stack level is at least 2, because otherwise an error
        // occurs when someone set the clip region before something was drawn.
        if (_gfxState.Level < GraphicsStackLevelWorldSpace)
            RealizeTransform();

        if (combineMode == XCombineMode.Replace)
        {
            ReplaceClipLevel();
        }
        else if (combineMode == XCombineMode.Intersect)
        {
            if (_clipLevel == 0)
                _clipLevel = _gfxState.Level;
        }
        else
        {
            Debug.Assert(false, "Invalid XCombineMode in internal function.");
        }

        _gfxState.SetAndRealizeClipPath(path);
    }

    /// <summary>
    /// Empties any clip region already set, which can only be done at the level it was set at, and
    /// makes the current level the one the new region is set at.
    /// </summary>
    private void ReplaceClipLevel()
    {
        if (_clipLevel != 0)
        {
            if (_clipLevel != _gfxState.Level)
                throw new NotImplementedException("Cannot set new clip region in an inner graphic state level.");
            ResetClip();
        }

        _clipLevel = _gfxState.Level;
    }

    /// <summary>
    /// Sets the clip path empty. Only possible if graphic state level has the same value as it has when
    /// the first time SetClip was invoked.
    /// </summary>
    public void ResetClip()
    {
        // No clip level means no clipping occurs and nothing is to do.
        if (_clipLevel == 0)
            return;

        // Only at the clipLevel the clipping can be reset.
        if (_clipLevel != _gfxState.Level)
            throw new NotImplementedException("Cannot reset clip region in an inner graphic state level.");

        // Must be in graphical mode before popping the graphics state.
        BeginGraphicMode();

        // Save InternalGraphicsState and transformation of the current graphical state.
        var state = _gfxState.InternalState;
        var effectiveCtm = _gfxState.RealizedCtm;
        effectiveCtm.Prepend(_gfxState.UnrealizedCtm);
        var worldTransform = _gfxState.WorldTransform;
        // Empty clip path by switching back to the previous state.
        RestoreState();
        SaveState();
        // Save internal state
        _gfxState.InternalState = state;
        // The Q that emptied the clip also discarded every cm written since the clip was set, so what
        // XGraphics.Transform says is no longer what the page has. Whatever the restored state lacks
        // becomes unrealized again, and the next drawing operation writes it back.
        var restoredInverse = _gfxState.RealizedCtm;
        if (!restoredInverse.HasInverse)
            return;

        restoredInverse.Invert();
        var unrealized = effectiveCtm;
        unrealized.Append(restoredInverse);
        _gfxState.UnrealizedCtm = unrealized;
        _gfxState.WorldTransform = worldTransform;
    }

    /// <summary>
    /// The nesting level of the PDF graphics state stack when the clip region was set to non empty.
    /// Because of the way PDF is made the clip region can only be reset at this level.
    /// </summary>
    private int _clipLevel;

    #endregion

    // --------------------------------------------------------------------------------------------

    #region Miscellaneous

    /// <summary>
    /// Writes a comment to the PDF content stream. May be useful for debugging purposes.
    /// </summary>
    public void WriteComment(string comment)
    {
        // A PDF comment runs to the end of the line, and a carriage return ends a line as surely as a
        // line feed does - so every line break, of whichever kind, has to start another comment, or
        // what follows it is read as content.
        comment = comment.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\n% ");
        Append("% " + comment + "\n");
    }

    #endregion

    // --------------------------------------------------------------------------------------------

    #region Append to PDF stream

    /// <summary>
    /// Appends one or up to five Bézier curves that interpolate the arc.
    /// </summary>
    private void AppendPartialArc(double x, double y, double width, double height, double startAngle, double sweepAngle,
        PathStart pathStart, XMatrix matrix)
    {
        // Cut into quadrants exactly as the path geometry cuts an arc, so that an arc drawn here
        // and the same arc added to a path are the same curves.
        foreach (var segment in new GeometryHelper.ArcSegments(startAngle, sweepAngle, pathStart))
            AppendPartialArcQuadrant(x, y, width, height, segment.From, segment.To, segment.PathStart, matrix);
    }

    /// <summary>
    /// Appends a Bézier curve for an arc within a quadrant.
    /// </summary>
    private void AppendPartialArcQuadrant(double x, double y, double width, double height, double α, double β,
        PathStart pathStart, XMatrix matrix)
    {
        // The same curve the path geometry adds for the same quadrant.
        var curve = GeometryHelper.ArcQuadrantCurveOf(x, y, width, height, α, β, matrix);

        const string format = Config.SignificantFigures3;
        switch (pathStart)
        {
            case PathStart.MoveTo1st:
                AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", curve.Start.X, curve.Start.Y);
                break;

            case PathStart.LineTo1st:
                AppendFormatPoint("{0:" + format + "} {1:" + format + "} l\n", curve.Start.X, curve.Start.Y);
                break;

            case PathStart.Ignore1st:
                break;
        }

        AppendFormat3Points(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} c\n",
            curve.Control1.X, curve.Control1.Y, curve.Control2.X, curve.Control2.Y, curve.End.X, curve.End.Y);
    }

    /// <summary>
    /// Appends a Bézier curve for a cardinal spline through pt1 and pt2.
    /// </summary>
    private void AppendCurveSegment(XPoint pt0, XPoint pt1, XPoint pt2, XPoint pt3, double tension3)
    {
        const string format = Config.SignificantFigures4;
        AppendFormat3Points(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} c\n",
            pt1.X + tension3 * (pt2.X - pt0.X), pt1.Y + tension3 * (pt2.Y - pt0.Y),
            pt2.X - tension3 * (pt3.X - pt1.X), pt2.Y - tension3 * (pt3.Y - pt1.Y),
            pt2.X, pt2.Y);
    }

    /// <summary>
    /// Appends the content of a GraphicsPath object.
    /// </summary>
    internal void AppendPath(CoreGraphicsPath path)
    {
        AppendPath(path.PathPoints, path.PathTypes);
    }

    // From GDI+ documentation:
    private const byte PathPointTypeStart = 0; // move
    private const byte PathPointTypeLine = 1; // line
    private const byte PathPointTypeBezier = 3; // default Bezier (= cubic Bezier)
    private const byte PathPointTypePathTypeMask = 0x07; // type mask (lowest 3 bits).
    private const byte PathPointTypeCloseSubpath = 0x80; // closed flag

    private void AppendPath(XPoint[] points, Byte[] types)
    {
        const string format = Config.SignificantFigures4;
        var count = points.Length;
        if (count == 0)
            return;

        for (var idx = 0; idx < count; idx++)
        {
            var type = types[idx];
            switch (type & PathPointTypePathTypeMask)
            {
                case PathPointTypeStart:
                    AppendFormatPoint("{0:" + format + "} {1:" + format + "} m\n", points[idx].X, points[idx].Y);
                    break;

                case PathPointTypeLine:
                    AppendFormatPoint("{0:" + format + "} {1:" + format + "} l\n", points[idx].X, points[idx].Y);
                    AppendCloseSubpathIfMarked(type);
                    break;

                case PathPointTypeBezier:
                    Debug.Assert(idx + 2 < count);
                    AppendFormat3Points(
                        "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format +
                        "} {5:" + format + "} c\n", points[idx].X, points[idx].Y,
                        points[++idx].X, points[idx].Y, points[++idx].X, points[idx].Y);
                    AppendCloseSubpathIfMarked(types[idx]);
                    break;
            }
        }
    }

    private void AppendCloseSubpathIfMarked(byte type)
    {
        if ((type & PathPointTypeCloseSubpath) != 0)
            Append("h\n");
    }

    internal void Append(string value)
    {
        _content.Append(value);
    }

    internal void AppendFormatArgs(string format, params object[] args)
    {
        foreach (var arg in args)
        {
            if (arg is double number && !IsWritable(number))
                throw NotAFiniteNumber(format, args);
        }

        _content.AppendFormat(CultureInfo.InvariantCulture, format, args);
    }

    internal void AppendFormatString(string format, string s)
    {
        _content.AppendFormat(CultureInfo.InvariantCulture, format, s);
    }

    internal void AppendFormatFont(string format, string s, double d)
    {
        if (!IsWritable(d))
            throw NotAFiniteNumber(format, s, d);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, s, d);
    }

    internal void AppendFormatInt(string format, int n)
    {
        _content.AppendFormat(CultureInfo.InvariantCulture, format, n);
    }

    internal void AppendFormatDouble(string format, double d)
    {
        if (!IsWritable(d))
            throw NotAFiniteNumber(format, d);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, d);
    }

    internal void AppendFormatPoint(string format, double x, double y)
    {
        var result = WorldToView(new XPoint(x, y));
        if (!IsWritable(result.X) || !IsWritable(result.Y))
            throw NotAFiniteNumber(format, result.X, result.Y);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, result.X, result.Y);
    }

    internal void AppendFormatRect(string format, double x, double y, double width, double height)
    {
        var point1 = WorldToView(new XPoint(x, y));
        if (!IsWritable(point1.X) || !IsWritable(point1.Y) || !IsWritable(width) || !IsWritable(height))
            throw NotAFiniteNumber(format, point1.X, point1.Y, width, height);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, point1.X, point1.Y, width, height);
    }

    internal void AppendFormat3Points(string format, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        var point1 = WorldToView(new XPoint(x1, y1));
        var point2 = WorldToView(new XPoint(x2, y2));
        var point3 = WorldToView(new XPoint(x3, y3));
        if (!IsWritable(point1.X) || !IsWritable(point1.Y) || !IsWritable(point2.X)
            || !IsWritable(point2.Y) || !IsWritable(point3.X) || !IsWritable(point3.Y))
        {
            throw NotAFiniteNumber(format,
                point1.X, point1.Y, point2.X, point2.Y, point3.X, point3.Y);
        }

        _content.AppendFormat(CultureInfo.InvariantCulture, format, point1.X, point1.Y, point2.X, point2.Y, point3.X,
            point3.Y);
    }

    internal void AppendFormat(string format, XPoint point)
    {
        var result = WorldToView(point);
        if (!IsWritable(result.X) || !IsWritable(result.Y))
            throw NotAFiniteNumber(format, result.X, result.Y);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, result.X, result.Y);
    }

    internal void AppendFormat(string format, double x, double y, string s)
    {
        var result = WorldToView(new XPoint(x, y));
        if (!IsWritable(result.X) || !IsWritable(result.Y))
            throw NotAFiniteNumber(format, result.X, result.Y, s);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, result.X, result.Y, s);
    }

    internal void AppendFormatImage(string format, double x, double y, double width, double height, string name)
    {
        var result = WorldToView(new XPoint(x, y));
        if (!IsWritable(result.X) || !IsWritable(result.Y) || !IsWritable(width) || !IsWritable(height))
            throw NotAFiniteNumber(format, result.X, result.Y, width, height, name);

        _content.AppendFormat(CultureInfo.InvariantCulture, format, result.X, result.Y, width, height, name);
        _painted = true;
    }

    /// <summary>
    /// Whether a number can be written into a content stream at all.
    /// </summary>
    /// <remarks>
    /// PDF has no syntax for NaN or for infinity. Writing one produces an operand a viewer cannot
    /// parse, and a viewer's response to that is to stop drawing - silently, and usually for the
    /// rest of the content stream rather than for the one operator. A page that arrives blank is
    /// the symptom, which is a very long way from the cause.
    /// </remarks>
    private static bool IsWritable(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    /// <summary>
    /// Refuses a number on a path that assembles its operator as text rather than formatting it,
    /// and so cannot be checked on the way through one of the Append methods.
    /// </summary>
    internal static void EnsureWritable(double value, string writing)
    {
        if (!IsWritable(value))
            throw RefuseOperator(writing);
    }

    /// <summary>
    /// The refusal, quoting the operator that was about to be written.
    /// </summary>
    /// <remarks>
    /// Formatting the doomed operator into the message is the whole value of this: "NaN NaN m"
    /// names the operator, and the position of the NaN among the operands says which coordinate
    /// went wrong. This is only reached on the way to throwing, so it costs nothing to draw with.
    /// </remarks>
    private static InvalidOperationException NotAFiniteNumber(string format, params object[] args)
    {
        string operatorText;
        try
        {
            // Numbers only. The show-text operators are assembled elsewhere and handed here whole,
            // so a string operand is a run of the document's own text - and this message names an
            // exception that a caller will log. The numbers are what the message exists to carry.
            var withoutText = new object[args.Length];
            for (var idx = 0; idx < args.Length; idx++)
                withoutText[idx] = args[idx] is string ? "..." : args[idx];

            operatorText = string.Format(CultureInfo.InvariantCulture, format, withoutText).Trim();
        }
        catch (FormatException)
        {
            // The message is a diagnostic, not a contract. If the format and the arguments
            // disagree, the refusal still has to happen.
            operatorText = format.Trim();
        }

        return RefuseOperator(operatorText);
    }

    private static InvalidOperationException RefuseOperator(string operatorText) =>
        new(
            $"Cannot write \"{operatorText}\" into a content stream: an operand is not a finite "
            + "number. PDF cannot express NaN or infinity, and a viewer handed one stops drawing "
            + "rather than complaining, so the page arrives blank or half-finished with nothing to "
            + "say why. Either a coordinate passed to the drawing call was already not a number, or "
            + "a transform made it one - a scale derived from a range of zero width divides by zero "
            + "and turns every point that goes through it into NaN.");

    private void AppendStrokeFill(XPen pen, XBrush brush, XFillMode fillMode, bool closePath)
    {
        if (closePath)
            _content.Append("h ");

        Paint(PaintOperator(pen != null, brush != null, fillMode == XFillMode.Winding));
    }

    /// <summary>
    /// Writes an operator that paints, or several that end in one.
    /// </summary>
    private void Paint(string operators)
    {
        _content.Append(operators);
        _painted = true;
    }

    /// <summary>
    /// Whether anything was painted in the content being written since it began, or since the last
    /// sequence of an element was opened in it. State operators and artifact brackets do not count.
    /// </summary>
    private bool _painted;

    /// <summary>
    /// The operator that paints the current path: stroked, filled, or both. Without a pen the path
    /// is filled whether or not there is a brush.
    /// </summary>
    private static string PaintOperator(bool strokes, bool fills, bool winding)
    {
        if (!strokes)
            return winding ? "f\n" : "f*\n";
        if (!fills)
            return "S\n";
        return winding ? "B\n" : "B*\n";
    }

    #endregion

    // --------------------------------------------------------------------------------------------

    #region Realizing graphical state

    /// <summary>
    /// Initializes the default view transformation, i.e. the transformation from the user page
    /// space to the PDF page space.
    /// </summary>
    private void BeginPage()
    {
        if (_gfxState.Level != GraphicsStackLevelInitial)
            return;

        // Flip page horizontally and mirror text.

        // PDF uses a standard right-handed Cartesian coordinate system with the y axis directed up
        // and the rotation counterclockwise. Windows uses the opposite convertion with y axis
        // directed down and rotation clockwise. When I started with PdfPinata I flipped pages horizontally
        // and then mirrored text to compensate the effect that the fipping turns text upside down.
        // I found this technique during analysis of PDF documents generated with PDFlib. Unfortunately
        // this technique leads to several problems with programms that compose or view PDF documents
        // generated with PdfPinata.
        // In PDFsharp 1.4 I implement a revised technique that does not need text mirroring any more.

        DefaultViewMatrix = new XMatrix();
        if (_gfx.PageDirection == XPageDirection.Downwards)
            BeginPageDownwards();
        else
            BeginPageUpwards();
    }

    /// <summary>
    /// The cm operator the default view transformation is written with.
    /// </summary>
    private const string DefaultViewCmFormat =
        "{0:" + Config.SignificantFigures7 + "} {1:" + Config.SignificantFigures7 + "} {2:" + Config.SignificantFigures7 +
        "} {3:" + Config.SignificantFigures7 + "} {4:" + Config.SignificantFigures7 + "} {5:" + Config.SignificantFigures7 +
        "} cm ";

    /// <summary>
    /// Sets up a page whose y axis runs down it, which is the flipped one and the one that has to
    /// allow for the sheet around a trimmed page.
    /// </summary>
    private void BeginPageDownwards()
    {
        var trimOffset = TakeSheetIntoAccount();
        ScaleDefaultViewToPageUnit();

        if (trimOffset != new XPoint())
        {
            Debug.Assert(_gfx.PageUnit == XGraphicsUnit.Point,
                "With TrimMargins set the page units must be Point. Ohter cases nyi.");
            DefaultViewMatrix.TranslatePrepend(trimOffset.X, -trimOffset.Y);
        }

        // Save initial graphic state.
        SaveState();

        // Turn the page the way the viewer will show it, so that the origin is the
        // corner the reader sees first. It has to be concatenated before the matrix
        // below, because that one still works in the units of the caller.
        AppendPageRotation();

        // Set default page transformation, if any.
        if (DefaultViewMatrix.IsIdentity)
            return;

        Debug.Assert(_gfxState.RealizedCtm.IsIdentity);
        var cm = DefaultViewMatrix.GetElements();
        AppendFormatArgs(DefaultViewCmFormat, cm[0], cm[1], cm[2], cm[3], cm[4], cm[5]);
    }

    /// <summary>
    /// Sets up a page whose y axis runs up it, as PDF's own does. The transformation is written
    /// even when it is the identity.
    /// </summary>
    private void BeginPageUpwards()
    {
        ScaleDefaultViewToPageUnit();

        // Save initial graphic state.
        SaveState();
        AppendPageRotation();
        // Set page transformation.
        var cm = DefaultViewMatrix.GetElements();
        AppendFormat3Points(DefaultViewCmFormat, cm[0], cm[1], cm[2], cm[3], cm[4], cm[5]);
    }

    /// <summary>
    /// Takes the trim box into account: sets the page height the y axis is flipped about and
    /// answers how far the page's corner lies from the sheet's, which is nothing for a page with
    /// no trim margins.
    /// </summary>
    private XPoint TakeSheetIntoAccount()
    {
        PageHeightPt = VisiblePageSize.Height;
        if (Page == null || !Page.TrimMargins.AreSet)
            return new XPoint();

        // The sheet is the page plus the bleed plus the room for printer's marks, and
        // the origin is the corner of the page rather than of the sheet. Both come
        // from the page so that this and XGraphics.Initialize cannot disagree.
        PageHeightPt += Page.SheetExtraHeight;
        return Page.SheetOffset;
    }

    /// <summary>
    /// Scales the default view transformation from the caller's page units to points.
    /// </summary>
    private void ScaleDefaultViewToPageUnit()
    {
        switch (_gfx.PageUnit)
        {
            case XGraphicsUnit.Point:
                // Factor is 1.
                break;

            case XGraphicsUnit.Presentation:
                DefaultViewMatrix.ScalePrepend(XUnit.PresentationFactor);
                break;

            case XGraphicsUnit.Inch:
                DefaultViewMatrix.ScalePrepend(XUnit.InchFactor);
                break;

            case XGraphicsUnit.Millimeter:
                DefaultViewMatrix.ScalePrepend(XUnit.MillimeterFactor);
                break;

            case XGraphicsUnit.Centimeter:
                DefaultViewMatrix.ScalePrepend(XUnit.CentimeterFactor);
                break;
        }
    }

    /// <summary>
    /// Concatenates the matrix that maps the page as the viewer shows it onto the page as it is
    /// stored, undoing the /Rotate entry of the page. Without it everything drawn on a rotated
    /// page ends up turned, and on a page rotated by 90 or 270 degrees it is also displaced,
    /// because such a page reports the width and the height the viewer shows, not the ones the
    /// media box holds.
    /// </summary>
    private void AppendPageRotation()
    {
        var rotation = PageRotationMatrix();
        if (rotation.IsIdentity)
            return;

        const string format = Config.SignificantFigures7;
        var cm = rotation.GetElements();
        AppendFormatArgs(
            "{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" +
            format + "} cm ",
            cm[0], cm[1], cm[2], cm[3], cm[4], cm[5]);
    }

    /// <summary>
    /// Gets the matrix that turns the page the way the viewer shows it. The corners of the
    /// visible page are mapped onto the corners of the media box that the /Rotate entry sends
    /// them to.
    /// </summary>
    private XMatrix PageRotationMatrix()
    {
        var mediaBox = StoredPageSize;
        return PageRotation switch
        {
            90 => new XMatrix(0, 1, -1, 0, mediaBox.Width, 0),
            180 => new XMatrix(-1, 0, 0, -1, mediaBox.Width, mediaBox.Height),
            270 => new XMatrix(0, -1, 1, 0, 0, mediaBox.Height),
            _ => new XMatrix()
        };
    }

    /// <summary>
    /// Gets the /Rotate entry of the page, normalized to 0, 90, 180 or 270.
    /// </summary>
    private int PageRotation
    {
        get
        {
            if (Page == null)
                return 0;
            var rotation = Page.Rotate % 360;
            return rotation < 0 ? rotation + 360 : rotation;
        }
    }

    /// <summary>
    /// The extended graphics state that takes a gradient's soft mask off again, made once per
    /// page or form so that the reset is one resource however many gradients ask for it.
    /// </summary>
    internal PdfExtGState NoSoftMaskState
    {
        get
        {
            if (field == null)
            {
                field = new PdfExtGState(Owner);
                field.Elements.SetName(PdfExtGState.Keys.SMask, "/None");
            }

            return field;
        }
    }

    /// <summary>
    /// Gets the size of this page or form as it is written to the file. It is the area drawing
    /// ends up in, before the viewer turns the page.
    /// </summary>
    internal XSize StoredPageSize => Page != null ? Page.StoredSize : Form.Size;

    /// <summary>
    /// Gets the part of the default space of this page or form in which paint can be seen: the
    /// sheet the page is written on, or the box of the form.
    /// </summary>
    private XRect PaintableArea => Page != null ? Page.SheetArea : Form.ViewBox;

    /// <summary>
    /// The corners of every box that paint has to be inside to be seen, in the space of the content
    /// stream being written: the page or form, and the box of each scope the drawing is in.
    /// </summary>
    /// <remarks>
    /// The page is not one of them while a soft mask is recorded. A mask can be applied on another
    /// page, of another size, so only the bounds it is recorded in say what is seen of it.
    /// <para>
    /// A box whose place cannot be worked out, because a scope was opened under so extreme a scale
    /// that its matrix has no inverse, is left out. The repeats may then reach further than is seen, and
    /// never less far. The box of the innermost scope needs no inverse, so there is always one.
    /// </para>
    /// </remarks>
    internal List<XPoint[]> VisibleAreas()
    {
        var areas = new List<XPoint[]>();
        for (var scope = _redirection; scope != null; scope = scope.Outer)
        {
            AddCorners(areas, scope.Box, scope.ViewToForm);
            if (scope.RecordsSoftMask)
                return areas;
        }

        AddCorners(areas, PaintableArea, ViewToPage);
        return areas;
    }

    private void AddCorners(List<XPoint[]> areas, XRect box, XMatrix viewToBox)
    {
        XPoint[] corners = [box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft];
        if (viewToBox != ViewToContentStream)
        {
            if (!viewToBox.HasInverse)
                return;

            var boxToContentStream = viewToBox;
            boxToContentStream.Invert();
            boxToContentStream.Append(ViewToContentStream);
            boxToContentStream.Transform(corners);
        }

        areas.Add(corners);
    }

    /// <summary>
    /// The box of the space the content stream being written is in: that of the scope being drawn
    /// in, or the page or form.
    /// </summary>
    internal XRect ContentStreamBox => _redirection?.Box ?? PaintableArea;

    /// <summary>
    /// The corners, in view space, of a box holding what the drawing in progress paints, or null
    /// where that is not known.
    /// </summary>
    internal XPoint[] PaintedCorners() => _paintBounds is { } box
        ?
        [
            WorldToView(box.TopLeft), WorldToView(box.TopRight),
            WorldToView(box.BottomRight), WorldToView(box.BottomLeft)
        ]
        : null;

    private XRect? _paintBounds;

    /// <summary>
    /// The box a shape is stated by. A negative width or height is allowed, as PDF's own operators
    /// allow it.
    /// </summary>
    private static XRect BoundsOf(double x, double y, double width, double height) =>
        new(new XPoint(x, y), new XPoint(x + width, y + height));

    /// <summary>The box round a shape's points, which for a Bezier curve holds the curve.</summary>
    private static XRect? BoundsOf(XPoint[] points)
    {
        if (points.Length == 0)
            return null;

        double left = points[0].X, right = left, top = points[0].Y, bottom = top;
        foreach (var point in points)
        {
            left = Math.Min(left, point.X);
            right = Math.Max(right, point.X);
            top = Math.Min(top, point.Y);
            bottom = Math.Max(bottom, point.Y);
        }

        return new XRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The matrix from view space to the default space of the page or form: the view transformation
    /// with the turn of a rotated page concatenated after it, because that turn is written straight
    /// into the content stream rather than tracked as part of the graphics state.
    /// </summary>
    private XMatrix ViewToPage
    {
        get
        {
            var matrix = PageRotationMatrix();
            matrix.Prepend(DefaultViewMatrix);
            return matrix;
        }
    }

    /// <summary>
    /// Gets the size of this page or form as the viewer shows it, which is the size the caller
    /// draws on. It differs from the stored size when the page is turned by a quarter.
    /// </summary>
    private XSize VisiblePageSize => Page != null ? new XSize(Page.Width, Page.Height) : Form.Size;

    /// <summary>
    /// Ends the content stream: the text object, the marked content and the saved graphics states
    /// that are still open in it.
    /// </summary>
    private void EndPage() => EndWhatIsOpen(artifactFloor: 0, stateFloor: 0);

    /// <summary>
    /// Ends the text object, the marked-content sequences and the saved graphics states open in the
    /// content being written, innermost first, so that none of them ends inside another.
    /// </summary>
    /// <param name="artifactFloor">How many of the open artifacts belong to the content outside.</param>
    /// <param name="stateFloor">How many of the saved states belong to the content outside.</param>
    private void EndWhatIsOpen(int artifactFloor, int stateFloor)
    {
        BeginGraphicMode();

        while (true)
        {
            var artifact = _openArtifacts.Count > artifactFloor ? _openArtifacts.Peek() : null;
            var sequence = _openSequence?.Content == _content ? _openSequence : null;
            if (artifact == null && sequence == null)
                break;

            if (sequence == null || artifact?.Start > sequence.Start)
            {
                RestoreStatesAbove(artifact.StateDepth);
                EndArtifact();
            }
            else
            {
                RestoreStatesAbove(sequence.StateDepth);
                EndMarkedContent();
            }
        }

        RestoreStatesAbove(stateFloor);
    }

    private void RestoreStatesAbove(int depth)
    {
        while (_gfxStateStack.Count > depth)
            RestoreState();
    }

    /// <summary>
    /// Opens a marked-content sequence carrying the identifier that ties these marks to a structure
    /// element.
    /// </summary>
    /// <remarks>
    /// <para>
    /// In graphic mode, always. A <c>BDC</c> between <c>BT</c> and <c>ET</c> would nest a
    /// marked-content sequence inside a text object, which is legal in the grammar and wrong here:
    /// the sequence has to be able to contain the whole text object, not sit inside it.
    /// </para>
    /// <para>
    /// And the page has to have been begun first. <c>BeginPage</c> writes the opening <c>q</c> and
    /// the view matrix, and it runs on the first thing that draws — so a scope opened before
    /// anything had been drawn would have that <c>q</c> land inside it, while the matching <c>Q</c>
    /// is written by <c>EndPage</c> after the <c>EMC</c>. The two pairs would cross rather than
    /// nest, which is not allowed. Every <c>Realize</c> overload orders it this way already.
    /// </para>
    /// <para>
    /// The identifier is handed out here, because it counts within one content stream and this is
    /// what knows which is being written: the page's own, or the form of a redirection, which the
    /// structure tree then names with the mark (ISO 32000-1 14.7.4.2).
    /// </para>
    /// </remarks>
    /// <param name="element">The element the sequence belongs to.</param>
    /// <param name="removableIfEmpty">
    /// Whether the sequence may be taken back again if nothing is drawn inside it. True only for one
    /// resumed around a nested sequence: a paragraph whose last leaf is a link resumes after the link
    /// and is closed immediately, and an empty pair of operators there would put a content item into
    /// the tree covering no content at all. A sequence the caller opened is never taken back, empty
    /// or not - it is the caller's statement that something on the page belongs to that element, and
    /// silently dropping it is how an unopened scope comes to look like a balanced one. The one
    /// exception is <see cref="SuspendMarkedContent"/>, where the statement goes on in a form.
    /// </param>
    internal void BeginMarkedContent(PdfStructureElement element, bool removableIfEmpty = false) =>
        BeginSequence(new PdfContentStretch(element), removableIfEmpty);

    /// <summary>
    /// Opens a sequence of a stretch in the content being written: its first, or its next where
    /// a form came between and the stretch goes on in other content.
    /// </summary>
    private void BeginSequence(PdfContentStretch stretch, bool removableIfEmpty)
    {
        BeginPage();
        BeginGraphicMode();

        _openSequence = NewSequence(stretch, _redirection?.Form, _content, _content.Length, removableIfEmpty);
        _content.Append(_openSequence.Opening);
        _painted = false;
    }

    /// <summary>
    /// The next sequence of a stretch, whose opening operator the caller then writes at
    /// <paramref name="start"/>. The operator has the element's own <c>/ActualText</c> beside
    /// <c>/MCID</c> where <see cref="XGraphics"/> says this sequence is the one to carry it. A
    /// reader of the content stream alone, which never resolves the parent tree back to the
    /// element, then reads the same replacement a reader of the structure tree does. The element
    /// keeps its own <c>/ActualText</c> as well.
    /// </summary>
    private OpenSequence NewSequence(PdfContentStretch stretch, PdfFormXObject form, StringBuilder content,
        int start, bool removableIfEmpty)
    {
        var mcid = Owner.Structure.AddMarkedContent(Page, stretch, form);
        var opening = new StringBuilder(stretch.Element.Tag.Name).Append(" <</MCID ").Append(mcid);
        var actualText = _gfx.ActualTextForThisSequence(stretch.Element);
        CarriedActualText carried = null;
        if (actualText != null)
        {
            opening.Append(" /ActualText ");
            if (actualText.Length > 0)
                carried = new CarriedActualText(start + opening.Length, ActualTextLiteral(actualText));

            opening.Append(ActualTextLiteral(actualText));
        }

        opening.Append(">> BDC\n");
        return new OpenSequence(stretch, mcid, form, content, start, opening.ToString(), _gfxStateStack.Count,
            removableIfEmpty, carried);
    }

    /// <remarks>
    /// Null for the security handler: a string inside a content stream is not encrypted on its
    /// own, because the stream around it already is - the same reasoning the cluster path beside
    /// this one uses for the same call.
    /// </remarks>
    private static string ActualTextLiteral(string actualText) =>
        PdfEncoders.ToStringLiteral(actualText, PdfStringEncoding.Unicode, null);

    /// <summary>
    /// Closes a sequence in the content it was opened in. One that carries its element's
    /// replacement text and painted nothing gives the text up, so that the element's first
    /// sequence that does paint carries it.
    /// </summary>
    private void WriteEnd(OpenSequence sequence, bool painted)
    {
        sequence.Content.Append("EMC\n");
        if (sequence.Carried is not { } carried)
            return;

        if (painted)
        {
            _paintedNothing.Remove(sequence.Element);
            return;
        }

        var empty = ActualTextLiteral("");
        sequence.Content.Replace(carried.Literal, empty, carried.Start, carried.Literal.Length);
        foreach (var artifact in _openArtifacts)
        {
            if (artifact.Content == sequence.Content && artifact.Start > carried.Start)
                artifact.Start += empty.Length - carried.Literal.Length;
        }

        _gfx.ActualTextWasTakenBack(sequence.Element);
        _paintedNothing.TryAdd(sequence.Element, sequence);
    }

    /// <summary>
    /// Puts the replacement text of each element that painted nothing at all back on its first
    /// sequence. Only once nothing more can be drawn is it known which those are.
    /// </summary>
    private void RestoreActualTextOfWhatPaintedNothing()
    {
        var empty = ActualTextLiteral("");

        // Last first, so that the positions of those still to come stay right.
        foreach (var sequence in _paintedNothing.Values.OrderByDescending(sequence => sequence.Start))
        {
            sequence.Content.Replace(empty, sequence.Carried.Literal, sequence.Carried.Start, empty.Length);
            sequence.Form?.SetStreamContent(PdfEncoders.RawEncoding.GetBytes(sequence.Content.ToString()),
                Owner.Options.CompressContentStreams);
        }
    }

    /// <summary>
    /// The first sequence of each element that has replacement text and has painted nothing yet.
    /// </summary>
    private readonly Dictionary<PdfStructureElement, OpenSequence> _paintedNothing = [];

    /// <summary>
    /// The replacement text of an element as a sequence of it was opened with.
    /// </summary>
    /// <param name="Start">Where in the content the text begins.</param>
    /// <param name="Literal">The text as written, its delimiters included.</param>
    private sealed record CarriedActualText(int Start, string Literal);

    /// <summary>
    /// The structural sequence that is open. There is never more than one, in the page's content
    /// and every form's together, because one is suspended before another opens.
    /// </summary>
    /// <param name="Stretch">
    /// The stretch of its element's content the sequence is part of. A sequence that goes on
    /// from this one in other content is part of the same stretch.
    /// </param>
    /// <param name="Mcid">Its identifier in the content it was opened in.</param>
    /// <param name="Form">The form whose content it was opened in, or null for the page's own.</param>
    /// <param name="Content">The content it was opened in, which need not be the one being written.</param>
    /// <param name="Start">Where in <paramref name="Content"/> its opening operator begins.</param>
    /// <param name="Opening">The opening operator.</param>
    /// <param name="StateDepth">How many graphics states were saved when it was opened.</param>
    /// <param name="RemovableIfEmpty">Whether it is taken back if nothing is drawn inside it.</param>
    /// <param name="Carried">
    /// The element's replacement text where it was opened with it, and null where it was not: the
    /// element has none, or a sequence before this one carries it.
    /// </param>
    private sealed record OpenSequence(PdfContentStretch Stretch, int Mcid, PdfFormXObject Form,
        StringBuilder Content, int Start, string Opening, int StateDepth, bool RemovableIfEmpty,
        CarriedActualText Carried)
    {
        public PdfStructureElement Element => Stretch.Element;

        /// <summary>Whether nothing has been written to the content since the sequence opened.</summary>
        public bool HoldsNothing => Content.Length == Start + Opening.Length;
    }

    private OpenSequence _openSequence;

    /// <summary>
    /// Ends the open structural sequence because another one is about to open, so that no content
    /// lies inside two of them.
    /// </summary>
    /// <remarks>
    /// The open sequence may be in content outside the form being written. Each form opened since
    /// was then going to be painted inside it and belong to its element whole. A form that holds
    /// marks of its own may not be painted inside a sequence (ISO 32000-1 14.7.4.2), so the
    /// sequence ends where it is and what those forms have drawn so far becomes a sequence in
    /// each. They are the same stretch of the element's content, so their content items stand
    /// with the suspended one, before any kid the element has gained while it was open.
    /// <see cref="EndRedirect"/> opens the element's next sequence after each form is painted.
    /// <para>
    /// Where the sequence held nothing when the first of those forms opened, everything in its
    /// scope so far was drawn in the forms. It is then taken back, whoever opened it, and the
    /// stretch starts in the form.
    /// </para>
    /// </remarks>
    internal void SuspendMarkedContent()
    {
        var suspended = _openSequence;
        if (suspended == null)
            return;

        if (suspended.Content == _content)
        {
            EndMarkedContent();
            return;
        }

        _openSequence = null;
        BeginGraphicMode();

        var formsSince = new Stack<(Redirection Redirection, StringBuilder Content, bool Painted)>();
        var innermost = _redirection;
        var content = _content;
        var painted = _painted;
        while (content != suspended.Content)
        {
            formsSince.Push((innermost, content, painted));
            content = innermost.OuterContent;
            painted = innermost.OuterPainted;
            innermost = innermost.Outer;
        }

        if (!(formsSince.Peek().Redirection.OpenedInASequenceHoldingNothing && TakeBack(suspended)))
            WriteEnd(suspended, painted);

        // Outermost first, which is the order it was drawn in.
        foreach (var (redirection, drawn, drawnPainted) in formsSince)
        {
            if (drawn.Length == 0)
                continue;

            var sequence = NewSequence(suspended.Stretch, redirection.Form, drawn, 0, removableIfEmpty: false);
            drawn.Insert(0, sequence.Opening);
            WriteEnd(sequence, drawnPainted);
        }
    }

    /// <summary>
    /// Takes back a sequence that marks nothing: its content item and identifier from the tree,
    /// then its opening operator from the content, and lets the element's next sequence carry the
    /// replacement text this one did.
    /// </summary>
    /// <returns>
    /// False when the tree keeps the mark. The operator is then still in the content, where the
    /// tree says it is, and the sequence has to be ended like any other.
    /// </returns>
    private bool TakeBack(OpenSequence sequence)
    {
        if (!Owner.Structure.RemoveMarkedContent(Page, sequence.Stretch, sequence.Mcid, sequence.Form))
            return false;

        sequence.Content.Remove(sequence.Start, sequence.Opening.Length);
        if (sequence.Carried != null)
            _gfx.ActualTextWasTakenBack(sequence.Element);

        return true;
    }

    /// <summary>
    /// Opens an artifact sequence: content that is on the page but is not part of what the page
    /// says — a running head, a folio, a rule, the shading behind a table.
    /// </summary>
    /// <remarks>
    /// This matters as much as tagging the real content does. Everything on a page is either
    /// content or an artifact, and something that is neither is a PDF/UA failure, so marking the
    /// furniture is half the rule rather than a tidiness measure.
    /// </remarks>
    /// <summary>
    /// Opens the <c>/Tx BMC</c> sequence that marks the text of a form field's appearance.
    /// </summary>
    internal void BeginVariableText()
    {
        BeginPage();
        BeginGraphicMode();
        _content.Append("/Tx BMC\n");
    }

    /// <summary>
    /// Closes the sequence <see cref="BeginVariableText"/> opened, after any text object in it.
    /// </summary>
    internal void EndVariableText()
    {
        BeginPage();
        BeginGraphicMode();
        _content.Append("EMC\n");
    }

    internal void BeginArtifact()
    {
        BeginPage();
        BeginGraphicMode();
        _openArtifacts.Push(new OpenArtifact(_content, _content.Length, _gfxStateStack.Count));
        _content.Append(ArtifactPrologue);
    }

    /// <summary>
    /// Closes the open structural sequence, which is in the content being written, or takes it
    /// back when it may be and nothing was drawn inside it.
    /// </summary>
    internal void EndMarkedContent()
    {
        var sequence = _openSequence;
        if (sequence == null)
            return;

        _openSequence = null;
        BeginPage();
        BeginGraphicMode();

        if (!(sequence.RemovableIfEmpty && sequence.HoldsNothing && TakeBack(sequence)))
            WriteEnd(sequence, _painted);
    }

    /// <summary>
    /// Closes the innermost artifact sequence, or takes it back if nothing was drawn inside it.
    /// </summary>
    /// <remarks>
    /// Taking it back matters because of who opens these. Automatic tagging wraps the decoration of
    /// every paragraph — its shading and its borders — in an artifact scope, and the overwhelming
    /// majority of paragraphs have neither, so an empty <c>/Artifact BMC EMC</c> pair per paragraph
    /// would be the single largest thing tagging added to a document and would mean nothing.
    /// <para>
    /// Safe because the test is exact. If anything at all was appended since the <c>BMC</c> — even
    /// the <c>ET</c> that closing a text object writes — the lengths differ and the pair stands. So
    /// a scope is only ever rewound when the bytes between its ends are none.
    /// </para>
    /// </remarks>
    internal void EndArtifact()
    {
        BeginPage();
        BeginGraphicMode();

        if (_openArtifacts.Count > 0)
        {
            var start = _openArtifacts.Pop().Start;
            if (start + ArtifactPrologue.Length == _content.Length)
            {
                _content.Length = start;
                return;
            }
        }

        _content.Append("EMC\n");
    }

    private const string ArtifactPrologue = "/Artifact BMC\n";

    /// <param name="Content">The content it was opened in.</param>
    /// <param name="Start">
    /// Where its opening operator begins in the content, so that an empty one can be undone.
    /// </param>
    /// <param name="StateDepth">How many graphics states were saved when it was opened.</param>
    private sealed record OpenArtifact(StringBuilder Content, int Start, int StateDepth)
    {
        public int Start { get; set; } = Start;
    }

    private readonly Stack<OpenArtifact> _openArtifacts = new();

    internal void BeginGraphicMode()
    {
        if (_streamMode == StreamMode.Graphic)
            return;

        if (_streamMode == StreamMode.Text)
            _content.Append("ET\n");

        _streamMode = StreamMode.Graphic;
    }

    /// <summary>
    /// Begins the graphic mode (i.e. ends the text mode).
    /// </summary>
    internal void BeginTextMode()
    {
        if (_streamMode == StreamMode.Text)
            return;

        _streamMode = StreamMode.Text;
        _content.Append("BT\n");
        // Text matrix is empty after BT
        _gfxState.RealizedTextPosition = new XPoint();
        _gfxState.RealizedTextSkew = 0;
    }

    private StreamMode _streamMode;

    /// <summary>
    /// Whether a fill and a stroke have to be painted one after the other, because one of them is a
    /// translucent gradient. Its soft mask would cover both of what one operator paints.
    /// </summary>
    private static bool NeedASoftMaskEach(XPen pen, XBrush brush)
    {
        return pen != null && brush != null && (IsMasked(pen.Brush) || IsMasked(brush));

        static bool IsMasked(XBrush paint) =>
            paint is XBaseGradientBrush gradient && PdfGradientSoftMask.NeedsMask(gradient);
    }

    /// <summary>
    /// Makes the specified pen and brush to the current graphics objects.
    /// </summary>
    private void Realize(XPen pen, XBrush brush, XRect? bounds = null)
    {
        // A stroke reaches beyond its path: by half its width, and at a mitred corner by as much
        // as the miter limit times that. PDF's own limit is 10.
        if (bounds is { } box && pen != null)
        {
            var reach = pen.Width * Math.Max(10, pen.MiterLimit) / 2;
            box.Inflate(reach, reach);
            bounds = box;
        }

        BeginPage();
        BeginGraphicMode();
        RealizeTransform();
        _gfxState.RealizeBlendMode();

        _paintBounds = bounds;
        try
        {
            if (pen != null)
                _gfxState.RealizePen(pen, ColorMode); // page.document.Options.ColorMode);

            if (brush != null)
            {
                // Render mode is 0 except for bold simulation.
                _gfxState.RealizeBrush(brush, ColorMode, 0, 0); // page.document.Options.ColorMode);
            }
        }
        finally
        {
            // Text states no bounds of its own, so it must not find the last shape's here.
            _paintBounds = null;
        }
    }

    /// <summary>
    /// Makes the specified pen to the current graphics object.
    /// </summary>
    private void Realize(XPen pen, XRect? bounds = null)
    {
        Realize(pen, null, bounds);
    }

    /// <summary>
    /// Makes the specified font and brush to the current graphics objects.
    /// </summary>
    private void Realize(XFont font, XBrush brush, XPen pen, XBoldSimulation boldSimulation, XStringFormat format,
        TextPass pass)
    {
        BeginPage();
        RealizeTransform();

        // Text knockout, on by default, stops the glyphs of one text object blending with each
        // other, so a string drawn in a blend mode, or next after one, has a text object to itself.
        if (_gfx.AssignedBlendMode != null
            && (_gfx.BlendMode != XBlendMode.Normal || _gfxState.RealizedBlendMode != XBlendMode.Normal))
            BeginGraphicMode();

        _gfxState.RealizeBlendMode();
        BeginTextMode();
        _gfxState.RealizeFont(font, brush, pen, boldSimulation, format, pass);
    }

    /// <summary>
    /// Encodes a run of glyph identifiers as the hexadecimal string a Tj or a TJ array takes.
    /// </summary>
    private static string GlyphRunToHexString(string glyphs)
    {
        var bytes = PdfEncoders.RawUnicodeEncoding.GetBytes(glyphs);
        bytes = PdfEncoders.FormatStringLiteral(bytes, true, false, true, null);
        return PdfEncoders.RawEncoding.GetString(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// The show-text operators for a whole string, one segment at a time in the order the segments
    /// are drawn.
    /// </summary>
    /// <remarks>
    /// PDF has no notion of direction: a show-text operator paints glyphs at the pen and moves the
    /// pen along. So drawing the segments back to back in visual order is all reordering takes, and
    /// a string of one segment - which is nearly all of them - produces exactly the operator it
    /// produced before there were segments at all.
    /// </remarks>
    private static string ShowTextOperators(string text, ShapedText shaped, XFont font, XStringFormat format,
        CMapInfo meanings)
    {
        var segments = shaped.Segments;
        if (segments.Count == 1)
            return SegmentOperators(segments[0].TextIn(text), segments[0].Run, font, format, meanings);

        var parts = new StringBuilder();
        for (var idx = 0; idx < segments.Count; idx++)
        {
            if (idx > 0)
                parts.Append('\n');
            parts.Append(SegmentOperators(segments[idx].TextIn(text), segments[idx].Run, font, format, meanings));
        }

        return parts.ToString();
    }

    /// <summary>
    /// The show-text operators for a string some of which is drawn with another face, with the
    /// <c>Tf</c> that selects each face written between them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Selecting a font does not move the pen, so a <c>Tf</c> can go between two show operators and
    /// the second carries on exactly where the first stopped. That is the whole mechanism: the
    /// segments are already in the order they are drawn and already carry the face each was shaped
    /// against.
    /// </para>
    /// <para>
    /// The face the caller asked for is selected again at the end, whether or not it was the last
    /// one used, so that <see cref="PdfGraphicsState"/> goes on being right about what the content
    /// stream has selected. The alternative - telling the graphics state what happened - is one
    /// more thing to keep in step and buys one <c>Tf</c> on the rare string that needed a fallback
    /// at all.
    /// </para>
    /// <para>
    /// Style simulation <em>is</em> reconsidered per face, which is why the rendering mode and the
    /// character spacing are written per segment here. A caller whose primary face has no bold file
    /// gets bold simulated - stroked and widened - but a fallback that has a real bold does not,
    /// and used to be stroked and widened anyway for no better reason than that the face beside it
    /// needed it. The stroking colour and width are realized once, before any of this, for whichever
    /// faces turn out to need them; only the mode and the spacing vary here, and both are text state
    /// that costs one short operator to change.
    /// </para>
    /// <para>
    /// Both are put back to what <see cref="PdfGraphicsState"/> believes before this returns, for
    /// the same reason the face is: this writes into the middle of a content stream that the
    /// graphics state goes on keeping track of, and a state that has been lied to writes the wrong
    /// thing for the next string rather than for this one, which is far harder to find.
    /// <see cref="Drawing.FontHelper.BoldSimulationSpacing"/> is the one rule the measuring path
    /// reads too, so a line is drawn at the width it was laid out at.
    /// </para>
    /// </remarks>
    private string FallenBackTextOperators(string text, ShapedText shaped, XFont font, XBrush brush,
        XPen pen, XStringFormat format, TextPass pass)
    {
        const string sizeFormat = Config.SignificantFigures3;

        var parts = new StringBuilder();
        var selected = font;

        // What the graphics state believes the stream has been told, and so what has to be true
        // again by the end of it.
        var stateMode = _gfxState.RealizedRenderingMode;
        var stateCharSpace = _gfxState.RealizedCharSpace;
        var mode = stateMode;
        var charSpace = stateCharSpace;
        var namesClusters = NamesClusters(pass);

        foreach (var segment in shaped.Segments)
        {
            var name = GetFontName(segment.Font, out var pdfFont);

            // Whether this face is having its boldness simulated, which decides both whether its
            // glyphs are stroked as well as filled and how far apart they sit.
            var wantedMode = PdfGraphicsState.TextRenderingMode(
                brush, pen, FontHelper.SimulatesBold(segment.Font), pass);
            var wantedCharSpace =
                format.CharacterSpacing + FontHelper.BoldSimulationSpacing(segment.Font);

            mode = AppendRenderingModeChange(parts, mode, wantedMode);
            charSpace = AppendCharSpaceChange(parts, charSpace, wantedCharSpace);

            if (!ReferenceEquals(segment.Font, selected))
            {
                parts.AppendFormat(CultureInfo.InvariantCulture,
                    "{0} {1:" + sizeFormat + "} Tf\n", name, segment.Font.Size);
                selected = segment.Font;
            }

            var of = segment.TextIn(text);
            pdfFont.AddShapedRun(segment.Run, of);
            parts.Append(SegmentOperators(of, segment.Run, segment.Font, format,
                namesClusters ? pdfFont.CMapInfo : null));
            parts.Append('\n');
        }

        AppendRenderingModeChange(parts, mode, stateMode);
        AppendCharSpaceChange(parts, charSpace, stateCharSpace);

        if (!ReferenceEquals(selected, font))
        {
            parts.AppendFormat(CultureInfo.InvariantCulture,
                "{0} {1:" + sizeFormat + "} Tf", GetFontName(font, out _), font.Size);
        }

        return parts.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Writes a "Tr" when the text rendering mode wanted is not the current one. Answers the mode in
    /// force afterwards.
    /// </summary>
    private static int AppendRenderingModeChange(StringBuilder parts, int current, int wanted)
    {
        if (wanted == current)
            return current;

        parts.AppendFormat(CultureInfo.InvariantCulture, "{0} Tr\n", wanted);
        return wanted;
    }

    /// <summary>
    /// Writes a "Tc" when the character spacing wanted is not the current one. Answers the spacing
    /// in force afterwards.
    /// </summary>
    private static double AppendCharSpaceChange(StringBuilder parts, double current, double wanted)
    {
        const string numberFormat = Config.SignificantFigures3;

#pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (wanted == current)
#pragma warning restore S1244
            return current;

        parts.AppendFormat(CultureInfo.InvariantCulture,
            "{0:" + numberFormat + "} Tc\n", wanted);
        return wanted;
    }

    /// <summary>
    /// The show-text operators for one shaped run: the glyphs, the room a word spacing asks for
    /// after every space, and the displacements a shaper asked for to place its glyphs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A run with nothing to say beyond its glyphs is still a plain <c>Tj</c>, which is what every
    /// run was before there was a shaper and what nearly every run still is. The rest of this is
    /// what the other cases cost.
    /// </para>
    /// <para>
    /// A number in a TJ array moves the pen back by n/1000 of the font size. That one mechanism
    /// pays for both of the horizontal cases: the number that buys one word spacing is
    /// <c>-wordSpacing * 1000 / size</c>, and a glyph a shaper wants drawn <c>dx</c> to the right
    /// of the pen is written as <c>-dx</c> before it and <c>+dx</c> after, so that it is displaced
    /// without the run growing. The horizontal scaling multiplies that displacement and the one Tw
    /// produces alike, so it cancels and is not compensated for here.
    /// </para>
    /// <para>
    /// A vertical displacement has no such mechanism, and needs <c>Ts</c>, which is text state
    /// rather than an operand - so a run whose glyphs sit at different heights has to be shown in
    /// one piece per height. <c>Ts</c> is <b>not</b> zero on entry:
    /// <see cref="PdfGraphicsState.RealizeFont"/> has already written
    /// <see cref="XStringFormat.TextRise"/> there and believes it is still there. So a glyph a
    /// shaper wants raised is raised from that rise rather than from the baseline, and the rise is
    /// put back to it rather than to zero - otherwise a superscript containing an attached mark
    /// draws the mark at the wrong height, and every string drawn after it loses its rise
    /// altogether because the graphics state has been lied to.
    /// </para>
    /// </remarks>
    /// <param name="text">The text the run was shaped from.</param>
    /// <param name="run">The glyphs to show.</param>
    /// <param name="font">The font they are shown in.</param>
    /// <param name="format">The word spacing and the rise the text is drawn with.</param>
    /// <param name="meanings">
    /// What <c>/ToUnicode</c> says the font's glyphs stand for, or null where the clusters are not to
    /// say which characters they are.
    /// </param>
    private static string SegmentOperators(string text, ShapedRun run, XFont font, XStringFormat format,
        CMapInfo meanings)
    {
        var glyphs = TextShaping.GlyphIds(run);
        var first = meanings != null ? FirstClusterToName(text, run, 0, meanings) : -1;

        // A glyph for every character that says which it is, which is nearly every run of text drawn
        // without a shaper and nearly every Latin run drawn with one. Straight through, in one piece.
        return first < 0
            ? PlacedOperators(text, run, glyphs, font, format, 0, run.Glyphs.Count)
            : NamedClusterOperators(text, run, glyphs, font, format, first, meanings);
    }

    /// <summary>
    /// Whether the clusters of text shown now say which characters they are.
    /// </summary>
    /// <remarks>
    /// Not where a sequence already says it for everything in it: PDFium, poppler and this library's
    /// own extractor each read a declaration inside another as more text, or as the only text.
    /// </remarks>
    private bool NamesClusters(TextPass pass) =>
        pass != TextPass.Stroke
        && _openSequence?.Element.Elements.ContainsKey(PdfStructureElement.Keys.ActualText) != true;

    /// <summary>
    /// The operators for a run holding clusters that <c>/ToUnicode</c> does not speak for, with each
    /// such cluster wrapped in a marked-content sequence saying which characters it stands for.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>/ToUnicode</c> cannot say it. It speaks for one glyph at a time, so every glyph of a
    /// cluster is given all of the cluster's characters, and a reader taking them in turn reads the
    /// cluster once per glyph. Nor can it give one glyph two meanings, and a face may draw two letters
    /// with one glyph: <see cref="CMapInfo.SpeaksFor"/> says which of them it gets right. The
    /// sequence says it once for all of them, and says it to assistive technology as well. The two
    /// have to agree, so both are answered from <see cref="TextShaping.CharactersOf"/>.
    /// </para>
    /// <para>
    /// <b>The sequence stays inside the text object</b>, which is the opposite of what
    /// <see cref="BeginMarkedContent"/> does and is deliberate. A structural sequence carries an
    /// <c>/MCID</c> and has to be able to contain a whole text object, so it is written in graphic
    /// mode. This one carries no identifier and is not a structure element at all: it has to wrap the
    /// glyphs of one cluster, because what it claims is true of them alone. Ending the
    /// text object around each cluster would also restart the pen from the origin, which is the trap
    /// the tagging path already documents.
    /// </para>
    /// <para>
    /// The glyphs either side of the cluster are shown separately, which costs one show-text operator
    /// per cluster rather than one per run. A page of Hindi pays that for most of its syllables.
    /// </para>
    /// </remarks>
    private static string NamedClusterOperators(string text, ShapedRun run, string glyphs, XFont font,
        XStringFormat format, int first, CMapInfo meanings)
    {
        var shaped = run.Glyphs;
        var parts = new StringBuilder();
        var at = 0;

        for (var cluster = first; cluster >= 0; cluster = FirstClusterToName(text, run, at, meanings))
        {
            // Whatever lies between the last such cluster and this one is shown as it always was.
            if (cluster > at)
            {
                parts.Append(PlacedOperators(text, run, glyphs, font, format, at, cluster));
                parts.Append('\n');
            }

            var end = TextShaping.ClusterEnd(run, cluster);
            var characters = TextShaping.ClusterTextOf(run, cluster, text);

            // PDFium drops a space that is all an operator shows between two sequences, and the
            // words either side of it are then copied as one.
            if (IsSpaceBetweenNamedClusters(text, run, end, meanings))
            {
                characters += " ";
                end++;
            }

            // Null for the security handler: a string inside a content stream is not encrypted on its
            // own, because the stream around it already is.
            parts.Append("/Span <</ActualText ");
            parts.Append(PdfEncoders.ToStringLiteral(characters, PdfStringEncoding.Unicode, null));
            parts.Append(">> BDC\n");
            parts.Append(PlacedOperators(text, run, glyphs, font, format, cluster, end));
            parts.Append("\nEMC\n");

            at = end;
        }

        if (at < shaped.Count)
            parts.Append(PlacedOperators(text, run, glyphs, font, format, at, shaped.Count));

        return parts.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Whether the glyph at <paramref name="index"/>, which follows a named cluster, is a space with
    /// another named cluster after it.
    /// </summary>
    private static bool IsSpaceBetweenNamedClusters(string text, ShapedRun run, int index, CMapInfo meanings) =>
        run.Direction == XTextDirection.LeftToRight
        && index + 1 < run.Glyphs.Count
        && TextShaping.ClusterEnd(run, index) == index + 1
        && TextShaping.ClusterTextOf(run, index, text) == " "
        && FirstClusterToName(text, run, index + 1, meanings) == index + 1;

    /// <summary>
    /// The first glyph of the first cluster at or after <paramref name="from"/> that
    /// <c>/ToUnicode</c> does not speak for, or -1 if there is none.
    /// </summary>
    /// <remarks>
    /// Whole clusters are stepped over rather than single glyphs, so that what comes back is always
    /// the first glyph of its cluster. Reported from the middle of one, the span that follows would
    /// cover the tail of a cluster and leave its head outside — saying of some of the glyphs what is
    /// only true of all of them together.
    /// </remarks>
    private static int FirstClusterToName(string text, ShapedRun run, int from, CMapInfo meanings)
    {
        var shaped = run.Glyphs;
        for (var idx = from; idx < shaped.Count;)
        {
            if (!meanings.SpeaksFor(run, idx, text))
                return idx;

            idx = TextShaping.ClusterEnd(run, idx);
        }

        return -1;
    }

    /// <summary>
    /// Glyphs <paramref name="from"/> up to <paramref name="to"/> of a run, with the room a word
    /// spacing asks for and the displacements the shaper asked for.
    /// </summary>
    /// <remarks>
    /// <paramref name="glyphs"/> is the whole run's, made once by the caller: a run is placed a cluster
    /// at a time, and making it here would copy all of a line of Hindi for each of its syllables.
    /// </remarks>
    private static string PlacedOperators(string text, ShapedRun run, string glyphs, XFont font,
        XStringFormat format, int from, int to)
    {
        Debug.Assert(run.Glyphs.Count == glyphs.Length, "One character of the glyph run per glyph.");

        var shaped = run.Glyphs;
        var fontSize = font.Size;

        // A font of no size has no displacement to divide into, and nothing to show either.
        var wordSpacing = fontSize > 0 && PdfGraphicsState.NeedsWordSpacingByHand(font, format)
            ? format.WordSpacing
            : 0;

        var descriptor = font.Descriptor;
        var (displacedSideways, displacedUpwards) = DisplacementsIn(run, descriptor, from, to);

        if (wordSpacing == 0 && !displacedSideways && !displacedUpwards)
            return GlyphRunToHexString(glyphs.Substring(from, to - from)) + " Tj";

        if (!displacedUpwards || fontSize <= 0)
            return ShownGlyphs(text, run, descriptor, glyphs, fontSize, wordSpacing, from, to);

        // Where the graphics state already has the rise, and where it has to be left.
        return RaisedOperators(text, run, descriptor, glyphs, fontSize, wordSpacing, from, to, format.TextRise);
    }

    /// <summary>
    /// Whether any of glyphs <paramref name="from"/> up to <paramref name="to"/> needs the pen
    /// moved sideways, for an offset or an advance of its own, and whether any is displaced upwards.
    /// </summary>
    private static (bool Sideways, bool Upwards) DisplacementsIn(ShapedRun run, OpenTypeDescriptor descriptor,
        int from, int to)
    {
        var shaped = run.Glyphs;
        bool displacedSideways = false, displacedUpwards = false;
        for (var idx = from; idx < to; idx++)
        {
            displacedSideways |= shaped[idx].OffsetX != 0
                                 || AdvanceBeyondWidth(shaped[idx], run.UnitsPerEm, descriptor) != 0;
            displacedUpwards |= shaped[idx].OffsetY != 0;
        }
        return (displacedSideways, displacedUpwards);
    }

    /// <summary>
    /// Glyphs <paramref name="from"/> up to <paramref name="to"/> of a run some of whose glyphs a
    /// shaper raised or lowered: grouped by rise, each group shown after a "Ts" that sets it, and
    /// the rise put back to <paramref name="baseline"/> at the end.
    /// </summary>
    private static string RaisedOperators(string text, ShapedRun run, OpenTypeDescriptor descriptor, string glyphs,
        double fontSize, double wordSpacing, int from, int to, double baseline)
    {
        var shaped = run.Glyphs;
        var parts = new StringBuilder();
        var realized = baseline;
        var start = from;
        while (start < to)
        {
            var rise = Rise(shaped[start], run, fontSize, baseline);
            var end = start + 1;
#pragma warning disable S1244 // Exact on purpose: groups glyphs whose rise came out of the same arithmetic.
            while (end < to && Rise(shaped[end], run, fontSize, baseline) == rise)
                end++;
#pragma warning restore S1244

#pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
            if (rise != realized)
#pragma warning restore S1244
            {
                parts.AppendFormat(CultureInfo.InvariantCulture,
                    "{0:" + Config.SignificantFigures4 + "} Ts\n", rise);
                realized = rise;
            }

            parts.Append(ShownGlyphs(text, run, descriptor, glyphs, fontSize, wordSpacing, start, end));
            parts.Append('\n');
            start = end;
        }

#pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (realized != baseline)
            parts.AppendFormat(CultureInfo.InvariantCulture,
                "{0:" + Config.SignificantFigures4 + "} Ts", baseline);
#pragma warning restore S1244

        return parts.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// How far above the baseline a glyph is drawn, in points: the rise the text state is already
    /// at plus whatever the shaper asked for on top of it.
    /// </summary>
    private static double Rise(ShapedGlyph glyph, ShapedRun run, double fontSize, double baseline)
        => baseline + glyph.OffsetY * fontSize / run.UnitsPerEm;

    /// <summary>
    /// Glyphs <paramref name="from"/> up to <paramref name="to"/>, as a Tj if nothing has to be
    /// displaced between them and as a TJ array if something does.
    /// </summary>
    private static string ShownGlyphs(string text, ShapedRun run, OpenTypeDescriptor descriptor, string glyphs,
        double fontSize, double wordSpacing, int from, int to)
    {
        var shaped = run.Glyphs;
        var emUnits = 1000.0 / run.UnitsPerEm;
        var wordAdjustment = WordAdjustmentOf(wordSpacing, fontSize);

        var tj = new StringBuilder("[");
        var pending = from;
        var adjusted = false;

        void Show(int end)
        {
            if (end > pending)
                tj.Append(GlyphRunToHexString(glyphs.Substring(pending, end - pending)));
            pending = end;
        }

        void Move(double amount)
        {
            tj.Append(' ');
            tj.Append(amount.ToString(Config.SignificantFigures3, CultureInfo.InvariantCulture));
            tj.Append(' ');
            adjusted = true;
        }

        for (var idx = from; idx < to; idx++)
        {
            var sideways = shaped[idx].OffsetX * emUnits;

            // Rightwards before the glyph, and back again after it, so that the displacement does
            // not carry into whatever follows.
            if (sideways != 0)
            {
                Show(idx);
                Move(-sideways);
            }

            var after = MoveAfterGlyph(text, shaped, idx, sideways, wordAdjustment);
            var beyond = AdvanceBeyondWidth(shaped[idx], run.UnitsPerEm, descriptor);
            if (beyond != 0)
            {
                after -= beyond;

                // A shaper that kerns by offset and advance together cancels the two, and what is
                // left of the subtraction is not worth a "0" in the array.
                if (Math.Abs(after) < 0.0005)
                    after = 0;
            }

            if (after == 0)
                continue;

            Show(idx + 1);
            Move(after);
        }

        Show(to);

#pragma warning disable S2583 // adjusted is set by the local function Move, which the analysis does not follow.
        if (!adjusted)
#pragma warning restore S2583
        {
            // Nothing needed moving after all, so the array would only be a longer way of saying
            // the same thing.
            return GlyphRunToHexString(glyphs.Substring(from, to - from)) + " Tj";
        }

        return ClosedTJ(tj);
    }

    /// <summary>
    /// How much further than the glyph's width in <c>/W</c> the pen has to move for the glyph to
    /// advance as the run says, in thousandths of the font size: kerning, or a caller's letter
    /// spacing or justification.
    /// </summary>
    private static double AdvanceBeyondWidth(ShapedGlyph glyph, int unitsPerEm, OpenTypeDescriptor descriptor)
    {
        // Rounded as the /W figure is, so that a glyph advancing by its own width writes nothing at all.
        var advance = Math.Round(glyph.Advance * 1000.0 / unitsPerEm, OpenTypeDescriptor.PdfWidthDecimals);
        return advance - descriptor.GlyphIndexToPdfWidth(glyph.GlyphId);
    }

    /// <summary>
    /// The word spacing as a TJ displacement, in thousandths of the font size. A font of no size has
    /// none.
    /// </summary>
    private static double WordAdjustmentOf(double wordSpacing, double fontSize)
        => fontSize > 0 ? -wordSpacing * 1000 / fontSize : 0;

    /// <summary>
    /// How far to move after the glyph at <paramref name="idx"/>: back by the sideways displacement
    /// it was drawn with, plus the word spacing when it is the last glyph of a space.
    /// </summary>
    private static double MoveAfterGlyph(string text, IReadOnlyList<ShapedGlyph> shaped, int idx, double sideways,
        double wordAdjustment)
    {
        var after = sideways;
        if (wordAdjustment != 0 && IsLastGlyphOfWordSpace(text, shaped, idx))
            after += wordAdjustment;
        return after;
    }

    /// <summary>
    /// Ends a TJ array begun with "[".
    /// </summary>
    private static string ClosedTJ(StringBuilder tj)
    {
        // A run ending on a displacement leaves a space behind it, which is legal and untidy.
        if (tj[^1] == ' ')
            tj.Length--;

        tj.Append("] TJ");
        return tj.ToString();
    }

    /// <summary>
    /// Whether the glyph at <paramref name="index"/> is the last one drawn for a character a word
    /// spacing is paid out for - which is where the extra room goes.
    /// </summary>
    /// <remarks>
    /// Read from <see cref="ShapedGlyph.Cluster"/> rather than by indexing the text, because there
    /// is no longer one glyph per character and a ligature earlier in the string would put the
    /// room inside the wrong word. Several glyphs may share the space's cluster, and the room goes
    /// after the last of them rather than inside the group.
    /// </remarks>
    private static bool IsLastGlyphOfWordSpace(string text, IReadOnlyList<ShapedGlyph> shaped, int index)
    {
        var cluster = shaped[index].Cluster;
        if (cluster < 0 || cluster >= text.Length || !IsWordSpace(text[cluster]))
            return false;

        return index + 1 >= shaped.Count || shaped[index + 1].Cluster != cluster;
    }

    /// <summary>
    /// True for the characters a word spacing is paid out for. Kept in step with
    /// FontHelper.MeasureString, which maps a tab to a space before it counts one.
    /// </summary>
    private static bool IsWordSpace(char ch) => ch is ' ' or '\t';

    /// <summary>
    /// The offset <c>Td</c> needs to move the text position to <paramref name="pos"/>, rounded to the
    /// decimals it is written with.
    /// </summary>
    /// <param name="pos">The absolute text position.</param>
    /// <param name="skew">
    /// How far the text matrix currently leans, as the tangent of the angle, or 0 for upright
    /// text. Td's offset is taken through that lean, so it has to be corrected for it.
    /// </param>
    /// <remarks>
    /// What is kept as the realized position is where the rounded offset leads a reader, not
    /// <paramref name="pos"/>. Each offset is then measured from where the reader is, and the
    /// roundings of a long text object do not add up.
    /// </remarks>
    private XVector MoveTextTo(XPoint pos, double skew)
    {
        var from = _gfxState.RealizedTextPosition;
        var y = AsWritten(pos.Y - from.Y);
        // A leaning text matrix carries the Td offset sideways by the height it moves through,
        // so that much has to come off the offset for the text to land where it was asked for.
        var lean = skew * y;
        var x = AsWritten(pos.X - from.X - lean);

        _gfxState.RealizedTextPosition = new XPoint(from.X + x + lean, from.Y + y);
        return new XVector(x, y);
    }

    /// <summary>
    /// A number rounded to the four decimals of <see cref="Config.SignificantFigures4"/>.
    /// </summary>
    /// <remarks>
    /// Scaled by hand rather than by <c>Math.Round(value, 4)</c>, which sends values halfway between
    /// two decimals the other way on .NET 11 than on .NET 8 and 10. The file is the same on each.
    /// </remarks>
    private static double AsWritten(double value) =>
        Math.Round(value * 10000, MidpointRounding.AwayFromZero) / 10000;

    /// <summary>
    /// Makes the specified image to the current graphics object.
    /// </summary>
    private string Realize(XImage image)
    {
        BeginPage();
        BeginGraphicMode();
        RealizeTransform();
        _gfxState.RealizeBlendMode();

        // The transparency set for a brush also applies to images. Set opacity to 100% so image will be drawn without transparency.
        _gfxState.RealizeNonStrokeTransparency(1, ColorMode);
        _gfxState.RealizeNoSoftMask();

        return image is XForm form ? GetFormName(form) : GetImageName(image);
    }

    /// <summary>
    /// Realizes the current transformation matrix, if necessary.
    /// </summary>
    private void RealizeTransform()
    {
        BeginPage();

        if (_gfxState.Level == GraphicsStackLevelPageSpace)
        {
            BeginGraphicMode();
            SaveState();
        }

        if (_gfxState.UnrealizedCtm.IsIdentity)
            return;

        BeginGraphicMode();
        _gfxState.RealizeCtm();
    }

    /// <summary>
    /// Convert a point from Windows world space to PDF world space.
    /// </summary>
    internal XPoint WorldToView(XPoint point)
    {
        // If EffectiveCtm is not yet realized InverseEffectiveCtm is invalid.
        Debug.Assert(_gfxState.UnrealizedCtm.IsIdentity, "Somewhere a RealizeTransform is missing.");
        // See in #else case why this is correct.
        var pt = _gfxState.WorldTransform.Transform(point);
        return _gfxState.InverseEffectiveCtm.Transform(new XPoint(pt.X, PageHeightPt / DefaultViewMatrix.M22 - pt.Y));
    }

    #endregion

    /// <summary>
    /// Gets the owning PdfDocument of this page or form.
    /// </summary>
    internal PdfDocument Owner
    {
        get
        {
            return Page != null ? Page.Owner : Form.Owner;
        }
    }

    internal XGraphics Gfx => _gfx;

    /// <summary>
    /// Gets the PdfResources of this page or form.
    /// </summary>
    internal PdfResources Resources
    {
        get
        {
            if (_redirection != null)
                return _redirection.Form.Resources;
            return Page != null ? Page.Resources : Form.Resources;
        }
    }

    /// <summary>
    /// Gets the resource name of the specified font within this page or form.
    /// </summary>
    internal string GetFontName(XFont font, out PdfFont pdfFont)
    {
        if (_redirection != null)
        {
            pdfFont = Owner.FontTable.GetFont(font);
            return Resources.AddFont(pdfFont);
        }

        return Page != null ? Page.GetFontName(font, out pdfFont) : Form.GetFontName(font, out pdfFont);
    }

    /// <summary>
    /// Gets the resource name of the specified image within this page or form.
    /// </summary>
    internal string GetImageName(XImage image)
    {
        if (_redirection != null)
        {
            var pdfImage = Owner.ImageTable.GetImage(image);
            Page?.NoteTransparencyOf(pdfImage);
            return Resources.AddImage(pdfImage);
        }

        return Page != null ? Page.GetImageName(image) : Form.GetImageName(image);
    }

    /// <summary>
    /// Gets the resource name of the specified form within this page or form.
    /// </summary>
    internal string GetFormName(XForm form)
    {
        if (_redirection != null)
        {
            var pdfForm = Owner.FormTable.GetForm(form);
            Page?.NoteTransparencyOf(pdfForm);
            return Resources.AddForm(pdfForm);
        }

        return Page != null ? Page.GetFormName(form) : Form.GetFormName(form);
    }

    internal PdfPage Page;
    internal XForm Form;
    internal PdfColorMode ColorMode;
    private XGraphics _gfx;

    /// <summary>
    /// The content being written: the page's or form's own, or a redirection's while one is open.
    /// </summary>
    private StringBuilder _content;

    /// <summary>
    /// The q/Q nesting level is 0.
    /// </summary>
    private const int GraphicsStackLevelInitial = 0;

    /// <summary>
    /// The q/Q nesting level is 1.
    /// </summary>
    private const int GraphicsStackLevelPageSpace = 1;

    /// <summary>
    /// The q/Q nesting level is 2.
    /// </summary>
    private const int GraphicsStackLevelWorldSpace = 2;

    #region PDF Graphics State

    /// <summary>
    /// Saves the current graphical state.
    /// </summary>
    private void SaveState()
    {
        Debug.Assert(_streamMode == StreamMode.Graphic, "Cannot save state in text mode.");

        _gfxStateStack.Push(_gfxState);
        _gfxState = _gfxState.Clone();
        _gfxState.Level = _gfxStateStack.Count;
        Append("q\n");
    }

    /// <summary>
    /// Restores the previous graphical state.
    /// </summary>
    private void RestoreState()
    {
        Debug.Assert(_streamMode == StreamMode.Graphic, "Cannot restore state in text mode.");

        _gfxState = _gfxStateStack.Pop();
        Append("Q\n");
    }

    /// <summary>
    /// Restores the graphical state saved for the given <see cref="InternalGraphicsState"/>, closing
    /// every state saved after it on the way.
    /// </summary>
    /// <remarks>
    /// The frame is found by reference identity against the cross-link <see cref="Save"/> and
    /// <see cref="BeginContainer"/> write. No caller can drive that search past the bottom of the
    /// stack: <see cref="GraphicsStateStack.Restore"/> refuses a handle that is not on
    /// <see cref="XGraphics"/>'s own stack before this renderer is called at all. So running out of
    /// frames means the two stacks have been pushed out of lockstep by a change inside this class,
    /// and saying that is worth more than the bare "Stack empty." <see cref="Stack{T}"/> would throw
    /// from a frame naming nothing.
    /// </remarks>
    private void RestoreState(InternalGraphicsState state)
    {
        var top = Pop();
        while (top.InternalState != state)
        {
            Append("Q\n");
            top = Pop();
        }

        Append("Q\n");
        _gfxState = top;

        PdfGraphicsState Pop() =>
            _gfxStateStack.Count > (_redirection?.StateFloor ?? 0)
                ? _gfxStateStack.Pop()
                : throw new InvalidOperationException(
                    "The two graphics state stacks are out of sync: the state being restored was " +
                    "never saved on the renderer's stack. Every push onto XGraphics's stack must be " +
                    "matched by one onto this renderer's, cross-linked in Save and BeginContainer.");
    }

    /// <summary>
    /// The current graphical state.
    /// </summary>
    private PdfGraphicsState _gfxState;

    /// <summary>
    /// The graphical state stack.
    /// </summary>
    private readonly Stack<PdfGraphicsState> _gfxStateStack = new();

    #endregion

    #region Redirection

    /// <summary>
    /// A stretch of drawing that goes to a form XObject of its own rather than to the page or form
    /// this renderer was made for: its content, the resources that content names, and the q and Q
    /// that have to balance within it.
    /// </summary>
    /// <remarks>
    /// The form's space is the user space in force where the redirection opened. So it has no
    /// /Matrix, it is painted with no cm in front of it, and every coordinate written into it is
    /// the one the page would have been given. Its /BBox is the caller's rectangle exactly, under
    /// any transform, because a rectangle of the caller's is upright in that space.
    /// </remarks>
    private sealed class Redirection
    {
        public PdfFormXObject Form;

        /// <summary>The redirection this one opened inside, or null.</summary>
        public Redirection Outer;

        public StringBuilder OuterContent;
        public int OuterClipLevel;

        /// <summary>
        /// How many states were on the stack once the outer one had been pushed. Nothing at or
        /// below it was saved in this content stream, so no Q written here may reach it.
        /// </summary>
        public int StateFloor;

        /// <summary>How many artifact sequences were open when the form began, all outside it.</summary>
        public int ArtifactFloor;

        public XMatrix ViewToForm;

        /// <summary>
        /// Whether the form is a soft mask being recorded, and so may be used on another page.
        /// </summary>
        public bool RecordsSoftMask;

        /// <summary>The form's bounding box, in the form's space.</summary>
        public XRect Box => Form.Elements.GetRectangle(PdfFormXObject.Keys.BBox).ToXRect();

        /// <summary>What becomes of marked content opened while the form receives the drawing.</summary>
        public RedirectedMarks Marks;

        /// <summary>
        /// Whether a structural sequence was open in the outer content with nothing in it yet.
        /// Only state operators are written there while the form is open, so it still marks
        /// nothing when the form's own marks suspend it.
        /// </summary>
        public bool OpenedInASequenceHoldingNothing;

        /// <summary>
        /// Whether the page painted with transparency before the redirection. What is drawn into
        /// the form is not on the page until the form is painted, and may never be.
        /// </summary>
        public bool OuterTransparencyUsed;

        /// <summary>What <see cref="_painted"/> was in the outer content when the form began.</summary>
        public bool OuterPainted;

        /// <summary>
        /// How much of the content the redirection wrote for itself. Content no longer than this
        /// holds nothing the caller drew, and the form is written empty.
        /// </summary>
        public int OpeningLength;

        /// <summary>What the form is for, called once the outer content is being written again.</summary>
        public Action<PdfFormXObject> Completed;
    }

    private Redirection _redirection;

    /// <summary>
    /// What becomes of marked content opened where the drawing now goes:
    /// <see cref="RedirectedMarks.Tagged"/> on the page itself.
    /// </summary>
    internal RedirectedMarks RedirectedMarks => _redirection?.Marks ?? RedirectedMarks.Tagged;

    // A form inside one that is not content is not content either, and a form inside one that
    // is never painted is never painted.
    private static RedirectedMarks Stricter(RedirectedMarks outer, RedirectedMarks inner) =>
        outer > inner ? outer : inner;

    /// <summary>
    /// The matrix from the view space the realized transform is measured in to the space of the
    /// content stream being written. A pattern's matrix ends in it.
    /// </summary>
    internal XMatrix ViewToContentStream => _redirection?.ViewToForm ?? ViewToPage;

    /// <summary>
    /// Sends everything drawn from here on to a form XObject bounded by
    /// <paramref name="bounds"/>, until <see cref="EndRedirect"/>.
    /// </summary>
    /// <param name="state">
    /// The state <see cref="XGraphics"/> pushed for the scope, which the state in force here is
    /// linked to as <see cref="Save"/> links one.
    /// </param>
    /// <param name="bounds">The form's bounding box, in the caller's coordinates.</param>
    /// <param name="marks">
    /// What becomes of marked content opened in the form. It has no default, so that whatever
    /// redirects has to say. A redirection inside another takes the stricter answer of the two.
    /// </param>
    /// <param name="completed">What to do with the form once it holds its content.</param>
    internal void BeginRedirect(InternalGraphicsState state, XRect bounds, RedirectedMarks marks,
        Action<PdfFormXObject> completed) =>
        BeginRedirect(state, () =>
        {
            var corner = WorldToView(bounds.TopLeft);
            var opposite = WorldToView(bounds.BottomRight);
            return new PdfRectangle(
                Math.Min(corner.X, opposite.X), Math.Min(corner.Y, opposite.Y),
                Math.Max(corner.X, opposite.X), Math.Max(corner.Y, opposite.Y));
        }, marks, completed);

    private void BeginRedirect(InternalGraphicsState state, Func<PdfRectangle> boxInRealizedUserSpace,
        RedirectedMarks marks, Action<PdfFormXObject> completed)
    {
        var openedInASequenceHoldingNothing =
            _openSequence is { HoldsNothing: true } open && open.Content == _content;

        BeginPage();
        BeginGraphicMode();
        RealizeTransform();

        var form = new PdfFormXObject(Owner);
        form.Elements.SetRectangle(PdfFormXObject.Keys.BBox, boxInRealizedUserSpace());

        _gfxState.InternalState = state;
        _gfxStateStack.Push(_gfxState);

        _redirection = new Redirection
        {
            Form = form,
            Outer = _redirection,
            OuterContent = _content,
            OuterClipLevel = _clipLevel,
            StateFloor = _gfxStateStack.Count,
            ArtifactFloor = _openArtifacts.Count,
            ViewToForm = _gfxState.InverseEffectiveCtm,
            Marks = Stricter(RedirectedMarks, marks),
            OpenedInASequenceHoldingNothing = openedInASequenceHoldingNothing,
            OuterTransparencyUsed = Page?.TransparencyUsed ?? false,
            OuterPainted = _painted,
            Completed = completed
        };

        _gfxState = _gfxState.CloneForTransparencyGroup();
        _gfxState.Level = _gfxStateStack.Count;
        _content = new StringBuilder();
        _painted = false;
        _clipLevel = 0;
    }

    /// <summary>
    /// Ends the innermost redirection: closes what was left open in its content, goes back to
    /// writing the outer content in the outer state, and hands the form over. Does nothing when
    /// no redirection is open.
    /// </summary>
    /// <param name="resumeMarkedContent">
    /// Whether an element with a sequence open in the form goes on in a new one after the form is
    /// painted.
    /// </param>
    internal void EndRedirect(bool resumeMarkedContent = true)
    {
        var redirection = _redirection;
        if (redirection == null)
            return;

        // A sequence open in this form is its element's share of the form, opened after a mark
        // of the form's own closed. The element goes on outside, after the form is painted: the
        // Do that paints a form holding marks may not lie inside a sequence (ISO 32000-1 14.7.4.2).
        // It is the same stretch going on, so its item stands with the form's, not after a kid
        // the element gained in the form.
        var resumed = _openSequence is { } open && open.Content == _content ? open.Stretch : null;
        EndWhatIsOpen(redirection.ArtifactFloor, redirection.StateFloor);

        var drawn = _content.Length > redirection.OpeningLength ? _content.ToString() : "";
        redirection.Form.SetStreamContent(PdfEncoders.RawEncoding.GetBytes(drawn),
            Owner.Options.CompressContentStreams);

        _gfxState = _gfxStateStack.Pop();
        _content = redirection.OuterContent;
        _clipLevel = redirection.OuterClipLevel;
        _redirection = redirection.Outer;
        Page?.TransparencyUsed = redirection.OuterTransparencyUsed;
        var formPainted = _painted;
        _painted = redirection.OuterPainted;

        redirection.Completed(redirection.Form);

        // A Do of a form that holds only state operators paints nothing.
        if (!formPainted)
            _painted = redirection.OuterPainted;

        if (resumed != null && resumeMarkedContent)
            BeginSequence(resumed, removableIfEmpty: true);
    }

    /// <summary>
    /// Redirects what is drawn until <see cref="EndRedirect"/> to a transparency group, which is
    /// then painted once, at <paramref name="opacity"/>, in the blend mode, clip and transform in
    /// force here.
    /// </summary>
    internal void BeginTransparencyGroup(InternalGraphicsState state, XRect bounds, double opacity, bool isolated)
    {
        var hasArea = bounds.Width > 0 && bounds.Height > 0;
        BeginRedirect(state, bounds, hasArea ? RedirectedMarks.Tagged : RedirectedMarks.Dropped, form =>
        {
            if (hasArea && form.Stream.Length > 0)
                PaintTransparencyGroup(form, state.BlendMode, opacity, isolated);
        });
    }

    private void PaintTransparencyGroup(PdfFormXObject form, XBlendMode? blendMode, double opacity, bool isolated,
        SoftMaskGroup mask = null)
    {
        var name = Resources.AddForm(form);

        if (Owner.Version < 14)
        {
            Paint(name + " Do\n");
            Page?.NoteTransparencyOf(form);
            return;
        }

        var group = new PdfTransparencyGroupAttributes(Owner);
        if (isolated)
            group.Elements.SetBoolean(PdfTransparencyGroupAttributes.Keys.I, true);
        form.Elements[PdfFormXObject.Keys.Group] = group;

        _gfxState.RealizeBlendMode(blendMode);
        _gfxState.RealizeNoSoftMask();

        // Before the mask, whose group Ghostscript draws in the state in force where it is set.
        Append("q\n" + _gfxState.DefaultOverprintOperators());
        if (mask != null)
            AppendSoftMask(mask);

        var alpha = Resources.AddExtGState(Owner.ExtGStateTable.GetExtGStateNonStroke(opacity, false));
        Paint(alpha + " gs\n" + name + " Do\nQ\n");

        Page?.TransparencyUsed = true;
    }

    #endregion

    #region Soft masks

    internal void BeginSoftMask(InternalGraphicsState state, XRect bounds, XSoftMask mask)
    {
        var hasArea = bounds.Width > 0 && bounds.Height > 0;
        BeginRedirect(state, bounds, RedirectedMarks.Refused, form =>
        {
            if (Owner.Version >= 14)
                form.Elements[PdfFormXObject.Keys.Group] = SoftMaskGroupAttributes(mask.Kind);

            mask.EndRecording(new SoftMaskGroup(form, mask.Kind, UserToTopLeftPoints,
                hidesEverything: !hasArea || form.Stream.Length == 0));
        });
        _redirection.RecordsSoftMask = true;
        ClipRedirectionToItsBox();

        var level = _gfxState.Level;
        _gfxState = _gfxState.CloneForSoftMask();
        _gfxState.Level = level;
    }

    /// <summary>
    /// Ghostscript clips the group of a soft mask to the upright box round its /BBox where the
    /// box is turned against the space the mask is set in, so what a recording drew outside its
    /// bounds showed there. A clip written into the content is honoured turned.
    /// </summary>
    private void ClipRedirectionToItsBox()
    {
        const string format = Config.SignificantFigures3;
        var box = _redirection.Form.Elements.GetRectangle(PdfFormXObject.Keys.BBox);
        AppendFormatArgs("{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} re\nW n\n",
            box.X1, box.Y1, box.Width, box.Height);
        _redirection.OpeningLength = _content.Length;
    }

    /// <summary>
    /// A group whose luminosity is read has no parent to take a colour space from and has to name
    /// its own (ISO 32000-1 Table 147): the device space of the document's colour mode, which is
    /// the space the content is written in.
    /// </summary>
    private PdfTransparencyGroupAttributes SoftMaskGroupAttributes(XSoftMaskKind kind)
    {
        var group = new PdfTransparencyGroupAttributes(Owner);
        if (kind == XSoftMaskKind.Luminosity)
            group.Elements.SetName(PdfTransparencyGroupAttributes.Keys.CS,
                ColorMode == PdfColorMode.Cmyk ? "/DeviceCMYK" : "/DeviceRGB");

        return group;
    }

    /// <summary>
    /// The masked content is bounded by the mask's own box, because nothing shows outside a
    /// mask's box (ISO 32000-1 11.6.5.2).
    /// </summary>
    internal void BeginSoftMaskedGroup(InternalGraphicsState state, XSoftMask mask, bool isolated)
    {
        if (mask.Group is not { } group)
            throw new InvalidOperationException(
                "The soft mask was recorded on a graphics object that only measures, so it holds "
                + "nothing to mask with. Record it on a page or form of the document it is applied in.");

        if (!ReferenceEquals(group.Form.Owner, Owner))
            throw new InvalidOperationException(
                "The soft mask was recorded in another document. A mask can be applied on any page "
                + "or form of the document it was recorded in, and has to be recorded again for another.");

        // Asked once, here. Marks opened in the form are tagged only if it will be painted, and
        // the version may be set again before the scope ends.
        var hidden = group.HidesEverything && Owner.Version >= 14;
        BeginRedirect(state,
            () => new PdfRectangle(XRect.Transform(
                group.Form.Elements.GetRectangle(PdfFormXObject.Keys.BBox).ToXRect(), ToUserSpace(group))),
            hidden ? RedirectedMarks.Dropped : RedirectedMarks.Tagged,
            form =>
            {
                if (!hidden && form.Stream.Length > 0)
                    PaintTransparencyGroup(form, state.BlendMode, 1, isolated, group);
            });
    }

    /// <summary>
    /// A reader fixes where a mask lies by the transform in force at the gs that sets it, not by
    /// the one in force where something is painted through it (ISO 32000-1 11.6.5.2).
    /// </summary>
    private void AppendSoftMask(SoftMaskGroup mask)
    {
        var state = Resources.AddExtGState(mask.GraphicsState);
        var toUser = ToUserSpace(mask);
        if (toUser.IsIdentity)
        {
            Append(state + " gs\n");
            return;
        }

        var back = toUser;
        if (back.HasInverse)
        {
            back.Invert();
        }
        else
        {
            // What lies between two spaces can be too small to be inverted where neither space is.
            var topLeftPointsToMask = mask.ToTopLeftPoints;
            topLeftPointsToMask.Invert();
            back = UserToTopLeftPoints;
            back.Append(topLeftPointsToMask);
        }

        AppendTransform(toUser);
        Append(state + " gs\n");
        AppendTransform(back);
    }

    /// <summary>
    /// Seven decimals hold little or nothing of a very small scale, so one is written as several
    /// transforms, each of which they hold.
    /// </summary>
    private void AppendTransform(XMatrix matrix)
    {
        const double least = 0.0001;
        static double Step(double a, double b) =>
            Math.Max(Math.Abs(a), Math.Abs(b)) is > 0 and < least ? least : 1;

        var x = Step(matrix.M11, matrix.M21);
        var y = Step(matrix.M12, matrix.M22);
        if (x < 1 || y < 1)
        {
            AppendMatrix(new XMatrix(x, 0, 0, y, 0, 0));
            matrix.Append(new XMatrix(1 / x, 0, 0, 1 / y, 0, 0));
            AppendTransform(matrix);
            return;
        }

        AppendMatrix(matrix);
    }

    private void AppendMatrix(XMatrix matrix)
    {
        const string format = Config.SignificantFigures7;
        var cm = matrix.GetElements();
        AppendFormatArgs("{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format
            + "} {5:" + format + "} cm\n", cm[0], cm[1], cm[2], cm[3], cm[4], cm[5]);
    }

    private XMatrix ToUserSpace(SoftMaskGroup mask)
    {
        var userToTopLeftPoints = UserToTopLeftPoints;
        if (userToTopLeftPoints == mask.ToTopLeftPoints)
            return new XMatrix();

        userToTopLeftPoints.Invert();
        var toUser = mask.ToTopLeftPoints;
        toUser.Append(userToTopLeftPoints);
        return toUser;
    }

    private XMatrix UserToTopLeftPoints
    {
        get
        {
            var matrix = _gfxState.EffectiveCtm;
            matrix.Append(new XMatrix(DefaultViewMatrix.M11, 0, 0, -DefaultViewMatrix.M22, 0, PageHeightPt));
            return matrix;
        }
    }

    #endregion

    /// <summary>
    /// The height of the PDF page in point including the trim box.
    /// </summary>
    public double PageHeightPt;

    /// <summary>
    /// The final transformation from the world space to the default page space.
    /// </summary>
    public XMatrix DefaultViewMatrix;
}
