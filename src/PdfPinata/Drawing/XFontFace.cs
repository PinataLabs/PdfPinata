using System;
using System.Globalization;
using System.Threading;
using PdfPinata.Fonts;
using PdfPinata.Fonts.OpenType;
using PdfPinata.Internal;
using PdfPinata.Utils;

namespace PdfPinata.Drawing;

/// <summary>
/// One face of a font, made from the bytes of a font program and held by the code that made it.
/// An <see cref="XFont"/> made from it draws and measures with exactly those bytes.
/// </summary>
/// <remarks>
/// <para>
/// This is how a library that brings its own fonts draws with them: a font downloaded for a
/// document, or one embedded in the input. <see cref="GlobalFontSettings.FontResolver"/> is
/// neither asked nor changed, so the library does not take the resolver from the application that
/// hosts it, and the face works where no resolver is set at all.
/// </para>
/// <code>
/// var face = XFontFace.FromBytes(File.ReadAllBytes("Inter-Regular.ttf"));
/// gfx.DrawString("Hello", new XFont(face, 12), XBrushes.Black, new XPoint(40, 60));
/// </code>
/// <para>
/// <b>A face has no name the process knows it by.</b> Two faces that call themselves the same
/// family, weight and slant are two faces, each drawn and embedded from its own bytes, and neither
/// is ever answered for a family of that name asked of the font resolver. One face may be used in
/// any number of documents, from several threads at once.
/// </para>
/// <para>
/// <b>Nothing in the process keeps a face.</b> It lives as long as the face object, the fonts made
/// from it, and the documents drawn with it do, and is collected with the last of them. A
/// document embeds one font program for a face however many fonts are made from it. Two faces
/// made from equal bytes are still two faces, and a document drawn with both embeds both.
/// </para>
/// <para>
/// Text shaping (<see cref="GlobalFontSettings.TextShaper"/>) and font fallback
/// (<see cref="GlobalFontSettings.FontFallback"/>) apply to a font of a face as they do to any
/// other. A fallback family is still a name asked of the font resolver, and is passed over where
/// no resolver is set. <see cref="XGraphicsPath"/> cannot outline text in a face: see
/// <see cref="XGraphicsPath.AddString(string,XFontFamily,XFontStyle,double,XRect,XStringFormat)"/>.
/// </para>
/// </remarks>
public sealed class XFontFace
{
    private const uint TrueTypeOutlines = 0x00010000;
    private const uint AppleTrueTypeOutlines = 0x74727565; // 'true'
    private const uint PostscriptOutlines = 0x4F54544F;    // 'OTTO'
    private const uint Woff = 0x774F4646;                  // 'wOFF'
    private const uint Woff2 = 0x774F4632;                 // 'wOF2'

    private const int OffsetTableLength = 12;
    private const int TableRecordLength = 16;

    private static readonly string[] RequiredTables =
    [
        TableTagNames.CMap, TableTagNames.Head, TableTagNames.HHea, TableTagNames.HMtx,
        TableTagNames.MaxP, TableTagNames.Name, TableTagNames.OS2, TableTagNames.Post
    ];

    private static long _facesMade;

    private readonly XFontSource _fontSource;
    private readonly XGlyphTypeface[] _typefacesBySimulation = new XGlyphTypeface[4];

    private XFontFace(XFontSource fontSource)
    {
        _fontSource = fontSource;
        Key = "face:" + Interlocked.Increment(ref _facesMade).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Makes a face from the bytes of a TrueType or OpenType font program, or from one face of a
    /// font collection.
    /// </summary>
    /// <param name="bytes">
    /// The whole font file, as it would be on disk: a TrueType font, an OpenType font with
    /// TrueType or PostScript (CFF) outlines, or a collection of them. The face keeps a copy, so
    /// the array may be reused. A WOFF or WOFF2 file has to be decoded to its font program first.
    /// </param>
    /// <param name="faceIndex">
    /// Which face of a collection to make, counted from 0. A file that is not a collection holds
    /// face 0 alone.
    /// </param>
    /// <returns>A face that draws with those bytes and no others.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bytes"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="faceIndex"/> is negative, or names a face the bytes do not hold. The
    /// message says how many faces there are.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="bytes"/> is not a font program this library can draw with. The message says
    /// what is wrong with it, and <see cref="ArgumentException.ParamName"/> is <c>bytes</c>.
    /// </exception>
    public static XFontFace FromBytes(byte[] bytes, int faceIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);

        var program = StandaloneProgram(bytes, faceIndex);
        RefuseWithoutRequiredTables(program);

        var fontSource = XFontSource.CreateCompiledFont(program);
        try
        {
            fontSource.Fontface = new OpenTypeFontface(fontSource);
            var face = new XFontFace(fontSource);
            face.ReadMetrics();
            return face;
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            throw Refused("The bytes are not a TrueType or OpenType font program this library can read: "
                          + ex.Message, ex);
        }
    }

    /// <summary>
    /// Gets the family the face calls itself, from its <c>name</c> table. It is a description and
    /// not an identity: another face may call itself the same.
    /// </summary>
    public string FamilyName => _fontSource.Fontface.name.Name;

