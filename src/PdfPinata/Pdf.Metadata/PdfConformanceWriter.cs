using System;
using System.Collections.Generic;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.Security;

namespace PdfPinata.Pdf.Metadata;

/// <summary>
/// Writes what a document needs in order to claim an archival profile — the XMP packet, the output
/// intent — and refuses to write it at all when it breaks a rule of the profile it claims.
/// </summary>
/// <remarks>
/// <para>
/// The refusal is the point. A library that stamps <c>pdfaid:part 3</c> on a file and leaves the
/// caller to find out from a validator, or from their customer, that it does not conform has made
/// things worse rather than better. So every rule checked here throws — at <c>Save</c> always, and
/// through <see cref="CheckClaimable"/> at <see cref="PdfDocument.ClaimConformance"/> as well for
/// what a claim can be held to immediately — naming the rule and what to do about it.
/// </para>
/// <para>
/// Every PDF/A rule this library enforces is meant to be reachable from here, including the two
/// that live where the thing they govern is written rather than in this file: <see cref="RequiresCidSet"/>
/// is what <see cref="PdfCIDFont"/> asks before writing a subset's <c>/CIDSet</c>, and
/// <see cref="PdfVersionRequirements"/> is the one place a floor the profile claimed implies gets
/// raised, alongside the other features that raise it for reasons of their own.
/// </para>
/// </remarks>
internal static class PdfConformanceWriter
{
    /// <summary>
    /// Raises the document to PDF 2.0 when it claims PDF/UA-2, which ISO 14289-2 defines on that
    /// version alone, when a page was given an output intent of its own, and when it is to be
    /// encrypted with AES-256. Refuses a PDF/A or PDF/UA-1 claim on a document that is at PDF 2.0 or
    /// would be raised to it. Called first of all when a document is saved, because the structure tree
    /// is written for the version the document has by then.
    /// </summary>
    /// <param name="document">The document being saved.</param>
    /// <param name="fileVersion">
    /// The version the file will have if nothing here raises it, which for an appended revision can
    /// be later than <see cref="PdfDocument.Version"/>.
    /// </param>
    /// <param name="encryptsAsAes256">
    /// Whether this save encrypts with AES-256 because the caller asked for it by name.
    /// </param>
    public static void SettlePdf20(PdfDocument document, int fileVersion, bool encryptsAsAes256)
    {
        // PDF/A forbids encryption at any version, and a save is refused for that later. So this does
        // not raise the version of a document that claims it, nor say that the version is at fault.
        var raises = encryptsAsAes256 && document.Options.Conformance == PdfAConformance.None;
        foreach (var page in document.Pages)
            raises |= page.OutputIntentWasAskedFor;

        // Before the version is raised or the structure tree is given its PDF 2.0 tags, so that a
        // refused save leaves neither behind in a document the caller goes on to save as PDF 1.7.
        CheckVersionAgainstPdfUa1(document, raises ? 20 : fileVersion);

        if (raises)
            PdfVersionRequirements.Require(document, 20);

        if (document.Options.UAConformance != PdfUAConformance.PdfUA2 && document._version < 20)
            return;

        CheckVersionAgainstProfile(document, document.Options.Conformance);

        PdfVersionRequirements.Require(document, 20);
    }

    /// <summary>
    /// Refuses a PDF/UA-1 claim on a file of PDF 2.0. ISO 14289-1 is defined on PDF 1.7, and its
    /// clause 6.1 wants a header of <c>%PDF-1.n</c>.
    /// </summary>
    private static void CheckVersionAgainstPdfUa1(PdfDocument document, int fileVersion)
    {
        if (document.Options.UAConformance != PdfUAConformance.PdfUA1 || fileVersion < 20)
            return;

        throw new InvalidOperationException(
            PdfUAConformance.PdfUA1 + " is defined against PDF 1.7, and this document is written as PDF "
            + VersionName(fileVersion) + ". Either drop the claim, or set PdfDocument.Version to 17, stop "
            + "asking for the feature that needs PDF 2.0, and use Save: SaveIncremental cannot lower the "
            + "version a file was read with.");
    }

