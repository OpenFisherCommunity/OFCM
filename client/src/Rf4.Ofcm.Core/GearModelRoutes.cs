using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record GearModelRoute(string ModId, string GearId, string ItemId, string SystemId,
    string GearKind, string Bundle, string Component, string ModelAssetId, string? IconAssetId, string? MaterialAssetId)
{
    public IEnumerable<string> RequestComponents
    {
        get
        {
            yield return Component;
            if (Component == "SpinnerLureAsset") yield return "LureAsset";
        }
    }
    public string? BrandBundle { get; init; }
    public string? MaterialRenderer { get; init; }
    public int MaterialSlot { get; init; }
    public string? TextureAssetId { get; init; }
    public string? TextureProperty { get; init; }
    public IReadOnlyList<GearMount> Mounts { get; init; } = Array.Empty<GearMount>();
    public IEnumerable<string> RequestBundles
    {
        get
        {
            yield return Bundle;
            if (BrandBundle != null) yield return BrandBundle;
        }
    }
}

public sealed record GearMount(string ItemId, string Path);

/// <summary>Map an opted-in gear item to one typed request without replacing a game bundle.</summary>
public static class GearModelRoutes
{
    private static readonly Dictionary<string, (string Bundle, string Component)> Kinds = new(StringComparer.Ordinal)
    {
        ["boat"] = ("boats", "BoatAsset"),
        ["boatEngine"] = ("boats", "BoatEngineAsset"),
        ["rod"] = ("rods", "RodAsset"),
        ["reel"] = ("reels", "ReelAsset"),
        ["line"] = ("lines", "LineAsset"),
        ["float"] = ("bobbers", "BobberAsset"),
        ["hook"] = ("hooks", "HookAsset"),
        ["bait"] = ("baits", "BaitAsset"),
        ["lure"] = ("lures", "LureAsset"),
        ["spinnerLure"] = ("lures", "SpinnerLureAsset"),
        ["rodBlank"] = ("rods", "RodBlankAsset"),
        ["rodGrip"] = ("rods", "RodGripAsset"),
        ["rodRingSet"] = ("rod_rings", "RodRingSetAsset"),
        ["reelSpool"] = ("reels", "ReelSpoolAsset")
    };

