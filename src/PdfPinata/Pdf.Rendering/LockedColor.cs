namespace PdfPinata.Pdf.Rendering;

/// <summary>The one colour the cell of an uncoloured tiling pattern paints in, whatever the cell sets.</summary>
/// <param name="Paint">The colour.</param>
/// <param name="Unproofed">
/// The colour converted by <see cref="PageColorManagement.Unproofed"/>, which a gray group in the
/// cell is composed from, or null where <paramref name="Paint"/> is that already. Two colours a
/// press prints alike may differ in it, so it is part of what a recorded cell is kept under.
/// </param>
internal readonly record struct LockedColor(PagePaint Paint, PagePaint? Unproofed);
