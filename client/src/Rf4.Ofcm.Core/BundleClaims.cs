using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>One file-backed declaration. Bundle names and serialized file names are global in Unity.</summary>
public sealed record PlannedBundle(string ModId, string ContentId, string File, string Sha256,
    string UnityVersion, string? BundleName, IReadOnlyList<string> CabNames)
{
    public string? GameBundle { get; init; }

    internal static PlannedBundle From(string owner, string id, string file, AssetBundleMetadata metadata,
        IReadOnlyDictionary<string, string> properties, UnityBundleIdentity? identity)
    {
        properties.TryGetValue("bundleName", out var name);
        properties.TryGetValue("cabNames", out var cabs);
        var declared = (cabs ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (!string.IsNullOrWhiteSpace(identity?.Name))
        {
            if (name != null && !name.Equals(identity.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Bundle name mismatch for '{id}' ({file}): declared '{name}', found '{identity.Name}'.");
            name = identity.Name;
        }
        if (identity != null)
        {
            if (declared.Length > 0 && !new HashSet<string>(declared, StringComparer.OrdinalIgnoreCase).SetEquals(identity.Cabs))
                throw new InvalidDataException($"CAB name mismatch for '{id}' ({file}): declared '{cabs}', found '{string.Join(",", identity.Cabs)}'.");
            declared = identity.Cabs;
        }
        GameBaseline.CheckBundleIdentity(id, name, declared);
        if (metadata.GameBundle != null)
        {
            GameBaseline.BundlePath(metadata.GameBundle);
            if (name == null || declared.Length == 0)
                throw new InvalidDataException($"'{id}' needs a bundle name and CAB identity when using gameBundle.");
        }
        return new(owner, id, file.Replace('\\', '/'), metadata.Sha256!, metadata.UnityVersion!, name, declared)
            { GameBundle = metadata.GameBundle };
    }

    internal static IEnumerable<(string Message, string[] Owners)> Conflicts(IEnumerable<PlannedBundle> bundles)
    {
        // Collapse the hundreds of prefab declarations that can share a single file.
        var claims = new Dictionary<string, List<PlannedBundle>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in bundles.GroupBy(b => b.Sha256))
        {
            if (group.Select(b => b.GameBundle).Distinct().Count() > 1)
                yield return ($"Inconsistent gameBundle declarations for the same bundle: " +
                    string.Join(", ", group.Select(b => $"{b.ModId} ({b.File})").Distinct()),
                    group.Select(b => b.ModId).Distinct().ToArray());
        }
        void Add(string key, PlannedBundle bundle)
        {
            if (!claims.TryGetValue(key, out var list)) claims[key] = list = new();
            list.Add(bundle);
        }
        foreach (var bundle in bundles)
        {
            if (bundle.BundleName != null) Add("Bundle name " + bundle.BundleName, bundle);
            foreach (var cab in bundle.CabNames) Add("CAB " + cab, bundle);
        }
        foreach (var (key, list) in claims)
        {
            if (list.All(b => b.Sha256 == list[0].Sha256 && b.UnityVersion == list[0].UnityVersion)) continue;
            var sources = list.DistinctBy(b => (b.ModId, b.File, b.Sha256, b.UnityVersion))
                .Select(b => $"{b.ModId} ({b.File}, {b.ContentId})");
            yield return ($"Conflicting Unity {key}: {string.Join(", ", sources)}. Re-export with unique internal names.",
                list.Select(b => b.ModId).Distinct(StringComparer.Ordinal).ToArray());
        }
    }
}
