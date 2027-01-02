namespace PdfPinata.Pdf;

/// <summary>
/// Where a feature that needs a newer PDF version than the document's default raises the floor —
/// so that fixing what one feature requires is not every module independently agreeing to raise
/// the same number.
/// </summary>
/// <remarks>
/// <see cref="Advanced.PdfAttachments"/> raises the floor for <c>/AF</c> and <c>/UF</c>,
/// <see cref="PdfDocument"/> raises it for a cross-reference stream and for AES-256 asked for by name,
/// <see cref="Metadata.PdfConformanceWriter"/> raises it for the PDF/A profile claimed, and
/// <see cref="Advanced.PdfFont"/> raises it for a PostScript-outline font embedded as
/// <c>/FontFile3 /OpenType</c>. All only ever raise: a document that has already asked for
/// something newer keeps it.
/// <para>
/// A feature that exists only in PDF 2.0 asks for a floor of 20, as the PDF/UA-2 claim does, and
/// only when the caller uses it by name: a file read with the feature keeps the version it came
/// with. What the document writes for PDF 2.0 is keyed on the version and never on the feature, so
/// the floor has to be raised before anything reads it. Raise it where the caller sets the feature,
/// or, for a setting read only at save, in <see cref="Metadata.PdfConformanceWriter.SettlePdf20"/>
/// beside the PDF/UA-2 claim. Raising it refuses nothing by itself: that method refuses a PDF/A or
/// PDF/UA-1 claim on a document at PDF 2.0, and a version raised after it has run is not checked.
/// </para>
/// </remarks>
internal static class PdfVersionRequirements
{
    /// <summary>
    /// Raises the document to <paramref name="floor"/>, written as
    /// <see cref="PdfDocument.Version"/> writes it, such as 17 for PDF 1.7 and 20 for PDF 2.0.
    /// </summary>
    public static void Require(PdfDocument document, int floor)
    {
        if (document._version < floor)
            document._version = floor;
    }
}
