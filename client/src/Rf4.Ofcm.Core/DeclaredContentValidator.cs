using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>Checks declared client content without constructing a host or loading Mod code.</summary>
public static class DeclaredContentValidator
{
    public static int Validate(ModManifest manifest, string? unityVersion)
    {
        var registry = new ContentRegistry();
        ContentFileLoader.Load(registry, manifest);
        registry.ValidateFishProviders(manifest, singlePackage: true);
        // A dependency can have an ID nested under this package's namespace.
        registry.ValidateOwnerReferences(manifest.Id, id =>
            !id.StartsWith(manifest.Id + ".", StringComparison.Ordinal) ||
            manifest.Dependencies.Any(dep => dep.Length > manifest.Id.Length &&
                id.StartsWith(dep + ".", StringComparison.Ordinal)));

        foreach (var bundle in registry.Bundles().Where(b => b.GameBundle != null))
        {
            var path = GameBaseline.BundlePath(bundle.GameBundle!);
            if (manifest.Native?.Files.Any(f => NativeClientPatchService.NormalizeRelative(f.Path)
                .Equals(path, StringComparison.OrdinalIgnoreCase)) == true)
                throw new InvalidDataException($"'{bundle.ContentId}' requires original gameBundle '{path}' but this Mod patches it.");
        }

        // Many assets can point at one large file. Verify every declaration, hash identical inputs once.
        var checkedBundles = new HashSet<(string Path, string? Sha256, string? Unity)>();
        void CheckBundle(string relative, AssetBundleMetadata metadata)
        {
            if (!checkedBundles.Add((relative, metadata.Sha256, metadata.UnityVersion))) return;
            var path = PathSafety.ResolveExistingFile(manifest.DirectoryPath, relative, "bundle");
            var result = AssetBundleIntegrityVerifier.Verify(path, metadata, unityVersion);
            if (!result.IsValid) throw new InvalidDataException($"{relative}: {result.Error}");
        }

        foreach (var asset in registry.Assets)
            CheckBundle(asset.BundleFile, asset.BundleMetadata);
        foreach (var map in registry.Maps)
            if (!string.IsNullOrWhiteSpace(map.AssetBundleFile))
                CheckBundle(map.AssetBundleFile, map.BundleMetadata);

        foreach (var file in manifest.Native?.Files ?? Array.Empty<NativeClientFile>())
        {
            if (file.Mode != "copy") continue;
            if (!file.Required && !File.Exists(Path.Combine(manifest.DirectoryPath, file.Source))) continue;
            var path = PathSafety.ResolveExistingFile(manifest.DirectoryPath, file.Source, "client.native.files.source");
            var hash = AssetBundleIntegrityVerifier.ComputeSha256(path);
            if (!hash.Equals(file.TargetSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{file.Source}: targetSha256 mismatch, got {hash}.");
        }
        return registry.All.Count;
    }
}
