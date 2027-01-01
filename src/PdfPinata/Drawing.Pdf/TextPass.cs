namespace PdfPinata.Drawing.Pdf;

/// <summary>
/// Which of a string's paints one showing of it puts on the page.
/// </summary>
internal enum TextPass
{
    /// <summary>The string is shown once, with every paint it has.</summary>
    Only,

    /// <summary>The first of two showings, which fills.</summary>
    Fill,

    /// <summary>The second of two showings, which strokes, and says nothing to a reader of the text.</summary>
    Stroke
}
