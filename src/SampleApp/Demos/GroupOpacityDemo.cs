using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using SampleApp.Infrastructure;

namespace SampleApp.Demos;

internal sealed class GroupOpacityDemo : PdfDemo
{
    public GroupOpacityDemo() : base() { }

    public override string Name => "GroupOpacity";

    public override string Summary => "A drawing faded as one thing, beside the same drawing faded piece by piece, and drawings shown through a mask.";

    public override IReadOnlyList<string> Shows => [
        "XGraphics.BeginTransparencyGroup: shapes and text composed first, then painted once at half opacity",
        "The same shapes with half-transparent brushes, where every overlap shows",
        "A blend mode inside an isolated group and inside one that is not",
        "XGraphics.BeginSoftMask and ApplySoftMask: a gradient and a word recorded as masks, and drawings shown through them"
    ];

    public override int PageCount => 1;

    protected override PdfDocument Build(DemoContext context)
    {
        #region example
        var document = new PdfDocument();
        document.Info.Title = "Group opacity";

        var heading = new XFont("Liberation Sans", 26, XFontStyle.Bold);
        var label = new XFont("Liberation Sans", 10);
        var word = new XFont("Liberation Sans", 40, XFontStyle.Bold);
        var stencil = new XFont("Liberation Sans", 72, XFontStyle.Bold);

        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        gfx.DrawString("Group opacity", heading, XBrushes.Black, new XPoint(50, 60));

        var perObject = new XRect(50, 90, 240, 200);
        var grouped = new XRect(305, 90, 240, 200);
        Stripes(perObject);
        Stripes(grouped);

        var crimson = new XSolidBrush(XColor.FromArgb(128, XColors.Crimson));
        var blue = new XSolidBrush(XColor.FromArgb(128, XColors.RoyalBlue));
        var black = new XSolidBrush(XColor.FromArgb(128, XColors.Black));
        gfx.DrawEllipse(crimson, perObject.X + 20, perObject.Y + 30, 130, 130);
        gfx.DrawEllipse(blue, perObject.X + 90, perObject.Y + 30, 130, 130);
        gfx.DrawString("Fade", word, black, new XPoint(perObject.X + 70, perObject.Y + 110));

        // docs:begin group
        using (gfx.BeginTransparencyGroup(grouped, 0.5))
        {
            gfx.DrawEllipse(XBrushes.Crimson, grouped.X + 20, grouped.Y + 30, 130, 130);
            gfx.DrawEllipse(XBrushes.RoyalBlue, grouped.X + 90, grouped.Y + 30, 130, 130);
            gfx.DrawString("Fade", word, XBrushes.Black, new XPoint(grouped.X + 70, grouped.Y + 110));
        }
        // docs:end group

        gfx.DrawString("Each brush at half opacity", label, XBrushes.Black,
            new XRect(perObject.X, perObject.Bottom + 4, perObject.Width, 12), XStringFormats.Center);
        gfx.DrawString("One group at half opacity", label, XBrushes.Black,
            new XRect(grouped.X, grouped.Bottom + 4, grouped.Width, 12), XStringFormats.Center);

        var isolated = new XRect(50, 340, 240, 160);
        var joined = new XRect(305, 340, 240, 160);
        Stripes(isolated);
        Stripes(joined);

        // docs:begin isolated
        // An isolated group starts from nothing, so the circles multiply only with each other.
        using (gfx.BeginTransparencyGroup(isolated, 1, isolated: true))
            Multiplied(isolated);

        // A group that is not isolated starts from what is on the page, so both darken the stripes.
        using (gfx.BeginTransparencyGroup(joined, 1, isolated: false))
            Multiplied(joined);
        // docs:end isolated

        gfx.DrawString("Multiply inside an isolated group", label, XBrushes.Black,
            new XRect(isolated.X, isolated.Bottom + 4, isolated.Width, 12), XStringFormats.Center);
        gfx.DrawString("Multiply inside a group that is not isolated", label, XBrushes.Black,
            new XRect(joined.X, joined.Bottom + 4, joined.Width, 12), XStringFormats.Center);

        var faded = new XRect(50, 550, 240, 160);
        var lettered = new XRect(305, 550, 240, 160);
        Stripes(faded);
        Stripes(lettered);

        // docs:begin mask
        // A luminosity mask shows what is drawn through it where the mask is light.
        XSoftMask fade;
        using (gfx.BeginSoftMask(faded, XSoftMaskKind.Luminosity, out fade))
            gfx.DrawRectangle(new XLinearGradientBrush(faded, XColors.White, XColors.Black,
                XLinearGradientMode.Horizontal), faded);

        using (gfx.ApplySoftMask(fade))
        {
            gfx.DrawEllipse(XBrushes.Crimson, faded.X + 20, faded.Y + 15, 130, 130);
            gfx.DrawEllipse(XBrushes.RoyalBlue, faded.X + 90, faded.Y + 15, 130, 130);
        }

        // An alpha mask shows it where something was drawn, whatever its colour.
        XSoftMask letters;
        using (gfx.BeginSoftMask(lettered, XSoftMaskKind.Alpha, out letters))
            gfx.DrawString("MASK", stencil, XBrushes.Black, lettered, XStringFormats.Center);

        using (gfx.ApplySoftMask(letters))
            gfx.DrawRectangle(new XLinearGradientBrush(lettered, XColors.Crimson, XColors.RoyalBlue,
                XLinearGradientMode.Horizontal), lettered);
        // docs:end mask

        gfx.DrawString("Circles through a mask that fades to black", label, XBrushes.Black,
            new XRect(faded.X, faded.Bottom + 4, faded.Width, 12), XStringFormats.Center);
        gfx.DrawString("A gradient through a mask drawn as a word", label, XBrushes.Black,
            new XRect(lettered.X, lettered.Bottom + 4, lettered.Width, 12), XStringFormats.Center);

        void Multiplied(XRect cell)
        {
            gfx.BlendMode = XBlendMode.Multiply;
            gfx.DrawEllipse(XBrushes.Orange, cell.X + 30, cell.Y + 20, 120, 120);
            gfx.DrawEllipse(XBrushes.MediumTurquoise, cell.X + 90, cell.Y + 20, 120, 120);
        }

        void Stripes(XRect cell)
        {
            XColor[] stripes = [XColors.Gainsboro, XColors.SeaGreen, XColors.Gainsboro, XColors.Goldenrod,
                XColors.Gainsboro, XColors.SlateGray];
            var width = cell.Width / stripes.Length;
            for (var stripe = 0; stripe < stripes.Length; stripe++)
                gfx.DrawRectangle(new XSolidBrush(stripes[stripe]), cell.X + stripe * width, cell.Y, width, cell.Height);
        }
        #endregion

        return document;
    }
}
