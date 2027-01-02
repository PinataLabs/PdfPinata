using System;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Annotations;

/// <summary>
/// An annotation a viewer shows as an icon of its own unless the file has an appearance for it.
/// </summary>
internal interface IIconAnnotation
{
    /// <summary>The colour of the icon where the annotation has no <c>/C</c>.</summary>
    XColor DefaultColor { get; }

    /// <summary>Draws the icon into a form of the annotation's size.</summary>
    void DrawIcon(XGraphics gfx, XSize size, XColor color);
}

/// <summary>
/// Draws the icon of each annotation that has no appearance, in a document being saved as PDF 2.0,
/// which requires one (ISO 32000-2 Table 166).
/// </summary>
/// <remarks>
/// Done by the save and not as the annotation changes, because the version can be set last. A later
/// save draws the icon again if what it shows has changed, and below 2.0 takes it away. An
/// annotation read from a file is left as the file has it.
/// </remarks>
internal static class IconAppearances
{
    internal static void Prepare(PdfDocument document)
    {
        var required = document.Version >= 20;
        if (!required && !document.HasDrawnIcons)
            return;

        foreach (var reference in document._irefTable.AllReferences)
        {
            if (reference.ValueIfRead is PdfAnnotation { IsMadeHere: true } annotation and IIconAnnotation icon)
                Prepare(document, annotation, icon, required);
        }
    }

    private static void Prepare(PdfDocument document, PdfAnnotation annotation, IIconAnnotation icon, bool required)
    {
        var drawn = (annotation.Elements.GetDictionary(PdfAnnotation.Keys.AP)?.Elements.GetDictionary("/N") as PdfFormXObject)
            ?.IconDrawnFrom;
        if (drawn == null && annotation.Elements.ContainsKey(PdfAnnotation.Keys.AP))
            return;

        var rect = annotation.Elements.GetRectangle(PdfAnnotation.Keys.Rect);
        var width = Math.Abs(rect.X2 - rect.X1);
        var height = Math.Abs(rect.Y2 - rect.Y1);
        if (!required || (width <= 0 && height <= 0))
        {
            // An /AP with an /R or a /D the caller added is theirs to keep, and is not valid without its /N.
            if (drawn != null && annotation.Elements.GetDictionary(PdfAnnotation.Keys.AP).Elements.Count == 1)
                annotation.RemoveAppearance();
            return;
        }

        // A form cannot be under a point either way. A viewer scales the /BBox to the /Rect.
        var size = new XSize(Math.Max(width, 1), Math.Max(height, 1));
        var color = annotation.Elements.GetArray(PdfAnnotation.Keys.C) is { Elements.Count: 3 }
            ? annotation.Color
            : icon.DefaultColor;
        var opacity = Math.Clamp(annotation.Opacity, 0, 1);
        var drawnFrom = (annotation.Elements.GetName("/Name"), color.R, color.G, color.B, opacity, size.Width, size.Height,
            document.Options.ColorMode);
        if (drawnFrom.Equals(drawn))
            return;

        var form = new XForm(document, size);
        using (var gfx = XGraphics.FromForm(form))
        {
            using var faded = opacity < 1 ? gfx.BeginTransparencyGroup(new XRect(size), opacity) : null;
            icon.DrawIcon(gfx, size, color);
        }

        annotation.ShowRedrawnAppearance(form);
        form.PdfForm.IconDrawnFrom = drawnFrom;
        document.HasDrawnIcons = true;
    }
}
