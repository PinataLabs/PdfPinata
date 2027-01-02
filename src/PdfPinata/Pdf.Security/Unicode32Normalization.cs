using System;
using System.Collections.Generic;
using PdfPinata.Text;

namespace PdfPinata.Pdf.Security;

/// <summary>
/// Normalization form KC (UAX #15) at Unicode 3.2, the version SASLprep fixes.
/// </summary>
/// <remarks>
/// <see cref="string.Normalize(System.Text.NormalizationForm)"/> is not used, because it answers the string as it stands,
/// and no error, in an application published with <c>InvariantGlobalization</c>. The password would
/// then open the file in this library and in no other. .NET in the browser does not support form KC.
/// </remarks>
internal static class Unicode32Normalization
{
    private const int HangulSyllables = 0xAC00;
    private const int HangulLeading = 0x1100;
    private const int HangulVowels = 0x1161;
    private const int HangulBeforeTrailing = 0x11A7;
    private const int LeadingCount = 19;
    private const int VowelCount = 21;
    private const int TrailingCount = 28;
    private const int SyllableCount = LeadingCount * VowelCount * TrailingCount;

    public static List<int> ToFormKC(List<int> text)
    {
        var decomposed = new List<int>(text.Count);
        foreach (var codePoint in text)
            AppendDecomposed(decomposed, codePoint);
        return Compose(decomposed);
    }

    private static void AppendDecomposed(List<int> to, int codePoint)
    {
        var syllable = codePoint - HangulSyllables;
        if (syllable is >= 0 and < SyllableCount)
        {
            to.Add(HangulLeading + syllable / (VowelCount * TrailingCount));
            to.Add(HangulVowels + syllable % (VowelCount * TrailingCount) / TrailingCount);
            if (syllable % TrailingCount != 0)
                to.Add(HangulBeforeTrailing + syllable % TrailingCount);
            return;
        }

        var at = Array.BinarySearch(SaslPrepTables.DecompositionFrom, codePoint);
        if (at < 0)
        {
            AppendInOrder(to, codePoint);
            return;
        }

        var start = SaslPrepTables.DecompositionStart[at];
        var full = SaslPrepTables.Decompositions.AsSpan(start, SaslPrepTables.DecompositionStart[at + 1] - start);
        for (var i = 0; i < full.Length;)
        {
            AppendInOrder(to, CodePoints.At(full, i, out var width));
            i += width;
        }
    }

    /// <summary>
    /// Appends a character in canonical order: a mark goes ahead of the marks before it that have a
    /// higher combining class.
    /// </summary>
    private static void AppendInOrder(List<int> to, int codePoint)
    {
        var combiningClass = CombiningClassOf(codePoint);
        var at = to.Count;
        while (combiningClass != 0 && at > 0 && CombiningClassOf(to[at - 1]) > combiningClass)
            at--;
        to.Insert(at, codePoint);
    }

    private static List<int> Compose(List<int> decomposed)
    {
        var composed = new List<int>(decomposed.Count);
        var starter = -1;
        var previousClass = 0;
        foreach (var codePoint in decomposed)
        {
            var combiningClass = CombiningClassOf(codePoint);
            // Not blocked: nothing was kept since the starter, or only marks of a lower class.
            if (starter >= 0
                && (starter == composed.Count - 1 || previousClass < combiningClass)
                && Composite(composed[starter], codePoint) is { } composite)
            {
                composed[starter] = composite;
                continue;
            }

            if (combiningClass == 0)
                starter = composed.Count;
            previousClass = combiningClass;
            composed.Add(codePoint);
        }
        return composed;
    }

    /// <summary>The character a pair composes to, or null when it does not.</summary>
    private static int? Composite(int first, int second)
    {
        if (first - HangulLeading is >= 0 and < LeadingCount && second - HangulVowels is >= 0 and < VowelCount)
            return HangulSyllables + ((first - HangulLeading) * VowelCount + second - HangulVowels) * TrailingCount;
        if (first - HangulSyllables is >= 0 and < SyllableCount && (first - HangulSyllables) % TrailingCount == 0
            && second - HangulBeforeTrailing is > 0 and < TrailingCount)
            return first + second - HangulBeforeTrailing;

        var at = Array.BinarySearch(SaslPrepTables.CompositionFirst, first);
        if (at < 0)
            return null;

        // One character begins several pairs, and the search may land on any of them.
        while (at > 0 && SaslPrepTables.CompositionFirst[at - 1] == first)
            at--;
        for (; at < SaslPrepTables.CompositionFirst.Length && SaslPrepTables.CompositionFirst[at] == first; at++)
        {
            if (SaslPrepTables.CompositionSecond[at] == second)
                return SaslPrepTables.Composition[at];
        }
        return null;
    }

    private static int CombiningClassOf(int codePoint)
    {
        var at = Array.BinarySearch(SaslPrepTables.CombiningClassStart, codePoint);
        if (at < 0)
            at = ~at - 1;
        return at >= 0 && codePoint <= SaslPrepTables.CombiningClassEnd[at] ? SaslPrepTables.CombiningClass[at] : 0;
    }
}
