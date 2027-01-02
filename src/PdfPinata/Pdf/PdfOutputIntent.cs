using System;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Metadata;

namespace PdfPinata.Pdf;

/// <summary>
/// Says which device the colours of a page or a document were made for: an ICC profile, and the name
/// of the condition it describes.
/// </summary>
/// <remarks>
/// Assign one to <see cref="PdfPage.OutputIntent"/> to give a page its own. Assign the same one to
/// several pages and it is written once. The document's own is set by
/// <see cref="PdfDocumentOptions.OutputIntentIccProfile"/> and
/// <see cref="PdfDocumentOptions.OutputIntentIdentifier"/>.
/// </remarks>
public sealed class PdfOutputIntent : PdfDictionary
{
    /// <summary>Initializes a new output intent that embeds an ICC profile.</summary>
    /// <param name="document">The document the output intent is to be used in.</param>
    /// <param name="iccProfile">
    /// The bytes of the profile, such as <see cref="PdfOutputIntents.SrgbProfile"/>.
    /// </param>
    /// <param name="identifier">
    /// The name of the output condition the profile describes, such as
    /// <see cref="PdfOutputIntents.SrgbIdentifier"/> or "FOGRA39".
    /// </param>
    /// <remarks>
    /// The <c>/S</c> entry is written as <c>/GTS_PDFA1</c>, as it is for the document's output intent.
    /// An output intent that is never assigned to a page is left out by a full save.
    /// </remarks>
    public PdfOutputIntent(PdfDocument document, byte[] iccProfile, string identifier)
        : base(document ?? throw new ArgumentNullException(nameof(document)))
    {
        ArgumentNullException.ThrowIfNull(iccProfile);
        if (iccProfile.Length == 0)
            throw new ArgumentException("An ICC profile cannot be empty.", nameof(iccProfile));
        ArgumentNullException.ThrowIfNull(identifier);

        var profile = new PdfDictionary(document);
        profile.Elements.SetInteger("/N", PdfConformanceWriter.ComponentsOf(iccProfile, document.Options.ColorMode));
        profile.CreateStream((byte[])iccProfile.Clone());
        document._irefTable.Add(profile);

        Elements.SetName(Keys.Type, "/OutputIntent");

        // /GTS_PDFA1 for every part of PDF/A, not only the first. The subtype names the family
        // rather than the part — a quirk of the standard that reads like a mistake and is not.
        Elements.SetName(Keys.S, "/GTS_PDFA1");
        Elements.SetString(Keys.OutputConditionIdentifier, identifier);
        Elements[Keys.DestOutputProfile] = profile.Reference;
        document._irefTable.Add(this);
    }

    /// <summary>
    /// Takes over a dictionary read out of a document.
    /// </summary>
    private PdfOutputIntent(PdfDictionary dictionary)
        : base(dictionary)
    { }

    /// <summary>
    /// Gets a copy of the bytes of the embedded ICC profile, or null if the output intent embeds none
    /// and only names its condition.
    /// </summary>
    public byte[] IccProfile => ProfileOf(this)?.Stream?.UnfilteredValue;

    /// <summary>
    /// Gets the name of the output condition, which is <c>/OutputConditionIdentifier</c>. Empty if the
    /// output intent has none.
    /// </summary>
    public string Identifier => Elements.GetString(Keys.OutputConditionIdentifier);

    /// <summary>
    /// The entry of an <c>/OutputIntents</c> array that is used: the first that embeds a profile, or
    /// the first of all where none does. Null where there is none.
    /// </summary>
    internal static PdfOutputIntent InUse(PdfArray intents)
    {
        var found = -1;
        for (var idx = 0; idx < intents.Elements.Count; idx++)
        {
            if (PdfReference.Dereference(intents.Elements[idx]) is not PdfDictionary candidate)
                continue;

            if (ProfileOf(candidate) != null)
            {
                found = idx;
                break;
            }

            if (found < 0)
                found = idx;
        }

        if (found < 0)
            return null;

        var item = intents.Elements[found];
        var dictionary = (PdfDictionary)PdfReference.Dereference(item);
        if (dictionary is PdfOutputIntent known)
            return known;

        var intent = new PdfOutputIntent(dictionary);
        // A reference has been pointed at the new object, but a direct entry still holds the old one.
        if (item is not PdfReference)
            intents.Elements[found] = intent;
        return intent;
    }

    private static PdfDictionary ProfileOf(PdfDictionary intent) =>
        PdfReference.Dereference(intent.Elements[Keys.DestOutputProfile]) as PdfDictionary;

    /// <summary>
    /// The entries of an output intent dictionary.
    /// </summary>
    internal sealed class Keys : KeysBase
    {
        /// <summary>
        /// (Optional) The type of PDF object that this dictionary describes; if present, must be
        /// OutputIntent.
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Optional, FixedValue = "OutputIntent")]
        public const string Type = "/Type";

        /// <summary>
        /// (Required) The output intent subtype, such as GTS_PDFX or GTS_PDFA1.
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Required)]
        public const string S = "/S";

        /// <summary>
        /// (Required) A text string identifying the intended output device or production condition.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Required)]
        public const string OutputConditionIdentifier = "/OutputConditionIdentifier";

        /// <summary>
        /// (Required if OutputConditionIdentifier does not name a standard production condition) An
        /// ICC profile stream.
        /// </summary>
        [KeyInfo(KeyType.Stream | KeyType.Optional)]
        public const string DestOutputProfile = "/DestOutputProfile";

        /// <summary>
        /// Gets the KeysMeta for these keys.
        /// </summary>
        internal static DictionaryMeta Meta
        {
            get
            {
                field ??= CreateMeta(typeof(Keys));
                return field;
            }
        }
    }

    /// <summary>
    /// Gets the KeysMeta of this dictionary type.
    /// </summary>
    internal override DictionaryMeta Meta => Keys.Meta;
}
