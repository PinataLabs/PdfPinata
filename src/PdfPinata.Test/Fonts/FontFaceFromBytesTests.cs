using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using PdfPinata.Drawing;
using PdfPinata.Drawing.Layout;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Extraction;
using PdfPinata.Test.Helpers;
using TUnit.Core;

namespace PdfPinata.Test.Fonts;

/// <summary>
///   A font face made from bytes and held by the caller (#669): drawn and measured with exactly
///   those bytes, never asked of the font resolver, and never mistaken for another face that
///   calls itself the same.
/// </summary>
public class FontFaceFromBytesTests
{
    private const ushort UnitsPerEm = 2048;

    private const string Text = "Hamburgefonstiv";

    [Test]
    public void AFontOfAFaceMeasuresAsTheResolvedFontOfTheSameFileDoes()
    {
        var ofFace = new XFont(XFontFace.FromBytes(LiberationSans()), 14);
        var resolved = Resolved("Arial", 14);

        DrawnText.MeasuredWidth(Text, ofFace).Should().Be(DrawnText.MeasuredWidth(Text, resolved));
        ofFace.GetHeight().Should().Be(resolved.GetHeight());
        ofFace.Name.Should().Be("Liberation Sans");
    }

    [Test]
    public void AFontOfAFaceWritesTheContentTheResolvedFontOfTheSameFileDoes()
    {
        var ofFace = new XFont(XFontFace.FromBytes(LiberationSans()), 14);

        DrawnText.ContentOf(DrawnText.Page(Text, ofFace))
            .Should().Be(DrawnText.ContentOf(DrawnText.Page(Text, Resolved("Arial", 14))));
    }

    [Test]
    public void TextDrawnWithAFaceReadsBackOutOfTheSavedFile()
    {
        var document = Drawn((Text, new XFont(XFontFace.FromBytes(LiberationSans()), 14)));

        PdfTextExtractor.ExtractText(document.Reopened().Pages[0]).Should().Contain(Text);
    }

    [Test]
    public void TheFaceKeepsACopyOfItsBytes()
    {
        var bytes = LiberationSansWithH(1300);
        var face = XFontFace.FromBytes(bytes);

        Array.Clear(bytes);

        AdvancesOfHEmbeddedIn(Drawn(("H", new XFont(face, 12)))).Should().Equal([Thousandths(1300)],
            "the program a document embeds is cut from the bytes when the document is saved");
    }

    [Test]
    public void ATrueTypeFaceIsEmbeddedAsASubsetOfItsOwnProgram()
    {
        var whole = LiberationSans();
        var document = Drawn(("Hi", new XFont(XFontFace.FromBytes(whole), 12)));

        var descriptor = FontDescriptorsOf(document.Reopened()).Should().ContainSingle().Subject;
        var embedded = ProgramOf(descriptor, "/FontFile2").Stream.UnfilteredValue;

        embedded.Length.Should().BeLessThan(whole.Length / 4, "two glyphs are drawn, of some 2,600");

        var original = new TrueTypeGlyphs(whole);
        var subset = new TrueTypeGlyphs(embedded);
        var drawn = original.GlyphIndexOf('H');
        var neverDrawn = original.GlyphIndexOf('Z');
        subset.LengthOf(drawn).Should().Be(original.LengthOf(drawn));
        subset.LengthOf(neverDrawn).Should().Be(0, "a glyph the page never shows is left out");
    }

    [Test]
    public void AFaceWithPostscriptOutlinesIsEmbeddedAsASubsetOfItsOpenTypeProgram()
    {
        var whole = Asset("SourceCodePro-Regular.otf");
        var ofFace = new XFont(XFontFace.FromBytes(whole), 12);
        var saved = Drawn((Text, ofFace)).Reopened();

        var descriptor = FontDescriptorsOf(saved).Should().ContainSingle().Subject;
        descriptor.Elements.ContainsKey("/FontFile2").Should()
            .BeFalse("'/FontFile2' is defined as a TrueType font program");

        var program = ProgramOf(descriptor, "/FontFile3");
        program.Elements.GetName("/Subtype").Should().Be("/OpenType");
        program.Stream.UnfilteredValue.Length.Should().BeLessThan(whole.Length / 2);

        PdfTextExtractor.ExtractText(saved.Pages[0]).Should().Contain(Text);
        DrawnText.MeasuredWidth(Text, ofFace)
            .Should().Be(DrawnText.MeasuredWidth(Text, Resolved(PinnedFontResolver.CffFamilyName, 12)));
    }

