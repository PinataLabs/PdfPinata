using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Fonts;
using PdfPinata.HarfBuzz;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   <see cref="TypographyTextShaper"/> and <see cref="HarfBuzzTextShaper"/> shaping the same runs
///   of the same faces, glyph by glyph. Where they agree the test is plain equality; where they do
///   not, the test pins the difference and names its cause, so that a Typography upgrade which
///   closes it fails here and the note comes out.
/// </summary>
/// <remarks>
///   The inputs are every font and text pair <c>HarfBuzzShapingTests</c> and
///   <c>DevanagariShapingTests</c> shape, plus Latin, the joining controls, and seeded random runs
///   of each script. Results are in <c>docs/specs/typography-font-programs.md</c>.
/// </remarks>
[TextShaperSensitive]
public class ShaperParityTests
{
    private const string Meem = "\u0645";
    private const string Ka = "\u0915";
    private const string Virama = "\u094D";
    private const string Ssa = "\u0937";
    private const string VowelI = "\u093F";
    private const string Conjunct = Ka + Virama + Ssa;
    private const string ArabicWord = "\u0645\u0631\u062D\u0628\u0627 \u0628\u0627\u0644\u0639\u0627\u0644\u0645 ";
    private const string DevanagariWord = "\u0939\u093F\u0928\u094D\u0926\u0940 \u092D\u093E\u0937\u093E ";

    private sealed record Case(string Name, string Face, string Text, XTextDirection Direction, string Script);

    private static Case Ltr(string name, string face, string text, string script) =>
        new(name, face, text, XTextDirection.LeftToRight, script);

    private static Case Rtl(string name, string face, string text, string script) =>
        new(name, face, text, XTextDirection.RightToLeft, script);

