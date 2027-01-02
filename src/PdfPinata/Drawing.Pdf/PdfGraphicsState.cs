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
using System.Diagnostics;
using System.Globalization;
using System.Text;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Internal;

// ReSharper disable CompareOfFloatsByEqualityOperator

namespace PdfPinata.Drawing.Pdf;

/// <summary>
/// Represents the current PDF graphics state.
/// </summary>
/// <remarks>
/// Completely revised for PDFsharp 1.4.
/// </remarks>
internal sealed class PdfGraphicsState : ICloneable
{
    public PdfGraphicsState(XGraphicsPdfRenderer renderer)
    {
        _renderer = renderer;
    }
    private readonly XGraphicsPdfRenderer _renderer;

    public PdfGraphicsState Clone()
    {
        var state = (PdfGraphicsState)MemberwiseClone();
        return state;
    }

    object ICloneable.Clone()
    {
        return Clone();
    }

    /// <summary>
    /// The state the content of a transparency group painted from this state starts in.
    /// </summary>
    /// <remarks>
    /// A form XObject inherits the graphics state in force where it is painted, and a transparency
    /// group then starts with the blend mode Normal, both alpha constants 1 and no soft mask
    /// (ISO 32000-1 11.6.6). Overprint is switched off where the group is painted. So everything
    /// realized here is still true inside the group but those four, and a state made new would be
    /// wrong about the rest: it would take the text rendering mode, the spacings and the line width
    /// to be at their defaults when the group has the page's.
    /// The font is forgotten as well, because the name it was selected by belongs to the resource
    /// dictionary of the stream it was written to.
    /// </remarks>
    public PdfGraphicsState CloneForTransparencyGroup()
    {
        var state = Clone();
        state._realizedBlendMode = XBlendMode.Normal;
        state._realizedSoftMask = false;
        state._realizedStrokeColor = Opaque(_realizedStrokeColor);
        state._realizedFillColor = Opaque(_realizedFillColor);
        state._realizedFillAlpha = 1;
        state._realizedStrokeOverPrint = false;
        state._realizedNonStrokeOverPrint = false;
        state._overprintInForce = false;
        state._realizedFontName = string.Empty;
        return state;

        static XColor? Opaque(XColor? realized)
        {
            if (realized is not { } color)
                return null;

            color.A = 1;
            return color;
        }
    }

    /// <summary>
    /// Ghostscript draws the group of a soft mask in the graphics state in force where the mask
    /// is set, and a mask is set wherever it is applied: after other drawing, or on another page.
    /// So the group can count on no parameter it has not written itself, and each one here has
    /// the value that makes its first use write it. As a transparency group it does start in the
    /// blend mode Normal, with both alpha constants 1 and no soft mask (ISO 32000-1 11.6.6).
    /// </summary>
    public PdfGraphicsState CloneForSoftMask() => new(_renderer)
    {
        RealizedCtm = RealizedCtm,
        UnrealizedCtm = UnrealizedCtm,
        EffectiveCtm = EffectiveCtm,
        InverseEffectiveCtm = InverseEffectiveCtm,
        WorldTransform = WorldTransform,
        _realizedBlendMode = XBlendMode.Normal,
        _inheritsStrokeColor = true,
        RealizedRenderingMode = -1,
        RealizedCharSpace = double.NaN,
        _realizedWordSpace = double.NaN,
        _realizedTextRise = double.NaN,
        _realizedHorizontalScaling = double.NaN
    };

    internal int Level;

    /// <summary>
    /// The state on <see cref="XGraphics"/>'s own stack this state was pushed for.
    /// </summary>
    /// <remarks>
    /// Written once per save, by <see cref="XGraphicsPdfRenderer.Save"/> and
    /// <see cref="XGraphicsPdfRenderer.BeginContainer"/>, and read by reference identity when the
    /// matching restore looks for the frame to pop back to. It is the one link between the two
    /// stacks; nothing else pairs them.
    /// </remarks>
    internal InternalGraphicsState InternalState;

    #region Stroke

    private double _realizedLineWith = -1;
    private int _realizedLineCap = -1;
    private int _realizedLineJoin = -1;
    private double _realizedMiterLimit = -1;
    /// <summary>
    /// The dash operator last written, or null when none has been written at this level yet.
    /// </summary>
    private string _realizedDashPattern;
    /// <summary>
    /// The stroke colour last written, or null when none has been written at this level yet.
    /// </summary>
    /// <remarks>
    /// Null rather than <see cref="XColor.Empty"/>, whose alpha is 0: a fully transparent first
    /// pen matched that, no ExtGState was written for it, and the line was stroked at the default
    /// alpha of 1. Null always writes the alpha. For the colour itself it still stands for black,
    /// the default stroke colour, so a first black stroke on a page writes no "RG" - see
    /// <see cref="_realizedStrokePattern"/>. Inside a form XObject it does not, because a form
    /// inherits the caller's stroke colour rather than starting in black.
    /// </remarks>
    private XColor? _realizedStrokeColor;
    private bool _inheritsStrokeColor;

    /// <summary>
    /// Whether overprint is on for strokes, as the content stream has been told.
    /// </summary>
    private bool _realizedStrokeOverPrint;

    /// <summary>
    /// Whether overprint has been switched on, for strokes or for fills, and not restored since.
    /// </summary>
    /// <remarks>
    /// It stays true when a pen or a brush switches overprint off again, because the overprint mode
    /// is still not the one a page starts with.
    /// </remarks>
    private bool _overprintInForce;

