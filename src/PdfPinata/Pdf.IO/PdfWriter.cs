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
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.IO;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Security;
using PdfPinata.Pdf.Internal;
using PdfPinata.Pdf.Rendering;

namespace PdfPinata.Pdf.IO;

/// <summary>
/// Represents a writer for generation of PDF streams.
/// </summary>
internal class PdfWriter
{
    public PdfWriter(Stream pdfStream, PdfStandardSecurityHandler securityHandler)
    {
        _stream = pdfStream;
        SecurityHandler = securityHandler;
    }

    public void Close(bool closeUnderlyingStream)
    {
        if (_stream != null && closeUnderlyingStream)
            _stream.Dispose();
        _stream = null;
    }

    public void Close()
    {
        Close(true);
    }

    /// <summary>
    /// Gets the byte of the stream the file's offsets count from, which is 0 unless a
    /// revision is appended to a file whose own offsets count from a later one.
    /// </summary>
    internal long Origin { get; init; }

    /// <summary>
    /// Gets where the next byte goes, as an offset to be written in the file.
    /// </summary>
    public long Position => _stream.Position - Origin;

    /// <summary>
    /// Gets or sets the kind of layout.
    /// </summary>
    public PdfWriterLayout Layout { get; set; }

    public PdfWriterOptions Options { get; set; }

