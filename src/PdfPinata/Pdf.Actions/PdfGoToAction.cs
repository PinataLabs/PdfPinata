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

namespace PdfPinata.Pdf.Actions;

/// <summary>
/// Represents the base class for all PDF actions.
/// </summary>
public sealed class PdfGoToAction : PdfAction
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PdfGoToAction"/> class.
    /// </summary>
    public PdfGoToAction()
    {
        Inititalize();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PdfGoToAction"/> class.
    /// </summary>
    /// <param name="document">The document that owns this object.</param>
    public PdfGoToAction(PdfDocument document)
        : base(document)
    {
        Inititalize();
    }

    private void Inititalize()
    {
        Elements.SetName(PdfAction.Keys.Type, "/Action");
        Elements.SetName(PdfAction.Keys.S, "/GoTo");
    }

    /// <summary>
    /// Predefined keys of this dictionary.
    /// </summary>
    internal new class Keys : PdfAction.Keys
    {
        /// <summary>
        /// (Required) The destination to jump to (see Section 8.2.1, “Destinations”).
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.ByteString | KeyType.Array | KeyType.Required)]
        public const string D = "/D";

        /// <summary>
        /// (Optional; PDF 2.0) The structure destination to jump to: an array as an explicit
        /// destination is, with a structure element in place of the page. A reader that understands
        /// it should prefer it to <c>/D</c> (ISO 32000-2 12.6.4.2, Table 202).
        /// </summary>
        [KeyInfo("2.0", KeyType.Array | KeyType.Optional)]
        public const string SD = "/SD";
    }
}
