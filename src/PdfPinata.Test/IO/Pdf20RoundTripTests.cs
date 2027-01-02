using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   What survives of a PDF 2.0 file in each open mode, one cell for each file and mode. The files
///   are the PDF Association's examples and <c>Assets/Pdf20.pdf</c>.
/// </summary>
public class Pdf20RoundTripTests
{
    private const string Change = "round trip";

    /// <summary>A value a file holds, the name of the key it is held in, and where to read it.</summary>
    private sealed record Fact(string Key, Func<PdfDocument, string> Read, string Expected);

    private sealed record Fixture(int Pages)
    {
        /// <summary>The version the header alone gives, which is all that a lazy open reads.</summary>
        internal int HeaderVersion { get; init; } = 20;

        /// <summary>The version of a new document that every page is imported into.</summary>
        internal int ImportedVersion { get; init; } = 14;

        internal Fact[] Strings { get; init; } = [];

        /// <summary>Keys a page holds, so an import keeps them as a save does.</summary>
        internal Fact[] SurvivingKeys { get; init; } = [];

        internal bool HasContent { get; init; } = true;
    }

    private static readonly IReadOnlyDictionary<string, Fixture> Fixtures = new Dictionary<string, Fixture>
    {
        ["Pdf20.pdf"] = new(4)
        {
            Strings =
            [
                new("/Info /Creator", document => document.Info.Creator, "wkhtmltopdf 0.12.4"),
                new("outline 1 /Title", document => OutlineTitle(document, 0), "TitlePage")
            ]
        },
        ["Pdf20Examples/PDF 2.0 UTF-8 string and annotation.pdf"] = new(1)
        {
            HasContent = false,
            Strings =
            [
                new("annotation /Contents", document => document.Pages[0].Annotations[0].Contents,
                    "\u0e44\u0e2e\u0e44\u0e25\u0e15\u0e4c\u0e02\u0e49\u0e2d\u0e04\u0e27\u0e32\u0e21")
            ]
        },
        ["Pdf20Examples/PDF 2.0 image with BPC.pdf"] = new(1)
        {
            SurvivingKeys =
            [
                new("/UseBlackPtComp",
                    document => document.Pages[0].Elements.GetDictionary("/Resources")?.Elements
                        .GetDictionary("/ExtGState")?.Elements.GetDictionary("/GS1")?.Elements
                        .GetName("/UseBlackPtComp"),
                    "/ON")
            ]
        },
        ["Pdf20Examples/PDF 2.0 via incremental save.pdf"] = new(1) { HeaderVersion = 17 },
        ["Pdf20Examples/PDF 2.0 with offset start.pdf"] = new(1),
        ["Pdf20Examples/PDF 2.0 with page level output intent.pdf"] = new(2)
        {
            ImportedVersion = 20,
            SurvivingKeys =
            [
                new("page /OutputIntents /OutputConditionIdentifier",
                    document => PageOutputIntent(document)?.Elements.GetString("/OutputConditionIdentifier"),
                    "eciRGB"),
                new("page /OutputIntents /DestOutputProfile /N",
                    document => PageOutputIntent(document)?.Elements.GetDictionary("/DestOutputProfile")?.Elements
                        .GetInteger("/N").ToString(),
                    "3")
            ]
        },
        ["Pdf20Examples/Simple PDF 2.0 file.pdf"] = new(1),
        ["Pdf20Examples/pdf20-utf8-test.pdf"] = new(1)
        {
            Strings =
            [
                new("/Info /Title", document => document.Info.Title,
                    "\u8868\u30dd\u3042A\u9dd7\u0152\u00e9\uff22\u900d\u00dc\u00df\u00aa\u0105\u00f1\u4e02\u3400\U00020000"),
                new("/Info /Author", document => document.Info.Author, "Peter Wyatt"),
                new("/Info /Subject", document => document.Info.Subject, "PDF 2.0 UTF-8 test file"),
                new("outline 1 /Title", document => OutlineTitle(document, 0), "PDF 2.0 with UTF-8 test file"),
                new("outline 2 /Title", document => OutlineTitle(document, 1), "\u202a\u202atest\u202a"),
                new("outline 3 /Title", document => OutlineTitle(document, 2), "\U0001f308\ufe0f\n"),
                new("layer 1 /Name", document => LayerName(document, 0), "Layer 1"),
                new("layer 2 /Name", document => LayerName(document, 1), "\u06af\u0686\u067e\u0698"),
                new("figure /Alt", document => Figure(document)?.Elements.GetString("/Alt"),
                    "PDF Association logo with UTF-8 AltText"),
                new("figure /ActualText", document => Figure(document)?.Elements.GetString("/ActualText"),
                    "PDF Association logo with UTF-8 via ActualText")
            ]
        }
    };

