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
using System.Globalization;
using System.Diagnostics;
using System.Text;
using System.IO;
using PdfPinata.Internal;
using PdfPinata.Pdf.Internal;
using System.Collections.Generic;
using System.Linq;

namespace PdfPinata.Pdf.IO;

/// <summary>
/// Lexical analyzer for PDF files. Technically a PDF file is a stream of bytes. Some chunks
/// of bytes represent strings in several encodings. The actual encoding depends on the
/// context where the string is used. Therefore the bytes are 'raw encoded' into characters,
/// i.e. a character or token read by the lexer has always character values in the range from
/// 0 to 255.
/// </summary>
public class Lexer
{
    /// <summary>
    /// Initializes a new instance of the Lexer class.
    /// </summary>
    public Lexer(Stream pdfInputStream)
    {
        SourceStream = pdfInputStream;
        PdfStream = pdfInputStream;
        PdfLength = PdfStream.Length;
        _idxChar = 0;
        _readNextRawByte = ReadNextRawByte;
        _scanNextCharFolding = ScanNextCharFolding;
        Position = 0;
    }

    /// <summary>
    /// Gets the stream the lexer was given, whose byte 0 is the first byte of the file.
    /// </summary>
    internal Stream SourceStream { get; }

    /// <summary>
    /// Gets the stream the PDF file is read from, whose byte 0 is where the file's offsets count
    /// from: <see cref="SourceStream"/> itself unless <see cref="CountFrom"/> was called.
    /// </summary>
    internal Stream PdfStream { get; private set; }

    /// <summary>
    /// Gets the byte of <see cref="SourceStream"/> the file's offsets count from, which is 0 for
    /// all but a file with bytes before its header.
    /// </summary>
    internal long Origin { get; private set; }

    /// <summary>
    /// Makes every position from here on, in this lexer and in <see cref="PdfStream"/>, count from
    /// the byte of the file given, as the offsets written in the file do. Nothing that reads an
    /// offset has to add anything to it.
    /// </summary>
    internal void CountFrom(long origin)
    {
        Origin = origin;
        PdfStream = new StreamFromOrigin(SourceStream, origin);
        PdfLength = PdfStream.Length;
        Position = 0;
    }

    /// <summary>
    /// Gets or sets the position within the PDF stream.
    /// </summary>
    public long Position
    {
        get => _idxChar;
        set
        {
            _idxChar = value;
            PdfStream.Position = value;
            // ReadByte return -1 (eof) at the end of the stream.
            _currChar = (char)PdfStream.ReadByte();
            _nextChar = (char)PdfStream.ReadByte();
            _token = new StringBuilder();
        }
    }

    /// <summary>
    /// Reads the next token and returns its type. If the token starts with a digit, the parameter
    /// testReference specifies how to treat it. If it is false, the lexer scans for a single integer.
    /// If it is true, the lexer checks if the digit is the prefix of a reference. If it is a reference,
    /// the token is set to the object ID followed by the generation number separated by a blank
    /// (the 'R' is omitted from the token).
    /// </summary>
    // /// <param name="testReference">Indicates whether to test the next token if it is a reference.</param>
    public Symbol ScanNextToken()
    {
        while (true)
        {
            _token = new StringBuilder();

            var ch = MoveToNonWhiteSpace();
            if (ch != '%')
                return Symbol = ScanTokenStartingWith(ch);

            // Eat comments, the parser doesn't handle them
            ScanComment();
        }
    }