    /// <summary>
    /// Called while the document is preparing to be saved, after the information dictionary has
    /// been settled — the XMP packet is built from it and the two must agree.
    /// </summary>
    public static void PrepareForSave(PdfDocument document)
    {
        var options = document.Options;
        var claimsConformance = options.Conformance != PdfAConformance.None;
        var claimsAccessibility = options.UAConformance != PdfUAConformance.None;
        var requiresTagging = RequiresTagging(options.Conformance);

        var strategy = options.MetadataStrategy;

        if (strategy == PdfMetadataStrategy.NoMetadata)
        {
            // Refused before anything is checked or written: the claim lives in the packet, so a
            // file with a claim and no packet claims nothing a validator can find.
            if (claimsConformance || claimsAccessibility)
            {
                throw new InvalidOperationException(
                    "The document claims " + ClaimName(options) + ", which is made in its XMP "
                    + "metadata, but Options.MetadataStrategy is NoMetadata. Remove the claim or "
                    + "choose KeepExisting or AutoGenerate.");
            }

            document.Catalog.Elements.Remove(PdfCatalog.Keys.Metadata);
            return;
        }

        if (!claimsConformance && !claimsAccessibility && strategy != PdfMetadataStrategy.AutoGenerate)
            return;

        KeepInfoToWhatXmlCanWrite(document.Info);

        if (claimsConformance)
        {
            Enforce(document);
            AttachOutputIntent(document);
        }

        // An A-level archival claim is held to the same tagging rules a PDF/UA claim is, without
        // itself writing a PDF/UA identifier — the two are separate standards, and claiming one
        // does not claim the other. What is shared is the checking, not the metadata.
        if (claimsAccessibility || requiresTagging)
            EnforceAccessibility(document);

        AttachMetadata(document);
    }

    /// <summary>
    /// PDF/A-1 holds every entry to the property it is written as, so a title the packet cannot
    /// carry whole would otherwise trade an unparseable packet for a mismatch. An entry left empty
    /// is removed, because the packet leaves an empty value out rather than writing it.
    /// </summary>
    private static void KeepInfoToWhatXmlCanWrite(PdfDocumentInformation info)
    {
        string[] keys =
        [
            PdfDocumentInformation.Keys.Title, PdfDocumentInformation.Keys.Author,
            PdfDocumentInformation.Keys.Subject, PdfDocumentInformation.Keys.Keywords,
            PdfDocumentInformation.Keys.Creator, PdfDocumentInformation.Keys.Producer
        ];

        foreach (var key in keys)
        {
            var value = info.Elements.GetString(key);
            var writable = XmpMetadata.WithoutWhatXmlCannotWrite(value);
            if (writable.Length == 0)
                info.Elements.Remove(key);
            else if (!ReferenceEquals(writable, value))
                info.Elements.SetString(key, writable, PdfStringEncoding.Unicode);
        }
    }

    internal static string ClaimName(PdfDocumentOptions options) =>
        options.Conformance != PdfAConformance.None ? options.Conformance.ToString() : options.UAConformance.ToString();

    /// <summary>
    /// Whether the claimed archival profile is an <c>A</c> level, which additionally requires the
    /// document to be tagged.
    /// </summary>
    internal static bool RequiresTagging(PdfAConformance conformance) => conformance is
        PdfAConformance.PdfA1A or PdfAConformance.PdfA2A or PdfAConformance.PdfA3A;

    /// <summary>Whether the claimed profile is part 1 of ISO 19005, whichever level.</summary>
    private static bool IsPart1(PdfAConformance conformance) =>
        conformance is PdfAConformance.PdfA1B or PdfAConformance.PdfA1A;

    /// <summary>Whether the claimed profile is part 3 of ISO 19005, whichever level.</summary>
    private static bool IsPart3(PdfAConformance conformance) =>
        conformance is PdfAConformance.PdfA3B or PdfAConformance.PdfA3A;

    /// <summary>
    /// Settles the two things a PDF/UA claim implies rather than asks for, and then holds the
    /// document to the rest.
    /// </summary>
    private static void EnforceAccessibility(PdfDocument document)
    {
        // Set rather than demanded. Both are mechanical consequences of the claim — nobody asks for
        // PDF/UA and wants a reader to announce the file name — and refusing to save over something
        // there is only one right answer to teaches nothing. The title itself is refused rather than
        // invented, because only the caller knows it.
        document.ViewerPreferences.DisplayDocTitle = true;

        Structure.PdfUaValidator.Validate(document);
    }

