using System;
using System.IO;
using System.Runtime.InteropServices;
using ImageMagick;
using PdfPinata.Rendering.ImagePastel;

namespace PdfPinata.Rendering.Skia.Tests.Helpers;

/// <summary>
/// Ghostscript, through Magick.NET: what a rendered page is compared with. Configured as
/// <c>PdfPinata.Test</c>'s <c>GhostscriptSetup</c> is, and rasterizing at a resolution the test
/// names rather than one chosen for it.
/// </summary>
/// <remarks>
/// On Windows the Ghostscript.NativeAssets package supplies <c>gsdll64.dll</c>, which ImageMagick
/// loads in process once it is told the directory. Elsewhere ImageMagick runs the system's
/// <c>gs</c>, so the directory is left alone there.
/// <para>
/// Ghostscript draws DeviceCMYK through a profile of its own, close to SWOP, which is not the
/// FOGRA39 that <see cref="IccColorManagement.Default"/> draws it through. So that the two can be
/// compared like for like it is told to use the same file, for every test of this project.
/// </para>
/// </remarks>
internal static class Ghostscript
{
    public static void Configure()
    {
        DrawDeviceCmykThroughFogra39();
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        var fileName = RuntimeInformation.OSArchitecture == Architecture.X86 ? "gsdll32.dll" : "gsdll64.dll";
        var runtime = RuntimeInformation.OSArchitecture == Architecture.X86 ? "win-x86" : "win-x64";
        foreach (var candidate in new[]
                 {
                     AppContext.BaseDirectory,
                     Path.Combine(AppContext.BaseDirectory, "runtimes", runtime, "native")
                 })
        {
            if (File.Exists(Path.Combine(candidate, fileName)))
            {
                MagickNET.SetGhostscriptDirectory(candidate);
                return;
            }
        }
    }

    private static string _fogra39;

    /// <summary>
    /// Hands Ghostscript <c>-sDefaultCMYKProfile</c> through <c>GS_OPTIONS</c>, which it reads each
    /// time it starts: Magick.NET has no way to pass it an argument.
    /// </summary>
    /// <remarks>
    /// The variable is set through the C runtime. Ghostscript reads it with <c>getenv</c>, in
    /// process on Windows and in a <c>gs</c> ImageMagick starts elsewhere, and neither sees what
    /// <see cref="Environment.SetEnvironmentVariable(string, string)"/> sets: on Windows that
    /// changes the process's block and not the runtime's copy of it, and elsewhere it changes
    /// .NET's own copy alone.
    /// </remarks>
    private static void DrawDeviceCmykThroughFogra39()
    {
        _fogra39 = Path.Combine(AppContext.BaseDirectory, "FOGRA39L_coated.icc");
        File.WriteAllBytes(_fogra39, IccColorManagement.Fogra39Coated.Data.ToArray());
        SetOptions(Option("-sDefaultCMYKProfile=", _fogra39));
    }

    private static string ProfileOption(string name, byte[] profile)
    {
        if (profile == null)
            return "";

        var path = Path.Combine(AppContext.BaseDirectory, "profile-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(profile))[..16] + ".icc");
        File.WriteAllBytes(path, profile);
        return " " + Option(name, path);
    }

    private static string Option(string name, string path)
    {
        var option = name + path;
        return option.Contains(' ') ? '"' + option + '"' : option;
    }

    private static void SetOptions(string options)
    {
        var failed = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? CRuntime._putenv_s("GS_OPTIONS", options)
            : CRuntime.setenv("GS_OPTIONS", options, 1);
        if (failed != 0)
            throw new InvalidOperationException("GS_OPTIONS could not be set, so Ghostscript would draw through profiles of its own.");
    }

    private static class CRuntime
    {
        [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int _putenv_s(string name, string value);

        [DllImport("libc", CharSet = CharSet.Ansi)]
        internal static extern int setenv(string name, string value, int overwrite);
    }

    /// <summary>
    /// The first page of a PDF, rasterized at <paramref name="dpi"/> onto white, as RGB bytes.
    /// </summary>
    /// <remarks>
    /// The colour space is asked for. Left to itself, ImageMagick rasterizes a page that paints in
    /// CMYK with Ghostscript's CMYK device, and its inks would then be read here as red, green and
    /// blue. A test that names an output or a proof profile changes what every rasterization running beside
    /// it draws, which <see cref="RasterizingAttribute"/> rules out.
    /// </remarks>
    public static Raster Rasterize(byte[] pdf, double dpi, byte[] outputProfile = null, byte[] proofProfile = null)
    {
        if (outputProfile == null && proofProfile == null)
            return Rasterize(pdf, dpi);

        SetOptions(Option("-sDefaultCMYKProfile=", _fogra39)
                   + ProfileOption("-sOutputICCProfile=", outputProfile) + ProfileOption("-sProofProfile=", proofProfile));
        try
        {
            return Rasterize(pdf, dpi);
        }
        finally
        {
            SetOptions(Option("-sDefaultCMYKProfile=", _fogra39));
        }
    }

    private static Raster Rasterize(byte[] pdf, double dpi)
    {
        var settings = new MagickReadSettings
        {
            Density = new Density(dpi, dpi),
            BackgroundColor = MagickColors.White,
            ColorSpace = ColorSpace.sRGB,
            FrameIndex = 0,
            FrameCount = 1
        };

        using var image = new MagickImage(pdf, settings);
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaOption.Remove);
        using var pixels = image.GetPixels();
        return new Raster((int)image.Width, (int)image.Height, pixels.ToByteArray(PixelMapping.RGB));
    }
}
