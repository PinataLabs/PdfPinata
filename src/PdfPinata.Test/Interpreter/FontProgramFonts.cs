using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using PdfPinata.Pdf;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Font dictionaries written by hand around a CFF font program embedded as <c>/FontFile3</c> or a
/// Type 1 font program embedded as <c>/FontFile</c>, and the font programs cut to the form a PDF
/// holds them in.
/// </summary>
/// <remarks>
/// Shared: <c>PdfPinata.Rendering.Skia.Tests</c> links this file, so the pages it compares with
/// Ghostscript are built as the interpreter's tests build theirs.
/// </remarks>
internal static class FontProgramFonts
{
    /// <summary>
    /// The <c>CFF </c> table of an OpenType file, bare: what a <c>/FontFile3</c> of subtype
    /// <c>/Type1C</c> holds.
    /// </summary>
    public static byte[] CffTableOf(byte[] openType)
    {
        var tables = BinaryPrimitives.ReadUInt16BigEndian(openType.AsSpan(4));
        for (var table = 0; table < tables; table++)
        {
            var record = openType.AsSpan(12 + 16 * table, 16);
            if (!record.Slice(0, 4).SequenceEqual("CFF "u8))
                continue;

            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(record.Slice(8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(record.Slice(12));
            return openType.AsSpan(offset, length).ToArray();
        }

        throw new InvalidDataException("The font has no CFF table.");
    }

    /// <summary>
    /// A PFB file without the six-byte header of each of its segments, which is how a
    /// <c>/FontFile</c> stream holds a Type 1 font, and the lengths of its three parts: the clear
    /// text, the encrypted part and the trailer of zeros.
    /// </summary>
    public static (byte[] Program, int Length1, int Length2, int Length3) FontFileOf(byte[] pfb)
    {
        var program = new MemoryStream();
        var lengths = new int[3];
        var part = 0;
        for (var at = 0; pfb[at + 1] != 3;)
        {
            // Type 1 is text and type 2 is binary. The trailer is text again, after the binary part.
            var binary = pfb[at + 1] == 2;
            if (binary != (part == 1))
                part++;
            var length = BinaryPrimitives.ReadInt32LittleEndian(pfb.AsSpan(at + 2));
            program.Write(pfb, at + 6, length);
            lengths[part] += length;
            at += 6 + length;
        }

        return (program.ToArray(), lengths[0], lengths[1], lengths[2]);
    }

    /// <summary>A simple Type 1 font over a CFF font program, with every code one width.</summary>
    /// <param name="document">The document.</param>
    /// <param name="program">The font program.</param>
    /// <param name="subtype">The stream's <c>/Subtype</c>: <c>/Type1C</c> for a bare CFF font, <c>/OpenType</c> for one in an OpenType file.</param>
    /// <param name="encoding">The <c>/Encoding</c>, or null for none.</param>
    /// <param name="width">How wide every code is, in thousandths.</param>
    /// <param name="flags">The descriptor's <c>/Flags</c>: 32 nonsymbolic, 4 symbolic.</param>
    public static PdfDictionary SimpleCff(PdfDocument document, byte[] program, string subtype, PdfItem encoding,
        int width = 600, int flags = 32)
    {
        var file = Stream(document, program);
        file.Elements.SetName("/Subtype", subtype);
        return Simple(document, "/Type1", Descriptor(document, "/FontFile3", file, flags), encoding, width);
    }

    /// <summary>
    /// A simple TrueType font over an OpenType font program with TrueType outlines, embedded as a
    /// <c>/FontFile3</c> of subtype <c>/OpenType</c>, with every code one width.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="program">The font program.</param>
    /// <param name="encoding">The <c>/Encoding</c>, or null for none.</param>
    /// <param name="width">How wide every code is, in thousandths.</param>
    /// <param name="flags">The descriptor's <c>/Flags</c>: 32 nonsymbolic, 4 symbolic.</param>
    public static PdfDictionary SimpleOpenTypeTrueType(PdfDocument document, byte[] program, PdfItem encoding,
        int width = 600, int flags = 32)
    {
        var file = Stream(document, program);
        file.Elements.SetName("/Subtype", "/OpenType");
        return Simple(document, "/TrueType", Descriptor(document, "/FontFile3", file, flags), encoding, width);
    }

    /// <summary>A simple Type 1 font over a Type 1 font program, with every code one width.</summary>
    /// <param name="document">The document.</param>
    /// <param name="fontFile">The font program and its three lengths, as <see cref="FontFileOf"/> answers them.</param>
    /// <param name="encoding">The <c>/Encoding</c>, or null for none.</param>
    /// <param name="width">How wide every code is, in thousandths.</param>
    /// <param name="flags">The descriptor's <c>/Flags</c>: 32 nonsymbolic, 4 symbolic.</param>
    public static PdfDictionary SimpleType1(PdfDocument document, (byte[] Program, int Length1, int Length2, int Length3) fontFile,
        PdfItem encoding, int width = 750, int flags = 32)
    {
        var file = Stream(document, fontFile.Program);
        file.Elements.SetInteger("/Length1", fontFile.Length1);
        file.Elements.SetInteger("/Length2", fontFile.Length2);
        file.Elements.SetInteger("/Length3", fontFile.Length3);
        return Simple(document, "/Type1", Descriptor(document, "/FontFile", file, flags), encoding, width);
    }

    /// <summary>
    /// A Type 0 font with the <c>Identity-H</c> CMap whose descendant is a <c>CIDFontType0</c>
    /// over a CFF font program, with every CID one width.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="program">The font program.</param>
    /// <param name="subtype">The stream's <c>/Subtype</c>: <c>/CIDFontType0C</c> for a bare CFF font, <c>/OpenType</c> for one in an OpenType file.</param>
    /// <param name="width">How wide every CID is, in thousandths.</param>
    /// <param name="cidToGidMap">
    /// The glyph of each CID, or null for none. Given, the descendant is a <c>CIDFontType2</c>
    /// with that <c>/CIDToGIDMap</c>, a font that ISO 32000-1 gives a TrueType program and that
    /// files give a CFF one too.
    /// </param>
    public static PdfDictionary CompositeCff(PdfDocument document, byte[] program, string subtype, int width = 600,
        ushort[] cidToGidMap = null)
    {
        var file = Stream(document, program);
        file.Elements.SetName("/Subtype", subtype);

        var descendant = new PdfDictionary(document);
        descendant.Elements.SetName("/Type", "/Font");
        descendant.Elements.SetName("/Subtype", cidToGidMap == null ? "/CIDFontType0" : "/CIDFontType2");
        if (cidToGidMap != null)
        {
            var map = new byte[2 * cidToGidMap.Length];
            for (var cid = 0; cid < cidToGidMap.Length; cid++)
                BinaryPrimitives.WriteUInt16BigEndian(map.AsSpan(2 * cid), cidToGidMap[cid]);
            descendant.Elements["/CIDToGIDMap"] = Stream(document, map).Reference;
        }

        descendant.Elements.SetName("/BaseFont", "/Embedded");
        descendant.Elements["/CIDSystemInfo"] = new PdfLiteral("<< /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>");
        descendant.Elements.SetInteger("/DW", width);
        descendant.Elements["/FontDescriptor"] = Descriptor(document, "/FontFile3", file, 4).Reference;
        document.Internals.AddObject(descendant);

        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", "/Type0");
        font.Elements.SetName("/BaseFont", "/Embedded");
        font.Elements.SetName("/Encoding", "/Identity-H");
        font.Elements["/DescendantFonts"] = new PdfArray(document, descendant.Reference);
        return font;
    }

    /// <summary>The code of each character of a string as a CMap of <c>Identity-H</c> reads it: four hex digits each.</summary>
    public static string Hex(string text) =>
        string.Concat(text.Select(character => ((int)character).ToString("X4")));

    private static PdfDictionary Simple(PdfDocument document, string subtype, PdfDictionary descriptor, PdfItem encoding, int width)
    {
        var font = new PdfDictionary(document);
        font.Elements.SetName("/Type", "/Font");
        font.Elements.SetName("/Subtype", subtype);
        font.Elements.SetName("/BaseFont", "/Embedded");
        font.Elements.SetInteger("/FirstChar", 0);
        font.Elements.SetInteger("/LastChar", 255);
        font.Elements["/Widths"] = new PdfArray(document, Enumerable.Repeat((PdfItem)new PdfReal(width), 256).ToArray());
        if (encoding != null)
            font.Elements["/Encoding"] = encoding;
        font.Elements["/FontDescriptor"] = descriptor.Reference;
        return font;
    }

    private static PdfDictionary Stream(PdfDocument document, byte[] program)
    {
        var file = new PdfDictionary(document);
        file.CreateStream(program);
        document.Internals.AddObject(file);
        return file;
    }

    // The numbers are no font's in particular. Ghostscript wants them there and draws from the
    // font program whatever they say.
    private static PdfDictionary Descriptor(PdfDocument document, string key, PdfDictionary file, int flags)
    {
        var descriptor = new PdfDictionary(document);
        descriptor.Elements.SetName("/Type", "/FontDescriptor");
        descriptor.Elements.SetName("/FontName", "/Embedded");
        descriptor.Elements.SetInteger("/Flags", flags);
        descriptor.Elements["/FontBBox"] = new PdfLiteral("[-200 -300 1200 1000]");
        descriptor.Elements.SetInteger("/ItalicAngle", 0);
        descriptor.Elements.SetInteger("/Ascent", 800);
        descriptor.Elements.SetInteger("/Descent", -200);
        descriptor.Elements.SetInteger("/CapHeight", 700);
        descriptor.Elements.SetInteger("/StemV", 80);
        descriptor.Elements[key] = file.Reference;
        document.Internals.AddObject(descriptor);
        return descriptor;
    }
}
