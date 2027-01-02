using System.Runtime.InteropServices;
using HarfBuzzSharp;

namespace PdfPinata.Test.Helpers;

/// <summary>
///   A HarfBuzz blob over a font file that stays where it is until the blob is disposed.
/// </summary>
/// <remarks>
///   <c>Blob.FromStream</c> gives HarfBuzz the address of a managed array and does not keep it pinned.
///   A face reads its tables as it needs them, so when the array moved first it found no tables, and
///   answered glyph 0 for every character.
/// </remarks>
internal static class FontBlob
{
    internal static Blob Of(byte[] fontFile)
    {
        var pin = GCHandle.Alloc(fontFile, GCHandleType.Pinned);
        return new Blob(pin.AddrOfPinnedObject(), fontFile.Length, MemoryMode.ReadOnly, pin.Free);
    }
}