    public void RealizePen(XPen pen, PdfColorMode colorMode)
    {
        var patternBrush = StrokePaintOf(pen, colorMode, out var color, out var overPrint);

        RealizeLineWidth(pen);
        RealizeLineCap(pen);
        RealizeLineJoin(pen);
        RealizeMiterLimit(pen);
        RealizeDashPattern(pen);
        RealizeStrokeColor(patternBrush, color, colorMode);
        RealizeStrokeAlpha(color, overPrint);

        _realizedStrokeColor = color;
        _realizedStrokePattern = patternBrush != null;
    }

    /// <summary>
    /// What a pen strokes with: the colour and overprint it strokes in, and the brush whose pattern
    /// it strokes with, which is null for a pen that strokes in a plain colour.
    /// </summary>
    private static XBrush StrokePaintOf(XPen pen, PdfColorMode colorMode, out XColor color, out bool overPrint)
    {
        color = pen.Color;
        overPrint = pen.Overprint;
        var penBrush = pen.Brush;

        // A pen built from a brush has no Color of its own - the constructor never sets one - so
        // pen.Color is XColor.Empty, whose alpha is zero. Left as it stands that reaches the stroke
        // alpha written by RealizeStrokeAlpha and paints the stroke completely transparent, which
        // is why a pen made from a brush drew nothing at all.
        //
        // A solid brush is simply a colour, and is treated as one from here on: it wants "RG" like
        // any other pen, where handing it to RealizeBrush would set the *fill* colour instead.
        // A gradient really does need the pattern, and carries its own transparency through the soft
        // mask RealizeBrush installs, so the stroke stays opaque rather than taking an alpha from a
        // colour the pen never had.
        if (penBrush is XSolidBrush solidPenBrush)
        {
            color = solidPenBrush.Color;
            overPrint = overPrint || solidPenBrush.Overprint;
            penBrush = null;
        }
        else if (penBrush != null)
        {
            color = XColors.Black;
        }

        // A spot colour keeps its own alternate whatever the document's mode: see RealizeFillColor.
        if (color.Spot == null)
            color = ColorSpaceHelper.EnsureColorMode(colorMode, color);

        return penBrush;
    }

    private void RealizeLineWidth(XPen pen)
    {
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (_realizedLineWith == pen._width)
        #pragma warning restore S1244
            return;

        const string format = Config.SignificantFigures3;
        _renderer.AppendFormatArgs("{0:" + format + "} w\n", pen._width);
        _realizedLineWith = pen._width;
    }

    private void RealizeLineCap(XPen pen)
    {
        if (_realizedLineCap == (int)pen._lineCap)
            return;

        _renderer.AppendFormatArgs("{0} J\n", (int)pen._lineCap);
        _realizedLineCap = (int)pen._lineCap;
    }

    private void RealizeLineJoin(XPen pen)
    {
        if (_realizedLineJoin == (int)pen._lineJoin)
            return;

        _renderer.AppendFormatArgs("{0} j\n", (int)pen._lineJoin);
        _realizedLineJoin = (int)pen._lineJoin;
    }

    private void RealizeMiterLimit(XPen pen)
    {
        // The join, not the cap. This tested _realizedLineCap against a value of XLineJoin, which
        // agreed with itself only because XLineCap.Flat and XLineJoin.Miter are both zero: a pen
        // that mitred its joins and rounded its ends never wrote its miter limit at all, and one
        // with flat ends wrote it whatever its join was.
        if (_realizedLineJoin != (int)XLineJoin.Miter)
            return;

        // Written as a real rather than truncated to an integer. A limit is a ratio of the
        // mitre's length to the pen's width, 1.5 is a perfectly ordinary value for it, and
        // rounding that to 1 asks for a bevel on every join that is not perfectly straight.
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        var writeLimit = _realizedMiterLimit != pen._miterLimit && pen._miterLimit > 0;
        #pragma warning restore S1244
        if (!writeLimit)
            return;

        const string format = Config.SignificantFigures3;
        _renderer.AppendFormatArgs("{0:" + format + "} M\n", pen._miterLimit);
        _realizedMiterLimit = pen._miterLimit;
    }

    private void RealizeDashPattern(XPen pen)
    {
        // Compared as the operator it writes rather than by style. A standard style is measured in
        // the pen's width, so the same style at another width is another pattern, and one custom
        // pattern cannot be told from another by its style at all - which is why every custom
        // pattern used to be written again for every stroke. The pattern belongs to the state
        // saved by q, so Q puts the one remembered here back with the one the reader restores.
        var pattern = DashPatternOf(pen);
        if (_realizedDashPattern == pattern)
            return;

        _renderer.Append(pattern);
        _realizedDashPattern = pattern;
    }

    /// <summary>
    /// Writes the stroking colour, or the stroking pattern when there is a brush to stroke with.
    /// </summary>
    private void RealizeStrokeColor(XBrush patternBrush, XColor color, PdfColorMode colorMode)
    {
        // The brush the pen was built from only when it is a pattern: a solid one was turned into
        // a colour by StrokePaintOf and takes the ordinary stroke-colour path below.
        if (patternBrush != null)
        {
            RealizeBrush(patternBrush, colorMode, 0, 0, true);
            return;
        }

        RealizeNoSoftMask();

        if (color.Spot != null)
        {
            RealizeSpotColor(color, _realizedStrokePattern ? null : _realizedStrokeColor, true);
            return;
        }

        if (colorMode != PdfColorMode.Cmyk)
        {
            if (!StrokeRgbDiffersFrom(color))
                return;

            _renderer.Append(PdfEncoders.ToString(color, PdfColorMode.Rgb));
            _renderer.Append(" RG\n");
            return;
        }

        if (!StrokeCmykDiffersFrom(color))
            return;

        _renderer.Append(PdfEncoders.ToString(color, PdfColorMode.Cmyk));
        _renderer.Append(" K\n");
    }

