using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Internal;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// The geometry of a repeating gradient: how far along its axis a shading has to run to cover an
/// area, and the colour it is painted in when its period is too short to be written.
/// </summary>
/// <remarks>
/// A position along the axis is the parameter s of an axial or radial shading: 0 at its first point
/// or circle, 1 at its second, and linear in between and beyond.
/// </remarks>
internal static class GradientRepeat
{
    /// <summary>
    /// The most periods one shading is written with. Ghostscript's time for a radial shading grows
    /// faster than the number of pieces in its function: 5 seconds for 500 across a page, 19 for
    /// 1000 and over 40 for 2000.
    /// </summary>
    internal const int MaximumPeriods = 1000;

    /// <summary>
    /// The length below which a difference is rounding and nothing else, for a gradient or an
    /// area stated by these numbers. A double does not hold 100.1, so 120.3 - 100.1 is not 20.2,
    /// and a transformed corner is no more exact. A division by a difference that should have
    /// come to nothing gives a position without end.
    /// </summary>
    internal static double Noise(double startRadius, double endRadius, params XPoint[] points)
    {
        var size = Math.Max(1, Math.Max(Math.Abs(startRadius), Math.Abs(endRadius)));
        foreach (var point in points)
            size = Math.Max(size, Math.Max(Math.Abs(point.X), Math.Abs(point.Y)));

        return 1e-12 * size;
    }

    /// <summary>The distance between two points.</summary>
    internal static double Distance(XPoint start, XPoint end) =>
        Math.Sqrt((end.X - start.X) * (end.X - start.X) + (end.Y - start.Y) * (end.Y - start.Y));

    /// <summary>
    /// Finds the stretch of s that paints every point of a four-cornered area that any s paints.
    /// </summary>
    /// <returns>
    /// False where the geometry has no such stretch, as with two equal points. An end of the
    /// stretch is infinite where no number of periods is enough.
    /// </returns>
    internal static bool TrySpan(XPoint start, XPoint end, double startRadius, double endRadius, bool radial,
        XPoint[] corners, out double from, out double to)
    {
        var found = new List<double>();
        if (radial)
            AddRadialPositions(found, start, end, startRadius, endRadius, corners);
        else
            AddAxialPositions(found, start, end, corners);

        from = double.MaxValue;
        to = double.MinValue;
        foreach (var s in found)
        {
            from = Math.Min(from, s);
            to = Math.Max(to, s);
        }

        return to > from;
    }

    private static void AddAxialPositions(List<double> into, XPoint start, XPoint end, XPoint[] corners)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        var squared = dx * dx + dy * dy;
        if (!(squared > 0))
            return;

