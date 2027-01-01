using System;
using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using PdfPinata.Pdf;
using PdfPinata.Pdf.Filters;
using TUnit.Core;

namespace PdfPinata.Test.Pdfs.Filters;

/// <summary>
/// The SharpCompress half of <c>ZlibCodec</c>, which the library's netstandard2.1 build is made with
/// and which no test project can reach there, held to what <see cref="FlateDecode"/> does on the
/// runtime's own compression. The type named here is the one linked into this project.
/// </summary>
public class SharpCompressZlibCodecTests
{
    private const int BufferLength = 32768;

    private static readonly FlateDecode Filter = new();

    // Either side of the buffer a decode reads into, where the last read is a full one or is empty.
    private static readonly int[] Lengths = [1, 300, BufferLength - 1, BufferLength, BufferLength + 1, 2 * BufferLength, 100_000];

    [Test]
    [Arguments(PdfFlateEncodeMode.Default)]
    [Arguments(PdfFlateEncodeMode.BestSpeed)]
    [Arguments(PdfFlateEncodeMode.BestCompression)]
    public void EachImplementationInflatesWhatTheOtherDeflated(PdfFlateEncodeMode mode)
    {
        foreach (var length in (int[])[0, .. Lengths])
        {
            foreach (var payload in Payloads(length))
            {
                Filter.Decode(ZlibCodec.Deflate(payload, mode), (FilterParms)null).Should().Equal(payload);

                var (decoded, damaged) = Inflate(Filter.Encode(payload, mode));
                decoded.Should().Equal(payload);
                damaged.Should().BeFalse($"{length} bytes are a whole stream");
            }
        }
    }

    [Test]
    [Arguments("no checksum")]
    [Arguments("half a checksum")]
    [Arguments("a wrong checksum")]
    public void AStreamWithADamagedChecksumThrowsAndGivesEveryByte(string damage)
    {
        foreach (var length in Lengths)
        {
            foreach (var payload in Payloads(length))
            {
                var encoded = Filter.Encode(payload);
                encoded = damage switch
                {
                    "no checksum" => encoded[..^4],
                    "half a checksum" => encoded[..^2],
                    _ => [.. encoded[..^1], (byte)(encoded[^1] ^ 0xFF)]
                };

                var (decoded, damaged) = Inflate(encoded);

                damaged.Should().BeTrue($"{length} bytes end in {damage}");
                decoded.Should().Equal(payload);
            }
        }
    }

    [Test]
    public void AStreamCutPartWayThrowsAndGivesWhatTheRuntimeGives()
    {
        foreach (var payload in Payloads(100_000))
        {
            var encoded = Filter.Encode(payload);
            var cut = encoded[..(encoded.Length / 2)];
            var limit = new DecodeLimit(long.MaxValue) { TolerateDamage = true };

            var (decoded, damaged) = Inflate(cut);

            damaged.Should().BeTrue();
            decoded.Should().NotBeEmpty();
            decoded.Should().Equal(Filter.Decode(cut, new FilterParms(null, limit)));
        }
    }

    [Test]
    public void BytesAfterTheStreamAreNotDamage()
    {
        foreach (var payload in Payloads(100_000))
        {
            var (decoded, damaged) = Inflate([.. Filter.Encode(payload), 10, 1, 2, 3, 4, 5]);

            damaged.Should().BeFalse();
            decoded.Should().Equal(payload);
        }
    }

    [Test]
    public void DataThatIsNotZlibThrowsAndGivesNothing()
    {
        var (decoded, damaged) = Inflate([1, 2, 3, 4, 5, 6]);

        damaged.Should().BeTrue();
        decoded.Should().BeEmpty();
    }

    private static IEnumerable<byte[]> Payloads(int length)
    {
        var random = new byte[length];
        new Random(3).NextBytes(random);
        yield return random;

        var repeating = new byte[length];
        for (var i = 0; i < length; i++)
            repeating[i] = (byte)(i % 251 * (i / 777));
        yield return repeating;
    }

    private static (byte[] Decoded, bool Damaged) Inflate(byte[] encoded)
    {
        using var codec = new ZlibCodec(encoded);
        var output = new MemoryStream();
        var buffer = new byte[BufferLength];
        try
        {
            int read;
            while ((read = codec.Read(buffer, buffer.Length)) > 0)
                output.Write(buffer, 0, read);
            return (output.ToArray(), false);
        }
        catch (InvalidDataException)
        {
            output.Write(buffer, 0, codec.Recover(buffer, buffer.Length));
            return (output.ToArray(), true);
        }
    }
}
