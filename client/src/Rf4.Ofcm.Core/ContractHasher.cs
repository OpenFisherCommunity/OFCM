using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Rf4.Ofcm.Core;

public static class ContractHasher
{
    private const string ContractHashDomain = "rf4-ofcm-contract-v1";

    public static string? ComputeContractHash(ModManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Shared is null)
        {
            return null;
        }

        var files = new[] { manifest.Shared.ContractFile }
            .Concat(manifest.Shared.Files)
            .Select(NormalizeRelativePath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        WriteField(hasher, ContractHashDomain);
        WriteField(hasher, manifest.Id);
        WriteField(hasher, manifest.Version);
        WriteField(hasher, manifest.Shared.ContractVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
        WriteField(hasher, NormalizeRelativePath(manifest.Shared.ContractFile));

        foreach (var relativePath in files)
        {
            var fullPath = ResolvePackageFile(manifest.DirectoryPath, relativePath);
            var fileHash = HashFile(fullPath);
            WriteField(hasher, relativePath);
            WriteField(hasher, fileHash);
        }

        return Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha256 = SHA256.Create();
        return Convert.ToHexString(sha256.ComputeHash(stream)).ToLowerInvariant();
    }

    private static string ResolvePackageFile(string rootDirectory, string relativePath)
    {
        var root = Path.GetFullPath(rootDirectory);
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                     Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!candidate.StartsWith(prefix, comparison) || !File.Exists(candidate))
        {
            throw new FileNotFoundException($"Shared package file not found or outside mod directory: {relativePath}", candidate);
        }

        return candidate;
    }

    private static string NormalizeRelativePath(string path) =>
        path.Trim().Replace('\\', '/');

    private static void WriteField(IncrementalHash hasher, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, checked((uint)bytes.Length));
        hasher.AppendData(length);
        hasher.AppendData(bytes);
    }
}
