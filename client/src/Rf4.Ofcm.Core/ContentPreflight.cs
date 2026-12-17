using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record PlannedItem(string ModId, string ContentId, string SystemId);

/// <summary>Checks the enabled set before any Mod entrypoint runs or native files are changed.</summary>
public sealed class ContentPreflight
{
    public IReadOnlyList<ModManifest> Ordered { get; }
    public IReadOnlyList<OfcmIssue> Issues { get; }
    public IReadOnlyList<PlannedItem> Items { get; }
    public IReadOnlyList<PlannedFish> Fish { get; }
    public IReadOnlyDictionary<string, OfcmRuntimeRequirements> Runtime { get; private init; } =
        new Dictionary<string, OfcmRuntimeRequirements>();
    public ContentIndex DeclaredContent { get; private init; } = ContentIndex.Empty;

    public IReadOnlyList<PlannedWater> Waters { get; private init; } = Array.Empty<PlannedWater>();
    public IReadOnlyList<PlannedMap> Maps { get; private init; } = Array.Empty<PlannedMap>();
    public IReadOnlyList<GearModelRoute> GearModels { get; private init; } = Array.Empty<GearModelRoute>();
    public IReadOnlyList<PlannedBundle> Bundles { get; private init; } = Array.Empty<PlannedBundle>();

    private ContentPreflight(List<ModManifest> ordered, List<OfcmIssue> issues, List<PlannedItem> items, List<PlannedFish> fish)
    {
        Ordered = ordered;
        Issues = issues;
        Items = items;
        Fish = fish;
    }

    private sealed record Claim(string Kind, string Key, string Mod, string Id, bool Native = false,
        NativeClientFile? File = null);

    private static bool CanCompose(List<Claim> owners)
    {
        if (owners.Any(c => c.File?.Merge != NativeClientFile.Additive) ||
            owners.Select(c => c.Mod).Distinct(StringComparer.Ordinal).Count() != owners.Count)
            return false;
        return owners.Select(c => c.File!.BaseSha256).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
    }

