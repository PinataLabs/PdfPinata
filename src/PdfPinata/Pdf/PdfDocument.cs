#region Copyright

//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfSharp.com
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
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using JetBrains.Annotations;
using PdfPinata.Drawing;
using PdfPinata.Pdf.Advanced;
using PdfPinata.Pdf.Annotations;
using PdfPinata.Pdf.Internal;
using PdfPinata.Pdf.IO;
using PdfPinata.Pdf.AcroForms;
using PdfPinata.Pdf.Security;
using PdfPinata.Pdf.Signatures;

// ReSharper disable ConvertPropertyToExpressionBody

namespace PdfPinata.Pdf;

/// <summary>
/// Represents a PDF document.
/// </summary>
[DebuggerDisplay("(Name={Name})")] // A name makes debugging easier
public sealed class PdfDocument : PdfObject, IDisposable
{
    internal DocumentState _state;
    internal PdfDocumentOpenMode _openMode;

    /// <summary>
    /// Creates a new PDF document in memory.
    /// To open an existing PDF file, use the PdfReader class.
    /// </summary>
    public PdfDocument()
    {
        _creation = GlobalTimeSettings.Now;
        _state = DocumentState.Created;
        _version = 14;
        Initialize();
        Info.CreationDate = _creation;
    }

    /// <summary>
    /// Creates a new PDF document using the specified stream.
    /// The stream won't be used until the document is closed, at that time the document is saved automatically.
    /// Do not call Save() for documents created with this constructor, just call Close().
    /// To open an existing PDF file, use the PdfReader class.
    /// </summary>
    public PdfDocument(Stream outputStream)
    {
        _creation = GlobalTimeSettings.Now;
        _state = DocumentState.Created;
        // The version has to be set here as well as in the parameterless constructor. Without it the
        // field stayed 0 and the file header read "%PDF-0.0", which no reader will open - so every
        // document built on an output stream was written unreadable.
        _version = 14;
        Initialize();
        Info.CreationDate = _creation;

        _outStream = outputStream;
    }

    internal PdfDocument(Lexer lexer)
    {
        _creation = GlobalTimeSettings.Now;
        _state = DocumentState.Imported;
        _irefTable = new PdfCrossReferenceTable(this);
        _lexer = lexer;
    }

    private void Initialize()
    {
        _fontTable = new PdfFontTable(this);
        _imageTable = new PdfImageTable(this);
        _trailer = new PdfTrailer(this);
        _irefTable = new PdfCrossReferenceTable(this);
        _trailer.CreateNewDocumentIDs();
    }

