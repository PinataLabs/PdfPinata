using System;
using System.IO;
using PdfPinata.Pdf;
using PdfPinata.Rendering.ImagePastel;
using PinataLabs.ImagePastel.ColorManagement;

namespace PdfPinata.Rendering.Skia.Tests.Helpers;

/// <summary>ICC profiles, and the places a document puts one.</summary>
internal static class Profiles
{
    /// <summary>The CMYK profile the engine package carries.</summary>
    public static byte[] Fogra39 { get; } = IccColorManagement.Fogra39Coated.Data.ToArray();

    /// <summary>An RGB profile whose colours are plainly not sRGB's: a wider gamut and a gamma of 2.2.</summary>
    public static byte[] AdobeRgb { get; } = IccProfileFactory.CreateAdobeRgbCompatible().ToByteArray();

    /// <summary>sRGB as the engine writes it.</summary>
    public static byte[] Srgb { get; } = IccProfileFactory.CreateSrgb().ToByteArray();

    /// <summary>A gray profile with no curve, so half is far lighter than DeviceGray's.</summary>
    public static byte[] LinearGray { get; } = IccProfileFactory.CreateGray(IccToneCurve.Gamma(1)).ToByteArray();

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