    private static readonly Case[] Cases =
    [
        Ltr("Latin AV", "lib", "AV", "latn"),
        Ltr("Latin To", "lib", "To", "latn"),
        Ltr("Latin Wave", "lib", "Wave", "latn"),
        Ltr("Latin Waverley", "lib", "Waverley", "latn"),
        Ltr("Latin abc", "lib", "abc", "latn"),
        Rtl("Latin abc right to left", "lib", "abc", "latn"),
        Ltr("Latin sentence", "lib", "The quick brown fox, AVAST To Waverley 123.", "latn"),
        Ltr("Latin fi and ffi", "lib", "office final fi ffl", "latn"),
        Ltr("Latin script null", "lib", "Waverley AV", null),
        Ltr("Latin digits and punctuation", "lib", "(1,234.50) - [x] \"q\" 'z'", "latn"),
        Ltr("Latin precomposed accents", "lib", "caf\u00E9 na\u00EFve", "latn"),
        Ltr("Latin decomposed accents", "lib", "cafe\u0301 nai\u0308ve", "latn"),
        Ltr("Latin spaces only", "lib", "   ", "latn"),
        Ltr("Latin bold face", "lib-b", "Waffle AVATAR fi ffl Tj", "latn"),
        Ltr("Latin italic face", "lib-i", "Waffle AVATAR fi ffl Tj", "latn"),
        Ltr("Latin bold italic face", "lib-bi", "Waffle AVATAR fi ffl Tj", "latn"),
        Ltr("Latin long", "lib", string.Concat(Enumerable.Repeat("Waverley To AV ", 12)), "latn"),
        Ltr("e and combining acute", "lib", "\u0065\u0301", "latn"),
        Ltr("surrogate pair", "lib", "\U0001F600", null),
        Rtl("Arabic in a face without Arabic", "lib", "\u0633\u0644\u0627\u0645", "arab"),
        Rtl("Arabic meem", "arab", Meem, "arab"),
        Rtl("Arabic two meems", "arab", Meem + Meem, "arab"),
        Rtl("Arabic three meems", "arab", Meem + Meem + Meem, "arab"),
        Rtl("Arabic salam", "arab", "\u0633\u0644\u0627\u0645", "arab"),
        Rtl("Arabic arabi, with marks", "arab", "\u0639\u0631\u0628\u064A", "arab"),
        Rtl("Arabic sentence", "arab", ArabicWord.Trim(), "arab"),
        Rtl("Arabic lam alef", "arab", "\u0644\u0627", "arab"),
        Rtl("Arabic harakat", "arab", "\u0628\u064E\u0628\u0651\u0650", "arab"),
        Rtl("Arabic script null", "arab", "\u0633\u0644\u0627\u0645", null),
        Rtl("Arabic ZWNJ", "arab", "\u0645\u200C\u0645", "arab"),
        Rtl("Arabic ZWJ", "arab", "\u0645\u200D\u0645", "arab"),
        Rtl("Arabic tatweel", "arab", "\u0645\u0640\u0640\u0645", "arab"),
        Rtl("Arabic-Indic digits", "arab", "\u0661\u0662\u0663", "arab"),
        Rtl("Arabic dotted letters", "arab", "\u0628\u062A\u062B\u062C\u062E\u0634\u0641\u0642", "arab"),
        Rtl("Arabic allah", "arab", "\u0627\u0644\u0644\u0647", "arab"),
        Rtl("Arabic long", "arab", string.Concat(Enumerable.Repeat(ArabicWord, 8)), "arab"),
        Ltr("Devanagari ka", "deva", Ka, "deva"),
        Ltr("Devanagari ssa", "deva", Ssa, "deva"),
        Ltr("Devanagari conjunct", "deva", Conjunct, "deva"),
        Ltr("Devanagari ka and vowel i", "deva", Ka + VowelI, "deva"),
        Ltr("Devanagari conjunct and vowel i", "deva", Conjunct + VowelI, "deva"),
        Ltr("Devanagari namaste", "deva", "\u0928\u092E\u0938\u094D\u0924\u0947", "deva"),
        Ltr("Devanagari three conjuncts", "deva", Conjunct + Conjunct + Conjunct, "deva"),
        Ltr("Devanagari hindi", "deva", "\u0939\u093F\u0928\u094D\u0926\u0940 \u092D\u093E\u0937\u093E \u0915\u094D\u0937\u0924\u094D\u0930\u093F\u092F", "deva"),
        Ltr("Devanagari script null", "deva", "\u0928\u092E\u0938\u094D\u0924\u0947", null),
        Ltr("Devanagari reph", "deva", "\u0930\u094D\u0915", "deva"),
        Ltr("Devanagari reph and vowel i", "deva", "\u0915\u0930\u094D\u092E\u093F", "deva"),
        Ltr("Devanagari nukta", "deva", "\u0915\u093C \u095E", "deva"),
        Ltr("Devanagari matras", "deva", "\u0915\u094B \u0915\u094C \u0915\u0940 \u0915\u0942 \u0915\u0943 \u0915\u0947 \u0915\u0948", "deva"),
        Ltr("Devanagari anusvara and chandrabindu", "deva", "\u0915\u0902 \u0915\u0901 \u0915\u0903", "deva"),
        Ltr("Devanagari trailing virama", "deva", "\u0915\u094D", "deva"),
        Ltr("Devanagari ZWJ and ZWNJ", "deva", "\u0915\u094D\u200D\u0937 \u0915\u094D\u200C\u0937", "deva"),
        Ltr("Devanagari triple conjunct", "deva", "\u0938\u094D\u0924\u094D\u0930", "deva"),
        Ltr("Devanagari digits and Latin", "deva", "\u0967\u0968\u0969 abc", "deva"),
        Ltr("Devanagari long", "deva", string.Concat(Enumerable.Repeat(DevanagariWord, 8)), "deva"),
    ];

    public static IEnumerable<string> CaseNames => Cases.Select(@case => @case.Name);

