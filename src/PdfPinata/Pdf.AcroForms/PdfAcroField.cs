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
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Globalization;
using PdfPinata.Drawing;
using PdfPinata.Fonts;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.Internal;
using PdfPinata.Pdf.Signatures;

namespace PdfPinata.Pdf.AcroForms;

/// <summary>
/// Represents the base class for all interactive field dictionaries.
/// </summary>
public abstract class PdfAcroField : PdfDictionary
{
    /// <summary>
    /// Initializes a new instance of PdfAcroField.
    /// </summary>
    internal PdfAcroField(PdfDocument document)
        : base(document)
    { }

    /// <summary>
    /// Initializes a new instance of <see cref="PdfAcroField"/> of the named type.
    /// </summary>
    /// <param name="document">The document the field belongs to.</param>
    /// <param name="fieldType">
    /// The value of <c>/FT</c> - <c>/Btn</c>, <c>/Tx</c>, <c>/Ch</c> or <c>/Sig</c>.
    /// </param>
    /// <remarks>
    /// The type has to be written by the constructor rather than left to the caller, because it
    /// is what tells a reader - and <c>PdfAcroFieldCollection</c> reading the document back - what
    /// kind of field this is. A field carrying none is a <c>PdfGenericField</c> to everybody.
    /// </remarks>
    private protected PdfAcroField(PdfDocument document, string fieldType)
        : base(document)
    {
        Elements.SetName(Keys.FT, fieldType);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PdfAcroField"/> class. Used for type transformation.
    /// </summary>
    protected PdfAcroField(PdfDictionary dict)
        : base(dict)
    { }

    internal override string Role => "form field";

    /// <summary>
    /// Whether a dictionary is a widget annotation and nothing else - a widget of the field its
    /// <c>/Parent</c> names, rather than a field of its own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>/Kids</c> holds both kinds (ISO 32000-1 section 12.7.3.1), and <c>/T</c> is what tells
    /// them apart, as it does in PDFBox, pdf-lib, pypdf and MuPDF: a field has a partial name, and a
    /// widget is the same field drawn somewhere and so has none. <c>/Subtype /Widget</c> alone is
    /// not enough, because a field merged with its only widget carries it too.
    /// </para>
    /// <para>
    /// A dictionary with <c>/Kids</c> of its own is a field whatever it says, since a widget has no
    /// children; and one with no <c>/Parent</c> is a root field - merged with its widget, perhaps,
    /// but a field - because a widget always belongs to one.
    /// </para>
    /// <para>
    /// Any other field key does not count. iText treats <c>/V</c> as marking a field, but a widget
    /// can carry one: files from other software do, and so do check boxes written by earlier
    /// versions of this library, which recorded a box's state on its widgets.
    /// </para>
    /// </remarks>
    internal static bool IsWidgetOnly(PdfDictionary dict)
    {
        var elements = dict.Elements;
        return elements.GetName(PdfAnnotation.Keys.Subtype) == "/Widget"
               && !elements.ContainsKey(Keys.T)
               && !elements.ContainsKey(Keys.Kids)
               && elements.ContainsKey(Keys.Parent);
    }

    /// <summary>
    /// The field a dictionary is, given the class its inherited <c>/FT</c> and <c>/Ff</c> name, or
    /// <see cref="PdfGenericField"/> when they name none.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The dictionary is already an annotation, and so is not a field.
    /// </exception>
    internal static PdfAcroField FromDictionary(PdfDictionary dict)
    {
        if (dict is PdfAcroField field)
            return field;

        // Both entries are inheritable, and a terminal field read from a file often carries
        // neither itself: a group of radio buttons, say, whose parent says /Btn and Radio once
        // for all of them.
        var ft = InheritedFrom(dict, Keys.FT)?.Elements.GetName(Keys.FT) ?? "";
        var flags = InheritedFlags(dict);
        switch (ft)
        {
            case "/Btn":
                if ((flags & PdfAcroFieldFlags.Pushbutton) != 0)
                    return new PdfPushButtonField(dict);

                if ((flags & PdfAcroFieldFlags.Radio) != 0)
                    return new PdfRadioButtonField(dict);

                return new PdfCheckBoxField(dict);

            case "/Tx":
                return new PdfTextField(dict);

            case "/Ch":
                if ((flags & PdfAcroFieldFlags.Combo) != 0)
                    return new PdfComboBoxField(dict);
                return new PdfListBoxField(dict);

            case "/Sig":
                return new PdfSignatureField(dict);

            default:
                return new PdfGenericField(dict);
        }
    }

    /// <summary>
    /// The annotation this field is drawn as when the field and its only widget are one
    /// dictionary: a view of this field, made once, which <c>page.Annotations</c> hands out for
    /// the dictionary as well.
    /// </summary>
    /// <remarks>
    /// The view takes the field's reference when it is made, and a field can be viewed before it
    /// is added to a form and so before it has one. The reference is brought up to date on each
    /// read, or the view would go on answering null and look like a widget of its own.
    /// </remarks>
    internal PdfWidgetAnnotation WidgetView
    {
        get
        {
            var view = _widgetView ??= PdfWidgetAnnotation.ViewOf(this);
            view.Reference = Reference;
            return view;
        }
    }

    private PdfWidgetAnnotation _widgetView;

    /// <summary>
    /// Whether this field is its own widget annotation - merged with it into one dictionary, as
    /// ISO 32000-1 section 12.7.3.1 allows for a field with exactly one widget.
    /// </summary>
    internal bool IsOwnWidget => Elements.GetName(PdfAnnotation.Keys.Subtype) == "/Widget";

    /// <summary>
    /// Gets the widget annotations this field is drawn as: the widgets under its <c>/Kids</c>, or,
    /// for a field merged with its only widget, that widget - a view of this field's own
    /// dictionary, and the same object <c>page.Annotations</c> gives for it.
    /// </summary>
    /// <remarks>
    /// A snapshot, taken when read. <see cref="AddWidget"/> is what adds one. A field that holds
    /// other fields rather than widgets has none; its widgets are theirs.
    /// </remarks>
    public IReadOnlyList<PdfWidgetAnnotation> Widgets
    {
        get
        {
            if (IsOwnWidget)
                return [WidgetView];

            var widgets = new List<PdfWidgetAnnotation>();
            foreach (var kid in KidDictionaries())
            {
                if (IsWidgetOnly(kid))
                    widgets.Add((PdfWidgetAnnotation)PdfAnnotation.FromDictionary(kid));
            }
            return widgets;
        }
    }

    /// <summary>
    /// Gets whether this is a terminal field - one with no fields nested under it, and so the one
    /// that holds a value and is drawn.
    /// </summary>
    public bool IsTerminal => !HasKids || Fields.Count == 0;

    /// <summary>
    /// This field and every field nested under it, outermost first.
    /// </summary>
    /// <remarks>
    /// Walked with a stack of its own rather than by recursion, so a chain of <c>/Kids</c> as deep
    /// as a file can make it does not overflow the thread's. Guarded against a chain that comes
    /// back on itself, which is malformed but can be read from a file: a field already seen is not
    /// walked into again.
    /// </remarks>
    internal List<PdfAcroField> SelfAndDescendants()
    {
        var found = new List<PdfAcroField>();
        var seen = new HashSet<PdfAcroField>();
        var pending = new Stack<PdfAcroField>();
        pending.Push(this);
        while (pending.Count > 0)
        {
            var field = pending.Pop();
            if (!seen.Add(field))
                continue;

            found.Add(field);
            if (!field.HasKids)
                continue;

            // Pushed last to first, so that the first kid is the next one walked.
            var kids = new List<PdfAcroField>(field.Fields);
            for (var idx = kids.Count - 1; idx >= 0; idx--)
                pending.Push(kids[idx]);
        }
        return found;
    }

    /// <summary>
    /// Whether this is a signature field that holds a signature - one with a <c>/V</c>, its own or
    /// inherited.
    /// </summary>
    internal virtual bool IsSigned => false;

    /// <summary>
    /// The dictionaries under <c>/Kids</c>, whatever each of them is, without making a collection
    /// of them.
    /// </summary>
    private IEnumerable<PdfDictionary> KidDictionaries()
    {
        var item = PdfReference.Dereference(Elements[Keys.Kids]);
        if (item is not PdfArray kids)
            yield break;

        for (var idx = 0; idx < kids.Elements.Count; idx++)
        {
            if (kids.Elements.GetDictionary(idx) is { } kid)
                yield return kid;
        }
    }

    /// <summary>
    /// Gets or sets the partial name of this field - <c>/T</c> - which is what
    /// <see cref="PdfAcroFieldCollection.this[string]"/> looks a field up by, and what the dotted
    /// path of a nested field is assembled from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A root field with no name cannot be found, filled or submitted, so a form authored without
    /// one is a form that silently does nothing. An empty name is not refused, though, because a
    /// field that is one widget of a parent legitimately has none.
    /// </para>
    /// <para>
    /// A period <em>is</em> refused. ISO 32000-1 section 12.7.3.2 says a partial name shall not
    /// contain one, because a period is what joins two partial names into the path a field is
    /// known by - so <c>Name = "name.full"</c> reads like the obvious thing to write and produces
    /// a field that <c>Fields["name.full"]</c> cannot find, having split the name at the period
    /// and gone looking for a field called <c>name</c> with a child called <c>full</c>. Nest the
    /// fields instead, which is what the path means.
    /// </para>
    /// </remarks>
    public string Name
    {
        get
        {
            var name = Elements.GetString(Keys.T);
            return name;
        }
        set
        {
            if (value != null && value.Contains('.'))
            {
                throw new ArgumentException(
                    "A field's partial name cannot contain a period: '" + value + "'. A period "
                    + "joins the partial names of nested fields into the path the innermost one "
                    + "is known by, so a name with one in it cannot be looked up.", nameof(value));
            }

            Elements.SetString(Keys.T, value);
        }
    }

    /// <summary>
    /// Gets or sets the alternate field name - <c>/TU</c> - which a reader shows in place of
    /// <see cref="Name"/> wherever the field has to be identified to a person, and which every
    /// reader in practice shows as the field's tooltip.
    /// </summary>
    public string ToolTip
    {
        get => Elements.GetString(Keys.TU);
        set => Elements.SetString(Keys.TU, value);
    }

    /// <summary>
    /// Gets or sets this field's own default appearance string - <c>/DA</c>, which overrides the
    /// one <see cref="PdfAcroForm.DefaultAppearance"/> sets for the whole form.
    /// </summary>
    /// <remarks>
    /// Worth setting per field even when the form has one, for the reason
    /// <see cref="PdfAcroForm.DefaultAppearance"/> gives: a size of zero means auto-size, and what
    /// a reader makes of that differs from reader to reader.
    /// </remarks>
    public string DefaultAppearance
    {
        get => Elements.GetString(Keys.DA);
        set
        {
            Elements.SetString(Keys.DA, value);
            OnDefaultAppearanceChanged();
        }
    }

    /// <summary>
    /// Called when <see cref="DefaultAppearance"/> is set, for a field that draws its own
    /// appearance from it.
    /// </summary>
    internal virtual void OnDefaultAppearanceChanged()
    { }

    /// <summary>
    /// Gets or sets the colour each of the field's widgets is filled with. Setting it writes the
    /// widgets' <c>/MK /BG</c>; <see cref="XColor.Empty"/>, the default, writes none and removes
    /// one set before.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>/MK</c>, the appearance characteristics, is what a viewer builds a field from when it
    /// does not show the appearance stream: pdf.js lays its own input over every text and choice
    /// field and styles it from <c>/MK</c>, Acrobat does while a field has the focus, and a viewer
    /// honouring <c>/NeedAppearances</c> rebuilds every appearance from it. Colours drawn only into
    /// the appearance stream disappeared in all three (issue #153). A field that draws its own
    /// appearance - a text field, a combo box, a list box - draws this colour too.
    /// </para>
    /// <para>
    /// A widget added later is given it as well. The property answers what was set here, not what
    /// a field read from a file carries.
    /// </para>
    /// </remarks>
    public XColor BackColor
    {
        get => _backColor;
        set
        {
            _backColor = value;
            foreach (var widget in Widgets)
                SetCharacteristicColor(widget, "/BG", value);
            OnAppearanceCharacteristicsChanged();
        }
    }

    private XColor _backColor = XColor.Empty;

    /// <summary>
    /// Gets or sets the colour of the one-point border around each of the field's widgets.
    /// Setting it writes the widgets' <c>/MK /BC</c> and a solid one-point <c>/BS</c>;
    /// <see cref="XColor.Empty"/>, the default, writes none and removes a <c>/BC</c> set before.
    /// </summary>
    /// <remarks>See <see cref="BackColor"/> for why this is written to <c>/MK</c>.</remarks>
    public XColor BorderColor
    {
        get => _borderColor;
        set
        {
            _borderColor = value;
            foreach (var widget in Widgets)
                SetBorder(widget, value);
            OnAppearanceCharacteristicsChanged();
        }
    }

    private XColor _borderColor = XColor.Empty;

    /// <summary>
    /// The colour a widget is filled with: <see cref="BackColor"/> when one is set, and otherwise
    /// the one the widget's <c>/MK /BG</c> names - which is all a field read from a file has.
    /// </summary>
    private protected XColor BackColorOf(PdfDictionary widget) =>
        _backColor.IsEmpty ? CharacteristicColor(widget, "/BG") : _backColor;

    /// <summary>
    /// The colour of a widget's border: <see cref="BorderColor"/> when one is set, and otherwise
    /// the one the widget's <c>/MK /BC</c> names.
    /// </summary>
    private protected XColor BorderColorOf(PdfDictionary widget) =>
        _borderColor.IsEmpty ? CharacteristicColor(widget, "/BC") : _borderColor;

    /// <summary>
    /// The colour an entry of a widget's <c>/MK</c> names - one component for grey, three for RGB
    /// and four for CMYK, as ISO 32000-1 Table 189 has them - or empty when it names none.
    /// </summary>
    private static XColor CharacteristicColor(PdfDictionary widget, string key)
    {
        var components = widget.Elements.GetDictionary(PdfWidgetAnnotation.Keys.MK)?.Elements.GetArray(key);
        if (components == null)
            return XColor.Empty;

        double At(int index) => Math.Clamp(components.Elements.GetReal(index), 0, 1);

        return components.Elements.Count switch
        {
            1 => XColor.FromGrayScale(At(0)),
            3 => XColor.FromArgb((int)Math.Round(At(0) * 255), (int)Math.Round(At(1) * 255), (int)Math.Round(At(2) * 255)),
            4 => XColor.FromCmyk(At(0), At(1), At(2), At(3)),
            _ => XColor.Empty
        };
    }

    /// <summary>
    /// Draws the field's appearance again, from what it would show now.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A field that draws its own appearance - a text field, a combo box, a list box - redraws
    /// itself whenever one of its own properties changes, and at no other time: not on save, and
    /// not when something it reads but does not own changes - an ancestor's <c>/V</c> that it
    /// inherits, say, or the form's <c>/DA</c>. A field read from a file keeps the appearance it
    /// came with until one of those two things happens. Issue #340.
    /// </para>
    /// <para>
    /// Asked for, a redraw is held to what setting the value is held to, and one that cannot
    /// happen says so. A setter that redraws as a side effect does not: with no font to draw in
    /// it leaves the value it has written for a reader to draw, rather than throw after changing
    /// the field. A field with no widget has nowhere to be drawn, and is left as it is.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The field does not draw its own appearance; it is read only, or its document was not
    /// opened to be changed; it belongs to no document; or no <see cref="PdfTextField.Font"/> or
    /// <see cref="PdfChoiceField.Font"/> is set and no <see cref="GlobalFontSettings.FontResolver"/>
    /// is registered to give one.
    /// </exception>
    public void RedrawAppearance()
    {
        EnsureCanBeFilled();

        if (WhyAppearanceCannotBeDrawn() is { } reason)
            throw new InvalidOperationException(reason);

        RenderOwnAppearance();
    }

    /// <summary>
    /// Why this field cannot be redrawn as part of flattening the form, or null when it can be or
    /// when it draws no appearance of its own and so has nothing to redraw. A field with no widget
    /// has nowhere to be drawn and is passed over.
    /// </summary>
    /// <remarks>
    /// Not <see cref="EnsureCanBeFilled"/>: that asks whether the field may be <em>filled</em>, and
    /// refuses a read-only one. Flattening a form does not change a value, and a read-only field is
    /// the commonest thing to want flattened. The open mode is asked by the flatten itself.
    /// </remarks>
    internal string WhyCannotBeRedrawnForFlattening() => RedrawsForFlattening ? WhyAppearanceCannotBeDrawn() : null;

    /// <summary>
    /// Draws the appearance of a text field, combo box or list box again for flattening, having
    /// been told by <see cref="WhyCannotBeRedrawnForFlattening"/> that it can. Any other field is
    /// left as it is.
    /// </summary>
    internal void RedrawForFlattening()
    {
        if (RedrawsForFlattening)
            RenderOwnAppearance();
    }

    /// <summary>
    /// Whether flattening with a redraw draws this field again: it is one of the kinds that draw
    /// their own appearance, and it has a widget to draw it on.
    /// </summary>
    private bool RedrawsForFlattening => DrawsOwnAppearance && Widgets.Count > 0;

    /// <summary>
    /// Whether this kind of field draws its own appearance - a text field, a combo box or a list
    /// box, each of which overrides <see cref="RenderOwnAppearance"/> and answers true.
    /// </summary>
    private protected virtual bool DrawsOwnAppearance => false;

    /// <summary>
    /// Why the field's appearance cannot be drawn now, or null when it can. A field that draws
    /// its own appearance overrides this, asks it before every drawing and passes over the
    /// drawing quietly when it answers; <see cref="RedrawAppearance"/> throws it. Any other
    /// field answers that it draws none.
    /// </summary>
    private protected virtual string WhyAppearanceCannotBeDrawn() =>
        $"A {GetType().Name} does not draw its own appearance, so there is nothing to redraw: " +
        "only a text field, a combo box and a list box do.";

    /// <summary>
    /// Says why a field of variable text cannot be drawn, given the font set on it, or null.
    /// </summary>
    private protected string WhyVariableTextCannotBeDrawn(XFont fontSetOnField)
    {
        if (Owner == null)
            return "The field belongs to no document, and its appearance is drawn into one.";

        if (fontSetOnField == null && !GlobalFontSettings.IsFontResolverSet)
        {
            return "The field has no Font set and no GlobalFontSettings.FontResolver is registered to give " +
                   "one, so there is nothing to draw its text in. Set the field's Font, or register a resolver.";
        }

        return null;
    }

    /// <summary>
    /// Draws the field's appearance onto each of its widgets, once
    /// <see cref="WhyAppearanceCannotBeDrawn"/> has said it can be.
    /// </summary>
    private protected virtual void RenderOwnAppearance()
    { }

    /// <summary>
    /// The field's default appearance string: its own <c>/DA</c>, an ancestor's, or the form's.
    /// </summary>
    private protected string EffectiveDefaultAppearance()
    {
        var owner = InheritedFrom(this, PdfAcroField.Keys.DA);
        if (owner != null)
            return owner.Elements.GetString(PdfAcroField.Keys.DA);

        return Owner?.AcroForm?.DefaultAppearance ?? "";
    }

    /// <summary>
    /// The font a field of variable text draws in when none is set: the family <c>/DA</c> names
    /// through the form's <c>/DR</c>, where the resolver has it, and the resolver's default font
    /// where it has not - at the size <c>/DA</c> names, or 10 points when it names none or asks
    /// for auto-sizing.
    /// </summary>
    /// <remarks>
    /// Asked for only by a drawing, or by a caller reading <c>Font</c>: reading a field resolves
    /// no font face, and nothing here runs until then. A name the resolver does not know, or a
    /// <c>/DA</c> that names no font the form has, is the resolver's default as it always was -
    /// drawing never fails for a name (issue #353). See <see cref="DefaultAppearanceFont"/> for how
    /// a name becomes a family.
    /// </remarks>
    private protected XFont FontFromDefaultAppearance()
    {
        var named = FontSizeFromDefaultAppearance();
        var size = named > 0 ? named.Value : 10;

        var asked = DefaultAppearanceFont.Read(EffectiveDefaultAppearance(), Owner?.AcroForm);
        if (asked != null)
        {
            // Asked through FontFactory, as XFont asks, rather than of the resolver directly: it
            // takes the lock a resolver may rely on, and what it is told is cached for the XFont
            // made next, which would otherwise ask the resolver a second time.
            var options = new FontResolvingOptions(asked.Style);

            foreach (var family in asked.Families)
            {
                if (FontFactory.ResolveTypeface(family, options, null) != null)
                    return new XFont(family, size, asked.Style);
            }
        }

        return new XFont(GlobalFontSettings.FontResolver.DefaultFontName, size);
    }

    /// <summary>
    /// The font size <c>/DA</c> names, or null when it names none.
    /// </summary>
    private double? FontSizeFromDefaultAppearance()
    {
        // The last Tf is the one in force when the text is shown, and the one the font is read from.
        Match last = null;
        foreach (Match match in FontSize.Matches(EffectiveDefaultAppearance()))
            last = match;

        if (last != null
            && double.TryParse(last.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var named))
        {
            return named;
        }

        return null;
    }

    /// <summary>
    /// Whether <c>/DA</c> asks for the text to be sized to the box, by naming a size of zero
    /// (ISO 32000-1 12.7.3.3). Only a field with no <c>Font</c> of its own takes the size from
    /// <c>/DA</c> at all, so a drawing asks this only of such a field.
    /// </summary>
    private protected bool DefaultAppearanceAutoSizes => FontSizeFromDefaultAppearance() == 0;

    /// <summary>
    /// <paramref name="font"/> at another size.
    /// </summary>
    /// <remarks>
    /// Asked for by the family name <paramref name="font"/> was asked for by, not by
    /// <see cref="XFont.Name"/>: that is the family the resolved face calls itself, and a resolver
    /// serving an alias - "Arial" from a file of Liberation Sans - need not know it by that name.
    /// A family chosen from <c>/DA</c> (issue #353) is such a name more often than not.
    /// </remarks>
    private protected static XFont Resized(XFont font, double size) =>
        new(font.FamilyName, size, font.Style, font.PdfOptions);

    /// <summary>
    /// The size an auto-sized single line is drawn at: as large as <paramref name="space"/> is
    /// tall, a line being the font's own line spacing, and then smaller if that is what it takes
    /// for <paramref name="text"/> to fit across it.
    /// </summary>
    private protected static double OneLineAutoSize(XGraphics gfx, XFont font, string text, XSize space)
    {
        var size = space.Height / (font.GetHeight() / font.Size);

        // Width is proportional to size, so one measurement says what size fills the width.
        // Measured as DrawString draws it: MeasureString splits at a line feed and answers the
        // widest line, where DrawString drops the line feed and draws one line of the lot.
        var width = gfx.MeasureString(TextNormalization.NormalizeLine(text), font).Width / font.Size;
        if (width > 0)
            size = Math.Min(size, space.Width / width);

        return Math.Max(size, MinimumAutoSize);
    }

    /// <summary>
    /// The size auto-sized text of several lines is drawn at: 12 points, or less, a step at a time,
    /// until <paramref name="fits"/> says the text fits at it - but never less than
    /// <see cref="MinimumAutoSize"/>.
    /// </summary>
    /// <remarks>
    /// Stepped rather than solved for, because wrapping makes the height of the text jump as the
    /// size goes down rather than shrink in proportion to it.
    /// </remarks>
    private protected static double MultiLineAutoSize(Func<double, bool> fits)
    {
        const double Largest = 12;
        const double Step = 0.5;

        for (var size = Largest; size > MinimumAutoSize; size -= Step)
        {
            if (fits(size))
                return size;
        }

        return MinimumAutoSize;
    }

    /// <summary>
    /// The smallest size auto-sizing draws at. Text that does not fit at this size is clipped
    /// rather than shrunk further, past the point of being read.
    /// </summary>
    private protected const double MinimumAutoSize = 4;

    /// <summary>
    /// The colour <c>/DA</c> names for the text - its last <c>g</c>, <c>rg</c> or <c>k</c> - or
    /// black when it names none.
    /// </summary>
    private protected XColor ColorFromDefaultAppearance()
    {
        var appearance = EffectiveDefaultAppearance();

        double Number(Group group) => Math.Clamp(double.Parse(group.Value, CultureInfo.InvariantCulture), 0, 1);

        // The last colour operator wins, as it would in the content stream the string is for.
        Match last = null;
        foreach (Match match in ColorOperator.Matches(appearance))
            last = match;

        if (last == null)
            return XColors.Black;

        // The pattern takes one to four numbers before any of the three operators, so an operator
        // is only believed with the count it takes: /DA is read from files, and "1 rg" parsed as
        // three numbers made every setter that redraws the field throw.
        var three = last.Groups["b"].Success && last.Groups["c"].Success;
        var four = three && last.Groups["d"].Success;
        return last.Groups["op"].Value switch
        {
            "g" when !three => XColor.FromGrayScale(Number(last.Groups["a"])),
            "rg" when three && !four => XColor.FromArgb((int)Math.Round(Number(last.Groups["a"]) * 255),
                (int)Math.Round(Number(last.Groups["b"]) * 255), (int)Math.Round(Number(last.Groups["c"]) * 255)),
            "k" when four => XColor.FromCmyk(Number(last.Groups["a"]), Number(last.Groups["b"]),
                Number(last.Groups["c"]), Number(last.Groups["d"])),
            _ => XColors.Black
        };
    }

    // A number is matched one way only and never given back, and a match never starts inside one.
    // /DA is read from files, and the old [0-9]*\.?[0-9]+ could split a run of digits between its
    // two quantifiers n ways from every one of n starting points: five thousand digits took a
    // minute and a half to fail to match. The timeout is the backstop, not the fix.
    // A number as ISO 32000-1 7.3.3 writes it: a sign if it likes, and "12." and ".5" as well as
    // "12.5". DefaultAppearanceFont reads the Tf operator with the same two, so that the size and
    // the font it selects are found in the same places.
    internal const string Number = @"(?>[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+))";

    internal const string NumberStart = @"(?<![0-9.])";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private static readonly Regex FontSize = new(
        $@"({NumberStart}{Number})\s+Tf\b", RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex ColorOperator = new(
        $@"(?<a>{NumberStart}{Number})\s+(?:(?<b>{Number})\s+(?<c>{Number})\s+(?:(?<d>{Number})\s+)?)?(?<op>rg|g|k)\b",
        RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>
    /// Called when <see cref="BackColor"/> or <see cref="BorderColor"/> is set, for a field that
    /// draws its own appearance from them.
    /// </summary>
    internal virtual void OnAppearanceCharacteristicsChanged()
    { }

    /// <summary>
    /// Gives a widget the appearance characteristics set on the field - called for a widget that
    /// has just been added. Only what was set is written, so a widget keeps the rest of the
    /// <c>/MK</c> it had.
    /// </summary>
    private protected virtual void WriteAppearanceCharacteristics(PdfDictionary widget)
    {
        if (!_backColor.IsEmpty)
            SetCharacteristicColor(widget, "/BG", _backColor);
        if (!_borderColor.IsEmpty)
            SetBorder(widget, _borderColor);
    }

    private static void SetBorder(PdfDictionary widget, XColor color)
    {
        SetCharacteristicColor(widget, "/BC", color);
        if (color.IsEmpty)
            return;

        // The appearance draws a solid border one point wide, and a viewer building its own takes
        // the width and style from /BS; without it the width is left to the viewer.
        var style = new PdfDictionary(widget.Owner);
        style.Elements.SetInteger("/W", 1);
        style.Elements.SetName("/S", "/S");
        widget.Elements["/BS"] = style;
    }

    /// <summary>
    /// Writes one colour entry of a widget's <c>/MK</c>, or removes it for an empty colour - and
    /// the <c>/MK</c> with it when nothing else is left in it.
    /// </summary>
    private protected static void SetCharacteristicColor(PdfDictionary widget, string key, XColor color)
    {
        var characteristics = widget.Elements.GetDictionary(PdfWidgetAnnotation.Keys.MK);
        if (color.IsEmpty)
        {
            if (characteristics == null)
                return;

            characteristics.Elements.Remove(key);
            if (characteristics.Elements.Count == 0)
                widget.Elements.Remove(PdfWidgetAnnotation.Keys.MK);
            return;
        }

        characteristics ??= Characteristics(widget);
        characteristics.Elements[key] = ColorArray(widget.Owner, color);
    }

    /// <summary>
    /// A widget's <c>/MK</c>, made - as a direct dictionary - when it has none.
    /// </summary>
    private protected static PdfDictionary Characteristics(PdfDictionary widget)
    {
        if (widget.Elements.GetDictionary(PdfWidgetAnnotation.Keys.MK) is { } characteristics)
            return characteristics;

        characteristics = new PdfDictionary(widget.Owner);
        widget.Elements[PdfWidgetAnnotation.Keys.MK] = characteristics;
        return characteristics;
    }

    /// <summary>
    /// A colour as ISO 32000-1 Table 189 writes one: one component for grey, three for RGB and
    /// four for CMYK.
    /// </summary>
    private static PdfArray ColorArray(PdfDocument document, XColor color)
    {
        double[] components = color.ColorSpace switch
        {
            XColorSpace.GrayScale => [color.GS],
            XColorSpace.Cmyk => [color.C, color.M, color.Y, color.K],
            _ => [color.R / 255.0, color.G / 255.0, color.B / 255.0]
        };

        var array = new PdfArray(document);
        foreach (var component in components)
            array.Elements.Add(new PdfReal(Math.Round(component, 4)));
        return array;
    }

    /// <summary>
    /// Makes a drawing the normal appearance of a widget of a field of variable text - a text
    /// field or a choice field - replacing any it had.
    /// </summary>
    /// <remarks>
    /// The drawing brackets its text, and only its text, as <c>/Tx BMC … EMC</c>, through
    /// <see cref="XGraphics.BeginVariableText"/>. This used to wrap the whole stream - background
    /// and border too - and a viewer that edits the field replaces what is inside the bracket, so
    /// the box went with the first edit (issue #155).
    /// </remarks>
    internal static void SetVariableTextAppearance(PdfDictionary widget, XForm form)
    {
        form.DrawingFinished();
        var xobject = form.PdfForm;
        xobject.Elements.Add("/FormType", new PdfLiteral("1"));

        if (widget.Elements[PdfAnnotation.Keys.AP] is not PdfDictionary appearances)
        {
            appearances = new PdfDictionary(widget.Owner);
            widget.Elements[PdfAnnotation.Keys.AP] = appearances;
        }
        appearances.Elements["/N"] = xobject.Reference;

    }

    /// <summary>
    /// Whether the box around a widget, in the colours of its <c>/MK</c>, is all there is to show of
    /// this field. False for a kind of field whose drawing is not this library's.
    /// </summary>
    internal virtual bool ShowsOnlyItsBox(PdfDictionary widget) => false;

    /// <summary>The colours of the box around a widget.</summary>
    internal (XColor Back, XColor Border) BoxOf(PdfDictionary widget) => (BackColorOf(widget), BorderColorOf(widget));

    /// <summary>
    /// Draws the box around a widget and nothing in it, for a field that
    /// <see cref="ShowsOnlyItsBox"/>.
    /// </summary>
    internal void DrawEmpty(XGraphics gfx, PdfDictionary widget, XSize size)
    {
        DrawBox(gfx, widget, size);

        // The bracket tells a viewer that edits the field where its text goes.
        if (DrawsOwnAppearance)
            gfx.BeginVariableText().Dispose();
    }

    /// <summary>
    /// Fills a widget and draws its border, in the colours of <see cref="BoxOf"/>.
    /// </summary>
    private protected void DrawBox(XGraphics gfx, PdfDictionary widget, XSize size)
    {
        var (back, border) = BoxOf(widget);
        if (!back.IsEmpty)
            gfx.DrawRectangle(new XSolidBrush(back), new XRect(size));

        // Inside the rectangle rather than centred on its edge, so that the outer half of the
        // stroke is not clipped by the annotation's own bounds.
        if (!border.IsEmpty)
            gfx.DrawRectangle(new XPen(border, 1), new XRect(0.5, 0.5, size.Width - 1, size.Height - 1));
    }

    /// <summary>
    /// Takes away a widget's appearance, for a field of variable text that is asked to draw
    /// nothing, or cannot draw at all - its <c>/AP</c>, and the <c>/AS</c> that would be left
    /// naming a state in an appearance dictionary that is no longer there.
    /// </summary>
    /// <remarks>
    /// The same rule the annotations that draw themselves follow, through
    /// <see cref="PdfAnnotation"/>'s own <c>RemoveAppearance</c>: an appearance left in place
    /// goes on showing what the widget was last asked for rather than what it is asked for now.
    /// </remarks>
    internal static void RemoveVariableTextAppearance(PdfDictionary widget)
    {
        // A field merged with its widget comes as itself. Its view keeps the record that the
        // appearance was taken away, for a save that has to put one back.
        var annotation = widget as PdfAnnotation ?? ((PdfAcroField)widget).WidgetView;
        annotation.RemoveAppearance();
    }

    /// <summary>
    /// A widget's <c>/Rect</c> with its corners put in order, lower left first.
    /// </summary>
    /// <remarks>
    /// ISO 32000-1 7.9.5 lets a rectangle name any two opposite corners, and
    /// <see cref="PdfRectangle"/> keeps them as written, so a box read from a file as
    /// <c>[200 700 50 680]</c> has a negative width. Taken as it is, that box was too small to
    /// draw in, and its appearance was taken away.
    /// </remarks>
    internal static PdfRectangle WidgetRectangle(PdfDictionary widget)
    {
        var rect = widget.Elements.GetRectangle(PdfAnnotation.Keys.Rect);
        return new PdfRectangle(new XRect(new XPoint(rect.X1, rect.Y1), new XPoint(rect.X2, rect.Y2)));
    }

    /// <summary>
    /// Gets or sets the field flags of this instance.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Writing them is what a form being authored needs, and what nothing outside this assembly
    /// could do: the flags could be read through this property and set only through
    /// <c>Elements.SetInteger("/Ff", …)</c>, which loses the enumeration.
    /// </para>
    /// <para>
    /// The bits that say what <em>kind</em> of field this is are not the caller's to assign, and
    /// are put back on the way through - see <see cref="KindMask"/>. Assigning them away would
    /// otherwise change the field's type behind the caller's back:
    /// <c>new PdfComboBoxField(document) { Flags = PdfAcroFieldFlags.Required }</c> reads like a
    /// combo box that has to be filled in, and without this would write a <c>/Ch</c> with no
    /// <c>Combo</c> bit - which is a list box, and is what reopening the file would give back.
    /// </para>
    /// <para>
    /// <c>/Ff</c> is inheritable (ISO 32000-1 Table 220), so reading answers the field's own entry
    /// when it has one and otherwise the nearest ancestor's, found up <c>/Parent</c>. A form read
    /// from a file routinely sets the flags once on a parent and leaves its children without, and
    /// reading the field's own entry alone answered zero for every one of them. Writing always
    /// writes this field's own entry, which from then on replaces whatever it inherited.
    /// </para>
    /// </remarks>
    public PdfAcroFieldFlags Flags
    {
        get => InheritedFlags(this);
        set => Elements.SetInteger(Keys.Ff, (int)((value & ~KindMask) | KindFlags));
    }

    /// <summary>
    /// The bits of <c>/Ff</c> that say what kind of field this is rather than how it behaves, and
    /// which <see cref="Flags"/> therefore keeps rather than letting a caller assign over. Zero
    /// for a field whose kind <c>/FT</c> settles on its own, which is every field but a button
    /// and a choice.
    /// </summary>
    private protected virtual PdfAcroFieldFlags KindMask => 0;

    /// <summary>
    /// What those bits are for this kind of field. Zero is an answer rather than an absence: a
    /// check box is the <c>/Btn</c> that says neither <c>Pushbutton</c> nor <c>Radio</c>, and a
    /// list box the <c>/Ch</c> that does not say <c>Combo</c>.
    /// </summary>
    private protected virtual PdfAcroFieldFlags KindFlags => 0;

    internal PdfAcroFieldFlags SetFlags
    {
        // Read the way Flags reads, so that setting one bit on a field that inherits the rest
        // writes the rest too - its own /Ff replaces the inherited one rather than adding to it.
        get => InheritedFlags(this);
        set => Elements.SetInteger(Keys.Ff, (int)value);
    }

    /// <summary>
    /// Sets or clears one flag, leaving the others as they are in effect.
    /// </summary>
    internal void SetFlag(PdfAcroFieldFlags flag, bool on)
        => SetFlags = on ? SetFlags | flag : SetFlags & ~flag;

    /// <summary>
    /// Whether one flag is set in effect, inherited or not - what <see cref="SetFlag"/> sets.
    /// </summary>
    internal bool HasFlag(PdfAcroFieldFlags flag) => (Flags & flag) != 0;

    /// <summary>
    /// The field flags a field dictionary has in effect: its own <c>/Ff</c>, or the nearest
    /// ancestor's when it has none.
    /// </summary>
    private static PdfAcroFieldFlags InheritedFlags(PdfDictionary field)
        => (PdfAcroFieldFlags)(InheritedFrom(field, Keys.Ff)?.Elements.GetInteger(Keys.Ff) ?? 0);

    /// <summary>
    /// The dictionary this field's value is read from: the field itself when it has a <c>/V</c>
    /// of its own or none of its ancestors has one either, or else the nearest ancestor that
    /// does, <c>/V</c> being inheritable (ISO 32000-1 Table 220). A value is always written on
    /// the field itself, never through this.
    /// </summary>
    private protected PdfDictionary ValueOwner => InheritedFrom(this, Keys.V) ?? this;

    /// <summary>
    /// The nearest of a field dictionary and its ancestors, walking up <c>/Parent</c>, that
    /// carries an entry for an inheritable key; or null when none does.
    /// </summary>
    /// <remarks>
    /// A <c>/Parent</c> chain that comes back on itself is malformed but possible in a file read
    /// from disk, and is treated as ending where it first repeats rather than walked for ever.
    /// </remarks>
    private protected static PdfDictionary InheritedFrom(PdfDictionary field, string key)
    {
        HashSet<PdfDictionary> visited = null;
        for (var dict = field; dict != null; dict = dict.Elements.GetDictionary(Keys.Parent))
        {
            if (dict.Elements.ContainsKey(key))
                return dict;

            visited ??= [];
            if (!visited.Add(dict))
                return null;
        }
        return null;
    }

    /// <summary>
    /// Puts this field on a page, as the widget annotation a reader draws and a person clicks.
    /// </summary>
    /// <param name="page">The page the field appears on.</param>
    /// <param name="rectangle">
    /// Where on the page, in default user space - the space measured up from the bottom left, not
    /// the top-left world space <c>XGraphics</c> draws in. <c>gfx.Transformer.WorldToDefaultPage</c>
    /// converts.
    /// </param>
    /// <returns>
    /// The widget, so that a caller can give it the appearance streams a check box or a radio
    /// button needs one of per state.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The field has not been added to a form yet, so there is nothing for the widget to point at.
    /// </exception>
    /// <remarks>
    /// <para>
    /// Always a separate annotation under <c>/Kids</c>, never the field dictionary doing double
    /// duty. ISO 32000-1 section 12.7.3.1 allows the two to be merged whenever a field has exactly
    /// one widget, and this deliberately does not: a caller who may add a second widget later would
    /// otherwise have to know that the first one changes shape when they do.
    /// </para>
    /// <para>
    /// A field read from a file may be merged with its one widget, and a second widget cannot be
    /// added beside it: a field that is also an annotation and has widget kids is not valid PDF.
    /// So the first widget is separated out first, as iText's <c>separateWidgetAndField</c> does -
    /// the annotation's entries move into a dictionary of their own under <c>/Kids</c>, which takes
    /// the field's place in the page's <c>/Annots</c>. The widget object a caller already held,
    /// from <see cref="Widgets"/> or <c>page.Annotations</c>, is that separated widget from then on.
    /// </para>
    /// <para>
    /// The widget is marked as printing. A form field that is not is one that vanishes when the
    /// page is put on paper, which is almost never what an author means and is invisible until
    /// somebody prints.
    /// </para>
    /// </remarks>
    public PdfWidgetAnnotation AddWidget(PdfPage page, PdfRectangle rectangle)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (Reference == null)
        {
            throw new InvalidOperationException(
                "The field does not belong to a form yet. Add it - form.Fields.Add(field) - "
                + "before putting it on a page, or the widget has no parent to point at.");
        }

        if (IsOwnWidget)
        {
            // Asked here as well as by Annotations.Add, because separating the widget changes the
            // document before that is reached.
            Owner.EnsureCanModify("adding an annotation", PdfChangeKind.Annotations);
            SeparateOwnWidget();
        }

        var widget = new PdfWidgetAnnotation(Owner);
        page.Annotations.Add(widget);

        widget.Rectangle = rectangle;
        widget.Flags = PdfAnnotationFlags.Print;

        // /P, the page the widget is drawn on. Named through this class's own Keys because
        // PdfAnnotation.Keys leaves the entry out - it is listed there as a comment and nothing
        // more.
        widget.Elements.SetReference(Keys.P, page);
        widget.Elements.SetReference(Keys.Parent, this);

        Fields.GetOrCreateEntries().Elements.Add(widget.Reference);

        WriteAppearanceCharacteristics(widget);
        OnWidgetAdded();
        return widget;
    }

    /// <summary>
    /// Moves the widget this field is merged with into a dictionary of its own, under
    /// <c>/Kids</c> and in the field's place on the page.
    /// </summary>
    private void SeparateOwnWidget()
    {
        var widget = WidgetView;
        var fieldReference = Reference;

        widget.SeparateFrom(this, FieldKeys.Contains);
        _widgetView = null;
        SeparateAdditionalActions(widget);
        Fields.GetOrCreateEntries().Elements.Add(widget.Reference);

        foreach (var page in Owner.Pages)
        {
            var annotations = page.Elements.GetArray(PdfPage.Keys.Annots);
            if (annotations == null)
                continue;

            for (var idx = 0; idx < annotations.Elements.Count; idx++)
            {
                if (ReferenceEquals(annotations.Elements[idx], fieldReference))
                    annotations.Elements[idx] = widget.Reference;
            }
        }
    }

    /// <summary>
    /// Moves the annotation's triggers out of the field's <c>/AA</c> into the separated widget's.
    /// </summary>
    /// <remarks>
    /// A merged dictionary's <c>/AA</c> holds both kinds: the field's (ISO 32000-1 Table 196 -
    /// keystroke, format, validate, calculate) and the annotation's (Table 194 - enter, exit,
    /// down, up, focus, blur, and the page ones). <c>/AA</c> stays with the field as a whole, and a
    /// field that is no longer an annotation has its annotation triggers ignored, so focus, blur
    /// and mouse actions - JavaScript, often - stopped running after <see cref="AddWidget"/>.
    /// </remarks>
    private void SeparateAdditionalActions(PdfDictionary widget)
    {
        if (Elements.GetDictionary(Keys.AA) is not { } actions)
            return;

        PdfDictionary moved = null;
        foreach (var trigger in AnnotationTriggers)
        {
            if (!actions.Elements.ContainsKey(trigger))
                continue;

            moved ??= new PdfDictionary(Owner);
            moved.Elements[trigger] = actions.Elements[trigger];
            actions.Elements.Remove(trigger);
        }

        if (moved == null)
            return;

        widget.Elements[Keys.AA] = moved;
        if (actions.Elements.Count == 0)
            Elements.Remove(Keys.AA);
    }

    /// <summary>The triggers of an annotation's <c>/AA</c>, ISO 32000-1 Table 194.</summary>
    private static readonly string[] AnnotationTriggers =
        ["/E", "/X", "/D", "/U", "/Fo", "/Bl", "/PO", "/PC", "/PV", "/PI"];

    /// <summary>
    /// The entries that belong to the field when a field and its widget are separated, everything
    /// else going to the widget: those of every field (ISO 32000-1 Table 220), of variable text
    /// (Table 222) and of each kind of field, and <c>/Lock</c> and <c>/SV</c> of a signature field.
    /// It is the list iText separates by. <c>/AA</c> stays, since a field's actions are the ones a
    /// field has and a widget's own are rarer.
    /// </summary>
    private static readonly HashSet<string> FieldKeys =
    [
        Keys.FT, Keys.Parent, Keys.Kids, Keys.T, Keys.TU, Keys.TM, Keys.Ff, Keys.V, Keys.DV, Keys.AA,
        Keys.DA, Keys.Q, Keys.DR, "/DS", "/RV", "/Opt", "/MaxLen", "/TI", "/I", "/Lock", "/SV",
    ];

    /// <summary>
    /// Called once a widget has been added, and so once the field has somewhere to be drawn.
    /// </summary>
    /// <remarks>
    /// A field that draws its own appearance cannot draw it until there is a rectangle to draw
    /// in, and a caller describes a field before placing it as often as the other way round. This
    /// is what makes the order not matter.
    /// </remarks>
    internal virtual void OnWidgetAdded()
    { }

    /// <summary>
    /// Gets or sets the value of the field.
    /// </summary>
    public virtual PdfItem Value
    {
        get => ValueOwner.Elements[Keys.V];
        set
        {
            EnsureCanBeFilled();

            if (value is PdfString or PdfName)
                Elements[Keys.V] = value;
            else
                throw new NotImplementedException("Values other than string cannot be set.");

            OnValueChanged();
        }
    }

    /// <summary>
    /// Called when <see cref="Value"/> has been set, for a field that draws its own appearance
    /// from its value or keeps something else in step with it.
    /// </summary>
    internal virtual void OnValueChanged()
    { }

    /// <summary>
    /// Throws unless the field may be given a value: it must not be read only, and the document
    /// must be open for filling in its form.
    /// </summary>
    /// <remarks>
    /// Every public setter that writes <c>/V</c> asks this, and asks nothing else. <see cref="Value"/>
    /// used to be the only one that looked at <see cref="ReadOnly"/>, so a read-only text field
    /// refused a value and took the same value as <c>Text</c>, and likewise a check box's
    /// <c>Checked</c> and each choice and radio field's <c>SelectedIndex</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The field is read only, or the document was not opened in a mode that lets it be changed.
    /// </exception>
    internal void EnsureCanBeFilled()
    {
        if (ReadOnly)
            throw new InvalidOperationException("The field is read only.");

        Owner?.EnsureCanModify("filling in a form field", PdfChangeKind.FormFieldValues);
    }

    /// <summary>
    /// Gets or sets a value indicating whether the field is read only.
    /// </summary>
    public bool ReadOnly
    {
        get => HasFlag(PdfAcroFieldFlags.ReadOnly);
        set => SetFlag(PdfAcroFieldFlags.ReadOnly, value);
    }

    /// <summary>
    /// Gets the field with the specified name.
    /// </summary>
    public PdfAcroField this[string name] => GetValue(name);

    /// <summary>
    /// Gets a child field by name.
    /// </summary>
    protected virtual PdfAcroField GetValue(string name)
    {
        if (string.IsNullOrEmpty(name))
            return this;
        return HasKids ? Fields.GetValue(name) : null;
    }

    /// <summary>
    /// Indicates whether the field has child fields.
    /// </summary>
    /// <remarks>
    /// The reference is followed. <c>/Kids</c> may be an indirect array as well as a direct one -
    /// and is one for every field this library builds, because adding the first field or widget
    /// makes it an indirect object - where this used to answer false for anything that was not
    /// a <c>PdfArray</c> outright. A field whose children it could not see was treated as a
    /// terminal field, so a check box with a widget of its own toggled the field's own appearance
    /// state and left its widget showing whatever it showed before.
    /// </remarks>
    public bool HasKids
    {
        get
        {
            var item = PdfReference.Dereference(Elements[Keys.Kids]);

            return item is PdfArray array && array.Elements.Count > 0;
        }
    }

    /// <summary>
    /// Gets the names of all descendants of this field.
    /// </summary>
    public string[] GetDescendantNames()
    {
        var names = new List<string>();
        if (HasKids)
        {
            var fields = Fields;
            fields.GetDescendantNames(ref names, null);
        }
        var temp = new List<string>();
        foreach (var name in names)
            temp.Add(name);
        return [..temp];
    }

    /// <summary>
    /// Gets the names of all appearance dictionaries of this AcroField.
    /// </summary>
    public string[] GetAppearanceNames()
    {
        // The field's own appearances, and each widget's. They used to be read only when the field
        // had an /AP of its own - which a field whose widgets are separate never has - and each
        // widget was handed over whole, where its states are one level down, under its /AP.
        var names = new Dictionary<string, object>();
        if (Elements.GetDictionary(PdfAnnotation.Keys.AP) is { } dict)
            AppDict(dict, names);

        AppKids(names);
        var array = new string[names.Count];
        names.Keys.CopyTo(array, 0);
        return array;
    }

    private void AppKids(Dictionary<string, object> names)
    {
        foreach (var widget in Widgets)
        {
            if (widget.Elements.GetDictionary(PdfAnnotation.Keys.AP) is { } appearance)
                AppDict(appearance, names);
        }
    }

    private static void AppDict(PdfDictionary dict, Dictionary<string, object> names)
    {
        PdfDictionary sub;
        if ((sub = dict.Elements["/D"] as PdfDictionary) != null)
            AppDict2(sub, names);
        if ((sub = dict.Elements["/N"] as PdfDictionary) != null)
            AppDict2(sub, names);
    }

    private static void AppDict2(PdfDictionary dict, Dictionary<string, object> names)
    {
        foreach (var key in dict.Elements.Keys)
        {
            if (!names.ContainsKey(key))
                names.Add(key, null);
        }
    }

    /// <summary>
    /// Gets the text an option array entry holds, as the value of /V would spell it.
    /// </summary>
    /// <remarks>
    /// PdfString.ToString writes the string as it appears in the file, delimiters and all, so
    /// "Sussex" comes back as "(Sussex)". Option arrays are compared against /V, which
    /// PdfDictionary.DictionaryElements.GetString reads without them, so the two only ever agree
    /// on the value itself.
    /// </remarks>
    internal static string TextOfOption(PdfItem item)
    {
        return PdfItemValues.TryGetText(item, allowName: true, out var text)
            ? text
            : PdfReference.Dereference(item)?.ToString();
    }

    /// <remarks>
    /// <para>
    /// <c>/Kids</c> holds two different things - the fields nested under this one, and the widget
    /// annotations this field is drawn as - and only the first sort has a name. This used to
    /// assume every kid was a field, so a widget reached here with no <c>/T</c>, tripped a
    /// <c>Debug.Assert</c> and contributed nothing; and a field whose only kids were its widgets
    /// took the "has children" branch and so never reported its own name at all.
    /// </para>
    /// <para>
    /// A field is terminal when nothing underneath it contributed a name, which is the same thing
    /// said without having to ask what each kid is.
    /// </para>
    /// </remarks>
    internal virtual void GetDescendantNames(ref List<string> names, string partialName)
    {
        var t = Elements.GetString(Keys.T);
        if (t.Length == 0)
            return;

        var path = string.IsNullOrEmpty(partialName) ? t : partialName + "." + t;

        var before = names.Count;
        if (HasKids)
            Fields.GetDescendantNames(ref names, path);

        if (names.Count == before)
            names.Add(path);
    }

    /// <summary>
    /// Gets the collection of fields within this field.
    /// </summary>
    /// <remarks>
    /// Reading it writes nothing. <c>/Kids</c> is made when the first field or widget is added,
    /// where it used to be made - empty, and indirect - the first time anybody asked.
    /// </remarks>
    public PdfAcroFieldCollection Fields => _fields ??= new PdfAcroFieldCollection(this, Keys.Kids, this);

    private PdfAcroFieldCollection _fields;

    /// <summary>
    /// A copy is a field of its own, so it takes none of the views this field has made of itself.
    /// </summary>
    /// <remarks>
    /// Copying is memberwise, and a page imported from another document copies the fields its
    /// widgets belong to. A copy that kept these would read and write the original: its
    /// <see cref="Fields"/> added to the original's <c>/Kids</c>, with the original's document as
    /// owner, and its widget view shared the original's entries.
    /// </remarks>
    protected override object Copy()
    {
        var copy = (PdfAcroField)base.Copy();
        copy._fields = null;
        copy._widgetView = null;
        return copy;
    }

    /// <summary>
    /// The fields in a form's <c>/Fields</c> or a field's <c>/Kids</c>: a read-only list of the
    /// fields in the array, each given the class its entries name, with <see cref="Add"/> to put
    /// one there.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A view of the array rather than the array itself. It used to be a <see cref="PdfArray"/>,
    /// which put a field-counting indexer and an entry-counting <c>Elements</c> on one object that
    /// disagreed whenever a field had widgets, and which made it an <see cref="IEnumerable{T}"/>
    /// of <see cref="PdfItem"/> - so it could not also be one of <see cref="PdfAcroField"/>
    /// without making every LINQ call ambiguous. It is now the second alone, and LINQ over it is
    /// typed. The array as the file has it is <c>field.Elements.GetArray(PdfAcroField.Keys.Kids)</c>,
    /// or the form's <c>/Fields</c>.
    /// </para>
    /// <para>
    /// It reads the array each time rather than holding it, so an array replaced under it - or
    /// made by <see cref="Add"/> - is the one read next.
    /// </para>
    /// </remarks>
    public sealed class PdfAcroFieldCollection : IReadOnlyList<PdfAcroField>
    {
        internal PdfAcroFieldCollection(PdfDictionary holder, string key, PdfAcroField parent)
        {
            _holder = holder;
            _key = key;
            _parent = parent;
        }

        /// <summary>The field or form whose array this is.</summary>
        private readonly PdfDictionary _holder;

        /// <summary><c>/Kids</c> or <c>/Fields</c>.</summary>
        private readonly string _key;

        /// <summary>
        /// The field this collection is the <c>/Kids</c> of, or null when it is a form's
        /// <c>/Fields</c> and the fields in it are therefore root fields.
        /// </summary>
        private readonly PdfAcroField _parent;

        private PdfDocument Owner => _holder.Owner;

        /// <summary>
        /// The array underneath, or null when the holder has none yet.
        /// </summary>
        private PdfArray Entries => _holder.Elements.GetArray(_key);

        /// <summary>
        /// The array underneath, made - as an indirect object - when the holder has none yet.
        /// </summary>
        internal PdfArray GetOrCreateEntries()
        {
            if (Entries is { } entries)
                return entries;

            entries = new PdfArray(Owner);
            Owner.Internals.AddObject(entries);
            _holder.Elements.SetReference(_key, entries);
            return entries;
        }

        /// <summary>
        /// Adds a field to this collection, making it an indirect object of the document if it is
        /// not one already.
        /// </summary>
        /// <param name="field">The field.</param>
        /// <exception cref="InvalidOperationException">
        /// The field belongs to another document.
        /// </exception>
        /// <remarks>
        /// This collection is both an interactive form's <c>/Fields</c> and a field's
        /// <c>/Kids</c>, and the same method serves for both - a root field goes in the one, a
        /// field nested under another goes in the other. A <em>widget</em> nested under a field is
        /// not a field and does not come this way;
        /// <see cref="PdfAcroField.AddWidget"/> puts one there.
        /// </remarks>
        public void Add(PdfAcroField field)
        {
            ArgumentNullException.ThrowIfNull(field);

            if (field.Owner != null && field.Owner != Owner)
                throw new InvalidOperationException("The field belongs to another document.");

            // A field's entry in /Fields is required to be an indirect reference, so the field has
            // to be in the reference table before there is anything to write.
            if (field.Reference == null)
                Owner.Internals.AddObject(field);

            GetOrCreateEntries().Elements.Add(field.Reference);

            // ISO 32000-1 Table 220: /Parent is required of a field that is the child of another
            // and absent otherwise. Every lookup here walks down from /Fields, but the inheritable
            // entries - /FT and /Ff - are read up it, a reader working out what a field is called
            // walks up, and a validator checks that the two directions agree.
            if (_parent != null)
                field.Elements.SetReference(Keys.Parent, _parent);
            else
                field.Elements.Remove(Keys.Parent);
        }

        /// <summary>
        /// Removes a field from this collection, together with the fields nested under it and every
        /// widget any of them is drawn as.
        /// </summary>
        /// <param name="field">The field, as this collection hands it out.</param>
        /// <returns>
        /// True when the field was in this collection and has been removed; false when it was not,
        /// which leaves the document as it was. Only a field listed directly in this collection is
        /// found - a nested field is removed through the <see cref="PdfAcroField.Fields"/> of the
        /// field it is nested under.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The document was not opened for modification, or a certifying signature forbids changing
        /// the form's structure; or the field, or a field nested under it, is a signature field that
        /// has been signed.
        /// </exception>
        /// <remarks>
        /// <para>
        /// A field is reachable from several places and a reader follows each of them, so removing
        /// one by editing the dictionaries leaves something behind: a widget in a page's
        /// <c>/Annots</c> without its field still shows, and a structure element pointing at an
        /// annotation that is gone breaks PDF/UA. This takes the field out of the form's
        /// <c>/Fields</c> or the parent's <c>/Kids</c> and out of the form's calculation order; takes
        /// every widget of the field and of its descendants off <em>every</em> page, not only the
        /// one a widget's <c>/P</c> names; and, in a tagged document, removes the widgets' structure
        /// elements and parent tree entries. A field merged with its widget is both a form entry and
        /// an annotation, and leaves both.
        /// </para>
        /// <para>
        /// <strong>Removing a field's last kid leaves the parent in place.</strong> A field with
        /// nothing nested under it is an ordinary field - one with no widgets and no value, and so
        /// one that is not drawn - and a caller who wants the parent gone as well removes it too. The
        /// alternative, removing it implicitly, would make the result of one call depend on how many
        /// siblings the field happened to have, and would delete a name the caller may be about to
        /// give a new kid.
        /// </para>
        /// <para>
        /// <strong>A signed signature field is refused.</strong> A signature field with a
        /// <c>/V</c> holds a signature, and removing it - or a parent holding it - discards the
        /// evidence that something was signed while leaving the document looking untouched. Nothing
        /// is changed when it throws. An unsigned signature field is removed like any other.
        /// </para>
        /// <para>
        /// The field and its widgets stay in the document's cross-reference table, as a removed
        /// annotation does, and a full save drops them once nothing reaches them. The removed
        /// <paramref name="field"/> is not changed, and can be added to a collection again; its
        /// widgets are no longer on any page, though, and <see cref="PdfAcroField.AddWidget"/> is how
        /// it gets new ones.
        /// </para>
        /// </remarks>
        public bool Remove(PdfAcroField field)
        {
            ArgumentNullException.ThrowIfNull(field);

            // Asked before anything is looked up, so that the answer does not depend on whether the
            // field happened to be here. A certifying signature never permits a change to the form's
            // structure, which is what the default kind says.
            Owner.EnsureCanModify("removing a form field");

            var entries = Entries;
            if (entries == null)
                return false;

            // Every place it is listed: a file can list a field twice, and the second entry would
            // otherwise be a field with no widgets that the form still finds.
            var positions = new List<int>();
            var target = field.Reference?.Value ?? field;
            for (var idx = 0; idx < entries.Elements.Count; idx++)
            {
                if (ReferenceEquals(entries.Elements.GetDictionary(idx), target))
                    positions.Add(idx);
            }

            if (positions.Count == 0)
                return false;

            var removed = field.SelfAndDescendants();
            foreach (var signed in removed)
            {
                if (signed.IsSigned)
                {
                    throw new InvalidOperationException(
                        "The signature field '" + signed.Elements.GetString(Keys.T) + "' has been signed, so "
                        + "it cannot be removed - nor can the field '" + field.Elements.GetString(Keys.T)
                        + "' that holds it. Removing it would discard the signature while the "
                        + "document went on looking untouched.");
                }
            }

            var widgets = new List<PdfWidgetAnnotation>();
            foreach (var each in removed)
                widgets.AddRange(each.Widgets);

            for (var at = positions.Count - 1; at >= 0; at--)
                entries.Elements.RemoveAt(positions[at]);
            RemoveFromCalculationOrder(removed);
            PdfWidgetAnnotation.RemoveFromPagesAndStructure(Owner, widgets);
            return true;
        }

        /// <summary>
        /// Removes the field at a position among the fields in this collection, with the fields
        /// nested under it and every widget any of them is drawn as. See <see cref="Remove"/>.
        /// </summary>
        /// <param name="index">The position, as <see cref="this[int]"/> counts it.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="index"/> is negative, or not less than <see cref="Count"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// As <see cref="Remove"/> throws it.
        /// </exception>
        public void RemoveAt(int index) => Remove(this[index]);

        /// <summary>
        /// Takes fields out of the form's <c>/CO</c>, the calculation order, which names fields by
        /// reference and so would otherwise be left naming ones that are gone.
        /// </summary>
        private void RemoveFromCalculationOrder(List<PdfAcroField> removed)
        {
            var form = Owner.Internals.Catalog.Elements.GetDictionary("/AcroForm");
            var order = form?.Elements.GetArray(PdfAcroForm.Keys.CO);
            if (order == null)
                return;

            var targets = new HashSet<PdfDictionary>();
            foreach (var each in removed)
                targets.Add(each.Reference?.Value as PdfDictionary ?? each);

            for (var idx = order.Elements.Count - 1; idx >= 0; idx--)
            {
                if (order.Elements.GetDictionary(idx) is { } entry && targets.Contains(entry))
                    order.Elements.RemoveAt(idx);
            }
        }

        /// <summary>
        /// Gets the number of fields in the collection, which is the range <see cref="this[int]"/>
        /// accepts.
        /// </summary>
        /// <remarks>
        /// Not the length of the array underneath. A field's <c>/Kids</c> holds its widget
        /// annotations as well as the fields nested under it, and only the fields are counted -
        /// the widgets are <see cref="PdfAcroField.Widgets"/>.
        /// </remarks>
        public int Count => FieldPositions().Count;

        /// <summary>
        /// Gets the names of all fields in the collection.
        /// </summary>
        public string[] Names
        {
            get
            {
                var positions = FieldPositions();
                var names = new string[positions.Count];
                var entries = Entries;
                for (var idx = 0; idx < names.Length; idx++)
                    names[idx] = entries.Elements.GetDictionary(positions[idx]).Elements.GetString(Keys.T);
                return names;
            }
        }

        /// <summary>
        /// Gets an array of all descendant names.
        /// </summary>
        public string[] DescendantNames
        {
            get
            {
                var names = new List<string>();
                GetDescendantNames(ref names, null);
                return [..names];
            }
        }

        internal void GetDescendantNames(ref List<string> names, string partialName)
        {
            foreach (var field in this)
                field.GetDescendantNames(ref names, partialName);
        }

        /// <summary>
        /// Gets the field at the specified position among the fields in this collection. An
        /// instance of the class the field's inherited <c>/FT</c> and <c>/Ff</c> name is returned -
        /// <see cref="PdfTextField"/>, <see cref="PdfCheckBoxField"/> and so on - or
        /// <see cref="PdfGenericField"/> when they name none.
        /// </summary>
        /// <remarks>
        /// The position counts fields only, so it is not the position in the array underneath when
        /// that also holds widget annotations - <see cref="PdfAcroField.Widgets"/> are those.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="index"/> is negative, or not less than <see cref="Count"/>.
        /// </exception>
        public PdfAcroField this[int index]
        {
            get
            {
                var positions = FieldPositions();
                if (index < 0 || index >= positions.Count)
                    throw new ArgumentOutOfRangeException(nameof(index), index, "There is no field at this position.");

                return FromDictionary(Entries.Elements.GetDictionary(positions[index]));
            }
        }

        /// <summary>
        /// Gets the field with the specified name.
        /// </summary>
        public PdfAcroField this[string name] => GetValue(name);

        /// <summary>
        /// The positions in the array underneath that hold fields: every dictionary in it but the
        /// widget annotations, which a field's <c>/Kids</c> holds as well.
        /// </summary>
        private List<int> FieldPositions()
        {
            var positions = new List<int>();
            var entries = Entries;
            if (entries == null)
                return positions;

            for (var idx = 0; idx < entries.Elements.Count; idx++)
            {
                var dict = entries.Elements.GetDictionary(idx);
                if (dict != null && dict is not PdfAnnotation && !IsWidgetOnly(dict))
                    positions.Add(idx);
            }
            return positions;
        }

        /// <summary>
        /// Returns an enumerator over the fields in this collection, each given the class its
        /// entries name, exactly as <see cref="this[int]"/> gives it.
        /// </summary>
        public IEnumerator<PdfAcroField> GetEnumerator()
        {
            var entries = Entries;
            foreach (var position in FieldPositions())
                yield return FromDictionary(entries.Elements.GetDictionary(position));
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal PdfAcroField GetValue(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var dot = name.IndexOf('.');
            var prefix = dot == -1 ? name : name[..dot];
            var suffix = dot == -1 ? "" : name[(dot + 1)..];

            foreach (var field in this)
            {
                if (field.Name == prefix)
                    return field.GetValue(suffix);
            }
            return null;
        }
    }

    /// <summary>
    /// Predefined keys of this dictionary.
    /// The description comes from PDF 1.4 Reference.
    /// </summary>
    public class Keys : KeysBase
    {
        // ReSharper disable InconsistentNaming

        /// <summary>
        /// (Required for terminal fields; inheritable) The type of field that this dictionary
        /// describes:
        ///   Btn           Button
        ///   Tx            Text
        ///   Ch            Choice
        ///   Sig (PDF 1.3) Signature
        /// Note: This entry may be present in a nonterminal field (one whose descendants
        /// are themselves fields) in order to provide an inheritable FT value. However, a
        /// nonterminal field does not logically have a type of its own; it is merely a container
        /// for inheritable attributes that are intended for descendant terminal fields of
        /// any type.
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Required)]
        public const string FT = "/FT";

        /// <summary>
        /// (Required if this field is the child of another in the field hierarchy; absent otherwise)
        /// The field that is the immediate parent of this one (the field, if any, whose Kids array
        /// includes this field). A field can have at most one parent; that is, it can be included
        /// in the Kids array of at most one other field.
        /// </summary>
        [KeyInfo(KeyType.Dictionary)]
        public const string Parent = "/Parent";

        /// <summary>
        /// (Optional) An array of indirect references to the immediate children of this field.
        /// </summary>
        [KeyInfo(KeyType.Array | KeyType.Optional)]
        public const string Kids = "/Kids";

        /// <summary>
        /// (Optional) The partial field name.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string T = "/T";

        /// <summary>
        /// (Optional; PDF 1.3) An alternate field name, to be used in place of the actual
        /// field name wherever the field must be identified in the user interface (such as
        /// in error or status messages referring to the field). This text is also useful
        /// when extracting the document’s contents in support of accessibility to disabled
        /// users or for other purposes.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string TU = "/TU";

        /// <summary>
        /// (Optional; PDF 1.3) The mapping name to be used when exporting interactive form field
        /// data from the document.
        /// </summary>
        [KeyInfo(KeyType.TextString | KeyType.Optional)]
        public const string TM = "/TM";

        /// <summary>
        /// (Optional; inheritable) A set of flags specifying various characteristics of the field.
        /// Default value: 0.
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Optional)]
        public const string Ff = "/Ff";

