using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using PinataLayout.DocumentObjectModel;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A header or footer set, or set to null, by its name is drawn as one that is assigned, or not at all.
///   (#650)
/// </summary>
public class HeaderSetByNameTests
{
    [Test]
    [Arguments("Headers")]
    [Arguments("Footers")]
    public void OneSetByANameWithDotsIsDrawnWhereAnAssignedOneIs(string which)
    {
        var assigned = Drawn(section => Of(section, which).Primary = AHeader());

        assigned.Should().HaveCount(2);
        Drawn(section => section.SetValue(which + ".Primary", AHeader())).Should().Equal(assigned);
    }

    [Test]
    [Arguments("Headers")]
    [Arguments("Footers")]
    public void OneSetToNullIsNotDrawn(string which)
    {
        Drawn(section =>
        {
            Of(section, which).Primary.AddParagraph("header");
            Of(section, which).SetNull("Primary");
        }).Should().Equal(Drawn(_ => { }));
    }

    [Test]
    public void ADocumentWhoseStylesAreSetToNullIsDrawnInTheBuiltInOnes()
    {
        Drawn(section =>
        {
            section.Document.Styles.Normal.Font.Size = 30;
            section.Document.SetNull("Styles");
        }).Should().Equal(Drawn(_ => { }));
    }

    private static HeadersFooters Of(Section section, string which) => which == "Headers" ? section.Headers : section.Footers;

    private static HeaderFooter AHeader()
    {
        var header = new HeaderFooter();
        header.AddParagraph("header");
        return header;
    }

    private static List<string> Drawn(Action<Section> change)
    {
        var section = new Document().AddSection();
        section.AddParagraph("body");
        change(section);
        return Glyphs.PlacedOn(Rendered.FirstPageOf(section.Document))
            .Select(run => $"{run.X:0.##} {run.Y:0.##} {string.Join(",", run.Run)}").ToList();
    }
}