    /// <summary>
    /// Scans the token the character given begins, which is the current one and not white space
    /// or the start of a comment.
    /// </summary>
    private Symbol ScanTokenStartingWith(char ch)
    {
        switch (ch)
        {
            case '/':
                return ScanName();

            case '+':
            case '-':
            case '.':
                return ScanNumber();

            case '(':
                return ScanLiteralString();

            case '[':
                return StepOverDelimiter(Symbol.BeginArray);

            case ']':
                return StepOverDelimiter(Symbol.EndArray);

            case '<':
                return _nextChar == '<'
                    ? StepOverDoubleDelimiter(Symbol.BeginDictionary)
                    : ScanHexadecimalString();

            case '>':
                if (_nextChar == '>')
                    return StepOverDoubleDelimiter(Symbol.EndDictionary);
                ParserDiagnostics.HandleUnexpectedCharacter(_nextChar);
                break;
        }
        if (char.IsDigit(ch))
            return ScanNumber();

        if (char.IsLetter(ch))
            return ScanKeyword();

        if (ch == Chars.EOF)
            return Symbol.Eof;

        ParserDiagnostics.HandleUnexpectedCharacter(ch);
        return Symbol.None;
    }

    /// <summary>Steps over a delimiter that is a token on its own, such as '['.</summary>
    private Symbol StepOverDelimiter(Symbol symbol)
    {
        ScanNextChar(true);
        return symbol;
    }

    /// <summary>Steps over a delimiter two characters long, '&lt;&lt;' or '&gt;&gt;'.</summary>
    private Symbol StepOverDoubleDelimiter(Symbol symbol)
    {
        ScanNextChar(true);
        ScanNextChar(true);
        return symbol;
    }

    /// <summary>
    /// Reads the raw content of a stream.
    /// </summary>
    public byte[] ReadStream(int length)
    {
        var pos = MoveToStartOfStream();
        PdfStream.Position = pos;
        var bytes = new byte[length];
        // A stream whose dictionary declares more bytes than the file holds is read as the bytes
        // that are there. What it is really as long as is then the caller's problem, which it
        // was going to be anyway.
        // Named in full: this namespace has a StreamHelper of its own, in Parser.cs.
        var read = PdfPinata.Internal.StreamHelper.ReadUpTo(PdfStream, bytes, 0, length);
        if (read < length)
            Array.Resize(ref bytes, read);

        // Synchronize idxChar etc.
        Position = pos + read;
        return bytes;
    }

    internal long MoveToStartOfStream()
    {
        long pos;

        // Skip illegal blanks behind �stream�.
        while (_currChar == Chars.SP)
            ScanNextChar(true);

        // Skip new line behind �stream�.
        if (_currChar == Chars.CR)
        {
            if (_nextChar == Chars.LF)
                pos = _idxChar + 2;
            else
                pos = _idxChar + 1;
        }
        else
        {
            pos = _idxChar + 1;
        }
        return pos;
    }

    /// <summary>
    /// Scans the input stream for the specified marker.<br></br>
    /// Returns the bytes from the current position up to the start of the marker or the end of the stream.<br></br>
    /// The position of the input-stream is the byte right after the marker (if found) or the end of the stream.
    /// </summary>
    /// <param name="marker">The marker to scan for</param>
    /// <param name="markerFound">Receives a boolean that indicates whether the marker was found</param>
    /// <returns></returns>
    internal byte[] ScanUntilMarker(byte[] marker, out bool markerFound)
    {
        var result = new List<byte>();
        while (true)
        {
            AppendUntil(marker[0], result);
            var matched = MatchMarker(marker);
            markerFound = matched == marker.Length;
            if (markerFound || _currChar == Chars.EOF)
                break;

            // only part of the marker was found, add to result and continue
            result.AddRange(marker.Take(matched));
        }

        return [..result];
    }

    /// <summary>
    /// Adds bytes to <paramref name="result"/> up to the next <paramref name="stop"/> byte or the
    /// end of the stream.
    /// </summary>
    private void AppendUntil(byte stop, List<byte> result)
    {
        while (_currChar != Chars.EOF && _currChar != stop)
        {
            result.Add((byte)_currChar);
            ScanNextChar(false);
        }
    }

    /// <summary>
    /// Reads past as much of the marker as the stream holds from here, and answers how many of
    /// its bytes matched.
    /// </summary>
    private int MatchMarker(byte[] marker)
    {
        var markerIndex = 0;
        while (_currChar != Chars.EOF && markerIndex < marker.Length && _currChar == marker[markerIndex])
        {
            markerIndex++;
            ScanNextChar(false);
        }
        return markerIndex;
    }

