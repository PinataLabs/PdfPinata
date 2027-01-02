using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PdfPinata.Drawing;
using PdfPinata.Drawing.Layout;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.Security;
using PdfPinata.Pdf.Structure;
using SampleApp.Infrastructure;

namespace SampleApp.Demos;

/// <summary>
///   A PDF 2.0 document: the version that turns it on, and four things that version has.
/// </summary>
internal sealed class Pdf20Demo : PdfDemo
{
    #pragma warning disable S2068 // Not a credential: the demo prints both passwords on its own page so that its output can be opened.
    private const string ReaderPassword = "pdf-2.0";
    private const string OwnerPassword = "owner-of-pdf-2.0";
    #pragma warning restore S2068

    public Pdf20Demo() : base() { }

    public override string Name => "Pdf20";

    public override string Summary => "A PDF 2.0 document: AES-256, new structure types, and a page with its own output intent and file.";

    public override string OpenPassword => ReaderPassword;

    public override IReadOnlyList<string> Shows => [
        "PdfDocument.Version = 20, the one switch for everything PDF 2.0 changes in the file",
        $"AES-256 from a password alone - the file opens with the password '{ReaderPassword}'",
        "PdfTag.Title and PdfTag.Aside, structure types that only PDF 2.0 defines",
        "PdfPage.OutputIntent, which says what the colours of one page mean",
        "Attachments.Embed and Associate, which give a page the data its chart was drawn from",
        "The same things read back out of a saved file",
        "The message you get for asking PDF 2.0 for a cipher it deprecates"
    ];

    public override int PageCount => 2;