    private static ShapingFont Face(string kind)
    {
        // A styled file is a family with no regular face, which TypographyTextShaper loads
        // without naming a style.
        var (file, unitsPerEm, bold, italic) = kind switch
        {
            "lib" => ("LiberationSans-Regular.ttf", 2048, false, false),
            "lib-b" => ("LiberationSans-Bold.ttf", 2048, true, false),
            "lib-i" => ("LiberationSans-Italic.ttf", 2048, false, true),
            "lib-bi" => ("LiberationSans-BoldItalic.ttf", 2048, true, true),
            "arab" => ("NotoSansArabic-Regular.ttf", 1000, false, false),
            _ => ("NotoSansDevanagari-Regular.ttf", 1000, false, false),
        };

        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", file));
        return new ShapingFont(file, file, "ShaperParityTests/" + file,
            isBold: bold, isItalic: italic, 20, unitsPerEm, bytes);
    }

    private static (ShapedRun HarfBuzz, ShapedRun Typography) Both(
        string text, string face, XTextDirection direction, string script, string language = null)
    {
        var font = Face(face);
        using var harfBuzz = new HarfBuzzTextShaper();
        var typography = new TypographyTextShaper();

        return (harfBuzz.Shape(text.AsSpan(), font, direction, script, language),
            typography.Shape(text.AsSpan(), font, direction, script, language));
    }

    private static string Describe(ShapedRun run) => run is null
        ? "declined"
        : string.Join(" ", run.Glyphs.Select(glyph =>
            $"{glyph.GlyphId}@{glyph.Cluster}+{glyph.Advance}({glyph.OffsetX},{glyph.OffsetY})"));

    [Test]
    [MethodDataSource(nameof(CaseNames))]
    public void TheTwoShapersAgreeGlyphForGlyph(string name)
    {
        var @case = Cases.Single(candidate => candidate.Name == name);

        var (harfBuzz, typography) = Both(@case.Text, @case.Face, @case.Direction, @case.Script);

        harfBuzz.Should().NotBeNull();
        typography.Should().NotBeNull();
        Describe(typography).Should().Be(Describe(harfBuzz));
        typography.UnitsPerEm.Should().Be(harfBuzz.UnitsPerEm);
        typography.Direction.Should().Be(harfBuzz.Direction);
        typography.Width.Should().Be(harfBuzz.Width);
    }

    [Test]
    public void SeededRandomRunsAgreeExceptForFiveMarksWithNothingToCarryThem()
    {
        (string Face, string Script, XTextDirection Direction, int[] Pool)[] kinds =
        [
            ("arab", "arab", XTextDirection.RightToLeft,
                [..Enumerable.Range(0x0621, 0x2A), ..Enumerable.Range(0x0641, 0x0A), ..Enumerable.Range(0x064B, 9),
                    0x20, 0x200C, 0x200D, 0x0640, 0x0660, 0x0670, 0x06CC, 0x06A9]),
            ("deva", "deva", XTextDirection.LeftToRight,
                [..Enumerable.Range(0x0900, 0x80), 0x20, 0x200C, 0x200D]),
            ("lib", "latn", XTextDirection.LeftToRight,
                [..Enumerable.Range(0x20, 0x5F), ..Enumerable.Range(0xC0, 0x40), 0x0300, 0x0301, 0x0308, 0xFB01]),
        ];

        var random = new Random(12345);
        var differing = new List<string>();
        var total = 0;

        foreach (var kind in kinds)
        {
            for (var run = 0; run < 600; run++)
            {
                var text = string.Concat(Enumerable.Range(0, random.Next(1, 14))
                    .Select(_ => char.ConvertFromUtf32(kind.Pool[random.Next(kind.Pool.Length)])));

                var (harfBuzz, typography) = Both(text, kind.Face, kind.Direction, kind.Script);
                total++;

                if (Describe(harfBuzz) != Describe(typography))
                    differing.Add(text);
            }
        }

        total.Should().Be(1800);
        differing.Should().Equal(["\u0919\u0907\u097C\u092A\u095A\u0947\u094E\u0963\u0947\u0946"],
            "of 1800 runs, one differs: five vowel signs in a row after a letter. Typography draws "
            + "a second dotted circle for the sixth glyph where HarfBuzz draws none");
    }

