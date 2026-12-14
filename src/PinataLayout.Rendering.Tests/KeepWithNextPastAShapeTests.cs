using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.Shapes;
using PinataLayout.Rendering.Tests.Helpers;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A shape outside the flow takes no part in a keep-with-next chain. A heading kept with the
///   next paragraph is kept with the paragraph after such a shape, so the pages break exactly
///   where they would without the shape.
/// </summary>
public class KeepWithNextPastAShapeTests
{
    private const double LineHeight = 11.5;

    public enum Body
    {
        HeldTogether,
        UnderWidowControl,
    }

    public enum Placement
    {
        OnThePage,
        OnTheMargin,
        OnTheLineTheTextRunsThrough,
    }

    [Test]
    [Arguments(Placement.OnThePage, Body.HeldTogether)]
    [Arguments(Placement.OnTheMargin, Body.HeldTogether)]
    [Arguments(Placement.OnTheLineTheTextRunsThrough, Body.HeldTogether)]
    [Arguments(Placement.OnThePage, Body.UnderWidowControl)]
    public void AShapeBetweenAHeadingAndItsParagraphMovesNoPageBreak(Placement placement, Body body)
    {
        foreach (var pageHeight in PageHeightsThatBringTheHeadingToTheFoot())
        {
            var without = TextPerPage(Laid(pageHeight, body, shape: null));
            var with = TextPerPage(Laid(pageHeight, body, placement));

            with.Should().BeEquivalentTo(without, options => options.WithStrictOrdering(),
                $"a frame {placement} takes no part in the flow, so on a page {pageHeight}pt high it moves no break");
        }
    }

    private static IEnumerable<double> PageHeightsThatBringTheHeadingToTheFoot()
    {
        for (var pageHeight = 3 * LineHeight; pageHeight <= 8 * LineHeight; pageHeight += 1)
            yield return pageHeight;
    }

    private static Document Laid(double pageHeight, Body body, Placement? shape)
    {
        var document = new Document();
        document.Styles[StyleNames.Normal]!.Font.Size = 10;

        var section = document.AddSection();
        section.PageSetup.PageHeight = Unit.FromPoint(pageHeight);
        section.PageSetup.TopMargin = 0;
        section.PageSetup.BottomMargin = 0;

        section.AddParagraph("First");
        section.AddParagraph("Heading").Format.KeepWithNext = true;

        if (shape is { } placement)
            AddFrame(section, placement);

        var paragraph = section.AddParagraph();
        paragraph.Format.KeepTogether = body == Body.HeldTogether;
        paragraph.Format.WidowControl = body == Body.UnderWidowControl;
        for (var line = 1; line <= 3; line++)
        {
            if (line > 1)
                paragraph.AddLineBreak();
            paragraph.AddText($"Body {line}");
        }

        return document;
    }

    private static void AddFrame(Section section, Placement placement)
    {
        var frame = section.AddTextFrame();
        frame.Width = 40;
        frame.Height = 20;
        frame.WrapFormat.Style = WrapStyle.None;
        if (placement == Placement.OnTheLineTheTextRunsThrough)
            return;

        frame.RelativeVertical = placement == Placement.OnThePage ? RelativeVertical.Page : RelativeVertical.Margin;
        frame.RelativeHorizontal = RelativeHorizontal.Page;
        frame.Top = ShapePosition.Top;
        frame.Left = Unit.FromPoint(400);
    }

    private static List<string[]> TextPerPage(Document document)
    {
        var pdf = Rendered.Of(document);
        return [.. Enumerable.Range(0, pdf.PageCount).Select(idx => TextOperators.ShownStrings(pdf.Pages[idx]).ToArray())];
    }
}
