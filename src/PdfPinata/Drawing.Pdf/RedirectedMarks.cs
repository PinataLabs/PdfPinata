namespace PdfPinata.Drawing.Pdf;

/// <summary>
/// What becomes of marked content opened while drawing is redirected to a form XObject.
/// </summary>
/// <remarks>
/// A property of the redirection, because the answer depends on what its form is for and on
/// nothing else. The members are in order of strictness: a redirection opened inside another
/// takes the later of the two answers.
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
    Dropped,

    /// <summary>
    /// An error, which <see cref="XGraphics"/> reports. For a form that is not content of any
    /// page, as the recording of a soft mask is not: it says where content shows.
    /// </summary>
    Refused
}