        /// <summary>
        /// (Optional; inheritable) The field’s value, whose format varies depending on
        /// the field type; see the descriptions of individual field types for further information.
        /// </summary>
        [KeyInfo(KeyType.Various | KeyType.Optional)]
        public const string V = "/V";

        /// <summary>
        /// (Optional; inheritable) The default value to which the field reverts when a
        /// reset-form action is executed. The format of this value is the same as that of V.
        /// </summary>
        [KeyInfo(KeyType.Various | KeyType.Optional)]
        public const string DV = "/DV";

        /// <summary>
        /// (Optional; PDF 1.2) An additional-actions dictionary defining the field’s behavior
        /// in response to various trigger events. This entry has exactly the same meaning as
        /// the AA entry in an annotation dictionary.
        /// </summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Optional)]
        public const string AA = "/AA";

        // ----- Additional entries to all fields containing variable text --------------------------

        /// <summary>
        /// (Required; inheritable) A resource dictionary containing default resources
        /// (such as fonts, patterns, or color spaces) to be used by the appearance stream.
        /// At a minimum, this dictionary must contain a Font entry specifying the resource
        /// name and font dictionary of the default font for displaying the field’s text.
        /// </summary>
        [KeyInfo(KeyType.Dictionary | KeyType.Required)]
        public const string DR = "/DR";