    /// <summary>
    /// Whether "RG" has to be written to stroke in the colour.
    /// </summary>
    private bool StrokeRgbDiffersFrom(XColor color)
    {
        // On a page null still stands for the default black, so only a spot colour realized last
        // forces "RG" - it left the Separation space selected, whatever its components say. A form
        // XObject has no default: it inherits the stroke colour in force where it is drawn, so
        // inside one nothing written yet means the colour is unknown and has to be written (#333).
        return _realizedStrokePattern
            || (_realizedStrokeColor == null && (_renderer.Form != null || _inheritsStrokeColor))
            || _realizedStrokeColor?.Spot != null
            || (_realizedStrokeColor ?? XColor.Empty).Rgb != color.Rgb;
    }

    /// <summary>
    /// Whether "K" has to be written to stroke in the colour.
    /// </summary>
    private bool StrokeCmykDiffersFrom(XColor color)
    {
        return _realizedStrokePattern
            || _realizedStrokeColor is not { } realizedCmyk
            || realizedCmyk.Spot != null
            || !ColorSpaceHelper.IsEqualCmyk(realizedCmyk, color);
    }

    /// <summary>
    /// Writes the stroking alpha and overprint, where the document is new enough to carry them
    /// and they differ from what was written last.
    /// </summary>
    private void RealizeStrokeAlpha(XColor color, bool overPrint)
    {
        if (_renderer.Owner.Version < 14)
            return;

        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        var unchanged = _realizedStrokeColor is { } realized && realized.A == color.A && _realizedStrokeOverPrint == overPrint;
        #pragma warning restore S1244
        if (unchanged)
            return;

        var changesOverprint = overPrint || _realizedStrokeOverPrint;
        var extGState = _renderer.Owner.ExtGStateTable.GetStroke(color.A, changesOverprint ? overPrint : null);
        var gs = _renderer.Resources.AddExtGState(extGState);
        _renderer.AppendFormatString("{0} gs\n", gs);
        if (changesOverprint)
        {
            _realizedStrokeOverPrint = overPrint;
            _realizedNonStrokeOverPrint = false;
            _overprintInForce = true;
        }

        // Must create transparency group.
        if (_renderer.Page != null && color.A < 1)
            _renderer.Page.TransparencyUsed = true;
    }

    private const string SolidLine = "[]0 d\n";

    /// <summary>
    /// The dash operator the pen strokes with, written out as it goes into the content stream.
    /// </summary>
    private static string DashPatternOf(XPen pen)
    {
        const string frmt2 = Config.SignificantFigures2;
        var dot = pen.Width;
        var dash = 3 * dot;

        // Line width 0 is not recommended but valid.
        var dashStyle = pen.DashStyle;
        if (dot == 0)
            dashStyle = XDashStyle.Solid;

        switch (dashStyle)
        {
            case XDashStyle.Dash:
                return Format("[{0:" + frmt2 + "} {1:" + frmt2 + "}]0 d\n", dash, dot);

            case XDashStyle.Dot:
                return Format("[{0:" + frmt2 + "}]0 d\n", dot);

            case XDashStyle.DashDot:
                return Format("[{0:" + frmt2 + "} {1:" + frmt2 + "} {1:" + frmt2 + "} {1:" + frmt2 + "}]0 d\n", dash, dot);

            case XDashStyle.DashDotDot:
                return Format("[{0:" + frmt2 + "} {1:" + frmt2 + "} {1:" + frmt2 + "} {1:" + frmt2 + "} {1:" + frmt2 + "} {1:" + frmt2 + "}]0 d\n", dash, dot);

            case XDashStyle.Custom:
                return CustomDashPatternOf(pen);

            default:
                return SolidLine;
        }

        // The pen's width is checked before this is reached, where "w" is written.
        static string Format(string text, double first, double second = 0) =>
            string.Format(CultureInfo.InvariantCulture, text, first, second);
    }

    /// <summary>
    /// The dash operator for a pen with a dash pattern of its own.
    /// </summary>
    private static string CustomDashPatternOf(XPen pen)
    {
        const string format = Config.SignificantFigures3;

        // Every number is checked as it is written, as the Append methods check theirs: a
        // dash length that is not a number would otherwise reach the content stream.
        var pdf = new StringBuilder("[", 256);
        var len = pen._dashPattern == null ? 0 : pen._dashPattern.Length;
        for (var idx = 0; idx < len; idx++)
        {
            if (idx > 0)
                pdf.Append(' ');
            // ReSharper disable PossibleNullReferenceException
            XGraphicsPdfRenderer.EnsureWritable(
                pen._dashPattern[idx] * pen._width, "a dash pattern");
            // ReSharper restore PossibleNullReferenceException
            pdf.Append(PdfEncoders.ToString(pen._dashPattern[idx] * pen._width));
        }
        // Make an even number of values look like in GDI+
        if (len > 0 && len % 2 == 1)
        {
            pdf.Append(' ');
            XGraphicsPdfRenderer.EnsureWritable(0.2 * pen._width, "a dash pattern");
            pdf.Append(PdfEncoders.ToString(0.2 * pen._width));
        }
        XGraphicsPdfRenderer.EnsureWritable(
            pen._dashOffset * pen._width, "a dash pattern");
        pdf.AppendFormat(CultureInfo.InvariantCulture, "]{0:" + format + "} d\n", pen._dashOffset * pen._width);
        return pdf.ToString();
    }