    // System IDs and content IDs occupy different namespaces. Never guess if they overlap.
    public static IReadOnlyDictionary<string, string> ShopIcons(IEnumerable<GearModelRoute> routes,
        IEnumerable<ItemContentDefinition> items)
    {
        var icons = routes.Where(g => g.IconAssetId != null)
            .ToDictionary(g => g.ItemId, g => g.IconAssetId!, StringComparer.Ordinal);
        if (icons.Count == 0) return icons;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            foreach (var key in new[] { item.Id, item.SystemId }.Distinct(StringComparer.Ordinal))
            {
                if (!seen.Add(key)) result.Remove(key);
                else if (icons.TryGetValue(item.Id, out var icon)) result.Add(key, icon);
            }
        }
        return result;
    }

    public static string? BundleForComponent(string component) =>
        Kinds.Values.FirstOrDefault(v => v.Component == component).Bundle;

    private static string ValidatePath(string gearId, string path)
    {
        if (path != "." && (path.Contains('\\') || path.Split('/').Any(p =>
            string.IsNullOrWhiteSpace(p) || p is "." or ".." || p != p.Trim() || p.Any(char.IsControl))))
            throw new InvalidDataException($"Gear '{gearId}' needs a relative transform path, got '{path}'.");
        return path;
    }

    private static GearModelRoute BindVisuals(GearContentDefinition gear, GearModelRoute route)
    {
        var props = gear.Properties;
        if (props.TryGetValue("brandBundle", out var brand))
        {
            var prefix = route.Bundle + "_";
            if (route.Bundle is not ("rods" or "reels" or "lures") || !brand.StartsWith(prefix, StringComparison.Ordinal)
                || brand.Length == prefix.Length || brand[prefix.Length..].Any(c =>
                    !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')))
                throw new InvalidDataException($"Gear '{gear.Id}' has invalid brandBundle '{brand}' for {route.Bundle}.");
        }
        var renderer = props.GetValueOrDefault("materialRenderer");
        if (renderer != null)
        {
            ValidatePath(gear.Id, renderer);
            if (gear.MaterialAssetId == null && gear.TextureAssetId == null)
                throw new InvalidDataException($"Gear '{gear.Id}' materialRenderer requires materialAssetId or textureAssetId.");
        }
        var property = props.GetValueOrDefault("textureProperty");
        if (gear.TextureAssetId != null || property != null)
        {
            if (renderer == null || gear.TextureAssetId == null || string.IsNullOrWhiteSpace(property) ||
                property != property.Trim() || property.Any(char.IsControl))
                throw new InvalidDataException($"Gear '{gear.Id}' skin requires materialRenderer, textureAssetId and textureProperty.");
        }
        var slot = 0;
        if (props.TryGetValue("materialSlot", out var raw) && (renderer == null ||
            !int.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out slot)))
            throw new InvalidDataException($"Gear '{gear.Id}' needs materialRenderer and a non-negative materialSlot.");

        var mounts = new List<GearMount>();
        foreach (var (field, path) in props.Where(p => p.Key.StartsWith("mount.", StringComparison.Ordinal))
                     .OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var id = field["mount.".Length..];
            if (!gear.ComponentItemIds.Contains(id, StringComparer.Ordinal) || mounts.Any(m => m.Path == path))
                throw new InvalidDataException($"Gear '{gear.Id}' mount '{field}' needs a componentItemIds entry and a unique path.");
            mounts.Add(new(id, ValidatePath(gear.Id, path)));
        }
        return route with { BrandBundle = brand, MaterialRenderer = renderer, MaterialSlot = slot,
            TextureAssetId = gear.TextureAssetId, TextureProperty = property, Mounts = mounts };
    }

    public static IReadOnlyList<GearModelRoute> Build(IContentCatalog catalog)
    {
        var routes = new List<GearModelRoute>();
        var gears = catalog.Gears.Where(g => g.ModelAssetId != null || g.IconAssetId != null ||
            g.MaterialAssetId != null || g.TextureAssetId != null || g.Properties.Keys.Any(k => k is "textureProperty" or "brandBundle" or "materialRenderer" or
                "materialSlot" || k.StartsWith("mount.", StringComparison.Ordinal))).ToArray();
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
                if ((kind == AssetContentKind.ItemIcon ||
                     (kind == AssetContentKind.ItemMaterial && gear.Properties.ContainsKey("materialRenderer"))) &&
                    AssetLoadPlan.For(kind, asset.AssetPath) == AssetLoadType.GameObject)
                    throw new InvalidDataException($"Gear '{gear.Id}' {field} '{id}' loads as GameObject at '{asset.AssetPath}'; " +
                        (kind == AssetContentKind.ItemIcon ? "expected Sprite or Texture2D." : "expected Material."));
            }

            Require("modelAssetId", gear.ModelAssetId, AssetContentKind.ItemModel);
            if (assets[gear.ModelAssetId!].BundleMetadata.GameBundle is { } original && original != target.Bundle)
                throw new InvalidDataException($"Gear '{gear.Id}' cannot use gameBundle '{original}' for {gear.GearKind}.");
            if (gear.IconAssetId != null) Require("iconAssetId", gear.IconAssetId, AssetContentKind.ItemIcon);
            if (gear.MaterialAssetId != null) Require("materialAssetId", gear.MaterialAssetId, AssetContentKind.ItemMaterial);
            if (gear.TextureAssetId != null) Require("textureAssetId", gear.TextureAssetId, AssetContentKind.ItemTexture);

            var route = BindVisuals(gear, new(entry.OwnerModId, gear.Id, item.Id, item.SystemId, gear.GearKind,
                target.Bundle, target.Component, gear.ModelAssetId!, gear.IconAssetId, gear.MaterialAssetId));
            foreach (var bundle in route.RequestBundles)
            {
                var key = ContentRegistry.NormalizeResourceKey(bundle, item.SystemId);
                if (!requests.TryAdd(key, gear.Id))
                    throw new InvalidDataException($"Gear '{gear.Id}' request '{key}' conflicts with '{requests[key]}'.");
            }
            routes.Add(route);
        }

        // Only leaf parts can be mounted. A shared part can be used by several parents.
        var byItem = routes.ToDictionary(r => r.ItemId, StringComparer.Ordinal);
        foreach (var parent in routes)
        foreach (var mount in parent.Mounts)
        {
            if (!byItem.TryGetValue(mount.ItemId, out var child) || parent.ModId != child.ModId ||
                (parent.GearKind, child.GearKind) is not (("rod", "rodBlank" or "rodGrip" or "rodRingSet") or
                    ("reel", "reelSpool") or ("boat", "boatEngine")))
                throw new InvalidDataException($"Gear '{parent.GearId}' cannot mount '{mount.ItemId}'. " +
                    "Use a compatible part item with its own model in the same Mod.");
        }
        return routes;
    }
}
