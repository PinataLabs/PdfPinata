using System;
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Annotations;

/// <summary>
/// The drawings of the icons ISO 32000-2 names for notes, attached files and rubber stamps.
/// </summary>
/// <remarks>
/// The standard gives the names and leaves the artwork to the viewer, and these are this library's
/// own. They use no font, so that saving a document needs no font resolver: the words of a stamp are
/// drawn as lines.
/// </remarks>
internal static class AnnotationIcons
{
    /// <summary>The side of the square a note's or an attachment's icon is laid out in.</summary>
    private const double Side = 20;

    internal static void DrawNote(XGraphics gfx, XSize size, XColor color, PdfTextAnnotationIcon icon)
    {
        FitIcon(gfx, size);
        var ink = new Ink(color);
        switch (icon)
        {
            case PdfTextAnnotationIcon.Comment:
                gfx.DrawPolygon(ink.Outline(1), ink.Fill, Points(3, 2, 17, 2, 19, 4, 19, 12, 17, 14, 9, 14, 5, 18, 5, 14, 3, 14, 1, 12, 1, 4),
                    XFillMode.Winding);
                gfx.DrawLine(ink.Detail(1), 5, 6, 15, 6);
                gfx.DrawLine(ink.Detail(1), 5, 10, 15, 10);
                break;

            case PdfTextAnnotationIcon.Help:
                gfx.DrawEllipse(ink.Outline(1), ink.Fill, 1, 1, 18, 18);
                var hook = new XGraphicsPath();
                hook.AddBezier(6.5, 7.5, 6.5, 3.5, 13.5, 3.5, 13.5, 7.5);
                hook.AddBezier(13.5, 7.5, 13.5, 10.3, 10, 10, 10, 12.8);
                gfx.DrawPath(ink.Detail(1.8), hook);
                gfx.DrawEllipse(ink.DetailFill, 9, 14.4, 2, 2);
                break;

            case PdfTextAnnotationIcon.Insert:
                gfx.DrawPolygon(ink.Outline(1), ink.Fill, Points(10, 3, 18, 17, 14, 17, 10, 9.5, 6, 17, 2, 17), XFillMode.Winding);
                break;

            case PdfTextAnnotationIcon.Key:
                gfx.DrawPolygon(ink.Outline(1), ink.Fill,
                    Points(10, 8.5, 19, 8.5, 19, 14.5, 17, 14.5, 17, 11.5, 15.5, 11.5, 15.5, 13.5, 13.5, 13.5, 13.5, 11.5, 10, 11.5),
                    XFillMode.Winding);
                gfx.DrawEllipse(ink.Outline(1), ink.Fill, 1, 5, 10, 10);
                gfx.DrawEllipse(ink.Outline(1), XBrushes.White, 3.5, 8.5, 3, 3);
                break;

            case PdfTextAnnotationIcon.NewParagraph:
                gfx.DrawRoundedRectangle(ink.Outline(1), ink.Fill, 1, 1, 18, 18, 4, 4);
                DrawPilcrow(gfx, ink, 1, 1.5, 0.5);
                gfx.DrawLines(ink.Detail(1.4), Points(15.5, 4, 15.5, 14.5, 5, 14.5));
                gfx.DrawLines(ink.Detail(1.4), Points(7.5, 12, 5, 14.5, 7.5, 17));
                break;

            case PdfTextAnnotationIcon.Paragraph:
                gfx.DrawRoundedRectangle(ink.Outline(1), ink.Fill, 1, 1, 18, 18, 4, 4);
                DrawPilcrow(gfx, ink, 0, 0, 1);
                break;

            default:
                gfx.DrawPolygon(ink.Outline(1), ink.Fill, Points(3, 1, 13, 1, 17, 5, 17, 19, 3, 19), XFillMode.Winding);
                gfx.DrawLines(ink.Detail(1), Points(13, 1, 13, 5, 17, 5));
                foreach (var y in new[] { 8.5, 11.5, 14.5 })
                    gfx.DrawLine(ink.Detail(1), 6, y, 14, y);
                break;
        }
    }

