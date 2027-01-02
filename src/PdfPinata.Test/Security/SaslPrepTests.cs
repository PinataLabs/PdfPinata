using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using PdfPinata.Pdf.Security;
using TUnit.Core;

namespace PdfPinata.Test.Security;

/// <summary>
///   SASLprep and the normalization under it, held to the examples of RFC 4013 and to the runtime's
///   own form KC. A character Unicode 3.2 had is normalized the same in every later version, but for
///   five that a correction changed.
/// </summary>
public class SaslPrepTests
{
    /// <summary>The ideographs Corrigendum 4 gave other decompositions in Unicode 4.0.</summary>
    private static readonly int[] CorrectedSinceUnicode32 = [0x2F868, 0x2F874, 0x2F91F, 0x2F95F, 0x2F9BF];

    private static readonly List<int> Assigned = Enumerable.Range(0, 0x110000)
        .Where(c => c is < 0xD800 or > 0xDFFF && (c & 0xFFFE) != 0xFFFE)
        .Where(c => !SaslPrep.IsIn(SaslPrepTables.Unassigned, c) && !CorrectedSinceUnicode32.Contains(c))
        .ToList();

    [Test]
    [Arguments("I\u00ADX", "IX")]
    [Arguments("user", "user")]
    [Arguments("USER", "USER")]
    [Arguments("\u00AA", "a")]
    [Arguments("\u2168", "IX")]
    public void TheExamplesOfRfc4013ComeOutAsItSays(string input, string output)
    {
        SaslPrep.TryPrepare(input, stored: true, out var prepared).Should().BeTrue();
        prepared.Should().Be(output);
    }

    [Test]
    [Arguments("\u0007")]              // the RFC's example of a prohibited character
    [Arguments("\u0627\u0031")]        // the RFC's example of the bidirectional check
    [Arguments("\u0627a\u0627")]       // both directions
    [Arguments("\uE000")]              // private use
    [Arguments("\uFFFD")]              // not plain text
    [Arguments("a\u200Eb")]            // changes how text is displayed
    [Arguments("a\uD800b")]            // half a surrogate pair
    [Arguments("\uDBFF\uDFFF")]        // a noncharacter, and private use
    public void WhatRfc4013ProhibitsIsRefused(string input)
    {
        SaslPrep.TryPrepare(input, stored: true, out _).Should().BeFalse();
        SaslPrep.TryPrepare(input, stored: false, out _).Should().BeFalse();
    }

    [Test]
    public void ACharacterNewerThanUnicode32IsRefusedOnlyInAStringToBeStored()
    {
        SaslPrep.TryPrepare("\U0001F600", stored: true, out _).Should().BeFalse();
        SaslPrep.TryPrepare("\U0001F600", stored: false, out var prepared).Should().BeTrue();
        prepared.Should().Be("\U0001F600");
    }

    [Test]
    public void RightToLeftTextIsAllowed()
    {
        SaslPrep.TryPrepare("\u05E9\u05DC\u05D5\u05DD", stored: true, out _).Should().BeTrue();
        SaslPrep.TryPrepare("\u06271\u0628", stored: true, out _).Should().BeTrue();
    }

    [Test]
    public void EveryCharacterOfUnicode32IsNormalizedAsTheRuntimeNormalizesIt()
    {
        var different = Assigned.Where(c => !Normalized([c]).SequenceEqual(Expected([c]))).ToList();

        Assigned.Count.Should().BeGreaterThan(90_000);
        different.Should().BeEmpty();
    }

    [Test]
    public void SequencesAreOrderedAndComposedAsTheRuntimeDoesIt()
    {
        var random = new Random(742);
        var marks = Assigned.Where(c => SaslPrep.IsIn(Runs(), c)).ToList();
        var letters = Assigned.Where(c => c is >= 0x41 and < 0x3100 or >= 0xAC00 and < 0xD7A4).ToList();
        for (var n = 0; n < 50_000; n++)
        {
            var text = Enumerable.Range(0, random.Next(2, 7))
                .Select(_ => random.Next(2) == 0 ? marks[random.Next(marks.Count)] : letters[random.Next(letters.Count)])
                .ToList();

            if (!Normalized(text).SequenceEqual(Expected(text)))
                Normalized(text).Should().Equal(Expected(text), string.Join(" ", text.Select(c => c.ToString("X4"))));
        }
    }

    /// <summary>The runs of combining characters as one table of first and last code points.</summary>
    private static int[] Runs() =>
        SaslPrepTables.CombiningClassStart.Zip(SaslPrepTables.CombiningClassEnd).SelectMany(run => new[] { run.First, run.Second }).ToArray();

    private static List<int> Normalized(List<int> text) => Unicode32Normalization.ToFormKC(text);

    private static List<int> Expected(List<int> text) =>
        string.Concat(text.Select(char.ConvertFromUtf32)).Normalize(NormalizationForm.FormKC).EnumerateRunes()
            .Select(rune => rune.Value).ToList();
}
