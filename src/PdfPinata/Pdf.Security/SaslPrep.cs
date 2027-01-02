using System;
using System.Collections.Generic;
using System.Text;
using PdfPinata.Text;

namespace PdfPinata.Pdf.Security;

/// <summary>
/// SASLprep (RFC 4013), which ISO 32000-2 7.6.4.3.3 prepares an AES-256 password with, so that one
/// password typed on two keyboards is the same bytes.
/// </summary>
internal static class SaslPrep
{
    /// <summary>
    /// Prepares <paramref name="text"/>. Answers false where RFC 4013 refuses it: for a prohibited
    /// character, for text that mixes directions, and, as a stored string, for a character that
    /// Unicode 3.2 does not know.
    /// </summary>
    /// <param name="text">The password as it was given.</param>
    /// <param name="stored">
    /// Whether the result is to be kept, in a file being written, rather than compared with what was
    /// kept (RFC 3454 section 7).
    /// </param>
    /// <param name="prepared">The prepared text, or null when it is refused.</param>
    public static bool TryPrepare(string text, bool stored, out string prepared)
    {
        prepared = null;
        if (IsPrintableAscii(text))
        {
            prepared = text;
            return true;
        }

        var mapped = new List<int>(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var codePoint = CodePoints.At(text.AsSpan(), i, out var width);
            i += width;
            // U+200B is in both tables. RFC 4013 names the one of spaces first.
            if (IsIn(SaslPrepTables.NonAsciiSpace, codePoint))
                mapped.Add(' ');
            else if (!IsIn(SaslPrepTables.MappedToNothing, codePoint))
                mapped.Add(codePoint);
        }

        var normalized = Unicode32Normalization.ToFormKC(mapped);
        foreach (var codePoint in normalized)
        {
            if (IsIn(SaslPrepTables.Prohibited, codePoint) || stored && IsIn(SaslPrepTables.Unassigned, codePoint))
                return false;
        }
        if (!HasOneDirection(normalized))
            return false;

        var result = new StringBuilder(normalized.Count);
        foreach (var codePoint in normalized)
            result.Append(char.ConvertFromUtf32(codePoint));
        prepared = result.ToString();
        return true;
    }

    /// <summary>What no step changes or refuses, which is nearly every password there is.</summary>
    private static bool IsPrintableAscii(string text)
    {
        foreach (var c in text)
        {
            if (c is < ' ' or > '~')
                return false;
        }
        return true;
    }

    /// <summary>
    /// RFC 3454 section 6: text with a right-to-left character has no left-to-right one, and begins
    /// and ends with a right-to-left one.
    /// </summary>
    private static bool HasOneDirection(List<int> text)
    {
        if (!text.Exists(codePoint => IsIn(SaslPrepTables.RightToLeft, codePoint)))
            return true;
        return IsIn(SaslPrepTables.RightToLeft, text[0])
            && IsIn(SaslPrepTables.RightToLeft, text[^1])
            && !text.Exists(codePoint => IsIn(SaslPrepTables.LeftToRight, codePoint));
    }

    /// <summary>Whether <paramref name="codePoint"/> is in a table of first and last code points.</summary>
    internal static bool IsIn(int[] ranges, int codePoint)
    {
        var at = Array.BinarySearch(ranges, codePoint);
        // Found, it is the end of a range. Not found, the next bound is a last one inside a range.
        return at >= 0 || (~at & 1) != 0;
    }
}
