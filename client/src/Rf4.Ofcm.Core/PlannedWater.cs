using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

/// <summary>Effective bindings for one validated water. No generated IDs or live player state.</summary>
public sealed record PlannedWater(string ModId, string ContentId, string MapKey, string Location,
    string ChartAssetId, string MinimapAssetId, string? PaperItemId, int? MarketPercent,
    int? WeatherHours, int ZoneCount, IReadOnlyList<PlannedSpecies> Species,
    IReadOnlyList<WaterVehicle> Vehicles, IReadOnlyList<PlannedCounter> Counters)
{
    // The caller has resolved local aliases and validated the complete owner. Read only
    // the map's own roster and bound counters, not every fish or shop in the package.
    internal static IEnumerable<PlannedWater> Read(string owner, ContentRegistry registry)
    {
        var maps = registry.Maps.Where(WaterRoutes.IsIndependent).ToArray();
        if (maps.Length == 0) yield break;
        var shops = registry.All.Where(d => d.Kind == "shop").ToDictionary(d => d.Id);
        foreach (var map in maps)
        {
            using var doc = JsonDocument.Parse(map.DataJson);
            var root = doc.RootElement;
            var runtime = root.GetProperty("waterRuntime");
            var chart = WaterRoutes.Describe(map);
            var plan = WaterRoutes.Services(map);
            var roster = map.FishRoster.Select(f => new PlannedSpecies(f.FishKey, null, f.ProviderModId)).ToArray();
            if (root.TryGetProperty("fishRoster", out var rows) && rows.ValueKind == JsonValueKind.Array &&
                rows.GetArrayLength() > 0 && rows[0].ValueKind == JsonValueKind.Object &&
                rows[0].TryGetProperty("habitat", out _))
                roster = rows.EnumerateArray().Select(row => new PlannedSpecies(
                    row.GetProperty("fishKey").GetString()!,
                    row.GetProperty("habitat").GetProperty("source").GetString(),
                    row.TryGetProperty("providerModId", out var provider) ? provider.GetString() : null)).ToArray();

            var counters = new List<PlannedCounter>();
            foreach (var point in map.PointsOfInterest)
            {
                if (point.Kind is not ("market" or "workshop" or "shop")) continue;
                var binding = point.Kind == "workshop" ? WaterRoutes.WorkshopId(map, point.Id)
                    : point.Properties.GetValueOrDefault(point.Kind == "shop" ? "shopId" : "marketId");
                string[]? offers = null;
                if (plan != null && point.Kind == "shop")
                {
                    using var inventory = JsonDocument.Parse(shops[binding!].DataJson);
                    offers = inventory.RootElement.GetProperty("items").EnumerateArray()
                        .Select(row => ContentSystemId.Resolve(owner, row.GetProperty("itemId").GetString()!)).ToArray();
                }
                counters.Add(new(point.Id, point.Kind, point.Interaction, binding, offers));
            }

            yield return new(owner, map.Id, map.MapKey, WaterRoutes.Location(map),
                chart.AssetId, map.Properties.GetValueOrDefault("minimapAssetId", chart.AssetId),
                plan?.PaperItemId is { Length: > 0 } paper ? paper : null, plan?.MarketPercent,
                runtime.TryGetProperty("climate", out var climate) ? climate.GetProperty("hours").GetArrayLength() : null,
                runtime.GetProperty("zones").GetArrayLength(), roster, WaterTransport.Read(map, chart), counters);
        }
    }
}

// Legacy rosters have no habitat source. Legacy counters have no scoped inventory.
public sealed record PlannedSpecies(string FishKey, string? Source, string? ProviderModId = null);
public sealed record PlannedCounter(string PointId, string Kind, string? Interaction, string? Binding, IReadOnlyList<string>? Items);