    [Test]
    public void ManyVowelSignsWithNoBaseGetASecondDottedCircleFromTypography()
    {
        // Five vowel signs and no consonant. Both shapers put the dotted circle, glyph 789, in
        // front of the broken cluster. HarfBuzz draws it once. Typography inserts a second one
        // before the fifth sign after any base, consonant or circle: PinataLabs/Typography#231.
        const string orphans = "\u0947\u094E\u0963\u0947\u0946";

        var (harfBuzz, typography) = Both(orphans, "deva", XTextDirection.LeftToRight, "deva");

        harfBuzz.Glyphs.Count(glyph => glyph.GlyphId == 789).Should().Be(1);
        typography.Glyphs.Count(glyph => glyph.GlyphId == 789).Should().Be(2);
        typography.Glyphs.Select(glyph => glyph.Cluster).Should().Equal(harfBuzz.Glyphs.Select(glyph => glyph.Cluster).Append(0));
    }

    private const string MarathiAndHindi = "\u0915\u094D\u0937 \u0928\u092E\u0938\u094D\u0924\u0947 \u0932 \u0936";

    [Test]
    [Arguments("hi")]
    [Arguments("ne")]
    [Arguments("sa")]
    public void ALanguageWhoseFormsAreTheScriptDefaultsShapesTheSame(string language)
    {
        var (harfBuzz, typography) = Both(MarathiAndHindi, "deva", XTextDirection.LeftToRight, "deva", language);

        Describe(typography).Should().Be(Describe(harfBuzz));
    }

    [Test]
    public void MarathiAsksForLocalFormsOfLaAndShaWhichTypographyIsNeverToldAbout()
    {
        // HarfBuzz maps "mr" to the OpenType language system "MAR " and the face's locl feature
        // swaps in Marathi forms of the last two letters (glyphs 478 and 482 for 83 and 85).
        // TypographyTextShaper passes no language: Typography takes an OpenType language-system
        // tag and has no mapping from a BCP 47 one, so every run is shaped with the script
        // default. Turkish, Persian and Urdu agree only because these faces have no language-specific
        // forms to ask for.
        var (harfBuzz, typography) = Both(MarathiAndHindi, "deva", XTextDirection.LeftToRight, "deva", "mr");
        var (harfBuzzDefault, _) = Both(MarathiAndHindi, "deva", XTextDirection.LeftToRight, "deva");

        Describe(typography).Should().Be(Describe(harfBuzzDefault));
        Describe(harfBuzz).Should().NotBe(Describe(harfBuzzDefault));
        harfBuzz.Glyphs.Select(glyph => glyph.GlyphId).Should().Contain([478, 482]);
        typography.Glyphs.Select(glyph => glyph.GlyphId).Should().Contain([83, 85]);
    }

    [Test]
    [Arguments("Iii\u0130\u0131 fi", "lib", "latn", "tr", false)]
    [Arguments("\u0633\u0644\u0627\u0645 \u06CC\u06A9\u0647 \u0661\u0662\u0663 \u06F1\u06F2", "arab", "arab", "ar", true)]
    [Arguments("\u0633\u0644\u0627\u0645 \u06CC\u06A9\u0647 \u0661\u0662\u0663 \u06F1\u06F2", "arab", "arab", "fa", true)]
    [Arguments("\u0633\u0644\u0627\u0645 \u06CC\u06A9\u0647 \u0661\u0662\u0663 \u06F1\u06F2", "arab", "arab", "ur", true)]
    public void LatinAndArabicLanguagesAgreeBecauseTheseFacesHaveNothingLanguageSpecific(
        string text, string face, string script, string language, bool rightToLeft)
    {
        var direction = rightToLeft ? XTextDirection.RightToLeft : XTextDirection.LeftToRight;

        var (harfBuzz, typography) = Both(text, face, direction, script, language);

        Describe(typography).Should().Be(Describe(harfBuzz));
    }
}
