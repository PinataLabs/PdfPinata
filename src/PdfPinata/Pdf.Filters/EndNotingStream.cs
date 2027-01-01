using System.IO;

namespace PdfPinata.Pdf.Filters;

/// <summary>
/// Notes whether its reader asked for more than there is. An inflater asks for no more once it has
/// read the end of its stream, so one that did was given a stream that is cut off, which neither
/// inflater behind <see cref="ZlibCodec"/> reports.
/// </summary>
internal sealed class EndNotingStream(byte[] data) : MemoryStream(data)
{
    public bool ReadPastEnd { get; private set; }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = base.Read(buffer, offset, count);
        ReadPastEnd |= read == 0 && count > 0;
        return read;
    }
}
