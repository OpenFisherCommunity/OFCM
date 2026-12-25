namespace Rf4.Ofcm.Core;

public static class GameBaseline
{
    // RF4-HUB catalog/clients, standalone 4.0.25034 CN and Steam build 24915780.
    public const string AssemblyName = "GameAssembly.dll";
    public const string AssemblySha256 = "8a6d9e6c1375d03cbd215881bb2f1e92be3b4a8a34a990eb7c9f4a7379344971";
    public const string Version = "4.0.25034";

    // Content verified against the pinned standalone package.conf for this build.
    private static readonly Dictionary<string, string> Resources = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rf4_x64_Data/Data/fishes"] = "4e0e09da08161f9398c38ce1fff7ebc70422488f5b5ec7e0c5a229390a9484c8",
        ["rf4_x64_Data/Data/baits"] = "763494141753b0b9b15cbcf9d6933658b189e4596aa5143383b928f07b6e5f31",
        ["rf4_x64_Data/Data/lures"] = "b3e674e81a6b2b8f0eece548889657cd94251b1a9de74db4abe704ac08e1012f"
    };

    // Only these original archives can supply external references to independent models.
    private static readonly Dictionary<string, string> BundleCabs = new(StringComparer.Ordinal)
    {
        ["baits"] = "CAB-10b56bc94526f085df719ac200d70d1c",
        ["lures"] = "CAB-641ebba920ce47ca0fc480aff4dad9f6"
    };

    public static string BundlePath(string name)
    {
        if (!BundleCabs.ContainsKey(name))
            throw new InvalidDataException($"Unknown gameBundle '{name}'. Expected baits or lures.");
        return "rf4_x64_Data/Data/" + name;
    }

    public static FileStream OpenOriginalBundle(string root, string name)
    {
        var relative = BundlePath(name);
        var stream = File.Open(Path.Combine(root, relative), FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            if (!Resources[relative].Equals(Convert.ToHexString(sha.ComputeHash(stream)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Expected original RF4 {Version} bundle '{relative}'. Restore it before loading models.");
            stream.Position = 0;
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal static void CheckBundleIdentity(string id, string? name, string[] cabs)
    {
        if (BundleCabs.Keys.Contains(name, StringComparer.OrdinalIgnoreCase) ||
            cabs.Intersect(BundleCabs.Values, StringComparer.OrdinalIgnoreCase).Any())
            throw new InvalidDataException($"'{id}' uses a reserved original bundle or CAB name. Export with a unique identity.");
    }

    public static FileStream OpenVerified(string root, string version, string? expectedSha256 = null)
    {
        string expected;
        if (string.IsNullOrWhiteSpace(expectedSha256))
        {
            if (version != Version) throw new InvalidDataException($"Unsupported GameAssembly.dll version '{version}'.");
            expected = AssemblySha256;
        }
        else
        {
            // Explicit operator pin keeps full hash verification for private or test builds on another game version.
            expected = expectedSha256.Trim().ToLowerInvariant();
            if (expected.Length != 64 || expected.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("GameAssemblySha256 pin must be 64 hexadecimal characters.");
        }
        var path = Path.Combine(root, AssemblyName);
        var handle = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var hash = Convert.ToHexString(sha.ComputeHash(handle)).ToLowerInvariant();
            if (hash != expected)
                throw new InvalidDataException($"GameAssembly.dll does not match expected SHA-256 (actual {hash}) for RF4 {version}. Restore the expected client before loading Mods.");
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal static bool Protected(string path) => path.Contains(':') ||
        path.Split('/', '\\').Any(part => part.TrimEnd(' ', '.').EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

    internal static void Validate(NativeClientFile file)
    {
        var path = NativeClientPatchService.NormalizeRelative(file.Path);
        if (Protected(path) || path.Split('/').Any(p => p.EndsWith('.') || p.EndsWith(' ')))
            throw new ManifestException($"Protected native target '{path}'. Load DLLs from the owning Mod through OFCM.");
        if (!Resources.TryGetValue(path, out var expected)) return;
        if (file.Mode != "qdp" || file.Variants.Count != 0 || !file.Backup || !file.Required ||
            !string.Equals(file.BaseSha256, expected, StringComparison.OrdinalIgnoreCase))
            throw new ManifestException($"'{path}' requires an OFCM QDP against the original RF4 {Version} resource ({expected}).");
        if (path.EndsWith("/fishes", StringComparison.OrdinalIgnoreCase) && file.Merge != NativeClientFile.Additive)
            throw new ManifestException($"'{path}' requires merge=unityfs-additive. Prefer a Mod-local FishModel bundle.");
    }
}