    public static IEnumerable<string> FixtureNames() => Fixtures.Keys.ToArray();

    [Test]
    [MethodDataSource(nameof(FixtureNames))]
    public void AFullSaveAfterAChangeKeepsTheDocument(string fixture)
    {
        const PdfDocumentOpenMode mode = PdfDocumentOpenMode.Modify;
        var saved = new MemoryStream();
        using (var document = Open(BytesOf(fixture), mode))
        {
            document.Info.Keywords = Change;
            document.Save(saved, false);
        }

        ShouldHaveKeptEverything(fixture, mode, saved.ToArray());
    }

    [Test]
    [MethodDataSource(nameof(FixtureNames))]
    public void AnIncrementalSaveAfterAChangeKeepsTheDocumentAndTheOriginalBytes(string fixture)
    {
        const PdfDocumentOpenMode mode = PdfDocumentOpenMode.Append;
        var original = BytesOf(fixture);
        var saved = new MemoryStream();
        using (var document = Open(original, mode))
        {
            document.Info.Keywords = Change;
            document.SaveIncremental(saved);
        }

        var result = saved.ToArray();
        result.AsSpan().StartsWith(original).Should()
            .BeTrue("{0} opened {1} should keep its original bytes in front of the revision", fixture, mode);
        ShouldHaveKeptEverything(fixture, mode, result);
    }

    [Test]
    [MethodDataSource(nameof(FixtureNames))]
    public void ImportingEveryPageKeepsThePagesAndTheirContent(string fixture)
    {
        const PdfDocumentOpenMode mode = PdfDocumentOpenMode.Import;
        using var source = Open(BytesOf(fixture), mode);
        var content = source.Pages.Cast<PdfPage>().Select(ContentOf).ToList();
        content.Should().OnlyContain(bytes => bytes.Length > 0 == Fixtures[fixture].HasContent,
            "{0} opened {1} should have /Contents to compare", fixture, mode);
        var saved = new MemoryStream();
        using (var target = new PdfDocument())
        {
            foreach (PdfPage page in source.Pages)
                target.AddPage(page);
            target.Save(saved, false);
        }

        using var reopened = Open(saved.ToArray(), PdfDocumentOpenMode.ReadOnly);

        ShouldHold(reopened, fixture, mode, Fixtures[fixture].SurvivingKeys, Fixtures[fixture].ImportedVersion);
        for (var index = 0; index < content.Count; index++)
            ContentOf(reopened.Pages[index]).Should()
                .Equal(content[index], "{0} opened {1} should keep page {2} /Contents", fixture, mode, index + 1);
    }

    [Test]
    [MethodDataSource(nameof(FixtureNames))]
    public void ImportingAPageKeepsTheFileAssociatedWithIt(string fixture)
    {
        const PdfDocumentOpenMode mode = PdfDocumentOpenMode.Import;
        var withFile = new MemoryStream();
        using (var document = Open(BytesOf(fixture), PdfDocumentOpenMode.Modify))
        {
            document.Attachments.Associate(document.Attachments.Embed("rows.csv", [1, 2, 3]), document.Pages[0]);
            document.Save(withFile, false);
        }

        using var source = Open(withFile.ToArray(), mode);
        var saved = new MemoryStream();
        using (var target = new PdfDocument())
        {
            target.AddPage(source.Pages[0]);
            target.Save(saved, false);
        }

        using var reopened = Open(saved.ToArray(), PdfDocumentOpenMode.ReadOnly);

        var files = reopened.Attachments.AssociatedWith(reopened.Pages[0]);
        files.Should().ContainSingle("{0} opened {1} should keep page 1 /AF", fixture, mode);
        files[0].EmbeddedFile.Stream.UnfilteredValue.Should().Equal(1, 2, 3);
    }

