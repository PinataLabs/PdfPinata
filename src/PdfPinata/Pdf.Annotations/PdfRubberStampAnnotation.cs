#region Copyright
//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfPinata.com
// http://sourceforge.net/projects/pdfsharp
//
// Permission is hereby granted, free of charge, to any person obtaining a
// copy of this software and associated documentation files (the "Software"),
// to deal in the Software without restriction, including without limitation
// the rights to use, copy, modify, merge, publish, distribute, sublicense,
// and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included
// in all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
// THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.
#endregion

using System;
using PdfPinata.Drawing;

namespace PdfPinata.Pdf.Annotations;

/// <summary>
/// Represents a rubber stamp annotation.
/// </summary>
/// <remarks>
/// A viewer draws the icon itself, so the annotation has no appearance in a document below PDF 2.0.
/// PDF 2.0 requires one, and saving such a document draws one from <see cref="Icon"/>,
/// <see cref="PdfAnnotation.Color"/> and <see cref="PdfAnnotation.Opacity"/>, filling <see cref="PdfAnnotation.Rectangle"/>. An
/// appearance set with <see cref="PdfAnnotation.SetAppearance(XForm)"/>, and an annotation
/// read from a file, are kept as they are.
/// </remarks>
public sealed class PdfRubberStampAnnotation : PdfMarkupAnnotation, IIconAnnotation
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PdfRubberStampAnnotation"/> class.
    /// </summary>
    public PdfRubberStampAnnotation()
    {
        Initialize();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PdfRubberStampAnnotation"/> class.
    /// </summary>
    /// <param name="document">The document.</param>
    public PdfRubberStampAnnotation(PdfDocument document)
        : base(document)
    {
        Initialize();
    }

    /// <summary>
    /// Wraps an annotation dictionary read from a document, keeping every entry it has and
    /// writing none of the defaults a new one is given.
    /// </summary>
    internal PdfRubberStampAnnotation(PdfDictionary dict)
        : base(dict)
    { }

    private void Initialize()
    {
        Elements.SetName(PdfAnnotation.Keys.Subtype, "/Stamp");
        Color = XColors.Yellow;
    }

    /// <summary>
    /// Gets or sets an icon to be used in displaying the annotation.
    /// </summary>
    public PdfRubberStampAnnotationIcon Icon
    {
        get => PdfNameEnum.Parse(Elements.GetName(Keys.Name), PdfRubberStampAnnotationIcon.NoIcon);
        set
        {
            if (Enum.IsDefined(value) &&
                PdfRubberStampAnnotationIcon.NoIcon != value)
            {
                Elements.SetName(Keys.Name, value.ToString());
            }
            else
                Elements.Remove(Keys.Name);
        }
    }

    XColor IIconAnnotation.DefaultColor => XColors.Yellow;

    void IIconAnnotation.DrawIcon(XGraphics gfx, XSize size, XColor color) =>
        AnnotationIcons.DrawStamp(gfx, size, color, StampName);

    /// <summary>
    /// The standard name the stamp shows: <c>Draft</c>, the default ISO 32000-2 gives the entry,
    /// where there is none, and null where the name is not a standard one.
    /// </summary>
    private string StampName =>
        Icon != PdfRubberStampAnnotationIcon.NoIcon ? Icon.ToString()
        : Elements.ContainsKey(Keys.Name) ? null
        : nameof(PdfRubberStampAnnotationIcon.Draft);

    /// <summary>
    /// Predefined keys of this dictionary.
    /// </summary>
    internal new class Keys : PdfAnnotation.Keys
    {
        /// <summary>
        /// (Optional) The name of an icon to be used in displaying the annotation. Viewer
        /// applications should provide predefined icon appearances for at least the following
        /// standard names:
        ///   Approved
        ///   AsIs
        ///   Confidential
        ///   Departmental
        ///   Draft
        ///   Experimental
        ///   Expired
        ///   Final
        ///   ForComment
        ///   ForPublicRelease
        ///   NotApproved
        ///   NotForPublicRelease
        ///   Sold
        ///   TopSecret
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Optional)]
        public const string Name = "/Name";

        public static DictionaryMeta Meta => _meta ??= CreateMeta(typeof(Keys));

        private static DictionaryMeta _meta;
    }

    /// <summary>
    /// Gets the KeysMeta of this dictionary type.
    /// </summary>
    internal override DictionaryMeta Meta => Keys.Meta;
}