    [Test]
    public void OneFaceIsEmbeddedOnceHoweverManyFontsAreMadeFromIt()
    {
        var face = XFontFace.FromBytes(LiberationSans());

        var document = Drawn(
            ("Body", new XFont(face, 10)),
            ("Heading", new XFont(face, 24)),
            ("Bold", new XFont(face, 10, XFontStyle.Bold)),
            ("Italic", new XFont(face, 10, XFontStyle.Italic)));

        FontDescriptorsOf(document.Reopened()).Should().ContainSingle();
    }

    [Test]
    public void TwoFacesMadeFromEqualBytesAreTwoFontsInOneDocument()
    {
        var document = Drawn(
            ("First", new XFont(XFontFace.FromBytes(LiberationSans()), 10)),
            ("Second", new XFont(XFontFace.FromBytes(LiberationSans()), 10)));

        FontDescriptorsOf(document.Reopened()).Should().HaveCount(2,
            "a document knows a face by the object and not by its name and the sum of its bytes");
    }

    [Test]
    public void TwoFacesOfOneFamilyNameEachEmbedTheirOwnProgramInTheirOwnDocument()
    {
        var narrow = XFontFace.FromBytes(LiberationSansWithH(1000));
        var wide = XFontFace.FromBytes(LiberationSansWithH(1500));
        narrow.FamilyName.Should().Be(wide.FamilyName);

        var first = new PdfDocument();
        var second = new PdfDocument();
        using (var onFirst = XGraphics.FromPdfPage(first.AddPage()))
        using (var onSecond = XGraphics.FromPdfPage(second.AddPage()))
        {
            onFirst.DrawString("H", new XFont(narrow, 12), XBrushes.Black, new XPoint(20, 40));
            onSecond.DrawString("H", new XFont(wide, 12), XBrushes.Black, new XPoint(20, 40));
            onFirst.DrawString("HH", new XFont(narrow, 20), XBrushes.Black, new XPoint(20, 80));
            onSecond.DrawString("HH", new XFont(wide, 20), XBrushes.Black, new XPoint(20, 80));
        }

        AdvancesOfHEmbeddedIn(first).Should().Equal(Thousandths(1000));
        AdvancesOfHEmbeddedIn(second).Should().Equal(Thousandths(1500));
    }

    [Test]
    public void TwoFacesOfOneFamilyNameAreTwoFontsInOneDocument()
    {
        var narrow = new XFont(XFontFace.FromBytes(LiberationSansWithH(1100)), 1000);
        var wide = new XFont(XFontFace.FromBytes(LiberationSansWithH(1600)), 1000);

        DrawnText.MeasuredWidth("H", narrow).Should().BeApproximately(Thousandths(1100), 1e-6);
        DrawnText.MeasuredWidth("H", wide).Should().BeApproximately(Thousandths(1600), 1e-6);

        AdvancesOfHEmbeddedIn(Drawn(("H", narrow), ("H", wide)))
            .Should().BeEquivalentTo([Thousandths(1100), Thousandths(1600)]);
    }

    [Test]
    public void AFaceIsNotTheFaceTheResolverServesUnderItsName()
    {
        var face = XFontFace.FromBytes(LiberationSansWithH(1234));
        var ofFace = new XFont(face, 1000);
        var resolved = Resolved(face.FamilyName, 1000);

        var shipped = new TrueTypeGlyphs(LiberationSans());
        var shippedAdvance = shipped.AdvanceInThousandths(shipped.GlyphIndexOf('H'));

        DrawnText.MeasuredWidth("H", ofFace).Should().BeApproximately(Thousandths(1234), 1e-6);
        DrawnText.MeasuredWidth("H", resolved).Should().BeApproximately(shippedAdvance, 1e-6);

        AdvancesOfHEmbeddedIn(Drawn(("H", ofFace), ("H", resolved)))
            .Should().BeEquivalentTo([Thousandths(1234), shippedAdvance]);
        AdvancesOfHEmbeddedIn(Drawn(("H", resolved), ("H", ofFace)))
            .Should().BeEquivalentTo([Thousandths(1234), shippedAdvance]);
    }

