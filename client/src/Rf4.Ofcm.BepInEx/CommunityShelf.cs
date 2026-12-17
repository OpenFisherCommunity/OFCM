using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

// The native list is authoritative. Intersect it with local presentation data;
// never create a second item definition or infer a price from the translated name.
internal static class CommunityShelf
{
    internal const int PageSize = 4;
    internal sealed record Listing(string Id, string Name, string Description, long Silver)
    {
        internal bool Owned { get; init; }
        internal ContentDefinition? Source { get; init; }
    }
    internal sealed record Page(string Owner, IReadOnlyList<Listing> Items)
    {
        internal int Count => Items.Count;
    }

    internal static HashSet<string> Candidates(IEnumerable<ContentDefinition> shops, string store) =>
        Pages(shops, _ => true, store).SelectMany(page => page.Items)
            .Select(item => item.Id).ToHashSet(StringComparer.Ordinal);

    internal static bool ExportsItem(ContentDefinition item) =>
        item.Kind == "item" && item.Properties.GetValueOrDefault("exportItem") == "true" &&
        item.Properties.TryGetValue("systemId", out var key) && ContentSystemId.BelongsTo(item.OwnerModId, key);

    internal static bool UsesNativeShop(ContentDefinition shop)
    {
        if (shop.Kind != "shop") return false;
        var p = shop.Properties;
        if (!string.IsNullOrWhiteSpace(p.GetValueOrDefault("nativeStoreId"))) return true;
        if (p.TryGetValue("nativeAppend", out var mode))
            return mode == "selected" && !string.IsNullOrWhiteSpace(p.GetValueOrDefault("nativeStoreIds"));
        return false;
    }

