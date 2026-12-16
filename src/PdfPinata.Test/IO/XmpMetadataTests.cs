using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Metadata;
using PdfPinata.Pdf.Security;
using PdfPinata.Test.Helpers;
using TUnit.Core;

// This namespace has a PdfReader of its own, so the one that opens documents needs saying in full.
using Reader = PdfPinata.Pdf.IO.PdfReader;

namespace PdfPinata.Test.IO;

/// <summary>
///   A document could not say what standard it claimed to meet. <c>/Metadata</c> was a key-name
///   constant on the catalog, on the page and on the image, with no writer behind any of them, and
///   there was no output intent and no notion of conformance — so PDF/A was out of reach, and with
///   it the hybrid e-invoice formats that are built on PDF/A-3.
///
///   <see cref="XmpMetadata"/> is the packet; <see cref="PdfDocumentOptions.Conformance"/> is the
///   claim, and it is enforced rather than merely stamped on.
/// </summary>
public class XmpMetadataTests
{
    private const string Title = ConformingDocument.Title;
    private static readonly byte[] SomeProfile = ConformingDocument.SomeProfile;

    private static readonly XNamespace PdfaSchema = "http://www.aiim.org/pdfa/ns/schema#";
    private static readonly XNamespace PdfaProperty = "http://www.aiim.org/pdfa/ns/property#";

    [Test]
    public void ADocumentGetsNoMetadataPacketUnlessItAsksForOne()
    {
        var bytes = Save(_ => { });

        Latin1(bytes).Should().NotContain("xpacket",
            "the packet is several hundred bytes and most documents have no use for it");
    }

