using System;
using PdfPinata.Drawing;
using PdfPinata.Pdf.AcroForms;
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
/// Draws the appearance of each annotation that has none, in a document being saved as PDF 2.0,
/// which requires one (ISO 32000-2 Table 166): the icon of an annotation that has one, the box of an
/// empty form field, and nothing at all for an annotation that draws itself and was asked for nothing.
/// </summary>
/// <remarks>
/// Done by the save and not as the annotation changes, because the version can be set last. A later
/// save draws it again if what it shows has changed, and below 2.0 takes it away. An annotation read
/// from a file is left as the file has it, unless a change has since taken its appearance away.
/// </remarks>
internal static class RequiredAppearances
{
    internal static void Prepare(PdfDocument document)
    {
        var required = document.Version >= 20;
        if (!required && !document.HasRequiredAppearances)
            return;

        foreach (var reference in document._irefTable.AllReferences)
        {
            // A field merged with its widget is in the table as the field.
            var annotation = reference.ValueIfRead is PdfAcroField { IsOwnWidget: true } field
                ? field.WidgetView
                : reference.ValueIfRead as PdfAnnotation;
            if (annotation is { IsMadeHere: true } or { WasAskedForNothing: true })
                Prepare(document, annotation, required);
        }
    }

    private static void Prepare(PdfDocument document, PdfAnnotation annotation, bool required)
    {
        var drawn = (annotation.Elements.GetDictionary(PdfAnnotation.Keys.AP)?.Elements.GetDictionary("/N") as PdfFormXObject)
            ?.RequiredAppearanceOf;
        if (drawn == null && annotation.Elements.ContainsKey(PdfAnnotation.Keys.AP))
            return;

        var rect = annotation.Elements.GetRectangle(PdfAnnotation.Keys.Rect);
        var width = Math.Abs(rect.X2 - rect.X1);
        var height = Math.Abs(rect.Y2 - rect.Y1);
        var drawing = required && (width > 0 || height > 0) ? DrawingOf(annotation) : null;
        if (drawing is not var (shows, draw))
        {
            // An /AP with an /R or a /D the caller added is theirs to keep, and is not valid without its /N.
            if (drawn != null && annotation.Elements.GetDictionary(PdfAnnotation.Keys.AP).Elements.Count == 1)
                annotation.RemoveAppearance();
            return;
        }

        // A form cannot be under a point either way. A viewer scales the /BBox to the /Rect.
        var size = new XSize(Math.Max(width, 1), Math.Max(height, 1));
        var drawnFrom = (shows, size.Width, size.Height, document.Options.ColorMode);
        if (drawnFrom.Equals(drawn))
            return;

        var form = new XForm(document, size);
        using (var gfx = XGraphics.FromForm(form))
            draw(gfx, size);

        annotation.ShowRedrawnAppearance(form);
        form.PdfForm.RequiredAppearanceOf = drawnFrom;
        document.HasRequiredAppearances = true;
    }

    /// <summary>
    /// What the annotation shows, to tell whether that has changed, and how to draw it. Null where
    /// the library cannot draw all of it, because a viewer that builds the annotation itself draws
    /// it only while it has no appearance.
    /// </summary>
    private static (object Shows, Action<XGraphics, XSize> Draw)? DrawingOf(PdfAnnotation annotation)
    {
        switch (annotation)
        {
            case IIconAnnotation icon:
                return annotation.IsMadeHere ? IconOf(annotation, icon) : null;

            case PdfWidgetAnnotation widget:
                if (widget.Field is not { } field || !field.ShowsOnlyItsBox(widget))
                    return null;
                return (field.BoxOf(widget), (gfx, size) => field.DrawEmpty(gfx, widget, size));

            default:
                return annotation.WasAskedForNothing ? ("nothing", (_, _) => { }) : null;
        }
    }

    private static (object Shows, Action<XGraphics, XSize> Draw) IconOf(PdfAnnotation annotation, IIconAnnotation icon)
    {
        var color = annotation.Elements.GetArray(PdfAnnotation.Keys.C) is { Elements.Count: 3 }
            ? annotation.Color
            : icon.DefaultColor;
        var opacity = Math.Clamp(annotation.Opacity, 0, 1);

        return ((annotation.Elements.GetName("/Name"), color.R, color.G, color.B, opacity), (gfx, size) =>
        {
            using var faded = opacity < 1 ? gfx.BeginTransparencyGroup(new XRect(size), opacity) : null;
            icon.DrawIcon(gfx, size, color);
        });
    }
}