    /// <summary>
    /// The rules of a claimed profile that are properties of the document as it stands, and so can
    /// be settled the moment the claim is made rather than waiting for <c>Save</c> to discover them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Called from <see cref="PdfDocument.ClaimConformance"/>, so that a caller who claims a profile
    /// before the document is ready is told where the mistake was made, and from <see cref="Enforce"/>,
    /// so that a document changed after the claim — encrypted afterwards, say — is still held to it.
    /// Both calls run exactly these checks; nothing here depends on which one is asking.
    /// </para>
    /// <para>
    /// What is not here is exactly what cannot be settled by looking at the document now: whether it
    /// carries an attachment, which PDF/A-3 alone may hold. A caller may legitimately attach a file
    /// after claiming the profile — <c>FacturXInvoice.AttachTo</c> does exactly that — so that rule
    /// stays in <see cref="Enforce"/> alone, checked against the document as it is at <c>Save</c>.
    /// </para>
    /// <para>
    /// Nor is <see cref="CheckVersionAgainstProfile"/> here, even though it too is settled by looking
    /// at the document now: adding an attachment already raises the version floor, so checking it
    /// ahead of the attachment rule would have a document refused for its version rather than for the
    /// attachment PDF/A-1 cannot carry at all — a less specific message for the same mistake. Called
    /// separately, and later, so <see cref="Enforce"/> can put the attachment rule first exactly as
    /// it did before either was extracted.
    /// </para>
    /// </remarks>
    internal static void CheckClaimable(PdfDocument document, PdfAConformance conformance)
    {
        if (conformance == PdfAConformance.None)
            return;

        if (document.Options.MetadataStrategy == PdfMetadataStrategy.NoMetadata)
        {
            throw new InvalidOperationException(
                conformance + " is claimed in the document's XMP metadata, and "
                + "Options.MetadataStrategy is NoMetadata. Choose KeepExisting or AutoGenerate "
                + "before claiming it.");
        }

        // Settleable immediately, unlike the rest of what tagging implies: a document with no
        // structure tree cannot become tagged by being saved, so there is nothing to gain by
        // waiting for Save to say so.
        if (RequiresTagging(conformance) && !document.IsTagged)
            throw new InvalidOperationException(
                conformance + " additionally requires the document to be tagged, and this one is "
                + "not — a document with no structure tree cannot become tagged by being saved. "
                + "Build one through PdfDocument.Structure before claiming " + conformance + ", or "
                + "claim the B level instead, which does not require tagging.");

        if (document.SecuritySettings.DocumentSecurityLevel != PdfDocumentSecurityLevel.None)
            throw new InvalidOperationException(
                "A PDF/A document may not be encrypted. Either drop the conformance claim or clear "
                + "SecuritySettings.DocumentSecurityLevel.");

        if (string.IsNullOrEmpty(document.Info.Title))
            throw new InvalidOperationException(
                "A PDF/A document has to have a title, in the document information dictionary and "
                + "in its XMP metadata alike. Set Info.Title.");

        CheckOutputProfile(document.Options);
    }

    /// <summary>
    /// Refuses a document whose colours no profile this library could supply would describe.
    /// </summary>
    private static void CheckOutputProfile(PdfDocumentOptions options)
    {
        // Refused only where nothing true could be supplied. An RGB document with no profile of its
        // own is given sRGB, because colours written as RGB by a library that was never told
        // otherwise are sRGB — see PdfOutputIntents. The other two modes are a different question
        // and get a different answer.
        if (!HasProfile(options) && options.ColorMode == PdfColorMode.Cmyk)
            throw new InvalidOperationException(
                "A PDF/A document has to embed an ICC profile saying what its colours mean, and CMYK "
                + "numbers mean nothing at all without one — the same four numbers are a different "
                + "colour on every press. This library supplies sRGB for an RGB document, where the "
                + "numbers describe themselves, and cannot do the equivalent here. Set "
                + "Options.OutputIntentIccProfile to the profile your work was made for.");

        if (!HasProfile(options) && options.ColorMode == PdfColorMode.Undefined)
            throw new InvalidOperationException(
                "A PDF/A document has to embed an ICC profile saying what its colours mean, and "
                + "ColorMode is Undefined — which writes every colour as the XColor it came from, so "
                + "this document may hold RGB and CMYK together and no one profile describes it. "
                + "Either set Options.ColorMode to Rgb, which is given " + nameof(PdfOutputIntents)
                + "." + nameof(PdfOutputIntents.SrgbProfile) + " when nothing else is set, or set "
                + "Options.OutputIntentIccProfile yourself.");
    }

