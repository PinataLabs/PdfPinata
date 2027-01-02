using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.IO.enums;
using PdfPinata.Pdf.Signatures;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.IO;

/// <summary>
///   A text string that opens EF BB BF is UTF-8 (ISO 32000-2 7.9.2.2). It is read as its text at any
///   version, and the bytes it was read from are never lost: bytes that open so by chance are not
///   text, and nothing in the file says which they are.
/// </summary>
public class Utf8TextStringTests
{
    private const string Text = "Aé表𠀀";
    private static readonly byte[] Mark = [0xEF, 0xBB, 0xBF];

    private static byte[] Marked(string text) => [.. Mark, .. Encoding.UTF8.GetBytes(text)];

    private static string Hex(byte[] bytes) => "<" + Convert.ToHexString(bytes) + ">";

    private static string Octal(byte[] bytes) =>
        "(" + string.Concat(bytes.Select(b => "\\" + Convert.ToString(b, 8).PadLeft(3, '0'))) + ")";

    private static string Written(byte[] bytes, bool hex) => hex ? Hex(bytes) : Octal(bytes);

    // ----- through the parser ------------------------------------------------------------------------

    [Test, Timeout(5000)]
    [Arguments(Text, true)]
    [Arguments(Text, false)]
    [Arguments("plain", true)]
    [Arguments("plain", false)]
    [Arguments("", true)]
    [Arguments("", false)]
    public async Task AStringThatOpensWithTheUtf8MarkIsItsText(string text, bool hex)
    {
        var read = await Parsed(Written(Marked(text), hex));

        read.Value.Should().Be(text);
        read.Encoding.Should().Be(PdfStringEncoding.Unicode);
        read.HexLiteral.Should().Be(hex);
    }

    [Test, Timeout(5000)]
    public async Task AMarkInsideTheTextIsPartOfTheText()
    {
        (await Parsed(Hex(Marked("\uFEFFa")))).Value.Should().Be("\uFEFFa");
    }

    /// <summary>
    ///   Bytes that are not UTF-8 after the mark have no text, so the string stays the bytes it is,
    ///   where a replacement character would drop the ones it stood for.
    /// </summary>
    [Test, Timeout(5000)]
    [Arguments(new byte[] { (byte)'a', 0xE8, 0xA1 }, true)]
    [Arguments(new byte[] { (byte)'a', 0xE8, 0xA1 }, false)]
    [Arguments(new byte[] { 0xC0, 0x80 }, true)]
    [Arguments(new byte[] { 0xED, 0xA0, 0x80 }, true)]
    [Arguments(new byte[] { 0xFF, (byte)'a' }, false)]
    [Arguments(new byte[] { 0xF4, 0x90, 0x80, 0x80 }, false)]
    public async Task AStringThatIsNotUtf8AfterTheMarkKeepsItsBytes(byte[] afterTheMark, bool hex)
    {
        byte[] bytes = [.. Mark, .. afterTheMark];

        var read = await Parsed(Written(bytes, hex));

        read.Encoding.Should().Be(PdfStringEncoding.RawEncoding);
        Encoding.Latin1.GetBytes(read.Value).Should().Equal(bytes);
    }

    [Test, Timeout(5000)]
    [Arguments("(\\357\\273\\277abc", "abc")]
    [Arguments("<EFBBBF6162", "ab")]
    [Arguments("(\\357\\273", "\u00EF\u00BB")]
    [Arguments("<EFBB", "\u00EF\u00BB")]
    public async Task AStringTheFileEndsInsideOfIsStillRead(string pdf, string expected)
    {
        var token = await Interruptibly.Run(() =>
        {
            var lexer = new Lexer(new MemoryStream(Encoding.Latin1.GetBytes(pdf)));
            lexer.ScanNextToken();
            return lexer.Token;
        });

        token.Should().Be(expected);
    }

    /// <summary>A name is bytes whatever it opens with.</summary>
    [Test, Timeout(5000)]
    public async Task ANameThatOpensWithTheMarkIsNotDecoded()
    {
        var read = await Interruptibly.Run(() =>
            ParserProbe.ParseObject(ParserProbe.Over(new PdfDocument(), "/#EF#BB#BF#C3#A9 ]"), Symbol.EndArray));

        ((PdfName)read.Single()).Value.Should().Be("/\u00EF\u00BB\u00BF\u00C3\u00A9");
    }

    private static async Task<PdfString> Parsed(string pdf)
    {
        var items = await Interruptibly.Run(() =>
            ParserProbe.ParseObject(ParserProbe.Over(new PdfDocument(), pdf + " ]"), Symbol.EndArray));
        return (PdfString)items.Single();
    }

    // ----- the PDF Association's files ----------------------------------------------------------------