    /// <summary>
    /// Gets whether the face itself is bold. Where it is not, a font made from it in a bold style
    /// has its boldness simulated.
    /// </summary>
    public bool IsBold => _fontSource.Fontface.os2.IsBold;

    /// <summary>
    /// Gets whether the face itself is italic. Where it is not, a font made from it in an italic
    /// style has its slant simulated.
    /// </summary>
    public bool IsItalic => _fontSource.Fontface.os2.IsItalic;

    internal string Key { get; }

    internal XGlyphTypeface TypefaceFor(XFontStyle style)
    {
        var simulations = XStyleSimulations.None;
        if ((style & XFontStyle.Bold) != 0 && !IsBold)
            simulations |= XStyleSimulations.BoldSimulation;
        if ((style & XFontStyle.Italic) != 0 && !IsItalic)
            simulations |= XStyleSimulations.ItalicSimulation;

        ref var typeface = ref _typefacesBySimulation[(int)simulations];
        return Volatile.Read(ref typeface)
               ?? Interlocked.CompareExchange(ref typeface,
                   XGlyphTypeface.OfFaceFromBytes(Key, _fontSource, simulations), null)
               ?? typeface;
    }

    private void ReadMetrics() => _ = TypefaceFor(XFontStyle.Regular).Descriptor;

    private static byte[] StandaloneProgram(byte[] bytes, int faceIndex)
    {
        if (TrueTypeCollection.IsCollection(bytes))
            return FaceOfCollection(bytes, faceIndex);

        RefuseUnlessFontProgram(bytes);

        if (faceIndex != 0)
            throw new ArgumentOutOfRangeException(nameof(faceIndex), faceIndex,
                "The bytes are one font and not a collection, so they hold face 0 alone.");

        return (byte[])bytes.Clone();
    }

    private static byte[] FaceOfCollection(byte[] collection, int faceIndex)
    {
        int faceCount;
        byte[] program = null;
        try
        {
            faceCount = TrueTypeCollection.FaceCount(collection);
            if (faceIndex < faceCount)
                program = TrueTypeCollection.ExtractFace(collection, faceIndex);
        }
        catch (Exception ex) when (!Unrecoverable.Is(ex))
        {
            throw Refused("The bytes are not a font collection that can be read: " + ex.Message, ex);
        }

        return program ?? throw new ArgumentOutOfRangeException(nameof(faceIndex), faceIndex,
            "The font collection holds " + faceCount.ToString(CultureInfo.InvariantCulture)
            + " faces, counted from 0; face " + faceIndex.ToString(CultureInfo.InvariantCulture)
            + " was asked for.");
    }

    private static void RefuseUnlessFontProgram(byte[] bytes)
    {
        if (bytes.Length < OffsetTableLength)
            throw Refused("The bytes are not a font program: " + bytes.Length.ToString(CultureInfo.InvariantCulture)
                          + " bytes are fewer than the header of one.");

        var signature = TrueTypeCollection.U32(bytes, 0);
        switch (signature)
        {
            case TrueTypeOutlines or AppleTrueTypeOutlines or PostscriptOutlines:
                return;

            case Woff or Woff2:
                throw Refused("The bytes are a " + (signature == Woff ? "WOFF" : "WOFF2") + " file. Decode it to "
                              + "the TrueType or OpenType font program inside it and make the face from that.");

            default:
                throw Refused("The bytes are not a TrueType or OpenType font program: they begin 0x"
                              + signature.ToString("X8", CultureInfo.InvariantCulture)
                              + ", which is the signature of neither.");
        }
    }

    private static void RefuseWithoutRequiredTables(byte[] program)
    {
        var tableCount = TrueTypeCollection.U16(program, 4);
        if (OffsetTableLength + tableCount * TableRecordLength > program.Length)
            throw Refused("The bytes are not a font program that can be read: it declares more tables than it holds.");

        bool Has(string tag)
        {
            for (var idx = 0; idx < tableCount; idx++)
            {
                var record = OffsetTableLength + idx * TableRecordLength;
                if (program[record] == tag[0] && program[record + 1] == tag[1]
                                              && program[record + 2] == tag[2] && program[record + 3] == tag[3])
                    return true;
            }

            return false;
        }

        foreach (var tag in RequiredTables)
        {
            if (!Has(tag))
                throw MissingTable("'" + tag + "'");
        }

        if (TrueTypeCollection.U32(program, 0) == PostscriptOutlines)
        {
            if (!Has("CFF ") && !Has("CFF2"))
                throw MissingTable("'CFF ' or 'CFF2'");
        }
        else if (!Has(TableTagNames.Glyf) || !Has(TableTagNames.Loca))
        {
            throw MissingTable("'glyf' or 'loca'");
        }
    }

    private static ArgumentException MissingTable(string tables) =>
        Refused("The font program has no " + tables + " table, which this library needs to draw with it.");

    private static ArgumentException Refused(string why, Exception inner = null) => new(why, "bytes", inner);
}
