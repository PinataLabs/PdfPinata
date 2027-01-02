using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   A document open for appending keeps its object numbers, so a full save of one whose numbers
///   have a gap has to account for the numbers nothing has.
/// </summary>
public class ObjectNumberGapTests
{
    // The catalog, the page tree, the page, and a dictionary only the catalog's /Probe refers to.
    private static readonly (int Number, int Generation)[] NoGap = [(1, 0), (2, 0), (3, 0), (4, 0)];

    [Test]
    [Arguments("1 2 3 9")]
    [Arguments("2 5 6 11")]
    [Arguments("4 1 9 6")]
    public void AFileWithGapsIsSavedInFullAndReadBack(string numbers) =>
        ShouldReadBack([..numbers.Split(' ').Select(number => (int.Parse(number), 0))]);

    [Test]
    public void AGenerationAboveZeroIsKept()
    {
        var table = ShouldReadBack([(1, 0), (3, 2), (4, 0), (7, 1)]);

        table.Should().MatchRegex("(?m)^[0-9]{10} 00002 n $").And.MatchRegex("(?m)^[0-9]{10} 00001 n $");
    }

    [Test]
    public void TheNumbersNothingHasAreALinkedListOfFreeEntries()
    {
        var table = ShouldReadBack([(1, 0), (3, 0), (4, 0), (7, 0)]);

        Regex.Replace(table, "[0-9]{10} 00000 n ", "used").Split('\n').Should().Equal(
            "0 9", "0000000002 65535 f ", "used", "0000000005 00000 f ", "used", "used",
            "0000000006 00000 f ", "0000000000 00000 f ", "used", "used");
    }

    [Test]
    public void AFileWithoutAGapHasNoFreeEntryButTheFirst()
    {
        var table = ShouldReadBack(NoGap);

        Regex.Matches(table, " f ").Should().ContainSingle();
        table.Should().StartWith("0 6\n0000000000 65535 f \n");
    }

    [Test]
    public void AFileThatSkipsMillionsOfNumbersStaysSmall()
    {
        var document = Saved.Open(File([(1, 0), (2, 0), (3, 0), (2_000_000_000, 0)]), PdfDocumentOpenMode.Append);

        var bytes = Saved.Bytes(document);

        bytes.Length.Should().BeLessThan(10_000);
        var reopened = Saved.Open(bytes);
        reopened.PageCount.Should().Be(1);
        reopened.Internals.Catalog.Elements.GetDictionary("/Probe").Elements.GetString("/Says").Should().Be("found");
    }

    [Test]
    public void AnObjectTakenOutBeforeTheSaveLeavesAFreeNumber()
    {
        var document = Saved.Open(File(NoGap), PdfDocumentOpenMode.Append);
        var removed = new PdfDictionary(document);
        document.Internals.AddObject(removed);
        _ = document.AddPage();
        document.Internals.RemoveObject(removed);

        Saved.Open(Saved.Bytes(document)).PageCount.Should().Be(2);
    }

    /// <summary>The entries of the table the file was saved with, from its first subsection on.</summary>
    private static string ShouldReadBack((int Number, int Generation)[] numbers)
    {
        var document = Saved.Open(File(numbers), PdfDocumentOpenMode.Append);

        var bytes = Saved.Bytes(document);

        var reopened = Saved.Open(bytes);
        reopened.PageCount.Should().Be(1);
        reopened.Internals.Catalog.Elements.GetDictionary("/Probe").Elements.GetString("/Says").Should().Be("found");

        var text = Encoding.Latin1.GetString(bytes);
        var match = Regex.Match(text, "\nxref\n(.*?)\ntrailer\n.*?/Size ([0-9]+)", RegexOptions.Singleline);
        var table = match.Groups[1].Value;
        table.Split('\n')[0].Should().Be("0 " + match.Groups[2].Value, "one subsection covers every number below /Size");
        return table;
    }

    private static byte[] File((int Number, int Generation)[] numbers)
    {
        var reference = numbers.Select(number => $"{number.Number} {number.Generation}").ToArray();
        string[] bodies =
        [
            $"<< /Type /Catalog /Pages {reference[1]} R /Probe {reference[3]} R >>",
            $"<< /Type /Pages /Count 1 /Kids [{reference[2]} R] >>",
            $"<< /Type /Page /Parent {reference[1]} R /MediaBox [0 0 200 200] /Resources << >> >>",
            "<< /Says (found) >>"
        ];

        var file = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var index = 0; index < bodies.Length; index++)
        {
            offsets.Add(file.Length);
            file.Append(reference[index]).Append(" obj\n").Append(bodies[index]).Append("\nendobj\n");
        }

        var startxref = file.Length;
        file.Append("xref\n0 1\n0000000000 65535 f \n");
        for (var index = 0; index < bodies.Length; index++)
            file.Append($"{numbers[index].Number} 1\n{offsets[index]:0000000000} {numbers[index].Generation:00000} n \n");
        file.Append($"trailer\n<< /Size {numbers.Max(number => number.Number) + 1} /Root {reference[0]} R >>\n")
            .Append($"startxref\n{startxref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(file.ToString());
    }
}