    /// <summary>
    /// The rules that follow from each part of PDF/A being defined against one PDF version: 1.4 for
    /// PDF/A-1, and 1.7 for PDF/A-2 and PDF/A-3. None of them allows PDF 2.0. Kept apart
    /// from <see cref="CheckClaimable"/> — see its remarks — so that <see cref="Enforce"/> can check
    /// them after the attachment rule rather than before it.
    /// </summary>
    internal static void CheckVersionAgainstProfile(PdfDocument document, PdfAConformance conformance)
    {
        if (conformance == PdfAConformance.None)
            return;

        // Checked against the claim as well as the version, because the version the claim implies is
        // not raised until the document is saved.
        if (document.Options.UAConformance == PdfUAConformance.PdfUA2)
            throw new InvalidOperationException(
                conformance + " is defined against PDF " + VersionName(BaseVersion(conformance))
                + ", and this document also claims " + PdfUAConformance.PdfUA2 + ", which is defined "
                + "against PDF 2.0. No document can be both, so drop one of the two claims.");

        if (document._version >= 20)
            throw new InvalidOperationException(
                conformance + " is defined against PDF " + VersionName(BaseVersion(conformance))
                + ", and this document is written as PDF " + VersionName(document._version)
                + ". Either drop the claim, or set PdfDocument.Version to " + BaseVersion(conformance)
                + " and stop asking for the feature that needs PDF 2.0. A page with an output "
                + "intent of its own is one, and an imported page brings its own along.");

        if (!IsPart1(conformance))
            return;

        // PDF/A-1 is defined against PDF 1.4 and the later parts against PDF 1.7. Raising a low
        // version is not enough on its own: a document that has already asked for something newer
        // keeps it, and would carry a PDF/A-1 claim over a header PDF/A-1 does not allow.
        if (document._version > 14)
            throw new InvalidOperationException(
                "PDF/A-1 is defined against PDF 1.4, and this document is written as PDF "
                + VersionName(document._version) + ". Either claim "
                + "PDF/A-2 or later, or stop asking for the feature that raised the version.");

        // Checked directly against the setting that would raise it, rather than against the version
        // number: Options.CrossReferenceFormat is known the moment it is set, but the version it
        // implies is not raised until the document is written, which is too late for this to see.
        if (document.Options.CrossReferenceFormat == PdfCrossReferenceFormat.Stream)
            throw new InvalidOperationException(
                "PDF/A-1 is defined against PDF 1.4 and a cross-reference stream is a PDF 1.5 "
                + "construction, so the two cannot both be asked for. Either claim PDF/A-2 or later, "
                + "or leave Options.CrossReferenceFormat as Classic.");
    }

    /// <summary>
    /// The PDF version the claimed part of ISO 19005 is defined against.
    /// </summary>
    private static int BaseVersion(PdfAConformance conformance) => IsPart1(conformance) ? 14 : 17;

    private static string VersionName(int version) => version / 10 + "." + version % 10;

    /// <summary>
    /// The rules of the claimed profile that can be settled by looking at the document.
    /// </summary>
    private static void Enforce(PdfDocument document)
    {
        var options = document.Options;

        CheckClaimable(document, options.Conformance);

        // Not a claim-time check, because a document read as AES is at the level None until it is
        // given one, and the caller may still set None to drop the encryption.
        if (document.SecuritySettings.EncryptsOnSave)
            throw new InvalidOperationException(
                "A PDF/A document may not be encrypted, and this one was read from an encrypted file whose "
                + "encryption a save keeps. Either drop the conformance claim or set "
                + "SecuritySettings.DocumentSecurityLevel to PdfDocumentSecurityLevel.None.");

        var attachments = EmbeddedFiles(document);

        if (!IsPart3(options.Conformance) && attachments.Count != 0)
            throw new InvalidOperationException(
                options.Conformance + " may not carry an embedded file unless that file is itself "
                + "PDF/A — and nothing here can establish that, so the claim is refused rather than "
                + "made on trust. This document carries " + attachments.Count + ", the first of them "
                + "'" + attachments[0].FileName + "'. PDF/A-3 is the profile with no such "
                + "restriction, which is why hybrid e-invoices such as ZUGFeRD and Factur-X are "
                + "built on it.");

        if (IsPart3(options.Conformance))
            EnforceAssociation(document, attachments);

        CheckVersionAgainstProfile(document, options.Conformance);
        CheckResourceRules(document, options.Conformance);

        // Raise rather than set, so a document that has already asked for more keeps it. See
        // PdfVersionRequirements for the other features that raise this floor.
        PdfVersionRequirements.Require(document, BaseVersion(options.Conformance));
    }

    /// <summary>
    /// The four rules a page's content and resources can break, none of which a claim-time check
    /// can settle — what a page will contain is not knowable until it is drawn. Transparency and a
    /// JPEG 2000 image are refused for part 1 alone and permitted by the later parts; an
    /// interpolated image is refused under every archival profile; and a device colour space the
    /// output intent does not describe is refused wherever an output intent is required, which is
    /// every archival profile.
    /// </summary>
    /// <remarks>
    /// Walking a page's resources is <see cref="PdfResourcePruner"/>'s job as well as this one — see
    /// <see cref="PdfPageResourceUsage"/> — so the two cannot disagree about what a page uses. A page
    /// whose content could not be fully understood is left unchecked here exactly as it is left
    /// unpruned there, rather than refused on a guess: what is checked is checked properly, and a
    /// document this library itself writes never reaches that path.
    /// </remarks>
    private static void CheckResourceRules(PdfDocument document, PdfAConformance conformance)
    {
        if (conformance == PdfAConformance.None)
            return;

        var families = new HashSet<int>();

        for (var index = 0; index < document.PageCount; index++)
            CheckPageResources(document.Pages[index], index + 1, conformance, families);

        CheckDeviceColorFamilies(document, conformance, families);
    }

