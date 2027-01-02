using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using SampleApp.Infrastructure;

namespace SampleApp.Demos;

/// <summary>
///   Linear, radial and conic gradient brushes: where a gradient starts and stops, what is painted past
///   its ends, how a transform of its own moves and stretches it, and how a list of colour stops
///   takes it through more than two colours.
/// </summary>
internal sealed class GradientsDemo : PdfDemo
{
    public GradientsDemo() : base() { }

    public override string Name => "Gradients";

    public override string Summary => "Radial, linear and conic gradients, extended, transformed, repeating, and through lists of colour stops.";

    public override IReadOnlyList<string> Shows => [
        "XRadialGradientBrush with one centre, and with two for an off-centre highlight",
        "ExtendRight carrying the outer colour to the corners, ExtendLeft filling the inner circle",
        "The same ExtendLeft and ExtendRight on an XLinearGradientBrush",
        "A brush's own Transform: a radial gradient stretched to an ellipse, a linear one turned",
        "A radial gradient that fades to transparent over the drawing beneath it",
        "Linear and radial brushes through a list of XGradientStop, on the second page",
        "Two stops at one offset for a hard edge, and end colours held where the stops stop short",
        "Repeat: a list of stops over and over, along a line and outwards from a centre",
        "XConicGradientBrush: a colour wheel, a pie of hard edges and a repeating one, on the second page"
    ];

    public override int PageCount => 2;