    // The visible panel identifies the store only. Its item cache can be shared
    // between shops and is not the authoritative response to 22/1.
    internal static async Task<List<Page>> FetchAsync(ContentDefinition[] shops, string store,
        IModRpcTransport transport, CancellationToken token)
    {
        var prices = new Dictionary<string, long>(StringComparer.Ordinal);
        string? owned = null;
        // A provider can publish goods without publishing a shop. Ask once
        // for the current counter's grants, regardless of pack size.
        var sources = shops.Where(ExportsItem).ToDictionary(s => s.Id, StringComparer.Ordinal);
        var placed = new Dictionary<string, Listing>(StringComparer.Ordinal);
        var includePlacements = sources.Count > 0;
        var batches = Candidates(shops, store).Chunk(24).ToList();
        if (batches.Count == 0 && includePlacements) batches.Add(Array.Empty<string>());
        foreach (var batch in batches)
        {
            token.ThrowIfCancellationRequested();
            var payload = JsonSerializer.Serialize(new { storeId = store, itemIds = batch, includePlacements });
            var reply = await transport.CallAsync("", "ofcm.shop.shelf", payload, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!reply.Ok) throw new InvalidOperationException(reply.Error ?? "Shop lookup failed");
            using var json = JsonDocument.Parse(reply.ResultJson);
            var data = json.RootElement;
            if (Text(data, "storeId") != store) throw new InvalidDataException("Store changed");
            if (includePlacements && data.TryGetProperty("placements", out var grants) && grants.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in grants.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object ||
                        !sources.TryGetValue(Text(row, "id"), out var source) ||
                        source.OwnerModId != Text(row, "owner")) continue;
                    var id = Text(row, "systemId");
                    var price = Number(row, "silver", 0);
                    if (price is < 1 or > 100000000 || id != source.Properties["systemId"]) continue;
                    placed.TryAdd(id, new Listing(id, source.DisplayName,
                        source.Properties.GetValueOrDefault("description") ?? "", price) { Source = source });
                }
            }
            includePlacements = false;
            var paper = Text(data, "ownedItemId");
            if (paper.Length > 0 && batch.Contains(paper, StringComparer.Ordinal)) owned = paper;
            foreach (var entry in data.GetProperty("prices").EnumerateObject())
                if (entry.Value.TryGetInt64(out var amount) && amount > 0)
                    prices[entry.Name] = amount;
        }
        var pages = Pages(shops, prices.ContainsKey, store, prices);
        var seen = pages.SelectMany(p => p.Items).Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var group in placed.Values.Where(i => seen.Add(i.Id)).GroupBy(i => i.Source!.OwnerModId))
            foreach (var batch in group.Chunk(PageSize))
                pages.Add(new Page(group.Key, batch));
        if (owned == null) return pages;
        return pages.Select(p => new Page(p.Owner, p.Items.Select(l =>
            l.Id == owned ? l with { Owned = true } : l).ToArray())).ToList();
    }

    private static bool Eligible(ContentDefinition shop, string store)
    {
        if (!UsesNativeShop(shop)) return false;
        var p = shop.Properties;
        if (p.TryGetValue("nativeStoreId", out var dedicated) && dedicated.Length != 0)
            return dedicated == store;
        var selected = p.TryGetValue("nativeStoreIds", out var list);
        if (selected && (store.Length == 0 || !list!.Split(',').Any(id => id.Trim() == store))) return false;
        return true;
    }

    internal static List<Page> Pages(IEnumerable<ContentDefinition> definitions, Func<string, bool> inStock, string store = "",
        IReadOnlyDictionary<string, long>? prices = null) =>
        Listings(Scope(definitions, store), s => Eligible(s, store), inStock, prices);

    // A dedicated water store owns the complete shelf. Do not ask for
    // unrelated append-only packs or leave their listings in the request.
    private static IEnumerable<ContentDefinition> Scope(IEnumerable<ContentDefinition> definitions, string store)
    {
        var all = definitions as ContentDefinition[] ?? definitions.ToArray();
        if (store.Length == 0 || !all.Any(s => s.Kind == "shop" && s.Id == store &&
            !string.IsNullOrEmpty(s.Properties.GetValueOrDefault("waterMapId")))) return all;
        return all.Where(s => s.Kind != "shop" || s.Id == store);
    }

    // Localized text is useful in the inventory even away from the seller.
    // This never authorizes a listing: FetchAsync additionally requires the store response.
    internal static IEnumerable<Listing> Descriptions(IEnumerable<ContentDefinition> definitions) =>
        Listings(definitions, UsesNativeShop, _ => true, null).SelectMany(page => page.Items);

    private static List<Page> Listings(IEnumerable<ContentDefinition> definitions,
        Func<ContentDefinition, bool> eligible, Func<string, bool> inStock,
        IReadOnlyDictionary<string, long>? prices)
    {
        // Prefixes can overlap (e.g. port and port.west). Check ownership
        // before deduplication so an earlier unrelated shop cannot shadow one.
        var all = definitions as ContentDefinition[] ?? definitions.ToArray();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in all.Where(x => x.Kind == "item"))
            if (item.Properties.TryGetValue("systemId", out var key) && !owners.TryAdd(key, item.OwnerModId))
                owners[key] = string.Empty;
        var result = new List<Page>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var shop in all.Where(eligible)
                     .OrderBy(s => s.OwnerModId, StringComparer.Ordinal).ThenBy(s => s.Id, StringComparer.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(shop.DataJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) continue;
                var offers = new List<Listing>();
                foreach (var item in items.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var key = Text(item, "itemId");
                    if (key.Length == 0 || key != Text(item, "id")) continue;
                    string id;
                    try { id = ContentSystemId.Resolve(shop.OwnerModId, key); }
                    catch (InvalidDataException) { continue; }
                    if (owners.GetValueOrDefault(id) != shop.OwnerModId || !ContentSystemId.BelongsTo(shop.OwnerModId, id) ||
                        id.Length > 128 || Text(item, "currency") != "silver" || Number(item, "silver", 0) <= 0 ||
                        Number(item, "gold", 0) != 0 || Number(item, "stock", 1) <= 0 || !inStock(id)) continue;
                    var name = Text(item, "displayName");
                    var silver = Number(item, "silver", 0);
                    if (prices != null && (!prices.TryGetValue(id, out var current) || current != silver)) continue;
                    if (!seen.Add(id)) continue;
                    offers.Add(new Listing(id, name.Length == 0 ? id : name, Text(item, "description"), silver) { Source = shop });
                }
                foreach (var batch in offers.Chunk(PageSize))
                {
                    result.Add(new Page(shop.OwnerModId, batch));
                }
            }
            catch (JsonException) { /* A broken author's listing must not hide other packs. */ }
        }
        return result;
    }

    private static string Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static long Number(JsonElement item, string key, long fallback) =>
        !item.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null ? fallback :
        v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : -1;
}
