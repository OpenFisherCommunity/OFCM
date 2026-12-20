using System.Collections.Concurrent;
using RF4.Shared;
using static Rf4.Ofcm.BepInEx.CommunityShelf;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class BepInExContentRuntime
{
    internal static jjpjbijlcgl StoreCopy(jjpjbijlcgl config)
    {
        var source = TypedConfig(config);
        var copy = (jjpjbijlcgl)Activator.CreateInstance(source.GetType())!;
        CopyConfigMembers(source, copy);
        return copy;
    }
}

// RF4 4.0.25034: extend the active store's category model, not the player's
// inventory catalog or the shared cache of template families.
internal static class NativeShopCatalog
{
    private const string Tickets = "车船售票";
    private static bool IsTicket(memapjfggln card) =>
        (int)card.jlplhkjcjof.ljaappniohj.mgkfaekpnoj == 39;
    private const string Gear = "社区装备", Food = "社区食品", Tools = "社区工具";
    private static string Category(List<memapjfggln> cards)
    {
        if (cards.All(IsTicket)) return Tickets;
        if (cards.All(c => (int)c.jlplhkjcjof.ljaappniohj.mgkfaekpnoj == 26)) return Food;
        if (cards.All(c => (int)c.jlplhkjcjof.ljaappniohj.mgkfaekpnoj is 41 or 42)) return Tools;
        return Gear;
    }
    private static string Series(string id) => "ofcm.shop/" + id;
    internal static bool Owns(onobdmohahp item) => item.hbeoppcmhgg == Series(item.chfafilgifj);

    private static memapjfggln Card(bikcadfljfo store, Listing listing)
    {
        var source = ggpihadkneh.gelmmfkmppl(listing.Id);
        if (source == null || source.chfafilgifj != listing.Id)
            throw new InvalidDataException("Missing shop catalog entry: " + listing.Id);

        var copy = BepInExContentRuntime.StoreCopy(source);
        // RF4's native purchase command reads nhjofmmmngl, not the catalog
        // lookup key. Keep localized names in the description table only.
        copy.nhjofmmmngl = listing.Id;
        copy.hbeoppcmhgg = Series(listing.Id);
        // An owned-item GUID causes the native filter to reject the offer.
        var item = onobdmohahp.mdhmbjfdnho<onobdmohahp>(copy, Il2CppSystem.Guid.Empty);
        item.eocjokmmcge = copy;
        var row = new jhlljhglbea(store, item)
        {
            kllpmpjopei = new plnjhchbohp { cemjmlpafmc = listing.Id },
            modkglcokgo = new bkcgemhagon
            {
                nhjofmmmngl = listing.Id, aihahcigili = 1, obcephkkfhi = listing.Silver
            }
        };
        var family = memapjfggln.dcekhfpjehi(store);
        family.blcbeeeibgg(row);
        if (family.jlplhkjcjof?.ljaappniohj?.chfafilgifj != listing.Id ||
            item.nhjofmmmngl != listing.Id || family.bcdkphbokac != listing.Silver || family.hbeoppcmhgg != copy.hbeoppcmhgg)
            throw new InvalidDataException("Invalid shop variant: " + listing.Id);
        // 25034 indexes prices only for stocked variants when the family is built.
        // Mark this private row unavailable before publishing the family to the UI.
        if (listing.Owned) row.modkglcokgo.aihahcigili = 0;
        return family;
    }

    private static void Describe(Listing listing)
    {
        var catalog = nnfmkefpbdi.hdnfafhbdnn.nbkhfhenbag;
        // Never overwrite a registered description supplied by another component.
        if (!catalog.ContainsKey(listing.Id) || string.IsNullOrEmpty(catalog[listing.Id].name))
            catalog[listing.Id] = new ItemDescription { systemId = listing.Id, name = listing.Name,
                description = listing.Description, ready = true };
        var key = Series(listing.Id);
        if (!catalog.ContainsKey(key) || string.IsNullOrEmpty(catalog[key].name))
            catalog[key] = new ItemFamily { systemId = key, name = listing.Name,
                description = listing.Description, ready = true };
    }

