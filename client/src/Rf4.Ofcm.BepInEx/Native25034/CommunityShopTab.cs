using HarmonyLib;
using Rf4.Ofcm.Core;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.BepInEx;

// The native All menu and toolbar are built from the same mdldpkmnnik.
// Start the scoped shelf lookup as soon as RF4 binds this menu, not after
// finding a visible widget. Never touch Unity objects in an RPC continuation.
internal sealed class CommunityShopTab : IDisposable
{
    private static CommunityShopTab? _active;
    private readonly Action<string> _log;
    private readonly ContentDefinition[] _catalog;
    private readonly IModRpcTransport _transport;
    private readonly Harmony _patches = new("community.ofcm.store-tree");
    private mdldpkmnnik? _menu;
    private string? _store;
    private CancellationTokenSource? _cancel;
    private Task<List<CommunityShelf.Page>>? _pending;
    private CommunityShelf.Listing[]? _offers;
    private long _deadline;
    private bool _negotiated;
    private bool _reported;

    private sealed record Counter(string Title, string Location, dfmdijhehod Kind);
    private readonly Dictionary<string,Counter> _counters = new(StringComparer.Ordinal);

    // Shop.fmjellpabjf (0x8f2a30) builds the model with the scene type.
    // Its 0xa67390 path needs a different enum from the level catalogue
    // before it can send 22/1. Never register entries in the global cache.
    private static bool Definition(string __0, ref ffnjofkofke __result)
    {
        if (__0 == null || _active is not { _negotiated:true } tab ||
            !tab._counters.TryGetValue(__0, out var counter)) return true;
        __result = new ffnjofkofke
        {
            nhjofmmmngl = __0, fioomfpldnb = counter.Kind,
            dhaenhabecc = counter.Location, bgdakkjfjnb = (kpkemngcfol)1
        };
        return false;
    }

    private static bool Title(string __0, ref string __result)
    {
        if (__0 == null || _active is not { _negotiated:true } tab ||
            !tab._counters.TryGetValue(__0, out var counter)) return true;
        __result = counter.Title;
        return false;
    }

    internal CommunityShopTab(IContentCatalog catalog, IModRpcTransport transport, Action<string> log)
    {
        _transport = transport;
        _log = log;
        _catalog = catalog.All.Where(x => x.Kind == "item" || CommunityShelf.UsesNativeShop(x)).ToArray();
        var shops = _catalog.Count(x => x.Kind == "shop");
        if (shops == 0 && !_catalog.Any(CommunityShelf.ExportsItem)) return;

        try
        {
            foreach (var map in catalog.Maps.Where(WaterRoutes.IsIndependent))
            {
                if (WaterRoutes.Services(map) == null) continue;
                foreach (var point in map.PointsOfInterest.Where(p => p.Kind == "shop"))
                {
                    var key = point.Properties["shopId"];
                    var shop = _catalog.Single(x => x.Kind == "shop" && x.Id == key);
                    _counters.Add(key, new Counter(shop.DisplayName, WaterRoutes.Location(map),
                        NativeCounter.For(point.Interaction).Catalogue));
                }
            }
            if (_counters.Count > 0)
            {
                _patches.Patch(AccessTools.Method(typeof(bnelocfjope), nameof(bnelocfjope.eggnikljiao)),
                    prefix: new HarmonyMethod(typeof(CommunityShopTab), nameof(Definition)));
                _patches.Patch(AccessTools.Method(typeof(bikcadfljfo), nameof(bikcadfljfo.egnmcpddfop)),
                    prefix: new HarmonyMethod(typeof(CommunityShopTab), nameof(Title)));
            }
            _patches.Patch(AccessTools.Method(typeof(emabonciieo), nameof(emabonciieo.fnofnbeljop)),
                prefix: new HarmonyMethod(typeof(NativeShopCatalog), nameof(NativeShopCatalog.MatchChild)));
            _patches.Patch(AccessTools.Method(typeof(afdfamjkphd), nameof(afdfamjkphd.dmggmgphoke)),
                prefix: new HarmonyMethod(typeof(NativeShopCatalog), nameof(NativeShopCatalog.GroupByType)));
            Attach(nameof(mdldpkmnnik.jjejpmfmhdm), nameof(Opening));
            Attach(nameof(mdldpkmnnik.gkcfficjdgo), nameof(Closing));
            _patches.Patch(AccessTools.Method(typeof(mdldpkmnnik), nameof(mdldpkmnnik.fihemfmfepl)),
                prefix: new HarmonyMethod(typeof(CommunityShopTab), nameof(Building)),
                postfix: new HarmonyMethod(typeof(CommunityShopTab), nameof(Built)));
            _active = this;
            _log($"Community shelf: native menu hooks ready, shops={shops}.");
        }
        catch (Exception ex)
        {
            Dispose();
            Report(ex);
        }
    }

    private void Attach(string target, string prefix) =>
        _patches.Patch(AccessTools.Method(typeof(mdldpkmnnik), target),
            prefix: new HarmonyMethod(typeof(CommunityShopTab), prefix));

    private static void Opening(mdldpkmnnik __instance)
    {
        var tab = _active;
        if (tab == null || !tab._negotiated) return;
        try { tab.Start(__instance); }
        catch (Exception ex) { tab.Report(ex); }
    }

