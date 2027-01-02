using System;
using System.Collections.Generic;

namespace PdfPinata.Pdf.Rendering;

/// <summary>Turns a shading's function of one input into the stops of a gradient.</summary>
internal static class GradientRamp
{
    /// <summary>
    /// The most stops a gradient is handed over with: as many as it takes to put one either side
    /// of every breakpoint a function hands on, and one at each end.
    /// </summary>
    internal const int MaximumStops = 2 * (PdfFunction.MaximumBreakpoints + 1);

    /// <summary>What to say where a ramp was cut short.</summary>
    internal const string CutShortMessage =
        "The shading's function has more steps than are followed. It is drawn from as many colours as are kept.";

    // A ramp longer than this is thinned of the stops it can do without.
    private const int ThinnedPast = 256;

    private const int MaximumPasses = 8;

    private const double Sliver = 1e-9;

    private const double Tolerance = 1.0 / 255;

    // A stop, and whether the stretch from it to the next has still to be compared with the function.
    private readonly record struct Node(PageGradientStop Stop, bool IsOpen);

    /// <summary>
    /// The stops from <paramref name="t0"/> to <paramref name="t1"/>: one at each end, one either
    /// side of each place the function may jump or turn a corner, and then more wherever the
    /// colour between two stops is not the colour along the line between them, until it is to
    /// within one part in 255 or there are <see cref="MaximumStops"/>.
    /// </summary>
    /// <param name="function">The function, for its breakpoints.</param>
    /// <param name="colorAt">The function's colour at an input.</param>
    /// <param name="work">What the breakpoints and the stops are charged to.</param>
    /// <param name="t0">The input at the first stop.</param>
    /// <param name="t1">The input at the last stop.</param>
    /// <param name="cutShort">Whether the function has more in it than the stops could follow.</param>
    internal static PageGradientStop[] Of(PdfFunction function, Func<double, PagePaint> colorAt, ShadingWork work,
        double t0, double t1, out bool cutShort)
    {
        PagePaint Color(double offset) => colorAt(t0 + offset * (t1 - t0));

        cutShort = !function.TryGetBreakpoints(work, out var breakpoints);
        var stops = cutShort ? Evenly(Color) : Refine(Ends(Cuts(breakpoints, t0, t1), Color), Color, out cutShort);
        if (stops.Length > ThinnedPast)
            stops = Thinned(stops);

        work.Spend((long)stops.Length * ShadingWork.StopCost);
        return stops;
    }

    // Worked in the stops' own offsets, from 0 to 1, so that a domain that runs downwards needs
    // nothing of its own.
    private static List<double> Cuts(double[] breakpoints, double t0, double t1)
    {
        var cuts = new List<double>(breakpoints.Length + 2) { 0 };
        foreach (var at in breakpoints)
        {
#pragma warning disable S1244 // Exact on purpose: only a domain of no length at all cannot be divided by.
            var offset = t1 == t0 ? 0 : (at - t0) / (t1 - t0);
#pragma warning restore S1244
            if (offset > 4 * Sliver && offset < 1 - 4 * Sliver)
                cuts.Add(offset);
        }

        cuts.Add(1);
        cuts.Sort();
        return cuts;
    }

    // A stop at each end of each piece between two cuts.
    private static List<Node> Ends(List<double> cuts, Func<double, PagePaint> color)
    {
        var nodes = new List<Node>(2 * cuts.Count);
        for (var piece = 0; piece + 1 < cuts.Count; piece++)
        {
            double from = cuts[piece], to = cuts[piece + 1];
            if (to - from <= 2 * Sliver)
                continue;

            // Just inside each end, so that a jump at a cut is read from the side this piece is on.
            var first = new PageGradientStop(from, color(piece == 0 ? from : from + Sliver));
            var last = new PageGradientStop(to, color(piece + 2 == cuts.Count ? to : to - Sliver));
            if (nodes.Count > 0 && Near(nodes[^1].Stop.Color, first.Color))
                nodes[^1] = nodes[^1] with { IsOpen = true };
            else
                nodes.Add(new Node(first, true));

            nodes.Add(new Node(last, false));
        }

        return nodes;
    }

