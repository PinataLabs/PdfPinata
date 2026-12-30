using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using PinataLabs.Typography.Unicode;
using TypographyFont = PinataLabs.Typography.Font;
using TypographyFontCollection = PinataLabs.Typography.FontCollection;
using TypographyInvalidFontFileException = PinataLabs.Typography.InvalidFontFileException;
using TypographyShaper = PinataLabs.Typography.TextShaper;
using TypographyShapingOptions = PinataLabs.Typography.ShapingOptions;
using TypographyTextDirection = PinataLabs.Typography.TextDirection;

namespace PdfPinata.Fonts;

/// <summary>
/// Shapes text with <c>PinataLabs.Typography</c>, which runs the face's own <c>GSUB</c> and
/// <c>GPOS</c> tables in managed code: Arabic letters join, Devanagari reorders, Latin kerns and
/// ligates, and no native library is loaded. It is the shaper for Blazor WebAssembly and Unity,
/// where <c>PdfPinata.HarfBuzz</c> cannot go.
/// </summary>
/// <remarks>
/// <para>
/// Register it once, before anything draws:
/// <code>GlobalFontSettings.TextShaper = new TypographyTextShaper();</code>
/// </para>
/// <para>
/// <b>It is never the default.</b> A registered shaper changes the glyphs of documents that
/// already render, and two defects open in Typography are reason to make that a choice. A nested
/// lookup has no operation budget, so a hostile font can make shaping run for as long as it likes
/// (PinataLabs/Typography#209), and a context lookup steps wrongly in some fonts
/// (PinataLabs/Typography#206). Register it for fonts you trust.
/// </para>
/// <para>
/// A face that cannot be parsed, or a run it cannot shape, is declined with null, and the caller
/// draws it one character to one glyph as if no shaper were registered. A face is parsed once and
/// kept for as long as the bytes it was parsed from are, so the face of an
/// <see cref="PdfPinata.Drawing.XFontFace"/> that has been collected is not kept here. A parsed
/// face holds no state that changes, so runs shape on any number of threads at once.
/// </para>
/// <para>
/// The language is not passed on. Typography takes an OpenType language-system tag and offers no
/// mapping from a BCP 47 one, so a run is shaped with the default language system of its script.
/// </para>
/// </remarks>
public sealed class TypographyTextShaper : ITextShaper
{
    // Lazy so that GetValue's factory, which may run on several threads at once, parses a face
    // exactly once. A null value is a face that failed to load, kept so it is not reparsed per run.
    private readonly ConditionalWeakTable<object, Lazy<TypographyFont>> _facesByFontFile = new();

    private static readonly Lazy<Dictionary<string, ScriptClass>> Scripts = new(BuildScripts);

    /// <inheritdoc/>
    public ShapedRun Shape(ReadOnlySpan<char> text, ShapingFont font, XTextDirection direction,
        string script, string language)
    {
        ArgumentNullException.ThrowIfNull(font);

        if (text.Length == 0)
            return ShapedRun.Empty(font.UnitsPerEm, direction);

        var face = _facesByFontFile.GetValue(
            FontFileOf(font),
            _ => new Lazy<TypographyFont>(() => Load(font), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        if (face is null)
            return null;

        var options = new TypographyShapingOptions
        {
            Direction = direction == XTextDirection.RightToLeft
                ? TypographyTextDirection.RightToLeft
                : TypographyTextDirection.LeftToRight,
            Script = script is not null && Scripts.Value.TryGetValue(script, out var scriptClass)
                ? scriptClass
                : null,
        };

        var shaped = TypographyShaper.Shape(face, text, options);

        var glyphs = new ShapedGlyph[shaped.Length];
        for (var idx = 0; idx < glyphs.Length; idx++)
        {
            var glyph = shaped[idx];
            glyphs[idx] = new ShapedGlyph(glyph.GlyphId, glyph.Cluster, glyph.XAdvance, glyph.XOffset, glyph.YOffset);
        }

        return new ShapedRun(glyphs, font.UnitsPerEm, direction);
    }

    private static object FontFileOf(ShapingFont font) =>
        MemoryMarshal.TryGetArray(font.Bytes, out var file) && file.Array != null ? file.Array : font;

    private static TypographyFont Load(ShapingFont font)
    {
        try
        {
            using var stream = new MemoryStream(font.Bytes.ToArray(), writable: false);
            var family = new TypographyFontCollection().Add(stream);
            return family.CreateFont(font.UnitsPerEm);
        }
        catch (Exception exception) when (exception is TypographyInvalidFontFileException or EndOfStreamException)
        {
            // Typography documents the first for bad data. A file cut short surfaces as the
            // second, from the stream reader beneath it.
            return null;
        }
    }

    private static Dictionary<string, ScriptClass> BuildScripts()
    {
        var map = new Dictionary<string, ScriptClass>(StringComparer.OrdinalIgnoreCase);
        foreach (ScriptClass script in Enum.GetValues(typeof(ScriptClass)))
            map[script.GetIso15924Code()] = script;

        return map;
    }
}
