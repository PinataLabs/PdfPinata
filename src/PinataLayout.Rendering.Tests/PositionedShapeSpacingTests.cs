using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A shape that takes no part in the flow leaves the paragraphs either side of it where they
///   would be without it: the space between them still collapses to the larger of the first's
///   space after and the second's space before.
/// </summary>
/// <remarks>
///   The formatter used to space the second paragraph from the shape rather than from the first,
///   having already lowered the area by the first's space after before placing the shape, so the
///   second's space before was added on top of it rather than merged into it (#522).
/// </remarks>
public class PositionedShapeSpacingTests
{
    private const double SpaceAfterFirst = 30;
    private const double SpaceBeforeSecond = 10;

    [Test]
    [Arguments(RelativeVertical.Page)]
    [Arguments(RelativeVertical.Margin)]
    public void AFramePositionedOnThePageLeavesTheNextParagraphWhereItWas(RelativeVertical relativeVertical)
    {
        var without = SecondBaseline(_ => { });

        var with = SecondBaseline(section => PositionedOnThePage(section.AddTextFrame(), relativeVertical));

        with.Should().BeApproximately(without, 0.01, "a frame positioned on the page takes no space in the flow");
    }

    [Test]
    public void AnImagePositionedOnThePageLeavesTheNextParagraphWhereItWas()
    {
        var without = SecondBaseline(_ => { });

        var with = SecondBaseline(section => PositionedOnThePage(section.AddImage(AnImage()), RelativeVertical.Page));

        with.Should().BeApproximately(without, 0.01, "an image positioned on the page takes no space in the flow");
    }

    [Test]
    public void AFrameTheTextDoesNotWrapAroundLeavesTheNextParagraphWhereItWas()
    {
        var without = SecondBaseline(_ => { });

        var with = SecondBaseline(section =>
        {
            var frame = section.AddTextFrame();
            frame.Width = 100;
            frame.Height = 40;
            frame.WrapFormat.Style = WrapStyle.None;
        });

        with.Should().BeApproximately(without, 0.01, "a frame the text runs through takes no space in the flow");
    }

    /// <summary>
    ///   A frame the text wraps around above and below is in the flow: the second paragraph goes
    ///   below it, spaced from it by its own space before, as it always was.
    /// </summary>
    [Test]
    public void AFrameTheTextWrapsAroundStillPushesTheNextParagraphDown()
    {
        var without = SecondBaseline(_ => { });

        var with = SecondBaseline(section =>
        {
            var frame = section.AddTextFrame();
            frame.Width = 100;
            frame.Height = 40;
            frame.WrapFormat.Style = WrapStyle.TopBottom;
        });

        (without - with).Should().BeApproximately(40 + SpaceBeforeSecond, 0.01,
            "the frame's height and the second paragraph's space before both stand between them");
    }

    private static void PositionedOnThePage(Shape shape, RelativeVertical relativeVertical)
    {
        shape.Width = 100;
        shape.Height = 40;
        shape.RelativeVertical = relativeVertical;
        shape.RelativeHorizontal = RelativeHorizontal.Page;
        shape.Top = ShapePosition.Top;
        shape.Left = Unit.FromPoint(400);
        shape.WrapFormat.Style = WrapStyle.None;
    }

    /// <summary>
    ///   The baseline of the second of two paragraphs, with whatever <paramref name="between"/>
    ///   adds placed between them.
    /// </summary>
    private static double SecondBaseline(Action<Section> between)
    {
        var document = new Document();
        var section = document.AddSection();

        section.AddParagraph("First").Format.SpaceAfter = SpaceAfterFirst;
        between(section);
        section.AddParagraph("Second").Format.SpaceBefore = SpaceBeforeSecond;

        var baselines = TextBaselines.Of(Rendered.FirstPageOf(document));
        baselines.Should().HaveCount(2, "the shapes here draw no text");
        return baselines.Last();
    }

    private static ImageSource.IImageSource AnImage() =>
        ImageSource.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "lenna.png"));
}
