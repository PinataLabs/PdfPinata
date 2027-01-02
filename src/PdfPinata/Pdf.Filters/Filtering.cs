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
using System.Diagnostics;
using System.Linq;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Applies standard filters to streams.
/// </summary>
public static class Filtering
{
    /// <summary>
    /// Gets the filter specified by the case sensitive name.
    /// </summary>
    public static Filter GetFilter(string filterName)
    {
        ArgumentNullException.ThrowIfNull(filterName);

        filterName = PdfName.WithoutSolidus(filterName);

        // Some tools use abbreviations
        return filterName switch
        {
            "ASCIIHexDecode" or "AHx" => ASCIIHexDecode,
            "ASCII85Decode" or "A85" => ASCII85Decode,
            "LZWDecode" or "LZW" => LzwDecode,
            "FlateDecode" or "Fl" => FlateDecode,
            "RunLengthDecode" or "RL" => RunLengthDecode,
            "CCITTFaxDecode" or "CCF" => CcittFaxDecode,
            "JBIG2Decode" => Jbig2Decode,
            _ when IsRecognisedButNotImplemented(filterName) => NotImplementedFilter(filterName),
            _ => throw new NotImplementedException("Unknown filter: " + filterName)
        };
    }

    /// <summary>
    /// Whether the name is one of the standard filters this library knows of but cannot apply.
    /// <c>DCT</c> is the abbreviation ISO 32000-1 Table 94 gives for inline images, and names the
    /// same filter as its full name does.
    /// </summary>
    private static bool IsRecognisedButNotImplemented(string filterName) =>
        filterName is "DCTDecode" or "DCT" or "JPXDecode" or "Crypt";

    /// <summary>
    /// What a recognised but unimplemented filter is looked up as: nothing, with a note in the
    /// debug output.
    /// </summary>
    private static Filter NotImplementedFilter(string filterName)
    {
        Debug.WriteLine("Filter not implemented: " + filterName);
        return null;
    }

    // The singletons are made by the type initializer, which the runtime runs once, rather than on
    // first use with ??=, which two threads asking at once could each run - handing out two
    // instances of what is promised to be one.

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    // ReSharper disable InconsistentNaming
    public static AsciiHexDecode ASCIIHexDecode { get; } = new(); // ReSharper restore InconsistentNaming

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    public static Ascii85Decode ASCII85Decode { get; } = new();

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    public static LzwDecode LzwDecode { get; } = new();

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    public static FlateDecode FlateDecode { get; } = new();

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    public static RunLengthDecode RunLengthDecode { get; } = new();

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    public static CcittFaxDecode CcittFaxDecode { get; } = new();

    /// <summary>
    /// Gets the filter singleton.
    /// </summary>
    public static Jbig2Decode Jbig2Decode { get; } = new();

    /// <summary>
    /// Encodes the data with the specified filter.
    /// </summary>
    public static byte[] Encode(byte[] data, string filterName)
    {
        var filter = GetFilter(filterName);
        return filter?.Encode(data);
    }

    /// <summary>
    /// Encodes a raw string with the specified filter.
    /// </summary>
    public static byte[] Encode(string rawString, string filterName)
    {
        var filter = GetFilter(filterName);
        return filter?.Encode(rawString);
    }

    /// <summary>
    /// Decodes the data with the specified filter.
    /// </summary>
    public static byte[] Decode(byte[] data, string filterName, FilterParms parms)
    {
        var filter = GetFilter(filterName);
        return filter?.Decode(data, parms);
    }

    /// <summary>
    /// Decodes the data with the specified filter.
    /// </summary>
    public static byte[] Decode(byte[] data, string filterName)
    {
        var filter = GetFilter(filterName);
        return filter?.Decode(data, (PdfDictionary)null);
    }

    /// <summary>
    /// Decodes the data with the filter or chain of filters a stream's <c>/Filter</c> entry names,
    /// given its <c>/DecodeParms</c> entry; or null when a filter is not one this library applies,
    /// or the parameters cannot be told apart by filter.
    /// </summary>
    public static byte[] Decode(byte[] data, PdfItem filterItem, PdfItem decodeParms) =>
        Decode(data, filterItem, decodeParms, null);

