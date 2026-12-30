using System;
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using SampleApp.Infrastructure;

namespace SampleApp.Demos;

internal sealed class BlendModesDemo : PdfDemo
{
    public BlendModesDemo() : base() { }

    public override string Name => "BlendModes";

    public override string Summary => "The sixteen blend modes, each over the same backdrop.";

    public override IReadOnlyList<string> Shows => [
        "XGraphics.BlendMode, set for one circle and put back by Restore",
        "The same circle over the same stripes in each of the sixteen modes",
        "Text blended as shapes are: a heading multiplied over a band of colour"
    ];

    public override int PageCount => 1;

    protected override PdfDocument Build(DemoContext context)
    {
        #region example
        var document = new PdfDocument();
        document.Info.Title = "Blend modes";

        var heading = new XFont("Liberation Sans", 34, XFontStyle.Bold);
        var label = new XFont("Liberation Sans", 9);

        using var gfx = XGraphics.FromPdfPage(document.AddPage());

        gfx.DrawRectangle(new XLinearGradientBrush(new XRect(50, 40, 495, 50),
            XColors.Gold, XColors.Crimson, XLinearGradientMode.Horizontal), 50, 40, 495, 50);

        gfx.BlendMode = XBlendMode.Multiply;
        gfx.DrawString("Blend modes", heading, XBrushes.SteelBlue, new XPoint(60, 77));
        gfx.BlendMode = XBlendMode.Normal;

        var modes = Enum.GetValues<XBlendMode>();
        for (var index = 0; index < modes.Length; index++)
        {
            var cell = new XRect(50 + index % 4 * 125, 110 + index / 4 * 165, 120, 140);

            XColor[] stripes = [XColors.Firebrick, XColors.SeaGreen, XColors.RoyalBlue, XColors.Silver];
            for (var stripe = 0; stripe < stripes.Length; stripe++)
                gfx.DrawRectangle(new XSolidBrush(stripes[stripe]), cell.X + stripe * 30, cell.Y, 30, cell.Height);

            // docs:begin blend
            var state = gfx.Save();
            gfx.BlendMode = modes[index];
            gfx.DrawEllipse(XBrushes.Orange, cell.X + 15, cell.Y + 25, 90, 90);
            gfx.Restore(state);
            // docs:end blend

            gfx.DrawString(modes[index].ToString(), label, XBrushes.Black,
                new XRect(cell.X, cell.Bottom + 4, cell.Width, 12), XStringFormats.Center);
        }
        #endregion

        return document;
    }
}
