using Rf4.Ofcm.Core;
using HarmonyLib;
using RF4.Client.UI.Explorer;
using RF4.Shared;
using Rf4.Ofcm.Api;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

// Species and landing records carry stable keys, not localized display names.
// Never replace an existing stock definition or route by a non-owned path.
internal sealed class NativeWaterLabels : IDisposable
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _descriptions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _icons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> _added = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warnings = new();
    private readonly IAssetService _assets;
    private readonly Action<string> _log;
    private readonly Harmony _patch = new("community.ofcm.water-labels");
    private static NativeWaterLabels? _current;
    private IntPtr _table;
    private long _next;

    internal NativeWaterLabels(IContentCatalog catalog, IAssetService assets, Action<string> log)
    {
        _assets = assets;
        _log = log;
        foreach (var group in catalog.Fish.GroupBy(x => x.FishKey, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() != 1) continue;
            var fish = group.First();
            if (string.IsNullOrWhiteSpace(fish.DisplayName) || string.IsNullOrWhiteSpace(fish.FishKey)) continue;
            _names[fish.FishKey] = fish.DisplayName;
            if (fish.Properties.GetValueOrDefault("description")?.Trim() is { Length: > 0 } text)
                _descriptions[fish.FishKey] = text;
            if (fish.Properties.GetValueOrDefault("previewIcon") is not { Length: > 0 } id ||
                !catalog.TryGet(fish.Id, out var source) || source == null ||
                !catalog.TryGet(id, out var icon) || icon?.OwnerModId != source.OwnerModId ||
                !catalog.Assets.Any(x => x.Id == id)) continue;
            foreach (var suffix in new[] { "_s", "_m", "_b" })
                _icons["Previews/" + fish.FishKey + suffix] = id;
        }
        foreach (var map in catalog.Maps)
            if (WaterRoutes.IsTrip(map) && !string.IsNullOrWhiteSpace(map.DisplayName))
            {
                _names.TryAdd(map.MapKey, map.DisplayName);
                _names.TryAdd(WaterRoutes.Location(map), map.DisplayName);
            }
        if (_icons.Count == 0) return;
        try
        {
            _patch.Patch(AccessTools.DeclaredMethod(typeof(RUIAsyncTextureWidget), "gclhdjhpiao", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(NativeWaterLabels), nameof(Preview)));
            _current = this;
        }
        catch (Exception ex) { log("Fish icons: " + ex.GetBaseException().Message); }
    }

    private static bool Preview(RUIAsyncTextureWidget __instance, string __0)
    {
        if (_current is not { } self || __0 == null || !self._icons.TryGetValue(__0, out var id)) return true;
        try
        {
            var texture = (self._assets.LoadAsset(id) as UnityEngine.Object)?.TryCast<Texture2D>();
            if (!texture || !__instance) return true;
            __instance.mdbmdclgodn(texture);
            return false;
        }
        catch (Exception ex)
        {
            if (self._warnings.Add(id)) self._log("Fish preview: " + ex.GetBaseException().Message);
            return true;
        }
    }

    public void Register()
    {
        if (_names.Count == 0) return;
        try
        {
            if (nnfmkefpbdi.hdnfafhbdnn?.nbkhfhenbag is not { } table) return;
            if (table.Pointer == _table && Environment.TickCount64 < _next) return;
            _next = Environment.TickCount64 + 1000;
            if (table.Pointer != _table) { _added.Clear(); _table = table.Pointer; }
            foreach (var (key, name) in _names)
            {
                if (table.ContainsKey(key)) continue;
                var row = new ItemDescription { systemId = key, name = name, description = _descriptions.GetValueOrDefault(key, ""), ready = true };
                table[key] = row;
                _added[key] = row.Pointer;
            }
        }
        catch (Exception ex)
        {
            if (_warnings.Add("register")) _log("Water labels: " + ex.GetBaseException().Message);
        }
    }

    public void Dispose()
    {
        if (_current == this) _current = null;
        try
        {
            _patch.UnpatchSelf();
            if (nnfmkefpbdi.hdnfafhbdnn?.nbkhfhenbag is not { } table || table.Pointer != _table) return;
            foreach (var (key, handle) in _added)
                if (table.ContainsKey(key) && table[key]?.Pointer == handle) table.Remove(key);
        }
        catch (Exception ex) { _log("Water labels cleanup: " + ex.GetBaseException().Message); }
    }
}