    /// <summary>
    /// Disposes all references to this document stored in other documents. This function should be called
    /// for documents you finished importing pages from. Calling Dispose is technically not necessary but
    /// useful for earlier reclaiming memory of documents you do not need anymore.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
    }

    private void Dispose(bool disposing)
    {
        if (disposing)
            _lazySource?.Dispose();

        _readFontCaches?.Close();

        _state = DocumentState.Disposed;
    }

    /// <summary>
    /// Gets or sets a user defined object that contains arbitrary information associated with this document.
    /// The tag is not used by PdfPinata.
    /// </summary>
    public object Tag { get; set; }

    /// <summary>
    /// Gets or sets a value used to distinguish PdfDocument objects.
    /// The name is not used by PdfPinata.
    /// </summary>
    private string Name { get; set; } = NewName();

    /// <summary>
    /// Get a new default name for a new document.
    /// </summary>
    private static string NewName()
    {
        return "Document " + _nameCount++;
    }

    private static int _nameCount;

    /// <summary>
    /// Whether this document may be changed. The same question <see cref="IsReadOnly"/> answers,
    /// asked the way round the operations that refuse ask it.
    /// </summary>
    /// <remarks>
    /// This answered <c>true</c> unconditionally for years, with the real check commented out
    /// beside it, so every operation that guarded on it enforced nothing at all - a caller who
    /// opened a document <see cref="PdfDocumentOpenMode.ReadOnly"/> and added a page got the page
    /// and found out much later, if at all, that none of it would be written. It is defined in
    /// terms of <see cref="IsReadOnly"/> rather than repeating the mode comparison so that the two
    /// cannot drift apart again: there is one question here, not two.
    /// </remarks>
    internal bool CanModify => !IsReadOnly;

    /// <summary>
    /// Refuses an operation that changes the document when the document was not opened for
    /// changing, or when a certifying signature does not permit this kind of change, with a message
    /// naming whichever of the two refused.
    /// </summary>
    /// <param name="operation">
    /// What the caller was trying to do, as a gerund phrase - "adding a page", "saving the
    /// document". It is read as the middle of a sentence.
    /// </param>
    /// <param name="kind">
    /// What kind of change this is, in the terms a <c>/DocMDP</c> certification distinguishes.
    /// Defaults to <see cref="PdfChangeKind.DocumentStructure"/>, which is right for every operation
    /// that changes something other than a form field's value or an annotation - and is also the kind
    /// no certification level ever permits, so an operation that does not pass this explicitly is
    /// refused by any certifying signature exactly as it should be.
    /// </param>
    /// <remarks>
    /// The open mode is checked first. A document opened <see cref="PdfDocumentOpenMode.ReadOnly"/>
    /// that also happens to be certified is refused for the mode, because that is the more fundamental
    /// reason and the one a caller needs to act on first - reopening the document differently, rather
    /// than wondering whether some other change would have been permitted.
    /// </remarks>
    internal void EnsureCanModify(string operation, PdfChangeKind kind = PdfChangeKind.DocumentStructure)
    {
        if (!CanModify)
            throw new InvalidOperationException(PSSR.CannotModify(operation, _openMode));

        var certification = PdfSignatures.CertificationOf(this);
        if (!PdfSignatures.Permits(certification, kind))
            throw new InvalidOperationException(PSSR.CertificationForbids(operation, certification));
    }

    /// <summary>
    /// Closes this instance.
    /// </summary>
    /// <remarks>
    /// Deliberately not guarded by the open mode, where the other operations that write are.
    /// Closing a document is not changing it, and this writes only when the document was
    /// constructed on an output stream - which a document read by <see cref="PdfReader"/> never
    /// is. For a read-only document there is nothing here to refuse.
    /// </remarks>
    public void Close()
    {
        if (_outStream == null)
            return;

        var writer = new PdfWriter(_outStream, SecurityHandlerForWriting);
        try
        {
            DoSave(writer);
        }
        finally
        {
            writer.Close();
        }
    }

    /// <summary>
    /// Saves the document to the specified path. If a file already exists, it will be overwritten.
    /// </summary>
    public void Save(string path)
    {
        // Every check that can refuse the save runs before the file is opened, because opening it
        // empties it: a save refused afterwards would leave neither the file that was there nor
        // the document it was to be replaced with.
        EnsureCanSave();
        var fullPath = Path.GetFullPath(path);
        EnsureNoLazySourceReadsFrom(source => source.ReadsFromFile(fullPath), $"the file '{fullPath}'");
        var securityHandler = SecurityHandlerForWriting;
        PrepareToWrite();

        using Stream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        Write(new PdfWriter(stream, securityHandler));
    }

    /// <summary>
    /// Saves the document to the specified stream.
    /// </summary>
    public void Save(Stream stream, bool closeStream)
    {
        EnsureCanSave();
        EnsureNoLazySourceReadsFrom(source => source.ReadsFrom(stream), "the stream");

        var buffer = BufferForSavingInPlace(stream);
        PdfWriter writer = null;
        try
        {
            writer = new PdfWriter(buffer ?? stream, SecurityHandlerForWriting);
            DoSave(writer);

            if (buffer != null)
                ReplaceContents(stream, buffer);
        }
        finally
        {
            buffer?.Dispose();
            ReleaseAfterSave(stream, closeStream);
            writer?.Close(closeStream);
        }
    }

    /// <summary>
    /// Refuses a save this document cannot make, before anything has been written.
    /// </summary>
    private void EnsureCanSave()
    {
        EnsureCanModify("saving the document");
        EnsureCanDeduplicate();
        EnsureSecurityCanBeSaved();
        EnsureNothingNestedTooDeepToRead();
    }

    /// <summary>
    /// Refuses, before anything is written, a document holding an object built in code with more
    /// arrays and dictionaries one inside the next than a document is read with, or with one that
    /// is inside itself.
    /// </summary>
    /// <remarks>
    /// The writer refuses one too, but only when it reaches it, and by then the destination has been
    /// emptied and part of the file written. An object not yet read cannot be too deep: the parser
    /// would refuse it.
    /// </remarks>
    private void EnsureNothingNestedTooDeepToRead()
    {
        foreach (var reference in _irefTable.AllReferences)
        {
            if (reference.ValueIfRead is { } value)
                PdfWriter.EnsureCanBeWrittenAndReadBack(value);
        }
    }

    /// <summary>
    /// Refuses, before anything is written, a save over what a document opened with
    /// <see cref="PdfDocumentOpenMode.Lazy"/> still reads data of this one from.
    /// </summary>
    /// <remarks>
    /// The data is copied from that source while the save writes, so the two would share one
    /// position and one set of bytes. Buffering, as <see cref="BufferForSavingInPlace"/> does for
    /// a document saved over its own source, would make this save right and leave the source
    /// reading the new file at the old file's offsets.
    /// </remarks>
    private void EnsureNoLazySourceReadsFrom(Func<LazyObjectSource, bool> readsFromTheOutput, string output)
    {
        foreach (var reference in _irefTable.AllReferences)
        {
            if (reference.ValueIfRead is PdfDictionary { Stream.Unread: { } unread } && readsFromTheOutput(unread.Source))
            {
                throw new InvalidOperationException(
                    $"Cannot save into {output} a document opened with PdfDocumentOpenMode.Lazy reads from: the data "
                    + $"of its object {unread.ObjectID} is still there, and is copied from it as this document is written. "
                    + "Save somewhere else.");
            }
        }
    }

    /// <summary>
    /// The security handler to write with, or null when the document is not encrypted.
    /// </summary>
    private PdfStandardSecurityHandler SecurityHandlerForWriting =>
        SecuritySettings.EncryptsOnSave
            ? SecuritySettings.SecurityHandler
            : null;

    /// <summary>
    /// A buffer to write into when saving back into the stream the document was read from, or null
    /// when the document can be written to the stream directly.
    /// </summary>
    /// <remarks>
    /// Saving back into the stream the document was read from is a common way to modify a
    /// document in place. Reading has left the position near the end of the stream, so writing
    /// would start there and keep the entire original file as a prefix. The result still opens,
    /// because readers locate the last startxref, but the file has roughly doubled in size for
    /// no reason. All objects were read into memory when the document was opened, so the stream
    /// is no longer needed and can be rewound and truncated.
    /// The new file is written into a buffer first, and the stream is not touched until that
    /// has succeeded. Truncating it up front would leave a save that fails part way through
    /// with neither the document it started from nor the one it was asked for.
    /// </remarks>
    private MemoryStream BufferForSavingInPlace(Stream stream)
    {
        var inPlace = _lexer != null && ReferenceEquals(_lexer.SourceStream, stream) && stream.CanSeek && stream.CanWrite;
        return inPlace ? new MemoryStream() : null;
    }

    /// <summary>
    /// Replaces everything in <paramref name="stream"/> with what was written into <paramref name="buffer"/>.
    /// </summary>
    private static void ReplaceContents(Stream stream, MemoryStream buffer)
    {
        stream.Position = 0;
        stream.SetLength(0);
        buffer.WriteTo(stream);
        stream.Flush();
    }

    /// <summary>
    /// Closes the stream a save wrote to, or rewinds it when the caller is keeping it open.
    /// </summary>
    private static void ReleaseAfterSave(Stream stream, bool closeStream)
    {
        if (stream == null)
            return;

        if (closeStream)
            stream.Dispose();
        else
            stream.Position = 0;
    }

    /// <summary>
    /// Saves the document to the specified stream.
    /// The stream is not closed by this function.
    /// </summary>
    public void Save(Stream stream)
    {
        Save(stream, false);
    }

    /// <summary>
    /// Appends the changes made to this document to the bytes it was read from, as a new revision,
    /// rather than writing the whole document afresh.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The original bytes are copied through untouched and only the objects that have changed —
    /// together with a new cross-reference section and trailer — are appended. A reader starts at
    /// the last <c>startxref</c> and follows <c>/Prev</c> backwards, so a later definition of an
    /// object shadows the earlier one.
    /// </para>
    /// <para>
    /// This is not an optimisation. For a signed document it is the only lawful way to change
    /// anything: a signature covers a byte range of the file, so rewriting the file invalidates it
    /// and rewriting is what <see cref="Save(Stream)"/> does. It is also what makes a change
    /// auditable, since every earlier revision is still there to be recovered.
    /// </para>
    /// <para>
    /// The document has to have been opened with <see cref="PdfDocumentOpenMode.Append"/>. Any
    /// other mode either renumbers the objects or does not keep the bytes, and both make appending
    /// impossible.
    /// </para>
    /// <para>
    /// A revision of an encrypted document keeps the encryption of the file, because the earlier
    /// revisions stay encrypted as they were. Passwords, permissions and a security level set in
    /// <see cref="SecuritySettings"/> are ignored here; <see cref="Save(Stream)"/> applies them.
    /// </para>
    /// </remarks>
    public void SaveIncremental(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        EnsureCanSaveIncrementally(stream);

        EnsureCanDeduplicate();
        EnsureNothingNestedTooDeepToRead();
        // The header and the encryption the file came with stay, so a revision can raise the version
        // and never lower it, and is not encrypted as the settings ask.
        SettlePdf20(Math.Max(_version, _declaredVersion), false);
        PrepareForSave();
        DeclareRaisedVersion();

        stream.Write(_originalBytes, 0, _originalBytes.Length);

        // Only a revision of a file that was read encrypted is written encrypted. The handler is not
        // asked for otherwise: on a trailer with no /Encrypt its getter builds an empty handler with
        // no key and hangs it on the trailer as /Encrypt, so anything that had merely touched
        // SecuritySettings - the PDF/A check asks the security level - left the writer failing on
        // it. Whether the file was encrypted is therefore settled by the reader, not by the trailer.
        // The empty handler such a question made is an object in the table too, and is left out of
        // the revision along with the entry that pointed at it.
        //
        // The revision is encrypted with the keys the document was read with, not with new ones as
        // a full save can make: the revisions before it stay encrypted under the old keys and the
        // encryption dictionary that describes them, and a file has only one (ISO 32000-1 7.5.6).
        // So that dictionary is not written again, whatever was set in SecuritySettings or an
        // earlier full save made of it, and the trailer goes on naming it where such a save took
        // the entry out.
        if (_readEncrypted)
            _trailer.Elements[PdfTrailer.Keys.Encrypt] = _trailer.SecurityHandler.Reference;
        else
            _trailer.Elements.Remove(PdfTrailer.Keys.Encrypt);
        var writer = new PdfWriter(stream, _handlerForAppending) { Origin = _lexer.Origin };
        try
        {
            var changed = ChangedReferences();
            foreach (var iref in changed)
            {
                iref.Position = writer.Position;
                iref.Value.WriteObject(writer);
            }

            // A revision is indexed the way the one before it was. The trailer of a file whose last
            // revision is a cross-reference stream is that stream, read back in, and it cannot be
            // written as a trailer dictionary - see WriteIncrementalSection. The live trailer cannot
            // be asked, because a full save in between has replaced it with a classic one.
            if (_originalCrossReferenceStream != null)
            {
                writer.WriteEof(
                    PdfCrossReferenceStreamWriter.WriteIncrementalSection(this, writer, changed, _originalStartXref));
                return;
            }

            WriteIncrementalTableAndTrailer(writer, changed);
        }
        finally
        {
            writer.Stream.Flush();
        }
    }

    /// <summary>
    /// Writes <see cref="Version"/> into the catalog's <c>/Version</c> when it is later than the
    /// version the file declared when it was read, which is the only way an appended revision can
    /// raise it: the header is in the bytes copied through untouched (ISO 32000-1 7.7.2). A reader
    /// takes the later of the two.
    /// </summary>
    private void DeclareRaisedVersion()
    {
        if (_version > _declaredVersion)
            DeclareVersionInCatalog();
    }

    private void DeclareVersionInCatalog() =>
        Catalog.Elements.SetName(PdfCatalog.Keys.Version,
            "/" + (_version / 10).ToString(CultureInfo.InvariantCulture) + "." + (_version % 10).ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Refuses an incremental save this document cannot make, or one into a stream that already
    /// holds something.
    /// </summary>
    private void EnsureCanSaveIncrementally(Stream stream)
    {
        if (_originalBytes == null)
            throw new InvalidOperationException(
                (IsImported
                    ? "This document was opened with PdfDocumentOpenMode." + _openMode + ". "
                    : "This document was created rather than opened. ")
                + "Only a document opened with PdfDocumentOpenMode.Append can be saved incrementally. "
                + "Modify renumbers every object, which makes the appended definitions shadow the "
                + "wrong ones, and a document created from scratch has nothing to append to.");

        // The whole file is written, original bytes and all, so the destination has to be empty.
        // Handing this the file it was read from is the tempting mistake and the damaging one: the
        // original is rewritten over itself, the revision is appended, and because nothing truncates,
        // whatever of the old file ran past the new end survives — including its startxref, which a
        // reader scanning backwards finds first. The appended revision is then ignored in silence,
        // signature and all.
        if (stream.CanSeek && stream.Length != 0)
            throw new ArgumentException(
                "An incremental save writes the whole file and so needs an empty stream to write it "
                + "to. In particular it cannot be given the stream the document was read from: that "
                + "leaves the tail of the old file beyond the new revision, and a reader looking "
                + "backwards for the last startxref finds the stale one.", nameof(stream));
    }

    /// <summary>
    /// The objects an appended revision has to write: every one changed since the document was
    /// read, and every one added since.
    /// </summary>
    private List<PdfReference> ChangedReferences()
    {
        var changed = new List<PdfReference>();
        foreach (var iref in _irefTable.AllReferences)
        {
            // A trailer that is a cross-reference stream is also an object in the table, and
            // setting an entry on it - /Info, created on save for a file that had none - marks
            // it changed. It is the previous revision's index and is never written again: the
            // new revision gets an index of its own. Nor is the security handler ever written.
            if (iref.Value == null || iref.Value == _originalCrossReferenceStream || iref.Value == _trailer._securityHandler)
                continue;

            if (iref.Value.IsDirty || !_originalObjectNumbers.Contains(iref.ObjectNumber))
                changed.Add(iref);
        }
        return changed;
    }

    /// <summary>
    /// Ends a revision indexed by a classic cross-reference table: the table, then a trailer that
    /// points back at the revision before.
    /// </summary>
    private void WriteIncrementalTableAndTrailer(PdfWriter writer, List<PdfReference> changed)
    {
        var startxref = writer.Position;
        WriteIncrementalCrossReferenceTable(writer, changed);

        writer.WriteRaw("trailer\n");
        _trailer.Elements.SetInteger("/Size", _irefTable.MaxObjectNumber + 1);

        // Where the previous revision's cross-reference section begins. Without it a reader
        // sees only the handful of objects in this revision and nothing else in the document.
        // The cast is safe because CaptureOriginalBytes refuses a document larger than an array
        // can hold, so this offset lies inside one; checked so that a future change to that
        // refusal fails here rather than writing a negative /Prev.
        _trailer.Elements.SetInteger(PdfTrailer.Keys.Prev, checked((int)_originalStartXref));
        _trailer.WriteObject(writer);
        writer.WriteEof(startxref);
    }

    /// <summary>
    /// Writes a cross-reference section naming only the objects this revision changed, in runs of
    /// consecutive object numbers.
    /// </summary>
    /// <remarks>
    /// A classic section is a list of subsections, each headed by its first object number and a
    /// count. A full save writes one subsection covering everything; an incremental one writes as
    /// many as the changed numbers fall into runs, because the numbers in between belong to objects
    /// this revision has not touched and whose earlier entries must go on standing.
    /// </remarks>
    private static void WriteIncrementalCrossReferenceTable(PdfWriter writer, List<PdfReference> changed)
    {
        writer.WriteRaw("xref\n");

        var ordered = new List<PdfReference>(changed);
        ordered.Sort(PdfReference.Comparer);

        PdfCrossReferenceTable.WriteRuns(writer, ordered);
    }

    /// <summary>
    /// Keeps the bytes this document was read from, and the object numbers it was read with, so
    /// that <see cref="SaveIncremental"/> has something to append to and knows which objects are
    /// new. Called by the reader for <see cref="PdfDocumentOpenMode.Append"/> and nothing else.
    /// </summary>
    /// <param name="stream">The stream the document was read from.</param>
    /// <param name="startXref">
    /// The offset the file's last <c>startxref</c> names, as the parser read it, which the next
    /// revision's <c>/Prev</c> points back at.
    /// </param>
    internal void CaptureOriginalBytes(Stream stream, long startXref)
    {
        // Appending means holding the original, and an array cannot hold more than this. Said here,
        // where the reason is visible, rather than left to surface as an OutOfMemoryException from
        // an array length nobody wrote. It also makes the offsets below provably fit an int, which
        // is what the /Prev entry and the cross-reference table are written as.
        if (stream.Length > int.MaxValue)
            throw new InvalidOperationException(
                "A document of more than 2 GB cannot be opened with PdfDocumentOpenMode.Append, "
                + "because appending to it means holding the whole of it in a single array. Open it "
                + "with Modify and save it afresh, accepting that this invalidates any signature.");

        var position = stream.Position;
        stream.Position = 0;
        _originalBytes = new byte[stream.Length];
        PdfPinata.Internal.StreamHelper.ReadUpTo(stream, _originalBytes, 0, _originalBytes.Length);
        stream.Position = position;

        _originalStartXref = startXref;
        _originalCrossReferenceStream = _trailer as PdfCrossReferenceStream;

        _originalObjectNumbers = [];
        foreach (var iref in _irefTable.AllReferences)
        {
            _originalObjectNumbers.Add(iref.ObjectNumber);

            // Reading a document mutates plenty of it — the trailer's own IDs, the page tree as it
            // is flattened — so whatever is dirty at this point is dirty from being read rather
            // than from being changed, and none of it needs writing again.
            iref.Value?.IsDirty = false;
        }

        _handlerForAppending = _readEncrypted ? _trailer.SecurityHandler.CopyForAppending() : null;
    }

    private byte[] _originalBytes;
    private long _originalStartXref;

    /// <summary>
    /// The cross-reference stream that indexes the last revision of the file this document was
    /// read from, or null when a classic table does.
    /// </summary>
    private PdfCrossReferenceStream _originalCrossReferenceStream;
    private HashSet<int> _originalObjectNumbers;

    /// <summary>What encrypts an appended revision, or null when the file was read unencrypted.</summary>
    private PdfStandardSecurityHandler _handlerForAppending;

    /// <summary>
    /// Whether the file this document was read from was encrypted, recorded by the reader as it
    /// decrypts. The live trailer cannot answer it: asking <c>SecuritySettings</c> about a
    /// permission or a password on an unencrypted document creates an empty <c>/Encrypt</c> there.
    /// </summary>
    internal bool _readEncrypted;

    /// <summary>
    /// Whether this document has the original bytes <see cref="SaveIncremental"/> needs, which is
    /// true of a document opened with <see cref="PdfDocumentOpenMode.Append"/> and of nothing else.
    /// </summary>
    internal bool CanSaveIncremental => _originalBytes != null;

    /// <summary>
    /// How many bytes an incremental save copies through before anything of its own — so the offset
    /// in the written file at which this revision begins.
    /// </summary>
    internal int OriginalByteCount => _originalBytes?.Length ?? 0;

    /// <summary>
    /// Refuses <see cref="PdfDocumentOptions.DeduplicateResources"/> on a document that keeps its
    /// original bytes. Called first by both saves, before either asks for the security settings or
    /// touches the trailer, so that a save which cannot happen changes nothing. An appended revision can only add
    /// objects, never stop referring to one, so merging objects there would leave every copy in the
    /// file and add the changed dictionaries on top.
    /// </summary>
    private void EnsureCanDeduplicate()
    {
        if (Options.DeduplicateResources && _originalBytes != null)
            throw new InvalidOperationException(
                "PdfDocumentOptions.DeduplicateResources cannot be used on a document opened with "
                + "PdfDocumentOpenMode.Append. An appended revision keeps every object of the "
                + "revisions before it, so merging duplicates saves nothing and rewrites every "
                + "dictionary that referred to one. Open the document with PdfDocumentOpenMode.Modify "
                + "to rewrite it whole, or leave the option off.");
    }

    /// <summary>
    /// Implements saving a PDF file.
    /// </summary>
    private void DoSave(PdfWriter writer)
    {
        PrepareToWrite();
        Write(writer);
    }

    private void PrepareToWrite()
    {
        EnsureCanDeduplicate();
        SecuritySettings.EnsureLevelIsAllowed();
        EnsureHasPages();

        SettlePdf20WithItsSecurity();

        var encrypt = PrepareTrailerForSave();

        PrepareForSave();

        // Only a full save does this. A revision appended to a file holds what the caller changed,
        // and a packet nobody asked for can be more than a certified document allows.
        _defaultMetadata = Metadata.PdfConformanceWriter.AttachDefaultMetadata(this);

        if (encrypt)
            _securitySettings.SecurityHandler.PrepareEncryption();
    }

    /// <summary>
    /// Settles the version of a full save, and asks about the security again where that raised it:
    /// PDF 2.0 refuses the RC4 levels, and prepares passwords so that two can become one. A refusal
    /// puts the version back.
    /// </summary>
    private void SettlePdf20WithItsSecurity()
    {
        var version = _version;
        try
        {
            SettlePdf20(version, SecuritySettings.DocumentSecurityLevel == PdfDocumentSecurityLevel.EncryptedAes256);
            if (_version != version)
                EnsureSecurityCanBeSaved();
        }
        catch
        {
            _version = version;
            throw;
        }
    }

    private void EnsureSecurityCanBeSaved()
    {
        SecuritySettings.EnsureLevelIsAllowed();

        var check = CanSave();
        if (!check.CanSave)
            throw new PdfPinataException(check.Reason);
    }

    /// <summary>
    /// Settles whether the document is PDF 2.0, and refuses a claim that rules that version out.
    /// Called by both saves before either changes anything, so that a refused save leaves the
    /// document as it was, and because what is written can depend on the version: the structure tree
    /// is a PDF 2.0 tree or a PDF 1.7 one by it.
    /// </summary>
    /// <param name="fileVersion">The version the file will have if nothing here raises it.</param>
    /// <param name="encryptsAsAes256">Whether this save encrypts with AES-256 by name.</param>
    private void SettlePdf20(int fileVersion, bool encryptsAsAes256)
    {
        Metadata.PdfConformanceWriter.SettlePdf20(this, fileVersion, encryptsAsAes256);
        _structure?.PlacePdf20Types();
    }

    /// <summary>
    /// The fonts <see cref="PdfAcroForm.AddStandardFont"/> made in this document.
    /// </summary>
    internal List<StandardFontMetrics> StandardFonts { get; } = [];

    /// <summary>
    /// Whether a save has drawn an appearance PDF 2.0 requires, which a later one below 2.0 removes.
    /// </summary>
    internal bool HasRequiredAppearances { get; set; }

    /// <summary>
    /// The XMP packet the last full save added because the document is PDF 2.0, or null.
    /// </summary>
    private PdfDictionary _defaultMetadata;

    /// <summary>
    /// Takes the packet the last save added out again, so that this one is built from the
    /// information dictionary as it is now, and is not taken for a packet the document came with.
    /// </summary>
    private void RemoveDefaultMetadata()
    {
        if (_defaultMetadata == null)
            return;

        if (Catalog.Elements.GetObject(PdfCatalog.Keys.Metadata) == _defaultMetadata)
        {
            var changed = Catalog.IsDirty;
            Catalog.Elements.Remove(PdfCatalog.Keys.Metadata);
            Catalog.IsDirty = changed;
        }
        _irefTable.Remove(_defaultMetadata.Reference);
        _defaultMetadata = null;
    }

    private void Write(PdfWriter writer)
    {
        // A reader takes the later of the header's version and the catalog's, so an entry the file
        // came with would undo a Version the caller lowered. It is put back afterwards, because the
        // bytes an incremental save appends to still have it.
        var declared = Catalog.Elements[PdfCatalog.Keys.Version];
        var catalogChanged = Catalog.IsDirty;
        var lowers = PdfReader.CatalogVersion(Catalog) > _version;
        try
        {
            if (lowers)
                DeclareVersionInCatalog();

            if (Options.CrossReferenceFormat == PdfCrossReferenceFormat.Stream)
                WriteWithCrossReferenceStream(writer);
            else
                WriteWithCrossReferenceTable(writer);
        }
        finally
        {
            if (lowers)
            {
                Catalog.Elements[PdfCatalog.Keys.Version] = declared;
                Catalog.IsDirty = catalogChanged;
            }

            writer?.Stream.Flush();
            // DO NOT CLOSE WRITER HERE
        }
    }

    private void EnsureHasPages()
    {
        if (_pages != null && _pages.Count != 0)
            return;

        if (_outStream != null)
        {
            // Give feedback if the wrong constructor was used.
            throw new InvalidOperationException(
                "Cannot save a PDF document with no pages. Do not use \"public PdfDocument(Stream outputStream)\" if you want to open an existing PDF document from a file or stream; use PdfReader.Open() for that purpose.");
        }

        throw new InvalidOperationException("Cannot save a PDF document with no pages.");
    }

    /// <summary>
    /// Gives the document a classic trailer and adds or removes its <c>/Encrypt</c> entry, and
    /// answers whether the document is to be encrypted.
    /// </summary>
    private bool PrepareTrailerForSave()
    {
        // HACK: Remove XRefTrailer
        if (_trailer is PdfCrossReferenceStream crossReferenceStream)
        {
            // HACK^2: Preserve the SecurityHandler.
            var securityHandler = _securitySettings.SecurityHandler;
            _trailer = new PdfTrailer(crossReferenceStream) { _securityHandler = securityHandler };
        }

        // An incremental save leaves the offset of the original's last section here, and a file
        // written whole has no section before its own.
        _trailer.Elements.Remove(PdfTrailer.Keys.Prev);

        var encrypt = _securitySettings.EncryptsOnSave;
        if (!encrypt)
        {
            _trailer.Elements.Remove(PdfTrailer.Keys.Encrypt);
            return false;
        }

        var handler = _securitySettings.SecurityHandler;
        if (handler.Reference == null)
            _irefTable.Add(handler);
        else
            Debug.Assert(_irefTable.Contains(handler.ObjectID));
        _trailer.Elements[PdfTrailer.Keys.Encrypt] = _securitySettings.SecurityHandler.Reference;
        return true;
    }

    private void WriteWithCrossReferenceStream(PdfWriter writer)
    {
        // A cross-reference stream is a PDF 1.5 construct, so a file that has one may not
        // announce itself as anything earlier. Raised on the field rather than the property:
        // the property refuses a document that cannot be modified, and by here the decision
        // to write has already been taken.
        PdfVersionRequirements.Require(this, 15);

        writer.WriteFileHeader(this);

        // The object streams and the cross-reference stream are added to the table to be numbered,
        // and are about this one file alone. Left there, a document that is not compacted on save
        // would write them again in its next revision or its next full save.
        var highestOfDocument = _irefTable.MaxObjectNumber;
        try
        {
            var startxref = PdfCrossReferenceStreamWriter.WriteBody(this, writer);
            writer.WriteEof(startxref);
        }
        finally
        {
            _irefTable.RemoveNumberedAfter(highestOfDocument);
        }
    }

    /// <summary>
    /// Every object a file written whole holds, in the order of their numbers: all of them, but for
    /// the object streams and cross-reference streams of the file a document open for appending was
    /// read from.
    /// </summary>
    /// <remarks>
    /// Those describe the revisions of that file and nothing in this one, and an object stream holds
    /// the objects in it as they were before any change. They stay in the table, because their
    /// numbers are still taken in the file <see cref="SaveIncremental"/> appends to.
    /// <para>
    /// The name is asked for rather than the class. The reader makes a <see cref="PdfObjectStream"/>
    /// of whatever has the number an entry gives, and a later revision may have given the number of
    /// an old object stream to something the document uses.
    /// </para>
    /// </remarks>
    internal PdfReference[] ReferencesForFullSave()
    {
        var references = _irefTable.AllReferences;
        return _originalBytes == null
            ? references
            : Array.FindAll(references, iref => iref.Value is not PdfDictionary { Stream: not null } dictionary
                || dictionary.Elements.GetNameOrEmpty(PdfObjectStream.Keys.Type) is not ("/ObjStm" or "/XRef"));
    }

    private void WriteWithCrossReferenceTable(PdfWriter writer)
    {
        writer.WriteFileHeader(this);
        var references = ReferencesForFullSave();
        foreach (var iref in references)
        {
            iref.Position = writer.Position;
            iref.Value.WriteObject(writer);
        }

        var startxref = writer.Position;
        var size = PdfCrossReferenceTable.WriteObject(writer, references);
        writer.WriteRaw("trailer\n");
        _trailer.Elements.SetInteger("/Size", size);
        _trailer.WriteObject(writer);
        writer.WriteEof(startxref);
    }

    /// <summary>
    /// Dispatches PrepareForSave to the objects that need it.
    /// </summary>
    internal override void PrepareForSave()
    {
        RemoveDefaultMetadata();
        _structure?.Destinations.TakeBack();

        var info = Info;

        StampCreatorAndProducer(info);

        // Stamp a document opened for modification with the time it was written. This used to be
        // done when the document was opened, which meant that reading one to look at its dates
        // changed the very date being looked at, whether or not anything was ever written. Set the
        // element rather than the property, so that saving twice stamps twice and neither save is
        // taken for a date the caller chose.
        // IsImported tells a document PdfReader opened from a newly created one, which shares the
        // default open mode of Modify and is dated by its creation date alone, as it always was.
        if (IsImported && _openMode == PdfDocumentOpenMode.Modify && !info.ModificationDateIsTheCallersOwn)
            info.Elements.SetDateTime(PdfDocumentInformation.Keys.ModDate, GlobalTimeSettings.Now);

        // Prepare used fonts. A CIDFont subset asks Metadata.PdfConformanceWriter.RequiresCidSet
        // whether the profile claimed wants a /CIDSet, rather than reading Options.Conformance
        // itself — so this may run before or after the conformance writer below without either one
        // caring, both reading the same caller-set property rather than anything the other computes.
        _fontTable?.PrepareForSave();

        // Written now rather than as they were named, because a destination points at a page and
        // a page has no object number to point at until the document is being saved.
        _namedDestinations?.PrepareForSave();

        // Let catalog do the rest.
        Catalog.PrepareForSave();

        // Before the metadata, because a document that is tagged says so in its XMP as well as in
        // its catalog, and before Compact, because the tree's objects reach the catalog only once
        // this has hung them there.
        if (IsTagged)
            Structure.PrepareForSave();

        // After the information dictionary is settled and before anything is compacted away: the
        // XMP packet is built from that dictionary and has to agree with it, and the objects it
        // adds are reachable from the catalog, so Compact leaves them alone.
        Metadata.PdfConformanceWriter.PrepareForSave(this);

        // After everything that can raise the version.
        RequiredAppearances.Prepare(this);
        foreach (var font in StandardFonts)
            font.Prepare();

        // Last of all, once every font has been subset and every object this document builds for
        // itself has been written into: comparing a font before its subset is taken would find two
        // empty programs equal. Before Compact, which is what drops the copies nothing refers to.
        if (Options.DeduplicateResources)
            PdfResourceDeduplicator.Deduplicate(this);

        // Neither of these may happen on the way to an incremental save. Renumbering would make
        // every appended definition shadow the wrong object, and compacting would drop objects that
        // are still in the file being appended to — losing track of numbers that remain taken
        // rather than freeing them.
        if (_originalBytes != null)
            return;

        // Remove all unreachable objects (e.g. from deleted pages)
        var removed = _irefTable.Compact();
        if (removed != 0)
            Debug.WriteLine("PrepareForSave: Number of deleted unreachable objects: " + removed);
        _irefTable.Renumber();
    }

    private static void StampCreatorAndProducer(PdfDocumentInformation info)
    {
        var infoCreator = VersionInfo.Producer;

        // Set Creator if value is undefined.
        if (info.Elements[PdfDocumentInformation.Keys.Creator] == null)
            info.Creator = infoCreator;

        // Keep original producer if file was imported.
        var producer = info.Producer;
        if (producer.Length == 0)
            producer = infoCreator;
        // Prevent endless concatenation if file is edited with PDFsharp more than once.
        else if (!producer.StartsWith(VersionInfo.Title))
            producer = infoCreator + " (Original: " + producer + ")";

        info.Elements.SetString(PdfDocumentInformation.Keys.Producer, producer);
    }

    /// <summary>
    /// Determines whether the document can be saved, and if not, why.
    /// </summary>
    public PdfSaveCheck CanSave()
    {
        return SecuritySettings.CanSave();
    }

    /// <summary>
    /// Determines whether the document can be saved.
    /// </summary>
    /// <param name="message">Set to why the document cannot be saved; left as it was when it can.</param>
    [Obsolete("Use CanSave(), which answers with the reason as well.")]
    public bool CanSave(ref string message)
    {
        var check = CanSave();
        if (!check.CanSave)
            message = check.Reason;

        return check.CanSave;
    }

    /// <summary>
    /// Gets the document options used for saving the document.
    /// </summary>
    public PdfDocumentOptions Options
    {
        get
        {
            field ??= new PdfDocumentOptions();
            return field;
        }
    }

    /// <summary>
    /// Gets PDF specific document settings.
    /// </summary>
    public PdfDocumentSettings Settings
    {
        get
        {
            field ??= new PdfDocumentSettings();
            return field;
        }
    }

    /// <summary>
    /// NYI Indicates whether large objects are written immediately to the output stream to relieve
    /// memory consumption.
    /// </summary>
    internal static bool EarlyWrite
    {
        get { return false; }
    }

    /// <summary>
    /// Gets or sets a hook called with the XMP metadata packet just before it is written, for
    /// anything the built-in schemas do not cover.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The packet is built from the information dictionary at save time rather than kept beside it,
    /// so that the two cannot drift apart and have a validator notice. That leaves nowhere for a
    /// caller to reach it, which is what this is for: a PDF/UA identifier, a ZUGFeRD extension
    /// schema, or a namespace nobody has thought of, added through
    /// <see cref="Metadata.XmpMetadata.AdditionalDescriptions"/>. Each entry there is written
    /// verbatim and has to be well-formed XML that an XMP parser can read in the packet; a save
    /// refuses one that is not.
    /// </para>
    /// <para>
    /// Kept for compatibility, and it is a single slot: assigning it replaces whatever was there
    /// before. A caller who does not know whether another component has already claimed it — an
    /// extension package such as <c>PdfPinata.EInvoice</c>, in particular — should call
    /// <see cref="AddMetadataContributor"/> instead, which cannot replace anyone else's contribution.
    /// Both are invoked, this one first.
    /// </para>
    /// </remarks>
    public Action<Metadata.XmpMetadata> CustomizeMetadata { get; set; }

    /// <summary>
    /// Registers a hook called with the XMP metadata packet just before it is written, alongside
    /// every other one already registered rather than in place of it.
    /// </summary>
    /// <remarks>
    /// <see cref="CustomizeMetadata"/> is a single assignable delegate, which is the wrong shape for
    /// something several independent packages may each want to contribute to: whichever assigns it
    /// last silently drops what an earlier one wrote, and the order two callers happen to run in
    /// becomes a hidden rule neither of them can see. This has no such ordering to get wrong — a
    /// caller who registers a contributor is guaranteed it runs alongside every other one, whatever
    /// else the document is already carrying and whatever registers after it.
    /// </remarks>
    public void AddMetadataContributor(Action<Metadata.XmpMetadata> contributor)
    {
        ArgumentNullException.ThrowIfNull(contributor);

        (_metadataContributors ??= []).Add(contributor);
    }

    /// <summary>
    /// Calls <see cref="CustomizeMetadata"/> and every contributor registered through
    /// <see cref="AddMetadataContributor"/>, in the order each was added.
    /// </summary>
    internal void InvokeMetadataContributors(Metadata.XmpMetadata metadata)
    {
        CustomizeMetadata?.Invoke(metadata);

        if (_metadataContributors == null)
            return;

        foreach (var contributor in _metadataContributors)
            contributor(metadata);
    }

    private List<Action<Metadata.XmpMetadata>> _metadataContributors;

    /// <summary>
    /// Raised after a page has been placed in the page tree - added, inserted, placed, imported,
    /// duplicated, or one of a range inserted - with the page and where it now is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The page is in the tree and the count is updated when this is raised, so a handler sees the
    /// document as it now is. A page created by <see cref="AddPage()"/> still has the default size
    /// when this is raised - a caller sets its size afterwards, and PinataLayout does - so a handler
    /// that draws on the page belongs on <see cref="PageGraphicsCreated"/> instead, which is raised
    /// when somebody is ready to draw.
    /// </para>
    /// <para>
    /// A handler that adds a page raises this again, from inside itself: nothing here guards
    /// against it, so a handler that adds a page for every page added never returns.
    /// <see cref="PdfPages.MovePage"/> raises nothing, since no page arrives or leaves.
    /// </para>
    /// </remarks>
    public event EventHandler<PdfPageEventArgs> PageAdded;

    /// <summary>
    /// Raised after a page has been taken out of the page tree, with the page and where it was.
    /// </summary>
    public event EventHandler<PdfPageEventArgs> PageRemoved;

    /// <summary>
    /// Raised when <see cref="XGraphics.FromPdfPage(PdfPage)"/> or any of its overloads has made a
    /// drawing surface for one of this document's pages, before the surface is handed to whoever
    /// asked for it - which is where a running head, a footer or a watermark is drawn once for
    /// every page, however the page is drawn.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a handler draws goes into the content before the caller's, so it lies underneath - with
    /// <see cref="XGraphicsPdfPageOptions.Append"/>, the default, after anything the page already
    /// had and before what the caller is about to draw. The handler draws inside a saved graphics
    /// state, so a transform or clip it leaves set does not reach the caller. Raised once per
    /// surface, so a page drawn on twice is decorated twice.
    /// </para>
    /// <para>
    /// A handler may not ask for another surface for the same page: a page has one at a time, and
    /// <see cref="XGraphics.FromPdfPage(PdfPage)"/> throws. If a handler throws, the surface is
    /// disposed and the exception reaches the caller.
    /// </para>
    /// <para>
    /// <b>Tagged documents.</b> PinataLayout tags what it draws, and content drawn outside a marked
    /// sequence is neither structure nor artifact - which PDF/UA forbids, and which a reader reading
    /// aloud reads in the wrong place. A header or a watermark is decoration, so a handler for a
    /// tagged document should draw it inside <see cref="XGraphics.BeginArtifact"/>. Nothing here does
    /// that for it: this library cannot tell a watermark from a heading.
    /// </para>
    /// </remarks>
    public event EventHandler<PdfPageGraphicsEventArgs> PageGraphicsCreated;

    internal bool HasPageGraphicsCreatedHandlers => PageGraphicsCreated != null;

    internal bool HasPageRemovedHandlers => PageRemoved != null;

    internal void OnPageAdded(PdfPage page, int index) =>
        PageAdded?.Invoke(this, new PdfPageEventArgs(page, index));

    internal void OnPageRemoved(PdfPage page, int index) =>
        PageRemoved?.Invoke(this, new PdfPageEventArgs(page, index));

    internal void OnPageGraphicsCreated(PdfPage page, XGraphics graphics) =>
        PageGraphicsCreated?.Invoke(this, new PdfPageGraphicsEventArgs(page, graphics));

    /// <summary>
    /// Claims an archival profile for this document, and checks immediately what the claim can be
    /// held to right now: that the document has a title, is not encrypted, its colour mode can be
    /// described, that nothing has already pushed the version past what that profile allows, which is
    /// PDF 1.4 for PDF/A-1 and anything before PDF 2.0 for the later parts, and — for an <c>A</c>
    /// level — that the document is already tagged. Refuses rather than sets the claim when one of
    /// those is not yet true, so the mistake is found where it was made rather than discovered later
    /// at <see cref="Save(Stream)"/>.
    /// </summary>
    /// <remarks>
    /// What cannot be settled by looking at the document now — chiefly, whether it carries an
    /// attachment PDF/A-3 alone may hold — is not checked here, because a caller may legitimately add
    /// one afterwards; that stays a <see cref="Save(Stream)"/>-time rule, kept exactly as it was.
    /// Setting <see cref="PdfDocumentOptions.Conformance"/> directly still works and is still
    /// enforced at <see cref="Save(Stream)"/> — this is an earlier door onto the same enforcement, not
    /// a replacement for it.
    /// </remarks>
    public void ClaimConformance(PdfAConformance conformance)
    {
        Metadata.PdfConformanceWriter.CheckClaimable(this, conformance);
        Metadata.PdfConformanceWriter.CheckVersionAgainstProfile(this, conformance);
        Options.Conformance = conformance;
    }

    /// <summary>
    /// Gets the structure tree of this document, creating it on first use.
    /// </summary>
    /// <remarks>
    /// Asking for this is what makes a document tagged. A document that never does is written
    /// exactly as it was before — no structure tree, no <c>/MarkInfo</c>, and not one extra byte.
    /// </remarks>
    public Structure.PdfStructureBuilder Structure => _structure ??= new Structure.PdfStructureBuilder(this);

    private Structure.PdfStructureBuilder _structure;

    /// <summary>
    /// Gets the files this document carries, and the way to attach one.
    /// </summary>
    /// <remarks>
    /// Reading this changes nothing about the document — it looks at the catalog rather than
    /// building anything — so a document that never attaches a file is written exactly as it was
    /// before. Attaching one lists it in both places an attachment belongs: see
    /// <see cref="Advanced.PdfAttachments"/> for why both are needed, and note that only PDF/A-3
    /// among the archival profiles may carry one at all.
    /// </remarks>
    public PdfAttachments Attachments => field ??= new PdfAttachments(this);

    /// <summary>
    /// Gets a value indicating whether anything has been tagged, without creating a structure tree
    /// by asking.
    /// </summary>
    internal bool IsTagged => _structure != null;

    /// <summary>
    /// Gets the structure builder if anything has been tagged, and null if not, without creating a
    /// structure tree by asking.
    /// </summary>
    internal Structure.PdfStructureBuilder TaggedStructure => _structure;

    /// <summary>
    /// Gets or sets the PDF version number. Return value 14 e.g. means PDF 1.4 / Acrobat 5 etc.
    /// Return value 20 means PDF 2.0. A document read from a file reports the later of its header's
    /// version and its catalog's <c>/Version</c>, except one opened <see cref="PdfDocumentOpenMode.Lazy"/>,
    /// which reads no object when it opens and so reports the header's.
    /// </summary>
    /// <remarks>
    /// A feature that needs a later version raises this, and one that needs PDF 2.0, such as a
    /// <see cref="PdfUAConformance.PdfUA2"/> claim, raises it to 20. At 20 a tagged document is
    /// written with the structure types of PDF 2.0, and neither a PDF/A-1, 2 or 3 profile nor
    /// <see cref="PdfUAConformance.PdfUA1"/> can be claimed.
    /// </remarks>
    public int Version
    {
        get { return _version; }
        set
        {
            EnsureCanModify("setting the PDF version");
            if (value is < 12 or > 17 && value != 20)
                throw new ArgumentException(PSSR.InvalidVersionNumber, nameof(value));
            _version = value;
        }
    }

    internal int _version;

    /// <summary>
    /// The version the file declared when it was read: the later of its header's and its catalog's
    /// <c>/Version</c>. An incremental save declares <see cref="Version"/> only when it is later.
    /// </summary>
    internal int _declaredVersion;

    /// <summary>
    /// Gets the number of pages in the document.
    /// </summary>
    /// <remarks>
    /// There was a second way of counting here, taken when <see cref="CanModify"/> was false and
    /// labelled "PdfOpenMode is InformationOnly": it read <c>/Count</c> off the page tree root
    /// instead of walking the tree. <see cref="CanModify"/> answered true unconditionally, so no
    /// document ever took it. Making that guard live would have taken it for the first time, in a
    /// branch nothing had ever exercised - and needlessly, because every open mode reads the file
    /// in full and builds the page tree. One way of counting is enough.
    /// </remarks>
    public int PageCount
    {
        get { return Pages.Count; }
    }

    /// <summary>
    /// Gets the file size of the document.
    /// </summary>
    public long FileSize { get; internal set; }

    /// <summary>
    /// Gets the full qualified file name if the document was read form a file, or an empty string otherwise.
    /// </summary>
    public string FullPath { get; internal set; } = string.Empty;

    /// <summary>
    /// Gets a Guid that uniquely identifies this instance of PdfDocument.
    /// </summary>
    public Guid Guid { get; } = Guid.NewGuid();

    internal DocumentHandle Handle
    {
        get
        {
            if (field == null)
                field = new DocumentHandle(this);
            return field;
        }
    }

    /// <summary>
    /// Returns a value indicating whether the document was newly created or opened from an existing document.
    /// Returns true if the document was opened with the PdfReader.Open function, false otherwise.
    /// </summary>
    public bool IsImported
    {
        get { return (_state & DocumentState.Imported) != 0; }
    }

    /// <summary>
    /// Returns a value indicating whether the document is read only or can be modified.
    /// </summary>
    public bool IsReadOnly
    {
        get
        {
            return _openMode != PdfDocumentOpenMode.Modify
                   && _openMode != PdfDocumentOpenMode.Append;
        }
    }

    internal static Exception DocumentNotImported()
    {
        return new InvalidOperationException("Document not imported.");
    }

    /// <summary>
    /// Gets information about the document.
    /// </summary>
    public PdfDocumentInformation Info
    {
        get
        {
            field ??= _trailer.Info;
            return field;
        }
    }

    /// <summary>
    /// This function is intended to be undocumented.
    /// </summary>
    public PdfCustomValues CustomValues
    {
        get
        {
            field ??= PdfCustomValues.Get(Catalog.Elements);
            return field;
        }
        set
        {
            if (value != null)
                throw new ArgumentException("Only null is allowed to clear all custom values.");
            PdfCustomValues.Remove(Catalog.Elements);
            field = null;
        }
    }

    /// <summary>
    /// Get the pages dictionary.
    /// </summary>
    public PdfPages Pages
    {
        get
        {
            _pages ??= Catalog.Pages;
            return _pages;
        }
    }

    private PdfPages _pages; // never changes if once created

    /// <summary>
    /// Gets or sets a value specifying the page layout to be used when the document is opened.
    /// </summary>
    public PdfPageLayout PageLayout
    {
        get { return Catalog.PageLayout; }
        set
        {
            EnsureCanModify("setting the page layout");
            Catalog.PageLayout = value;
        }
    }

    /// <summary>
    /// Gets or sets a value specifying how the document should be displayed when opened.
    /// </summary>
    public PdfPageMode PageMode
    {
        get { return Catalog.PageMode; }
        set
        {
            EnsureCanModify("setting the page mode");
            Catalog.PageMode = value;
        }
    }

    /// <summary>
    /// Gets the viewer preferences of this document.
    /// </summary>
    public PdfViewerPreferences ViewerPreferences
    {
        get { return Catalog.ViewerPreferences; }
    }

    /// <summary>
    /// Gets the root of the outline (or bookmark) tree.
    /// </summary>
    public PdfOutlineCollection Outlines
    {
        get { return Catalog.Outlines; }
    }

    /// <summary>
    /// Gets the page labels of the document: what a reader shows for a page instead of its
    /// position, so that front matter can be numbered i, ii, iii while the body starts again
    /// at 1. A document with no labels reads as having none rather than being given any.
    /// </summary>
    public PdfPageLabels PageLabels
    {
        get { return field ??= new PdfPageLabels(this); }
    }

    /// <summary>
    /// Get the AcroForm dictionary.
    /// </summary>
    public PdfAcroForm AcroForm
    {
        get { return Catalog.AcroForm; }
    }

    /// <summary>
    /// Gets this document's interactive form, making one and putting it in the catalogue if there
    /// is not one yet.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The way in to authoring a form. <see cref="AcroForm"/> only reads, and every constructor
    /// under <c>PdfPinata.Pdf.AcroForms</c> used to be internal, so a caller who wanted to
    /// <em>make</em> a form had to assemble ISO 32000-1 section 12.7 out of raw dictionaries.
    /// </para>
    /// <para>
    /// A getter that creates would be a trap - reading a property would write an interactive form
    /// into every document that asked whether it had one - so this is a method and
    /// <see cref="AcroForm"/> is left answering null.
    /// </para>
    /// </remarks>
    public PdfAcroForm GetOrCreateAcroForm()
    {
        EnsureCanModify("creating an interactive form");

        var form = Catalog.AcroForm;
        if (form == null)
        {
            form = new PdfAcroForm(this);
            Internals.AddObject(form);
            Catalog.Elements.SetReference(PdfCatalog.Keys.AcroForm, form);
        }

        return form;
    }

    /// <summary>
    /// Gets or sets the default language of the document.
    /// </summary>
    public string Language
    {
        get { return Catalog.Language; }
        set
        {
            EnsureCanModify("setting the document language");
            Catalog.Language = value;
        }
    }

    /// <summary>
    /// Gets the security settings of this document.
    /// </summary>
    public PdfSecuritySettings SecuritySettings
    {
        get { return _securitySettings ??= new PdfSecuritySettings(this); }
    }

    internal PdfSecuritySettings _securitySettings;

    /// <summary>
    /// Gets the document font table that holds all fonts used in the current document.
    /// </summary>
    internal PdfFontTable FontTable
    {
        get { return _fontTable ??= new PdfFontTable(this); }
    }

    private PdfFontTable _fontTable;

    /// <summary>
    /// The fonts page rendering has read from this document, kept so that each is read once
    /// however many pages are rendered.
    /// </summary>
    internal Rendering.RenderFontCache RenderFontCache => _renderFontCache ??= new Rendering.RenderFontCache();

    private Rendering.RenderFontCache _renderFontCache;

    /// <summary>
    /// The ICC profiles page rendering has read from this document for one colour management, and
    /// the converters made of them. A render given another colour management starts another.
    /// </summary>
    internal Rendering.RenderColorCache RenderColorCacheFor(Rendering.PageColorManagement management)
    {
        if (!ReferenceEquals(_renderColorCache?.Management, management))
            _renderColorCache = new Rendering.RenderColorCache(management, this);
        return _renderColorCache;
    }

    private Rendering.RenderColorCache _renderColorCache;

    /// <summary>The font caches text extraction and image placement read this document's pages with.</summary>
    internal Rendering.RenderFontCachePool ReadFontCaches =>
        LazyInitializer.EnsureInitialized(ref _readFontCaches);

    private Rendering.RenderFontCachePool _readFontCaches;

    /// <summary>
    /// Gets the document image table that holds all images used in the current document.
    /// </summary>
    internal PdfImageTable ImageTable
    {
        get
        {
            _imageTable ??= new PdfImageTable(this);
            return _imageTable;
        }
    }

    private PdfImageTable _imageTable;

    /// <summary>
    /// Gets the document form table that holds all form external objects used in the current document.
    /// </summary>
    internal PdfFormXObjectTable FormTable
    {
        get { return _formTable ??= new PdfFormXObjectTable(this); }
    }

    private PdfFormXObjectTable _formTable;

    /// <summary>
    /// Gets the document ExtGState table that holds all form state objects used in the current document.
    /// </summary>
    internal PdfExtGStateTable ExtGStateTable
    {
        get { return field ??= new PdfExtGStateTable(this); }
    }

    /// <summary>
    /// Gets the document table of the Separation colour spaces its spot colours are painted in.
    /// </summary>
    internal PdfSpotColorTable SpotColorTable => field ??= new PdfSpotColorTable(this);

    /// <summary>
    /// Gets the PdfCatalog of the current document.
    /// </summary>
    internal PdfCatalog Catalog
    {
        get { return field ??= _trailer.Root; }
    }

    /// <summary>
    /// Gets the named destinations of this document - places in it that can be linked to by name
    /// rather than by page number.
    /// </summary>
    public PdfNamedDestinationTable NamedDestinations
    {
        get { return _namedDestinations ??= new PdfNamedDestinationTable(this); }
    }

    private PdfNamedDestinationTable _namedDestinations;

    /// <summary>
    /// Gets the PdfInternals object of this document, that grants access to some internal structures
    /// which are not part of the public interface of PdfDocument.
    /// </summary>
    public new PdfInternals Internals
    {
        get { return field ??= new PdfInternals(this); }
    }

    /// <summary>
    /// Creates a new page, <b>appends it to this document</b>, and returns it.
    /// Depending of the IsMetric property of the current region the page size is set to
    /// A4 or Letter respectively. If this size is not appropriate it should be changed before
    /// any drawing operations are performed on the page.
    /// <para>
    /// The page returned is already part of this document. Do not pass it to
    /// <see cref="AddPage(PdfPage, AnnotationCopyingType)"/> or
    /// <see cref="InsertPage(int, PdfPage, AnnotationCopyingType)"/> afterwards - that places
    /// the same page twice and throws. Draw on the page returned here instead.
    /// </para>
    /// <para>
    /// To build a page before deciding where it goes, use <c>new PdfPage(document)</c>, which
    /// creates a drawable page without adding it to the page tree, and place it later with
    /// <see cref="PlacePage"/>.
    /// </para>
    /// </summary>
    [MustUseReturnValue]
    public PdfPage AddPage()
    {
        return Catalog.Pages.Add();
    }

    /// <summary>
    /// Adds the specified page to this document. If the page is from an external document,
    /// it is imported to this document. In this case the returned page is not the same
    /// object as the specified one.
    /// <para>
    /// <b>Always use the value returned</b> rather than the page passed in: whether the two are
    /// the same object depends on which document owned the page, which is not visible at the
    /// call site. Prefer <see cref="ImportPage"/> or <see cref="PlacePage"/>, which each do one
    /// of those two things and say which in their name.
    /// </para>
    /// </summary>
    [MustUseReturnValue]
    public PdfPage AddPage(PdfPage page, AnnotationCopyingType annotationCopying = AnnotationCopyingType.ShallowCopy)
    {
        return Catalog.Pages.Add(page, annotationCopying);
    }

    /// <summary>
    /// Creates a new page, <b>inserts it in this document</b> at the specified position, and
    /// returns it. The page returned is already part of this document - draw on it rather than
    /// passing it to another Add or Insert call.
    /// </summary>
    [MustUseReturnValue]
    public PdfPage InsertPage(int index)
    {
        return Catalog.Pages.Insert(index);
    }

    /// <summary>
    /// Inserts the specified page in this document. If the page is from an external document,
    /// it is imported to this document. In this case the returned page is not the same
    /// object as the specified one.
    /// <para>
    /// <b>Always use the value returned</b> rather than the page passed in: whether the two are
    /// the same object depends on which document owned the page, which is not visible at the
    /// call site. Prefer <see cref="ImportPage"/> or <see cref="PlacePage"/>, which each do one
    /// of those two things and say which in their name.
    /// </para>
    /// </summary>
    [MustUseReturnValue]
    public PdfPage InsertPage(int index, PdfPage page,
        AnnotationCopyingType annotationCopying = AnnotationCopyingType.ShallowCopy)
    {
        return Catalog.Pages.Insert(index, page, annotationCopying);
    }

    /// <summary>
    /// Places a page this document already owns but has not yet added to the page tree, and
    /// returns that same page object.
    /// <para>
    /// This is the counterpart of <c>new PdfPage(document)</c>: create a page, draw on it, then
    /// place it where you want it. Unlike <see cref="AddPage(PdfPage, AnnotationCopyingType)"/>
    /// the page returned is always the page passed in, and a page from another document is
    /// rejected rather than silently imported.
    /// </para>
    /// </summary>
    /// <param name="index">The position to place the page at.</param>
    /// <param name="page">A page owned by this document that is not yet placed.</param>
    public PdfPage PlacePage(int index, PdfPage page)
    {
        return Catalog.Pages.Place(index, page);
    }

    /// <summary>
    /// Imports a page from another document and returns the imported copy, which is always a
    /// different object from the page passed in.
    /// <para>
    /// Unlike <see cref="AddPage(PdfPage, AnnotationCopyingType)"/> this always copies, so the
    /// return value never aliases the argument. A page this document already owns is rejected.
    /// The source document must be opened with <see cref="PdfDocumentOpenMode.Import"/> or
    /// <see cref="PdfDocumentOpenMode.Lazy"/>.
    /// </para>
    /// </summary>
    /// <param name="index">The position to place the imported copy at.</param>
    /// <param name="page">A page belonging to another document.</param>
    /// <param name="annotationCopying">Annotation copying action, by default annotations are copied shallowly.</param>
    [MustUseReturnValue]
    public PdfPage ImportPage(int index, PdfPage page,
        AnnotationCopyingType annotationCopying = AnnotationCopyingType.ShallowCopy)
    {
        return Catalog.Pages.Import(index, page, annotationCopying);
    }

    /// <summary>
    /// Adds a second page showing the content of an existing page of this document, and
    /// returns the new page.
    /// <para>
    /// The duplicate shares the content stream of the source rather than copying its bytes, so
    /// the file does not grow by the size of the page, but it gets a resource dictionary of its
    /// own so that later drawing on either page does not affect the other. Annotations are not
    /// carried over, because an annotation names the page that owns it.
    /// </para>
    /// </summary>
    /// <param name="sourceIndex">The index of the page to duplicate.</param>
    /// <param name="index">The index to place the duplicate at.</param>
    [MustUseReturnValue]
    public PdfPage DuplicatePage(int sourceIndex, int index)
    {
        return Catalog.Pages.Duplicate(sourceIndex, index);
    }

    /// <summary>
    /// Moves a page within the page sequence of this document.
    /// </summary>
    /// <param name="oldIndex">The page index before this operation.</param>
    /// <param name="newIndex">The page index after this operation.</param>
    public void MovePage(int oldIndex, int newIndex)
    {
        Catalog.Pages.MovePage(oldIndex, newIndex);
    }

    /// <summary>
    /// Marks the acroform fields readonly
    /// </summary>
    public void MakeAcroFormsReadOnly()
    {
        var form = AcroForm;
        if (form == null)
            return;

        foreach (var field in form.Fields)
            field.ReadOnly = true;
    }

    /// <summary>
    /// Drops from each page the resources it does not draw with.
    /// <para>
    /// Pages of a document commonly share one resource dictionary naming every font and image in
    /// it, whether or not a given page draws with them. Importing such a page brings all of them
    /// along, which is why splitting a document into one file per page can give every file the
    /// weight of the whole document. Call this on the document that is about to be saved.
    /// </para>
    /// <para>
    /// A page whose content cannot be read in full is left as it stands, so this never drops a
    /// resource a page turns out to need.
    /// </para>
    /// </summary>
    public void PruneUnusedResources()
    {
        foreach (var page in Pages)
            PdfResourcePruner.Prune(page);
    }

    /// <summary>
    /// Changes every page of this document to the size given, moving what is drawn on each page
    /// into the new size rather than cropping it, and moving the annotations and the destinations
    /// that point at each page along with the content.
    /// </summary>
    /// <param name="size">The size the pages are to become.</param>
    /// <param name="orientation">Which way round that size goes.</param>
    /// <param name="options">
    /// How the content is to be fitted into the new size. Null fits each page in whole, centred.
    /// Turn on <see cref="PageResizeOptions.AutoRotate"/> to normalise a document of mixed
    /// orientation without shrinking the pages that are the other way round.
    /// </param>
    /// <remarks>
    /// Prefer this to calling <see cref="PdfPage.Resize(PageSize, PageOrientation, PageResizeOptions)"/>
    /// on each page in turn. Finding the destinations that point at a page means walking the whole
    /// document, and this walks it once for all the pages rather than once for each of them.
    /// </remarks>
    public void ResizePages(PageSize size, PageOrientation orientation = PageOrientation.Portrait,
        PageResizeOptions options = null)
    {
        if (!Enum.IsDefined(size))
            throw new InvalidEnumArgumentException(nameof(size), (int)size, typeof(PageSize));

        PdfPageResizer.ResizeAll(this, PdfPage.SizeInPoints(size, orientation), size, options);
    }

    /// <summary>
    /// Changes every page of this document to a size in points, moving what is drawn on each page
    /// into the new size rather than cropping it.
    /// </summary>
    /// <param name="size">The size the pages are to become, in points, as the reader will see it.</param>
    /// <param name="options">How the content is to be fitted into the new size.</param>
    public void ResizePages(XSize size, PageResizeOptions options = null)
    {
        PdfPageResizer.ResizeAll(this, size, PageSize.Undefined, options);
    }

    /// <summary>
    /// Replaces images with identical content by a single shared XObject, so that a document which
    /// drew the same picture on many pages carries one copy of it. Images are matched by the MD5 of
    /// their stream, so only byte-identical ones are merged.
    /// </summary>
    /// <remarks>
    /// <see cref="PdfDocumentOptions.DeduplicateResources"/> does the same at save time for fonts,
    /// forms and every other resource as well, comparing whole objects rather than image bytes.
    /// </remarks>
    public void ConsolidateImages()
    {
        PdfImageConsolidator.Consolidate(Pages);
    }

    /// <summary>
    /// Gets the security handler.
    /// </summary>
    public PdfStandardSecurityHandler SecurityHandler
    {
        get { return _trailer.SecurityHandler; }
    }

    internal PdfTrailer _trailer;
    internal PdfCrossReferenceTable _irefTable;
    internal Stream _outStream;

    // Imported Document
    internal Lexer _lexer;

    /// <summary>
    /// What a document opened with <see cref="PdfDocumentOpenMode.Lazy"/> reads its objects from,
    /// and null in every other mode.
    /// </summary>
    internal LazyObjectSource _lazySource;

    /// <summary>
    /// The objects of the file that could not be read when it was opened, each with why, and each
    /// read as null instead. See <see cref="PdfInternals.UnreadableObjects"/>.
    /// </summary>
    internal readonly Dictionary<PdfObjectID, Exception> _unreadableObjects = [];

    internal Exception _crossReferenceRebuildReason;

    internal DateTime _creation;

    /// <summary>
    /// Occurs when the specified document is not used anymore for importing content.
    /// </summary>
    internal void OnExternalDocumentFinalized(DocumentHandle handle)
    {
        tls?.DetachDocument(handle);

        _formTable?.DetachDocument(handle);
    }

    /// <summary>
    /// Gets the ThreadLocalStorage object. It is used for caching objects that should created
    /// only once.
    /// </summary>
    internal static ThreadLocalStorage Tls
    {
        get { return tls ??= new ThreadLocalStorage(); }
    }

    [ThreadStatic] private static ThreadLocalStorage tls;

    /// <summary>
    /// A comparable, storable stand-in for "this document, weakly", so that the tables which
    /// remember an imported document do not keep it alive.
    /// <para>
    /// Identity is the document's own <see cref="Guid"/>. It used to be that Guid reformatted
    /// into a string, which is the same information said less directly and compared more
    /// slowly.
    /// </para>
    /// </summary>
    [DebuggerDisplay("(Id={Id}, alive={IsAlive})")]
    internal class DocumentHandle
    {
        public DocumentHandle(PdfDocument document)
        {
            _weakRef = new WeakReference<PdfDocument>(document);
            Id = document.Guid;
        }

        public bool IsAlive
        {
            get { return _weakRef.TryGetTarget(out _); }
        }

        public PdfDocument Target
        {
            get { return _weakRef.TryGetTarget(out var document) ? document : null; }
        }

        private readonly WeakReference<PdfDocument> _weakRef;

        private readonly Guid Id;

        public override bool Equals(object obj)
        {
            return obj is DocumentHandle handle && Id == handle.Id;
        }

        public override int GetHashCode()
        {
            return Id.GetHashCode();
        }

#pragma warning disable S3875 // A handle is equal to another by the document id it carries, and ThreadLocalStorage and PdfFormXObjectTable compare handles with ==.
        public static bool operator ==(DocumentHandle left, DocumentHandle right)
        {
            return left?.Equals(right) ?? ReferenceEquals(right, null);
        }
#pragma warning restore S3875

        public static bool operator !=(DocumentHandle left, DocumentHandle right)
        {
            return !(left == right);
        }
    }
}