    /// <summary>
    /// True when the last pen realized here strokes with a pattern rather than with a colour.
    /// </summary>
    /// <remarks>
    /// A flag rather than an invalidated <see cref="_realizedStrokeColor"/>, for two reasons. The
    /// colour a gradient pen leaves behind is the black stood in for it, and "no colour realized"
    /// is null, which the colour comparison reads as black - so neither value distinguishes a
    /// pattern from a black stroke. And treating null as "re-emit" for the colour would
    /// write an explicit black at the head of every content stream that opens with a black stroke,
    /// which is a change to every file the library writes for the sake of one that gradients.
    ///
    /// Without it, a pattern pen followed by <c>XPens.Black</c> wrote no "RG" - the remembered
    /// colour matched - and the black line was stroked with the pattern still in the state.
    /// </remarks>
    private bool _realizedStrokePattern;

    /// <summary>
    /// The operators that put the line style, the stroke alpha and overprint back to what a page
    /// starts with (ISO 32000-1 Tables 52 and 53), for content that was written as a page's own.
    /// Empty where none of them was changed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A form and the recording of a soft mask start in the state of wherever they are drawn, so
    /// there a parameter that has not been written is unknown, and is written.
    /// </para>
    /// <para>
    /// The blend mode is not here, because one in force was set by the caller for what is drawn
    /// next. The fill alpha and a gradient's soft mask are put back for every image before this.
    /// Nothing that draws writes the rendering intent, the flatness or the rest of those tables.
    /// </para>
    /// </remarks>
    internal string DefaultStrokeStateOperators()
    {
        var inherits = _inheritsStrokeColor || _renderer.Form != null;

        var operators = (Differs(_realizedLineWith, 1) ? "1 w " : "")
            + (Differs(_realizedLineCap, (int)XLineCap.Flat) ? "0 J " : "")
            + (Differs(_realizedLineJoin, (int)XLineJoin.Miter) ? "0 j " : "")
            + (Differs(_realizedMiterLimit, 10) ? "10 M " : "")
            + ((_realizedDashPattern == null ? inherits : _realizedDashPattern != SolidLine) ? "[] 0 d " : "");

        // Neither is ever written into an older document.
        if (_renderer.Owner.Version < 14)
            return operators;

        var table = _renderer.Owner.ExtGStateTable;
        if (_realizedStrokeColor is { } realized ? realized.A < 1 : inherits)
            operators += _renderer.Resources.AddExtGState(table.GetExtGStateStroke(1, false)) + " gs ";
        return operators + (inherits ? NoOverprintOperators() : DefaultOverprintOperators());

        // Less than zero is a parameter not written yet.
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        bool Differs(double realizedValue, double initial) =>
            realizedValue < 0 ? inherits : realizedValue != initial;
        #pragma warning restore S1244
    }

    /// <summary>
    /// The operators that put overprint back to what a page starts with. Empty where it was not
    /// changed.
    /// </summary>
    /// <remarks>
    /// Written wherever a form or a group is painted, so that the content of either can take
    /// overprint to be off until it switches it on.
    /// </remarks>
    internal string DefaultOverprintOperators() => _overprintInForce ? NoOverprintOperators() : "";

    private string NoOverprintOperators() =>
        _renderer.Resources.AddExtGState(_renderer.Owner.ExtGStateTable.GetExtGStateNoOverprint()) + " gs ";

    #endregion

    #region Fill

    /// <summary>
    /// The fill colour last written, or null when none has been, or a pattern has replaced it.
    /// </summary>
    /// <remarks>
    /// Null rather than <see cref="XColor.Empty"/> for the reason given on
    /// <see cref="_realizedStrokeColor"/>: Empty's alpha is 0, so a fully transparent fill matched
    /// it and was painted opaque. Null writes both the colour and the alpha.
    /// </remarks>
    private XColor? _realizedFillColor;

    /// <summary>
    /// Whether overprint is on for fills, as the content stream has been told.
    /// </summary>
    private bool _realizedNonStrokeOverPrint;

    /// <summary>
    /// The fill's constant alpha in force. Kept apart from <see cref="_realizedFillColor"/>, which a
    /// gradient forgets while the alpha stays in the state.
    /// </summary>
    private double _realizedFillAlpha = 1;

    /// <summary>
    /// Realizes the colours text or a path is painted with.
    /// </summary>
    /// <param name="brush">The brush the fill colour is taken from.</param>
    /// <param name="colorMode">Whether colours are written as RGB or CMYK.</param>
    /// <param name="renderingMode">
    /// The text rendering mode: 0 fills, 1 strokes, 2 does both. Anything else is treated as a
    /// path rather than as text.
    /// </param>
    /// <param name="simulatedStrokeWidth">
    /// The width in points of the stroke bold simulation draws round each glyph - the face's
    /// <see cref="XBoldSimulation.StrokeWidth"/> at the font's em size. Read only when there is no
    /// <paramref name="textPen"/>.
    /// </param>
    /// <param name="isForPen">True when realizing the stroking colour rather than the filling one.</param>
    /// <param name="textPen">
    /// The pen a stroking text rendering mode strokes with. Null falls back to a pen made from the
    /// brush's own colour, which is how bold simulation fattens a face that has no bold of its own.
    /// Ignored outside the text modes.
    /// </param>
    public void RealizeBrush(XBrush brush, PdfColorMode colorMode, int renderingMode, double simulatedStrokeWidth, bool isForPen = false, XPen textPen = null)
    {
        // Mode 0 fills, 1 strokes, 2 does both. Mode 3 paints nothing and is not produced here -
        // PDFKit does not produce it either, and nothing asks for invisible text.
        // Reference: TABLE 5.3  Text rendering modes / Page 402
        var fills = renderingMode is 0 or 2;
        var strokes = renderingMode is 1 or 2;

        var solidBrush = brush as XSolidBrush;

        // A stroking mode is answerable either by the caller's pen or, failing that, by a pen made
        // from the brush's colour. A filling one always needs the brush.
        var haveStroke = strokes && (textPen != null || solidBrush != null);
        var haveFill = fills && solidBrush != null;

        if (haveStroke || haveFill)
        {
            RealizeSolidPaint(solidBrush, textPen, fills, strokes, colorMode, simulatedStrokeWidth);
            return;
        }

        if (renderingMode != 0)
            throw new InvalidOperationException("Rendering modes other than 0 can only be used with solid color brushes.");

        if (brush is XBaseGradientBrush gradientBrush)
            RealizeGradientPattern(gradientBrush, isForPen);
    }

