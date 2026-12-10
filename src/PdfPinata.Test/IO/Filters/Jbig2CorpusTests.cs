using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf.Filters;
using PdfPinata.Test.Helpers;
using TUnit.Core;
using Pbm = PdfPinata.Test.IO.Filters.CcittFaxDecodeTests.Pbm;

namespace PdfPinata.Test.IO.Filters;

/// <summary>
/// JBIG2Decode against the SerenityOS test files under <c>Assets/Jbig2/serenity</c>: one bitmap
/// coded 115 ways, each using a different part of ITU-T T.88, from each generic template with
/// its adaptive pixels moved to text regions transposed and anchored at every corner, custom
/// Huffman tables, halftone regions with a skip mask, regions refined twice and pages in stripes.
/// The folder's README says where they come from.
/// </summary>
public class Jbig2CorpusTests
{
    [Test]
    public void EveryFileDecodesToTheBitmapItCodes()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Jbig2", "serenity");
        var expected = Pbm.Read(Path.Combine(folder, "bitmap.pbm")).Bits(blackIs1: false);
        var files = Directory.GetFiles(folder, "*.jbig2").Order(StringComparer.Ordinal).ToList();
        var wrong = new List<string>();

        foreach (var file in files)
        {
            var streams = Jbig2Data.Embedded(File.ReadAllBytes(file));
            var limit = new DecodeLimit(long.MaxValue);
            byte[] decoded;
            try
            {
                decoded = Filtering.Jbig2Decode.Decode([.. streams.GetValueOrDefault(0, []), .. streams[1]], null, limit);
            }
            catch (InvalidDataException ex)
            {
                wrong.Add($"{Path.GetFileName(file)}: {ex.Message}");
                continue;
            }

            if (limit.Damaged)
                wrong.Add(Path.GetFileName(file) + ": decoded as damaged");
            else if (!decoded.AsSpan().SequenceEqual(expected))
                wrong.Add(Path.GetFileName(file) + ": decoded to another bitmap");
        }

        files.Should().HaveCount(115);
        wrong.Should().BeEmpty();
    }
}