        foreach (var corner in corners)
            into.Add(((corner.X - start.X) * dx + (corner.Y - start.Y) * dy) / squared);
    }

    /// <summary>
    /// The extremes of s among the circles that reach the area: where a circle passes through a
    /// corner, where it touches a side, and where its radius shrinks to zero inside the area.
    /// </summary>
    private static void AddRadialPositions(List<double> into, XPoint start, XPoint end, double startRadius,
        double endRadius, XPoint[] corners)
    {
        double ex = end.X - start.X, ey = end.Y - start.Y;
        var growth = endRadius - startRadius;
        var noise = Math.Max(Noise(startRadius, endRadius, start, end), Noise(0, 0, corners));

        void Add(double s)
        {
            if (double.IsFinite(s) && startRadius + s * growth >= -noise)
                into.Add(s);
        }

        if (Math.Abs(growth) > noise)
        {
            // The matrix the corners came through is itself worked out from differences of
            // transformed points, so far from the origin they are off by many times the noise.
            // Taking in a centre this near the area costs a few periods that are not seen, and
            // leaving one out costs the rings about it.
            const double transformed = 1000;
            var apex = -startRadius / growth;
            if (Holds(corners, new XPoint(start.X + apex * ex, start.Y + apex * ey), transformed * noise))
                into.Add(apex);
        }

        // |corner - centre(s)| = radius(s), which is a s^2 - 2 b s + c = 0.
        var a = ex * ex + ey * ey - growth * growth;
        // Circles this near to touching are taken to touch.
        const double nearly = 1e-9;
        var touching = Math.Abs(a) <= nearly * (ex * ex + ey * ey + growth * growth);
        // How near to nothing a distance has to be to count as none.
        var slack = 1e-7 * Math.Max(1, Math.Sqrt(ex * ex + ey * ey));
        if (touching)
            AddTangentPositions(into, start, ex, ey, startRadius, growth, corners, slack);

        foreach (var corner in corners)
        {
            double wx = corner.X - start.X, wy = corner.Y - start.Y;
            var b = wx * ex + wy * ey + startRadius * growth;
            var c = wx * wx + wy * wy - startRadius * startRadius;

            if (touching)
            {
                // A corner on the common tangent is on no one circle: b and c are both nothing there.
                if (Math.Abs(b) > slack * Math.Abs(growth))
                    Add(c / (2 * b));
                continue;
            }

            var discriminant = b * b - a * c;
            if (discriminant < 0)
                continue;

            Add((b + Math.Sqrt(discriminant)) / a);
            Add((b - Math.Sqrt(discriminant)) / a);
        }

        for (var index = 0; index < corners.Length; index++)
        {
            var side = corners[index];
            var next = corners[(index + 1) % corners.Length];
            double sx = next.X - side.X, sy = next.Y - side.Y;
            var length = Math.Sqrt(sx * sx + sy * sy);
            if (!(length > noise))
                continue;

            double nx = -sy / length, ny = sx / length;
            var height = nx * (start.X - side.X) + ny * (start.Y - side.Y);
            var drift = nx * ex + ny * ey;
            foreach (var sign in stackalloc[] { 1.0, -1.0 })
            {
                // The distance from centre(s) to the side's line, signed, equals the radius.
                // A side the circles never draw nearer to, as their common tangent is to circles
                // that touch, is reached by all of them or by none.
                var approach = drift - sign * growth;
                if (Math.Abs(approach) <= Math.Max(noise, nearly * Math.Abs(growth)))
                    continue;

                var s = (sign * startRadius - height) / approach;
                var along = ((start.X + s * ex - side.X) * sx + (start.Y + s * ey - side.Y) * sy) / length;
                if (along >= 0 && along <= length)
                    Add(s);
            }
        }
    }

    /// <summary>
    /// Whether a point is inside a convex area, or no further outside it than <paramref name="noise"/>,
    /// which is as near as a point on its edge can be told to be there.
    /// </summary>
    private static bool Holds(XPoint[] corners, XPoint point, double noise)
    {
        bool left = false, right = false;
        for (var index = 0; index < corners.Length; index++)
        {
            var side = corners[index];
            var next = corners[(index + 1) % corners.Length];
            var turn = (next.X - side.X) * (point.Y - side.Y) - (next.Y - side.Y) * (point.X - side.X);
            // The distance from the side, times the side's length.
            var slack = noise * Distance(side, next);
            left |= turn > slack;
            right |= turn < -slack;
        }

        return !(left && right);
    }

    /// <summary>
    /// Circles touching each other from inside all touch one line at one point, and close on the
    /// line as s grows. An area that reaches the line anywhere else takes s without end; one that
    /// only has a corner on the point goes down to the circle of radius zero there.
    /// </summary>
    private static void AddTangentPositions(List<double> into, XPoint start, double ex, double ey,
        double startRadius, double growth, XPoint[] corners, double slack)
    {
        var distance = Math.Sqrt(ex * ex + ey * ey);
        if (!(distance > 0))
            return;

        // The unit normal of the line, towards the circles, and the point they touch it at.
        double nx = ex / distance * Math.Sign(growth), ny = ey / distance * Math.Sign(growth);
        double px = start.X - nx * startRadius, py = start.Y - ny * startRadius;
        bool painted = false, beyond = false, onPoint = false;
        foreach (var corner in corners)
        {
            double wx = corner.X - px, wy = corner.Y - py;
            if (Math.Abs(wx) <= slack && Math.Abs(wy) <= slack)
            {
                onPoint = true;
                continue;
            }

            var height = wx * nx + wy * ny;
            painted |= height > slack;
            beyond |= height <= slack;
        }

        if (painted && beyond)
            into.Add(growth > 0 ? double.PositiveInfinity : double.NegativeInfinity);
        else if (onPoint)
            into.Add(-startRadius / growth);
    }

    /// <summary>
    /// The one colour a repeating gradient is painted in where its period cannot be drawn: the
    /// average of what one period would paint, weighted by alpha. Colour and alpha are interpolated
    /// apart, as this library paints them, and not premultiplied as CSS Images 3 averages them.
    /// </summary>
    /// <param name="stops">The stops of the gradient.</param>
    /// <param name="evenly">
    /// True for a period of no length, whose stops are then averaged as if evenly spaced.
    /// </param>
    /// <param name="colorMode">The colour mode the components are averaged in.</param>
    internal static XColor Average(XGradientStop[] stops, bool evenly, PdfColorMode colorMode)
    {
        var cmyk = colorMode == PdfColorMode.Cmyk;
        var weighted = new double[4];
        var plain = new double[4];
        double total = 0, alpha = 0;

        for (var index = 1; index < stops.Length; index++)
        {
            var length = evenly ? 1 : stops[index].Offset - stops[index - 1].Offset;
            var from = ColorSpaceHelper.EnsureColorMode(colorMode, stops[index - 1].Color);
            var to = ColorSpaceHelper.EnsureColorMode(colorMode, stops[index].Color);
            var c0 = Components(from, cmyk);
            var c1 = Components(to, cmyk);

            total += length;
            alpha += length * (from.A + to.A) / 2;
            for (var channel = 0; channel < c0.Length; channel++)
            {
                // The exact integral of alpha times colour, both of them linear across the stretch.
                weighted[channel] += length * (from.A * (2 * c0[channel] + c1[channel])
                                               + to.A * (c0[channel] + 2 * c1[channel])) / 6;
                plain[channel] += length * (c0[channel] + c1[channel]) / 2;
            }
        }

        double Mean(int channel) => alpha > 0 ? weighted[channel] / alpha : plain[channel] / total;

        if (cmyk)
            return XColor.FromCmyk(alpha / total, Mean(0), Mean(1), Mean(2), Mean(3));

        var average = XColor.FromArgb((int)Math.Round(Mean(0)), (int)Math.Round(Mean(1)), (int)Math.Round(Mean(2)));
        average.A = alpha / total;
        return average;
    }

    private static double[] Components(XColor color, bool cmyk) =>
        cmyk ? [color.C, color.M, color.Y, color.K] : [color.R, color.G, color.B];
}
