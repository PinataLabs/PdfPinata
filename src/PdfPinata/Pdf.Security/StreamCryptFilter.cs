namespace PdfPinata.Pdf.Security;

/// <summary>
/// The crypt filter a stream of an encrypted file named for itself, which was taken off as it was read.
/// The stream holds it, so a copy of the stream is encrypted as the stream is.
/// </summary>
/// <param name="FilterSet">
/// The <see cref="PdfStandardSecurityHandler.CryptFilterSet"/> that <paramref name="Name"/> is one of.
/// Another document can give the same name to another filter.
/// </param>
/// <param name="Name">The name of the crypt filter, such as <c>/StdCF</c>.</param>
internal sealed record StreamCryptFilter(object FilterSet, string Name);
