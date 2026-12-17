using Rf4.Ofcm.Core;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.BepInEx;

// One presentation per system ID. No Unity objects, item copies, prices or
// save state belong in this projection; it can also be checked by pack tools.
internal sealed record ItemPresentation(string Id, string Name, string Description,
    string Manufacturer, string TemplateId, string? PreviewModel, string? PreviewEffect,
    string? ShopIcon, string? InventoryIcon, bool StandalonePreview,
    IReadOnlyDictionary<string, uint>? WearFinish)
{
    // The authored key is a shared material NAME, never a resource path or a
    // renderer index. Only the new hand-held instance may receive this tint.
    private static IReadOnlyDictionary<string, uint>? ParseFinish(ItemContentDefinition item, Action<string>? warn)
    {
        if (!item.Properties.TryGetValue("wearFinish", out var value)) return null;
        if (item.CategoryId is 3 or 6 && value is { Length: > 0 and <= 840 })
        {
            var pairs = value.Split(';');
            if (pairs.Length <= 8)
            {
                var colors = new Dictionary<string, uint>(StringComparer.Ordinal);
                foreach (var pair in pairs)
                {
                    var colon = pair.IndexOf(':');
                    if (colon is < 1 or > 96 || pair.Length != colon + 8 || pair[colon + 1] != '#' ||
                        !uint.TryParse(pair.AsSpan(colon + 2), System.Globalization.NumberStyles.AllowHexSpecifier,
                            System.Globalization.CultureInfo.InvariantCulture, out var rgb)) break;
                    var key = pair[..colon];
                    if (key.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '-' or '.')) ||
                        !colors.TryAdd(key, rgb)) break;
                }
                if (colors.Count == pairs.Length) return colors;
            }
        }
        warn?.Invoke($"Item {item.Id}: invalid wearFinish. Expected up to eight material:#RRGGBB entries for a rod or reel.");
        return null;
    }

    internal static Dictionary<string, ItemPresentation> Build(IContentCatalog catalog, Action<string>? warn = null)
    {
        var result = new Dictionary<string, ItemPresentation>(StringComparer.Ordinal);
        var owners = catalog.All.Where(x => x.Kind == "item")
            .ToDictionary(x => x.Id, x => x.OwnerModId, StringComparer.Ordinal);
        // A mounted component has no listing but must resolve to its system ID
        // just like its parent, including nativeAppend-only declarative packs.
        var packs = catalog.All.Where(CommunityShelf.UsesNativeShop)
            .OrderBy(x => x.Id, StringComparer.Ordinal).GroupBy(x => x.OwnerModId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var assets = catalog.Assets.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var offers = CommunityShelf.Descriptions(catalog.All)
            .ToDictionary(x => x.Id, StringComparer.Ordinal);
        var nativeKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in ItemTemplateOrder.Build(catalog.Items))
        {
            // The branded fallback bundle belongs to the original native
            // model, not to an intermediate extension's display brand.
            if (item.TemplateSystemId is not { } source) continue;
            nativeKeys[item.SystemId] = nativeKeys.GetValueOrDefault(source, source);
            if (!owners.TryGetValue(item.Id, out var owner) ||
                !ContentSystemId.BelongsTo(owner, item.SystemId)) continue;
            offers.TryGetValue(item.SystemId, out var listing);
            if (listing?.Source?.OwnerModId != owner) listing = null;
            var pack = listing?.Source ?? packs.GetValueOrDefault(owner);
            if (pack == null && item.Properties.GetValueOrDefault("exportItem") != "true" &&
                !item.Properties.Keys.Any(k => k is "previewModel" or "previewEffect" or "shopIcon" or "inventoryIcon" or "wearFinish"))
                continue;
            string? Slot(string key, AssetContentKind kind = AssetContentKind.ItemModel)
            {
                if (!item.Properties.TryGetValue(key, out var id)) return null;
                if (item.AssetIds.Contains(id, StringComparer.Ordinal) &&
                    catalog.TryGet(id, out var resource) && resource?.OwnerModId == owner &&
                    resource.Kind == "asset." + kind && assets.TryGetValue(id, out var asset) &&
                    asset.Kind == kind && !asset.IsAssetOverride &&
                    (kind == AssetContentKind.ItemIcon || asset.AssetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) &&
                    asset.BundleMetadata is { HasSha256: true, HasUnityVersion: true, AllowMonoBehaviour: false })
                    return id;
                warn?.Invoke($"Item {item.Id}: ignoring invalid {key} '{id}'; keeping native presentation.");
                return null;
            }
            var maker = item.Properties.GetValueOrDefault("manufacturer") ??
                        pack?.Properties.GetValueOrDefault("manufacturer");
            if (string.IsNullOrWhiteSpace(maker)) maker = pack?.DisplayName ?? item.BrandKey ?? owner;
            var model = Slot("previewModel");
            var effect = Slot("previewEffect");
            var independent = item.Properties.GetValueOrDefault("previewSource") == "standalone";
            if (independent && model == null)
                warn?.Invoke($"Item {item.Id}: standalone preview requires an owned previewModel. Using native presentation.");
            result[item.SystemId] = new ItemPresentation(item.SystemId, item.DisplayName,
                item.Properties.GetValueOrDefault("description") ?? listing?.Description ?? "", maker.Trim(), nativeKeys[item.SystemId],
                model, effect == model ? null : effect, Slot("shopIcon", AssetContentKind.ItemIcon),
                Slot("inventoryIcon", AssetContentKind.ItemIcon), independent && model != null,
                ParseFinish(item, warn));
        }
        return result;
    }
}
