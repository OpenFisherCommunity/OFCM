using UnityEngine.SceneManagement;
using HarmonyLib;
using RF4.Client.UI;
using RF4.Client.UI.HUD;
using RF4.Client.Assets;
using RF4.Client.UI.Explorer;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using PlaceList = Il2CppSystem.Collections.Generic.List<fnnjdejhppp>;

namespace Rf4.Ofcm.BepInEx;

// Native selection, confirmation and loading. Only explicit additive excursions own a return trip.
internal sealed partial class NativeWaterTravel : IDisposable
{
    private static NativeWaterTravel? _current;
    private readonly Harmony _hooks = new("community.ofcm.visits.25034");
    private readonly Action<string> _log, _say;
    private readonly IAssetService _assets;
    private readonly FishingVisit _visit;
    private readonly OfcmOverlayUi? _stopMenu;
    private readonly MapContentDefinition[] _routes;
    private readonly Dictionary<string, MapContentDefinition> _byKey;
    private readonly HashSet<string> _errors = new();
    private readonly Dictionary<IntPtr, (ejbcnpjooik Model, PlaceList Original, string? Initial, string? Override)> _lists = new();
    private RUIStartLevelButton? _locationTile;
    private (RUIPaperMapWidget Widget, IslandWorld World, int Frame)? _pendingPaper;
    private MapContentDefinition? Current => _visit.Active is { } id ? _routes.FirstOrDefault(m => m.Id == id) : null;
    private readonly Dictionary<string, fnnjdejhppp> _rows = new();
    private readonly Dictionary<IntPtr, (RUIWidget Widget, bool Visible)[]> _visibility = new();
    private readonly Dictionary<string, WaterClimate?> _climates = new(StringComparer.OrdinalIgnoreCase);
    private bool _installed;

    internal NativeWaterTravel(IContentCatalog catalog, BepInExAssetService assets, IModRpcTransport rpc,
        OfcmOverlayUi? stopMenu, Action<string> say, Action<string> log)
    {
        _stopMenu = stopMenu;
        _assets = assets;
        _visit = new FishingVisit(catalog, assets, rpc, say, log);
        _log = log;
        _say = say;
        _routes = catalog.Maps.Where(m => WaterRoutes.IsTrip(m)
                && !string.IsNullOrWhiteSpace(m.MapKey)
                && (WaterRoutes.IsIndependent(m)
                    ? m.MapKey == m.SceneName && SceneUtility.GetBuildIndexByScenePath(m.SceneAssetPath) < 0
                    : m.Properties.GetValueOrDefault("hostLevel") is { Length:>0 } host && m.MapKey!=host))
            .GroupBy(m => m.MapKey, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.Single())
            .OrderBy(m => m.Id, StringComparer.Ordinal).ToArray();
        _byKey = _routes.ToDictionary(m => m.MapKey, StringComparer.OrdinalIgnoreCase);
        if (_routes.Length == 0) return;
        try
        {
            Patch<bnelocfjope>("cpepmgnjbga", nameof(BeforePlace), null);
            Patch<RF4.Client.GameLevelLoader>("opbgalnagdc", nameof(Unloading), null);
            Patch<RF4.Client.GameLevelLoader>("dbdpnlcfbmb", nameof(BeforeLoad), null);
            Patch<RF4.Client.GameLevelLoader>("kljcnmgjcjc", nameof(BeforeNativeUnload), null);
            Patch<RUIGamePlaceSelectDialog>("ghhjlocpmak", nameof(Depart), null);
            Patch<RUIGamePlaceTableItemView>("OnInvalidate", null, nameof(Row));
            // The native ticket/home pass runs independently of initial row binding.
            Patch<RUIGamePlaceTableItemView>("kanomlofomo", null, nameof(Markers));
            Patch<RUIGamePlaceTableItemView>("OnInvalidateState", null, nameof(Markers));
            Patch<RUIGamePlaceDetailsWidget>("OnInvalidate", nameof(BeforeDetails), nameof(Details));
            Patch<RUIGamePlaceDetailsWidget>("kanomlofomo", null, nameof(Buttons));
            Patch<RUIGamePlaceDescriptionTableCell>("OnInvalidate", null, nameof(Description));
            Patch<RUILevelLoadDialog>("OnInvalidate", null, nameof(Loading));
            Patch<RUIGamePlaceTable>("OnInvalidate", nameof(BeforeList), nameof(AfterList));
            try { Patch<RUIStartLevelButton>("dokidihnaoo", null, nameof(LocationTile)); }
            catch (Exception ex) { Report("location tile", ex); }
            if (_routes.Any(WaterRoutes.IsIndependent))
            {
                // HUD/ratings are optional. A missing widget must not strand
                // a traveller by uninstalling the guarded return button.
                try { Patch<RUIMinimapWidget>("Update", nameof(ChartUpdate), null); }
                catch(Exception ex) { Report("minimap", ex); }
                try { Patch<RUIPaperMapWidget>("mgaijdooeel", nameof(PaperChart), null); }
                catch(Exception ex) { Report("paper map", ex); }
            }
            _current = this;
            _installed = true;
            log($"Water travel: {_routes.Length} additional destinations via the place selector.");
        }
        catch (Exception ex)
        {
            _hooks.UnpatchSelf();
            log("Water travel unavailable: " + ex.GetBaseException().Message);
        }
    }