    // An item kind is not a store section. For example, kind 17 includes
    // artificial lures (52) and components (74). Resolve the two native
    // headings once while the store is being assembled, never while scrolling.
    private readonly record struct Placement(int Section, int Detail)
    {
        internal static Placement For(memapjfggln card)
        {
            var item = card.jlplhkjcjof.ljaappniohj;
            int section = (int)afdfamjkphd.phacdpfompd(item);
            int detail = (int)afdfamjkphd.aonfhnbkgck(item);
            // Grocery menus expose food and drink sections directly.
            if (section == 164 && detail is >= 165 and <= 168) section = detail;
            // Uncatalogued components remain selectable in the accessories group.
            if (section is <= 0 or 210) section = 176;
            if (detail is <= 0 or 210) detail = section;
            return new Placement(section, detail);
        }
    }

    private static string Label(int section)
    {
        var name = afdfamjkphd.kpfhbdgmmif((nldboknnlbd)section);
        if (!string.IsNullOrWhiteSpace(name)) return name;
        // RF4's language table can still be loading on the first visit.
        return section switch
        {
            4 => "套装", 5 => "渔竿", 24 => "渔卷轴", 32 => "钓钩", 45 => "线",
            52 => "拟饵", 74 => "配件", 77 => "鱼饵", 100 => "浮子", 107 => "漂投器",
            110 => "沉子", 120 => "引线", 132 => "铅芯线", 135 => "引线材料",
            136 => "连接件", 137 => "鱼咬钩信号器", 140 => "喂食器", 146 => "诱饵",
            157 => "服装", 164 => "食品", 165 => "食品", 166 => "饮料", 167 => "酒类", 168 => "其他食品",
            176 => "辅助用品", _ => "其他配件"
        };
    }

    private sealed record FilterPlan(emabonciieo Filter, int? Section,
        IReadOnlyDictionary<string, Placement> Series);
    private static readonly ConcurrentDictionary<IntPtr, FilterPlan> Filters = new();

    private static Listing[]? _installed;
    private static memapjfggln[] _cards = Array.Empty<memapjfggln>();

    internal static void Clear()
    {
        Filters.Clear();
        _installed = null;
        _cards = Array.Empty<memapjfggln>();
    }

    // Community membership is a property of the store series, not its brand.
    // An author's brand can be shared by several packs, or by vanilla items.
    internal static bool MatchChild(emabonciieo __instance, onobdmohahp __0, ref bool __result)
    {
        if (!Filters.TryGetValue(__instance.Pointer, out var child)) return true;
        __result = __0 != null && __0.hbeoppcmhgg is { } key &&
            child.Series.TryGetValue(key, out var group) && (child.Section == null || child.Section == group.Section);
        return false;
    }

    // RF4 normally groups a manufacturer's whole catalogue under a single
    // "Other" header. Return native boxed section values for our nodes only.
    internal static bool GroupByType(afdfamjkphd __instance, onobdmohahp __0, ref Il2CppSystem.Object __result)
    {
        if (!Filters.TryGetValue(__instance.Pointer, out var filter) || __0?.hbeoppcmhgg is not { } key ||
            !filter.Series.TryGetValue(key, out var group)) return true;
        var section = filter.Section == null ? group.Section : group.Detail;
        __result = Il2CppSystem.Enum.ToObject(Il2CppInterop.Runtime.Il2CppType.Of<nldboknnlbd>(), section);
        return false;
    }

    private static afdfamjkphd CategoryTree(List<memapjfggln> cards)
    {
        const ngafcfchdkn mode = (ngafcfchdkn)1;
        var children = new dmpekhoihpo(mode);
        var root = new emabonciieo(Category(cards), mode)
        {
            mfllbndghhe = (nldboknnlbd)210,
            fnlcoehaeaj = children
        };
        var index = cards.ToDictionary(c => c.hbeoppcmhgg, Placement.For, StringComparer.Ordinal);
        Clear();
        Filters[root.Pointer] = new FilterPlan(root, null, index);
        foreach (var group in cards.GroupBy(c => index[c.hbeoppcmhgg].Section).OrderBy(g => g.Key))
        {
            var child = new emabonciieo(cards.All(IsTicket) ? Tickets : Label(group.Key), mode)
            {
                mfllbndghhe = (nldboknnlbd)group.Key
            };
            if (!Filters.TryAdd(child.Pointer, new FilterPlan(child, group.Key, index)))
                throw new InvalidDataException("Duplicate shop filter: " + group.Key);
            foreach (var card in group)
                if (!child.ooidcboefli(card) || !root.ooidcboefli(card))
                    throw new InvalidDataException("Shop filter rejected " + card.hbeoppcmhgg);
            children.blcbeeeibgg(child);
        }
        return root;
    }

