using System.Buffers.Binary;
using System.Text;

namespace Rf4.Ofcm.Core;

/// <summary>Read only UnityFS directory, serialized metadata and the AssetBundle index.
/// Unknown formats retain declaration-only compatibility. No Unity objects are instantiated.</summary>
internal sealed record UnityBundleIdentity(string? Name, string[] Cabs)
{
    private const int Limit = 16 << 20;
    private sealed record Block(long Start, long Offset, uint Size, uint Stored, int Mode);

    public static UnityBundleIdentity? Read(string path)
    {
        using var input = File.OpenRead(path);
        return Read(input, path);
    }

    internal static UnityBundleIdentity? Read(Stream input, string path, List<string>? scenePaths = null)
    {
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual(Encoding.ASCII.GetBytes("UnityFS\0"))) return null;
        try
        {
            var version = BigInt(reader);
            if (version is not (7 or 8)) return null;
            CString(reader);
            CString(reader);
            var length = BigLong(reader);
            var packed = BigInt(reader);
            var raw = BigInt(reader);
            var flags = BigInt(reader);
            if ((flags & 64) == 0 || !Supported(flags) || packed > Limit || raw > Limit) return null;
            Require(length == input.Length && packed > 0 && raw > 0 && packed <= length);
            var headerEnd = Align(input.Position, 16);
            var atEnd = (flags & 128) != 0;
            var dataEnd = atEnd ? length - packed : length;
            input.Position = atEnd ? dataEnd : headerEnd;
            var offset = atEnd ? headerEnd : headerEnd + packed;
            if ((flags & 512) != 0) offset = Align(offset, 16);
            using var directory = Reader(Decode(reader, packed, raw, flags));
            directory.BaseStream.Position = 16;
            var count = BigInt(directory);
            Require(count > 0 && count <= Math.Min(262144, raw / 10));
            var blocks = new Block[count];
            long start = 0;
            for (var i = 0; i < count; i++)
            {
                // Plain data blocks may span more than 2 GiB. Never allocate by their full length.
                var size = BinaryPrimitives.ReverseEndianness(directory.ReadUInt32());
                var stored = BinaryPrimitives.ReverseEndianness(directory.ReadUInt32());
                var mode = BinaryPrimitives.ReverseEndianness(directory.ReadUInt16()) & 63;
                Require(size > 0 && stored > 0 && stored <= dataEnd - offset);
                blocks[i] = new Block(start, offset, size, stored, mode);
                offset += stored;
                start += size;
            }
            Require(offset == dataEnd);
            var members = BigInt(directory);
            Require(members >= 0 && members <= 65536);
            var cabs = new List<string>();
            var serialized = new List<(long Start, long Size, string Name)>();
            for (var i = 0; i < members; i++)
            {
                var pos = BigLong(directory);
                var size = BigLong(directory);
                var attributes = BigInt(directory);
                var name = CString(directory);
                Require(pos >= 0 && size >= 0 && pos <= start - size);
                if (name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.StartsWith("CAB-", StringComparison.OrdinalIgnoreCase)) cabs.Add(name);
                if ((attributes & 4) != 0 && size >= 48) serialized.Add((pos, size, name));
            }
            // A streamed scene can contain multiple serialized files. Never guess
            // the bundle name from one of several object tables.
            string? bundleName = null;
            if (scenePaths != null)
            {
                // A streamed bundle stores the class-142 index in a shared assets file,
                // alongside much larger scene files. Never scan scene object data.
                var indexes = serialized.Where(s => s.Name.EndsWith(".sharedAssets",
                    StringComparison.OrdinalIgnoreCase)).ToArray();
                if (indexes.Length == 0 && serialized.Count == 1) indexes = serialized.ToArray();
                if (indexes.Length > 128) throw new InvalidDataException("Too many scene indexes.");
                foreach (var index in indexes)
                    ReadIndex(reader, blocks, index.Start, index.Size, scenePaths);
            }
            else if (serialized.Count == 1)
            {
                try { bundleName = ReadIndex(reader, blocks, serialized[0].Start, serialized[0].Size); }
                catch (NotSupportedException) { /* Keep directory identities for unsupported layouts. */ }
            }
            return new UnityBundleIdentity(bundleName, cabs.ToArray());
        }
        catch (Exception ex) when (ex is EndOfStreamException or OverflowException or InvalidDataException)
        {
            throw new InvalidDataException($"Invalid UnityFS index in '{Path.GetFileName(path)}': {ex.Message}", ex);
        }
    }

    private static string? ReadIndex(BinaryReader file, Block[] blocks, long start, long length, List<string>? scenePaths = null)
    {
        byte[] Slice(long position, int size)
        {
            if (size > Limit) throw new NotSupportedException();
            Require(position >= 0 && size >= 0 && position <= length - size);
            var data = new byte[size];
            var read = 0;
            foreach (var block in blocks)
            {
                var skip = start + position + read - block.Start;
                if (skip >= block.Size) continue;
                Require(skip >= 0);
                var n = (int)Math.Min(size - read, block.Size - skip);
                file.BaseStream.Position = block.Offset;
                if (block.Mode == 0)
                {
                    Require(block.Stored == block.Size);
                    file.BaseStream.Position += skip;
                    var copied = 0;
                    while (copied < n)
                    {
                        var bytes = file.Read(data, read + copied, n - copied);
                        if (bytes == 0) throw new EndOfStreamException();
                        copied += bytes;
                    }
                }
                else
                {
                    if (!Supported(block.Mode) || block.Size > Limit || block.Stored > Limit)
                        throw new NotSupportedException();
                    var decoded = Decode(file, (int)block.Stored, (int)block.Size, block.Mode);
                    Buffer.BlockCopy(decoded, (int)skip, data, read, n);
                }
                read += n;
                if (read == size) return data;
            }
            throw new InvalidDataException("Truncated UnityFS data.");
        }

        var header = Slice(0, 48);
        if (BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8)) != 22 || header[16] != 0) return null;
        var metadataSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20));
        var dataOffset = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(32));
        Require(dataOffset >= 48L + metadataSize && dataOffset <= length);
        using var meta = Reader(Slice(48, metadataSize));
        var engine = CString(meta);
        if (!engine.StartsWith("2022.3.", StringComparison.Ordinal)) return null;
        Skip(meta, 4); // target platform
        var hasTree = meta.ReadBoolean();
        var types = meta.ReadInt32();
        Require(types >= 0 && types <= 65536);
        int bundleType = -1;
        for (var i = 0; i < types; i++)
        {
            var type = meta.ReadInt32();
            if (type == 142) bundleType = i;
            Skip(meta, type == 114 ? 35 : 19); // stripped flag, script index, optional script hash and type hash
            if (!hasTree) continue;
            var nodes = Count(meta);
            var strings = Count(meta);
            Skip(meta, nodes * 32L + strings);
            Skip(meta, Count(meta) * 4L);
        }
        if (bundleType < 0) return null;
        var objects = Count(meta);
        meta.BaseStream.Position = Align(meta.BaseStream.Position, 4);
        Require(objects * 24L <= metadataSize - meta.BaseStream.Position);
        for (var i = 0; i < objects; i++)
        {
            Skip(meta, 8);
            var offset = meta.ReadInt64();
            var size = meta.ReadInt32();
            if (meta.ReadInt32() != bundleType) continue;
            Require(offset >= 0);
            using var index = Reader(Slice(checked(dataOffset + offset), size));
            var fallback = AlignedString(index);
            Skip(index, Count(index) * 12L);
            var entries = Count(index);
            var paths = scenePaths == null ? null : new List<string>();
            for (var j = 0; j < entries; j++)
            {
                if (paths == null) SkipAlignedString(index);
                else
                {
                    var key = AlignedString(index);
                    if (key.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) paths.Add(key);
                }
                Skip(index, 20);
            }
            Skip(index, 24); // main asset and runtime compatibility
            var name = AlignedString(index);
            if (paths != null)
            {
                var dependencies = Count(index);
                for (var j = 0; j < dependencies; j++) SkipAlignedString(index);
                if (index.ReadByte() == 1) scenePaths!.AddRange(paths); // m_IsStreamedSceneAssetBundle
            }
            return string.IsNullOrEmpty(name) ? fallback : name;
        }
        return null;
    }

    private static BinaryReader Reader(byte[] data) => new(new MemoryStream(data, writable: false));
    private static bool Supported(int flags) => (flags & 63) is 0 or 2 or 3;
    private static long Align(long n, int step) => (n + step - 1) & -step;
    private static int BigInt(BinaryReader r) => BinaryPrimitives.ReverseEndianness(r.ReadInt32());
    private static long BigLong(BinaryReader r) => BinaryPrimitives.ReverseEndianness(r.ReadInt64());
    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid UnityFS size or offset.");
    }

    private static int Count(BinaryReader r)
    {
        var count = r.ReadInt32();
        Require(count >= 0);
        return count;
    }

    private static void Skip(BinaryReader r, long n)
    {
        Require(n >= 0 && n <= r.BaseStream.Length - r.BaseStream.Position);
        r.BaseStream.Position += n;
    }

    private static void SkipAlignedString(BinaryReader r) => Skip(r, Align(Count(r), 4));

    private static string AlignedString(BinaryReader r)
    {
        var n = Count(r);
        Require(n <= 4096);
        var bytes = r.ReadBytes(n);
        Require(bytes.Length == n);
        Skip(r, Align(n, 4) - n);
        return Encoding.UTF8.GetString(bytes);
    }

    private static string CString(BinaryReader reader)
    {
        var bytes = new List<byte>();
        while (true)
        {
            var value = reader.ReadByte();
            if (value == 0) return Encoding.UTF8.GetString(bytes.ToArray());
            Require(bytes.Count < 4096);
            bytes.Add(value);
        }
    }

    // UnityFS uses raw LZ4 blocks, without frame headers or a stored length prefix.
    private static byte[] Decode(BinaryReader file, int packed, int size, int flags)
    {
        var source = file.ReadBytes(packed);
        Require(source.Length == packed);
        if ((flags & 63) == 0)
        {
            Require(packed == size);
            return source;
        }
        var target = new byte[size];
        int src = 0, dst = 0;
        int Length(int value)
        {
            if (value < 15) return value;
            int more;
            do
            {
                Require(src < packed);
                more = source[src++];
                value = checked(value + more);
            } while (more == 255);
            return value;
        }
        while (src < packed)
        {
            var token = source[src++];
            var literals = Length(token >> 4);
            Require(literals <= packed - src && literals <= size - dst);
            Buffer.BlockCopy(source, src, target, dst, literals);
            src += literals;
            dst += literals;
            if (src == packed) break;
            Require(packed - src >= 2);
            var distance = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(src));
            src += 2;
            var match = checked(4 + Length(token & 15));
            Require(distance > 0 && distance <= dst && match <= size - dst);
            for (var i = 0; i < match; i++) target[dst + i] = target[dst + i - distance];
            dst += match;
        }
        Require(dst == size);
        return target;
    }
}
