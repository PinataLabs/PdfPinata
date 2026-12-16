using System.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Test.IO;
using TUnit.Core;

namespace PdfPinata.Test.Helpers;

/// <summary>
///   What the content-stream readers answer for content drawn under a transformation:
///   <see cref="TextOperators"/>, <see cref="TextBaselines"/> and <see cref="StrokedLines"/> all
///   report positions in default user space, with every <c>cm</c> in force applied and <c>q</c>
///   and <c>Q</c> saving and restoring it.
/// </summary>
/// <remarks>
///   The expected text positions are the ones Ghostscript's <c>txtwrite</c> device reports for the
///   same page, and the arithmetic of ISO 32000-1 8.4.4 and 9.4.2 gives them too. A text frame
///   draws its content under <c>1 0 0 1 x y cm</c>, so a reader that ignores <c>cm</c> puts every
///   word in a frame off by the frame's own offset (#568).
/// </remarks>
public class TransformedContentTests
{
    private const string Text = """
        BT /F1 10 Tf 10 20 Td (Plain) Tj ET
        q 1 0 0 1 100 50 cm
        BT /F1 10 Tf 5 7 Td (Moved) Tj ET
        q 0 1 -1 0 0 0 cm
        BT /F1 10 Tf 30 4 Td (Turned) Tj ET
        Q
        BT /F1 10 Tf 1 2 Td (Restored) Tj ET
        Q
        BT /F1 10 Tf 3 4 Td (Outside) Tj ET
        q 2 0 0 2 10 10 cm BT /F1 5 Tf 1 0 0.25 1 20 30 Tm (Leaning) Tj 0 10 Td (Below) Tj ET Q
        """;

    private const string Lines = """
        q 1 0 0 1 100 50 cm 0 0 m 10 0 l S Q
        q 0 1 -1 0 0 0 cm 2 w 5 0 m 5 10 l S Q
        q 2 0 0 2 0 0 cm 1.5 w 1 1 m 2 1 l S Q
        0 0 m 0 5 l S
        """;

    private static readonly (double X, double Y, string Text)[] TrueTextPositions =
    [
        (10, 20, "Plain"),
        (105, 57, "Moved"),
        (96, 80, "Turned"),
        (101, 52, "Restored"),
        (3, 4, "Outside"),
        (50, 70, "Leaning"),

        // Td moves the text line matrix, which leans: ten units up it is two and a half across.
        (55, 90, "Below")
    ];

    [Test]
    public void ShownWithPositionsAppliesTheTransformationInForce()
    {
        var shown = TextOperators.ShownWithPositions(PageDrawing(Text));

        shown.Select(run => run.Text).Should().Equal(TrueTextPositions.Select(run => run.Text));
        foreach (var (actual, expected) in shown.Zip(TrueTextPositions))
        {
            actual.X.Should().BeApproximately(expected.X, 1e-9, expected.Text);
            actual.Y.Should().BeApproximately(expected.Y, 1e-9, expected.Text);
        }
    }

    [Test]
    public void ShownAcrossThePageOrdersByTheTransformedPosition()
    {
        TextOperators.ShownAcrossThePage(PageDrawing(Text)).Should().Equal(
            "Below", "Turned", "Leaning", "Moved", "Restored", "Plain", "Outside");
    }

    [Test]
    public void TextBaselinesAppliesTheTransformationInForce()
    {
        var positions = TextBaselines.PositionsOf(PageDrawing(Text));

        positions.Should().HaveCount(TrueTextPositions.Length);
        foreach (var (actual, expected) in positions.Zip(TrueTextPositions))
        {
            actual.X.Should().BeApproximately(expected.X, 1e-9, expected.Text);
            actual.Y.Should().BeApproximately(expected.Y, 1e-9, expected.Text);
        }
    }

    [Test]
    public void StrokedLinesAppliesTheTransformationInForce()
    {
        var lines = StrokedLines.Of(PageDrawing(Lines));

        lines.Select(line => (line.X1, line.Y1, line.X2, line.Y2, line.Width)).Should().Equal(
            (100.0, 50.0, 110.0, 50.0, 1.0),
            (0.0, 5.0, -10.0, 5.0, 2.0),
            (2.0, 2.0, 4.0, 2.0, 3.0),
            (0.0, 0.0, 0.0, 5.0, 1.0));
    }

    private static PdfPage PageDrawing(string content)
    {
        var bytes = RawPdf.Build([
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 300]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            RawPdf.Stream("", content),
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>"
        ]);

        return Saved.Open(bytes, PdfDocumentOpenMode.Import).Pages[0];
    }
}
