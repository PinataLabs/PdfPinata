using System;
using System.Collections.Generic;
using System.Linq;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Content;
using PdfPinata.Pdf.Content.Objects;
using static PdfPinata.Test.Helpers.ContentOperands;

namespace PdfPinata.Test.Helpers;

/// <summary>
///   Works out where on a page each run of text is drawn, for the tests that care about what
///   is laid out where rather than about what it says. Reading the positions out of the
///   content is exact, where rasterizing and looking is neither exact nor available on every
///   machine.
/// </summary>
internal static class TextBaselines
{
    /// <summary>
    ///   The vertical position of every run of text on the page, in the order it is drawn.
    ///   Positions are in points from the bottom of the page, as PDF measures them.
    /// </summary>
    internal static IReadOnlyList<double> Of(PdfPage page)
    {
        return [.. PositionsOf(page).Select(position => position.Y)];
    }

    /// <summary>
    ///   Where every run of text on the page starts, in the order it is drawn. Positions are in
    ///   points from the bottom left of the page, as PDF measures them.
    /// </summary>
    internal static IReadOnlyList<(double X, double Y)> PositionsOf(PdfPage page)
    {
        var reader = new PositionReader();
        foreach (var item in ContentReader.ReadContent(ContentOf(page)))
        {
            if (item is COperator op)
                reader.Read(op);
        }

        return reader.Baselines;
    }

    /// <summary>Follows one page's text, one operator at a time.</summary>
    private sealed class PositionReader
    {
        // The text line matrix, which Td moves and every run of text is drawn against.
        private XMatrix _line = XMatrix.Identity;

        // The current transformation matrix, which maps the text space onto the page. A q puts
        // a copy of it away and the matching Q brings it back.
        private XMatrix _ctm = XMatrix.Identity;
        private readonly Stack<XMatrix> _saved = new();

        // The distance from one line to the next, which T* and the quote operators move by.
        private double _leading;

        internal List<(double X, double Y)> Baselines { get; } = [];

        internal void Read(COperator op)
        {
            if (!FollowTextPosition(op))
                ShowText(op.OpCode.OpCodeName);
        }

        private bool FollowTextPosition(COperator op)
        {
            switch (op.OpCode.OpCodeName)
            {
                case OpCodeName.q:
                    _saved.Push(_ctm);
                    return true;

                case OpCodeName.Q:
                    // A Q with nothing put away is malformed content; read on rather than throw.
                    if (_saved.Count > 0)
                        _ctm = _saved.Pop();
                    return true;

                case OpCodeName.cm:
                    if (op.Operands.Count >= 6)
                        _ctm.Prepend(MatrixOf(op.Operands));
                    return true;

                case OpCodeName.BT:
                    _line = XMatrix.Identity;
                    return true;

                case OpCodeName.Td:
                case OpCodeName.TD:
                    MoveLine(op);
                    return true;

                case OpCodeName.TL:
                    if (op.Operands.Count >= 1)
                        _leading = Number(op.Operands[0]);
                    return true;

                case OpCodeName.Tx:
                    // T* is 0 -TL Td: down one line, and back to where this line began.
                    NextLine();
                    return true;

                case OpCodeName.Tm:
                    SetLine(op.Operands);
                    return true;

                default:
                    return false;
            }
        }

        private void MoveLine(COperator op)
        {
            if (op.Operands.Count < 2)
                return;

            MoveLine(Number(op.Operands[0]), Number(op.Operands[1]));

            // TD sets the leading to the distance it moved down by, as well.
            if (op.OpCode.OpCodeName == OpCodeName.TD)
                _leading = -Number(op.Operands[1]);
        }

        private void MoveLine(double x, double y) => _line.Prepend(new XMatrix(1, 0, 0, 1, x, y));

        private void NextLine() => MoveLine(0, -_leading);

        private void SetLine(CSequence operands)
        {
            if (operands.Count >= 6)
                _line = MatrixOf(operands);
        }

        private (double X, double Y) Origin()
        {
            var origin = _ctm.Transform(new XPoint(_line.OffsetX, _line.OffsetY));
            return (origin.X, origin.Y);
        }

        private static XMatrix MatrixOf(CSequence operands) =>
            new(Number(operands[0]), Number(operands[1]), Number(operands[2]),
                Number(operands[3]), Number(operands[4]), Number(operands[5]));

        private void ShowText(OpCodeName name)
        {
            switch (name)
            {
                case OpCodeName.Tj:
                case OpCodeName.TJ:
                    Baselines.Add(Origin());
                    break;

                case OpCodeName.QuoteSingle:
                case OpCodeName.QuoteDbl:
                    // Both move down a line before showing the text, as T* does.
                    NextLine();
                    Baselines.Add(Origin());
                    break;
            }
        }
    }

    /// <summary>
    ///   The distinct lines the page draws text on, from the top of the page downwards.
    /// </summary>
    internal static IReadOnlyList<double> LinesOf(PdfPage page)
    {
        return
        [
            .. Of(page)
                .Select(baseline => Math.Round(baseline, 3))
                .Distinct()
                .OrderByDescending(baseline => baseline)
        ];
    }

    private static byte[] ContentOf(PdfPage page) => PageContent.Of(page);
}
