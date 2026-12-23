using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Test.Helpers;
using PinataLayout.DocumentObjectModel;
using PinataLayout.DocumentObjectModel.IO;
using PinataLayout.Rendering.Tests.Helpers;
using TUnit.Core;

namespace PinataLayout.Rendering.Tests;

/// <summary>
///   A section takes each header and footer it does not set from the section before it. Asking for
///   one does not set it, and assigning one does, even an empty one. (#635)
/// </summary>
/// <remarks>Each section has two pages, so that every slot is drawn on one page of each.</remarks>
public class InheritedHeaderFooterTests
{
    public enum Reading { Slot, ElementsCount, FormatFont, FilledAndCleared, ByName }

    [Test]
    [MatrixDataSource]
    public void ASectionThatOnlyReadsAHeaderKeepsTheOneBeforeIt(
        [Matrix] HeaderFooterIndex slot, [Matrix(true, false)] bool header, [Matrix] Reading reading, [Matrix(true, false)] bool cloned)
    {
        var untouched = ThreeSections(slot, header);
        var document = ThreeSections(slot, header);
        for (var index = 0; index < 3; index++)
            Read(Of(document.Sections[index], header), slot, index == 0 ? Reading.ElementsCount : reading);

        Of(document.Sections[1], header).HasHeaderFooter(slot).Should().BeFalse();
        if (cloned)
            document = document.Clone();
        DdlWriter.WriteToString(document).Should().Be(DdlWriter.WriteToString(untouched));
        var expected = Rendered.Of(untouched);
        ContentOf(Rendered.Of(document)).Should().Equal(ContentOf(expected));
        PagesWithTheHeader(expected).Should().Be(slot == HeaderFooterIndex.Primary ? 6 : 3);
    }

    public enum Assigned { Empty, EmptyParagraph, OnlyAFormat, OnlyAStyle, ReadFromMdddl }

    [Test]
    [MatrixDataSource]
    public void ASectionGivenAnEmptyHeaderHasNoneAndNeitherHasTheNext(
        [Matrix] HeaderFooterIndex slot, [Matrix(true, false)] bool header, [Matrix] Assigned assigned, [Matrix(true, false)] bool cloned)
    {
        var document = ThreeSections(slot, header);
        var second = document.Sections[1];
        switch (assigned)
        {
            case Assigned.Empty:
                Set(Of(second, header), slot, new HeaderFooter());
                break;
            case Assigned.EmptyParagraph:
                Get(Of(second, header), slot).AddParagraph();
                break;
            case Assigned.OnlyAFormat:
                Get(Of(second, header), slot).Format.Alignment = ParagraphAlignment.Center;
                break;
            case Assigned.OnlyAStyle:
                Get(Of(second, header), slot).Style = "Heading1";
                break;
            case Assigned.ReadFromMdddl:
                Set(Of(second, header), slot, new HeaderFooter());
                document = DdlReader.DocumentFromString(DdlWriter.WriteToString(document));
                second = document.Sections[1];
                break;
        }

        Of(second, header).HasHeaderFooter(slot).Should().BeTrue();
        if (cloned)
        {
            second.Headers = second.Headers.Clone();
            second.Footers = second.Footers.Clone();
            document = document.Clone();
        }

        var ddl = DdlWriter.WriteToString(document);
        var expected = slot == HeaderFooterIndex.Primary ? 2 : 1;
        PagesWithTheHeader(Rendered.Of(document)).Should().Be(expected, "only the first section still has it");
        PagesWithTheHeader(Rendered.Of(DdlReader.DocumentFromString(ddl))).Should().Be(expected);
    }

    [Test]
    public void AHeaderResetByNameIsTakenFromTheSectionBefore()
    {
        var document = ThreeSections(HeaderFooterIndex.Primary, header: true);
        document.Sections[1].Headers.Primary = new HeaderFooter();
        document.Sections[1].Headers.SetNull("Primary");

        PagesWithTheHeader(Rendered.Of(document)).Should().Be(6);
    }

    [Test]
    public void AHeaderAssignedByNameCounts()
    {
        var document = ThreeSections(HeaderFooterIndex.Primary, header: true);
        document.Sections[1].Headers.SetValue("Primary", new HeaderFooter());

        PagesWithTheHeader(Rendered.Of(document)).Should().Be(2);
    }

    private static void Read(HeadersFooters all, HeaderFooterIndex slot, Reading reading)
    {
        switch (reading)
        {
            case Reading.Slot:
                _ = Get(all, slot);
                break;
            case Reading.ElementsCount:
                _ = Get(all, slot).Elements.Count;
                break;
            case Reading.FormatFont:
                _ = Get(all, slot).Format.Font.Size;
                break;
            case Reading.FilledAndCleared:
                Get(all, slot).AddParagraph("gone");
                Get(all, slot).Elements.Clear();
                break;
            case Reading.ByName:
                _ = all.GetValue(slot.ToString());
                break;
        }
    }

    private static Document ThreeSections(HeaderFooterIndex slot, bool header)
    {
        var document = new Document();
        for (var index = 0; index < 3; index++)
        {
            var section = document.AddSection();
            section.PageSetup.DifferentFirstPageHeaderFooter = slot == HeaderFooterIndex.FirstPage;
            section.PageSetup.OddAndEvenPagesHeaderFooter = slot == HeaderFooterIndex.EvenPage;
            section.AddParagraph("Body");
            section.AddPageBreak();
            section.AddParagraph("Body");
        }
        Get(Of(document.Sections[0], header), slot).AddParagraph("Zulu");
        return document;
    }

    private static HeadersFooters Of(Section section, bool header) => header ? section.Headers : section.Footers;

    private static HeaderFooter Get(HeadersFooters all, HeaderFooterIndex slot) => slot switch
    {
        HeaderFooterIndex.Primary => all.Primary,
        HeaderFooterIndex.FirstPage => all.FirstPage,
        _ => all.EvenPage
    };

    private static void Set(HeadersFooters all, HeaderFooterIndex slot, HeaderFooter value)
    {
        switch (slot)
        {
            case HeaderFooterIndex.Primary:
                all.Primary = value;
                break;
            case HeaderFooterIndex.FirstPage:
                all.FirstPage = value;
                break;
            default:
                all.EvenPage = value;
                break;
        }
    }

    private static List<string> ContentOf(PdfDocument document) =>
        document.Pages.Cast<PdfPage>().Select(page => Encoding.Latin1.GetString(PageContent.Of(page))).ToList();

    private static int PagesWithTheHeader(PdfDocument document)
    {
        var glyphs = Glyphs.For("Zulu");
        return document.Pages.Cast<PdfPage>().Count(page => Glyphs.PlacedOn(page).Any(placed => placed.Run.SequenceEqual(glyphs)));
    }
}