    // BoatStation has a flat native "All tickets" view (edbadakihop can be
    // null). Its table and manufacturer filter read the local family dictionary
    // directly. Replacing only categories would keep every map's rental tickets.
    internal static void ApplyStation(mdldpkmnnik menu, Listing[] listings, HashSet<string> fares)
    {
        var shop = menu.lfblodflhan;
        var entries = shop.hdjjamjmcbb;
        if (entries.Pointer == shop.gpambdligce?.hdjjamjmcbb?.Pointer)
            throw new InvalidDataException("Expected a local boat station.");
        if (ReferenceEquals(listings, _installed) && entries.Count == _cards.Length &&
            _cards.All(c => entries.ContainsKey(c.nldijppcekm) &&
                entries[c.nldijppcekm].Pointer == c.Pointer)) return;

        var before = new List<memapjfggln>();
        var it = entries.Values.GetEnumerator();
        while (it.MoveNext()) before.Add(it.Current);
        var scoped = before.Where(c => c.hhcehmihhmm == 1 &&
            c.jlplhkjcjof?.ljaappniohj?.chfafilgifj is { } id && fares.Contains(id)).ToList();

        // Even on timeout or a failed template lookup never leak other maps'
        // inventory into the pier. Genuine 22/1 rows remain usable without RPC.
        foreach (var card in before)
            if (!scoped.Contains(card)) entries.Remove(card.nldijppcekm);
        if (listings.Length == 0) return;
        var cards = new List<memapjfggln>();
        try
        {
            foreach (var listing in listings)
            {
                if (!fares.Contains(listing.Id) ||
                    cards.Any(card => card.jlplhkjcjof?.ljaappniohj?.chfafilgifj == listing.Id)) continue;
                Describe(listing);
                var card = Card(shop, listing);
                if (!IsTicket(card)) throw new InvalidDataException("Invalid fare: " + listing.Id);
                cards.Add(card);
            }
            if (cards.Count != fares.Count)
                throw new InvalidDataException($"Water station fare count mismatch: {cards.Count}/{fares.Count}");
            foreach (var card in scoped) entries.Remove(card.nldijppcekm);
            foreach (var card in cards) entries.Add(card.nldijppcekm, card);
            _installed = listings;
            _cards = cards.ToArray();
        }
        catch
        {
            foreach (var card in cards) entries.Remove(card.nldijppcekm);
            foreach (var card in scoped) entries[card.nldijppcekm] = card;
            Clear();
            throw;
        }
    }

    internal static string StationSummary(mdldpkmnnik menu, HashSet<string> fares)
    {
        var entries = menu.lfblodflhan.hdjjamjmcbb;
        var rows = new List<string>();
        var it = entries.Values.GetEnumerator();
        int unrelated = 0;
        while (it.MoveNext())
        {
            var card = it.Current;
            var id = card.jlplhkjcjof?.ljaappniohj?.chfafilgifj;
            if (id == null || !fares.Contains(id) || card.hhcehmihhmm != 1) { unrelated++; continue; }
            rows.Add($"{id}={card.bcdkphbokac}");
        }
        return $"families={entries.Count}, unrelated={unrelated}, fares=[{string.Join(", ", rows)}]";
    }

