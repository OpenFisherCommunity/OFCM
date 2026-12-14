using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record GearModelRoute(string ModId, string GearId, string ItemId, string SystemId,
    string GearKind, string Bundle, string Component, string ModelAssetId, string? IconAssetId, string? MaterialAssetId);

/// <summary>Map an opted-in gear item to one typed request without replacing a game bundle.</summary>
public static class GearModelRoutes
{
    private static readonly Dictionary<string, (string Bundle, string Component)> Kinds = new(StringComparer.Ordinal)
    {
        ["rod"] = ("rods", "RodAsset"),
        ["reel"] = ("reels", "ReelAsset"),
        ["line"] = ("lines", "LineAsset"),
        ["float"] = ("bobbers", "BobberAsset"),
        ["hook"] = ("hooks", "HookAsset")
    };

    public static string? BundleForComponent(string component) =>
        Kinds.Values.FirstOrDefault(v => v.Component == component).Bundle;

    public static IReadOnlyList<GearModelRoute> Build(IContentCatalog catalog)
    {
        var routes = new List<GearModelRoute>();
        var gears = catalog.Gears.Where(g => g.ModelAssetId != null || g.IconAssetId != null ||
            g.MaterialAssetId != null).ToArray();
        if (gears.Length == 0) return routes;

        var assets = catalog.Assets.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var requests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asset in assets.Values.Where(a => a.IsAssetOverride))
            requests.TryAdd(ContentRegistry.NormalizeResourceKey(asset.SourceBundle!, asset.SourceAssetId!), asset.Id);

        foreach (var gear in gears)
        {
            if (!Kinds.TryGetValue(gear.GearKind, out var target))
                throw new InvalidDataException($"Gear '{gear.Id}' cannot bind a model for gearKind '{gear.GearKind}'.");
            if (!catalog.TryGet(gear.Id, out var entry) || entry == null)
                throw new InvalidDataException($"Missing owner for gear '{gear.Id}'.");
            var item = gear.Item;
            if (!items.Add(item.Id))
                throw new InvalidDataException($"Gear '{gear.Id}' duplicates the model binding for item '{item.Id}'.");

            void Require(string field, string? id, AssetContentKind kind)
            {
                if (string.IsNullOrWhiteSpace(id) || !item.AssetIds.Contains(id, StringComparer.Ordinal))
                    throw new InvalidDataException($"Gear '{gear.Id}' needs {field} '{id}' in item.assetIds.");
                if (!assets.TryGetValue(id, out var asset) || asset.Kind != kind || asset.IsAssetOverride ||
                    !catalog.TryGet(id, out var content) || content?.OwnerModId != entry.OwnerModId)
                    throw new InvalidDataException($"Gear '{gear.Id}' {field} '{id}' must be an independent {kind} owned by '{entry.OwnerModId}'.");
                if (kind == AssetContentKind.ItemModel && !asset.AssetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Gear '{gear.Id}' model '{id}' needs a .prefab path for {target.Component}.");
            }

            Require("modelAssetId", gear.ModelAssetId, AssetContentKind.ItemModel);
            if (gear.IconAssetId != null) Require("iconAssetId", gear.IconAssetId, AssetContentKind.ItemIcon);
            if (gear.MaterialAssetId != null) Require("materialAssetId", gear.MaterialAssetId, AssetContentKind.ItemMaterial);

            var key = ContentRegistry.NormalizeResourceKey(target.Bundle, item.SystemId);
            if (!requests.TryAdd(key, gear.Id))
                throw new InvalidDataException($"Gear '{gear.Id}' request '{key}' conflicts with '{requests[key]}'.");
            routes.Add(new(entry.OwnerModId, gear.Id, item.Id, item.SystemId, gear.GearKind, target.Bundle,
                target.Component, gear.ModelAssetId!, gear.IconAssetId, gear.MaterialAssetId));
        }
        return routes;
    }
}
