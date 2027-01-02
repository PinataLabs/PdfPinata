using System;
using PdfPinata.Fonts;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Rendering;

namespace PdfPinata.Pdf.AcroForms;

/// <summary>
/// Gives a font <see cref="PdfAcroForm.AddStandardFont"/> made its <c>/FirstChar</c>,
/// <c>/LastChar</c>, <c>/Widths</c> and <c>/FontDescriptor</c> in a document saved as PDF 2.0, which
/// requires them even of the standard 14 fonts (ISO 32000-2 Table 109).
/// </summary>
/// <remarks>
/// Written afresh by each save, because the version and the font's <c>/Encoding</c> can both change,
/// and taken away by one below 2.0. The widths and the descriptor are apart: what the caller supplied
/// of either is left as it is, and the other is added.
/// </remarks>
internal sealed class StandardFontMetrics(PdfDictionary font)
{
    private const string FirstChar = "/FirstChar", LastChar = "/LastChar", Widths = "/Widths", FontDescriptor = "/FontDescriptor";

    private PdfArray _widths;
    private PdfDictionary _descriptor;

    internal void Prepare()
    {
        var elements = font.Elements;
        if (_widths != null && ReferenceEquals(elements[Widths], _widths))
        {
            elements.Remove(FirstChar);
            elements.Remove(LastChar);
            elements.Remove(Widths);
        }
        if (_descriptor != null && ReferenceEquals(elements.GetDictionary(FontDescriptor), _descriptor))
            elements.Remove(FontDescriptor);

        if (font.Owner.Version < 20 || !Core14Metrics.TryResolve(elements.GetName("/BaseFont").TrimStart('/'), out var face))
            return;

        if (!elements.ContainsKey(FirstChar) && !elements.ContainsKey(LastChar) && !elements.ContainsKey(Widths))
            WriteWidths(face);
        if (!elements.ContainsKey(FontDescriptor))
            WriteDescriptor(face);
    }

    private void WriteWidths(Core14Font face)
    {
        var encoding = EncodedGlyphNames.Of(font);
        var widths = new int?[256];
        for (var code = 0; code < widths.Length; code++)
        {
            var name = encoding.NameOf(code) ?? Core14Metrics.GlyphNameOf(face, code);
            if (name != null && Core14Metrics.TryGetWidth(face, name.AsSpan(), out var width))
                widths[code] = width;
        }

        // An encoding can name no glyph the face has. The entries are required all the same.
        if (Array.TrueForAll(widths, width => width == null))
            widths[0] = 0;

        var first = Array.FindIndex(widths, width => width != null);
        var last = Array.FindLastIndex(widths, width => width != null);

        _widths = new PdfArray(font.Owner);
        for (var code = first; code <= last; code++)
            _widths.Elements.Add(new PdfInteger(widths[code] ?? 0));

        font.Elements.SetInteger(FirstChar, first);
        font.Elements.SetInteger(LastChar, last);
        font.Elements[Widths] = _widths;
    }

    private void WriteDescriptor(Core14Font face)
    {
        var metrics = Core14Metrics.DescriptorOf(face);

        _descriptor ??= new PdfDictionary(font.Owner);
        font.Owner._irefTable.Readmit(_descriptor);

        var elements = _descriptor.Elements;
        elements.Clear();
        elements.SetName(PdfFontDescriptor.Keys.Type, "/FontDescriptor");
        elements.SetName(PdfFontDescriptor.Keys.FontName, font.Elements.GetName("/BaseFont"));
        elements.SetInteger(PdfFontDescriptor.Keys.Flags, (int)FlagsOf(face, metrics));
        elements.SetRectangle(PdfFontDescriptor.Keys.FontBBox,
            new PdfRectangle(metrics.XMin, metrics.YMin, metrics.XMax, metrics.YMax));
        elements.SetReal(PdfFontDescriptor.Keys.ItalicAngle, metrics.ItalicAngle);
        elements.SetInteger(PdfFontDescriptor.Keys.Ascent, metrics.Ascent);
        elements.SetInteger(PdfFontDescriptor.Keys.Descent, metrics.Descent);
        if (!Core14Metrics.IsSymbolic(face))
            elements.SetInteger(PdfFontDescriptor.Keys.CapHeight, metrics.CapHeight);
        elements.SetInteger(PdfFontDescriptor.Keys.StemV, metrics.StemV);

        font.Elements.SetReference(FontDescriptor, _descriptor);
    }

    private static PdfFontDescriptorFlags FlagsOf(Core14Font face, Core14Descriptor metrics)
    {
        if (Core14Metrics.IsSymbolic(face))
            return PdfFontDescriptorFlags.Symbolic;

        var flags = PdfFontDescriptorFlags.Nonsymbolic;
        if (metrics.IsFixedPitch)
            flags |= PdfFontDescriptorFlags.FixedPitch;
        if (metrics.ItalicAngle < 0)
            flags |= PdfFontDescriptorFlags.Italic;
        if (!Core14Metrics.NameOf(face).StartsWith("Helvetica", StringComparison.Ordinal))
            flags |= PdfFontDescriptorFlags.Serif;
        return flags;
    }
}