    internal static void Apply(mdldpkmnnik menu, Listing[] listings, bool dedicated, bool ticketOffice = false)
    {
        var shop = menu.lfblodflhan;
        var entries = shop.hdjjamjmcbb;
        var original = menu.edbadakihop;
        // Legacy mixed offices retain the native paper-map entry on timeout.
        // Flat dedicated boat stations are handled separately by ApplyStation.
        if (original == null || dedicated && listings.Length == 0) return;
        // Dedicated water counters use their own native tabs. Only an
        // appended shelf needs a second, separate community tree.
        // Only the instance-local dictionary is ours. The stock cache is
        // shared with the shore and must survive the visit unchanged.
        if (dedicated && entries.Pointer == shop.gpambdligce?.hdjjamjmcbb?.Pointer)
            throw new InvalidDataException("Expected a local water store.");
        var previous = original.FirstOrDefault(IsCommunity);
        // RF4 invalidates the same model several times per visit. Avoid walking
        // thousands of native families unless the store actually rebuilt them.
        if (ReferenceEquals(listings, _installed) &&
            (dedicated ? entries.Count == _cards.Length && (!ticketOffice || previous != null)
                       : previous?.fnlcoehaeaj?.dodebooapfn?.Count == Filters.Count - 1) &&
            _cards.All(card => entries.ContainsKey(card.nldijppcekm) &&
                entries[card.nldijppcekm].Pointer == card.Pointer)) return;

        var owned = new List<memapjfggln>();
        var it = entries.Values.GetEnumerator();
        while (it.MoveNext())
        {
            var card = it.Current;
            if (dedicated || card.hhcehmihhmm == 1 && card.jlplhkjcjof?.ljaappniohj is { } item &&
                Owns(item))
                owned.Add(card);
        }
        if (previous == null && listings.Length == 0 && owned.Count == 0) return;
        var retained = original.Where(x => !IsCommunity(x)).ToList();
        var cards = new List<memapjfggln>();
        if (listings.Length > 0)
        {
            foreach (var listing in listings)
            {
                Describe(listing);
                var card = owned.FirstOrDefault(c => c.hbeoppcmhgg == Series(listing.Id) &&
                    c.bcdkphbokac == listing.Silver && c.jlplhkjcjof?.modkglcokgo?.aihahcigili == (listing.Owned ? 0 : 1)) ?? Card(shop, listing);
                cards.Add(card);
            }
            // Native top-level filters are owned by All, not by the visible list.
            // Otherwise clearing the list destroys their child menus on refresh.
            // A boat-only brand predicate may hide the motorbike ticket.
            // Add a shared native category only when some fare lacks a match.
            // Legacy offices can keep their paper map alongside this filter.
            var extra = !dedicated ? cards : ticketOffice ? cards.Where(IsTicket).ToList() : cards.Where(c=>!retained.Any(filter=>filter.ooidcboefli(c))).ToList();
            if (extra is {Count: >0} && (!ticketOffice ||
                extra.Any(card => !retained.Any(filter => filter.ooidcboefli(card)))))
            {
                var filter = CategoryTree(extra);
                filter.fidoenfoijo(menu.eabjkanmdam);
                retained.Add(filter);
            }
        }
        try
        {
            foreach (var card in owned) entries.Remove(card.nldijppcekm);
            foreach (var card in cards) entries.Add(card.nldijppcekm, card);
            menu.edbadakihop = retained.ToArray();
            if (cards.Count == 0) Clear();
            else
            {
                _installed = listings;
                _cards = cards.ToArray();
            }
        }
        catch
        {
            foreach (var card in cards) entries.Remove(card.nldijppcekm);
            foreach (var card in owned) entries[card.nldijppcekm] = card;
            menu.edbadakihop = original;
            Clear();
            throw;
        }
    }

    internal static afdfamjkphd? VisibleGroup(mdldpkmnnik menu)
    {
        var visible = menu.dodebooapfn;
        for (int i = 0; i < visible.Count; i++)
            if (IsCommunity(visible[i])) return visible[i];
        return null;
    }

    private static bool IsCommunity(afdfamjkphd filter) =>
        (int)filter.mfllbndghhe == 210 && (filter.TryCast<emabonciieo>()?.jlhgokkjeld is Gear or Food or Tools or Tickets) &&
        filter.fnlcoehaeaj?.TryCast<dmpekhoihpo>() != null;
}