    /// <summary>
    /// Decodes the data as <see cref="Decode(byte[], PdfItem, PdfItem)"/> does, with no filter
    /// producing more than <paramref name="limit"/> allows. Where one is cut off,
    /// <see cref="DecodeLimit.Truncated"/> says so and the result is the start of what the stream
    /// holds. The cap applies to each filter of a chain in turn, not to the chain's total, and so a chain
    /// never returns more than it.
    /// </summary>
    public static byte[] Decode(byte[] data, PdfItem filterItem, PdfItem decodeParms, DecodeLimit limit)
    {
        if (PdfItemValues.IsNull(filterItem))
            return null;

        // Either entry, and any element of either, may be an indirect object, and a filter with
        // default parameters has null in its place in a parameter array (ISO 32000-1 Table 5).
        var names = NamesOf(filterItem);
        var parameters = ParametersForEach(names.Length, Direct(decodeParms));
        if (parameters == null)
            return null;

        for (var idx = 0; idx < names.Length && data != null; idx++)
        {
            data = names[idx] != null && parameters[idx] is var parms and (null or PdfDictionary)
                ? CapTo(GetFilter(names[idx])?.Decode(data, parms as PdfDictionary, limit), limit)
                : null;
        }
        return data;
    }

    /// <summary>
    /// The name of each filter a stream's <c>/Filter</c> entry holds, in the order they are undone,
    /// whether it holds one name or an array of them, and with every reference followed. Null stands
    /// in for an element that is not a name, and there are none where there is no entry.
    /// </summary>
    internal static string[] NamesOf(PdfItem filterItem)
    {
        if (PdfItemValues.IsNull(filterItem))
            return [];

        return PdfReference.Dereference(filterItem) is PdfArray filters
            ? [.. filters.Elements.Select(NameOf)]
            : [NameOf(filterItem)];

        static string NameOf(PdfItem item) => PdfItemValues.TryGetName(item, out var name) ? name : null;
    }

    /// <summary>
    /// The parameters of each of <paramref name="count"/> filters in turn, null for one taking its
    /// defaults; or null when which parameters belong to which filter cannot be told.
    /// </summary>
    /// <remarks>
    /// ISO 32000-1 Table 5 asks for the shape of <c>/Filter</c> - a dictionary for a single filter,
    /// an array as long as the chain for a chain. A file in another shape is read only where there
    /// is still one way to read it: a lone filter's parameters wrapped in an array of one, a chain
    /// of one given its dictionary bare, and parameters of any count that are all null. Anything
    /// else would be a guess about which filter a dictionary was meant for, and a wrong guess
    /// decodes to the wrong bytes with nothing to say so.
    /// </remarks>
    internal static PdfItem[] ParametersForEach(int count, PdfItem decodeParms)
    {
        if (decodeParms is null)
            return new PdfItem[count];

        if (decodeParms is not PdfArray array)
            return count == 1 ? [decodeParms] : null;

        var each = new PdfItem[array.Elements.Count];
        for (var idx = 0; idx < each.Length; idx++)
            each[idx] = Direct(array.Elements[idx]);

        if (each.Length == count)
            return each;

        return Array.TrueForAll(each, parms => parms is null) ? new PdfItem[count] : null;
    }

    /// <summary>
    /// What a filter returned, cut to the limit. A filter reads the limit itself so that it need not
    /// build what it would throw away; this is for one that does not, such as a filter derived
    /// outside this library, so that no filter in a chain hands the next more than the cap.
    /// </summary>
    private static byte[] CapTo(byte[] decoded, DecodeLimit limit)
    {
        if (decoded == null || limit == null || decoded.Length <= limit.MaximumLength)
            return decoded;

        limit.Truncated = true;
        return decoded[..(int)limit.MaximumLength];
    }

    /// <summary>
    /// The object a reference points at, or the item itself; and null for a PDF null.
    /// </summary>
    private static PdfItem Direct(PdfItem item)
    {
        item = PdfReference.Dereference(item);
        return item is PdfNull or PdfNullObject ? null : item;
    }

    /// <summary>
    /// Decodes to a raw string with the specified filter.
    /// </summary>
    public static string DecodeToString(byte[] data, string filterName, FilterParms parms)
    {
        var filter = GetFilter(filterName);
        return filter?.DecodeToString(data, parms);
    }

    /// <summary>
    /// Decodes to a raw string with the specified filter.
    /// </summary>
    public static string DecodeToString(byte[] data, string filterName)
    {
        var filter = GetFilter(filterName);
        return filter?.DecodeToString(data, null);
    }
}
