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
/// Represents a text annotation.
/// </summary>
/// <remarks>
/// A viewer draws the icon itself, so the annotation has no appearance in a document below PDF 2.0.
/// PDF 2.0 requires one, and saving such a document draws one from <see cref="Icon"/>,
/// <see cref="PdfAnnotation.Color"/> and <see cref="PdfAnnotation.Opacity"/>, fitted into the top left of <see cref="PdfAnnotation.Rectangle"/>. An
/// appearance set with <see cref="PdfAnnotation.SetAppearance(XForm)"/>, and an annotation
/// read from a file, are kept as they are.
/// </remarks>
public sealed class PdfTextAnnotation : PdfMarkupAnnotation, IIconAnnotation
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PdfTextAnnotation"/> class.
    /// </summary>
    public PdfTextAnnotation()
    {
        Initialize();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PdfTextAnnotation"/> class.
    /// </summary>
    public PdfTextAnnotation(PdfDocument document)
        : base(document)
    {
        Initialize();
    }

    /// <summary>
    /// Wraps an annotation dictionary read from a document, keeping every entry it has and
    /// writing none of the defaults a new one is given.
    /// </summary>
    internal PdfTextAnnotation(PdfDictionary dict)
        : base(dict)
    { }

    private void Initialize()
    {
        Elements.SetName(PdfAnnotation.Keys.Subtype, "/Text");
        // By default make a yellow comment.
        Icon = PdfTextAnnotationIcon.Comment;
    }

    /// <summary>
    /// Gets or sets a flag indicating whether the annotation should initially be displayed open.
    /// </summary>
    public bool Open
    {
        get => Elements.GetBoolean(Keys.Open);
        set => Elements.SetBoolean(Keys.Open, value);
    }

    /// <summary>
    /// Gets or sets an icon to be used in displaying the annotation.
    /// </summary>
    public PdfTextAnnotationIcon Icon
    {
        get => PdfNameEnum.Parse(Elements.GetName(Keys.Name), PdfTextAnnotationIcon.NoIcon);
        set
        {
            if (Enum.IsDefined(value) &&
                PdfTextAnnotationIcon.NoIcon != value)
            {
                Elements.SetName(Keys.Name, value.ToString());
            }
            else
                Elements.Remove(Keys.Name);
        }
    }

    XColor IIconAnnotation.DefaultColor => XColors.Yellow;

    void IIconAnnotation.DrawIcon(XGraphics gfx, XSize size, XColor color) => AnnotationIcons.DrawNote(gfx, size, color, Icon);

    /// <summary>
    /// Predefined keys of this dictionary.
    /// </summary>
    internal new class Keys : PdfAnnotation.Keys
    {
        /// <summary>
        /// (Optional) A flag specifying whether the annotation should initially be displayed open.
        /// Default value: false (closed).
        /// </summary>
        [KeyInfo(KeyType.Boolean | KeyType.Optional)]
        public const string Open = "/Open";

        /// <summary>
        /// (Optional) The name of an icon to be used in displaying the annotation. Viewer
        /// applications should provide predefined icon appearances for at least the following
        /// standard names:
        ///   Comment
        ///   Help
        ///   Insert
        ///   Key
        ///   NewParagraph
        ///   Note
        ///   Paragraph
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Optional)]
        public const string Name = "/Name";

        /// <summary>
        /// (Optional; PDF 1.5) The state to which the original annotation is set
        /// (see ISO 32000-1 12.5.6.3, “Annotation States”).
        /// Default value: Unmarked if StateModel is Marked; None if StateModel is Review.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string State = "/State";

        /// <summary>
        /// (Required if State is present, otherwise optional; PDF 1.5) The state model corresponding
        /// to State.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string StateModel = "/StateModel";

        public static DictionaryMeta Meta => _meta ??= CreateMeta(typeof(Keys));

        private static DictionaryMeta _meta;
    }

    /// <summary>
    /// Gets the KeysMeta of this dictionary type.
    /// </summary>
    internal override DictionaryMeta Meta => Keys.Meta;
}