    // -----------------------------------------------------------

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(bool value)
    {
        WriteSeparator();
        // Lowercase, because ISO 32000-1 7.3.2 spells the two boolean keywords that way and a
        // reader looking for them finds nothing else. This wrote bool.TrueString - "True" - and
        // got away with it because its only caller is PdfBooleanObject, which nothing in this
        // library creates: an indirect boolean was the one value written as a token no PDF
        // defines. The PdfBoolean overload below always had it right.
        WriteRaw(value ? "true" : "false");
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfBoolean value)
    {
        WriteSeparator();
        WriteRaw(value.Value ? "true" : "false");
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(int value)
    {
        WriteSeparator();
        WriteRaw(value.ToString(CultureInfo.InvariantCulture));
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(long value)
    {
        WriteSeparator();
        WriteRaw(value.ToString(CultureInfo.InvariantCulture));
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(uint value)
    {
        WriteSeparator();
        WriteRaw(value.ToString(CultureInfo.InvariantCulture));
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfInteger value)
    {
        WriteSeparator();
        _lastCat = CharCat.Character;
        WriteRaw(value.Value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfLong value)
    {
        WriteSeparator();
        _lastCat = CharCat.Character;
        WriteRaw(value.Value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfUInteger value)
    {
        WriteSeparator();
        _lastCat = CharCat.Character;
        WriteRaw(value.Value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(double value)
    {
        WriteSeparator();
        WriteRaw(Finite(value).ToString(Config.SignificantFigures7, CultureInfo.InvariantCulture));
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Holds a real to what a PDF file can say. Infinity and NaN have no spelling in PDF, and a
    /// file that names one cannot be read back, so an infinite value is written as the largest
    /// real ISO 32000-1 Annex C allows and NaN as 0. A finite value is written as it is. Clamped here rather than refused where
    /// <see cref="PdfRealObject.Value"/> is set, because that setter is public and has always
    /// taken any double, and the one place every real passes on its way out is this.
    /// </summary>
    private static double Finite(double value) =>
        double.IsNaN(value) ? 0 : double.IsInfinity(value) ? (value > 0 ? float.MaxValue : -float.MaxValue) : value;

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfReal value)
    {
        WriteSeparator();
        WriteRaw(Finite(value.Value).ToString(Config.SignificantFigures7, CultureInfo.InvariantCulture));
        _lastCat = CharCat.Character;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfString value)
    {
        WriteSeparator();
        var encoding = (PdfStringEncoding)(value.Flags & PdfStringFlags.EncodingMask);
        // A string read as UTF-16LE or UTF-8 has its own mark in its bytes, where the writer puts FE FF in front of the rest.
        var unicode = encoding == PdfStringEncoding.Unicode && !PdfString.CarriesItsMark(value.Flags);
        var pdf = (value.Flags & PdfStringFlags.HexLiteral) == 0 ?
            PdfEncoders.ToStringLiteral(value.EncryptionValue, unicode, SecurityHandler) :
            PdfEncoders.ToHexStringLiteral(value.EncryptionValue, unicode, SecurityHandler);
        WriteRaw(pdf);

        _lastCat = CharCat.Delimiter;
    }

    /// <summary>
    /// Writes the specified value to the PDF stream.
    /// </summary>
    public void Write(PdfName value)
    {
        WriteSeparator();
        WriteRaw(PdfEncoders.ToNameLiteral(value.Value));
        _lastCat = CharCat.Character;
    }

    public void Write(PdfLiteral value)
    {
        WriteSeparator();
        WriteRaw(value.Value);
        _lastCat = CharCat.Character;
    }

    public void Write(PdfRectangle rect)
    {
        const string format = Config.SignificantFigures3;
        WriteSeparator();
        WriteRaw(PdfEncoders.Format("[{0:" + format + "} {1:" + format + "} {2:" + format + "} {3:" + format + "}]", rect.X1, rect.Y1, rect.X2, rect.Y2));
        _lastCat = CharCat.Delimiter;
    }

    public void Write(PdfReference iref)
    {
        WriteSeparator();
        WriteRaw(iref.ToString());
        _lastCat = CharCat.Character;
    }

    public void WriteDocString(string text, bool unicode)
    {
        WriteSeparator();
        byte[] bytes;
        if (!unicode)
            bytes = PdfEncoders.DocEncoding.GetBytes(text);
        else
            bytes = PdfEncoders.UnicodeEncoding.GetBytes(text);
        bytes = PdfEncoders.FormatStringLiteral(bytes, unicode, true, false, SecurityHandler);
        Write(bytes);
        _lastCat = CharCat.Delimiter;
    }

    public void WriteDocString(string text)
    {
        WriteSeparator();
        var bytes = PdfEncoders.DocEncoding.GetBytes(text);
        bytes = PdfEncoders.FormatStringLiteral(bytes, false, false, false, SecurityHandler);
        Write(bytes);
        _lastCat = CharCat.Delimiter;
    }

    public void WriteDocStringHex(string text)
    {
        WriteSeparator();
        var bytes = PdfEncoders.DocEncoding.GetBytes(text);
        bytes = PdfEncoders.FormatStringLiteral(bytes, false, false, true, SecurityHandler);
        _stream.Write(bytes, 0, bytes.Length);
        _lastCat = CharCat.Delimiter;
    }

    /// <summary>
    /// Begins a direct or indirect dictionary or array.
    /// </summary>
    public void WriteBeginObject(PdfObject obj)
    {
        // PdfDocument refuses such an object before it opens the destination, through
        // EnsureCanBeWrittenAndReadBack. This is for whatever is written without that check, and is
        // also what ends the writing of an object that contains itself.
        if (_stack.Count > Parser.MaximumNesting)
            throw TooDeepToSave(_stack[0].Object);

        var indirect = obj.IsIndirect;
        if (indirect && !OmitIndirectFraming)
        {
            WriteObjectAddress(obj);
            SecurityHandler?.SetHashKey(obj.ObjectID);
        }
        _stack.Add(new StackItem(obj));
        if (indirect)
            WriteIndirectOpening(obj);
        else
            WriteDirectOpening(obj);
    }

    /// <summary>
    /// Opens an indirect array or dictionary on a line of its own.
    /// </summary>
    private void WriteIndirectOpening(PdfObject obj)
    {
        if (obj is PdfArray)
            WriteRaw("[\n");
        else if (obj is PdfDictionary)
            WriteRaw("<<\n");
        _lastCat = CharCat.NewLine;
    }

    /// <summary>
    /// Opens a direct array or dictionary where it stands.
    /// </summary>
    private void WriteDirectOpening(PdfObject obj)
    {
        if (obj is PdfArray)
        {
            WriteSeparator();
            WriteRaw('[');
            _lastCat = CharCat.Delimiter;
        }
        else if (obj is PdfDictionary)
        {
            NewLine();
            WriteSeparator();
            WriteRaw("<<\n");
            _lastCat = CharCat.NewLine;
        }
    }

    /// <summary>
    /// Ends a direct or indirect dictionary or array.
    /// </summary>
    public void WriteEndObject()
    {
        var count = _stack.Count;
        Debug.Assert(count > 0, "PdfWriter stack underflow.");

        var stackItem = _stack[count - 1];
        _stack.RemoveAt(count - 1);

        var value = stackItem.Object;
        var indirect = value.IsIndirect;
        if (value is PdfArray)
            WriteArrayClosing(indirect);
        else if (value is PdfDictionary)
            WriteDictionaryClosing(indirect, stackItem.HasStream);

        if (indirect && !OmitIndirectFraming)
        {
            NewLine();
            WriteRaw("endobj\n");
        }
    }

    /// <summary>
    /// Closes an array, on a line of its own when it is indirect.
    /// </summary>
    private void WriteArrayClosing(bool indirect)
    {
        if (indirect)
        {
            WriteRaw("\n]\n");
            _lastCat = CharCat.NewLine;
        }
        else
        {
            WriteRaw("]");
            _lastCat = CharCat.Delimiter;
        }
    }

    /// <summary>
    /// Closes a dictionary - unless it is an indirect one with a stream, which closed its
    /// dictionary before the stream was written.
    /// </summary>
    private void WriteDictionaryClosing(bool indirect, bool hasStream)
    {
        if (indirect)
        {
            if (!hasStream)
                WriteRaw(_lastCat == CharCat.NewLine ? ">>\n" : " >>\n");
            return;
        }

        Debug.Assert(!hasStream, "Direct object with stream??");
        WriteSeparator();
        WriteRaw(">>\n");
        _lastCat = CharCat.NewLine;
    }

    /// <summary>
    /// Gets or sets a value indicating that an indirect object is written without the
    /// "<c>N G obj</c>" and "<c>endobj</c>" that normally frame it — its body alone, and nothing
    /// saying whose body it is.
    /// <para>
    /// That is what an object stream holds: the bodies run together and a table at the front says
    /// where each one starts, so the framing would be worse than redundant. It is the only reason
    /// this exists, and a writer in this mode must not be used for anything else, because the
    /// result is not a PDF file.
    /// </para>
    /// <para>
    /// The address is not all that is skipped. <see cref="WriteBeginObject"/> also sets the
    /// encryption hash key from the object's ID, and inside an object stream it must not: strings
    /// there are covered by the encryption of the containing stream and are not encrypted again.
    /// A writer built for this is given no security handler at all, so this is belt and braces.
    /// </para>
    /// </summary>
    internal bool OmitIndirectFraming { get; set; }

    /// <summary>
    /// Writes the stream of the specified dictionary.
    /// </summary>
    public void WriteStream(PdfDictionary value, bool omitStream)
    {
        var stackItem = _stack[^1];
        Debug.Assert(stackItem.Object is PdfDictionary);
        Debug.Assert(stackItem.Object.IsIndirect);
        stackItem.HasStream = true;

        WriteRaw(_lastCat == CharCat.NewLine ? ">>\nstream\n" : " >>\nstream\n");

        if (omitStream)
        {
            WriteRaw("  «...stream content omitted...»\n");  // useful for debugging only
        }
        else
        {
            if (WriteStreamData(value))
            {
                // Unconditionally, even when the data already ends with one. /Length counts the
                // data and nothing else, and ISO 32000-1 7.3.8.1 puts this end-of-line marker
                // *after* those bytes, outside the count — so a validator finds the data by taking
                // Length bytes and expects a separator before "endstream". Written only when the
                // data did not end with a newline, the data's own last byte has to serve as that
                // separator, and the file then declares one byte more than it appears to hold.
                // veraPDF fails it under PDF/A-1 6.1.7 and PDF/A-2/3 6.1.7.1; the XMP packet, which
                // ends with a newline by construction, was the case that showed it up.
                WriteRaw('\n');
            }
        }
        WriteRaw("endstream\n");
    }

    /// <summary>
    /// Writes the data of a stream, and answers whether there was any.
    /// </summary>
    /// <remarks>
    /// Data a document opened with <see cref="PdfDocumentOpenMode.Lazy"/> has left in its file
    /// goes from that file to the output a chunk at a time, as it is: under the filters it has,
    /// and without the stream ever holding it. Only encrypting it needs it in memory, and then
    /// for as long as it takes to write.
    /// </remarks>
    private bool WriteStreamData(PdfDictionary dict)
    {
        var stream = dict.Stream;
        if (stream.LongLength == 0)
            return false;

        if (stream.Unread is { } unread)
        {
            if (SecurityHandler == null)
                unread.CopyTo(_stream);
            else
                Write(SecurityHandler.EncryptStreamBytes(dict, unread.Read()));
            return true;
        }

        var bytes = stream.Value;
        if (SecurityHandler != null)
            bytes = SecurityHandler.EncryptStreamBytes(dict, (byte[])bytes.Clone());
        Write(bytes);
        return true;
    }

    public void WriteRaw(string rawString)
    {
        if (string.IsNullOrEmpty(rawString))
            return;

        var bytes = PdfEncoders.RawEncoding.GetBytes(rawString);
        _stream.Write(bytes, 0, bytes.Length);
        _lastCat = GetCategory((char)bytes[^1]);
    }

    public void WriteRaw(char ch)
    {
        Debug.Assert(ch < 256, "Raw character greater than 255 detected.");

        _stream.WriteByte((byte)ch);
        _lastCat = GetCategory(ch);
    }

    public void Write(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
            return;

        _stream.Write(bytes, 0, bytes.Length);
        _lastCat = GetCategory((char)bytes[^1]);
    }

    private void WriteObjectAddress(PdfObject value)
    {
        WriteRaw($"{value.ObjectID.ObjectNumber} {value.ObjectID.GenerationNumber} obj\n");
    }

    public void WriteFileHeader(PdfDocument document)
    {
        var header = new StringBuilder("%PDF-");
        var version = document._version;
        header.Append((version / 10).ToString(CultureInfo.InvariantCulture) + "." +
                      (version % 10).ToString(CultureInfo.InvariantCulture) + "\n%\xD3\xF4\xCC\xE1" + "\n");
        WriteRaw(header.ToString());
    }

    public void WriteEof(long startxref)
    {
        WriteRaw("startxref\n");
        WriteRaw(startxref.ToString(CultureInfo.InvariantCulture));
        WriteRaw("\n%%EOF\n");
    }

    private void WriteSeparator()
    {
        switch (_lastCat)
        {
            case CharCat.NewLine:
            case CharCat.Delimiter:
                break;

            case CharCat.Character:
                _stream.WriteByte((byte)' ');
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    public void NewLine()
    {
        if (_lastCat != CharCat.NewLine)
            WriteRaw('\n');
    }

    private static CharCat GetCategory(char ch)
    {
        if (Lexer.IsDelimiter(ch))
            return CharCat.Delimiter;
        return ch == Chars.LF ? CharCat.NewLine : CharCat.Character;
    }

    private enum CharCat
    {
        NewLine,
        Character,
        Delimiter
    }
    private CharCat _lastCat;

    /// <summary>
    /// Gets the underlying stream.
    /// </summary>
    internal Stream Stream => _stream;

    private Stream _stream;

    internal PdfStandardSecurityHandler SecurityHandler { get; set; }

    /// <summary>
    /// Writes an item as it is in a document that is otherwise encrypted: a signature value, which
    /// ISO 32000-1 7.6.2 leaves in plain because it is computed over the file's bytes. The security
    /// handler is put back however the write ends, so nothing written after it goes out in plain.
    /// </summary>
    internal void WriteUnencrypted(PdfItem item)
    {
        var securityHandler = SecurityHandler;
        SecurityHandler = null;
        try
        {
            item.WriteObject(this);
        }
        finally
        {
            SecurityHandler = securityHandler;
        }
    }

    /// <summary>
    /// Refuses <paramref name="obj"/> if it holds more arrays and dictionaries one inside the next
    /// than <see cref="Parser.MaximumNesting"/>, so that a file it was written to could not be read
    /// back, or holds one that is inside itself, so that writing it would never end.
    /// </summary>
    /// <remarks>
    /// Walked with a stack of its own rather than by recursion, because the object it is asked
    /// about may be nested deeply enough to overflow the thread's. An indirect object held inside is
    /// written as a reference, and is asked about on its own. A direct object held by several others
    /// is walked once: how many levels lie below it is remembered, and is what it adds wherever else
    /// it is met.
    /// </remarks>
    internal static void EnsureCanBeWrittenAndReadBack(PdfObject obj)
    {
        if (obj is not (PdfArray or PdfDictionary))
            return;

        // What is known of each container met: -1 while it is open, so that meeting it again is a
        // cycle, and once it is closed how many levels lie below it.
        var below = new Dictionary<PdfObject, int>(ReferenceIdentity.Instance);
        var open = new Stack<Level>();
        open.Push(Entered(obj));
        while (open.Count != 0)
        {
            var level = open.Peek();
            if (level.Items.MoveNext())
            {
                if (level.Items.Current is not PdfObject { IsIndirect: false } nested
                    || nested is not (PdfArray or PdfDictionary))
                    continue;

                if (!below.TryGetValue(nested, out var levels))
                    open.Push(Entered(nested));
                else if (levels < 0)
                    throw ContainsItself(obj);
                else
                    Reached(level, levels + 1);
            }
            else
            {
                open.Pop();
                below[level.Container] = level.Below;
                if (open.Count != 0)
                    Reached(open.Peek(), level.Below + 1);
            }
        }

        Level Entered(PdfObject container)
        {
            if (open.Count > Parser.MaximumNesting)
                throw TooDeepToSave(obj);

            below[container] = -1;
            return new Level(container);
        }

        void Reached(Level level, int levels)
        {
            if (open.Count - 1 + levels > Parser.MaximumNesting)
                throw TooDeepToSave(obj);

            level.Below = Math.Max(level.Below, levels);
        }
    }

    /// <summary>
    /// A container open in <see cref="EnsureCanBeWrittenAndReadBack"/>: what is left of its items,
    /// and how many levels lie below what has been walked of it.
    /// </summary>
    private sealed class Level(PdfObject container)
    {
        public readonly PdfObject Container = container;

        public readonly IEnumerator<PdfItem> Items = container is PdfArray array
            ? array.Elements.GetEnumerator()
            : ((PdfDictionary)container).Elements.Values.GetEnumerator();

        public int Below;
    }

    /// <summary>
    /// The refusal of a document holding <paramref name="obj"/>, which holds an array or dictionary
    /// that is inside itself.
    /// </summary>
    private static InvalidOperationException ContainsItself(PdfObject obj)
    {
        return new InvalidOperationException(
            $"The document cannot be saved. {Which(obj)} contains an array or dictionary that is inside itself, "
            + "directly or through others written in place, so writing it would never end.");
    }

    /// <summary>
    /// The refusal of a document holding <paramref name="obj"/>, which has arrays and dictionaries
    /// nested deeper than a document is read with.
    /// </summary>
    internal static InvalidOperationException TooDeepToSave(PdfObject obj)
    {
        return new InvalidOperationException(
            $"The document cannot be saved. {Which(obj)} has arrays and dictionaries nested deeper than the "
            + $"{Parser.MaximumNesting} a document is read with, so the file would not open again.");
    }

    private static string Which(PdfObject obj) => obj.IsIndirect ? $"Object {obj.ObjectNumber}" : "An object";

    private class StackItem
    {
        public StackItem(PdfObject value)
        {
            Object = value;
        }

        public readonly PdfObject Object;
        public bool HasStream;
    }

    private readonly List<StackItem> _stack = [];
}
