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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using PdfPinata.Drawing;
using FontDescriptorMetrics = PinataLabs.Typography.FontDescriptorMetrics;
using InvalidFontFileException = PinataLabs.Typography.InvalidFontFileException;
using FontCollection = PinataLabs.Typography.FontCollection;

using Fixed = System.Int32;


namespace PdfPinata.Fonts.OpenType;

/// <summary>
/// Represents an OpenType fontface in memory.
/// </summary>
[DebuggerDisplay("{DebuggerDisplay}")]
internal sealed class OpenTypeFontface
{
    // Implementation Notes
    // OpenTypeFontface represents a 'decompiled' font file in memory.
    //
    // * An OpenTypeFontface can belong to more than one
    //   XGlyphTypeface because of StyleSimulations.
    //
    // * Currently there is a one to one relationship to XFontSource.
    //
    // * Consider OpenTypeFontface as an decompiled XFontSource.
    //
    // http://www.microsoft.com/typography/otspec/

    /// <summary>
    /// Shallow copy for font subset.
    /// </summary>
    private OpenTypeFontface(OpenTypeFontface fontface)
    {
        _offsetTable = fontface._offsetTable;
        FullFaceName = fontface.FullFaceName;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OpenTypeFontface"/> class.
    /// </summary>
    public OpenTypeFontface(byte[] data, string faceName)
    {
        FullFaceName = faceName;
        // Always save a copy of the font bytes, so that a caller reusing its buffer cannot
        // change the font underneath us. The copy has to exist before it can be filled.
        var length = data.Length;
        var bytes = new byte[length];
        Array.Copy(data, bytes, length);
        FontSource = XFontSource.CreateCompiledFont(bytes);
        Read();
    }

    public OpenTypeFontface(XFontSource fontSource)
    {
        FontSource = fontSource;
        Read();
        FullFaceName = name.FullFontName;
    }

    /// <summary>
    /// Gets the full face name from the name table.
    /// Name is also used as the key.
    /// </summary>
    public string FullFaceName { get; }

    public ulong CheckSum
    {
        get
        {
            if (field == 0)
                field = FontHelper.CalcChecksum(FontSource.Bytes);
            return field;
        }
    }

    /// <summary>
    /// Gets the bytes that represents the font data.
    /// </summary>
    public XFontSource FontSource
    {
        get => _fontSource;
        private set
        {
            // Stop working if font was not found.
            if (value == null)
                throw new InvalidOperationException("Font cannot be resolved.");
            _fontSource = value;
        }
    }
    private XFontSource _fontSource;

    internal FontTechnology FontTechnology;

    /// <summary>
    /// What PinataLabs.Typography reads of this face for a PDF font descriptor, or null when it
    /// refuses the face.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The core reads only the tables it draws from, so a face it opened can still be one Typography
    /// calls malformed. The answer is kept with the face, so this parses once per face rather than
    /// once per document.
    /// </para>
    /// <para>
    /// Typography reads the layout tables of a program when it loads it. A descriptor is written
    /// from none of them, and one placed at a damaged offset has been read until memory ran out.
    /// So Typography is handed <see cref="DescriptorTables"/> alone, and text drawn with no shaper
    /// reads no layout table.
    /// </para>
    /// </remarks>
    internal FontDescriptorMetrics DescriptorMetrics =>
        LazyInitializer.EnsureInitialized(ref _descriptorMetrics, ref _descriptorMetricsRead,
            ref _descriptorMetricsLock, ReadDescriptorMetrics);

    private FontDescriptorMetrics _descriptorMetrics;
    private bool _descriptorMetricsRead;
    private object _descriptorMetricsLock;

    /// <summary>
    /// The tables OpenType requires of every font, all but <c>OS/2</c> of which Typography refuses
    /// a program without, and the outlines, which a cap height or an x-height the face does not
    /// state is measured from.
    /// </summary>
    private static readonly string[] DescriptorTables =
    [
        TableTagNames.CMap, TableTagNames.Head, TableTagNames.HHea, TableTagNames.HMtx,
        TableTagNames.MaxP, TableTagNames.Name, TableTagNames.OS2, TableTagNames.Post,
        TableTagNames.Glyf, TableTagNames.Loca, TableTagNames.Cff, "CFF2"
    ];

    private FontDescriptorMetrics ReadDescriptorMetrics()
    {
        try
        {
            using var stream = new FontProgramTablesStream(FontSource.Bytes, DescriptorTables);
            return new FontCollection().Add(stream).Faces.First().DescriptorMetrics;
        }
        catch (InvalidFontFileException)
        {
            return null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the glyphs of this font are described as PostScript
    /// (CFF) outlines rather than TrueType ones.
    /// </summary>
    /// <remarks>
    /// Such a font has no 'glyf' and no 'loca' table, so it cannot be subsetted by
    /// <see cref="CreateFontSubSet"/> and cannot be embedded as '/FontFile2'. PinataLabs.Typography
    /// subsets it instead, and it goes into a PDF as '/FontFile3' with a subtype of '/OpenType'.
    /// </remarks>
    public bool IsPostscriptOutlines => FontTechnology == FontTechnology.PostscriptOutlines;

    /// <summary>
    /// The face's glyph outlines and the tables that find a glyph, read from its bytes on first
    /// asking. This is how page rendering is to draw a face the font resolver serves (#374).
    /// </summary>
    /// <exception cref="System.IO.InvalidDataException">
    /// The face has PostScript outlines, or lacks a table a TrueType outline needs. The face is
    /// read once, and every later asking throws with the same message.
    /// </exception>
    internal TrueTypeGlyphs Glyphs
    {
        get
        {
            if (_glyphs != null)
                return _glyphs;
            if (_glyphsUnreadable != null)
                throw new System.IO.InvalidDataException(_glyphsUnreadable);

            try
            {
                return _glyphs = TrueTypeGlyphs.Read(FontSource.Bytes);
            }
            catch (System.IO.InvalidDataException ex)
            {
                _glyphsUnreadable = ex.Message;
                throw;
            }
        }
    }

    private TrueTypeGlyphs _glyphs;
    private string _glyphsUnreadable;

    internal OffsetTable _offsetTable;

    /// <summary>
    /// The dictionary of all font tables.
    /// </summary>
    internal Dictionary<string, TableDirectoryEntry> TableDictionary = new();

    // Keep names identical to OpenType spec.
    // ReSharper disable InconsistentNaming
    internal CMapTable cmap;
    internal ControlValueTable cvt;
    internal FontProgram fpgm;
    internal MaximumProfileTable maxp;
    internal NameTable name;
    internal ControlValueProgram prep;
    internal FontHeaderTable head;
    internal HorizontalHeaderTable hhea;
    internal HorizontalMetricsTable hmtx;
    internal OS2Table os2;
    internal PostScriptTable post;
    internal GlyphDataTable glyf;
    internal IndexToLocationTable loca;
    internal GlyphSubstitutionTable gsub;
    // The vertical metrics tables are declared but never read: nothing here lays text out
    // vertically yet, so Read() does not seek them and these stay null. Scoped rather than
    // disabled for the whole file, so that a field that goes unassigned by accident still warns.
#pragma warning disable 0649
    internal VerticalHeaderTable vhea;
    internal VerticalMetricsTable vmtx;
#pragma warning restore 0649
    // ReSharper restore InconsistentNaming

    public bool CanRead => FontSource != null;

    public bool CanWrite => FontSource == null;

    /// <summary>
    /// Adds the specified table to this font image.
    /// </summary>
    public void AddTable(OpenTypeFontTable fontTable)
    {
        if (!CanWrite)
            throw new InvalidOperationException("Font image cannot be modified.");

        ArgumentNullException.ThrowIfNull(fontTable);

        fontTable = AdoptOrReference(fontTable);

        TableDictionary[fontTable.DirectoryEntry.Tag] = fontTable.DirectoryEntry;
        AssignTableField(fontTable);
    }

    /// <summary>
    /// A table belonging to no face is made this one's; a table read from another face is
    /// referenced rather than taken over.
    /// </summary>
    private OpenTypeFontTable AdoptOrReference(OpenTypeFontTable fontTable)
    {
        if (fontTable._fontData == null)
        {
            fontTable._fontData = this;
            return fontTable;
        }

        Debug.Assert(fontTable._fontData.CanRead);
        // Create a reference to this font table
        return new IRefFontTable(this, fontTable);
    }

    /// <summary>
    /// Puts a table in the field its tag names. A reference to another face's table is not of
    /// the table's own type, so the field it names is set to null.
    /// </summary>
    private void AssignTableField(OpenTypeFontTable fontTable)
    {
        switch (fontTable.DirectoryEntry.Tag)
        {
            case TableTagNames.CMap:
                cmap = fontTable as CMapTable;
                break;

            case TableTagNames.Cvt:
                cvt = fontTable as ControlValueTable;
                break;

            case TableTagNames.Fpgm:
                fpgm = fontTable as FontProgram;
                break;

            case TableTagNames.MaxP:
                maxp = fontTable as MaximumProfileTable;
                break;

            case TableTagNames.Name:
                name = fontTable as NameTable;
                break;

            case TableTagNames.Head:
                head = fontTable as FontHeaderTable;
                break;

            case TableTagNames.HHea:
                hhea = fontTable as HorizontalHeaderTable;
                break;

            case TableTagNames.HMtx:
                hmtx = fontTable as HorizontalMetricsTable;
                break;

            case TableTagNames.OS2:
                os2 = fontTable as OS2Table;
                break;

            case TableTagNames.Post:
                post = fontTable as PostScriptTable;
                break;

            case TableTagNames.Glyf:
                glyf = fontTable as GlyphDataTable;
                break;

            case TableTagNames.Loca:
                loca = fontTable as IndexToLocationTable;
                break;

            case TableTagNames.GSUB:
                gsub = fontTable as GlyphSubstitutionTable;
                break;

            case TableTagNames.Prep:
                prep = fontTable as ControlValueProgram;
                break;
        }
    }

    /// <summary>
    /// Reads all required tables from the font data.
    /// </summary>
    internal void Read()
    {
        ReadOffsetTable();
        ReadTableDirectory();
        ReadRequiredTables();
    }

    /// <summary>
    /// Reads the offset table, and with it which outlines the face has. A TrueType collection is
    /// refused here, before anything else is read.
    /// </summary>
    private void ReadOffsetTable()
    {
        // Determine font technology
        // ReSharper disable InconsistentNaming
        const uint OTTO = 0x4f54544f;  // Adobe OpenType CFF data, tag: 'OTTO'
        const uint TTCF = 0x74746366;  // TrueType Collection tag: 'ttcf'
        // ReSharper restore InconsistentNaming
        // Check if data is a TrueType collection font.
        var startTag = ReadULong();
        if (startTag == TTCF)
        {
            FontTechnology = FontTechnology.TrueTypeCollection;
            throw new InvalidOperationException("TrueType collection fonts are not yet supported by PdfPinata.");
        }

        // Read offset table
        _offsetTable.Version = startTag;
        _offsetTable.TableCount = ReadUShort();
        _offsetTable.SearchRange = ReadUShort();
        _offsetTable.EntrySelector = ReadUShort();
        _offsetTable.RangeShift = ReadUShort();

        // Move to table dictionary at position 12
        Debug.Assert(Position == 12);

        FontTechnology = _offsetTable.Version == OTTO
            ? FontTechnology.PostscriptOutlines
            : FontTechnology.TrueTypeOutlines;
    }

    private void ReadTableDirectory()
    {
        for (var idx = 0; idx < _offsetTable.TableCount; idx++)
        {
            var entry = TableDirectoryEntry.ReadFrom(this);
            TableDictionary.Add(entry.Tag, entry);
        }

        // PDFlib checks this, but it is not part of the OpenType spec anymore
        if (TableDictionary.ContainsKey("bhed"))
            throw new NotSupportedException("Bitmap fonts are not supported by PdfPinata.");
    }

    /// <summary>
    /// Reads every table this library uses that the face has. The order is the one they have
    /// always been read in, because a table's constructor may read one read before it.
    /// </summary>
    private void ReadRequiredTables()
    {
        cmap = ReadTableIfPresent(CMapTable.Tag, static face => new CMapTable(face));
        cvt = ReadTableIfPresent(ControlValueTable.Tag, static face => new ControlValueTable(face));
        fpgm = ReadTableIfPresent(FontProgram.Tag, static face => new FontProgram(face));
        maxp = ReadTableIfPresent(MaximumProfileTable.Tag, static face => new MaximumProfileTable(face));
        name = ReadTableIfPresent(NameTable.Tag, static face => new NameTable(face));
        head = ReadTableIfPresent(FontHeaderTable.Tag, static face => new FontHeaderTable(face));
        hhea = ReadTableIfPresent(HorizontalHeaderTable.Tag, static face => new HorizontalHeaderTable(face));
        hmtx = ReadTableIfPresent(HorizontalMetricsTable.Tag, static face => new HorizontalMetricsTable(face));
        os2 = ReadTableIfPresent(OS2Table.Tag, static face => new OS2Table(face));
        post = ReadTableIfPresent(PostScriptTable.Tag, static face => new PostScriptTable(face));
        glyf = ReadTableIfPresent(GlyphDataTable.Tag, static face => new GlyphDataTable(face));
        loca = ReadTableIfPresent(IndexToLocationTable.Tag, static face => new IndexToLocationTable(face));
        gsub = ReadTableIfPresent(GlyphSubstitutionTable.Tag, static face => new GlyphSubstitutionTable(face));
        prep = ReadTableIfPresent(ControlValueProgram.Tag, static face => new ControlValueProgram(face));
    }

    /// <summary>
    /// Seeks to a table and reads it, or answers null - leaving the cursor where it was - when the
    /// face has no table with that tag.
    /// </summary>
    private T ReadTableIfPresent<T>(string tag, Func<OpenTypeFontface, T> read) where T : OpenTypeFontTable
        => Seek(tag) != -1 ? read(this) : null;

    /// <summary>
    /// Creates a new font image that is a subset of this font image containing only the specified glyphs.
    /// </summary>
    public OpenTypeFontface CreateFontSubSet(Dictionary<int, object> glyphs, bool cidFont)
    {
        EnsureCanSubset();

        // Create new font image
        var fontData = new OpenTypeFontface(this);

        // Create new loca and glyf table
        var locaNew = new IndexToLocationTable { ShortIndex = loca.ShortIndex };
        var glyfNew = new GlyphDataTable();

        AddSubsetTables(fontData, locaNew, glyfNew, cidFont);

        // Get closure of used glyphs.
        glyf.CompleteGlyphClosure(glyphs);

        // Create a sorted array of all used glyphs.
        var glyphCount = glyphs.Count;
        var glyphArray = new int[glyphCount];
        glyphs.Keys.CopyTo(glyphArray, 0);
        Array.Sort(glyphArray);

        // Calculate new size of glyph table.
        var size = 0;
        for (var idx = 0; idx < glyphCount; idx++)
            size += glyf.GetGlyphSize(glyphArray[idx]);
        glyfNew.DirectoryEntry.Length = Math.Max(size, GlyphDataTable.MinimumLength);

        // Create new loca table
        int numGlyphs = maxp.numGlyphs;
        locaNew.LocationTable = new int[numGlyphs + 1];

        // Create new glyf table
        glyfNew.GlyphTable = new byte[glyfNew.DirectoryEntry.PaddedLength];

        FillSubsetGlyphs(locaNew, glyfNew, glyphArray, numGlyphs);

        // Compile font tables into byte array
        fontData.Compile();

        return fontData;
    }

    /// <summary>
    /// Reads what <see cref="CreateFontSubSet"/> reads, whichever glyphs it is asked for, so that a
    /// face damaged there is refused when it is made and not when a document is saved. No outline
    /// but that of glyph 0 is copied: each glyph is found, and each composite one followed to its
    /// parts.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The tables that place the glyphs disagree, or place one outside the font program.
    /// </exception>
    internal void TrySubsetting()
    {
        if (IsPostscriptOutlines)
            return;

        int numGlyphs = maxp.numGlyphs;
        if (loca.LocationTable.Length <= numGlyphs)
            throw new InvalidDataException("its 'maxp' table counts "
                + numGlyphs.ToString(CultureInfo.InvariantCulture) + " glyphs and its 'loca' table places "
                + (loca.LocationTable.Length - 1).ToString(CultureInfo.InvariantCulture) + ".");

        var end = FontSource.Bytes.Length;
        var everyGlyph = new Dictionary<int, object>(numGlyphs);
        for (var glyph = 0; glyph < numGlyphs; glyph++)
        {
            if (glyf.GetOffset(glyph) < 0 || glyf.GetGlyphSize(glyph) < 0 || glyf.GetOffset(glyph + 1) > end)
                throw new InvalidDataException("its 'loca' table places glyph "
                    + glyph.ToString(CultureInfo.InvariantCulture) + " outside the "
                    + end.ToString(CultureInfo.InvariantCulture) + " bytes of the program.");

            everyGlyph.Add(glyph, null);
        }

        glyf.CompleteGlyphClosure(everyGlyph);
        CreateFontSubSet(new Dictionary<int, object>(), cidFont: false);
    }

    private void EnsureCanSubset()
    {
        // Subsetting means rebuilding 'glyf' and 'loca', which a font with PostScript outlines
        // does not have. Callers embed such a font whole instead; say so here rather than let
        // the next line fail on a null table.
        if (IsPostscriptOutlines)
            throw new InvalidOperationException(
                "'" + FullFaceName + "' has PostScript (CFF) outlines, which PdfPinata cannot subset. "
                + "Embed the font whole instead.");

        // Every glyph-outline font has a 'maxp' table, and the new 'loca' is sized by the glyph
        // count it holds. A face without one would otherwise fail below on a null table.
        if (maxp == null)
            throw new InvalidOperationException(
                "'" + FullFaceName + "' has no 'maxp' table, so PdfPinata cannot tell how many glyphs it has "
                + "and cannot subset it.");
    }

    /// <summary>
    /// Adds all required tables to a subset font image.
    /// </summary>
    private void AddSubsetTables(OpenTypeFontface fontData, IndexToLocationTable locaNew, GlyphDataTable glyfNew,
        bool cidFont)
    {
        if (!cidFont)
            fontData.AddTable(cmap);
        AddOptionalTable(fontData, cvt);
        AddOptionalTable(fontData, fpgm);
        fontData.AddTable(glyfNew);
        fontData.AddTable(head);
        fontData.AddTable(hhea);
        fontData.AddTable(hmtx);
        fontData.AddTable(locaNew);
        fontData.AddTable(maxp);
        AddOptionalTable(fontData, prep);
    }

    /// <summary>
    /// Adds an optional table the face has, unless it has no bytes. Copied as it is, an empty table
    /// would be written with a length of zero, which FreeType reads as a missing table and the
    /// OpenType Sanitizer rejects, as they do an empty <c>glyf</c>. An empty <c>cvt </c>,
    /// <c>fpgm</c> or <c>prep</c> holds nothing, so leaving it out changes nothing.
    /// </summary>
    private static void AddOptionalTable(OpenTypeFontface fontData, OpenTypeFontTable table)
    {
        if (table != null && table.DirectoryEntry.Length > 0)
            fontData.AddTable(table);
    }

    /// <summary>
    /// Fills the new glyf and loca tables with the glyphs in <paramref name="glyphArray"/>, which is
    /// sorted.
    /// </summary>
    private void FillSubsetGlyphs(IndexToLocationTable locaNew, GlyphDataTable glyfNew, int[] glyphArray, int numGlyphs)
    {
        var glyphCount = glyphArray.Length;
        var glyphOffset = 0;
        var glyphIndex = 0;
        for (var idx = 0; idx < numGlyphs; idx++)
        {
            locaNew.LocationTable[idx] = glyphOffset;
            if (glyphIndex >= glyphCount || glyphArray[glyphIndex] != idx)
                continue;

            glyphIndex++;
            var bytes = glyf.GetGlyphData(idx);
            var length = bytes.Length;
            if (length <= 0)
                continue;

            Buffer.BlockCopy(bytes, 0, glyfNew.GlyphTable, glyphOffset, length);
            glyphOffset += length;
        }
        locaNew.LocationTable[numGlyphs] = glyphOffset;
    }

    /// <summary>
    /// Compiles the font to its binary representation.
    /// </summary>
    private void Compile()
    {
        var stream = new MemoryStream();
        var writer = new OpenTypeFontWriter(stream);

        var tableCount = TableDictionary.Count;
        var selector = _entrySelectors[tableCount];

        _offsetTable.Version = 0x00010000;
        _offsetTable.TableCount = tableCount;
        _offsetTable.SearchRange = (ushort)((1 << selector) * 16);
        _offsetTable.EntrySelector = (ushort)selector;
        _offsetTable.RangeShift = (ushort)((tableCount - (1 << selector)) * 16);
        _offsetTable.Write(writer);

        // Sort tables by tag name
        var tags = new string[tableCount];
        TableDictionary.Keys.CopyTo(tags, 0);
        Array.Sort(tags, StringComparer.Ordinal);

        // Write tables in alphabetical order
        var tablePosition = 12 + 16 * tableCount;
        for (var idx = 0; idx < tableCount; idx++)
        {
            var entry = TableDictionary[tags[idx]];
            entry.FontTable.PrepareForCompilation();
            entry.Offset = tablePosition;
            writer.Position = tablePosition;
            entry.FontTable.Write(writer);
            var endPosition = writer.Position;
            tablePosition = endPosition;
            writer.Position = 12 + 16 * idx;
            entry.Write(writer);
        }
        writer.Stream.Flush();
        FontSource = XFontSource.CreateCompiledFont(stream.ToArray());
    }
    // 2^entrySelector[n] <= n
    private static readonly int[] _entrySelectors = [0, 0, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4
    ];

    public int Position { get; set; }

    public int Seek(string tag)
    {
        if (!TableDictionary.TryGetValue(tag, out var entry))
            return -1;

        Position = entry.Offset;
        return Position;
    }

    public int SeekOffset(int offset)
    {
        Position += offset;
        return Position;
    }

    /// <summary>
    /// Reads a System.Byte.
    /// </summary>
    public byte ReadByte()
    {
        return _fontSource.Bytes[Position++];
    }

    /// <summary>
    /// Reads a System.Int16.
    /// </summary>
    public short ReadShort()
    {
        var pos = Position;
        Position += 2;
        return (short)((_fontSource.Bytes[pos] << 8) | _fontSource.Bytes[pos + 1]);
    }

    /// <summary>
    /// Reads a System.UInt16.
    /// </summary>
    public ushort ReadUShort()
    {
        var pos = Position;
        Position += 2;
        return (ushort)((_fontSource.Bytes[pos] << 8) | _fontSource.Bytes[pos + 1]);
    }

    /// <summary>
    /// Reads a System.Int32.
    /// </summary>
    public int ReadLong()
    {
        var pos = Position;
        Position += 4;
        return (_fontSource.Bytes[pos] << 24) | (_fontSource.Bytes[pos + 1] << 16) | (_fontSource.Bytes[pos + 2] << 8) | _fontSource.Bytes[pos + 3];
    }

    /// <summary>
    /// Reads a System.UInt32.
    /// </summary>
    public uint ReadULong()
    {
        var pos = Position;
        Position += 4;
        return (uint)((_fontSource.Bytes[pos] << 24) | (_fontSource.Bytes[pos + 1] << 16) | (_fontSource.Bytes[pos + 2] << 8) | _fontSource.Bytes[pos + 3]);
    }

    /// <summary>
    /// Reads a System.Int32.
    /// </summary>
    public Fixed ReadFixed()
    {
        var pos = Position;
        Position += 4;
        return (_fontSource.Bytes[pos] << 24) | (_fontSource.Bytes[pos + 1] << 16) | (_fontSource.Bytes[pos + 2] << 8) | _fontSource.Bytes[pos + 3];
    }

    /// <summary>
    /// Reads a System.Int16.
    /// </summary>
    public short ReadFWord()
    {
        var pos = Position;
        Position += 2;
        return (short)((_fontSource.Bytes[pos] << 8) | _fontSource.Bytes[pos + 1]);
    }

    /// <summary>
    /// Reads a System.UInt16.
    /// </summary>
    public ushort ReadUFWord()
    {
        var pos = Position;
        Position += 2;
        return (ushort)((_fontSource.Bytes[pos] << 8) | _fontSource.Bytes[pos + 1]);
    }

    /// <summary>
    /// Reads a System.Int64.
    /// </summary>
    public long ReadLongDate()
    {
        var pos = Position;
        Position += 8;
        var bytes = _fontSource.Bytes;
        return ((long)bytes[pos] << 56) | ((long)bytes[pos + 1] << 48) | ((long)bytes[pos + 2] << 40) | ((long)bytes[pos + 3] << 32) |
               ((long)bytes[pos + 4] << 24) | ((long)bytes[pos + 5] << 16) | ((long)bytes[pos + 6] << 8) | bytes[pos + 7];
    }

    /// <summary>
    /// Reads a System.String with the specified size.
    /// </summary>
    public string ReadString(int size)
    {
        var chars = new char[size];
        for (var idx = 0; idx < size; idx++)
            chars[idx] = (char)_fontSource.Bytes[Position++];
        return new string(chars);
    }

    /// <summary>
    /// Reads a System.Byte[] with the specified size.
    /// </summary>
    public byte[] ReadBytes(int size)
    {
        var bytes = new byte[size];
        for (var idx = 0; idx < size; idx++)
            bytes[idx] = _fontSource.Bytes[Position++];
        return bytes;
    }

    /// <summary>
    /// Reads the specified buffer.
    /// </summary>
    public void Read(byte[] buffer)
    {
        Read(buffer, 0, buffer.Length);
    }

    /// <summary>
    /// Reads the specified buffer.
    /// </summary>
    public void Read(byte[] buffer, int offset, int length)
    {
        Buffer.BlockCopy(_fontSource.Bytes, Position, buffer, offset, length);
        Position += length;
    }

    /// <summary>
    /// Reads a System.Char[4] as System.String.
    /// </summary>
    public string ReadTag()
    {
        return ReadString(4);
    }

    /// <summary>
    /// Gets the DebuggerDisplayAttribute text.
    /// </summary>
    // ReSharper disable UnusedMember.Local
    internal string DebuggerDisplay => string.Format(CultureInfo.InvariantCulture, "OpenType fontfaces: {0}", FullFaceName); // ReSharper restore UnusedMember.Local

    /// <summary>
    /// Represents the font offset table.
    /// </summary>
    internal struct OffsetTable
    {
        /// <summary>
        /// 0x00010000 for Version 1.0.
        /// </summary>
        public uint Version;

        /// <summary>
        /// Number of tables.
        /// </summary>
        public int TableCount;

        /// <summary>
        /// (Maximum power of 2 ≤ numTables) x 16.
        /// </summary>
        public ushort SearchRange;

        /// <summary>
        /// Log2(maximum power of 2 ≤ numTables).
        /// </summary>
        public ushort EntrySelector;

        /// <summary>
        /// NumTables x 16-searchRange.
        /// </summary>
        public ushort RangeShift;

        /// <summary>
        /// Writes the offset table.
        /// </summary>
        public void Write(OpenTypeFontWriter writer)
        {
            writer.WriteUInt(Version);
            writer.WriteShort(TableCount);
            writer.WriteUShort(SearchRange);
            writer.WriteUShort(EntrySelector);
            writer.WriteUShort(RangeShift);
        }
    }
}
