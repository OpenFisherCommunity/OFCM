using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal static class MapPlaceReply
{
    // The gateway only restricts NPCs and shops with onMap or a linked shelf.
    // Other prompts can be delivered remotely, even when they include a map ID.
    internal static bool MayShowPrompt(JsonElement payload, Func<string, MapContentDefinition?> findMap,
        Func<string?> activeMapId)
    {
        if (!payload.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
            kind.GetString() is not ("npc" or "shop") ||
            !payload.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
            return true;

        // Match Go's case-insensitive field decoding, including later overrides.
        var onMap = false;
        var linked = false;
        foreach (var field in properties.EnumerateObject())
        {
            if (field.Name.Equals("onMap", StringComparison.OrdinalIgnoreCase) &&
                field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                onMap = field.Value.GetBoolean();
            if (field.Name.Equals("shopId", StringComparison.OrdinalIgnoreCase) &&
                field.Value.ValueKind == JsonValueKind.String)
                linked = field.Value.GetString()!.Length > 0;
        }
        return (!onMap && !linked) || MayOpen(payload, findMap, activeMapId);
    }

    // Only a POI reply from a registered bundle map has a client-verifiable scene.
    internal static bool MayOpen(JsonElement payload, Func<string, MapContentDefinition?> findMap,
        Func<string?> activeMapId)
    {
        if (!payload.TryGetProperty("mapId", out var mapId) || mapId.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(mapId.GetString()) ||
            !payload.TryGetProperty("poiId", out var poiId) || poiId.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(poiId.GetString())) return true;

        return MayUseMap(mapId.GetString()!.Trim(), findMap, activeMapId);
    }

    internal static bool MayUseShop(OfcmShopPresentation shop, Func<string, MapContentDefinition?> findMap,
        Func<string?> activeMapId) =>
        shop.MapId.Length == 0 || shop.PoiId.Length == 0 || MayUseMap(shop.MapId, findMap, activeMapId);

    private static bool MayUseMap(string id, Func<string, MapContentDefinition?> findMap, Func<string?> activeMapId)
    {
        var map = findMap(id);
        return map is null || string.IsNullOrWhiteSpace(map.AssetBundleFile) || map.Id == activeMapId();
    }
}
