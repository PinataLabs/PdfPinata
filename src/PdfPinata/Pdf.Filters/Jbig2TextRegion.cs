using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>The contexts the arithmetic coder decodes a text region's numbers in: ITU-T T.88 6.4 and Annex A.</summary>
internal sealed class Jbig2TextContexts
{
    /// <summary>
    /// Contexts for symbol IDs of <paramref name="symbolCodeLength"/> bits. <paramref name="refinement"/>
    /// is the contexts a corrected symbol is decoded in, which a symbol dictionary shares with its own.
    /// </summary>
    internal Jbig2TextContexts(int symbolCodeLength, byte[] refinement, Jbig2Budget budget)
    {
        SymbolId = budget.NewContexts(1 << symbolCodeLength);
        DeltaT = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        FirstS = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        DeltaS = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        CurrentT = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        RefinementFlag = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        RefinementWidth = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        RefinementHeight = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        RefinementX = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        RefinementY = budget.NewContexts(Jbig2ArithmeticDecoder.IntegerContexts);
        Refinement = refinement;
    }

    internal byte[] DeltaT { get; }

    internal byte[] FirstS { get; }

    internal byte[] DeltaS { get; }

    internal byte[] CurrentT { get; }

    internal byte[] RefinementFlag { get; }

    internal byte[] RefinementWidth { get; }

    internal byte[] RefinementHeight { get; }

    internal byte[] RefinementX { get; }

    internal byte[] RefinementY { get; }

    internal byte[] SymbolId { get; }

    internal byte[] Refinement { get; }
}

/// <summary>The Huffman tables a text region's numbers are coded with: ITU-T T.88 7.4.3.1.2.</summary>
internal sealed class Jbig2TextTables
{
    internal Jbig2HuffmanTable FirstS { get; init; }

    internal Jbig2HuffmanTable DeltaS { get; init; }

    internal Jbig2HuffmanTable DeltaT { get; init; }

    internal Jbig2HuffmanTable RefinementWidth { get; init; }

    internal Jbig2HuffmanTable RefinementHeight { get; init; }

    internal Jbig2HuffmanTable RefinementX { get; init; }

    internal Jbig2HuffmanTable RefinementY { get; init; }

    internal Jbig2HuffmanTable RefinementSize { get; init; }

    internal Jbig2HuffmanTable SymbolCodes { get; init; }
}

/// <summary>Which corner of a symbol its coded position is: ITU-T T.88 Table 7.4.3.1.1, in the order the flags number them.</summary>
internal enum Jbig2Corner
{
    BottomLeft = 0,
    TopLeft = 1,
    BottomRight = 2,
    TopRight = 3,
}

/// <summary>
/// The text region decoding procedure of ITU-T T.88 6.4: symbols placed in strips, each by how far
/// it is from the one before it. The numbers are coded with the arithmetic coder, where
/// <see cref="Arithmetic"/> is set, or with Huffman tables read from <see cref="Reader"/>.
/// </summary>
internal sealed class Jbig2TextRegion
{
    internal Jbig2Bitmap[] Symbols { get; init; }

    internal int SymbolCodeLength { get; init; }

    internal long Instances { get; init; }

    internal bool Refine { get; init; }

    internal int LogStrips { get; init; }

    internal Jbig2Corner Corner { get; init; }

    internal bool Transposed { get; init; }

    internal Jbig2Combination Combination { get; init; }

    internal int DeltaSOffset { get; init; }

    internal int RefinementTemplate { get; init; }

    internal sbyte[] RefinementAdaptive { get; init; }

    internal Jbig2ArithmeticDecoder Arithmetic { get; init; }

    internal Jbig2TextContexts Contexts { get; init; }

    internal Jbig2BitReader Reader { get; init; }

    internal Jbig2TextTables Tables { get; init; }

    private bool IsHuffman => Arithmetic == null;

