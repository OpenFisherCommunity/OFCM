namespace Rf4.Ofcm.Core;

public sealed class ModDiscoveryResult
{
    public ModDiscoveryResult(IReadOnlyList<ModManifest> manifests, IReadOnlyList<OfcmIssue> issues)
    {
        Manifests = manifests;
        Issues = issues;
    }

    public IReadOnlyList<ModManifest> Manifests { get; }
    public IReadOnlyList<OfcmIssue> Issues { get; }
}

public static class ModDiscovery
{
    public static ModDiscoveryResult Discover(string modsDirectory)
    {
        var root = Path.GetFullPath(modsDirectory);
        if (!Directory.Exists(root))
        {
            return new ModDiscoveryResult(
                Array.Empty<ModManifest>(),
                new[] { new OfcmIssue("discovery", $"Mods directory not found: {root}") });
        }

        var manifests = new List<ModManifest>();
        var issues = new List<OfcmIssue>();
        var candidates = new List<string>();

        if (File.Exists(Path.Combine(root, "mod.json")))
        {
            candidates.Add(root);
        }

        candidates.AddRange(
            Directory.EnumerateDirectories(root)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase));

        foreach (var directory in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(directory, "mod.json");
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            try
            {
                manifests.Add(ManifestLoader.LoadFromFile(manifestPath));
            }
            catch (Exception exception)
            {
                issues.Add(new OfcmIssue(
                    "manifest",
                    $"Failed to load '{manifestPath}': {exception.Message}",
                    exception: exception));
            }
        }

        return new ModDiscoveryResult(manifests, issues);
    }
}