        /// <summary>
        /// (Required; inheritable) The default appearance string, containing a sequence of
        /// valid page-content graphics or text state operators defining such properties as
        /// the field’s text size and color.
        /// </summary>
        [KeyInfo(KeyType.String | KeyType.Required)]
        public const string DA = "/DA";

        /// <summary>
        /// (Optional; inheritable) A code specifying the form of quadding (justification)
        /// to be used in displaying the text:
        ///   0 Left-justified
        ///   1 Centered
        ///   2 Right-justified
        /// Default value: 0 (left-justified).
        /// </summary>
        [KeyInfo(KeyType.Integer | KeyType.Optional)]
        public const string Q = "/Q";

        /// <summary>
        /// (Optional) The type of PDF object that this dictionary describes; if present,
        /// must be Sig for a signature dictionary.
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Optional)]
        public const string Type = "/Type";

        /// <summary>
        ///
        /// </summary>
        [KeyInfo(KeyType.Name | KeyType.Required)]
        public const string Subtype = "/Subtype";


        /// <summary>
        ///
        /// </summary>
        [KeyInfo(KeyType.Rectangle | KeyType.Required)]
        public const string Rect = "/Rect";


        /// <summary>
        /// (Optional; PDF 1.3) An indirect reference to the page this widget is drawn on. Note that
        /// the KeyInfo below describes it as a required rectangle, which is wrong and was copied
        /// from <see cref="Rect"/>; correcting it is a change to the key metadata, not to this doc.
        /// </summary>
        [KeyInfo(KeyType.Rectangle | KeyType.Required)]
        public const string P = "/P";

        // ReSharper restore InconsistentNaming
    }
}
