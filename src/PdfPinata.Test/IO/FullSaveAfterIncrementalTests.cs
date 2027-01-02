using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Test.Helpers;
using PdfPinata.Test.Security;
using TUnit.Core;

// This namespace has a PdfReader of its own, so the one that opens documents needs saying in full.
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.IO;

/// <summary>
///   A document opened in <see cref="PdfDocumentOpenMode.Append"/> can be saved both ways, in any
///   order. A full save writes a file with one revision, so nothing an appended revision said about
///   the one before it may be in it.
/// </summary>
public class FullSaveAfterIncrementalTests
{
    private const string NewTitle = "Changed";

    private const string NotEncrypted = "none";

    [Test]
    [MatrixDataSource]
    public void AFullSaveAfterAnIncrementalOneNamesNoEarlierRevision(
        [Matrix(NotEncrypted, "/AESV2", "/AESV3")] string cipher,
        [Matrix] PdfCrossReferenceFormat readFrom,
        [Matrix] PdfCrossReferenceFormat savedAs)
    {
        var document = Open(Original(cipher, readFrom));
        document.Info.Title = NewTitle;
        document.SaveIncremental(new MemoryStream());

        document.Options.CrossReferenceFormat = savedAs;
        var whole = Saved.Bytes(document);

        Encoding.Latin1.GetString(whole).Should().NotContain("/Prev").And.NotContain("/XRefStm");
        ShouldReadBack(whole);
    }

    [Test]
    [MatrixDataSource]
    public void AnIncrementalSaveAfterThatFullSaveStillAppendsToTheOriginal(
        [Matrix(NotEncrypted, "/AESV2", "/AESV3")] string cipher,
        [Matrix] PdfCrossReferenceFormat readFrom,
        [Matrix] PdfCrossReferenceFormat savedAs)
    {
        var original = Original(cipher, readFrom);
        var document = Open(original);
        document.SaveIncremental(new MemoryStream());
        document.Options.CrossReferenceFormat = savedAs;
        _ = Saved.Bytes(document);

        document.Info.Title = NewTitle;
        using var output = new MemoryStream();
        document.SaveIncremental(output);
        var updated = output.ToArray();

        updated.Take(original.Length).Should().Equal(original);
        var startOfLastSection = Regex.Match(Encoding.Latin1.GetString(original), @"startxref\s+(\d+)", RegexOptions.RightToLeft).Groups[1].Value;
        Regex.Matches(Revisions.Appended(updated, original.Length), @"/Prev\s+(\d+)")
            .Select(match => match.Groups[1].Value).Should().Equal(startOfLastSection);
        ShouldReadBack(updated);

        // The title is all that changed, so neither the index of the original nor the object streams
        // and the index the full save made belong to the revision. A classic index is no object.
        var appended = Revisions.Appended(updated, original.Length);
        appended.Should().NotContain("/ObjStm");
        appended.Contains("trailer").Should().Be(readFrom == PdfCrossReferenceFormat.Classic);
        Regex.Count(appended, @"/Type\s*/XRef").Should().Be(readFrom == PdfCrossReferenceFormat.Stream ? 1 : 0);
    }

    [Test]
    [Arguments(PdfCrossReferenceFormat.Classic)]
    [Arguments(PdfCrossReferenceFormat.Stream)]
    public void AnObjectAddedAfterAFullSaveIndexedByAStreamIsInBothKindsOfSave(PdfCrossReferenceFormat readFrom)
    {
        var document = Open(Original(NotEncrypted, readFrom));
        document.Info.Title = NewTitle;
        document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        var before = Saved.Bytes(document);

        _ = document.AddPage();
        using var appended = new MemoryStream();
        document.SaveIncremental(appended);
        var whole = Saved.Bytes(document);

        ShouldReadBack(before);
        ShouldReadBack(appended.ToArray(), pages: 2);
        ShouldReadBack(whole, pages: 2);
    }

    [Test]
    [Arguments(PdfCrossReferenceFormat.Classic)]
    [Arguments(PdfCrossReferenceFormat.Stream)]
    public void ASecondFullSaveHoldsNothingTheFirstOneMade(PdfCrossReferenceFormat readFrom)
    {
        const string firstTitle = "Title of the first save";
        var document = Open(Original(NotEncrypted, readFrom));
        document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        document.Info.Title = firstTitle;
        var first = Saved.Bytes(document);

        document.Info.Title = NewTitle;
        var second = Saved.Bytes(document);

        ObjectStreams(first).Should().Contain(content => content.Contains(Utf16Hex(firstTitle)));
        ObjectStreams(second).Should().NotContain(content => content.Contains(Utf16Hex(firstTitle)));
        ObjectsIn(second).Should().Be(ObjectsIn(first));
        ShouldReadBack(second);
    }

    /// <summary>The decoded data of every object stream in an unencrypted file, whether or not anything refers to it.</summary>
    private static List<string> ObjectStreams(byte[] bytes) =>
        Regex.Matches(Encoding.Latin1.GetString(bytes), @"/Type\s*/ObjStm.*?stream\r?\n", RegexOptions.Singleline)
            .Select(match =>
            {
                var from = match.Index + match.Length;
                if (!match.Value.Contains("/FlateDecode"))
                    return Encoding.Latin1.GetString(bytes, from, int.Parse(Regex.Match(match.Value, @"/Length\s+(\d+)").Groups[1].Value));
                using var inflater = new ZLibStream(new MemoryStream(bytes, from, bytes.Length - from), CompressionMode.Decompress);
                using var reader = new StreamReader(inflater, Encoding.Latin1);
                return reader.ReadToEnd();
            })
            .ToList();

    private static int ObjectsIn(byte[] bytes) => Regex.Count(Encoding.Latin1.GetString(bytes), @"\d+ 0 obj\b");

    private static string Utf16Hex(string text) => Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text));

    private static PdfDocument Open(byte[] bytes) =>
        Reader.Open(new MemoryStream(bytes), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Append);

    private static void ShouldReadBack(byte[] bytes, int pages = 1)
    {
        var reread = Reader.Open(new MemoryStream(bytes), CryptFilterDocument.OwnerPassword,
            PdfDocumentOpenMode.Import, PdfReadAccuracy.Strict);

        reread.Info.Title.Should().Be(NewTitle);
        reread.PageCount.Should().Be(pages);
        reread.Pages[0].Contents.Elements.GetDictionary(0).Stream.UnfilteredValue.Should().NotBeEmpty();
    }

    private static byte[] Original(string cipher, PdfCrossReferenceFormat format)
    {
        PdfDocument document;
        if (cipher == NotEncrypted)
        {
            document = new PdfDocument();
            using var gfx = XGraphics.FromPdfPage(document.AddPage());
            gfx.DrawRectangle(XBrushes.Black, 10, 10, 20, 20);
        }
        else
        {
            var classic = new CryptFilterDocument { Method = cipher }.Build();
            if (format == PdfCrossReferenceFormat.Classic)
                return classic;
            document = Reader.Open(new MemoryStream(classic), CryptFilterDocument.OwnerPassword, PdfDocumentOpenMode.Modify);
        }

        document.Options.CrossReferenceFormat = format;
        return Saved.Bytes(document);
    }
}