    /// <summary>
    /// The resource rules for one page, adding the device colour families it paints with to
    /// <paramref name="families"/>.
    /// </summary>
    private static void CheckPageResources(PdfPage page, int pageNumber, PdfAConformance conformance,
        HashSet<int> families)
    {
        // The page's own group needs no walk of its content to be seen, so it is refused
        // whether or not the content was understood.
        if (IsPart1(conformance))
            CheckPageGroupForPart1(page, pageNumber);

        var usage = PdfPageResourceUsage.Walk(page);
        if (!usage.Understood)
            return;

        if (IsPart1(conformance))
            CheckUsageForPart1(usage, pageNumber);

        if (PdfResourceConformanceRules.UsesInterpolatedImage(usage))
            throw new InvalidOperationException(
                conformance + " forbids an image set to interpolate, and page " + pageNumber
                + " carries one. Clear XImage.Interpolate before saving.");

        PdfResourceConformanceRules.CollectDeviceColorFamilies(usage, families);
    }

    /// <summary>
    /// Refuses a page that declares a transparency group of its own, which PDF/A-1 forbids.
    /// </summary>
    private static void CheckPageGroupForPart1(PdfPage page, int pageNumber)
    {
        if (PdfResourceConformanceRules.DeclaresTransparencyGroup(page))
            throw new InvalidOperationException(
                "PDF/A-1 forbids transparency, and page " + pageNumber + " declares a "
                + "transparency group, as a page imported from another document can. Claim "
                + "PDF/A-2 or later, which permits it, or remove the page's /Group.");
    }

    /// <summary>
    /// Refuses what PDF/A-1 alone forbids a page's resources to use: transparency, and a JPEG 2000
    /// image.
    /// </summary>
    private static void CheckUsageForPart1(PdfPageResourceUsage usage, int pageNumber)
    {
        if (PdfResourceConformanceRules.BlendModeUsed(usage) is { } blendMode)
            throw new InvalidOperationException(
                "PDF/A-1 forbids transparency, and page " + pageNumber + " paints in the blend "
                + "mode " + blendMode + ". Claim PDF/A-2 or later, which permits it, or draw in "
                + "XBlendMode.Normal.");

        if (PdfResourceConformanceRules.UsesTransparency(usage))
            throw new InvalidOperationException(
                "PDF/A-1 forbids transparency, and page " + pageNumber + " paints with it "
                + "— found by walking every resource the page reaches, not only what its "
                + "content names outright. Claim PDF/A-2 or later, which permits it, or "
                + "remove the transparency.");

        if (PdfResourceConformanceRules.UsesJpxImage(usage))
            throw new InvalidOperationException(
                "PDF/A-1 forbids a JPEG 2000 image, and page " + pageNumber + " carries "
                + "one. Claim PDF/A-2 or later, which permits it, or re-encode the image.");
    }

    /// <summary>
    /// Refuses a device colour family the output intent's profile does not describe.
    /// </summary>
    private static void CheckDeviceColorFamilies(PdfDocument document, PdfAConformance conformance,
        HashSet<int> families)
    {
        if (families.Count == 0)
            return;

        var options = document.Options;
        var componentsOfIntent = ComponentsOf(
            HasProfile(options) ? options.OutputIntentIccProfile : PdfOutputIntents.SrgbProfile,
            options.ColorMode);

        // A device colour of one component, DeviceGray, never conflicts with an output intent of
        // any size: grey is unambiguous in any working space, which is what makes it the one
        // family this loop leaves alone.
        var mismatched = new List<int>();
        foreach (var family in families)
        {
            if (family != 1 && family != componentsOfIntent)
                mismatched.Add(family);
        }

        if (mismatched.Count == 0)
            return;

        mismatched.Sort();
        throw new InvalidOperationException(
            conformance + " requires the output intent to describe every device colour the "
            + "document paints, and its profile describes a " + componentsOfIntent
            + "-component space while a page paints with a " + string.Join(" and ",
                mismatched.ConvertAll(count => count + "-component"))
            + " device colour. Set Options.ColorMode and Options.OutputIntentIccProfile to "
            + "agree with what the pages actually paint, or stop mixing colour spaces the "
            + "intent cannot describe together.");
    }