    /// <summary>
    /// Realizes the colours text is filled or stroked in, or both, which are plain colours rather
    /// than patterns.
    /// </summary>
    /// <remarks>
    /// Reached only when the rendering mode can be answered: a stroking mode by the caller's pen or
    /// the brush, a filling one by the brush. So once a filling mode has been checked for a brush,
    /// <paramref name="fills"/> and <paramref name="strokes"/> say exactly what is to be painted.
    /// </remarks>
    private void RealizeSolidPaint(XSolidBrush solidBrush, XPen textPen, bool fills, bool strokes,
        PdfColorMode colorMode, double simulatedStrokeWidth)
    {
        if (fills && solidBrush == null)
            throw new InvalidOperationException("A filling text rendering mode needs a solid color brush to fill with.");

        // Nothing here is a gradient, so a mask left over from one that was is taken off.
        RealizeGradientSoftMask(null);

        if (fills)
        {
            // Overprint is dropped when the same glyphs are stroked over the fill, as it was
            // when bold simulation was the only thing that ever stroked them.
            RealizeFillColor(solidBrush.Color, strokes ? false : solidBrush.Overprint, colorMode);
        }

        if (strokes)
        {
            // Come here for a caller who asked to stroke the text, or for bold simulation,
            // which fattens a face with no bold of its own by stroking it in its own colour.
            RealizePen(textPen ?? new XPen(solidBrush.Color, simulatedStrokeWidth), colorMode);
        }
    }

    /// <summary>
    /// Realizes a gradient as the pattern the fill, or with <paramref name="isForPen"/> the stroke,
    /// is painted with, under the soft mask a translucent gradient needs.
    /// </summary>
    private void RealizeGradientPattern(XBaseGradientBrush gradientBrush, bool isForPen)
    {
        Debug.Assert(UnrealizedCtm.IsIdentity, "Must realize ctm first.");
        var patternMatrix = _renderer.ViewToContentStream;
        patternMatrix.Prepend(EffectiveCtm);
        var pattern = new PdfShadingPattern(_renderer.Owner);
        pattern.SetupFromBrush(gradientBrush, patternMatrix, _renderer);
        var name = _renderer.Resources.AddPattern(pattern);

        // The constant alpha multiplies the mask, so one left by a solid brush would fade the
        // gradient again, and overprint left by one would reach it as well. A pen's are written by
        // RealizeStrokeAlpha.
        if (!isForPen && (_realizedFillAlpha < 1 || _realizedNonStrokeOverPrint))
            WriteFillAlpha(1, false);

        // A shading carries colour and no alpha, so a gradient between translucent
        // colours is painted under a mask built from the same geometry. A gradient whose
        // colours are both opaque takes this branch and writes nothing.
        RealizeGradientSoftMask(PdfGradientSoftMask.ForBrush(gradientBrush, patternMatrix, _renderer));

        if (isForPen)
        {
            _renderer.AppendFormatString("/Pattern CS\n", name);
            _renderer.AppendFormatString("{0} SCN\n", name);
        }
        else
        {
            _renderer.AppendFormatString("/Pattern cs\n", name);
            _renderer.AppendFormatString("{0} scn\n", name);
        }
        // Invalidate fill color.
        _realizedFillColor = null;

        // "SCN" replaced the *stroking* colour space, which the line above does not record
        // - so the pen path says so separately. RealizePen reaches this method only for a
        // pattern pen, and sets the flag back to false for every other kind.
        if (isForPen)
            _realizedStrokePattern = true;
    }

    /// <summary>
    /// True while a gradient's soft mask is in force, so that it can be taken off again.
    /// </summary>
    /// <remarks>
    /// The soft mask is part of the graphics state and applies to everything painted after it,
    /// not only to the gradient it was built for. It is cloned with the rest of this state, so a
    /// q/Q pair takes it off on its own; within one level it has to be taken off by hand.
    /// </remarks>
    private bool _realizedSoftMask;

    /// <summary>
    /// Takes off the soft mask a gradient left in force.
    /// </summary>
    internal void RealizeNoSoftMask() => RealizeGradientSoftMask(null);

    /// <summary>
    /// Puts a gradient's soft mask into force, or takes the one in force off.
    /// </summary>
    /// <param name="extGState">
    /// The state carrying the mask, or null for painting that needs no mask.
    /// </param>
    private void RealizeGradientSoftMask(PdfExtGState extGState)
    {
        if (extGState == null)
        {
            // Nothing to undo. This is the path every document that has never drawn a translucent
            // gradient takes, and it writes not one byte.
            if (!_realizedSoftMask)
                return;

            _renderer.AppendFormatString("{0} gs\n", _renderer.Resources.AddExtGState(_renderer.NoSoftMaskState));
            _realizedSoftMask = false;
            return;
        }

        _renderer.AppendFormatString("{0} gs\n", _renderer.Resources.AddExtGState(extGState));
        _realizedSoftMask = true;

        // A page carrying a soft mask needs the transparency group that says how to composite it.
        _renderer.Page?.TransparencyUsed = true;
    }

