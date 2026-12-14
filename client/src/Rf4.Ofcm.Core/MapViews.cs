using System.Runtime.CompilerServices;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record MapViews(string? PreviewAssetId, string? MinimapAssetId, string? MaskAssetId)
{
    private static readonly ConditionalWeakTable<MapContentDefinition, MapViews> Cache = new();
    private static readonly MapViews Empty = new(null, null, null);

    public static MapViews ForMap(MapContentDefinition map) => Cache.GetValue(map, Parse);

    private static MapViews Parse(MapContentDefinition map)
    {
        if (!map.DataJson.AsSpan().TrimStart().StartsWith("{")) return Empty;
        using var doc = JsonDocument.Parse(map.DataJson);
        if (!doc.RootElement.TryGetProperty("mapViews", out var views)) return Empty;
        if (views.ValueKind != JsonValueKind.Object || views.EnumerateObject().Any(p =>
            p.Name is not ("previewAssetId" or "minimapAssetId" or "maskAssetId") ||
            p.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(p.Value.GetString())))
            throw new InvalidDataException($"Map '{map.Id}' data.mapViews requires named texture asset IDs.");
        string? Id(string key) => views.TryGetProperty(key, out var prop) ? prop.GetString() : null;
        var result = new MapViews(Id("previewAssetId"), Id("minimapAssetId"), Id("maskAssetId"));
        if (result.MinimapAssetId == null && result.MaskAssetId != null)
            throw new InvalidDataException($"Map '{map.Id}' maskAssetId requires minimapAssetId.");
        if (result.MinimapAssetId != null && string.IsNullOrWhiteSpace(map.AssetBundleFile))
            throw new InvalidDataException($"Map '{map.Id}' minimapAssetId requires an independent scene bundle.");
        return result;
    }

    public IEnumerable<string> TextureIds() =>
        new[] { PreviewAssetId, MinimapAssetId, MaskAssetId }.OfType<string>().Distinct(StringComparer.Ordinal);
}
