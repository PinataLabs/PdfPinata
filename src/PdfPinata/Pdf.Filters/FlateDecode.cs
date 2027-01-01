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

using System;
using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Implements the FlateDecode filter. <see cref="ZlibCodec"/> does the
/// compression, and what a damaged stream gives is decided here.
/// </summary>
public class FlateDecode : Filter
{
    // Reference: 3.3.3  LZWDecode and FlateDecode Filters / Page 71

    /// <summary>
    /// Encodes the specified data.
    /// </summary>
    public override byte[] Encode(byte[] data)
    {
        return Encode(data, PdfFlateEncodeMode.Default);
    }

    /// <summary>
    /// Encodes the specified data.
    /// </summary>
    #pragma warning disable CA1822 // Public API: making it static would break every caller that reaches it through an instance.
    public byte[] Encode(byte[] data, PdfFlateEncodeMode mode)
    {
        return ZlibCodec.Deflate(data, mode);
    }
    #pragma warning restore CA1822

    /// <summary>
    /// Decodes the specified data.
    /// </summary>
    public override byte[] Decode(byte[] data, FilterParms parms)
    {
        if (data.Length == 0) return data;

        var msOutput = new MemoryStream();

        var limit = parms?.Limit;
        var cap = limit?.MaximumLength ?? long.MaxValue;
        using var inflater = new ZlibCodec(data);
        int cbRead;
        var abResult = new byte[32768];
        var inputWasCut = limit is { Truncated: true };
        try
        {
            do
            {
                var want = (int)Math.Min(abResult.Length, cap - msOutput.Length);
                if (want == 0)
                {
                    // At the cap: one more byte read says whether the stream really ended here.
                    if (limit != null && inflater.Read(abResult, 1) > 0)
                        limit.Truncated = true;
                    break;
                }

                cbRead = inflater.Read(abResult, want);
                if (cbRead > 0)
                    msOutput.Write(abResult, 0, cbRead);
            }
            while (cbRead > 0);
        }
        catch (InvalidDataException) when (inputWasCut || limit is { TolerateDamage: true })
        {
            // An earlier filter of the chain was stopped at the cap, so this one was given the start
            // of its stream and ran out, and the limit already says the content was cut. Or the
            // caller tolerates damage, such as a checksum missing or wrong after every byte has
            // inflated. Either way what inflated is the start of the content, and the read that
            // threw had inflated some of it.
            var recovered = inflater.Recover(abResult, (int)Math.Min(abResult.Length, cap - msOutput.Length));
            msOutput.Write(abResult, 0, recovered);
            if (!inputWasCut)
            {
                if (msOutput.Length == 0)
                    throw;
                limit.Damaged = true;
            }
        }

        msOutput.Flush();
        if (limit != null)
            limit.Produced += msOutput.Length;
        if (msOutput.Length < 0)
            return null;

        // No parameters at all is not an error: it is what DecodeToString passes, and it says
        // the same thing as parameters with no predictor in them.
        return parms?.DecodeParms != null
            ? StreamDecoder.Decode(msOutput.ToArray(), parms.DecodeParms, limit)
            : msOutput.ToArray();
    }
}
