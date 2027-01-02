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
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.IO;
using PdfPinata.Pdf.IO;

namespace PdfPinata.Pdf.Advanced;

/// <summary>
/// Provides access to the internal document data structures. This class prevents the public
/// interfaces from pollution with too much internal functions.
/// </summary>
public class PdfInternals
{
    internal PdfInternals(PdfDocument document)
    {
        _document = document;
    }

    private readonly PdfDocument _document;

    /// <summary>
    /// Gets or sets the first document identifier.
    /// </summary>
    public string FirstDocumentID
    {
        get => _document._trailer.GetDocumentID(0);
        set => _document._trailer.SetDocumentID(0, value);
    }

    /// <summary>
    /// Gets the first document identifier as GUID.
    /// </summary>
    public Guid FirstDocumentGuid => GuidFromBytes(_document._trailer.DocumentIDBytes(0));

    /// <summary>
    /// Gets or sets the second document identifier.
    /// </summary>
    public string SecondDocumentID
    {
        get => _document._trailer.GetDocumentID(1);
        set => _document._trailer.SetDocumentID(1, value);
    }

    /// <summary>
    /// Gets the second document identifier as GUID.
    /// </summary>
    public Guid SecondDocumentGuid => GuidFromBytes(_document._trailer.DocumentIDBytes(1));

    private static Guid GuidFromBytes(byte[] id) =>
        id.Length == 16 ? new Guid(Convert.ToHexString(id)) : Guid.Empty;

    /// <summary>
    /// The indirect objects of the file that could not be parsed, or whose position could not be
    /// found, when the document was opened with
    /// <see cref="PdfPinata.Pdf.IO.enums.PdfReadAccuracy.Moderate"/>, each with the exception that
    /// reading it threw. Each is read as null, as a reference to an object the file does not hold is.
    /// </summary>
    /// <remarks>
    /// Keyed by the number the file gives the object, which a document opened for
    /// <see cref="PdfPinata.Pdf.IO.PdfDocumentOpenMode.Modify"/> renumbers afterwards. Empty for a
    /// document opened with <see cref="PdfPinata.Pdf.IO.PdfDocumentOpenMode.Lazy"/>, which reads an
    /// object only when it is asked for and throws then.
    /// </remarks>
    public IReadOnlyDictionary<PdfObjectID, Exception> UnreadableObjects =>
        new ReadOnlyDictionary<PdfObjectID, Exception>(_document._unreadableObjects);

    /// <summary>
    /// Why the file's cross-reference table could not be read, when the document was opened with
    /// <see cref="PdfPinata.Pdf.IO.enums.PdfReadAccuracy.Moderate"/> and the table was rebuilt by
    /// scanning the file for object headers instead; null when the table was read from the file.
    /// </summary>
    /// <remarks>
    /// A rebuilt table finds each object where its last header in the file is, and the trailer in the
    /// last trailer dictionary or cross-reference stream that names a catalog. It cannot tell an
    /// object from text that only looks like one outside a stream, so what it finds is worth checking.
    /// </remarks>
    public Exception CrossReferenceRebuildReason => _document._crossReferenceRebuildReason;

    /// <summary>
    /// Gets the catalog dictionary.
    /// </summary>
    public PdfCatalog Catalog => _document.Catalog;

    /// <summary>
    /// Gets the ExtGStateTable object.
    /// </summary>
    public PdfExtGStateTable ExtGStateTable => _document.ExtGStateTable;

    /// <summary>
    /// Returns the object with the specified Identifier, or null, if no such object exists.
    /// </summary>
    public PdfObject GetObject(PdfObjectID objectId)
    {
        return _document._irefTable[objectId].Value;
    }

    /// <summary>
    /// Maps the specified external object to the substitute object in this document.
    /// Returns null if no such object exists.
    /// </summary>
    public PdfObject MapExternalObject(PdfObject externalObject)
    {
        var table = _document.FormTable;
        var iot = table.GetImportedObjectTable(externalObject.Owner);
        var reference = iot[externalObject.ObjectID];
        return reference == null ? null : reference.Value;
    }

    /// <summary>
    /// Returns the PdfReference of the specified object, or null, if the object is not in the
    /// document's object table.
    /// </summary>
    public static PdfReference GetReference(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return obj.Reference;
    }

    /// <summary>
    /// Gets the object identifier of the specified object.
    /// </summary>
    public static PdfObjectID GetObjectID(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return obj.ObjectID;
    }

    /// <summary>
    /// Gets the object number of the specified object.
    /// </summary>
    public static int GetObjectNumber(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return obj.ObjectNumber;
    }

    /// <summary>
    /// Gets the generation number of the specified object.
    /// </summary>
    public static int GenerationNumber(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return obj.GenerationNumber;
    }

    /// <summary>
    /// Gets all indirect objects ordered by their object identifier.
    /// </summary>
    public PdfObject[] GetAllObjects()
    {
        var irefs = _document._irefTable.AllReferences;
        var count = irefs.Length;
        var objects = new PdfObject[count];
        for (var idx = 0; idx < count; idx++)
            objects[idx] = irefs[idx].Value;
        return objects;
    }