    /// <summary>Draws the symbols into <paramref name="region"/>, which is already filled with its default pixel.</summary>
    internal void Decode(Jbig2Bitmap region, Jbig2Budget budget)
    {
        var strips = 1L << LogStrips;
        var stripT = -DeltaT() * strips;
        var firstS = 0L;
        var placed = 0L;

        while (placed < Instances)
        {
            stripT += DeltaT() * strips;
            firstS += IsHuffman ? Tables.FirstS.DecodeValue(Reader) : Arithmetic.DecodeValue(Contexts.FirstS);
            var currentS = firstS;

            for (var isFirst = true; ; isFirst = false)
            {
                if (!isFirst)
                {
                    if ((IsHuffman ? Tables.DeltaS.Decode(Reader) : Arithmetic.DecodeInteger(Contexts.DeltaS)) is not { } deltaS)
                        break;
                    if (placed >= Instances)
                        throw new InvalidDataException("A JBIG2 text region holds more symbols than it says it does.");
                    currentS += (long)deltaS + DeltaSOffset;
                }

                long currentT = 0;
                if (strips > 1)
                    currentT = IsHuffman ? Reader.ReadBits(LogStrips) : Arithmetic.DecodeValue(Contexts.CurrentT);
                var t = stripT + currentT;

                var id = IsHuffman ? Tables.SymbolCodes.DecodeValue(Reader) : Arithmetic.DecodeId(Contexts.SymbolId, SymbolCodeLength);
                if ((uint)id >= (uint)Symbols.Length || Symbols[id] is not { } symbol)
                    throw new InvalidDataException($"A JBIG2 text region draws symbol {id}, which it does not have.");

                if (Refine && (IsHuffman ? Reader.ReadBit() : Arithmetic.DecodeValue(Contexts.RefinementFlag)) != 0)
                    symbol = Refined(symbol, budget);

                if (!Transposed && Corner is Jbig2Corner.TopRight or Jbig2Corner.BottomRight)
                    currentS += symbol.Width - 1;
                else if (Transposed && Corner is Jbig2Corner.BottomLeft or Jbig2Corner.BottomRight)
                    currentS += symbol.Height - 1;

                var s = currentS;
                var x = Transposed ? t : s;
                var y = Transposed ? s : t;
                if (Corner is Jbig2Corner.TopRight or Jbig2Corner.BottomRight)
                    x -= symbol.Width - 1;
                if (Corner is Jbig2Corner.BottomLeft or Jbig2Corner.BottomRight)
                    y -= symbol.Height - 1;

                budget.Charge(Jbig2Budget.PlacementCost + symbol.Pixels);
                region.Combine(symbol, x, y, Combination);

                if (!Transposed && Corner is Jbig2Corner.TopLeft or Jbig2Corner.BottomLeft)
                    currentS += symbol.Width - 1;
                else if (Transposed && Corner is Jbig2Corner.TopLeft or Jbig2Corner.TopRight)
                    currentS += symbol.Height - 1;

                placed++;
            }
        }
    }

    private long DeltaT() => IsHuffman ? Tables.DeltaT.DecodeValue(Reader) : Arithmetic.DecodeValue(Contexts.DeltaT);

    /// <summary>The symbol as this instance corrects it: 6.4.11.</summary>
    private Jbig2Bitmap Refined(Jbig2Bitmap symbol, Jbig2Budget budget)
    {
        int deltaWidth, deltaHeight, deltaX, deltaY;
        var size = 0;
        var decoder = Arithmetic;
        if (IsHuffman)
        {
            deltaWidth = Tables.RefinementWidth.DecodeValue(Reader);
            deltaHeight = Tables.RefinementHeight.DecodeValue(Reader);
            deltaX = Tables.RefinementX.DecodeValue(Reader);
            deltaY = Tables.RefinementY.DecodeValue(Reader);
            size = Tables.RefinementSize.DecodeValue(Reader);
            Reader.AlignToByte();
            decoder = new Jbig2ArithmeticDecoder(Reader.Data, Reader.Position, Reader.End);
        }
        else
        {
            deltaWidth = Arithmetic.DecodeValue(Contexts.RefinementWidth);
            deltaHeight = Arithmetic.DecodeValue(Contexts.RefinementHeight);
            deltaX = Arithmetic.DecodeValue(Contexts.RefinementX);
            deltaY = Arithmetic.DecodeValue(Contexts.RefinementY);
        }

        var refined = budget.NewBitmap((long)symbol.Width + deltaWidth, (long)symbol.Height + deltaHeight);
        Jbig2RefinementRegion.Decode(decoder, Contexts.Refinement, refined, RefinementTemplate, symbol,
            Offset((deltaWidth >> 1) + (long)deltaX), Offset((deltaHeight >> 1) + (long)deltaY), false, RefinementAdaptive);
        if (IsHuffman)
            Reader.Skip(size);
        return refined;

        // An offset past any bitmap's size puts the whole reference outside the symbol, and
        // clamped this far it does that without the reference's coordinates leaving an int.
        static int Offset(long offset) => (int)Math.Clamp(offset, -(1L << 30), 1L << 30);
    }
}
