using System.Text.Json;
using System.Globalization;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

// Resolve forward references after all content files belonging to this mod
// have been read. Two maps may use the same native store name.
internal sealed class CounterRegistration
{
    private readonly Dictionary<string, MapContentDefinition> _maps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _items = new(StringComparer.Ordinal);
    private readonly List<JsonElement> _counters = new();

    internal void AddMap(MapContentDefinition map) => _maps[map.MapKey] = map;

    internal void Collect(string? kind, JsonElement row)
    {
        if (kind == "shop" && Get(row, "data") is { ValueKind: JsonValueKind.Object } data &&
            data.TryGetProperty("counter", out _))
            _counters.Add(row.Clone());
        if (kind == "item" && Get(row, "systemId") is { ValueKind: JsonValueKind.String } key)
            _items[key.GetString()!] = row.Clone();
    }

    private static JsonElement Get(JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) ? value : default;
    private static string Text(JsonElement row, string name) =>
        Get(row, name) is { ValueKind: JsonValueKind.String } field ? field.GetString()! : "";
    private static long Number(JsonElement row, string name, long missing = -1) =>
        Get(row, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var n) ? n :
            Get(row, name).ValueKind == JsonValueKind.Undefined ? missing : -1;

    internal void Validate()
    {
        var entrances = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var shop in _counters)
        {
            var id = Text(shop,"id");
            var data = Get(shop,"data");
            var counter = Get(data,"counter");
            var key = Text(counter,"mapKey");
            var kind = Text(counter,"kind");
            InvalidDataException Error(string detail) => new($"OFCM counter '{id}' on '{key}': {detail}");
            if (key.Length == 0 || !_maps.TryGetValue(key,out var map) || map.ServerLocationKey != key)
                throw Error("map not owned by this mod or server location differs.");
            using var doc = JsonDocument.Parse(map.DataJson);
            var travel = Get(doc.RootElement,"travel");
            if (travel.ValueKind != JsonValueKind.Object) throw Error("map has no registered travel entry.");
            var names = Get(counter,"entrances");
            if (names.ValueKind != JsonValueKind.Array || names.GetArrayLength() == 0)
                throw Error("missing entrances.");
            void Register(string value)
            {
                if (string.IsNullOrWhiteSpace(value) || value.Trim() != value) throw Error("invalid entrance.");
                var route = key + "\0" + value;
                if (!entrances.TryAdd(route,id))
                    throw Error($"entrance '{value}' conflicts with '{entrances[route]}'.");
            }
            Register(id);
            var native = Text(Get(shop,"properties"),"nativeStoreId");
            if (native.Length > 0) Register(native);
            foreach (var name in names.EnumerateArray()) Register(name.GetString() ?? "");
            var stations = new HashSet<long>();
            var vehicles = Get(counter,"vehicles");
            if (vehicles.ValueKind != JsonValueKind.Undefined)
            {
                foreach (var v in vehicles.EnumerateArray())
                {
                    int station = (kind,v.GetString()) switch
                    {
                        ("boatRental","boatA") => 2, ("boatRental","boatB") => 1,
                        ("atvRental","atv") => 4, _ => 0
                    };
                    if (station == 0 || !stations.Add(station)) throw Error("invalid or duplicate vehicle class.");
                }
            }
            bool rental = kind is "boatRental" or "atvRental";
            if ((!rental && kind is not ("mapOffice" or "shop")) || rental != (stations.Count > 0))
                throw Error("invalid role or missing vehicle class.");
            var offers = Get(data,"items");
            if (offers.ValueKind != JsonValueKind.Array || offers.GetArrayLength() == 0) throw Error("empty shelf.");
            var products = new HashSet<string>(StringComparer.Ordinal);
            var served = new HashSet<long>();
            foreach (var offer in offers.EnumerateArray())
            {
                var system = Text(offer,"itemId");
                var silver = Number(offer,"silver",0);
                var gold = Number(offer,"gold",0);
                if (system.Length == 0 || !products.Add(system) || !_items.TryGetValue(system,out var item) ||
                    silver < 0 || gold < 0 || (silver == 0 && gold == 0) || Number(offer,"stock",9999) is < 0 or > uint.MaxValue)
                    throw Error($"missing, duplicate or invalid offer '{system}'.");
                var category = Number(item,"categoryId");
                if (kind == "shop")
                {
                    if (category is 39 or 40) throw Error($"item '{system}' needs a rental or map counter.");
                    continue;
                }
                var client = Get(item,"configFields");
                var server = Get(item,"serverAttributes");
                if (Text(client,"dhaenhabecc") != key || Text(server,"dhaenhabecc") != key)
                    throw Error($"item '{system}' belongs to another map.");
                if (kind == "mapOffice")
                {
                    if (category != 40 || Text(Get(travel,"paperMap"),"systemId") != system)
                        throw Error($"incorrect paper map '{system}'.");
                    continue;
                }
                var n = Number(server,"algmimlfbdj");
                var duration = Number(server,"gloegohmand");
                if (category != 39 || !stations.Contains(n) || duration is <= 0 or > int.MaxValue ||
                    Text(client,"algmimlfbdj") != n.ToString(CultureInfo.InvariantCulture) ||
                    Text(client,"gloegohmand") != duration.ToString(CultureInfo.InvariantCulture))
                    throw Error($"ticket '{system}' has the wrong station or duration.");
                served.Add(n);
            }
            if (!served.SetEquals(stations)) throw Error("a declared vehicle has no ticket.");
        }
    }
}
