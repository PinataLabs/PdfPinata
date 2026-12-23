using System;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Content.Objects;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A footnote's style decides the font of its mark. A character style holds only what it sets, so
///   the rest of the mark's font comes from Normal.
/// </summary>
public class FootnoteCharacterStyleTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void TheMarkIsDrawnAsInAParagraphStyleWithTheSameSettings(bool asParagraph)
    {
        Action<Style>[] settings =
        [
            _ => { },
            style => _ = style.Font,
            style => style.Font.Italic = true,
            style => style.Font.Size = 21,
            style => { style.Font.Bold = true; style.Font.Size = 6; }
        ];

        foreach (var set in settings)
        {
            var expected = PageWithNoteIn("Normal", set, asParagraph);

            var page = PageWithNoteIn(Style.DefaultParagraphFontName, set, asParagraph);

            Content(page).Should().Be(Content(expected));
            FontsOf(page).Should().Equal(FontsOf(expected));
        }
    }

    [Test]
    public void AnItalicMarkIsDrawnInTheItalicFace()
    {
        var page = PageWithNoteIn(Style.DefaultParagraphFontName, style => style.Font.Italic = true, true);

        FontsOf(page).Should().ContainSingle(name => name.Contains("Italic"));
    }

    [Test]
    public void ASizeSetOnTheStyleIsTheSizeOfTheMark()
    {
        var small = MarkSize(style => style.Font.Size = 10);
        var large = MarkSize(style => style.Font.Size = 30);

        large.Should().BeApproximately(3 * small, 0.01);

        static double MarkSize(Action<Style> set) => Math.Abs(TextOperators
            .OperandsGivenTo(PageWithNoteIn(Style.DefaultParagraphFontName, set, true), OpCodeName.Tf)[^1][1]);
    }

    private static PdfPage PageWithNoteIn(string baseStyle, Action<Style> set, bool asParagraph)
    {
        var document = new Document();
        set(document.AddStyle("X", baseStyle));
        var body = document.AddSection().AddParagraph("body");
        var footnote = asParagraph ? body.AddFootnote() : body.AddFootnote("note");
        footnote.Style = "X";
        if (asParagraph)
            footnote.AddParagraph("note");
        return Rendered.FirstPageOf(document);
    }

    private static string Content(PdfPage page) => Encoding.Latin1.GetString(PageContent.Of(page));

    private static string[] FontsOf(PdfPage page)
    {
        var fonts = page.Resources.Elements.GetDictionary("/Font");
        return [..fonts.Elements.Keys.Select(key => FaceName(fonts.Elements.GetDictionary(key).Elements.GetName("/BaseFont")))];

        static string FaceName(string baseFont) => baseFont[(baseFont.IndexOf('+') + 1)..];
    }
}