    internal static void DrawAttachment(XGraphics gfx, XSize size, XColor color, PdfFileAttachmentAnnotation.IconType icon)
    {
        FitIcon(gfx, size);
        var ink = new Ink(color);
        switch (icon)
        {
            case PdfFileAttachmentAnnotation.IconType.Graph:
                gfx.DrawRectangle(ink.Outline(1), ink.Fill, 1, 1, 18, 18);
                gfx.DrawLines(ink.Detail(1), Points(4, 3, 4, 16, 17, 16));
                gfx.DrawRectangle(ink.DetailFill, 6, 11, 2.5, 5);
                gfx.DrawRectangle(ink.DetailFill, 9.7, 8, 2.5, 8);
                gfx.DrawRectangle(ink.DetailFill, 13.4, 5, 2.5, 11);
                break;

            case PdfFileAttachmentAnnotation.IconType.Paperclip:
                var wire = new XGraphicsPath();
                wire.AddLine(13.5, 6, 13.5, 14);
                wire.AddArc(6.5, 10.5, 7, 7, 0, 180);
                wire.AddLine(6.5, 14, 6.5, 5);
                wire.AddArc(6.5, 2.5, 5, 5, 180, 180);
                wire.AddLine(11.5, 5, 11.5, 13);
                wire.AddArc(8.5, 11.5, 3, 3, 0, 180);
                wire.AddLine(8.5, 13, 8.5, 7);
                gfx.DrawPath(ink.Outline(1.9), wire);
                gfx.DrawPath(new XPen(color, 0.9) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round }, wire);
                break;

            case PdfFileAttachmentAnnotation.IconType.Tag:
                gfx.DrawPolygon(ink.Outline(1), ink.Fill, Points(7, 4, 19, 4, 19, 16, 7, 16, 1, 10), XFillMode.Winding);
                gfx.DrawEllipse(ink.Outline(1), XBrushes.White, 4.5, 8.5, 3, 3);
                gfx.DrawLine(ink.Detail(1), 10.5, 8, 16.5, 8);
                gfx.DrawLine(ink.Detail(1), 10.5, 12, 16.5, 12);
                break;

            default:
                gfx.DrawLine(ink.Outline(1.5), 10, 12, 10, 18.5);
                gfx.DrawPolygon(ink.Outline(1), ink.Fill, Points(7.5, 3.5, 12.5, 3.5, 13, 8.5, 16, 12, 4, 12, 7, 8.5), XFillMode.Winding);
                gfx.DrawRectangle(ink.Outline(1), ink.Fill, 6, 1, 8, 2.5);
                break;
        }
    }

    /// <summary>
    /// Draws a frame the size of the annotation and, in it, the words of a standard name such as
    /// <c>NotForPublicRelease</c>, or none where <paramref name="name"/> is null.
    /// </summary>
    internal static void DrawStamp(XGraphics gfx, XSize size, XColor color, string name)
    {
        var ink = new Ink(color);
        var shorter = Math.Min(size.Width, size.Height);
        var border = shorter * 0.06;
        gfx.DrawRoundedRectangle(ink.Outline(border), ink.Fill, border / 2, border / 2, size.Width - border, size.Height - border,
            shorter * 0.3, shorter * 0.3);
        if (name == null)
            return;

        var strokes = new List<XPoint[]>();
        double at = 0;
        foreach (var c in name)
        {
            if (char.IsUpper(c) && at > 0)
                at += WordGap;
            var letter = Letters[char.ToUpperInvariant(c)].Split('|');
            strokes.AddRange(letter.Select(stroke =>
                stroke.Split(' ').Select(p => new XPoint(at + (p[0] - '0'), p[1] - '0')).ToArray()));
            at += letter.Max(stroke => stroke.Split(' ').Max(p => p[0] - '0')) + LetterGap;
        }

        var width = at - LetterGap;
        var margin = shorter * 0.22;
        var scale = Math.Min((size.Width - 2 * margin) / width, (size.Height - 2 * margin) / LetterHeight);
        gfx.TranslateTransform((size.Width - width * scale) / 2, (size.Height - LetterHeight * scale) / 2);
        gfx.ScaleTransform(scale);
        foreach (var stroke in strokes)
            gfx.DrawLines(ink.Detail(0.9), stroke);
    }

    private const double LetterHeight = 6, LetterGap = 2, WordGap = 3;

    /// <summary>
    /// The letters the standard stamp names are written with, each as strokes through points of a
    /// grid, <c>xy</c>, with y down from the top of the letter.
    /// </summary>
    private static readonly Dictionary<char, string> Letters = new()
    {
        ['A'] = "06 20 46|14 34",
        ['B'] = "00 06 36 45 44 33 42 41 30 00|03 33",
        ['C'] = "41 30 10 01 05 16 36 45",
        ['D'] = "00 06 26 44 42 20 00",
        ['E'] = "40 00 06 46|03 33",
        ['F'] = "40 00 06|03 33",
        ['I'] = "00 06",
        ['L'] = "00 06 46",
        ['M'] = "06 00 23 40 46",
        ['N'] = "06 00 46 40",
        ['O'] = "10 01 05 16 36 45 41 30 10",
        ['P'] = "06 00 30 41 42 33 03",
        ['R'] = "06 00 30 41 42 33 03|23 46",
        ['S'] = "41 30 10 01 02 13 33 44 45 36 16 05",
        ['T'] = "00 40|20 26",
        ['U'] = "00 05 16 36 45 40",
        ['V'] = "00 26 40",
        ['X'] = "00 46|40 06"
    };

    private static void DrawPilcrow(XGraphics gfx, Ink ink, double x, double y, double scale)
    {
        var state = gfx.Save();
        gfx.TranslateTransform(x, y);
        gfx.ScaleTransform(scale);
        gfx.DrawEllipse(ink.DetailFill, 5, 3.5, 7, 7);
        gfx.DrawRectangle(ink.DetailFill, 8.5, 3.5, 6.5, 1.5);
        gfx.DrawRectangle(ink.DetailFill, 9.5, 3.5, 1.5, 13);
        gfx.DrawRectangle(ink.DetailFill, 13, 3.5, 1.5, 13);
        gfx.Restore(state);
    }

    /// <summary>
    /// Scales the drawing to the shorter side and leaves it in the top left corner, where a viewer
    /// puts an icon of its own.
    /// </summary>
    private static void FitIcon(XGraphics gfx, XSize size) => gfx.ScaleTransform(Math.Min(size.Width, size.Height) / Side);

    private static XPoint[] Points(params double[] xy) =>
        Enumerable.Range(0, xy.Length / 2).Select(i => new XPoint(xy[2 * i], xy[2 * i + 1])).ToArray();

    /// <summary>
    /// The pens and brushes that keep an icon legible in any colour: black on a light one, and on a
    /// dark one white inside an outline of the colour itself.
    /// </summary>
    private sealed class Ink(XColor color)
    {
        private readonly bool _isLight = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B > 110;

        public XBrush Fill { get; } = new XSolidBrush(color);

        public XBrush DetailFill => _isLight ? XBrushes.Black : XBrushes.White;

        public XPen Outline(double width) => Round(_isLight ? XColors.Black : color, width);

        public XPen Detail(double width) => Round(_isLight ? XColors.Black : XColors.White, width);

        private static XPen Round(XColor color, double width) =>
            new(color, width) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
    }
}
