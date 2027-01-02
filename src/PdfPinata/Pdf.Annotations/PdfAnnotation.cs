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
using System.Collections.Generic;
using PdfPinata.Drawing;
using PdfPinata.Pdf.AcroForms;
using PdfPinata.Pdf.Advanced;

namespace PdfPinata.Pdf.Annotations;

/// <summary>
/// Represents the base class of all annotations.
/// </summary>
public abstract class PdfAnnotation : PdfDictionary
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PdfAnnotation"/> class.
    /// </summary>
    protected PdfAnnotation()
    {
        Initialize();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PdfAnnotation"/> class.
    /// </summary>
    protected PdfAnnotation(PdfDocument document)
        : base(document)
    {
        Initialize();
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PdfAnnotation"/> class.
    /// </summary>
    internal PdfAnnotation(PdfDictionary dict)
        : base(dict)
    { }

    /// <summary>
    /// Initializes a view of a dictionary that is canonically something else - see
    /// <see cref="PdfDictionary(PdfDictionary, View)"/>.
    /// </summary>
    private protected PdfAnnotation(PdfDictionary viewed, View view)
        : base(viewed, view)
    { }

    internal override string Role => "annotation";

    /// <summary>
    /// Gives an annotation dictionary read from a document the class that knows its subtype, or
    /// <see cref="PdfGenericAnnotation"/> when there is none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The wrapper takes the dictionary over - its entries, its stream and its place in the
    /// cross-reference table - and writes nothing into it. That matters most for the subtypes that
    /// draw their own appearance: constructing one of those afresh writes defaults and draws, and
    /// doing that to an annotation read from a file would replace the appearance the file carries
    /// with one this library made up. Only changing a property the appearance is drawn from redraws
    /// it, exactly as for an annotation made here.
    /// </para>
    /// <para>
    /// A <c>/Widget</c> is often the same dictionary as the form field it shows, and such a
    /// dictionary is canonically the field: it is made one here if nothing has made it one yet, and
    /// what comes back is the field's widget view. Taking it over as an annotation instead would
    /// take it away from the form, and which of the two a caller got would depend on which
    /// collection happened to be read first.
    /// </para>
    /// </remarks>
    internal static PdfAnnotation FromDictionary(PdfDictionary dict)
    {
        ArgumentNullException.ThrowIfNull(dict);

        if (dict is PdfAnnotation annotation)
            return annotation;

        if (dict is PdfAcroField field)
            return field.WidgetView;

        var subtype = dict.Elements.GetName(Keys.Subtype);
        if (subtype == "/Widget" && !PdfAcroField.IsWidgetOnly(dict))
            return PdfAcroField.FromDictionary(dict).WidgetView;

        return WrappersBySubtype.TryGetValue(subtype, out var wrap)
            ? wrap(dict)
            : new PdfGenericAnnotation(dict);
    }

    /// <summary>
    /// The class that knows each subtype, as the constructor that wraps a dictionary read from a
    /// document. A subtype missing from here is wrapped as <see cref="PdfGenericAnnotation"/>.
    /// </summary>
    private static readonly Dictionary<string, Func<PdfDictionary, PdfAnnotation>> WrappersBySubtype = new()
    {
        ["/Text"] = dict => new PdfTextAnnotation(dict),
        ["/Link"] = dict => new PdfLinkAnnotation(dict),
        ["/FreeText"] = dict => new PdfFreeTextAnnotation(dict),
        ["/Line"] = dict => new PdfLineAnnotation(dict),
        ["/Square"] = dict => new PdfSquareAnnotation(dict),
        ["/Circle"] = dict => new PdfCircleAnnotation(dict),
        ["/Highlight"] = dict => new PdfHighlightAnnotation(dict),
        ["/Underline"] = dict => new PdfUnderlineAnnotation(dict),
        ["/StrikeOut"] = dict => new PdfStrikeOutAnnotation(dict),
        ["/Squiggly"] = dict => new PdfSquigglyAnnotation(dict),
        ["/Stamp"] = dict => new PdfRubberStampAnnotation(dict),
        ["/FileAttachment"] = dict => new PdfFileAttachmentAnnotation(dict),
        ["/Widget"] = dict => new PdfWidgetAnnotation(dict),
        ["/Ink"] = dict => new PdfInkAnnotation(dict),
        ["/Polygon"] = dict => new PdfPolygonAnnotation(dict),
        ["/PolyLine"] = dict => new PdfPolyLineAnnotation(dict),
        ["/Popup"] = dict => new PdfPopupAnnotation(dict),
        ["/Caret"] = dict => new PdfCaretAnnotation(dict),
        ["/Redact"] = dict => new PdfRedactAnnotation(dict),
    };

    private void Initialize()
    {
        Elements.SetName(Keys.Type, "/Annot");
        Elements.SetString(Keys.NM, Guid.NewGuid().ToString("D"));
        Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        IsMadeHere = true;
    }

    /// <summary>
    /// Whether the annotation was made by this library rather than read from a file.
    /// </summary>
    internal bool IsMadeHere { get; private set; }

    /// <summary>
    /// Whether the annotation, or the field it is a widget of, draws itself and has been asked to
    /// draw nothing, so that it has no appearance because it shows nothing.
    /// </summary>
    internal bool WasAskedForNothing { get; private set; }

    /// <summary>
    /// Gets or sets the annotation flags of this instance.
    /// </summary>
    public PdfAnnotationFlags Flags
    {
        get => (PdfAnnotationFlags)Elements.GetInteger(Keys.F);
        set
        {
            Elements.SetInteger(Keys.F, (int)value);
            Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        }
    }

    /// <summary>
    /// Gets or sets the PdfAnnotations object that this annotation belongs to.
    /// </summary>
    public PdfAnnotations Parent { get; set; }

    /// <summary>
    /// Called once the annotation has been added to a page, and so has an owning document.
    /// </summary>
    /// <remarks>
    /// An annotation constructed on its own has no Owner — PdfAnnotations.Add is what sets it.
    /// Anything an annotation has to put in the document rather than in its own dictionary,
    /// an appearance stream above all, therefore cannot be made until this is called.
    /// </remarks>
    internal void OnAddedToPage() => OnAppearanceInvalidated();

    /// <summary>
    /// Called when a property that an appearance stream is drawn from has changed.
    /// </summary>
    /// <remarks>
    /// Only the properties an appearance depends on report here — its geometry, its colour and
    /// its opacity — and not the ones that merely describe it, such as the title or the contents.
    /// Until the annotation is on a page there is no document to make a form in, so nothing is
    /// drawn; <see cref="OnAddedToPage"/> calls this again once there is, and nothing set
    /// beforehand is lost.
    /// </remarks>
    internal void OnAppearanceInvalidated()
    {
        if (Owner != null)
            RebuildAppearance();
    }

    /// <summary>
    /// Draws the appearance of an annotation that draws its own, from what it is now - or, asked
    /// for nothing, takes away the one it had with <see cref="RemoveAppearance"/> rather than
    /// writing an empty stream.
    /// </summary>
    /// <remarks>
    /// Called only once there is an <see cref="PdfObject.Owner"/>, through
    /// <see cref="OnAppearanceInvalidated"/>. It does not stamp <c>/M</c>: a modification date
    /// records a change somebody made, which <see cref="Touch"/> is for, rather than the redrawing
    /// that follows from it. Nothing by default, for the subtypes a reader draws for itself.
    /// </remarks>
    private protected virtual void RebuildAppearance()
    { }

    /// <summary>
    /// Records a change somebody made to what the appearance is drawn from, and redraws it.
    /// </summary>
    private protected void Touch()
    {
        Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        OnAppearanceInvalidated();
    }

    /// <summary>
    /// Gets or sets the annotation rectangle, defining the location of the annotation
    /// on the page in default user space units.
    /// </summary>
    public PdfRectangle Rectangle
    {
        get => Elements.GetRectangle(Keys.Rect, true);
        set
        {
            Elements.SetRectangle(Keys.Rect, value);
            Touch();
        }
    }

    /// <summary>
    /// Gets or sets the text label to be displayed in the title bar of the annotation’s
    /// pop-up window when open and active. By convention, this entry identifies
    /// the user who added the annotation.
    /// </summary>
    /// <remarks>
    /// A markup key. On a <c>/Widget</c>, <c>/T</c> is the partial name of a field, so writing it
    /// would turn a widget into a nested field or rename the field it is merged with; the setter
    /// therefore throws there. Name a field with <see cref="PdfAcroField.Name"/> and give it a
    /// user-facing label with <see cref="PdfAcroField.ToolTip"/>. Reading is unaffected.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The annotation is a widget.</exception>
    public string Title
    {
        get => Elements.GetString(Keys.T, true);
        set
        {
            RefuseMarkupKeyOnWidget(nameof(Title), Keys.T);
            Elements.SetString(Keys.T, value);
            Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        }
    }

    /// <summary>
    /// Gets or sets text representing a short description of the subject being
    /// addressed by the annotation.
    /// </summary>
    /// <remarks>
    /// A markup key, refused on a <c>/Widget</c> for the reason <see cref="Title"/> gives.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The annotation is a widget.</exception>
    public string Subject
    {
        get => Elements.GetString(Keys.Subj, true);
        set
        {
            RefuseMarkupKeyOnWidget(nameof(Subject), Keys.Subj);
            Elements.SetString(Keys.Subj, value);
            Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        }
    }

    /// <summary>
    /// Throws when this annotation is a widget, on which a markup annotation's key means something
    /// else or nothing: <c>/T</c> is a field's partial name there (ISO 32000-1 Table 220), and a
    /// widget given one stops being widget-only and reads back as a nested field. Issue #330.
    /// </summary>
    private void RefuseMarkupKeyOnWidget(string property, string key)
    {
        if (Elements.GetName(Keys.Subtype) != "/Widget")
            return;
        throw new InvalidOperationException(
            $"{property} writes {key}, a markup annotation's key, and this annotation is a widget, on which "
            + $"/T is the partial name of a form field. Name the field with {nameof(PdfAcroField)}.{nameof(PdfAcroField.Name)} "
            + $"and give it a user-facing label with {nameof(PdfAcroField)}.{nameof(PdfAcroField.ToolTip)}.");
    }

    /// <summary>
    /// Gets or sets the date and time when the annotation was created.
    /// </summary>
    public DateTime CreationDate
    {
        get => Elements.GetDateTime(Keys.CreationDate, DateTime.MinValue);
        set
        {
            Elements.SetDateTime(Keys.CreationDate, value);
            Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        }
    }

    /// <summary>
    /// Gets or sets the text to be displayed for the annotation or, if this type of
    /// annotation does not display text, an alternate description of the annotation’s
    /// contents in human-readable form.
    /// </summary>
    /// <remarks>
    /// Virtual for the one subtype that draws it. For every other annotation the contents are a
    /// description of what is drawn, so changing them redraws nothing; for a <c>/FreeText</c> they
    /// <em>are</em> what is drawn, and <see cref="PdfFreeTextAnnotation"/> overrides this to say so.
    /// </remarks>
    public virtual string Contents
    {
        get => Elements.GetString(Keys.Contents, true);
        set
        {
            Elements.SetString(Keys.Contents, value);
            Elements.SetDateTime(Keys.M, GlobalTimeSettings.Now);
        }
    }

    /// <summary>
    /// Gets or sets the color representing the components of the annotation. If the color
    /// has an alpha value other than 1, it is ignored. Use property Opacity to get or set the
    /// opacity of an annotation.
    /// </summary>
    public XColor Color
    {
        // GetArray follows an indirect reference, which a file is free to write /C as.
        get => ColorFrom(Elements.GetArray(Keys.C), XColors.Black);
        set
        {
            Elements[Keys.C] = RgbArray(value);
            Touch();
        }
    }

    /// <summary>
    /// Gets or sets the constant opacity value to be used in painting the annotation.
    /// This value applies to all visible elements of the annotation in its closed state
    /// (including its background and border) but not to the popup window that appears when
    /// the annotation is opened.
    /// </summary>
    public double Opacity
    {
        get
        {
            if (!Elements.ContainsKey(Keys.CA))
                return 1;
            return Elements.GetReal(Keys.CA, true);
        }
        set
        {
            if (value is < 0 or > 1)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Opacity must be a value in the range from 0 to 1.");
            Elements.SetReal(Keys.CA, value);
            Touch();
        }
    }

    /// <summary>
    /// Gives this annotation the appearance a reader draws for it, from a form drawn with
    /// <see cref="XGraphics.FromForm"/>.
    /// </summary>
    /// <param name="form">
    /// The drawing. Its coordinates are the annotation's own space, so a form the size of
    /// <see cref="Rectangle"/> covers it exactly. Drawing on it is finished by this call and it
    /// cannot be drawn on afterwards.
    /// </param>
    /// <remarks>
    /// <para>
    /// Most annotation subtypes are drawn by the reader from their own entries, and need none of
    /// this. Four of them - <c>/Square</c>, <c>/Circle</c>, <c>/Line</c> and <c>/FreeText</c> -
    /// are drawn from <c>/AP</c> and from nothing else, so an annotation of one of those subtypes
    /// without an appearance is a rectangle a reader paints nothing into.
    /// </para>
    /// <para>
    /// The whole of what stood in the way of writing one was reach rather than capability:
    /// <see cref="XForm"/> has public constructors and <see cref="XGraphics.FromForm"/> draws onto
    /// it, but the form XObject underneath is internal, so the drawing could be made and not
    /// handed to anything.
    /// </para>
    /// <para>
    /// On an annotation that draws its own appearance - the four above, and ink, polygon,
    /// polyline, caret, redaction and the text markup subtypes - a drawing set here shows until
    /// something it is drawn from changes, such as <see cref="Color"/> or <see cref="Opacity"/>.
    /// The annotation then redraws itself over it, as it would have without it, rather than make
    /// a change that is never seen. Only the normal appearance is redrawn: a rollover or down
    /// appearance (<c>/R</c>, <c>/D</c>) added to <c>/AP</c> is kept as it is, and keeping it up
    /// to date is the caller's. Asked to draw nothing, the annotation removes the whole of
    /// <c>/AP</c>, those included, because an appearance dictionary without <c>/N</c> is not one.
    /// </para>
    /// </remarks>
    public void SetAppearance(XForm form)
    {
        var appearance = new PdfDictionary(RequireOwner()) { Elements = { ["/N"] = FinishedForm(form).Reference } };
        Elements[Keys.AP] = appearance;

        // A single appearance is not one of a set, so any state left naming one of a set would
        // now name something that is not there.
        Elements.Remove(Keys.AS);
    }

    /// <summary>
    /// Gives this annotation one of several appearances, each named, and shows the one named here.
    /// </summary>
    /// <param name="state">
    /// The name of the state this drawing is the appearance of - the value a check box or a radio
    /// button holds when it is showing it, such as <c>/Yes</c> or <c>/Off</c>. A leading solidus
    /// is added if it is left off.
    /// </param>
    /// <param name="form">The drawing, as for <see cref="SetAppearance(XForm)"/>.</param>
    /// <remarks>
    /// Calling this more than once adds to the set rather than replacing it, because that is what
    /// a set of states is for: a check box needs both its states in the file at once, and which of
    /// them is showing is <c>/AS</c>.
    /// </remarks>
    public void SetAppearance(string state, XForm form)
    {
        if (string.IsNullOrEmpty(state))
            throw new ArgumentException("An appearance state must be named.", nameof(state));

        var name = PdfName.WithSolidus(state);
        var owner = RequireOwner();

        // The states already written are kept: /AP /N holds all of them, and /AS picks one.
        var appearance = Elements.GetDictionary(Keys.AP);
        if (appearance == null)
        {
            appearance = new PdfDictionary(owner);
            Elements[Keys.AP] = appearance;
        }

        var states = appearance.Elements.GetDictionary("/N");
        if (states == null || states.Elements.ContainsKey("/BBox"))
        {
            // Either nothing yet, or a single appearance set by the overload above - which is a
            // form XObject rather than a dictionary of states, and cannot be added to.
            states = new PdfDictionary(owner);
            appearance.Elements["/N"] = states;
        }

        states.Elements[name] = FinishedForm(form).Reference;
        Elements.SetName(Keys.AS, name);
    }

    /// <summary>
    /// Which of several named appearances is showing - <c>/AS</c>, with its solidus. Null when the
    /// annotation has a single appearance rather than a set of them, which is what an absent entry
    /// means.
    /// </summary>
    /// <remarks>
    /// <see cref="SetAppearance(string, PdfPinata.Drawing.XForm)"/> points this at whichever
    /// state it has just written, because an appearance nobody is showing is invisible and that is
    /// almost never what the caller meant by adding one. Setting the last state added is therefore
    /// the only thing needed for a check box; a radio button, where several widgets share a value
    /// and only one of them may be on, is what this exists for.
    /// </remarks>
    public string AppearanceState
    {
        get
        {
            var state = Elements.GetName(Keys.AS);
            return state.Length == 0 ? null : state;
        }
        set
        {
            if (value == null)
            {
                Elements.Remove(Keys.AS);
                return;
            }

            // Refused the same way SetAppearance(string, XForm) refuses it, and for the same
            // reason: /AS names a state, and the empty name names none. Checked here rather than
            // left to SetName, which would happily write a solidus and nothing after it.
            if (value.Length == 0)
                throw new ArgumentException("An appearance state must be named.", nameof(value));

            // SetName adds the solidus itself.
            Elements.SetName(Keys.AS, value);
        }
    }

    /// <summary>
    /// Finishes the form and hands back the object a reference can be taken to, having checked it
    /// belongs to the same document as this annotation.
    /// </summary>
    private PdfFormXObject FinishedForm(XForm form)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (form.Owner != Owner)
        {
            throw new ArgumentException(
                "The form was made for another document. An appearance and the annotation that "
                + "wears it must belong to the same one.", nameof(form));
        }

        // Closes the content stream and sets its length. Drawing on the form after this throws,
        // which is why it is documented on the two methods above rather than left to be found.
        form.DrawingFinished();

        // The getter adds the form to the reference table if it is not there, so the reference
        // read on the way back is always one that will be written.
        return form.PdfForm;
    }

    /// <summary>
    /// Shows the appearance an annotation that draws itself has just drawn, as its normal one.
    /// </summary>
    /// <remarks>
    /// Only <c>/N</c> is the library's to replace. A rollover (<c>/R</c>) or a down (<c>/D</c>)
    /// appearance is never drawn here, so one is a caller's, and is kept rather than thrown away
    /// by a change of colour - a stale drawing on hover is the caller's to update, a lost one is
    /// not theirs to get back. <c>/AS</c> is left alone while one of those is a set of named
    /// states, because it is then required and which state it names is the caller's to say; with
    /// no set of states left it names nothing, and goes, as <see cref="SetAppearance(XForm)"/>
    /// takes it.
    /// </remarks>
    internal void ShowRedrawnAppearance(XForm form) => ShowRedrawnAppearance(FinishedForm(form).Reference);

    /// <inheritdoc cref="ShowRedrawnAppearance(XForm)"/>
    /// <param name="normal">A reference to the form drawn.</param>
    private protected void ShowRedrawnAppearance(PdfReference normal)
    {
        // A new dictionary rather than the old one changed in place: one read from a file may be an
        // indirect object, and nothing says another annotation does not refer to it as well.
        var appearance = new PdfDictionary(Owner) { Elements = { ["/N"] = normal } };
        var previous = Elements.GetDictionary(Keys.AP);
        var states = false;
        foreach (var key in new[] { "/R", "/D" })
        {
            var item = previous?.Elements[key];
            if (item == null)
                continue;

            appearance.Elements[key] = item;

            // A set of states rather than a single form.
            states |= previous.Elements.GetDictionary(key) is { } entry && !entry.Elements.ContainsKey("/BBox");
        }

        Elements[Keys.AP] = appearance;

        // While a kept set of states is left, /AS is required (ISO 32000-1 Table 168) and which
        // state it names is the caller's choice, not the redraw's; with none left it names nothing.
        if (!states)
            Elements.Remove(Keys.AS);
    }

    private PdfDocument RequireOwner()
    {
        if (Owner == null)
        {
            throw new InvalidOperationException(
                "The annotation does not belong to a document yet. Add it to a page - "
                + "page.Annotations.Add(annotation) - before giving it an appearance.");
        }

        return Owner;
    }

    /// <summary>
    /// Checks a subtype is named at all and gives it the solidus a PDF name carries, for the
    /// annotations that are told their subtype rather than knowing it.
    /// </summary>
    /// <remarks>
    /// A dictionary with no <c>/Subtype</c> is not something a reader can act on: it ignores the
    /// annotation, and the mistake surfaces far away as "the annotation does nothing". Refusing it
    /// here turns that into an exception at the call that made it.
    /// </remarks>
    private protected static string SubtypeName(string subtype)
    {
        if (string.IsNullOrWhiteSpace(subtype))
            throw new ArgumentException("An annotation must name its subtype.", nameof(subtype));

        return PdfName.WithSolidus(subtype);
    }

    /// <summary>
    /// Reads a DeviceRGB colour array - <c>/IC</c>, say - or <paramref name="fallback"/> when the
    /// array is absent or is not three numbers, which is how an empty <c>/IC</c> says "no colour".
    /// </summary>
    /// <remarks>
    /// Rounded rather than truncated, and clamped, through <see cref="XColor.FromUnitRgb"/>. A
    /// component is written as a fraction of 255 to the seven decimal places PdfWriter gives a real,
    /// so 127 goes out as 0.4980392 and comes back as 126.999996 - and truncating that loses a value
    /// the file all but said.
    /// </remarks>
    private protected static XColor ColorFrom(PdfArray colour, XColor fallback)
    {
        if (colour == null || colour.Elements.Count != 3)
            return fallback;

        return XColor.FromUnitRgb(colour.Elements.GetReal(0), colour.Elements.GetReal(1),
            colour.Elements.GetReal(2));
    }

    /// <summary>
    /// Writes a colour as a DeviceRGB array, and <see cref="XColor.Empty"/> as the empty array that
    /// says "no colour" - which is not the same as the entry being absent: it means the same thing,
    /// but says nothing about intent.
    /// </summary>
    /// <remarks>
    /// A direct array with no owner, so that it can be written before the annotation is on a page.
    /// </remarks>
    private protected static PdfArray ColorArray(XColor colour)
        => colour == XColor.Empty ? new PdfArray() : RgbArray(colour);

    /// <summary>
    /// Writes a colour as a DeviceRGB array of three components, whatever it is -
    /// <see cref="XColor.Empty"/> included, which has no special meaning here and goes out as black.
    /// </summary>
    private static PdfArray RgbArray(XColor colour)
    {
        var array = new PdfArray();
        array.Elements.Add(new PdfReal(colour.R / 255.0));
        array.Elements.Add(new PdfReal(colour.G / 255.0));
        array.Elements.Add(new PdfReal(colour.B / 255.0));
        return array;
    }

    /// <summary>
    /// The border width a border style dictionary gives, or 1 - ISO 32000-1 Table 166's default for
    /// <c>/W</c>, and what a reader draws when there is no <c>/BS</c> at all.
    /// </summary>
    private protected static double BorderWidthFrom(PdfDictionary borderStyle)
    {
        if (borderStyle == null || !borderStyle.Elements.ContainsKey("/W"))
            return 1;

        return borderStyle.Elements.GetReal("/W");
    }

    /// <summary>
    /// A border style dictionary for a solid border of the given width - a direct one, so that it
    /// needs no owner and the width can be set before the annotation is on a page.
    /// </summary>
    /// <remarks>
    /// The parameter is named <paramref name="value"/> so that a negative width is refused naming
    /// <c>value</c>: every caller is a <c>BorderWidth</c> setter and that is where the mistake was made.
    /// </remarks>
    private protected static PdfDictionary SolidBorder(double value)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "A border cannot be narrower than nothing.");

        var border = new PdfDictionary();
        border.Elements.SetName("/Type", "/Border");
        border.Elements.SetReal("/W", value);
        border.Elements.SetName("/S", "/S");
        return border;
    }

    /// <summary>
    /// Takes away the appearance an annotation that draws itself had, for when it is asked to draw
    /// nothing - or it goes on showing what it was last asked for rather than what it is asked for
    /// now.
    /// </summary>
    /// <remarks>
    /// <c>/AS</c> goes too: it names one of a set of appearances, and would be left pointing at a
    /// state in an <c>/AP</c> that is no longer there.
    /// </remarks>
    internal void RemoveAppearance()
    {
        WasAskedForNothing = true;
        Elements.Remove(Keys.AP);
        Elements.Remove(Keys.AS);
    }

    /// <summary>
    /// Writes <c>/RD</c> for an appearance drawn inset from <c>/Rect</c> by the same amount on
    /// every side - the difference at the left, top, right and bottom between <c>/Rect</c> and
    /// what is actually drawn, which is what ISO 32000-1 asks that entry to say.
    /// </summary>
    /// <param name="key">
    /// <c>/RD</c>, as the subtype's own keys declare it: the entry belongs to the subtypes that
    /// have one rather than to every annotation.
    /// </param>
    /// <param name="inset">How far in from <c>/Rect</c> the drawing starts.</param>
    private protected void SetRectDifferences(string key, double inset)
    {
        Elements[key] = new PdfArray(Owner,
            new PdfReal(inset), new PdfReal(inset), new PdfReal(inset), new PdfReal(inset));
    }

    /// <summary>
    /// Predefined keys of this dictionary.
    /// </summary>
    public class Keys : KeysBase
    {
        // ReSharper disable InconsistentNaming

        /// <summary>
        /// (Optional) The type of PDF object that this dictionary describes; if present,
        /// must be Annot for an annotation dictionary.
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Optional, FixedValue = "Annot")]
        public const string Type = "/Type";

        /// <summary>
        /// (Required) The type of annotation that this dictionary describes.
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Required)]
        public const string Subtype = "/Subtype";

        /// <summary>
        /// (Required) The annotation rectangle, defining the location of the annotation
        /// on the page in default user space units.
        /// </summary>
        [KeyInfo(KeyType.Rectangle | KeyType.Required)]
        public const string Rect = "/Rect";

        /// <summary>
        /// (Optional) Text to be displayed for the annotation or, if this type of annotation
        /// does not display text, an alternate description of the annotation’s contents
        /// in human-readable form. In either case, this text is useful when
        /// extracting the document’s contents in support of accessibility to users with
        /// disabilities or for other purposes.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string Contents = "/Contents";

        // P

        /// <summary>
        /// (Optional; PDF 1.4) The annotation name, a text string uniquely identifying it
        /// among all the annotations on its page.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string NM = "/NM";

        /// <summary>
        /// (Optional; PDF 1.1) The date and time when the annotation was most recently
        /// modified. The preferred format is a date string, but viewer applications should be
        /// prepared to accept and display a string in any format.
        /// </summary>
        [KeyInfo(KeyType.Date | KeyType.Optional)]
        public const string M = "/M";

        /// <summary>
        /// (Optional; PDF 1.1) A set of flags specifying various characteristics of the annotation.
        /// Default value: 0.
        /// </summary>
        [KeyInfo("1.1", KeyType.Integer | KeyType.Optional)]
        public const string F = "/F";

        /// <summary>
        /// (Optional; PDF 1.2) A border style dictionary specifying the characteristics of
        /// the annotation’s border.
        /// </summary>
        [KeyInfo("1.2", KeyType.Dictionary | KeyType.Optional)]
        public const string BS = "/BS";

        /// <summary>
        /// (Optional; PDF 1.2) An appearance dictionary specifying how the annotation
        /// is presented visually on the page. Individual annotation handlers may ignore
        /// this entry and provide their own appearances.
        /// </summary>
        [KeyInfo("1.2", KeyType.Dictionary | KeyType.Optional)]
        public const string AP = "/AP";

        /// <summary>
        /// (Required if the appearance dictionary AP contains one or more subdictionaries; PDF 1.2)
        /// The annotation’s appearance state, which selects the applicable appearance stream from
        /// an appearance subdictionary.
        /// </summary>
        [KeyInfo("1.2", KeyType.Dictionary | KeyType.Optional)]
        public const string AS = "/AS";

        /// <summary>
        /// (Optional) An array specifying the characteristics of the annotation’s border.
        /// The border is specified as a rounded rectangle.
        /// In PDF 1.0, the array consists of three numbers defining the horizontal corner
        /// radius, vertical corner radius, and border width, all in default user space units.
        /// If the corner radii are 0, the border has square (not rounded) corners; if the border
        /// width is 0, no border is drawn.
        /// In PDF 1.1, the array may have a fourth element, an optional dash array defining a
        /// pattern of dashes and gaps to be used in drawing the border. The dash array is
        /// specified in the same format as in the line dash pattern parameter of the graphics state.
        /// For example, a Border value of [0 0 1 [3 2]] specifies a border 1 unit wide, with
        /// square corners, drawn with 3-unit dashes alternating with 2-unit gaps. Note that no
        /// dash phase is specified; the phase is assumed to be 0.
        /// Note: In PDF 1.2 or later, this entry may be ignored in favor of the BS entry.
        /// </summary>
        [KeyInfo(KeyType.Array | KeyType.Optional)]
        public const string Border = "/Border";

        /// <summary>
        /// (Optional; PDF 1.1) An array of three numbers in the range 0.0 to 1.0, representing
        /// the components of a color in the DeviceRGB color space. This color is used for the
        /// following purposes:
        /// • The background of the annotation’s icon when closed
        /// • The title bar of the annotation’s pop-up window
        /// • The border of a link annotation
        /// </summary>
        [KeyInfo("1.1", KeyType.Array | KeyType.Optional)]
        public const string C = "/C";

        /// <summary>
        /// (Optional; PDF 1.1) An action to be performed when the annotation is activated.
        /// Note: This entry is not permitted in link annotations if a Dest entry is present.
        /// Also note that the A entry in movie annotations has a different meaning.
        /// </summary>
        [KeyInfo("1.1", KeyType.Dictionary | KeyType.Optional)]
        public const string A = "/A";

        // AA
        // StructParent
        // OC

        // ----- Excerpt of entries specific to markup annotations ----------------------------------

        /// <summary>
        /// (Optional; PDF 1.1) The text label to be displayed in the title bar of the annotation’s
        /// pop-up window when open and active. By convention, this entry identifies
        /// the user who added the annotation.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string T = "/T";

        /// <summary>
        /// (Optional; PDF 1.3) An indirect reference to a pop-up annotation for entering or
        /// editing the text associated with this annotation.
        /// </summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Optional)]
        public const string Popup = "/Popup";

        /// <summary>
        /// (Optional; PDF 1.4) The constant opacity value to be used in painting the annotation.
        /// This value applies to all visible elements of the annotation in its closed state
        /// (including its background and border) but not to the popup window that appears when
        /// the annotation is opened.
        /// The specified value is not used if the annotation has an appearance stream; in that
        /// case, the appearance stream must specify any transparency. (However, if the viewer
        /// regenerates the annotation’s appearance stream, it may incorporate the CA value
        /// into the stream’s content.)
        /// The implicit blend mode is Normal.
        /// Default value: 1.0.
        /// </summary>
        [KeyInfo(KeyType.Real | KeyType.Optional)]
        public const string CA = "/CA";

        /// <summary>
        /// (Optional; PDF 1.5) The date and time when the annotation was created.
        /// </summary>
        [KeyInfo("1.5", KeyType.Date | KeyType.Optional)]
        public const string CreationDate = "/CreationDate";

        /// <summary>
        /// (Optional; PDF 1.5) Text representing a short description of the subject being
        /// addressed by the annotation.
        /// </summary>
        [KeyInfo("1.5", KeyType.TextString | KeyType.Optional)]
        public const string Subj = "/Subj";
        // ReSharper restore InconsistentNaming
    }
}
