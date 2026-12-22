using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Rendering;

namespace PdfPinata.Test.Interpreter;

/// <summary>
/// Colour management that does no colour science and counts what it is asked, so that a test can
/// say which profile a colour went through, under which intent, and in how many calls.
/// </summary>
/// <remarks>
/// A colour comes out as nothing a device space would make of it: red is its last component,
/// green its first, and blue says the intent, 0.25 for the default and an eighth more for each
/// after it. So a test reads off a fill both that the profile was applied and under what.
/// </remarks>
internal sealed class FakeColorManagement : PageColorManagement
{
    /// <summary>Every converter asked for, in order.</summary>
    public List<(PageColorProfile Profile, PageRenderingIntent Intent)> Created { get; } = [];

    /// <summary>How many colours each call to a converter was handed, in order.</summary>
    public List<int> Runs { get; } = [];

    /// <summary>Profiles whose colours come back as they went in, as sRGB's do.</summary>
    public Func<PageColorProfile, bool> IsIdentity { get; init; } = _ => false;

    /// <summary>What making a converter does in place of answering one.</summary>
    public Func<PageColorProfile, PageColorConverter> Create { get; init; }

    /// <summary>Thrown by every conversion after this many calls, or null for none.</summary>
    public int? ThrowsAfterRuns { get; init; }

    public PageColorProfile DefaultCmyk { get; init; }

    public Func<PageColorProfile> AskedForDefaultCmyk { get; init; }

    /// <summary>The output profile it names, or null for sRGB. What its converters answer is the same either way.</summary>
    public PageColorProfile Output { get; init; }

    public override PageColorProfile OutputProfile => Output;

    /// <summary>What it answers as <see cref="PageColorManagement.Unproofed"/>, or null for itself.</summary>
    public PageColorManagement WithoutPress { get; init; }

    public override PageColorManagement Unproofed => WithoutPress ?? this;

    public override PageColorProfile DefaultCmykProfile => AskedForDefaultCmyk != null ? AskedForDefaultCmyk() : DefaultCmyk;

    public override PageColorConverter CreateConverter(PageColorProfile source, PageRenderingIntent intent)
    {
        Created.Add((source, intent));
        return Create != null ? Create(source) : new Converter(this, source.ComponentCount, intent, IsIdentity(source));
    }

    /// <summary>The blue every colour converted under an intent comes out with.</summary>
    public static double BlueOf(PageRenderingIntent intent) => 0.25 + 0.125 * (int)intent;

    private sealed class Converter(FakeColorManagement owner, int n, PageRenderingIntent intent, bool identity)
        : PageColorConverter
    {
        public override void Convert(ReadOnlySpan<float> components, Span<float> rgb)
        {
            if (owner.Runs.Count >= owner.ThrowsAfterRuns)
                throw new InvalidOperationException("The fake converts no more.");

            owner.Runs.Add(components.Length / n);
            for (int from = 0, to = 0; from < components.Length; from += n, to += 3)
            {
                if (identity)
                {
                    rgb[to] = components[from];
                    rgb[to + 1] = components[from + (n == 1 ? 0 : 1)];
                    rgb[to + 2] = components[from + (n == 1 ? 0 : 2)];
                }
                else
                {
                    rgb[to] = components[from + n - 1];
                    rgb[to + 1] = components[from];
                    rgb[to + 2] = (float)BlueOf(intent);
                }
            }
        }
    }
}

/// <summary>Bytes with an ICC header and nothing after it, which is all page rendering itself reads of a profile.</summary>
internal static class FakeProfile
{
    public const string Gray = "GRAY";
    public const string Rgb = "RGB ";
    public const string Cmyk = "CMYK";

    /// <param name="space">The data colour space the header names.</param>
    /// <param name="marker">A byte after the header, so that two profiles of one space are different bytes.</param>
    /// <param name="profileClass">The profile class the header names.</param>
    public static byte[] Bytes(string space, byte marker = 0, string profileClass = "prtr")
    {
        var bytes = new byte[132];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bytes.Length);
        Encoding.ASCII.GetBytes(profileClass, bytes.AsSpan(12));
        Encoding.ASCII.GetBytes(space, bytes.AsSpan(16));
        Encoding.ASCII.GetBytes("acsp", bytes.AsSpan(36));
        bytes[128] = marker;
        return bytes;
    }

    public static PageColorProfile Of(string space, byte marker = 0) => PageColorProfile.Read(Bytes(space, marker));

    /// <summary>
    /// A profile stream of the document, with the <c>/N</c> its space has unless another is given.
    /// For a page that is saved and read back.
    /// </summary>
    public static PdfDictionary Stream(PdfDocument document, byte[] profile, int? n = null, string alternate = null)
    {
        n ??= profile.Length < 20 ? 3 : Encoding.ASCII.GetString(profile, 16, 4) switch { Gray => 1, Rgb => 3, _ => 4 };
        var entries = new List<(string, object)> { ("/N", n.Value.ToString()) };
        if (alternate != null)
            entries.Add(("/Alternate", alternate));
        return Drawn.Stream(document, profile, entries.ToArray());
    }

    /// <summary>Names the resources' <c>/Cs1</c> as an ICCBased space of a profile.</summary>
    public static void AddSpace(PdfDocument document, PdfDictionary resources, byte[] profile, int? n = null,
        string alternate = null, string name = "/Cs1") =>
        Drawn.Add(document, resources, "/ColorSpace", name,
            new PdfArray(document, new PdfName("/ICCBased"), Stream(document, profile, n, alternate).Reference));

    /// <summary>Gives the document one output intent of a profile.</summary>
    public static void SetOutputIntent(PdfDocument document, byte[] profile)
    {
        var intent = Drawn.Object(document, ("/Type", "/OutputIntent"), ("/S", "/GTS_PDFX"),
            ("/DestOutputProfile", Stream(document, profile)));
        document.Internals.Catalog.Elements["/OutputIntents"] = new PdfArray(document, intent.Reference);
    }
}
