using System.Buffers.Binary;
using System.IO.Compression;

namespace Rf4.Ofcm.Core;

internal static class Qdp1Codec
{
    private const int HeaderSize = 104;
    private const byte LiteralOpcode = 0x02;

    public static void DecodeFile(string sourcePath, string basePath, string destinationPath)
    {
        using var source = File.OpenRead(sourcePath);
        var header = new byte[HeaderSize];
        ReadExactly(source, header);
        if (header[0] != (byte)'Q' || header[1] != (byte)'D' || header[2] != (byte)'P' || header[3] != (byte)'1')
        {
            throw new InvalidDataException($"Not a QDP1 file: {sourcePath}");
        }

        var expectedSize = BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(16, 8));
        using var baseStream = File.OpenRead(basePath);
        using var compressed = new MemoryStream();
        source.CopyTo(compressed);
        compressed.Position = 0;
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        using var output = File.Create(destinationPath);
        var operation = new byte[1];
        while (true)
        {
            var read = zlib.Read(operation, 0, 1);
            if (read == 0)
            {
                break;
            }
            if (operation[0] == 0)
            {
                break;
            }
            if (operation[0] == 1)
            {
                var offset = ReadUvarint(zlib);
                var copyLength = ReadUvarint(zlib);
                CopyFromBase(baseStream, output, offset, copyLength);
                continue;
            }
            if (operation[0] != LiteralOpcode)
            {
                throw new InvalidDataException($"Unsupported QDP1 opcode 0x{operation[0]:X2}.");
            }
            var length = ReadUvarint(zlib);
            CopyExactly(zlib, output, length);
        }

        if (expectedSize > 0 && (ulong)output.Length != expectedSize)
        {
            throw new InvalidDataException(
                $"QDP1 decoded size mismatch: expected {expectedSize}, got {output.Length}.");
        }
    }

    private static void CopyFromBase(Stream source, Stream destination, ulong offset, ulong length)
    {
        if (offset > (ulong)source.Length || length > (ulong)source.Length - offset)
        {
            throw new InvalidDataException(
                $"QDP1 COPY range is outside the base file: offset={offset}, length={length}, base={source.Length}.");
        }
        source.Position = (long)offset;
        CopyExactly(source, destination, length);
    }

    private static ulong ReadUvarint(Stream stream)
    {
        ulong value = 0;
        var shift = 0;
        while (shift <= 63)
        {
            var next = stream.ReadByte();
            if (next < 0)
            {
                throw new EndOfStreamException("Truncated QDP1 uvarint.");
            }
            value |= (ulong)(next & 0x7F) << shift;
            if ((next & 0x80) == 0)
            {
                return value;
            }
            shift += 7;
        }
        throw new InvalidDataException("Invalid QDP1 uvarint.");
    }

    private static void CopyExactly(Stream source, Stream destination, ulong count)
    {
        var buffer = new byte[1024 * 1024];
        var remaining = count;
        while (remaining > 0)
        {
            var wanted = (int)Math.Min((ulong)buffer.Length, remaining);
            var read = source.Read(buffer, 0, wanted);
            if (read == 0)
            {
                throw new EndOfStreamException("Truncated QDP1 literal operation.");
            }
            destination.Write(buffer, 0, read);
            remaining -= (ulong)read;
        }
    }

    private static void ReadExactly(Stream stream, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer, offset, buffer.Length - offset);
            if (read == 0)
            {
                throw new EndOfStreamException("Truncated QDP1 header.");
            }
            offset += read;
        }
    }
}
