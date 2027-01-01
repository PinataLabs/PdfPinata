using System.Collections.Generic;
using System.Text;
using PdfPinata.Text;

namespace PdfPinata.Pdf.Extraction;

/// <summary>
/// Text drawn from left to right along one line, collected so that what reads from right to left in
/// it can be put back in the order it was written.
/// </summary>
/// <remarks>
/// A show-text operator moves the pen rightwards whatever it shows, so a word of Arabic drawn by one
/// is drawn last letter first. Reordering a line for display is its own inverse, so the
/// bidirectional algorithm that put the glyphs in that order takes them out of it. Only text drawn
/// left to right is in that order: a producer that goes back to the left for each word, as
/// PinataLayout does, already draws the words as they are read.
/// <para>
/// Some lines are drawn alike whichever of two things was written. A number beside a Latin word, both
/// inside Hebrew, is one: "12 abc" and "abc 12" are drawn with the same glyphs in the same places.
/// What comes back is then the order the number and the word are drawn in.
/// </para>
/// </remarks>
internal sealed class DrawnStretch
{
    // Whole glyphs or declared texts, each of which is already in the order it was written.
    private readonly List<string> _pieces = [];
    private bool _hasRightToLeft;

    /// <summary>
    /// Whether any of the text reads from right to left.
    /// </summary>
    internal static bool HasRightToLeft(string text)
    {
        for (var idx = 0; idx < text.Length; idx++)
        {
            // Nothing below the Hebrew block does, which spares most text the lookup.
            if (text[idx] >= '\u0590' && IsRightToLeft(ClassAt(text, idx)))
                return true;
        }

        return false;
    }

    internal void Add(string piece)
    {
        _pieces.Add(piece);
        _hasRightToLeft |= HasRightToLeft(piece);
    }

    /// <summary>
    /// Appends the text in the order it was written, and starts again with nothing.
    /// </summary>
    internal void MoveTo(StringBuilder text)
    {
        if (_hasRightToLeft)
        {
            foreach (var idx in OrderWritten())
                text.Append(_pieces[idx]);
        }
        else
        {
            foreach (var piece in _pieces)
                text.Append(piece);
        }

        _pieces.Clear();
        _hasRightToLeft = false;
    }

    private IReadOnlyList<int> OrderWritten()
    {
        const int leftToRight = 'a', rightToLeft = '\u05D0', digit = '1', neutral = ' ';

        // One character for each piece, of the class that decides which way the piece runs.
        var standIns = new int[_pieces.Count];
        int? leftmost = null, rightmost = null;
        for (var idx = 0; idx < standIns.Length; idx++)
        {
            standIns[idx] = StandInFor(_pieces[idx]);
            if (standIns[idx] is not (leftToRight or rightToLeft))
                continue;

            leftmost ??= standIns[idx];
            rightmost = standIns[idx];
        }

        // A mark is drawn to the left of the letter it was written after where the text runs from
        // right to left, so it goes with what is to its right.
        for (var idx = standIns.Length - 2; idx >= 0; idx--)
        {
            if (IsMark(_pieces[idx]) && standIns[idx + 1] == rightToLeft
                && (idx == 0 || standIns[idx - 1] != leftToRight))
                standIns[idx] = rightToLeft;
        }

        // Latin on the left and Arabic on the right is drawn alike whichever of them was written
        // first, and is taken to run from left to right.
        var direction = leftmost == rightToLeft && rightmost == rightToLeft
            ? BidiParagraphDirection.RightToLeft
            : BidiParagraphDirection.LeftToRight;

        return BidiAlgorithm.Resolve(standIns, direction).VisualOrder;

        static int StandInFor(string piece)
        {
            for (var idx = 0; idx < piece.Length; idx++)
            {
                var type = ClassAt(piece, idx);
                if (IsRightToLeft(type))
                    return rightToLeft;
                if (type == BidiClass.L)
                    return leftToRight;
                if (type is BidiClass.EN or BidiClass.AN)
                    return digit;
            }

            // What separates the digits of one number keeps its class, so that the number stays whole.
            return piece.Length == 1 && ClassAt(piece, 0) is (BidiClass.CS or BidiClass.ES or BidiClass.ET)
                ? piece[0]
                : neutral;
        }
    }

    private static bool IsMark(string piece) => piece.Length > 0 && ClassAt(piece, 0) == BidiClass.NSM;

    private static bool IsRightToLeft(BidiClass type) => type is BidiClass.R or BidiClass.AL;

    private static BidiClass ClassAt(string text, int index) =>
        UnicodeProperties.BidiClassOf(char.IsSurrogatePair(text, index)
            ? char.ConvertToUtf32(text, index)
            : text[index]);
}