    private void RealizeFillColor(XColor color, bool overPrint, PdfColorMode colorMode)
    {
        color = RealizeFillComponents(color, colorMode);
        RealizeFillAlpha(color, overPrint);
        _realizedFillColor = color;
    }

    /// <summary>
    /// Writes the fill colour's space and components when they differ from those last realized.
    /// Answers the colour as written, in the document's colour mode unless it is a spot colour.
    /// </summary>
    private XColor RealizeFillComponents(XColor color, PdfColorMode colorMode)
    {
        if (color.Spot != null)
        {
            // Not converted to the document's colour mode: the mode says how process colour is
            // written, and a spot colour is not process colour. Its alternate is the caller's.
            RealizeSpotColor(color, _realizedFillColor, false);
            return color;
        }

        color = ColorSpaceHelper.EnsureColorMode(colorMode, color);
        if (colorMode != PdfColorMode.Cmyk)
        {
            // A spot colour last realized has the Separation space selected, and "rg" is what
            // selects DeviceRGB again - so its components matching this colour's is no reason to
            // skip it.
            if (_realizedFillColor is not { } realizedRgb || realizedRgb.Spot != null || realizedRgb.Rgb != color.Rgb)
            {
                _renderer.Append(PdfEncoders.ToString(color, PdfColorMode.Rgb));
                _renderer.Append(" rg\n");
            }
            return color;
        }

        if (_realizedFillColor is not { } realizedCmyk || realizedCmyk.Spot != null || !ColorSpaceHelper.IsEqualCmyk(realizedCmyk, color))
        {
            _renderer.Append(PdfEncoders.ToString(color, PdfColorMode.Cmyk));
            _renderer.Append(" k\n");
        }
        return color;
    }

    /// <summary>
    /// Writes the fill's constant alpha and overprint, through an ExtGState, when they differ from
    /// those last realized.
    /// </summary>
    private void RealizeFillAlpha(XColor color, bool overPrint)
    {
        if (_renderer.Owner.Version < 14)
            return;

        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        var unchanged = _realizedFillColor is { } realized && realized.A == color.A && _realizedNonStrokeOverPrint == overPrint;
        #pragma warning restore S1244
        if (unchanged)
            return;

        WriteFillAlpha(color.A, overPrint);

        // Must create transparency group.
        if (_renderer.Page != null && color.A < 1)
            _renderer.Page.TransparencyUsed = true;
    }

    private void WriteFillAlpha(double alpha, bool overPrint)
    {
        var changesOverprint = overPrint || _realizedNonStrokeOverPrint;
        var extGState = _renderer.Owner.ExtGStateTable.GetNonStroke(alpha, changesOverprint ? overPrint : null);
        var gs = _renderer.Resources.AddExtGState(extGState);
        _renderer.AppendFormatString("{0} gs\n", gs);
        _realizedFillAlpha = alpha;
        _realizedNonStrokeOverPrint = overPrint;
        _overprintInForce |= overPrint;
    }

    /// <summary>
    /// Selects a spot colour's Separation space and sets its tint, for filling or for stroking.
    /// </summary>
    /// <param name="color">A colour whose <see cref="XColor.Spot"/> is set.</param>
    /// <param name="realized">The colour last realized for the same operation, if any.</param>
    /// <param name="stroke">True for "CS"/"SCN", false for "cs"/"scn".</param>
    /// <remarks>
    /// The space is selected again only when the colorant changes: "cs" resets the colour to the
    /// space's initial tint of 1, so a change of tint alone is "scn" and no more. The caller says
    /// whether a pattern replaced the space since, by passing null for <paramref name="realized"/>.
    /// </remarks>
    private void RealizeSpotColor(XColor color, XColor? realized, bool stroke)
    {
        var sameSpace = realized is { Spot: { } realizedSpot } && realizedSpot.Equals(color.Spot);

        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (sameSpace && realized.Value.Tint == color.Tint)
            return;
        #pragma warning restore S1244

        if (!sameSpace)
        {
            var colorSpace = _renderer.Owner.SpotColorTable.GetColorSpace(color.Spot);
            var name = _renderer.Resources.AddColorSpace(colorSpace);
            _renderer.AppendFormatString(stroke ? "{0} CS\n" : "{0} cs\n", name);
        }

        _renderer.AppendFormatArgs("{0:" + Config.SignificantFigures3 + (stroke ? "} SCN\n" : "} scn\n"), color.Tint);
    }

    internal void RealizeNonStrokeTransparency(double transparency, PdfColorMode colorMode)
    {
        // With nothing realized the colour is still written, as it was when this read Empty.
        var color = _realizedFillColor ?? XColor.Empty;
        color.A = transparency;
        RealizeFillColor(color, false, colorMode);
    }

    #endregion

    #region Text

    internal PdfFont RealizedFont;
    private string _realizedFontName = string.Empty;
    private double _realizedFontSize;

    /// <summary>
    /// The text rendering mode the content stream has been told about.
    /// </summary>
    /// <remarks>
    /// Read by the renderer when a string is drawn out of more than one face and the faces do not
    /// agree about bold simulation, so that it can vary the mode per segment and put back what
    /// this state believes at the end. Telling this state what happened instead would be one more
    /// thing to keep in step, and it would have to be undone again for the next string.
    /// </remarks>
    internal int RealizedRenderingMode { get; private set; }  // Reference: TABLE 5.2  Text state operators / Page 398

    /// <summary>The character spacing the content stream has been told about.</summary>
    /// <inheritdoc cref="RealizedRenderingMode" path="/remarks"/>
    internal double RealizedCharSpace { get; private set; }  // Reference: TABLE 5.2  Text state operators / Page 398