    #region example
    protected override PdfDocument Build(DemoContext context)
    {
        var heading = new XFont(BundledFontResolver.SansFamily, 18, XFontStyle.Bold);
        var label = new XFont(BundledFontResolver.SansFamily, 11, XFontStyle.Bold);
        var body = new XFont(BundledFontResolver.SansFamily, 9.5);
        var mono = new XFont(BundledFontResolver.MonoFamily, 8.5);

        // docs:begin version
        var document = new PdfDocument();
        document.Version = 20;
        // docs:end version

        document.Info.Title = "PDF 2.0";
        document.Info.Author = "PdfPinata sample app";
        document.Language = "en-GB";

        // docs:begin encrypt
        // The level is not named. At PDF 2.0 a password means AES-256.
        document.SecuritySettings.UserPassword = ReaderPassword;
        document.SecuritySettings.OwnerPassword = OwnerPassword;
        // docs:end encrypt

        // ----- page one: what the version changes -----

        var first = document.AddPage();
        var root = document.Structure.CreateElement(PdfTag.Document);
        using (var gfx = XGraphics.FromPdfPage(first))
        {
            var prose = new XTextFormatter(gfx);

            // docs:begin structure
            // Title is the title of the document, which PDF 1.7 could only call a heading.
            var title = document.Structure.CreateElement(PdfTag.Title, root);
            using (gfx.BeginMarkedContent(title))
                gfx.DrawString("This is a PDF 2.0 file", heading, XBrushes.Black, 50, 64);
            // docs:end structure

            (string Heading, string Text)[] sections =
            [
                ("The version is the switch",
                    "Setting document.Version to 20 is all it takes to ask for PDF 2.0. What the library "
                    + "writes differently at 2.0 follows from that number, and there is no second option "
                    + "to keep in step with it. A document that does not ask stays at the version it had."),
                ("The password means AES-256",
                    "This file was given a user password and an owner password, and no security level. "
                    + "Below PDF 2.0 that means 128-bit RC4. At 2.0 it means AES-256, because RC4 is "
                    + "deprecated. The user password is " + ReaderPassword + " and the owner password "
                    + "is " + OwnerPassword + "."),
                ("The structure tree can say more",
                    "The line at the top of this page is tagged as a title, and the box below as an aside. "
                    + "Both types are new in PDF 2.0. Each of these sections is an ordinary heading and "
                    + "paragraph, as it would be in PDF 1.7."),
                ("A page can speak for itself",
                    "The next page has an output intent, which says what its colours mean, and a file of "
                    + "its own, which holds the figures its chart was drawn from. In PDF 1.7 only the "
                    + "whole document could have an output intent.")
            ];

            double y = 100;
            foreach (var section in sections)
            {
                using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.H1, root)))
                    gfx.DrawString(section.Heading, label, XBrushes.MidnightBlue, 50, y);
                using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.P, root)))
                    prose.DrawString(section.Text, body, XBrushes.Black, new XRect(50, y + 8, 495, 52));
                y += 78;
            }

            using (gfx.BeginArtifact())
                gfx.DrawRectangle(new XPen(XColors.Goldenrod, 0.75), XBrushes.LemonChiffon, 50, y, 495, 58);

            // docs:begin aside
            // Aside is content beside the main text, such as this box.
            var aside = document.Structure.CreateElement(PdfTag.Aside, root);
            var remark = document.Structure.CreateElement(PdfTag.P, aside);
            using (gfx.BeginMarkedContent(remark))
            {
                prose.DrawString(
                    "You do not have to set the version first. Naming AES-256, giving a page an output intent, "
                    + "using a structure type that only PDF 2.0 defines or claiming PDF/UA-2 raises the "
                    + "document to 2.0. Attaching a file to a page does not, because PDF/A-3 files do that "
                    + "at 1.7.",
                    body, XBrushes.Black, new XRect(62, y + 10, 471, 50));
            }
            // docs:end aside
        }

        // ----- page two: colours and data that belong to the page -----

        (string Month, int Orders)[] figures =
        [
            ("January", 42), ("February", 57), ("March", 71), ("April", 66), ("May", 88), ("June", 103)
        ];

        // docs:begin output-intent
        var second = document.AddPage();
        second.OutputIntent = new PdfOutputIntent(
            document, PdfOutputIntents.SrgbProfile, PdfOutputIntents.SrgbIdentifier);
        // docs:end output-intent

        // docs:begin associate
        var csv = new StringBuilder("month,orders\n");
        foreach (var figure in figures)
            csv.Append(figure.Month).Append(',').Append(figure.Orders).Append('\n');

        var data = document.Attachments.Embed("orders.csv", Encoding.UTF8.GetBytes(csv.ToString()),
            PdfAFRelationship.Source, "The figures in the chart", "text/csv");
        document.Attachments.Associate(data, second);
        // docs:end associate

        using (var gfx = XGraphics.FromPdfPage(second))
        {
            var prose = new XTextFormatter(gfx);

            void Section(string caption, string text, double top)
            {
                using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.H1, root)))
                    gfx.DrawString(caption, label, XBrushes.MidnightBlue, 50, top);
                using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.P, root)))
                    prose.DrawString(text, body, XBrushes.Black, new XRect(50, top + 8, 495, 40));
            }

            Section("Orders by month",
                "The output intent of this page is sRGB, so the blue of these bars is one exact blue. The "
                + "numbers are in orders.csv, which belongs to this page and not to the document, so a "
                + "viewer does not list it among the document's attachments.", 64);

            var chart = document.Structure.CreateElement(PdfTag.Figure, root);
            chart.AlternateText = "Bar chart of orders by month, rising from 42 in January to 103 in June.";
            using (gfx.BeginMarkedContent(chart))
            {
                double top = 128;
                foreach (var figure in figures)
                {
                    gfx.DrawString(figure.Month, body, XBrushes.Black, 50, top + 12);
                    gfx.DrawRectangle(XBrushes.SteelBlue, 110, top, figure.Orders * 3.8, 17);
                    gfx.DrawString(figure.Orders.ToString(), body, XBrushes.Black, 116 + figure.Orders * 3.8, top + 12);
                    top += 24;
                }
            }

            Section("Read back",
                "This is what PdfReader found in a smaller file made the same way, after it was saved and "
                + "opened with its user password.", 308);

            double y = 362;
            foreach (var line in ReadBack())
            {
                using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.P, root)))
                    gfx.DrawString(line, mono, XBrushes.Black, 62, y);
                y += 14;
            }

            Section("RC4 is refused",
                "PDF 2.0 deprecates RC4, so a document at 2.0 that asks for it by name is not saved. This is "
                + "the message:", 446);
            using (gfx.BeginMarkedContent(document.Structure.CreateElement(PdfTag.P, root)))
                prose.DrawString(RefusalOfRc4(), mono, XBrushes.Firebrick, new XRect(62, 488, 471, 70));
        }

        return document;
    }

    private static List<string> ReadBack()
    {
        using var buffer = new MemoryStream();
        using (var sample = new PdfDocument())
        {
            sample.Version = 20;
            sample.SecuritySettings.UserPassword = ReaderPassword;
            var page = sample.AddPage();
            page.OutputIntent = new PdfOutputIntent(sample, PdfOutputIntents.SrgbProfile, PdfOutputIntents.SrgbIdentifier);
            sample.Attachments.Associate(
                sample.Attachments.Embed("orders.csv", "month,orders\n"u8.ToArray(), PdfAFRelationship.Source), page);
            sample.Save(buffer, false);
        }

        buffer.Position = 0;
        var found = new List<string>();

        // docs:begin read-back
        using var opened = PdfReader.Open(buffer, ReaderPassword, PdfDocumentOpenMode.Import);
        found.Add($"Version             {opened.Version}");
        found.Add($"Output intent       {opened.Pages[0].OutputIntent?.Identifier}");
        foreach (var file in opened.Attachments.AssociatedWith(opened.Pages[0]))
            found.Add($"File of the page    {file.FileName}, {file.Relationship}");
        // docs:end read-back

        return found;
    }

    private static string RefusalOfRc4()
    {
        using var document = new PdfDocument();
        _ = document.AddPage();
        document.Version = 20;
        document.SecuritySettings.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        document.SecuritySettings.UserPassword = ReaderPassword;

        try
        {
            document.Save(new MemoryStream(), false);
        }
        catch (InvalidOperationException refused)
        {
            return refused.Message;
        }

        return "Saved, which it should not have been.";
    }
    #endregion
}