    [Test]
    [MethodDataSource(nameof(FixtureNames))]
    public void AReadOnlyOpenReadsTheDocumentAndRefusesToSaveIt(string fixture)
    {
        const PdfDocumentOpenMode mode = PdfDocumentOpenMode.ReadOnly;
        using var document = Open(BytesOf(fixture), mode);

        ShouldHold(document, fixture, mode, Fixtures[fixture].Strings, version: 20);
        var save = () => document.Save(new MemoryStream(), false);
        save.Should().Throw<InvalidOperationException>().WithMessage($"*PdfDocumentOpenMode.{mode}*");
    }

    [Test]
    [MethodDataSource(nameof(FixtureNames))]
    public void ALazyOpenReadsTheDocumentAndTakesTheVersionFromTheHeader(string fixture)
    {
        const PdfDocumentOpenMode mode = PdfDocumentOpenMode.Lazy;
        using var document = Open(BytesOf(fixture), mode);

        ShouldHold(document, fixture, mode, Fixtures[fixture].Strings, Fixtures[fixture].HeaderVersion);
    }

    private static void ShouldHaveKeptEverything(string fixture, PdfDocumentOpenMode mode, byte[] saved)
    {
        using var reopened = Open(saved, PdfDocumentOpenMode.ReadOnly);
        var expected = Fixtures[fixture];

        reopened.Info.Keywords.Should().Be(Change, "{0} opened {1} should save the change to /Keywords", fixture, mode);
        ShouldHold(reopened, fixture, mode, expected.Strings.Concat(expected.SurvivingKeys), version: 20);

        using var original = Open(BytesOf(fixture), PdfDocumentOpenMode.ReadOnly);
        for (var index = 0; index < expected.Pages; index++)
            ContentOf(reopened.Pages[index]).Should().Equal(ContentOf(original.Pages[index]),
                "{0} opened {1} should keep page {2} /Contents", fixture, mode, index + 1);
    }

    private static void ShouldHold(PdfDocument document, string fixture, PdfDocumentOpenMode mode,
        IEnumerable<Fact> facts, int version)
    {
        document.Version.Should().Be(version, "{0} opened {1} should keep /Version", fixture, mode);
        document.PageCount.Should().Be(Fixtures[fixture].Pages, "{0} opened {1} should keep /Count", fixture, mode);
        foreach (var fact in facts)
            fact.Read(document).Should().Be(fact.Expected, "{0} opened {1} should keep {2}", fixture, mode, fact.Key);
    }

    private static byte[] BytesOf(string fixture) =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath(fixture.Split('/')));

    private static PdfDocument Open(byte[] file, PdfDocumentOpenMode mode) =>
        Pdf.IO.PdfReader.Open(new MemoryStream(file), mode, PdfReadAccuracy.Strict);

    private static byte[] ContentOf(PdfPage page)
    {
        var contents = page.Elements.GetObject("/Contents");
        IEnumerable<PdfDictionary> streams = contents switch
        {
            PdfArray array => Enumerable.Range(0, array.Elements.Count).Select(array.Elements.GetDictionary),
            PdfDictionary single => [single],
            _ => []
        };
        return streams.SelectMany(stream => stream.Stream.UnfilteredValue).ToArray();
    }

    private static string OutlineTitle(PdfDocument document, int index)
    {
        var item = document.Internals.Catalog.Elements.GetDictionary("/Outlines")?.Elements.GetDictionary("/First");
        for (var step = 0; step < index; step++)
            item = item?.Elements.GetDictionary("/Next");
        return item?.Elements.GetString("/Title");
    }

    private static string LayerName(PdfDocument document, int index) =>
        document.Internals.Catalog.Elements.GetDictionary("/OCProperties")?.Elements.GetArray("/OCGs")?.Elements
            .GetDictionary(index)?.Elements.GetString("/Name");

    private static PdfDictionary Figure(PdfDocument document) =>
        document.Internals.Catalog.Elements.GetDictionary("/StructTreeRoot")?.Elements.GetArray("/K")?.Elements
            .GetDictionary(0)?.Elements.GetArray("/K")?.Elements.GetDictionary(4);

    private static PdfDictionary PageOutputIntent(PdfDocument document) =>
        document.Pages[0].Elements.GetArray("/OutputIntents")?.Elements.GetDictionary(0);
}
