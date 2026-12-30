namespace PdfPinata.Drawing.Pdf;

/// <summary>
/// What becomes of marked content opened while drawing is redirected to a form XObject.
/// </summary>
/// <remarks>
/// A property of the redirection, because the answer depends on what its form is for and on
/// nothing else. A form that is not content of the page, as the recording of a soft mask is not,
/// is neither of these two.
/// </remarks>
internal enum RedirectedMarks
{
    /// <summary>
    /// Written into the form, numbered within it, and named from the structure tree through the
    /// form (ISO 32000-1 14.7.4.2). For a form painted exactly once, as content of the page.
    /// </summary>
    Tagged,

    /// <summary>
    /// Left out, with nothing added to the structure tree. For a form that is never painted, so
    /// that no element is left pointing at content no page shows.
    /// </summary>
    Dropped
}
