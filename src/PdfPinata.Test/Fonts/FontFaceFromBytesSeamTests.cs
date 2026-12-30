using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.HarfBuzz;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   A font face made from bytes (#669) where it meets the two seams that are set for the whole
///   process: a text shaper, which keeps a parsed copy of every face it is shown, and a font
///   fallback, which remembers what it decided for one.
/// </summary>
[TextShaperSensitive]
public class FontFaceFromBytesSeamTests
{
    private const ushort UnitsPerEm = 2048;

    private const string Kerned = "A face from bytes AVails To kern";
    private const string TwoHs = "HAVe bytes To Hand";

    [Test]
    [Arguments("Typography")]
    [Arguments("HarfBuzz")]
    public void AFontOfAFaceIsShapedAsTheResolvedFontOfTheSameFileIs(string shaper)
    {
        var ofFace = new XFont(XFontFace.FromBytes(LiberationSans()), 20);
        var resolved = Resolved("Arial", 20);
        var unshaped = DrawnText.MeasuredWidth(Kerned, ofFace);

        using var shaping = new OnlyFor(Shaper(shaper), Kerned);
        using var _ = SeamScope.TextShaper(shaping);

        var shaped = DrawnText.MeasuredWidth(Kerned, ofFace);
        shaped.Should().BeLessThan(unshaped, "measuring a font of a face goes through the shaper");
        shaped.Should().Be(DrawnText.MeasuredWidth(Kerned, resolved));
        DrawnText.ContentOf(DrawnText.Page(Kerned, ofFace))
            .Should().Be(DrawnText.ContentOf(DrawnText.Page(Kerned, resolved)));
    }

    [Test]
    [Arguments("Typography")]
    [Arguments("HarfBuzz")]
    public void FacesOfOneFamilyNameAreEachShapedFromTheirOwnBytes(string shaper)
    {
        const double size = 1000;
        var narrow = new XFont(XFontFace.FromBytes(LiberationSansWithH(1000)), size);
        var wide = new XFont(XFontFace.FromBytes(LiberationSansWithH(1500)), size);
        var shipped = Resolved(narrow.Name, size);

        using var shaping = new OnlyFor(Shaper(shaper), TwoHs);
        using var _ = SeamScope.TextShaper(shaping);

        var ofNarrow = DrawnText.MeasuredWidth(TwoHs, narrow);
        var ofWide = DrawnText.MeasuredWidth(TwoHs, wide);
        var ofShipped = DrawnText.MeasuredWidth(TwoHs, shipped);

        var shippedGlyphs = new TrueTypeGlyphs(LiberationSans());
        var shippedH = shippedGlyphs.AdvanceInThousandths(shippedGlyphs.GlyphIndexOf('H'));
        (ofWide - ofNarrow).Should().BeApproximately(2 * (Thousandths(1500) - Thousandths(1000)), 1e-6);
        (ofShipped - ofNarrow).Should().BeApproximately(2 * (shippedH - Thousandths(1000)), 1e-6);
        DrawnText.MeasuredWidth(TwoHs, narrow).Should().Be(ofNarrow, "asked again, it is still its own");
    }

    [Test]
    [Arguments("None")]
    [Arguments("Typography")]
    [Arguments("HarfBuzz")]
    public void AFaceNothingRefersToIsCollectedAndItsBytesWithIt(string shaper)
    {
        using var shaping = new OnlyFor(Shaper(shaper), Kerned);
        using var _ = SeamScope.TextShaper(shaping);

        var kept = XFontFace.FromBytes(LiberationSans());
        DrawAndSave(kept);
        var (face, program) = DrawAndSaveWithAFaceNothingKeeps(shaping);

        for (var attempt = 0; attempt < 10 && (face.IsAlive || program.IsAlive); attempt++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
            GC.WaitForPendingFinalizers();
        }

        face.IsAlive.Should().BeFalse("nothing in the process keeps a face its maker has let go of");
        program.IsAlive.Should().BeFalse("and nothing keeps its font program either");

        if (shaping.Shaper != null)
            FacesParsedBy(shaping.Shaper).Should().Be(1,
                "the shaper keeps what it parsed for the face still in use, and for that one alone");

        GC.KeepAlive(kept);
    }

    /// <remarks>
    ///   Not inlined, so that its locals are gone when it returns: a debug build keeps every local
    ///   of a method alive until the method ends.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Face, WeakReference Program) DrawAndSaveWithAFaceNothingKeeps(OnlyFor shaping)
    {
        var face = XFontFace.FromBytes(LiberationSansWithH(1400));
        DrawAndSave(face);
        return (new WeakReference(face), shaping.ProgramLastShown);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DrawAndSave(XFontFace face)
    {
        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            gfx.DrawString(Kerned, new XFont(face, 12), XBrushes.Black, new XPoint(20, 40));
            gfx.DrawString(Kerned, new XFont(face, 12, XFontStyle.BoldItalic), XBrushes.Black, new XPoint(20, 80));
            gfx.MeasureString(Kerned, new XFont(face, 30));
        }

        document.Save(new MemoryStream());
    }

    private static int FacesParsedBy(ITextShaper shaper)
    {
        var faces = shaper.GetType().GetField("_facesByFontFile", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException(
                        shaper.GetType().Name + " no longer keeps its parsed faces in _facesByFontFile.");

        return ((IEnumerable)faces.GetValue(shaper)).Cast<object>().Count();
    }

    [Test]
    public void ACharacterAFaceLacksIsDrawnFromTheFallbackFamily()
    {
        const string letter = "\u0638";
        var ofFace = new XFont(XFontFace.FromBytes(LiberationSans()), 20);
        var arabic = Resolved(PinnedFontResolver.ArabicFamilyName, 20);
        var missing = DrawnText.MeasuredWidth(letter, ofFace);

        using var _ = SeamScope.FontFallback(new Only(letter, PinnedFontResolver.ArabicFamilyName));

        DrawnText.MeasuredWidth(letter, ofFace).Should().Be(DrawnText.MeasuredWidth(letter, arabic))
            .And.NotBe(missing);
        DrawnText.Glyphs(DrawnText.Page(letter, ofFace)).Should().Equal(DrawnText.Glyphs(DrawnText.Page(letter, arabic)));
    }

    [Test]
    public void WhatOneFaceFallsBackToIsNotAnsweredForAnotherFaceOfItsName()
    {
        const string letters = "\u0634\u0635\u0636\u0637";
        const string fallbackFamily = "Face Fallback Probe";
        const double size = 1000;
        const ushort fallbackAdvance = 3000;

        var arabic = Asset("NotoSansArabic-Regular.ttf");

        var probe = letters.Aggregate(arabic,
            (font, letter) => new TrueTypeGlyphs(font).WithAdvanceOf(letter, fallbackAdvance));
        PinnedFontResolver.Register(fallbackFamily, probe);

        var lacking = new XFont(XFontFace.FromBytes(LiberationSans()), size);
        var covering = new XFont(
            XFontFace.FromBytes(new TrueTypeGlyphs(arabic).WithFamilyName(lacking.Name)), size);
        var resolved = Resolved(lacking.Name, size);
        covering.Name.Should().Be(resolved.Name);

        using var _ = SeamScope.FontFallback(new Only(letters, fallbackFamily));

        double WidthOf(int letter, XFont font) => DrawnText.MeasuredWidth(letters[letter].ToString(), font);
        double Own(int letter) =>
            DrawnText.MeasuredWidth(letters[letter].ToString(), Resolved(PinnedFontResolver.ArabicFamilyName, size));

        WidthOf(0, lacking).Should().Be(fallbackAdvance);
        WidthOf(0, covering).Should().Be(Own(0)).And.NotBe(fallbackAdvance);

        WidthOf(1, covering).Should().Be(Own(1)).And.NotBe(fallbackAdvance);
        WidthOf(1, lacking).Should().Be(fallbackAdvance);

        WidthOf(2, resolved).Should().Be(fallbackAdvance);
        WidthOf(2, covering).Should().Be(Own(2)).And.NotBe(fallbackAdvance);

        WidthOf(3, covering).Should().Be(Own(3)).And.NotBe(fallbackAdvance);
        WidthOf(3, resolved).Should().Be(fallbackAdvance);
    }

    private sealed class OnlyFor(ITextShaper shaper, params string[] mine) : ITextShaper, IDisposable
    {
        internal ITextShaper Shaper => shaper;

        internal WeakReference ProgramLastShown { get; private set; }

        public ShapedRun Shape(ReadOnlySpan<char> text, ShapingFont font, XTextDirection direction,
            string script, string language)
        {
            foreach (var candidate in mine)
            {
                if (!text.SequenceEqual(candidate.AsSpan()))
                    continue;

                MemoryMarshal.TryGetArray(font.Bytes, out var program).Should().BeTrue();
                ProgramLastShown = new WeakReference(program.Array);
                return shaper?.Shape(text, font, direction, script, language);
            }

            return null;
        }

        public void Dispose() => (shaper as IDisposable)?.Dispose();
    }

    private sealed class Only(string letters, string family) : IFontFallback
    {
        public IEnumerable<string> FamiliesFor(int codePoint, bool isBold, bool isItalic) =>
            codePoint <= char.MaxValue && letters.Contains((char)codePoint) ? [family] : null;
    }

    private static ITextShaper Shaper(string name) => name switch
    {
        "Typography" => new TypographyTextShaper(),
        "HarfBuzz" => new HarfBuzzTextShaper(),
        _ => null
    };

    private static byte[] Asset(string file) =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("Fonts", file));

    private static byte[] LiberationSans() => Asset("LiberationSans-Regular.ttf");

    private static byte[] LiberationSansWithH(ushort advance) =>
        new TrueTypeGlyphs(LiberationSans()).WithAdvanceOf('H', advance);

    private static double Thousandths(ushort advance) => advance * 1000.0 / UnitsPerEm;

    private static XFont Resolved(string family, double size) =>
        new(family, size, XFontStyle.Regular, new XPdfFontOptions(PdfFontEncoding.Unicode));
}
