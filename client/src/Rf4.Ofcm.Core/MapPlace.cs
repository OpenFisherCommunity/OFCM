using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed record MapPlace(string Id, string Kind, string Title, uint? Spot)
{
    public string? ShopId { get; init; }

    public static IReadOnlyList<MapPlace> List(MapContentDefinition map)
    {
        var places = new List<MapPlace>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var point in map.PointsOfInterest)
        {
            if (!ids.Add(point.Id)) throw new InvalidDataException($"Map '{map.Id}' has duplicate POI '{point.Id}'.");
            if (point.Kind is not ("npc" or "shop") && string.IsNullOrWhiteSpace(point.Interaction)) continue;
            if (point.Properties.TryGetValue("shopId", out var shop) &&
                (point.Kind != "shop" || string.IsNullOrWhiteSpace(shop)))
                throw new InvalidDataException($"Map '{map.Id}' POI '{point.Id}' has invalid shopId.");
            places.Add(new MapPlace(point.Id, point.Kind, Label(point), null) { ShopId = shop });
        }
        foreach (var (spot, spawn) in MapRoutes.SpotSpawns(map).OrderBy(row => row.Key))
        {
            var point = map.PointsOfInterest.Single(p => p.Id == spawn.PoiId);
            places.Add(new MapPlace(point.Id, "travel", Label(point), spot));
        }
        return places;
    }

    private static string Label(MapPointOfInterestDefinition point) =>
        !string.IsNullOrWhiteSpace(point.DisplayName) ? point.DisplayName :
        point.Properties.GetValueOrDefault("displayName") ?? point.Id;
}
