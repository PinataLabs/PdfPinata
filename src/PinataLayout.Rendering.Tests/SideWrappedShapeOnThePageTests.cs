using System;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A shape's <c>Left</c> is measured from whatever <c>RelativeHorizontal</c> names, the page's
///   own edge included. A frame placed relative to the page stands that far from the edge, and a
///   paragraph after it runs beside it, on the same page, wherever there is room.
/// </summary>
public class SideWrappedShapeOnThePageTests
{
    private const double FrameLeft = 400;

    [Test]
    [Arguments(RelativeVertical.Page)]
    [Arguments(RelativeVertical.Line)]
    public void AFramePlacedRelativeToThePageStandsItsLeftFromThePageEdge(RelativeVertical relativeVertical)
    {
        var document = new Document();
        var section = document.AddSection();
        var frame = Frame(section, RelativeHorizontal.Page, WrapStyle.None);
        frame.RelativeVertical = relativeVertical;
        frame.AddParagraph("Framed");

        var runs = TextBaselines.PositionsOf(Rendered.FirstPageOf(document));

        runs.Should().ContainSingle().Which.X.Should().BeApproximately(FrameLeft, 0.01,
            "the frame has no padding, so its text starts at its left edge, measured from the page's");
    }

    [Test]
    [Arguments(RelativeHorizontal.Page)]
    [Arguments(RelativeHorizontal.Margin)]
    [Arguments(RelativeHorizontal.Character)]
    public void TheNextParagraphRunsBesideTheShapeOnTheSamePage(RelativeHorizontal relativeHorizontal)
    {
        var without = TextBaselines.PositionsOf(Rendered.FirstPageOf(TwoParagraphs(_ => { })));

        var pdf = Rendered.Of(TwoParagraphs(section => Frame(section, relativeHorizontal, WrapStyle.Left)));

        pdf.PageCount.Should().Be(1, $"the page has room for both paragraphs beside a frame placed relative to the {relativeHorizontal}");
        TextBaselines.PositionsOf(pdf.Pages[0]).Should().Equal(without,
            "the frame holds no text and stands clear of the paragraphs' lines, so they run where they would without it");
    }

    private static Document TwoParagraphs(Action<Section> between)
    {
        var document = new Document();
        var section = document.AddSection();
        section.AddParagraph("First");
        between(section);
        section.AddParagraph("Second");
        return document;
    }

    private static TextFrame Frame(Section section, RelativeHorizontal relativeHorizontal, WrapStyle wrapStyle)
    {
        var frame = section.AddTextFrame();
        frame.Width = 100;
        frame.Height = 40;
        frame.RelativeVertical = RelativeVertical.Line;
        frame.RelativeHorizontal = relativeHorizontal;
        frame.Left = Unit.FromPoint(FrameLeft);
        frame.WrapFormat.Style = wrapStyle;
        return frame;
    }
}