    /// <summary>
    /// Whether a Type 2 CIDFont's subset needs a <c>/CIDSet</c> under the profile claimed — PDF/A-1
    /// clause 6.3.5 alone; PDF/A-2 dropped the requirement as redundant.
    /// </summary>
    /// <remarks>
    /// Asked of this module rather than read directly off <see cref="PdfDocumentOptions.Conformance"/>
    /// so that every rule PDF/A implies is reachable from one place, including the ones a font
    /// dictionary has to act on well before <see cref="PrepareForSave"/> runs.
    /// </remarks>
    internal static bool RequiresCidSet(PdfAConformance conformance) => IsPart1(conformance);

    /// <summary>
    /// Refuses annotation flags the claimed profile forbids: every PDF/A part requires an
    /// annotation to print (ISO 19005-1 6.5.3, ISO 19005-2 and -3 6.3.2) and forbids it to be
    /// invisible, hidden or not viewed - and, from part 2, toggled out of view.
    /// </summary>
    /// <remarks>
    /// Asked by whoever writes an annotation's <c>/F</c> rather than by walking every page at save,
    /// because the one annotation this library writes flags for on the caller's say-so is the
    /// signature widget, and by the time a save could see it the document is already being signed.
    /// </remarks>
    internal static void CheckAnnotationFlags(PdfAConformance conformance, PdfAnnotationFlags flags,
        string annotation)
    {
        if (conformance == PdfAConformance.None)
            return;

        // ToggleNoView is PDF 1.5, later than PDF/A-1's base, and only parts 2 and 3 name it.
        var forbidden = PdfAnnotationFlags.Invisible | PdfAnnotationFlags.Hidden | PdfAnnotationFlags.NoView;
        if (!IsPart1(conformance))
            forbidden |= PdfAnnotationFlags.ToggleNoView;

        if ((flags & PdfAnnotationFlags.Print) == 0)
            throw new InvalidOperationException(
                conformance + " requires every annotation to have the Print flag set, and the "
                + annotation + " was asked for flags " + flags + " without it. PDF/A keeps what a "
                + "document shows on screen and on paper the same.");

        if ((flags & forbidden) != 0)
            throw new InvalidOperationException(
                conformance + " forbids an annotation to be " + forbidden + ", and the "
                + annotation + " was asked for " + (flags & forbidden)
                + ". PDF/A keeps what a document shows on screen and on paper the same.");
    }

    /// <summary>
    /// The rules PDF/A-3 adds by permitting attachments at all: each has to be attached <em>to</em>
    /// something rather than merely present, each has to say what it is to the document, and each has
    /// to say what kind of file it is.
    /// </summary>
    /// <remarks>
    /// All three are refused rather than repaired, and the difference from the other rules here is
    /// worth stating. A loose file could be associated with the document, a missing relationship could
    /// be written as <c>/Unspecified</c>, and a missing media type as <c>application/octet-stream</c> —
    /// and every one of those would be this code deciding what an attachment means, which is the one
    /// thing it does not know. <see cref="PdfAttachments"/> settles all three at the point the caller
    /// does know, which is why a document built through it never reaches these throws.
    /// </remarks>
    private static void EnforceAssociation(PdfDocument document, List<PdfFileSpecification> attachments)
    {
        var associated = document.Attachments.AssociatedWithAnything();

        foreach (var attachment in attachments)
        {
            if (!associated.Contains(attachment))
                throw new InvalidOperationException(
                    "PDF/A-3 requires every embedded file to be associated with the document or with "
                    + "part of it, and '" + attachment.FileName + "' is associated with nothing — it "
                    + "is in the file but not of it, which a validator reads as a broken document "
                    + "rather than as a document with an attachment. Attach it through "
                    + "Attachments.Add, or hand the specification you already have to "
                    + "Attachments.Associate.");

            if (attachment.Elements[PdfFileSpecification.Keys.AFRelationship] == null)
                throw new InvalidOperationException(
                    "PDF/A-3 requires every attachment to say what it has to do with the document, "
                    + "and '" + attachment.FileName + "' says nothing. Set its Relationship — "
                    + nameof(PdfAFRelationship) + "." + nameof(PdfAFRelationship.Data) + " is what a "
                    + "hybrid e-invoice wants, and " + nameof(PdfAFRelationship) + "."
                    + nameof(PdfAFRelationship.Unspecified) + " is the honest answer when there is "
                    + "nothing more precise to say.");

            if (string.IsNullOrEmpty(attachment.EmbeddedFile.MimeType))
                throw new InvalidOperationException(
                    "PDF/A-3 requires every attachment to say what kind of file it is, and '"
                    + attachment.FileName + "' does not. Set the embedded file's MimeType — "
                    + "'application/octet-stream' is what the standard names for a file whose type is "
                    + "not known, which Attachments.Add writes when it is given none.");
        }
    }

