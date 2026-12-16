using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.BepInEx;

internal static class MapShopReply
{
    // Only a POI reply from a registered bundle map has a client-verifiable scene.
    internal static bool MayOpen(JsonElement payload, Func<string, MapContentDefinition?> findMap,
        Func<string?> activeMapId)
    {
        if (!payload.TryGetProperty("mapId", out var mapId) || mapId.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(mapId.GetString()) ||
            !payload.TryGetProperty("poiId", out var poiId) || poiId.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(poiId.GetString())) return true;

        var map = findMap(mapId.GetString()!.Trim());
        return map is null || string.IsNullOrWhiteSpace(map.AssetBundleFile) || map.Id == activeMapId();
    }
}