    private double _realizedWordSpace;  // Reference: TABLE 5.2  Text state operators / Page 398
    private double _realizedTextRise;  // Reference: TABLE 5.2  Text state operators / Page 398

    // Not 0: a content stream starts with a horizontal scaling of 100 percent, and a state that
    // thought otherwise would write a redundant Tz in front of the first string on every page.
    private double _realizedHorizontalScaling = 100;  // Reference: TABLE 5.2  Text state operators / Page 398

    /// <summary>
    /// Returns true if the word spacing asked for has to be drawn by spacing the words out
    /// individually, because Tw cannot express it for this font.
    /// </summary>
    /// <remarks>
    /// Tw applies to every occurrence of the <em>single-byte</em> character code 32, and expressly
    /// not to the byte 32 inside a multiple-byte code (PDF 32000-1 section 9.3.3). A font embedded
    /// as Identity-H writes two-byte codes, so Tw is silently inert for it.
    /// <para>
    /// That is the usual case rather than the odd one: GlobalFontSettings.DefaultFontEncoding is
    /// Unicode, so every XFont built without options of its own is a font Tw cannot speak for.
    /// </para>
    /// </remarks>
    public static bool NeedsWordSpacingByHand(XFont font, XStringFormat format)
        => font.Unicode && format.WordSpacing != 0;

    /// <summary>
    /// The text rendering mode that paints text with the brush and pen given: 0 fills, 1 strokes,
    /// 2 does both. Bold simulation strokes whether or not the caller asked for it.
    /// </summary>
    /// <remarks>
    /// This is PDFKit's rule, which never produces mode 3 - text painted no way at all - and so
    /// neither does this. XGraphics.DrawString rejects a call with neither pen nor brush before it
    /// gets this far, the same way DrawRectangle does.
    /// </remarks>
    public static int TextRenderingMode(XBrush brush, XPen pen, bool boldSimulation, TextPass pass)
    {
        if (pass != TextPass.Only)
            return pass == TextPass.Fill ? 0 : 1;

        var strokes = pen != null || boldSimulation;
        if (brush == null)
            return 1;
        return strokes ? 2 : 0;
    }

    /// <param name="font">The font the string was asked for in.</param>
    /// <param name="brush">The brush the text is filled with.</param>
    /// <param name="pen">The pen the caller asked the text to be stroked with, if any.</param>
    /// <param name="boldSimulation">
    /// How the face of the string that simulates bold does it, or null when none of them does -
    /// which decides whether the glyphs are stroked at all, how heavily, and how far apart they sit.
    /// </param>
    /// <param name="format">The format the string is drawn with.</param>
    /// <param name="pass">Which of the string's paints are wanted now.</param>
    public void RealizeFont(XFont font, XBrush brush, XPen pen, XBoldSimulation boldSimulation, XStringFormat format,
        TextPass pass)
    {
        const string numberFormat = Config.SignificantFigures3;

        var renderingMode = TextRenderingMode(brush, pen, boldSimulation != null, pass);

        RealizeBrush(brush, _renderer.ColorMode, renderingMode,
            font.Size * (boldSimulation?.StrokeWidth ?? 0), false, pen); // _renderer.page.document.Options.ColorMode);

        // Realize rendering mode.
        if (RealizedRenderingMode != renderingMode)
        {
            _renderer.AppendFormatInt("{0} Tr\n", renderingMode);
            RealizedRenderingMode = renderingMode;
        }

        // Realize character spacing. Bold simulation widens every glyph with a spacing of its own,
        // and the caller's spacing is added to that rather than replaced by it - otherwise asking
        // for a spacing on a simulated-bold font would quietly un-bolden it.
        //
        // Keyed on the simulation rather than on the rendering mode: a caller who strokes their
        // text is in mode 2 as well, and owes none of this widening.
        var charSpace = format.CharacterSpacing;
        if (boldSimulation != null)
            charSpace += font.Size * boldSimulation.CharacterSpacing;

        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (RealizedCharSpace != charSpace)
        #pragma warning restore S1244
        {
            _renderer.AppendFormatDouble("{0:" + numberFormat + "} Tc\n", charSpace);
            RealizedCharSpace = charSpace;
        }

        // Realize word spacing. Held at zero for the fonts Tw cannot speak for, rather than
        // written and silently ignored; DrawString spaces those out with a TJ array instead.
        var wordSpace = NeedsWordSpacingByHand(font, format) ? 0 : format.WordSpacing;
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (_realizedWordSpace != wordSpace)
        #pragma warning restore S1244
        {
            _renderer.AppendFormatDouble("{0:" + numberFormat + "} Tw\n", wordSpace);
            _realizedWordSpace = wordSpace;
        }

        // Realize horizontal scaling.
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (_realizedHorizontalScaling != format.HorizontalScaling)
        #pragma warning restore S1244
        {
            _renderer.AppendFormatDouble("{0:" + numberFormat + "} Tz\n", format.HorizontalScaling);
            _realizedHorizontalScaling = format.HorizontalScaling;
        }

        // Realize text rise. Ts sits in the text rendering matrix rather than the text matrix, so
        // it lifts the glyphs off the baseline without disturbing where Td puts the next one.
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (_realizedTextRise != format.TextRise)
        #pragma warning restore S1244
        {
            _renderer.AppendFormatDouble("{0:" + numberFormat + "} Ts\n", format.TextRise);
            _realizedTextRise = format.TextRise;
        }

        RealizedFont = null;
        var fontName = _renderer.GetFontName(font, out RealizedFont);
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        if (fontName == _realizedFontName && _realizedFontSize == font.Size)
        #pragma warning restore S1244
            return;

        _renderer.AppendFormatFont("{0} {1:" + numberFormat + "} Tf\n", fontName, font.Size);
        _realizedFontName = fontName;
        _realizedFontSize = font.Size;
    }

