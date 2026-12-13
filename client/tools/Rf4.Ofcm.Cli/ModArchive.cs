#if !PLAYER
using System.IO.Compression;
using System.IO.Hashing;
using System.Security.Cryptography;

// Keep the SDK's ZIP check within the Web Manager's upload and extraction budgets.
internal static class ModArchive
{
    internal const int MaxEntries = 8192;
    internal const long MaxZipBytes = 256L << 20;
    internal const long MaxUnpackedBytes = 512L << 20;
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    internal static (long Bytes, string Sha256) Extract(string path, string root, string? expected)
    {
        using var file = File.OpenRead(path);
        if (file.Length > MaxZipBytes)
            throw new InvalidDataException("ZIP exceeds 256 MiB. Check the staged directory instead.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(file));
        if (expected != null && !hash.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"ZIP SHA-256 mismatch. Actual: {hash}");
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count is 0 or > MaxEntries)
            throw new InvalidDataException("Expected 1 to 8192 ZIP entries.");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new List<(ZipArchiveEntry Entry, string Path, bool Directory)>();
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            var directory = name.EndsWith('/');
            if (directory) name = name[..^1];
            if (name.Split('/').Any(InvalidPart) || !names.Add(name) ||
                (entry.ExternalAttributes >> 16 & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Invalid or duplicate ZIP path: {entry.FullName}");
            if (directory && (entry.Length != 0 || entry.Crc32 != 0))
                throw new InvalidDataException($"Unexpected directory data: {name}");
            if (entry.Length > MaxUnpackedBytes - total)
                throw new InvalidDataException("Unpacked ZIP exceeds 512 MiB. Check the staged directory instead.");
            total += entry.Length;
            targets.Add((entry, Path.Combine(root, name), directory));
        }
        if (!targets.Any(t => t.Entry.FullName == "mod.json"))
            throw new InvalidDataException("Expected mod.json at the ZIP root.");

        var buffer = new byte[81920];
        var crc = new Crc32();
        foreach (var (entry, target, directory) in targets)
        {
            if (directory)
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            long remaining = entry.Length;
            crc.Reset();
            int read;
            while ((read = source.Read(buffer)) != 0)
            {
                if (read > remaining) throw new InvalidDataException($"Unexpected ZIP length: {entry.FullName}");
                remaining -= read;
                crc.Append(buffer.AsSpan(0, read));
                output.Write(buffer, 0, read);
            }
            if (remaining != 0 || crc.GetCurrentHashAsUInt32() != entry.Crc32)
                throw new InvalidDataException($"ZIP length or CRC mismatch: {entry.FullName}");
        }
        return (file.Length, hash);
    }

    private static bool InvalidPart(string part)
    {
        if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
            part.Contains(':') || part.IndexOfAny(InvalidNameChars) >= 0) return true;
        var stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]));
    }
}
#endif