    [Test]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Import)]
    [Arguments(PdfDocumentOpenMode.ReadOnly)]
    [Arguments(PdfDocumentOpenMode.Append)]
    [Arguments(PdfDocumentOpenMode.Lazy)]
    public void TheUtf8TestFileReadsAsItsText(PdfDocumentOpenMode mode)
    {
        using var document = Example("pdf20-utf8-test.pdf", mode);

        ShouldHoldItsText(document);
    }

    [Test]
    public void TheUtf8TestFileReadsAsItsTextAfterASave()
    {
        using var document = Example("pdf20-utf8-test.pdf", PdfDocumentOpenMode.Modify);

        using var reopened = document.Reopened();

        // A save writes the modification date and the producer anew, so neither is looked at.
        ShouldHoldItsText(reopened);
    }

    [Test]
    [Arguments(PdfDocumentOpenMode.Modify)]
    [Arguments(PdfDocumentOpenMode.Lazy)]
    public void TheAnnotationOfTheUtf8ExampleReadsAsThai(PdfDocumentOpenMode mode)
    {
        using var document = Example("PDF 2.0 UTF-8 string and annotation.pdf", mode);

        document.Pages[0].Annotations[0].Contents.Should().Be("ไฮไลต์ข้อความ");
    }

    private static PdfDocument Example(string file, PdfDocumentOpenMode mode) =>
        global::PdfPinata.Pdf.IO.PdfReader.Open(PathHelper.GetInstance().GetAssetPath("Pdf20Examples", file), mode);

    private static void ShouldHoldItsText(PdfDocument document)
    {
        document.Info.Author.Should().Be("Peter Wyatt");
        document.Info.Creator.Should().Be("By hand");
        document.Info.Subject.Should().Be("PDF 2.0 UTF-8 test file");
        document.Info.Title.Should().Be("表ポあA鷗ŒéＢ逍Üßªąñ丂㐀𠀀");
        document.Info.CreationDate.ToUniversalTime().Should().Be(new DateTime(2021, 12, 30, 2, 46, 41, DateTimeKind.Utc));

        var catalog = document.Internals.Catalog.Elements;
        var layers = catalog.GetDictionary("/OCProperties").Elements.GetArray("/OCGs");
        layers.Elements.GetDictionary(0).Elements.GetString("/Name").Should().Be("Layer 1");
        layers.Elements.GetDictionary(1).Elements.GetString("/Name").Should().Be("گچپژ");
        catalog.GetDictionary("/PageLabels").Elements.GetArray("/Nums").Elements.GetDictionary(1)
            .Elements.GetString("/P").Should().Be("Prefix");

        var first = catalog.GetDictionary("/Outlines").Elements.GetDictionary("/First");
        var second = first.Elements.GetDictionary("/Next");
        first.Elements.GetString("/Title").Should().Be("PDF 2.0 with UTF-8 test file");
        second.Elements.GetString("/Title").Should().Be("\u202A\u202Atest\u202A");
        second.Elements.GetDictionary("/Next").Elements.GetString("/Title").Should().Be("\U0001F308\uFE0F\n");
    }

    // ----- saved again --------------------------------------------------------------------------------

    /// <summary>Object 4, in /Extra, holds the string under test and object 5 is the string itself.</summary>
    private static byte[] FileHolding(byte[] bytes, bool hex) => RawPdf.Build([
        "<</Type/Catalog/Pages 2 0 R/Extra 4 0 R>>",
        "<</Type/Pages/Kids[3 0 R]/Count 1>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]>>",
        "<</Direct " + Written(bytes, hex) + "/Listed[" + Written(bytes, hex) + "]/Indirect 5 0 R>>",
        Written(bytes, hex)
    ]);

    private static PdfDictionary Extra(PdfDocument document) => document.Internals.Catalog.Elements.GetDictionary("/Extra");

    private static void ShouldRead(PdfDocument document, string text)
    {
        var extra = Extra(document).Elements;
        extra.GetString("/Direct").Should().Be(text);
        extra.GetArray("/Listed").Elements.GetString(0).Should().Be(text);
        extra.GetString("/Indirect").Should().Be(text);
    }

    [Test]
    [MatrixDataSource]
    public void AStringSavedUnchangedReadsBackAsTheSameText(
        [Matrix(Text, "plain", "", "line\r\nend\\(")] string text, [Matrix(true, false)] bool hex,
        [Matrix(true, false)] bool incremental)
    {
        using var document = Saved.Open(FileHolding(Marked(text), hex),
            incremental ? PdfDocumentOpenMode.Append : PdfDocumentOpenMode.Modify);
        ShouldRead(document, text);

        byte[] saved;
        if (incremental)
        {
            // The objects holding the strings are written again, and nothing in them changes.
            Extra(document).Elements.SetInteger("/Count", 1);
            var indirect = (PdfStringObject)((Pdf.Advanced.PdfReference)Extra(document).Elements["/Indirect"]).Value;
            indirect.MarkAsChanged();
            using var output = new MemoryStream();
            document.SaveIncremental(output);
            saved = output.ToArray();
        }
        else
        {
            saved = Saved.Bytes(document);
        }

        using var reopened = Saved.Open(saved);
        ShouldRead(reopened, text);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AStringSavedEncryptedReadsBackAsTheSameText(bool hex)
    {
        using var document = Saved.Open(FileHolding(Marked(Text), hex));
        document.SecuritySettings.OwnerPassword = "owner";

        using var reopened = global::PdfPinata.Pdf.IO.PdfReader.Open(new MemoryStream(Saved.Bytes(document)), "owner",
            PdfDocumentOpenMode.Modify);

        ShouldRead(reopened, Text);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void AStringGivenANewValueIsWrittenAsUtf16(bool hex)
    {
        using var document = Saved.Open(FileHolding(Marked(Text), hex));
        Extra(document).Elements.SetString("/Direct", "Ω");
        ((PdfArray)Extra(document).Elements["/Listed"]).Elements[0] = new PdfString("Ω");
        ((PdfStringObject)((Pdf.Advanced.PdfReference)Extra(document).Elements["/Indirect"]).Value).Value = "Ω";

        var saved = Saved.Bytes(document);

        Encoding.Latin1.GetString(saved).Split("<FEFF03A9>").Should().HaveCount(4, "each of the three is written so");
        saved.AsSpan().IndexOf(Mark).Should().Be(-1);
    }

    // ----- bytes that are not text --------------------------------------------------------------------

    [Test]
    [Arguments(new byte[] { 0xEF, 0xBB, 0xBF, 0x30, 0x82, 0x01 })]
    [Arguments(new byte[] { 0xEF, 0xBB, 0xBF, 0xC3, 0xA9 })]
    [Arguments(new byte[] { 0xFE, 0xFF, 0x30, 0x82, 0x01 })]
    [Arguments(new byte[] { 0xFF, 0xFE, 0x30, 0x82 })]
    public void ASignatureValueThatOpensWithAMarkIsReadAsItsBytes(byte[] value)
    {
        var file = RawPdf.Build([
            "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[4 0 R]/SigFlags 3>>>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Annots[4 0 R]>>",
            "<</Type/Annot/Subtype/Widget/FT/Sig/T(s)/Rect[0 0 0 0]/P 3 0 R/V 5 0 R>>",
            "<</Type/Sig/Filter/Adobe.PPKLite/SubFilter/adbe.pkcs7.detached/ByteRange[0 1 2 3]/Contents " + Octal(value) + ">>"
        ]);
        using var document = Saved.Open(file, PdfDocumentOpenMode.Import);

        PdfSignatures.InDocument(document).Single().Contents.Should().Equal(value);
    }

    [Test]
    public void AnExternalFileNameInUtf8IsReadAsItsText()
    {
        var file = RawPdf.Build([
            "<</Type/Catalog/Pages 2 0 R/Metadata 4 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]>>",
            "<</Type/Metadata/Length 0/F" + Hex(Marked(Text)) + ">>stream\n\nendstream"
        ]);
        using var document = Saved.Open(file);

        document.Internals.Catalog.Elements.GetDictionary("/Metadata").Stream.ExternalFile.FileName.Should().Be(Text);
    }

    // ----- content streams ----------------------------------------------------------------------------

    /// <summary>
    ///   A string shown by Tj is character codes, so the mark says nothing there; the /ActualText of an
    ///   inline property list is text.
    /// </summary>
    [Test, Timeout(5000)]
    [Arguments(true)]
    [Arguments(false)]
    public async Task OnlyTheActualTextOfAContentStreamIsDecoded(bool hex)
    {
        var shown = Written(Marked("é"), hex);
        var content = "/Span <</ActualText " + Written(Marked(Text), hex) + ">> BDC BT /F1 12 Tf 10 10 Td (x) Tj ET EMC "
            + "BT /F1 12 Tf 10 50 Td " + shown + " Tj ET";
        var file = RawPdf.Build([
            "<</Type/Catalog/Pages 2 0 R>>",
            "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
            "<</Length " + content.Length + ">>stream\n" + content + "\nendstream",
            "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>"
        ]);

        var runs = await Interruptibly.Run(() =>
        {
            using var document = Saved.Open(file);
            return PdfTextExtractor.ExtractRuns(document.Pages[0]).ToArray();
        });

        runs[0].ActualText.Should().Be(Text);
        runs[1].Text.Should().Be("ï»¿Ã©");
    }
}