    // Halves the stretches where a straight line between two stops is not the function, a pass at
    // a time over the whole ramp so that the stops are spent evenly. Each pass writes a list of its
    // own: inserting into one moves everything after it.
    private static PageGradientStop[] Refine(List<Node> nodes, Func<double, PagePaint> color, out bool cutShort)
    {
        cutShort = false;
        var split = true;
        for (var pass = 0; pass < MaximumPasses && split && !cutShort; pass++)
        {
            split = false;
            var room = MaximumStops - nodes.Count;
            var next = new List<Node>(nodes.Count);
            for (var index = 0; index < nodes.Count; index++)
            {
                var node = nodes[index];
                if (!node.IsOpen || cutShort)
                {
                    next.Add(node);
                    continue;
                }

                PageGradientStop a = node.Stop, b = nodes[index + 1].Stop;
                var middle = new PageGradientStop((a.Offset + b.Offset) / 2, color((a.Offset + b.Offset) / 2));
                if (IsOnLine(a, b, 0.5, middle.Color) && IsOnLine(a, b, 0.25, color(a.Offset + (b.Offset - a.Offset) / 4))
                                                      && IsOnLine(a, b, 0.75, color(a.Offset + (b.Offset - a.Offset) * 3 / 4)))
                {
                    next.Add(new Node(a, false));
                    continue;
                }

                next.Add(node);
                cutShort = room == 0;
                if (cutShort)
                    continue;

                next.Add(new Node(middle, true));
                room--;
                split = true;
            }

            nodes = next;
        }

        return nodes.ConvertAll(node => node.Stop).ToArray();
    }

    // Where there are more breakpoints than can be followed, following the first of them would
    // leave the rest of the ramp to chance.
    private static PageGradientStop[] Evenly(Func<double, PagePaint> color)
    {
        var stops = new PageGradientStop[MaximumStops];
        for (var index = 0; index < stops.Length; index++)
        {
            var offset = (double)index / (stops.Length - 1);
            stops[index] = new PageGradientStop(offset, color(offset));
        }

        return stops;
    }

    // Without the stops that lie on the line between their neighbours: a table of a thousand
    // samples is often a smooth curve a few stops describe, and a mesh is cut along every stop.
    // One walk, keeping the slopes a line from the last stop kept may have and still pass each
    // stop since.
    private static PageGradientStop[] Thinned(PageGradientStop[] stops)
    {
        var kept = new List<PageGradientStop> { stops[0] };
        Span<double> least = stackalloc double[3], most = stackalloc double[3];
        least.Fill(double.NegativeInfinity);
        most.Fill(double.PositiveInfinity);

        for (var index = 1; index < stops.Length; index++)
        {
            PageGradientStop from = kept[^1], previous = stops[index - 1], stop = stops[index];
            if (stop.Offset <= previous.Offset || !IsWithin(from, stop, least, most))
            {
                if (previous.Offset > from.Offset)
                    kept.Add(previous);
                if (stop.Offset <= previous.Offset)
                    kept.Add(stop);

                least.Fill(double.NegativeInfinity);
                most.Fill(double.PositiveInfinity);
                from = kept[^1];
            }

            if (stop.Offset > from.Offset)
                Narrow(from, stop, least, most);
        }

        if (stops[^1].Offset > kept[^1].Offset)
            kept.Add(stops[^1]);
        return kept.ToArray();
    }

    private static bool IsWithin(PageGradientStop from, PageGradientStop to, ReadOnlySpan<double> least, ReadOnlySpan<double> most)
    {
        for (var channel = 0; channel < 3; channel++)
        {
            var slope = (ChannelOf(to, channel) - ChannelOf(from, channel)) / (to.Offset - from.Offset);
            if (slope < least[channel] || slope > most[channel])
                return false;
        }

        return true;
    }

    private static void Narrow(PageGradientStop from, PageGradientStop to, Span<double> least, Span<double> most)
    {
        for (var channel = 0; channel < 3; channel++)
        {
            var rise = ChannelOf(to, channel) - ChannelOf(from, channel);
            least[channel] = Math.Max(least[channel], (rise - Tolerance) / (to.Offset - from.Offset));
            most[channel] = Math.Min(most[channel], (rise + Tolerance) / (to.Offset - from.Offset));
        }
    }

    private static double ChannelOf(PageGradientStop stop, int channel) =>
        channel switch { 0 => stop.Color.Red, 1 => stop.Color.Green, _ => stop.Color.Blue };

    private static bool IsOnLine(PageGradientStop a, PageGradientStop b, double along, PagePaint actual) =>
        Math.Abs(a.Color.Red + along * (b.Color.Red - a.Color.Red) - actual.Red) <= Tolerance
        && Math.Abs(a.Color.Green + along * (b.Color.Green - a.Color.Green) - actual.Green) <= Tolerance
        && Math.Abs(a.Color.Blue + along * (b.Color.Blue - a.Color.Blue) - actual.Blue) <= Tolerance;

    private static bool Near(PagePaint a, PagePaint b) =>
        Math.Abs(a.Red - b.Red) <= Tolerance / 2 && Math.Abs(a.Green - b.Green) <= Tolerance / 2
                                                 && Math.Abs(a.Blue - b.Blue) <= Tolerance / 2;
}