    /// <summary>
    /// How many components the embedded profile's colour space has, which is what <c>/N</c> states.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read out of the profile rather than inferred from <see cref="PdfDocumentOptions.ColorMode"/>,
    /// because the mode does not decide it. <see cref="PdfColorMode.Undefined"/> writes each colour
    /// as the <c>XColor</c> gave it and says nothing about which profile was supplied, and a caller
    /// in any mode may hand over a profile for a space other than the one they are drawing in — both
    /// of which used to write <c>/N 3</c> over four-component data, an output intent a validator
    /// rejects in a document whose whole point is that it does not get rejected. An ICC profile
    /// names its data colour space at byte 16, so there is no need to guess.
    /// </para>
    /// <para>
    /// An unreadable header falls back to what the colour mode implies rather than throwing.
    /// Nothing in this library parses a profile — the tests hand the writer legible stand-ins like
    /// <c>NOT-AN-ICC-PROFILE</c> precisely because it does not — and refusing to save over a header
    /// this cannot read would turn a writer into a validator it has never claimed to be.
    /// </para>
    /// <para>
    /// What this answers for the output intent, <see cref="CheckResourceRules"/> compares against
    /// what a page-resource walk finds the document actually paints with — a document in
    /// <see cref="PdfColorMode.Undefined"/> may hold RGB and CMYK together, and the output intent
    /// this method describes has to be one of them or the other.
    /// </para>
    /// </remarks>
    internal static int ComponentsOf(byte[] profile, PdfColorMode mode)
    {
        var space = DataColorSpaceOf(profile);
        var components = space == null ? null : ComponentsOfSpace(space);
        return components ?? (mode == PdfColorMode.Cmyk ? 4 : 3);
    }

    /// <summary>
    /// The four-character data colour space signature at byte 16 of an ICC profile header, or
    /// null when the profile is too short to have one.
    /// </summary>
    private static string DataColorSpaceOf(byte[] profile)
    {
        const int SpaceAt = 16;

        if (profile is not { Length: >= SpaceAt + 4 })
            return null;

        return new string(new[]
        {
            (char)profile[SpaceAt], (char)profile[SpaceAt + 1],
            (char)profile[SpaceAt + 2], (char)profile[SpaceAt + 3]
        });
    }

    /// <summary>
    /// How many components a data colour space signature names, or null for one this does not know.
    /// </summary>
    private static int? ComponentsOfSpace(string space)
    {
        switch (space)
        {
            case "GRAY": return 1;
            case "CMYK": return 4;

            // The three-component spaces a PDF output intent can plausibly carry. Lab, XYZ,
            // Luv and CMY are not device spaces and will not appear here from this library, but
            // a caller's profile is a caller's profile and answering 3 for them is right.
            case "RGB ":
            case "Lab ":
            case "XYZ ":
            case "Luv ":
            case "CMY ": return 3;

            default: return MultiChannelComponents(space);
        }
    }

    /// <summary>
    /// The channel count of an nCLR signature, or null for anything else.
    /// </summary>
    /// <remarks>
    /// ICC.1:2010 Table 19 also names an nCLR family for multi-channel devices: '2CLR' through
    /// '9CLR' and then 'ACLR' through 'FCLR', the leading character spelling the channel count in
    /// hex from 2 to 15. Falling back to the colour mode's 3-or-4 guess for one of these is exactly
    /// the wrong /N <see cref="ComponentsOf"/> exists to stop writing.
    /// </remarks>
    private static int? MultiChannelComponents(string space)
    {
        if (space[1] != 'C' || space[2] != 'L' || space[3] != 'R')
            return null;

        var digit = space[0];
        return digit switch
        {
            >= '2' and <= '9' => digit - '0',
            >= 'A' and <= 'F' => digit - 'A' + 10,
            _ => null
        };
    }

    /// <summary>Whether the caller supplied a profile of their own.</summary>
    private static bool HasProfile(PdfDocumentOptions options) =>
        options.OutputIntentIccProfile != null && options.OutputIntentIccProfile.Length != 0;

    /// <summary>
    /// Whether the output condition identifier is still the placeholder nobody chose, which is what
    /// makes it safe to replace with the condition the built-in profile describes.
    /// </summary>
    private static bool IsDefaultIdentifier(string identifier) =>
        string.IsNullOrEmpty(identifier)
        || identifier == PdfDocumentOptions.DefaultOutputIntentIdentifier;

