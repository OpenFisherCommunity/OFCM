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
                if (map.PointsOfInterest.Any(p => p.Kind == "workshop" || p.Properties.ContainsKey("nativeShelf") ||
                    p.Kind == "shop" && p.Interaction is "food" or "tools"))
                    throw new InvalidDataException($"Missing water services: {map.Id}");
                if (map.PointsOfInterest.Any(p => p.Interaction == "boatstation"))
                    throw new InvalidDataException($"Missing water ticket policy: {map.Id}");
                continue;
            }
            string? station = null;
            using var mapData = JsonDocument.Parse(map.DataJson);
            var runtime = mapData.RootElement.GetProperty("waterRuntime");
            var tickets = TicketItems(owner, map, runtime, goods);
            bool dedicated = map.PointsOfInterest.Any(p => p.Kind == "shop" && p.Interaction == "boatstation");
            var piers = new HashSet<string>(StringComparer.Ordinal);
            bool office = false, market = false;
            var nativeShelves = new HashSet<string>(StringComparer.Ordinal);
            foreach (var poi in map.PointsOfInterest)
            {
                if (poi.Properties.TryGetValue("nativeShelf", out var shelf) && !string.IsNullOrEmpty(shelf))
                {
                    var expected = poi.Interaction switch
                    {
                        "fishing" => "fishing_store_01",
                        "food" => "food_store_02",
                        "tools" => "tool_store_01",
                        _ => null
                    };
                    if (poi.Kind != "shop" || shelf != expected || !nativeShelves.Add(shelf))
                        throw new InvalidDataException($"Invalid water native shelf: {map.Id}/{poi.Id}");
                }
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
                bool ticketShop = dedicated ? boatstation : admin;
                var key = poi.Properties.GetValueOrDefault("shopId") ?? "";
                // A shared station is bound and validated once per map. A normal
                // counter can never reuse its ID, including on a different map.
                if (boatstation && (tickets.Count == 0 || string.IsNullOrWhiteSpace(poi.Id) ||
                    !piers.Add(poi.Id) || !string.IsNullOrEmpty(poi.Properties.GetValueOrDefault("marketId"))))
                    throw new InvalidDataException($"Invalid water pier: {map.Id}/{poi.Id}");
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
                        poi.Interaction == "food" && item.CategoryId != 26 ||
                        poi.Interaction == "tools" && item.CategoryId is not (41 or 42) ||
                        (id == plan.PaperItemId) != (item.CategoryId == 40))
                        throw new InvalidDataException($"Invalid water listing: {key}/{id}");
                    // A legacy office also sells the paper map. A dedicated station sells only tickets.
                    if (tickets.Contains(id) ? !ticketShop : boatstation)
                        throw new InvalidDataException($"Invalid water ticket listing: {key}/{id}");
                    if (id != plan.PaperItemId) continue;
                    using var config = JsonDocument.Parse(item.ServerAttributesJson);
                    if (!admin || item.ConfigFields.GetValueOrDefault("dhaenhabecc") != WaterRoutes.Location(map) ||
                        config.RootElement.GetProperty("dhaenhabecc").GetString() != WaterRoutes.Location(map))
                        throw new InvalidDataException($"Wrong paper map location: {id}");
                }
                if (seen.Count == 0 || (admin && !seen.Contains(plan.PaperItemId)) ||
                    ticketShop && !seen.IsSupersetOf(tickets))
                    throw new InvalidDataException($"Missing water store inventory or paper map: {key}");
            }
            if (office != (plan.PaperItemId.Length > 0) || tickets.Count > 0 && !office)
                throw new InvalidDataException($"The paper map and administration must be paired: {map.Id}");
        }

        if (shops.Count != 0) throw new InvalidDataException($"Unbound water store: {shops.Keys.First()}");
    }

    private static HashSet<string> TicketItems(string owner, MapContentDefinition map, JsonElement runtime,
        IReadOnlyDictionary<string, ItemContentDefinition> goods)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!runtime.GetProperty("services").TryGetProperty("ticketItemIds", out var policy)) return ids;
        if (policy.ValueKind != JsonValueKind.Object ||
            !runtime.TryGetProperty("transport", out var transport) || transport.ValueKind != JsonValueKind.Object ||
            !transport.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var v) || v != 1 ||
            !transport.TryGetProperty("vehicles", out var vehicles) || vehicles.ValueKind != JsonValueKind.Array ||
            vehicles.GetArrayLength() is < 1 or > 12)
            throw new InvalidDataException($"Invalid water ticket policy or transport: {map.Id}");

        var kinds = new HashSet<string>(StringComparer.Ordinal);
        var location = WaterRoutes.Location(map);
        foreach (var key in policy.EnumerateObject())
        {
            if (key.Name is not ("skiff" or "atv") || !kinds.Add(key.Name) ||
                key.Value.ValueKind != JsonValueKind.String || key.Value.GetString() is not { Length: > 0 } raw ||
                raw != raw.Trim())
                throw new InvalidDataException($"Invalid water ticket: {map.Id}/{key.Name}");
            var id = ContentSystemId.Resolve(owner, raw);
            if (!ids.Add(id) || !goods.TryGetValue(id, out var item) || item.CategoryId != 39 ||
                item.ConfigFields.GetValueOrDefault("dhaenhabecc") != location)
                throw new InvalidDataException($"Invalid water ticket binding: {map.Id}/{id}");
            using var data = JsonDocument.Parse(item.ServerAttributesJson);
            var attrs = data.RootElement;
            if (attrs.ValueKind != JsonValueKind.Object ||
                !attrs.TryGetProperty("dhaenhabecc", out var level) || level.ValueKind != JsonValueKind.String ||
                level.GetString() != location || !attrs.TryGetProperty("gloegohmand", out var duration) ||
                duration.ValueKind != JsonValueKind.Number || !duration.TryGetInt32(out var minutes) ||
                minutes is < 1 or > 10080)
                throw new InvalidDataException($"Invalid water ticket location or duration: {map.Id}/{id}");
        }
        var fleet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var vehicle in vehicles.EnumerateArray())
        {
            if (vehicle.ValueKind != JsonValueKind.Object || !vehicle.TryGetProperty("kind", out var kind) ||
                kind.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"Invalid water vehicle kind: {map.Id}");
            fleet.Add(kind.GetString()!);
        }
        if (!fleet.SetEquals(kinds)) throw new InvalidDataException($"Water ticket types do not match vehicles: {map.Id}");
        return ids;
    }
}