    public static ContentPreflight Inspect(DependencyResolution resolved)
    {
        var issues = resolved.Issues.ToList();
        var runtime = new Dictionary<string, OfcmRuntimeRequirements>(StringComparer.Ordinal);
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        var claims = new List<Claim>();
        var items = new List<PlannedItem>();
        var species = new List<PlannedFish>();
        var gearModels = new List<GearModelRoute>();
        var registries = new Dictionary<string, ContentRegistry>(StringComparer.Ordinal);
        var bundles = new List<PlannedBundle>();
        foreach (var mod in resolved.Ordered)
        {
            var registry = new ContentRegistry();
            try
            {
                // Per-owner scratch registries ensure a malformed file cannot leave partial claims.
                ContentFileLoader.Load(registry, mod);
                runtime[mod.Id] = RuntimeFeatures.Resolve(mod, registry.All);
                var assets = registry.Assets;
                var routes = GearModelRoutes.Build(registry);
                foreach (var route in FishModelRoutes.Build(registry.Fish, assets))
                    claims.Add(new Claim("asset override", ContentRegistry.NormalizeResourceKey("fishes", route.RequestId),
                        mod.Id, route.AssetId));
                gearModels.AddRange(routes);
                foreach (var route in routes)
                    foreach (var bundle in route.RequestBundles)
                        claims.Add(new Claim("asset override", ContentRegistry.NormalizeResourceKey(bundle, route.SystemId),
                            mod.Id, route.GearId));
            }
            catch (Exception e)
            {
                issues.Add(new OfcmIssue("content", e.Message, mod.Id, e));
                blocked.Add(mod.Id);
                continue;
            }

            registries.Add(mod.Id, registry);
            bundles.AddRange(registry.Bundles());
            foreach (var entry in registry.All)
                claims.Add(new Claim("content ID", entry.Id, mod.Id, entry.Id));
            foreach (var item in registry.Items)
            {
                items.Add(new PlannedItem(mod.Id, item.Id, item.SystemId));
                claims.Add(new Claim("item systemId", item.SystemId, mod.Id, item.Id));
            }
            foreach (var fish in registry.Fish)
            {
                claims.Add(new Claim("fish key", fish.FishKey, mod.Id, fish.Id));
                species.Add(new PlannedFish(mod.Id, fish.Id, fish.FishKey, fish.ModelAssetIds)
                {
                    MapKeys = fish.MapKeys,
                    Weight = fish.Weight,
                    ExportFish = ContentRegistry.ExportsFish(fish)
                });
            }
            foreach (var map in registry.Maps)
            {
                foreach (var key in MapRoutes.Aliases(map))
                    claims.Add(new Claim("map identity", key, mod.Id, map.Id));
            }
            foreach (var asset in registry.Assets.Where(asset => asset.IsAssetOverride))
                claims.Add(new Claim("asset override",
                    ContentRegistry.NormalizeResourceKey(asset.SourceBundle!, asset.SourceAssetId!), mod.Id, asset.Id));

            if (mod.Native == null) continue;
            foreach (var file in mod.Native.Files)
                claims.Add(new Claim("native target", NativeClientPatchService.NormalizeRelative(file.Path),
                    mod.Id, file.Id, true, file));
            foreach (var scene in mod.Native.BuildScenes)
            {
                claims.Add(new Claim("scene name", scene.SceneName, mod.Id, scene.SceneName, true));
                claims.Add(new Claim("scene path", NativeClientPatchService.NormalizeRelative(scene.SceneAssetPath),
                    mod.Id, scene.SceneName, true));
                claims.Add(new Claim("scene index", scene.SceneBuildIndex.ToString(), mod.Id, scene.SceneName, true));
                claims.Add(new Claim("scene file", NativeClientPatchService.NormalizeRelative(scene.SceneFile),
                    mod.Id, scene.SceneName, true));
            }
            foreach (var scene in mod.Native.ManagedScenes)
            {
                claims.Add(new Claim("scene name", scene.SceneName, mod.Id, scene.SceneName, true));
                claims.Add(new Claim("scene path", NativeClientPatchService.NormalizeRelative(scene.SceneAssetPath),
                    mod.Id, scene.SceneName, true));
            }
        }

        // A native scene and its map declaration can belong to the same Mod.
        // Other Mods must not claim either the scene name or the Unity path.
        claims.AddRange(claims.Where(c => c.Kind is "scene name" or "scene path")
            .Select(c => c with { Kind = "map identity", Key = MapRoutes.Normalize(c.Key) }).ToArray());

        // Multiple readers can share a pristine archive, but even one native writer invalidates its identity.
        foreach (var group in bundles.Where(b => b.GameBundle != null).GroupBy(b => b.GameBundle!))
        {
            var path = GameBaseline.BundlePath(group.Key);
            var writers = claims.Where(c => c.File != null && c.Key.Equals(path, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Mod).Distinct().ToArray();
            if (writers.Length == 0) continue;
            var readers = group.Select(b => b.ModId).Distinct().ToArray();
            var message = $"Original gameBundle '{path}' required by {string.Join(", ", readers)} " +
                $"would be changed by {string.Join(", ", writers)}. Disable the incompatible patch or model pack.";
            foreach (var owner in readers.Union(writers))
            {
                blocked.Add(owner);
                issues.Add(new OfcmIssue("native-conflict", message, owner));
            }
        }

        foreach (var kind in claims.GroupBy(c => c.Kind))
        {
            var comparer = kind.Key == "content ID" ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            foreach (var group in kind.GroupBy(c => c.Key, comparer))
            {
                // A map may intentionally use the same key for several roles.
                if (kind.Key == "map identity" && (group.All(c => c.Native) ||
                    group.Select(c => c.Mod).Distinct(StringComparer.Ordinal).Count() == 1)) continue;
                var owners = group.DistinctBy(c => (c.Mod, c.Id)).ToList();
                if (owners.Count < 2 || CanCompose(owners)) continue;
                var names = string.Join(", ", owners.Select(c => $"{c.Mod} ({c.Id})"));
                var message = $"Conflicting {kind.Key} '{group.Key}': {names}.";
                if (kind.Key == "item systemId") message += " Use @name for Mod-local items.";
                if (kind.Key == "native target") message += " All contributors must declare unityfs-additive and share a base hash.";
                foreach (var owner in owners.Select(c => c.Mod).Distinct(StringComparer.Ordinal))
                {
                    blocked.Add(owner);
                    issues.Add(new OfcmIssue(owners[0].Native ? "native-conflict" : "content-conflict", message, owner));
                }
            }
        }

        foreach (var (message, owners) in PlannedBundle.Conflicts(bundles))
            foreach (var owner in owners)
            {
                blocked.Add(owner);
                issues.Add(new OfcmIssue("content-conflict", message, owner));
            }

        var templates = registries.Where(pair => !blocked.Contains(pair.Key))
            .SelectMany(pair => pair.Value.Items.Select(item => (Owner: pair.Key, Item: item)))
            .ToDictionary(row => row.Item.SystemId, StringComparer.Ordinal);
        ItemTemplateOrder.Plan(templates.Values.Select(t => t.Item), (cycle, message) =>
        {
            foreach (var owner in cycle.Select(item => templates[item.SystemId].Owner).Distinct())
            {
                blocked.Add(owner);
                issues.Add(new OfcmIssue("content", message, owner));
            }
        });

        var available = new Dictionary<string, AssetContentDefinition>(StringComparer.Ordinal);
        var managed = new List<string>();
        var ordered = new List<ModManifest>();
        foreach (var mod in resolved.Ordered)
        {
            if (blocked.Contains(mod.Id)) continue;
            var dependency = mod.Dependencies.FirstOrDefault(blocked.Contains);
            if (dependency == null)
            {
                // Mirror activation order. Earlier managed entrypoints can contribute
                // dynamic assets, which are checked against the live registry by OfcmHost.
                var registry = registries[mod.Id];
                try
                {
                    registry.ValidateFishProviders(mod, registries);
                    registry.ValidateOwnerReferences(mod.Id, id => available.ContainsKey(id) ||
                        managed.Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal)), available);
                }
                catch (Exception e)
                {
                    blocked.Add(mod.Id);
                    issues.Add(new OfcmIssue("content", e.Message, mod.Id, e));
                    continue;
                }
                foreach (var asset in registry.Assets) available.Add(asset.Id, asset);
                if (mod.Runtime == ModRuntimeKinds.Managed || mod.EntryAssembly != null)
                    managed.Add(mod.Id + ".");
                ordered.Add(mod);
                continue;
            }
            blocked.Add(mod.Id);
            issues.Add(new OfcmIssue("dependency", $"Dependency '{dependency}' failed content preflight.", mod.Id));
        }
        items.RemoveAll(item => blocked.Contains(item.ModId));
        items.Sort((a, b) => StringComparer.Ordinal.Compare(a.ContentId, b.ContentId));
        species.RemoveAll(row => blocked.Contains(row.ModId));
        species.Sort((a, b) => StringComparer.Ordinal.Compare(a.ContentId, b.ContentId));
        return new ContentPreflight(ordered, issues, items, species)
        {
            DeclaredContent = new ContentIndex(ordered.SelectMany(mod => registries[mod.Id].All)),
            Runtime = ordered.ToDictionary(m => m.Id, m => runtime[m.Id], StringComparer.Ordinal),
            Waters = ordered.SelectMany(mod => PlannedWater.Read(mod.Id, registries[mod.Id])).OrderBy(w => w.ContentId, StringComparer.Ordinal).ToArray(),
            Maps = ordered.SelectMany(mod => registries[mod.Id].Maps.Select(map => new PlannedMap(mod.Id, map)))
                .OrderBy(row => row.Map.Id, StringComparer.Ordinal).ToArray(),
            GearModels = gearModels.Where(g => !blocked.Contains(g.ModId))
                .OrderBy(g => g.GearId, StringComparer.Ordinal).ToArray(),
            Bundles = bundles.Where(b => !blocked.Contains(b.ModId))
                .OrderBy(b => b.ContentId, StringComparer.Ordinal).ToArray()
        };
    }
}
