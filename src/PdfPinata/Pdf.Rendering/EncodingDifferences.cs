using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Rendering;

/// <summary>Reads the <c>/Differences</c> array of a simple font's <c>/Encoding</c> dictionary.</summary>
internal static class EncodingDifferences
{
    /// <summary>
    /// Puts the glyph name the array gives each code into <paramref name="names"/>, without its
    /// solidus. A number sets the code the names after it count up from. A name with no number
    /// before it, or counted past 255, is passed over.
    /// </summary>
    /// <param name="differences">The array, or null where the encoding has none.</param>
    /// <param name="names">The names by code: 256 of them.</param>
    internal static void Read(PdfArray differences, string[] names)
    {
        if (differences == null)
            return;

        var code = -1;
        foreach (var item in differences.Elements)
        {
            var value = PdfReference.Dereference(item);
            if (PdfItemValues.TryGetNumber(value, out var number))
            {
                code = number is >= 0 and <= 255 ? (int)number : -1;
            }
            else if (PdfItemValues.TryGetName(value, out var glyphName) && code is >= 0 and <= 255)
            {
                names[code++] = glyphName.Substring(1);
            }
        }
    }
}