    [Test]
    public async Task OneFaceDrawsIntoManyDocumentsOnManyThreadsAtOnce()
    {
        const int threads = 8;
        var face = XFontFace.FromBytes(LiberationSansWithH(900));

        var failures = new ConcurrentBag<string>();
        using var start = new Barrier(threads);
        var workers = Enumerable.Range(0, threads).Select(thread => Task.Factory.StartNew(() =>
        {
            var style = (XFontStyle)(thread % 4);
            start.SignalAndWait();
            try
            {
                var width = DrawnText.MeasuredWidth("H", new XFont(face, 1000));
                if (Math.Abs(width - Thousandths(900)) > 1e-6)
                    failures.Add($"thread {thread} measured {width}");

                var advances = AdvancesOfHEmbeddedIn(Drawn(("H", new XFont(face, 12, style)), ("H", new XFont(face, 20))));
                if (advances.Count != 1 || Math.Abs(advances[0] - Thousandths(900)) > 1e-6)
                    failures.Add($"thread {thread} embedded {string.Join(", ", advances)}");
            }
            catch (Exception ex)
            {
                failures.Add($"thread {thread} threw {ex.GetType().Name}: {ex.Message}");
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        await Task.WhenAll(workers);

        failures.Should().BeEmpty();
    }

    [Test]
    public void TheFamilyOfAFontOfAFaceAnswersWithTheMetricsOfThatFace()
    {
        const string family = "Face Metrics";
        var face = XFontFace.FromBytes(
            new TrueTypeGlyphs(Asset("NotoSansArabic-Regular.ttf")).WithFamilyName(family));

        var font = new XFont(face, 12);

        face.FamilyName.Should().Be(family);
        font.FontFamily.Name.Should().Be(family);
        font.FontFamily.GetEmHeight(XFontStyle.Regular).Should().Be(1000,
            "that is the em of the face, which is Noto Sans Arabic under another name");
        new XFontFamily(family).GetEmHeight(XFontStyle.Regular).Should().Be(UnitsPerEm,
            "the resolver answers a name it does not know with Liberation Sans");
    }

    [Test]
    [Arguments(XFontStyle.Bold)]
    [Arguments(XFontStyle.Italic)]
    [Arguments(XFontStyle.BoldItalic)]
    public void AStyleTheFaceLacksIsSimulatedAsItIsForAResolvedFamilyOfOneFile(XFontStyle style)
    {
        var face = XFontFace.FromBytes(LiberationSans());
        var ofFace = new XFont(face, 20, style);

        var resolved = Resolved(PinnedFontResolver.DefaultBoldFamilyName, 20, style);

        var content = DrawnText.ContentOf(DrawnText.Page(Text, ofFace));
        content.Should().Be(DrawnText.ContentOf(DrawnText.Page(Text, resolved)));
        content.Should().NotBe(DrawnText.ContentOf(DrawnText.Page(Text, new XFont(face, 20))),
            "a simulated style is drawn differently from the face as it stands");
        DrawnText.MeasuredWidth(Text, ofFace).Should().Be(DrawnText.MeasuredWidth(Text, resolved));
    }

    [Test]
    public void ABoldFaceIsDrawnAsItIsWhateverWeightIsAskedFor()
    {
        var face = XFontFace.FromBytes(Asset("LiberationSans-Bold.ttf"));
        face.IsBold.Should().BeTrue();
        face.IsItalic.Should().BeFalse();

        var resolved = DrawnText.ContentOf(DrawnText.Page(Text, Resolved("Arial", 20, XFontStyle.Bold)));

        DrawnText.ContentOf(DrawnText.Page(Text, new XFont(face, 20, XFontStyle.Bold))).Should().Be(resolved);
        DrawnText.ContentOf(DrawnText.Page(Text, new XFont(face, 20))).Should().Be(resolved,
            "a weight the face has cannot be taken away");
    }

    [Test]
    public void AFaceOfACollectionIsTheOneItsIndexNames()
    {
        var collection = TrueTypeCollectionBuilder.Build(LiberationSansWithH(1300), Asset("LiberationSans-Bold.ttf"));

        var first = XFontFace.FromBytes(collection);
        var second = XFontFace.FromBytes(collection, 1);

        first.IsBold.Should().BeFalse();
        second.IsBold.Should().BeTrue();
        DrawnText.MeasuredWidth("H", new XFont(first, 1000)).Should().BeApproximately(Thousandths(1300), 1e-6);
        AdvancesOfHEmbeddedIn(Drawn(("H", new XFont(first, 12)))).Should().Equal(Thousandths(1300));
    }

    [Test]
    public void AFaceIndexACollectionDoesNotHaveIsRefusedByTheNumberOfFacesItHas()
    {
        var collection = TrueTypeCollectionBuilder.Build(LiberationSans(), Asset("LiberationSans-Bold.ttf"));

        var act = () => XFontFace.FromBytes(collection, 2);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*holds 2 faces*face 2*")
            .Which.ParamName.Should().Be("faceIndex");
    }

    [Test]
    public void AFaceIndexOtherThanZeroIsRefusedOfBytesThatAreOneFont()
    {
        var act = () => XFontFace.FromBytes(LiberationSans(), 1);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*not a collection*")
            .Which.ParamName.Should().Be("faceIndex");
    }

    [Test]
    public void ANegativeFaceIndexIsRefusedByTheNumberOfFacesThereAre()
    {
        var collection = TrueTypeCollectionBuilder.Build(LiberationSans(), Asset("LiberationSans-Bold.ttf"));

        var ofOneFont = () => XFontFace.FromBytes(LiberationSans(), -1);
        var ofACollection = () => XFontFace.FromBytes(collection, -1);

        ofOneFont.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*not a collection*face 0 alone*")
            .Which.ParamName.Should().Be("faceIndex");
        ofACollection.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*holds 2 faces*face -1*")
            .Which.ParamName.Should().Be("faceIndex");
    }

    [Test]
    public void NoBytesAtAllAreRefused()
    {
        var act = () => XFontFace.FromBytes(null);

        act.Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("bytes");
    }

    [Test]
    public void BytesThatAreSomeOtherFileAreRefusedByTheirSignature()
    {
        var act = () => XFontFace.FromBytes(Encoding.ASCII.GetBytes("%PDF-1.7 and nothing like a font program"));

        Refusal(act).WithMessage("*not a TrueType or OpenType font program*0x25504446*");
    }

    [Test]
    public void BytesTooFewToBeAFontProgramAreRefused()
    {
        var act = () => XFontFace.FromBytes([0, 1, 0, 0]);

        Refusal(act).WithMessage("*4 bytes*");
    }

    [Test]
    [Arguments("wOFF", "WOFF")]
    [Arguments("wOF2", "WOFF2")]
    public void ACompressedWebFontIsRefusedByNameAndTheCallerToldToDecodeIt(string signature, string format)
    {
        var bytes = new byte[64];
        Encoding.ASCII.GetBytes(signature).CopyTo(bytes, 0);

        var act = () => XFontFace.FromBytes(bytes);

        Refusal(act).WithMessage("*a " + format + " file*Decode*");
    }

    [Test]
    [Arguments("LiberationSans-Regular.ttf", "OS/2")]
    [Arguments("LiberationSans-Regular.ttf", "cmap")]
    [Arguments("LiberationSans-Regular.ttf", "glyf")]
    [Arguments("SourceCodePro-Regular.otf", "CFF ")]
    public void AFontProgramWithoutATableTheLibraryReadsIsRefusedByTheNameOfTheTable(string file, string tag)
    {
        var act = () => XFontFace.FromBytes(WithoutTable(Asset(file), tag));

        Refusal(act).WithMessage("*no *'" + tag + "'*table*");
    }

    // The encoding of a cmap record does not say the format of its subtable, and a Unicode one of
    // platform 0 may be format 12.
    [Test]
    public void AFormat12SubtableUnderABmpEncodingIsPassedOverForTheFormat4One()
    {
        var bytes = WithAFormat12SubtableFirst(LiberationSans());

        var document = new PdfDocument();
        Draw(document, XFontFace.FromBytes(LiberationSans()));
        Draw(document, XFontFace.FromBytes(bytes));

        DrawnText.Glyphs(document.Pages[1]).Should().Equal(DrawnText.Glyphs(document.Pages[0]))
            .And.NotContain(0);

        static void Draw(PdfDocument document, XFontFace face)
        {
            using var gfx = XGraphics.FromPdfPage(document.AddPage());
            gfx.DrawString("Plain", new XFont(face, 20), XBrushes.Black, new XPoint(20, 40));
        }
    }

    [Test]
    [Arguments(200, "*more tables than it holds*")]
    [Arguments(40_000, "*cut short or damaged*table is said to end at byte*40000 bytes*")]
    public void AFontProgramCutShortIsRefused(int length, string why)
    {
        var act = () => XFontFace.FromBytes(LiberationSans()[..length]);

        Refusal(act).WithMessage(why);
    }

    [Test]
    public void ATableSaidToLieOutsideTheBytesIsRefusedByItsNameThoughNothingReadsIt()
    {
        var font = LiberationSans();
        font[DirectoryRecordOf(font, "kern") + 12] = 0x7F;

        var act = () => XFontFace.FromBytes(font);

        Refusal(act).WithMessage("*cut short or damaged*'kern'*");
    }

    /// <summary>
    ///   A document could be drawn with each of these and fail only when it was saved, or when the
    ///   first text was drawn. The face is where the caller can still choose another font.
    /// </summary>
    [Test]
    [Arguments("post", 0, "*post table format*")]
    [Arguments("head", 18, "*no design units to the em*")]
    [Arguments("loca", 4000, "*'loca' table places glyph 999 outside*")]
    public void AProgramDamagedInWhatDrawingAndSavingReadIsRefusedWhenTheFaceIsMade(string tag, int at, string why)
    {
        var font = LiberationSans();
        var table = new TrueTypeGlyphs(font).TableRecords.Single(record => record.Tag == tag);
        Array.Clear(font, table.Offset + at, 4);
        if (tag == "post")
            font[table.Offset] = 9;

        var act = () => XFontFace.FromBytes(font);

        Refusal(act).WithMessage(why);
    }

    /// <summary>
    ///   Liberation Sans with one byte of its table directory changed, so that <c>GPOS</c> is said
    ///   to begin inside another table. Read as a layout table, those bytes list scripts until
    ///   memory runs out. Text drawn with no shaper needs no layout table, so the face is drawn as
    ///   the undamaged one is, in a few megabytes.
    /// </summary>
    [Test, Timeout(60_000)]
    public async Task AFontWhoseLayoutTableIsDamagedIsDrawnWithoutThatTableBeingRead()
    {
        var damaged = WithGposSaidToBeginInsideAnotherTable();

        var (content, embedded, allocated) = await StoppedAfter(TimeSpan.FromSeconds(10), () =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var font = new XFont(XFontFace.FromBytes(damaged), 14);
            var page = DrawnText.ContentOf(DrawnText.Page(Text, font));
            var saved = Drawn((Text, font)).Reopened();
            return (page, FontDescriptorsOf(saved).Count, GC.GetAllocatedBytesForCurrentThread() - before);
        });

        content.Should().Be(DrawnText.ContentOf(DrawnText.Page(Text, new XFont(XFontFace.FromBytes(LiberationSans()), 14))));
        embedded.Should().Be(1);
        allocated.Should().BeLessThan(64 * 1024 * 1024);
    }

    /// <summary>
    ///   The same font served by the font resolver: the layout tables are no more read for a font
    ///   asked for by name.
    /// </summary>
    [Test, Timeout(60_000)]
    public async Task AResolvedFontWhoseLayoutTableIsDamagedIsDrawnWithoutThatTableBeingRead()
    {
        const string family = "Layout Table Elsewhere";
        PinnedFontResolver.Register(family, WithGposSaidToBeginInsideAnotherTable());

        var (embedded, allocated) = await StoppedAfter(TimeSpan.FromSeconds(10), () =>
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var saved = Drawn((Text, Resolved(family, 14))).Reopened();
            return (FontDescriptorsOf(saved).Count, GC.GetAllocatedBytesForCurrentThread() - before);
        });

        embedded.Should().Be(1);
        allocated.Should().BeLessThan(64 * 1024 * 1024);
    }

    [Test]
    public void TextInAFaceCannotBeOutlinedAndTheRefusalSaysWhy()
    {
        var font = new XFont(XFontFace.FromBytes(LiberationSans()), 12);

        var act = () => new XGraphicsPath().AddString("Outline", font.FontFamily, font.Style, font.Size,
            new XPoint(0, 0), XStringFormats.Default);

        act.Should().Throw<NotSupportedException>().WithMessage("*XFontFace*GlyphOutlineProvider*");
    }

    [Test]
    public void ADropCapInAFaceIsDrawnWithThatFace()
    {
        var face = XFontFace.FromBytes(LiberationSansWithH(1700));
        var body = new XFont(face, 10);

        var document = new PdfDocument();
        using (var gfx = XGraphics.FromPdfPage(document.AddPage()))
        {
            var formatter = new XTextFormatter(gfx) { DropCap = new XDropCap(body, 2) };
            formatter.DrawString("Hamburgefonstiv is set in two lines of text beside a capital.", body,
                XBrushes.Black, new XRect(40, 40, 200, 200));
        }

        AdvancesOfHEmbeddedIn(document).Should().Equal([Thousandths(1700)],
            "a cap asked of the resolver by family name would embed the shipped Liberation Sans as well");
    }

    [Test]
    public void AFaceIsDrawnWithWhereNoFontResolverIsSetAndTheResolverCanStillBeSetAfterwards()
    {
        const string arabicLetter = "\u0634";

        var (saved, resolvedName, letter) = OnAColdCopyOfTheLibrary(library =>
        {
            Type Named(string name) => library.GetType("PdfPinata." + name, throwOnError: true);

            var settings = Named("Fonts.GlobalFontSettings");
            bool ResolverIsSet() => (bool)settings.GetProperty("IsFontResolverSet").GetValue(null);

            settings.GetProperty("TextShaper").SetValue(null,
                Activator.CreateInstance(Named("Fonts.TypographyTextShaper")));
            settings.GetProperty("FontFallback").SetValue(null,
                Activator.CreateInstance(Named("Fonts.FontFallbackList"), [new[] { "Noto Sans Arabic" }]));

            var face = Named("Drawing.XFontFace").GetMethod("FromBytes").Invoke(null, [LiberationSans(), 0]);
            var fontType = Named("Drawing.XFont");
            var styles = Named("Drawing.XFontStyle");
            var regular = Activator.CreateInstance(fontType, face, 12.0);
            var boldItalic = Activator.CreateInstance(fontType, face, 12.0, Enum.Parse(styles, "BoldItalic"));

            var graphicsType = Named("Drawing.XGraphics");
            object GraphicsOf(object ofDocument)
            {
                var page = ofDocument.GetType().GetMethod("AddPage", Type.EmptyTypes).Invoke(ofDocument, null);
                return graphicsType.GetMethod("FromPdfPage", [page.GetType()]).Invoke(null, [page]);
            }

            var document = Activator.CreateInstance(Named("Pdf.PdfDocument"));
            var gfx = GraphicsOf(document);
            var black = Named("Drawing.XBrushes").GetProperty("Black").GetValue(null);
            var drawString = graphicsType.GetMethod("DrawString",
                [typeof(string), fontType, Named("Drawing.XBrush"), typeof(double), typeof(double)]);
            var measureString = graphicsType.GetMethod("MeasureString", [typeof(string), fontType]);
            double WidthOf(string text, object font)
            {
                var measuring = GraphicsOf(Activator.CreateInstance(Named("Pdf.PdfDocument")));
                var size = measureString.Invoke(measuring, [text, font]);
                ((IDisposable)measuring).Dispose();
                return (double)size.GetType().GetProperty("Width").GetValue(size);
            }

            drawString.Invoke(gfx, [Text, regular, black, 20.0, 40.0]);
            drawString.Invoke(gfx, [Text + " " + arabicLetter, boldItalic, black, 20.0, 80.0]);
            var withNothingToFallBackTo = WidthOf(arabicLetter, regular);
            ((IDisposable)gfx).Dispose();

            var stream = new MemoryStream();
            document.GetType().GetMethod("Save", [typeof(Stream)]).Invoke(document, [stream]);

            ResolverIsSet().Should().BeFalse("drawing with a face sets nothing");

            var resolver = Activator.CreateInstance(Named("Utils.InMemoryFontResolver"));
            var addFont = resolver.GetType().GetMethod("AddFont", [typeof(byte[])]);
            addFont.Invoke(resolver, [LiberationSans()]);
            addFont.Invoke(resolver, [Asset("NotoSansArabic-Regular.ttf")]);
            settings.GetProperty("FontResolver").SetValue(null, resolver);

            ResolverIsSet().Should().BeTrue();
            var byName = Activator.CreateInstance(fontType, "Liberation Sans", 12.0);
            var arabic = Activator.CreateInstance(fontType, "Noto Sans Arabic", 12.0);
            var letter = (Before: withNothingToFallBackTo, After: WidthOf(arabicLetter, regular),
                InItsOwnFace: WidthOf(arabicLetter, arabic));

            return (stream.ToArray(), (string)fontType.GetProperty("Name").GetValue(byName), letter);
        });

        resolvedName.Should().Be("Liberation Sans", "the resolver set afterwards is the one that answers");
        letter.After.Should().Be(letter.InItsOwnFace,
            "having had no resolver to fall back through is not remembered as having no fallback");
        letter.Before.Should().NotBe(letter.InItsOwnFace);
        PdfTextExtractor.ExtractText(Saved.Open(saved).Pages[0]).Should().Contain(Text);
    }

    private static T OnAColdCopyOfTheLibrary<T>(Func<Assembly, T> work)
    {
        var context = new AssemblyLoadContext("cold PdfPinata font faces", isCollectible: true);
        try
        {
            return work(context.LoadFromAssemblyPath(typeof(XFontFace).Assembly.Location));
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
            throw;
        }
        finally
        {
            context.Unload();
        }
    }

    private static byte[] Asset(string file) =>
        File.ReadAllBytes(PathHelper.GetInstance().GetAssetPath("Fonts", file));

    private static byte[] LiberationSans() => Asset("LiberationSans-Regular.ttf");

    private static byte[] LiberationSansWithH(ushort advance) =>
        new TrueTypeGlyphs(LiberationSans()).WithAdvanceOf('H', advance);

    private static double Thousandths(ushort advance) => advance * 1000.0 / UnitsPerEm;

    private static XFont Resolved(string family, double size, XFontStyle style = XFontStyle.Regular) =>
        new(family, size, style, new XPdfFontOptions(PdfFontEncoding.Unicode));

    private static PdfDocument Drawn(params (string Text, XFont Font)[] lines)
    {
        var document = new PdfDocument();
        using var gfx = XGraphics.FromPdfPage(document.AddPage());
        for (var idx = 0; idx < lines.Length; idx++)
            gfx.DrawString(lines[idx].Text, lines[idx].Font, XBrushes.Black, new XPoint(20, 40 + idx * 40));

        return document;
    }

    private static List<PdfDictionary> FontDescriptorsOf(PdfDocument saved) =>
        [..saved.Internals.GetAllObjects()
            .OfType<PdfDictionary>()
            .Where(dictionary => dictionary.Elements.GetName("/Type") == "/FontDescriptor")];

    private static PdfDictionary ProgramOf(PdfDictionary descriptor, string key)
    {
        var program = descriptor.Elements[key];
        return (PdfDictionary)(program is PdfReference reference ? reference.Value : program);
    }

    private static List<double> AdvancesOfHEmbeddedIn(PdfDocument document)
    {
        var glyphOfH = new TrueTypeGlyphs(LiberationSans()).GlyphIndexOf('H');
        return [..FontDescriptorsOf(document.Reopened())
            .Select(descriptor => new TrueTypeGlyphs(ProgramOf(descriptor, "/FontFile2").Stream.UnfilteredValue))
            .Select(program => program.AdvanceInThousandths(glyphOfH))];
    }

    private static byte[] WithoutTable(byte[] font, string tag)
    {
        var patched = (byte[])font.Clone();
        Encoding.ASCII.GetBytes("zzzz").CopyTo(patched, DirectoryRecordOf(font, tag));
        return patched;
    }

    private static byte[] WithGposSaidToBeginInsideAnotherTable()
    {
        var font = LiberationSans();
        font[DirectoryRecordOf(font, "GPOS") + 9] = 0;
        return font;
    }

    /// <summary>
    ///   The font with a cmap that files a format 12 subtable, of no characters, under platform 0 and
    ///   encoding 3, ahead of the subtables it had.
    /// </summary>
    private static byte[] WithAFormat12SubtableFirst(byte[] font)
    {
        var directory = DirectoryRecordOf(font, "cmap");
        var start = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(directory + 8));
        var length = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(directory + 12));
        var old = font.AsSpan(start, length);
        int count = BinaryPrimitives.ReadUInt16BigEndian(old[2..]);

        const int record = 8, format12Header = 16;
        var format12 = length + record;
        var cmap = new byte[format12 + format12Header];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2), (ushort)(count + 1));
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6), 3);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8), (uint)format12);
        old[4..].CopyTo(cmap.AsSpan(4 + record));
        for (var at = 4 + record; at < 4 + record * (count + 1); at += record)
        {
            var offset = BinaryPrimitives.ReadUInt32BigEndian(cmap.AsSpan(at + 4));
            BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(at + 4), offset + record);
        }

        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(format12), 12);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(format12 + 4), format12Header);

        var end = (font.Length + 3) & ~3;
        var patched = new byte[end + ((cmap.Length + 3) & ~3)];
        font.CopyTo(patched, 0);
        cmap.CopyTo(patched, end);
        BinaryPrimitives.WriteUInt32BigEndian(patched.AsSpan(directory + 8), (uint)end);
        BinaryPrimitives.WriteUInt32BigEndian(patched.AsSpan(directory + 12), (uint)cmap.Length);
        return patched;
    }

    /// <summary>
    ///   Where the table directory describes a table: its tag, then its checksum, offset and
    ///   length, four bytes each.
    /// </summary>
    private static int DirectoryRecordOf(byte[] font, string tag)
    {
        var tableCount = (font[4] << 8) | font[5];
        for (var record = 12; record < 12 + tableCount * 16; record += 16)
        {
            if (Encoding.ASCII.GetString(font, record, 4) == tag)
                return record;
        }

        throw new InvalidOperationException("the font has no '" + tag + "' table");
    }

    /// <summary>
    ///   Runs work that a damaged font may send into a read without end, and stops it at the limit.
    /// </summary>
    /// <remarks>
    ///   <see cref="Interruptibly"/> leaves such work running once its test has timed out, which
    ///   is harmless while the work only spins. The read these tests guard against also keeps what
    ///   it allocates, 1.5 GB in eleven seconds when it was measured, so left running it ends the
    ///   test host and every test in it. Aborting the thread is the one way to stop it from
    ///   outside. An abort can leave shared state half written, which is why the runtime calls it
    ///   obsolete. It happens here only where the test has already failed.
    /// </remarks>
    private static async Task<T> StoppedAfter<T>(TimeSpan limit, Func<T> work)
    {
        using var stop = new CancellationTokenSource();
        var running = Interruptibly.Run(() =>
        {
            T result = default;
#pragma warning disable SYSLIB0046
            ControlledExecution.Run(() => result = work(), stop.Token);
#pragma warning restore SYSLIB0046
            return result;
        });

        if (await Task.WhenAny(running, Task.Delay(limit)) != running)
            stop.Cancel();

        try
        {
            return await running;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("The font was still being read after " + limit + " and the read was stopped.");
        }
    }

    private static AwesomeAssertions.Specialized.ExceptionAssertions<ArgumentException> Refusal(Func<XFontFace> act)
    {
        var refusal = act.Should().ThrowExactly<ArgumentException>();
        refusal.Which.ParamName.Should().Be("bytes");
        return refusal;
    }
}