    /// <summary>
    /// Creates the indirect object of the specified type, adds it to the document, and
    /// returns the object.
    /// </summary>
    /// <typeparam name="T">
    /// The type to make. It must declare a constructor taking a single <see cref="PdfDocument"/>,
    /// which may be non-public - most of the object model's are internal.
    /// </typeparam>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> declares no constructor taking a <see cref="PdfDocument"/>.
    /// </exception>
    /// <remarks>
    /// <para>
    /// This never worked. The constructor it invoked was a local assigned <c>null</c> and never
    /// assigned again, so the body was unreachable and every call answered <c>null</c> for every
    /// type - a <c>Debug.Assert</c> in a debug build, and silence in a release one, where the
    /// caller then met a <see cref="NullReferenceException"/> somewhere else entirely.
    /// </para>
    /// <para>
    /// The constructor is looked up the way the rest of the object model looks one up, in
    /// <c>PdfDictionary.DictionaryElements</c>: over the declared constructors rather than through
    /// <c>Type.GetConstructor</c>, because the one wanted is usually not public.
    /// </para>
    /// </remarks>
    public T CreateIndirectObject<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors)] T>()
        where T : PdfObject
    {
        ConstructorInfo ctorInfo = null;
        foreach (var candidate in typeof(T).GetTypeInfo().DeclaredConstructors)
        {
            var parameters = candidate.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType == typeof(PdfDocument))
            {
                ctorInfo = candidate;
                break;
            }
        }

        if (ctorInfo == null)
        {
            throw new InvalidOperationException(
                typeof(T).FullName + " cannot be created this way: it declares no constructor "
                + "taking a PdfDocument. Construct it yourself and hand it to AddObject instead.");
        }

        var result = (T)ctorInfo.Invoke([_document]);
        AddObject(result);
        return result;
    }

    /// <summary>
    /// Adds an object to the PDF document. This operation and only this operation makes the object
    /// an indirect object owned by this document.
    /// </summary>
    public void AddObject(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        if (obj.Owner == null)
            obj.Document = _document;
        else if (obj.Owner != _document)
            throw new InvalidOperationException("Object does not belong to this document.");

        // One read from inside another object stands there still.
        if (obj is PdfFileSpecification { IsIndirect: false } specification)
            _document.Attachments.MakeIndirect(specification);
        else
            _document._irefTable.Add(obj);
    }

    /// <summary>
    /// Removes an object from the PDF document.
    /// </summary>
    public void RemoveObject(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        if (obj.Reference == null)
            throw new InvalidOperationException("Only indirect objects can be removed.");
        if (obj.Owner != _document)
            throw new InvalidOperationException("Object does not belong to this document.");

        _document._irefTable.Remove(obj.Reference);
    }

    /// <summary>
    /// Returns an array containing the specified object as first element follows by its transitive
    /// closure. The closure of an object are all objects that can be reached by indirect references.
    /// The transitive closure is the result of applying the calculation of the closure to a closure
    /// as long as no new objects came along. This is e.g. useful for getting all objects belonging
    /// to the resources of a page.
    /// </summary>
    public PdfObject[] GetClosure(PdfObject obj)
    {
        return GetClosure(obj, int.MaxValue);
    }

    /// <summary>
    /// Returns an array containing the specified object as first element follows by its transitive
    /// closure limited by the specified number of iterations.
    /// </summary>
    public PdfObject[] GetClosure(PdfObject obj, int depth)
    {
        return Closure(obj, _document._irefTable.TransitiveClosure(obj, depth));
    }

    /// <summary>
    /// Returns an array containing the specified object as first element follows by its transitive
    /// closure, which stops at every object <paramref name="isBoundary"/> answers true for.
    /// </summary>
    internal PdfObject[] GetClosure(PdfObject obj, Func<PdfObject, bool> isBoundary)
    {
        return Closure(obj, _document._irefTable.TransitiveClosure(obj, isBoundary));
    }

    private static PdfObject[] Closure(PdfObject obj, PdfReference[] references)
    {
        var count = references.Length + 1;
        var objects = new PdfObject[count];
        objects[0] = obj;
        for (var idx = 1; idx < count; idx++)
            objects[idx] = references[idx - 1].Value;
        return objects;
    }

    /// <summary>
    /// Writes a PdfItem into the specified stream.
    /// </summary>
    // This function exists to keep PdfWriter and PdfItem.WriteObject internal.
    #pragma warning disable CA1822 // Public API: making it static would break every caller that reaches it through an instance.
    public void WriteObject(Stream stream, PdfItem item)
    {
        // Never write an encrypted object
        var writer = new PdfWriter(stream, null)
        {
            Options = PdfWriterOptions.OmitStream
        };
        item.WriteObject(writer);
    }
    #pragma warning restore CA1822

    /// <summary>
    /// The name of the custom value key.
    /// </summary>
    public string CustomValueKey = "/PdfPinata.CustomValue";
}