    private static void Closing(mdldpkmnnik __instance)
    {
        var tab = _active;
        if (tab?._menu?.Pointer == __instance.Pointer) tab.Clear();
    }

    private static bool Building(mdldpkmnnik __instance)
    {
        var tab = _active;
        if (tab == null || !tab._negotiated) return true;
        try { return tab.BeforeBuild(__instance); }
        catch (Exception ex)
        {
            tab._deadline = 0;
            tab.Report(ex);
            return true;
        }
    }

    // Read the actual, filtered menu after RF4 has rebuilt it. A successful
    // shelf request alone does not mean a tab made it into the toolbar.
    private static void Built(mdldpkmnnik __instance)
    {
        var tab = _active;
        if (tab == null || tab._menu?.Pointer != __instance.Pointer || tab._reported ||
            tab._pending != null || tab._deadline != 0) return;
        try
        {
            if (!__instance.lfblodflhan.acikplbhogg) return;
            var visible = __instance.dodebooapfn;
            var group = NativeShopCatalog.VisibleGroup(__instance);
            var children = group?.fnlcoehaeaj?.dodebooapfn?.Count ?? 0;
            tab._log($"Community shelf: store={tab._store}, offers={tab._offers?.Length ?? 0}, " +
                $"visible categories={visible.Count}, community tab={group != null}, children={children}.");
            tab._reported = true;
        }
        catch (Exception ex) { tab.Report(ex); }
    }

    private void Start(mdldpkmnnik menu)
    {
        Clear();
        var shop = menu.lfblodflhan;
        var store = shop?.canpbkiogjm?.nhjofmmmngl ?? shop?.nbbebjeiajm;
        if (string.IsNullOrWhiteSpace(store)) return;
        _menu = menu;
        _store = store;
        _log($"Community shelf: opening store={store}.");
        _cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        _pending = CommunityShelf.FetchAsync(_catalog, store, _transport, _cancel.Token);
    }

    private void Timeout()
    {
        CancelLookup();
        _offers = Array.Empty<CommunityShelf.Listing>();
        _log($"Community shelf: {_store} timed out, using native categories.");
    }

    private bool BeforeBuild(mdldpkmnnik menu)
    {
        var shop = menu.lfblodflhan;
        // RF4 4.0.25034: caboipmlhae clears cddohgbdafi (loading)
        // and sets acikplbhogg (ready) BEFORE it notifies the menu.
        // fihemfmfepl tests the latter. Never consume the task while loading.
        if (shop == null || !shop.acikplbhogg) return true;
        if (_menu == null) Start(menu);
        if (_menu?.Pointer != menu.Pointer) return true;
        if (shop.canpbkiogjm?.nhjofmmmngl is { Length: > 0 } actual && actual != _store)
            Start(menu);

        if (_pending is { } pending)
        {
            if (!pending.IsCompleted)
            {
                // Defer only the initial category build. Leave the game loop and
                // existing menus responsive. Never insert a late result.
                if (_deadline == 0)
                    _deadline = Environment.TickCount64 + (_store != null && _counters.ContainsKey(_store) ? 3000 : 350);
                if (menu.dodebooapfn.Count == 0 && Environment.TickCount64 < _deadline)
                    return false;
                Timeout();
            }
            else
            {
                _deadline = 0;
                _pending = null;
                _cancel?.Dispose();
                _cancel = null;
                try
                {
                    _offers = pending.GetAwaiter().GetResult().SelectMany(p => p.Items).ToArray();
                }
                catch (Exception ex)
                {
                    _offers = Array.Empty<CommunityShelf.Listing>();
                    Report(ex);
                }
            }
        }
        if (_offers != null)
        {
            bool dedicated = _store != null && _counters.ContainsKey(_store);
            NativeShopCatalog.Apply(menu, _offers, dedicated);
            if (_offers.Length == 0 && !dedicated) _offers = null;
        }
        return true;
    }

    internal void Tick(bool negotiated)
    {
        _negotiated = negotiated;
        if (!negotiated) { Clear(); return; }
        if (_deadline == 0 || _menu == null ||
            (_pending is { IsCompleted: false } && Environment.TickCount64 < _deadline)) return;
        try
        {
            var menu = _menu;
            if (!menu.bneihodidpn) { Clear(); return; }
            // Release the postponed build on the main thread, including on timeout.
            if (_pending is { IsCompleted: false }) Timeout();
            _deadline = 0;
            menu.fihemfmfepl();
        }
        catch (Exception ex) { Clear(); Report(ex); }
    }

    private void Report(Exception ex) =>
        _log($"Community shelf: native shop retained: {ex.GetBaseException().Message}");

    private void CancelLookup()
    {
        _deadline = 0;
        _pending = null;
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
    }

    internal void Clear()
    {
        CancelLookup();
        NativeShopCatalog.Clear();
        _offers = null;
        _reported = false;
        _store = null;
        _menu = null;
    }

    public void Dispose()
    {
        if (_active == this) _active = null;
        Clear();
        try { _patches.UnpatchSelf(); }
        catch (Exception ex) { Report(ex); }
    }
}