    /// <summary>
    /// Reads a string in raw encoding.
    /// </summary>
    public string ReadRawString(long position, int length)
    {
        PdfStream.Position = position;
        var bytes = new byte[length];
        PdfPinata.Internal.StreamHelper.ReadUpTo(PdfStream, bytes, 0, length);
        return PdfEncoders.RawEncoding.GetString(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Gets the position of the last occurrence of the marker given, or -1 when the file does not
    /// contain it. The marker is matched against the raw bytes, one character to one byte, the way
    /// the rest of the lexer reads them.
    /// </summary>
    /// <remarks>
    /// The file is read backwards a chunk at a time and no part of it is ever turned into a string,
    /// so looking for a marker costs one fixed buffer however long the file is. Reading the whole
    /// file in to search it - which is what this replaced - cannot work at all beyond 1,073,741,791
    /// bytes, because that is as long as a <see cref="string" /> gets.
    /// </remarks>
    internal long FindLastMarker(string marker)
    {
        Debug.Assert(marker.Length is > 0 and < BackwardScanChunkSize);

        var pattern = new byte[marker.Length];
        for (var i = 0; i < marker.Length; i++)
            pattern[i] = (byte)marker[i];

        // A marker straddling a chunk boundary is in neither chunk, so each chunk reaches the
        // length of the marker less one byte into the chunk already searched.
        var overlap = pattern.Length - 1;
        var buffer = new byte[BackwardScanChunkSize + overlap];
        var end = PdfLength;

        while (end > 0)
        {
            var start = Math.Max(0, end - BackwardScanChunkSize);
            var count = (int)(Math.Min(end + overlap, PdfLength) - start);

            PdfStream.Position = start;
            var read = PdfPinata.Internal.StreamHelper.ReadUpTo(PdfStream, buffer, 0, count);

            var idx = buffer.AsSpan(0, read).LastIndexOf(pattern.AsSpan());
            if (idx >= 0)
                return start + idx;

            end = start;
        }

        return -1;
    }

    /// <summary>
    /// Gets the position of the first occurrence of the marker at or after <paramref name="from"/>,
    /// or -1 when the rest of the file does not contain it. The file is read a chunk at a time, as
    /// <see cref="FindLastMarker"/> reads it, and the lexer is left wherever the search ended: the
    /// caller sets <see cref="Position"/> before scanning on.
    /// </summary>
    internal long FindMarker(string marker, long from)
    {
        Debug.Assert(marker.Length is > 0 and < BackwardScanChunkSize);

        var pattern = PdfEncoders.RawEncoding.GetBytes(marker);
        var overlap = pattern.Length - 1;
        var buffer = new byte[BackwardScanChunkSize + overlap];

        // What is kept from one chunk to the next is the end of it a marker could have begun in.
        var kept = 0;
        var start = from;
        PdfStream.Position = from;
        while (true)
        {
            var read = PdfPinata.Internal.StreamHelper.ReadUpTo(PdfStream, buffer, kept, buffer.Length - kept);
            var filled = kept + read;
            var idx = buffer.AsSpan(0, filled).IndexOf(pattern.AsSpan());
            if (idx >= 0)
                return start + idx;
            if (read == 0)
                return -1;

            kept = Math.Min(overlap, filled);
            buffer.AsSpan(filled - kept, kept).CopyTo(buffer);
            start += filled - kept;
        }
    }

    /// <summary>
    /// Gets the position of the first byte at or after <paramref name="from"/> that is not white
    /// space, or the length of the file when only white space follows. Read a small chunk at a
    /// time, however much white space there is, and the lexer is left wherever the search ended.
    /// </summary>
    internal long SkipWhiteSpace(long from)
    {
        var buffer = new byte[64];
        PdfStream.Position = from;
        for (var start = from; ; )
        {
            var read = PdfPinata.Internal.StreamHelper.ReadUpTo(PdfStream, buffer, 0, buffer.Length);
            for (var index = 0; index < read; index++)
            {
                if (!IsWhiteSpace((char)buffer[index]))
                    return start + index;
            }
            if (read == 0)
                return start;
            start += read;
        }
    }

    /// <summary>
    /// Scans a comment line.
    /// </summary>
    public Symbol ScanComment()
    {
        Debug.Assert(_currChar == Chars.Percent);

        _token = new StringBuilder();
        while (true)
        {
            var ch = AppendAndScanNextChar();
            if (ch is Chars.LF or Chars.EOF)
                break;
        }
        // The end-of-file marker is reported as such to a caller scanning comments itself.
        // ScanNextToken discards every comment, this one included: a file that has been
        // updated incrementally carries one %%EOF per revision, so the body ends only where
        // the stream does.
        if (_token.ToString().StartsWith("%%EOF", StringComparison.Ordinal))
            return Symbol = Symbol.Eof;
        return Symbol = Symbol.Comment;
    }

    /// <summary>
    /// Scans a name.
    /// </summary>
    public Symbol ScanName()
    {
        Debug.Assert(_currChar == Chars.Slash);

        _token = new StringBuilder();
        while (true)
        {
            var ch = AppendAndScanNextChar();
            if (IsWhiteSpace(ch) || IsDelimiter(ch) || ch == Chars.EOF)
                return Symbol = Symbol.Name;

            // #hh is the byte hh (ISO 32000-1 7.3.5). A '#' followed by anything else - one hex
            // digit, none, or the end of the file - is not an escape, and is kept as the
            // character it is rather than refused, as readers do.
            if (ch != '#' || !IsHexChar(_nextChar))
                continue;

            ScanNextChar(true);
            if (!IsHexChar(_nextChar))
            {
                // Only one digit: the '#' stands for itself and the digit is scanned next.
                _token.Append('#');
                continue;
            }
            var high = _currChar;
            ScanNextChar(true);
            _currChar = (char)(CharacterScanning.HexValue(high) << 4 | CharacterScanning.HexValue(_currChar));
        }
    }

    /// <summary>
    /// Scans a number.
    /// </summary>
    public Symbol ScanNumber()
    {
        // I found a PDF file created with Acrobat 7 with this entry
        //   /Checksum 2996984786
        // What is this? It is neither an integer nor a real.
        // I introduced an UInteger...
        _token = new StringBuilder();
        var ch = _currChar;
        if (ch is '+' or '-')
        {
            _token.Append(ch);
            ch = ScanNextChar(true);
        }

        if (AppendDigitsAndPeriod(ch))
            return Symbol.Real;
        // An integer too large for a long - a stray run of digits in a /Rect, or in the garbage
        // after a stream - is read as a real, as pdf.js and MuPDF read it. Never an exception.
        if (!long.TryParse(_token.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
            return Symbol.Real;
        if (l is >= int.MinValue and <= int.MaxValue)
            return Symbol.Integer;
        return Symbol.Long;
    }

    /// <summary>
    /// Appends the digits of a number and at most one period, starting with <paramref name="ch"/>,
    /// and says whether a period was among them.
    /// </summary>
    private bool AppendDigitsAndPeriod(char ch)
    {
        var period = false;
        while (true)
        {
            if (ch == '.')
            {
                if (period)
                    ParserDiagnostics.ThrowParserException("More than one period in number.");

                period = true;
            }
            else if (!char.IsDigit(ch))
            {
                return period;
            }

            _token.Append(ch);
            ch = ScanNextChar(true);
        }
    }

    /// <summary>Scans a number, which may turn out to be the first part of an indirect reference.</summary>
    public Symbol ScanNumberOrReference()
    {
        var result = ScanNumber();
        return result;
    }

    /// <summary>
    /// Scans a keyword.
    /// </summary>
    public Symbol ScanKeyword()
    {
        _token = new StringBuilder();
        var ch = _currChar;
        // Scan token
        while (true)
        {
            if (char.IsLetter(ch))
                _token.Append(ch);
            else
                break;
            ch = ScanNextChar(false);
        }

        // Check known tokens.
        return Symbol = _token.ToString() switch
        {
            "obj" => Symbol.Obj,
            "endobj" => Symbol.EndObj,
            "null" => Symbol.Null,
            "true" or "false" => Symbol.Boolean,
            "R" => Symbol.R,
            "stream" => Symbol.BeginStream,
            "endstream" => Symbol.EndStream,
            "xref" => Symbol.XRef,
            "trailer" => Symbol.Trailer,
            "startxref" => Symbol.StartXRef,
            // Anything else is treated as a keyword. Samples are f or n in iref.
            _ => Symbol.Keyword
        };
    }

    /// <summary>
    /// Scans a literal string, contained between "(" and ")".
    /// </summary>
    public Symbol ScanLiteralString()
    {
        // Reference: 3.2.3  String Objects / Page 53
        // Reference: TABLE 3.32  String Types / Page 157

        Debug.Assert(_currChar == Chars.ParenLeft);
        _token = new StringBuilder();

        // Phase 1: deal with escape characters.
        ScanLiteralStringBytes();

        // Phase 2: deal with UTF-16 if necessary.
        return Symbol = DecodeLiteralString();
    }

    /// <summary>
    /// Reads the bytes of a literal string into the token, resolving its escapes, up to and past the
    /// parenthesis that closes it or to the end of the file.
    /// </summary>
    private void ScanLiteralStringBytes()
    {
        var parenLevel = 0;
        var ch = ScanNextChar(false);
        while (ch != Chars.EOF)
        {
            switch (ch)
            {
                case '(':
                    parenLevel++;
                    break;

                case ')':
                    if (parenLevel == 0)
                    {
                        ScanNextChar(false);
                        return;
                    }
                    parenLevel--;
                    break;

                case '\\':
                    // A backslash before an end of line continues the string onto the next line,
                    // and neither of them is part of it; ch is then what follows the line ending.
                    if (!TryReadEscapedChar(out ch))
                        continue;
                    break;
            }

            _token.Append(ch);
            ch = ScanNextChar(false);
        }
    }

    /// <summary>
    /// Reads what follows a backslash in a literal string, the backslash being the current
    /// character, and resolves it to the character it stands for.
    /// </summary>
    /// <returns>
    /// False when the backslash continues the line instead, in which case <paramref name="ch"/> is
    /// the character after the line ending and still to be read as part of the string - and false
    /// too when the file ends right after the backslash, leaving <paramref name="ch"/> the
    /// end-of-file marker for the caller to stop at.
    /// </returns>
    private bool TryReadEscapedChar(out char ch)
    {
        ch = ScanNextChar(false);

        // The end-of-file marker is not a character of the string. Resolved as an escape it
        // stood for itself, and was appended to the string as U+FFFF - which the content lexer
        // already guards against in its own copy of this method.
        if (ch == Chars.EOF)
            return false;

        if (ch is Chars.CR or Chars.LF)
        {
            // CR LF is one line ending, not a CR ending the line and an LF opening the next.
            var lineEnding = ch;
            ch = ScanNextChar(false);
            if (lineEnding == Chars.CR && ch == Chars.LF)
                ch = ScanNextChar(false);
            return false;
        }

        if (CharacterScanning.TryResolveSimpleEscape(ch, out var resolved))
            ch = resolved;
        else if (CharacterScanning.IsOctalDigit(ch))
            ch = ReadOctalEscape(ch);

        // Anything else stands for itself, and the backslash is ignored - '\ ' included, which
        // AutoCAD writes for a space.
        return true;
    }

    /// <summary>
    /// Reads an octal character code of up to three digits, the first of which has just been read.
    /// </summary>
    /// <remarks>
    /// Octal runs to '7'. An '8' or a '9' cannot belong to a code, so it ends one already begun
    /// rather than extending it, and a backslash before either is dropped and the digit kept as
    /// text. The test for a digit here used to be <see cref="char.IsDigit(char)"/>, under which
    /// <c>(\18)</c> threw a parser exception where the content lexer reads U+0001 and an '8'.
    /// </remarks>
    private char ReadOctalEscape(char first)
    {
        var n = first - '0';
        if (CharacterScanning.IsOctalDigit(_nextChar))  // Second octal character.
        {
            n = n * 8 + ScanNextChar(false) - '0';
            if (CharacterScanning.IsOctalDigit(_nextChar))  // Third octal character.
                n = n * 8 + ScanNextChar(false) - '0';
        }
        return (char)n;
    }

    /// <summary>
    /// Whether the literal string last scanned opened FF FE, so that its characters were read low
    /// byte first. The symbol is <see cref="Symbol.UnicodeString"/> either way.
    /// </summary>
    internal bool TokenIsLittleEndian { get; private set; }

    /// <summary>
    /// Whether the string last scanned opened EF BB BF and was read as UTF-8. The symbol is
    /// <see cref="Symbol.UnicodeString"/> or <see cref="Symbol.UnicodeHexString"/>, as for UTF-16.
    /// </summary>
    internal bool TokenIsUtf8 { get; private set; }

    /// <summary>
    /// Whether the UTF-16 string last scanned held an odd number of bytes, so that the zero
    /// completing its last character is not in the file.
    /// </summary>
    internal bool TokenIsOddLength { get; private set; }

    /// <summary>
    /// Decodes the bytes <see cref="ScanLiteralStringBytes"/> has gathered in the token as UTF-16
    /// or UTF-8 when they open with its mark, and says which kind of string they turned out to be.
    /// UTF-16BE Unicode strings start with U+FEFF. There can be empty strings with UTF-16BE prefix.
    /// </summary>
    private Symbol DecodeLiteralString()
    {
        TokenIsLittleEndian = false;
        TokenIsUtf8 = false;
        TokenIsOddLength = false;
        if (CharacterScanning.StartsWithUtf16BigEndianMark(_token))
        {
            DecodeUtf16Token(bigEndian: true);
            return Symbol.UnicodeString;
        }
        // Adobe Reader also supports UTF-16LE.
        if (CharacterScanning.StartsWithUtf16LittleEndianMark(_token))
        {
            DecodeUtf16Token(bigEndian: false);
            TokenIsLittleEndian = true;
            return Symbol.UnicodeString;
        }
        return DecodeUtf8Token() ? Symbol.UnicodeString : Symbol.String;
    }

    /// <summary>
    /// Replaces the bytes in the token with the text they spell when they are a UTF-8 text string,
    /// and otherwise leaves them as they are.
    /// </summary>
    private bool DecodeUtf8Token()
    {
        TokenIsUtf8 = CharacterScanning.TryDecodeUtf8(_token, out var text);
        if (TokenIsUtf8)
            _token = new StringBuilder(text);
        return TokenIsUtf8;
    }

    /// <summary>
    /// Combines each two ANSI characters of the token after its byte order mark into one Unicode
    /// character, in the byte order given.
    /// </summary>
    private void DecodeUtf16Token(bool bigEndian)
    {
        var temp = _token;
        var length = temp.Length;
        if ((length & 1) == 1)
        {
            // A UTF-16 string with an odd number of bytes is short of the low byte of its last
            // character. The reference says nothing about it, so the missing byte is taken to
            // be a zero - the same reading ScanHexadecimalString gives a hex string missing
            // its final digit, which the reference does specify. The digit this used to append
            // did more damage in the little endian order Adobe Reader also accepts: it landed in
            // the *high* half of the last character, so a byte short of "I" read as U+3049
            // rather than as the "I" that was all but complete.
            //
            // '\0' and not 0: the latter binds to Append(int), which appends the digit zero
            // rather than the character. See LexerUnicodeStringTests.
            temp.Append('\0');
            ++length;
            TokenIsOddLength = true;
        }
        _token = new StringBuilder();
        for (var i = 2; i < length; i += 2)
        {
            _token.Append(bigEndian
                ? (char)(256 * temp[i] + temp[i + 1])
                : (char)(256 * temp[i + 1] + temp[i]));
        }
    }

    /// <summary>Scans a string written in angle brackets as pairs of hexadecimal digits.</summary>
    public Symbol ScanHexadecimalString()
    {
        Debug.Assert(_currChar == Chars.Less);

        _token = new StringBuilder();
        var hex = new char[2];
        ScanNextChar(true);
        while (true)
        {
            MoveToNonWhiteSpace();
            // A truncated hex string never sees its closing '>', so give up at the end of
            // the file rather than spinning on Chars.EOF.
            if (_currChar == Chars.EOF)
                break;

            if (_currChar == '>')
            {
                ScanNextChar(true);
                break;
            }
            if (!IsHexChar(_currChar))
            {
                // Neither '>' nor a hex digit: step over it rather than never advancing.
                ScanNextChar(true);
                continue;
            }

            _token.Append(ReadHexByte(hex));
        }
        return Symbol = DecodeHexString();
    }

    /// <summary>
    /// Reads the byte whose first hex digit is the current character, into and out of
    /// <paramref name="hex"/>.
    /// </summary>
    private char ReadHexByte(char[] hex)
    {
        hex[0] = _currChar;
        ScanNextChar(true);
        // What may come between the two digits of a byte is what may come before one:
        // white space, and anything else that is not a digit. Only the end of the
        // string decides that the second digit is missing rather than merely late.
        while (!IsHexChar(_currChar) && _currChar != '>' && _currChar != Chars.EOF)
            ScanNextChar(true);

        if (IsHexChar(_currChar))
        {
            hex[1] = _currChar;
            ScanNextChar(true);
        }
        else
        {
            // A hex string with an odd number of digits ends in a zero.
            hex[1] = '0';
        }
        return (char)int.Parse(new string(hex), NumberStyles.AllowHexSpecifier);
    }

    /// <summary>
    /// Decodes the bytes <see cref="ScanHexadecimalString"/> has gathered in the token as UTF-16
    /// or UTF-8 when they open with its mark, and says which kind of string they turned out to be.
    /// </summary>
    private Symbol DecodeHexString()
    {
        TokenIsUtf8 = false;
        TokenIsOddLength = false;
        var chars = _token.ToString();
        var count = chars.Length;
        if (count <= 2 || !CharacterScanning.StartsWithUtf16BigEndianMark(chars.AsSpan()))
            return DecodeUtf8Token() ? Symbol.UnicodeHexString : Symbol.HexString;

        // The last character of the string may be short of its low byte, which is a zero
        // for the same reason the last byte is short of its low digit. Reading on for a
        // byte that is not there walked off the end of the string.
        if ((count & 1) == 1)
        {
            chars += '\0';
            ++count;
            TokenIsOddLength = true;
        }
        _token.Length = 0;
        for (var idx = 2; idx < count; idx += 2)
            _token.Append((char)(chars[idx] * 256 + chars[idx + 1]));
        return Symbol.UnicodeHexString;
    }

    internal static bool IsHexChar(char c) => CharacterScanning.IsHexChar(c);

    /// <summary>
    /// Move current position one character further in PDF stream.
    /// </summary>
    internal char ScanNextChar(bool handleCRLF)
    {
        if (PdfLength <= _idxChar)
        {
            _currChar = Chars.EOF;
            _nextChar = Chars.EOF;
        }
        else
        {
            CharacterScanning.Advance(ref _currChar, ref _nextChar, handleCRLF, _readNextRawByte);
        }
        return _currChar;
    }

    /// <summary>
    /// Reads the next raw byte from the PDF stream and advances <see cref="_idxChar"/> past it.
    /// A cached delegate rather than a method group conversion at each call site, since
    /// <see cref="CharacterScanning.Advance"/> is called once per character scanned.
    /// </summary>
    private char ReadNextRawByte()
    {
        _idxChar++;
        return (char)PdfStream.ReadByte();
    }

    /// <summary>
    /// Appends current character to the token and reads next one.
    /// </summary>
    internal char AppendAndScanNextChar()
    {
        if (_currChar == Chars.EOF)
            ParserDiagnostics.ThrowParserException("Undetected EOF reached.");

        _token.Append(_currChar);
        return ScanNextChar(true);
    }

    /// <summary>
    /// If the current character is not a white space, the function immediately returns it.
    /// Otherwise the PDF cursor is moved forward to the first non-white space or EOF. White
    /// spaces are NUL, HT, LF, FF, CR, SP, a vertical tab, and a soft hyphen.
    /// </summary>
    public char MoveToNonWhiteSpace() =>
        _currChar = CharacterScanning.SkipWhiteSpace(_currChar, _scanNextCharFolding);

    private char ScanNextCharFolding() => ScanNextChar(true);

    /// <summary>
    /// Gets the current symbol.
    /// </summary>
    public Symbol Symbol { get; set; } = Symbol.None;

    /// <summary>
    /// Gets the current token.
    /// </summary>
    public string Token => _token.ToString();

    /// <summary>
    /// Interprets current token as boolean literal.
    /// </summary>
    public bool TokenToBoolean
    {
        get
        {
            Debug.Assert(_token.ToString() == "true" || _token.ToString() == "false");
            return _token.ToString()[0] == 't';
        }
    }

    /// <summary>
    /// Interprets current token as integer literal.
    /// </summary>
    public int TokenToInteger => int.Parse(_token.ToString(), CultureInfo.InvariantCulture);

    /// <summary>
    /// Interprets current token as unsigned integer literal.
    /// </summary>
    public uint TokenToUInteger => uint.Parse(_token.ToString(), CultureInfo.InvariantCulture);

    /// <summary>Interprets the current token as a long integer literal.</summary>
    public long TokenToLong => long.Parse(_token.ToString(), CultureInfo.InvariantCulture);

    /// <summary>
    /// Interprets current token as real or integer literal.
    /// </summary>
    public double TokenToReal => ParseReal(_token.ToString());

    /// <summary>
    /// Reads the text of a number as a finite real. A finite value is kept as written, even beyond
    /// float.MaxValue, the largest real ISO 32000-1 Annex C allows. Only a number with so many
    /// digits that it reads as infinity is held to float.MaxValue, because infinity has no
    /// spelling in a file. A token with no digit in it, a lone sign or a lone period, and NaN read as 0.
    /// TryParse rather than Parse, because a runtime may throw an OverflowException where
    /// others answer infinity.
    /// </summary>
    internal static double ParseReal(string token)
    {
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return double.IsNaN(value) ? 0 : double.IsInfinity(value) ? (value > 0 ? float.MaxValue : -float.MaxValue) : value;

        if (!token.Any(char.IsDigit))
            return 0;
        return token.StartsWith('-') ? -float.MaxValue : float.MaxValue;
    }

    /// <summary>
    /// Interprets current token as object ID.
    /// </summary>
    public PdfObjectID TokenToObjectID
    {
        get
        {
            var numbers = Token.Split('|');
            var objectNumber = int.Parse(numbers[0]);
            var generationNumber = int.Parse(numbers[1]);
            return new PdfObjectID(objectNumber, generationNumber);
        }
    }

    /// <summary>
    /// Indicates whether the specified character is a PDF white-space character.
    /// </summary>
    internal static bool IsWhiteSpace(char ch) => CharacterScanning.IsWhiteSpace(ch);

    /// <summary>
    /// Indicates whether the specified character is a PDF delimiter character.
    /// </summary>
    internal static bool IsDelimiter(char ch) => CharacterScanning.IsDelimiter(ch);

    /// <summary>
    /// Gets the length of the PDF output.
    /// </summary>
    public long PdfLength { get; private set; }

    /// <summary>
    /// How much of the file <see cref="FindLastMarker" /> holds at a time.
    /// </summary>
    private const int BackwardScanChunkSize = 64 * 1024;

    private long _idxChar;
    private char _currChar;
    private char _nextChar;
    private StringBuilder _token;

    private readonly Func<char> _readNextRawByte;
    private readonly Func<char> _scanNextCharFolding;
}
