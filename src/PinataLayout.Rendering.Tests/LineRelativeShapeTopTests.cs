using System;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf.Content;
using PdfPinata.Pdf.Content.Objects;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;
using static PdfPinata.Test.Helpers.ContentOperands;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A shape placed relative to the line or the paragraph is lowered by its Top from the bottom
///   of the element before it, whether or not the text wraps around it. The wrap style decides
///   whether the text after the shape moves, never where the shape itself goes.
/// </summary>
public class LineRelativeShapeTopTests
{
    [Test]
    [Arguments(RelativeVertical.Line, WrapStyle.None)]
    [Arguments(RelativeVertical.Line, WrapStyle.Through)]
    [Arguments(RelativeVertical.Paragraph, WrapStyle.None)]
    [Arguments(RelativeVertical.Paragraph, WrapStyle.Through)]
    public void AFrameTheTextDoesNotWrapAroundIsLoweredByItsTop(RelativeVertical relativeVertical, WrapStyle wrapStyle)
    {
        var atZero = FrameY(relativeVertical, wrapStyle, top: 0);

        foreach (var top in new[] { 20.0, 40.0 })
        {
            (atZero - FrameY(relativeVertical, wrapStyle, top)).Should().BeApproximately(top, 0.01,
                $"Top = {top} pt lowers the frame by that much from the line before it");
        }
    }

    [Test]
    [Arguments(WrapStyle.None)]
    [Arguments(WrapStyle.Through)]
    public void AFrameTheTextDoesNotWrapAroundGoesWhereOneItWrapsAroundGoes(WrapStyle wrapStyle)
    {
        const double spaceAfterFirst = 30;

        foreach (var top in new[] { 0.0, 20.0, 40.0 })
        {
            FrameY(RelativeVertical.Line, wrapStyle, top, spaceAfterFirst).Should().BeApproximately(
                FrameY(RelativeVertical.Line, WrapStyle.TopBottom, top, spaceAfterFirst), 0.01,
                $"at Top = {top} pt the wrap style moves the text after the frame, not the frame");
        }
    }

    [Test]
    public void AFrameLoweredByItsTopStillLeavesTheNextParagraphWhereItWas()
    {
        var atZero = TextBaselines.Of(Rendered.FirstPageOf(Document(RelativeVertical.Line, WrapStyle.None, 0)));
        var atForty = TextBaselines.Of(Rendered.FirstPageOf(Document(RelativeVertical.Line, WrapStyle.None, 40)));

        atForty[^1].Should().BeApproximately(atZero[^1], 0.01, "the text runs through the frame wherever it is");
    }

    [Test]
    public void AnImageTheTextDoesNotWrapAroundIsLoweredByItsTop()
    {
        var atZero = ImageY(top: 0);

        (atZero - ImageY(top: 40)).Should().BeApproximately(40, 0.01,
            "an image is a shape like a frame, and Top lowers it the same way");
    }

    private static double FrameY(RelativeVertical relativeVertical, WrapStyle wrapStyle, double top,
        double spaceAfterFirst = 0)
    {
        var page = Rendered.FirstPageOf(Document(relativeVertical, wrapStyle, top, spaceAfterFirst));
        var rectangle = Operators(page).Single(op => op.OpCode.OpCodeName == OpCodeName.re);
        return Number(rectangle.Operands[1]);
    }

    private static double ImageY(double top)
    {
        var document = new Document();
        var section = document.AddSection();
        section.AddParagraph("First");
        var image = section.AddImage(ImageSource.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "lenna.png")));
        Position(image, RelativeVertical.Line, WrapStyle.None, top);
        section.AddParagraph("Second");

        var operators = Operators(Rendered.FirstPageOf(document)).ToList();
        var draw = operators.FindIndex(op => op.OpCode.OpCodeName == OpCodeName.Do);
        var placement = operators.Take(draw).Last(op => op.OpCode.OpCodeName == OpCodeName.cm);
        return Number(placement.Operands[5]);
    }

    private static Document Document(RelativeVertical relativeVertical, WrapStyle wrapStyle, double top,
        double spaceAfterFirst = 0)
    {
        var document = new Document();
        var section = document.AddSection();
        section.AddParagraph("First").Format.SpaceAfter = spaceAfterFirst;
        var frame = section.AddTextFrame();
        Position(frame, relativeVertical, wrapStyle, top);
        frame.LineFormat.Width = 1;
        frame.LineFormat.Color = Colors.Black;
        section.AddParagraph("Second");
        return document;
    }

    private static void Position(Shape shape, RelativeVertical relativeVertical, WrapStyle wrapStyle, double top)
    {
        shape.Width = 100;
        shape.Height = 40;
        shape.RelativeVertical = relativeVertical;
        shape.RelativeHorizontal = RelativeHorizontal.Margin;
        shape.Left = Unit.FromPoint(300);
        shape.Top = Unit.FromPoint(top);
        shape.WrapFormat.Style = wrapStyle;
    }

    private static System.Collections.Generic.IEnumerable<COperator> Operators(PdfPinata.Pdf.PdfPage page) =>
        ContentReader.ReadContent(PageContent.Of(page)).OfType<COperator>();
}
