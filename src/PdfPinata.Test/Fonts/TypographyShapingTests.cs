using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Fonts;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   <see cref="TypographyTextShaper"/> against real faces: that it shapes, that it declines what
///   it cannot, and that a document drawn through it says what its glyphs mean. How it compares
///   with HarfBuzz is <c>ShaperParityTests</c>.
/// </summary>
[TextShaperSensitive]
public class TypographyShapingTests
{
    private static ShapingFont Face(string file, int unitsPerEm)
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", file));
        return new ShapingFont(file, file, "TypographyShapingTests/" + file, false, false, 20, unitsPerEm, bytes);
    }

    private static ShapingFont Liberation() => Face("LiberationSans-Regular.ttf", 2048);

    private static ShapingFont Arabic() => Face("NotoSansArabic-Regular.ttf", 1000);

    private static ShapedRun Shape(string text, ShapingFont font, XTextDirection direction = XTextDirection.LeftToRight,
        string script = "latn") =>
        new TypographyTextShaper().Shape(text.AsSpan(), font, direction, script, null);

    [Test]
    public void LatinComesBackOneGlyphPerCharacterInClusterOrder()
    {
        var run = Shape("abc", Liberation());

        run.Glyphs.Select(glyph => glyph.Cluster).Should().Equal(0, 1, 2);
        // Liberation Sans numbers its ASCII glyphs from the code point less 29.
        run.Glyphs.Select(glyph => (int)glyph.GlyphId).Should().Equal('a' - 29, 'b' - 29, 'c' - 29);
        run.UnitsPerEm.Should().Be(2048);
    }

    [Test]
    public void ARightToLeftRunComesBackReversedWithDescendingClusters()
    {
        var run = Shape("abc", Liberation(), XTextDirection.RightToLeft);

        run.Glyphs.Select(glyph => glyph.Cluster).Should().Equal(2, 1, 0);
        run.Direction.Should().Be(XTextDirection.RightToLeft);
    }

    [Test]
    public void AKerningPairIsNarrowerTogetherThanApart()
    {
        var together = Shape("AV", Liberation());
        var apart = Shape("A", Liberation()).Width + Shape("V", Liberation()).Width;

        together.Width.Should().BeLessThan(apart);
    }

    [Test]
    public void ABaseAndACombiningMarkComposeIntoOneGlyphAtTheFirstCharacter()
    {
        var run = Shape("é", Liberation());

        run.Glyphs.Should().HaveCount(1);
        run.Glyphs[0].Cluster.Should().Be(0);
    }

    [Test]
    public void ArabicLettersJoinIntoInitialMedialAndFinalForms()
    {
        const string meem = "م";

        var isolated = Shape(meem, Arabic(), XTextDirection.RightToLeft, "arab").Glyphs.Single().GlyphId;
        var forms = Shape(meem + meem + meem, Arabic(), XTextDirection.RightToLeft, "arab")
            .Glyphs.Select(glyph => glyph.GlyphId).ToList();

        forms.Should().OnlyHaveUniqueItems();
        forms.Should().NotContain(isolated);
    }

    [Test]
    public void AnAttachedMarkIsAGlyphWithNoAdvanceThatSharesItsLettersCluster()
    {
        var run = Shape("عربي", Arabic(), XTextDirection.RightToLeft, "arab");

        run.Glyphs.Count.Should().BeGreaterThan(4);
        run.Glyphs.Where(glyph => glyph.Advance == 0).Should().Contain(glyph => glyph.OffsetY != 0);
        run.Glyphs.Select(glyph => glyph.Cluster).Distinct().Should().HaveCount(4);
    }

    [Test]
    public void ShapingNothingIsAnEmptyRunAndNotNull()
    {
        var run = Shape(string.Empty, Liberation());

        run.Should().NotBeNull();
        run.Glyphs.Should().BeEmpty();
        run.UnitsPerEm.Should().Be(2048);
    }

    [Test]
    public void AScriptTheShaperDoesNotKnowIsLeftToTypographyToWorkOut()
    {
        var named = Shape("Wave", Liberation(), script: "latn");

        Shape("Wave", Liberation(), script: "zzzz-not-a-script").Glyphs.Select(glyph => glyph.GlyphId)
            .Should().Equal(named.Glyphs.Select(glyph => glyph.GlyphId));
        Shape("Wave", Liberation(), script: null).Glyphs.Select(glyph => glyph.GlyphId)
            .Should().Equal(named.Glyphs.Select(glyph => glyph.GlyphId));
    }

    [Test]
    [Arguments(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    [Arguments(new byte[0])]
    [Arguments(new byte[] { 0, 1, 0, 0, 0, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    public void BytesThatAreNotAFontDeclineTheRunEveryTimeInsteadOfThrowing(byte[] bytes)
    {
        var rubbish = new ShapingFont("Nonsense", "Nonsense", "TypographyShapingTests/nonsense-" + bytes.Length,
            false, false, 12, 1000, bytes);
        var shaper = new TypographyTextShaper();

        shaper.Shape("abc".AsSpan(), rubbish, XTextDirection.LeftToRight, "latn", null).Should().BeNull();
        shaper.Shape("abc".AsSpan(), rubbish, XTextDirection.LeftToRight, "latn", null)
            .Should().BeNull("a face that failed to load is remembered as one");
    }

    [Test]
    public void AFontCutShortDeclinesTheRunInsteadOfThrowing()
    {
        var whole = Liberation();
        var truncated = new ShapingFont("Cut", "Cut", "TypographyShapingTests/cut", false, false, 12, 2048,
            whole.Bytes.Span[..20000].ToArray());

        new TypographyTextShaper().Shape("abc".AsSpan(), truncated, XTextDirection.LeftToRight, "latn", null)
            .Should().BeNull();
    }

    [Test]
    public async Task OneShaperServesSeveralThreadsAtOnce()
    {
        var shaper = new TypographyTextShaper();
        var font = Liberation();
        var expected = Shape("Waverley", font);

        var runs = await Task.WhenAll(Enumerable.Range(0, 64).Select(_ =>
            Task.Run(() => shaper.Shape("Waverley".AsSpan(), font, XTextDirection.LeftToRight, "latn", null))));

        foreach (var run in runs)
        {
            run.Glyphs.Select(glyph => glyph.GlyphId).Should().Equal(expected.Glyphs.Select(glyph => glyph.GlyphId));
            run.Width.Should().Be(expected.Width);
        }
    }

    private sealed class OnlyFor(string mine) : ITextShaper
    {
        private readonly TypographyTextShaper _shaper = new();

        public ShapedRun Shape(ReadOnlySpan<char> text, ShapingFont font, XTextDirection direction,
            string script, string language)
            => text.SequenceEqual(mine.AsSpan())
                ? _shaper.Shape(text, font, direction, script, language)
                : null;
    }

    [Test]
    public void ADocumentDrawnThroughTheShaperSaysWhatAComposedGlyphMeant()
    {
        const string composed = "é";

        using var _ = SeamScope.TextShaper(new OnlyFor(composed));

        var document = ShapedFontEmbeddingTests.Written(composed);
        var meanings = ShapedFontEmbeddingTests.Meanings(document);

        meanings.Should().HaveCount(1);
        meanings.Values.Single().Should().Be(composed);
        ShapedFontEmbeddingTests.GlyphsGivenAWidth(document).Should().HaveCount(1);
    }

    [Test]
    public void ArabicDrawnThroughTheShaperKeepsEveryLetterReadable()
    {
        const string arabi = "عربي";

        using var _ = SeamScope.TextShaper(new OnlyFor(arabi));

        var document = ShapedFontEmbeddingTests.Written(arabi, PinnedFontResolver.ArabicFamilyName);
        var content = ShapedFontEmbeddingTests.ContentOf(document);

        ShapedFontEmbeddingTests.GlyphsGivenAWidth(document).Should().HaveCount(6);
        content.Should().Contain("TJ").And.Contain(" Ts");
        ShapedFontEmbeddingTests.Meanings(document).Values.Distinct()
            .Should().BeEquivalentTo(arabi.Select(character => character.ToString()));
    }
}
