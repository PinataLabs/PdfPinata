namespace PdfPinata.Pdf.Security;

/// <summary>
/// What an encryption dictionary says of the passwords and the permissions of a document, with the
/// file key either password gives.
/// </summary>
internal sealed record StandardSecurityEntries
{
    /// <summary>The <c>/R</c> entry.</summary>
    public int Revision { get; init; }

    /// <summary>The <c>/P</c> entry.</summary>
    public int Permissions { get; init; }

    /// <summary>The key the document is encrypted with, which is in the file only under a password.</summary>
    public byte[] FileKey { get; init; }

    public byte[] O { get; init; }

    public byte[] U { get; init; }

    /// <summary>Null up to revision 4, as <see cref="UE"/> and <see cref="Perms"/> are.</summary>
    public byte[] OE { get; init; }

    public byte[] UE { get; init; }

    public byte[] Perms { get; init; }
}
