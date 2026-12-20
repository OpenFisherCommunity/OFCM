using Rf4.Ofcm.Api;
using System.Text.Json;

namespace Rf4.Ofcm.Core;

// Validate the graph after the entire pack has loaded: references may cross
// files, but a neighbouring pack (even one with a common prefix) cannot fill
// in a missing counter, item or entitlement.
internal static class WaterServiceBindings
{
    internal static void Validate(string owner, IEnumerable<MapContentDefinition> maps,
        IEnumerable<ContentDefinition> definitions, IEnumerable<ItemContentDefinition> items)
    {
        var shops = definitions.Where(d => d.Kind == "shop" &&
            !string.IsNullOrEmpty(d.Properties.GetValueOrDefault("waterMapId"))).ToDictionary(d => d.Id);
        var goods = items.ToDictionary(d => d.SystemId);
        foreach (var map in maps.Where(WaterRoutes.IsIndependent))
        {
            if (WaterRoutes.Services(map) is not { } plan)
            {
                if (map.PointsOfInterest.Any(p => p.Kind == "workshop" ||
                    p.Kind == "shop" && p.Interaction is "food" or "tools"))
                    throw new InvalidDataException($"Missing water services: {map.Id}");
                if (map.PointsOfInterest.Any(p => p.Interaction == "boatstation"))
                    throw new InvalidDataException($"Missing water ticket policy: {map.Id}");
                continue;
            }
            string? station = null;
            using var mapData = JsonDocument.Parse(map.DataJson);
            var services = mapData.RootElement.GetProperty("waterRuntime").GetProperty("services");
            var tickets = new HashSet<string>(StringComparer.Ordinal);
            if (services.TryGetProperty("ticketItemIds", out var policy) && policy.ValueKind == JsonValueKind.Object)
                foreach (var key in policy.EnumerateObject())
                    if (key.Name is not ("skiff" or "atv") || key.Value.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(key.Value.GetString()) ||
                        !tickets.Add(ContentSystemId.Resolve(owner, key.Value.GetString()!)))
                        throw new InvalidDataException($"Invalid water ticket: {map.Id}/{key.Name}");
            bool office = false, market = false;
            foreach (var poi in map.PointsOfInterest)
            {
                if (poi.Kind == "market")
                {
                    if (market || poi.Interaction != "fishmarket" ||
                        string.IsNullOrWhiteSpace(poi.Properties.GetValueOrDefault("marketId")))
                        throw new InvalidDataException($"Invalid water market: {map.Id}/{poi.Id}");
                    market = true;
                    continue;
                }
                if (poi.Kind == "workshop")
                {
                    if (poi.Interaction != "repair" || string.IsNullOrWhiteSpace(poi.Id) ||
                        poi.Properties.ContainsKey("shopId") || poi.Properties.ContainsKey("marketId"))
                        throw new InvalidDataException($"Invalid water workshop: {map.Id}/{poi.Id}");
                    continue;
                }
                if (poi.Kind != "shop") continue;
                bool admin = poi.Interaction == "administration";
                bool boatstation = poi.Interaction == "boatstation";
                var key = poi.Properties.GetValueOrDefault("shopId") ?? "";
                // A shared station is bound and validated once per map. A normal
                // counter can never reuse its ID, including on a different map.
                if (boatstation && station != null)
                {
                    if (station != key) throw new InvalidDataException($"Conflicting water ticket store: {map.Id}/{poi.Id}");
                    continue;
                }
                if ((admin ? office : poi.Interaction is not ("fishing" or "food" or "tools" or "boatstation")) ||
                    !shops.Remove(key, out var shop) ||
                    shop.Properties["waterMapId"] != map.Id || shop.Properties.GetValueOrDefault("nativeStoreId") != key ||
                    !key.StartsWith(owner + ".", StringComparison.Ordinal))
                    throw new InvalidDataException($"Invalid water store: {map.Id}/{poi.Id} -> {key}");
                if (boatstation) station = key;
                office |= admin;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                using var data = JsonDocument.Parse(shop.DataJson);
                foreach (var row in data.RootElement.GetProperty("items").EnumerateArray())
                {
                    var id = ContentSystemId.Resolve(owner, row.GetProperty("itemId").GetString() ?? "");
                    if (!row.TryGetProperty("id", out var keyField) || keyField.GetString() != row.GetProperty("itemId").GetString() ||
                        !goods.TryGetValue(id, out var item) || !ContentSystemId.BelongsTo(owner, id) ||
                        !seen.Add(id) || row.GetProperty("currency").GetString() != "silver" ||
                        row.GetProperty("silver").GetInt64() <= 0 ||
                        row.TryGetProperty("gold", out var gold) && gold.GetInt64() != 0 ||
                        row.TryGetProperty("stock", out var stock) && stock.GetInt64() <= 0 ||
                        boatstation && (item.CategoryId != 39 || !tickets.Contains(id)) ||
                        poi.Interaction == "food" && item.CategoryId != 26 ||
                        poi.Interaction == "tools" && item.CategoryId is not (41 or 42) ||
                        (id == plan.PaperItemId) != (item.CategoryId == 40))
                        throw new InvalidDataException($"Invalid water listing: {key}/{id}");
                    if (id != plan.PaperItemId) continue;
                    using var config = JsonDocument.Parse(item.ServerAttributesJson);
                    if (!admin || item.ConfigFields.GetValueOrDefault("dhaenhabecc") != WaterRoutes.Location(map) ||
                        config.RootElement.GetProperty("dhaenhabecc").GetString() != WaterRoutes.Location(map))
                        throw new InvalidDataException($"Wrong paper map location: {id}");
                }
                if (seen.Count == 0 || (admin && !seen.Contains(plan.PaperItemId)) || (boatstation && !seen.SetEquals(tickets)))
                    throw new InvalidDataException($"Missing water store inventory or paper map: {key}");
            }
            if (office != (plan.PaperItemId.Length > 0))
                throw new InvalidDataException($"The paper map and administration must be paired: {map.Id}");
        }

        if (shops.Count != 0) throw new InvalidDataException($"Unbound water store: {shops.Keys.First()}");
    }
}
