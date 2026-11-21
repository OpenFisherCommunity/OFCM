using System.Security.Cryptography;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class AssetBundleIntegrityResult
{
    public AssetBundleIntegrityResult(
        bool isValid,
        string? error,
        string? actualSha256)
    {
        IsValid = isValid;
        Error = error;
        ActualSha256 = actualSha256;
    }

    public bool IsValid { get; }
    public string? Error { get; }
    public string? ActualSha256 { get; }
}

public static class AssetBundleIntegrityVerifier
{
    public static AssetBundleIntegrityResult Verify(
        string path,
        AssetBundleMetadata metadata,
        string? runtimeUnityVersion,
        bool requireSha256 = true)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        if (!File.Exists(path))
        {
            return Invalid($"AssetBundle file does not exist: {path}");
        }

        if (requireSha256 && !metadata.HasSha256)
        {
            return Invalid(
                $"AssetBundle metadata is missing '{AssetBundleMetadata.Sha256Property}'.");
        }

        if (metadata.HasUnityVersion &&
            !string.IsNullOrWhiteSpace(runtimeUnityVersion) &&
            !string.Equals(metadata.UnityVersion, runtimeUnityVersion, StringComparison.Ordinal))
        {
            return Invalid(
                $"AssetBundle targets Unity {metadata.UnityVersion}, but the game runtime is {runtimeUnityVersion}.");
        }

        string actualSha256;
        try
        {
            actualSha256 = ComputeSha256(path);
        }
        catch (Exception exception)
        {
            return Invalid($"Unable to hash AssetBundle '{path}': {exception.Message}");
        }

        if (metadata.HasSha256 &&
            !string.Equals(metadata.Sha256, actualSha256, StringComparison.OrdinalIgnoreCase))
        {
            return Invalid(
                $"AssetBundle SHA-256 mismatch: expected {metadata.Sha256}, got {actualSha256}.");
        }

        return new AssetBundleIntegrityResult(true, null, actualSha256);
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha256 = SHA256.Create();
        return Convert.ToHexString(sha256.ComputeHash(stream)).ToLowerInvariant();
    }

    private static AssetBundleIntegrityResult Invalid(string error) =>
        new(false, error, null);
}
