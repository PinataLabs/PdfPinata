#region Copyright
//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfPinata.com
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
using System.Globalization;
using System.Text;
using PdfPinata.Drawing;
using PdfPinata.Drawing.Pdf;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// Which of a gradient's two ramps a shading carries.
/// </summary>
/// <remarks>
/// A gradient between translucent colours is drawn twice: once in colour, and once in grey as
/// the group of a luminosity soft mask, where how light the shading is at a point is how much of
/// the colour shows through there. Both are built by the same code from the same brush, so the
/// mask cannot follow a different axis, a different extent or a different interpolation from the
/// colour it masks.
/// </remarks>
internal enum PdfShadingChannel
{
    /// <summary>The colours of the gradient, in the document's colour mode.</summary>
    Color,

    /// <summary>The alpha of the gradient's colours, as grey levels.</summary>
    Alpha
}

/// <summary>
/// Represents a shading dictionary.
/// </summary>
public sealed class PdfShading : PdfDictionary
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PdfShading"/> class.
    /// </summary>
    public PdfShading(PdfDocument document)
        : base(document)
    { }

    /// <summary>
    /// Sets the shading up from a gradient brush.
    /// </summary>
    /// <returns>
    /// The matrix from the space the shading's coordinates are written in to the space that
    /// <see cref="XGraphicsPdfRenderer.WorldToView"/> answers in, for the caller to prepend to
    /// the pattern matrix. It is the identity wherever the coordinates can be written in that
    /// space directly, which is every gradient with no transform of its own and every radial
    /// gradient whose transform does not stretch its circles into ellipses.
    /// </returns>
    internal XMatrix SetupFromBrush(XBaseGradientBrush brush, XMatrix viewToContentStream, XGraphicsPdfRenderer renderer,
        PdfShadingChannel channel = PdfShadingChannel.Color)
    {
        if (brush is XConicGradientBrush conicBrush)
            return SetupFromBrush(conicBrush, viewToContentStream, renderer, channel);
        if (brush is XRadialGradientBrush radialBrush)
            return SetupFromBrush(radialBrush, viewToContentStream, renderer, channel);
        if (brush is XLinearGradientBrush linearBrush)
            return SetupFromBrush(linearBrush, viewToContentStream, renderer, channel);
        throw new ArgumentException("Unsupported gradient brush: " + brush, nameof(brush));
    }

    /// <summary>
    /// Sets the shading up from a conic gradient brush, as a type 4 shading: a mesh of triangular
    /// wedges about the centre.
    /// </summary>
    /// <remarks>
    /// The vertices are written in the space of the content stream rather than the brush's, because
    /// edges of wedges have to lie along that space's axes (see <see cref="ConicMesh"/>). So the
    /// matrix returned takes the pattern matrix back to the identity. A mesh is a stream, and so the
    /// shading is an indirect object.
    /// </remarks>
    private XMatrix SetupFromBrush(XConicGradientBrush brush, XMatrix viewToContentStream,
        XGraphicsPdfRenderer renderer, PdfShadingChannel channel)
    {
        var colorMode = ColorModeOf(brush);
        var brushToView = BrushToView(brush, renderer);
        var brushToContentStream = brushToView;
        brushToContentStream.Append(viewToContentStream);

        var seen = renderer.VisibleAreas();
        if (renderer.PaintedCorners() is { } shape)
        {
            viewToContentStream.Transform(shape);
            seen.Add(shape);
        }

        var mesh = ConicMesh.Build(brush, brushToContentStream, seen, colorMode, channel);

        _document._irefTable.Add(this);
        Elements[Keys.ShadingType] = new PdfInteger(4);
        Elements[Keys.ColorSpace] = new PdfName(ColorSpaceOf(colorMode, channel));
        Elements["/BitsPerCoordinate"] = new PdfInteger(32);
        Elements["/BitsPerComponent"] = new PdfInteger(16);
        Elements["/BitsPerFlag"] = new PdfInteger(8);
        Elements["/Decode"] = new PdfLiteral("[" + string.Join(" ",
            Array.ConvertAll(mesh.Decode, number => number.ToString("0", CultureInfo.InvariantCulture))) + "]");
        CreateStream([]).SetContent(mesh.Data, _document.Options.CompressContentStreams);

        // A transform that flattens the plane is left to the pattern matrix, as a radial
        // gradient's is.
        if (!brushToContentStream.HasInverse)
            return brushToView;

        var contentStreamToView = viewToContentStream;
        contentStreamToView.Invert();
        return contentStreamToView;
    }

    /// <summary>
    /// Sets the shading up from a radial gradient brush, as a type 3 shading.
    /// </summary>
    /// <remarks>
    /// A type 3 shading is two circles, and a circle stays a circle only under a transform that
    /// scales every direction alike. The transform of the graphics is already in the pattern
    /// matrix; what lies between the brush and the pattern's space is the brush's own transform
    /// and the flip from the top-left space <see cref="XGraphics"/> draws in to the bottom-left
    /// space of the page. Where that mapping scales every direction alike, the circles are
    /// mapped into the pattern's space and written there, as they always were. Where it does
    /// not - a brush stretched wider than it is tall - each circle has become an ellipse that no
    /// type 3 shading can describe in that space. So the circles are written as the brush states
    /// them, and the mapping goes into the pattern matrix, which turns them into the ellipses the
    /// drawing asks for.
    /// </remarks>
    internal XMatrix SetupFromBrush(XRadialGradientBrush brush, XMatrix viewToContentStream, XGraphicsPdfRenderer renderer,
        PdfShadingChannel channel = PdfShadingChannel.Color)
    {
        ArgumentNullException.ThrowIfNull(brush);

        var colorMode = ColorModeOf(brush);
        Elements[Keys.ShadingType] = new PdfInteger(3);
        Elements[Keys.ColorSpace] = new PdfName(ColorSpaceOf(colorMode, channel));

        var brushToView = BrushToView(brush, renderer);

        XPoint p1, p2;
        double r1, r2;
        XMatrix shadingToView;
        if (ScalesAlike(brushToView, out var scale))
        {
            p1 = brushToView.Transform(brush.Center1);
            p2 = brushToView.Transform(brush.Center2);
            r1 = brush.R1 * scale;
            r2 = brush.R2 * scale;
            shadingToView = XMatrix.Identity;
        }
        else
        {
            p1 = brush.Center1;
            p2 = brush.Center2;
            r1 = brush.R1;
            r2 = brush.R2;
            shadingToView = brushToView;
        }

        if (!brush.Repeat || !TryRepeat(brush, p1, p2, r1, r2, true, shadingToView, viewToContentStream, renderer, channel))
        {
            const string format = Config.SignificantFigures3;
            Elements[Keys.Coords] = new PdfLiteral("[{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "} {4:" + format + "} {5:" + format + "}]", p1.X, p1.Y, r1, p2.X, p2.Y, r2);
            Elements[Keys.Function] = GradientFunction(brush.Stops, colorMode, channel);
            SetExtend(brush);
        }

        return shadingToView;
    }

    /// <summary>
    /// Sets the shading up from a linear gradient brush, as a type 2 shading.
    /// </summary>
    /// <remarks>
    /// With no transform of the brush's own, the axis is mapped into the pattern's space and
    /// written there, as it always was. With one, the axis is written as the brush states it, and
    /// the brush's transform goes into the pattern matrix together with the graphics' transform.
    /// Mapping the two end points alone would keep the axis but not the angle the bands make
    /// with it, and a transform that scales one direction more than another changes that angle.
    /// </remarks>
    internal XMatrix SetupFromBrush(XLinearGradientBrush brush, XMatrix viewToContentStream, XGraphicsPdfRenderer renderer,
        PdfShadingChannel channel = PdfShadingChannel.Color)
    {
        ArgumentNullException.ThrowIfNull(brush);

        var colorMode = ColorModeOf(brush);
        Elements[Keys.ShadingType] = new PdfInteger(2);
        Elements[Keys.ColorSpace] = new PdfName(ColorSpaceOf(colorMode, channel));

        Func<XPoint, XPoint> map;
        XMatrix shadingToView;
        if (brush.Matrix.IsIdentity)
        {
            map = renderer.WorldToView;
            shadingToView = XMatrix.Identity;
        }
        else
        {
            map = point => point;
            shadingToView = BrushToView(brush, renderer);
        }

        double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
        if (brush.UseRect)
        {
            var pt1 = map(brush.Rect.TopLeft);
            var pt2 = map(brush.Rect.BottomRight);

            switch (brush.LinearGradientMode)
            {
                case XLinearGradientMode.Horizontal:
                    x1 = pt1.X;
                    y1 = pt1.Y;
                    x2 = pt2.X;
                    y2 = pt1.Y;
                    break;

                case XLinearGradientMode.Vertical:
                    x1 = pt1.X;
                    y1 = pt1.Y;
                    x2 = pt1.X;
                    y2 = pt2.Y;
                    break;

                case XLinearGradientMode.ForwardDiagonal:
                    x1 = pt1.X;
                    y1 = pt1.Y;
                    x2 = pt2.X;
                    y2 = pt2.Y;
                    break;

                case XLinearGradientMode.BackwardDiagonal:
                    x1 = pt2.X;
                    y1 = pt1.Y;
                    x2 = pt1.X;
                    y2 = pt2.Y;
                    break;
            }
        }
        else
        {
            var pt1 = map(brush.Point1);
            var pt2 = map(brush.Point2);

            x1 = pt1.X;
            y1 = pt1.Y;
            x2 = pt2.X;
            y2 = pt2.Y;
        }

        if (!brush.Repeat || !TryRepeat(brush, new XPoint(x1, y1), new XPoint(x2, y2), 0, 0, false,
                shadingToView, viewToContentStream, renderer, channel))
        {
            const string format = Config.SignificantFigures3;
            Elements[Keys.Coords] = new PdfLiteral("[{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "}]", x1, y1, x2, y2);
            Elements[Keys.Function] = GradientFunction(brush.Stops, colorMode, channel);
            SetExtend(brush);
        }

        return shadingToView;
    }

    /// <summary>
    /// Writes the coordinates, function and extension of a repeating gradient: an axis lengthened
    /// until it covers what is being painted, and a function that goes through the period as many
    /// times as that takes.
    /// </summary>
    /// <remarks>
    /// What is covered is what can be seen of the page or form being drawn on, narrowed to the
    /// bounds of the shape where the renderer knows them: text and cardinal splines state none.
    /// Narrowing matters beyond the size of the file, because PDFium samples a shading at 256
    /// points along its whole axis, however many periods those have to show.
    /// </remarks>
    /// <returns>
    /// False, with nothing written, where nothing can be worked out: the pattern matrix flattens
    /// the plane, or no circle of the gradient reaches the page.
    /// </returns>
    private bool TryRepeat(XBaseGradientBrush brush, XPoint p1, XPoint p2, double r1, double r2, bool radial,
        XMatrix shadingToView, XMatrix viewToContentStream, XGraphicsPdfRenderer renderer, PdfShadingChannel channel)
    {
        var colorMode = ColorModeOf(brush);
        var stops = brush.Stops;

        // Unrounded, or the error would add up from one period to the next.
        var first = stops[0].Offset;
        var period = stops[^1].Offset - first;

        // Two points or circles that are one give the gradient no length to repeat along. CSS
        // paints the average then too.
        var noise = GradientRepeat.Noise(r1, r2, p1, p2);
        var distance = GradientRepeat.Distance(p1, p2);
        var growth = r2 - r1;
        if (distance <= noise && (!radial || Math.Abs(growth) <= noise))
        {
            WriteAverage(radial, p1, p2, r1, r2, GradientRepeat.Average(stops, period == 0, colorMode),
                colorMode, channel);
            return true;
        }

        var contentStreamToShading = viewToContentStream;
        contentStreamToShading.Prepend(shadingToView);
        if (!contentStreamToShading.HasInverse)
            return false;
        contentStreamToShading.Invert();

        double from = double.NegativeInfinity, to = double.PositiveInfinity;

        // What is seen is inside every one of the areas and inside the shape, so each of their
        // stretches holds it.
        bool Narrow(XPoint[] corners)
        {
            if (!GradientRepeat.TrySpan(p1, p2, r1, r2, radial, corners, out var areaFrom, out var areaTo))
                return false;

            if (Math.Max(from, areaFrom) < Math.Min(to, areaTo))
            {
                from = Math.Max(from, areaFrom);
                to = Math.Min(to, areaTo);
            }

            return true;
        }

        foreach (var area in renderer.VisibleAreas())
        {
            contentStreamToShading.Transform(area);
            if (!Narrow(area))
                return false;
        }

        if (renderer.PaintedCorners() is { } shape)
        {
            var viewToShading = shadingToView;
            viewToShading.Invert();
            viewToShading.Transform(shape);
            Narrow(shape);
        }

        // A cone that opens away from the shape reaches it in one point, and PDFium fills the whole
        // shape from two circles that differ by their rounding alone. What is added are the larger
        // circles, whose radius cannot fall below nothing and which reach nothing that is seen.
        if (radial && to - from < period)
        {
            if (growth < 0)
                from = to - period;
            else
                to = from + period;
        }

        // The stretch in periods, counted from the first stop.
        var start = (from - first) / period;
        var end = (to - first) / period;

        if (period > 0 && Math.Ceiling(end) - Math.Floor(start) <= GradientRepeat.MaximumPeriods)
        {
            var q1 = new XPoint(p1.X + from * (p2.X - p1.X), p1.Y + from * (p2.Y - p1.Y));
            var q2 = new XPoint(p1.X + to * (p2.X - p1.X), p1.Y + to * (p2.Y - p1.Y));
            WriteRepeated(radial, q1, Math.Max(0, r1 + from * growth), q2, Math.Max(0, r1 + to * growth),
                RepeatedFunction(stops, first, period, start, end, colorMode, channel));
        }
        else
        {
            WriteAverage(radial, p1, p2, r1, r2, GradientRepeat.Average(stops, period == 0, colorMode),
                colorMode, channel);
        }

        return true;
    }

    /// <summary>
    /// Writes one colour over everything the gradient covers. Its own geometry may be two numbers
    /// that are written as one, or a band too thin to be drawn, so where it is short it is stated
    /// afresh: any geometry that covers the plane, where this one does, and otherwise the same
    /// circles by two that are further apart.
    /// </summary>
    private void WriteAverage(bool radial, XPoint p1, XPoint p2, double r1, double r2, XColor average,
        PdfColorMode colorMode, PdfShadingChannel channel)
    {
        const double apart = 100;
        var function = RampFunction(average, average, colorMode, channel);
        var noise = GradientRepeat.Noise(r1, r2, p1, p2);
        var distance = GradientRepeat.Distance(p1, p2);
        var growth = r2 - r1;

        // An axis extended both ways covers the plane, and so do circles of which one holds the
        // other, as one circle growing about its centre does.
        if (!radial)
        {
            WriteRepeated(false, p1, 0, new XPoint(p1.X + apart, p1.Y), 0, function);
        }
        else if (distance <= noise || Math.Abs(growth) - distance > noise)
        {
            WriteRepeated(true, p1, 0, p1, apart, function);
        }
        else if (distance < apart)
        {
            // Towards the larger circles, so that neither radius is less than nothing.
            var step = (growth < 0 ? -apart : apart) / distance;
            var further = new XPoint(p1.X + step * (p2.X - p1.X), p1.Y + step * (p2.Y - p1.Y));
            WriteRepeated(true, p1, r1, further, r1 + step * growth, function);
        }
        else
        {
            WriteRepeated(true, p1, r1, p2, r2, function);
        }
    }

    private void WriteRepeated(bool radial, XPoint p1, double r1, XPoint p2, double r2, PdfDictionary function)
    {
        const string format = Config.SignificantFigures7;
        var numbers = radial ? new[] { p1.X, p1.Y, r1, p2.X, p2.Y, r2 } : new[] { p1.X, p1.Y, p2.X, p2.Y };
        Elements[Keys.Coords] = new PdfLiteral("[" + string.Join(" ",
            Array.ConvertAll(numbers, number => number.ToString(format, CultureInfo.InvariantCulture))) + "]");
        Elements[Keys.Function] = function;

        // The axis already covers what is painted. Extending it costs nothing and leaves no
        // hairline where a rounded coordinate falls short of a corner.
        Elements[Keys.Extend] = new PdfLiteral("[true true]");
    }

    /// <summary>
    /// A stitching function that names one function of the period over and over, so that the file
    /// grows by a few bytes for each repeat rather than by the whole period.
    /// </summary>
    private PdfDictionary RepeatedFunction(XGradientStop[] stops, double first, double period, double start,
        double end, PdfColorMode colorMode, PdfShadingChannel channel)
    {
        // A stretch this close to a whole number of periods is one, or the piece left over would be
        // too thin for its bound to be told from the end of the domain.
        const double slack = 1e-6;
        var firstRepeat = Math.Floor(start + slack);
        var count = Math.Max(1, (int)(Math.Ceiling(end - slack) - firstRepeat));

        var within = Array.ConvertAll(stops, stop => new XGradientStop(stop.Color,
            (stop.Offset - first) / period));
        var one = GradientFunction(within, colorMode, channel, holdEnds: false);
        _document._irefTable.Add(one);

        var functions = new PdfArray();
        var bounds = new StringBuilder("[");
        var encode = new StringBuilder("[");
        for (var index = 0; index < count; index++)
        {
            functions.Elements.Add(one.Reference);
            var from = index == 0 ? Math.Max(0, start - firstRepeat) : 0;
            var to = index == count - 1 ? Math.Min(1, end - (firstRepeat + index)) : 1;
            if (index > 0)
            {
                if (index > 1)
                    bounds.Append(' ');
                var bound = (firstRepeat + index - start) / (end - start);
                bounds.Append(bound.ToString("0.############", CultureInfo.InvariantCulture));
                encode.Append(' ');
            }

            encode.Append(from.ToString("0.#######", CultureInfo.InvariantCulture)).Append(' ')
                .Append(to.ToString("0.#######", CultureInfo.InvariantCulture));
        }

        return Stitching(functions, bounds.Append(']').ToString(), encode.Append(']').ToString());
    }

    /// <summary>
    /// Writes <c>/Extend</c> when the brush asks for either end to be extended. When it asks for
    /// neither, which is the default, nothing is written, so a document that never sets either
    /// property is written exactly as it was before they had any effect.
    /// </summary>
    private void SetExtend(XBaseGradientBrush brush)
    {
        if (brush.ExtendLeft || brush.ExtendRight)
        {
            Elements[Keys.Extend] = new PdfLiteral("[{0} {1}]",
                brush.ExtendLeft ? "true" : "false", brush.ExtendRight ? "true" : "false");
        }
    }

    /// <summary>
    /// The mapping from the space a brush's points are given in to the renderer's view space:
    /// the brush's own transform first, then the graphics' transform and the flip to the page.
    /// </summary>
    /// <remarks>
    /// <see cref="XGraphicsPdfRenderer.WorldToView"/> is affine, so where it takes three points
    /// is the whole of it.
    /// </remarks>
    private static XMatrix BrushToView(XBaseGradientBrush brush, XGraphicsPdfRenderer renderer)
    {
        var brushMatrix = brush.Matrix;
        var origin = renderer.WorldToView(brushMatrix.Transform(new XPoint(0, 0)));
        var unitX = renderer.WorldToView(brushMatrix.Transform(new XPoint(1, 0)));
        var unitY = renderer.WorldToView(brushMatrix.Transform(new XPoint(0, 1)));
        return new XMatrix(unitX.X - origin.X, unitX.Y - origin.Y,
            unitY.X - origin.X, unitY.Y - origin.Y, origin.X, origin.Y);
    }

    /// <summary>
    /// Whether a matrix scales every direction by the same factor. It may turn or mirror, but it
    /// never squashes, so a circle is still a circle after it.
    /// </summary>
    private static bool ScalesAlike(XMatrix matrix, out double scale)
    {
        double a = matrix.M11, b = matrix.M12, c = matrix.M21, d = matrix.M22;
        scale = Math.Sqrt(a * a + b * b);

        var slack = 1e-9 * Math.Max(1, scale);
        var turns = Math.Abs(a - d) <= slack && Math.Abs(b + c) <= slack;
        var mirrors = Math.Abs(a + d) <= slack && Math.Abs(b - c) <= slack;
        return scale > 0 && (turns || mirrors);
    }

    /// <summary>
    /// The colour mode everything about a gradient is written in, its colour space included.
    /// </summary>
    /// <remarks>
    /// A shading has one colour space for all its colours, so where the document leaves it to each
    /// colour the stops answer together. They are CMYK if every one of them is, and RGB if some are.
    /// Where none is, the mode is left as it is: RGB and grey are both written as RGB, and converting
    /// a grey would round its alpha.
    /// </remarks>
    private PdfColorMode ColorModeOf(XBaseGradientBrush brush)
    {
        static bool IsCmyk(XGradientStop stop) => stop.Color.ColorSpace == XColorSpace.Cmyk;

        var colorMode = _document.Options.ColorMode;
        if (colorMode != PdfColorMode.Undefined || !Array.Exists(brush.Stops, IsCmyk))
            return colorMode;

        return Array.TrueForAll(brush.Stops, IsCmyk) ? PdfColorMode.Cmyk : PdfColorMode.Rgb;
    }

    /// <summary>
    /// The colour space a shading carrying the given channel is expressed in.
    /// </summary>
    private static string ColorSpaceOf(PdfColorMode colorMode, PdfShadingChannel channel)
    {
        // A luminosity mask is read as a single grey level, which is why the group it belongs to
        // is in DeviceGray as well.
        if (channel == PdfShadingChannel.Alpha)
            return "/DeviceGray";

        return colorMode != PdfColorMode.Cmyk ? "/DeviceRGB" : "/DeviceCMYK";
    }

    // Offsets are counted in this many steps from 0 to 1, and stops at one step are at one offset.
    private const int OffsetSteps = 100_000;

    // A hard edge at offset 0 or 1 leaves the outer colour, which an extended end carries on, no
    // stretch of the domain. It is given half a step, so that no other bound can land on it.
    private const double EndSliver = 0.5 / OffsetSteps;

    /// <summary>
    /// The function that carries one of the gradient's channels through its stops: one ramp where
    /// there is one to draw, and otherwise a stitching function of a ramp between each pair.
    /// </summary>
    /// <remarks>
    /// The geometry - the shading type and the coordinates - is written by the caller and is the
    /// same whichever channel this is, which is the point of building both through one method: an
    /// alpha ramp that followed a different axis from the colour it masks would fade the gradient
    /// out in the wrong direction.
    /// <para>
    /// <c>holdEnds</c> is false for one period of a repeating gradient, where an end colour with no
    /// stretch of its own is never seen: the next period starts where this one stops.
    /// </para>
    /// </remarks>
    private static PdfDictionary GradientFunction(XGradientStop[] stops, PdfColorMode colorMode,
        PdfShadingChannel channel, bool holdEnds = true)
    {
        var ramps = Ramps(stops, holdEnds);
        if (ramps.Count == 1)
            return RampFunction(ramps[0].From, ramps[0].To, colorMode, channel);

        var functions = new PdfArray();
        var bounds = new StringBuilder("[");
        var encode = new StringBuilder("[");
        for (var index = 0; index < ramps.Count; index++)
        {
            functions.Elements.Add(RampFunction(ramps[index].From, ramps[index].To, colorMode, channel));
            if (index > 0)
            {
                if (index > 1)
                    bounds.Append(' ');
                bounds.Append(ramps[index].Start.ToString("0.######", CultureInfo.InvariantCulture));
                encode.Append(' ');
            }
            encode.Append("0 1");
        }

        return Stitching(functions, bounds.Append(']').ToString(), encode.Append(']').ToString());
    }

    private static PdfDictionary Stitching(PdfArray functions, string bounds, string encode) => new()
    {
        Elements =
        {
            ["/FunctionType"] = new PdfInteger(3),
            ["/Functions"] = functions,
            ["/Bounds"] = new PdfLiteral(bounds),
            ["/Encode"] = new PdfLiteral(encode),
            ["/Domain"] = new PdfLiteral("[0 1]")
        }
    };

    /// <summary>
    /// The stretches of 0 to 1 the stops divide a gradient into. None of them is empty, because
    /// the <c>/Bounds</c> of a stitching function increase (ISO 32000-1 7.10.4).
    /// </summary>
    private static List<(double Start, XColor From, XColor To)> Ramps(XGradientStop[] stops, bool holdEnds)
    {
        var knots = new List<(int Step, XColor Arriving, XColor Leaving)>(stops.Length + 2);

        static int StepOf(XGradientStop stop) => (int)Math.Round(stop.Offset * OffsetSteps);

        void Add(int step, XColor color)
        {
            if (knots.Count > 0 && knots[^1].Step == step)
                knots[^1] = (step, knots[^1].Arriving, color);
            else
                knots.Add((step, color, color));
        }

        // CSS holds the end colours across whatever the stops leave of 0 to 1.
        if (StepOf(stops[0]) > 0)
            Add(0, stops[0].Color);
        foreach (var stop in stops)
            Add(StepOf(stop), stop.Color);
        if (knots[^1].Step < OffsetSteps)
            Add(OffsetSteps, stops[^1].Color);

        var ramps = new List<(double Start, XColor From, XColor To)>(knots.Count + 1);
        var first = knots[0];
        var last = knots[^1];
        var start = 0.0;
        if (holdEnds && first.Arriving != first.Leaving)
        {
            ramps.Add((0, first.Arriving, first.Arriving));
            start = EndSliver;
        }

        for (var index = 1; index < knots.Count; index++)
        {
            ramps.Add((start, knots[index - 1].Leaving, knots[index].Arriving));
            start = (double)knots[index].Step / OffsetSteps;
        }

        if (holdEnds && last.Arriving != last.Leaving)
            ramps.Add((1 - EndSliver, last.Leaving, last.Leaving));

        return ramps;
    }

    /// <summary>
    /// The exponential interpolation function that carries a channel from one colour to another.
    /// </summary>
    private static PdfDictionary RampFunction(XColor color1, XColor color2, PdfColorMode colorMode,
        PdfShadingChannel channel)
    {
        const string format = Config.SignificantFigures3;

        color1 = ColorSpaceHelper.EnsureColorMode(colorMode, color1);
        color2 = ColorSpaceHelper.EnsureColorMode(colorMode, color2);

        PdfItem c0, c1;
        if (channel == PdfShadingChannel.Alpha)
        {
            // One grey component: fully transparent is black, fully opaque is white.
            c0 = new PdfLiteral("[{0:" + format + "}]", color1.A);
            c1 = new PdfLiteral("[{0:" + format + "}]", color2.A);
        }
        else
        {
            // One value per component of the colour space and no more. An RGB ramp used to carry
            // the alpha as a fourth value, which is not a colour component and makes the function
            // wider than the space it feeds: a conformant reader rejects the shading and paints
            // nothing at all, which is why no gradient this library wrote ever appeared in
            // Ghostscript. The alpha now goes where alpha belongs, into the soft mask above.
            c0 = new PdfLiteral("[" + PdfEncoders.ToString(color1, colorMode) + "]");
            c1 = new PdfLiteral("[" + PdfEncoders.ToString(color2, colorMode) + "]");
        }

        var function = new PdfDictionary
        {
            Elements =
            {
                ["/FunctionType"] = new PdfInteger(2),
                ["/C0"] = c0,
                ["/C1"] = c1,
                ["/Domain"] = new PdfLiteral("[0 1]"),
                ["/N"] = new PdfInteger(1)
            }
        };
        return function;
    }

    /// <summary>
    /// Common keys for all streams.
    /// </summary>
    internal sealed class Keys : KeysBase
    {
        /// <summary>
        /// (Required) The shading type:
        /// 1 Function-based shading
        /// 2 Axial shading
        /// 3 Radial shading
        /// 4 Free-form Gouraud-shaded triangle mesh
        /// 5 Lattice-form Gouraud-shaded triangle mesh
        /// 6 Coons patch mesh
        /// 7 Tensor-product patch mesh
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Required)]
        public const string ShadingType = "/ShadingType";

        /// <summary>
        /// (Required) The color space in which color values are expressed. This may be any device,
        /// CIE-based, or special color space except a Pattern space.
        /// </summary>
        [KeyInfo(KeyType.NameOrArray | KeyType.Required)]
        public const string ColorSpace = "/ColorSpace";

        /// <summary>
        /// (Optional) An array of color components appropriate to the color space, specifying
        /// a single background color value. If present, this color is used, before any painting
        /// operation involving the shading, to fill those portions of the area to be painted
        /// that lie outside the bounds of the shading object. In the opaque imaging model,
        /// the effect is as if the painting operation were performed twice: first with the
        /// background color and then with the shading.
        /// </summary>
        [KeyInfo(KeyType.Array | KeyType.Optional)]
        public const string Background = "/Background";

        /// <summary>
        /// (Optional) An array of four numbers giving the left, bottom, right, and top coordinates,
        /// respectively, of the shading's bounding box. The coordinates are interpreted in the
        /// shading's target coordinate space. If present, this bounding box is applied as a temporary
        /// clipping boundary when the shading is painted, in addition to the current clipping path
        /// and any other clipping boundaries in effect at that time.
        /// </summary>
        [KeyInfo(KeyType.Rectangle | KeyType.Optional)]
        public const string BBox = "/BBox";

        /// <summary>
        /// (Optional) A flag indicating whether to filter the shading function to prevent aliasing
        /// artifacts. The shading operators sample shading functions at a rate determined by the
        /// resolution of the output device. Aliasing can occur if the function is not smooth - that
        /// is, if it has a high spatial frequency relative to the sampling rate. Anti-aliasing can
        /// be computationally expensive and is usually unnecessary, since most shading functions
        /// are smooth enough or are sampled at a high enough frequency to avoid aliasing effects.
        /// Anti-aliasing may not be implemented on some output devices, in which case this flag
        /// is ignored.
        /// Default value: false.
        /// </summary>
        [KeyInfo(KeyType.Boolean | KeyType.Optional)]
        public const string AntiAlias = "/AntiAlias";

        // ---- Type 2 ----------------------------------------------------------

        /// <summary>
        /// (Required) An array of four numbers [x0 y0 x1 y1] specifying the starting and
        /// ending coordinates of the axis, expressed in the shading's target coordinate space.
        /// </summary>
        [KeyInfo(KeyType.Array | KeyType.Required)]
        public const string Coords = "/Coords";

        /// <summary>
        /// (Optional) An array of two numbers [t0 t1] specifying the limiting values of a
        /// parametric variable t. The variable is considered to vary linearly between these
        /// two values as the color gradient varies between the starting and ending points of
        /// the axis. The variable t becomes the input argument to the color function(s).
        /// Default value: [0.0 1.0].
        /// </summary>
        [KeyInfo(KeyType.Array | KeyType.Optional)]
        public const string Domain = "/Domain";

        /// <summary>
        /// (Required) A 1-in, n-out function or an array of n 1-in, 1-out functions (where n
        /// is the number of color components in the shading dictionary's color space). The
        /// function(s) are called with values of the parametric variable t in the domain defined
        /// by the Domain entry. Each function's domain must be a superset of that of the shading
        /// dictionary. If the value returned by the function for a given color component is out
        /// of range, it is adjusted to the nearest valid value.
        /// </summary>
        [KeyInfo(KeyType.Function | KeyType.Required)]
        public const string Function = "/Function";

        /// <summary>
        /// (Optional) An array of two boolean values specifying whether to extend the shading
        /// beyond the starting and ending points of the axis, respectively.
        /// Default value: [false false].
        /// </summary>
        [KeyInfo(KeyType.Array | KeyType.Optional)]
        public const string Extend = "/Extend";

        /// <summary>
        /// Gets the KeysMeta for these keys.
        /// </summary>
        internal static DictionaryMeta Meta => _meta ??= CreateMeta(typeof(Keys));

        private static DictionaryMeta _meta;
    }

    /// <summary>
    /// Gets the KeysMeta of this dictionary type.
    /// </summary>
    internal override DictionaryMeta Meta => Keys.Meta;
}