    [Test]
    public void AskingForMetadataWritesAPacketThatSaysWhatTheDocumentSays()
    {
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.Info.Author = "Ada Lovelace";
        });

        var text = Latin1(bytes);
        text.Should().Contain("<?xpacket begin=");
        text.Should().Contain("<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">" + Title);
        text.Should().Contain("<rdf:li>Ada Lovelace</rdf:li>");
    }

    [Test]
    public void ThePacketIsLeftUncompressedSoThatAScannerCanFindIt()
    {
        // The xpacket markers exist so a tool can find the metadata by reading the bytes without
        // parsing the PDF around them, and a compressed packet is invisible to one.
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.Options.CompressContentStreams = true;
        });

        Latin1(bytes).Should().Contain("<x:xmpmeta");
    }

    [Test]
    public void AConformanceClaimSaysWhichPartAndWhichLevel()
    {
        var bytes = Save(Conforming(PdfAConformance.PdfA3B));

        var text = Latin1(bytes);
        text.Should().Contain("<pdfaid:part>3</pdfaid:part>");
        text.Should().Contain("<pdfaid:conformance>B</pdfaid:conformance>");
    }

    [Test]
    [Arguments(PdfAConformance.PdfA1B, "1")]
    [Arguments(PdfAConformance.PdfA2B, "2")]
    [Arguments(PdfAConformance.PdfA3B, "3")]
    public void EachProfileNamesItsOwnPartOfTheStandard(PdfAConformance conformance, string part)
    {
        var bytes = Save(Conforming(conformance));

        Latin1(bytes).Should().Contain("<pdfaid:part>" + part + "</pdfaid:part>");
    }

    [Test]
    public void AConformingDocumentEmbedsItsOutputIntentProfile()
    {
        var bytes = Save(Conforming(PdfAConformance.PdfA3B));

        var text = Latin1(bytes);
        text.Should().Contain("/OutputIntent");
        text.Should().Contain("/GTS_PDFA1", "the subtype names the family and not the part, for every part");
        text.Should().Contain("/DestOutputProfile");
        text.Should().Contain("NOT-AN-ICC-PROFILE", "the profile is embedded rather than referenced by name");
    }

    [Test]
    public void AnEncryptedDocumentMayNotClaimConformance()
    {
        var saving = () => Save(document =>
        {
            Conforming(PdfAConformance.PdfA2B)(document);
            document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
            document.SecuritySettings.OwnerPassword = "12343";
        });

        saving.Should().Throw<InvalidOperationException>().WithMessage("*may not be encrypted*");
    }

    [Test]
    public void ADocumentWithNoTitleMayNotClaimConformance()
    {
        var saving = () => Save(document =>
        {
            Conforming(PdfAConformance.PdfA2B)(document);
            document.Info.Title = "";
        });

        saving.Should().Throw<InvalidOperationException>().WithMessage("*has to have a title*");
    }

    [Test]
    public void ATitleOfNothingXmlCanWriteIsNoTitle()
    {
        var saving = () => Save(document =>
        {
            Conforming(PdfAConformance.PdfA2B)(document);
            document.Info.Title = "\u0000\uFFFE";
        });

        saving.Should().Throw<InvalidOperationException>().WithMessage("*has to have a title*");
    }

    [Test]
    public void AnRgbDocumentThatNamesNoProfileIsGivenTheOneThatDescribesIt()
    {
        // Colours written as RGB by a library nobody told otherwise are sRGB, so supplying it is a
        // description rather than a guess — and every caller claiming PDF/A used to have to go and
        // find a profile before the writer would save anything at all.
        var bytes = Save(document => document.Options.Conformance = PdfAConformance.PdfA2B);

        var text = Latin1(bytes);
        text.Should().Contain("/OutputIntent");
        text.Should().Contain("(sRGB IEC61966-2.1)", "the condition is known, so it is named");
        text.Should().Contain("acsp", "the profile itself is embedded, not merely referred to");
    }

    [Test]
    public void WhatTheCallerSuppliedIsWhatGoesIn()
    {
        var bytes = Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.OutputIntentIccProfile = SomeProfile;
        });

        var text = Latin1(bytes);
        text.Should().Contain("NOT-AN-ICC-PROFILE");
        text.Should().Contain("(Custom)", "a caller who named no condition is not given one");
        text.Should().NotContain("sRGB IEC61966-2.1");
    }

    [Test]
    public void ACallerWhoNamedAConditionKeepsTheirName()
    {
        // Said something specific, so this is not the place to argue with it — only the placeholder
        // nobody chose gives way to the condition the built-in profile describes.
        var bytes = Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.OutputIntentIdentifier = "Coated FOGRA39";
        });

        Latin1(bytes).Should().Contain("(Coated FOGRA39)").And.NotContain("(sRGB IEC61966-2.1)");
    }

    [Test]
    public void ACmykDocumentWithNoProfileMayNotClaimConformance()
    {
        // The same four numbers are a different colour on every press, so there is nothing true to
        // supply and the message says what to do instead.
        var saving = () => Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.ColorMode = PdfColorMode.Cmyk;
        });

        saving.Should().Throw<InvalidOperationException>().WithMessage("*OutputIntentIccProfile*");
    }

    [Test]
    public void AnUndefinedColourModeWithNoProfileMayNotClaimConformanceEither()
    {
        // Undefined writes every colour as the XColor gave it, so the document may hold RGB and
        // CMYK together and no one profile describes it.
        var saving = () => Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.ColorMode = PdfColorMode.Undefined;
        });

        saving.Should().Throw<InvalidOperationException>().WithMessage("*Undefined*");
    }

    [Test]
    public void TheComponentCountComesFromTheProfileRatherThanFromTheColourMode()
    {
        // /N has to agree with the profile's own colour space, and the colour mode does not decide
        // that. A caller in Undefined mode — which writes each colour as the XColor gave it — who
        // supplies a CMYK profile was getting /N 3 over four-component data, which is a broken
        // output intent in a document whose whole point is that it validates.
        var bytes = Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.ColorMode = PdfColorMode.Undefined;
            document.Options.OutputIntentIccProfile = ProfileFor("CMYK");
        });

        Latin1(bytes).Should().Contain("/N 4");
    }

    [Test]
    public void AGreyProfileSaysOneComponent()
    {
        var bytes = Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.OutputIntentIccProfile = ProfileFor("GRAY");
        });

        Latin1(bytes).Should().Contain("/N 1");
    }

    [Test]
    [Arguments("CMY ", 3)]
    [Arguments("Luv ", 3)]
    // ICC.1:2010 Table 19's nCLR family for multi-channel devices: the leading character spells
    // the component count in hex, from '2CLR' (2) up through '9CLR' (9) and 'ACLR' (10) up through
    // 'FCLR' (15).
    [Arguments("2CLR", 2)]
    [Arguments("9CLR", 9)]
    [Arguments("ACLR", 10)]
    [Arguments("FCLR", 15)]
    public void AMultiChannelOrFixedThreeComponentProfileSaysItsOwnComponentCount(
        string space, int components)
    {
        var bytes = Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.OutputIntentIccProfile = ProfileFor(space);
        });

        Latin1(bytes).Should().Contain("/N " + components);
    }

    [Test]
    public void AProfileTooShortToReadFallsBackToWhatTheColourModeImplies()
    {
        // Nothing in this library parses a profile, and these tests hand it legible stand-ins
        // rather than real ones — so an unreadable header must not throw.
        var bytes = Save(document =>
        {
            document.Options.Conformance = PdfAConformance.PdfA2B;
            document.Options.ColorMode = PdfColorMode.Cmyk;
            document.Options.OutputIntentIccProfile = SomeProfile;
        });

        Latin1(bytes).Should().Contain("/N 4");
    }

    [Test]
    public void TheBuiltInProfileSaysThreeComponents()
    {
        var bytes = Save(document => document.Options.Conformance = PdfAConformance.PdfA2B);

        Latin1(bytes).Should().Contain("/N 3");
    }

    /// <summary>
    ///   A profile header real enough to be read: the <c>acsp</c> file signature where one belongs
    ///   and the given data colour space where one belongs. Not a profile a validator would accept,
    ///   which is the point — this is about what the writer reads out of the header.
    /// </summary>
    private static byte[] ProfileFor(string space)
    {
        var profile = new byte[128];
        Encoding.ASCII.GetBytes(space).CopyTo(profile, 16);
        "acsp"u8.CopyTo(profile.AsSpan(36));
        return profile;
    }

    [Test]
    public void TheProfileHandedOutIsACopy()
    {
        // An array is mutable, and a caller who edited a shared one would change what every later
        // document said about its colours.
        var first = PdfOutputIntents.SrgbProfile;
        first[0] = 0xFF;

        PdfOutputIntents.SrgbProfile.Should().NotEqual(first);
        PdfOutputIntents.SrgbProfile[36..40].Should().Equal("acsp"u8.ToArray());
    }

    [Test]
    public void TheVersionIsRaisedToWhatTheClaimedProfileIsDefinedAgainst()
    {
        Latin1(Save(Conforming(PdfAConformance.PdfA1B))).Should().StartWith("%PDF-1.4");
        Latin1(Save(Conforming(PdfAConformance.PdfA2B))).Should().StartWith("%PDF-1.7");
    }

    [Test]
    public void ADocumentAlreadyPastPdfOnePointFourMayNotClaimPdfA1()
    {
        // Raising a low version is not enough on its own: a document that has already asked for
        // something newer keeps the newer version, and would then carry a PDF/A-1 claim over a
        // header PDF/A-1 does not allow. Asking for a cross-reference stream is one way to get
        // there without meaning to.
        var saving = () => Save(document =>
        {
            Conforming(PdfAConformance.PdfA1B)(document);
            document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;
        });

        saving.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-1*");
    }

    // ── ClaimConformance: refused at the claim, where the checks can be settled that early ───────

    [Test]
    public void ClaimingConformanceChecksTheTitleImmediately()
    {
        var document = new PdfDocument();

        var claiming = () => document.ClaimConformance(PdfAConformance.PdfA2B);

        claiming.Should().Throw<InvalidOperationException>().WithMessage("*has to have a title*");
        document.Options.Conformance.Should().Be(PdfAConformance.None,
            "a refused claim must not half-set what it refused to make");
    }

    [Test]
    public void ClaimingConformanceChecksEncryptionImmediately()
    {
        var document = new PdfDocument();
        document.Info.Title = Title;
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        document.SecuritySettings.OwnerPassword = "12343";

        var claiming = () => document.ClaimConformance(PdfAConformance.PdfA2B);

        claiming.Should().Throw<InvalidOperationException>().WithMessage("*may not be encrypted*");
    }

    [Test]
    public void ClaimingConformanceChecksACmykColourModeImmediately()
    {
        var document = new PdfDocument();
        document.Info.Title = Title;
        document.Options.ColorMode = PdfColorMode.Cmyk;

        var claiming = () => document.ClaimConformance(PdfAConformance.PdfA2B);

        claiming.Should().Throw<InvalidOperationException>().WithMessage("*OutputIntentIccProfile*");
    }

    [Test]
    public void ClaimingConformanceChecksAnUndefinedColourModeImmediately()
    {
        var document = new PdfDocument();
        document.Info.Title = Title;
        document.Options.ColorMode = PdfColorMode.Undefined;

        var claiming = () => document.ClaimConformance(PdfAConformance.PdfA2B);

        claiming.Should().Throw<InvalidOperationException>().WithMessage("*Undefined*");
    }

    [Test]
    public void ClaimingPdfA1OverACrossReferenceStreamIsRefusedImmediately()
    {
        // The version a cross-reference stream implies is not raised until the document is
        // written, which used to be the reason this rule could only be asked at Save. Checked here
        // directly against the setting rather than against the version it would eventually raise.
        var document = new PdfDocument();
        document.Info.Title = Title;
        document.Options.CrossReferenceFormat = PdfCrossReferenceFormat.Stream;

        var claiming = () => document.ClaimConformance(PdfAConformance.PdfA1B);

        claiming.Should().Throw<InvalidOperationException>().WithMessage("*PDF/A-1*");
    }

    [Test]
    public void ClaimingConformanceSucceedsWhenEverythingItCanCheckIsAlreadyTrue()
    {
        var document = new PdfDocument();
        document.Info.Title = Title;
        document.Options.OutputIntentIccProfile = SomeProfile;

        document.ClaimConformance(PdfAConformance.PdfA2B);

        document.Options.Conformance.Should().Be(PdfAConformance.PdfA2B);
    }

    [Test]
    public void ARefusedClaimLeavesWhateverWasClaimedBeforeInPlace()
    {
        var document = new PdfDocument();
        document.Info.Title = Title;
        document.ClaimConformance(PdfAConformance.PdfA3B);

        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        document.SecuritySettings.OwnerPassword = "12343";

        var claiming = () => document.ClaimConformance(PdfAConformance.PdfA2B);

        claiming.Should().Throw<InvalidOperationException>();
        document.Options.Conformance.Should().Be(PdfAConformance.PdfA3B,
            "a refused reclaim should not half-change what the document already claims");
    }

    [Test]
    public void ClaimingConformanceDoesNotCheckForAnAttachmentAddedAfterwards()
    {
        // Attachments cannot be checked at the claim: a caller may legitimately claim PDF/A-3 and
        // attach a file afterwards, which is exactly what FacturXInvoice does. That rule is not
        // moved early — it stays at Save, checked against the document as it stands there.
        var document = new PdfDocument();
        _ = document.AddPage();
        document.Info.Title = Title;

        document.ClaimConformance(PdfAConformance.PdfA1B);
        document.Attachments.Add("data.xml", "<x/>"u8.ToArray(),
            PdfAFRelationship.Data, "Data", "text/xml");

        var saving = () =>
        {
            using var output = new MemoryStream();
            document.Save(output, false);
        };

        saving.Should().Throw<InvalidOperationException>().WithMessage("*embedded file*");
    }

    [Test]
    public void TheHookCannotWithdrawTheConformanceClaim()
    {
        // The claim is what a validator reads to decide which rules to hold the file to, and
        // Options.Conformance is the one place that decides it. A hook able to clear it, or to set
        // one the document was never checked against, would be a way of writing a claim that
        // nothing stands behind.
        var bytes = Save(document =>
        {
            Conforming(PdfAConformance.PdfA2B)(document);
            document.CustomizeMetadata = metadata => metadata.Conformance = PdfAConformance.None;
        });

        Latin1(bytes).Should().Contain("pdfaid:part");
    }

    [Test]
    public void TheHookCanAddASchemaTheLibraryKnowsNothingAbout()
    {
        // What a PDF/UA identifier or a ZUGFeRD extension schema would go in through.
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.CustomizeMetadata = metadata => metadata.AdditionalDescriptions.Add(
                "<rdf:Description rdf:about=\"\" xmlns:zf=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\">"
                + "<zf:DocumentType>INVOICE</zf:DocumentType></rdf:Description>");
        });

        Latin1(bytes).Should().Contain("<zf:DocumentType>INVOICE</zf:DocumentType>");
    }

    // ── Declaring an extension schema ──────────────────────────────────────────────────────────

    [Test]
    public void EveryDeclaredPropertyIsWrittenAndEveryWrittenPropertyIsDeclared()
    {
        XNamespace sample = "http://example.invalid/sample/1.0/";
        var metadata = new XmpMetadata();
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Sample schema", sample.NamespaceName, "sample",
            [
                new XmpSchemaProperty("One", "The first property", XmpPropertyCategory.Internal, "1"),
                new XmpSchemaProperty("Two", "The second property", XmpPropertyCategory.External, "2")
            ]));

        var packet = ParsePacket(metadata.Build());

        var declared = packet.Descendants(PdfaProperty + "name").Select(name => name.Value).ToList();
        var used = packet.Descendants()
            .Where(element => element.Name.Namespace == sample)
            .Select(element => element.Name.LocalName)
            .ToList();

        declared.Should().BeEquivalentTo("One", "Two");
        used.Should().BeEquivalentTo(declared);
    }

    [Test]
    public void AQuotationMarkAndAnAmpersandInTheNamespaceDoNotBreakThePacket()
    {
        // The namespace URI lands in an attribute value, where a quotation mark ends the attribute
        // early and everything after it becomes markup — three escaped characters is enough for
        // element text and not for an attribute.
        const string odd = "urn:example:\"quoted\"&odd#";
        var metadata = new XmpMetadata();
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Odd schema", odd, "odd",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "value")]));

        var packet = ParsePacket(metadata.Build());
        XNamespace oddNamespace = odd;

        packet.Descendants(PdfaSchema + "namespaceURI").Single().Value.Should().Be(odd);
        packet.Descendants(oddNamespace + "Note").Single().Value.Should().Be("value");
    }

    [Test]
    public void APrefixThatIsNotAnXmlNameIsRefusedNamingTheValue()
    {
        // There is no escaping this one: the prefix becomes part of an element name and of a
        // namespace declaration, and neither is a place a character can be written as an entity.
        Action declaring = () => _ = new XmpExtensionSchema(
            "Sample schema", "http://example.invalid/sample/1.0/", "not a name",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "value")]);

        declaring.Should().Throw<InvalidOperationException>()
            .WithMessage("*Prefix*").WithMessage("*not a name*");
    }

    [Test]
    [Arguments("xml")]
    [Arguments("xmlns")]
    [Arguments("rdf")]
    [Arguments("RDF")]
    public void AReservedPrefixIsRefusedEvenThoughItIsAnXmlName(string prefix)
    {
        // Each of these is a valid NCName on its own, but XML Namespaces reserves 'xml' and 'xmlns',
        // and 'rdf' is already bound to the namespace rdf:Description and rdf:about are written in.
        Action declaring = () => _ = new XmpExtensionSchema(
            "Sample schema", "http://example.invalid/sample/1.0/", prefix,
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "value")]);

        declaring.Should().Throw<InvalidOperationException>()
            .WithMessage("*Prefix*").WithMessage("*reserved*");
    }

    [Test]
    public void APropertyNameThatIsNotAnXmlNameIsRefused()
    {
        // The name becomes part of an element name too, the same as the prefix — see
        // APrefixThatIsNotAnXmlNameIsRefusedNamingTheValue — and is checked the same way.
        Action declaring = () => _ = new XmpSchemaProperty(
            "not a name", "A note", XmpPropertyCategory.Internal, "value");

        declaring.Should().Throw<InvalidOperationException>()
            .WithMessage("*Name*").WithMessage("*not a name*");
    }

    [Test]
    public void TwoSchemasCanBeDeclaredInOnePacketAndBothAppear()
    {
        XNamespace first = "http://example.invalid/first/1.0/";
        XNamespace second = "http://example.invalid/second/1.0/";
        var metadata = new XmpMetadata();
        metadata.DeclareSchema(new XmpExtensionSchema(
            "First schema", first.NamespaceName, "first",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "one")]));
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Second schema", second.NamespaceName, "second",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.External, "two")]));

        var packet = ParsePacket(metadata.Build());

        packet.Descendants(first + "Note").Single().Value.Should().Be("one");
        packet.Descendants(second + "Note").Single().Value.Should().Be("two");
        packet.Descendants(PdfaSchema + "prefix").Select(prefix => prefix.Value)
            .Should().BeEquivalentTo("first", "second");
    }

    [Test]
    public void ASchemaWithNoPropertiesIsRefused()
    {
        Action declaring = () => _ = new XmpExtensionSchema(
            "Empty schema", "http://example.invalid/empty/1.0/", "empty",
            []);

        declaring.Should().Throw<InvalidOperationException>().WithMessage("*no properties*");
    }

    [Test]
    public void TwoSchemasSharingAPrefixAreRefused()
    {
        var metadata = new XmpMetadata();
        metadata.DeclareSchema(new XmpExtensionSchema(
            "First schema", "http://example.invalid/first/1.0/", "dup",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "one")]));

        var declaringAgain = () => metadata.DeclareSchema(new XmpExtensionSchema(
            "Second schema", "http://example.invalid/second/1.0/", "dup",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.External, "two")]));

        declaringAgain.Should().Throw<InvalidOperationException>().WithMessage("*dup*");
    }

    [Test]
    [Arguments("http://purl.org/dc/elements/1.1/", "title", "*<clash:title>*set more than once*")]
    [Arguments("http://purl.org/dc/1.1/", "title", "*<clash:title>*set more than once*")]
    [Arguments("http://www.aiim.org/pdfa/ns/id/", "part", "*<clash:part>*set more than once*")]
    [Arguments("http://www.aiim.org/pdfa/ns/extension/", "schemas", "*<clash:schemas>*set more than once*")]
    [Arguments("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "Description", "*<clash:Description>*RDF syntax term*")]
    [Arguments("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "li", "*<clash:li>*rdf:li*")]
    [Arguments("http://www.w3.org/1999/02/22-rdf-syntax-ns#", "value", "*<clash:value>*rdf:value*")]
    public void ASchemaSettingAPropertyThePacketCannotHoldIsRefusedNamingTheSchema(
        string namespaceUri, string property, string reason)
    {
        var metadata = new XmpMetadata { Title = "Invoice", Conformance = PdfAConformance.PdfA2B };
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Clashing schema", namespaceUri, "clash",
            [new XmpSchemaProperty(property, "A property", XmpPropertyCategory.External, "value")]));
        metadata.AdditionalDescriptions.Add(
            "<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">"
            + "<xmp:Label>Valid</xmp:Label></rdf:Description>");

        var building = () => metadata.Build();

        building.Should().Throw<InvalidOperationException>()
            .WithMessage("The schema 'Clashing schema'*prefix 'clash'*").WithMessage(reason)
            .Which.Message.Should().NotContain("AdditionalDescriptions");
    }

    [Test]
    public void TwoSchemasSettingOnePropertyOfOneNamespaceAreRefusedNamingTheSecond()
    {
        const string shared = "http://example.invalid/shared/1.0/";
        var metadata = new XmpMetadata();
        metadata.DeclareSchema(new XmpExtensionSchema(
            "First schema", shared, "first",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "one")]));
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Second schema", shared, "second",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.External, "two")]));

        var building = () => metadata.Build();

        building.Should().Throw<InvalidOperationException>()
            .WithMessage("The schema 'Second schema'*<second:Note>*set more than once*");
    }

    [Test]
    [Arguments("http://www.w3.org/XML/1998/namespace")]
    [Arguments("http://www.w3.org/2000/xmlns/")]
    public void AReservedNamespaceIsRefusedWhenTheSchemaIsDescribed(string namespaceUri)
    {
        // XML Namespaces binds each of these to its own prefix and to no other, so a packet
        // declaring one under the schema's prefix is not XML at all.
        Action declaring = () => _ = new XmpExtensionSchema(
            "Reserved schema", namespaceUri, "reserved",
            [new XmpSchemaProperty("Note", "A note", XmpPropertyCategory.Internal, "value")]);

        declaring.Should().Throw<InvalidOperationException>()
            .WithMessage("*" + namespaceUri + "*reserved*");
    }

    [Test]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x\u0001y</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x\uD800y</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\"><undeclared:One>x</undeclared:One></rdf:Description>")]
    public void AnAdditionalDescriptionXmlCannotParseIsRefusedWhenThePacketIsBuilt(string unparseable)
    {
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.AdditionalDescriptions.Add(
            "<rdf:Description rdf:about=\"\" xmlns:b=\"urn:example:b#\"><b:Two>fine</b:Two></rdf:Description>");
        metadata.AdditionalDescriptions.Add(unparseable);

        var building = () => metadata.Build();

        building.Should().Throw<InvalidOperationException>()
            .WithMessage("*AdditionalDescriptions[1]*not well-formed XML*");
    }

    [Test]
    public void ADocumentWhoseAdditionalDescriptionXmlCannotParseIsNotSaved()
    {
        var document = new PdfDocument();
        _ = document.AddPage();
        document.Info.Title = Title;
        document.Options.WriteXmpMetadata = true;
        document.CustomizeMetadata = metadata => metadata.AdditionalDescriptions.Add(
            "<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</rdf:Description>");

        var saving = () => Saved.Bytes(document);

        saving.Should().Throw<InvalidOperationException>().WithMessage("*AdditionalDescriptions[0]*");
    }

    [Test]
    public void AnAdditionalDescriptionMayUseThePrefixesThePacketAlreadyDeclares()
    {
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.AdditionalDescriptions.Add(
            "<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\">"
            + "<a:List><rdf:Bag><rdf:li xml:lang=\"en\">one</rdf:li></rdf:Bag></a:List></rdf:Description>");

        XNamespace a = "urn:example:a#";
        ParsePacket(metadata.Build()).Descendants(a + "List").Single().Value.Should().Be("one");
    }

    [Test]
    [Arguments("<?xml version=\"1.0\"?><rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*XML declaration*")]
    [Arguments("<?xml version=\"1.0\" encoding=\"utf-16\"?>\r\n<rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*XML declaration*")]
    [Arguments("<?xpacket end=\"w\"?><rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*xpacket*")]
    [Arguments("<rdf:Description rdf:about=\"\"><?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?></rdf:Description>", "*AdditionalDescriptions[1]*xpacket*")]
    [Arguments("<?probe data?><rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*processing instruction*")]
    [Arguments("<?xml-stylesheet href=\"a.css\"?><rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*processing instruction*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x<?probe?></a:One></rdf:Description>", "*AdditionalDescriptions[1]*processing instruction*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><![CDATA[x]]></a:One></rdf:Description>", "*AdditionalDescriptions[1]*CDATA*")]
    [Arguments("<![CDATA[x]]><rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*CDATA*")]
    [Arguments("stray <rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*text*")]
    [Arguments("<rdf:Description rdf:about=\"\"/> stray <rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*text*")]
    [Arguments("\u00A0<rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*text*")]
    [Arguments("\uFEFF<rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*byte order mark*")]
    [Arguments(" \uFEFF<rdf:Description rdf:about=\"\"/>", "*AdditionalDescriptions[1]*byte order mark*")]
    [Arguments("<rdf:Description rdf:about=\"\"><One>x</One></rdf:Description>", "*AdditionalDescriptions[1]*<One>*no namespace*")]
    [Arguments("<foo xmlns=\"urn:example:a#\"/>", "*AdditionalDescriptions[1]*<foo>*rdf:Description*")]
    [Arguments("<a:Thing xmlns:a=\"urn:example:a#\" rdf:about=\"\"/>", "*AdditionalDescriptions[1]*<a:Thing>*rdf:Description*")]
    [Arguments("<rdf:Bag><rdf:li>x</rdf:li></rdf:Bag>", "*AdditionalDescriptions[1]*<rdf:Bag>*rdf:Description*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\">stray<a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*text*<rdf:Description>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\">\u00A0<a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*text*<rdf:Description>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag>stray<rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*text*<rdf:Bag>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct rdf:parseType=\"Resource\">stray<a:One>x</a:One></a:Struct></rdf:Description>", "*AdditionalDescriptions[1]*text*<a:Struct>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List>stray<rdf:Bag><rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<a:List>*both text and*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:li>x</rdf:li></rdf:Bag>stray</a:List></rdf:Description>", "*AdditionalDescriptions[1]*<a:List>*both text and*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:li>x</rdf:li></rdf:Bag><rdf:Bag><rdf:li>y</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<a:List>*more than one*")]
    [Arguments("<rdf:Description rdf:about=\"\" Label=\"x\"/>", "*AdditionalDescriptions[1]*Label*<rdf:Description>*no namespace*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One Foo=\"x\">v</a:One></rdf:Description>", "*AdditionalDescriptions[1]*Foo*<a:One>*no namespace*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:parseType=\"Literal\">x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*parseType*Literal*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:li>x</rdf:li></a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*<rdf:li>*rdf:Bag, rdf:Seq or rdf:Alt*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><rdf:li>x</rdf:li></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:li>*rdf:Bag, rdf:Seq or rdf:Alt*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct rdf:parseType=\"Resource\"><rdf:li>x</rdf:li></a:Struct></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:li>*rdf:Bag, rdf:Seq or rdf:Alt*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description><rdf:li>x</rdf:li></rdf:Description></a:One></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:li>*rdf:Bag, rdf:Seq or rdf:Alt*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><rdf:value>x</rdf:value></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:value>*structure*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:value>x</rdf:value></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:value>*structure*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:value=\"x\" xmlns:a=\"urn:example:a#\"></rdf:Description>", "*AdditionalDescriptions[1]*rdf:value*structure*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:parseType=\"Resource\"><rdf:value>x</rdf:value><rdf:value>y</rdf:value></a:One></rdf:Description>", "*AdditionalDescriptions[1]*rdf:value*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One xml:lang=\"en\"><rdf:Description><rdf:value xml:lang=\"fr\">x</rdf:value></rdf:Description></a:One></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:value>*xml:lang*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:ID=\"a\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:Description>*more than one of rdf:about, rdf:ID and rdf:nodeID*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:nodeID=\"a\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:Description>*more than one of rdf:about, rdf:ID and rdf:nodeID*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description rdf:about=\"x\" ID=\"i\"><a:Two>u</a:Two></rdf:Description></a:One></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:Description>*more than one of rdf:about, rdf:ID and rdf:nodeID*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:resource=\"http://example.com/\">x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*rdf:resource*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List rdf:resource=\"http://example.com/\"><rdf:Bag><rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<a:List>*rdf:resource*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:resource=\"http://example.com/\"> </a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*rdf:resource*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:ID=\"i\">x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*rdf:ID*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List rdf:ID=\"i\"><rdf:Bag><rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<a:List>*rdf:ID*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One xml:space=\"preserve\">x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*xml:space*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One xmlns:rdf=\"urn:other#\" rdf:parseType=\"Literal\">x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*rdf:parseType*urn:other#*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:li a:Q=\"1\">x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:li>*a:Q*must be empty*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:parseType=\"Resource\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*rdf:parseType*not allowed on*<rdf:Description>*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:resource=\"http://example.com/\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*rdf:resource*not allowed on*<rdf:Description>*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:bagID=\"b\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*rdf:bagID*not allowed on*<rdf:Description>*")]
    [Arguments("<rdf:Description rdf:about=\"\" rdf:li=\"x\" xmlns:a=\"urn:example:a#\"></rdf:Description>", "*AdditionalDescriptions[1]*rdf:li*not allowed on*<rdf:Description>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag rdf:parseType=\"Resource\"><rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*rdf:parseType*not allowed on*<rdf:Bag>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct rdf:parseType=\"Resource\" rdf:resource=\"http://example.com/\"><a:Two>u</a:Two></a:Struct></rdf:Description>", "*AdditionalDescriptions[1]*<a:Struct>*rdf:parseType=\"Resource\"*only xml:lang*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct rdf:ID=\"i\" rdf:parseType=\"Resource\"><a:Two>u</a:Two></a:Struct></rdf:Description>", "*AdditionalDescriptions[1]*<a:Struct>*rdf:parseType=\"Resource\"*only xml:lang*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:ID=\"i\" rdf:datatype=\"http://example.com/\">x</a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*rdf:datatype*only xml:lang*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List rdf:datatype=\"http://example.com/\"><rdf:Bag><rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*<a:List>*rdf:datatype*text*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:RDF/></a:One></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*<rdf:RDF>*syntax term*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><rdf:bagID>x</rdf:bagID></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:bagID>*syntax term*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><rdf:Description><a:One>x</a:One></rdf:Description></rdf:Description>", "*AdditionalDescriptions[1]*<rdf:Description>*syntax term*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:about=\"x\"/></rdf:Description>", "*AdditionalDescriptions[1]*rdf:about*not allowed on*<a:One>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:li=\"x\"/></rdf:Description>", "*AdditionalDescriptions[1]*rdf:li*not allowed on*<a:One>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:li about=\"x\"/></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*rdf:about*not allowed on*<rdf:li>*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:resource=\"http://example.com/\" rdf:nodeID=\"n\"/></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*both rdf:resource and rdf:nodeID*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:resource=\"http://example.com/\" rdf:value=\"v\"/></rdf:Description>", "*AdditionalDescriptions[1]*<a:One>*both rdf:resource and rdf:value*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One><a:One>y</a:One></rdf:Description>", "*AdditionalDescriptions[1]*One*urn:example:a#*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" a:One=\"x\" xmlns:a=\"urn:example:a#\"><a:One>y</a:One></rdf:Description>", "*AdditionalDescriptions[1]*One*urn:example:a#*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description><rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>y</a:One></rdf:Description>", "*AdditionalDescriptions[1]*One*urn:example:a#*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct rdf:parseType=\"Resource\"><a:Two>1</a:Two><a:Two>2</a:Two></a:Struct></rdf:Description>", "*AdditionalDescriptions[1]*Two*urn:example:a#*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><a:Two>1</a:Two><a:Two>2</a:Two></rdf:Bag></a:List></rdf:Description>", "*AdditionalDescriptions[1]*Two*urn:example:a#*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:b=\"urn:example:b#\"><b:Two>again</b:Two></rdf:Description>", "*AdditionalDescriptions[1]*Two*urn:example:b#*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">t</rdf:li></rdf:Alt></dc:title></rdf:Description>", "*AdditionalDescriptions[1]*title*http://purl.org/dc/elements/1.1/*more than once*")]
    [Arguments("<rdf:Description rdf:about=\"uuid:a\"/><rdf:Description rdf:about=\"uuid:b\"/>", "*AdditionalDescriptions[1]*rdf:about*uuid:b*uuid:a*")]
    [Arguments("<rdf:Description xmlns:rdf=\"urn:other#\" rdf:about=\"\"/>", "*AdditionalDescriptions[1]*<rdf:Description>*urn:other#*http://www.w3.org/1999/02/22-rdf-syntax-ns#*")]
    public void AnAdditionalDescriptionWellFormedAloneButNotInsideThePacketIsRefused(string entry, string message)
    {
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.AdditionalDescriptions.Add(
            "<rdf:Description rdf:about=\"\" xmlns:b=\"urn:example:b#\"><b:Two>fine</b:Two></rdf:Description>");
        metadata.AdditionalDescriptions.Add(entry);

        var building = () => metadata.Build();

        building.Should().Throw<InvalidOperationException>().WithMessage(message);
    }

    [Test]
    [Arguments("<rdf:Description about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>")]
    [Arguments("<Description xmlns=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\">\u2003<a:One>x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One xml:lang=\"en\">x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List>\n <rdf:Bag>\n  <rdf:li>x</rdf:li>\n </rdf:Bag>\n</a:List></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:parseType=\"Resource\"><rdf:value>x</rdf:value><a:Two>q</a:Two></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description><a:Two>x</a:Two></rdf:Description></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\" a:One=\"x\"><a:Two rdf:resource=\"http://example.com/\"/></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><a:One>x</a:One></rdf:Bag></a:List></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:li xml:lang=\"en\">x</rdf:li></rdf:Bag></a:List></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description rdf:nodeID=\"n\"><a:Two>x</a:Two></rdf:Description></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description rdf:about=\"uuid:x\"><a:Two>x</a:Two></rdf:Description></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description about=\"\"><a:Two>x</a:Two></rdf:Description></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:datatype=\"http://www.w3.org/2001/XMLSchema#string\">x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One xml:lang=\"en\" rdf:datatype=\"http://www.w3.org/2001/XMLSchema#string\">x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One/><a:Two></a:Two></rdf:Description>")]
    [Arguments("<r:Description xmlns:r=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\" r:about=\"\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></r:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><a:Thing><a:Two>x</a:Two></a:Thing></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Thing><a:Two>x</a:Two></rdf:Thing></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:ID=\"a\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description ID=\"a\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One a:Two=\"x\"/></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One a:Two=\"x\" a:Three=\"y\" xml:lang=\"en\"/></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag about=\"\"><rdf:li>x</rdf:li></rdf:Bag></a:List></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Bag><rdf:li rdf:resource=\"http://example.com/\"/></rdf:Bag></a:List></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\"/>")]
    [Arguments("<rdf:Description xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:List><rdf:Alt><rdf:li xml:lang=\"x-default\" rdf:parseType=\"Resource\"><rdf:value>x</rdf:value></rdf:li></rdf:Alt></a:List></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"uuid:a\" xmlns:a=\"urn:example:a#\"><a:One>x</a:One></rdf:Description><rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Two>y</a:Two></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:ID=\"i\"/></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:nodeID=\"n\"/></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One rdf:value=\"v\"/></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct xml:lang=\"en\" rdf:parseType=\"Resource\"><a:Two>u</a:Two></a:Struct></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:Struct rdf:parseType=\"Resource\"> </a:Struct></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description><rdf:value>x</rdf:value><a:Two>q</a:Two></rdf:Description></a:One></rdf:Description>")]
    [Arguments("<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\"><a:One><rdf:Description rdf:value=\"x\" a:Two=\"q\"/></a:One></rdf:Description>")]
    public void AnAdditionalDescriptionThatIsValidXmpIsAccepted(string entry)
    {
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.AdditionalDescriptions.Add(entry);

        var building = () => metadata.Build();

        building.Should().NotThrow();
    }

    [Test]
    public void AnAdditionalDescriptionMayCarryCommentsAndWhitespace()
    {
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.AdditionalDescriptions.Add(
            " \n\t<!-- note --><rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\">"
            + "<!-- inside --><a:One>x<!-- in the value --></a:One></rdf:Description>\n ");

        XNamespace a = "urn:example:a#";
        ParsePacket(metadata.Build()).Descendants(a + "One").Single().Value.Should().Be("x");
    }

    [Test]
    public void ADocumentUsingOnlyAdditionalDescriptionsWritesNoExtensionSchemaBlock()
    {
        // No schema was declared, so AppendExtensionSchemas has nothing to write — the same path
        // this packet always took, which is what keeps a document using only the hatch unchanged.
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.CustomizeMetadata = metadata => metadata.AdditionalDescriptions.Add(
                "<rdf:Description rdf:about=\"\" xmlns:zf=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\">"
                + "<zf:DocumentType>INVOICE</zf:DocumentType></rdf:Description>");
        });

        Latin1(bytes).Should().NotContain("pdfaExtension");
    }

    /// <summary>
    ///   The packet <see cref="XmpMetadata.Build"/> returns, parsed. The leading processing
    ///   instruction and the trailing padding and closing instruction are not part of the
    ///   <c>x:xmpmeta</c> element, so they are cut away before parsing rather than fed to it.
    /// </summary>
    private static XDocument ParsePacket(byte[] bytes)
    {
        const string closing = "</x:xmpmeta>";

        var text = Encoding.UTF8.GetString(bytes);
        var start = text.IndexOf("<x:xmpmeta", StringComparison.Ordinal);
        var end = text.IndexOf(closing, StringComparison.Ordinal);

        start.Should().BeGreaterThan(-1, "the packet should carry the xmpmeta root element");
        end.Should().BeGreaterThan(start);

        return XDocument.Parse(text.Substring(start, end + closing.Length - start));
    }

    [Test]
    public void EveryRegisteredContributorSurvivesAlongsideTheOthers()
    {
        // CustomizeMetadata is a single assignable delegate — the wrong shape for something several
        // independent packages each want to add to. AddMetadataContributor has no such slot to lose:
        // every one registered is called, whatever order they were registered in and whatever else
        // the document already carries.
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.AddMetadataContributor(metadata => metadata.AdditionalDescriptions.Add(
                "<rdf:Description rdf:about=\"\" xmlns:a=\"urn:example:a#\">"
                + "<a:One>first</a:One></rdf:Description>"));
            document.CustomizeMetadata = metadata => metadata.AdditionalDescriptions.Add(
                "<rdf:Description rdf:about=\"\" xmlns:b=\"urn:example:b#\">"
                + "<b:Two>second</b:Two></rdf:Description>");
            document.AddMetadataContributor(metadata => metadata.AdditionalDescriptions.Add(
                "<rdf:Description rdf:about=\"\" xmlns:c=\"urn:example:c#\">"
                + "<c:Three>third</c:Three></rdf:Description>"));
        });

        var text = Latin1(bytes);
        text.Should().Contain("<a:One>first</a:One>");
        text.Should().Contain("<b:Two>second</b:Two>");
        text.Should().Contain("<c:Three>third</c:Three>");
    }

    [Test]
    public void ThePacketAndTheInformationDictionaryAgreeAboutTheTitle()
    {
        // A validator compares the two and complains when they differ, which is why the packet is
        // built from the dictionary at save time rather than kept beside it.
        var bytes = Save(document => document.Options.WriteXmpMetadata = true);

        using var saved = new MemoryStream(bytes);
        var reread = Reader.Open(saved, PdfDocumentOpenMode.Modify);

        reread.Info.Title.Should().Be(Title);
        Latin1(bytes).Should().Contain(">" + Title + "</rdf:li>");
    }

    [Test]
    public void MarkupInAValueIsEscapedRatherThanWritten()
    {
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.Info.Title = "Bolts & Nuts <Ltd>";
        });

        var text = Latin1(bytes);
        text.Should().Contain("Bolts &amp; Nuts &lt;Ltd&gt;");
        text.Should().NotContain("Bolts & Nuts <Ltd>", "unescaped markup would make the packet unparseable");
    }

    [Test]
    public void ACharacterXmlForbidsIsLeftOutRatherThanWritten()
    {
        var bytes = Save(document =>
        {
            document.Options.WriteXmpMetadata = true;
            document.Info.Title = "Quarterly\u0000 report\u000B\u001F\uFFFE\uFFFF";
            document.Info.Author = "Tab\there";
        });

        var packet = ParsePacket(bytes);
        XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        packet.Descendants(dc + "title").Descendants(rdf + "li").Single().Value
            .Should().Be("Quarterly report");
        packet.Descendants(dc + "creator").Descendants(rdf + "li").Single().Value
            .Should().Be("Tab\there", "a tab is one of the three control characters XML allows");
    }

    [Test]
    public void AnInfoEntryCarriesExactlyTheTextItsPacketCarries()
    {
        var bytes = Save(document =>
        {
            Conforming(PdfAConformance.PdfA1B)(document);
            document.Info.Title = "A\u0000B\u000BC\uFFFE\uFFFFD";
            document.Info.Author = "Lone\uD800 high, lone\uDC00 low";
            document.Info.Subject = "Kept \U0001F600 pair";
        });

        var info = Reader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import).Info;
        var packet = ParsePacket(bytes);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        string Packet(XName name) => packet.Descendants(name).Descendants().Last().Value;

        info.Title.Should().Be("ABCD");
        Packet(dc + "title").Should().Be(info.Title);
        info.Author.Should().Be("Lone high, lone low", "a surrogate with no partner is not a character at all");
        Packet(dc + "creator").Should().Be(info.Author);
        info.Subject.Should().Be("Kept \U0001F600 pair");
        Packet(dc + "description").Should().Be(info.Subject);
    }

    [Test]
    public void ACarriageReturnInAnInfoEntryReadsBackFromThePacketAsItself()
    {
        var bytes = Save(document =>
        {
            Conforming(PdfAConformance.PdfA1B)(document);
            document.Info.Title = "Carriage\rreturn";
            document.Info.Author = "Return\r\nand feed";
            document.Info.Subject = "Ends\r";
            document.Info.Keywords = "one\rtwo";
            document.Info.Creator = "Creator\rtool";
            document.Info.Elements.SetString("/Producer", "Pro\rducer", PdfStringEncoding.Unicode);
        });

        var info = Reader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import).Info;
        var packet = ParsePacket(bytes);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        XNamespace pdf = "http://ns.adobe.com/pdf/1.3/";
        XNamespace xmp = "http://ns.adobe.com/xap/1.0/";
        string Packet(XName name) => packet.Descendants(name).DescendantsAndSelf().Last().Value;

        Packet(dc + "title").Should().Be(info.Title).And.Be("Carriage\rreturn");
        Packet(dc + "creator").Should().Be(info.Author).And.Be("Return\r\nand feed");
        Packet(dc + "description").Should().Be(info.Subject).And.Be("Ends\r");
        Packet(pdf + "Keywords").Should().Be(info.Keywords).And.Be("one\rtwo");
        Packet(xmp + "CreatorTool").Should().Be(info.Creator).And.Be("Creator\rtool");
        Packet(pdf + "Producer").Should().Be(info.Producer).And.Contain("Pro\rducer");
    }

    [Test]
    public void AnExtensionSchemaKeepsItsWhitespaceInElementsAndInItsNamespaceAttribute()
    {
        const string namespaceUri = "http://example.invalid/tab\there/line\nfeed/return\r/";
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Example schema", namespaceUri, "ex",
            [new XmpSchemaProperty("Note", "A\rnote", XmpPropertyCategory.External, "one\rtwo\r\n")]));

        var packet = ParsePacket(metadata.Build());

        XNamespace ex = namespaceUri;
        packet.Descendants(ex + "Note").Single().Value.Should().Be("one\rtwo\r\n");
        packet.Descendants(PdfaProperty + "description").Single().Value.Should().Be("A\rnote");
    }

    [Test]
    public void AnInfoEntryLeftWithNothingIsLeftOutAsItsPropertyIs()
    {
        var bytes = Save(document =>
        {
            Conforming(PdfAConformance.PdfA1B)(document);
            document.Info.Author = "\u0000￿";
            document.Info.Subject = "";
        });

        var info = Reader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import).Info;
        var packet = ParsePacket(bytes);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";

        info.Elements.ContainsKey("/Author").Should().BeFalse();
        packet.Descendants(dc + "creator").Should().BeEmpty();
        info.Elements.ContainsKey("/Subject").Should().BeFalse();
        packet.Descendants(dc + "description").Should().BeEmpty();
    }

    [Test]
    public void ADocumentWritingNoPacketKeepsItsInfoAsItWas()
    {
        var bytes = Save(document => document.Info.Title = "A\u0000B");

        Reader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import).Info.Title
            .Should().Be("A\u0000B", "only a packet has to agree with /Info, and this document writes none");
    }

    [Test]
    public void AnExtensionSchemaValueLosesTheSameCharacters()
    {
        var metadata = new XmpMetadata { Title = "Invoice" };
        metadata.DeclareSchema(new XmpExtensionSchema(
            "Example schema", "http://example.invalid/example/1.0/", "ex",
            [new XmpSchemaProperty("Note", "A note\u0001", XmpPropertyCategory.External, "one\u0002two")]));

        var packet = ParsePacket(metadata.Build());

        XNamespace ex = "http://example.invalid/example/1.0/";
        packet.Descendants(ex + "Note").Single().Value.Should().Be("onetwo");
    }

    [Test]
    public void ADocumentThatClaimsNothingIsUnchanged()
    {
        var bytes = Save(_ => { });

        Latin1(bytes).Should().NotContain("/OutputIntent").And.NotContain("pdfaid");
    }

    [Test]
    public void APacketCanBeBuiltWithoutADocumentToBuildItFrom()
    {
        var metadata = new XmpMetadata
        {
            Title = "Standalone",
            Conformance = PdfAConformance.PdfA1B
        };

        var text = Encoding.UTF8.GetString(metadata.Build());

        text.Should().Contain("<pdfaid:part>1</pdfaid:part>");
        text.Should().Contain("Standalone");
        text.Should().EndWith("<?xpacket end=\"w\"?>\n");
    }

    /// <summary>Everything a document needs before it may claim a profile.</summary>
    private static Action<PdfDocument> Conforming(PdfAConformance conformance) =>
        ConformingDocument.Conforming(conformance);

    private static byte[] Save(Action<PdfDocument> arrange)
    {
        var document = new PdfDocument();
        _ = document.AddPage();
        document.Info.Title = Title;

        arrange(document);

        return Saved.Bytes(document);
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);
}