    /// <summary>
    /// Every file the document carries the bytes of, wherever it is listed: the catalog's
    /// association array, the <c>/EmbeddedFiles</c> name tree, the file attachment annotations
    /// on its pages, and the <c>/AF</c> of any part of it.
    /// </summary>
    /// <remarks>
    /// All of them, because the rule is about the file being in the document and not about how it got
    /// there — and all of them are walked by <see cref="PdfAttachments.Reachable"/>, which is the one
    /// place that knows where a document's files can be found, rather than by a second copy of that
    /// walk kept here. Looking only at the name tree — which is what this did — meant a document
    /// could carry an attachment on an annotation, claim PDF/A-1, and be told nothing: the one path
    /// a caller had for attaching a file before <see cref="PdfAttachments"/> existed was the one
    /// path the check could not see. What is left here is the one question that was never about
    /// reachability: a specification with no <c>/EF</c> is not counted, because it names a file
    /// somewhere else, and PDF/A objects to carrying bytes rather than to mentioning a filename.
    /// </remarks>
    private static List<PdfFileSpecification> EmbeddedFiles(PdfDocument document)
    {
        var found = new List<PdfFileSpecification>();

        foreach (var specification in document.Attachments.Reachable(includeParts: true))
        {
            if (specification.EmbeddedFile != null)
                found.Add(specification);
        }

        return found;
    }

    /// <summary>
    /// Gives a document of PDF 2.0 that has no XMP packet one, and answers it, or null where the
    /// document is older, has a packet or asked for none.
    /// </summary>
    public static PdfDictionary AttachDefaultMetadata(PdfDocument document)
    {
        if (document.Version < 20
            || document.Options.MetadataStrategy == PdfMetadataStrategy.NoMetadata
            || document.Catalog.Elements.GetObject(PdfCatalog.Keys.Metadata) != null)
            return null;

        // The library's own addition is no change to the document, so a later incremental save does
        // not take the catalog for changed.
        var changed = document.Catalog.IsDirty;
        var stream = AttachMetadata(document);
        document.Catalog.IsDirty = changed;
        return stream;
    }

    /// <summary>
    /// Builds the XMP packet from the information dictionary and hangs it off the catalog.
    /// </summary>
    private static PdfDictionary AttachMetadata(PdfDocument document)
    {
        var metadata = XmpMetadata.FromDocument(document);

        document.InvokeMetadataContributors(metadata);

        // Set after the callback rather than before it. The conformance claim is what a validator
        // reads to decide which rules to hold the file to, and Options.Conformance is the one place
        // that decides it — a callback that could clear it, or set one the document was never
        // checked against, would be a way of writing a claim nothing stands behind. The same goes
        // for the accessibility claim, which XMP is the only place to make.
        metadata.Conformance = document.Options.Conformance;
        metadata.UAConformance = document.Options.UAConformance;

        var stream = new PdfDictionary(document);
        stream.Elements.SetName("/Type", "/Metadata");
        stream.Elements.SetName("/Subtype", "/XML");

        // Left uncompressed on purpose. The packet is meant to be findable by a tool that scans the
        // bytes without parsing the PDF around it, which is the whole reason it carries those
        // xpacket markers, and a compressed packet is invisible to one.
        var replaced = PdfReference.Dereference(document.Catalog.Elements[PdfCatalog.Keys.Metadata]) as PdfDictionary;
        stream.CreateStream(metadata.Build()).TakeProtectionOf(replaced?.Stream);

        document._irefTable.Add(stream);
        document.Catalog.Elements[PdfCatalog.Keys.Metadata] = stream.Reference;
        return stream;
    }

    /// <summary>
    /// Embeds the ICC profile and points the catalog's output intent at it.
    /// </summary>
    private static void AttachOutputIntent(PdfDocument document)
    {
        var options = document.Options;

        // Enforce has already refused the modes for which there is no answer, so an unset profile
        // here means an RGB document that never said which RGB. Written rather than assigned back
        // onto Options: what a caller set is what a caller reads afterwards, and a save that
        // rewrites the document's own settings is a surprise nobody asked for.
        var supplied = HasProfile(options);
        var bytes = supplied ? options.OutputIntentIccProfile : PdfOutputIntents.SrgbProfile;

        // The identifier goes with the profile. A caller who named a condition but supplied no
        // profile keeps their name — they said something specific and this is not the place to
        // argue — but the default, which names nothing, gives way to the condition now known.
        var identifier = supplied || !IsDefaultIdentifier(options.OutputIntentIdentifier)
            ? options.OutputIntentIdentifier ?? "Custom"
            : PdfOutputIntents.SrgbIdentifier;

        var intent = new PdfOutputIntent(document, bytes, identifier);
        var intents = new PdfArray(document);
        intents.Elements.Add(intent.Reference);
        document.Catalog.Elements[PdfCatalog.Keys.OutputIntents] = intents;
    }
}