    /// <summary>
    /// The operators that put each text state parameter this state has changed back to its default,
    /// for content that takes them all to be at it. Empty where none was changed.
    /// </summary>
    /// <remarks>
    /// The horizontal scaling is apart, in <see cref="HasDefaultHorizontalScaling"/>.
    /// </remarks>
    internal string DefaultTextStateOperators()
    {
        #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
        return (RealizedRenderingMode != 0 ? "0 Tr " : "")
            + (RealizedCharSpace != 0 ? "0 Tc " : "")
            + (_realizedWordSpace != 0 ? "0 Tw " : "")
            + (_realizedTextRise != 0 ? "0 Ts " : "");
        #pragma warning restore S1244
    }

    #pragma warning disable S1244 // Exact on purpose: compared with the value last written, so any change at all is a change.
    internal bool HasDefaultHorizontalScaling => _realizedHorizontalScaling == 100;
    #pragma warning restore S1244

    public XPoint RealizedTextPosition;

    /// <summary>
    /// How far the text transformation matrix currently skews to the right, as the tangent of the
    /// angle - the M21 component the last Tm set. Zero for upright text.
    /// </summary>
    /// <remarks>
    /// This was a bool while a 20° italic simulation was the only thing that ever skewed text.
    /// It is a number now because a caller can ask for an oblique angle of their own, and because
    /// two skews compose by adding their tangents, so simulation and request are one value here.
    /// </remarks>
    public double RealizedTextSkew;

    #endregion

    #region Blend mode

    // Null in a form that has written none, where the mode is whatever the form is drawn in.
    public XBlendMode? RealizedBlendMode =>
        _realizedBlendMode ?? (_renderer.Form == null ? XBlendMode.Normal : null);

    private XBlendMode? _realizedBlendMode;

    public void RealizeBlendMode() => RealizeBlendMode(_renderer.Gfx.AssignedBlendMode);

    /// <param name="assigned">The mode the caller set, or null where none was ever set.</param>
    public void RealizeBlendMode(XBlendMode? assigned)
    {
        if (assigned is not { } mode || mode == RealizedBlendMode || _renderer.Owner.Version < 14)
            return;

        var extGState = _renderer.Owner.ExtGStateTable.GetExtGStateBlendMode(mode);
        _renderer.AppendFormatString("{0} gs\n", _renderer.Resources.AddExtGState(extGState));
        _realizedBlendMode = mode;

        if (mode != XBlendMode.Normal)
            _renderer.Page?.TransparencyUsed = true;
    }

    #endregion

    #region Transformation

    /// <summary>
    /// The already realized part of the current transformation matrix.
    /// </summary>
    public XMatrix RealizedCtm;

    /// <summary>
    /// The not yet realized part of the current transformation matrix.
    /// </summary>
    public XMatrix UnrealizedCtm;

    /// <summary>
    /// Product of RealizedCtm and UnrealizedCtm.
    /// </summary>
    public XMatrix EffectiveCtm;

    /// <summary>
    /// Inverse of EffectiveCtm used for transformation.
    /// </summary>
    public XMatrix InverseEffectiveCtm;

    public XMatrix WorldTransform;

    public void AddTransform(XMatrix value, XMatrixOrder matrixOrder)
    {
        // A cm operator can only prepend, so XGraphics turns an appended transform into the
        // equivalent prepend before it gets here.
        if (matrixOrder == XMatrixOrder.Append)
            throw new NotImplementedException("XMatrixOrder.Append");
        var transform = value;
        if (_renderer.Gfx.PageDirection == XPageDirection.Downwards)
        {
            // Take chirality into account and
            // invert the direction of rotation. Subtracted from zero rather than negated, so that
            // the zero of a plain translation stays a zero and is not written "-0".
            transform.M12 = 0 - value.M12;
            transform.M21 = 0 - value.M21;
        }
        UnrealizedCtm.Prepend(transform);

        WorldTransform.Prepend(value);
    }

    /// <summary>
    /// Realizes the CTM.
    /// </summary>
    public void RealizeCtm()
    {
        if (UnrealizedCtm.IsIdentity)
            return;

        Debug.Assert(!UnrealizedCtm.IsIdentity, "mrCtm is unnecessarily set.");

        const string format = Config.SignificantFigures7;

        var matrix = UnrealizedCtm.GetElements();
        // Use up to six decimal digits to prevent round up problems.
        _renderer.AppendFormatArgs("{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" + format + "} cm\n",
            matrix[0], matrix[1], matrix[2], matrix[3], matrix[4], matrix[5]);

        RealizedCtm.Prepend(UnrealizedCtm);
        UnrealizedCtm = new XMatrix();
        EffectiveCtm = RealizedCtm;
        InverseEffectiveCtm = EffectiveCtm;
        InverseEffectiveCtm.Invert();
    }
    #endregion

    #region Clip Path

    public void SetAndRealizeClipRect(XRect clipRect)
    {
        var clipPath = new XGraphicsPath();
        clipPath.AddRectangle(clipRect);
        RealizeClipPath(clipPath);
    }

    public void SetAndRealizeClipPath(XGraphicsPath clipPath)
    {
        RealizeClipPath(clipPath);
    }

    private void RealizeClipPath(XGraphicsPath clipPath)
    {
        _renderer.BeginGraphicMode();
        RealizeCtm();
        _renderer.AppendPath(clipPath.CorePath);
        _renderer.Append(clipPath.FillMode == XFillMode.Winding ? "W n\n" : "W* n\n");
    }

    #endregion
}