    protected override PdfDocument Build(DemoContext context)
    {
        #region example
        var document = new PdfDocument();
        document.Info.Title = "Gradients";

        var heading = new XFont("Liberation Sans", 16, XFontStyle.Bold);
        var label = new XFont("Liberation Sans", 8);

        var page = document.AddPage();
        var gfx = XGraphics.FromPdfPage(page);
        gfx.DrawString("Gradients", heading, XBrushes.Black, new XPoint(50, 60));

        // Each panel is a titled box in a three-by-four grid, and the lambda draws inside it.
        void Panel(int column, int row, string title, Action<XRect> draw)
        {
            var cell = new XRect(50 + column * 165, 90 + row * 170, 155, 160);
            gfx.DrawRectangle(new XPen(XColors.Gainsboro, 0.5), cell);
            draw(new XRect(cell.X + 8, cell.Y + 8, cell.Width - 16, cell.Height - 30));
            gfx.DrawString(title, label, XBrushes.Black,
                new XRect(cell.X, cell.Bottom - 20, cell.Width, 14), XStringFormats.Center);
        }

        XPoint Middle(XRect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

        // ----- radial gradients -----

        // docs:begin radial
        Panel(0, 0, "One centre", r =>
        {
            // The first colour at the first radius, the second at the second. With a first radius
            // of zero the first colour is a point at the centre.
            var brush = new XRadialGradientBrush(Middle(r), 0, 55, XColors.Gold, XColors.Firebrick);
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });
        // docs:end radial

        // docs:begin extend-right
        Panel(1, 0, "ExtendRight", r =>
        {
            // Nothing is painted beyond the outer circle unless ExtendRight says so. Here the
            // rectangle is larger than the circle, and its corners take the outer colour.
            var brush = new XRadialGradientBrush(Middle(r), 0, 50, XColors.White, XColors.SteelBlue)
            {
                ExtendRight = true
            };
            gfx.DrawRectangle(brush, r);
        });
        // docs:end extend-right

        Panel(2, 0, "No extend", r =>
        {
            // The same brush without ExtendRight: the corners are left as they were.
            var brush = new XRadialGradientBrush(Middle(r), 0, 50, XColors.White, XColors.SteelBlue);
            gfx.DrawRectangle(brush, r);
        });

        // docs:begin two-centres
        Panel(0, 1, "Two centres", r =>
        {
            // The first circle is a point up and to the left of the second circle's centre, so the
            // highlight sits off-centre, as on a lit sphere.
            var centre = Middle(r);
            var highlight = new XPoint(centre.X - 18, centre.Y - 18);
            var brush = new XRadialGradientBrush(highlight, centre, 0, 55, XColors.White, XColors.DarkGreen);
            gfx.DrawEllipse(brush, centre.X - 55, centre.Y - 55, 110, 110);
        });
        // docs:end two-centres

        // docs:begin extend-left
        Panel(1, 1, "ExtendLeft", r =>
        {
            // A first radius above zero leaves a hole inside the first circle. ExtendLeft fills
            // it with the first colour.
            var brush = new XRadialGradientBrush(Middle(r), 25, 55, XColors.Orange, XColors.Indigo)
            {
                ExtendLeft = true
            };
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });
        // docs:end extend-left

        Panel(2, 1, "A ring, no ExtendLeft", r =>
        {
            var brush = new XRadialGradientBrush(Middle(r), 25, 55, XColors.Orange, XColors.Indigo);
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });

        // ----- linear gradients -----

        // docs:begin linear-extend
        Panel(0, 2, "Linear, extended", r =>
        {
            // The blend runs across the middle third only. Extended at both ends, the rest of the
            // rectangle takes the colour of the nearer end.
            var start = new XPoint(r.X + r.Width / 3, r.Y);
            var end = new XPoint(r.X + 2 * r.Width / 3, r.Y);
            var brush = new XLinearGradientBrush(start, end, XColors.Teal, XColors.Coral)
            {
                ExtendLeft = true,
                ExtendRight = true
            };
            gfx.DrawRectangle(brush, r);
        });
        // docs:end linear-extend

        Panel(1, 2, "Linear, not extended", r =>
        {
            var start = new XPoint(r.X + r.Width / 3, r.Y);
            var end = new XPoint(r.X + 2 * r.Width / 3, r.Y);
            gfx.DrawRectangle(new XLinearGradientBrush(start, end, XColors.Teal, XColors.Coral), r);
        });

        // docs:begin linear-transform
        Panel(2, 2, "Linear, turned by Transform", r =>
        {
            // Left to right across the panel, then turned by 30 degrees about the panel's middle.
            // Turned, the axis no longer reaches two of the corners, so both ends are extended.
            var brush = new XLinearGradientBrush(new XPoint(r.X, r.Y), new XPoint(r.Right, r.Y),
                XColors.Navy, XColors.LightSkyBlue)
            {
                ExtendLeft = true,
                ExtendRight = true
            };
            brush.RotateTransform(30);
            brush.TranslateTransform(-Middle(r).X, -Middle(r).Y, XMatrixOrder.Prepend);
            brush.TranslateTransform(Middle(r).X, Middle(r).Y, XMatrixOrder.Append);
            gfx.DrawRectangle(brush, r);
        });
        // docs:end linear-transform

        // ----- transforms and transparency -----

        // docs:begin radial-transform
        Panel(0, 3, "Radial, stretched by Transform", r =>
        {
            // A circle about the origin, made twice as wide as it is tall, then moved to the
            // middle of the panel. The gradient's rings become ellipses.
            var brush = new XRadialGradientBrush(new XPoint(0, 0), 0, 30, XColors.Yellow, XColors.Purple)
            {
                ExtendRight = true,
                Transform = new XMatrix(2, 0, 0, 1, Middle(r).X, Middle(r).Y)
            };
            gfx.DrawRectangle(brush, r);
        });
        // docs:end radial-transform

        // docs:begin radial-fade
        Panel(1, 3, "Fading to transparent", r =>
        {
            for (var x = r.X; x < r.Right; x += 12)
                gfx.DrawRectangle(XBrushes.LightGray, x, r.Y, 6, r.Height);

            // A transparent second colour lets the stripes show through towards the rim.
            var brush = new XRadialGradientBrush(Middle(r), 0, 55,
                XColors.Crimson, XColor.FromArgb(0, XColors.Crimson));
            gfx.DrawRectangle(brush, r);
        });
        // docs:end radial-fade

        Panel(2, 3, "Under a graphics transform", r =>
        {
            // The graphics' own transform applies to the brush as it does to the shape.
            var state = gfx.Save();
            gfx.TranslateTransform(Middle(r).X, Middle(r).Y);
            gfx.RotateTransform(-20);
            gfx.ScaleTransform(1.6, 0.8);

            var brush = new XRadialGradientBrush(new XPoint(0, 0), 0, 40, XColors.LightYellow, XColors.DarkOrange);
            gfx.DrawEllipse(brush, -40, -40, 80, 80);
            gfx.Restore(state);
        });

        // ----- lists of colour stops -----

        gfx = XGraphics.FromPdfPage(document.AddPage());
        gfx.DrawString("Colour stops", heading, XBrushes.Black, new XPoint(50, 60));

        // docs:begin stops
        XGradientStop[] sunset =
        [
            new(XColors.MidnightBlue, 0), new(XColors.Crimson, 0.55),
            new(XColors.Orange, 0.8), new(XColors.Gold, 1)
        ];

        Panel(0, 0, "Linear, four stops", r =>
        {
            var brush = new XLinearGradientBrush(r, sunset, XLinearGradientMode.Vertical);
            gfx.DrawRectangle(brush, r);
        });

        Panel(1, 0, "Radial, four stops", r =>
        {
            var brush = new XRadialGradientBrush(Middle(r), 0, 55, sunset);
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });
        // docs:end stops

        // docs:begin hard-edge
        Panel(2, 0, "Hard edges", r =>
        {
            // Two stops at one offset: the colour changes there with no blend.
            XGradientStop[] flag =
            [
                new(XColors.Navy, 0), new(XColors.Navy, 0.35), new(XColors.White, 0.35),
                new(XColors.White, 0.65), new(XColors.Firebrick, 0.65), new(XColors.Firebrick, 1)
            ];
            gfx.DrawRectangle(new XLinearGradientBrush(r, flag, XLinearGradientMode.Horizontal), r);
        });
        // docs:end hard-edge

        // docs:begin stop-gap
        Panel(0, 1, "Stops short of the ends", r =>
        {
            // The first colour is held from 0 to 0.3, and the last from 0.7 to 1.
            XGradientStop[] middle = [new(XColors.Teal, 0.3), new(XColors.Coral, 0.7)];
            gfx.DrawRectangle(new XLinearGradientBrush(r, middle, XLinearGradientMode.Horizontal), r);
        });
        // docs:end stop-gap

        Panel(1, 1, "Radial rings", r =>
        {
            var stops = new List<XGradientStop>();
            for (var ring = 0; ring < 6; ring++)
            {
                var colour = ring % 2 == 0 ? XColors.SteelBlue : XColors.LightSteelBlue;
                stops.Add(new XGradientStop(colour, ring / 6.0));
                stops.Add(new XGradientStop(colour, (ring + 1) / 6.0));
            }

            var brush = new XRadialGradientBrush(Middle(r), 0, 55, stops);
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });

        // docs:begin stop-fade
        Panel(2, 1, "Stops with alpha", r =>
        {
            for (var x = r.X; x < r.Right; x += 12)
                gfx.DrawRectangle(XBrushes.LightGray, x, r.Y, 6, r.Height);

            XGradientStop[] veil =
            [
                new(XColors.Crimson, 0), new(XColor.FromArgb(0, XColors.Crimson), 0.35),
                new(XColors.Navy, 0.7), new(XColor.FromArgb(128, XColors.Navy), 1)
            ];
            gfx.DrawRectangle(new XLinearGradientBrush(r, veil, XLinearGradientMode.Horizontal), r);
        });
        // docs:end stop-fade

        // docs:begin repeat-linear
        Panel(0, 2, "Repeating, linear", r =>
        {
            // One period runs from the first stop to the last: here a tenth of an axis of 140 by
            // 140, repeated in both directions until the rectangle is full.
            XGradientStop[] stripes =
            [
                new(XColors.Gold, 0), new(XColors.Gold, 0.05), new(XColors.DimGray, 0.05),
                new(XColors.DimGray, 0.1)
            ];
            var brush = new XLinearGradientBrush(new XPoint(r.X, r.Y), new XPoint(r.X + 140, r.Y + 140), stripes)
            {
                Repeat = true
            };
            gfx.DrawRectangle(brush, r);
        });
        // docs:end repeat-linear

        // docs:begin repeat-radial
        Panel(1, 2, "Repeating, radial", r =>
        {
            XGradientStop[] ripple =
            [
                new(XColors.Teal, 0), new(XColors.White, 0.5), new(XColors.Teal, 1)
            ];
            var brush = new XRadialGradientBrush(Middle(r), 0, 18, ripple) { Repeat = true };
            gfx.DrawRectangle(brush, r);
        });
        // docs:end repeat-radial

        // ----- conic gradients -----

        // docs:begin conic-wheel
        Panel(2, 2, "Conic, colour wheel", r =>
        {
            // Offsets are fractions of one turn, clockwise from the start angle. -90 degrees is
            // straight up, where CSS starts its conic gradients.
            XGradientStop[] hues =
            [
                new(XColors.Red, 0), new(XColors.Yellow, 1 / 6.0), new(XColors.Lime, 2 / 6.0),
                new(XColors.Cyan, 3 / 6.0), new(XColors.Blue, 4 / 6.0), new(XColors.Magenta, 5 / 6.0),
                new(XColors.Red, 1)
            ];
            var brush = new XConicGradientBrush(Middle(r), -90, hues);
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });
        // docs:end conic-wheel

        // docs:begin conic-pie
        Panel(0, 3, "Conic, a pie", r =>
        {
            // Two stops at one offset make each slice end where the next begins.
            XGradientStop[] shares =
            [
                new(XColors.SteelBlue, 0), new(XColors.SteelBlue, 0.45), new(XColors.Coral, 0.45),
                new(XColors.Coral, 0.75), new(XColors.Gold, 0.75), new(XColors.Gold, 1)
            ];
            var brush = new XConicGradientBrush(Middle(r), -90, shares);
            gfx.DrawEllipse(brush, Middle(r).X - 55, Middle(r).Y - 55, 110, 110);
        });
        // docs:end conic-pie

        // docs:begin conic-repeat
        Panel(1, 3, "Conic, repeating", r =>
        {
            // One period is a twelfth of a turn, and fills the rectangle out to its corners.
            XGradientStop[] rays =
            [
                new(XColors.Orange, 0), new(XColors.LightYellow, 1 / 24.0), new(XColors.Orange, 1 / 12.0)
            ];
            var brush = new XConicGradientBrush(Middle(r), 0, rays) { Repeat = true };
            gfx.DrawRectangle(brush, r);
        });
        // docs:end conic-repeat
        #endregion

        return document;
    }
}