    private void Patch<T>(string target, string? before, string? after)
    {
        var method = AccessTools.DeclaredMethod(typeof(T), target) ?? throw new MissingMethodException(typeof(T).Name, target);
        HarmonyMethod? Callback(string? name) => name == null ? null : new HarmonyMethod(typeof(NativeWaterTravel), name);
        _hooks.Patch(method, prefix: Callback(before), postfix: Callback(after));
    }

    private void Report(string stage, Exception ex)
    {
        if (_errors.Add(stage)) _log("Water travel " + stage + ": " + ex.GetBaseException());
    }

    private static void BeforeList(RUIGamePlaceTable __instance)
    {
        try { _current?.Extend(__instance, __instance.lnipaakahco); }
        catch (Exception ex) { _current?.Report("places", ex); }
    }

    private static void AfterList(RUIGamePlaceTable __instance)
    {
        try
        {
            if (_current != null && _current._lists.Remove(__instance.Pointer, out var hold))
            {
                hold.Model.dodebooapfn = hold.Original;
                if (hold.Override != null && __instance.ienkembleif == hold.Override)
                    __instance.ienkembleif = hold.Initial!;
            }
        }
        catch (Exception ex) { _current?.Report("restore", ex); }
    }
    private void Extend(RUIGamePlaceTable widget, ejbcnpjooik? model)
    {
        var table = widget.Pointer;
        var source = model?.dodebooapfn;
        if (source == null || source.Count == 0 || _lists.ContainsKey(table)) return;
        var levels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < source.Count; i++)
            if (source[i]?.nkphimnffnp?.nhjofmmmngl is { } key) levels.Add(key);
        var view = new PlaceList();
        for (var i = 0; i < source.Count; i++)
        {
            var original = source[i];
            view.Add(original);
            foreach (var map in _routes)
            {
                bool primary = WaterRoutes.IsIndependent(map);
                if (primary ? i!=0 : original?.nkphimnffnp?.nhjofmmmngl!=map.Properties["hostLevel"]) continue;
                if (!levels.Add(map.MapKey)) continue;
                if (!_climates.TryGetValue(map.MapKey,out var climate))
                    _climates[map.MapKey] = climate = WaterClimate.Read(map);
                // Position in the list is cosmetic. A primary row constructs its
                // own level, price, ratings and forecast before the game reads it.
                var place = new kaeddljglhl { nhjofmmmngl=map.MapKey };
                if (primary || climate != null)
                    place.mcachnigehg = NativeWaterWeather.Forecast(climate,NativeWaterWeather.Today);
                var row = primary ? new fnnjdejhppp(place)
                    : new fnnjdejhppp(original!.nkphimnffnp) { pijhjnohmjn=place };
                if (primary && row.kohngakfaki?.nhjofmmmngl!=map.MapKey)
                    throw new InvalidDataException("水域登记失败："+map.MapKey);
                _rows[map.MapKey]=row;
                view.Add(row);
            }
        }
        if (view.Count == source.Count) return;
        var initial = widget.ienkembleif;
        string? select = Current is { } current && levels.Contains(current.MapKey) &&
            (string.IsNullOrEmpty(initial) || initial == _visit.OriginKey)
            ? current.MapKey : null;
        _lists.Add(table, (model!, source, initial, select));
        model!.dodebooapfn = view;
        if (select != null) widget.ienkembleif = select;
    }

    private static void LocationTile(RUIStartLevelButton __instance)
    {
        if (_current is not { } self) return;
        self._locationTile = __instance;
        if (self.Current is not { } map) return;
        try
        {
            __instance.bmmpdijcjdf?.okmgjompbgp(map.DisplayName);
            self.SetPhoto(__instance.m_level, map);
            if (__instance.m_voucher) __instance.m_voucher.oaomeakinoa(false);
        }
        catch (Exception ex) { self.Report("location tile", ex); }
    }

    private MapContentDefinition? Find(fnnjdejhppp? row)
    {
        if (row?.nkphimnffnp?.nhjofmmmngl is not { } key ||
            !_rows.TryGetValue(key, out var ours) || ours.Pointer != row.Pointer) return null;
        return _byKey.GetValueOrDefault(key);
    }

    private void SetPhoto(RUIAsyncTextureWidget widget, MapContentDefinition map)
    {
        if (!widget || map.ThumbnailAssetId is not { Length: > 0 } id) return;
        var image = (_assets.LoadAsset(id) as UnityEngine.Object)?.TryCast<Texture2D>();
        if (image) widget.mdbmdclgodn(image);
    }

    private MapContentDefinition? ReturnRoute(fnnjdejhppp? row)
    {
        var active = _visit.Active;
        if (active == null || _visit.World != null || row?.nkphimnffnp is not { } place) return null;
        return _routes.FirstOrDefault(m => m.Id == active && _visit.OriginKey == place.nhjofmmmngl);
    }

    private static void Markers(RUIGamePlaceTableItemView __instance)
    {
        try
        {
            if (_current is not { } self) return;
            var row = __instance.lnipaakahco;
            var map = self.Find(row);
            if (map == null && self._visit.Active == null) return;
            static void Show(UIWidget? marker, bool visible)
            {
                if (marker && marker!.gameObject.activeSelf != visible) marker.gameObject.SetActive(visible);
            }
            Show(__instance._current_marker, map != null && self._visit.Active == map.Id);
            if (map == null || WaterRoutes.IsIndependent(map)) return;
            Show(__instance._house_marker, false);
            Show(__instance._locked_marker, false);
            Show(__instance._voucher_marker, false);
            Show(__instance._unlimited_marker, false);
        }
        catch (Exception ex) { _current?.Report("markers", ex); }
    }

    private static void Row(RUIGamePlaceTableItemView __instance)
    {
        try
        {
            Markers(__instance);
            if (_current is not { } self || self.Find(__instance.lnipaakahco) is not { } map) return;
            __instance._name.text = map.DisplayName;
            self.SetPhoto(__instance._preview, map);
        }
        catch (Exception ex) { _current?.Report("row", ex); }
    }

    private static void Description(RUIGamePlaceDescriptionTableCell __instance)
    {
        try
        {
            if (_current is not { } self || self.Find(__instance.lnipaakahco) is not { } map) return;
            var label = __instance._description;
            var intro = map.Properties.GetValueOrDefault("travelDescription", map.DisplayName);
            var level = map.Properties.GetValueOrDefault("minLevel", "1");
            var fare = WaterRoutes.IsIndependent(map) ? "免费前往" : "免费往返";
            label.text = level + " 级起  ·  " + fare + "\n" + intro;
            if (WaterStopLayout.Enabled(map))
                label.text += "\n走近并看向救生圈或车站牌，按 F 选择目的地。";
            label.ProcessText();
        }
        catch (Exception ex) { _current?.Report("description", ex); }
    }

    private static void BeforeDetails(RUIGamePlaceDetailsWidget __instance)
    {
        try { _current?.Restore(__instance.Pointer); }
        catch (Exception ex) { _current?.Report("restore details", ex); }
    }

    private void Restore(IntPtr pointer)
    {
        if (!_visibility.Remove(pointer, out var widgets)) return;
        foreach (var (widget, visible) in widgets)
            if (widget && widget.gameObject.activeSelf != visible) widget.oaomeakinoa(visible);
    }

    private static void Details(RUIGamePlaceDetailsWidget __instance)
    {
        try
        {
            if (_current is not { } self) return;
            self.Refresh(__instance);
            if (self.Find(__instance.lnipaakahco) is not { } map) return;
            var climate = self._climates.GetValueOrDefault(map.MapKey);
            if (__instance._forecast && (WaterRoutes.IsIndependent(map) || climate != null))
            {
                var row = __instance.lnipaakahco;
                row.nkphimnffnp.mcachnigehg = NativeWaterWeather.Forecast(climate, NativeWaterWeather.Today);
                __instance._forecast.nnghlepcnlf = row;
                __instance._forecast.OnInvalidate();
            }
            __instance._name.text = map.DisplayName;
            self.SetPhoto(__instance._previewTexture, map);
            self._log($"Water travel: selected {map.Id}");
        }
        catch (Exception ex) { _current?.Report("details", ex); }
    }

    private static void Buttons(RUIGamePlaceDetailsWidget __instance)
    {
        try { _current?.Refresh(__instance); }
        catch (Exception ex) { _current?.Report("buttons", ex); }
    }

    private void Refresh(RUIGamePlaceDetailsWidget widget)
    {
        var destination = Find(widget.lnipaakahco);
        var map = destination ?? ReturnRoute(widget.lnipaakahco);
        if (map == null || WaterRoutes.IsIndependent(map)) { Restore(widget.Pointer); return; }
        if (!widget._travelBtn || widget._travelBtn.bmmpdijcjdf is not { } button) return;
        if (!_visibility.ContainsKey(widget.Pointer))
        {
            _visibility[widget.Pointer] = new RUIWidget?[] { widget._travelTags, widget._unlim, widget._voucher, widget._travelBtn }
                .Where(w => w != null && w).Select(w => (w!, w!.gameObject.activeSelf)).ToArray();
        }
        widget._travelTags?.oaomeakinoa(false);
        widget._unlim?.oaomeakinoa(false);
        widget._voucher?.oaomeakinoa(false);
        widget._travelBtn.oaomeakinoa(true);
        bool atDestination = destination != null && _visit.Active == map.Id;
        button.okmgjompbgp(atDestination ? "进入" : "前往");
        button.pcnoplhaffh(!atDestination && (destination == null || _visit.MaySelect(destination)));
    }

    // Called when 25034 actually begins unloading the native level, not
    // when the user opens a price/confirmation dialog or selects a row.
    private static void BeforeLoad(string __0)
    {
        // FishingSceneController -> loading_scene is the committed travel edge.
        // An open or cancelled native selector has not reached this edge.
        if (__0 == "loading_scene") BeforeNativeUnload();
        if (_current is { } self && self._byKey.TryGetValue(__0, out var map) && WaterRoutes.IsIndependent(map))
        {
            // Cold profile restore can skip the selector entirely.
            try { self._visit.PrepareScene(map); }
            catch (Exception ex) { self.Report("loading water", ex); }
        }
    }

    private static void BeforeNativeUnload()
    {
        try { _current?._visit.HandoffToGame(); }
        catch (Exception ex) { _current?.Report("handoff", ex); }
    }

    // An additive scene is ours. On a handoff the native level has a
    // separate completion event: only that event may advance its loader.
    private static bool Unloading(RF4.Client.GameLevelLoader __instance, UnityEngine.SceneManagement.Scene __0)
    {
        if (_current is not { } self || !self._visit.OwnsUnload(__0.handle)) return true;
        if (self._visit.IsReturningScene(__0.handle))
        {
            RF4.Client.GameLevelLoader.glidgpoammf(false);
            __instance.mljiobbkhfg();
            self._log("Water unload: retained native bundles for the active shore.");
        }
        return false;
    }

    private static void Loading(RUILevelLoadDialog __instance)
    {
        if (_current is not { } self) return;
        try
        {
            if (self._visit.Loading is { } legacy) legacy.Refresh(__instance);
            else self.BindLoadingPhoto(__instance);
        }
        catch (Exception ex) { _current?.Report("loading", ex); }
    }

    private static bool Depart(RUIGamePlaceSelectDialog __instance, fnnjdejhppp __0)
    {
        if (_current is not { } self) return true;
        try
        {
            var destination = self.Find(__0);
            if (destination != null && self._visit.Active == destination.Id) return false;
            if (destination != null && WaterRoutes.IsIndependent(destination))
                return self._visit.PreparePrimary(destination);
            var route = destination ?? self.ReturnRoute(__0);
            if (route == null)
            {
                // Stock travel owns costs, restrictions and cancellation.
                return self._visit.CanDepart();
            }
            var target = __0.nkphimnffnp;
            self._visit.Travel(route, target, () => { if (__instance) __instance.CloseDialog(false); });
        }
        catch (Exception ex)
        {
            self.Report("depart", ex);
            self._say("无法确认目的地，请重新选择水域。");
        }
        return false;
    }

    // Independent waters use the native loader for entry. In-water stops
    // move only the current Fisher, never requesting a second scene load or
    // sending a cross-map teleport RPC to the independent visit endpoint.
    internal static bool StopsAvailable(MapContentDefinition map) =>
        _current is { } self && self._visit.Active == map.Id &&
        self._visit.World?.StopsAvailable == true && self._stopMenu?.CanOpenStops == true;

    internal static string MoveToStop(MapContentDefinition map, uint spot)
    {
        if (_current is not { } self || self._visit.Active != map.Id ||
            self._visit.World is not { } world || world.Handle != SceneManager.GetActiveScene().handle)
            return "请等当前水域加载完成后再选择传送点。";
        if (world.Driving) return "请停稳车船，按 E 离开驾驶位后再传送。";
        if (self._visit.Busy || !MapRoutes.SpotSpawns(map).TryGetValue(spot, out var spawn))
            return "当前传送点不可用，请重新选择。";
        try
        {
            var player = WaterPlayer.Capture();
            player.Move(new Vector3(spawn.X, spawn.Y, spawn.Z), new Vector3(0, spawn.Yaw, 0));
            var label = MapPlace.List(map).FirstOrDefault(p => p.Spot == spot)?.Title ??
                map.PointsOfInterest.FirstOrDefault(p => p.Id == spawn.PoiId)?.DisplayName ?? spawn.PoiId;
            self._log($"Water stop: {map.Id} spot={spot} poi={spawn.PoiId} x={spawn.X} y={spawn.Y} z={spawn.Z}.");
            return $"已到达 {spot + 1:00}  {label}";
        }
        catch (Exception ex)
        {
            self.Report("stop", ex);
            return "无法移动到该传送点，请检查当前人物状态。";
        }
    }

    // 25034 takes (terrain-local XZ * texturePapermapScale + offset) / texture size.
    // lghohhdipje refreshes both the texture and its cached dimensions.
    private static void ChartUpdate(RUIMinimapWidget __instance)
    {
        if (_current is not {} self || self._visit.World?.Minimap is not {} chart) return;
        try { self._visit.World?.ApplyChart(__instance,chart); }
        catch(Exception ex) { self.Report("minimap chart",ex); }
    }

    private static bool PaperChart(RUIPaperMapWidget __instance)
    {
        if (_current is not { } self || self._visit.World is not { } world) return true;
        // This runs while the native dialog is still being created. The stock
        // loader returns asynchronously. A synchronous hit can reach 0xe9c690
        // before the two zoom commands and the scroll panel exist.
        self._pendingPaper = (__instance, world, Time.frameCount);
        return false;
    }

    private void BindPendingPaper()
    {
        if (_pendingPaper is not { } job || job.Frame == Time.frameCount) return;
        var widget = job.Widget;
        var world = job.World;
        if (!widget || world != _visit.World || !widget.gameObject.activeInHierarchy)
        {
            _pendingPaper = null;
            return;
        }
        if (!widget.m_texture || !widget.m_scroll || widget.egdpdboibcg == null ||
            widget.ojogoddlfjf == null || !widget.m_scroll.panel) return;
        var area = widget.aohodhohfki;
        if (!area || area.width <= 0 || area.height <= 0) return;
        _pendingPaper = null;
        bool owned = false;
        try { owned = world.OwnsPaper(nnfmkefpbdi.dkbkbgdpfkk?.jgfpfnhfgdj); }
        catch(Exception ex) { Report("paper inventory", ex); }
        widget.emagghhaoch(owned ? world.Chart! : null!);
    }

    internal void Tick(bool ready)
    {
        if (_loadingPhoto != null)
            try { RefreshLoadingPhoto(); }
            catch (Exception ex) { ReleaseLoadingPhoto(); Report("loading image", ex); }
        var previous = _visit.Active;
        _visit.Tick(ready);
        try { _visit.World?.TickStops(ready && !_visit.Busy, _stopMenu, _say); }
        catch (Exception ex) { Report("stop interaction",ex); }
        if (previous != _visit.Active && _locationTile)
            try { _locationTile!.dokidihnaoo(); }
            catch (Exception ex) { Report("refresh location", ex); }
        if (_pendingPaper == null) return;
        try { BindPendingPaper(); }
        catch (Exception ex) { _pendingPaper = null; Report("paper binding", ex); }
    }

    internal void Detach()
    {
        _pendingPaper = null;
        _locationTile = null;
        _visit.Detach();
        foreach (var key in _visibility.Keys.ToArray())
            try { Restore(key); } catch (Exception ex) { Report("restore details", ex); }
        _rows.Clear();
    }

    public void Dispose()
    {
        if (_current == this) _current = null;
        if (_installed) _hooks.UnpatchSelf();
        ReleaseLoadingPhoto();
        RemovePlaces();
        Detach();
        _rows.Clear();
    }
}
