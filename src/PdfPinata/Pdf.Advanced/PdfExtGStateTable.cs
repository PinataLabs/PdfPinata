#region Copyright
//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfPinata.com
// http://sourceforge.net/projects/pdfsharp
//
// Permission is hereby granted, free of charge, to any person obtaining a
// copy of this software and associated documentation files (the "Software"),
// to deal in the Software without restriction, including without limitation
// the rights to use, copy, modify, merge, publish, distribute, sublicense,
// and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included
// in all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
// THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.
#endregion

using System.Collections.Generic;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// Contains all used ExtGState objects of a document.
/// </summary>
public sealed class PdfExtGStateTable : PdfResourceTable
{
    /// <summary>
    /// Initializes a new instance of this class, which is a singleton for each document.
    /// </summary>
    public PdfExtGStateTable(PdfDocument document)
        : base(document)
    { }


    /// <summary>
    /// Gets a PdfExtGState with the key 'CA' set to the specified alpha value. With
    /// <paramref name="overprint"/> it makes strokes overprint and fills not; without, it leaves
    /// overprint as it is.
    /// </summary>
    public PdfExtGState GetExtGStateStroke(double alpha, bool overprint) =>
        GetStroke(alpha, overprint ? true : null);

    /// <summary>
    /// Gets the state that strokes at an alpha, with overprint for strokes switched on or off, or
    /// left as it is where <paramref name="overprint"/> is null. Switching it either way switches
    /// it off for fills, because /OP sets both where there is no /op (ISO 32000-1 Table 58).
    /// </summary>
    internal PdfExtGState GetStroke(double alpha, bool? overprint)
    {
        var key = PdfExtGState.MakeKey(alpha, overprint);
        if (!_strokeAlphaValues.TryGetValue(key, out var extGState))
        {
            extGState = new PdfExtGState(Owner) { StrokeAlpha = alpha };
            if (overprint is { } strokes)
            {
                extGState.StrokeOverprint = strokes;
                extGState.NonStrokeOverprint = false;
                if (strokes)
                    extGState.Elements.SetInteger(PdfExtGState.Keys.OPM, 1);
            }
            _strokeAlphaValues[key] = extGState;
        }
        return extGState;
    }

    /// <summary>
    /// Gets a PdfExtGState with the key 'ca' set to the specified alpha value. With
    /// <paramref name="overprint"/> it makes fills overprint; without, it leaves overprint as it is.
    /// </summary>
    public PdfExtGState GetExtGStateNonStroke(double alpha, bool overprint) =>
        GetNonStroke(alpha, overprint ? true : null);

    /// <summary>
    /// Gets the state that fills at an alpha, with overprint for fills switched on or off, or left
    /// as it is where <paramref name="overprint"/> is null.
    /// </summary>
    internal PdfExtGState GetNonStroke(double alpha, bool? overprint)
    {
        var key = PdfExtGState.MakeKey(alpha, overprint);
        if (!_nonStrokeStates.TryGetValue(key, out var extGState))
        {
            extGState = new PdfExtGState(Owner) { NonStrokeAlpha = alpha };
            if (overprint is { } fills)
            {
                extGState.NonStrokeOverprint = fills;
                if (fills)
                    extGState.Elements.SetInteger(PdfExtGState.Keys.OPM, 1);
            }

            _nonStrokeStates[key] = extGState;
        }
        return extGState;
    }

    /// <summary>
    /// Gets the PdfExtGState that puts overprint back to what a page starts with.
    /// </summary>
    internal PdfExtGState GetExtGStateNoOverprint()
    {
        if (_noOverprint == null)
        {
            _noOverprint = new PdfExtGState(Owner) { StrokeOverprint = false, NonStrokeOverprint = false };
            _noOverprint.Elements.SetInteger(PdfExtGState.Keys.OPM, 0);
        }
        return _noOverprint;
    }

    private PdfExtGState _noOverprint;

    internal PdfExtGState GetExtGStateBlendMode(XBlendMode mode)
    {
        if (!_blendModeStates.TryGetValue(mode, out var extGState))
        {
            extGState = new PdfExtGState(Owner);
            extGState.Elements.SetName(PdfExtGState.Keys.BM, "/" + mode);
            _blendModeStates[mode] = extGState;
        }
        return extGState;
    }

    private readonly Dictionary<XBlendMode, PdfExtGState> _blendModeStates = new();
    private readonly Dictionary<string, PdfExtGState> _strokeAlphaValues = new();
    private readonly Dictionary<string, PdfExtGState> _nonStrokeStates = new();
}
