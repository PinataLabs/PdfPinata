namespace PdfPinata.Pdf;

/// <summary>
/// The accessibility profile a document claims to conform to.
/// </summary>
/// <remarks>
/// As with <see cref="PdfAConformance"/>, setting this does more than label the file: the writer
/// refuses to save a document that breaks a rule it can check, naming the rule. An accessibility
/// claim is read by a procurement officer rather than by a reader, and one that turns out to be
/// false is worse than none.
/// <para>
/// What can be checked before the bytes are written is not the whole standard, and
/// <see cref="Structure.PdfUaValidator"/> says which rules it holds a document to. A successful save
/// is not a validator's verdict; veraPDF is.
/// </para>
/// </remarks>
public enum PdfUAConformance
{
    /// <summary>
    /// No claim. A document may still be tagged — tagging is what makes it useful, and the claim is
    /// a separate promise about the whole file.
    /// </summary>
    None,

    /// <summary>
    /// PDF/UA-1 (ISO 14289-1). What every tool validates against today. It is defined on PDF 1.7, so
    /// saving a document that is PDF 2.0 with this claim is refused.
    /// </summary>
    PdfUA1,

    /// <summary>
    /// PDF/UA-2 (ISO 14289-2:2024). The current accessibility standard. It is defined on PDF 2.0, so
    /// claiming it raises <see cref="PdfDocument.Version"/> to 20 when the document is saved, and it
    /// cannot be claimed beside a PDF/A profile. Held to the same rules
    /// <see cref="Structure.PdfUaValidator"/> already checks, plus four of its own — the
    /// <c>pdfuaid:rev</c> identifier, the PDF 2.0 structure namespace, retagging <c>/Note</c> as
    /// <c>/FENote</c>, and a <c>/ListNumbering</c> attribute on every list, the second and third of
    /// which the version brings to any tagged document at PDF 2.0. A fifth is in the remarks. Appended after
    /// <see cref="PdfUA1"/> rather than inserted, for the same reason <see cref="PdfAConformance"/>
    /// appends its own new members.
    /// </summary>
    /// <remarks>
    /// ISO 14289-2 clause 8.8 wants every destination inside the document — of a link, an outline
    /// item, a named destination or the catalog's <c>/OpenAction</c> — to be a structure destination,
    /// one that names an element of the structure tree. Saving adds one to each, beside the page it
    /// goes to, as it does in any tagged document at PDF 2.0. Under this claim it throws an
    /// <see cref="System.InvalidOperationException"/> for a destination that has no tagged content at
    /// it or below it on its page, and for a link to a name the document does not have.
    /// </remarks>
    PdfUA2
}
