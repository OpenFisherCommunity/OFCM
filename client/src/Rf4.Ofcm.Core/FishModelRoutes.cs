using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record PlannedFish(string ModId, string ContentId, string FishKey, IReadOnlyList<string> ModelAssetIds)
{
    public IReadOnlyList<string> MapKeys { get; init; } = Array.Empty<string>();
    public double Weight { get; init; } = 1;
    public bool ExportFish { get; init; }
}

public sealed record FishModelRoute(string FishKey, string RequestId, string AssetId, bool Family)
{
    public bool DorsalView { get; init; }
}

/// <summary>Routes independent prefabs without claiming an entire native bundle.</summary>
public static class FishModelRoutes
{
    public static IReadOnlyList<FishModelRoute> Build(IReadOnlyList<FishContentDefinition> fish,
        IReadOnlyList<AssetContentDefinition> assets)
    {
        var byId = assets.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var routes = new List<FishModelRoute>();
        var requests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Claim(string key, string id)
        {
            if (!requests.TryAdd(key, id))
                throw new InvalidDataException($"Fish request '{key}' claimed by '{requests[key]}' and '{id}'.");
        }

        foreach (var asset in assets)
        {
            if (asset.IsAssetOverride && string.Equals(asset.SourceBundle, "fishes", StringComparison.OrdinalIgnoreCase))
                Claim(asset.SourceAssetId!, asset.Id);
            if (asset.Properties.TryGetValue("fishView", out var view) &&
                (view is not ("side" or "dorsal") || !asset.Properties.ContainsKey("fishRole")))
                throw new InvalidDataException($"'{asset.Id}' requires a fishRole and a side or dorsal fishView.");
            if (asset.Properties.TryGetValue("fishRole", out var role) &&
                (asset.Kind != AssetContentKind.FishModel || asset.IsAssetOverride || role is not ("family" or "model")))
                throw new InvalidDataException($"'{asset.Id}' requires an independent FishModel with fishRole family or model.");
        }

        foreach (var species in fish)
        {
            var start = routes.Count;
            foreach (var id in species.ModelAssetIds)
            {
                // Untagged references retain their existing explicit override or dependency behavior.
                if (!byId.TryGetValue(id, out var asset) || !asset.Properties.TryGetValue("fishRole", out var role))
                    continue;
                var family = role == "family";
                var request = family ? species.FishKey : species.FishKey + "_m";
                Claim(request, id);
                bool dorsal = asset.Properties.TryGetValue("fishView", out var pose) && pose == "dorsal";
                if (routes.Count != start && routes[start].DorsalView != dorsal)
                    throw new InvalidDataException($"Fish '{species.Id}' requires the same fishView on family and model.");
                routes.Add(new FishModelRoute(species.FishKey, request, id, family) { DorsalView = dorsal });
            }
            if (routes.Count != start && !routes.Skip(start).Any(route => route.Family))
                throw new InvalidDataException($"Fish '{species.Id}' has a model but no family prefab.");
        }
        return routes;
    }
}
