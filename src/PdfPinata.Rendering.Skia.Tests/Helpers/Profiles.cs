using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;
using PdfPinata.Rendering.ImagePastel;
using PinataLabs.ImagePastel.ColorManagement;
using PinataLabs.ImagePastel.ColorSpaces;
using PinataLabs.ImagePastel.ColorSpaces.Conversion;

namespace PdfPinata.Rendering.Skia.Tests.Helpers;

/// <summary>ICC profiles, and the places a document puts one.</summary>
internal static class Profiles
{
    /// <summary>The CMYK profile the engine package carries.</summary>
    public static byte[] Fogra39 { get; } = IccColorManagement.Fogra39Coated.Data.ToArray();

    /// <summary>FOGRA39's press in a profile that is not the same bytes: its description names another.</summary>
    public static byte[] Fogra39ByAnotherName()
    {
        var bytes = (byte[])Fogra39.Clone();
        "FOGRA00"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("FOGRA39"u8)));
        return bytes;
    }

    /// <summary>FOGRA39 with the curve cyan goes in through turned round, so that full cyan is drawn as none.</summary>
    public static byte[] Fogra39WithCyanInverted()
    {
        var bytes = (byte[])Fogra39.Clone();
        // The A2B tags share one 'mft2' table, whose first input curve begins 52 bytes in. A curve has
        // as many 16-bit entries as byte 48 says.
        var table = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(bytes.AsSpan().IndexOf("A2B0"u8) + 4));
        var entries = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(table + 48));
        MemoryMarshal.Cast<byte, ushort>(bytes.AsSpan(table + 52, entries * 2)).Reverse();
        return bytes;
    }

    /// <summary>An RGB profile whose colours are plainly not sRGB's: a wider gamut and a gamma of 2.2.</summary>
    public static byte[] AdobeRgb { get; } = IccProfileFactory.CreateAdobeRgbCompatible().ToByteArray();

    /// <summary>sRGB as the engine writes it.</summary>
    public static byte[] Srgb { get; } = IccProfileFactory.CreateSrgb().ToByteArray();

    /// <summary>A gray profile with no curve, so half is far lighter than DeviceGray's.</summary>
    public static byte[] LinearGray { get; } = IccProfileFactory.CreateGray(IccToneCurve.Gamma(1)).ToByteArray();

    /// <summary>An RGB profile of Display P3's primaries and white, and the curve given.</summary>
    public static PageColorProfile WideRgb(IccToneCurve curve) => PageColorProfile.Read(IccProfileFactory.CreateRgb(
        new RgbPrimariesChromaticityCoordinates(new CieXyChromaticityCoordinates(0.68f, 0.32f),
            new CieXyChromaticityCoordinates(0.265f, 0.69f), new CieXyChromaticityCoordinates(0.15f, 0.06f)),
        new CieXyChromaticityCoordinates(0.3127f, 0.329f), curve).ToByteArray());

    /// <summary>
    /// An RGB profile whose curves are tables, and whose colours are not sRGB's: the core's own
    /// sRGB profile with the red and the green primary changed over.
    /// </summary>
    public static PageColorProfile TabledRgb()
    {
        var bytes = SrgbMicro();
        var red = bytes.AsSpan().IndexOf("rXYZ"u8);
        var green = bytes.AsSpan().IndexOf("gXYZ"u8);
        bytes[red] = (byte)'g';
        bytes[green] = (byte)'r';
        return PageColorProfile.Read(bytes);
    }

    /// <summary>The sRGB profile the core library gives a PDF/A document that names none.</summary>
    public static byte[] SrgbMicro()
    {
        using var stream = typeof(PdfDocument).Assembly.GetManifestResourceStream("PdfPinata.sRGB-v2-micro.icc")
                           ?? throw new InvalidOperationException("The core library no longer embeds sRGB-v2-micro.icc under that name.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>An ICCBased colour space of a profile, with the <c>/N</c> and <c>/Alternate</c> its components give.</summary>
    public static PdfArray IccBased(PdfDocument document, byte[] profile, int components)
    {
        var stream = new PdfDictionary(document);
        stream.CreateStream(profile);
        stream.Elements.SetInteger("/N", components);
        stream.Elements.SetName("/Alternate", components switch { 1 => "/DeviceGray", 3 => "/DeviceRGB", _ => "/DeviceCMYK" });
        document.Internals.AddObject(stream);
        return new PdfArray(document, new PdfName("/ICCBased"), stream.Reference);
    }

    /// <summary>Gives the document one output intent, of a CMYK profile.</summary>
    public static void SetCmykOutputIntent(PdfDocument document, byte[] profile)
    {
        var stream = new PdfDictionary(document);
        stream.CreateStream(profile);
        stream.Elements.SetInteger("/N", 4);
        document.Internals.AddObject(stream);

        var intent = new PdfDictionary(document);
        intent.Elements.SetName("/Type", "/OutputIntent");
        intent.Elements.SetName("/S", "/GTS_PDFX");
        intent.Elements.SetString("/OutputConditionIdentifier", "FOGRA39");
        intent.Elements["/DestOutputProfile"] = stream.Reference;
        document.Internals.AddObject(intent);
        document.Internals.Catalog.Elements["/OutputIntents"] = new PdfArray(document, intent.Reference);
    }
}
